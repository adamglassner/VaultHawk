using System.Security.Cryptography;
using System.Text;

namespace VaultHawk.Sync;

/// <summary>
/// End-to-end encryption for VaultHawk sync (see server/PROTOCOL.md). The server only ever sees
/// <see cref="Credentials.AuthSecret"/> (to check a sign-in) and sealed data it can't open.
/// </summary>
public static class SyncCrypto
{
    public const int DefaultIterations = 600_000;
    public const string KeyAad = "vh-key-v1";

    /// <summary>Password → (auth secret for the server, key-encryption key that never leaves the device).</summary>
    public static Credentials DeriveFromPassword(string password, byte[] kdfSalt, int iterations)
    {
        byte[] master = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), kdfSalt, iterations, HashAlgorithmName.SHA256, 64);
        return new Credentials(master[..32], master[32..]);
    }

    /// <summary>Recovery key → (auth secret, key-encryption key). The key is random enough that HKDF is plenty.</summary>
    public static Credentials DeriveFromRecoveryKey(byte[] recoveryKey) => new(
        HKDF.DeriveKey(HashAlgorithmName.SHA256, recoveryKey, 32, salt: [], info: Encoding.UTF8.GetBytes("vh-recovery-auth")),
        HKDF.DeriveKey(HashAlgorithmName.SHA256, recoveryKey, 32, salt: [], info: Encoding.UTF8.GetBytes("vh-recovery-kek")));

    public static byte[] RandomBytes(int count) => RandomNumberGenerator.GetBytes(count);

    /// <summary>AES-256-GCM: "v1." + base64(nonce ‖ ciphertext ‖ tag).</summary>
    public static string Seal(byte[] key, byte[] plaintext, string aad, byte[]? nonce = null) =>
        "v1." + Convert.ToBase64String(SealBytes(key, plaintext, aad, nonce));

    public static byte[] Open(byte[] key, string sealedText, string aad)
    {
        if (!sealedText.StartsWith("v1.", StringComparison.Ordinal)) throw new CryptographicException("Unknown format.");
        return OpenBytes(key, Convert.FromBase64String(sealedText[3..]), aad);
    }

    /// <summary>Binary form for files: nonce ‖ ciphertext ‖ tag.</summary>
    public static byte[] SealBytes(byte[] key, byte[] plaintext, string aad, byte[]? nonce = null)
    {
        nonce ??= RandomBytes(12);
        var output = new byte[12 + plaintext.Length + 16];
        nonce.CopyTo(output, 0);
        using var gcm = new AesGcm(key, 16);
        gcm.Encrypt(nonce, plaintext, output.AsSpan(12, plaintext.Length), output.AsSpan(12 + plaintext.Length, 16), Encoding.UTF8.GetBytes(aad));
        return output;
    }

    public static byte[] OpenBytes(byte[] key, byte[] sealedBytes, string aad)
    {
        if (sealedBytes.Length < 28) throw new CryptographicException("Too short.");
        var plaintext = new byte[sealedBytes.Length - 28];
        using var gcm = new AesGcm(key, 16);
        gcm.Decrypt(sealedBytes.AsSpan(0, 12), sealedBytes.AsSpan(12, plaintext.Length), sealedBytes.AsSpan(sealedBytes.Length - 16), plaintext, Encoding.UTF8.GetBytes(aad));
        return plaintext;
    }

    public static string RecordAad(string collection, string id) => $"vh-rec-v1:{collection}:{id}";
    public static string FileAad(string name) => $"vh-file-v1:{name}";

    /// <summary>A new 160-bit recovery key and how it's shown: "GIZT-INJW-…" (base32, groups of four).</summary>
    public static (byte[] Bytes, string Text) NewRecoveryKey()
    {
        var bytes = RandomBytes(20);
        return (bytes, FormatRecoveryKey(bytes));
    }

    public static string FormatRecoveryKey(byte[] bytes)
    {
        string b32 = Base32.Encode(bytes);
        return string.Join("-", Enumerable.Range(0, (b32.Length + 3) / 4).Select(i => b32.Substring(i * 4, Math.Min(4, b32.Length - i * 4))));
    }

    /// <summary>Reads a recovery key however it was typed (spaces, dashes, lower case); null when it isn't one.</summary>
    public static byte[]? ParseRecoveryKey(string text)
    {
        string clean = new(text.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (clean.Length != 32) return null;
        return Base32.Decode(clean);
    }

    /// <summary>What a password or recovery key unlocks: the secret sent to the server and the key kept on the device.</summary>
    public sealed record Credentials(byte[] AuthSecret, byte[] KeyEncryptionKey);
}

public static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (byte b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[]? Decode(string text)
    {
        var output = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (char c in text)
        {
            int v = Alphabet.IndexOf(c);
            if (v < 0) return null;
            buffer = (buffer << 5) | v;
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }
        return output.ToArray();
    }
}

/// <summary>
/// Sealing to someone's public key (for sharing, emergency access): ECDH P-256 with a one-time key, HKDF-SHA256, then
/// AES-256-GCM. Written as <c>"b1." + base64(len(2) ‖ one-time public key (SPKI) ‖ nonce ‖ ciphertext ‖ tag)</c>.
/// Each account has one key pair; its private key is stored on the server sealed with the account's data key.
/// </summary>
public static class Box
{
    public const string PrivateKeyAad = "vh-priv-v1";

    /// <summary>A new key pair: public key (SPKI, base64) and private key (PKCS#8 bytes).</summary>
    public static (string PublicKey, byte[] PrivateKey) NewKeyPair()
    {
        using var ec = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return (Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo()), ec.ExportPkcs8PrivateKey());
    }

    private static byte[] SharedKey(ECDiffieHellman mine, byte[] theirSpki, byte[] ephemeralSpki, string aad)
    {
        using var theirs = ECDiffieHellman.Create();
        theirs.ImportSubjectPublicKeyInfo(theirSpki, out _);
        var secret = mine.DeriveRawSecretAgreement(theirs.PublicKey);
        try { return HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, ephemeralSpki, Encoding.UTF8.GetBytes("vh-box-v1:" + aad)); }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    public static string Seal(string recipientPublicKey, byte[] plaintext, string aad)
    {
        var recipient = Convert.FromBase64String(recipientPublicKey);
        using var eph = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var ephSpki = eph.ExportSubjectPublicKeyInfo();
        var key = SharedKey(eph, recipient, ephSpki, aad);
        try
        {
            var sealedBytes = SyncCrypto.SealBytes(key, plaintext, aad);
            var output = new byte[2 + ephSpki.Length + sealedBytes.Length];
            output[0] = (byte)(ephSpki.Length >> 8);
            output[1] = (byte)ephSpki.Length;
            ephSpki.CopyTo(output, 2);
            sealedBytes.CopyTo(output, 2 + ephSpki.Length);
            return "b1." + Convert.ToBase64String(output);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public static byte[] Open(byte[] privateKey, string sealedText, string aad)
    {
        if (!sealedText.StartsWith("b1.", StringComparison.Ordinal)) throw new CryptographicException("Unknown format.");
        var data = Convert.FromBase64String(sealedText[3..]);
        int len = (data[0] << 8) | data[1];
        if (len <= 0 || 2 + len + 28 > data.Length) throw new CryptographicException("Too short.");
        var ephSpki = data.AsSpan(2, len).ToArray();
        using var mine = ECDiffieHellman.Create();
        mine.ImportPkcs8PrivateKey(privateKey, out _);
        var key = SharedKey(mine, ephSpki, ephSpki, aad);
        try { return SyncCrypto.OpenBytes(key, data.AsSpan(2 + len).ToArray(), aad); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public static string ShareKeyAad(string shareId) => $"vh-share-key-v1:{shareId}";
    public static string ShareRecordAad(string shareId, string id) => $"vh-share-rec-v1:{shareId}:{id}";
    public static string EmergencyAad(string emergencyId) => $"vh-emergency-v1:{emergencyId}";
}

/// <summary>Secure Send: a random key that only lives in the link (after #), so the server can't read what's sent.</summary>
public static class SendCrypto
{
    public const int AccessIterations = 100_000;

    public static string PayloadAad(string sendId) => $"vh-send-v1:{sendId}";
    public static string FileAad(string sendId) => $"vh-send-file-v1:{sendId}";

    public static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromBase64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    /// <summary>What a password-protected send checks: PBKDF2-SHA256(password, "vh-send-access:{id}", 100,000) → 32 bytes.
    /// The recipient's browser computes the same thing in the send page.</summary>
    public static byte[] AccessSecret(string password, string sendId) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes("vh-send-access:" + sendId), AccessIterations, HashAlgorithmName.SHA256, 32);
}
