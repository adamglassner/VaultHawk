using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using VaultHawk.Models;
using VaultHawk.Sync;
using VaultHawk.Views;

namespace VaultHawk.Services;

/// <summary>
/// Sync checks against a real VaultHawk Server (CI starts one and sets VH_TEST_SERVER, VH_TEST_ADMIN_USER and
/// VH_TEST_ADMIN_PASSWORD). The vault signs in as one person; a second "device" and a second person (bob) are played
/// with the protocol library directly, so both sides of every exchange are checked.
/// </summary>
public static partial class SelfTest
{
    private static async Task SyncChecksAsync(MainWindow window)
    {
        await Check("sync pages without a server", async () =>
        {
            foreach (var (key, type) in new[] { ("devices", typeof(DevicesView)), ("sharing", typeof(SharingView)), ("send", typeof(SendsView)), ("emergency", typeof(EmergencyView)) })
            {
                window.GoTo(key, force: true);
                await Idle();
                Expect(window.CurrentPage?.GetType() == type, $"{key} page");
            }
        });

        string? server = Environment.GetEnvironmentVariable("VH_TEST_SERVER");
        if (string.IsNullOrEmpty(server))
        {
            Write("SKIP  sync with VaultHawk Server (VH_TEST_SERVER not set)");
            return;
        }
        var device = new DeviceInfo("Self-test device 2", "Windows", "test");
        string suffix = Guid.NewGuid().ToString("N")[..6];
        string alice = "alice" + suffix, bob = "bob" + suffix;
        const string alicePw = "alice-account-pass-1", bobPw = "bob-account-pass-22";
        using var other = new SyncApiClient(server);   // alice's second device
        using var bobApi = new SyncApiClient(server);
        byte[] otherKey = [], bobPriv = [];

        await Check("sync: open signup on the test server", async () =>
        {
            var cookies = new CookieContainer();
            using var http = new HttpClient(new HttpClientHandler { CookieContainer = cookies }) { BaseAddress = SyncApiClient.NormalizeUrl(server) };
            http.DefaultRequestHeaders.Add("X-VaultHawk", "admin");
            var login = await http.PostAsJsonAsync("admin/api/login", new { username = Environment.GetEnvironmentVariable("VH_TEST_ADMIN_USER"), password = Environment.GetEnvironmentVariable("VH_TEST_ADMIN_PASSWORD") });
            Expect(login.IsSuccessStatusCode, $"admin sign-in: {(int)login.StatusCode}");
            var put = await http.PutAsJsonAsync("admin/api/settings", new { openSignup = true });
            Expect(put.IsSuccessStatusCode, $"settings: {(int)put.StatusCode}");
        });

        await Check("sync: create an account and send the vault up", async () =>
        {
            Vault.Upsert(new VaultItem { Kind = ItemKind.Login, Title = "Synced login", Username = "sync", Password = "Up-And-Down-42!", Subtitle = "sync" });
            var (error, recovery) = await SyncService.SignInAsync(server, alice, alicePw, create: true, invite: null);
            Expect(error == null, error ?? "");
            Expect(recovery != null && SyncService.SignedIn && SyncService.State!.PublicKey != null && SyncService.State.PrivateKey != null, "account, keys and recovery key");
            Expect(SyncService.State.LastError == null && SyncService.State.LastSync != null, "first sync: " + SyncService.State.LastError);

            var signed = await SyncAccount.LoginAsync(other, alice, alicePw, device);
            otherKey = signed.DataKey;
            Expect(Convert.ToBase64String(otherKey) == SyncService.State.DataKey, "same data key on both devices");
            var items = await PullItems(other, otherKey);
            int mine = Vault.AllItems.Count(i => i.ShareId == null);
            Expect(items.Count == mine && mine > 0, $"server has {items.Count} items, vault has {mine}");
            Expect(items.Values.Any(i => i.Title == "Synced login" && i.Password == "Up-And-Down-42!"), "item contents");
        });

        await Check("sync: changes from another device come down (edit, add, delete)", async () =>
        {
            var items = await PullItems(other, otherKey);
            var edit = items.Values.First(i => i.Title == "Synced login");
            edit.Title = "Synced login (edited elsewhere)";
            edit.Modified = DateTime.Now.AddSeconds(2);
            var added = new VaultItem { Kind = ItemKind.Note, Title = "Made on device 2", Notes = "hello", Modified = DateTime.Now };
            var gone = items.Values.First(i => i.Id != edit.Id);
            var changes = new List<PushChange>
            {
                Sealed(otherKey, edit), Sealed(otherKey, added),
                new("items", gone.Id, SyncService.Ms(DateTime.Now.AddSeconds(3)), true, null),
            };
            var r = await other.PushAsync(new PushRequest(changes));
            Expect(r.Results.All(x => x.Status == "ok"), string.Join(",", r.Results.Select(x => x.Status)));
            Expect(await SyncService.SyncNowAsync() == null, "sync");
            Expect(Vault.Find(edit.Id)?.Title == "Synced login (edited elsewhere)", "edit came down");
            Expect(Vault.Find(added.Id)?.Notes == "hello", "new item came down");
            Expect(Vault.Find(gone.Id) == null, "deleted item removed");
        });

        await Check("sync: changes here go up", async () =>
        {
            var item = Vault.Items.First(i => i.Title == "Made on device 2").Clone();
            item.Notes = "edited on this PC";
            item.Modified = DateTime.Now.AddSeconds(5);
            Vault.Upsert(item);
            Expect(await SyncService.SyncNowAsync() == null, "sync");
            var items = await PullItems(other, otherKey);
            Expect(items.TryGetValue(item.Id, out var up) && up.Notes == "edited on this PC", "edit went up");
        });

        await Check("sharing: collection, invite, shared item both ways, roles", async () =>
        {
            var (signedBob, _) = await SyncAccount.RegisterAsync(bobApi, bob, bobPw, null, device);
            var (pub, priv) = Box.NewKeyPair();
            bobPriv = priv;
            await bobApi.SetKeysAsync(new SetKeysRequest(pub, SyncCrypto.Seal(signedBob.DataKey, priv, Box.PrivateKeyAad)));

            Expect(await SyncService.CreateShareAsync("Family") == null, "create");
            string shareId = SyncService.State!.Shares.Single().Key;
            Expect(await SyncService.InviteAsync(shareId, bob, "editor") == null, "invite");
            var item = Vault.Items.First(i => i.Title.StartsWith("Synced login"));
            SyncService.MoveToShare(item, shareId);
            Expect(await SyncService.SyncNowAsync() == null, "sync");
            Expect(Vault.Find(item.Id)?.ShareId == shareId && Vault.Find(item.Id)?.Collection == "Family", "item is in the collection");
            Expect(!(await PullItems(other, otherKey)).ContainsKey(item.Id), "moved out of the personal vault on the server");

            var share = (await bobApi.SharesAsync()).Single();
            Expect(share.Role == "editor" && share.Name == "Family", "bob sees the collection");
            var key = Box.Open(bobPriv, share.WrappedKey, Box.ShareKeyAad(shareId));
            var changes = await bobApi.ShareChangesAsync(shareId, 0);
            var ch = changes.Changes.Single(c => c.Id == item.Id && !c.Deleted);
            var bobsCopy = VaultFile.DeserializeItem(Encoding.UTF8.GetString(SyncCrypto.Open(key, ch.Payload!, Box.ShareRecordAad(shareId, item.Id))))!;
            Expect(bobsCopy.Password == "Up-And-Down-42!", "bob can read it");

            bobsCopy.Password = "Changed-By-Bob-9!";
            bobsCopy.Modified = DateTime.Now.AddSeconds(8);
            var push = await bobApi.SharePushAsync(shareId, new PushRequest([new PushChange("items", item.Id, SyncService.Ms(bobsCopy.Modified), false,
                SyncCrypto.Seal(key, Encoding.UTF8.GetBytes(VaultFile.SerializeItem(bobsCopy)), Box.ShareRecordAad(shareId, item.Id)))]));
            Expect(push.Results.Single().Status == "ok", "bob's push");
            Expect(await SyncService.SyncNowAsync() == null, "sync");
            Expect(Vault.Find(item.Id)?.Password == "Changed-By-Bob-9!", "bob's change came down");

            Expect(await SyncService.ShareActionAsync(a => a.ChangeRoleAsync(shareId, bob, "viewer")) == null, "change role");
            Expect((await bobApi.SharesAsync()).Single().Role == "viewer", "bob is view-only now");
            bool refused = false;
            try { await bobApi.SharePushAsync(shareId, new PushRequest([new PushChange("items", item.Id, SyncService.Ms(DateTime.Now.AddSeconds(9)), true, null)])); }
            catch (SyncApiException) { refused = true; }
            Expect(refused, "a viewer must not be able to change items");

            window.GoTo("sharing", force: true);
            await Idle();
            Expect(window.CurrentPage is SharingView, "sharing page");

            Expect(await SyncService.DeleteShareAsync(shareId) == null, "delete collection");
            Expect(Vault.Find(item.Id) is { ShareId: null, Collection: "My vault" }, "items come back to the personal vault");
            Expect((await bobApi.SharesAsync()).Count == 0, "bob lost access");
            Expect((await PullItems(other, otherKey)).ContainsKey(item.Id), "item back in the personal vault on the server");
        });

        await Check("secure send: text with a password, opened like a browser would", async () =>
        {
            string link = await SyncService.CreateSendAsync("Wi-Fi for guests", "network: Harbor, password: tide-pool-7", null, TimeSpan.FromDays(1), 2, "open-sesame");
            var uri = new Uri(link);
            string id = uri.AbsolutePath.Split('/').Last();
            var key = SendCrypto.FromBase64Url(uri.Fragment.TrimStart('#'));
            Expect(uri.AbsolutePath.StartsWith("/send/") && key.Length == 32, "link shape: " + link);
            using var anon = new SyncApiClient(server);
            bool refused = false;
            try { await anon.OpenSendAsync(id, null); } catch (SyncApiException) { refused = true; }
            Expect(refused, "opened without the password");
            var opened = await anon.OpenSendAsync(id, Convert.ToBase64String(SendCrypto.AccessSecret("open-sesame", id)));
            var json = Encoding.UTF8.GetString(SyncCrypto.Open(key, opened.Payload, SendCrypto.PayloadAad(id)));
            Expect(json.Contains("tide-pool-7"), "contents");
            var list = await SyncService.SendsAsync();
            Expect(list.Single().Name == "Wi-Fi for guests" && list.Single().Summary.Views == 1, "listed with one view");
            window.GoTo("send", force: true);
            await Idle();
            Expect(await SyncService.DeleteSendAsync(id) == null && (await SyncService.SendsAsync()).Count == 0, "delete");
        });

        await Check("emergency access: invite, accept, confirm, request, approve, open, take over", async () =>
        {
            Expect(await SyncService.InviteEmergencyAsync(bob, "takeover", 7) == null, "invite");
            var g = (await bobApi.EmergencyAsync()).TrustedBy.Single();
            await bobApi.EmergencyActionAsync(g.Id, "accept");
            Expect(await SyncService.SyncNowAsync() == null, "sync confirms");
            Expect((await bobApi.EmergencyAsync()).TrustedBy.Single().Status == "confirmed", "confirmed by alice's vault");
            await bobApi.EmergencyActionAsync(g.Id, "request");
            var mine = (await SyncService.EmergencyAsync()).Trusted.Single();
            Expect(mine.Status == "requested" && !mine.Available, "waiting");
            Expect(await SyncService.EmergencyActionAsync(g.Id, "approve") == null, "approve");
            var vault = await bobApi.EmergencyVaultAsync(g.Id);
            var key = Box.Open(bobPriv, vault.WrappedKey, Box.EmergencyAad(g.Id));
            Expect(Convert.ToBase64String(key) == SyncService.State!.DataKey, "bob gets the data key");
            int readable = vault.Changes.Count(c => c.Payload != null && VaultFile.DeserializeItem(Encoding.UTF8.GetString(SyncCrypto.Open(key, c.Payload, SyncCrypto.RecordAad("items", c.Id)))) != null);
            Expect(readable == Vault.AllItems.Count(i => i.ShareId == null), $"{readable} readable items");

            window.GoTo("emergency", force: true);
            await Idle();

            // Take over: bob sets a new password for alice's account; the old one stops working, the data key is kept.
            var salt = SyncCrypto.RandomBytes(16);
            var creds = SyncCrypto.DeriveFromPassword("new-alice-pass-333", salt, 100_000);
            await bobApi.TakeoverAsync(g.Id, new TakeoverRequest(Convert.ToBase64String(creds.AuthSecret), Convert.ToBase64String(salt), 100_000, SyncCrypto.Seal(creds.KeyEncryptionKey, key, SyncCrypto.KeyAad)));
            using var fresh = new SyncApiClient(server);
            var back = await SyncAccount.LoginAsync(fresh, alice, "new-alice-pass-333", device);
            Expect(back.DataKey.SequenceEqual(key), "same data key after takeover");
            Expect(await SyncService.SyncNowAsync() != null && SyncService.State!.NeedsSignIn, "this PC is signed out after the takeover");
        });

        await Check("devices page and signing out", async () =>
        {
            window.GoTo("devices", force: true);
            await Idle();
            Expect(window.CurrentPage is DevicesView, "devices page");
            await SyncService.SignOutAsync();
            Expect(!SyncService.SignedIn && Vault.Sync == null, "signed out");
            Expect(Vault.Items.Any(i => i.Title.StartsWith("Synced login")), "own items stay");
        });
    }

    private static PushChange Sealed(byte[] key, VaultItem item) =>
        new("items", item.Id, SyncService.Ms(item.Modified), false, SyncCrypto.Seal(key, Encoding.UTF8.GetBytes(VaultFile.SerializeItem(item)), SyncCrypto.RecordAad("items", item.Id)));

    private static async Task<Dictionary<string, VaultItem>> PullItems(SyncApiClient api, byte[] key)
    {
        var result = new Dictionary<string, VaultItem>();
        long since = 0;
        while (true)
        {
            var r = await api.ChangesAsync(since);
            foreach (var c in r.Changes.Where(c => c.Collection == "items"))
            {
                if (c.Deleted) result.Remove(c.Id);
                else if (VaultFile.DeserializeItem(Encoding.UTF8.GetString(SyncCrypto.Open(key, c.Payload!, SyncCrypto.RecordAad("items", c.Id)))) is { } item) result[c.Id] = item;
                since = Math.Max(since, c.Seq);
            }
            if (!r.More) break;
        }
        return result;
    }
}
