using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using VaultHawk.Sync;

namespace VaultHawk.Server;

/// <summary>
/// Everything that involves more than one account: key pairs, shared collections, Secure Send and emergency access.
/// The server only stores sealed data: share keys sealed to each member's public key, records sealed with the share
/// key, sends sealed with a key that's only in the link, and a vault key sealed to the trusted person.
/// </summary>
public sealed class Sharing(Db db, ServerConfig config, ActivityLog activity)
{
    private static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();

    private static void RequireBox(string? value, string field)
    {
        if (string.IsNullOrEmpty(value) || !value.StartsWith("b1.") || value.Length > 4000) throw new ApiProblem(400, "bad_request", $"Missing or invalid {field}.");
    }

    private static long UserId(SqliteConnection c, string username, SqliteTransaction? tx = null)
    {
        string? name = Protocol.NormalizeUsername(username);
        var id = name == null ? null : Db.Scalar(c, "SELECT id FROM users WHERE username = $name AND disabled = 0", new { name }, tx);
        return id is long l ? l : throw new ApiProblem(404, "no_such_user", $"There's no account called \"{username}\" on this server.");
    }

    // ===== Keys =====

    public KeysResponse GetKeys(SessionUser who)
    {
        using var c = db.Open();
        return Db.Query(c, "SELECT public_key, wrapped_private_key FROM users WHERE id = $id",
            r => new KeysResponse(r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)), new { id = who.UserId })[0];
    }

    public void SetKeys(SessionUser who, SetKeysRequest r)
    {
        try
        {
            var spki = Convert.FromBase64String(r.PublicKey ?? "");
            using var ec = ECDiffieHellman.Create();
            ec.ImportSubjectPublicKeyInfo(spki, out _);
            if (ec.KeySize != 256) throw new FormatException();
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { throw new ApiProblem(400, "bad_request", "Missing or invalid publicKey."); }
        if (string.IsNullOrEmpty(r.WrappedPrivateKey) || !r.WrappedPrivateKey.StartsWith("v1.") || r.WrappedPrivateKey.Length > 2000)
            throw new ApiProblem(400, "bad_request", "Missing or invalid wrappedPrivateKey.");
        using var c = db.Open();
        // Keys are set once: replacing them would lock the account out of everything shared with it.
        if (Db.Scalar(c, "SELECT public_key FROM users WHERE id = $id", new { id = who.UserId }) is string)
            throw new ApiProblem(409, "keys_exist", "This account already has its keys.");
        Db.Exec(c, "UPDATE users SET public_key = $pk, wrapped_private_key = $wpk WHERE id = $id", new { pk = r.PublicKey, wpk = r.WrappedPrivateKey, id = who.UserId });
    }

    public UserKeyResponse UserKey(string username)
    {
        using var c = db.Open();
        long id = UserId(c, username);
        var row = Db.Query(c, "SELECT username, public_key FROM users WHERE id = $id", r => (Name: r.GetString(0), Key: r.IsDBNull(1) ? null : r.GetString(1)), new { id })[0];
        if (row.Key == null) throw new ApiProblem(404, "no_keys", $"{row.Name} needs to sign in to VaultHawk once (version 0.5 or later) before you can share with them.");
        return new UserKeyResponse(row.Name, row.Key);
    }

    // ===== Shared collections =====

    private string Role(SqliteConnection c, string shareId, long userId, SqliteTransaction? tx = null) =>
        Db.Scalar(c, "SELECT role FROM share_members WHERE share_id = $shareId AND user_id = $userId", new { shareId, userId }, tx) as string
        ?? throw new ApiProblem(404, "not_found", "You're not in that shared collection (anymore).");

    private static void Log(SqliteConnection c, string shareId, string? user, string detail, SqliteTransaction? tx = null) =>
        Db.Exec(c, "INSERT INTO share_activity(share_id, at, username, detail) VALUES($shareId, $now, $user, $detail)", new { shareId, now = Db.Now(), user, detail }, tx);

    public List<ShareInfo> Shares(SessionUser who)
    {
        using var c = db.Open();
        var shares = Db.Query(c, """
            SELECT s.id, s.name, o.username, m.role, m.wrapped_key, s.seq
            FROM share_members m JOIN shares s ON s.id = m.share_id JOIN users o ON o.id = s.owner_id
            WHERE m.user_id = $uid ORDER BY s.name
            """, r => (Id: r.GetString(0), Name: r.GetString(1), Owner: r.GetString(2), Role: r.GetString(3), Key: r.GetString(4), Seq: r.GetInt64(5)), new { uid = who.UserId });
        return shares.Select(s => new ShareInfo(s.Id, s.Name, s.Owner, s.Role, s.Key, s.Seq, Members(c, s.Id))).ToList();
    }

    private static List<ShareMember> Members(SqliteConnection c, string shareId) => Db.Query(c, """
        SELECT u.username, m.role, m.added_at FROM share_members m JOIN users u ON u.id = m.user_id WHERE m.share_id = $shareId
        ORDER BY CASE m.role WHEN 'owner' THEN 0 WHEN 'manager' THEN 1 WHEN 'editor' THEN 2 ELSE 3 END, u.username
        """, r => new ShareMember(r.GetString(0), r.GetString(1), Db.Date(r, 2)!.Value), new { shareId });

    public ShareInfo CreateShare(SessionUser who, CreateShareRequest r)
    {
        if (!Protocol.IsValidId(r.Id) || r.Id.Length > 64) throw new ApiProblem(400, "bad_request", "Invalid id.");
        string name = (r.Name ?? "").Trim();
        if (name.Length is 0 or > 60) throw new ApiProblem(400, "bad_request", "Give the collection a name (up to 60 characters).");
        RequireBox(r.WrappedKey, "wrappedKey");
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        if (Db.Scalar(c, "SELECT 1 FROM shares WHERE id = $id", new { id = r.Id }, tx) != null) throw new ApiProblem(409, "exists", "That collection already exists.");
        Db.Exec(c, "INSERT INTO shares(id, name, owner_id, created_at) VALUES($id, $name, $uid, $now)", new { id = r.Id, name, uid = who.UserId, now = Db.Now() }, tx);
        Db.Exec(c, "INSERT INTO share_members(share_id, user_id, role, wrapped_key, added_at) VALUES($id, $uid, 'owner', $key, $now)", new { id = r.Id, uid = who.UserId, key = r.WrappedKey, now = Db.Now() }, tx);
        Log(c, r.Id, who.Username, $"Made the collection \"{name}\"", tx);
        tx.Commit();
        activity.Add("share", who.Username, $"Made a shared collection");
        return Shares(who).First(s => s.Id == r.Id);
    }

    public void RenameShare(SessionUser who, string shareId, RenameShareRequest r)
    {
        string name = (r.Name ?? "").Trim();
        if (name.Length is 0 or > 60) throw new ApiProblem(400, "bad_request", "Give the collection a name (up to 60 characters).");
        using var c = db.Open();
        if (!Roles.CanManage(Role(c, shareId, who.UserId))) throw new ApiProblem(403, "forbidden", "Only the owner or a manager can rename it.");
        Db.Exec(c, "UPDATE shares SET name = $name WHERE id = $shareId", new { name, shareId });
        Log(c, shareId, who.Username, $"Renamed it to \"{name}\"");
    }

    public void DeleteShare(SessionUser who, string shareId)
    {
        using var c = db.Open();
        if (Role(c, shareId, who.UserId) != "owner") throw new ApiProblem(403, "forbidden", "Only the owner can delete the collection.");
        Db.Exec(c, "DELETE FROM shares WHERE id = $shareId", new { shareId });
    }

    public void AddMember(SessionUser who, string shareId, AddMemberRequest r)
    {
        if (!Roles.All.Contains(r.Role) || r.Role == "owner") throw new ApiProblem(400, "bad_request", "Role must be manager, editor or viewer.");
        RequireBox(r.WrappedKey, "wrappedKey");
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        if (!Roles.CanManage(Role(c, shareId, who.UserId, tx))) throw new ApiProblem(403, "forbidden", "Only the owner or a manager can add people.");
        long uid = UserId(c, r.Username, tx);
        if (Db.Scalar(c, "SELECT 1 FROM share_members WHERE share_id = $shareId AND user_id = $uid", new { shareId, uid }, tx) != null)
            throw new ApiProblem(409, "exists", $"{r.Username} is already in this collection.");
        Db.Exec(c, "INSERT INTO share_members(share_id, user_id, role, wrapped_key, added_at) VALUES($shareId, $uid, $role, $key, $now)",
            new { shareId, uid, role = r.Role, key = r.WrappedKey, now = Db.Now() }, tx);
        Log(c, shareId, who.Username, $"Added {Protocol.NormalizeUsername(r.Username)} as {r.Role}", tx);
        tx.Commit();
    }

    public void ChangeRole(SessionUser who, string shareId, string username, ChangeRoleRequest r)
    {
        if (!Roles.All.Contains(r.Role) || r.Role == "owner") throw new ApiProblem(400, "bad_request", "Role must be manager, editor or viewer.");
        using var c = db.Open();
        if (!Roles.CanManage(Role(c, shareId, who.UserId))) throw new ApiProblem(403, "forbidden", "Only the owner or a manager can change roles.");
        long uid = UserId(c, username);
        if (Role(c, shareId, uid) == "owner") throw new ApiProblem(400, "bad_request", "The owner's role can't be changed.");
        Db.Exec(c, "UPDATE share_members SET role = $role WHERE share_id = $shareId AND user_id = $uid", new { role = r.Role, shareId, uid });
        Log(c, shareId, who.Username, $"Made {Protocol.NormalizeUsername(username)} {r.Role}");
    }

    /// <summary>Removes someone (owner/manager), or yourself (leaving). The owner can't leave; they delete instead.</summary>
    public void RemoveMember(SessionUser who, string shareId, string username)
    {
        using var c = db.Open();
        string myRole = Role(c, shareId, who.UserId);
        long uid = UserId(c, username);
        bool self = uid == who.UserId;
        if (!self && !Roles.CanManage(myRole)) throw new ApiProblem(403, "forbidden", "Only the owner or a manager can remove people.");
        if (Role(c, shareId, uid) == "owner") throw new ApiProblem(400, "bad_request", self ? "You own this collection. Delete it instead of leaving." : "The owner can't be removed.");
        Db.Exec(c, "DELETE FROM share_members WHERE share_id = $shareId AND user_id = $uid", new { shareId, uid });
        Log(c, shareId, who.Username, self ? "Left the collection" : $"Removed {Protocol.NormalizeUsername(username)}");
    }

    public ChangesResponse ShareChanges(SessionUser who, string shareId, long since)
    {
        using var c = db.Open();
        Role(c, shareId, who.UserId);
        var list = Db.Query(c, """
            SELECT 'items', id, seq, modified, deleted, payload FROM share_records
            WHERE share_id = $shareId AND seq > $since ORDER BY seq LIMIT $limit
            """, r => new Change(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4) != 0, r.IsDBNull(5) ? null : r.GetString(5)),
            new { shareId, since, limit = Protocol.MaxPullBatch + 1 });
        bool more = list.Count > Protocol.MaxPullBatch;
        if (more) list.RemoveAt(list.Count - 1);
        long latest = (long)Db.Scalar(c, "SELECT seq FROM shares WHERE id = $shareId", new { shareId })!;
        return new ChangesResponse(list, latest, more);
    }

    public PushResponse SharePush(SessionUser who, string shareId, PushRequest request)
    {
        if (request.Changes == null || request.Changes.Count == 0) return new PushResponse([], 0);
        if (request.Changes.Count > Protocol.MaxPushBatch) throw new ApiProblem(400, "too_many", $"Send at most {Protocol.MaxPushBatch} changes at a time.");
        foreach (var ch in request.Changes)
        {
            if (!Protocol.IsValidId(ch.Id)) throw new ApiProblem(400, "bad_request", "Invalid id.");
            if (!ch.Deleted && (ch.Payload == null || !ch.Payload.StartsWith("v1.") || ch.Payload.Length > Protocol.MaxPayloadChars))
                throw new ApiProblem(400, "bad_request", $"Invalid payload for {ch.Id}.");
        }
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        if (!Roles.CanEdit(Role(c, shareId, who.UserId, tx))) throw new ApiProblem(403, "read_only", "You can only view this shared collection.");
        long seq = (long)Db.Scalar(c, "SELECT seq FROM shares WHERE id = $shareId", new { shareId }, tx)!;
        var results = new List<PushResult>();
        int added = 0, changed = 0, deleted = 0;
        foreach (var ch in request.Changes)
        {
            var existing = Db.Query(c, "SELECT modified, seq, deleted FROM share_records WHERE share_id = $shareId AND id = $id",
                r => (Modified: r.GetInt64(0), Seq: r.GetInt64(1), Deleted: r.GetInt64(2) != 0), new { shareId, id = ch.Id }, tx);
            if (existing.Count > 0 && existing[0].Modified > ch.Modified)
            {
                results.Add(new PushResult("items", ch.Id, "stale", existing[0].Seq));
                continue;
            }
            seq++;
            Db.Exec(c, """
                INSERT INTO share_records(share_id, id, seq, modified, deleted, payload, edited_by) VALUES($shareId, $id, $seq, $modified, $deleted, $payload, $by)
                ON CONFLICT(share_id, id) DO UPDATE SET seq = excluded.seq, modified = excluded.modified, deleted = excluded.deleted, payload = excluded.payload, edited_by = excluded.edited_by
                """, new { shareId, id = ch.Id, seq, modified = ch.Modified, deleted = ch.Deleted ? 1 : 0, payload = ch.Deleted ? null : ch.Payload, by = who.Username }, tx);
            if (ch.Deleted) deleted++; else if (existing.Count == 0 || existing[0].Deleted) added++; else changed++;
            results.Add(new PushResult("items", ch.Id, "ok", seq));
        }
        Db.Exec(c, "UPDATE shares SET seq = $seq WHERE id = $shareId", new { seq, shareId }, tx);
        var parts = new List<string>();
        if (added > 0) parts.Add($"added {added} item{(added == 1 ? "" : "s")}");
        if (changed > 0) parts.Add($"changed {changed}");
        if (deleted > 0) parts.Add($"removed {deleted}");
        if (parts.Count > 0) Log(c, shareId, who.Username, char.ToUpperInvariant(string.Join(", ", parts)[0]) + string.Join(", ", parts)[1..], tx);
        tx.Commit();
        return new PushResponse(results, seq);
    }

    public List<ShareActivity> ShareLog(SessionUser who, string shareId)
    {
        using var c = db.Open();
        Role(c, shareId, who.UserId);
        return Db.Query(c, "SELECT at, username, detail FROM share_activity WHERE share_id = $shareId ORDER BY id DESC LIMIT 200",
            r => new ShareActivity(Db.Date(r, 0)!.Value, r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2)), new { shareId });
    }

    // ===== Secure Send =====

    private string SendFile(string id) => Path.Combine(config.DataFolder, "sends", id);

    public List<SendSummary> Sends(SessionUser who)
    {
        CleanUpSends();
        using var c = db.Open();
        return Db.Query(c, "SELECT id, name, kind, created_at, expires_at, max_views, views, pass_hash IS NOT NULL, file_size FROM sends WHERE user_id = $uid ORDER BY created_at DESC",
            r =>
            {
                var expires = Db.Date(r, 4)!.Value;
                int? max = r.IsDBNull(5) ? null : r.GetInt32(5);
                int views = r.GetInt32(6);
                return new SendSummary(r.GetString(0), r.GetString(1), r.GetString(2), Db.Date(r, 3)!.Value, expires, max, views, r.GetInt64(7) != 0,
                    expires < DateTime.UtcNow || (max is int m && views >= m), r.GetInt64(8));
            }, new { uid = who.UserId });
    }

    public void CreateSend(SessionUser who, CreateSendRequest r)
    {
        if (!Protocol.IsValidId(r.Id) || r.Id.Length is < 16 or > 64 || r.Id.Contains('/')) throw new ApiProblem(400, "bad_request", "Invalid id.");
        if (r.Kind is not ("text" or "file")) throw new ApiProblem(400, "bad_request", "Kind must be text or file.");
        if (string.IsNullOrEmpty(r.Payload) || !r.Payload.StartsWith("v1.") || r.Payload.Length > 200_000) throw new ApiProblem(400, "bad_request", "Missing or invalid payload.");
        if (string.IsNullOrEmpty(r.Name) || !r.Name.StartsWith("v1.") || r.Name.Length > 2000) throw new ApiProblem(400, "bad_request", "Missing or invalid name.");
        var expires = r.ExpiresAt.ToUniversalTime();
        if (expires < DateTime.UtcNow || expires > DateTime.UtcNow.AddDays(31)) throw new ApiProblem(400, "bad_request", "Sends can last up to 31 days.");
        if (r.MaxViews is < 1 or > 1000) throw new ApiProblem(400, "bad_request", "Views can be 1 to 1,000.");
        byte[]? hash = null, salt = null;
        if (r.AccessSecret != null)
        {
            byte[] secret;
            try { secret = Convert.FromBase64String(r.AccessSecret); } catch (FormatException) { throw new ApiProblem(400, "bad_request", "Invalid accessSecret."); }
            if (secret.Length != 32) throw new ApiProblem(400, "bad_request", "Invalid accessSecret.");
            salt = RandomNumberGenerator.GetBytes(16);
            hash = Secrets.HashSecret(secret, salt);
        }
        using var c = db.Open();
        Db.Exec(c, """
            INSERT INTO sends(id, user_id, name, kind, payload, file_size, created_at, expires_at, max_views, pass_hash, pass_salt)
            VALUES($id, $uid, $name, $kind, $payload, $size, $now, $exp, $max, $hash, $salt)
            """, new { id = r.Id, uid = who.UserId, name = r.Name, kind = r.Kind, payload = r.Payload, size = r.FileSize, now = Db.Now(), exp = expires.ToString("O"), max = r.MaxViews, hash, salt });
        activity.Add("send", who.Username, r.Kind == "file" ? "Made a Secure Send with a file" : "Made a Secure Send");
    }

    public async Task SaveSendFile(SessionUser who, string id, Stream body, CancellationToken ct)
    {
        using (var c = db.Open())
        {
            if (Db.Scalar(c, "SELECT kind FROM sends WHERE id = $id AND user_id = $uid", new { id, uid = who.UserId }) as string != "file")
                throw new ApiProblem(404, "not_found", "No such send.");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(SendFile(id))!);
        string temp = SendFile(id) + ".upload";
        long size = 0;
        await using (var file = File.Create(temp))
        {
            var buffer = new byte[81920];
            int n;
            while ((n = await body.ReadAsync(buffer, ct)) > 0)
            {
                size += n;
                if (size > Protocol.MaxFileBytes) { file.Close(); File.Delete(temp); throw new ApiProblem(413, "too_large", $"Files can be up to {Protocol.MaxFileBytes / 1024 / 1024} MB."); }
                await file.WriteAsync(buffer.AsMemory(0, n), ct);
            }
        }
        File.Move(temp, SendFile(id), overwrite: true);
    }

    public void DeleteSend(SessionUser who, string id)
    {
        using var c = db.Open();
        if (Db.Exec(c, "DELETE FROM sends WHERE id = $id AND user_id = $uid", new { id, uid = who.UserId }) == 0) throw new ApiProblem(404, "not_found", "No such send.");
        try { File.Delete(SendFile(id)); } catch (IOException) { }
    }

    private (string Kind, string Payload, long Size, DateTime Expires, int? Max, int Views) CheckSendAccess(SqliteConnection c, string id, string? accessSecret)
    {
        var rows = Db.Query(c, "SELECT kind, payload, file_size, expires_at, max_views, views, pass_hash, pass_salt FROM sends WHERE id = $id",
            r => (Kind: r.GetString(0), Payload: r.GetString(1), Size: r.GetInt64(2), Expires: Db.Date(r, 3)!.Value, Max: r.IsDBNull(4) ? (int?)null : r.GetInt32(4),
                Views: r.GetInt32(5), Hash: r.IsDBNull(6) ? null : (byte[])r[6], Salt: r.IsDBNull(7) ? null : (byte[])r[7]), new { id });
        if (rows.Count == 0) throw new ApiProblem(404, "not_found", "This send doesn't exist, or it was deleted.");
        var s = rows[0];
        if (s.Expires < DateTime.UtcNow || (s.Max is int m && s.Views >= m)) throw new ApiProblem(410, "expired", "This send has expired.");
        if (s.Hash != null)
        {
            if (string.IsNullOrEmpty(accessSecret)) throw new ApiProblem(401, "password_required", "This send is protected with a password.");
            byte[] secret;
            try { secret = Convert.FromBase64String(accessSecret); } catch (FormatException) { throw new ApiProblem(401, "bad_password", "That password isn't right."); }
            if (!Secrets.Equal(Secrets.HashSecret(secret, s.Salt!), s.Hash)) throw new ApiProblem(401, "bad_password", "That password isn't right.");
        }
        return (s.Kind, s.Payload, s.Size, s.Expires, s.Max, s.Views);
    }

    /// <summary>Opening a send (public, no account): counts a view and returns the sealed contents.</summary>
    public OpenSendResponse OpenSend(string id, string? accessSecret)
    {
        using var c = db.Open();
        var s = CheckSendAccess(c, id, accessSecret);
        Db.Exec(c, "UPDATE sends SET views = views + 1 WHERE id = $id", new { id });
        return new OpenSendResponse(s.Kind, s.Payload, s.Size, s.Expires, s.Max is int m ? Math.Max(0, m - s.Views - 1) : -1);
    }

    /// <summary>The sealed file of a send. Allowed for a few minutes after the last view was counted, so opening and
    /// downloading count as one view.</summary>
    public string SendFilePath(string id, string? accessSecret)
    {
        using var c = db.Open();
        var rows = Db.Query(c, "SELECT kind, expires_at, pass_hash, pass_salt FROM sends WHERE id = $id",
            r => (Kind: r.GetString(0), Expires: Db.Date(r, 1)!.Value, Hash: r.IsDBNull(2) ? null : (byte[])r[2], Salt: r.IsDBNull(3) ? null : (byte[])r[3]), new { id });
        if (rows.Count == 0 || rows[0].Kind != "file" || rows[0].Expires < DateTime.UtcNow) throw new ApiProblem(404, "not_found", "This send doesn't exist, or it expired.");
        if (rows[0].Hash != null)
        {
            byte[] secret;
            try { secret = Convert.FromBase64String(accessSecret ?? ""); } catch (FormatException) { secret = []; }
            if (secret.Length != 32 || !Secrets.Equal(Secrets.HashSecret(secret, rows[0].Salt!), rows[0].Hash!)) throw new ApiProblem(401, "bad_password", "That password isn't right.");
        }
        return File.Exists(SendFile(id)) ? SendFile(id) : throw new ApiProblem(404, "not_found", "The file for this send is missing.");
    }

    /// <summary>Deletes sends that expired over a day ago (the owner sees "expired" for a day first).</summary>
    public void CleanUpSends()
    {
        using var c = db.Open();
        var old = Db.Query(c, "SELECT id FROM sends WHERE expires_at < $cutoff", r => r.GetString(0), new { cutoff = DateTime.UtcNow.AddDays(-1).ToString("O") });
        foreach (var id in old)
        {
            Db.Exec(c, "DELETE FROM sends WHERE id = $id", new { id });
            try { File.Delete(SendFile(id)); } catch (IOException) { }
        }
    }

    // ===== Emergency access =====

    private sealed record GrantRow(string Id, long GrantorId, string Grantor, long GranteeId, string Grantee, string Access, int WaitDays, string Status,
        string? WrappedKey, DateTime CreatedAt, DateTime? RequestedAt, string? GranteeKey);

    private static List<GrantRow> Grants(SqliteConnection c, string where, object args) => Db.Query(c, $"""
        SELECT e.id, e.grantor_id, a.username, e.grantee_id, b.username, e.access, e.wait_days, e.status, e.wrapped_key, e.created_at, e.requested_at, b.public_key
        FROM emergency e JOIN users a ON a.id = e.grantor_id JOIN users b ON b.id = e.grantee_id WHERE {where} ORDER BY e.created_at
        """, r => new GrantRow(r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetInt32(6), r.GetString(7),
            r.IsDBNull(8) ? null : r.GetString(8), Db.Date(r, 9)!.Value, Db.Date(r, 10), r.IsDBNull(11) ? null : r.GetString(11)), args);

    private static DateTime? AvailableAt(GrantRow g) => g.Status == "approved" ? g.RequestedAt ?? g.CreatedAt : g.Status == "requested" ? g.RequestedAt?.AddDays(g.WaitDays) : null;
    private static bool Available(GrantRow g) => g.Status == "approved" || (g.Status == "requested" && AvailableAt(g) <= DateTime.UtcNow);

    private static EmergencyGrant ToGrant(GrantRow g, bool forGrantor) => new(g.Id, g.Grantor, g.Grantee, g.Access, g.WaitDays, g.Status, g.CreatedAt, g.RequestedAt,
        AvailableAt(g), Available(g), forGrantor && g.Status == "accepted" ? g.GranteeKey : null);

    public EmergencyList Emergency(SessionUser who)
    {
        using var c = db.Open();
        return new EmergencyList(
            Grants(c, "e.grantor_id = $uid", new { uid = who.UserId }).Select(g => ToGrant(g, true)).ToList(),
            Grants(c, "e.grantee_id = $uid", new { uid = who.UserId }).Select(g => ToGrant(g, false)).ToList());
    }

    private GrantRow Grant(SqliteConnection c, string id, SessionUser who)
    {
        var g = Grants(c, "e.id = $id", new { id }).FirstOrDefault();
        if (g == null || (g.GrantorId != who.UserId && g.GranteeId != who.UserId)) throw new ApiProblem(404, "not_found", "No such emergency access.");
        return g;
    }

    private static void SetStatus(SqliteConnection c, string id, string status, bool requested = false) =>
        Db.Exec(c, requested ? "UPDATE emergency SET status = $status, requested_at = $now WHERE id = $id" : "UPDATE emergency SET status = $status, decided_at = $now WHERE id = $id",
            new { status, now = Db.Now(), id });

    public EmergencyGrant InviteEmergency(SessionUser who, CreateEmergencyRequest r)
    {
        if (r.Access is not ("view" or "takeover")) throw new ApiProblem(400, "bad_request", "Access must be view or takeover.");
        if (r.WaitDays is < 0 or > 90) throw new ApiProblem(400, "bad_request", "The waiting period can be 0 to 90 days.");
        using var c = db.Open();
        long grantee = UserId(c, r.Grantee);
        if (grantee == who.UserId) throw new ApiProblem(400, "bad_request", "Pick someone other than yourself.");
        if (Db.Scalar(c, "SELECT 1 FROM emergency WHERE grantor_id = $a AND grantee_id = $b", new { a = who.UserId, b = grantee }) != null)
            throw new ApiProblem(409, "exists", $"{r.Grantee} is already one of your trusted contacts.");
        string id = NewId();
        Db.Exec(c, "INSERT INTO emergency(id, grantor_id, grantee_id, access, wait_days, status, created_at) VALUES($id, $a, $b, $access, $wait, 'invited', $now)",
            new { id, a = who.UserId, b = grantee, access = r.Access, wait = r.WaitDays, now = Db.Now() });
        activity.Add("emergency", who.Username, $"Added a trusted contact for emergency access");
        return ToGrant(Grants(c, "e.id = $id", new { id })[0], true);
    }

    public void AcceptEmergency(SessionUser who, string id)
    {
        using var c = db.Open();
        var g = Grant(c, id, who);
        if (g.GranteeId != who.UserId || g.Status != "invited") throw new ApiProblem(400, "bad_state", "There's nothing to accept.");
        if (g.GranteeKey == null) throw new ApiProblem(400, "no_keys", "Update VaultHawk and sign in again first.");
        SetStatus(c, id, "accepted");
    }

    public void ConfirmEmergency(SessionUser who, string id, ConfirmEmergencyRequest r)
    {
        RequireBox(r.WrappedKey, "wrappedKey");
        using var c = db.Open();
        var g = Grant(c, id, who);
        if (g.GrantorId != who.UserId || g.Status != "accepted") throw new ApiProblem(400, "bad_state", "There's nothing to confirm.");
        Db.Exec(c, "UPDATE emergency SET wrapped_key = $key, status = 'confirmed', decided_at = $now WHERE id = $id", new { key = r.WrappedKey, now = Db.Now(), id });
    }

    public void RequestEmergency(SessionUser who, string id)
    {
        using var c = db.Open();
        var g = Grant(c, id, who);
        if (g.GranteeId != who.UserId || g.Status != "confirmed") throw new ApiProblem(400, "bad_state", g.Status is "invited" or "accepted" ? "They still need to finish setting this up (open VaultHawk once)." : "You can't ask for access right now.");
        SetStatus(c, id, g.WaitDays == 0 ? "approved" : "requested", requested: true);
        activity.Add("emergency", who.Username, $"Asked for emergency access to {g.Grantor}'s vault");
    }

    public void DecideEmergency(SessionUser who, string id, bool approve)
    {
        using var c = db.Open();
        var g = Grant(c, id, who);
        if (g.GrantorId != who.UserId || g.Status != "requested") throw new ApiProblem(400, "bad_state", "There's no request to answer.");
        SetStatus(c, id, approve ? "approved" : "confirmed");
    }

    public void RemoveEmergency(SessionUser who, string id)
    {
        using var c = db.Open();
        Grant(c, id, who);
        Db.Exec(c, "DELETE FROM emergency WHERE id = $id", new { id });
    }

    public EmergencyVaultResponse EmergencyVault(SessionUser who, string id)
    {
        using var c = db.Open();
        var g = Grant(c, id, who);
        if (g.GranteeId != who.UserId || !Available(g) || g.WrappedKey == null)
            throw new ApiProblem(403, "not_yet", g.Status == "requested" ? $"Access opens {AvailableAt(g):MMMM d, yyyy} unless {g.Grantor} says no before then." : "You don't have access to this vault.");
        var changes = Db.Query(c, "SELECT collection, id, seq, modified, deleted, payload FROM records WHERE user_id = $uid AND deleted = 0 ORDER BY seq",
            r => new Change(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3), false, r.IsDBNull(5) ? null : r.GetString(5)), new { uid = g.GrantorId });
        activity.Add("emergency", who.Username, $"Opened {g.Grantor}'s vault with emergency access");
        return new EmergencyVaultResponse(g.Grantor, g.WrappedKey, changes);
    }

    /// <summary>Takeover access: the trusted person sets a new password for the account (the data key stays the same,
    /// so nothing has to be re-encrypted). Every device on the account is signed out.</summary>
    public void Takeover(SessionUser who, string id, TakeoverRequest r)
    {
        using var c = db.Open();
        var g = Grant(c, id, who);
        if (g.GranteeId != who.UserId || g.Access != "takeover" || !Available(g)) throw new ApiProblem(403, "forbidden", "You can't take over this account.");
        byte[] auth;
        try { auth = Convert.FromBase64String(r.NewAuthSecret); Convert.FromBase64String(r.KdfSalt); } catch (FormatException) { throw new ApiProblem(400, "bad_request", "Invalid request."); }
        if (auth.Length != 32 || r.Iterations is < 100_000 or > 10_000_000 || string.IsNullOrEmpty(r.WrappedKey) || !r.WrappedKey.StartsWith("v1."))
            throw new ApiProblem(400, "bad_request", "Invalid request.");
        var salt = RandomNumberGenerator.GetBytes(16);
        using var tx = c.BeginTransaction();
        Db.Exec(c, "UPDATE users SET auth_hash = $h, auth_salt = $s, kdf_salt = $ks, kdf_iterations = $it, wrapped_key = $wk WHERE id = $id",
            new { h = Secrets.HashSecret(auth, salt), s = salt, ks = r.KdfSalt, it = r.Iterations, wk = r.WrappedKey, id = g.GrantorId }, tx);
        Db.Exec(c, "DELETE FROM sessions WHERE user_id = $id", new { id = g.GrantorId }, tx);
        tx.Commit();
        activity.Add("emergency", who.Username, $"Took over {g.Grantor}'s account with emergency access");
    }

    // ===== Numbers for the web panel =====

    public (long Shares, long Sends, long Emergency) Totals()
    {
        using var c = db.Open();
        return ((long)Db.Scalar(c, "SELECT COUNT(*) FROM shares")!, (long)Db.Scalar(c, "SELECT COUNT(*) FROM sends")!, (long)Db.Scalar(c, "SELECT COUNT(*) FROM emergency")!);
    }
}
