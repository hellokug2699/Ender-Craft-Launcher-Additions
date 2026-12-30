// SPDX-License-Identifier: GPL-3.0-only

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using Ecl.Additions;
using Ecl.Core;
using Ecl.World.Nbt;
using Xunit;

namespace Ecl.Tests.Additions;

/// <summary>
/// Vanilla Toolkit（隔离加载 + 离线计算命令）与 NBT Explorer Region 级流式浏览端到端测试。
/// </summary>
public sealed class Phase2AdditionModulesTests
{
    [Fact]
    public async Task ReleasedVanillaToolkitModuleLoadsInIsolatedHostAndRunsOfflineCalculators()
    {
        using var fixture = new ModuleAdditionFixture();
        var capabilities = new[]
        {
            new AdditionCapabilityDeclaration(AdditionCapabilityCatalog.SelfDataRead, "1.0.0", Required: false),
            new AdditionCapabilityDeclaration(AdditionCapabilityCatalog.SelfDataWrite, "1.0.0", Required: true),
        };
        var (runtime, record) = await fixture.InstallGrantAndActivateAsync(
            "ecl.vanilla-toolkit",
            "0.1.0",
            FindModuleAssembly("ECL.VanillaToolkit.dll"),
            capabilities);
        await using var _ = runtime;

        var status = await runtime.ExecuteAsync(record.Id, "status");
        Assert.True(status.IsSuccess, status.Error?.ToString());
        Assert.Contains("ecl.vanilla-toolkit", status.Value);
        Assert.Contains("0.1.0", status.Value);

        var coords = await runtime.ExecuteAsync(
            record.Id,
            "calc.coordinates",
            JsonSerializer.Serialize(new { x = -513, y = 64, z = 1024, fromNether = false }));
        Assert.True(coords.IsSuccess, coords.Error?.ToString());
        using (var doc = JsonDocument.Parse(coords.Value!))
        {
            Assert.Equal(-65, doc.RootElement.GetProperty("netherX").GetInt32());
            Assert.Equal(128, doc.RootElement.GetProperty("netherZ").GetInt32());
            Assert.Equal(-33, doc.RootElement.GetProperty("chunkX").GetInt32());
            Assert.Equal(64, doc.RootElement.GetProperty("chunkZ").GetInt32());
            Assert.Equal("r.-2.2.mca", doc.RootElement.GetProperty("regionFileName").GetString());
        }

        var xp30 = await runtime.ExecuteAsync(
            record.Id,
            "calc.xp",
            JsonSerializer.Serialize(new { currentLevel = 0, targetLevel = 30 }));
        Assert.True(xp30.IsSuccess, xp30.Error?.ToString());
        using (var doc = JsonDocument.Parse(xp30.Value!))
        {
            Assert.Equal(1395, doc.RootElement.GetProperty("deltaExperience").GetInt64());
            Assert.Equal(7, doc.RootElement.GetProperty("experienceForNextLevel").GetInt32());
        }

        var anvil = await runtime.ExecuteAsync(
            record.Id,
            "calc.anvil",
            JsonSerializer.Serialize(new
            {
                targetPriorWork = 4,
                sacrificePriorWork = 3,
                baseCombineCost = 20,
                rename = true,
                enchantments = new[] { "sharpness", "smite", "mending" },
            }));
        Assert.True(anvil.IsSuccess, anvil.Error?.ToString());
        using (var doc = JsonDocument.Parse(anvil.Value!))
        {
            Assert.Equal(22, doc.RootElement.GetProperty("priorWorkPenalty").GetInt32());
            Assert.Equal(43, doc.RootElement.GetProperty("totalLevelCost").GetInt32());
            Assert.True(doc.RootElement.GetProperty("survivalTooExpensive").GetBoolean());
            Assert.Equal(1, doc.RootElement.GetProperty("conflicts").GetArrayLength());
        }

        var legacyCmd = await runtime.ExecuteAsync(
            record.Id,
            "command.syntax",
            JsonSerializer.Serialize(new { minecraftVersion = "1.20.1" }));
        var modernCmd = await runtime.ExecuteAsync(
            record.Id,
            "command.syntax",
            JsonSerializer.Serialize(new { minecraftVersion = "1.21.1" }));
        Assert.True(legacyCmd.IsSuccess, legacyCmd.Error?.ToString());
        Assert.True(modernCmd.IsSuccess, modernCmd.Error?.ToString());
        using (var doc = JsonDocument.Parse(legacyCmd.Value!))
        {
            var give = doc.RootElement.GetProperty("templates").EnumerateArray().Single(t => t.GetProperty("id").GetString() == "give");
            Assert.Contains("{<nbt>}", give.GetProperty("syntax").GetString()!, StringComparison.Ordinal);
        }

        using (var doc = JsonDocument.Parse(modernCmd.Value!))
        {
            var give = doc.RootElement.GetProperty("templates").EnumerateArray().Single(t => t.GetProperty("id").GetString() == "give");
            Assert.Contains("<components>", give.GetProperty("syntax").GetString()!, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task NbtExplorerStreamsLargeFilesAndBrowsesRegionChunks()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ecl-nbt-region-{Guid.NewGuid():N}");
        var regionDir = Path.Combine(tempRoot, "saves", "Test", "region");
        Directory.CreateDirectory(regionDir);
        try
        {
            var chunkNbt = new NbtTag(NbtTagType.Compound, string.Empty);
            chunkNbt.Add(new NbtTag(NbtTagType.Int, "DataVersion", 3465));
            chunkNbt.Add(new NbtTag(NbtTagType.String, "Status", "minecraft:full"));
            byte[] rawNbt;
            using (var ms = new MemoryStream())
            {
                NbtFile.Write(ms, chunkNbt, NbtCompression.None);
                rawNbt = ms.ToArray();
            }

            byte[] compressed;
            using (var ms = new MemoryStream())
            {
                using (var zlib = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                {
                    zlib.Write(rawNbt, 0, rawNbt.Length);
                }

                compressed = ms.ToArray();
            }

            var region = new byte[4096 * 3];
            var slot = 3 + (4 * 32);
            region[slot * 4] = 0;
            region[(slot * 4) + 1] = 0;
            region[(slot * 4) + 2] = 2;
            region[(slot * 4) + 3] = 1;
            BinaryPrimitives.WriteUInt32BigEndian(region.AsSpan(4096 + (slot * 4), 4), 1700000000);
            BinaryPrimitives.WriteInt32BigEndian(region.AsSpan(8192, 4), compressed.Length + 1);
            region[8196] = 2;
            compressed.CopyTo(region.AsSpan(8197));

            var mcaPath = Path.Combine(regionDir, "r.-1.2.mca");
            await File.WriteAllBytesAsync(mcaPath, region);

            using var fixture = new ModuleAdditionFixture();
            var instanceGateway = new LocalDirInstanceGateway("world-nbt", tempRoot);
            var (runtime, record) = await fixture.InstallGrantAndActivateAsync(
                "ecl.nbt-explorer",
                "0.1.0",
                FindModuleAssembly("ECL.NbtExplorer.dll"),
                [
                    new(AdditionCapabilityCatalog.InstanceFilesRead, "1.0.0", Required: true),
                    new(AdditionCapabilityCatalog.InstanceFilesStreamRead, "1.0.0", Required: false),
                ],
                new AdditionRuntimeGateways(Instances: instanceGateway));
            await using var _ = runtime;

            var chunksJson = await runtime.ExecuteAsync(
                record.Id,
                "region-chunks",
                JsonSerializer.Serialize(new { instanceId = "world-nbt", relativePath = "saves/Test/region/r.-1.2.mca" }));
            Assert.True(chunksJson.IsSuccess, chunksJson.Error?.ToString());
            using (var doc = JsonDocument.Parse(chunksJson.Value!))
            {
                Assert.Equal(1, doc.RootElement.GetProperty("summary").GetProperty("presentChunks").GetInt32());
                var chunk = doc.RootElement.GetProperty("chunks")[0];
                Assert.Equal(3, chunk.GetProperty("localX").GetInt32());
                Assert.Equal(4, chunk.GetProperty("localZ").GetInt32());
                Assert.Equal(-29, chunk.GetProperty("chunkX").GetInt32());
                Assert.Equal(68, chunk.GetProperty("chunkZ").GetInt32());
            }

            var inspected = await runtime.ExecuteAsync(
                record.Id,
                "region-chunk-inspect",
                JsonSerializer.Serialize(new
                {
                    instanceId = "world-nbt",
                    relativePath = "saves/Test/region/r.-1.2.mca",
                    localX = 3,
                    localZ = 4,
                }));
            Assert.True(inspected.IsSuccess, inspected.Error?.ToString());
            Assert.Contains("3465", inspected.Value, StringComparison.Ordinal);
            Assert.Contains("minecraft:full", inspected.Value, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static string FindModuleAssembly(string fileName)
    {
        var inBase = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(inBase))
        {
            return inBase;
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ECL.Additions.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            ? "Release"
            : "Debug";
        var matches = Directory
            .EnumerateFiles(Path.Combine(directory!.FullName, "additions"), fileName, SearchOption.AllDirectories)
            .Where(path => path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}{configuration}{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToArray();
        Assert.NotEmpty(matches);
        return matches[0];
    }

    private sealed class LocalDirInstanceGateway(string instanceId, string rootDir) : IAdditionInstanceGateway
    {
        public Task<Result<IReadOnlyList<AdditionInstanceSummary>>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<IReadOnlyList<AdditionInstanceSummary>>.Ok([new(instanceId, "WorldNbt", "1.20.1", "vanilla", null)]));

        public async Task<Result<byte[]>> ReadFileAsync(string id, string relativePath, CancellationToken cancellationToken = default)
        {
            var full = Path.Combine(rootDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(full)
                ? Result<byte[]>.Ok(await File.ReadAllBytesAsync(full, cancellationToken).ConfigureAwait(false))
                : Result<byte[]>.Fail("additions.instance_file_missing", "missing");
        }

        public async Task<Result<AdditionInstanceFileRange>> ReadFileRangeAsync(string id, string relativePath, long offset, int length, CancellationToken cancellationToken = default)
        {
            var full = Path.Combine(rootDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                return Result<AdditionInstanceFileRange>.Fail("additions.instance_file_missing", "missing");
            }

            var bytes = await File.ReadAllBytesAsync(full, cancellationToken).ConfigureAwait(false);
            var start = (int)Math.Clamp(offset, 0, bytes.Length);
            var count = Math.Min(length, bytes.Length - start);
            var slice = new byte[count];
            Buffer.BlockCopy(bytes, start, slice, 0, count);
            return Result<AdditionInstanceFileRange>.Ok(new AdditionInstanceFileRange(slice, bytes.Length, start, File.GetLastWriteTimeUtc(full)));
        }

        public Task<Result<AdditionInstanceDirectoryListing>> ListDirectoryAsync(string id, string relativePath, int maxEntries, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<AdditionInstanceDirectoryListing>.Ok(new AdditionInstanceDirectoryListing([], false)));

        public Task<Result> WriteFileAsync(string id, string relativePath, byte[] content, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result.Fail("additions.readonly_test", "readonly"));

        public Task<Result<string>> ResolveFilePathAsync(string id, string relativePath, CancellationToken cancellationToken = default)
        {
            var full = Path.Combine(rootDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return Task.FromResult(File.Exists(full)
                ? Result<string>.Ok(full)
                : Result<string>.Fail("additions.instance_file_missing", "missing"));
        }
    }
}
