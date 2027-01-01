using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Otomasyon.Modules.Crm.Quotes.Pdf;

namespace Otomasyon.Modules.Crm.Tests;

/// <summary>A large PNG becomes the means of its squares, whatever its kind (CRM-06): a wrong one would stand on every quote that is sent.</summary>
public sealed class PngTests
{
    private static readonly (int X, int Y, int Right, int Down)[] Interlaced = [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    private static readonly (byte R, byte G, byte B, byte A)[] Palette = [(0, 0, 0, 0), (255, 0, 0, 255), (0, 128, 255, 128), (250, 240, 10, 255)];

    public static TheoryData<int, int, bool, bool> Kinds
    {
        get
        {
            var kinds = new TheoryData<int, int, bool, bool>();
            foreach (var interlaced in new[] { false, true })
            {
                foreach (var (kind, depth) in new[] { (0, 1), (0, 2), (0, 4), (0, 8), (0, 16), (2, 8), (2, 16), (3, 2), (3, 4), (3, 8), (4, 8), (4, 16), (6, 8), (6, 16) })
                {
                    kinds.Add(kind, depth, interlaced, false);
                    if (kind is 0 or 2)
                    {
                        kinds.Add(kind, depth, interlaced, true);
                    }
                }
            }

            return kinds;
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Each_pixel_is_the_mean_of_what_is_seen_in_its_square(int kind, int depth, bool interlaced, bool oneColourClear)
    {
        // Neither side is a multiple of the square of 2 by 2, nor of the steps of the interlacing.
        const int width = 1405, height = 13;
        var steps = depth < 8 ? (1 << depth) - 1 : 255;
        (byte R, byte G, byte B, byte A) At(int x, int y)
        {
            byte Shade(int value) => (byte)(value % (steps + 1) * 255 / steps);
            var (r, g, b) = (Shade((x * 3) + y), Shade(x + (y * 5)), Shade((x / 7) + (y * 11)));
            return kind switch
            {
                3 => Palette[((x / 3) + y) % 4],
                0 or 4 => (r, r, r, kind == 4 ? g : oneColourClear && r == 0 ? (byte)0 : (byte)255),
                _ => (r, g, b, kind == 6 ? (byte)(x % 5 == 0 ? 0 : x + y) : oneColourClear && (r, g, b) == (0, 0, 0) ? (byte)0 : (byte)255),
            };
        }

        var (across, down, pixels) = Read(QuotePdfPng.Shrunk(Png(width, height, kind, depth, At, interlaced, oneColourClear)));

        Assert.Equal((703, 7), (across, down));
        for (var i = 0; i < across * down; i++)
        {
            var square = (from y in Enumerable.Range(i / across * 2, 2) from x in Enumerable.Range(i % across * 2, 2) where x < width && y < height select At(x, y)).ToList();
            var opacity = square.Sum(p => (double)p.A);
            double Mean(Func<(byte R, byte G, byte B, byte A), byte> of) => opacity == 0 ? 255 : square.Sum(p => (double)of(p) * p.A) / opacity;
            double[] right = [Mean(p => p.R), Mean(p => p.G), Mean(p => p.B), opacity / square.Count];
            Assert.All(right, (value, channel) => Assert.InRange(pixels[(i * 4) + channel], value - 0.51, value + 0.51));
        }
    }

    [Theory]
    [InlineData(1300, 450, 1300, 450)]
    [InlineData(1301, 10, 651, 5)]
    [InlineData(10, 451, 5, 226)]
    [InlineData(3000, 3000, 429, 429)]
    [InlineData(3000, 1, 1000, 1)]
    public void It_is_made_as_small_as_needed(int width, int height, int across, int down)
    {
        var png = Png(width, height, 2, 8, (_, _) => (10, 20, 30, 255));

        var shrunk = QuotePdfPng.Shrunk(png);

        Assert.Equal((across, down), (BinaryPrimitives.ReadInt32BigEndian(shrunk.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(shrunk.AsSpan(20))));
        Assert.Equal((width, height) == (across, down), ReferenceEquals(png, shrunk));
    }

    /// <summary>A PNG with each of the five row filters in turn.</summary>
    internal static byte[] Png(
        int width, int height, int kind, int depth, Func<int, int, (byte R, byte G, byte B, byte A)> at, bool interlaced = false, bool blackIsClear = false)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9], header[12]) = ((byte)depth, (byte)kind, interlaced ? (byte)1 : (byte)0);
        var channels = kind switch { 0 or 3 => 1, 2 => 3, 4 => 2, _ => 4 };
        var step = Math.Max(1, channels * depth / 8);
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            foreach (var pass in interlaced ? Interlaced : [(0, 0, 1, 1)])
            {
                var columns = (width - pass.X + pass.Right - 1) / pass.Right;
                var above = new byte[((columns * channels * depth) + 7) / 8];
                for (var y = pass.Y; y < height && columns > 0; y += pass.Down)
                {
                    var row = new byte[above.Length];
                    for (var column = 0; column < columns; column++)
                    {
                        var (r, g, b, a) = at(pass.X + (column * pass.Right), y);
                        ReadOnlySpan<int> samples = kind switch { 0 => [r], 2 => [r, g, b], 3 => [Array.IndexOf(Palette, (r, g, b, a))], 4 => [r, a], _ => [r, g, b, a] };
                        for (var c = 0; c < channels; c++)
                        {
                            var place = (column * channels) + c;
                            if (depth == 16)
                            {
                                (row[place * 2], row[(place * 2) + 1]) = ((byte)samples[c], (byte)samples[c]);
                            }
                            else if (depth == 8)
                            {
                                row[place] = (byte)samples[c];
                            }
                            else
                            {
                                var sample = kind == 3 ? samples[c] : samples[c] * ((1 << depth) - 1) / 255;
                                row[place * depth / 8] |= (byte)(sample << (8 - depth - (place * depth % 8)));
                            }
                        }
                    }

                    zip.Write(Filtered(row, above, step, y % 5));
                    above = row;
                }
            }
        }

        byte[] palette = kind == 3 ? [.. Chunk("PLTE", [.. Palette.SelectMany(p => new[] { p.R, p.G, p.B })]), .. Chunk("tRNS", [.. Palette.Select(p => p.A).SkipLast(1)])] : [];
        byte[] clear = blackIsClear ? Chunk("tRNS", new byte[channels * 2]) : [];
        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Chunk("IHDR", header), .. palette, .. clear, .. Chunk("IDAT", packed.ToArray()), .. Chunk("IEND", [])];
    }

    internal static byte[] Chunk(string kind, byte[] data)
    {
        byte[] named = [.. Encoding.ASCII.GetBytes(kind), .. data];
        var (length, check) = (new byte[4], new byte[4]);
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        BinaryPrimitives.WriteUInt32BigEndian(check, Crc(named));
        return [.. length, .. named, .. check];
    }

    private static byte[] Filtered(byte[] row, byte[] above, int step, int filter)
    {
        var written = new byte[row.Length + 1];
        written[0] = (byte)filter;
        for (var i = 0; i < row.Length; i++)
        {
            int left = i >= step ? row[i - step] : 0, up = above[i], corner = i >= step ? above[i - step] : 0;
            var guess = left + up - corner;
            written[i + 1] = (byte)(row[i] - (filter switch
            {
                0 => 0,
                1 => left,
                2 => up,
                3 => (left + up) / 2,
                _ => new[] { left, up, corner }.MinBy(near => Math.Abs(guess - near)),
            }));
        }

        return written;
    }

    /// <summary>The pixels of a picture as <see cref="QuotePdfPng"/> writes it: 8 bits, four channels, no filter, one piece.</summary>
    private static (int Width, int Height, byte[] Pixels) Read(byte[] png)
    {
        var (width, height) = (BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        Assert.Equal(new byte[] { 8, 6, 0, 0, 0 }, png[24..29]);
        using var zip = new ZLibStream(new MemoryStream(png, 41, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(33))), CompressionMode.Decompress);
        using var unpacked = new MemoryStream();
        zip.CopyTo(unpacked);
        Assert.Equal(((width * 4) + 1) * height, unpacked.Length);
        return (width, height, [.. unpacked.ToArray().Chunk((width * 4) + 1).SelectMany(row => row[1..])]);
    }

    private static uint Crc(byte[] bytes)
    {
        var crc = uint.MaxValue;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xEDB88320;
            }
        }

        return ~crc;
    }
}
