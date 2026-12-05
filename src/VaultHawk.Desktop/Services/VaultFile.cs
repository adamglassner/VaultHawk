using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Konscious.Security.Cryptography;
using VaultHawk.Models;

namespace VaultHawk.Services;

/// <summary>Argon2id settings, stored in the file header so they can be raised later without breaking old vaults.</summary>
public sealed record KdfParams(int MemoryKiB, int Iterations, int Parallelism, string Salt)
{
    /// <summary>64 MiB, 3 passes, 4 lanes: the same defaults Bitwarden uses. About a second on a typical PC.</summary>
    public static KdfParams NewDefault() => new(65536, 3, 4, Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));

    /// <summary>The key strengths offered in Settings. Stronger means slower to unlock, and much slower to guess.</summary>
    public static readonly (string Name, int MemoryKiB, int Iterations, string Note)[] Presets =
    [
        ("Standard", 65536, 3, "64 MiB, 3 passes. About a second to unlock."),
        ("Strong", 262144, 4, "256 MiB, 4 passes. A few seconds to unlock."),
        ("Maximum", 1048576, 4, "1 GiB, 4 passes. Slow to unlock; needs a PC with plenty of memory."),
    ];

    public static KdfParams FromPreset(string name)
    {
        var p = Presets.FirstOrDefault(x => x.Name == name);
        if (p.Name == null) p = Presets[0];
        return new(p.MemoryKiB, p.Iterations, 4, Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));
    }

    public string PresetName => Presets.FirstOrDefault(x => x.MemoryKiB == MemoryKiB && x.Iterations == Iterations).Name ?? $"Custom ({MemoryKiB / 1024} MiB, {Iterations} passes)";

    /// <summary>Tiny settings so the self-test can create and unlock vaults quickly. Never used for real vaults.</summary>
    public static KdfParams NewForTests() => new(1024, 1, 1, Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));
}

/// <summary>What's inside the encrypted part of the file.</summary>
public sealed class VaultData
{
    public int Version { get; set; } = 1;
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Modified { get; set; } = DateTime.Now;
    public List<VaultItem> Items { get; set; } = [];
    /// <summary>The VaultHawk Server account this vault syncs with (null when it doesn't). Encrypted with the vault.</summary>
    public SyncState? Sync { get; set; }
}

/// <summary>What a vault needs to sync: the account's session, keys, and how far each place has been synced.</summary>
public sealed class SyncState
{
    public string ServerUrl { get; set; } = "";
    public string Username { get; set; } = "";
    public string Token { get; set; } = "";
    /// <summary>The account's data key (base64). The server only has it sealed with the account password.</summary>
    public string DataKey { get; set; } = "";
    public string? PublicKey { get; set; }
    public string? PrivateKey { get; set; }
    public long LastSeq { get; set; }
    /// <summary>For each record: the edit time (Unix ms) the server last had, to spot local changes.</summary>
    public Dictionary<string, long> Known { get; set; } = [];
    public Dictionary<string, ShareState> Shares { get; set; } = [];
    public DateTime? LastSync { get; set; }
    public string? LastError { get; set; }
    /// <summary>The server signed this device out (password changed, removed in the panel): sign in again.</summary>
    public bool NeedsSignIn { get; set; }
}

public sealed class ShareState
{
    public string Name { get; set; } = "";
    public string Owner { get; set; } = "";
    public string Role { get; set; } = "viewer";
    public string Key { get; set; } = "";
    public long LastSeq { get; set; }
    public Dictionary<string, long> Known { get; set; } = [];
    public List<string> Members { get; set; } = [];
}

/// <summary>The file on disk: a small readable JSON header plus the encrypted vault.</summary>
public sealed class VaultHeader
{
    public string Format { get; set; } = VaultFile.FormatName;
    public int Version { get; set; } = 1;
    public string Kdf { get; set; } = "argon2id";
    public KdfParams Params { get; set; } = KdfParams.NewDefault();
    public string Cipher { get; set; } = "aes-256-gcm";
    public string Nonce { get; set; } = "";
    /// <summary>Ciphertext followed by the 16-byte GCM tag, base64.</summary>
    public string Data { get; set; } = "";
}

public enum UnlockStatus { Ok, WrongPassword, Damaged }

/// <summary>
/// Reads and writes the encrypted vault file.
/// <list type="bullet">
/// <item>The master password goes through Argon2id (salt and settings in the header) to make a 256-bit key.</item>
/// <item>The vault (JSON) is encrypted with AES-256-GCM and a fresh random 96-bit nonce on every save.</item>
/// <item>The header's format, version and Argon2id settings are bound in as associated data, so editing them makes
/// the file fail to open instead of quietly weakening it.</item>
/// <item>Saves go to a temporary file first and then replace the vault, so a crash mid-save can't leave half a file;
/// the previous version is kept as <c>vault.vaulthawk.bak</c>.</item>
/// </list>
/// The master password and the key are never written anywhere.
/// </summary>
public static class VaultFile
{
    public const string FormatName = "VaultHawk";
    private const int KeySize = 32, NonceSize = 12, TagSize = 16;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions HeaderJson = new() { WriteIndented = true };

    public static string SerializeItem(VaultItem item) => JsonSerializer.Serialize(item, Json);
    public static VaultItem? DeserializeItem(string json) => JsonSerializer.Deserialize<VaultItem>(json, Json);

    /// <summary>Argon2id → 32-byte key. Slow on purpose; call it off the UI thread.</summary>
    public static byte[] DeriveKey(string password, KdfParams p)
    {
        var pw = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));
        try
        {
            using var argon = new Argon2id(pw)
            {
                Salt = Convert.FromBase64String(p.Salt),
                MemorySize = p.MemoryKiB,
                Iterations = p.Iterations,
                DegreeOfParallelism = p.Parallelism,
            };
            return argon.GetBytes(KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pw);
        }
    }

    private static byte[] Aad(VaultHeader h) =>
        Encoding.UTF8.GetBytes($"{h.Format}|{h.Version}|{h.Kdf}|{h.Params.MemoryKiB}|{h.Params.Iterations}|{h.Params.Parallelism}|{h.Params.Salt}|{h.Cipher}");

    public static VaultHeader ReadHeader(string path)
    {
        var h = JsonSerializer.Deserialize<VaultHeader>(File.ReadAllText(path)) ?? throw new InvalidDataException("The vault file is empty.");
        if (h.Format != FormatName) throw new InvalidDataException("This isn't a VaultHawk vault file.");
        if (h.Version != 1) throw new InvalidDataException($"This vault was made by a newer VaultHawk (format {h.Version}). Update VaultHawk to open it.");
        if (h.Kdf != "argon2id" || h.Cipher != "aes-256-gcm") throw new InvalidDataException("The vault file uses settings this VaultHawk doesn't know.");
        // Refuse settings an edited header could use to make the password easy to guess, or to exhaust memory.
        if (h.Params.MemoryKiB < 1024 || h.Params.MemoryKiB > 4 * 1024 * 1024 || h.Params.Iterations is < 1 or > 100 || h.Params.Parallelism is < 1 or > 64)
            throw new InvalidDataException("The vault file's key settings are out of range.");
        return h;
    }

    /// <summary>Decrypts a vault with a key. A wrong key and a tampered file look the same to AES-GCM.</summary>
    public static (UnlockStatus Status, VaultData? Data) Decrypt(VaultHeader h, byte[] key)
    {
        try
        {
            var nonce = Convert.FromBase64String(h.Nonce);
            var blob = Convert.FromBase64String(h.Data);
            if (nonce.Length != NonceSize || blob.Length < TagSize) return (UnlockStatus.Damaged, null);
            var cipher = blob.AsSpan(0, blob.Length - TagSize);
            var tag = blob.AsSpan(blob.Length - TagSize);
            var plain = new byte[cipher.Length];
            try
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonce, cipher, tag, plain, Aad(h));
            }
            catch (AuthenticationTagMismatchException)
            {
                return (UnlockStatus.WrongPassword, null);
            }
            try
            {
                var data = JsonSerializer.Deserialize<VaultData>(plain, Json);
                return data == null ? (UnlockStatus.Damaged, null) : (UnlockStatus.Ok, data);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        catch (FormatException) { return (UnlockStatus.Damaged, null); }
        catch (JsonException) { return (UnlockStatus.Damaged, null); }
    }

    /// <summary>Encrypts and writes the vault (atomically, keeping a .bak of the previous version).</summary>
    public static void Write(string path, KdfParams p, byte[] key, VaultData data)
    {
        var header = new VaultHeader { Params = p };
        var plain = JsonSerializer.SerializeToUtf8Bytes(data, Json);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var blob = new byte[plain.Length + TagSize];
            using (var aes = new AesGcm(key, TagSize))
                aes.Encrypt(nonce, plain, blob.AsSpan(0, plain.Length), blob.AsSpan(plain.Length), Aad(header));
            header.Nonce = Convert.ToBase64String(nonce);
            header.Data = Convert.ToBase64String(blob);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".saving";
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(header, HeaderJson));
        using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            fs.Write(bytes);
            fs.Flush(true);
        }
        if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
        File.Move(temp, path, overwrite: true);
    }
}
