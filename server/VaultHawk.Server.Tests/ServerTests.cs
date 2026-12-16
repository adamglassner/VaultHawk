using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using VaultHawk.Sync;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace VaultHawk.Server.Tests;

/// <summary>A fresh server with its own data folder and a bootstrap admin.</summary>
public sealed class TestServer : IDisposable
{
    public readonly WebApplicationFactory<Program> Factory;
    public readonly string Folder = Path.Combine(Path.GetTempPath(), "vh-test-" + Guid.NewGuid().ToString("N")[..8]);
    public const string AdminName = "admin", AdminPassword = "correct-horse-1";

    public TestServer()
    {
        Environment.SetEnvironmentVariable("VH_DATA", Folder);
        Environment.SetEnvironmentVariable("VH_ADMIN_USERNAME", AdminName);
        Environment.SetEnvironmentVariable("VH_ADMIN_PASSWORD", AdminPassword);
        Factory = new WebApplicationFactory<Program>();
        Factory.CreateClient().Dispose(); // start it now, while the environment points at our folder
    }

    public SyncApiClient Api() => new("http://localhost/", Factory.Server.CreateHandler());

    /// <summary>An HttpClient signed in to the web panel.</summary>
    public async Task<HttpClient> Admin()
    {
        var http = Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        http.DefaultRequestHeaders.Add("X-VaultHawk", "admin");
        var r = await http.PostAsJsonAsync("/admin/api/login", new { username = AdminName, password = AdminPassword });
        r.EnsureSuccessStatusCode();
        return http;
    }

    public async Task<string> Invite(string? username = null, int uses = 1)
    {
        using var admin = await Admin();
        var r = await admin.PostAsJsonAsync("/admin/api/invites", new { username, uses, days = 7 });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
    }

    public void Dispose()
    {
        Factory.Dispose();
        try { Directory.Delete(Folder, true); } catch { }
    }
}

public class CryptoTests
{
    private static readonly JsonElement V = JsonDocument.Parse(File.ReadAllText("test-vectors.json")).RootElement;
    private static byte[] B(string name) => Convert.FromBase64String(V.GetProperty(name).GetString()!);
    private static string S(string name) => V.GetProperty(name).GetString()!;

    [Fact]
    public void Matches_the_reference_vectors()
    {
        var creds = SyncCrypto.DeriveFromPassword(S("password"), B("kdfSalt"), V.GetProperty("iterations").GetInt32());
        Assert.Equal(B("authSecret"), creds.AuthSecret);
        Assert.Equal(B("kek"), creds.KeyEncryptionKey);
        Assert.Equal(S("wrappedKey"), SyncCrypto.Seal(creds.KeyEncryptionKey, B("dataKey"), SyncCrypto.KeyAad, B("wrapNonce")));
        Assert.Equal(B("dataKey"), SyncCrypto.Open(creds.KeyEncryptionKey, S("wrappedKey"), SyncCrypto.KeyAad));
        Assert.Equal(S("recordPayload"), SyncCrypto.Seal(B("dataKey"), Encoding.UTF8.GetBytes(S("record")), SyncCrypto.RecordAad("items", "abc"), B("recordNonce")));
        Assert.Equal(S("record"), SyncAccount.OpenRecord(B("dataKey"), "items", "abc", S("recordPayload")));
        var rec = SyncCrypto.DeriveFromRecoveryKey(B("recoveryKeyBytes"));
        Assert.Equal(B("recoveryAuth"), rec.AuthSecret);
        Assert.Equal(B("recoveryKek"), rec.KeyEncryptionKey);
        Assert.Equal(S("recoveryKeyText"), SyncCrypto.FormatRecoveryKey(B("recoveryKeyBytes")));
        Assert.Equal(B("recoveryKeyBytes"), SyncCrypto.ParseRecoveryKey(S("recoveryKeyText").ToLowerInvariant().Replace("-", " ")));
    }

    /// <summary>Sealing to a public key, checked against a vector made with a separate implementation (Python's
    /// cryptography), which the phone app's tests check too.</summary>
    [Fact]
    public void Opens_the_reference_box_and_send_secret()
    {
        var box = V.GetProperty("box");
        string Get(string n) => box.GetProperty(n).GetString()!;
        var priv = Convert.FromBase64String(Get("privateKey"));
        Assert.Equal(Convert.FromBase64String(Get("plaintext")), Box.Open(priv, Get("sealed"), Get("aad")));
        var again = Box.Seal(Get("publicKey"), [1, 2, 3], "x");
        Assert.Equal(new byte[] { 1, 2, 3 }, Box.Open(priv, again, "x"));
        var send = V.GetProperty("sendAccess");
        Assert.Equal(Convert.FromBase64String(send.GetProperty("secret").GetString()!),
            SendCrypto.AccessSecret(send.GetProperty("password").GetString()!, send.GetProperty("id").GetString()!));
    }

    [Fact]
    public void Sealed_data_is_bound_to_its_record()
    {
        var key = SyncCrypto.RandomBytes(32);
        string sealedRecord = SyncAccount.SealRecord(key, "lists", "1", "{}");
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => SyncAccount.OpenRecord(key, "lists", "2", sealedRecord));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => SyncAccount.OpenRecord(SyncCrypto.RandomBytes(32), "lists", "1", sealedRecord));
    }
}

public class AccountTests : IDisposable
{
    private readonly TestServer _s = new();
    private static readonly DeviceInfo Pc = new("TEST-PC", "Windows", "1.1.0"), Phone = new("Pixel", "Android", "0.2.0");
    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Invite_only_by_default_then_sign_up_sign_in_and_recover()
    {
        using var api = _s.Api();
        var info = await api.InfoAsync();
        Assert.False(info.OpenSignup);
        Assert.True(info.Syncing);

        var noInvite = await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.RegisterAsync(api, "adam", "hunter2hunter2", null, Pc, 100_000));
        Assert.Equal("invite_required", noInvite.Error);

        string code = await _s.Invite("adam");
        var wrongName = await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.RegisterAsync(api, "eve", "hunter2hunter2", code, Pc, 100_000));
        Assert.Equal("bad_invite", wrongName.Error);

        var (created, recoveryKey) = await SyncAccount.RegisterAsync(api, "Adam", "hunter2hunter2", code.ToLowerInvariant(), Pc, 100_000);
        Assert.Equal("adam", created.Session.Username);
        var reuse = await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.RegisterAsync(api, "adam", "hunter2hunter2", code, Pc, 100_000));
        Assert.Equal("username_taken", reuse.Error);

        using var phone = _s.Api();
        var bad = await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.LoginAsync(phone, "adam", "wrong-password", Phone));
        Assert.Equal("bad_login", bad.Error);
        var signedIn = await SyncAccount.LoginAsync(phone, "ADAM", "hunter2hunter2", Phone);
        Assert.Equal(created.DataKey, signedIn.DataKey);

        var account = await phone.AccountAsync();
        Assert.Equal(2, account.Devices.Count);
        Assert.Single(account.Devices, d => d.IsThisDevice && d.Name == "Pixel");

        // Unknown names get a stable, fake answer (no way to tell who has an account)
        var p1 = await phone.PreloginAsync("nobody");
        var p2 = await phone.PreloginAsync("nobody");
        Assert.Equal(p1.KdfSalt, p2.KdfSalt);

        // Forgot the password: the recovery key keeps the same data key, signs out other devices
        using var newPc = _s.Api();
        var recovered = await SyncAccount.RecoverAsync(newPc, "adam", recoveryKey, "a-brand-new-password", Pc, 100_000);
        Assert.Equal(created.DataKey, recovered.DataKey);
        await Assert.ThrowsAsync<SyncApiException>(() => phone.AccountAsync());
        var wrongKey = await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.RecoverAsync(_s.Api(), "adam", SyncCrypto.NewRecoveryKey().Text, "whatever123", Pc, 100_000));
        Assert.Equal("bad_recovery", wrongKey.Error);
        var again = await SyncAccount.LoginAsync(_s.Api(), "adam", "a-brand-new-password", Pc);
        Assert.Equal(created.DataKey, again.DataKey);

        // Change password while signed in
        await SyncAccount.ChangePasswordAsync(newPc, "adam", "a-brand-new-password", "third-password!", recovered.DataKey, 100_000);
        Assert.Equal(created.DataKey, (await SyncAccount.LoginAsync(_s.Api(), "adam", "third-password!", Phone)).DataKey);
        await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.LoginAsync(_s.Api(), "adam", "a-brand-new-password", Phone));
    }

    [Fact]
    public async Task Open_signup_invite_uses_and_limits()
    {
        using var admin = await _s.Admin();
        (await admin.PutAsJsonAsync("/admin/api/settings", new { openSignup = true, maxUsers = 2 })).EnsureSuccessStatusCode();
        using var api = _s.Api();
        Assert.True((await api.InfoAsync()).OpenSignup);
        await SyncAccount.RegisterAsync(api, "one", "password1", null, Pc, 100_000);
        await SyncAccount.RegisterAsync(_s.Api(), "two", "password2", null, Pc, 100_000);
        var full = await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.RegisterAsync(_s.Api(), "three", "password3", null, Pc, 100_000));
        Assert.Equal("server_full", full.Error);

        var weak = await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.RegisterAsync(_s.Api(), "four", "short", null, Pc, 100_000));
        Assert.Equal("weak_password", weak.Error);
        var badName = await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.RegisterAsync(_s.Api(), "a b", "password4", null, Pc, 100_000));
        Assert.Equal("bad_username", badName.Error);
    }

    [Fact]
    public async Task Too_many_wrong_passwords_lock_the_name()
    {
        string code = await _s.Invite();
        await SyncAccount.RegisterAsync(_s.Api(), "target", "the-real-one", code, Pc, 100_000);
        for (int i = 0; i < 10; i++)
            await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.LoginAsync(_s.Api(), "target", "guess" + i, Pc));
        var locked = await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.LoginAsync(_s.Api(), "target", "the-real-one", Pc));
        Assert.Equal("too_many_attempts", locked.Error);
    }
}

public class SyncTests : IDisposable
{
    private readonly TestServer _s = new();
    private static readonly DeviceInfo Pc = new("PC", "Windows", "1.1.0"), Phone = new("Phone", "Android", "0.2.0");
    public void Dispose() => _s.Dispose();

    private async Task<(SyncApiClient Pc, SyncApiClient Phone, byte[] Key)> TwoDevices()
    {
        var pc = _s.Api();
        var (signed, _) = await SyncAccount.RegisterAsync(pc, "family", "password-123", await _s.Invite(), Pc, 100_000);
        var phone = _s.Api();
        await SyncAccount.LoginAsync(phone, "family", "password-123", Phone);
        return (pc, phone, signed.DataKey);
    }

    private static PushChange Rec(byte[] key, string col, string id, long modified, string json) =>
        new(col, id, modified, false, SyncAccount.SealRecord(key, col, id, json));

    [Fact]
    public async Task Changes_flow_between_devices_and_newer_edits_win()
    {
        var (pc, phone, key) = await TwoDevices();
        var push = await pc.PushAsync(new PushRequest([
            Rec(key, "items", "t1", 1000, """{"Id":"t1","Title":"Buy milk"}"""),
            Rec(key, "lists", "b1", 1000, """{"Id":"b1","Name":"Groceries"}"""),
        ]));
        Assert.All(push.Results, r => Assert.Equal("ok", r.Status));
        Assert.Equal(2, push.Latest);

        var pulled = await phone.ChangesAsync(0);
        Assert.Equal(2, pulled.Changes.Count);
        Assert.Contains("Buy milk", SyncAccount.OpenRecord(key, "items", "t1", pulled.Changes.Single(c => c.Id == "t1").Payload!));
        Assert.Empty((await phone.ChangesAsync(pulled.Latest)).Changes);

        // Phone edits later; the PC's older edit of the same record is refused as stale
        Assert.Equal("ok", (await phone.PushAsync(new PushRequest([Rec(key, "items", "t1", 3000, """{"Id":"t1","Title":"Buy oat milk"}""")]))).Results[0].Status);
        var stale = await pc.PushAsync(new PushRequest([Rec(key, "items", "t1", 2000, """{"Id":"t1","Title":"Old"}""")]));
        Assert.Equal("stale", stale.Results[0].Status);
        var latest = await pc.ChangesAsync(2);
        Assert.Contains("Buy oat milk", SyncAccount.OpenRecord(key, "items", "t1", latest.Changes.Single().Payload!));

        // Deletes travel as tombstones
        await pc.PushAsync(new PushRequest([new PushChange("lists", "b1", 4000, true, null)]));
        var del = await phone.ChangesAsync(latest.Latest);
        Assert.True(del.Changes.Single(c => c.Id == "b1").Deleted);
        Assert.Null(del.Changes.Single(c => c.Id == "b1").Payload);

        // Bad input is refused
        var bad = await Assert.ThrowsAsync<SyncApiException>(() => pc.PushAsync(new PushRequest([new PushChange("items", "x", 1, false, "plain text")])));
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        await Assert.ThrowsAsync<SyncApiException>(() => pc.PushAsync(new PushRequest([new PushChange("../etc", "x", 1, true, null)])));
    }

    [Fact]
    public async Task Paging_through_many_changes()
    {
        var (pc, phone, key) = await TwoDevices();
        for (int batch = 0; batch < 3; batch++)
            await pc.PushAsync(new PushRequest(Enumerable.Range(0, 500).Select(i => Rec(key, "items", $"t{batch}-{i}", 1, "{}")).ToList()));
        var all = new List<Change>();
        long since = 0;
        while (true)
        {
            var page = await phone.ChangesAsync(since);
            all.AddRange(page.Changes);
            since = page.Changes.Count > 0 ? page.Changes[^1].Seq : page.Latest;
            if (!page.More) break;
        }
        Assert.Equal(1500, all.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public async Task Files_upload_download_and_stay_private()
    {
        var (pc, phone, key) = await TwoDevices();
        var bytes = Encoding.UTF8.GetBytes("%PDF-1.7 W-2 for 2025");
        var sealedFile = SyncCrypto.SealBytes(key, bytes, SyncCrypto.FileAad("attachment/abc.pdf"));
        await pc.UploadFileAsync("attachment/abc.pdf", sealedFile);
        Assert.True(await phone.FileExistsAsync("attachment/abc.pdf"));
        var back = await phone.DownloadFileAsync("attachment/abc.pdf");
        Assert.Equal(bytes, SyncCrypto.OpenBytes(key, back!, SyncCrypto.FileAad("attachment/abc.pdf")));
        Assert.Null(await phone.DownloadFileAsync("attachment/missing.pdf"));

        // Another account can't see it
        var other = _s.Api();
        await SyncAccount.RegisterAsync(other, "stranger", "password-999", await _s.Invite(), Pc, 100_000);
        Assert.Null(await other.DownloadFileAsync("attachment/abc.pdf"));

        await pc.DeleteFileAsync("attachment/abc.pdf");
        Assert.False(await phone.FileExistsAsync("attachment/abc.pdf"));
    }

    [Fact]
    public async Task Stopping_sync_from_the_panel()
    {
        var (pc, _, key) = await TwoDevices();
        using var admin = await _s.Admin();
        (await admin.PostAsync("/admin/api/service/stop", null)).EnsureSuccessStatusCode();
        Assert.False((await pc.InfoAsync()).Syncing);
        var paused = await Assert.ThrowsAsync<SyncApiException>(() => pc.ChangesAsync(0));
        Assert.Equal("paused", paused.Error);
        (await admin.PostAsync("/admin/api/service/start", null)).EnsureSuccessStatusCode();
        await pc.PushAsync(new PushRequest([Rec(key, "items", "after", 1, "{}")]));
    }
}

public class AdminTests : IDisposable
{
    private readonly TestServer _s = new();
    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Panel_needs_sign_in_and_the_header()
    {
        var anon = _s.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/admin/api/overview")).StatusCode);
        var status = await anon.GetFromJsonAsync<JsonElement>("/admin/api/status");
        Assert.False(status.GetProperty("needsSetup").GetBoolean());
        // Setup can't be used once there's an admin
        var setup = new HttpRequestMessage(HttpMethod.Post, "/admin/api/setup") { Content = JsonContent.Create(new { username = "evil", password = "0123456789x" }) };
        setup.Headers.Add("X-VaultHawk", "admin");
        Assert.Equal(HttpStatusCode.Conflict, (await anon.SendAsync(setup)).StatusCode);
        // Wrong password, and posts without the header
        var bad = new HttpRequestMessage(HttpMethod.Post, "/admin/api/login") { Content = JsonContent.Create(new { username = "admin", password = "nope" }) };
        bad.Headers.Add("X-VaultHawk", "admin");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.SendAsync(bad)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsJsonAsync("/admin/api/login", new { username = "admin", password = TestServer.AdminPassword })).StatusCode);

        // The web panel itself is served
        var page = await anon.GetStringAsync("/");
        Assert.Contains("VaultHawk Server", page);
        Assert.Contains("ICONS", await anon.GetStringAsync("/icons.js"));
    }

    [Fact]
    public async Task Overview_users_invites_logs_and_backup()
    {
        var api = _s.Api();
        await SyncAccount.RegisterAsync(api, "mom", "password-mom", await _s.Invite("mom"), new DeviceInfo("Pixel", "Android", "0.2.0"), 100_000);
        using var admin = await _s.Admin();

        var o = await admin.GetFromJsonAsync<JsonElement>("/admin/api/overview");
        Assert.Equal(1, o.GetProperty("users").GetInt32());
        Assert.True(o.GetProperty("running").GetBoolean());
        Assert.Equal(60, o.GetProperty("requestsPerMinute").GetArrayLength());

        var users = await admin.GetFromJsonAsync<JsonElement>("/admin/api/users");
        long id = users[0].GetProperty("id").GetInt64();
        var detail = await admin.GetFromJsonAsync<JsonElement>($"/admin/api/users/{id}");
        Assert.Equal("Pixel", detail.GetProperty("devices")[0].GetProperty("name").GetString());

        (await admin.PostAsync($"/admin/api/users/{id}/disable", null)).EnsureSuccessStatusCode();
        var off = await Assert.ThrowsAsync<SyncApiException>(() => SyncAccount.LoginAsync(_s.Api(), "mom", "password-mom", new DeviceInfo("PC", "Windows", "1")));
        Assert.Equal("disabled", off.Error);
        await Assert.ThrowsAsync<SyncApiException>(() => api.AccountAsync()); // signed out
        (await admin.PostAsync($"/admin/api/users/{id}/enable", null)).EnsureSuccessStatusCode();
        await SyncAccount.LoginAsync(_s.Api(), "mom", "password-mom", new DeviceInfo("PC", "Windows", "1"));

        var invites = await admin.GetFromJsonAsync<JsonElement>("/admin/api/invites");
        Assert.Equal("mom", invites[0].GetProperty("usedBy").GetString());

        Assert.True((await admin.GetFromJsonAsync<JsonElement>("/admin/api/activity")).GetArrayLength() >= 3);
        Assert.True((await admin.GetFromJsonAsync<JsonElement>("/admin/api/logs")).GetArrayLength() >= 1);
        var backup = await admin.GetAsync("/admin/api/backup");
        backup.EnsureSuccessStatusCode();
        Assert.StartsWith("SQLite format 3", Encoding.ASCII.GetString((await backup.Content.ReadAsByteArrayAsync())[..15]));

        (await admin.DeleteAsync($"/admin/api/users/{id}")).EnsureSuccessStatusCode();
        Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>("/admin/api/users")).GetArrayLength());
    }

    [Fact]
    public async Task Admin_never_sees_plain_data()
    {
        var api = _s.Api();
        var (signed, _) = await SyncAccount.RegisterAsync(api, "private", "password-xyz", await _s.Invite(), new DeviceInfo("PC", "Windows", "1"), 100_000);
        await api.PushAsync(new PushRequest([new PushChange("items", "t", 1, false, SyncAccount.SealRecord(signed.DataKey, "items", "t", """{"Title":"Secret plans"}"""))]));
        using var admin = await _s.Admin();
        var backup = await (await admin.GetAsync("/admin/api/backup")).Content.ReadAsByteArrayAsync();
        Assert.DoesNotContain("Secret Clinic", Encoding.UTF8.GetString(backup));
    }
}

public class SharingTests : IDisposable
{
    private readonly TestServer _s = new();
    private static readonly DeviceInfo Pc = new("PC", "Windows", "0.5.0");
    public void Dispose() => _s.Dispose();

    private sealed record Person(SyncApiClient Api, string Name, byte[] DataKey, string PublicKey, byte[] PrivateKey);

    private async Task<Person> NewPerson(string name)
    {
        var api = _s.Api();
        var (signed, _) = await SyncAccount.RegisterAsync(api, name, "password-" + name, await _s.Invite(), Pc, 100_000);
        var (pub, priv) = Box.NewKeyPair();
        await api.SetKeysAsync(new SetKeysRequest(pub, SyncCrypto.Seal(signed.DataKey, priv, Box.PrivateKeyAad)));
        return new Person(api, name, signed.DataKey, pub, priv);
    }

    [Fact]
    public void Box_seals_to_a_public_key_only()
    {
        var (pub, priv) = Box.NewKeyPair();
        var (_, otherPriv) = Box.NewKeyPair();
        var sealedKey = Box.Seal(pub, Encoding.UTF8.GetBytes("share key"), "vh-share-key-v1:abc");
        Assert.Equal("share key", Encoding.UTF8.GetString(Box.Open(priv, sealedKey, "vh-share-key-v1:abc")));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => Box.Open(otherPriv, sealedKey, "vh-share-key-v1:abc"));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => Box.Open(priv, sealedKey, "vh-share-key-v1:xyz"));
        Assert.NotEqual(sealedKey, Box.Seal(pub, Encoding.UTF8.GetBytes("share key"), "vh-share-key-v1:abc"));
    }

    [Fact]
    public async Task Keys_are_set_once_and_others_can_look_them_up()
    {
        var alex = await NewPerson("alex");
        var keys = await alex.Api.GetKeysAsync();
        Assert.Equal(alex.PublicKey, keys.PublicKey);
        Assert.Equal(alex.PrivateKey, SyncCrypto.Open(alex.DataKey, keys.WrappedPrivateKey!, Box.PrivateKeyAad));
        var (pub2, priv2) = Box.NewKeyPair();
        var again = await Assert.ThrowsAsync<SyncApiException>(() => alex.Api.SetKeysAsync(new SetKeysRequest(pub2, SyncCrypto.Seal(alex.DataKey, priv2, Box.PrivateKeyAad))));
        Assert.Equal("keys_exist", again.Error);
        var sam = await NewPerson("sam");
        Assert.Equal(alex.PublicKey, (await sam.Api.UserKeyAsync("Alex")).PublicKey);
        Assert.Equal("no_such_user", (await Assert.ThrowsAsync<SyncApiException>(() => sam.Api.UserKeyAsync("nobody"))).Error);
    }

    [Fact]
    public async Task Shared_collections_roles_and_records()
    {
        var alex = await NewPerson("alex");
        var sam = await NewPerson("sam");
        var kim = await NewPerson("kim");
        var shareKey = SyncCrypto.RandomBytes(32);
        const string id = "family-share-1";
        var share = await alex.Api.CreateShareAsync(new CreateShareRequest(id, "Family", Box.Seal(alex.PublicKey, shareKey, Box.ShareKeyAad(id))));
        Assert.Equal("owner", share.Role);

        await alex.Api.AddMemberAsync(id, new AddMemberRequest("sam", "editor", Box.Seal((await alex.Api.UserKeyAsync("sam")).PublicKey, shareKey, Box.ShareKeyAad(id))));
        await alex.Api.AddMemberAsync(id, new AddMemberRequest("kim", "viewer", Box.Seal(kim.PublicKey, shareKey, Box.ShareKeyAad(id))));
        var samShare = (await sam.Api.SharesAsync()).Single();
        Assert.Equal("editor", samShare.Role);
        Assert.Equal(3, samShare.Members.Count);
        var samKey = Box.Open(sam.PrivateKey, samShare.WrappedKey, Box.ShareKeyAad(id));
        Assert.Equal(shareKey, samKey);

        // Sam (editor) adds an item; Kim (viewer) can read it but not change it
        string Seal(string itemId, string json) => SyncCrypto.Seal(samKey, Encoding.UTF8.GetBytes(json), Box.ShareRecordAad(id, itemId));
        var push = await sam.Api.SharePushAsync(id, new PushRequest([new PushChange("items", "wifi", 1000, false, Seal("wifi", """{"Title":"Home Wi-Fi"}"""))]));
        Assert.Equal("ok", push.Results.Single().Status);
        var kimKey = Box.Open(kim.PrivateKey, (await kim.Api.SharesAsync()).Single().WrappedKey, Box.ShareKeyAad(id));
        var changes = await kim.Api.ShareChangesAsync(id, 0);
        Assert.Contains("Home Wi-Fi", Encoding.UTF8.GetString(SyncCrypto.Open(kimKey, changes.Changes.Single().Payload!, Box.ShareRecordAad(id, "wifi"))));
        var readOnly = await Assert.ThrowsAsync<SyncApiException>(() => kim.Api.SharePushAsync(id, new PushRequest([new PushChange("items", "x", 1, false, Seal("x", "{}"))])));
        Assert.Equal("read_only", readOnly.Error);
        var notAllowed = await Assert.ThrowsAsync<SyncApiException>(() => sam.Api.AddMemberAsync(id, new AddMemberRequest("kim", "editor", "b1.AAAA")));
        Assert.Equal("forbidden", notAllowed.Error);

        // Promote, activity log, remove, leave, delete
        await alex.Api.ChangeRoleAsync(id, "kim", "editor");
        Assert.Equal("editor", (await kim.Api.SharesAsync()).Single().Role);
        var log = await alex.Api.ShareActivityAsync(id);
        Assert.Contains(log, a => a.Username == "sam" && a.Detail.Contains("Added 1 item"));
        await alex.Api.RemoveMemberAsync(id, "kim");
        Assert.Empty(await kim.Api.SharesAsync());
        Assert.Equal("not_found", (await Assert.ThrowsAsync<SyncApiException>(() => kim.Api.ShareChangesAsync(id, 0))).Error);
        await sam.Api.RemoveMemberAsync(id, "sam");
        Assert.Empty(await sam.Api.SharesAsync());
        Assert.Equal("bad_request", (await Assert.ThrowsAsync<SyncApiException>(() => alex.Api.RemoveMemberAsync(id, "alex"))).Error);
        await alex.Api.DeleteShareAsync(id);
        Assert.Empty(await alex.Api.SharesAsync());
    }

    [Fact]
    public async Task Secure_send_text_file_password_views_and_expiry()
    {
        var alex = await NewPerson("alex");
        var key = SyncCrypto.RandomBytes(32);
        string id = SendCrypto.Base64Url(SyncCrypto.RandomBytes(16));
        string payload = SyncCrypto.Seal(key, Encoding.UTF8.GetBytes("""{"title":"Wi-Fi","text":"otter-lamp"}"""), SendCrypto.PayloadAad(id));
        await alex.Api.CreateSendAsync(new CreateSendRequest(id, SyncCrypto.Seal(alex.DataKey, Encoding.UTF8.GetBytes("Wi-Fi for guests"), "vh-send-name"), "text", payload,
            DateTime.UtcNow.AddDays(1), 2, Convert.ToBase64String(SendCrypto.AccessSecret("guest pass", id)), 0));

        using var stranger = _s.Api();
        Assert.Equal("password_required", (await Assert.ThrowsAsync<SyncApiException>(() => stranger.OpenSendAsync(id, null))).Error);
        Assert.Equal("bad_password", (await Assert.ThrowsAsync<SyncApiException>(() => stranger.OpenSendAsync(id, Convert.ToBase64String(SendCrypto.AccessSecret("nope", id))))).Error);
        var opened = await stranger.OpenSendAsync(id, Convert.ToBase64String(SendCrypto.AccessSecret("guest pass", id)));
        Assert.Contains("otter-lamp", Encoding.UTF8.GetString(SyncCrypto.Open(key, opened.Payload, SendCrypto.PayloadAad(id))));
        Assert.Equal(1, opened.ViewsLeft);
        await stranger.OpenSendAsync(id, Convert.ToBase64String(SendCrypto.AccessSecret("guest pass", id)));
        Assert.Equal("expired", (await Assert.ThrowsAsync<SyncApiException>(() => stranger.OpenSendAsync(id, Convert.ToBase64String(SendCrypto.AccessSecret("guest pass", id))))).Error);
        var mine = await alex.Api.SendsAsync();
        Assert.True(mine.Single().Expired);
        Assert.Equal(2, mine.Single().Views);

        // A file, no password
        string fid = SendCrypto.Base64Url(SyncCrypto.RandomBytes(16));
        var fileBytes = Encoding.UTF8.GetBytes("pretend this is a PDF");
        await alex.Api.CreateSendAsync(new CreateSendRequest(fid, SyncCrypto.Seal(alex.DataKey, Encoding.UTF8.GetBytes("Lease"), "vh-send-name"), "file",
            SyncCrypto.Seal(key, Encoding.UTF8.GetBytes("""{"fileName":"lease.pdf"}"""), SendCrypto.PayloadAad(fid)), DateTime.UtcNow.AddHours(1), null, null, fileBytes.Length));
        await alex.Api.UploadSendFileAsync(fid, SyncCrypto.SealBytes(key, fileBytes, SendCrypto.FileAad(fid)));
        var o = await stranger.OpenSendAsync(fid, null);
        Assert.Equal("file", o.Kind);
        Assert.Equal(-1, o.ViewsLeft);
        var down = await stranger.DownloadSendFileAsync(fid, null);
        Assert.Equal(fileBytes, SyncCrypto.OpenBytes(key, down, SendCrypto.FileAad(fid)));

        await alex.Api.DeleteSendAsync(fid);
        Assert.Equal("not_found", (await Assert.ThrowsAsync<SyncApiException>(() => stranger.OpenSendAsync(fid, null))).Error);
        var tooLong = await Assert.ThrowsAsync<SyncApiException>(() => alex.Api.CreateSendAsync(new CreateSendRequest(SendCrypto.Base64Url(SyncCrypto.RandomBytes(16)), "v1.AAAA", "text", "v1.AAAA", DateTime.UtcNow.AddDays(60), null, null, 0)));
        Assert.Equal("bad_request", tooLong.Error);

        // The send page is served
        using var http = _s.Factory.CreateClient();
        Assert.Contains("VaultHawk Secure Send", await http.GetStringAsync("/send/" + id));
    }

    [Fact]
    public async Task Emergency_access_wait_approve_view_and_takeover()
    {
        var alex = await NewPerson("alex");
        var sam = await NewPerson("sam");
        // Alex has a record in their vault
        await alex.Api.PushAsync(new PushRequest([new PushChange("items", "bank", 1000, false, SyncAccount.SealRecord(alex.DataKey, "items", "bank", """{"Title":"Brightline Bank"}"""))]));

        var grant = await alex.Api.InviteEmergencyAsync(new CreateEmergencyRequest("sam", "takeover", 7));
        Assert.Equal("invited", grant.Status);
        Assert.Equal("bad_state", (await Assert.ThrowsAsync<SyncApiException>(() => sam.Api.EmergencyActionAsync(grant.Id, "request"))).Error);
        await sam.Api.EmergencyActionAsync(grant.Id, "accept");
        var forAlex = (await alex.Api.EmergencyAsync()).Trusted.Single();
        Assert.Equal("accepted", forAlex.Status);
        Assert.Equal(sam.PublicKey, forAlex.GranteePublicKey);
        await alex.Api.ConfirmEmergencyAsync(grant.Id, Box.Seal(forAlex.GranteePublicKey!, alex.DataKey, Box.EmergencyAad(grant.Id)));

        // Sam asks; the 7-day wait hasn't passed, so nothing yet
        await sam.Api.EmergencyActionAsync(grant.Id, "request");
        var samView = (await sam.Api.EmergencyAsync()).TrustedBy.Single();
        Assert.Equal("requested", samView.Status);
        Assert.False(samView.Available);
        Assert.Equal("not_yet", (await Assert.ThrowsAsync<SyncApiException>(() => sam.Api.EmergencyVaultAsync(grant.Id))).Error);

        // Alex says no, Sam asks again, Alex says yes
        await alex.Api.EmergencyActionAsync(grant.Id, "reject");
        Assert.Equal("confirmed", (await sam.Api.EmergencyAsync()).TrustedBy.Single().Status);
        await sam.Api.EmergencyActionAsync(grant.Id, "request");
        await alex.Api.EmergencyActionAsync(grant.Id, "approve");
        var vault = await sam.Api.EmergencyVaultAsync(grant.Id);
        var alexKey = Box.Open(sam.PrivateKey, vault.WrappedKey, Box.EmergencyAad(grant.Id));
        Assert.Equal(alex.DataKey, alexKey);
        Assert.Contains("Brightline", SyncAccount.OpenRecord(alexKey, "items", "bank", vault.Changes.Single().Payload!));

        // Takeover: Sam sets a new password for Alex's account; Alex's devices are signed out
        var salt = SyncCrypto.RandomBytes(16);
        var creds = SyncCrypto.DeriveFromPassword("sam-set-this-1", salt, 100_000);
        await sam.Api.TakeoverAsync(grant.Id, new TakeoverRequest(Convert.ToBase64String(creds.AuthSecret), Convert.ToBase64String(salt), 100_000, SyncCrypto.Seal(creds.KeyEncryptionKey, alexKey, SyncCrypto.KeyAad)));
        await Assert.ThrowsAsync<SyncApiException>(() => alex.Api.AccountAsync());
        Assert.Equal(alex.DataKey, (await SyncAccount.LoginAsync(_s.Api(), "alex", "sam-set-this-1", Pc)).DataKey);

        // View-only access can't take over; removing ends it
        var kim = await NewPerson("kim");
        var viewOnly = await kim.Api.InviteEmergencyAsync(new CreateEmergencyRequest("sam", "view", 0));
        await sam.Api.EmergencyActionAsync(viewOnly.Id, "accept");
        await kim.Api.ConfirmEmergencyAsync(viewOnly.Id, Box.Seal(sam.PublicKey, kim.DataKey, Box.EmergencyAad(viewOnly.Id)));
        await sam.Api.EmergencyActionAsync(viewOnly.Id, "request");
        Assert.True((await sam.Api.EmergencyAsync()).TrustedBy.Single(g => g.Id == viewOnly.Id).Available); // no wait
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<SyncApiException>(() => sam.Api.TakeoverAsync(viewOnly.Id, new TakeoverRequest(Convert.ToBase64String(creds.AuthSecret), Convert.ToBase64String(salt), 100_000, "v1.AAAA")))).Error);
        await kim.Api.RemoveEmergencyAsync(viewOnly.Id);
        Assert.DoesNotContain((await sam.Api.EmergencyAsync()).TrustedBy, g => g.Id == viewOnly.Id);
    }
}
