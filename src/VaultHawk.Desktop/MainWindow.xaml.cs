using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VaultHawk.Models;
using VaultHawk.Services;
using VaultHawk.Views;

namespace VaultHawk;

public partial class MainWindow : Window
{
    public static MainWindow? Instance { get; private set; }

    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.8) };

    /// <summary>The category the Vault page shows ("all", "favorites", "logins"…).</summary>
    public string Category { get; private set; } = "all";

    /// <summary>The item the Vault page shows on the right.</summary>
    public string? SelectedItemId { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        Instance = this;
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); HideToast(); };

        NavList.ItemsSource = ModuleCatalog.Sidebar;
        BuildCategoryList();

        App.ThemeChanged += OnThemeChanged;
        Vault.Changed += OnVaultChanged;
        Vault.LockChanged += OnLockChanged;
        if (!SelfTest.IsRunning && !Screenshots.IsRunning)
        {
            _idleTimer.Tick += IdleTick;
            _idleTimer.Start();
            Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }
        SourceInitialized += (_, _) =>
        {
            SystemTheme.ApplyTitleBar(this, App.IsDark);
            if (!AutoType.Register(this)) Toaster.Show($"Another app is using {App.Settings.AutoTypeHotkey}, so auto-type can't use it. Pick other keys in Settings.");
        };
        _foregroundTimer.Tick += (_, _) => { if (!IsActive) AutoType.NoteForeground(); };
        if (!SelfTest.IsRunning && !Screenshots.IsRunning)
        {
            _foregroundTimer.Start();
            BrowserBridge.RegisterHosts();
            BrowserBridge.Start();
        }
        UpdateThemeButton();
        RestorePlacement();
        SyncService.Start();
        SyncService.StatusChanged += (_, _) => UpdateStatus();

        Loaded += async (_, _) =>
        {
            if (SelfTest.IsRunning) { Application.Current.Shutdown(await SelfTest.RunAsync(this)); return; }
            if (Screenshots.IsRunning) { Application.Current.Shutdown(await Screenshots.RunAsync(this)); return; }
        };

        GoTo(App.StartPage ?? "home");
        UpdateLock();
    }

    // ----- Navigation -----

    private string? _currentKey;
    private bool _selecting;

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_selecting) return; // GoTo is choosing the page itself
        if (sender is FrameworkElement { DataContext: ModuleInfo module } && module.Key != _currentKey)
            Show(module);
    }

    /// <summary>Selects a sidebar section (or Settings) by key. <paramref name="force"/> rebuilds the page even if it's showing.</summary>
    public void GoTo(string key, bool force = false)
    {
        var module = ModuleCatalog.Find(key) ?? ModuleCatalog.Home;
        // Selecting the sidebar item raises Nav_Checked; don't let that build the page a second time.
        _selecting = true;
        try
        {
            if (module == ModuleCatalog.Settings)
                foreach (var m in ModuleCatalog.Sidebar) m.IsSelected = false;
            else
                module.IsSelected = true;
        }
        finally { _selecting = false; }
        if (force || _currentKey != module.Key) Show(module);
    }

    private void Show(ModuleInfo module)
    {
        _currentKey = module.Key;
        FrameworkElement page = module.Key switch
        {
            "home" => new HomeView(),
            "vault" => new VaultView(Category, SelectedItemId),
            "generator" => new GeneratorView(),
            "security" => new SecurityView(),
            "trash" => new TrashView(),
            "settings" => new SettingsView(),
            "import" => new ImportExportView(),
            "autofill" => new AutofillView(),
            "passkeys" => new PasskeysView(),
            "devices" => new DevicesView(),
            "sharing" => new SharingView(),
            "send" => new SendsView(),
            "emergency" => new EmergencyView(),
            _ => new ComingSoonView(module),
        };
        SetPage(page);
        BuildCategoryList();
    }

    /// <summary>Opens the Vault page on a category, optionally with an item selected.</summary>
    public void OpenCategory(string category, string? itemId = null)
    {
        Category = category;
        SelectedItemId = itemId;
        GoTo("vault", force: true);
    }

    /// <summary>Opens an item on the Vault page (in "All items" unless its category is showing).</summary>
    public void OpenItem(VaultItem item)
    {
        if (!Kinds.InCategory(item, Category)) Category = "all";
        OpenCategory(Category, item.Id);
    }

    /// <summary>The Vault page reports what it's showing, so going back to it keeps the same place.</summary>
    public void Remember(string category, string? itemId)
    {
        bool changed = Category != category;
        Category = category;
        SelectedItemId = itemId;
        if (changed) BuildCategoryList();
    }

    public object? CurrentPage => PageHost.Content is ScrollViewer { Content: ContentControl { Content: var inner } } ? inner : PageHost.Content;

    private void SetPage(FrameworkElement page)
    {
        // The Vault page fills the window (its list and details scroll on their own); every other page scrolls with
        // the usual Hawkline margins.
        FrameworkElement host = page is VaultView
            ? page
            : new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(40, 32, 40, 36),
                Focusable = false,
                Content = new ContentControl { MaxWidth = 1240, Content = page, Focusable = false },
            };
        PageHost.Content = host;
        if (SelfTest.IsRunning || Screenshots.IsRunning) return;

        // A short fade-and-rise so page changes feel smooth.
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        PageShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    private void BuildCategoryList()
    {
        CategoryList.Children.Clear();
        foreach (var key in Kinds.CategoryKeys)
        {
            int count = Vault.Count(key);
            if (count == 0 && key is not ("favorites" or "all")) continue;
            bool current = key == Category && _currentKey == "vault";
            var row = new DockPanel();
            var n = new TextBlock { Text = count.ToString(), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            n.SetResourceReference(TextBlock.ForegroundProperty, "Brush.SidebarMuted");
            DockPanel.SetDock(n, Dock.Right);
            row.Children.Add(n);
            var icon = Ui.Icon(Kinds.CategoryGlyph(key), 15, current ? "Brush.Highlight" : null, filled: current);
            icon.Width = 30;
            row.Children.Add(icon);
            row.Children.Add(new TextBlock
            {
                Text = Kinds.CategoryTitle(key), FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            });
            var b = new Button
            {
                Style = (Style)FindResource("SidebarButton"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(14, 8, 14, 8), ToolTip = $"{Kinds.CategoryTitle(key)}: {count} item{(count == 1 ? "" : "s")}",
            };
            if (current)
            {
                b.SetResourceReference(BackgroundProperty, "Brush.SidebarSelected");
                b.SetResourceReference(ForegroundProperty, "Brush.SidebarText");
            }
            System.Windows.Automation.AutomationProperties.SetName(b, Kinds.CategoryTitle(key));
            var target = key;
            b.Click += (_, _) => OpenCategory(target);
            CategoryList.Children.Add(b);
        }
    }

    private void OnVaultChanged(object? sender, EventArgs e)
    {
        BuildCategoryList();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (Vault.IsSample)
        {
            StatusTitle.Text = "Sample vault";
            StatusText.Text = "Made-up items to try VaultHawk with. Nothing here is saved. Lock to go back to your own vault.";
        }
        else
        {
            StatusTitle.Text = Vault.SaveError == null ? "Encrypted vault" : "Not saved";
            StatusText.Text = Vault.SaveError == null
                ? "Saved on this PC with AES-256 and Argon2id. " + (AutoLockMinutes > 0 ? $"Locks after {AutoLockMinutes} minutes idle." : "Auto-lock is off.")
                : "The last change couldn't be saved: " + Vault.SaveError;
            if (Vault.SaveError == null && Vault.Sync is { } sync)
            {
                StatusTitle.Text = SyncService.IsSyncing ? "Syncing…" : sync.NeedsSignIn ? "Sync: sign in again" : sync.LastError != null ? "Sync problem" : "Synced";
                StatusText.Text = sync.LastError
                    ?? (sync.LastSync is DateTime t ? $"Encrypted and synced with {new Uri(sync.ServerUrl).Host} {SyncUi.Ago(t)}." : $"Encrypted and syncing with {new Uri(sync.ServerUrl).Host}.");
            }
        }
    }

    // ----- Auto-lock -----

    private static int AutoLockMinutes => App.Settings.AutoLockMinutes;
    private readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(20) };

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    private static TimeSpan IdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime));
    }

    private void IdleTick(object? sender, EventArgs e)
    {
        if (Vault.Mode == VaultMode.File && AutoLockMinutes > 0 && IdleTime() >= TimeSpan.FromMinutes(AutoLockMinutes))
        {
            Vault.Lock();
            Toaster.Show($"Locked after {AutoLockMinutes} minutes without use.");
        }
    }

    private void OnSessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        // Lock when Windows locks, the PC sleeps or someone switches user.
        if (!App.Settings.LockOnWindowsLock) return;
        if (e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect or Microsoft.Win32.SessionSwitchReason.RemoteDisconnect)
            Dispatcher.BeginInvoke(new Action(() => { if (Vault.Mode == VaultMode.File) Vault.Lock(); }));
    }

    private void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend && App.Settings.LockOnSleep)
            Dispatcher.BeginInvoke(new Action(() => { if (Vault.Mode == VaultMode.File) Vault.Lock(); }));
    }

    private readonly DispatcherTimer _foregroundTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized && App.Settings.LockOnMinimize && Vault.Mode == VaultMode.File) Vault.Lock();
    }

    // ----- Dialogs -----

    /// <summary>Dims the window behind a dialog.</summary>
    public void SetDimmed(bool on) => DimOverlay.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    // ----- Lock screen -----

    private void OnLockChanged(object? sender, EventArgs e) => UpdateLock();

    private void UpdateLock()
    {
        if (Vault.IsLocked)
        {
            LockHost.Content = new LockView();
            LockHost.Visibility = Visibility.Visible;
            if (!SelfTest.IsRunning && !Screenshots.IsRunning)
                LockHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }
        else
        {
            LockHost.Content = null;
            LockHost.Visibility = Visibility.Collapsed;
            Category = "all";
            SelectedItemId = null;
            GoTo("home", force: true);
        }
        UpdateStatus();
    }

    // ----- Sidebar buttons -----

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = OpenButton, Placement = PlacementMode.Bottom };
        foreach (var k in Kinds.All)
        {
            var item = new MenuItem { Header = Ui.MenuHeader(k.Glyph, k.Name) };
            var kind = k.Kind;
            item.Click += (_, _) => NewItem(kind);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var gen = new MenuItem { Header = Ui.MenuHeader(Ic.Password, "Generate a password…   Ctrl+G") };
        gen.Click += (_, _) => GoTo("generator");
        menu.Items.Add(gen);
        var import = new MenuItem { Header = Ui.MenuHeader(Ic.Import, "Import from another password manager…") };
        import.Click += (_, _) => GoTo("import");
        menu.Items.Add(import);
        menu.IsOpen = true;
    }

    private void AllItems_Click(object sender, RoutedEventArgs e) => OpenCategory("all");

    /// <summary>Opens the Vault page (on that kind's category unless the current one fits) with a new item in the editor.</summary>
    public void NewItem(ItemKind kind, string? password = null)
    {
        if (CurrentPage is VaultView current && !current.LeaveEditor()) return;
        var key = Kinds.Of(kind).Key;
        if (Category != "all" && Category != key) Category = key;
        OpenCategory(Category, SelectedItemId);
        if (CurrentPage is VaultView v) v.BeginNew(kind, password);
    }

    private void Search_Click(object sender, MouseButtonEventArgs e) => FocusSearch();

    /// <summary>Goes to the Vault page and puts the cursor in its search box.</summary>
    public void FocusSearch()
    {
        if (CurrentPage is not VaultView) OpenCategory(Category, SelectedItemId);
        if (CurrentPage is VaultView v) Dispatcher.BeginInvoke(new Action(v.FocusSearch), DispatcherPriority.Input);
    }

    private void Lock_Click(object sender, RoutedEventArgs e) => Vault.Lock();
    private void Settings_Click(object sender, RoutedEventArgs e) => GoTo("settings");
    private void Theme_Click(object sender, RoutedEventArgs e) => App.SetThemePreference(App.IsDark ? AppTheme.Light : AppTheme.Dark);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Vault.IsLocked) { base.OnPreviewKeyDown(e); return; }
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.N: Open_Click(OpenButton, new RoutedEventArgs()); e.Handled = true; break;
                case Key.E when CurrentPage is VaultView ev: ev.BeginEdit(); e.Handled = true; break;
                case Key.F: FocusSearch(); e.Handled = true; break;
                case Key.G: GoTo("generator"); e.Handled = true; break;
                case Key.L: Vault.Lock(); e.Handled = true; break;
                case Key.OemComma: GoTo("settings"); e.Handled = true; break;
            }
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && CurrentPage is VaultView v && v.HandleCopyShortcut(e.Key))
        {
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        UpdateThemeButton();
        SystemTheme.ApplyTitleBar(this, App.IsDark);
        BuildCategoryList();
    }

    private void UpdateThemeButton()
    {
        // Sun when dark (click for light), moon when light (click for dark).
        ThemeGlyph.Text = App.IsDark ? Ic.Sun : Ic.Moon;
        ThemeLabel.Text = App.IsDark ? "Light mode" : "Dark mode";
        ThemeButton.ToolTip = App.IsDark ? "Switch to light mode" : "Switch to dark mode";
    }

    // ----- Toast -----

    public void ShowToast(string message)
    {
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        ToastShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void HideToast()
    {
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) => { if (Toast.Opacity == 0) Toast.Visibility = Visibility.Collapsed; };
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    // ----- Window placement -----

    private void RestorePlacement()
    {
        var s = App.Settings;
        if (s.WindowWidth is double w && s.WindowHeight is double h && s.WindowLeft is double l && s.WindowTop is double t)
        {
            // Only restore if it's still on screen
            if (l + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth && t >= SystemParameters.VirtualScreenTop - 10 &&
                l + w > SystemParameters.VirtualScreenLeft + 100 && t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = l; Top = t; Width = Math.Max(w, MinWidth); Height = Math.Max(h, MinHeight);
            }
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        var s = App.Settings;
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        s.WindowLeft = r.Left; s.WindowTop = r.Top; s.WindowWidth = r.Width; s.WindowHeight = r.Height;
        s.WindowMaximized = WindowState == WindowState.Maximized;
        s.Save();
        if (CurrentPage is VaultView { Editor.IsDirty: true } && !Prompts.Confirm("Close without saving?", "You have changes to an item that aren't saved. Close VaultHawk anyway?", "Close"))
        {
            e.Cancel = true;
            return;
        }
        Vault.Lock(); // forget the key
        SecureClipboard.ClearNow();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        App.ThemeChanged -= OnThemeChanged;
        Vault.Changed -= OnVaultChanged;
        Vault.LockChanged -= OnLockChanged;
        _idleTimer.Stop();
        _foregroundTimer.Stop();
        AutoType.Unregister();
        BrowserBridge.Stop();
        Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        base.OnClosed(e);
        Application.Current.Shutdown();
    }
}
