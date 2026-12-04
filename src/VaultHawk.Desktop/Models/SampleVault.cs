namespace VaultHawk.Models;

/// <summary>
/// The made-up vault the shell opens. Every person, business, number and password here is invented (card numbers are
/// the standard test numbers). Some passwords are deliberately weak, reused or old so the Security page has something
/// to show. Dates are relative to today so the sample never goes stale.
/// </summary>
public static class SampleVault
{
    public const string Owner = "Alex Rivera";
    public const string Email = "alex.rivera@northwind.example";

    private static DateTime Ago(int days, int hour = 10) => DateTime.Today.AddDays(-days).AddHours(hour);

    public static IReadOnlyList<VaultItem> Build() =>
    [
        new()
        {
            Id = "northwind-mail", Kind = ItemKind.Login, Title = "Northwind Mail", Subtitle = Email, Color = "#2F6BDB",
            Folder = "Personal", Favorite = true, Website = "https://mail.northwind.example", Username = Email,
            Password = "t7#Qm2v!Rk9pL@x4Wz", TotpSecret = "JBSWY3DPEHPK3PXP", HasPasskey = true,
            Notes = "Main email. Recovery codes are in the \"Northwind recovery codes\" note.", Tags = ["email", "important"],
            Created = Ago(940), Modified = Ago(12), PasswordChanged = Ago(120), LastUsed = Ago(0, 9),
        },
        new()
        {
            Id = "brightline-bank", Kind = ItemKind.Login, Title = "Brightline Bank", Subtitle = "arivera", Color = "#1A7F52",
            Folder = "Finance", Favorite = true, Website = "https://online.brightline.example", Username = "arivera",
            Password = "Harbor-Lantern-Quilt-48-Orbit", TotpSecret = "KRUGS4ZANFZSAYJAONSWG4TFOQQGC3TE",
            Tags = ["bank"], Created = Ago(1300), Modified = Ago(40), PasswordChanged = Ago(40), LastUsed = Ago(1, 18),
        },
        new()
        {
            Id = "pinecrest-cu", Kind = ItemKind.Login, Title = "Pinecrest Credit Union", Subtitle = "alex.rivera", Color = "#3E8E41",
            Folder = "Finance", Website = "https://pinecrest-cu.example", Username = "alex.rivera", Password = "Pinecrest2019!",
            Notes = "Car loan account.", Tags = ["bank"],
            Created = Ago(2100), Modified = Ago(1180), PasswordChanged = Ago(1180), LastUsed = Ago(26),
        },
        new()
        {
            Id = "larkspur", Kind = ItemKind.Login, Title = "Larkspur Streaming", Subtitle = Email, Color = "#8A3FD1",
            Folder = "Entertainment", Website = "https://larkspur.example", Username = Email, Password = "sunshine22",
            Tags = ["streaming"], Created = Ago(700), Modified = Ago(700), PasswordChanged = Ago(700), LastUsed = Ago(3, 21),
        },
        new()
        {
            Id = "driftwood", Kind = ItemKind.Login, Title = "Driftwood Games", Subtitle = "ArcRunner42", Color = "#D2561F",
            Folder = "Games", Website = "https://account.driftwood.example", Username = "ArcRunner42", Password = "sunshine22",
            Tags = ["games"], Created = Ago(510), Modified = Ago(510), PasswordChanged = Ago(510), LastUsed = Ago(5, 20),
        },
        new()
        {
            Id = "tidewater", Kind = ItemKind.Login, Title = "Tidewater Electric", Subtitle = "rivera.household", Color = "#E3A21A",
            Folder = "Bills", Website = "https://my.tidewater-electric.example", Username = "rivera.household", Password = "Tidewater#Power88",
            Notes = "Autopay on the 15th from Brightline Checking.", Tags = ["bills"],
            Created = Ago(1500), Modified = Ago(820), PasswordChanged = Ago(820), LastUsed = Ago(18),
        },
        new()
        {
            Id = "copperleaf", Kind = ItemKind.Login, Title = "Copperleaf Market", Subtitle = Email, Color = "#B5651D",
            Folder = "Shopping", Website = "https://www.copperleaf.example", Username = Email, Password = "Maple-Leaf-77",
            Tags = ["shopping"], Created = Ago(400), Modified = Ago(400), PasswordChanged = Ago(400), LastUsed = Ago(9),
        },
        new()
        {
            Id = "harbor-hardware", Kind = ItemKind.Login, Title = "Harbor Hardware", Subtitle = "alexr", Color = "#C23B3B",
            Folder = "Shopping", Website = "https://harborhardware.example", Username = "alexr", Password = "Maple-Leaf-77",
            Tags = ["shopping"], Created = Ago(260), Modified = Ago(260), PasswordChanged = Ago(260), LastUsed = Ago(60),
        },
        new()
        {
            Id = "codeforge", Kind = ItemKind.Login, Title = "Codeforge", Subtitle = "arivera-dev", Color = "#24292F",
            Folder = "Work", Favorite = true, Website = "https://codeforge.example", Username = "arivera-dev",
            Password = "Wq8$zN3!cF6^hT1&vB0y", TotpSecret = "MFRGGZDFMZTWQ2LKNNWG23TPOBYXE43U", HasPasskey = true,
            Tags = ["dev", "work"], Created = Ago(880), Modified = Ago(30), PasswordChanged = Ago(95), LastUsed = Ago(0, 8),
        },
        new()
        {
            Id = "boardhawk-server", Kind = ItemKind.Login, Title = "BoardHawk Server", Subtitle = "admin", Color = "#0B7C86",
            Folder = "Bytehawk", Website = "https://boardhawk.home.lan:8443", Username = "admin", Password = "Copper-Falcon-Meadow-62",
            Fields = [new("Admin panel", "https://boardhawk.home.lan:8443/admin")],
            Notes = "Self-hosted on the home server. Back up the data folder before updating.", Tags = ["self-hosted", "bytehawk"],
            Created = Ago(90), Modified = Ago(14), PasswordChanged = Ago(90), LastUsed = Ago(2, 19),
        },
        new()
        {
            Id = "router", Kind = ItemKind.Login, Title = "Home router admin", Subtitle = "admin", Color = "#5B6770",
            Folder = "Home network", Website = "http://192.168.1.1", Username = "admin", Password = "admin123",
            Notes = "Still the password from setup. Change it!", Tags = ["network"],
            Created = Ago(1460), Modified = Ago(1460), PasswordChanged = Ago(1460), LastUsed = Ago(200),
        },
        new()
        {
            Id = "sunflower-tv", Kind = ItemKind.Login, Title = "Sunflower TV", Subtitle = "rivera.family", Color = "#E7B416",
            Folder = "Entertainment", Collection = "Family", Website = "https://sunflower.example", Username = "rivera.family",
            Password = "Pebble!Garden!Comet!19", Notes = "Shared with the family. Kids' profiles have PIN 4417.", Tags = ["streaming", "family"],
            Created = Ago(330), Modified = Ago(45), PasswordChanged = Ago(330), LastUsed = Ago(1, 20),
        },
        new()
        {
            Id = "card-brightline", Kind = ItemKind.Card, Title = "Brightline Rewards", Subtitle = "Visa •••• 1111", Color = "#1D3B8B",
            Folder = "Finance", Favorite = true,
            Fields =
            [
                new("Cardholder", Owner),
                new("Number", "4111 1111 1111 1111", Secret: true, Monospace: true),
                new("Expires", "08 / 2029"),
                new("Security code", "737", Secret: true, Monospace: true),
                new("PIN", "2580", Secret: true, Monospace: true),
                new("Billing ZIP", "02139"),
            ],
            Notes = "2% back on groceries.", Tags = ["credit"], Created = Ago(600), Modified = Ago(600), LastUsed = Ago(2),
        },
        new()
        {
            Id = "card-pinecrest", Kind = ItemKind.Card, Title = "Pinecrest Debit", Subtitle = "Mastercard •••• 4444", Color = "#3E8E41",
            Folder = "Finance",
            Fields =
            [
                new("Cardholder", Owner),
                new("Number", "5555 5555 5555 4444", Secret: true, Monospace: true),
                new("Expires", "11 / 2027"),
                new("Security code", "123", Secret: true, Monospace: true),
            ],
            Tags = ["debit"], Created = Ago(900), Modified = Ago(900), LastUsed = Ago(11),
        },
        new()
        {
            Id = "identity", Kind = ItemKind.Identity, Title = Owner, Subtitle = "Personal details", Color = "#6D4AA8",
            Folder = "Personal",
            Fields =
            [
                new("Full name", Owner),
                new("Email", Email),
                new("Phone", "(555) 010-0142"),
                new("Address", "128 Juniper Lane, Springfield, MA 01105"),
                new("Birthday", "April 9"),
                new("Driver's license", "S12-345-678-901", Secret: true, Monospace: true),
            ],
            Notes = "Used to fill in forms.", Created = Ago(1000), Modified = Ago(70), LastUsed = Ago(15),
        },
        new()
        {
            Id = "recovery-codes", Kind = ItemKind.Note, Title = "Northwind recovery codes", Subtitle = "8 one-time codes", Color = "#2F6BDB",
            Folder = "Personal",
            Fields = [new("Codes", "4F7Q-K2M9  8TZL-1XWC  P3HD-7NVA  Q9RB-5ELK\nW2CS-6JTU  M8YF-3GQP  D5NX-9KHR  B1LV-4ZSE", Secret: true, Monospace: true)],
            Notes = "Each code works once if the phone is lost.", Tags = ["recovery"], Created = Ago(940), Modified = Ago(940), LastUsed = Ago(400),
        },
        new()
        {
            Id = "alarm", Kind = ItemKind.Note, Title = "House alarm & garage", Subtitle = "Codes and the alarm company", Color = "#C23B3B",
            Folder = "Home", Collection = "Family",
            Fields = [new("Alarm code", "7391", Secret: true, Monospace: true), new("Garage keypad", "0864", Secret: true, Monospace: true), new("Monitoring company", "Keystone Alarm · (555) 010-0199")],
            Notes = "Verbal password for the alarm company is \"blue heron\".", Tags = ["home"], Created = Ago(720), Modified = Ago(65), LastUsed = Ago(33),
        },
        new()
        {
            Id = "ssh-homeserver", Kind = ItemKind.SshKey, Title = "Home server", Subtitle = "ED25519 · alex@desk", Color = "#24292F",
            Folder = "Home network",
            Fields =
            [
                new("Public key", "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIK3mV8sXhQ2xYt7cRj4wPpZ9N1bL0eF5gA6dU2kTq8sM alex@desk", Monospace: true),
                new("Private key", "-----BEGIN OPENSSH PRIVATE KEY-----\n(sample key — not a real key)\n-----END OPENSSH PRIVATE KEY-----", Secret: true, Monospace: true),
                new("Fingerprint", "SHA256:x4Y9qZ2mW7rT1vK8nB3cL6pD0sF5hJ9eA2uG4iO7kQw", Monospace: true),
                new("Host", "homeserver.home.lan"),
            ],
            Tags = ["ssh", "self-hosted"], Created = Ago(300), Modified = Ago(300), LastUsed = Ago(2),
        },
        new()
        {
            Id = "wifi-home", Kind = ItemKind.Wifi, Title = "Home Wi-Fi", Subtitle = "Rivera-Home-5G", Color = "#0B7C86",
            Folder = "Home network", Collection = "Family", Favorite = true,
            Fields = [new("Network name", "Rivera-Home-5G"), new("Password", "otter-lamp-violet-canyon", Secret: true, Monospace: true), new("Security", "WPA3 Personal")],
            Created = Ago(500), Modified = Ago(500), PasswordChanged = Ago(500), LastUsed = Ago(4),
        },
        new()
        {
            Id = "wifi-guest", Kind = ItemKind.Wifi, Title = "Guest Wi-Fi", Subtitle = "Rivera-Guest", Color = "#5B6770",
            Folder = "Home network", Collection = "Family",
            Fields = [new("Network name", "Rivera-Guest"), new("Password", "welcome2guests", Secret: true, Monospace: true), new("Security", "WPA2 Personal")],
            Created = Ago(500), Modified = Ago(500), PasswordChanged = Ago(500), LastUsed = Ago(21),
        },
        new()
        {
            Id = "license-pixelforge", Kind = ItemKind.License, Title = "Lumina Photo Suite", Subtitle = "Version 2026 · 2 seats", Color = "#D2561F",
            Folder = "Software",
            Fields = [new("License key", "LPS26-7KQ2M-X9TRB-44HWD-PN3VC", Secret: true, Monospace: true), new("Registered to", Email), new("Purchased", "January 14, 2026"), new("Seats", "2 of 2 in use")],
            Created = Ago(320), Modified = Ago(320), LastUsed = Ago(320),
        },
        new()
        {
            Id = "bank-checking", Kind = ItemKind.Bank, Title = "Brightline Checking", Subtitle = "Checking •••• 6789", Color = "#1A7F52",
            Folder = "Finance",
            Fields = [new("Account holder", Owner), new("Routing number", "123456780", Monospace: true), new("Account number", "000123456789", Secret: true, Monospace: true), new("Type", "Checking")],
            Tags = ["bank"], Created = Ago(1300), Modified = Ago(1300), LastUsed = Ago(18),
        },
    ];

    /// <summary>Folders in the sample, for the sidebar and the move-to menu.</summary>
    public static IEnumerable<string> Folders(IEnumerable<VaultItem> items) => items.Select(i => i.Folder).Distinct().OrderBy(f => f);
}
