using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using VaultHawk.Models;

namespace VaultHawk.Services;

/// <summary>What an import found, before anything is added.</summary>
public sealed class ImportResult
{
    public required string Source { get; init; }
    public List<VaultItem> Items { get; } = [];
    /// <summary>Rows that couldn't be used, with why.</summary>
    public List<string> Skipped { get; } = [];
}

/// <summary>
/// Reads exports from other password managers and browsers. Every CSV goes through one parser that matches columns by
/// name, which covers Chrome, Edge, Firefox, Bitwarden, 1Password, LastPass, Dashlane, KeePass, KeePassXC and most
/// others. Bitwarden JSON, 1Password .1pux, KeePass XML and VaultHawk JSON have their own readers. Encrypted VaultHawk
/// backups are read by <see cref="Vault.ReadBackupAsync"/>.
/// </summary>
public static class Importer
{
    public const string FileFilter =
        "All supported exports|*.csv;*.json;*.1pux;*.xml;*.vaulthawk|" +
        "CSV (browsers, LastPass, Dashlane, KeePassXC, 1Password, Bitwarden…)|*.csv|" +
        "Bitwarden or VaultHawk JSON|*.json|1Password export (.1pux)|*.1pux|KeePass XML|*.xml|VaultHawk backup|*.vaulthawk";

    public static bool IsEncryptedBackup(string path) => path.EndsWith(".vaulthawk", StringComparison.OrdinalIgnoreCase);

    public static ImportResult Read(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".1pux") return OnePux(path);
        string text = File.ReadAllText(path, Encoding.UTF8).TrimStart('﻿');
        if (ext == ".xml" || text.TrimStart().StartsWith("<")) return KeePassXml(text);
        if (ext == ".json" || text.TrimStart().StartsWith("{") || text.TrimStart().StartsWith("["))
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("format", out var f) && f.GetString() == "VaultHawk JSON")
                return VaultHawkJson(text);
            if (doc.RootElement.TryGetProperty("encrypted", out var enc) && enc.ValueKind == JsonValueKind.True)
                throw new InvalidDataException("That's an encrypted Bitwarden export. Export again from Bitwarden as \"JSON\" (not \"JSON (Encrypted)\").");
            return Bitwarden(doc.RootElement);
        }
        return Csv(text);
    }

    // ===== CSV =====

    /// <summary>RFC 4180 CSV: quoted fields, doubled quotes, newlines inside quotes; comma, semicolon or tab separated.</summary>
    public static List<List<string>> ParseCsv(string text)
    {
        char sep = DetectSeparator(text);
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = false;
                }
                else field.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == sep) { row.Add(field.ToString()); field.Clear(); }
            else if (c == '\r') { }
            else if (c == '\n')
            {
                row.Add(field.ToString()); field.Clear();
                if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
                row = [];
            }
            else field.Append(c);
        }
        row.Add(field.ToString());
        if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
        return rows;
    }

    private static char DetectSeparator(string text)
    {
        var first = text.Split('\n')[0];
        int commas = first.Count(c => c == ','), semis = first.Count(c => c == ';'), tabs = first.Count(c => c == '\t');
        return tabs > commas && tabs > semis ? '\t' : semis > commas ? ';' : ',';
    }

    private static readonly Dictionary<string, string[]> Columns = new()
    {
        ["title"] = ["name", "title", "account", "item name", "entry"],
        ["url"] = ["url", "login_uri", "website", "web site", "uri", "login url", "address", "origin", "hostname", "site"],
        ["username"] = ["username", "login_username", "login name", "login", "user", "user name", "email", "e-mail", "username1"],
        ["password"] = ["password", "login_password", "pass", "pwd"],
        ["notes"] = ["notes", "note", "extra", "comments", "comment", "description"],
        ["totp"] = ["totp", "login_totp", "otp", "otpauth", "otpsecret", "one-time password", "2fa", "authenticator key"],
        ["folder"] = ["folder", "group", "grouping", "category", "vault"],
        ["favorite"] = ["favorite", "fav", "favourite", "starred"],
        ["tags"] = ["tags", "labels"],
        ["type"] = ["type"],
    };

    public static ImportResult Csv(string text)
    {
        var rows = ParseCsv(text);
        if (rows.Count < 2) throw new InvalidDataException("That CSV file has no rows to import.");
        var header = rows[0].Select(h => h.Trim().Trim('"').ToLowerInvariant()).ToList();
        int Col(string key) => Columns[key].Select(n => header.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
        int title = Col("title"), url = Col("url"), user = Col("username"), pass = Col("password"), notes = Col("notes"),
            totp = Col("totp"), folder = Col("folder"), fav = Col("favorite"), tags = Col("tags"), type = Col("type");
        if (pass < 0 && user < 0 && notes < 0)
            throw new InvalidDataException("VaultHawk couldn't find username, password or notes columns in that CSV. The first row should name the columns.");

        string source = header.Contains("httprealm") ? "Firefox"
            : header.Contains("login_uri") ? "Bitwarden"
            : header.Contains("grouping") ? "LastPass"
            : header.Contains("username2") ? "Dashlane"
            : header.Contains("otpauth") ? "1Password"
            : header.SequenceEqual(new[] { "name", "url", "username", "password", "note" }) || header.SequenceEqual(new[] { "name", "url", "username", "password" }) ? "Chrome or Edge"
            : header.Contains("group") && header.Contains("title") ? "KeePass / KeePassXC"
            : "CSV";
        var result = new ImportResult { Source = source };
        var known = new HashSet<int> { title, url, user, pass, notes, totp, folder, fav, tags, type };

        for (int r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            string Get(int i) => i >= 0 && i < row.Count ? row[i].Trim() : "";
            string t = Get(title), u = Get(url), name = Get(user), p = Get(pass), n = Get(notes);
            if (t.Length == 0 && u.Length == 0 && name.Length == 0 && p.Length == 0 && n.Length == 0) continue;

            bool isNote = Get(type).Equals("note", StringComparison.OrdinalIgnoreCase) || Get(type).Equals("securenote", StringComparison.OrdinalIgnoreCase)
                          || (source == "LastPass" && u == "http://sn");
            var item = new VaultItem
            {
                Kind = isNote ? ItemKind.Note : ItemKind.Login,
                Title = t.Length > 0 ? t : HostOf(u) ?? (name.Length > 0 ? name : "Imported item"),
                Notes = n,
                Folder = Get(folder).Length > 0 ? Get(folder).Replace('\\', '/').Split('/').Last() : "",
                Favorite = Get(fav) is "1" or "true" or "True" or "yes" or "TRUE",
                Tags = Get(tags).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            };
            if (!isNote)
            {
                item.Username = Empty(name);
                item.Password = Empty(p);
                item.Website = Empty(u == "http://sn" ? "" : u);
                if (Get(totp).Length > 0)
                {
                    var secret = Totp.Normalize(Get(totp), out _);
                    if (secret != null) item.TotpSecret = secret;
                    else item.Fields.Add(new Field("One-time code (couldn't read)", Get(totp), true, true));
                }
                if (item.Password != null) item.PasswordChanged = DateTime.Now;
            }
            // Keep any other non-empty columns as extra fields.
            for (int c = 0; c < header.Count && c < row.Count; c++)
            {
                if (known.Contains(c) || row[c].Trim().Length == 0) continue;
                if (header[c] is "guid" or "timecreated" or "timelastused" or "timepasswordchanged" or "formactionorigin" or "httprealm" or "reprompt" or "archived" or "icon" or "last modified" or "created" or "username2" or "username3") continue;
                item.Fields.Add(new Field(Cap(rows[0][c].Trim()), row[c].Trim(), Secret: header[c].Contains("pin") || header[c].Contains("secret")));
            }
            result.Items.Add(Finish(item));
        }
        return result;
    }

    // ===== Bitwarden JSON =====

    private static ImportResult Bitwarden(JsonElement root)
    {
        var result = new ImportResult { Source = "Bitwarden" };
        var folders = new Dictionary<string, string>();
        if (root.TryGetProperty("folders", out var fs))
            foreach (var f in fs.EnumerateArray())
                if (Str(f, "id") is { } id) folders[id] = Str(f, "name") ?? "";
        if (!root.TryGetProperty("items", out var items)) throw new InvalidDataException("That JSON file isn't a Bitwarden or VaultHawk export.");
        foreach (var it in items.EnumerateArray())
        {
            int type = it.TryGetProperty("type", out var tp) ? tp.GetInt32() : 1;
            var item = new VaultItem
            {
                Title = Str(it, "name") ?? "Imported item",
                Notes = Str(it, "notes") ?? "",
                Favorite = it.TryGetProperty("favorite", out var fv) && fv.ValueKind == JsonValueKind.True,
                Folder = Str(it, "folderId") is { } fid && folders.TryGetValue(fid, out var fn) ? fn : "",
            };
            switch (type)
            {
                case 1 when it.TryGetProperty("login", out var l):
                    item.Kind = ItemKind.Login;
                    item.Username = Empty(Str(l, "username"));
                    item.Password = Empty(Str(l, "password"));
                    if (Str(l, "totp") is { Length: > 0 } t) item.TotpSecret = Totp.Normalize(t, out _);
                    if (l.TryGetProperty("uris", out var uris) && uris.ValueKind == JsonValueKind.Array)
                    {
                        var list = uris.EnumerateArray().Select(u => Str(u, "uri")).Where(u => !string.IsNullOrEmpty(u)).ToList();
                        item.Website = list.FirstOrDefault();
                        foreach (var extra in list.Skip(1)) item.Fields.Add(new Field($"Website {item.Fields.Count + 2}", extra!));
                    }
                    if (l.TryGetProperty("fido2Credentials", out var fido) && fido.ValueKind == JsonValueKind.Array)
                        foreach (var fc in fido.EnumerateArray())
                            if (PasskeyFromBitwarden(fc) is { } pk) item.Passkeys.Add(pk);
                    break;
                case 2:
                    item.Kind = ItemKind.Note;
                    break;
                case 3 when it.TryGetProperty("card", out var c):
                    item.Kind = ItemKind.Card;
                    item.Fields = Kinds.Template(ItemKind.Card);
                    Set(item, "Cardholder", Str(c, "cardholderName"));
                    Set(item, "Number", Str(c, "number"));
                    Set(item, "Expires", Str(c, "expMonth") is { } m && Str(c, "expYear") is { } y ? $"{m.PadLeft(2, '0')} / {y}" : null);
                    Set(item, "Security code", Str(c, "code"));
                    break;
                case 4 when it.TryGetProperty("identity", out var id):
                    item.Kind = ItemKind.Identity;
                    item.Fields = Kinds.Template(ItemKind.Identity);
                    Set(item, "Full name", string.Join(" ", new[] { Str(id, "firstName"), Str(id, "middleName"), Str(id, "lastName") }.Where(s => !string.IsNullOrEmpty(s))));
                    Set(item, "Email", Str(id, "email"));
                    Set(item, "Phone", Str(id, "phone"));
                    Set(item, "Address", string.Join(", ", new[] { Str(id, "address1"), Str(id, "address2"), Str(id, "city"), Str(id, "state"), Str(id, "postalCode"), Str(id, "country") }.Where(s => !string.IsNullOrEmpty(s))));
                    if (Str(id, "username") is { Length: > 0 } un) item.Fields.Add(new Field("Username", un));
                    if (Str(id, "licenseNumber") is { Length: > 0 } lic) item.Fields.Add(new Field("Driver's license", lic, true, true));
                    if (Str(id, "passportNumber") is { Length: > 0 } pp) item.Fields.Add(new Field("Passport", pp, true, true));
                    break;
                case 5 when it.TryGetProperty("sshKey", out var k):
                    item.Kind = ItemKind.SshKey;
                    item.Fields = Kinds.Template(ItemKind.SshKey);
                    Set(item, "Public key", Str(k, "publicKey"));
                    Set(item, "Private key", Str(k, "privateKey"));
                    Set(item, "Fingerprint", Str(k, "keyFingerprint"));
                    break;
                default:
                    result.Skipped.Add($"{item.Title}: unknown Bitwarden item type {type}");
                    continue;
            }
            if (it.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Array)
                foreach (var f in fields.EnumerateArray())
                    if (Str(f, "name") is { Length: > 0 } name)
                        AddUnique(item, new Field(name, Str(f, "value") ?? "", Secret: f.TryGetProperty("type", out var ft) && ft.ValueKind == JsonValueKind.Number && ft.GetInt32() == 1));
            result.Items.Add(Finish(item));
        }
        return result;
    }

    /// <summary>A Bitwarden passkey (only ES256 / P-256 keys, which is what Bitwarden makes).</summary>
    private static Passkey? PasskeyFromBitwarden(JsonElement fc)
    {
        if (Str(fc, "keyCurve") is { } curve && curve != "P-256") return null;
        string? id = Str(fc, "credentialId"), key = Str(fc, "keyValue"), rp = Str(fc, "rpId");
        if (id == null || key == null || rp == null) return null;
        string credId = Guid.TryParse(id, out var g) ? Passkeys.B64Url(GuidBytes(g))
            : id.StartsWith("b64.") ? id[4..] : id;
        byte[] pkcs8;
        try { pkcs8 = Passkeys.FromB64Url(key); } catch (FormatException) { return null; }
        return new Passkey(credId, rp, Str(fc, "rpName") ?? rp, Str(fc, "userHandle") ?? "", Str(fc, "userName") ?? "",
            Str(fc, "userDisplayName") ?? Str(fc, "userName") ?? "", Convert.ToBase64String(pkcs8),
            DateTime.TryParse(Str(fc, "creationDate"), out var d) ? d : DateTime.Now);
    }

    /// <summary>A GUID's bytes in the order they're written (big-endian), the way Bitwarden turns them into credential ids.</summary>
    private static byte[] GuidBytes(Guid g) => Convert.FromHexString(g.ToString("N"));

    // ===== 1Password .1pux =====

    private static ImportResult OnePux(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("export.data") ?? throw new InvalidDataException("That .1pux file has no export.data inside.");
        using var stream = entry.Open();
        using var doc = JsonDocument.Parse(stream);
        var result = new ImportResult { Source = "1Password" };
        foreach (var account in doc.RootElement.GetProperty("accounts").EnumerateArray())
        foreach (var vault in account.GetProperty("vaults").EnumerateArray())
        {
            string vaultName = vault.TryGetProperty("attrs", out var va) ? Str(va, "name") ?? "" : "";
            foreach (var it in vault.GetProperty("items").EnumerateArray())
            {
                if (it.TryGetProperty("trashed", out var tr) && tr.ValueKind == JsonValueKind.True) continue;
                if (Str(it, "state") == "archived") continue;
                var ov = it.GetProperty("overview");
                var det = it.GetProperty("details");
                string cat = Str(it, "categoryUuid") ?? "001";
                var item = new VaultItem
                {
                    Title = Str(ov, "title") ?? "Imported item",
                    Folder = vaultName,
                    Favorite = it.TryGetProperty("favIndex", out var fi) && fi.ValueKind == JsonValueKind.Number && fi.GetInt32() > 0,
                    Notes = Str(det, "notesPlain") ?? "",
                    Tags = ov.TryGetProperty("tags", out var tg) && tg.ValueKind == JsonValueKind.Array ? tg.EnumerateArray().Select(t => t.GetString() ?? "").Where(t => t.Length > 0).ToArray() : [],
                    Kind = cat switch { "001" => ItemKind.Login, "002" => ItemKind.Card, "003" => ItemKind.Note, "004" => ItemKind.Identity, "005" => ItemKind.Login, "109" => ItemKind.Wifi, "100" => ItemKind.License, "101" => ItemKind.Bank, "114" => ItemKind.SshKey, _ => ItemKind.Note },
                };
                if (item.Kind == ItemKind.Login)
                {
                    item.Website = Empty(Str(ov, "url"));
                    if (det.TryGetProperty("loginFields", out var lf))
                        foreach (var f in lf.EnumerateArray())
                        {
                            var d = Str(f, "designation");
                            if (d == "username") item.Username = Empty(Str(f, "value"));
                            else if (d == "password") item.Password = Empty(Str(f, "value"));
                        }
                    if (cat == "005" && det.TryGetProperty("password", out var pw)) item.Password = Empty(pw.GetString());
                }
                if (det.TryGetProperty("sections", out var sections))
                    foreach (var sec in sections.EnumerateArray())
                    {
                        if (!sec.TryGetProperty("fields", out var fields)) continue;
                        foreach (var f in fields.EnumerateArray())
                        {
                            string label = Str(f, "title") ?? "";
                            if (!f.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Object) continue;
                            foreach (var prop in v.EnumerateObject())
                            {
                                string? value = prop.Value.ValueKind switch
                                {
                                    JsonValueKind.String => prop.Value.GetString(),
                                    JsonValueKind.Number => prop.Value.ToString(),
                                    _ => null,
                                };
                                if (string.IsNullOrEmpty(value)) continue;
                                if (prop.Name == "totp" && item.Kind == ItemKind.Login) { item.TotpSecret = Totp.Normalize(value, out _); continue; }
                                if (prop.Name is "creditCardNumber" && label.Length == 0) label = "Number";
                                AddUnique(item, new Field(label.Length > 0 ? Cap(label) : Cap(prop.Name), value, Secret: prop.Name is "concealed" or "creditCardNumber", Monospace: prop.Name is "concealed" or "creditCardNumber"));
                            }
                        }
                    }
                result.Items.Add(Finish(item));
            }
        }
        return result;
    }

    // ===== KeePass XML =====

    private static ImportResult KeePassXml(string text)
    {
        var doc = XDocument.Parse(text);
        var root = doc.Root?.Element("Root") ?? throw new InvalidDataException("That XML file isn't a KeePass export.");
        var result = new ImportResult { Source = "KeePass" };
        void Walk(XElement group, string folder)
        {
            string name = group.Element("Name")?.Value ?? "";
            if (name == "Recycle Bin") return;
            foreach (var e in group.Elements("Entry"))
            {
                var strings = e.Elements("String").GroupBy(s => s.Element("Key")?.Value ?? "").ToDictionary(g => g.Key, g => g.First().Element("Value")?.Value ?? "");
                string Get(string k) => strings.TryGetValue(k, out var v) ? v : "";
                var item = new VaultItem
                {
                    Kind = ItemKind.Login,
                    Title = Get("Title").Length > 0 ? Get("Title") : HostOf(Get("URL")) ?? "Imported item",
                    Username = Empty(Get("UserName")),
                    Password = Empty(Get("Password")),
                    Website = Empty(Get("URL")),
                    Notes = Get("Notes"),
                    Folder = folder,
                };
                if (item.Password != null) item.PasswordChanged = DateTime.Now;
                foreach (var (k, v) in strings)
                {
                    if (k is "Title" or "UserName" or "Password" or "URL" or "Notes" || v.Length == 0) continue;
                    if (k is "otp" or "TOTP Seed" && item.TotpSecret == null) { item.TotpSecret = Totp.Normalize(v, out _); if (item.TotpSecret != null) continue; }
                    AddUnique(item, new Field(k, v, Secret: e.Elements("String").Any(s => s.Element("Key")?.Value == k && s.Element("Value")?.Attribute("ProtectInMemory")?.Value == "True")));
                }
                if (item.Username == null && item.Password == null && item.Website == null) item.Kind = ItemKind.Note;
                result.Items.Add(Finish(item));
            }
            foreach (var g in group.Elements("Group")) Walk(g, g.Element("Name")?.Value ?? folder);
        }
        foreach (var g in root.Elements("Group")) Walk(g, "");
        return result;
    }

    // ===== VaultHawk JSON (our own plain export) =====

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private sealed class VaultHawkExport
    {
        [System.Text.Json.Serialization.JsonPropertyName("format")] public string Format { get; set; } = "VaultHawk JSON";
        public int Version { get; set; } = 1;
        public DateTime Exported { get; set; } = DateTime.Now;
        public List<VaultItem> Items { get; set; } = [];
    }

    private static ImportResult VaultHawkJson(string text)
    {
        var opts = new JsonSerializerOptions(Json) { PropertyNameCaseInsensitive = true };
        var data = JsonSerializer.Deserialize<VaultHawkExport>(text, opts) ?? throw new InvalidDataException("That VaultHawk export is empty.");
        var result = new ImportResult { Source = "VaultHawk" };
        foreach (var i in data.Items) { i.Deleted = null; result.Items.Add(i); }
        return result;
    }

    public static void WriteJson(string path, IEnumerable<VaultItem> items) =>
        File.WriteAllText(path, JsonSerializer.Serialize(new VaultHawkExport { Items = items.ToList() }, Json));

    /// <summary>A CSV most password managers can import: one row per item, extra fields in their own columns.</summary>
    public static void WriteCsv(string path, IEnumerable<VaultItem> items)
    {
        var list = items.ToList();
        var extra = list.SelectMany(i => i.Fields.Select(f => f.Label)).Distinct().OrderBy(l => l).ToList();
        var sb = new StringBuilder();
        var head = new List<string> { "type", "name", "url", "username", "password", "totp", "notes", "folder", "favorite", "tags" };
        head.AddRange(extra);
        sb.AppendLine(string.Join(",", head.Select(Quote)));
        foreach (var i in list)
        {
            var row = new List<string>
            {
                i.KindInfo.Name, i.Title, i.Website ?? "", i.Username ?? "", i.Password ?? "", i.TotpSecret ?? "",
                i.Notes, i.Folder, i.Favorite ? "1" : "", string.Join(";", i.Tags),
            };
            row.AddRange(extra.Select(l => i.Fields.FirstOrDefault(f => f.Label == l)?.Value ?? ""));
            sb.AppendLine(string.Join(",", row.Select(Quote)));
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    private static string Quote(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r', ';' }) >= 0 || s.StartsWith(' ') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    // ===== Duplicates =====

    /// <summary>True when the vault already has this item (same kind and name, and the same username and password or website).</summary>
    public static bool IsDuplicate(VaultItem item, IEnumerable<VaultItem> existing) =>
        existing.Any(e => e.Kind == item.Kind
                          && (e.Title.Equals(item.Title, StringComparison.CurrentCultureIgnoreCase) || (item.Website != null && HostOf(e.Website) == HostOf(item.Website)))
                          && (e.Username ?? "") == (item.Username ?? "")
                          && (e.Secret ?? "") == (item.Secret ?? "")
                          && (item.Kind == ItemKind.Login || e.Fields.Select(f => f.Value).SequenceEqual(item.Fields.Select(f => f.Value))));

    // ===== Helpers =====

    private static VaultItem Finish(VaultItem i)
    {
        if (i.Folder.Length == 0) i.Folder = "Imported";
        i.Color = Kinds.ColorFor(i.Title);
        i.Subtitle = Kinds.MakeSubtitle(i);
        i.Created = i.Modified = i.LastUsed = DateTime.Now;
        return i;
    }

    private static void Set(VaultItem item, string label, string? value)
    {
        int i = item.Fields.FindIndex(f => f.Label == label);
        if (i >= 0) item.Fields[i] = item.Fields[i] with { Value = value ?? "" };
    }

    private static void AddUnique(VaultItem item, Field f)
    {
        string label = f.Label;
        for (int n = 2; item.Fields.Any(x => x.Label.Equals(label, StringComparison.CurrentCultureIgnoreCase)); n++) label = $"{f.Label} {n}";
        int existing = item.Fields.FindIndex(x => x.Label == f.Label && x.Value.Length == 0);
        if (existing >= 0) item.Fields[existing] = item.Fields[existing] with { Value = f.Value };
        else item.Fields.Add(f with { Label = label });
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.ToString(),
            _ => null,
        } : null;

    private static string? Empty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    public static string? HostOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var u = url.Contains("://") ? url : "https://" + url;
        return Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? (uri.Host.StartsWith("www.") ? uri.Host[4..] : uri.Host) : null;
    }
}
