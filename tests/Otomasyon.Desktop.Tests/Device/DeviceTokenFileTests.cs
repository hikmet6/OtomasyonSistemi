using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Device;
using Otomasyon.Desktop.Tests.Logging;

namespace Otomasyon.Desktop.Tests.Device;

public sealed class DeviceTokenFileTests : IDisposable
{
    private const string Token = "gizli-Jeton_0123456789.ğüşiöç";

    private static readonly Uri Server = new("https://sunucu.ornek/");

    private readonly TempFolder temp = new();
    private readonly RecordingLogger<DeviceTokenFile> logger = new();
    private readonly DeviceTokenFile file;

    public DeviceTokenFileTests() => file = new DeviceTokenFile(Path, logger);

    private string Path => temp.Of("cihaz.bin");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    [Fact]
    public void What_is_written_is_read_again_also_by_the_next_program()
    {
        file.Write(Server, "ilk");
        file.Write(Server, Token);

        Assert.Equal((Token, Token), (file.Read(Server), new DeviceTokenFile(Path, logger).Read(Server)));
        Assert.Equal(["cihaz.bin"], temp.Files());
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void Each_server_has_its_own()
    {
        var other = new Uri("https://sunucu.ornek:8443/");
        file.Write(Server, Token);

        Assert.Null(file.Read(other));
        file.Write(other, "baska");
        Assert.Equal((Token, "baska"), (file.Read(Server), file.Read(new Uri("https://SUNUCU.ornek:8443/"))));
    }

    /// <summary>Sealed by us, and not what we write now: a token without its server, for one.</summary>
    [Theory]
    [InlineData("gizli-jeton")]
    [InlineData("null")]
    public void Without_the_name_of_its_server_it_counts_as_none(string content)
    {
        file.Write(Server, Token);
        File.WriteAllBytes(Path, ProtectedData.Protect(Encoding.UTF8.GetBytes(content), "Otomasyon.Desktop.DeviceToken.v1"u8.ToArray(), DataProtectionScope.CurrentUser));

        Assert.Null(file.Read(Server));
        file.Write(Server, Token);
        Assert.Equal(Token, file.Read(Server));
    }

    [Fact]
    public void None_yet_is_no_matter_for_the_log()
    {
        Assert.Null(file.Read(Server));
        Assert.Null(new DeviceTokenFile(temp.Of("yok", "cihaz.bin"), logger).Read(Server));
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void The_file_does_not_show_the_token_and_opens_only_with_our_own_part_of_the_key()
    {
        file.Write(Server, Token);

        var content = File.ReadAllBytes(Path);
        Assert.Equal(-1, content.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Token)));
        Assert.Equal(-1, content.AsSpan().IndexOf(Encoding.Unicode.GetBytes(Token)));
        Assert.Throws<CryptographicException>(() => ProtectedData.Unprotect(content, null, DataProtectionScope.CurrentUser));
    }

    /// <summary>
    /// One byte after the other. Windows does not miss one that matters; a few it does not look at, and then the token is the right one. Never another.
    /// </summary>
    [Fact]
    public void With_one_changed_byte_it_counts_as_none_and_never_as_another()
    {
        file.Write(Server, Token);
        var whole = File.ReadAllBytes(Path);
        var none = 0;
        for (var i = 0; i < whole.Length; i++)
        {
            var changed = (byte[])whole.Clone();
            changed[i] ^= 1;
            File.WriteAllBytes(Path, changed);

            var read = file.Read(Server);

            Assert.True(read is null or Token, $"Byte {i}: \"{read}\"");
            none += read is null ? 1 : 0;
        }

        Assert.InRange(none, whole.Length * 9 / 10, whole.Length);
        Assert.Equal(none, logger.Entries.Count);
        AssertLoggedWithoutContent();
    }

    /// <summary>Bytes 24 to 39 name the key it was sealed with. Another user and another computer have others: so this is what a file brought over from there is.</summary>
    [Fact]
    public void Sealed_for_another_user_or_on_another_computer_it_counts_as_none()
    {
        file.Write(Server, Token);
        var content = File.ReadAllBytes(Path);
        Guid.NewGuid().TryWriteBytes(content.AsSpan(24, 16));
        File.WriteAllBytes(Path, content);

        Assert.Null(file.Read(Server));
        AssertLoggedWithoutContent();

        // NTE_BAD_KEY_STATE, the answer of Windows to a key it does not have; to a damaged file it gives another.
        Assert.Equal(unchecked((int)0x8009000B), Assert.Single(logger.Entries).Exception!.HResult);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void Cut_short_it_counts_as_none(int length)
    {
        file.Write(Server, Token);
        File.WriteAllBytes(Path, File.ReadAllBytes(Path)[..length]);

        Assert.Null(file.Read(Server));
        AssertLoggedWithoutContent();
    }

    /// <summary>A virus scanner or a backup. Were it taken for none, the computer would register itself anew and lose the token that is approved.</summary>
    [Fact]
    public async Task One_another_program_holds_is_waited_for_and_never_counts_as_none()
    {
        file.Write(Server, Token);
        Task<string?> reading;
        using (new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Throws<IOException>(() => file.Read(Server));

            reading = Task.Run(() => file.Read(Server), Ct);
            await Task.Delay(200, Ct);
        }

        Assert.Equal(Token, await reading);
        Assert.Empty(logger.Entries);
    }

    /// <summary>A folder in its place, for one: there it stays as long as nobody mends it, and until then the computer can at least be approved again.</summary>
    [Fact]
    public void One_that_cannot_be_opened_for_good_counts_as_none()
    {
        Directory.CreateDirectory(Path);

        Assert.Null(file.Read(Server));
        AssertLoggedWithoutContent();
    }

    [Fact]
    public async Task A_write_waits_for_a_program_that_has_the_old_one_open()
    {
        file.Write(Server, "eski");
        Task writing;
        using (new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            writing = Task.Run(() => file.Write(Server, Token), Ct);
            await Task.Delay(200, Ct);
        }

        await writing;
        Assert.Equal(Token, file.Read(Server));
        Assert.Equal(["cihaz.bin"], temp.Files());
    }

    [Fact]
    public void A_write_that_fails_says_so_and_leaves_the_old_one()
    {
        file.Write(Server, "eski");
        using (new FileStream(temp.Of("cihaz.bin.yeni"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Assert.Throws<IOException>(() => file.Write(Server, Token));
        }

        Assert.Equal("eski", file.Read(Server));
        file.Write(Server, Token);
        Assert.Equal(Token, file.Read(Server));
    }

    [Fact]
    public void Forgotten_it_is_gone_with_what_a_cut_write_left()
    {
        file.Write(Server, Token);
        File.WriteAllText(temp.Of("cihaz.bin.yeni"), "");

        file.Forget();
        file.Forget();

        Assert.Empty(temp.Files());
        Assert.Null(file.Read(Server));
    }

    [Fact]
    public void One_that_cannot_be_forgotten_says_so()
    {
        file.Write(Server, Token);
        using (new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Throws<IOException>(file.Forget);
        }

        Assert.Equal(Token, file.Read(Server));
    }

    private void AssertLoggedWithoutContent()
    {
        Assert.NotEmpty(logger.Entries);
        Assert.All(logger.Entries, entry =>
        {
            Assert.Equal(LogLevel.Warning, entry.Level);
            Assert.DoesNotContain("gizli", $"{entry.Message} {entry.Exception}", StringComparison.Ordinal);
        });
    }
}
