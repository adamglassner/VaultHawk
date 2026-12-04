using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;
using VaultHawk.Models;

namespace VaultHawk.Services;

/// <summary>
/// The open vault. In this preview it's the in-memory sample vault, rebuilt on every start; nothing is written to disk.
/// Real storage (an encrypted vault file unlocked with the master password) is coming soon.
/// </summary>
public static class Vault
{
    public static IReadOnlyList<VaultItem> Items { get; private set; } = SampleVault.Build();

    /// <summary>True while the lock screen is showing.</summary>
    public static bool IsLocked { get; private set; } = true;

    public static event EventHandler? LockChanged;

    /// <summary>Raised when an item changes (favorite toggled), so lists and the sidebar counts refresh.</summary>
    public static event EventHandler? Changed;

    public static void Unlock()
    {
        IsLocked = false;
        LockChanged?.Invoke(null, EventArgs.Empty);
    }

    public static void Lock()
    {
        IsLocked = true;
        SecureClipboard.ClearNow();
        LockChanged?.Invoke(null, EventArgs.Empty);
    }

    public static VaultItem? Find(string id) => Items.FirstOrDefault(i => i.Id == id);

    public static int Count(string category) => Items.Count(i => Kinds.InCategory(i, category));

    public static void ToggleFavorite(VaultItem item)
    {
        item.Favorite = !item.Favorite;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Used by the self-test to start from a clean sample vault.</summary>
    public static void Reset() => Items = SampleVault.Build();
}

/// <summary>Time-based one-time codes (RFC 6238, the six-digit codes authenticator apps show).</summary>
public static class Totp
{
    public const int Period = 30;

    public static byte[] Base32Decode(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var clean = text.Trim().Replace(" ", "").Replace("-", "").TrimEnd('=').ToUpperInvariant();
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (char c in clean)
        {
            int v = alphabet.IndexOf(c);
            if (v < 0) throw new FormatException($"'{c}' isn't a base32 character");
            buffer = (buffer << 5) | v;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)((buffer >> bits) & 0xFF));
            }
        }
        return bytes.ToArray();
    }

    /// <summary>The code for a raw key at a Unix time (HMAC-SHA1).</summary>
    public static string Code(byte[] key, long unixSeconds, int digits = 6, int period = Period)
    {
        long counter = unixSeconds / period;
        var msg = BitConverter.GetBytes(counter);
        if (BitConverter.IsLittleEndian) Array.Reverse(msg);
        var hash = HMACSHA1.HashData(key, msg);
        int offset = hash[^1] & 0x0F;
        int binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        int mod = (int)Math.Pow(10, digits);
        return (binary % mod).ToString().PadLeft(digits, '0');
    }

    public static string Now(string base32Secret) => Code(Base32Decode(base32Secret), DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    public static int SecondsLeft => Period - (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() % Period);

    /// <summary>"123 456"</summary>
    public static string Pretty(string code) => code.Length == 6 ? code[..3] + " " + code[3..] : code;
}

/// <summary>Copies secrets and clears them from the clipboard again after 30 seconds (if nothing else was copied since).</summary>
public static class SecureClipboard
{
    public const int ClearAfterSeconds = 30;
    private static string? _copied;
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(ClearAfterSeconds) };

    static SecureClipboard()
    {
        Timer.Tick += (_, _) => { Timer.Stop(); ClearNow(); };
    }

    public static void Copy(string text, string what, bool secret = true)
    {
        if (SelfTest.IsRunning || Screenshots.IsRunning) { _copied = text; return; } // CI machines may have no clipboard
        try
        {
            System.Windows.Clipboard.SetDataObject(text, false);
            _copied = text;
            Toaster.Show(secret ? $"{what} copied. It clears from the clipboard in {ClearAfterSeconds} seconds." : $"{what} copied.");
            Timer.Stop();
            if (secret) Timer.Start();
        }
        catch
        {
            Toaster.Show("Couldn't reach the clipboard. Try again.");
        }
    }

    /// <summary>The last thing copied (the self-test checks this instead of the real clipboard).</summary>
    public static string? LastCopied => _copied;

    public static void ClearNow()
    {
        if (_copied == null) return;
        try
        {
            if (!SelfTest.IsRunning && !Screenshots.IsRunning && System.Windows.Clipboard.ContainsText() && System.Windows.Clipboard.GetText() == _copied)
                System.Windows.Clipboard.Clear();
        }
        catch { /* clipboard busy: leave it */ }
        _copied = null;
    }
}

/// <summary>The vault's health: weak, reused and old passwords and logins without two-step sign-in.</summary>
public sealed class SecurityReport
{
    public const int OldAfterDays = 365;

    public IReadOnlyList<VaultItem> Checked { get; }
    public IReadOnlyList<VaultItem> Weak { get; }
    public IReadOnlyList<IGrouping<string, VaultItem>> ReusedGroups { get; }
    public IReadOnlyList<VaultItem> Reused { get; }
    public IReadOnlyList<VaultItem> Old { get; }
    public IReadOnlyList<VaultItem> No2Fa { get; }
    public IReadOnlyList<VaultItem> Passkeys { get; }

    public SecurityReport(IEnumerable<VaultItem> items)
    {
        var all = items.ToList();
        Checked = all.Where(i => !string.IsNullOrEmpty(i.Secret)).ToList();
        Weak = Checked.Where(i => PasswordStrength.Rate(i.Secret).Score <= 1).ToList();
        ReusedGroups = Checked.GroupBy(i => i.Secret!).Where(g => g.Count() > 1).ToList();
        Reused = ReusedGroups.SelectMany(g => g).ToList();
        Old = Checked.Where(i => i.PasswordChanged is DateTime d && (DateTime.Today - d.Date).TotalDays > OldAfterDays).ToList();
        No2Fa = all.Where(i => i.Kind == ItemKind.Login && i.TotpSecret == null && !i.HasPasskey).ToList();
        Passkeys = all.Where(i => i.HasPasskey).ToList();
    }

    /// <summary>Items with at least one problem.</summary>
    public IEnumerable<VaultItem> AtRisk => Weak.Concat(Reused).Concat(Old).Distinct();

    /// <summary>0–100: weak and reused passwords count most, old ones and missing two-step sign-in less.</summary>
    public int Score
    {
        get
        {
            if (Checked.Count == 0) return 100;
            int logins = Math.Max(1, Checked.Count(i => i.Kind == ItemKind.Login));
            double penalty = 0.45 * Weak.Count / Checked.Count + 0.30 * Reused.Count / Checked.Count
                             + 0.15 * Old.Count / Checked.Count + 0.10 * No2Fa.Count / logins;
            return (int)Math.Round(100 * (1 - Math.Min(1, penalty)));
        }
    }

    public string Rating => Score switch { >= 90 => "Excellent", >= 75 => "Good", >= 55 => "Fair", _ => "Needs work" };

    public string RatingBrushKey => Score switch { >= 75 => "Brush.Positive", >= 55 => "Brush.Warn", _ => "Brush.Danger" };

    /// <summary>Short reasons for one item ("Weak", "Reused 2×", "4 years old").</summary>
    public IEnumerable<string> Issues(VaultItem item)
    {
        if (Weak.Contains(item)) yield return "Weak";
        var group = ReusedGroups.FirstOrDefault(g => g.Contains(item));
        if (group != null) yield return $"Reused in {group.Count()} items";
        if (Old.Contains(item) && item.PasswordChanged is DateTime d)
        {
            int years = (int)((DateTime.Today - d.Date).TotalDays / 365);
            yield return years >= 2 ? $"{years} years old" : "Over a year old";
        }
        if (No2Fa.Contains(item)) yield return "No two-step sign-in";
    }
}
