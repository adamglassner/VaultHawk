using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>
/// The Vault page: the items in one category (with live search) on the left and the selected item's details on the
/// right, where items are also added and edited (<see cref="ItemEditor"/>). Revealing, copying (cleared from the
/// clipboard after 30 seconds), favorites, live one-time codes, password history and the Trash work here.
/// </summary>
public sealed class VaultView : UserControl
{
    private readonly TextBox _search;
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _listScroll;
    private readonly ContentControl _detailHost = new() { Focusable = false };
    private readonly TextBlock _countText;
    private readonly HashSet<string> _revealed = [];
    private readonly DispatcherTimer _codeTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private TextBlock? _codeText;
    private TextBlock? _codeSeconds;
    private FrameworkElement? _codeRing;
    private readonly Dictionary<string, Button> _rows = [];

    public string Category { get; }
    public IReadOnlyList<VaultItem> Shown { get; private set; } = [];
    public VaultItem? Selected { get; private set; }
    public SecurityReport Report { get; private set; } = new(Vault.Items);

    /// <summary>The editor, while an item is being added or edited.</summary>
    public ItemEditor? Editor { get; private set; }
    public bool IsEditing => Editor != null;

    /// <summary>The one-time code on screen right now (self-test).</summary>
    public string? CurrentCode => _codeText?.Text.Replace(" ", "");

    /// <summary>How many secret fields are showing in plain text (self-test).</summary>
    public int RevealedCount => _revealed.Count;

    public VaultView(string category, string? selectedId)
    {
        Category = category;
        Focusable = false;

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(370) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ===== Left: list =====
        var left = new DockPanel();
        var leftBg = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = left };
        leftBg.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        leftBg.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");

        var head = new StackPanel { Margin = new Thickness(22, 24, 22, 12) };
        var titleRow = new DockPanel();
        var add = new Button { Style = Ui.S("IconButton"), Content = Ui.Icon(Ic.Add, 15), ToolTip = "New item (Ctrl+N)" };
        System.Windows.Automation.AutomationProperties.SetName(add, "New item");
        add.Click += (_, _) =>
        {
            if (Kinds.ByKey(Category) is { } kind) BeginNew(kind.Kind);
            else KindMenu(add);
        };
        DockPanel.SetDock(add, Dock.Right);
        titleRow.Children.Add(add);
        var sort = new Button { Style = Ui.S("IconButton"), Content = Ui.Icon(Ic.Sort, 15), ToolTip = "Sort and filter by folder", Margin = new Thickness(0, 0, 6, 0) };
        System.Windows.Automation.AutomationProperties.SetName(sort, "Sort");
        sort.Click += (_, _) => SortMenu(sort);
        DockPanel.SetDock(sort, Dock.Right);
        titleRow.Children.Add(sort);
        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock { Text = Kinds.CategoryTitle(category), Style = Ui.S("PageTitle"), FontSize = 23 });
        _countText = Ui.Text("", muted: true, size: 12.5);
        titleStack.Children.Add(_countText);
        titleRow.Children.Add(titleStack);
        head.Children.Add(titleRow);

        var searchGrid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        _search = new TextBox { Padding = new Thickness(34, 7, 10, 7) };
        System.Windows.Automation.AutomationProperties.SetName(_search, "Search the vault");
        var placeholder = Ui.Text("Search names, usernames, websites, tags…", muted: true).Also(t => { t.Margin = new Thickness(36, 0, 0, 0); t.IsHitTestVisible = false; });
        _search.TextChanged += (_, _) =>
        {
            placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Refresh(keepSelection: true);
        };
        _search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _search.Text.Length > 0) { _search.Clear(); e.Handled = true; }
            else if (e.Key is Key.Down or Key.Up) { Move(e.Key == Key.Down ? 1 : -1); e.Handled = true; }
        };
        searchGrid.Children.Add(_search);
        searchGrid.Children.Add(placeholder);
        searchGrid.Children.Add(Ui.Icon(Ic.Search, 14, "Brush.TextMuted").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Left; i.Margin = new Thickness(12, 0, 0, 0); i.IsHitTestVisible = false; }));
        head.Children.Add(searchGrid);
        DockPanel.SetDock(head, Dock.Top);
        left.Children.Add(head);

        _listScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new Thickness(10, 0, 10, 16), Content = _list };
        left.Children.Add(_listScroll);
        root.Children.Add(leftBg.At(0));

        // ===== Right: details =====
        var right = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new Thickness(36, 28, 36, 36),
            Content = new ContentControl { MaxWidth = 820, Content = _detailHost, Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch },
        };
        root.Children.Add(right.At(1));
        Content = root;

        _codeTimer.Tick += (_, _) => UpdateCode();
        Loaded += (_, _) => { if (_codeText != null) _codeTimer.Start(); };
        Unloaded += (_, _) => _codeTimer.Stop();
        Vault.Changed += OnVaultChanged;
        Unloaded += (_, _) => Vault.Changed -= OnVaultChanged;

        Refresh(keepSelection: false, selectId: selectedId);
    }

    private void OnVaultChanged(object? sender, EventArgs e)
    {
        if (IsEditing) return; // the editor refreshes when it closes
        Refresh(keepSelection: true);
    }

    /// <summary>A menu of item kinds; picking one starts a new item of that kind.</summary>
    public void KindMenu(FrameworkElement anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var k in Kinds.All)
        {
            var mi = new MenuItem { Header = Ui.MenuHeader(k.Glyph, k.Name) };
            var kind = k.Kind;
            mi.Click += (_, _) => BeginNew(kind);
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    public void FocusSearch()
    {
        _search.Focus();
        _search.SelectAll();
    }

    public void SetSearch(string text) => _search.Text = text;

    // ----- List -----

    private void Refresh(bool keepSelection, string? selectId = null)
    {
        Report = new SecurityReport(Vault.Items);
        Shown = Vault.Items.Where(i => Kinds.InCategory(i, Category) && i.Matches(_search.Text))
            .Where(i => Folder == null || i.Folder == Folder)
            .ToList();
        Shown = App.Settings.Sort switch
        {
            "used" => Shown.OrderByDescending(i => i.LastUsed).ToList(),
            "edited" => Shown.OrderByDescending(i => i.Modified).ToList(),
            "created" => Shown.OrderByDescending(i => i.Created).ToList(),
            _ => Shown.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
        };
        string where = Folder != null ? $" in {Folder}" : "";
        _countText.Text = _search.Text.Length > 0
            ? $"{Shown.Count} item{(Shown.Count == 1 ? "" : "s")}{where} match"
            : $"{Shown.Count} item{(Shown.Count == 1 ? "" : "s")}{where}";

        _list.Children.Clear();
        _rows.Clear();
        string? group = null;
        foreach (var item in Shown)
        {
            string g = GroupOf(item);
            if (g != group)
            {
                group = g;
                _list.Children.Add(new TextBlock { Text = g, Style = Ui.S("SectionLabel"), Margin = new Thickness(14, 12, 0, 4) });
            }
            var row = ListRow(item);
            _rows[item.Id] = row;
            _list.Children.Add(row);
        }
        if (Shown.Count == 0) _list.Children.Add(EmptyList());

        if (IsEditing) return; // keep the editor open while the list filters
        var want = selectId != null ? Shown.FirstOrDefault(i => i.Id == selectId)
            : keepSelection && Selected != null ? Shown.FirstOrDefault(i => i.Id == Selected.Id)
            : null;
        Select(want ?? Shown.FirstOrDefault(), scroll: selectId != null);
    }

    /// <summary>The folder the list is filtered to (null = every folder).</summary>
    public string? Folder { get; private set; }

    /// <summary>List headings: first letters when sorted by name, otherwise "Today", "This week"…</summary>
    private static string GroupOf(VaultItem item)
    {
        if (App.Settings.Sort == "name")
        {
            char first = item.Title.Length > 0 ? char.ToUpperInvariant(item.Title[0]) : '#';
            return char.IsLetter(first) ? first.ToString() : "#";
        }
        var when = App.Settings.Sort switch { "used" => item.LastUsed, "edited" => item.Modified, _ => item.Created };
        double days = (DateTime.Today - when.Date).TotalDays;
        return days < 1 ? "TODAY" : days < 7 ? "THIS WEEK" : days < 31 ? "THIS MONTH" : days < 365 ? "THIS YEAR" : "OLDER";
    }

    private void SortMenu(FrameworkElement anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Sort(string key, string label)
        {
            var mi = new MenuItem { Header = Ui.MenuHeader(App.Settings.Sort == key ? Ic.Check : Ic.Sort, label) };
            mi.Click += (_, _) => SetSort(key);
            menu.Items.Add(mi);
        }
        Sort("name", "Name (A–Z)");
        Sort("used", "Recently used");
        Sort("edited", "Recently edited");
        Sort("created", "Newest first");
        menu.Items.Add(new Separator());
        var all = new MenuItem { Header = Ui.MenuHeader(Folder == null ? Ic.Check : Ic.Folder, "All folders") };
        all.Click += (_, _) => SetFolder(null);
        menu.Items.Add(all);
        foreach (var f in Vault.Items.Where(i => Kinds.InCategory(i, Category)).Select(i => i.Folder).Distinct().OrderBy(f => f))
        {
            var mi = new MenuItem { Header = Ui.MenuHeader(Folder == f ? Ic.Check : Ic.Folder, f) };
            var target = f;
            mi.Click += (_, _) => SetFolder(target);
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    public void SetSort(string key)
    {
        App.Settings.Sort = key;
        App.Settings.Save();
        Refresh(keepSelection: true);
    }

    public void SetFolder(string? folder)
    {
        Folder = folder;
        Refresh(keepSelection: true);
    }

    private Button ListRow(VaultItem item)
    {
        var grid = new DockPanel();
        grid.Children.Add(Ui.Monogram(item, 36).Also(m => { m.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(m, Dock.Left); }));
        var marks = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (item.Collection != "My vault") marks.Children.Add(Ui.Icon(Ic.Team, 13, "Brush.TextMuted").Also(i => { i.Margin = new Thickness(6, 0, 0, 0); i.ToolTip = $"Shared in {item.Collection}"; }));
        if (item.Favorite) marks.Children.Add(Ui.Icon(Ic.Star, 13, "Brush.Gold", filled: true).Also(i => { i.Margin = new Thickness(6, 0, 0, 0); i.ToolTip = "Favorite"; }));
        if (Report.AtRisk.Contains(item)) marks.Children.Add(Ui.Icon(Ic.Warning, 13, "Brush.Warn", filled: true).Also(i => { i.Margin = new Thickness(6, 0, 0, 0); i.ToolTip = string.Join(" · ", Report.Issues(item)); }));
        DockPanel.SetDock(marks, Dock.Right);
        grid.Children.Add(marks);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(item.Title, size: 14, weight: FontWeights.SemiBold));
        texts.Children.Add(Ui.Text(item.Subtitle, muted: true, size: 12));
        grid.Children.Add(texts);

        var b = new Button { Style = Ui.S("BaseButton"), Content = grid, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 1, 0, 1) };
        System.Windows.Automation.AutomationProperties.SetName(b, item.Title);
        var target = item;
        b.Click += (_, _) => { if (LeaveEditor()) Select(target); };
        b.MouseDoubleClick += (_, _) => { if (Selected == target && !IsEditing) BeginEdit(); };
        return b;
    }

    private FrameworkElement EmptyList()
    {
        var sp = new StackPanel { Margin = new Thickness(20, 50, 20, 0), HorizontalAlignment = HorizontalAlignment.Center };
        bool searching = _search.Text.Length > 0;
        sp.Children.Add(Ui.Icon(searching ? Ic.Search : Kinds.CategoryGlyph(Category), 28, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center));
        sp.Children.Add(Ui.Text(searching ? "No matches" : "Nothing here yet", size: 15, weight: FontWeights.SemiBold).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 10, 0, 4); }));
        sp.Children.Add(Ui.Wrap(searching ? $"Nothing in {Kinds.CategoryTitle(Category).ToLowerInvariant()} matches \"{_search.Text}\"."
            : Category == "favorites" ? "Star an item to keep it here." : "Items you add will show here.", muted: true)
            .Also(t => t.TextAlignment = TextAlignment.Center));
        if (!searching && Category != "favorites")
        {
            var add = new Button { Style = Ui.S("PrimaryButton"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.Icon(Ic.Add, 14).Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
            var kind = Kinds.ByKey(Category);
            row.Children.Add(new TextBlock { Text = kind != null ? $"Add a {kind.Name.ToLowerInvariant()}" : "Add an item" });
            add.Content = row;
            add.Click += (_, _) => { if (kind != null) BeginNew(kind.Kind); else KindMenu(add); };
            sp.Children.Add(add);
        }
        return sp;
    }

    private void Move(int step)
    {
        if (Shown.Count == 0 || !LeaveEditor()) return;
        int i = Selected == null ? -1 : Shown.ToList().IndexOf(Selected);
        Select(Shown[Math.Clamp(i + step, 0, Shown.Count - 1)], scroll: true);
    }

    public void Select(VaultItem? item, bool scroll = false)
    {
        Editor = null;
        Selected = item;
        _revealed.Clear();
        foreach (var (id, row) in _rows)
        {
            if (id == item?.Id) row.SetResourceReference(BackgroundProperty, "Brush.RowSelected");
            else row.ClearValue(BackgroundProperty);
        }
        if (scroll && item != null && _rows.TryGetValue(item.Id, out var r)) r.BringIntoView();
        MainWindow.Instance?.Remember(Category, item?.Id);
        ShowDetail();
    }

    // ----- Details -----

    private void ShowDetail()
    {
        _codeText = _codeSeconds = null;
        _codeRing = null;
        _codeTimer.Stop();
        if (Editor != null)
        {
            _detailHost.Content = Editor;
            return;
        }
        if (Selected is not VaultItem item)
        {
            _detailHost.Content = NoSelection();
            return;
        }

        var sp = new StackPanel();
        sp.Children.Add(Header(item));

        var fields = new StackPanel();
        if (item.Kind == ItemKind.Login)
        {
            if (item.Username != null) fields.Children.Add(FieldRow(new Field("Username", item.Username), item));
            if (item.Password != null) fields.Children.Add(PasswordRow(item));
            if (item.TotpSecret != null) fields.Children.Add(CodeRow(item));
            if (item.HasPasskey) fields.Children.Add(PasskeyRow(item));
            if (item.Website != null) fields.Children.Add(WebsiteRow(item.Website));
        }
        foreach (var f in item.Fields) fields.Children.Add(f.Label == "Password" ? PasswordRow(item, f) : FieldRow(f, item));
        RemoveFirstBorder(fields);
        sp.Children.Add(Ui.Card(fields, new Thickness(22, 6, 22, 6)).Also(c => c.Margin = new Thickness(0, 0, 0, 16)));

        if (item.Notes.Length > 0)
        {
            var notes = new StackPanel();
            notes.Children.Add(new TextBlock { Text = "NOTES", Style = Ui.S("SectionLabel") });
            notes.Children.Add(Ui.Wrap(item.Notes, lineHeight: 21));
            sp.Children.Add(Ui.Card(notes).Also(c => c.Margin = new Thickness(0, 0, 0, 16)));
        }

        sp.Children.Add(Details(item));
        _detailHost.Content = sp;
        if (_codeText != null) { UpdateCode(); if (IsLoaded) _codeTimer.Start(); }
    }

    private static void RemoveFirstBorder(StackPanel rows)
    {
        if (rows.Children.Count > 0 && rows.Children[0] is Border b) b.BorderThickness = new Thickness(0);
    }

    private FrameworkElement NoSelection()
    {
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 120, 0, 0) };
        sp.Children.Add(Ui.Icon(Ic.ShieldKeyhole, 40, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center));
        sp.Children.Add(Ui.Text("Pick an item to see its details", size: 16, weight: FontWeights.SemiBold).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 14, 0, 4); }));
        sp.Children.Add(Ui.Text("Usernames, passwords, one-time codes and notes show here.", muted: true).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
        return sp;
    }

    private FrameworkElement Header(VaultItem item)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        var fav = new Button { Style = Ui.S("IconButton"), ToolTip = item.Favorite ? "Remove from favorites" : "Add to favorites", Margin = new Thickness(0, 0, 8, 0) };
        fav.Content = Ui.Icon(Ic.Star, 16, item.Favorite ? "Brush.Gold" : "Brush.TextMuted", filled: item.Favorite);
        System.Windows.Automation.AutomationProperties.SetName(fav, "Favorite");
        fav.Click += (_, _) =>
        {
            Vault.ToggleFavorite(item);
            Toaster.Show(item.Favorite ? $"{item.Title} added to favorites." : $"{item.Title} removed from favorites.");
        };
        actions.Children.Add(fav);
        var edit = new Button { Style = Ui.S("GhostButton"), Margin = new Thickness(0, 0, 8, 0), ToolTip = "Edit (Ctrl+E)" };
        var editRow = new StackPanel { Orientation = Orientation.Horizontal };
        editRow.Children.Add(Ui.Icon(Ic.Pencil, 14).Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        editRow.Children.Add(new TextBlock { Text = "Edit" });
        edit.Content = editRow;
        edit.Click += (_, _) => BeginEdit();
        actions.Children.Add(edit);
        var more = new Button { Style = Ui.S("IconButton"), ToolTip = "More", Content = Ui.Icon(Ic.More, 16) };
        System.Windows.Automation.AutomationProperties.SetName(more, "More");
        more.Click += (_, _) => MoreMenu(more, item);
        actions.Children.Add(more);
        DockPanel.SetDock(actions, Dock.Right);
        dock.Children.Add(actions);

        dock.Children.Add(Ui.Monogram(item, 60).Also(m => { m.Margin = new Thickness(0, 0, 18, 0); DockPanel.SetDock(m, Dock.Left); }));
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = item.Title, Style = Ui.S("PageTitle"), FontSize = 26, TextTrimming = TextTrimming.CharacterEllipsis });
        var chips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        chips.Children.Add(Ui.Chip(item.KindInfo.Name, item.KindInfo.Glyph).Also(c => c.Margin = new Thickness(0, 0, 6, 0)));
        chips.Children.Add(Ui.Chip(item.Folder, Ic.Folder).Also(c => c.Margin = new Thickness(0, 0, 6, 0)));
        chips.Children.Add(Ui.Chip(item.Collection, item.Collection == "My vault" ? Ic.Person : Ic.Team).Also(c => c.Margin = new Thickness(0, 0, 6, 0)));
        texts.Children.Add(chips);
        dock.Children.Add(texts);
        return dock;
    }

    private void MoreMenu(Button anchor, VaultItem item)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string glyph, string header, Action click)
        {
            var mi = new MenuItem { Header = Ui.MenuHeader(glyph, header) };
            mi.Click += (_, _) => click();
            menu.Items.Add(mi);
        }
        Add(Ic.Pencil, "Edit", BeginEdit);
        Add(Ic.Copy, "Duplicate", () => Duplicate(item));
        Add(Ic.Folder, "Move to folder…", () => MoveToFolder(item));
        if (item.Kind == ItemKind.Login) Add(Ic.Keyboard, "Auto-type into the last window", () => AutoType.TypeIntoPreviousWindow(item));
        if (item.Secret != null || item.PasswordHistory.Count > 0)
            Add(Ic.History, $"Password history ({item.PasswordHistory.Count})", () => new PasswordHistoryDialog(item).ShowDialog());
        Add(Ic.Team, "Share…", () => ShareItem(item));
        Add(Ic.SendClock, "Secure send…", () => SendItem(item));
        menu.Items.Add(new Separator());
        Add(Ic.Delete, "Move to Trash", () => TrashSelected());
        menu.IsOpen = true;
    }

    /// <summary>Moves an item into a shared collection (or back to your own vault).</summary>
    private void ShareItem(VaultItem item)
    {
        if (!SyncService.SignedIn)
        {
            Toaster.Show("Sharing works through VaultHawk Server. Set it up in Devices & sync.");
            MainWindow.Instance?.GoTo("devices");
            return;
        }
        if (!SyncService.CanEdit(item)) { Toaster.Show($"You can only view items in {item.Collection}."); return; }
        var d = new ShareItemDialog(item);
        if (d.ShowDialog() != true || d.ShareId == item.ShareId) return;
        SyncService.MoveToShare(item, d.ShareId);
        Toaster.Show(d.ShareId == null ? $"{item.Title} is back in your own vault." : $"{item.Title} is now shared in {SyncService.Share(d.ShareId)?.Name}.");
    }

    /// <summary>Starts a secure send with this item's main secret.</summary>
    private static void SendItem(VaultItem item)
    {
        if (!SyncService.SignedIn)
        {
            Toaster.Show("Secure send works through VaultHawk Server. Set it up in Devices & sync.");
            MainWindow.Instance?.GoTo("devices");
            return;
        }
        var lines = new List<string>();
        if (!string.IsNullOrEmpty(item.Website)) lines.Add($"Website: {item.Website}");
        if (!string.IsNullOrEmpty(item.Username)) lines.Add($"Username: {item.Username}");
        if (!string.IsNullOrEmpty(item.Password)) lines.Add($"Password: {item.Password}");
        lines.AddRange(item.Fields.Where(f => f.Value.Length > 0).Select(f => $"{f.Label}: {f.Value}"));
        string text = string.Join(Environment.NewLine, lines);
        if (item.Notes.Length > 0) text += (text.Length > 0 ? Environment.NewLine + Environment.NewLine : "") + item.Notes;
        SendsView.NewSend(item.Title, text);
    }

    // ----- Adding, editing, deleting -----

    /// <summary>Opens the editor on the selected item.</summary>
    public void BeginEdit()
    {
        if (Selected == null || IsEditing) return;
        if (!SyncService.CanEdit(Selected)) { Toaster.Show($"You can only view items in {Selected.Collection}."); return; }
        Editor = new ItemEditor(Selected, isNew: false, EditorSaved, EditorClosed);
        ShowDetail();
    }

    /// <summary>Opens the editor on a new, empty item of a kind.</summary>
    public void BeginNew(ItemKind kind, string? password = null)
    {
        if (!LeaveEditor()) return;
        var item = new VaultItem
        {
            Kind = kind,
            Title = "",
            Fields = Kinds.Template(kind),
            Folder = Selected?.Folder ?? "Personal",
            Favorite = Category == "favorites",
        };
        item.Color = Kinds.Palette[Random.Shared.Next(Kinds.Palette.Length)];
        if (password != null) item.Password = password;
        Editor = new ItemEditor(item, isNew: true, EditorSaved, EditorClosed);
        foreach (var row in _rows.Values) row.ClearValue(BackgroundProperty);
        ShowDetail();
    }

    private void EditorSaved(VaultItem item)
    {
        bool isNew = Editor?.IsNew == true;
        Editor = null;
        Vault.Upsert(item);
        if (_search.Text.Length > 0 && !item.Matches(_search.Text)) _search.Text = "";
        Refresh(keepSelection: false, selectId: Kinds.InCategory(item, Category) ? item.Id : null);
        if (!Kinds.InCategory(item, Category)) MainWindow.Instance?.OpenItem(item);
        Toaster.Show(isNew ? $"{item.Title} added to your vault." : $"{item.Title} saved.");
    }

    private void EditorClosed()
    {
        Editor = null;
        Refresh(keepSelection: true);
    }

    /// <summary>Before leaving the editor: asks whether to throw away unsaved changes. True when it's OK to go on.</summary>
    public bool LeaveEditor()
    {
        if (Editor == null) return true;
        if (Editor.IsDirty && !Prompts.Confirm("Discard changes?", "You have changes that aren't saved. Leave without saving them?", "Discard")) return false;
        Editor = null;
        return true;
    }

    private void MoveToFolder(VaultItem item)
    {
        var dlg = new MoveFolderDialog(item);
        if (dlg.ShowDialog() == true && dlg.Folder is { } folder) MoveTo(item, folder);
    }

    /// <summary>Moves an item to a folder (new folders are made by typing a new name).</summary>
    public void MoveTo(VaultItem item, string folder)
    {
        folder = folder.Trim();
        if (folder.Length == 0 || folder == item.Folder) return;
        var copy = item.Clone();
        copy.Folder = folder;
        copy.Modified = DateTime.Now;
        Vault.Upsert(copy);
        if (Folder != null && Folder != folder) Folder = null;
        Refresh(keepSelection: false, selectId: copy.Id);
        Toaster.Show($"{item.Title} moved to {folder}.");
    }

    private void Duplicate(VaultItem item)
    {
        var copy = item.Clone();
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Title = item.Title + " (copy)";
        copy.Favorite = false;
        copy.PasswordHistory = [];
        copy.Created = copy.Modified = copy.LastUsed = DateTime.Now;
        Vault.Upsert(copy);
        Refresh(keepSelection: false, selectId: copy.Id);
        Toaster.Show($"Made a copy of {item.Title}.");
    }

    /// <summary>Moves the selected item to the Trash (asks first, unless <paramref name="confirm"/> is false).</summary>
    public void TrashSelected(bool confirm = true)
    {
        if (Selected is not VaultItem item) return;
        if (!SyncService.CanEdit(item)) { Toaster.Show($"You can only view items in {item.Collection}."); return; }
        if (confirm && !Prompts.Confirm("Move to Trash?", $"\"{item.Title}\" will move to the Trash. You can restore it from there for {Vault.TrashDays} days.", "Move to Trash")) return;
        int index = Shown.ToList().IndexOf(item);
        Vault.Trash(item);
        var next = Shown.Count == 0 ? null : Shown[Math.Clamp(index, 0, Shown.Count - 1)];
        Select(next);
        Toaster.Show($"{item.Title} moved to the Trash.");
    }

    // Field rows: label above the value, actions on the right.
    private Border Row(string label, UIElement value, params UIElement[] actions)
    {
        var dock = new DockPanel();
        var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var a in actions) acts.Children.Add(a);
        DockPanel.SetDock(acts, Dock.Right);
        dock.Children.Add(acts);
        var sp = new StackPanel();
        sp.Children.Add(Ui.Text(label, muted: true, size: 12));
        sp.Children.Add(value);
        dock.Children.Add(sp);
        var b = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 13, 0, 13), Child = dock };
        b.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        return b;
    }

    private static TextBlock ValueText(string text, bool mono)
    {
        var t = Ui.Wrap(text, size: mono ? 14 : 14.5);
        t.Margin = new Thickness(0, 3, 0, 0);
        if (mono) t.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        return t;
    }

    private static Button ActionButton(string glyph, string tooltip, Action click)
    {
        var b = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(8), MinHeight = 34, MinWidth = 34, ToolTip = tooltip, Margin = new Thickness(4, 0, 0, 0) };
        b.Content = Ui.Icon(glyph, 16, "Brush.TextMuted");
        System.Windows.Automation.AutomationProperties.SetName(b, tooltip);
        b.Click += (_, _) => click();
        return b;
    }

    private static string Mask(string value) => new('•', Math.Clamp(value.Length, 8, 16));

    private Border FieldRow(Field f, VaultItem item)
    {
        if (!f.Secret)
            return Row(f.Label, ValueText(f.Value, f.Monospace), ActionButton(Ic.Copy, $"Copy {f.Label.ToLowerInvariant()}", () => { SecureClipboard.Copy(f.Value, f.Label, secret: false); Vault.Touch(item); }));

        string key = item.Id + "/" + f.Label;
        bool shown = _revealed.Contains(key);
        var value = ValueText(shown ? f.Value : Mask(f.Value), f.Monospace || !shown);
        return Row(f.Label, value,
            ActionButton(shown ? Ic.EyeOff : Ic.Eye, shown ? "Hide" : "Show", () => ToggleReveal(f.Label)),
            ActionButton(Ic.Copy, $"Copy {f.Label.ToLowerInvariant()}", () => { SecureClipboard.Copy(f.Value, f.Label); Vault.Touch(item); }));
    }

    private Border PasswordRow(VaultItem item, Field? field = null)
    {
        string label = field?.Label ?? "Password";
        string password = field?.Value ?? item.Password!;
        string key = item.Id + "/" + label;
        bool shown = _revealed.Contains(key);

        var value = new StackPanel();
        value.Children.Add(ValueText(shown ? password : Mask(password), mono: true).Also(t => { if (shown) t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Code"); }));
        var strength = PasswordStrength.Rate(password);
        var meter = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        meter.Children.Add(Ui.StrengthMeter(strength, 120).Also(m => { m.Margin = new Thickness(0, 0, 10, 0); ((FrameworkElement)m).ToolTip = $"About {strength.Bits:0} bits · cracked in {strength.CrackTime} by a fast offline attack"; }));
        foreach (var issue in Report.Issues(item).Where(i => i != "Weak" && i != "No two-step sign-in"))
            meter.Children.Add(Ui.Badge(issue, "Brush.Warn", "Brush.WarnSoft", Ic.Warning).Also(b => b.Margin = new Thickness(0, 0, 6, 0)));
        value.Children.Add(meter);

        return Row(label, value,
            ActionButton(shown ? Ic.EyeOff : Ic.Eye, shown ? "Hide" : "Show", () => ToggleReveal(label)),
            ActionButton(Ic.Refresh, "Generate a new password", () => MainWindow.Instance?.GoTo("generator")),
            ActionButton(Ic.Copy, "Copy password (Ctrl+Shift+C)", () => { SecureClipboard.Copy(password, label); Vault.Touch(item); }));
    }

    private Border CodeRow(VaultItem item)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        _codeText = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Cascadia Mono, Consolas"), VerticalAlignment = VerticalAlignment.Center };
        _codeText.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Code");
        line.Children.Add(_codeText);

        var ringGrid = new Grid { Width = 28, Height = 28, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var track = new System.Windows.Shapes.Ellipse { StrokeThickness = 3 };
        track.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Brush.Track");
        ringGrid.Children.Add(track);
        var arc = new System.Windows.Shapes.Path { StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        arc.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Brush.Gold");
        ringGrid.Children.Add(arc);
        _codeRing = arc;
        _codeSeconds = new TextBlock { FontSize = 10, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _codeSeconds.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
        ringGrid.Children.Add(_codeSeconds);
        line.Children.Add(ringGrid);

        return Row("One-time code", line,
            ActionButton(Ic.Copy, "Copy one-time code (Ctrl+Shift+O)", () => { SecureClipboard.Copy(Totp.Now(item.TotpSecret!), "One-time code"); Vault.Touch(item); }));
    }

    private void UpdateCode()
    {
        if (_codeText == null || Selected?.TotpSecret == null) return;
        try { _codeText.Text = Totp.Pretty(Totp.Now(Selected.TotpSecret)); }
        catch { _codeText.Text = "Invalid secret"; return; }
        int left = Totp.SecondsLeft;
        if (_codeSeconds != null) _codeSeconds.Text = left.ToString();
        if (_codeRing is System.Windows.Shapes.Path arc)
        {
            arc.Data = Arc(14, 14, 12.5, left / (double)Totp.Period);
            arc.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, left <= 5 ? "Brush.Danger" : "Brush.Gold");
        }
    }

    /// <summary>A clockwise arc from 12 o'clock covering <paramref name="fraction"/> of the circle.</summary>
    private static Geometry Arc(double cx, double cy, double r, double fraction)
    {
        fraction = Math.Clamp(fraction, 0.001, 0.999);
        double angle = fraction * 2 * Math.PI;
        var start = new Point(cx, cy - r);
        var end = new Point(cx + r * Math.Sin(angle), cy - r * Math.Cos(angle));
        var fig = new PathFigure { StartPoint = start, IsClosed = false };
        fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true));
        return new PathGeometry(new[] { fig });
    }

    private Border PasskeyRow(VaultItem item)
    {
        var value = new StackPanel { Margin = new Thickness(0, 5, 0, 0) };
        if (item.Passkeys.Count == 0)
        {
            value.Children.Add(Ui.Badge("Passkey", "Brush.Positive", "Brush.PositiveSoft", Ic.Fingerprint));
            return Row("Passkey", value);
        }
        foreach (var pk in item.Passkeys)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            line.Children.Add(Ui.Badge("Passkey", "Brush.Positive", "Brush.PositiveSoft", Ic.Fingerprint));
            line.Children.Add(Ui.Text($"{pk.RpId} · {pk.UserName}" + (pk.LastUsed is DateTime d ? $" · used {When.Ago(d).ToLowerInvariant()}" : ""), muted: true, size: 12.5).Also(t => { t.Margin = new Thickness(10, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; }));
            value.Children.Add(line);
        }
        var info = ActionButton(Ic.Info, "About passkeys", () => Prompts.Info("Passkeys",
            "A passkey signs you in to this site without a password. VaultHawk keeps the private key in your encrypted vault; the site only has the public key, so there's nothing to phish or leak.\n\nWhen the site asks for a passkey, the VaultHawk browser extension offers this one while VaultHawk is unlocked. Manage passkeys on the Passkeys page.", Ic.Fingerprint));
        return Row(item.Passkeys.Count == 1 ? "Passkey" : "Passkeys", value, info);
    }

    private Border WebsiteRow(string url)
    {
        var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;
        var link = Ui.Text(url, size: 14.5, brushKey: "Brush.Accent").Also(t => t.Margin = new Thickness(0, 3, 0, 0));
        return Row("Website", link,
            ActionButton(Ic.Open, $"Open {host}", () => { if (Selected != null) Vault.Touch(Selected); Web.Open(url); }),
            ActionButton(Ic.Copy, "Copy website", () => SecureClipboard.Copy(url, "Website", secret: false)));
    }

    private FrameworkElement Details(VaultItem item)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        void Cell(int col, int row, string label, string value)
        {
            while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var sp = new StackPanel { Margin = new Thickness(0, 0, 16, 12) };
            sp.Children.Add(Ui.Text(label, muted: true, size: 12));
            sp.Children.Add(Ui.Text(value, size: 13.5).Also(t => t.Margin = new Thickness(0, 2, 0, 0)));
            grid.Children.Add(sp.At(col, row));
        }
        Cell(0, 0, "Last edited", When.Full(item.Modified));
        Cell(1, 0, "Created", When.Full(item.Created));
        Cell(0, 1, "Last used", When.Ago(item.LastUsed));
        Cell(1, 1, "Password changed", item.PasswordChanged is DateTime d ? When.Ago(d) : "—");

        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "DETAILS", Style = Ui.S("SectionLabel") });
        if (item.Tags.Length > 0)
        {
            var tags = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
            foreach (var t in item.Tags) tags.Children.Add(Ui.Chip(t, Ic.Tag).Also(c => c.Margin = new Thickness(0, 0, 6, 6)));
            sp.Children.Add(tags);
        }
        sp.Children.Add(grid);
        return Ui.Card(sp);
    }

    // ----- Actions used by shortcuts and the self-test -----

    public void ToggleReveal(string label)
    {
        if (Selected == null) return;
        string key = Selected.Id + "/" + label;
        if (!_revealed.Remove(key)) _revealed.Add(key);
        ShowDetail();
    }

    /// <summary>Ctrl+Shift+U copies the username, Ctrl+Shift+C the password and Ctrl+Shift+O the one-time code.</summary>
    public bool HandleCopyShortcut(Key key)
    {
        if (Selected is not VaultItem item || IsEditing) return false;
        Vault.Touch(item);
        switch (key)
        {
            case Key.U when item.Username != null: SecureClipboard.Copy(item.Username, "Username", secret: false); return true;
            case Key.C when item.Secret != null: SecureClipboard.Copy(item.Secret, "Password"); return true;
            case Key.O when item.TotpSecret != null: SecureClipboard.Copy(Totp.Now(item.TotpSecret), "One-time code"); return true;
            default: return false;
        }
    }
}
