// SPDX-License-Identifier: GPL-3.0-only

using System.Buffers.Binary;
using System.IO.Compression;

namespace Ecl.SchematicPreview;

/// <summary>
/// 纯托管、零第三方依赖的 PNG 解码器（支持非隔行 8-bit 灰度、RGB、索引色 PLTE、灰度+Alpha 与 RGBA，
/// 以及 None/Sub/Up/Average/Paeth 全部 5 种行滤波还原）。
/// </summary>
public static class MiniPngDecoder
{
    private const int MaxDimension = 4096;
    private const long MaxDecodedBytes = 64L * 1024 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool IsPng(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 8 && bytes[..8].SequenceEqual(PngSignature);

    public static (byte[] Rgba, int Width, int Height) DecodeRgba(byte[] bytes)
    {
        if (!IsPng(bytes))
        {
            throw new InvalidOperationException("png.invalid_signature: 不是有效的 PNG 文件。");
        }

        var offset = 8;
        var hasHeader = false;
        var width = 0;
        var height = 0;
        byte bitDepth = 0;
        byte colorType = 0;
        byte interlace = 0;
        byte[]? palette = null;
        byte[]? transparency = null;
        using var idat = new MemoryStream();

        while (offset + 8 <= bytes.Length)
        {
            var chunkLength = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset, 4));
            if (chunkLength < 0 || offset + 12L + chunkLength > bytes.Length)
            {
                throw new InvalidOperationException("png.chunk_truncated: PNG 数据块已截断或长度非法。");
            }

            var typeSpan = bytes.AsSpan(offset + 4, 4);
            var dataStart = offset + 8;

            if (typeSpan.SequenceEqual("IHDR"u8))
            {
                if (chunkLength < 13)
                {
                    throw new InvalidOperationException("png.ihdr_invalid: IHDR 块长度不足。");
                }

                width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(dataStart, 4));
                height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(dataStart + 4, 4));
                bitDepth = bytes[dataStart + 8];
                colorType = bytes[dataStart + 9];
                var compression = bytes[dataStart + 10];
                var filter = bytes[dataStart + 11];
                interlace = bytes[dataStart + 12];

                if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension)
                {
                    throw new InvalidOperationException($"png.dimensions_unsupported: PNG 尺寸 {width}×{height} 超出支持上限（≤{MaxDimension}）。");
                }

                if (compression != 0 || filter != 0)
                {
                    throw new InvalidOperationException("png.header_unsupported: 不支持的 PNG 压缩或滤波方法。");
                }

                if (interlace != 0)
                {
                    throw new InvalidOperationException("png.interlace_unsupported: 暂不支持 Adam7 隔行扫描 PNG，请保存为非隔行 PNG。");
                }

                if (bitDepth != 8)
                {
                    throw new InvalidOperationException($"png.bit_depth_unsupported: 暂仅支持 8-bit PNG（当前为 {bitDepth}-bit）。");
                }

                hasHeader = true;
            }
            else if (typeSpan.SequenceEqual("PLTE"u8))
            {
                palette = new byte[chunkLength];
                Buffer.BlockCopy(bytes, dataStart, palette, 0, chunkLength);
            }
            else if (typeSpan.SequenceEqual("tRNS"u8))
            {
                transparency = new byte[chunkLength];
                Buffer.BlockCopy(bytes, dataStart, transparency, 0, chunkLength);
            }
            else if (typeSpan.SequenceEqual("IDAT"u8))
            {
                idat.Write(bytes, dataStart, chunkLength);
            }
            else if (typeSpan.SequenceEqual("IEND"u8))
            {
                break;
            }

            offset = dataStart + chunkLength + 4;
        }

        if (!hasHeader || idat.Length == 0)
        {
            throw new InvalidOperationException("png.incomplete: PNG 缺少 IHDR 或 IDAT 数据块。");
        }

        var bytesPerPixel = colorType switch
        {
            0 => 1, // Grayscale
            2 => 3, // RGB
            3 => 1, // Indexed (PLTE)
            4 => 2, // Grayscale + Alpha
            6 => 4, // RGBA
            _ => throw new InvalidOperationException($"png.color_type_unsupported: 不支持的 PNG 色彩类型（{colorType}）。"),
        };

        var stride = width * bytesPerPixel;
        var expectedRawLen = (long)height * (stride + 1);
        if (expectedRawLen > MaxDecodedBytes)
        {
            throw new InvalidOperationException("png.decoded_too_large: PNG 解压尺寸超过安全上限。");
        }

        var raw = new byte[expectedRawLen];
        idat.Position = 0;
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress))
        {
            var totalRead = 0;
            while (totalRead < raw.Length)
            {
                var read = zlib.Read(raw, totalRead, raw.Length - totalRead);
                if (read <= 0)
                {
                    break;
                }

                totalRead += read;
            }

            if (totalRead < raw.Length)
            {
                throw new InvalidOperationException("png.idat_truncated: PNG 像素流不完整。");
            }
        }

        var unfiltered = new byte[(long)height * stride];
        for (var y = 0; y < height; y++)
        {
            var filterType = raw[y * (stride + 1)];
            var srcRow = y * (stride + 1) + 1;
            var dstRow = y * stride;
            var prevRow = (y - 1) * stride;

            for (var x = 0; x < stride; x++)
            {
                var rawByte = raw[srcRow + x];
                var a = x >= bytesPerPixel ? unfiltered[dstRow + x - bytesPerPixel] : (byte)0;
                var b = y > 0 ? unfiltered[prevRow + x] : (byte)0;
                var c = (y > 0 && x >= bytesPerPixel) ? unfiltered[prevRow + x - bytesPerPixel] : (byte)0;

                unfiltered[dstRow + x] = filterType switch
                {
                    0 => rawByte,
                    1 => unchecked((byte)(rawByte + a)),
                    2 => unchecked((byte)(rawByte + b)),
                    3 => unchecked((byte)(rawByte + ((a + b) >> 1))),
                    4 => unchecked((byte)(rawByte + PaethPredictor(a, b, c))),
                    _ => throw new InvalidOperationException($"png.filter_unsupported: 未知 PNG 行滤波类型 {filterType}。"),
                };
            }
        }

        var rgba = new byte[(long)width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            for (var x = 0; x < width; x++)
            {
                var outIdx = ((y * width) + x) * 4;
                switch (colorType)
                {
                    case 0: // Grayscale
                        var g = unfiltered[row + x];
                        rgba[outIdx] = g;
                        rgba[outIdx + 1] = g;
                        rgba[outIdx + 2] = g;
                        rgba[outIdx + 3] = 255;
                        break;
                    case 2: // RGB
                        var rgbOff = row + (x * 3);
                        rgba[outIdx] = unfiltered[rgbOff];
                        rgba[outIdx + 1] = unfiltered[rgbOff + 1];
                        rgba[outIdx + 2] = unfiltered[rgbOff + 2];
                        rgba[outIdx + 3] = 255;
                        break;
                    case 3: // Indexed
                        if (palette is null)
                        {
                            throw new InvalidOperationException("png.missing_palette: 索引色 PNG 缺少 PLTE 调色板。");
                        }

                        var pIdx = unfiltered[row + x];
                        var pOff = pIdx * 3;
                        if (pOff + 2 >= palette.Length)
                        {
                            throw new InvalidOperationException("png.palette_oob: 调色板索引越界。");
                        }

                        rgba[outIdx] = palette[pOff];
                        rgba[outIdx + 1] = palette[pOff + 1];
                        rgba[outIdx + 2] = palette[pOff + 2];
                        rgba[outIdx + 3] = transparency is not null && pIdx < transparency.Length ? transparency[pIdx] : (byte)255;
                        break;
                    case 4: // Grayscale + Alpha
                        var gaOff = row + (x * 2);
                        var ga = unfiltered[gaOff];
                        rgba[outIdx] = ga;
                        rgba[outIdx + 1] = ga;
                        rgba[outIdx + 2] = ga;
                        rgba[outIdx + 3] = unfiltered[gaOff + 1];
                        break;
                    case 6: // RGBA
                        var rgbaOff = row + (x * 4);
                        rgba[outIdx] = unfiltered[rgbaOff];
                        rgba[outIdx + 1] = unfiltered[rgbaOff + 1];
                        rgba[outIdx + 2] = unfiltered[rgbaOff + 2];
                        rgba[outIdx + 3] = unfiltered[rgbaOff + 3];
                        break;
                }
            }
        }

        return (rgba, width, height);
    }

    public static (byte[] Rgb, int Width, int Height) DecodeRgb(byte[] bytes)
    {
        var (rgba, w, h) = DecodeRgba(bytes);
        var rgb = new byte[(long)w * h * 3];
        for (var i = 0; i < w * h; i++)
        {
            var s = i * 4;
            var d = i * 3;
            var alpha = rgba[s + 3];
            if (alpha == 255)
            {
                rgb[d] = rgba[s];
                rgb[d + 1] = rgba[s + 1];
                rgb[d + 2] = rgba[s + 2];
            }
            else
            {
                // 透明像素与白色背景混合，避免纯黑伪影
                rgb[d] = (byte)(((rgba[s] * alpha) + (255 * (255 - alpha))) / 255);
                rgb[d + 1] = (byte)(((rgba[s + 1] * alpha) + (255 * (255 - alpha))) / 255);
                rgb[d + 2] = (byte)(((rgba[s + 2] * alpha) + (255 * (255 - alpha))) / 255);
            }
        }

        return (rgb, w, h);
    }

    private static byte PaethPredictor(byte a, byte b, byte c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
        {
            return a;
        }

        return pb <= pc ? b : c;
    }
}
