using System.Security.Cryptography;
using System.Text;

namespace MilsimPlanning.Api.Data.Entities;

/// <summary>
/// The claim token for a place to claim (#1000).
///
/// <para><b>Only the hash is ever stored.</b> Anyone holding the token can take that place on the
/// roster, so it is a credential. A stored token is a stored password: a database copy, a backup on
/// the NAS, or a support query that prints a row would hand somebody else's place away. The token is
/// shown once, when the place is made, and never again.</para>
/// </summary>
public static class EventPlayerClaim
{
    /// <summary>
    /// How long a claim link lives. A roster link that never expires is a roster link that leaks:
    /// it is pasted into a group chat and stays there long after the event.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(60);

    /// <summary>
    /// A new token. 32 bytes from the cryptographic generator, base64url, so it is safe in a link
    /// and cannot be guessed from another one.
    /// </summary>
    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>
    /// The one place a token becomes a hash. The writer and the reader both call this, so they
    /// cannot disagree about case or encoding, which is the quiet way a lookup stops matching.
    /// </summary>
    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
