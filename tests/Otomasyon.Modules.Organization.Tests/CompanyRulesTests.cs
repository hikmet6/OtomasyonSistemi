using System.Buffers.Binary;
using System.Text;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Organization.Tests;

/// <summary>A logo is what its bytes prove it to be: a PNG or a JPEG with a size that can be read, small enough to be shown.</summary>
public sealed class CompanyRulesTests
{
    private static byte[] Png(int width, int height, int length = 60)
    {
        var bytes = new byte[length];
        ((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R']).CopyTo(bytes);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        return bytes;
    }

    /// <summary>SOI, a JFIF segment of 16 bytes, fill bytes, then the frame of <paramref name="frame"/> with the size, height first.</summary>
    private static byte[] Jpeg(int width, int height, byte frame = 0xC0) =>
    [
        0xFF, 0xD8, 0xFF, 0xE0, 0, 16, .. new byte[14], 0xFF, 0xFF, 0xFF, frame, 0, 17, 8,
        (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 3, .. new byte[9], 0xFF, 0xDA, 0, 2, 1, 2, 3, 0xFF, 0xD9,
    ];

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3000, 3000)]
    [InlineData(600, 200)]
    public void A_png_or_a_jpeg_is_known_by_its_bytes(int width, int height)
    {
        Assert.Equal((CompanyRules.Png, null), CompanyRules.CheckLogo(Png(width, height)));
        Assert.All(new byte[] { 0xC0, 0xC1, 0xC2 }, frame => Assert.Equal((CompanyRules.Jpeg, null), CompanyRules.CheckLogo(Jpeg(width, height, frame))));
    }

    [Theory]
    [InlineData(3001, 10)]
    [InlineData(10, 3001)]
    [InlineData(60_000, 60_000)]
    public void A_side_that_is_too_long_is_refused(int width, int height)
    {
        Assert.Equal((null, CompanyRules.LogoSideMessage), CompanyRules.CheckLogo(Png(width, height)));
        Assert.Equal((null, CompanyRules.LogoSideMessage), CompanyRules.CheckLogo(Jpeg(width, height)));
    }

    [Fact]
    public void A_logo_has_at_most_one_megabyte()
    {
        Assert.Equal((CompanyRules.Png, null), CompanyRules.CheckLogo(Png(10, 10, CompanyLimits.LogoBytes)));
        Assert.Equal((null, CompanyRules.LogoSizeMessage), CompanyRules.CheckLogo(Png(10, 10, CompanyLimits.LogoBytes + 1)));
    }

    public static TheoryData<string, byte[]?> NoLogos => new()
    {
        { "nothing", null },
        { "empty", [] },
        { "svg", Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>") },
        { "svg after a mark", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><svg/>")] },
        { "html", Encoding.UTF8.GetBytes("<!DOCTYPE html><script>alert(1)</script>") },
        { "gif", [.. Encoding.ASCII.GetBytes("GIF89a"), 10, 0, 10, 0, .. new byte[40]] },
        { "webp", [.. Encoding.ASCII.GetBytes("RIFF"), 9, 0, 0, 0, .. Encoding.ASCII.GetBytes("WEBPVP8 "), .. new byte[40]] },
        { "the signature of a png alone", Png(10, 10)[..8] },
        { "a png cut before its size", Png(10, 10)[..23] },
        { "a png whose first part is another", [.. Png(10, 10)[..12], .. "tEXt"u8, .. Png(10, 10)[16..]] },
        { "a png without a width", Png(0, 10) },
        { "a png with a negative height", Png(10, -1) },
        { "the start of a jpeg alone", [0xFF, 0xD8, 0xFF] },
        { "a jpeg cut before its size", Jpeg(10, 10)[..27] },
        { "a jpeg without a frame", [0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 1, 2, 0xFF, 0xDA, 0, 2, 1, 2, 3, 0xFF, 0xD9] },
        { "a jpeg with a table where its frame should be", Jpeg(10, 10, 0xC4) },
        { "a jpeg without a height", Jpeg(10, 0) },
        { "a jpeg whose segment has no length", [0xFF, 0xD8, 0xFF, 0xE0, 0, 0, .. new byte[40]] },
        { "a jpeg with text between its segments", [0xFF, 0xD8, 0xFF, 0xE0, 0, 2, .. "<svg>"u8, .. Jpeg(10, 10)] },
    };

    [Theory]
    [MemberData(nameof(NoLogos))]
    public void Whatever_else_calls_itself_a_logo_is_refused(string what, byte[]? content)
    {
        Assert.NotEmpty(what);
        Assert.Equal((null, CompanyRules.LogoKindMessage), CompanyRules.CheckLogo(content));
    }

    [Fact]
    public void The_data_may_be_empty_but_for_the_name()
    {
        Assert.Null(CompanyRules.Check(new("Örnek Rulman")));
        Assert.Null(CompanyRules.Check(new("Örnek Rulman", "Sanayi Mah.\n1. Sokak", "0212 000 00 00", "satis@ornek.com", "www.ornek.com", "Merkez", "1234567890")));
        Assert.Null(CompanyRules.Check(new("Örnek", Website: "https://ornek.com/tr", TaxNumber: "12345678901")));
    }

    [Theory]
    [InlineData("name", null, null, null, null)]
    [InlineData("name", " ", null, null, null)]
    [InlineData("name", "Örnek\nRulman", null, null, null)]
    [InlineData("email", "Örnek", "satis", null, null)]
    [InlineData("email", "Örnek", "Ayşe <satis@ornek.com>", null, null)]
    [InlineData("website", "Örnek", null, "javascript:alert(1)", null)]
    [InlineData("website", "Örnek", null, "ornek", null)]
    [InlineData("website", "Örnek", null, "ftp://ornek.com", null)]
    [InlineData("taxNumber", "Örnek", null, null, "123")]
    [InlineData("taxNumber", "Örnek", null, null, "12345abcde")]
    public void What_is_wrong_is_said_at_its_box(string field, string? name, string? email, string? website, string? taxNumber) =>
        Assert.Equal(field, CompanyRules.Check(new(name, Email: email, Website: website, TaxNumber: taxNumber))?.Field);

    [Fact]
    public void Every_text_has_its_length() =>
        Assert.Equal(
            ["name", "address", "phone", "email", "website", "taxOffice"],
            new SaveCompanyRequest[]
            {
                new(new('a', 201)), new("Örnek", Address: new('a', 501)), new("Örnek", Phone: new('1', 51)), new("Örnek", Email: new string('a', 200) + "@ornek.com"),
                new("Örnek", Website: "ornek.com/" + new string('a', 200)), new("Örnek", TaxOffice: new('a', 101)),
            }.Select(r => CompanyRules.Check(r)?.Field));
}
