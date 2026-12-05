using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using Microsoft.Win32;
using VaultHawk.Models;

namespace VaultHawk.Services;

/// <summary>
/// How the VaultHawk browser extension talks to the app.
/// <list type="number">
/// <item>The browser starts <c>VaultHawk.exe chrome-extension://…</c> (Chrome, Edge, Brave) or
/// <c>VaultHawk.exe … vaulthawk@bytehawk.studio</c> (Firefox) as a native-messaging host, registered for the current
/// user only. In that mode VaultHawk shows no window: it just relays messages (<see cref="RunNativeHost"/>).</item>
/// <item>The relay connects to the running app over a named pipe that only this Windows account can open
/// (<see cref="Start"/>), adding which extension and browser the messages come from.</item>
/// <item>The first time a browser connects, VaultHawk asks you to allow it. Nothing is shared while VaultHawk is locked,
/// and logins are only filled on the site they were saved for.</item>
/// </list>
/// </summary>
public static class BrowserBridge
{
    public const string HostName = "com.bytehawk.vaulthawk";
    public const string ChromeExtensionId = "mljbcdhgigllhddmnjalngmmiopmopmh";
    public const string FirefoxExtensionId = "vaulthawk@bytehawk.studio";
    public static string ChromeOrigin => $"chrome-extension://{ChromeExtensionId}/";

    private static string PipeName => "VaultHawk.Browser." + (WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName);

    public static bool IsHostLaunch(string[] args) => args.Any(a => a.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase) || a == FirefoxExtensionId);

    // ===== Framing: 4-byte little-endian length + UTF-8 JSON (the browser's native messaging format) =====

    public static async Task<JsonObject?> ReadAsync(Stream s, CancellationToken ct = default)
    {
        var len = new byte[4];
        if (!await ReadExactly(s, len, ct)) return null;
        int n = BitConverter.ToInt32(len, 0);
        if (n <= 0 || n > 8 * 1024 * 1024) return null;
        var body = new byte[n];
        if (!await ReadExactly(s, body, ct)) return null;
        return JsonNode.Parse(body) as JsonObject;
    }

    private static async Task<bool> ReadExactly(Stream s, byte[] buf, CancellationToken ct)
    {
        int read = 0;
        while (read < buf.Length)
        {
            int r = await s.ReadAsync(buf.AsMemory(read), ct);
            if (r == 0) return false;
            read += r;
        }
        return true;
    }

    public static async Task WriteAsync(Stream s, JsonObject msg, CancellationToken ct = default)
    {
        var body = Encoding.UTF8.GetBytes(msg.ToJsonString());
        await s.WriteAsync(BitConverter.GetBytes(body.Length), ct);
        await s.WriteAsync(body, ct);
        await s.FlushAsync(ct);
    }

    // ===== Relay mode (started by the browser) =====

    /// <summary>Runs as the browser's native-messaging host until the browser closes the connection.</summary>
    public static int RunNativeHost(string[] args)
    {
        string origin = args.FirstOrDefault(a => a.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase))
                        ?? (args.Contains(FirefoxExtensionId) ? "moz-extension:" + FirefoxExtensionId : "unknown");
        string browser = BrowserName();
        return Task.Run(() => RelayAsync(origin, browser)).GetAwaiter().GetResult();
    }

    private static async Task<int> RelayAsync(string origin, string browser)
    {
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();
        NamedPipeClientStream? pipe = null;
        try
        {
            while (true)
            {
                var msg = await ReadAsync(stdin);
                if (msg == null) return 0; // the browser closed the connection
                var id = msg["id"]?.DeepClone();
                string type = msg["type"]?.GetValue<string>() ?? "";
                msg["_origin"] = origin;
                msg["_browser"] = browser;

                if (pipe is not { IsConnected: true })
                {
                    pipe?.Dispose();
                    pipe = await ConnectAsync(TimeSpan.FromMilliseconds(300));
                    if (pipe == null && type == "launch")
                    {
                        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true }); } catch { }
                        pipe = await ConnectAsync(TimeSpan.FromSeconds(20));
                    }
                }
                JsonObject reply;
                if (pipe == null) reply = new JsonObject { ["error"] = "not-running" };
                else
                {
                    try
                    {
                        await WriteAsync(pipe, msg);
                        reply = await ReadAsync(pipe) ?? new JsonObject { ["error"] = "not-running" };
                    }
                    catch (IOException)
                    {
                        pipe.Dispose();
                        pipe = null;
                        reply = new JsonObject { ["error"] = "not-running" };
                    }
                }
                reply["id"] = id;
                await WriteAsync(stdout, reply);
            }
        }
        catch (Exception)
        {
            return 1;
        }
        finally
        {
            pipe?.Dispose();
        }
    }

    private static async Task<NamedPipeClientStream?> ConnectAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var c = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await c.ConnectAsync((int)Math.Max(100, Math.Min(1000, (deadline - DateTime.UtcNow).TotalMilliseconds)));
                return c;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                c.Dispose();
                if (DateTime.UtcNow >= deadline) return null;
                await Task.Delay(250);
            }
        }
    }

    // Chrome starts native hosts through cmd.exe, so walk up a few parents to find the browser.
    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_BASIC_INFORMATION { public IntPtr Reserved1; public IntPtr PebBaseAddress; public IntPtr Reserved2_0; public IntPtr Reserved2_1; public IntPtr UniqueProcessId; public IntPtr InheritedFromUniqueProcessId; }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int infoClass, ref PROCESS_BASIC_INFORMATION info, int size, out int returned);

    private static string BrowserName()
    {
        try
        {
            var p = Process.GetCurrentProcess();
            for (int depth = 0; depth < 4; depth++)
            {
                var pbi = new PROCESS_BASIC_INFORMATION();
                if (NtQueryInformationProcess(p.Handle, 0, ref pbi, Marshal.SizeOf(pbi), out _) != 0) break;
                p = Process.GetProcessById(pbi.InheritedFromUniqueProcessId.ToInt32());
                switch (p.ProcessName.ToLowerInvariant())
                {
                    case "chrome": return "Google Chrome";
                    case "msedge": return "Microsoft Edge";
                    case "brave": return "Brave";
                    case "firefox": return "Firefox";
                    case "vivaldi": return "Vivaldi";
                    case "opera": return "Opera";
                }
            }
        }
        catch { }
        return "your browser";
    }

    // ===== Registering the host (for the current user; no administrator needed) =====

    /// <summary>Writes the native-messaging host files and registry entries pointing at this VaultHawk.exe.</summary>
    public static void RegisterHosts()
    {
        try
        {
            string exe = Environment.ProcessPath ?? "";
            if (exe.Length == 0) return;
            Directory.CreateDirectory(AppSettings.Root);
            string chromeJson = Path.Combine(AppSettings.Root, HostName + ".json");
            string firefoxJson = Path.Combine(AppSettings.Root, HostName + ".firefox.json");
            var common = new JsonObject { ["name"] = HostName, ["description"] = "VaultHawk password manager", ["path"] = exe, ["type"] = "stdio" };
            var chrome = (JsonObject)common.DeepClone();
            chrome["allowed_origins"] = new JsonArray(ChromeOrigin);
            var firefox = (JsonObject)common.DeepClone();
            firefox["allowed_extensions"] = new JsonArray(FirefoxExtensionId);
            var opts = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(chromeJson, chrome.ToJsonString(opts));
            File.WriteAllText(firefoxJson, firefox.ToJsonString(opts));
            foreach (var key in new[] { @"Software\Google\Chrome", @"Software\Microsoft\Edge", @"Software\BraveSoftware\Brave-Browser", @"Software\Chromium", @"Software\Vivaldi" })
                using (var k = Registry.CurrentUser.CreateSubKey($@"{key}\NativeMessagingHosts\{HostName}")) k.SetValue("", chromeJson);
            using (var k = Registry.CurrentUser.CreateSubKey($@"Software\Mozilla\NativeMessagingHosts\{HostName}")) k.SetValue("", firefoxJson);
            IsRegistered = true;
        }
        catch
        {
            IsRegistered = false;
        }
    }

    public static bool IsRegistered { get; private set; }

    // ===== Server (inside the running app) =====

    private static CancellationTokenSource? _cts;

    /// <summary>Starts listening for the extension (a few connections at once, one per browser).</summary>
    public static void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        for (int i = 0; i < 4; i++) _ = Task.Run(() => ListenAsync(ct));
    }

    public static void Stop() => _cts?.Cancel();

    private static async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(ct);
                while (server.IsConnected && !ct.IsCancellationRequested)
                {
                    var msg = await ReadAsync(server, ct);
                    if (msg == null) break;
                    JsonObject reply;
                    try
                    {
                        reply = await Application.Current.Dispatcher.InvokeAsync(() => HandleAsync(msg)).Task.Unwrap();
                    }
                    catch (Exception ex)
                    {
                        reply = new JsonObject { ["error"] = ex.Message };
                    }
                    await WriteAsync(server, reply, ct);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception) { await Task.Delay(500, ct).ContinueWith(_ => { }); }
        }
    }

    // ===== Requests =====

    /// <summary>Raised when a browser was allowed or removed.</summary>
    public static event EventHandler? PairingsChanged;

    public static string Key(JsonObject msg) => $"{msg["_origin"]?.GetValue<string>()}|{msg["_browser"]?.GetValue<string>()}";

    private static string S(JsonObject m, string name) => m[name]?.GetValue<string>() ?? "";

    private static JsonObject Error(string code, string? message = null) => new() { ["error"] = code, ["message"] = message ?? code };

    /// <summary>Handles one request from the extension (on the UI thread). Public for the self-test.</summary>
    public static async Task<JsonObject> HandleAsync(JsonObject msg)
    {
        string type = S(msg, "type");
        string origin = S(msg, "_origin");
        if (origin != ChromeOrigin && origin != "moz-extension:" + FirefoxExtensionId) return Error("unknown-extension");
        bool paired = App.Settings.BrowserPairings.Contains(Key(msg));

        switch (type)
        {
            case "hello":
            case "launch":
                return new JsonObject
                {
                    ["ok"] = true, ["version"] = App.VersionText, ["paired"] = paired,
                    ["locked"] = Vault.IsLocked, ["sample"] = Vault.IsSample,
                };
            case "pair":
                if (paired) return new JsonObject { ["paired"] = true };
                MainWindow.Instance?.BringToFront();
                bool ok = SelfTest.IsRunning || new Views.BrowserPairDialog(S(msg, "_browser")).ShowDialog() == true;
                if (ok)
                {
                    App.Settings.BrowserPairings.Add(Key(msg));
                    App.Settings.Save();
                    PairingsChanged?.Invoke(null, EventArgs.Empty);
                    Toaster.Show($"The VaultHawk extension in {S(msg, "_browser")} can now use your vault.");
                }
                return new JsonObject { ["paired"] = ok };
            case "unlock":
                MainWindow.Instance?.BringToFront();
                return new JsonObject { ["ok"] = true };
        }

        if (!paired) return Error("not-paired", "Connect the extension to VaultHawk first.");
        if (Vault.IsLocked) return Error("locked", "VaultHawk is locked.");

        switch (type)
        {
            case "match":
            {
                string url = S(msg, "url");
                var items = Vault.Items.Where(i => i.Kind == ItemKind.Login && Domains.SameSite(i.Website, url))
                    .OrderByDescending(i => i.LastUsed).Select(Summary).ToList();
                return new JsonObject { ["items"] = new JsonArray(items.ToArray<JsonNode?>()) };
            }
            case "search":
            {
                string q = S(msg, "query");
                var items = Vault.Items.Where(i => i.Kind == ItemKind.Login && (q.Length == 0 || i.Matches(q)))
                    .OrderByDescending(i => i.LastUsed).Take(25).Select(Summary).ToList();
                return new JsonObject { ["items"] = new JsonArray(items.ToArray<JsonNode?>()) };
            }
            case "credentials":
            {
                var item = Vault.Find(S(msg, "itemId"));
                if (item == null || item.Deleted != null) return Error("not-found");
                string url = S(msg, "url");
                // Only for the site it was saved for, unless the person picked it from a search in the popup (it asks first).
                if (!Domains.SameSite(item.Website, url) && msg["confirmed"]?.GetValue<bool>() != true) return Error("wrong-site", $"{item.Title} was saved for a different website.");
                Vault.Touch(item);
                return new JsonObject
                {
                    ["username"] = item.Username ?? "", ["password"] = item.Password ?? "",
                    ["totp"] = item.TotpSecret != null ? Totp.Now(item.TotpSecret) : null,
                    ["title"] = item.Title,
                };
            }
            case "totp":
            {
                var item = Vault.Find(S(msg, "itemId"));
                if (item?.TotpSecret == null) return Error("no-totp");
                return new JsonObject { ["totp"] = Totp.Now(item.TotpSecret), ["secondsLeft"] = Totp.SecondsLeft };
            }
            case "cards":
                return new JsonObject { ["items"] = new JsonArray(Vault.Items.Where(i => i.Kind == ItemKind.Card).Select(Summary).ToArray<JsonNode?>()) };
            case "identities":
                return new JsonObject { ["items"] = new JsonArray(Vault.Items.Where(i => i.Kind == ItemKind.Identity).Select(Summary).ToArray<JsonNode?>()) };
            case "card":
            {
                var item = Vault.Find(S(msg, "itemId"));
                if (item?.Kind != ItemKind.Card) return Error("not-found");
                string F(string l) => item.Fields.FirstOrDefault(f => f.Label == l)?.Value ?? "";
                var exp = F("Expires").Replace(" ", "").Split('/');
                Vault.Touch(item);
                return new JsonObject
                {
                    ["name"] = F("Cardholder"), ["number"] = new string(F("Number").Where(char.IsDigit).ToArray()),
                    ["expMonth"] = exp.Length > 0 ? exp[0].PadLeft(2, '0') : "", ["expYear"] = exp.Length > 1 ? (exp[1].Length == 2 ? "20" + exp[1] : exp[1]) : "",
                    ["code"] = F("Security code"),
                };
            }
            case "identity":
            {
                var item = Vault.Find(S(msg, "itemId"));
                if (item?.Kind != ItemKind.Identity) return Error("not-found");
                string F(string l) => item.Fields.FirstOrDefault(f => f.Label == l)?.Value ?? "";
                var names = F("Full name").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var address = F("Address").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                Vault.Touch(item);
                return new JsonObject
                {
                    ["name"] = F("Full name"), ["given"] = names.FirstOrDefault() ?? "", ["family"] = names.Length > 1 ? names[^1] : "",
                    ["email"] = F("Email"), ["phone"] = F("Phone"), ["address"] = F("Address"),
                    ["street"] = address.ElementAtOrDefault(0) ?? "", ["city"] = address.ElementAtOrDefault(1) ?? "",
                    ["region"] = (address.ElementAtOrDefault(2) ?? "").Split(' ').FirstOrDefault() ?? "",
                    ["postal"] = (address.ElementAtOrDefault(2) ?? "").Split(' ').Skip(1).FirstOrDefault() ?? "",
                };
            }
            case "generate":
                return new JsonObject { ["password"] = PasswordGenerator.Generate(new GeneratorOptions { Length = Math.Max(16, App.Settings.Generator.Length), Upper = true, Lower = true, Digits = true, Symbols = App.Settings.Generator.Symbols }) };
            case "checkSave":
            {
                var (status, _) = FindForSave(S(msg, "url"), S(msg, "username"), S(msg, "password"));
                return new JsonObject { ["status"] = status };
            }
            case "save":
                return Save(S(msg, "url"), S(msg, "username"), S(msg, "password"), S(msg, "title"));
            case "passkeyCreate":
            {
                string rpId = S(msg, "rpId"), originUrl = S(msg, "origin");
                if (Domains.Host(originUrl) is not { } host || !Passkeys.RpIdAllowed(rpId, host)) return Error("bad-rp", "That site can't make a passkey for " + rpId + ".");
                var exclude = msg["exclude"] is JsonArray ex ? ex.Select(x => x?.GetValue<string>() ?? "") : null;
                try
                {
                    var r = Passkeys.Create(rpId, S(msg, "rpName"), S(msg, "userId"), S(msg, "userName"), S(msg, "displayName"), exclude);
                    Toaster.Show($"Passkey for {rpId} saved in VaultHawk.");
                    return new JsonObject
                    {
                        ["credentialId"] = r.CredentialId, ["attestationObject"] = r.AttestationObject,
                        ["authenticatorData"] = r.AuthenticatorData, ["publicKey"] = r.PublicKeySpki, ["publicKeyAlgorithm"] = -7,
                    };
                }
                catch (InvalidOperationException e) { return Error("excluded", e.Message); }
            }
            case "passkeyList":
            {
                string rpId = S(msg, "rpId");
                if (Domains.Host(S(msg, "origin")) is not { } host || !Passkeys.RpIdAllowed(rpId, host)) return Error("bad-rp");
                var allow = msg["allow"] is JsonArray al ? al.Select(x => x?.GetValue<string>() ?? "").ToList() : null;
                var list = Passkeys.For(rpId, allow).Select(x => (JsonNode?)new JsonObject
                {
                    ["credentialId"] = x.Passkey.CredentialId, ["userName"] = x.Passkey.UserName, ["title"] = x.Item.Title,
                }).ToArray();
                return new JsonObject { ["passkeys"] = new JsonArray(list) };
            }
            case "passkeyGet":
            {
                string rpId = S(msg, "rpId");
                if (Domains.Host(S(msg, "origin")) is not { } host || !Passkeys.RpIdAllowed(rpId, host)) return Error("bad-rp");
                try
                {
                    var r = Passkeys.Get(S(msg, "credentialId"), rpId, Passkeys.FromB64Url(S(msg, "clientDataJSON")));
                    return new JsonObject { ["credentialId"] = r.CredentialId, ["authenticatorData"] = r.AuthenticatorData, ["signature"] = r.Signature, ["userHandle"] = r.UserHandle };
                }
                catch (InvalidOperationException e) { return Error("not-found", e.Message); }
            }
        }
        await Task.CompletedTask;
        return Error("unknown-request");
    }

    private static JsonObject Summary(VaultItem i) => new()
    {
        ["id"] = i.Id, ["title"] = i.Title, ["subtitle"] = i.Subtitle, ["username"] = i.Username ?? "",
        ["hasTotp"] = i.TotpSecret != null, ["passkeys"] = i.Passkeys.Count, ["color"] = i.Color, ["monogram"] = i.Monogram,
    };

    /// <summary>"new", "changed" or "same", and the login it would update.</summary>
    public static (string Status, VaultItem? Item) FindForSave(string url, string username, string password)
    {
        if (password.Length == 0 || Domains.Host(url) == null) return ("same", null);
        var item = Vault.Items.Where(i => i.Kind == ItemKind.Login && Domains.SameSite(i.Website, url))
            .FirstOrDefault(i => string.Equals(i.Username ?? "", username, StringComparison.OrdinalIgnoreCase));
        if (item == null) return ("new", null);
        return (item.Password == password ? "same" : "changed", item);
    }

    private static JsonObject Save(string url, string username, string password, string title)
    {
        var (status, existing) = FindForSave(url, username, password);
        if (status == "same") return new JsonObject { ["result"] = "unchanged" };
        if (existing != null)
        {
            var copy = existing.Clone();
            if (!string.IsNullOrEmpty(copy.Password))
            {
                copy.PasswordHistory.Insert(0, new PasswordHistoryEntry(copy.Password, DateTime.Now));
                if (copy.PasswordHistory.Count > 10) copy.PasswordHistory.RemoveRange(10, copy.PasswordHistory.Count - 10);
            }
            copy.Password = password;
            copy.PasswordChanged = copy.Modified = copy.LastUsed = DateTime.Now;
            Vault.Upsert(copy);
            Toaster.Show($"Updated the password for {copy.Title}.");
            return new JsonObject { ["result"] = "updated", ["itemId"] = copy.Id };
        }
        var host = Domains.Host(url)!;
        var name = title.Length > 0 ? title : (Domains.Registrable(host) ?? host);
        var origin = new Uri(url.Contains("://") ? url : "https://" + url).GetLeftPart(UriPartial.Authority);
        var item = new VaultItem
        {
            Kind = ItemKind.Login, Title = name, Username = username.Length > 0 ? username : null, Password = password,
            Website = origin, Folder = "Personal", Color = Kinds.ColorFor(name), PasswordChanged = DateTime.Now,
        };
        item.Subtitle = Kinds.MakeSubtitle(item);
        Vault.Upsert(item);
        Toaster.Show($"Saved {name} to VaultHawk.");
        return new JsonObject { ["result"] = "added", ["itemId"] = item.Id };
    }

    public static void Unpair(string key)
    {
        App.Settings.BrowserPairings.Remove(key);
        App.Settings.Save();
        PairingsChanged?.Invoke(null, EventArgs.Empty);
    }
}
