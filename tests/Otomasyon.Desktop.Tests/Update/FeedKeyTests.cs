using System.Security.Cryptography;
using System.Text;

using Otomasyon.Desktop.Update;

namespace Otomasyon.Desktop.Tests.Update;

public sealed class FeedKeyTests
{
    private static readonly byte[] Feed = Encoding.UTF8.GetBytes("""{"Assets":[]}""");

    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    private FeedKey Key => FeedKey.FromPem(_signer.ExportSubjectPublicKeyInfoPem());

    private byte[] Signature => _signer.SignData(Feed, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    [Fact]
    public void The_private_halfs_signature_is_taken() => Assert.True(Key.Signed(Feed, Signature));

    [Fact]
    public void One_changed_byte_of_the_feed_is_noticed()
    {
        var signature = Signature;
        for (var at = 0; at < Feed.Length; at++)
        {
            var changed = Feed.ToArray();
            changed[at] ^= 1;
            Assert.False(Key.Signed(changed, signature));
        }
    }

    [Fact]
    public void The_signature_of_another_key_is_not_taken()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.False(Key.Signed(Feed, other.SignData(Feed, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)));
    }

    /// <summary>What a server may send in its place: nothing, a page, the signature in another form, one that was cut off.</summary>
    [Fact]
    public void Something_that_is_no_signature_is_refused_and_throws_nothing()
    {
        Assert.False(Key.Signed(Feed, []));
        Assert.False(Key.Signed(Feed, "<!DOCTYPE html><title>Otomasyon</title>"u8.ToArray()));
        Assert.False(Key.Signed(Feed, _signer.SignData(Feed, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)));
        Assert.False(Key.Signed(Feed, Signature[..^1]));
        Assert.False(Key.Signed(Feed, [.. Signature, 0]));
    }

    [Fact]
    public void A_private_half_in_the_place_of_the_public_one_is_refused() =>
        Assert.Throws<CryptographicException>(() => FeedKey.FromPem(_signer.ExportPkcs8PrivateKeyPem()));

    /// <summary>It is made once, by the owner (deploy/masaustu-paket.sh --anahtar-olustur); until then the program is built without one.</summary>
    [Fact]
    public void The_program_carries_the_key_that_is_in_the_repository()
    {
        var file = Path.Combine(Repository.Root, "src", "Desktop", "Otomasyon.Desktop", "Update", "masaustu-imza.pub.pem");

        Assert.Equal(File.Exists(file), FeedKey.OfThisProgram() is not null);
    }
}
