using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using VaultHawk.Models;

namespace VaultHawk.Services;

public enum VaultMode { Closed, Sample, File }

/// <summary>
/// The open vault. Either your own encrypted vault file (see <see cref="VaultFile"/>) or the made-up sample vault,
/// which lives in memory only and is never saved. Locking forgets the key and every item.
/// </summary>
public static class Vault
{
    public const int TrashDays = 30;
    public const int MinPasswordLength = 10;

    private static List<VaultItem> _all = [];
    private static byte[]? _key;
    private static KdfParams? _params;
    private static DateTime _created = DateTime.Now;

    /// <summary>Where the vault file lives. The self-test and screenshots point this at a temporary folder.</summary>
    public static string FilePath { get; set; } = Path.Combine(AppSettings.Root, "vault.vaulthawk");

    public static bool FileExists => File.Exists(FilePath);

    public static VaultMode Mode { get; private set; } = VaultMode.Closed;
    public static bool IsLocked => Mode == VaultMode.Closed;
    public static bool IsSample => Mode == VaultMode.Sample;

    /// <summary>Items in the vault (not in the Trash).</summary>
    public static IReadOnlyList<VaultItem> Items { get; private set; } = [];

    /// <summary>Items in the Trash, newest first.</summary>
    public static IReadOnlyList<VaultItem> Trashed => _all.Where(i => i.Deleted != null).OrderByDescending(i => i.Deleted).ToList();

    public static event EventHandler? LockChanged;

    /// <summary>Raised whenever items change, so lists and the sidebar counts refresh.</summary>
    public static event EventHandler? Changed;

    /// <summary>Set when the last save failed (shown on Home and retried on the next change).</summary>
    public static string? SaveError { get; private set; }

    // ----- Opening and locking -----

    public static void OpenSample()
    {
        CloseCore();
        _all = SampleVault.Build();
        Mode = VaultMode.Sample;
        Refresh();
        LockChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Checks a new master password. Returns why it isn't good enough, or null.</summary>
    public static string? CheckNewPassword(string password, string confirm)
    {
        if (password.Length < MinPasswordLength) return $"Use at least {MinPasswordLength} characters.";
        if (PasswordStrength.Rate(password).Score < 2) return "That password is too easy to guess. Try a few random words together.";
        if (password != confirm) return "The two passwords don't match.";
        return null;
    }

    /// <summary>Creates a new, empty vault file with this master password and opens it.</summary>
    public static async Task CreateAsync(string password, KdfParams? kdf = null)
    {
        var p = kdf ?? KdfParams.NewDefault();
        var key = await Task.Run(() => VaultFile.DeriveKey(password, p));
        CloseCore();
        _key = key;
        _params = p;
        _created = DateTime.Now;
        _all = [];
        Mode = VaultMode.File;
        VaultFile.Write(FilePath, p, key, Snapshot());
        Refresh();
        LockChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Opens the vault file with the master password.</summary>
    public static async Task<(UnlockStatus Status, string? Error)> UnlockAsync(string password)
    {
        VaultHeader header;
        try { header = VaultFile.ReadHeader(FilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return (UnlockStatus.Damaged, ex is InvalidDataException ? ex.Message : "VaultHawk couldn't read the vault file: " + ex.Message);
        }
        var key = await Task.Run(() => VaultFile.DeriveKey(password, header.Params));
        var (status, data) = VaultFile.Decrypt(header, key);
        if (status != UnlockStatus.Ok || data == null)
        {
            CryptographicOperations.ZeroMemory(key);
            return (status, status == UnlockStatus.WrongPassword ? "That password isn't right." : "The vault file is damaged. A backup copy is kept next to it as vault.vaulthawk.bak.");
        }
        CloseCore();
        _key = key;
        _params = header.Params;
        _created = data.Created;
        _all = data.Items;
        Mode = VaultMode.File;
        // Clear out items that have been in the Trash for over 30 days.
        if (_all.RemoveAll(i => i.Deleted is DateTime d && (DateTime.Now - d).TotalDays > TrashDays) > 0) Save();
        Refresh();
        LockChanged?.Invoke(null, EventArgs.Empty);
        return (UnlockStatus.Ok, null);
    }

    public static void Lock()
    {
        if (Mode == VaultMode.Closed && _key == null) return;
        CloseCore();
        SecureClipboard.ClearNow();
        LockChanged?.Invoke(null, EventArgs.Empty);
    }

    private static void CloseCore()
    {
        if (_key != null) CryptographicOperations.ZeroMemory(_key);
        _key = null;
        _params = null;
        _all = [];
        Items = [];
        SaveError = null;
        Mode = VaultMode.Closed;
    }

    // ----- Saving -----

    private static VaultData Snapshot() => new() { Created = _created, Modified = DateTime.Now, Items = _all };

    /// <summary>Writes the vault file (does nothing for the sample vault). Returns false if it couldn't be saved.</summary>
    public static bool Save()
    {
        if (Mode != VaultMode.File || _key == null || _params == null) return true;
        try
        {
            VaultFile.Write(FilePath, _params, _key, Snapshot());
            SaveError = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SaveError = ex.Message;
            Toaster.Show("Couldn't save the vault: " + ex.Message);
            return false;
        }
    }

    private static void Refresh() => Items = _all.Where(i => i.Deleted == null).ToList();

    private static void Commit()
    {
        Save();
        Refresh();
        Changed?.Invoke(null, EventArgs.Empty);
    }

    // ----- Items -----

    public static VaultItem? Find(string id) => _all.FirstOrDefault(i => i.Id == id);

    public static int Count(string category) => Items.Count(i => Kinds.InCategory(i, category));

    public static IEnumerable<string> Folders => Items.Select(i => i.Folder).Where(f => f.Length > 0).Distinct().OrderBy(f => f);

    /// <summary>Adds a new item or replaces the one with the same id.</summary>
    public static void Upsert(VaultItem item)
    {
        if (IsLocked) return;
        int i = _all.FindIndex(x => x.Id == item.Id);
        if (i >= 0) _all[i] = item; else _all.Add(item);
        Commit();
    }

    public static void ToggleFavorite(VaultItem item)
    {
        item.Favorite = !item.Favorite;
        Commit();
    }

    /// <summary>Notes that an item was just used (copied from), for "Recently used".</summary>
    public static void Touch(VaultItem item)
    {
        item.LastUsed = DateTime.Now;
        if (Mode == VaultMode.File) Save();
    }

    public static void Trash(VaultItem item)
    {
        item.Deleted = DateTime.Now;
        Commit();
    }

    public static void Restore(VaultItem item)
    {
        item.Deleted = null;
        Commit();
    }

    public static void DeleteForever(VaultItem item)
    {
        _all.Remove(item);
        Commit();
    }

    public static void EmptyTrash()
    {
        _all.RemoveAll(i => i.Deleted != null);
        Commit();
    }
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

    /// <summary>Turns what someone pasted (a setup key with spaces, or an otpauth:// link from a QR code) into a clean
    /// base32 secret. Returns null with an error when it isn't one.</summary>
    public static string? Normalize(string input, out string? error)
    {
        error = null;
        var text = input.Trim();
        if (text.Length == 0) return null;
        if (text.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) { error = "That otpauth:// link isn't valid."; return null; }
            if (!uri.Host.Equals("totp", StringComparison.OrdinalIgnoreCase)) { error = "Only time-based (TOTP) codes are supported."; return null; }
            var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(kv => kv.Split('=', 2)).Where(kv => kv.Length == 2)
                .ToDictionary(kv => Uri.UnescapeDataString(kv[0]).ToLowerInvariant(), kv => Uri.UnescapeDataString(kv[1]));
            if (!query.TryGetValue("secret", out var secret)) { error = "That link has no secret in it."; return null; }
            if (query.TryGetValue("digits", out var d) && d != "6") { error = "Only six-digit codes are supported for now."; return null; }
            if (query.TryGetValue("algorithm", out var alg) && !alg.Equals("SHA1", StringComparison.OrdinalIgnoreCase)) { error = "Only SHA-1 codes (the usual kind) are supported for now."; return null; }
            text = secret;
        }
        var clean = text.Replace(" ", "").Replace("-", "").TrimEnd('=').ToUpperInvariant();
        try
        {
            if (Base32Decode(clean).Length < 10) { error = "That setup key is too short."; return null; }
        }
        catch (FormatException)
        {
            error = "That isn't a setup key. It should be letters A–Z and digits 2–7, or an otpauth:// link.";
            return null;
        }
        return clean;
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
