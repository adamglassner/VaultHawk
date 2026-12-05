using System.Text.Json.Serialization;

namespace VaultHawk.Models;

/// <summary>The kinds of thing a vault holds. Each has its own icon and fields.</summary>
public enum ItemKind
{
    Login,
    Card,
    Identity,
    Note,
    SshKey,
    Wifi,
    License,
    Bank,
}

/// <summary>Display names and icons for each <see cref="ItemKind"/>, plus the category keys the sidebar and the Vault
/// page filter by ("all", "favorites" and one key per kind).</summary>
public static class Kinds
{
    public sealed record KindInfo(ItemKind Kind, string Key, string Name, string Plural, string Glyph);

    public static readonly IReadOnlyList<KindInfo> All =
    [
        new(ItemKind.Login, "logins", "Login", "Logins", Ic.Globe),
        new(ItemKind.Card, "cards", "Payment card", "Payment cards", Ic.Card),
        new(ItemKind.Identity, "identities", "Identity", "Identities", Ic.Identity),
        new(ItemKind.Note, "notes", "Secure note", "Secure notes", Ic.Note),
        new(ItemKind.SshKey, "ssh", "SSH key", "SSH keys", Ic.Terminal),
        new(ItemKind.Wifi, "wifi", "Wi-Fi network", "Wi-Fi networks", Ic.Wifi),
        new(ItemKind.License, "licenses", "Software license", "Software licenses", Ic.Receipt),
        new(ItemKind.Bank, "banks", "Bank account", "Bank accounts", Ic.Bank),
    ];

    public static KindInfo Of(ItemKind kind) => All.First(k => k.Kind == kind);

    public static KindInfo? ByKey(string key) => All.FirstOrDefault(k => k.Key == key);

    /// <summary>Category keys in sidebar order: All items, Favorites, then one per kind.</summary>
    public static IEnumerable<string> CategoryKeys => new[] { "all", "favorites" }.Concat(All.Select(k => k.Key));

    public static string CategoryTitle(string key) => key switch
    {
        "all" => "All items",
        "favorites" => "Favorites",
        _ => ByKey(key)?.Plural ?? "All items",
    };

    public static string CategoryGlyph(string key) => key switch
    {
        "all" => Ic.ShieldKeyhole,
        "favorites" => Ic.Star,
        _ => ByKey(key)?.Glyph ?? Ic.ShieldKeyhole,
    };

    /// <summary>The fields a new item of each kind starts with (logins keep username, password, website and code on
    /// the item itself, so they start with none).</summary>
    public static List<Field> Template(ItemKind kind) => kind switch
    {
        ItemKind.Card => [new("Cardholder", ""), new("Number", "", true, true), new("Expires", ""), new("Security code", "", true, true), new("PIN", "", true, true)],
        ItemKind.Identity => [new("Full name", ""), new("Email", ""), new("Phone", ""), new("Address", ""), new("Birthday", "")],
        ItemKind.Note => [],
        ItemKind.SshKey => [new("Public key", "", false, true), new("Private key", "", true, true), new("Fingerprint", "", false, true), new("Host", "")],
        ItemKind.Wifi => [new("Network name", ""), new("Password", "", true, true), new("Security", "WPA3 Personal")],
        ItemKind.License => [new("License key", "", true, true), new("Registered to", ""), new("Purchased", ""), new("Seats", "")],
        ItemKind.Bank => [new("Account holder", ""), new("Routing number", "", false, true), new("Account number", "", true, true), new("Type", "Checking")],
        _ => [],
    };

    /// <summary>The list subtitle worked out from an item's fields.</summary>
    public static string MakeSubtitle(VaultItem i)
    {
        string F(string label) => i.Fields.FirstOrDefault(f => f.Label == label)?.Value.Trim() ?? "";
        static string Last4(string s) { var d = new string(s.Where(char.IsDigit).ToArray()); return d.Length >= 4 ? "•••• " + d[^4..] : ""; }
        string sub = i.Kind switch
        {
            ItemKind.Login => i.Username ?? "",
            ItemKind.Card => Last4(F("Number")),
            ItemKind.Identity => F("Email") is { Length: > 0 } e ? e : F("Full name"),
            ItemKind.Note => i.Notes.Split('\n').FirstOrDefault()?.Trim() ?? "",
            ItemKind.SshKey => F("Host"),
            ItemKind.Wifi => F("Network name"),
            ItemKind.License => F("Registered to"),
            ItemKind.Bank => Last4(F("Account number")) is { Length: > 0 } a ? $"{F("Type")} {a}".Trim() : F("Type"),
            _ => "",
        };
        if (sub.Length > 60) sub = sub[..60] + "…";
        return sub.Length > 0 ? sub : Of(i.Kind).Name;
    }

    /// <summary>Tile colors for new items (picked from the title so the same name gets the same color).</summary>
    public static readonly string[] Palette = ["#0B7C86", "#2F6BDB", "#1A7F52", "#8A3FD1", "#D2561F", "#C23B3B", "#E3A21A", "#24292F", "#6D4AA8", "#5B6770"];

    public static string ColorFor(string title)
    {
        int h = 17;
        foreach (char c in title.ToLowerInvariant()) h = unchecked(h * 31 + c);
        return Palette[(int)((uint)h % Palette.Length)];
    }

    public static bool InCategory(VaultItem item, string key) => key switch
    {
        "all" => true,
        "favorites" => item.Favorite,
        _ => ByKey(key)?.Kind == item.Kind,
    };
}

/// <summary>One labeled value on an item. Secret fields are hidden until revealed and are copied, not shown.</summary>
public sealed record Field(string Label, string Value, bool Secret = false, bool Monospace = false)
{
    /// <summary>Long values (keys, recovery codes) get a multi-line box in the editor.</summary>
    [JsonIgnore] public bool Multiline => Value.Contains('\n') || Label is "Private key" or "Public key" or "Codes";
}

/// <summary>
/// A passkey (WebAuthn credential) kept by VaultHawk: an ES256 (P-256) key pair for one website account. The private
/// key is stored in the item (so it's encrypted with the vault); websites only ever see the public key and signatures.
/// </summary>
public sealed record Passkey(
    string CredentialId,   // base64url
    string RpId,           // the website's domain, e.g. "codeforge.example"
    string RpName,
    string UserHandle,     // base64url, set by the website
    string UserName,
    string DisplayName,
    string PrivateKey,     // PKCS#8, base64
    DateTime Created)
{
    public DateTime? LastUsed { get; init; }
}

/// <summary>An earlier password, kept when the password is changed (newest first, up to ten).</summary>
public sealed record PasswordHistoryEntry(string Password, DateTime Replaced);

/// <summary>
/// One item in the vault. Saved (encrypted) as JSON in the vault file, so everything here must stay serializable;
/// computed properties are marked [JsonIgnore]. The editor works on a <see cref="Clone"/> and swaps it in on save.
/// </summary>
public sealed class VaultItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ItemKind Kind { get; set; }
    public string Title { get; set; } = "";
    /// <summary>The line under the title in the list: a username, "•••• 4821", an SSID… (see <see cref="Kinds.MakeSubtitle"/>).</summary>
    public string Subtitle { get; set; } = "";
    /// <summary>Background of the monogram tile.</summary>
    public string Color { get; set; } = "#0B7C86";
    public string Folder { get; set; } = "Personal";
    /// <summary>"My vault" or a shared collection such as "Family" (its name; kept up to date by sync).</summary>
    public string Collection { get; set; } = "My vault";
    /// <summary>The shared collection on VaultHawk Server this item is in, or null for your own vault.</summary>
    public string? ShareId { get; set; }
    public bool Favorite { get; set; }

    // Logins
    public string? Website { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
    /// <summary>Base32 one-time-code secret (RFC 6238), when the login has two-step sign-in set up.</summary>
    public string? TotpSecret { get; set; }

    /// <summary>Passkeys for this login (usually one).</summary>
    public List<Passkey> Passkeys { get; set; } = [];

    private bool _hasPasskey;
    /// <summary>True when the login has a passkey (the sample vault sets it without a real key).</summary>
    [JsonIgnore] public bool HasPasskey { get => _hasPasskey || Passkeys.Count > 0; set => _hasPasskey = value; }

    /// <summary>Every other field, in display order (card number, SSID, license key, custom fields…).</summary>
    public List<Field> Fields { get; set; } = [];
    public string Notes { get; set; } = "";
    public string[] Tags { get; set; } = [];
    public List<PasswordHistoryEntry> PasswordHistory { get; set; } = [];

    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Modified { get; set; } = DateTime.Now;
    /// <summary>When the password was last changed (logins, Wi-Fi), for the "old password" check.</summary>
    public DateTime? PasswordChanged { get; set; }
    public DateTime LastUsed { get; set; } = DateTime.Now;
    /// <summary>When it was moved to the Trash; null while it's in the vault.</summary>
    public DateTime? Deleted { get; set; }

    [JsonIgnore] public Kinds.KindInfo KindInfo => Kinds.Of(Kind);

    /// <summary>The password-like secret the security checks look at: a login's password or a Wi-Fi passphrase.</summary>
    [JsonIgnore] public string? Secret => !string.IsNullOrEmpty(Password) ? Password : Fields.FirstOrDefault(f => f.Label is "Password" && f.Value.Length > 0)?.Value;

    [JsonIgnore]
    public string Monogram
    {
        get
        {
            var words = Title.Split(new[] { ' ', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return "?";
            return words.Length == 1
                ? words[0][..1].ToUpperInvariant()
                : (words[0][..1] + words[1][..1]).ToUpperInvariant();
        }
    }

    /// <summary>A deep copy for editing (fields and history are immutable records, so copying the lists is enough).</summary>
    public VaultItem Clone()
    {
        var c = (VaultItem)MemberwiseClone();
        c.Fields = [.. Fields];
        c.Tags = [.. Tags];
        c.PasswordHistory = [.. PasswordHistory];
        c.Passkeys = [.. Passkeys];
        return c;
    }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var q = query.Trim();
        bool Has(string? s) => s != null && s.Contains(q, StringComparison.OrdinalIgnoreCase);
        return Has(Title) || Has(Subtitle) || Has(Website) || Has(Username) || Has(Folder) || Has(Notes)
               || Tags.Any(Has) || Fields.Any(f => !f.Secret && Has(f.Value));
    }
}

/// <summary>Short relative times for lists ("Today", "3 days ago", "Mar 2024").</summary>
public static class When
{
    public static string Ago(DateTime time)
    {
        var days = (DateTime.Today - time.Date).TotalDays;
        if (days < 1) return "Today";
        if (days < 2) return "Yesterday";
        if (days < 7) return $"{(int)days} days ago";
        if (days < 30) return $"{(int)(days / 7)} week{((int)(days / 7) == 1 ? "" : "s")} ago";
        if (days < 365) return $"{(int)(days / 30)} month{((int)(days / 30) == 1 ? "" : "s")} ago";
        return time.ToString("MMM yyyy");
    }

    public static string Full(DateTime time) => time.ToString("MMMM d, yyyy 'at' h:mm tt");
}
