using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using VaultHawk.Models;
using VaultHawk.Services;
using VaultHawk.Sync;

namespace VaultHawk.Views;

/// <summary>Shared pieces for the pages that use VaultHawk Server.</summary>
internal static class SyncUi
{
    public static FrameworkElement Header(string glyph, string title, string tagline, UIElement? right = null)
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        if (right != null) { DockPanel.SetDock(right, Dock.Right); header.Children.Add(right); }
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(glyph, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = title, Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = tagline, Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        header.Children.Add(titles);
        return header;
    }

    public static Button Primary(string text, string glyph, Action click)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(Ui.Icon(glyph, 14).Also(i => { i.Margin = new Thickness(0, 0, 8, 0); i.VerticalAlignment = VerticalAlignment.Center; }));
        sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Style = Ui.S("PrimaryButton"), Content = sp, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    public static Button Link(string text, Action click, bool danger = false)
    {
        var b = new Button { Style = Ui.S("LinkButton"), Content = text, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (danger) b.SetResourceReference(Control.ForegroundProperty, "Brush.Danger");
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>A list row: icon, title + detail, and buttons on the right.</summary>
    public static Border Row(string glyph, string title, string detail, params UIElement[] right)
    {
        var row = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var r in right) buttons.Children.Add(r);
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(Ui.Icon(glyph, 16, "Brush.Accent").Also(i => { i.Width = 30; i.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(i, Dock.Left); }));
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        t.Children.Add(Ui.Text(title, size: 13.5, weight: FontWeights.SemiBold).Also(x => x.TextTrimming = TextTrimming.CharacterEllipsis));
        if (detail.Length > 0) t.Children.Add(Ui.Text(detail, muted: true, size: 12).Also(x => { x.TextWrapping = TextWrapping.Wrap; x.Margin = new Thickness(0, 2, 0, 0); }));
        row.Children.Add(t);
        var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 9, 0, 9), Child = row };
        line.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        return line;
    }

    public static FrameworkElement Empty(string text) => Ui.Text(text, muted: true, size: 12.5).Also(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 6, 0, 6); });

    /// <summary>Shown on Sharing, Secure send and Emergency access until the vault is signed in to a server.</summary>
    public static FrameworkElement NeedsServer(string what)
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.CloudSync, "Connect to VaultHawk Server first"));
        sp.Children.Add(Ui.Wrap($"{what} works through VaultHawk Server, the free server you host yourself on Windows, Linux or Docker (install it from the Bytehawk Studio Launcher). Everything is encrypted on this PC before it's sent.", lineHeight: 20)
            .Also(t => t.Margin = new Thickness(0, -4, 0, 14)));
        sp.Children.Add(Primary("Set up sync", Ic.CloudSync, () => MainWindow.Instance?.GoTo("devices")).Also(b => b.HorizontalAlignment = HorizontalAlignment.Left));
        return Ui.Card(sp);
    }

    public static string Ago(DateTime t)
    {
        var local = t.Kind == DateTimeKind.Utc ? t.ToLocalTime() : t;
        var span = DateTime.Now - local;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} min ago";
        if (span.TotalDays < 1 && local.Date == DateTime.Today) return $"today at {local:h:mm tt}";
        if (local.Date == DateTime.Today.AddDays(-1)) return $"yesterday at {local:h:mm tt}";
        return local.ToString("MMM d, yyyy");
    }

    public static string Until(DateTime t)
    {
        var local = t.Kind == DateTimeKind.Utc ? t.ToLocalTime() : t;
        var span = local - DateTime.Now;
        if (span.TotalSeconds <= 0) return "expired";
        if (span.TotalHours < 1) return $"in {Math.Max(1, (int)span.TotalMinutes)} min";
        if (span.TotalDays < 1) return $"in {(int)span.TotalHours} h";
        return $"in {(int)Math.Ceiling(span.TotalDays)} days";
    }

    public static string RoleName(string role) => role switch
    {
        "owner" => "Owner", "manager" => "Can manage", "editor" => "Can edit", _ => "View only",
    };

    /// <summary>Rebuilds a page when sync status changes, while the page is showing.</summary>
    public static void Follow(FrameworkElement page, Action rebuild)
    {
        void OnStatus(object? s, EventArgs e) => page.Dispatcher.BeginInvoke(rebuild);
        page.Loaded += (_, _) => SyncService.StatusChanged += OnStatus;
        page.Unloaded += (_, _) => SyncService.StatusChanged -= OnStatus;
    }
}

// =====================================================================================================================

/// <summary>Devices & sync: connect to VaultHawk Server, see sync status, and the devices signed in to the account.</summary>
public sealed class DevicesView : UserControl
{
    private readonly StackPanel _root = new();
    private readonly StackPanel _devices = new();
    private readonly TextBox _server = new(), _user = new(), _invite = new();
    private readonly PasswordBox _password = new(), _confirm = new();
    private bool _create;
    private string? _error;

    public DevicesView()
    {
        Content = _root;
        _server.Text = App.Settings.LastSyncServer ?? "http://";
        Build();
        SyncUi.Follow(this, Build);
    }

    private void Build()
    {
        _root.Children.Clear();
        _root.Children.Add(SyncUi.Header(Ic.CloudSync, "Devices & sync", "Keep your vault in sync through your own VaultHawk Server, end-to-end encrypted."));
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add((SyncService.SignedIn ? StatusCard() : SignInCard()).At(0));
        grid.Children.Add(AboutCard().At(2));
        _root.Children.Add(grid);
        if (SyncService.SignedIn)
        {
            var sp = new StackPanel();
            sp.Children.Add(Ui.CardHeader(Ic.Devices, "Signed-in devices"));
            sp.Children.Add(_devices);
            _root.Children.Add(Ui.Card(sp).Also(c => c.Margin = new Thickness(0, 18, 0, 0)));
            _ = LoadDevicesAsync();
        }
    }

    private FrameworkElement SignInCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Server, _create ? "Create an account" : "Sign in to VaultHawk Server"));
        if (Vault.IsSample)
        {
            sp.Children.Add(Ui.Wrap("You're looking at the sample vault. Create or open your own vault to sync it.", muted: true, lineHeight: 20));
            return Ui.Card(sp);
        }
        if (_error != null)
        {
            var bar = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 12) };
            bar.SetResourceReference(Border.BackgroundProperty, "Brush.DangerSoft");
            bar.Child = Ui.Wrap(_error, size: 12.5).Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger"));
            sp.Children.Add(bar);
        }
        void Field(string label, Control input, string? hint = null)
        {
            sp.Children.Add(Ui.Text(label, size: 12.5, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 0, 0, 5)));
            AutomationProperties.SetName(input, label);
            if (input.Parent is Panel old) old.Children.Remove(input); // the page is rebuilt with the same boxes
            sp.Children.Add(input.Also(i => i.Margin = new Thickness(0, 0, 0, hint == null ? 12 : 4)));
            if (hint != null) sp.Children.Add(Ui.Text(hint, muted: true, size: 11.5).Also(t => { t.Margin = new Thickness(0, 0, 0, 12); t.TextWrapping = TextWrapping.Wrap; }));
        }
        Field("Server address", _server, "Like http://192.168.1.20:8590 (the address the server's setup showed you).");
        Field("Username", _user);
        Field("Account password", _password, _create ? "At least 10 characters. This is separate from your master password, and you'll use it on every device." : null);
        if (_create)
        {
            Field("Type the password again", _confirm);
            Field("Invite code (if the server needs one)", _invite);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        buttons.Children.Add(SyncUi.Primary(_create ? "Create account" : "Sign in", _create ? Ic.Add : Ic.Unlock, () => _ = SignInAsync()));
        buttons.Children.Add(SyncUi.Link(_create ? "I already have an account" : "Create an account instead", () => { _create = !_create; _error = null; Build(); }));
        sp.Children.Add(buttons);
        return Ui.Card(sp);
    }

    private bool _busy;

    private async Task SignInAsync()
    {
        if (_busy) return;
        if (_user.Text.Trim().Length == 0 || _password.Password.Length == 0) { _error = "Enter your username and password."; Build(); return; }
        if (_create && _password.Password != _confirm.Password) { _error = "The passwords don't match."; Build(); return; }
        _busy = true;
        Cursor = System.Windows.Input.Cursors.Wait;
        try
        {
            var (error, recovery) = await SyncService.SignInAsync(_server.Text, _user.Text, _password.Password, _create, _invite.Text.Trim().Length > 0 ? _invite.Text.Trim() : null);
            _error = error;
            if (error == null)
            {
                App.Settings.LastSyncServer = SyncService.State?.ServerUrl;
                App.Settings.Save();
                _password.Clear();
                _confirm.Clear();
                if (recovery != null)
                    Prompts.Info("Save your recovery key", $"If you forget your account password, this key is the only way back into your synced vault:\n\n{recovery}\n\nWrite it down or print your Emergency Kit, and keep it somewhere safe. It won't be shown again.", Ic.KeyReset);
                Toaster.Show("Signed in. Your vault is syncing.");
            }
        }
        finally { _busy = false; Cursor = null; Build(); }
    }

    private FrameworkElement StatusCard()
    {
        var s = SyncService.State!;
        var sp = new StackPanel();
        string pill = SyncService.IsSyncing ? "SYNCING" : s.NeedsSignIn ? "SIGNED OUT" : s.LastError != null ? "ERROR" : "SYNCED";
        sp.Children.Add(Ui.CardHeader(Ic.CloudSync, "Sync", pill));
        sp.Children.Add(Ui.Text($"Signed in as {s.Username}", size: 14, weight: FontWeights.SemiBold));
        sp.Children.Add(Ui.Text(s.ServerUrl, muted: true, size: 12.5).Also(t => t.Margin = new Thickness(0, 2, 0, 10)));
        string status = SyncService.IsSyncing ? "Syncing now…" : s.LastSync is DateTime t ? $"Last synced {SyncUi.Ago(t)}." : "Not synced yet.";
        sp.Children.Add(Ui.Text(status, size: 13));
        if (s.LastError != null) sp.Children.Add(Ui.Wrap(s.LastError, size: 12.5, lineHeight: 18).Also(t => { t.Margin = new Thickness(0, 6, 0, 0); t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger"); }));
        sp.Children.Add(Ui.Wrap($"{Vault.AllItems.Count(i => i.ShareId == null)} items in your vault, {Vault.AllItems.Count(i => i.ShareId != null)} in shared collections. Changes sync a few seconds after you make them, and every five minutes.", muted: true, size: 12.5, lineHeight: 18)
            .Also(t => t.Margin = new Thickness(0, 10, 0, 14)));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(SyncUi.Primary("Sync now", Ic.Sync, async () =>
        {
            var error = await SyncService.SyncNowAsync();
            Toaster.Show(error ?? "Synced.");
        }));
        if (s.NeedsSignIn)
            buttons.Children.Add(SyncUi.Link("Sign in again", async () => { _server.Text = s.ServerUrl; _user.Text = s.Username; await SyncService.SignOutAsync(); }));
        buttons.Children.Add(SyncUi.Link("Sign out this PC", async () =>
        {
            if (!Prompts.Confirm("Sign out of sync?", "This PC stops syncing. Your own items stay here; items in shared collections are removed from this PC (they stay on the server).", "Sign out")) return;
            await SyncService.SignOutAsync();
            Toaster.Show("Signed out of VaultHawk Server.");
        }, danger: true));
        sp.Children.Add(buttons);
        return Ui.Card(sp);
    }

    private static FrameworkElement AboutCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.ShieldLock, "How it works"));
        foreach (var line in new[]
        {
            "Install VaultHawk Server from the Bytehawk Studio Launcher on a PC, a Linux box or in Docker.",
            "Each item is encrypted on this PC with a key only your account password can unlock. The server stores data it can't read.",
            "Sign in with the same account on your other PCs, and add family members for shared collections and emergency access.",
            "Works offline: changes sync when the server is reachable again. VaultHawk for Android (on the Releases page) signs in with the same account.",
        })
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(Ui.Icon(Ic.Check, 13, "Brush.Accent").Also(i => { i.Width = 22; i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(0, 3, 0, 0); DockPanel.SetDock(i, Dock.Left); }));
            row.Children.Add(Ui.Wrap(line, size: 12.5, lineHeight: 18));
            sp.Children.Add(row);
        }
        return Ui.Card(sp);
    }

    private async Task LoadDevicesAsync()
    {
        _devices.Children.Clear();
        _devices.Children.Add(SyncUi.Empty("Loading…"));
        try
        {
            var account = await SyncService.AccountAsync();
            _devices.Children.Clear();
            foreach (var d in account.Devices.OrderByDescending(d => d.IsThisDevice).ThenByDescending(d => d.LastSeen))
            {
                var detail = $"{d.Platform} · VaultHawk {d.AppVersion} · {(d.IsThisDevice ? "this PC" : "last seen " + SyncUi.Ago(d.LastSeen))}";
                var id = d.Id;
                var right = d.IsThisDevice ? Array.Empty<UIElement>() : [SyncUi.Link("Sign out", async () =>
                {
                    if (!Prompts.Confirm($"Sign out {d.Name}?", "That device stops syncing until someone signs in on it again with the account password.", "Sign out")) return;
                    var error = await SyncService.SignOutDeviceAsync(id);
                    Toaster.Show(error ?? $"{d.Name} was signed out.");
                    await LoadDevicesAsync();
                }, danger: true)];
                _devices.Children.Add(SyncUi.Row(d.Platform.Contains("Android") || d.Platform.Contains("iOS") ? Ic.Phone : Ic.Laptop, d.Name, detail, right));
            }
            _devices.Children.Add(Ui.Text($"Account created {account.CreatedAt.ToLocalTime():MMM d, yyyy} · {account.Records} records on the server", muted: true, size: 11.5).Also(t => t.Margin = new Thickness(0, 10, 0, 0)));
        }
        catch (SyncApiException e)
        {
            _devices.Children.Clear();
            _devices.Children.Add(SyncUi.Empty(e.Message));
        }
    }
}

// =====================================================================================================================

/// <summary>Sharing & family: shared collections, members and their access, and what changed.</summary>
public sealed class SharingView : UserControl
{
    private readonly StackPanel _root = new();

    public SharingView()
    {
        Content = _root;
        Build();
        SyncUi.Follow(this, Build);
    }

    private void Build()
    {
        _root.Children.Clear();
        bool ready = SyncService.SignedIn;
        _root.Children.Add(SyncUi.Header(Ic.Team, "Sharing & family", "Share some items, not your whole vault. Each member keeps their own master password.",
            ready ? SyncUi.Primary("New collection", Ic.Add, NewCollection) : null));
        if (!ready) { _root.Children.Add(SyncUi.NeedsServer("Sharing")); return; }

        var shares = SyncService.State!.Shares;
        if (shares.Count == 0)
        {
            var sp = new StackPanel();
            sp.Children.Add(Ui.CardHeader(Ic.Team, "No shared collections yet"));
            sp.Children.Add(Ui.Wrap("Make a collection like Family or Work, invite people who have an account on your VaultHawk Server, then move items into it (from an item's More menu, choose Share…). Members can view, edit or manage, depending on what you choose.", lineHeight: 20));
            _root.Children.Add(Ui.Card(sp));
            return;
        }
        foreach (var (id, share) in shares.OrderBy(s => s.Value.Name))
            _root.Children.Add(ShareCard(id, share).Also(c => c.Margin = new Thickness(0, 0, 0, 16)));
    }

    private void NewCollection()
    {
        var d = new TextPromptDialog("New shared collection", "Give it a name everyone will recognize, like Family or Office.", "Name", "Family", "Create");
        if (d.ShowDialog() != true) return;
        _ = Run(SyncService.CreateShareAsync(d.Value), $"Created {d.Value}. Invite people, then share items into it.");
    }

    private static async Task Run(Task<string?> work, string done)
    {
        var error = await work;
        Toaster.Show(error ?? done);
    }

    private FrameworkElement ShareCard(string id, ShareState share)
    {
        bool manage = Roles.CanManage(share.Role), owner = share.Role == "owner";
        var items = Vault.AllItems.Where(i => i.ShareId == id && i.Deleted == null).ToList();
        var sp = new StackPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        if (manage) actions.Children.Add(SyncUi.Link("Invite", () =>
        {
            var d = new InviteDialog(share.Name);
            if (d.ShowDialog() == true) _ = Run(SyncService.InviteAsync(id, d.Username, d.Role), $"{d.Username} can now use {share.Name}.");
        }));
        if (manage) actions.Children.Add(SyncUi.Link("Rename", () =>
        {
            var d = new TextPromptDialog("Rename collection", "", "Name", share.Name, "Rename");
            if (d.ShowDialog() == true) _ = Run(SyncService.ShareActionAsync(a => a.RenameShareAsync(id, d.Value)), "Renamed.");
        }));
        actions.Children.Add(SyncUi.Link("Activity", async () =>
        {
            try { new ShareActivityDialog(share.Name, await SyncService.ShareActivityAsync(id)).ShowDialog(); }
            catch (SyncApiException e) { Toaster.Show(e.Message); }
        }));
        if (owner) actions.Children.Add(SyncUi.Link("Delete", () =>
        {
            if (Prompts.Confirm($"Delete {share.Name}?", "Everyone else loses access. The items move back into your own vault.", "Delete collection"))
                _ = Run(SyncService.DeleteShareAsync(id), $"Deleted {share.Name}. Its items are back in your vault.");
        }, danger: true));
        else actions.Children.Add(SyncUi.Link("Leave", () =>
        {
            if (Prompts.Confirm($"Leave {share.Name}?", "Its items are removed from this PC. The owner can invite you again.", "Leave"))
                _ = Run(SyncService.ShareActionAsync(a => a.RemoveMemberAsync(id, SyncService.State!.Username)), $"You left {share.Name}.");
        }, danger: true));
        sp.Children.Add(Ui.CardHeader(Ic.PeopleLock, share.Name, SyncUi.RoleName(share.Role).ToUpperInvariant(), actions));
        sp.Children.Add(Ui.Text($"Owned by {share.Owner} · {items.Count} item{(items.Count == 1 ? "" : "s")} · {share.Members.Count} member{(share.Members.Count == 1 ? "" : "s")}", muted: true, size: 12.5)
            .Also(t => t.Margin = new Thickness(0, -6, 0, 10)));

        sp.Children.Add(Ui.Text("Members", size: 13, weight: FontWeights.SemiBold));
        foreach (var m in share.Members)
        {
            var parts = m.Split('|');
            string user = parts[0], role = parts.ElementAtOrDefault(1) ?? "viewer";
            var right = new List<UIElement>();
            if (manage && role != "owner" && user != SyncService.State!.Username)
            {
                var pick = new ComboBox { Width = 130, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(pick, $"Access for {user}");
                foreach (var r in new[] { "viewer", "editor", "manager" }) pick.Items.Add(new ComboBoxItem { Content = SyncUi.RoleName(r), Tag = r });
                pick.SelectedIndex = role switch { "editor" => 1, "manager" => 2, _ => 0 };
                pick.SelectionChanged += (_, _) =>
                {
                    if (pick.SelectedItem is ComboBoxItem { Tag: string newRole } && newRole != role)
                        _ = Run(SyncService.ShareActionAsync(a => a.ChangeRoleAsync(id, user, newRole)), $"{user}: {SyncUi.RoleName(newRole)}.");
                };
                right.Add(pick);
                right.Add(SyncUi.Link("Remove", () =>
                {
                    if (Prompts.Confirm($"Remove {user}?", $"{user} loses access to {share.Name}. Change any passwords they shouldn't know anymore.", "Remove"))
                        _ = Run(SyncService.ShareActionAsync(a => a.RemoveMemberAsync(id, user)), $"{user} no longer has access.");
                }, danger: true));
            }
            sp.Children.Add(SyncUi.Row(Ic.Person, user, SyncUi.RoleName(role), right.ToArray()));
        }

        sp.Children.Add(Ui.Text("Items", size: 13, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 14, 0, 4)));
        if (items.Count == 0) sp.Children.Add(SyncUi.Empty("Nothing shared yet. Open an item and choose More › Share… to move it here."));
        var wrap = new WrapPanel();
        foreach (var item in items.OrderBy(i => i.Title))
        {
            var chip = new Button { Style = Ui.S("GhostButton"), Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8, 5, 12, 5) };
            var inner = new StackPanel { Orientation = Orientation.Horizontal };
            inner.Children.Add(Ui.Monogram(item, 22).Also(m => m.Margin = new Thickness(0, 0, 8, 0)));
            inner.Children.Add(new TextBlock { Text = item.Title, VerticalAlignment = VerticalAlignment.Center });
            chip.Content = inner;
            var target = item;
            chip.Click += (_, _) => MainWindow.Instance?.OpenItem(target);
            wrap.Children.Add(chip);
        }
        sp.Children.Add(wrap);
        return Ui.Card(sp);
    }
}

// =====================================================================================================================

/// <summary>Secure send: links that expire, for text or files, end-to-end encrypted.</summary>
public sealed class SendsView : UserControl
{
    private readonly StackPanel _root = new();
    private readonly StackPanel _list = new();

    public SendsView()
    {
        Content = _root;
        Build();
    }

    private void Build()
    {
        _root.Children.Clear();
        bool ready = SyncService.SignedIn;
        _root.Children.Add(SyncUi.Header(Ic.SendClock, "Secure send", "Send a password, note or file with a link that expires. The key is in the link, so the server can't read it.",
            ready ? SyncUi.Primary("New send", Ic.Add, () => NewSend()) : null));
        if (!ready) { _root.Children.Add(SyncUi.NeedsServer("Secure send")); return; }
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Send, "Your sends"));
        sp.Children.Add(_list);
        _root.Children.Add(Ui.Card(sp));
        _ = LoadAsync();
    }

    /// <summary>Opens the new-send dialog (optionally filled in, e.g. from an item's More › Secure send…).</summary>
    public static void NewSend(string? name = null, string? text = null)
    {
        var d = new NewSendDialog(name, text);
        if (d.ShowDialog() == true && d.Link != null)
        {
            SecureClipboard.Copy(d.Link, "Send link", secret: false);
            Prompts.Info("Link copied", $"Anyone with this link can open the send until it expires:\n\n{d.Link}\n\nSend it over a different channel than any password you set on it.", Ic.Link);
            if (MainWindow.Instance?.CurrentPage is SendsView v) _ = v.LoadAsync();
        }
    }

    public async Task LoadAsync()
    {
        _list.Children.Clear();
        _list.Children.Add(SyncUi.Empty("Loading…"));
        try
        {
            var sends = await SyncService.SendsAsync();
            _list.Children.Clear();
            if (sends.Count == 0) _list.Children.Add(SyncUi.Empty("No sends yet. Choose New send to share a password, a note or a file."));
            foreach (var row in sends.OrderBy(s => s.Summary.Expired).ThenByDescending(s => s.Summary.CreatedAt))
            {
                var s = row.Summary;
                string views = s.MaxViews is int max ? $"{s.Views} of {max} views" : $"{s.Views} view{(s.Views == 1 ? "" : "s")}";
                string detail = $"{(s.Kind == "file" ? "File" : "Text")} · {views} · {(s.Expired ? "expired" : "expires " + SyncUi.Until(s.ExpiresAt))}{(s.HasPassword ? " · password" : "")}";
                var id = s.Id;
                _list.Children.Add(SyncUi.Row(s.Kind == "file" ? Ic.Document : Ic.Note, row.Name, detail, SyncUi.Link("Delete", async () =>
                {
                    var error = await SyncService.DeleteSendAsync(id);
                    Toaster.Show(error ?? "Send deleted. The link no longer works.");
                    await LoadAsync();
                }, danger: true)).Also(r => r.Opacity = s.Expired ? 0.6 : 1));
            }
        }
        catch (SyncApiException e)
        {
            _list.Children.Clear();
            _list.Children.Add(SyncUi.Empty(e.Message));
        }
    }
}

// =====================================================================================================================

/// <summary>Emergency access: trusted people who can ask for your vault, and people who trust you.</summary>
public sealed class EmergencyView : UserControl
{
    private readonly StackPanel _root = new();
    private readonly StackPanel _trusted = new(), _trustedBy = new();

    public EmergencyView()
    {
        Content = _root;
        Build();
    }

    private void Build()
    {
        _root.Children.Clear();
        bool ready = SyncService.SignedIn;
        _root.Children.Add(SyncUi.Header(Ic.PersonHeart, "Emergency access", "Let someone you trust get in if something happens to you, after a waiting period you choose.",
            ready ? SyncUi.Primary("Add trusted contact", Ic.Add, Invite) : null));
        if (!ready) { _root.Children.Add(SyncUi.NeedsServer("Emergency access")); return; }
        var a = new StackPanel();
        a.Children.Add(Ui.CardHeader(Ic.PersonHeart, "People you trust"));
        a.Children.Add(Ui.Wrap("They can ask for access. If you don't turn the request down within the waiting period, they can view your vault (or take it over, if you chose that).", muted: true, size: 12.5, lineHeight: 18).Also(t => t.Margin = new Thickness(0, -6, 0, 8)));
        a.Children.Add(_trusted);
        _root.Children.Add(Ui.Card(a).Also(c => c.Margin = new Thickness(0, 0, 0, 16)));
        var b = new StackPanel();
        b.Children.Add(Ui.CardHeader(Ic.People, "People who trust you"));
        b.Children.Add(_trustedBy);
        _root.Children.Add(Ui.Card(b));
        _ = LoadAsync();
    }

    private void Invite()
    {
        var d = new EmergencyInviteDialog();
        if (d.ShowDialog() != true) return;
        _ = Act(SyncService.InviteEmergencyAsync(d.Username, d.Access, d.WaitDays), $"Invited {d.Username}. They need to accept in VaultHawk.");
    }

    private async Task Act(Task<string?> work, string done)
    {
        var error = await work;
        Toaster.Show(error ?? done);
        await LoadAsync();
    }

    private static string StatusText(EmergencyGrant g, bool mine) => g.Status switch
    {
        "invited" => mine ? "Invited, waiting for them to accept" : "Invited you",
        "accepted" => "Accepted, finishing setup (happens when the vault owner's VaultHawk syncs)",
        "confirmed" => "Ready. No request.",
        "requested" when g.Available => "Access granted (the waiting period is over)",
        "requested" => $"Requested access {SyncUi.Ago(g.RequestedAt ?? g.CreatedAt)}; granted {(g.AvailableAt is DateTime at ? SyncUi.Until(at) : "after the wait")} unless turned down",
        "approved" => "Access granted",
        _ => g.Status,
    };

    public async Task LoadAsync()
    {
        _trusted.Children.Clear();
        _trustedBy.Children.Clear();
        try
        {
            var list = await SyncService.EmergencyAsync();
            if (list.Trusted.Count == 0) _trusted.Children.Add(SyncUi.Empty("No one yet. Add a trusted contact who has an account on your VaultHawk Server."));
            foreach (var g in list.Trusted)
            {
                var id = g.Id;
                var right = new List<UIElement>();
                if (g.Status == "requested" && !g.Available)
                {
                    right.Add(SyncUi.Link("Approve now", () => _ = Act(SyncService.EmergencyActionAsync(id, "approve"), $"{g.Grantee} can open your vault now.")));
                    right.Add(SyncUi.Link("Turn down", () => _ = Act(SyncService.EmergencyActionAsync(id, "reject"), "Request turned down."), danger: true));
                }
                else if (g.Status is "requested" or "approved")
                    right.Add(SyncUi.Link("End access", () => _ = Act(SyncService.EmergencyActionAsync(id, "reject"), $"{g.Grantee} no longer has access."), danger: true));
                right.Add(SyncUi.Link("Remove", () =>
                {
                    if (Prompts.Confirm($"Remove {g.Grantee}?", "They can't ask for access anymore.", "Remove"))
                        _ = Act(SyncService.EmergencyActionAsync(id, "remove"), $"Removed {g.Grantee}.");
                }, danger: true));
                _trusted.Children.Add(SyncUi.Row(Ic.Person, g.Grantee, $"{(g.Access == "takeover" ? "Take over" : "View only")} · {g.WaitDays}-day wait · {StatusText(g, true)}", right.ToArray()));
            }
            if (list.TrustedBy.Count == 0) _trustedBy.Children.Add(SyncUi.Empty("No one has added you as a trusted contact."));
            foreach (var g in list.TrustedBy)
            {
                var id = g.Id;
                var right = new List<UIElement>();
                if (g.Status == "invited") right.Add(SyncUi.Link("Accept", () => _ = Act(SyncService.EmergencyActionAsync(id, "accept"), $"Accepted. {g.Grantor}'s VaultHawk finishes the setup next time it syncs.")));
                if (g.Status == "confirmed") right.Add(SyncUi.Link("Request access", () =>
                {
                    if (Prompts.Confirm("Request emergency access?", $"{g.Grantor} is told, and can turn it down. If they don't within {g.WaitDays} days, you get access.", "Request", danger: false))
                        _ = Act(SyncService.EmergencyActionAsync(id, "request"), "Requested. You'll get access when the waiting period is over.");
                }));
                if (g.Available)
                {
                    right.Add(SyncUi.Link("Open vault", async () =>
                    {
                        try
                        {
                            var (grantor, items) = await SyncService.OpenEmergencyVaultAsync(id);
                            new EmergencyVaultDialog(grantor, items).ShowDialog();
                        }
                        catch (Exception e) when (e is SyncApiException or System.Security.Cryptography.CryptographicException) { Toaster.Show(e.Message); }
                    }));
                    if (g.Access == "takeover") right.Add(SyncUi.Link("Take over", () =>
                    {
                        var d = new TakeoverDialog(g.Grantor, id);
                        if (d.ShowDialog() == true) Toaster.Show($"{g.Grantor}'s account now uses the new password.");
                    }));
                }
                right.Add(SyncUi.Link("Remove", () => _ = Act(SyncService.EmergencyActionAsync(id, "remove"), "Removed."), danger: true));
                _trustedBy.Children.Add(SyncUi.Row(Ic.PersonHeart, g.Grantor, $"{(g.Access == "takeover" ? "Take over" : "View only")} · {g.WaitDays}-day wait · {StatusText(g, false)}", right.ToArray()));
            }
        }
        catch (SyncApiException e)
        {
            _trusted.Children.Add(SyncUi.Empty(e.Message));
        }
    }
}
