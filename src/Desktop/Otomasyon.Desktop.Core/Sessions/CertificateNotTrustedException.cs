using System.Net.Security;

namespace Otomasyon.Desktop.Core.Sessions;

/// <summary>A server showed a certificate this computer does not trust, or not for the server's address. Nothing was sent to it.</summary>
internal sealed class CertificateNotTrustedException(SslPolicyErrors errors) : Exception($"The certificate of the server is not trusted: {errors}.");
