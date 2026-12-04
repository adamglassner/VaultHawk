using System.IO;
using System.Windows;
using System.Windows.Threading;
using VaultHawk.Models;
using VaultHawk.Views;

namespace VaultHawk.Services;

/// <summary>
/// <c>VaultHawk.exe --self-test &lt;file&gt;</c>: checks one-time codes against the RFC 6238 test vectors, the password
/// generator and strength meter, the sample vault and its security report, then locks and unlocks, opens every page and
/// every vault category in light and dark mode, shows every item, and tries reveal, copy, favorites, search, the
/// generator modes and the Security page. Writes PASS/FAIL lines to the file and exits with the number of failures.
/// Used by CI.
/// </summary>
public static class SelfTest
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
            try { File.AppendAllText(OutputFile!, $"FAIL  watchdog: still running after 4 minutes (last step: {_current})" + Environment.NewLine); } catch { }
            Environment.Exit(99);
        }, null, TimeSpan.FromMinutes(4), Timeout.InfiniteTimeSpan);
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

        await Check("lock screen shows at start and unlocks", async () =>
        {
            Expect(Vault.IsLocked, "the vault should start locked");
            await Idle();
            var lockView = FindLock(window) ?? throw new InvalidOperationException("no lock screen");
            lockView.Unlock();
            await Idle();
            Expect(!Vault.IsLocked && FindLock(window) == null, "still locked");
            Vault.Lock();
            await Idle();
            Expect(FindLock(window) != null, "locking didn't show the lock screen");
            Vault.Unlock();
            await Idle();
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
            Vault.Unlock();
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
            Expect(g.Current.Split(g.Options.Separator.Length > 0 ? g.Options.Separator : " ").Length >= 3 || g.Options.Separator == "", g.Current);
            g.SetMode(GeneratorMode.Pin);
            Expect(g.Current.All(char.IsDigit), g.Current);
            g.SetMode(GeneratorMode.Password);
            Expect(g.Current.Length == g.Options.Length, g.Current);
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

        Write(_failures == 0 ? "All checks passed." : $"{_failures} check(s) failed.");
        _watchdog?.Dispose();
        return _failures;
    }

    private static LockView? FindLock(MainWindow window) => window.LockHost.Content as LockView;
}
