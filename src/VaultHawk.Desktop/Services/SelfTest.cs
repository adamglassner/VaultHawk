using System.IO;
using System.Windows;
using System.Windows.Threading;
using VaultHawk.Models;
using VaultHawk.Views;

namespace VaultHawk.Services;

/// <summary>
/// <c>VaultHawk.exe --self-test &lt;file&gt;</c>: checks one-time codes against the RFC 6238 test vectors, Argon2id
/// against RFC 9106, the password generator and strength meter, and the vault file (round trip, wrong password,
/// tampering, backups). Then creates a vault from the lock screen in a temporary folder, locks and unlocks it, adds and
/// edits items, checks password history and the Trash, opens the sample vault and its security report, opens every
/// page and every vault category in light and dark mode, shows every item, and tries reveal, copy, favorites, search,
/// the generator modes and the Security page. Writes PASS/FAIL lines to the file and exits with the number of failures.
/// Used by CI.
/// </summary>
public static partial class SelfTest
{
    public static string? OutputFile { get; set; }
    public static bool IsRunning => OutputFile != null;

    private static readonly List<string> Lines = [];
    private static int _failures;

    public static void RecordUnhandled(Exception ex) => Fail("unhandled", new Exception(ex.ToString().Replace(Environment.NewLine, " | ")));

    /// <summary>Each line goes to the file straight away, so a hang or crash still leaves a trail in CI.</summary>
    private static void Write(string line)
    {
        Lines.Add(line);
        try { File.AppendAllText(OutputFile!, line + Environment.NewLine); } catch { /* best effort */ }
    }

    private static void Pass(string what) => Write($"PASS  {what}");

    private static void Fail(string what, Exception ex)
    {
        _failures++;
        Write($"FAIL  {what}: {ex.GetType().Name}: {ex.Message}");
    }

    /// <summary>Called at startup: clears the output file and, if the run hangs, writes what it was doing and exits.</summary>
    public static void StartWatchdog()
    {
        try { File.WriteAllText(OutputFile!, ""); } catch { /* best effort */ }
        _watchdog = new System.Threading.Timer(_ =>
        {
            try { File.AppendAllText(OutputFile!, $"FAIL  watchdog: still running after 7 minutes (last step: {_current})" + Environment.NewLine); } catch { }
            Environment.Exit(99);
        }, null, TimeSpan.FromMinutes(7), Timeout.InfiniteTimeSpan);
    }

    private static System.Threading.Timer? _watchdog;
    private static volatile string _current = "starting up";

    private static async Task Check(string what, Func<Task> action)
    {
        _current = what;
        try { await action(); Pass(what); }
        catch (Exception ex) { Fail(what, ex); }
    }

    private static Task Check(string what, Action action) => Check(what, () => { action(); return Task.CompletedTask; });

    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static Task Idle() => Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    public static async Task<int> RunAsync(MainWindow window)
    {
        Write($"VaultHawk {App.VersionText} self-test, {DateTime.Now:yyyy-MM-dd h:mm tt}");

        await Check("one-time codes match RFC 6238", () =>
        {
            var key = System.Text.Encoding.ASCII.GetBytes("12345678901234567890");
            Expect(Totp.Code(key, 59, 8) == "94287082", Totp.Code(key, 59, 8));
            Expect(Totp.Code(key, 1111111109, 8) == "07081804", Totp.Code(key, 1111111109, 8));
            Expect(Totp.Code(key, 2000000000, 8) == "69279037", Totp.Code(key, 2000000000, 8));
            Expect(Totp.Base32Decode("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ").SequenceEqual(key), "base32");
            Expect(Totp.Now("JBSWY3DPEHPK3PXP").Length == 6, "six digits");
            Expect(Totp.SecondsLeft is >= 1 and <= 30, $"{Totp.SecondsLeft} seconds left");
        });

        await Check("password generator", () =>
        {
            var o = new GeneratorOptions { Length = 32 };
            var seen = new HashSet<string>();
            for (int i = 0; i < 200; i++)
            {
                var p = PasswordGenerator.Generate(o);
                Expect(p.Length == 32, $"length {p.Length}");
                Expect(p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit) && p.Any(c => PasswordGenerator.SymbolSet.Contains(c)), $"{p} is missing a character set");
                seen.Add(p);
            }
            Expect(seen.Count == 200, "repeated passwords");
            var digits = PasswordGenerator.Generate(new GeneratorOptions { Length = 12, Upper = false, Lower = false, Symbols = false });
            Expect(digits.All(char.IsDigit), digits);
            var plain = PasswordGenerator.Generate(new GeneratorOptions { Length = 200, AvoidAmbiguous = true, Symbols = false });
            Expect(!plain.Any(c => "Il1O0o".Contains(c)), "look-alike characters");
            var phrase = PasswordGenerator.Generate(new GeneratorOptions { Mode = GeneratorMode.Passphrase, Words = 6, Separator = "-" });
            Expect(phrase.Split('-').Length == 6 && phrase.Any(char.IsDigit), phrase);
            var pin = PasswordGenerator.Generate(new GeneratorOptions { Mode = GeneratorMode.Pin, PinLength = 8 });
            Expect(pin.Length == 8 && pin.All(char.IsDigit), pin);
            Expect(Wordlist.Count >= 512 && Wordlist.Words.All(w => w.Length >= 3 && w.All(char.IsLower)), "word list");
            Expect(PasswordGenerator.Bits(new GeneratorOptions { Length = 20 }) > 120, "20-character entropy");
        });

        await Check("password strength", () =>
        {
            foreach (var weak in new[] { "admin123", "sunshine22", "Pinecrest2019!", "password", "qwerty12", "abc" })
                Expect(PasswordStrength.Rate(weak).Score <= 1, $"{weak} rated {PasswordStrength.Rate(weak).Label}");
            foreach (var strong in new[] { "t7#Qm2v!Rk9pL@x4Wz", "Wq8$zN3!cF6^hT1&vB0y", "Pebble!Garden!Comet!19" })
                Expect(PasswordStrength.Rate(strong).Score >= 3, $"{strong} rated {PasswordStrength.Rate(strong).Label}");
            Expect(PasswordStrength.Rate(PasswordGenerator.Generate(new GeneratorOptions())).Score == 4, "a generated password isn't very strong");
        });

        await Check("Argon2id matches RFC 9106", () =>
        {
            using var argon = new Konscious.Security.Cryptography.Argon2id(Enumerable.Repeat((byte)1, 32).ToArray())
            {
                Salt = Enumerable.Repeat((byte)2, 16).ToArray(),
                KnownSecret = Enumerable.Repeat((byte)3, 8).ToArray(),
                AssociatedData = Enumerable.Repeat((byte)4, 12).ToArray(),
                MemorySize = 32, Iterations = 3, DegreeOfParallelism = 4,
            };
            var tag = Convert.ToHexString(argon.GetBytes(32)).ToLowerInvariant();
            Expect(tag == "0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659", tag);
        });

        await Check("default key settings take a reasonable time", () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var key = VaultFile.DeriveKey("correct horse battery staple", KdfParams.NewDefault());
            sw.Stop();
            Write($"      Argon2id (64 MiB, 3 passes, 4 lanes) took {sw.ElapsedMilliseconds} ms");
            Expect(key.Length == 32, "key size");
            Expect(sw.Elapsed < TimeSpan.FromSeconds(30), $"{sw.ElapsedMilliseconds} ms is too slow");
        });

        await Check("vault file: encrypt, decrypt, wrong key, tampering", () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "VaultHawk-file-" + Guid.NewGuid().ToString("N")[..8]);
            string path = Path.Combine(dir, "vault.vaulthawk");
            var p = KdfParams.NewForTests();
            var key = VaultFile.DeriveKey("pässwörd Ünïcode 123", p);
            Expect(VaultFile.DeriveKey("pässwörd Ünïcode 123".Normalize(System.Text.NormalizationForm.FormD), p).SequenceEqual(key), "Unicode forms should give the same key");
            var data = new VaultData { Items = [new VaultItem { Kind = ItemKind.Login, Title = "Plaintext canary", Username = "me", Password = "SuperSecretCanary!42", Fields = [new("PIN", "8642", true)] }] };
            VaultFile.Write(path, p, key, data);
            string onDisk = File.ReadAllText(path);
            Expect(!onDisk.Contains("Canary") && !onDisk.Contains("SuperSecret") && !onDisk.Contains("8642"), "plaintext found in the vault file");
            var header = VaultFile.ReadHeader(path);
            var (ok, read) = VaultFile.Decrypt(header, key);
            Expect(ok == UnlockStatus.Ok && read!.Items.Single().Password == "SuperSecretCanary!42" && read.Items[0].Fields[0].Secret, "round trip");
            Expect(VaultFile.Decrypt(header, VaultFile.DeriveKey("wrong password", p)).Status == UnlockStatus.WrongPassword, "wrong password accepted");

            // A second save keeps a backup and uses a new nonce.
            VaultFile.Write(path, p, key, data);
            Expect(File.Exists(path + ".bak") && !File.Exists(path + ".saving"), "backup / temp file");
            Expect(VaultFile.ReadHeader(path).Nonce != header.Nonce, "nonce reused");

            // Flipping one byte of the ciphertext, or weakening the header's settings, must stop it opening.
            var blob = Convert.FromBase64String(header.Data);
            blob[blob.Length / 2] ^= 1;
            var tampered = new VaultHeader { Params = header.Params, Nonce = header.Nonce, Data = Convert.ToBase64String(blob) };
            Expect(VaultFile.Decrypt(tampered, key).Status != UnlockStatus.Ok, "tampered data opened");
            var weakened = new VaultHeader { Params = header.Params with { Iterations = 2 }, Nonce = header.Nonce, Data = header.Data };
            Expect(VaultFile.Decrypt(weakened, key).Status != UnlockStatus.Ok, "edited header opened");
            File.WriteAllText(path, onDisk.Replace("\"Format\": \"VaultHawk\"", "\"Format\": \"Other\""));
            try { VaultFile.ReadHeader(path); Expect(false, "a foreign file was accepted"); } catch (InvalidDataException) { }
            Directory.Delete(dir, true);
        });

        await Check("one-time code setup keys and links", () =>
        {
            Expect(Totp.Normalize("jbsw y3dp ehpk 3pxp", out _) == "JBSWY3DPEHPK3PXP", "spaces and lowercase");
            Expect(Totp.Normalize("otpauth://totp/Example:alex@example.com?secret=JBSWY3DPEHPK3PXP&issuer=Example", out _) == "JBSWY3DPEHPK3PXP", "otpauth link");
            Expect(Totp.Normalize("otpauth://hotp/x?secret=JBSWY3DPEHPK3PXP&counter=1", out var e1) == null && e1 != null, "HOTP should be refused");
            Expect(Totp.Normalize("not a key!", out var e2) == null && e2 != null, "garbage accepted");
            Expect(Totp.Normalize("ABCD", out var e3) == null && e3 != null, "too short accepted");
        });

        await Check("lock screen creates your vault, locks and unlocks", async () =>
        {
            LockView.ResetFailures();
            await Idle();
            var lv = FindLock(window) ?? throw new InvalidOperationException("no lock screen at start");
            Expect(lv.Mode == LockMode.Create && !Vault.FileExists, "should offer to create a vault");
            Expect(await lv.CreateAsync("short", "short", true) != null, "short password accepted");
            Expect(await lv.CreateAsync("password12345", "password12345", true) != null, "weak password accepted");
            Expect(await lv.CreateAsync("otter-lamp-violet-canyon", "otter-lamp-violet-CANYON", true) != null, "mismatch accepted");
            Expect(await lv.CreateAsync("otter-lamp-violet-canyon", "otter-lamp-violet-canyon", false) != null, "must tick the box");
            Expect(await lv.CreateAsync("otter-lamp-violet-canyon", "otter-lamp-violet-canyon", true) == null, "create failed");
            await Idle();
            Expect(Vault.Mode == VaultMode.File && Vault.FileExists && Vault.Items.Count == 0 && FindLock(window) == null, "vault not open after creating");

            Vault.Upsert(new VaultItem { Kind = ItemKind.Login, Title = "Test login", Username = "tester", Password = "Kept-Across-Locks-77!", Subtitle = "tester" });
            Vault.Lock();
            await Idle();
            Expect(Vault.Items.Count == 0 && SecureClipboard.LastCopied == null, "locking should forget the items");
            lv = FindLock(window) ?? throw new InvalidOperationException("no lock screen after locking");
            Expect(lv.Mode == LockMode.Unlock, "should ask for the password now");
            Expect(await lv.UnlockAsync("otter-lamp-violet-canyoN") == "That password isn't right.", "wrong password");
            Expect(Vault.IsLocked, "unlocked with the wrong password");
            Expect(await lv.UnlockAsync("otter-lamp-violet-canyon") == null, "right password refused");
            await Idle();
            Expect(Vault.Items.SingleOrDefault()?.Password == "Kept-Across-Locks-77!", "item not saved");
            LockView.ResetFailures();
        });

        await Check("editor: add, edit, password history, Trash (saved vault)", async () =>
        {
            window.NewItem(ItemKind.Login);
            await Idle();
            var v = window.CurrentPage as VaultView ?? throw new InvalidOperationException("Vault page not shown");
            var ed = v.Editor ?? throw new InvalidOperationException("editor not open");
            Expect(ed.IsNew && ed.PasswordBox != null, "new login editor");
            Expect(ed.Save() == "Give the item a name.", "saved without a name");
            ed.TitleBox.Text = "Harbor Webmail";
            ed.UsernameBox!.Text = "harbor@example.com";
            ed.PasswordBox!.Value = "First-Password-Here-1";
            ed.WebsiteBox!.Text = "mail.harbor.example";
            ed.TotpBox!.Text = "nonsense!";
            Expect(ed.Save() != null && v.IsEditing, "bad setup key accepted");
            ed.TotpBox.Text = "otpauth://totp/Harbor?secret=JBSWY3DPEHPK3PXP";
            ed.TagsBox.Text = "email, work, email";
            Expect(ed.Save() == null && !v.IsEditing, "save failed");
            await Idle();
            var saved = Vault.Items.Single(i => i.Title == "Harbor Webmail");
            Expect(saved.Website == "https://mail.harbor.example" && saved.TotpSecret == "JBSWY3DPEHPK3PXP" && saved.Subtitle == "harbor@example.com" && saved.Tags.Length == 2, "fields not saved right");
            Expect(v.Selected?.Id == saved.Id && v.CurrentCode?.Length == 6, "new item should be selected with its code");

            v.BeginEdit();
            v.Editor!.PasswordBox!.Value = "Second-Password-Here-2";
            Expect(v.Editor.Save() == null, "edit failed");
            saved = Vault.Find(saved.Id)!;
            Expect(saved.Password == "Second-Password-Here-2" && saved.PasswordHistory.Single().Password == "First-Password-Here-1" && saved.PasswordChanged?.Date == DateTime.Today, "password history");

            v.BeginEdit();
            v.Editor!.TitleBox.Text = "Changed but cancelled";
            Expect(v.Editor.IsDirty, "editor should be dirty");
            Expect(v.LeaveEditor() && !v.IsEditing, "leave editor");
            Expect(Vault.Find(saved.Id)!.Title == "Harbor Webmail", "cancel kept the change");

            // A card: template fields, secret toggle, custom field, subtitle from the number
            window.NewItem(ItemKind.Card);
            await Idle();
            v = (VaultView)window.CurrentPage!;
            ed = v.Editor!;
            Expect(ed.FieldRows.Count == Kinds.Template(ItemKind.Card).Count, "card template");
            ed.TitleBox.Text = "Test card";
            ed.FieldRows.First(r => r.LabelBox.Text == "Number").SecretValue!.Value = "4000 1234 5678 9010";
            Expect(ed.Save() == null, "card save failed");
            var card = Vault.Items.Single(i => i.Title == "Test card");
            Expect(card.Subtitle == "•••• 9010" && card.Fields.First(f => f.Label == "Number").Secret, $"card subtitle {card.Subtitle}");
            Expect(Kinds.InCategory(card, v.Category) && v.Selected?.Id == card.Id, "the new card should be selected");

            // Trash and restore, saved to disk
            v.TrashSelected(confirm: false);
            Expect(!Vault.Items.Contains(card) && Vault.Trashed.Contains(card), "trash");
            window.GoTo("trash", force: true);
            await Idle();
            Expect(window.CurrentPage is TrashView { Count: 1 }, "Trash page count");
            Vault.Lock();
            await Idle();
            Expect(await FindLock(window)!.UnlockAsync("otter-lamp-violet-canyon") == null, "unlock again");
            await Idle();
            card = Vault.Trashed.Single();
            Vault.Restore(card);
            Expect(Vault.Items.Any(i => i.Id == card.Id) && Vault.Trashed.Count == 0, "restore");
            Vault.Trash(card);
            Vault.DeleteForever(card);
            Expect(Vault.Find(card.Id) == null, "delete forever");
            Expect(VaultFile.ReadHeader(Vault.FilePath).Data.Length > 0 && Vault.SaveError == null, "save error");
        });

        await Check("change master password and key strength", async () =>
        {
            Expect(await Vault.CheckPasswordAsync("otter-lamp-violet-canyon") && !await Vault.CheckPasswordAsync("nope"), "check password");
            Expect(await Vault.ChangeMasterPasswordAsync("wrong one", "heron-maple-quartz-lantern", KdfParams.NewForTests()) != null, "changed with the wrong current password");
            Expect(await Vault.ChangeMasterPasswordAsync("otter-lamp-violet-canyon", "heron-maple-quartz-lantern", KdfParams.NewForTests()) == null, "change failed");
            int count = Vault.Items.Count;
            Vault.Lock();
            await Idle();
            var lv = FindLock(window)!;
            Expect(await lv.UnlockAsync("otter-lamp-violet-canyon") != null, "old password still works");
            Expect(await lv.UnlockAsync("heron-maple-quartz-lantern") == null && Vault.Items.Count == count, "new password doesn't work");
            LockView.ResetFailures();
            Expect(KdfParams.FromPreset("Strong").MemoryKiB == 262144 && KdfParams.FromPreset("Standard").PresetName == "Standard", "presets");
            Expect(!WindowsHello.IsEnabled, "Windows Hello shouldn't be on in tests");
        });

        await Check("import every format, with duplicates, into the saved vault", async () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "VaultHawk-import-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            string F(string name, string text) { var p = Path.Combine(dir, name); File.WriteAllText(p, text); return p; }

            var chrome = Importer.Read(F("chrome.csv", "name,url,username,password,note\r\nexample.com,https://example.com/login,me@example.com,\"pa,ss\"\"word\",\"line one\nline two\"\r\n,https://other.example,,,\r\n"));
            Expect(chrome.Source == "Chrome or Edge" && chrome.Items.Count == 2, $"chrome {chrome.Source} {chrome.Items.Count}");
            Expect(chrome.Items[0].Password == "pa,ss\"word" && chrome.Items[0].Notes == "line one\nline two" && chrome.Items[1].Title == "other.example", "chrome fields");
            var firefox = Importer.Read(F("ff.csv", "\"url\",\"username\",\"password\",\"httpRealm\",\"formActionOrigin\",\"guid\",\"timeCreated\",\"timeLastUsed\",\"timePasswordChanged\"\n\"https://fox.example\",\"fox\",\"Fox-Pass-123\",,\"https://fox.example\",\"{x}\",\"1\",\"2\",\"3\"\n"));
            Expect(firefox.Source == "Firefox" && firefox.Items.Single().Fields.Count == 0 && firefox.Items[0].Username == "fox", "firefox");
            var lastpass = Importer.Read(F("lp.csv", "url,username,password,totp,extra,name,grouping,fav\nhttps://lp.example,lpuser,LpPass!9,JBSWY3DPEHPK3PXP,,LP Site,Work,1\nhttp://sn,,,,Secret note text,My note,Personal,0\n"));
            Expect(lastpass.Source == "LastPass" && lastpass.Items[0].TotpSecret == "JBSWY3DPEHPK3PXP" && lastpass.Items[0].Favorite && lastpass.Items[0].Folder == "Work" && lastpass.Items[1].Kind == ItemKind.Note, "lastpass");
            var semi = Importer.Read(F("semi.csv", "Title;Username;Password;URL;Notes;Group\nSemi;u;p4ssw0rd!;semi.example;n;Home\n"));
            Expect(semi.Items.Single().Folder == "Home" && semi.Items[0].Website == "semi.example", "semicolon CSV");

            var bw = Importer.Read(F("bw.json", """
                {"encrypted":false,"folders":[{"id":"f1","name":"Banking"}],"items":[
                 {"type":1,"name":"BW Login","folderId":"f1","favorite":true,"notes":"n","login":{"username":"bw","password":"Bw-Pass-1","totp":"otpauth://totp/x?secret=JBSWY3DPEHPK3PXP","uris":[{"uri":"https://bw.example"},{"uri":"https://bw2.example"}]},"fields":[{"name":"PIN","value":"1234","type":1}]},
                 {"type":3,"name":"BW Card","card":{"cardholderName":"A B","number":"4111111111111111","expMonth":"8","expYear":"2030","code":"123"}},
                 {"type":4,"name":"BW Identity","identity":{"firstName":"Ann","lastName":"Lee","email":"ann@example.com","city":"Town"}},
                 {"type":2,"name":"BW Note","notes":"secret"}]}
                """));
            Expect(bw.Source == "Bitwarden" && bw.Items.Count == 4, "bitwarden count");
            var bl = bw.Items[0];
            Expect(bl.Folder == "Banking" && bl.Favorite && bl.TotpSecret == "JBSWY3DPEHPK3PXP" && bl.Fields.Any(f => f.Label == "PIN" && f.Secret) && bl.Fields.Any(f => f.Value == "https://bw2.example"), "bitwarden login");
            Expect(bw.Items[1].Subtitle == "•••• 1111" && bw.Items[1].Fields.First(f => f.Label == "Expires").Value == "08 / 2030", "bitwarden card");
            Expect(bw.Items[2].Fields.First(f => f.Label == "Full name").Value == "Ann Lee" && bw.Items[3].Kind == ItemKind.Note, "bitwarden identity/note");

            var kp = Importer.Read(F("kp.xml", """
                <KeePassFile><Root><Group><Name>Root</Name>
                  <Entry><String><Key>Title</Key><Value>KP Entry</Value></String><String><Key>UserName</Key><Value>kp</Value></String><String><Key>Password</Key><Value ProtectInMemory="True">Kp-Pass-1</Value></String><String><Key>URL</Key><Value>https://kp.example</Value></String><String><Key>Security Q</Key><Value ProtectInMemory="True">blue</Value></String></Entry>
                  <Group><Name>Email</Name><Entry><String><Key>Title</Key><Value>Mail</Value></String><String><Key>Password</Key><Value>m</Value></String></Entry></Group>
                  <Group><Name>Recycle Bin</Name><Entry><String><Key>Title</Key><Value>Deleted</Value></String></Entry></Group>
                </Group></Root></KeePassFile>
                """));
            Expect(kp.Items.Count == 2 && kp.Items[0].Fields.Single().Secret && kp.Items[1].Folder == "Email", "keepass xml");

            string pux = Path.Combine(dir, "export.1pux");
            using (var zip = System.IO.Compression.ZipFile.Open(pux, System.IO.Compression.ZipArchiveMode.Create))
            {
                var e = zip.CreateEntry("export.data");
                using var w = new StreamWriter(e.Open());
                w.Write("""
                    {"accounts":[{"vaults":[{"attrs":{"name":"Private"},"items":[
                      {"favIndex":1,"categoryUuid":"001","overview":{"title":"1P Login","url":"https://op.example","tags":["a"]},"details":{"loginFields":[{"designation":"username","value":"op"},{"designation":"password","value":"Op-Pass-1"}],"notesPlain":"hi","sections":[{"fields":[{"title":"one-time password","value":{"totp":"JBSWY3DPEHPK3PXP"}},{"title":"recovery","value":{"concealed":"r3c0v3ry"}}]}]}},
                      {"categoryUuid":"003","overview":{"title":"1P Note"},"details":{"notesPlain":"note body"}}]}]}]}
                    """);
            }
            var op = Importer.Read(pux);
            Expect(op.Items.Count == 2 && op.Items[0].TotpSecret == "JBSWY3DPEHPK3PXP" && op.Items[0].Password == "Op-Pass-1" && op.Items[0].Fields.Single().Secret && op.Items[1].Kind == ItemKind.Note, "1pux");

            // Our own JSON and CSV round trips
            string json = Path.Combine(dir, "vh.json");
            Importer.WriteJson(json, bw.Items);
            var back = Importer.Read(json);
            Expect(back.Source == "VaultHawk" && back.Items.Count == 4 && back.Items[1].Fields.Count == bw.Items[1].Fields.Count, "VaultHawk JSON round trip");
            string csv = Path.Combine(dir, "vh.csv");
            Importer.WriteCsv(csv, bw.Items);
            var csvBack = Importer.Read(csv);
            Expect(csvBack.Items.Count == 4 && csvBack.Items[0].Password == "Bw-Pass-1", "VaultHawk CSV round trip");

            // Encrypted backup
            string bak = Path.Combine(dir, "backup.vaulthawk");
            await Vault.WriteBackupAsync(bak, "backup-pass-phrase-77", Vault.Items);
            Expect(await Vault.ReadBackupAsync(bak, "wrong") == null, "backup opened with the wrong password");
            Expect((await Vault.ReadBackupAsync(bak, "backup-pass-phrase-77"))!.Count == Vault.Items.Count, "backup round trip");

            // Through the page: import, duplicates skipped the second time
            window.GoTo("import", force: true);
            await Idle();
            var page = window.CurrentPage as ImportExportView ?? throw new InvalidOperationException("Import page not shown");
            int before = Vault.Items.Count;
            Expect(await page.LoadFileAsync(Path.Combine(dir, "bw.json")) == null && page.Pending!.Items.Count == 4, "load");
            Expect(page.ImportNow() == 4 && Vault.Items.Count == before + 4 && Vault.Items.Any(i => i.Title == "BW Login" && i.Folder == "Banking"), "import");
            Expect(await page.LoadFileAsync(Path.Combine(dir, "bw.json")) == null, "load again");
            Expect(page.ImportNow() == 0 && Vault.Items.Count == before + 4, "duplicates should be skipped");
            Expect(await page.LoadFileAsync(bak, "backup-pass-phrase-77") == null && page.Pending!.Source == "VaultHawk backup", "load backup");
            try { Importer.Read(F("bad.csv", "a,b,c\n1,2,3\n")); Expect(false, "a CSV without useful columns was accepted"); } catch (InvalidDataException) { }
            Directory.Delete(dir, true);
        });

        await Check("breach check (k-anonymity, fake service)", async () =>
        {
            var seen = new List<string>();
            var leaked = new Dictionary<string, int> { [Breaches.Sha1Hex("password")] = 3861493, [Breaches.Sha1Hex("Kept-Across-Locks-77!")] = 2 };
            Breaches.FetchRange = prefix =>
            {
                seen.Add(prefix);
                var lines = leaked.Where(kv => kv.Key.StartsWith(prefix)).Select(kv => $"{kv.Key[5..]}:{kv.Value}")
                    .Append("0000000000000000000000000000000000A:0");
                return Task.FromResult(string.Join("\r\n", lines));
            };
            Expect(Breaches.Sha1Hex("password") == "5BAA61E4C9B93F3F0682250B6CF8331B7EE68FD8", "sha1");
            Expect(await Breaches.CountAsync("password") == 3861493 && await Breaches.CountAsync("not-leaked-at-all") == 0, "count");
            Expect(seen.All(p => p.Length == 5), "more than 5 hash characters were sent");
            window.GoTo("security", force: true);
            await Idle();
            var sec = (SecurityView)window.CurrentPage!;
            Expect(await sec.RunBreachCheckAsync() == null, "check failed");
            await Idle();
            var r = new SecurityReport(Vault.Items);
            Expect(r.Breached.Count == 1 && r.Breached[0].Title == "Test login" && r.Issues(r.Breached[0]).First().StartsWith("Found in"), "breached item");
            Expect(((SecurityView)window.CurrentPage!).Sections.Contains("Found in data breaches"), "breach section");
            Breaches.FetchRange = _ => throw new System.Net.Http.HttpRequestException("offline");
            Expect(await Breaches.CheckAllAsync(Vault.Items) != null, "offline should report an error");
            Breaches.Clear();
        });

        await Check("folders, sorting, auto-type matching, website safety", async () =>
        {
            window.OpenCategory("all");
            await Idle();
            var v = (VaultView)window.CurrentPage!;
            var item = Vault.Items.First(i => i.Title == "Harbor Webmail");
            v.MoveTo(item, "Mail stuff");
            Expect(Vault.Find(item.Id)!.Folder == "Mail stuff" && v.Selected?.Id == item.Id, "move to folder");
            v.SetFolder("Mail stuff");
            Expect(v.Shown.Count == 1, "folder filter");
            v.SetFolder(null);
            v.SetSort("edited");
            Expect(v.Shown[0].Id == item.Id, "recently edited should be first");
            v.SetSort("name");
            Expect(v.Shown.Select(i => i.Title).SequenceEqual(v.Shown.Select(i => i.Title).OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase)), "name sort");

            var logins = Vault.Items;
            Expect(AutoType.Match("Inbox · Harbor Webmail - Google Chrome", logins).FirstOrDefault()?.Id == item.Id, "match by name");
            Expect(AutoType.Match("Sign in - mail.harbor.example — Mozilla Firefox", logins).FirstOrDefault()?.Id == item.Id, "match by host");
            Expect(AutoType.Match("Untitled - Notepad", logins).Count == 0, "no match");
            var steps = AutoType.Parse("{USERNAME}{TAB}{PASSWORD}{DELAY 200}x{ENTER}", Vault.Find(item.Id)!);
            Expect(steps.Count == 6 && steps[0] == ("text", "harbor@example.com") && steps[1] == ("key", "tab") && steps[3] == ("delay", "200") && steps[4] == ("text", "x"), "sequence");
            Expect(AutoType.ParseHotkey("Ctrl+Shift+Alt+V") == (0x7u, (uint)'V'), "hotkey");

            Expect(!Web.Open("javascript:alert(1)") && !Web.Open("file:///C:/Windows") && Web.Open("example.com") && Web.LastOpened == "https://example.com/", "website schemes");
            Expect(EmergencyKit.Build().Contains("vault.vaulthawk"), "emergency kit");
        });

        await Check("passkeys: create, sign in, verify the signature", async () =>
        {
            Expect(Passkeys.RpIdAllowed("codeforge.example", "login.codeforge.example") && !Passkeys.RpIdAllowed("example", "codeforge.example") && !Passkeys.RpIdAllowed("evil.example", "codeforge.example") && !Passkeys.RpIdAllowed("co.uk", "a.co.uk"), "rp id rules");
            Expect(Domains.SameSite("https://mail.example.co.uk", "https://login.example.co.uk/x") && !Domains.SameSite("https://a.github.io", "https://b.github.io") && !Domains.SameSite("https://examp1e.com", "example.com"), "same site");
            Expect(Convert.ToHexString(Cbor.Int(-7)) == "26" && Convert.ToHexString(Cbor.Int(500)) == "1901F4" && Convert.ToHexString(Cbor.Text("fmt")) == "63666D74", "cbor");

            var userId = Passkeys.B64Url(new byte[] { 1, 2, 3, 4 });
            var made = Passkeys.Create("harbor.example", "Harbor", userId, "harbor@example.com", "Harbor User");
            var item = Vault.Find(made.Item.Id)!;
            Expect(item.Title == "Harbor Webmail" && item.Passkeys.Single().RpId == "harbor.example", "the passkey should join the matching login");
            var auth = Passkeys.FromB64Url(made.AuthenticatorData);
            Expect(auth.Take(32).SequenceEqual(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("harbor.example"))) && auth[32] == 0x5D, "authenticator data header");
            Expect(Passkeys.FromB64Url(made.AttestationObject)[0] == 0xA3 && System.Text.Encoding.ASCII.GetString(Passkeys.FromB64Url(made.AttestationObject)).Contains("none"), "attestation object");
            Expect(Passkeys.FromB64Url(made.AuthenticatorData).Skip(55).Take(16).SequenceEqual(Passkeys.FromB64Url(made.CredentialId)), "credential id in authenticator data");

            var clientData = System.Text.Encoding.UTF8.GetBytes("{\"type\":\"webauthn.get\",\"challenge\":\"Y2hhbGxlbmdl\",\"origin\":\"https://harbor.example\",\"crossOrigin\":false}");
            var got = Passkeys.Get(made.CredentialId, "harbor.example", clientData);
            using var pub = System.Security.Cryptography.ECDsa.Create();
            pub.ImportSubjectPublicKeyInfo(Passkeys.FromB64Url(made.PublicKeySpki), out _);
            var signedData = Passkeys.FromB64Url(got.AuthenticatorData).Concat(System.Security.Cryptography.SHA256.HashData(clientData)).ToArray();
            Expect(pub.VerifyData(signedData, Passkeys.FromB64Url(got.Signature), System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.DSASignatureFormat.Rfc3279DerSequence), "signature doesn't verify");
            Expect(got.UserHandle == userId && Passkeys.FromB64Url(got.AuthenticatorData)[32] == 0x1D, "assertion fields");
            Expect(Vault.Find(item.Id)!.Passkeys.Single().LastUsed != null, "last used");
            try { Passkeys.Create("harbor.example", "Harbor", userId, "harbor@example.com", "", new[] { made.CredentialId }); Expect(false, "excluded credential was ignored"); } catch (InvalidOperationException) { }

            // A Bitwarden export with a passkey comes in as a working passkey.
            using var ec = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
            string dir = Path.Combine(Path.GetTempPath(), "VaultHawk-pk-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            string bwPath = Path.Combine(dir, "bw.json");
            File.WriteAllText(bwPath, "{\"items\":[{\"type\":1,\"name\":\"Passkey site\",\"login\":{\"username\":\"pk\",\"uris\":[{\"uri\":\"https://pk.example\"}],\"fido2Credentials\":[{\"credentialId\":\"" + Guid.NewGuid() + "\",\"keyType\":\"public-key\",\"keyAlgorithm\":\"ECDSA\",\"keyCurve\":\"P-256\",\"keyValue\":\"" + Passkeys.B64Url(ec.ExportPkcs8PrivateKey()) + "\",\"rpId\":\"pk.example\",\"userHandle\":\"" + userId + "\",\"userName\":\"pk\",\"rpName\":\"PK\",\"creationDate\":\"2025-01-02T03:04:05Z\"}]}}]}");
            var imported = Importer.Read(bwPath).Items.Single();
            Expect(imported.Passkeys.Count == 1 && imported.Passkeys[0].RpId == "pk.example" && Passkeys.FromB64Url(imported.Passkeys[0].CredentialId).Length == 16, "bitwarden passkey import");
            Vault.Upsert(imported);
            var sig = Passkeys.Get(imported.Passkeys[0].CredentialId, "pk.example", clientData);
            Expect(ec.VerifyData(Passkeys.FromB64Url(sig.AuthenticatorData).Concat(System.Security.Cryptography.SHA256.HashData(clientData)).ToArray(), Passkeys.FromB64Url(sig.Signature), System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.DSASignatureFormat.Rfc3279DerSequence), "imported passkey signature");
            Directory.Delete(dir, true);

            window.GoTo("passkeys", force: true);
            await Idle();
            Expect(window.CurrentPage is PasskeysView { Count: 2 }, "Passkeys page");
        });

        await Check("browser extension requests", async () =>
        {
            System.Text.Json.Nodes.JsonObject Msg(string type, params (string K, System.Text.Json.Nodes.JsonNode? V)[] extra)
            {
                var m = new System.Text.Json.Nodes.JsonObject { ["type"] = type, ["_origin"] = BrowserBridge.ChromeOrigin, ["_browser"] = "Google Chrome" };
                foreach (var (k, v) in extra) m[k] = v;
                return m;
            }
            string Str(System.Text.Json.Nodes.JsonObject o, string k) => o[k]?.ToString() ?? "";

            var stranger = Msg("hello"); stranger["_origin"] = "chrome-extension://someoneelse/";
            Expect(Str(await BrowserBridge.HandleAsync(stranger), "error") == "unknown-extension", "other extensions must be refused");
            App.Settings.BrowserPairings.Clear();
            var hello = await BrowserBridge.HandleAsync(Msg("hello"));
            Expect(hello["paired"]!.GetValue<bool>() == false && hello["locked"]!.GetValue<bool>() == false, "hello");
            Expect(Str(await BrowserBridge.HandleAsync(Msg("match", ("url", "https://harbor.example"))), "error") == "not-paired", "unpaired browsers get nothing");
            Expect((await BrowserBridge.HandleAsync(Msg("pair")))["paired"]!.GetValue<bool>(), "pair");

            var match = await BrowserBridge.HandleAsync(Msg("match", ("url", "https://mail.harbor.example/login?x=1")));
            var items = match["items"]!.AsArray();
            Expect(items.Count >= 1 && items.All(i => Str(i!.AsObject(), "title") == "Harbor Webmail"), "match by site");
            string id = Str(items[0]!.AsObject(), "id");
            Expect(Str(await BrowserBridge.HandleAsync(Msg("credentials", ("itemId", id), ("url", "https://harbor-login.example.net"))), "error") == "wrong-site", "phishing site got the password");
            var creds = await BrowserBridge.HandleAsync(Msg("credentials", ("itemId", id), ("url", "https://mail.harbor.example/")));
            Expect(Str(creds, "username") == "harbor@example.com" && Str(creds, "password") == "Second-Password-Here-2" && Str(creds, "totp").Length == 6, "credentials");

            Expect(Str(await BrowserBridge.HandleAsync(Msg("checkSave", ("url", "https://mail.harbor.example"), ("username", "harbor@example.com"), ("password", "Second-Password-Here-2"))), "status") == "same", "check same");
            Expect(Str(await BrowserBridge.HandleAsync(Msg("save", ("url", "https://mail.harbor.example"), ("username", "harbor@example.com"), ("password", "Third-Password-Here-3"))), "result") == "updated", "update");
            Expect(Vault.Find(id)!.PasswordHistory.First().Password == "Second-Password-Here-2", "update keeps history");
            Expect(Str(await BrowserBridge.HandleAsync(Msg("save", ("url", "https://shop.newsite.example/account/login"), ("username", "me"), ("password", "New-Site-Pass-4"), ("title", "New Site"))), "result") == "added", "add");
            Expect(Vault.Items.Any(i => i.Title == "New Site" && i.Website == "https://shop.newsite.example"), "added login");

            var cards = (await BrowserBridge.HandleAsync(Msg("cards")))["items"]!.AsArray();
            var card = await BrowserBridge.HandleAsync(Msg("card", ("itemId", Str(cards.First(c => Str(c!.AsObject(), "title") == "BW Card")!.AsObject(), "id"))));
            Expect(Str(card, "number") == "4111111111111111" && Str(card, "expMonth") == "08" && Str(card, "expYear") == "2030", "card");
            var ids = (await BrowserBridge.HandleAsync(Msg("identities")))["items"]!.AsArray();
            var ident = await BrowserBridge.HandleAsync(Msg("identity", ("itemId", Str(ids[0]!.AsObject(), "id"))));
            Expect(Str(ident, "given") == "Ann" && Str(ident, "family") == "Lee", "identity");
            Expect(Str(await BrowserBridge.HandleAsync(Msg("generate")), "password").Length >= 16, "generate");

            var pkc = await BrowserBridge.HandleAsync(Msg("passkeyCreate", ("rpId", "newsite.example"), ("rpName", "New Site"), ("userId", "AQID"), ("userName", "me"), ("displayName", "Me"), ("origin", "https://shop.newsite.example")));
            Expect(Str(pkc, "credentialId").Length > 0 && Str(pkc, "attestationObject").Length > 0, "passkey create via the extension");
            Expect(Str(await BrowserBridge.HandleAsync(Msg("passkeyCreate", ("rpId", "newsite.example"), ("userId", "AQID"), ("userName", "x"), ("origin", "https://evil.example"))), "error") == "bad-rp", "a site made a passkey for another site");
            var list = (await BrowserBridge.HandleAsync(Msg("passkeyList", ("rpId", "newsite.example"), ("origin", "https://shop.newsite.example"))))["passkeys"]!.AsArray();
            Expect(list.Count == 1, "passkey list");
            var cd = Passkeys.B64Url(System.Text.Encoding.UTF8.GetBytes("{\"type\":\"webauthn.get\",\"challenge\":\"abc\",\"origin\":\"https://shop.newsite.example\",\"crossOrigin\":false}"));
            var pkg = await BrowserBridge.HandleAsync(Msg("passkeyGet", ("credentialId", Str(list[0]!.AsObject(), "credentialId")), ("rpId", "newsite.example"), ("clientDataJSON", cd), ("origin", "https://shop.newsite.example")));
            Expect(Str(pkg, "signature").Length > 0 && Str(pkg, "userHandle") == "AQID", "passkey get via the extension");

            // Framing (what the browser and the pipe use)
            var ms = new MemoryStream();
            await BrowserBridge.WriteAsync(ms, new System.Text.Json.Nodes.JsonObject { ["type"] = "hello", ["n"] = 5 });
            ms.Position = 0;
            Expect(ms.Length > 4 && BitConverter.ToInt32(ms.ToArray(), 0) == ms.Length - 4, "length prefix");
            var back = await BrowserBridge.ReadAsync(ms);
            Expect(back?["n"]?.GetValue<int>() == 5, "framing round trip");
            Expect(BrowserBridge.IsHostLaunch(new[] { "chrome-extension://abc/", "--parent-window=0" }) && BrowserBridge.IsHostLaunch(new[] { "C:\\x.json", "vaulthawk@bytehawk.studio" }) && !BrowserBridge.IsHostLaunch(new[] { "--self-test", "x" }), "host launch detection");

            Vault.Lock();
            Expect(Str(await BrowserBridge.HandleAsync(Msg("match", ("url", "https://harbor.example"))), "error") == "locked", "locked vault must answer nothing");
            Expect(await FindLock(window)!.UnlockAsync("heron-maple-quartz-lantern") == null, "unlock again");
            await Idle();
            App.Settings.BrowserPairings.Clear();
        });

        await SyncChecksAsync(window);

        await Check("sample vault opens from the lock screen", async () =>
        {
            Vault.Lock();
            await Idle();
            Vault.OpenSample();
            await Idle();
            Expect(Vault.IsSample && Vault.Items.Count >= 20 && FindLock(window) == null, "sample vault");
            long size = new FileInfo(Vault.FilePath).Length;
            Vault.ToggleFavorite(Vault.Items[0]);
            Vault.ToggleFavorite(Vault.Items[0]);
            Expect(new FileInfo(Vault.FilePath).Length == size, "the sample vault must never be saved");
        });

        await Check("sample vault", () =>
        {
            var items = Vault.Items;
            Expect(items.Select(i => i.Id).Distinct().Count() == items.Count, "duplicate ids");
            Expect(items.Count >= 20, $"{items.Count} items");
            foreach (var k in Kinds.All) Expect(items.Any(i => i.Kind == k.Kind), $"no {k.Plural.ToLowerInvariant()}");
            foreach (var i in items)
            {
                Expect(i.Title.Length > 0 && i.Subtitle.Length > 0, $"{i.Id}: title or subtitle missing");
                Expect(i.Modified >= i.Created && i.Created <= DateTime.Now, $"{i.Id}: dates");
                if (i.Kind == ItemKind.Login) Expect(i.Username != null && i.Password != null && i.Website != null, $"{i.Id}: login fields");
                if (i.TotpSecret != null) Totp.Now(i.TotpSecret);
                Expect(i.Fields.Select(f => f.Label).Distinct().Count() == i.Fields.Count, $"{i.Id}: two fields with the same label");
                Ui.Hex(i.Color);
            }
            Expect(items.Any(i => i.Favorite) && items.Any(i => i.HasPasskey) && items.Any(i => i.Collection != "My vault"), "favorites, passkeys and shared items");
        });

        await Check("security report", () =>
        {
            var r = new SecurityReport(Vault.Items);
            Expect(r.Weak.Count >= 3 && r.Reused.Count >= 4 && r.ReusedGroups.Count >= 2 && r.Old.Count >= 3 && r.No2Fa.Count >= 3, $"weak {r.Weak.Count}, reused {r.Reused.Count}, old {r.Old.Count}, no 2FA {r.No2Fa.Count}");
            Expect(r.Weak.Any(i => i.Id == "router") && r.Reused.Any(i => i.Id == "larkspur") && r.Old.Any(i => i.Id == "pinecrest-cu"), "the expected sample problems");
            Expect(!r.AtRisk.Any(i => i.Id == "northwind-mail"), "Northwind Mail shouldn't be at risk");
            Expect(r.Score is > 0 and < 100, $"score {r.Score}");
            Expect(r.Issues(Vault.Find("larkspur")!).Any(s => s.StartsWith("Reused")), "issue text");
        });

        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            App.ApplyTheme(mode);
            foreach (var module in ModuleCatalog.All)
                await Check($"{mode}: open {module.Title}", async () =>
                {
                    window.GoTo(module.Key, force: true);
                    await Idle();
                    Expect(window.CurrentPage != null, "no page");
                });

            foreach (var key in Kinds.CategoryKeys)
                await Check($"{mode}: Vault shows {Kinds.CategoryTitle(key)}", async () =>
                {
                    window.OpenCategory(key);
                    await Idle();
                    var v = window.CurrentPage as VaultView ?? throw new InvalidOperationException("Vault page not shown");
                    Expect(v.Shown.Count == Vault.Count(key), $"{v.Shown.Count} shown, {Vault.Count(key)} in the category");
                    Expect(v.Shown.All(i => Kinds.InCategory(i, key)), "an item from another category");
                    Expect(v.Selected == v.Shown.FirstOrDefault(), "the first item should be selected");
                });
        }

        await Check("Vault: every item's details", async () =>
        {
            window.OpenCategory("all");
            await Idle();
            var v = (VaultView)window.CurrentPage!;
            foreach (var item in Vault.Items)
            {
                v.Select(item);
                await Idle();
                Expect(v.Selected == item, $"selected {item.Title}");
                if (item.TotpSecret != null) Expect(v.CurrentCode?.Length == 6 && v.CurrentCode.All(char.IsDigit), $"{item.Title}: one-time code {v.CurrentCode}");
            }
        });

        await Check("Vault: reveal, copy and favorites", async () =>
        {
            window.OpenItem(Vault.Find("northwind-mail")!);
            await Idle();
            var v = (VaultView)window.CurrentPage!;
            Expect(v.Selected?.Id == "northwind-mail", "OpenItem");
            v.ToggleReveal("Password");
            Expect(v.RevealedCount == 1, "reveal");
            v.ToggleReveal("Password");
            Expect(v.RevealedCount == 0, "hide");
            Expect(v.HandleCopyShortcut(System.Windows.Input.Key.C) && SecureClipboard.LastCopied == v.Selected!.Password, "copy password");
            Expect(v.HandleCopyShortcut(System.Windows.Input.Key.O) && SecureClipboard.LastCopied?.Length == 6, "copy one-time code");
            int favs = Vault.Count("favorites");
            Vault.ToggleFavorite(v.Selected!);
            Expect(Vault.Count("favorites") == favs - 1, "unfavorite");
            Vault.ToggleFavorite(v.Selected!);
            Expect(Vault.Count("favorites") == favs, "favorite again");
            Vault.Lock();
            Expect(SecureClipboard.LastCopied == null, "locking should clear the clipboard");
            Vault.OpenSample();
            await Idle();
        });

        await Check("Vault: search", async () =>
        {
            window.OpenCategory("all");
            await Idle();
            var v = (VaultView)window.CurrentPage!;
            v.SetSearch("brightline");
            await Idle();
            // The three Brightline items, plus Tidewater Electric whose notes mention Brightline Checking.
            Expect(v.Shown.Count(i => i.Title.Contains("Brightline")) == 3 && v.Shown.Any(i => i.Id == "tidewater"), string.Join(", ", v.Shown.Select(i => i.Title)));
            v.SetSearch("streaming");
            Expect(v.Shown.Count == 2, $"tag search found {v.Shown.Count}");
            v.SetSearch("737");
            Expect(v.Shown.Count == 0, "search must not match secret fields");
            v.SetSearch("zzzz nothing");
            Expect(v.Shown.Count == 0 && v.Selected == null, "no matches");
            v.SetSearch("");
            Expect(v.Shown.Count == Vault.Items.Count, "clearing the search");
        });

        await Check("Generator: modes", async () =>
        {
            window.GoTo("generator", force: true);
            await Idle();
            var g = window.CurrentPage as GeneratorView ?? throw new InvalidOperationException("Generator not shown");
            g.SetMode(GeneratorMode.Passphrase);
            Expect(g.Current.Split(GeneratorView.Options.Separator.Length > 0 ? GeneratorView.Options.Separator : " ").Length >= 3 || GeneratorView.Options.Separator == "", g.Current);
            g.SetMode(GeneratorMode.Pin);
            Expect(g.Current.All(char.IsDigit), g.Current);
            g.SetMode(GeneratorMode.Password);
            Expect(g.Current.Length == GeneratorView.Options.Length, g.Current);
            string before = g.Current;
            g.Regenerate();
            Expect(g.Current != before, "regenerate gave the same password");
        });

        await Check("Security page lists every problem", async () =>
        {
            window.GoTo("security", force: true);
            await Idle();
            var s = window.CurrentPage as SecurityView ?? throw new InvalidOperationException("Security not shown");
            Expect(s.Sections.Count == 4, $"{s.Sections.Count} sections");
        });

        await Check("Trash page in the sample vault", async () =>
        {
            var item = Vault.Find("router")!;
            Vault.Trash(item);
            window.GoTo("trash", force: true);
            await Idle();
            Expect(window.CurrentPage is TrashView { Count: 1 }, "trashed item not listed");
            Vault.Restore(item);
            await Idle();
            Expect(window.CurrentPage is TrashView { Count: 0 } && Vault.Items.Contains(item), "restore");
        });

        Write(_failures == 0 ? "All checks passed." : $"{_failures} check(s) failed.");
        _watchdog?.Dispose();
        return _failures;
    }

    private static LockView? FindLock(MainWindow window) => window.LockHost.Content as LockView;
}
