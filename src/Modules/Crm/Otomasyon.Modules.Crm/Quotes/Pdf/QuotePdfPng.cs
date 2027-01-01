using System.Buffers.Binary;
using System.IO.Compression;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Crm.Quotes.Pdf;

/// <summary>
/// Makes a large PNG small before the library draws it: the library unpacks the whole picture into memory and puts it into the PDF
/// almost unpacked. Read row by row into the means of equal squares, so the large picture never stands in memory.
/// </summary>
internal static class QuotePdfPng
{
    /// <summary>At the size a logo is printed in, this is 300 dots an inch or more, whatever the shape.</summary>
    public const int Width = 1300;
    public const int Height = 450;

    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The seven passes of an interlaced picture: first column, first row, step across, step down.</summary>
    private static readonly (int X, int Y, int Right, int Down)[] Interlaced =
        [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    private static readonly (int X, int Y, int Right, int Down)[] Whole = [(0, 0, 1, 1)];

    public static bool IsPng(ReadOnlySpan<byte> content) => content.StartsWith(Signature);

    /// <summary>The picture without what stands behind its end: browsers show such a file, the library does not read it.</summary>
    public static byte[] Alone(byte[] content)
    {
        for (var at = Signature.Length; at + 12 <= content.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(content.AsSpan(at));
            if (length < 0 || length > content.Length - at - 12)
            {
                break;
            }

            var end = at + length + 12;
            if (content.AsSpan(at + 4, 4).SequenceEqual("IEND"u8))
            {
                return end == content.Length ? content : content[..end];
            }

            at = end;
        }

        return content;
    }

    /// <summary>
    /// The picture within <see cref="Width"/> and <see cref="Height"/>, with 8 bits a channel; the same bytes when it is so already.
    /// A large one that is broken or larger than a logo may be throws.
    /// </summary>
    public static byte[] Shrunk(byte[] content)
    {
        var header = content.AsSpan(16, 13);
        var (width, height) = (BinaryPrimitives.ReadInt32BigEndian(header), BinaryPrimitives.ReadInt32BigEndian(header[4..]));
        var (depth, kind, interlaced) = (header[8], header[9], header[12] != 0);
        Require(width is > 0 and <= CompanyLimits.LogoSide && height is > 0 and <= CompanyLimits.LogoSide);
        var side = int.Max((width + Width - 1) / Width, (height + Height - 1) / Height);
        if (side == 1 && depth <= 8)
        {
            return content;
        }

        var channels = kind switch { 0 or 3 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };
        Require(channels > 0 && (depth == 8 || (depth == 16 && kind != 3) || (depth is 1 or 2 or 4 && channels == 1)));
        var (data, palette, clear) = Chunks(content);
        Require(kind != 3 || palette.Length >= 3);

        var (across, down) = ((width + side - 1) / side, (height + side - 1) / side);
        // Of each square the colours times their opacity, and the opacity: what cannot be seen must not colour its neighbours.
        var sums = new uint[across * down * 4];
        using var unpacked = new ZLibStream(data, CompressionMode.Decompress);
        var step = int.Max(1, channels * depth / 8);
        foreach (var pass in interlaced ? Interlaced : Whole)
        {
            var columns = (width - pass.X + pass.Right - 1) / pass.Right;
            if (columns <= 0)
            {
                continue;
            }

            var (row, above) = (new byte[1 + (((columns * channels * depth) + 7) / 8)], new byte[1 + (((columns * channels * depth) + 7) / 8)]);
            for (var y = pass.Y; y < height; y += pass.Down)
            {
                unpacked.ReadExactly(row);
                Unfilter(row, above, step);
                Add(row.AsSpan(1), y / side * across);
                (row, above) = (above, row);
            }

            void Add(ReadOnlySpan<byte> samples, int line)
            {
                for (var column = 0; column < columns; column++)
                {
                    var (r, g, b, a) = Pixel(samples, column);
                    var sum = sums.AsSpan((line + ((pass.X + (column * pass.Right)) / side)) * 4, 4);
                    sum[0] += r * a;
                    sum[1] += g * a;
                    sum[2] += b * a;
                    sum[3] += a;
                }
            }
        }

        return Write(across, down, Means());

        (uint R, uint G, uint B, uint A) Pixel(ReadOnlySpan<byte> samples, int column)
        {
            var at = column * channels;
            switch (kind)
            {
                case 2 or 6 when depth == 8 && clear.Length == 0:
                    return (samples[at], samples[at + 1], samples[at + 2], kind == 6 ? samples[at + 3] : 255u);
                case 3:
                    var entry = Sample(samples, at);
                    Require((entry * 3) + 2 < palette.Length);
                    return (palette[entry * 3], palette[(entry * 3) + 1], palette[(entry * 3) + 2], entry < clear.Length ? clear[entry] : 255u);
                case 0 or 4:
                    var grey = Sample(samples, at);
                    var light = Light(grey);
                    return (light, light, light, kind == 4 ? Light(Sample(samples, at + 1)) : IsClear(0, grey) ? 0u : 255u);
                default:
                    var (r, g, b) = (Sample(samples, at), Sample(samples, at + 1), Sample(samples, at + 2));
                    return (Light(r), Light(g), Light(b), kind == 6 ? Light(Sample(samples, at + 3)) : IsClear(0, r) && IsClear(1, g) && IsClear(2, b) ? 0u : 255u);
            }
        }

        int Sample(ReadOnlySpan<byte> samples, int at) => depth switch
        {
            8 => samples[at],
            16 => BinaryPrimitives.ReadUInt16BigEndian(samples[(at * 2)..]),
            _ => (samples[at * depth / 8] >> (8 - depth - (at * depth % 8))) & ((1 << depth) - 1),
        };

        uint Light(int sample) => (uint)(sample * 255 / ((1 << depth) - 1));

        // A picture without a channel for it may name one colour that is clear.
        bool IsClear(int channel, int sample) => clear.Length >= (channel + 1) * 2 && BinaryPrimitives.ReadUInt16BigEndian(clear.AsSpan(channel * 2)) == sample;

        byte[] Means()
        {
            var means = new byte[sums.Length];
            for (var i = 0; i < sums.Length; i += 4)
            {
                var (x, y, opacity) = (i / 4 % across, i / 4 / across, sums[i + 3]);
                var pixels = (uint)(int.Min(side, width - (x * side)) * int.Min(side, height - (y * side)));
                for (var c = 0; c < 3; c++)
                {
                    // White where nothing is seen: a viewer that smooths the picture mixes it into the edge.
                    means[i + c] = opacity == 0 ? (byte)255 : (byte)((sums[i + c] + (opacity / 2)) / opacity);
                }

                means[i + 3] = (byte)((opacity + (pixels / 2)) / pixels);
            }

            return means;
        }
    }

    private static (MemoryStream Data, byte[] Palette, byte[] Clear) Chunks(byte[] content)
    {
        var (data, palette, clear) = (new MemoryStream(), Array.Empty<byte>(), Array.Empty<byte>());
        for (var at = Signature.Length; at + 12 <= content.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(content.AsSpan(at));
            Require(length >= 0 && length <= content.Length - at - 12);
            var named = content.AsSpan(at + 4, length + 4);
            var body = named[4..];
            var (isData, isPalette, isClear) = (named.StartsWith("IDAT"u8), named.StartsWith("PLTE"u8), named.StartsWith("tRNS"u8));
            if (isData || isPalette || isClear)
            {
                Require(Check(named) == BinaryPrimitives.ReadUInt32BigEndian(content.AsSpan(at + 8 + length)));
            }

            if (isData)
            {
                data.Write(body);
            }
            else if (isPalette)
            {
                palette = body.ToArray();
            }
            else if (isClear)
            {
                clear = body.ToArray();
            }

            at += length + 12;
        }

        data.Position = 0;
        return (data, palette, clear);
    }

    /// <summary>Each byte of a row was written as its difference from its neighbours; the first byte says from which.</summary>
    private static void Unfilter(Span<byte> row, ReadOnlySpan<byte> above, int step)
    {
        var filter = row[0];
        Require(filter <= 4);
        for (var i = 1; i < row.Length && filter != 0; i++)
        {
            int left = i > step ? row[i - step] : 0, up = above[i], corner = i > step ? above[i - step] : 0;
            row[i] += (byte)(filter switch { 1 => left, 2 => up, 3 => (left + up) / 2, _ => Nearest(left, up, corner) });
        }
    }

    private static int Nearest(int left, int up, int corner)
    {
        var (toLeft, toUp, toCorner) = (int.Abs(up - corner), int.Abs(left - corner), int.Abs(left + up - (2 * corner)));
        return toLeft <= toUp && toLeft <= toCorner ? left : toUp <= toCorner ? up : corner;
    }

    private static byte[] Write(int width, int height, byte[] pixels)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9]) = (8, 6);
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                zip.WriteByte(0);
                zip.Write(pixels, y * width * 4, width * 4);
            }
        }

        return [.. Signature, .. Chunk("IHDR"u8, header), .. Chunk("IDAT"u8, packed.ToArray()), .. Chunk("IEND"u8, [])];
    }

    private static byte[] Chunk(ReadOnlySpan<byte> name, byte[] body)
    {
        var chunk = new byte[body.Length + 12];
        BinaryPrimitives.WriteInt32BigEndian(chunk, body.Length);
        name.CopyTo(chunk.AsSpan(4));
        body.CopyTo(chunk, 8);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(body.Length + 8), Check(chunk.AsSpan(4, body.Length + 4)));
        return chunk;
    }

    /// <summary>The CRC-32 that ends every part of a PNG.</summary>
    private static uint Check(ReadOnlySpan<byte> bytes)
    {
        var check = uint.MaxValue;
        foreach (var b in bytes)
        {
            check ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                check = (check & 1) == 0 ? check >> 1 : (check >> 1) ^ 0xEDB88320;
            }
        }

        return ~check;
    }

    private static void Require(bool holds)
    {
        if (!holds)
        {
            throw new InvalidDataException("The PNG is broken or of an unknown kind.");
        }
    }
}
