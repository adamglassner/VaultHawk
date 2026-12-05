using System.IO;
using System.Security.Cryptography;
using System.Text;
using VaultHawk.Models;

namespace VaultHawk.Services;

/// <summary>
/// VaultHawk's passkey authenticator (WebAuthn level 2, ES256 / P-256). The browser extension hands it what the website
/// asked for; it makes or uses the key pair kept in the matching login and returns WebAuthn-formatted results:
/// <list type="bullet">
/// <item><b>Create:</b> a new P-256 key pair, attestation format "none", authenticator data with the attested credential
/// (AAGUID, credential id and the public key as COSE), all CBOR-encoded.</item>
/// <item><b>Get:</b> an ECDSA signature (DER) over authenticator data + SHA-256 of the client data, like any security key.</item>
/// </list>
/// The vault being unlocked counts as user verification. The signature counter stays 0, as synced passkeys do.
/// </summary>
public static class Passkeys
{
    /// <summary>VaultHawk's authenticator id (AAGUID), shown by some sites as the passkey's provider.</summary>
    public static readonly byte[] Aaguid = Convert.FromHexString("7a8f1c2e4b6d4e0a9c3f5b7d1e2a4c68");

    private const byte FlagUserPresent = 0x01, FlagUserVerified = 0x04, FlagBackupEligible = 0x08, FlagBackedUp = 0x10, FlagAttested = 0x40;

    public static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromB64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    /// <summary>Is <paramref name="rpId"/> the page's domain or a parent of it (and not just a public suffix)?</summary>
    public static bool RpIdAllowed(string rpId, string originHost)
    {
        rpId = rpId.ToLowerInvariant().TrimEnd('.');
        originHost = originHost.ToLowerInvariant().TrimEnd('.');
        if (rpId.Length == 0) return false;
        if (originHost != rpId && !originHost.EndsWith("." + rpId)) return false;
        return Domains.Registrable(rpId) != null || rpId == "localhost";
    }

    public sealed record CreateResult(string CredentialId, string AttestationObject, string AuthenticatorData, string PublicKeySpki, VaultItem Item);

    /// <summary>Makes a new passkey and saves it in the matching login (or a new login).</summary>
    public static CreateResult Create(string rpId, string rpName, string userHandle, string userName, string displayName, IEnumerable<string>? exclude = null)
    {
        if (Vault.IsLocked) throw new InvalidOperationException("VaultHawk is locked.");
        var all = Vault.Items.SelectMany(i => i.Passkeys.Select(p => (Item: i, Passkey: p))).ToList();
        if (exclude != null && exclude.Any(x => all.Any(a => a.Passkey.CredentialId == x)))
            throw new InvalidOperationException("You already have a passkey for this account in VaultHawk.");

        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var credId = RandomNumberGenerator.GetBytes(16);
        var pk = new Passkey(B64Url(credId), rpId, rpName.Length > 0 ? rpName : rpId, userHandle, userName, displayName.Length > 0 ? displayName : userName,
            Convert.ToBase64String(ec.ExportPkcs8PrivateKey()), DateTime.Now);

        // The login it belongs to: same site and username, or same site without a username yet, or a new one.
        var item = Vault.Items.Where(i => i.Kind == ItemKind.Login && Domains.SameSite(i.Website, rpId))
                       .OrderByDescending(i => string.Equals(i.Username, userName, StringComparison.OrdinalIgnoreCase))
                       .ThenBy(i => i.Username == null ? 0 : 1)
                       .FirstOrDefault(i => i.Username == null || string.Equals(i.Username, userName, StringComparison.OrdinalIgnoreCase));
        VaultItem target;
        if (item != null)
        {
            target = item.Clone();
            target.Username ??= userName.Length > 0 ? userName : null;
            // A site keeps one passkey per account (user handle): replace an older one.
            target.Passkeys.RemoveAll(p => p.RpId == rpId && p.UserHandle == userHandle);
        }
        else
        {
            target = new VaultItem
            {
                Kind = ItemKind.Login,
                Title = rpName.Length > 0 ? rpName : rpId,
                Username = userName.Length > 0 ? userName : null,
                Website = "https://" + rpId,
                Folder = "Passkeys",
                Color = Kinds.ColorFor(rpName.Length > 0 ? rpName : rpId),
            };
        }
        target.Passkeys.Add(pk);
        target.Subtitle = Kinds.MakeSubtitle(target);
        target.Modified = DateTime.Now;
        Vault.Upsert(target);

        var ep = ec.ExportParameters(false);
        byte[] cose = Cbor.Map(
            (Cbor.Int(1), Cbor.Int(2)),      // kty: EC2
            (Cbor.Int(3), Cbor.Int(-7)),     // alg: ES256
            (Cbor.Int(-1), Cbor.Int(1)),     // crv: P-256
            (Cbor.Int(-2), Cbor.Bytes(ep.Q.X!)),
            (Cbor.Int(-3), Cbor.Bytes(ep.Q.Y!)));
        var authData = AuthData(rpId, FlagUserPresent | FlagUserVerified | FlagBackupEligible | FlagBackedUp | FlagAttested, attested: (credId, cose));
        byte[] attestation = Cbor.Map(
            (Cbor.Text("fmt"), Cbor.Text("none")),
            (Cbor.Text("attStmt"), Cbor.Map()),
            (Cbor.Text("authData"), Cbor.Bytes(authData)));
        return new CreateResult(pk.CredentialId, B64Url(attestation), B64Url(authData), B64Url(ec.ExportSubjectPublicKeyInfo()), target);
    }

    /// <summary>The passkeys a site can use: for its domain, and (when the site lists some) only those ids.</summary>
    public static List<(VaultItem Item, Passkey Passkey)> For(string rpId, IEnumerable<string>? allow = null)
    {
        var allowed = allow?.ToHashSet();
        return Vault.Items.SelectMany(i => i.Passkeys.Select(p => (Item: i, Passkey: p)))
            .Where(x => x.Passkey.RpId.Equals(rpId, StringComparison.OrdinalIgnoreCase) && (allowed == null || allowed.Count == 0 || allowed.Contains(x.Passkey.CredentialId)))
            .ToList();
    }

    public sealed record GetResult(string CredentialId, string AuthenticatorData, string Signature, string UserHandle);

    /// <summary>Signs in with a passkey: signs the site's challenge (inside <paramref name="clientDataJson"/>).</summary>
    public static GetResult Get(string credentialId, string rpId, byte[] clientDataJson)
    {
        var found = For(rpId).FirstOrDefault(x => x.Passkey.CredentialId == credentialId);
        if (found.Passkey == null) throw new InvalidOperationException("That passkey isn't in VaultHawk.");
        using var ec = ECDsa.Create();
        ec.ImportPkcs8PrivateKey(Convert.FromBase64String(found.Passkey.PrivateKey), out _);
        var authData = AuthData(rpId, FlagUserPresent | FlagUserVerified | FlagBackupEligible | FlagBackedUp, attested: null);
        var signed = authData.Concat(SHA256.HashData(clientDataJson)).ToArray();
        var signature = ec.SignData(signed, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        var item = found.Item.Clone();
        int i = item.Passkeys.FindIndex(p => p.CredentialId == credentialId);
        item.Passkeys[i] = item.Passkeys[i] with { LastUsed = DateTime.Now };
        item.LastUsed = DateTime.Now;
        Vault.Upsert(item);
        return new GetResult(credentialId, B64Url(authData), B64Url(signature), found.Passkey.UserHandle);
    }

    public static void Remove(VaultItem item, Passkey passkey)
    {
        var copy = item.Clone();
        copy.Passkeys.RemoveAll(p => p.CredentialId == passkey.CredentialId);
        copy.Modified = DateTime.Now;
        Vault.Upsert(copy);
    }

    private static byte[] AuthData(string rpId, int flags, (byte[] CredId, byte[] Cose)? attested)
    {
        var ms = new MemoryStream();
        ms.Write(SHA256.HashData(Encoding.UTF8.GetBytes(rpId)));
        ms.WriteByte((byte)flags);
        ms.Write(new byte[4]); // signature counter: 0
        if (attested is { } a)
        {
            ms.Write(Aaguid);
            ms.WriteByte((byte)(a.CredId.Length >> 8));
            ms.WriteByte((byte)(a.CredId.Length & 0xFF));
            ms.Write(a.CredId);
            ms.Write(a.Cose);
        }
        return ms.ToArray();
    }
}

/// <summary>Just enough CBOR (RFC 8949) for WebAuthn: integers, byte strings, text and maps.</summary>
public static class Cbor
{
    private static byte[] Head(int major, ulong value)
    {
        byte m = (byte)(major << 5);
        if (value < 24) return [(byte)(m | value)];
        if (value <= 0xFF) return [(byte)(m | 24), (byte)value];
        if (value <= 0xFFFF) return [(byte)(m | 25), (byte)(value >> 8), (byte)value];
        if (value <= 0xFFFFFFFF) return [(byte)(m | 26), (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
        var b = new byte[9];
        b[0] = (byte)(m | 27);
        for (int i = 0; i < 8; i++) b[8 - i] = (byte)(value >> (8 * i));
        return b;
    }

    public static byte[] Int(long v) => v >= 0 ? Head(0, (ulong)v) : Head(1, (ulong)(-1 - v));
    public static byte[] Bytes(byte[] b) => [.. Head(2, (ulong)b.Length), .. b];
    public static byte[] Text(string s) { var b = Encoding.UTF8.GetBytes(s); return [.. Head(3, (ulong)b.Length), .. b]; }

    public static byte[] Map(params (byte[] Key, byte[] Value)[] entries)
    {
        var ms = new MemoryStream();
        ms.Write(Head(5, (ulong)entries.Length));
        foreach (var (k, v) in entries) { ms.Write(k); ms.Write(v); }
        return ms.ToArray();
    }
}

/// <summary>Which websites count as "the same site" for filling: the same registrable domain (example.co.uk, not co.uk).</summary>
public static class Domains
{
    // Common two-part public suffixes. Anything else is treated as a one-part suffix (.com, .org, .example…).
    private static readonly HashSet<string> TwoPart =
    [
        "co.uk", "org.uk", "ac.uk", "gov.uk", "me.uk", "ltd.uk", "plc.uk", "net.uk", "sch.uk", "nhs.uk",
        "com.au", "net.au", "org.au", "edu.au", "gov.au", "co.nz", "org.nz", "net.nz", "govt.nz",
        "co.jp", "ne.jp", "or.jp", "ac.jp", "go.jp", "co.kr", "or.kr", "com.br", "net.br", "org.br", "gov.br",
        "com.mx", "org.mx", "gob.mx", "com.ar", "com.cn", "net.cn", "org.cn", "gov.cn", "com.hk", "com.tw", "org.tw",
        "co.in", "net.in", "org.in", "gov.in", "co.za", "org.za", "gov.za", "com.sg", "edu.sg", "gov.sg", "com.my",
        "com.tr", "gov.tr", "com.pl", "co.il", "org.il", "co.id", "or.id", "com.ph", "com.vn", "com.pk", "com.ng",
        "com.eg", "com.sa", "com.ua", "co.th", "in.th", "github.io", "gitlab.io", "pages.dev", "netlify.app",
        "vercel.app", "herokuapp.com", "azurewebsites.net", "cloudfront.net", "blogspot.com", "workers.dev",
    ];

    /// <summary>"mail.example.co.uk" → "example.co.uk"; null for IP addresses, single labels and bare suffixes.</summary>
    public static string? Registrable(string host)
    {
        host = host.ToLowerInvariant().TrimEnd('.');
        if (System.Net.IPAddress.TryParse(host, out _)) return null;
        var parts = host.Split('.');
        if (parts.Length < 2) return null;
        string lastTwo = parts[^2] + "." + parts[^1];
        if (TwoPart.Contains(lastTwo)) return parts.Length >= 3 ? parts[^3] + "." + lastTwo : null;
        return lastTwo;
    }

    public static string? Host(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var u = url.Contains("://") ? url : "https://" + url;
        return Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.Host.ToLowerInvariant() : null;
    }

    /// <summary>Does a saved website belong to the same site as a page (same host, or same registrable domain)?</summary>
    public static bool SameSite(string? savedUrl, string pageUrlOrHost)
    {
        var a = Host(savedUrl);
        var b = Host(pageUrlOrHost);
        if (a == null || b == null) return false;
        if (a == b) return true;
        var ra = Registrable(a);
        return ra != null && ra == Registrable(b);
    }
}
