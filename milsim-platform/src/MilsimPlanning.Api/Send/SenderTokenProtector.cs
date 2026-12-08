using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using MilsimPlanning.Api.Auth;

namespace MilsimPlanning.Api.Send;

/// <summary>How the Data Protection key ring is kept (set in Program.cs).</summary>
public sealed record SenderTokenKeys(bool Persistent, bool RequirePersistent, string? Path = null)
{
    /// <summary>
    /// What the health check reports for the key folder (#1267). "ok" when the ring is kept in a folder this
    /// process can write; "notPersisted" when the deployment requires a folder and has none; "notWritable"
    /// when the folder is set but cannot be written (a volume owned by the host user, not by uid 1654);
    /// "memory" when no folder is set and none is required (development).
    /// The folder is WRITTEN to, as the uploads folder is: sealing would otherwise fail with a 500 on the
    /// first send, after the release went green.
    /// </summary>
    public string Probe()
    {
        if (!Persistent) return RequirePersistent ? "notPersisted" : "memory";
        string probe = System.IO.Path.Combine(Path!, $".probe-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path!);
            File.WriteAllBytes(probe, [1]);
            return "ok";
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return "notWritable";
        }
        finally
        {
            try { File.Delete(probe); } catch { /* best effort */ }
        }
    }
}

/// <summary>
/// Seals and opens a sender's Tracking token (#1049) with ASP.NET Data Protection.
///
/// <para><b>THE PURPOSE CARRIES THE PLAN AND THE SENDER.</b> Data Protection derives a different key for
/// each purpose, so ciphertext made for one plan and sender does not open for another. A database row
/// copied onto another plan's row, or moved to another account, is just noise.</para>
///
/// <para><b>THE KEYS MUST OUTLIVE THE CONTAINER.</b> If the key ring were in memory, every restart would
/// make every stored token unreadable, and the scheduled sends would fail with nobody watching. So
/// <c>DataProtection:KeysPath</c> names a folder outside the repo and outside the image's own layer.
/// Where the setting is required (Production) and the ring is not persisted, sealing REFUSES with a clear
/// error, instead of quietly storing a token that a restart will lose. The key ring is a secret, and
/// belongs in a backup that is NOT the one holding the database.</para>
/// </summary>
public sealed class SenderTokenProtector(IDataProtectionProvider provider, SenderTokenKeys keys)
{
    private const string Root = "MilsimPlanning.Send.SenderToken.v1";

    private IDataProtector For(Guid planId, Guid accountId) =>
        provider.CreateProtector(Root, $"plan:{planId:D}", $"account:{accountId:D}");

    /// <summary>Seals <paramref name="token"/> for this plan and sender.</summary>
    public string Seal(Guid planId, Guid accountId, TrackingToken token)
    {
        EnsureReady();
        return For(planId, accountId).Protect(token.Bearer);
    }

    /// <summary>The token, or null when it does not open (the key ring changed, or the row is not this plan's or sender's).</summary>
    public TrackingToken? Open(Guid planId, Guid accountId, string cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return null;
        try
        {
            return new TrackingToken(For(planId, accountId).Unprotect(cipher));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private const string JoinRoot = "MilsimPlanning.Send.JoinLink.v1";

    /// <summary>
    /// Seals the walk-up join link (it carries the code) for one send job on one plan. A different root
    /// from the token's, so a sealed token never opens as a link or the other way round.
    /// </summary>
    public string SealJoinLink(Guid planId, Guid jobId, string joinUrl)
    {
        EnsureReady();
        return provider.CreateProtector(JoinRoot, $"plan:{planId:D}", $"job:{jobId:D}").Protect(joinUrl);
    }

    /// <summary>The join link, or null when it does not open (the key ring changed, or the row is not this plan's or job's).</summary>
    public string? OpenJoinLink(Guid planId, Guid jobId, string? cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return null;
        try { return provider.CreateProtector(JoinRoot, $"plan:{planId:D}", $"job:{jobId:D}").Unprotect(cipher); }
        catch (CryptographicException) { return null; }
    }

    /// <summary>Refuses to seal when the keys would not survive a restart and the deployment says they must.</summary>
    public void EnsureReady()
    {
        if (keys.RequirePersistent && !keys.Persistent)
            throw new ApiProblemException(503, "keysNotPersisted",
                "BLUFOR cannot keep the send token safely yet: the server has no place to keep its encryption keys. Tell whoever runs the server.");
    }
}
