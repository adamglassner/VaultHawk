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

    public static bool InCategory(VaultItem item, string key) => key switch
    {
        "all" => true,
        "favorites" => item.Favorite,
        _ => ByKey(key)?.Kind == item.Kind,
    };
}

/// <summary>One labeled value on an item. Secret fields are hidden until revealed and are copied, not shown.</summary>
public sealed record Field(string Label, string Value, bool Secret = false, bool Monospace = false);

/// <summary>One item in the vault. In the shell everything lives in memory; the sample vault is rebuilt on every start.</summary>
public sealed class VaultItem
{
    public required string Id { get; init; }
    public required ItemKind Kind { get; init; }
    public required string Title { get; init; }
    /// <summary>The line under the title in the list: a username, "•••• 4821", an SSID…</summary>
    public string Subtitle { get; init; } = "";
    /// <summary>Background of the monogram tile.</summary>
    public string Color { get; init; } = "#0B7C86";
    public string Folder { get; init; } = "Personal";
    /// <summary>"My vault" or a shared collection such as "Family".</summary>
    public string Collection { get; init; } = "My vault";
    public bool Favorite { get; set; }

    // Logins
    public string? Website { get; init; }
    public string? Username { get; init; }
    public string? Password { get; init; }
    /// <summary>Base32 one-time-code secret (RFC 6238), when the login has two-step sign-in set up.</summary>
    public string? TotpSecret { get; init; }
    public bool HasPasskey { get; init; }

    /// <summary>Every other field, in display order (card number, SSID, license key…).</summary>
    public IReadOnlyList<Field> Fields { get; init; } = [];
    public string Notes { get; init; } = "";
    public string[] Tags { get; init; } = [];

    public DateTime Created { get; init; }
    public DateTime Modified { get; init; }
    /// <summary>When the password was last changed (logins, Wi-Fi), for the "old password" check.</summary>
    public DateTime? PasswordChanged { get; init; }
    public DateTime LastUsed { get; init; }

    public Kinds.KindInfo KindInfo => Kinds.Of(Kind);

    /// <summary>The password-like secret the security checks look at: a login's password or a Wi-Fi passphrase.</summary>
    public string? Secret => Password ?? Fields.FirstOrDefault(f => f.Label is "Password")?.Value;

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
