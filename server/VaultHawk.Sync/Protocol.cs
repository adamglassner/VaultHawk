namespace VaultHawk.Sync;

// Messages of the VaultHawk sync API (JSON, camelCase). See server/PROTOCOL.md.

public sealed record ServerInfo(string Name, string Version, bool OpenSignup, bool Syncing, int ProtocolVersion);

public sealed record DeviceInfo(string Name, string Platform, string AppVersion);

public sealed record PreloginRequest(string Username);
public sealed record PreloginResponse(string KdfSalt, int Iterations);

public sealed record RegisterRequest(
    string Username,
    string? InviteCode,
    string AuthSecret,
    string KdfSalt,
    int Iterations,
    string WrappedKey,
    string RecoveryAuthSecret,
    string RecoveryWrappedKey,
    DeviceInfo Device);

public sealed record LoginRequest(string Username, string AuthSecret, DeviceInfo Device);

/// <summary>Returned by register, login and recovery: a session token plus what the device needs to open the data key.</summary>
public sealed record SessionResponse(string Token, string Username, string WrappedKey, string KdfSalt, int Iterations, long LatestSeq);

public sealed record RecoveryStartRequest(string Username, string RecoveryAuthSecret);
public sealed record RecoveryStartResponse(string RecoveryWrappedKey);

public sealed record RecoveryFinishRequest(
    string Username,
    string RecoveryAuthSecret,
    string NewAuthSecret,
    string KdfSalt,
    int Iterations,
    string WrappedKey,
    DeviceInfo Device);

public sealed record ChangePasswordRequest(string CurrentAuthSecret, string NewAuthSecret, string KdfSalt, int Iterations, string WrappedKey);

public sealed record AccountResponse(string Username, DateTime CreatedAt, long Records, long FileBytes, List<DeviceSummary> Devices);
public sealed record DeviceSummary(string Id, string Name, string Platform, string AppVersion, DateTime LastSeen, bool IsThisDevice);

/// <summary>One record as stored on the server: identity, server sequence number, last change (UTC ms) and the sealed payload.</summary>
public sealed record Change(string Collection, string Id, long Seq, long Modified, bool Deleted, string? Payload);

public sealed record ChangesResponse(List<Change> Changes, long Latest, bool More);

public sealed record PushChange(string Collection, string Id, long Modified, bool Deleted, string? Payload);
public sealed record PushRequest(List<PushChange> Changes);

/// <summary>"ok" (stored, with its new seq) or "stale" (the server already has a newer version; pull it).</summary>
public sealed record PushResult(string Collection, string Id, string Status, long Seq);
public sealed record PushResponse(List<PushResult> Results, long Latest);

public sealed record ErrorResponse(string Error, string Message);

public static class Protocol
{
    public const int Version = 1;
    public const int MaxPushBatch = 500;
    public const int MaxPullBatch = 1000;
    public const long MaxFileBytes = 50L * 1024 * 1024;
    public const int MaxPayloadChars = 2_000_000;

    /// <summary>3–32 characters: lowercase letters, digits, dot, dash and underscore.</summary>
    public static string? NormalizeUsername(string? name)
    {
        string n = (name ?? "").Trim().ToLowerInvariant();
        if (n.Length is < 3 or > 32) return null;
        return n.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_') ? n : null;
    }

    /// <summary>Collection names: lowercase letters, digits and dashes, up to 40 characters.</summary>
    public static bool IsValidCollection(string? c) =>
        !string.IsNullOrEmpty(c) && c.Length <= 40 && c.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    /// <summary>Record ids and file names: letters, digits, dot, dash, underscore and slash; up to 200 characters.</summary>
    public static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 200 && !id.Contains("..") &&
        id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_' or '/');
}

// ----- Keys (for sharing and emergency access) -----

public sealed record SetKeysRequest(string PublicKey, string WrappedPrivateKey);
public sealed record KeysResponse(string? PublicKey, string? WrappedPrivateKey);
public sealed record UserKeyResponse(string Username, string PublicKey);

// ----- Shared collections -----

public sealed record ShareMember(string Username, string Role, DateTime AddedAt);
/// <summary>A shared collection as one member sees it. Roles: owner, manager (can add people), editor, viewer.</summary>
public sealed record ShareInfo(string Id, string Name, string Owner, string Role, string WrappedKey, long Seq, List<ShareMember> Members);
public sealed record CreateShareRequest(string Id, string Name, string WrappedKey);
public sealed record RenameShareRequest(string Name);
public sealed record AddMemberRequest(string Username, string Role, string WrappedKey);
public sealed record ChangeRoleRequest(string Role);
public sealed record ShareActivity(DateTime At, string? Username, string Detail);

// ----- Secure Send -----

/// <summary>Kind is "text" or "file". Name is sealed with the owner's data key (only the owner sees it).</summary>
public sealed record CreateSendRequest(string Id, string Name, string Kind, string Payload, DateTime ExpiresAt, int? MaxViews, string? AccessSecret, long FileSize);
public sealed record SendSummary(string Id, string Name, string Kind, DateTime CreatedAt, DateTime ExpiresAt, int? MaxViews, int Views, bool HasPassword, bool Expired, long FileSize);
public sealed record OpenSendRequest(string? AccessSecret);
public sealed record OpenSendResponse(string Kind, string Payload, long FileSize, DateTime ExpiresAt, int ViewsLeft);

// ----- Emergency access -----

/// <summary>Status: invited → accepted → confirmed → requested → approved (or back to confirmed when rejected).
/// "Available" means the trusted person can open the vault: approved, or requested and the wait is over.</summary>
public sealed record EmergencyGrant(string Id, string Grantor, string Grantee, string Access, int WaitDays, string Status, DateTime CreatedAt,
    DateTime? RequestedAt, DateTime? AvailableAt, bool Available, string? GranteePublicKey);
public sealed record EmergencyList(List<EmergencyGrant> Trusted, List<EmergencyGrant> TrustedBy);
public sealed record CreateEmergencyRequest(string Grantee, string Access, int WaitDays);
public sealed record ConfirmEmergencyRequest(string WrappedKey);
public sealed record EmergencyVaultResponse(string Grantor, string WrappedKey, List<Change> Changes);
public sealed record TakeoverRequest(string NewAuthSecret, string KdfSalt, int Iterations, string WrappedKey);

public static class Roles
{
    public static readonly string[] All = ["owner", "manager", "editor", "viewer"];
    public static bool CanEdit(string role) => role is "owner" or "manager" or "editor";
    public static bool CanManage(string role) => role is "owner" or "manager";
}
