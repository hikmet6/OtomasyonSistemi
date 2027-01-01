using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Device;
using Otomasyon.Desktop.Tests.Logging;

namespace Otomasyon.Desktop.Tests.Device;

public sealed class DeviceTokenFileTests : IDisposable
{
    private const string Token = "gizli-Jeton_0123456789.ğüşiöç";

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
        file.Write("ilk");
        file.Write(Token);

        Assert.Equal((Token, Token), (file.Read(), new DeviceTokenFile(Path, logger).Read()));
        Assert.Equal(["cihaz.bin"], temp.Files());
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void None_yet_is_no_matter_for_the_log()
    {
        Assert.Null(file.Read());
        Assert.Null(new DeviceTokenFile(temp.Of("yok", "cihaz.bin"), logger).Read());
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public void The_file_does_not_show_the_token_and_opens_only_with_our_own_part_of_the_key()
    {
        file.Write(Token);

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
        file.Write(Token);
        var whole = File.ReadAllBytes(Path);
        var none = 0;
        for (var i = 0; i < whole.Length; i++)
        {
            var changed = (byte[])whole.Clone();
            changed[i] ^= 1;
            File.WriteAllBytes(Path, changed);

            var read = file.Read();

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
        file.Write(Token);
        var content = File.ReadAllBytes(Path);
        Guid.NewGuid().TryWriteBytes(content.AsSpan(24, 16));
        File.WriteAllBytes(Path, content);

        Assert.Null(file.Read());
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
        file.Write(Token);
        File.WriteAllBytes(Path, File.ReadAllBytes(Path)[..length]);

        Assert.Null(file.Read());
        AssertLoggedWithoutContent();
    }

    /// <summary>A virus scanner or a backup. Were it taken for none, the computer would register itself anew and lose the token that is approved.</summary>
    [Fact]
    public async Task One_another_program_holds_is_waited_for_and_never_counts_as_none()
    {
        file.Write(Token);
        Task<string?> reading;
        using (new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Throws<IOException>(file.Read);

            reading = Task.Run(file.Read, Ct);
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

        Assert.Null(file.Read());
        AssertLoggedWithoutContent();
    }

    [Fact]
    public async Task A_write_waits_for_a_program_that_has_the_old_one_open()
    {
        file.Write("eski");
        Task writing;
        using (new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            writing = Task.Run(() => file.Write(Token), Ct);
            await Task.Delay(200, Ct);
        }

        await writing;
        Assert.Equal(Token, file.Read());
        Assert.Equal(["cihaz.bin"], temp.Files());
    }

    [Fact]
    public void A_write_that_fails_says_so_and_leaves_the_old_one()
    {
        file.Write("eski");
        using (new FileStream(temp.Of("cihaz.bin.yeni"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Assert.Throws<IOException>(() => file.Write(Token));
        }

        Assert.Equal("eski", file.Read());
        file.Write(Token);
        Assert.Equal(Token, file.Read());
    }

    [Fact]
    public void Forgotten_it_is_gone_with_what_a_cut_write_left()
    {
        file.Write(Token);
        File.WriteAllText(temp.Of("cihaz.bin.yeni"), "");

        file.Forget();
        file.Forget();

        Assert.Empty(temp.Files());
        Assert.Null(file.Read());
    }

    [Fact]
    public void One_that_cannot_be_forgotten_says_so()
    {
        file.Write(Token);
        using (new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Throws<IOException>(file.Forget);
        }

        Assert.Equal(Token, file.Read());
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
