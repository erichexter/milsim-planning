using System.Security.Cryptography;
using System.Text;

namespace MilsimPlanning.Api.Infrastructure;

/// <summary>
/// A token that is handed to one person and stored only as a hash.
///
/// <para>The one place a token is made and the one place it becomes a hash. Both sides of a
/// comparison call this, so they cannot disagree about case or encoding, which is the quiet way a
/// lookup stops matching. A claim link (#1000) and a co-leader invite (#1010) are both this.</para>
///
/// <para><b>Never store the token itself.</b> Anyone holding it can act as the person it was sent
/// to, so it is a password: a database copy, a backup, or a support query that prints a row would
/// hand it away.</para>
/// </summary>
public static class TokenCredential
{
    /// <summary>32 bytes from the cryptographic generator, base64url, safe in a link.</summary>
    public static string New() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>SHA-256, hex, upper case.</summary>
    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
