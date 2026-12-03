namespace ValuePulse.Backend.Models.DB;

/// <summary>
/// A person's authenticator app (TOTP, RFC 6238): the shared secret (encrypted with ASP.NET Data Protection),
/// whether setup was confirmed with a first code, hashed one-time recovery codes, and the brute-force lock.
/// </summary>
public class UserMfaDB
{
    public long UserId { get; set; }
    public long CompanyId { get; set; }
    /// <summary>Base32 secret, protected ("ValuePulse.Mfa.v1"). Never returned after setup.</summary>
    public string Secret { get; set; } = "";
    /// <summary>null while setup is pending (the person scanned but hasn't entered a code yet).</summary>
    public DateTime? ConfirmedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>The last 30-second step accepted, so a code can't be replayed.</summary>
    public long LastStep { get; set; }
    /// <summary>SHA-256 of each unused recovery code.</summary>
    public List<string> RecoveryHashes { get; set; } = new();
    public int Failures { get; set; }
    public DateTime? LockedUntil { get; set; }
    /// <summary>Changes on every (re)enrolment and reset: sessions verified under an older stamp lose their MFA mark.</summary>
    public string Stamp { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime? LastUsedAt { get; set; }
}

/// <summary>ASP.NET Data Protection key ring, shared by every API instance and kept across restarts.</summary>
public class DataProtectionKeyDB
{
    public int Id { get; set; }
    public string? FriendlyName { get; set; }
    public string Xml { get; set; } = "";
}
