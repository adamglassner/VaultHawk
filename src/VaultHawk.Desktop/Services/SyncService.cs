using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Threading;
using VaultHawk.Models;
using VaultHawk.Sync;

namespace VaultHawk.Services;

/// <summary>
/// Keeps the vault in sync with VaultHawk Server, end to end encrypted (see server/PROTOCOL.md).
/// <list type="bullet">
/// <item>Your own items go in the "items" collection, each sealed with your account's data key.</item>
/// <item>Items in a shared collection go to that collection, sealed with its key (which the server keeps sealed to
/// each member's public key).</item>
/// <item>Sync runs after you unlock, a few seconds after you change something, and every five minutes. The newer edit
/// of an item wins.</item>
/// </list>
/// Also: shared collections, Secure Send, emergency access and devices, all through the same account.
/// </summary>
public static class SyncService
{
    public static readonly DeviceInfo Device = new(Environment.MachineName, "Windows", App.VersionText);
    private const string ItemsCollection = "items";
    private const string SendNameAad = "vh-send-name";

    private static SyncApiClient? _api;
    private static string? _apiUrl;
    private static bool _running, _again;
    private static readonly DispatcherTimer Soon = new() { Interval = TimeSpan.FromSeconds(3) };
    private static readonly DispatcherTimer Every = new() { Interval = TimeSpan.FromMinutes(5) };

    public static event EventHandler? StatusChanged;

    public static SyncState? State => Vault.Sync;
    public static bool SignedIn => State != null;
    public static bool IsSyncing => _running;

    static SyncService()
    {
        Soon.Tick += (_, _) => { Soon.Stop(); _ = SyncNowAsync(); };
        Every.Tick += (_, _) => _ = SyncNowAsync();
    }

    /// <summary>Hooks sync up to the vault: after unlocking and after each change.</summary>
    public static void Start()
    {
        Vault.LockChanged += (_, _) =>
        {
            if (Vault.IsLocked) { Soon.Stop(); Every.Stop(); _api?.Dispose(); _api = null; _apiUrl = null; }
            else if (SignedIn) { Every.Start(); _ = SyncNowAsync(); }
        };
        Vault.Edited += (_, _) => { if (SignedIn) { Soon.Stop(); Soon.Start(); } };
    }

    private static SyncApiClient Api()
    {
        var s = State ?? throw new InvalidOperationException("Not signed in.");
        if (_api == null || _apiUrl != s.ServerUrl) { _api?.Dispose(); _api = new SyncApiClient(s.ServerUrl); _apiUrl = s.ServerUrl; }
        _api.Token = s.Token;
        return _api;
    }

    private static byte[] DataKey => Convert.FromBase64String(State!.DataKey);
    private static byte[] PrivateKey => Convert.FromBase64String(State!.PrivateKey ?? throw new InvalidOperationException("No keys yet."));

    // ===== Signing in and out =====

    /// <summary>Signs in (or creates an account). Returns an error, plus the recovery key to show once for a new account.</summary>
    public static async Task<(string? Error, string? RecoveryKey)> SignInAsync(string serverUrl, string username, string password, bool create, string? invite)
    {
        if (Vault.Mode != VaultMode.File) return ("Open your own vault first. The sample vault can't sync.", null);
        SyncApiClient api;
        try { api = new SyncApiClient(serverUrl); }
        catch (SyncApiException e) { return (e.Message, null); }
        try
        {
            var info = await api.InfoAsync();
            if (info.ProtocolVersion != Protocol.Version) return ("That server runs a different version of VaultHawk Server. Update both to the latest.", null);
            VaultHawk.Sync.SignedIn signed;
            string? recovery = null;
            if (create)
            {
                var (s, r) = await SyncAccount.RegisterAsync(api, username, password, invite, Device);
                signed = s;
                recovery = r;
            }
            else signed = await SyncAccount.LoginAsync(api, username, password, Device);

            var state = new SyncState
            {
                ServerUrl = api.BaseAddress.ToString(), Username = signed.Session.Username, Token = signed.Session.Token,
                DataKey = Convert.ToBase64String(signed.DataKey),
            };
            // Key pair for sharing and emergency access: made once per account, the private half sealed with the data key.
            var keys = await api.GetKeysAsync();
            if (keys.PublicKey == null || keys.WrappedPrivateKey == null)
            {
                var (pub, priv) = Box.NewKeyPair();
                await api.SetKeysAsync(new SetKeysRequest(pub, SyncCrypto.Seal(signed.DataKey, priv, Box.PrivateKeyAad)));
                state.PublicKey = pub;
                state.PrivateKey = Convert.ToBase64String(priv);
            }
            else
            {
                state.PublicKey = keys.PublicKey;
                state.PrivateKey = Convert.ToBase64String(SyncCrypto.Open(signed.DataKey, keys.WrappedPrivateKey, Box.PrivateKeyAad));
            }
            // A vault that synced with another account before: start fresh so everything is sent.
            foreach (var i in Vault.AllItems.Where(i => i.ShareId != null).ToList()) Vault.RemoveRemote(i.Id);
            Vault.SetSync(state);
            Every.Start();
            await SyncNowAsync();
            return (null, recovery);
        }
        catch (SyncApiException e) { return (e.Message, null); }
        finally { api.Dispose(); }
    }

    /// <summary>Signs this PC out. Items in shared collections are removed from this PC (they stay on the server).</summary>
    public static async Task SignOutAsync()
    {
        if (State == null) return;
        try { await Api().LogoutAsync(); } catch (SyncApiException) { }
        Vault.Syncing = true;
        try { foreach (var i in Vault.AllItems.Where(i => i.ShareId != null).ToList()) Vault.RemoveRemote(i.Id); }
        finally { Vault.Syncing = false; }
        Every.Stop();
        Vault.SetSync(null);
        Vault.FinishSync();
        StatusChanged?.Invoke(null, EventArgs.Empty);
    }

    // ===== Syncing =====

    private static Task<string?>? _currentRun;

    /// <summary>Syncs now (does nothing when not signed in). Returns an error, or null. While a sync is running, this
    /// waits for it (and has it go round once more, to include anything changed meanwhile).</summary>
    public static Task<string?> SyncNowAsync()
    {
        if (State == null || Vault.IsLocked) return Task.FromResult<string?>(null);
        if (_currentRun != null) { _again = true; return _currentRun; }
        var run = RunAsync();
        if (!run.IsCompleted) _currentRun = run;
        return run;
    }

    private static async Task<string?> RunAsync()
    {
        var state = State!;
        _running = true;
        StatusChanged?.Invoke(null, EventArgs.Empty);
        string? error = null;
        try
        {
            do
            {
                _again = false;
                var api = Api();
                var mine = new Place(null, DataKey, state.LastSeq, state.Known, true);
                await PullAsync(api, mine);
                await PushAsync(api, mine);
                state.LastSeq = mine.LastSeq;
                await SyncSharesAsync(api, state);
                await ConfirmEmergencyAsync(api);
                state.LastSync = DateTime.Now;
                state.LastError = null;
                state.NeedsSignIn = false;
            } while (_again && !Vault.IsLocked);
        }
        catch (SyncApiException e)
        {
            error = e.IsAuthProblem ? "This PC was signed out of VaultHawk Server. Sign in again in Devices & sync." : e.Message;
            if (e.IsAuthProblem) state.NeedsSignIn = true;
            state.LastError = error;
        }
        catch (CryptographicException)
        {
            error = state.LastError = "Something on the server couldn't be decrypted with your keys. Try signing out and in again.";
        }
        finally
        {
            _running = false;
            _currentRun = null;
            if (!Vault.IsLocked && Vault.Sync == state) Vault.FinishSync();
            StatusChanged?.Invoke(null, EventArgs.Empty);
        }
        return error;
    }

    /// <summary>One place items sync to: your own vault (ShareId null) or a shared collection.</summary>
    private sealed class Place(string? shareId, byte[] key, long lastSeq, Dictionary<string, long> known, bool canEdit)
    {
        public string? ShareId { get; } = shareId;
        public byte[] Key { get; } = key;
        public long LastSeq { get; set; } = lastSeq;
        public Dictionary<string, long> Known { get; } = known;
        public bool CanEdit { get; } = canEdit;

        public string Aad(string id) => ShareId == null ? SyncCrypto.RecordAad(ItemsCollection, id) : Box.ShareRecordAad(ShareId, id);
    }

    public static long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();

    private static async Task PullAsync(SyncApiClient api, Place place)
    {
        Vault.Syncing = true;
        try
        {
            while (true)
            {
                var r = place.ShareId == null ? await api.ChangesAsync(place.LastSeq) : await api.ShareChangesAsync(place.ShareId, place.LastSeq);
                foreach (var ch in r.Changes)
                {
                    if (ch.Collection == ItemsCollection) Apply(place, ch);
                    place.LastSeq = Math.Max(place.LastSeq, ch.Seq);
                }
                if (!r.More) { place.LastSeq = Math.Max(place.LastSeq, r.Latest); break; }
            }
        }
        finally { Vault.Syncing = false; }
    }

    private static void Apply(Place place, Change ch)
    {
        var local = Vault.Find(ch.Id);
        bool here = local != null && local.ShareId == place.ShareId;
        bool changedHere = here && (!place.Known.TryGetValue(ch.Id, out long k) || k != Ms(local!.Modified));
        if (ch.Deleted)
        {
            if (here && (!changedHere || ch.Modified >= Ms(local!.Modified))) Vault.RemoveRemote(ch.Id);
            place.Known.Remove(ch.Id);
            return;
        }
        if (local != null && !here && Ms(local.Modified) > ch.Modified) return; // moved elsewhere more recently
        if (changedHere && Ms(local!.Modified) > ch.Modified) return;            // our edit is newer: it goes up next
        var json = Encoding.UTF8.GetString(SyncCrypto.Open(place.Key, ch.Payload!, place.Aad(ch.Id)));
        var item = VaultFile.DeserializeItem(json);
        if (item == null || item.Id != ch.Id) return;
        item.ShareId = place.ShareId;
        item.Collection = place.ShareId != null && State?.Shares.TryGetValue(place.ShareId, out var sh) == true ? sh.Name : "My vault";
        if (local != null) item.LastUsed = local.LastUsed > item.LastUsed ? local.LastUsed : item.LastUsed;
        Vault.ApplyRemote(item);
        place.Known[ch.Id] = Ms(item.Modified);
    }

    private static async Task PushAsync(SyncApiClient api, Place place)
    {
        if (!place.CanEdit) return;
        var items = Vault.AllItems.Where(i => i.ShareId == place.ShareId).ToList();
        var ids = items.Select(i => i.Id).ToHashSet();
        var changes = new List<PushChange>();
        foreach (var i in items)
        {
            long ms = Ms(i.Modified);
            if (place.Known.TryGetValue(i.Id, out long k) && k == ms) continue;
            var copy = i.Clone();
            copy.ShareId = null; // where it lives is decided by where it's sent
            changes.Add(new PushChange(ItemsCollection, i.Id, ms, false, SyncCrypto.Seal(place.Key, Encoding.UTF8.GetBytes(VaultFile.SerializeItem(copy)), place.Aad(i.Id))));
        }
        long now = Ms(DateTime.Now);
        foreach (var gone in place.Known.Keys.Where(id => !ids.Contains(id)).ToList())
            changes.Add(new PushChange(ItemsCollection, gone, Math.Max(now, place.Known[gone] + 1), true, null));

        foreach (var batch in changes.Chunk(Protocol.MaxPushBatch))
        {
            var req = new PushRequest(batch.ToList());
            var r = place.ShareId == null ? await api.PushAsync(req) : await api.SharePushAsync(place.ShareId, req);
            foreach (var res in r.Results)
            {
                var sent = batch.First(b => b.Id == res.Id);
                if (res.Status == "ok")
                {
                    if (sent.Deleted) place.Known.Remove(res.Id); else place.Known[res.Id] = sent.Modified;
                }
                else if (res.Status == "stale") place.LastSeq = Math.Min(place.LastSeq, res.Seq - 1);
            }
        }
    }

    // ===== Shared collections =====

    private static async Task SyncSharesAsync(SyncApiClient api, SyncState state)
    {
        var shares = await api.SharesAsync();
        var current = shares.Select(s => s.Id).ToHashSet();
        // Collections we were taken out of (or that were deleted): their items leave this PC.
        foreach (var gone in state.Shares.Keys.Where(id => !current.Contains(id)).ToList())
        {
            Vault.Syncing = true;
            try { foreach (var i in Vault.AllItems.Where(i => i.ShareId == gone).ToList()) Vault.RemoveRemote(i.Id); }
            finally { Vault.Syncing = false; }
            state.Shares.Remove(gone);
        }
        foreach (var share in shares)
        {
            if (!state.Shares.TryGetValue(share.Id, out var s))
            {
                s = new ShareState { Key = Convert.ToBase64String(Box.Open(PrivateKey, share.WrappedKey, Box.ShareKeyAad(share.Id))) };
                state.Shares[share.Id] = s;
            }
            s.Name = share.Name;
            s.Owner = share.Owner;
            s.Role = share.Role;
            s.Members = share.Members.Select(m => $"{m.Username}|{m.Role}").ToList();
            var place = new Place(share.Id, Convert.FromBase64String(s.Key), s.LastSeq, s.Known, Roles.CanEdit(share.Role));
            await PullAsync(api, place);
            await PushAsync(api, place);
            s.LastSeq = place.LastSeq;
            foreach (var i in Vault.AllItems.Where(i => i.ShareId == share.Id && i.Collection != share.Name)) i.Collection = share.Name;
        }
    }

    public static ShareState? Share(string? id) => id != null && State?.Shares.TryGetValue(id, out var s) == true ? s : null;

    /// <summary>Can this item be edited here? (Not in a collection you can only view.)</summary>
    public static bool CanEdit(VaultItem item) => item.ShareId == null || Share(item.ShareId) is not { } s || Roles.CanEdit(s.Role);

    public static async Task<string?> CreateShareAsync(string name)
    {
        try
        {
            var key = RandomNumberGenerator.GetBytes(32);
            string id = Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant();
            await Api().CreateShareAsync(new CreateShareRequest(id, name.Trim(), Box.Seal(State!.PublicKey!, key, Box.ShareKeyAad(id))));
            State!.Shares[id] = new ShareState { Name = name.Trim(), Owner = State.Username, Role = "owner", Key = Convert.ToBase64String(key), Members = [$"{State.Username}|owner"] };
            Vault.Save();
            await SyncNowAsync();
            return null;
        }
        catch (SyncApiException e) { return e.Message; }
    }

    public static async Task<string?> InviteAsync(string shareId, string username, string role)
    {
        try
        {
            var s = Share(shareId)!;
            var their = await Api().UserKeyAsync(username.Trim());
            await Api().AddMemberAsync(shareId, new AddMemberRequest(their.Username, role, Box.Seal(their.PublicKey, Convert.FromBase64String(s.Key), Box.ShareKeyAad(shareId))));
            await SyncNowAsync();
            return null;
        }
        catch (SyncApiException e) { return e.Message; }
    }

    public static async Task<string?> ShareActionAsync(Func<SyncApiClient, Task> action)
    {
        try { await action(Api()); await SyncNowAsync(); return null; }
        catch (SyncApiException e) { return e.Message; }
    }

    /// <summary>Deleting a collection you own: its items stay in your own vault.</summary>
    public static async Task<string?> DeleteShareAsync(string shareId)
    {
        try
        {
            await Api().DeleteShareAsync(shareId);
            foreach (var i in Vault.AllItems.Where(i => i.ShareId == shareId).ToList())
            {
                var copy = i.Clone();
                copy.ShareId = null;
                copy.Collection = "My vault";
                copy.Modified = Later(i.Modified);
                Vault.ApplyRemote(copy);
            }
            State!.Shares.Remove(shareId);
            Vault.FinishSync();
            await SyncNowAsync();
            return null;
        }
        catch (SyncApiException e) { return e.Message; }
    }

    /// <summary>Moves an item into a shared collection (or back to your own vault with null).</summary>
    public static void MoveToShare(VaultItem item, string? shareId)
    {
        var copy = item.Clone();
        copy.ShareId = shareId;
        copy.Collection = Share(shareId)?.Name ?? "My vault";
        copy.Modified = Later(item.Modified);
        Vault.Upsert(copy);
    }

    /// <summary>An edit time newer than both now and the item's last one (so it wins over a delete stamped just after it).</summary>
    private static DateTime Later(DateTime previous) => DateTime.Now > previous.AddMilliseconds(5) ? DateTime.Now : previous.AddMilliseconds(5);

    public static Task<List<ShareActivity>> ShareActivityAsync(string shareId) => Api().ShareActivityAsync(shareId);

    // ===== Devices =====

    public static Task<AccountResponse> AccountAsync() => Api().AccountAsync();

    public static async Task<string?> SignOutDeviceAsync(string deviceId)
    {
        try { await Api().SignOutDeviceAsync(deviceId); return null; }
        catch (SyncApiException e) { return e.Message; }
    }

    // ===== Secure Send =====

    public sealed record SendRow(SendSummary Summary, string Name);

    public static async Task<List<SendRow>> SendsAsync()
    {
        var list = await Api().SendsAsync();
        return list.Select(s =>
        {
            string name;
            try { name = Encoding.UTF8.GetString(SyncCrypto.Open(DataKey, s.Name, SendNameAad)); } catch (CryptographicException) { name = "(name unavailable)"; }
            return new SendRow(s, name);
        }).ToList();
    }

    /// <summary>Makes a send and returns its link (the key is only in the part after #).</summary>
    public static async Task<string> CreateSendAsync(string name, string? text, string? filePath, TimeSpan lasts, int? maxViews, string? password)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        string id = SendCrypto.Base64Url(RandomNumberGenerator.GetBytes(16));
        string kind = filePath != null ? "file" : "text";
        byte[]? fileBytes = filePath != null ? await File.ReadAllBytesAsync(filePath) : null;
        if (fileBytes != null && fileBytes.Length > Protocol.MaxFileBytes) throw new SyncApiException(null, "too_large", $"Files can be up to {Protocol.MaxFileBytes / 1024 / 1024} MB.");
        string json = kind == "text"
            ? System.Text.Json.JsonSerializer.Serialize(new { title = name, text })
            : System.Text.Json.JsonSerializer.Serialize(new { title = name, fileName = Path.GetFileName(filePath), mime = "application/octet-stream" });
        string? access = string.IsNullOrEmpty(password) ? null : Convert.ToBase64String(await Task.Run(() => SendCrypto.AccessSecret(password, id)));
        var api = Api();
        await api.CreateSendAsync(new CreateSendRequest(id, SyncCrypto.Seal(DataKey, Encoding.UTF8.GetBytes(name), SendNameAad), kind,
            SyncCrypto.Seal(key, Encoding.UTF8.GetBytes(json), SendCrypto.PayloadAad(id)), DateTime.UtcNow + lasts, maxViews, access, fileBytes?.LongLength ?? 0));
        if (fileBytes != null) await api.UploadSendFileAsync(id, SyncCrypto.SealBytes(key, fileBytes, SendCrypto.FileAad(id)));
        return $"{State!.ServerUrl.TrimEnd('/')}/send/{id}#{SendCrypto.Base64Url(key)}";
    }

    public static async Task<string?> DeleteSendAsync(string id)
    {
        try { await Api().DeleteSendAsync(id); return null; }
        catch (SyncApiException e) { return e.Message; }
    }

    // ===== Emergency access =====

    public static Task<EmergencyList> EmergencyAsync() => Api().EmergencyAsync();

    /// <summary>When a trusted contact has accepted, seal the data key to them (only this side can).</summary>
    private static async Task ConfirmEmergencyAsync(SyncApiClient api)
    {
        var list = await api.EmergencyAsync();
        foreach (var g in list.Trusted.Where(g => g.Status == "accepted" && g.GranteePublicKey != null))
            await api.ConfirmEmergencyAsync(g.Id, Box.Seal(g.GranteePublicKey!, DataKey, Box.EmergencyAad(g.Id)));
    }

    public static async Task<string?> InviteEmergencyAsync(string username, string access, int waitDays)
    {
        try { await Api().InviteEmergencyAsync(new CreateEmergencyRequest(username.Trim(), access, waitDays)); return null; }
        catch (SyncApiException e) { return e.Message; }
    }

    public static async Task<string?> EmergencyActionAsync(string id, string action)
    {
        try
        {
            if (action == "remove") await Api().RemoveEmergencyAsync(id);
            else await Api().EmergencyActionAsync(id, action);
            await ConfirmEmergencyAsync(Api());
            return null;
        }
        catch (SyncApiException e) { return e.Message; }
    }

    /// <summary>Opens someone's vault with emergency access: their items, read-only.</summary>
    public static async Task<(string Grantor, List<VaultItem> Items)> OpenEmergencyVaultAsync(string id)
    {
        var r = await Api().EmergencyVaultAsync(id);
        var key = Box.Open(PrivateKey, r.WrappedKey, Box.EmergencyAad(id));
        var items = new List<VaultItem>();
        foreach (var ch in r.Changes.Where(c => c.Collection == ItemsCollection && c.Payload != null))
        {
            var item = VaultFile.DeserializeItem(Encoding.UTF8.GetString(SyncCrypto.Open(key, ch.Payload!, SyncCrypto.RecordAad(ItemsCollection, ch.Id))));
            if (item != null && item.Deleted == null) items.Add(item);
        }
        return (r.Grantor, items.OrderBy(i => i.Title).ToList());
    }

    /// <summary>Takeover access: sets a new password for their VaultHawk Server account.</summary>
    public static async Task<string?> TakeoverAsync(string id, string newPassword)
    {
        try
        {
            SyncAccount.CheckPassword(newPassword);
            var r = await Api().EmergencyVaultAsync(id);
            var key = Box.Open(PrivateKey, r.WrappedKey, Box.EmergencyAad(id));
            var salt = RandomNumberGenerator.GetBytes(16);
            var creds = await Task.Run(() => SyncCrypto.DeriveFromPassword(newPassword, salt, SyncCrypto.DefaultIterations));
            await Api().TakeoverAsync(id, new TakeoverRequest(Convert.ToBase64String(creds.AuthSecret), Convert.ToBase64String(salt), SyncCrypto.DefaultIterations,
                SyncCrypto.Seal(creds.KeyEncryptionKey, key, SyncCrypto.KeyAad)));
            return null;
        }
        catch (SyncApiException e) { return e.Message; }
    }
}
