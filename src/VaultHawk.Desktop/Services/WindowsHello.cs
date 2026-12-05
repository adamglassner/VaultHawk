using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text.Json;
using Windows.Security.Credentials;

namespace VaultHawk.Services;

/// <summary>
/// Unlock with Windows Hello (face, fingerprint or PIN).
/// <para>
/// Turning it on creates a Windows Hello key just for VaultHawk. Windows keeps its private half in the PC's security
/// chip (TPM) and only uses it after Hello says it's you. VaultHawk asks it to sign a random challenge; the signature
/// (always the same for the same challenge) is hashed into a wrapping key that encrypts the vault key with AES-256-GCM.
/// The result is also protected with DPAPI for this Windows account, and saved as <c>hello.json</c> next to the vault.
/// Without Hello's approval on this PC the vault key can't be unwrapped. The master password always works too.
/// </para>
/// Changing the master password turns Windows Hello off; turn it on again afterwards.
/// </summary>
public static class WindowsHello
{
    private const string KeyName = "VaultHawk";

    private sealed class Wrapped
    {
        public string Challenge { get; set; } = "";
        public string Nonce { get; set; } = "";
        public string Data { get; set; } = "";
        /// <summary>The vault's Argon2id salt, so a hello.json from another vault is ignored.</summary>
        public string VaultSalt { get; set; } = "";
    }

    public static string FilePath => Path.Combine(Path.GetDirectoryName(Vault.FilePath)!, "hello.json");

    /// <summary>Is Windows Hello set up on this PC?</summary>
    public static async Task<bool> IsAvailableAsync()
    {
        if (SelfTest.IsRunning || Screenshots.IsRunning) return false;
        try { return await KeyCredentialManager.IsSupportedAsync(); }
        catch { return false; }
    }

    /// <summary>Has Hello unlock been turned on for the vault file that's there now?</summary>
    public static bool IsEnabled
    {
        get
        {
            try
            {
                if (!File.Exists(FilePath) || !File.Exists(Vault.FilePath)) return false;
                var w = Read();
                return w != null && w.VaultSalt == VaultFile.ReadHeader(Vault.FilePath).Params.Salt;
            }
            catch { return false; }
        }
    }

    private static Wrapped? Read()
    {
        var protectedBytes = File.ReadAllBytes(FilePath);
        var json = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
        return JsonSerializer.Deserialize<Wrapped>(json);
    }

    private static byte[] WrapKey(byte[] signature)
    {
        try { return SHA256.HashData(signature); }
        finally { CryptographicOperations.ZeroMemory(signature); }
    }

    /// <summary>Turns Hello unlock on for the open vault. Shows the Windows Hello prompt. Returns an error, or null.</summary>
    public static async Task<string?> EnableAsync()
    {
        if (Vault.Mode != VaultMode.File) return "Open your vault first.";
        if (!await IsAvailableAsync()) return "Windows Hello isn't set up on this PC. Set up a face, fingerprint or PIN in Windows Settings › Accounts › Sign-in options first.";
        var create = await KeyCredentialManager.RequestCreateAsync(KeyName, KeyCredentialCreationOption.ReplaceExisting);
        if (create.Status != KeyCredentialStatus.Success) return Message(create.Status);

        var challenge = RandomNumberGenerator.GetBytes(32);
        var sign = await create.Credential.RequestSignAsync(challenge.AsBuffer());
        if (sign.Status != KeyCredentialStatus.Success) return Message(sign.Status);
        var wrapKey = WrapKey(sign.Result.ToArray());

        var vaultKey = Vault.CopyKey();
        if (vaultKey == null) return "Open your vault first.";
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var blob = new byte[vaultKey.Length + 16];
            using (var aes = new AesGcm(wrapKey, 16))
                aes.Encrypt(nonce, vaultKey, blob.AsSpan(0, vaultKey.Length), blob.AsSpan(vaultKey.Length));
            var w = new Wrapped
            {
                Challenge = Convert.ToBase64String(challenge),
                Nonce = Convert.ToBase64String(nonce),
                Data = Convert.ToBase64String(blob),
                VaultSalt = VaultFile.ReadHeader(Vault.FilePath).Params.Salt,
            };
            var json = JsonSerializer.SerializeToUtf8Bytes(w);
            File.WriteAllBytes(FilePath, ProtectedData.Protect(json, null, DataProtectionScope.CurrentUser));
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(vaultKey);
            CryptographicOperations.ZeroMemory(wrapKey);
        }
    }

    /// <summary>Turns Hello unlock off and deletes the Hello key.</summary>
    public static async Task DisableAsync()
    {
        try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
        try { if (!SelfTest.IsRunning && !Screenshots.IsRunning) await KeyCredentialManager.DeleteAsync(KeyName); } catch { }
    }

    /// <summary>Unlocks the vault with Windows Hello. Returns an error, or null when it's open.</summary>
    public static async Task<string?> UnlockAsync()
    {
        Wrapped? w;
        try { w = Read(); }
        catch { return "Windows Hello unlock needs setting up again. Unlock with your master password, then turn it back on in Settings."; }
        if (w == null) return "Windows Hello unlock isn't set up.";

        var open = await KeyCredentialManager.OpenAsync(KeyName);
        if (open.Status != KeyCredentialStatus.Success) return Message(open.Status);
        var sign = await open.Credential.RequestSignAsync(Convert.FromBase64String(w.Challenge).AsBuffer());
        if (sign.Status != KeyCredentialStatus.Success) return Message(sign.Status);
        var wrapKey = WrapKey(sign.Result.ToArray());
        try
        {
            var nonce = Convert.FromBase64String(w.Nonce);
            var blob = Convert.FromBase64String(w.Data);
            var key = new byte[blob.Length - 16];
            using (var aes = new AesGcm(wrapKey, 16))
                aes.Decrypt(nonce, blob.AsSpan(0, key.Length), blob.AsSpan(key.Length), key);
            var (status, error) = await Vault.UnlockWithKeyAsync(key);
            return status == UnlockStatus.Ok ? null : error ?? "Couldn't open the vault with Windows Hello.";
        }
        catch (AuthenticationTagMismatchException)
        {
            return "Windows Hello unlock no longer matches this vault. Unlock with your master password, then turn it back on in Settings.";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(wrapKey);
        }
    }

    private static string Message(KeyCredentialStatus status) => status switch
    {
        KeyCredentialStatus.UserCanceled => "Windows Hello was cancelled.",
        KeyCredentialStatus.NotFound => "The Windows Hello key for VaultHawk is gone. Unlock with your master password and turn Windows Hello on again in Settings.",
        KeyCredentialStatus.UserPrefersPassword => "Use your master password instead.",
        KeyCredentialStatus.SecurityDeviceLocked => "Windows Hello is locked after too many tries. Use your master password.",
        _ => "Windows Hello didn't work (" + status + ").",
    };
}
