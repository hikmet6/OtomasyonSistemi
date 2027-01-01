using System.Buffers.Binary;
using System.Net.Mail;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Organization;

/// <summary>What the company's data and its logo may be (ADR 0033).</summary>
internal static class CompanyRules
{
    public const string Png = "image/png";
    public const string Jpeg = "image/jpeg";

    public const string LogoKindMessage = "Logo PNG ya da JPEG olmalı.";
    public const string LogoSizeMessage = "Logo en çok 1 MB olabilir.";

    public static readonly string LogoSideMessage = $"Logonun her kenarı en çok {CompanyLimits.LogoSide} piksel olabilir.";

    /// <summary>The type of a logo by its bytes, or why it is refused. Nothing is decoded: the size comes from the header.</summary>
    public static (string? ContentType, string? Problem) CheckLogo(byte[]? content)
    {
        if (content is null)
        {
            return (null, LogoKindMessage);
        }

        if (content.Length > CompanyLimits.LogoBytes)
        {
            return (null, LogoSizeMessage);
        }

        var (type, size) = PngSize(content) is { } png ? (Png, png) : (Jpeg, JpegSize(content));
        return size is not { Width: > 0, Height: > 0 } side ? (null, LogoKindMessage)
            : side.Width > CompanyLimits.LogoSide || side.Height > CompanyLimits.LogoSide ? (null, LogoSideMessage)
            : (type, null);
    }

    /// <summary>The signature, then the first part, which must be the header of 13 bytes.</summary>
    private static (int Width, int Height)? PngSize(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 33 && bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13]) && bytes[12..16].SequenceEqual("IHDR"u8)
            ? (BinaryPrimitives.ReadInt32BigEndian(bytes[16..]), BinaryPrimitives.ReadInt32BigEndian(bytes[20..]))
            : null;

    /// <summary>Goes from segment to segment to the frame, which holds the size; only the frames every browser draws are taken.</summary>
    private static (int Width, int Height)? JpegSize(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8]))
        {
            return null;
        }

        var at = 2;
        while (at < bytes.Length && bytes[at] == 0xFF)
        {
            while (at < bytes.Length && bytes[at] == 0xFF)
            {
                at++;
            }

            // The marker, the length (which counts itself), and as much of the segment as a frame needs for its size.
            if (at + 8 > bytes.Length || bytes[at] is 0 or (>= 0xD0 and <= 0xDA))
            {
                return null;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + 1)..]);
            if (bytes[at] is 0xC0 or 0xC1 or 0xC2)
            {
                return length < 8 ? null : (BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + 6)..]), BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + 4)..]));
            }

            if (length < 2)
            {
                return null;
            }

            at += 1 + length;
        }

        return null;
    }

    /// <summary>The field and message of what is wrong with the data; null when it is fine. The texts are trimmed already.</summary>
    public static (string Field, string Message)? Check(SaveCompanyRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return ("name", "Firma adı gerekli.");
        }

        (string Field, string? Text, int Length, string What)[] texts =
        [
            ("name", request.Name, CompanyLimits.Name, "Firma adı"),
            ("address", request.Address, CompanyLimits.Address, "Adres"),
            ("phone", request.Phone, CompanyLimits.Phone, "Telefon"),
            ("email", request.Email, CompanyLimits.Email, "E-posta"),
            ("website", request.Website, CompanyLimits.Website, "Web adresi"),
            ("taxOffice", request.TaxOffice, CompanyLimits.TaxOffice, "Vergi dairesi"),
        ];
        foreach (var (field, text, length, what) in texts)
        {
            if (text?.Length > length)
            {
                return (field, $"{what} en çok {length} karakter olabilir.");
            }

            if (field != "address" && text?.Any(char.IsControl) == true)
            {
                return (field, $"{what} tek satır olmalı.");
            }
        }

        if (request.Email is { Length: > 0 } email && !(MailAddress.TryCreate(email, out var address) && address.Address == email))
        {
            return ("email", "Geçerli bir e-posta adresi yazın.");
        }

        if (request.Website is { Length: > 0 } website && !IsWebsite(website))
        {
            return ("website", "Geçerli bir web adresi yazın.");
        }

        return request.TaxNumber is { Length: > 0 } number && !(number.Length is 10 or 11 && number.All(char.IsAsciiDigit))
            ? ("taxNumber", "Vergi numarası 10 ya da 11 rakam olmalı.")
            : null;
    }

    /// <summary>"www.ornek.com" as well as "https://ornek.com/tr"; no other scheme.</summary>
    private static bool IsWebsite(string text) =>
        Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) && uri.UserInfo.Length == 0
        && uri.Host.Contains('.', StringComparison.Ordinal);
}
