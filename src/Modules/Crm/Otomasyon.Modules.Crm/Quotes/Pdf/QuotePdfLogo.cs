using System.Buffers.Binary;
using System.IO.Compression;
using PdfSharp.Drawing;

namespace Otomasyon.Modules.Crm.Quotes.Pdf;

/// <summary>Whether a logo can be drawn. Saving it proved only its first bytes (ADR 0033).</summary>
internal static class QuotePdfLogo
{
    /// <summary>
    /// What is handed to the library: a large PNG made small, a JPEG as it is, since the library reads only its header and puts its
    /// bytes, at most 1 MB, into the PDF. Null for a PNG that is broken. Slow for a large one, so its caller keeps the answer.
    /// </summary>
    public static byte[]? Ready(byte[] content)
    {
        try
        {
            return QuotePdfPng.IsPng(content) ? QuotePdfPng.Shrunk(QuotePdfPng.Alone(content)) : content;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException) // Of a lack of memory the logo is not guilty: that one stops the quote.
        {
            return null;
        }
    }

    /// <summary>
    /// The size in pixels of a picture that can be drawn; null for one that is broken or of a kind the library does not draw (a
    /// JPEG in CMYK).
    /// </summary>
    public static (double Width, double Height)? Size(byte[] content)
    {
        try
        {
            if (!(QuotePdfPng.IsPng(content) ? PngUnpacksAsItSays(content) : IsWholeJpeg(content)))
            {
                return null;
            }

            using var stream = new MemoryStream(content);
            using var picture = XImage.FromStream(stream);
            return picture is { PixelWidth: > 0, PixelHeight: > 0 } ? (picture.PixelWidth, picture.PixelHeight) : null;
        }
        catch (Exception) // Whatever the decoder makes of broken bytes: the quote goes out without the picture.
        {
            return null;
        }
    }

    /// <summary>The library puts a JPEG into the PDF unread, so one that was cut off would show as a grey block: its end must be there.</summary>
    private static bool IsWholeJpeg(ReadOnlySpan<byte> bytes) => bytes.LastIndexOf((ReadOnlySpan<byte>)[0xFF, 0xD9]) > bytes.LastIndexOf((ReadOnlySpan<byte>)[0xFF, 0xDA]);

    /// <summary>A few hundred kilobytes can unpack into gigabytes, and the library unpacks them all: no more than the size in the header needs.</summary>
    private static bool PngUnpacksAsItSays(byte[] content)
    {
        long width = BinaryPrimitives.ReadUInt32BigEndian(content.AsSpan(16)), height = BinaryPrimitives.ReadUInt32BigEndian(content.AsSpan(20));
        using var packed = new MemoryStream();
        for (var at = 8; at + 12 <= content.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(content.AsSpan(at));
            if (content.AsSpan(at + 4, 4).SequenceEqual("IDAT"u8))
            {
                packed.Write(content, at + 8, length);
            }

            at = checked(at + 12 + int.Max(length, 0));
        }

        // Four channels of 16 bits, and the marks of the rows, of which an interlaced picture has about twice as many.
        var (left, buffer) = ((width * 8 * height) + (4 * height) + 64, new byte[81920]);
        packed.Position = 0;
        using var unpacked = new ZLibStream(packed, CompressionMode.Decompress);
        while (left >= 0)
        {
            var read = unpacked.Read(buffer);
            if (read == 0)
            {
                return true;
            }

            left -= read;
        }

        return false;
    }
}
