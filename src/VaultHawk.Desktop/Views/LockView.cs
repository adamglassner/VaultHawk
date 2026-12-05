using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

public enum LockMode { Create, Unlock }

/// <summary>
/// Covers the window while no vault is open. The first time, it creates your vault (pick a master password); after
/// that it unlocks it. The made-up sample vault can be opened from here too. After a few wrong passwords it makes you
/// wait a little longer between tries.
/// </summary>
public sealed class LockView : UserControl
{
    private static int _failures; // kept across lock screens until a successful unlock

    private readonly PasswordBox _password = new();
    private readonly PasswordBox _confirm = new();
    private readonly CheckBox _understand = new();
    private readonly ContentControl _meter = new() { Focusable = false, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Border _errorBar = new() { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 14), Visibility = Visibility.Collapsed };
    private readonly Button _go;
    private readonly TextBlock _goText = new() { FontSize = 14.5 };
    private readonly DispatcherTimer _waitTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _waitUntil;
    private bool _busy;

    public LockMode Mode { get; }

    public LockView()
    {
        Mode = Vault.FileExists ? LockMode.Unlock : LockMode.Create;
        bool create = Mode == LockMode.Create;

        var root = new Grid();
        root.SetResourceReference(BackgroundProperty, "Brush.Lock");
        root.Children.Add(new Border
        {
            Width = 760, Height = 760, CornerRadius = new CornerRadius(380), Opacity = 0.35, IsHitTestVisible = false,
            Background = new RadialGradientBrush(Color.FromArgb(180, 20, 150, 158), Colors.Transparent),
        });

        var card = new Border
        {
            Width = create ? 460 : 420, CornerRadius = new CornerRadius(22), Padding = new Thickness(40, 34, 40, 28),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Opacity = 0.35 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "Brush.LockCard");
        var sp = new StackPanel();

        sp.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/vaulthawk.png")),
            Width = 72, Height = 72, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12),
        }.Also(i => RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality)));
        var title = new TextBlock { Text = create ? "Create your vault" : "VaultHawk is locked", FontSize = 24, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
        title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        title.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        sp.Children.Add(title);
        sp.Children.Add(Ui.Wrap(create
                ? "Pick a master password. It's the only key to your vault, so make it long and something only you know."
                : "Enter your master password to open your vault.", muted: true, size: 13, lineHeight: 19)
            .Also(t => { t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 6, 0, 22); }));

        // Error banner
        _errorBar.SetResourceReference(Border.BackgroundProperty, "Brush.DangerSoft");
        var errRow = new DockPanel();
        errRow.Children.Add(Ui.Icon(Ic.Warning, 14, "Brush.Danger", filled: true).Also(i => { i.Margin = new Thickness(0, 1, 10, 0); i.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(i, Dock.Left); }));
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        errRow.Children.Add(_error);
        _errorBar.Child = errRow;
        sp.Children.Add(_errorBar);

        sp.Children.Add(new TextBlock { Text = create ? "MASTER PASSWORD" : "MASTER PASSWORD", Style = Ui.S("SectionLabel") });
        System.Windows.Automation.AutomationProperties.SetName(_password, "Master password");
        _password.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (create) _confirm.Focus(); else Go(); } };
        sp.Children.Add(_password);
        if (create)
        {
            _password.PasswordChanged += (_, _) =>
                _meter.Content = _password.Password.Length == 0 ? null : Ui.StrengthMeter(PasswordStrength.Rate(_password.Password), 160);
            sp.Children.Add(_meter);
            sp.Children.Add(new TextBlock { Text = "TYPE IT AGAIN", Style = Ui.S("SectionLabel"), Margin = new Thickness(0, 14, 0, 6) });
            System.Windows.Automation.AutomationProperties.SetName(_confirm, "Confirm master password");
            _confirm.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(); } };
            sp.Children.Add(_confirm);
            sp.Children.Add(Ui.Wrap($"At least {Vault.MinPasswordLength} characters. Four or more random words (like \"otter lamp violet canyon\") are strong and easy to remember.", muted: true, size: 12, lineHeight: 17)
                .Also(t => t.Margin = new Thickness(0, 8, 0, 12)));
            _understand.Content = new TextBlock { Text = "I understand that if I forget my master password, nobody (not even Bytehawk Studio) can get my vault back.", TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
            _understand.Margin = new Thickness(0, 0, 0, 16);
            sp.Children.Add(_understand);
        }
        else
        {
            sp.Children.Add(new Border { Height = 14 });
        }

        _go = new Button { Style = Ui.S("PrimaryButton"), HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(18, 11, 18, 11) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(create ? Ic.ShieldLock : Ic.Unlock, 15).Also(i => i.Margin = new Thickness(0, 0, 9, 0)));
        _goText.Text = create ? "Create vault" : "Unlock";
        row.Children.Add(_goText);
        _go.Content = row;
        _go.Click += (_, _) => Go();
        System.Windows.Automation.AutomationProperties.SetName(_go, _goText.Text);
        sp.Children.Add(_go);

        if (!create)
        {
            if (WindowsHello.IsEnabled)
            {
                var hello = new Button { Style = Ui.S("GhostButton"), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(18, 10, 18, 10) };
                var hr = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                hr.Children.Add(Ui.Icon(Ic.Fingerprint, 15).Also(i => i.Margin = new Thickness(0, 0, 9, 0)));
                hr.Children.Add(new TextBlock { Text = "Use Windows Hello" });
                hello.Content = hr;
                hello.Click += async (_, _) =>
                {
                    if (_busy) return;
                    SetBusy(true, "Waiting for Windows Hello…");
                    string? error;
                    try { error = await WindowsHello.UnlockAsync(); }
                    finally { SetBusy(false, "Unlock"); }
                    if (error != null && IsLoaded) ShowError(error);
                };
                System.Windows.Automation.AutomationProperties.SetName(hello, "Use Windows Hello");
                sp.Children.Add(hello);
            }
        }

        var note = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 11, 14, 12), Margin = new Thickness(0, 20, 0, 0) };
        note.SetResourceReference(Border.BackgroundProperty, create ? "Brush.AccentSoft" : "Brush.SurfaceAlt");
        var noteRow = new DockPanel();
        noteRow.Children.Add(Ui.Icon(Ic.ShieldCheck, 15, "Brush.Accent").Also(i => { i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(0, 1, 10, 0); DockPanel.SetDock(i, Dock.Left); }));
        noteRow.Children.Add(Ui.Wrap(create
            ? "Your vault is saved on this PC, encrypted with AES-256. Your master password is turned into the key with Argon2id and is never stored or sent anywhere."
            : "Encrypted with AES-256 and Argon2id. Saved in " + ShortPath(Vault.FilePath) + ".", size: 12, lineHeight: 17));
        note.Child = noteRow;
        sp.Children.Add(note);

        var links = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        if (!create)
        {
            var forgot = new Button { Style = Ui.S("LinkButton"), Content = "Forgot password?" };
            forgot.Click += (_, _) => Prompts.Info("Forgot your master password?",
                "VaultHawk can't recover it. Your vault is encrypted with a key made from your master password, and that password is never saved anywhere, so nobody (not even Bytehawk Studio) can open the vault without it.\n\nIf you remember part of it, keep trying variations. If you have an older copy of the vault file (vault.vaulthawk.bak, or a backup) with a password you remember, you can put it back in place of the current file.",
                Ic.KeyReset);
            DockPanel.SetDock(forgot, Dock.Left);
            links.Children.Add(forgot);
        }
        var sample = new Button { Style = Ui.S("LinkButton"), Content = create ? "Just looking? Open the sample vault" : "Open the sample vault", ToolTip = "A made-up vault to try VaultHawk with. Nothing in it is saved." };
        sample.Click += (_, _) => Vault.OpenSample();
        DockPanel.SetDock(sample, create ? Dock.Left : Dock.Right);
        links.Children.Add(sample);
        sp.Children.Add(links);

        card.Child = sp;
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Grid { Margin = new Thickness(0, 24, 0, 48) }.Also(g => g.Children.Add(card)), Focusable = false });

        var footer = Ui.Text($"VaultHawk {App.VersionText} · © 2026 Bytehawk Studio", size: 11.5, brushKey: "Brush.SidebarMuted");
        footer.HorizontalAlignment = HorizontalAlignment.Center;
        footer.VerticalAlignment = VerticalAlignment.Bottom;
        footer.Margin = new Thickness(0, 0, 0, 18);
        footer.Opacity = 0.75;
        root.Children.Add(footer);

        Content = root;
        _waitTimer.Tick += (_, _) => UpdateWait();
        Loaded += (_, _) => { _password.Focus(); UpdateWait(); };
        Unloaded += (_, _) => _waitTimer.Stop();
        if (!create && _failures >= 3) _waitUntil = DateTime.Now.AddSeconds(WaitSeconds(_failures));
    }

    private static string ShortPath(string path)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return path.StartsWith(appData, StringComparison.OrdinalIgnoreCase) ? "%AppData%" + path[appData.Length..] : path;
    }

    /// <summary>Wait after the 3rd wrong password: 2, 4, 8, 16, then 30 seconds.</summary>
    private static int WaitSeconds(int failures) => failures < 3 ? 0 : Math.Min(30, 1 << (failures - 2));

    private void UpdateWait()
    {
        var left = (int)Math.Ceiling((_waitUntil - DateTime.Now).TotalSeconds);
        if (left > 0)
        {
            _go.IsEnabled = false;
            _goText.Text = $"Try again in {left} s";
            _waitTimer.Start();
        }
        else
        {
            _waitTimer.Stop();
            if (!_busy) { _go.IsEnabled = true; _goText.Text = Mode == LockMode.Create ? "Create vault" : "Unlock"; }
        }
    }

    private void ShowError(string? message)
    {
        _error.Text = message ?? "";
        _errorBar.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Go()
    {
        if (_busy || DateTime.Now < _waitUntil) return;
        string? error = Mode == LockMode.Create
            ? await CreateAsync(_password.Password, _confirm.Password, _understand.IsChecked == true)
            : await UnlockAsync(_password.Password);
        if (error != null && IsLoaded)
        {
            ShowError(error);
            if (Mode == LockMode.Unlock) { _password.SelectAll(); _password.Focus(); }
        }
    }

    private void SetBusy(bool busy, string text)
    {
        _busy = busy;
        _go.IsEnabled = !busy;
        _goText.Text = text;
        _password.IsEnabled = _confirm.IsEnabled = !busy;
        Cursor = busy ? Cursors.Wait : null;
    }

    /// <summary>Creates the vault. Returns what's wrong, or null when it worked (the lock screen then closes).</summary>
    public async Task<string?> CreateAsync(string password, string confirm, bool understood, KdfParams? kdf = null)
    {
        var problem = Vault.CheckNewPassword(password, confirm);
        if (problem == null && !understood) problem = "Tick the box to confirm you understand your master password can't be recovered.";
        if (problem != null) return problem;
        SetBusy(true, "Creating your vault…");
        try
        {
            await Vault.CreateAsync(password, kdf ?? (SelfTest.IsRunning || Screenshots.IsRunning ? KdfParams.NewForTests() : null));
            _failures = 0;
            Toaster.Show("Your vault is ready. Add your first item with New item.");
            return null;
        }
        catch (Exception ex)
        {
            return "VaultHawk couldn't create the vault: " + ex.Message;
        }
        finally
        {
            SetBusy(false, "Create vault");
        }
    }

    /// <summary>Unlocks the vault. Returns what's wrong, or null when it worked.</summary>
    public async Task<string?> UnlockAsync(string password)
    {
        if (password.Length == 0) return "Enter your master password.";
        SetBusy(true, "Unlocking…");
        try
        {
            var (status, error) = await Vault.UnlockAsync(password);
            if (status == UnlockStatus.Ok)
            {
                _failures = 0;
                _password.Clear();
                return null;
            }
            if (status == UnlockStatus.WrongPassword)
            {
                _failures++;
                int wait = WaitSeconds(_failures);
                if (wait > 0) _waitUntil = DateTime.Now.AddSeconds(wait);
            }
            return error;
        }
        finally
        {
            SetBusy(false, "Unlock");
            UpdateWait();
        }
    }

    /// <summary>The self-test resets the wrong-password counter between runs.</summary>
    public static void ResetFailures() => _failures = 0;
}
