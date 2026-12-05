using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>Settings: master password and Windows Hello, locking, clipboard, auto-type, appearance, the vault file, the
/// emergency kit and shortcuts. Changes save as soon as they're made.</summary>
public sealed class SettingsView : UserControl
{
    private readonly StackPanel _helloRow = new();

    public SettingsView()
    {
        var root = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Settings, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Settings", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = "Changes are saved as you make them.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        root.Children.Add(header);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel();
        var right = new StackPanel();
        grid.Children.Add(left.At(0));
        grid.Children.Add(right.At(2));
        root.Children.Add(grid);

        var s = App.Settings;
        bool real = Vault.Mode == VaultMode.File;

        // ----- Master password & unlocking -----
        var unlock = Section(Ic.ShieldLock, "Master password & unlocking");
        var change = MakeButton(Ic.KeyReset, "Change master password…", primary: false);
        change.IsEnabled = real;
        change.Click += (_, _) =>
        {
            if (new ChangePasswordDialog().ShowDialog() == true)
            {
                Toaster.Show("Master password changed. Your vault has been re-encrypted.");
                MainWindow.Instance?.GoTo("settings", force: true);
            }
        };
        unlock.Children.Add(Row("Master password", real ? $"Key strength: {Vault.KeySettings?.PresetName}. Change the password or make the key stronger." : "Open your own vault to change its password.", change));
        unlock.Children.Add(_helloRow);
        _ = BuildHelloAsync();
        left.Children.Add(Card(unlock));

        // ----- Locking -----
        var locking = Section(Ic.Lock, "Locking");
        locking.Children.Add(Row("Lock after", "Locks when the PC hasn't been used for this long.",
            Combo(new[] { (1, "1 minute"), (5, "5 minutes"), (15, "15 minutes"), (30, "30 minutes"), (60, "1 hour"), (240, "4 hours"), (0, "Never") }, s.AutoLockMinutes, v => { s.AutoLockMinutes = v; s.Save(); })));
        locking.Children.Add(Toggle("Lock when Windows locks or you switch user", s.LockOnWindowsLock, v => { s.LockOnWindowsLock = v; s.Save(); }));
        locking.Children.Add(Toggle("Lock when the PC goes to sleep", s.LockOnSleep, v => { s.LockOnSleep = v; s.Save(); }));
        locking.Children.Add(Toggle("Lock when VaultHawk is minimized", s.LockOnMinimize, v => { s.LockOnMinimize = v; s.Save(); }));
        left.Children.Add(Card(locking));

        // ----- Clipboard -----
        var clip = Section(Ic.Copy, "Clipboard");
        clip.Children.Add(Row("Clear copied passwords after", "Passwords, codes and other secrets are removed from the clipboard after this long (if nothing else was copied since). Locking always clears them.",
            Combo(new[] { (10, "10 seconds"), (20, "20 seconds"), (30, "30 seconds"), (60, "1 minute"), (120, "2 minutes"), (300, "5 minutes"), (0, "Never") }, s.ClipboardSeconds, v => { s.ClipboardSeconds = v; s.Save(); })));
        left.Children.Add(Card(clip));

        // ----- Auto-type -----
        var at = Section(Ic.Keyboard, "Auto-type");
        at.Children.Add(Toggle("Auto-type with a hotkey", s.AutoTypeEnabled, v => { s.AutoTypeEnabled = v; s.Save(); ReRegister(); }));
        at.Children.Add(Row("Hotkey", "Press it in any sign-in window. VaultHawk types the matching login.",
            Combo(AutoType.Hotkeys.Select(h => (h, h)).ToArray(), s.AutoTypeHotkey, v => { s.AutoTypeHotkey = v; s.Save(); ReRegister(); })));
        var seq = new TextBox { Text = s.AutoTypeSequence, FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas") };
        System.Windows.Automation.AutomationProperties.SetName(seq, "Auto-type sequence");
        seq.LostFocus += (_, _) => { if (seq.Text.Trim().Length > 0) { s.AutoTypeSequence = seq.Text.Trim(); s.Save(); } };
        at.Children.Add(new StackPanel().Also(p =>
        {
            p.Margin = new Thickness(0, 4, 0, 0);
            p.Children.Add(Ui.Text("What gets typed", size: 13.5, weight: FontWeights.SemiBold));
            p.Children.Add(Ui.Wrap("{USERNAME} {PASSWORD} {TOTP} {URL} {TAB} {ENTER} {DELAY 500}, and plain text.", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 2, 0, 6)));
            p.Children.Add(seq);
        }));
        right.Children.Add(Card(at));

        // ----- Appearance -----
        var look = Section(Ic.Sun, "Appearance");
        var themes = new WrapPanel();
        foreach (var (key, label) in new[] { (AppTheme.System, "Match Windows"), (AppTheme.Light, "Light"), (AppTheme.Dark, "Dark") })
        {
            var r = new RadioButton { Style = Ui.S("ChipRadio"), Content = label, GroupName = "Theme", IsChecked = s.Theme == key };
            var k = key;
            r.Checked += (_, _) => App.SetThemePreference(k);
            themes.Children.Add(r);
        }
        look.Children.Add(Row("Theme", null, themes));
        right.Children.Add(Card(look));

        // ----- Vault file -----
        var file = Section(Ic.DocumentLock, "Vault file");
        file.Children.Add(Row("Location", Vault.FilePath, null));
        var buttons = new WrapPanel();
        var open = MakeButton(Ic.FolderOpen, "Open folder", primary: false);
        open.Click += (_, _) => { try { Process.Start("explorer.exe", $"/select,\"{Vault.FilePath}\""); } catch { } };
        open.IsEnabled = Vault.FileExists;
        buttons.Children.Add(open);
        var backup = MakeButton(Ic.Save, "Back up now…", primary: false);
        backup.IsEnabled = real;
        backup.Click += (_, _) => MainWindow.Instance?.GoTo("import");
        buttons.Children.Add(backup);
        file.Children.Add(buttons);
        file.Children.Add(Ui.Wrap("The previous version is always kept next to it as vault.vaulthawk.bak. For a backup on another drive, use Back up now; SafeHawk can back up the folder too.", muted: true, size: 12, lineHeight: 17).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        right.Children.Add(Card(file));

        // ----- Emergency kit -----
        var kit = Section(Ic.PersonHeart, "Emergency kit");
        kit.Children.Add(Ui.Wrap("A page to print and keep somewhere safe, with where your vault is, how to open it, and a space to write your master password by hand. Nothing secret is printed.", muted: true, size: 13, lineHeight: 19).Also(t => t.Margin = new Thickness(0, 0, 0, 10)));
        var print = MakeButton(Ic.Document, "Open emergency kit to print", primary: false);
        print.Click += (_, _) => EmergencyKit.Open();
        kit.Children.Add(print);
        right.Children.Add(Card(kit));

        // ----- Shortcuts -----
        var keys = Section(Ic.Keyboard, "Keyboard shortcuts");
        foreach (var (k, what) in new[]
        {
            ("Ctrl+N", "New item"), ("Ctrl+E", "Edit the selected item"), ("Ctrl+S / Esc", "Save / cancel in the editor"),
            ("Ctrl+F", "Search the vault"), ("Ctrl+Shift+U", "Copy username"), ("Ctrl+Shift+C", "Copy password"),
            ("Ctrl+Shift+O", "Copy one-time code"), ("Ctrl+G", "Generator"), ("Ctrl+L", "Lock"), ("Ctrl+,", "Settings"),
            (s.AutoTypeHotkey, "Auto-type (anywhere in Windows)"),
        })
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(Ui.Text(k, size: 12.5, weight: FontWeights.SemiBold, brushKey: "Brush.Accent").Also(t => { t.Width = 130; DockPanel.SetDock(t, Dock.Left); }));
            row.Children.Add(Ui.Text(what, size: 13));
            keys.Children.Add(row);
        }
        left.Children.Add(Card(keys));

        root.Children.Add(Ui.Text($"VaultHawk {App.VersionText} · © 2026 Bytehawk Studio · Updates come through the Bytehawk Studio Launcher.", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        Content = root;
    }

    private static void ReRegister()
    {
        if (MainWindow.Instance is { } w && !AutoType.Register(w))
            Toaster.Show($"Another app is using {App.Settings.AutoTypeHotkey}. Pick other keys.");
    }

    private async Task BuildHelloAsync()
    {
        _helloRow.Children.Clear();
        bool available = await WindowsHello.IsAvailableAsync();
        bool enabled = WindowsHello.IsEnabled;
        var toggle = new CheckBox { Content = "Unlock with Windows Hello (face, fingerprint or PIN)", IsChecked = enabled, IsEnabled = available && Vault.Mode == VaultMode.File };
        bool busy = false;
        toggle.Checked += async (_, _) =>
        {
            if (busy) return;
            busy = true;
            var error = await WindowsHello.EnableAsync();
            if (error != null) { Toaster.Show(error); toggle.IsChecked = false; }
            else Toaster.Show("Windows Hello is on. Use it on the lock screen.");
            busy = false;
        };
        toggle.Unchecked += async (_, _) =>
        {
            if (busy) return;
            await WindowsHello.DisableAsync();
            Toaster.Show("Windows Hello unlock is off.");
        };
        _helloRow.Children.Add(toggle.Also(t => t.Margin = new Thickness(0, 6, 0, 2)));
        _helloRow.Children.Add(Ui.Wrap(available
            ? "Your master password still works too. The Hello key is kept in this PC's security chip, so this only works on this PC."
            : "Windows Hello isn't set up on this PC. Add a face, fingerprint or PIN in Windows Settings › Accounts › Sign-in options.", muted: true, size: 12, lineHeight: 17)
            .Also(t => t.Margin = new Thickness(26, 0, 0, 4)));
    }

    // ----- Building blocks -----

    private static StackPanel Section(string glyph, string title)
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(glyph, title));
        return sp;
    }

    private static Border Card(StackPanel content) => Ui.Card(content).Also(c => c.Margin = new Thickness(0, 0, 0, 16));

    private static FrameworkElement Row(string label, string? note, UIElement? control)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 4, 0, 10) };
        if (control != null)
        {
            if (control is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; fe.Margin = new Thickness(14, 0, 0, 0); }
            DockPanel.SetDock(control, Dock.Right);
            dock.Children.Add(control);
        }
        var sp = new StackPanel();
        sp.Children.Add(Ui.Text(label, size: 13.5, weight: FontWeights.SemiBold));
        if (note != null) sp.Children.Add(Ui.Wrap(note, muted: true, size: 12, lineHeight: 17).Also(t => t.Margin = new Thickness(0, 2, 0, 0)));
        dock.Children.Add(sp);
        return dock;
    }

    private static CheckBox Toggle(string label, bool value, Action<bool> set)
    {
        var c = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 4, 0, 6) };
        c.Checked += (_, _) => set(true);
        c.Unchecked += (_, _) => set(false);
        return c;
    }

    private static ComboBox Combo<T>((T Value, string Label)[] options, T current, Action<T> set)
    {
        var c = new ComboBox { MinWidth = 150 };
        foreach (var (v, l) in options) c.Items.Add(new ComboBoxItem { Content = l, Tag = v });
        c.SelectedIndex = Math.Max(0, Array.FindIndex(options, o => Equals(o.Value, current)));
        c.SelectionChanged += (_, _) => { if (c.SelectedItem is ComboBoxItem { Tag: T v }) set(v); };
        return c;
    }

    private static Button MakeButton(string glyph, string text, bool primary)
    {
        var b = new Button { Style = Ui.S(primary ? "PrimaryButton" : "GhostButton"), Margin = new Thickness(0, 0, 8, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(glyph, 14).Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        row.Children.Add(new TextBlock { Text = text });
        b.Content = row;
        return b;
    }
}

/// <summary>The printable emergency kit: an HTML page opened in the browser (print it from there).</summary>
public static class EmergencyKit
{
    public static string Build() => $$"""
        <!DOCTYPE html>
        <html lang="en"><head><meta charset="utf-8"><title>VaultHawk emergency kit</title>
        <style>
          body { font-family: "Segoe UI", sans-serif; max-width: 720px; margin: 40px auto; color: #0F2529; line-height: 1.5; }
          h1 { color: #0B7C86; margin-bottom: 4px; } .muted { color: #56707A; }
          .box { border: 2px solid #0B7C86; border-radius: 12px; padding: 18px 22px; margin: 22px 0; }
          .line { border-bottom: 1px solid #9DB6BB; height: 38px; margin: 10px 0 4px; }
          code { background: #EAF3F4; padding: 2px 6px; border-radius: 4px; }
          @media print { .noprint { display: none; } body { margin: 0 auto; } }
        </style></head><body>
        <p class="noprint"><button onclick="window.print()">Print this page</button></p>
        <h1>VaultHawk emergency kit</h1>
        <p class="muted">Made {{DateTime.Now:MMMM d, yyyy}} on {{Environment.MachineName}} for {{Environment.UserName}}. Keep this somewhere safe, like with your important papers.</p>
        <div class="box">
          <h3>Where your vault is</h3>
          <p><code>{{System.Net.WebUtility.HtmlEncode(Vault.FilePath)}}</code></p>
          <p>The previous version is kept next to it as <code>vault.vaulthawk.bak</code>. Copy these files to keep a backup.</p>
        </div>
        <div class="box">
          <h3>Master password</h3>
          <p class="muted">Write it by hand if you want to keep it here. Anyone with this page and your vault file can open your vault.</p>
          <div class="line"></div>
        </div>
        <div class="box">
          <h3>How to open it</h3>
          <ol>
            <li>Install VaultHawk from the Bytehawk Studio Launcher (or from github.com/adamglassner/VaultHawk).</li>
            <li>Put the vault file in <code>%AppData%\VaultHawk\</code> as <code>vault.vaulthawk</code>.</li>
            <li>Start VaultHawk and enter the master password.</li>
          </ol>
          <p>The master password can't be reset or recovered by anyone, including Bytehawk Studio.</p>
        </div>
        </body></html>
        """;

    public static void Open()
    {
        string path = Path.Combine(Path.GetTempPath(), "VaultHawk emergency kit.html");
        File.WriteAllText(path, Build());
        if (SelfTest.IsRunning || Screenshots.IsRunning) return;
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Toaster.Show("Couldn't open the emergency kit: " + ex.Message); }
    }
}
