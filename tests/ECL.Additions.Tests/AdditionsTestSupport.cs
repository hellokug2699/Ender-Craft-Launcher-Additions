// SPDX-License-Identifier: GPL-3.0-only

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Ecl.Additions;
using Ecl.Deployment;
using Xunit;

namespace Ecl.Tests.Additions;

/// <summary>隔离模块端到端测试的临时安装与打包辅助类型。</summary>
internal sealed class ModuleAdditionFixture : IDisposable
{
    public ModuleAdditionFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "ecl-addition-module-tests", Guid.NewGuid().ToString("N"));
        PackageDirectory = Path.Combine(Root, "packages");
        AdditionsRoot = Path.Combine(Root, "additions");
        Directory.CreateDirectory(PackageDirectory);
        StateStore = new AdditionStateStore(Path.Combine(AdditionsRoot, "installed.json"));
        Manager = new AdditionCapabilityManager(new AdditionGrantStore(Path.Combine(AdditionsRoot, "grants.json")));
        Installer = new AdditionInstaller(new LocalAdditionPackageProvider(PackageDirectory), StateStore, AdditionsRoot);
    }

    public string Root { get; }

    public string PackageDirectory { get; }

    public string AdditionsRoot { get; }

    public AdditionStateStore StateStore { get; }

    public AdditionCapabilityManager Manager { get; }

    public AdditionInstaller Installer { get; }

    public async Task<(AdditionRuntime Runtime, InstalledAddition Installed)> InstallGrantAndActivateAsync(
        string id,
        string version,
        string assemblyPath,
        IReadOnlyList<AdditionCapabilityDeclaration> capabilities,
        AdditionRuntimeGateways? gateways = null)
    {
        var package = AdditionsTestData.CreatePackage(
            PackageDirectory,
            id,
            version,
            capabilities: capabilities,
            entryAssemblyPath: assemblyPath);
        var installed = await Installer.InstallAsync(package.Entry, publisherKeyId: "ecl-additions");
        if (!installed.IsSuccess)
        {
            throw new InvalidOperationException(installed.Error?.ToString());
        }

        var record = StateStore.Load().Document.Additions.Single(item => item.Id.Value == id);
        AdditionsTestData.GrantAll(Manager, package.Entry, record, "ecl-additions");
        var runtime = new AdditionRuntime(
            StateStore,
            AdditionsRoot,
            ReleaseVersion.Parse("1.0.0"),
            capabilityManager: Manager,
            gateways: gateways);
        var activated = await runtime.ActivateAsync(record.Id);
        if (!activated.IsSuccess)
        {
            await runtime.DisposeAsync();
            throw new InvalidOperationException(activated.Error?.ToString());
        }

        return (runtime, record);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}

internal static class AdditionsTestData
{
    public static AdditionPackageResult CreateDataPackage(
        string packageDirectory,
        string id,
        string version,
        int dataSchemaVersion,
        IReadOnlyDictionary<string, byte[]> files)
    {
        Directory.CreateDirectory(packageDirectory);
        var manifestFiles = files
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => new
            {
                path = item.Key.Replace('\\', '/'),
                size = item.Value.Length,
                sha256 = UpdateHash.ComputeSha256(item.Value),
            })
            .ToList();
        var manifest = JsonSerializer.Serialize(new
        {
            schemaVersion = AdditionCatalogParser.CurrentSchemaVersion,
            id,
            version,
            dataSchemaVersion,
            files = manifestFiles,
            capabilities = Array.Empty<object>(),
        });
        var zipPath = Path.Combine(packageDirectory, $"{id}-{version}.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var (name, bytes) in files.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                var dataEntry = archive.CreateEntry(name.Replace('\\', '/'));
                using var stream = dataEntry.Open();
                stream.Write(bytes);
            }

            var manifestEntry = archive.CreateEntry(AdditionPackageManifestParser.FileName);
            using var manifestStream = manifestEntry.Open();
            manifestStream.Write(Encoding.UTF8.GetBytes(manifest));
        }

        var packageBytes = File.ReadAllBytes(zipPath);
        var entry = new AdditionEntry(
            AdditionId.Parse(id),
            AdditionType.Data,
            id,
            "test data addition",
            ReleaseVersion.Parse(version),
            new AdditionPackage(
                $"https://example.invalid/{id}-{version}.zip",
                packageBytes.Length,
                UpdateHash.ComputeSha256(packageBytes)),
            new AdditionCoreApiRange(ReleaseVersion.Parse("1.0.0"), ReleaseVersion.Parse("9.9.9")),
            [],
            [],
            dataSchemaVersion,
            [],
            Withdrawn: false);
        return new AdditionPackageResult(entry, zipPath);
    }

    public static AdditionPackageResult CreatePackage(
        string packageDirectory,
        string id,
        string version,
        IReadOnlyList<AdditionDependency>? dependencies = null,
        int? dataSchemaVersion = null,
        string coreMin = "1.0.0",
        string coreMax = "9.9.9",
        IReadOnlyDictionary<string, byte[]>? extraFiles = null,
        IReadOnlyList<AdditionCapabilityDeclaration>? capabilities = null,
        string? entryAssemblyPath = null)
    {
        if (string.IsNullOrWhiteSpace(entryAssemblyPath))
        {
            throw new ArgumentException("entryAssemblyPath is required.", nameof(entryAssemblyPath));
        }

        Directory.CreateDirectory(packageDirectory);
        var entryAssemblyName = Path.GetFileName(entryAssemblyPath);
        var assemblyBytes = File.ReadAllBytes(entryAssemblyPath);
        var assemblyHash = UpdateHash.ComputeSha256(assemblyBytes);
        var manifest = JsonSerializer.Serialize(new
        {
            schemaVersion = AdditionCatalogParser.CurrentSchemaVersion,
            id,
            version,
            entryAssembly = entryAssemblyName,
            files = new[]
            {
                new { path = entryAssemblyName, size = assemblyBytes.Length, sha256 = assemblyHash },
            },
            dataSchemaVersion,
            capabilities = (capabilities ?? []).Select(capability => new
            {
                id = capability.Id,
                version = capability.Version,
                required = capability.Required,
                purpose = capability.Purpose,
                targets = capability.Targets.Count == 0 ? null : capability.Targets.ToList(),
            }).ToList(),
        });
        var zipPath = Path.Combine(packageDirectory, $"{id}-{version}.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var assemblyEntry = archive.CreateEntry(entryAssemblyName);
            using (var assemblyStream = assemblyEntry.Open())
            {
                assemblyStream.Write(assemblyBytes);
            }

            var manifestEntry = archive.CreateEntry(AdditionPackageManifestParser.FileName);
            using (var manifestStream = manifestEntry.Open())
            {
                manifestStream.Write(Encoding.UTF8.GetBytes(manifest));
            }

            foreach (var (name, bytes) in extraFiles ?? new Dictionary<string, byte[]>())
            {
                var extra = archive.CreateEntry(name);
                using var extraStream = extra.Open();
                extraStream.Write(bytes);
            }
        }

        var packageBytes = File.ReadAllBytes(zipPath);
        var entry = new AdditionEntry(
            AdditionId.Parse(id),
            dataSchemaVersion is null ? AdditionType.Feature : AdditionType.Data,
            id,
            "test addition",
            ReleaseVersion.Parse(version),
            new AdditionPackage(
                $"https://example.invalid/{id}-{version}.zip",
                packageBytes.Length,
                UpdateHash.ComputeSha256(packageBytes)),
            new AdditionCoreApiRange(ReleaseVersion.Parse("1.0.0"), ReleaseVersion.Parse("9.9.9")),
            dependencies ?? [],
            [],
            dataSchemaVersion,
            [],
            Withdrawn: false)
        {
            Capabilities = capabilities ?? [],
        };
        return new AdditionPackageResult(entry, zipPath);
    }

    public static void GrantAll(
        AdditionCapabilityManager manager,
        AdditionEntry entry,
        InstalledAddition installed,
        string publisherKeyId)
    {
        var prompt = manager.BuildPrompt([new PlannedAddition(entry, "test")], [installed], publisherKeyId);
        Assert.True(prompt.IsSuccess, prompt.Error?.ToString());
        var approvals = prompt.Value!.Entries
            .SelectMany(item => item.Capabilities.Select(capability =>
                new AdditionCapabilityApproval(item.Entry.Id, capability.Definition.Id, capability.Definition.Version, capability.Declaration.Required)))
            .ToArray();
        var decision = new AdditionConsentDecision(
            prompt.Value.Entries.Select(item => item.Entry.Id).ToArray(),
            approvals,
            DateTimeOffset.UtcNow);
        var recorded = manager.RecordConsent(prompt.Value, decision);
        Assert.True(recorded.IsSuccess, recorded.Error?.ToString());
    }

    internal sealed record AdditionPackageResult(AdditionEntry Entry, string ZipPath);
}
