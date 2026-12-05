using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>"Are you sure?" for deleting things. Red badge.</summary>
public sealed class ConfirmDialog : DialogShell
{
    public ConfirmDialog(string title, string message, string confirmText, bool danger = true)
        : base(title, "", allowDelete: false, confirmText, width: 460)
    {
        if (danger) UseDangerTone();
        Body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 0, 0, 10) });
    }

    protected override string? TrySave() => null;
}

/// <summary>A message with a single OK button.</summary>
public sealed class InfoDialog : DialogShell
{
    public InfoDialog(string title, string message, string glyph)
        : base(title, "", allowDelete: false, "OK", width: 480)
    {
        HeaderGlyph = glyph;
        HideCancel();
        Body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 0, 0, 10) });
    }

    protected override string? TrySave() => null;
}

/// <summary>Earlier passwords for a login (or Wi-Fi network), newest first, each hidden until shown.</summary>
public sealed class PasswordHistoryDialog : DialogShell
{
    public PasswordHistoryDialog(VaultItem item)
        : base("Password history", $"Earlier passwords for {item.Title}. VaultHawk keeps the last ten.", allowDelete: false, "Done", width: 520)
    {
        HeaderGlyph = Ic.History;
        HideCancel();
        if (item.PasswordHistory.Count == 0)
            Body.Children.Add(new TextBlock { Text = "No earlier passwords yet. When you change this password, the old one is kept here.", TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 0, 0, 10) }
                .Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted")));
        foreach (var entry in item.PasswordHistory)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var value = new TextBlock { Text = new string('•', 12), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var show = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(8), MinHeight = 32, MinWidth = 32, ToolTip = "Show", Content = Ui.Icon(Ic.Eye, 15, "Brush.TextMuted") };
            bool shown = false;
            show.Click += (_, _) =>
            {
                shown = !shown;
                value.Text = shown ? entry.Password : new string('•', 12);
                show.Content = Ui.Icon(shown ? Ic.EyeOff : Ic.Eye, 15, "Brush.TextMuted");
            };
            var copy = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(8), MinHeight = 32, MinWidth = 32, ToolTip = "Copy", Content = Ui.Icon(Ic.Copy, 15, "Brush.TextMuted") };
            copy.Click += (_, _) => SecureClipboard.Copy(entry.Password, "Old password");
            buttons.Children.Add(show);
            buttons.Children.Add(copy);
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(value);
            texts.Children.Add(Ui.Text($"Replaced {When.Full(entry.Replaced)}", muted: true, size: 12));
            row.Children.Add(texts);
            var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 6, 0, 8), Child = row };
            line.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
            Body.Children.Add(line);
        }
    }

    protected override string? TrySave() => null;
}

/// <summary>Move an item to a folder: pick one, or type a new name.</summary>
public sealed class MoveFolderDialog : DialogShell
{
    private readonly ComboBox _folder = new() { IsEditable = true };
    public string? Folder { get; private set; }

    public MoveFolderDialog(VaultItem item)
        : base("Move to folder", $"Move {item.Title} to another folder. Type a new name to make a new folder.", allowDelete: false, "Move", width: 440)
    {
        HeaderGlyph = Ic.Folder;
        foreach (var f in Vault.Folders) _folder.Items.Add(f);
        _folder.Text = item.Folder;
        AddField("Folder", _folder, required: true);
        Loaded += (_, _) => _folder.Focus();
    }

    protected override string? TrySave()
    {
        Folder = _folder.Text.Trim();
        return Folder.Length == 0 ? "Pick or type a folder." : null;
    }
}

/// <summary>Change the master password and/or the key strength. Re-encrypts the vault.</summary>
public sealed class ChangePasswordDialog : DialogShell
{
    private readonly PasswordBox _current = new(), _new = new(), _confirm = new();
    private readonly WrapPanel _strength;
    private readonly ContentControl _meter = new() { Focusable = false, Margin = new Thickness(0, -6, 0, 12) };

    public ChangePasswordDialog()
        : base("Change master password", "Re-encrypts your vault with a new master password or key strength. Leave the new password empty to keep the one you have.", allowDelete: false, "Change", width: 520)
    {
        HeaderGlyph = Ic.KeyReset;
        AddField("Current master password", _current, required: true);
        AddField("New master password", _new, $"At least {Vault.MinPasswordLength} characters.");
        _new.PasswordChanged += (_, _) => _meter.Content = _new.Password.Length == 0 ? null : Ui.StrengthMeter(PasswordStrength.Rate(_new.Password), 160);
        Body.Children.Add(_meter);
        AddField("Type the new password again", _confirm);
        string current = Vault.KeySettings?.PresetName ?? "Standard";
        _strength = Chips(KdfParams.Presets.Select(p => p.Name), KdfParams.Presets.Any(p => p.Name == current) ? current : "Standard");
        AddField("Key strength", _strength, string.Join("\n", KdfParams.Presets.Select(p => $"{p.Name}: {p.Note}")));
        Body.Children.Add(Ui.Wrap("Windows Hello unlock is turned off when you change this; turn it back on in Settings afterwards. Old copies of the vault (vault.vaulthawk.bak, backups) still open with the old password.", muted: true, size: 12, lineHeight: 17)
            .Also(t => t.Margin = new Thickness(0, 0, 0, 10)));
        Loaded += (_, _) => _current.Focus();
    }

    protected override string? TrySave()
    {
        if (_current.Password.Length == 0) return "Enter your current master password.";
        if (_new.Password.Length > 0) return Vault.CheckNewPassword(_new.Password, _confirm.Password);
        if (_confirm.Password.Length > 0) return "The two new passwords don't match.";
        return null;
    }

    protected override Task<string?>? SaveAsync()
    {
        string newPassword = _new.Password.Length > 0 ? _new.Password : _current.Password;
        return Vault.ChangeMasterPasswordAsync(_current.Password, newPassword, KdfParams.FromPreset(Selected(_strength) ?? "Standard"));
    }
}

/// <summary>Asks for the master password again before something sensitive (exporting unencrypted).</summary>
public sealed class ConfirmPasswordDialog : DialogShell
{
    private readonly PasswordBox _password = new();

    public ConfirmPasswordDialog(string title, string message, string confirmText)
        : base(title, message, allowDelete: false, confirmText, width: 480)
    {
        HeaderGlyph = Ic.ShieldLock;
        AddField("Master password", _password, required: true);
        Loaded += (_, _) => _password.Focus();
    }

    protected override string? TrySave() => _password.Password.Length == 0 ? "Enter your master password." : null;

    protected override Task<string?>? SaveAsync() => Check();

    private async Task<string?> Check() => await Vault.CheckPasswordAsync(_password.Password) ? null : "That password isn't right.";
}

/// <summary>Picks the password for an encrypted backup: the master password, or a different one.</summary>
public sealed class BackupPasswordDialog : DialogShell
{
    private readonly PasswordBox _current = new(), _new = new(), _confirm = new();
    private readonly CheckBox _different = new() { Content = "Use a different password for this backup" };
    private readonly FrameworkElement _newRow, _confirmRow;
    public string? Password { get; private set; }

    public BackupPasswordDialog()
        : base("Encrypted backup", "Saves a copy of your vault, encrypted the same way, to open later with Import & export or as a vault file.", allowDelete: false, "Save backup", width: 500)
    {
        HeaderGlyph = Ic.ShieldLock;
        AddField("Your master password", _current, required: true);
        Body.Children.Add(_different.Also(c => c.Margin = new Thickness(0, 0, 0, 12)));
        AddField("Backup password", _new);
        AddField("Type it again", _confirm);
        _newRow = (FrameworkElement)Body.Children[^2];
        _confirmRow = (FrameworkElement)Body.Children[^1];
        _newRow.Visibility = _confirmRow.Visibility = Visibility.Collapsed;
        _different.Checked += (_, _) => _newRow.Visibility = _confirmRow.Visibility = Visibility.Visible;
        _different.Unchecked += (_, _) => _newRow.Visibility = _confirmRow.Visibility = Visibility.Collapsed;
        Loaded += (_, _) => _current.Focus();
    }

    protected override string? TrySave()
    {
        if (_current.Password.Length == 0) return "Enter your master password.";
        if (_different.IsChecked == true) return Vault.CheckNewPassword(_new.Password, _confirm.Password);
        return null;
    }

    protected override Task<string?>? SaveAsync() => Check();

    private async Task<string?> Check()
    {
        if (!await Vault.CheckPasswordAsync(_current.Password)) return "That password isn't right.";
        Password = _different.IsChecked == true ? _new.Password : _current.Password;
        return null;
    }
}

/// <summary>The password of a VaultHawk backup being imported.</summary>
public sealed class OpenBackupDialog : DialogShell
{
    private readonly PasswordBox _password = new();
    private readonly string _path;
    public List<VaultItem>? Items { get; private set; }

    public OpenBackupDialog(string path)
        : base("Open backup", $"Enter the password for {System.IO.Path.GetFileName(path)}.", allowDelete: false, "Open", width: 480)
    {
        _path = path;
        HeaderGlyph = Ic.ShieldLock;
        AddField("Backup password", _password, required: true);
        Loaded += (_, _) => _password.Focus();
    }

    protected override string? TrySave() => _password.Password.Length == 0 ? "Enter the backup's password." : null;

    protected override Task<string?>? SaveAsync() => Open();

    private async Task<string?> Open()
    {
        try
        {
            Items = await Vault.ReadBackupAsync(_path, _password.Password);
            return Items == null ? "That password isn't right." : null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}

/// <summary>Which login to auto-type, when the window title matches more than one (or none). Floats over every app.</summary>
public sealed class AutoTypePicker : DialogShell
{
    private readonly TextBox _search = new();
    private readonly StackPanel _list = new();
    private readonly List<VaultItem> _items;
    private VaultItem? _highlight;
    public VaultItem? Chosen { get; private set; }

    public AutoTypePicker(string windowTitle, List<VaultItem> items)
        : base("Auto-type", windowTitle.Length > 0 ? $"Pick the login to type into \"{windowTitle}\"." : "Pick the login to type.", allowDelete: false, "Type it", width: 500)
    {
        _items = items;
        HeaderGlyph = Ic.Keyboard;
        Owner = null;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = true;
        AddField("Search", _search);
        _search.TextChanged += (_, _) => Build();
        _search.PreviewKeyDown += (_, e) =>
        {
            var shown = Shown().ToList();
            if (e.Key is System.Windows.Input.Key.Down or System.Windows.Input.Key.Up && shown.Count > 0)
            {
                int i = _highlight == null ? -1 : shown.IndexOf(_highlight);
                _highlight = shown[Math.Clamp(i + (e.Key == System.Windows.Input.Key.Down ? 1 : -1), 0, shown.Count - 1)];
                Build();
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Enter)
            {
                Chosen = _highlight ?? shown.FirstOrDefault();
                if (Chosen != null) DialogResult = true;
                e.Handled = true;
            }
        };
        Body.Children.Add(_list);
        Build();
        Loaded += (_, _) => { Activate(); _search.Focus(); };
    }

    private IEnumerable<VaultItem> Shown() => _items.Where(i => i.Matches(_search.Text)).Take(8);

    private void Build()
    {
        _list.Children.Clear();
        var shown = Shown().ToList();
        if (_highlight == null || !shown.Contains(_highlight)) _highlight = shown.FirstOrDefault();
        foreach (var item in shown)
        {
            var row = new DockPanel();
            row.Children.Add(Ui.Monogram(item, 30).Also(m => { m.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(m, Dock.Left); }));
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            t.Children.Add(Ui.Text(item.Title, size: 14, weight: FontWeights.SemiBold));
            t.Children.Add(Ui.Text(item.Subtitle, muted: true, size: 12));
            row.Children.Add(t);
            var b = new Button { Style = Ui.S("BaseButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 1, 0, 1) };
            if (item == _highlight) b.SetResourceReference(BackgroundProperty, "Brush.RowSelected");
            var target = item;
            b.Click += (_, _) => { Chosen = target; DialogResult = true; };
            _list.Children.Add(b);
        }
        if (shown.Count == 0) _list.Children.Add(Ui.Text("No logins match.", muted: true));
    }

    protected override string? TrySave()
    {
        Chosen = _highlight;
        return Chosen == null ? "Pick a login." : null;
    }
}

/// <summary>Asks whether a browser's VaultHawk extension may use the vault (the first time it connects).</summary>
public sealed class BrowserPairDialog : DialogShell
{
    public BrowserPairDialog(string browser)
        : base("Connect the browser extension?", $"The VaultHawk extension in {browser} wants to use your vault.", allowDelete: false, "Allow", width: 500)
    {
        HeaderGlyph = Ic.Extension;
        Topmost = true;
        Body.Children.Add(new TextBlock
        {
            Text = $"If you allow it, the extension in {browser} can fill your logins, one-time codes, cards and addresses on the sites they were saved for, save new logins, and use your passkeys, whenever VaultHawk is unlocked.\n\nOnly allow it if you just installed the VaultHawk extension or clicked Connect in it. You can remove it any time in Autofill & browser.",
            TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 0, 0, 10),
        });
    }

    protected override string? TrySave() => null;
}

/// <summary>Shortcuts for the dialogs used around the app. The self-test never shows dialogs.</summary>
public static class Prompts
{
    public static bool Confirm(string title, string message, string confirmText, bool danger = true) =>
        SelfTest.IsRunning || Screenshots.IsRunning || new ConfirmDialog(title, message, confirmText, danger).ShowDialog() == true;

    public static void Info(string title, string message, string glyph)
    {
        if (SelfTest.IsRunning || Screenshots.IsRunning) return;
        new InfoDialog(title, message, glyph).ShowDialog();
    }
}
