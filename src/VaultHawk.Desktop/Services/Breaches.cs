using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using VaultHawk.Models;

namespace VaultHawk.Services;

/// <summary>
/// Checks passwords against Have I Been Pwned's list of passwords from known data breaches, without sending them.
/// Each password is hashed with SHA-1 on this PC and only the first 5 characters of the hash are sent; the service
/// answers with every hash that starts that way (hundreds of them, padded so the answer size gives nothing away) and
/// the match is made here (k-anonymity). Results are kept for this session only.
/// </summary>
public static class Breaches
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>The self-test swaps this for a fake service.</summary>
    public static Func<string, Task<string>> FetchRange { get; set; } = async prefix =>
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.pwnedpasswords.com/range/" + prefix);
        req.Headers.Add("Add-Padding", "true");
        req.Headers.UserAgent.ParseAdd("VaultHawk/" + App.VersionText);
        using var resp = await Http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync();
    };

    /// <summary>Times each password was seen in breaches, by the password's SHA-1, from the last check. Cleared on lock.</summary>
    public static Dictionary<string, int> Results { get; } = [];

    public static DateTime? LastChecked { get; private set; }

    public static event EventHandler? Checked;

    public static string Sha1Hex(string password) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));

    /// <summary>How many times one password appears in breaches (0 = not found).</summary>
    public static async Task<int> CountAsync(string password)
    {
        string hash = Sha1Hex(password);
        string body = await FetchRange(hash[..5]);
        foreach (var line in body.Split('\n'))
        {
            var parts = line.Trim().Split(':');
            if (parts.Length == 2 && parts[0].Equals(hash[5..], StringComparison.OrdinalIgnoreCase) && int.TryParse(parts[1], out int n))
                return n; // padding lines have a count of 0
        }
        return 0;
    }

    /// <summary>Checks every password in the vault (each distinct password once). Returns an error, or null.</summary>
    public static async Task<string?> CheckAllAsync(IEnumerable<VaultItem> items, IProgress<double>? progress = null)
    {
        var withSecret = items.Where(i => !string.IsNullOrEmpty(i.Secret)).ToList();
        var distinct = withSecret.Select(i => i.Secret!).Distinct().ToList();
        var counts = new Dictionary<string, int>();
        try
        {
            for (int i = 0; i < distinct.Count; i++)
            {
                counts[distinct[i]] = await CountAsync(distinct[i]);
                progress?.Report((i + 1) / (double)distinct.Count);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return "Couldn't reach the breach-check service. Check your internet connection and try again.";
        }
        Results.Clear();
        foreach (var (pw, n) in counts) Results[Sha1Hex(pw)] = n;
        LastChecked = DateTime.Now;
        Checked?.Invoke(null, EventArgs.Empty);
        return null;
    }

    public static int TimesSeen(VaultItem item) => item.Secret is { Length: > 0 } s && Results.TryGetValue(Sha1Hex(s), out int n) ? n : 0;

    /// <summary>Has this item's current password been checked?</summary>
    public static bool WasChecked(VaultItem item) => item.Secret is { Length: > 0 } s && Results.ContainsKey(Sha1Hex(s));

    public static void Clear()
    {
        Results.Clear();
        LastChecked = null;
    }
}
