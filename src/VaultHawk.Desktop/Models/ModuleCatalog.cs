namespace VaultHawk.Models;

/// <summary>
/// Every section of VaultHawk. Home, Vault, Generator and Security have their own pages; everything else uses the
/// generic ComingSoonView built from this data. Add a module here and it appears in the sidebar automatically.
/// </summary>
public static class ModuleCatalog
{
    public static readonly ModuleInfo Home = new()
    {
        Key = "home", Title = "Home", Glyph = Ic.Home, IsComingSoon = false,
        Tagline = "Favorites, recently used items and your vault's health at a glance.",
    };

    public static readonly ModuleInfo VaultPage = new()
    {
        Key = "vault", Title = "Vault", Glyph = Ic.ShieldKeyhole, IsComingSoon = false,
        Tagline = "Every login, card, identity, note, key and Wi-Fi network you keep.",
    };

    public static readonly ModuleInfo Generator = new()
    {
        Key = "generator", Title = "Generator", Glyph = Ic.Password, IsComingSoon = false,
        Tagline = "Strong passwords, passphrases and PINs.",
    };

    public static readonly ModuleInfo Security = new()
    {
        Key = "security", Title = "Security", Glyph = Ic.ShieldCheck, IsComingSoon = false,
        Tagline = "Weak, reused and old passwords, and logins without two-step sign-in.",
    };

    public static readonly IReadOnlyList<ModuleInfo> Sidebar =
    [
        Home,
        VaultPage,
        Generator,
        Security,
        new()
        {
            Key = "passkeys", Title = "Passkeys", Glyph = Ic.Fingerprint,
            Tagline = "Sign in without passwords, with keys VaultHawk keeps for you.",
            Description = "Passkeys replace passwords with a key pair: the website keeps the public half and VaultHawk keeps the private half, so there's nothing to phish, reuse or leak. VaultHawk will create and store passkeys when a site offers them, sign you in with Windows Hello, and keep them in sync across your devices through VaultHawk Server. Two sample logins (Northwind Mail and Codeforge) already show a passkey badge.",
            PrimaryAction = "New passkey",
            Kpis = ["Passkeys", "Sites that offer them", "Synced devices"],
            Columns = ["Website", "Account", "Created", "Last used"],
            Features =
            [
                "Create and save passkeys from the browser extension",
                "Sign in with Windows Hello (face, fingerprint or PIN)",
                "Passkeys sync to your other devices",
                "See which saved sites support passkeys",
                "Keep a password as a backup or remove it",
                "Import and export passkeys (FIDO credential exchange)",
            ],
        },
        new()
        {
            Key = "sharing", Title = "Sharing & family", Glyph = Ic.Team,
            Tagline = "Shared collections for your household or team.",
            Description = "Share some items without sharing your whole vault. Put the Wi-Fi password, streaming logins and house codes in a Family collection that everyone can use, give someone read-only access or let them edit, and take access away at any time. Each person keeps their own master password; shared items are encrypted to each member. The sample already has a Family collection.",
            PrimaryAction = "New collection",
            Kpis = ["Collections", "Members", "Shared items"],
            Columns = ["Collection", "Members", "Items", "Your access"],
            Features =
            [
                "Shared collections (Family, Work…)",
                "Invite people by email through VaultHawk Server",
                "View-only, can edit and manage permissions",
                "Hide passwords but still allow autofill",
                "Take back access at any time",
                "Activity log of who changed what",
            ],
        },
        new()
        {
            Key = "send", Title = "Secure send", Glyph = Ic.SendClock,
            Tagline = "Send a password or file with a link that expires.",
            Description = "Send a password, a note or a file to someone who doesn't use VaultHawk. The contents are encrypted before they leave your PC, and the key is in the link itself, so the server can't read them. Links can expire after a time or a number of views and can be protected with a password.",
            PrimaryAction = "New send",
            Kpis = ["Active sends", "Views", "Expired"],
            Columns = ["Send", "Type", "Views", "Expires"],
            Features =
            [
                "Send text or files up to 100 MB",
                "Expire after a date or a number of views",
                "Optional password on the link",
                "End-to-end encrypted, the key stays in the link",
                "Delete a send at any time",
                "Hosted on your own VaultHawk Server",
            ],
        },
        new()
        {
            Key = "autofill", Title = "Autofill & browser", Glyph = Ic.Extension,
            Tagline = "Fill logins, cards and forms in your browser.",
            Description = "A VaultHawk extension for Chrome, Edge and Firefox, released through the Bytehawk Studio Launcher like KeepHawk and SnipHawk. It fills usernames, passwords and one-time codes on the right sites only, offers to save new logins and generate passwords on sign-up forms, and fills cards and addresses at checkout. It talks to the desktop app, so the vault stays locked behind your master password.",
            PrimaryAction = "Get the extension",
            Kpis = ["Browsers", "Autofills this week", "Saved from browser"],
            Columns = ["Browser", "Status", "Version", "Last seen"],
            Features =
            [
                "Extensions for Chrome, Edge and Firefox",
                "Fill on the matching website only (phishing protection)",
                "Fill one-time codes automatically",
                "Save new logins and password changes",
                "Generate passwords on sign-up forms",
                "Fill cards, addresses and identities",
                "Global hotkey to fill in desktop apps",
            ],
        },
        new()
        {
            Key = "import", Title = "Import & export", Glyph = Ic.Import,
            Tagline = "Move in from another password manager, or take your data with you.",
            Description = "Bring your passwords over from your browser (Chrome, Edge, Firefox), Bitwarden, 1Password, KeePass, LastPass, Dashlane and plain CSV files. VaultHawk shows what it found and flags duplicates before anything is added. Export to an encrypted VaultHawk backup, or to CSV and JSON when you need to move again.",
            PrimaryAction = "Import",
            Kpis = ["Imported", "Duplicates found", "Last backup"],
            Columns = ["File", "Source", "Items", "Imported"],
            Features =
            [
                "Import from Chrome, Edge and Firefox",
                "Import from Bitwarden, 1Password, KeePass, LastPass and Dashlane",
                "Plain CSV with column matching",
                "Preview and remove duplicates first",
                "Encrypted VaultHawk backups (with SafeHawk)",
                "Export to CSV and JSON",
            ],
        },
        new()
        {
            Key = "emergency", Title = "Emergency access", Glyph = Ic.PersonHeart,
            Tagline = "Let someone you trust get in if something happens to you.",
            Description = "Pick a trusted person who can ask for access to your vault in an emergency. You choose a waiting period; if you don't turn the request down in that time, they get view-only or full access. You can see and cancel requests at any time.",
            PrimaryAction = "Add trusted contact",
            Kpis = ["Trusted contacts", "Waiting period", "Open requests"],
            Columns = ["Contact", "Access", "Waiting period", "Status"],
            Features =
            [
                "Trusted contacts with their own VaultHawk account",
                "Waiting period from 1 to 90 days",
                "View-only or take-over access",
                "Turn down a request at any time",
                "Notifications for every request",
            ],
        },
        new()
        {
            Key = "devices", Title = "Devices & sync", Glyph = Ic.CloudSync,
            Tagline = "Keep your vault in sync through your own VaultHawk Server.",
            Description = "Like the other Bytehawk apps, VaultHawk will sync through a server you host yourself (Windows, Linux or Docker). The vault is encrypted on your PC before it's sent, so the server only ever stores data it can't read. See which devices are signed in, sign one out, and keep working offline; changes sync when you're back.",
            PrimaryAction = "Connect to a server",
            Kpis = ["Devices", "Last sync", "Server"],
            Columns = ["Device", "App", "Last seen", "Location"],
            Features =
            [
                "VaultHawk Server for Windows, Linux and Docker",
                "End-to-end encrypted sync",
                "Works offline; syncs when it can",
                "Sign out a lost device",
                "Phone apps for Android and iOS",
                "Admin panel for families and small teams",
            ],
        },
        new()
        {
            Key = "trash", Title = "Trash", Glyph = Ic.Delete,
            Tagline = "Deleted items, kept for 30 days.",
            Description = "Items you delete stay in the Trash for 30 days so you can bring them back. Empty it yourself any time, or let VaultHawk clear older items automatically. Password history for each login is kept with the item.",
            PrimaryAction = "Empty trash",
            Kpis = ["Items", "Oldest", "Clears in"],
            Columns = ["Item", "Type", "Deleted", "Clears"],
            Features =
            [
                "Restore deleted items",
                "Automatically cleared after 30 days",
                "Delete forever",
                "Password history on every login",
            ],
        },
    ];

    public static readonly ModuleInfo Settings = new()
    {
        Key = "settings", Title = "Settings", Glyph = Ic.Settings,
        Tagline = "Unlocking, auto-lock, clipboard, appearance and more.",
        Description = "Set and change your master password, unlock with Windows Hello, choose when VaultHawk locks itself (on idle, on sleep, when Windows locks), how long copied passwords stay on the clipboard, the generator's defaults, light or dark mode, and keyboard shortcuts. Advanced settings cover the key derivation strength (Argon2id) and a printable emergency kit.",
        PrimaryAction = "Save",
        Columns = ["Setting", "Value"],
        Features =
        [
            "Master password and a recovery kit to print",
            "Unlock with Windows Hello",
            "Lock after idle, on sleep and when Windows locks",
            "Clear the clipboard after 10 seconds to 5 minutes",
            "Generator defaults",
            "Light, dark or match Windows",
            "Argon2id key derivation settings",
            "Keyboard shortcuts and a global autofill hotkey",
        ],
    };

    public static IEnumerable<ModuleInfo> All => Sidebar.Append(Settings);

    public static ModuleInfo? Find(string key) => All.FirstOrDefault(m => m.Key == key);
}
