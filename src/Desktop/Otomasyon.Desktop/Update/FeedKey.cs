using System.IO;
using System.Security.Cryptography;

namespace Otomasyon.Desktop.Update;

/// <summary>
/// The public half of the key that signs what the server offers as an update (ADR 0035). The private half stays on the computer that publishes, so
/// somebody who takes over the server cannot put a program on the computers as an update. The setup is not covered: nothing checks it yet when it runs.
/// </summary>
internal sealed class FeedKey
{
    private const string Resource = "masaustu-imza.pub.pem";

    private readonly ECDsa _key = ECDsa.Create();

    private FeedKey()
    {
    }

    /// <summary>The key inside this program; null when it was built without one.</summary>
    public static FeedKey? OfThisProgram()
    {
        using var resource = typeof(FeedKey).Assembly.GetManifestResourceStream(Resource);
        if (resource is null)
        {
            return null;
        }

        using var reader = new StreamReader(resource);
        return FromPem(reader.ReadToEnd());
    }

    /// <summary>Takes nothing but a public half: a private one in its place would go out with every copy of the program.</summary>
    public static FeedKey FromPem(string pem)
    {
        var fields = PemEncoding.Find(pem);
        if (pem[fields.Label] != "PUBLIC KEY")
        {
            throw new CryptographicException($"Expected a PEM with a public key, found \"{pem[fields.Label]}\".");
        }

        var key = new FeedKey();
        key._key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(pem[fields.Base64Data]), out _);
        return key;
    }

    /// <summary>Whether the private half signed exactly these bytes, as <c>openssl dgst -sha256 -sign</c> does: ECDSA over SHA-256, written in DER.</summary>
    public bool Signed(byte[] feed, byte[] signature) => _key.VerifyData(feed, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
}
