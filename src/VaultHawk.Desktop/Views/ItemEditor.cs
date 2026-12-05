using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>
/// Adds or edits an item, in the Vault page's details pane. Works on a copy of the item; Save swaps it into the vault
/// (which saves the encrypted file), Cancel throws it away. Changing a password keeps the old one in the item's
/// password history.
/// </summary>
public sealed class ItemEditor : UserControl
{
    private readonly VaultItem _original;
    private readonly VaultItem _draft;
    private readonly Action<VaultItem> _saved;
    private readonly Action _cancelled;

    internal readonly TextBox TitleBox;
    internal TextBox? UsernameBox, WebsiteBox, TotpBox;
    internal SecretBox? PasswordBox;
    internal readonly ComboBox FolderBox;
    internal readonly TextBox TagsBox;
    internal readonly TextBox NotesBox;
    internal readonly CheckBox FavoriteBox;
    private readonly StackPanel _fieldRows = new();
    private readonly List<FieldRow> _fields = [];
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Border _errorBar;
    private readonly Border _monogram = new();
    private string _color;

    public bool IsNew { get; }

    /// <summary>True once anything has been typed or changed.</summary>
    public bool IsDirty { get; private set; }

    public ItemEditor(VaultItem item, bool isNew, Action<VaultItem> saved, Action cancelled)
    {
        _original = item;
        _draft = item.Clone();
        _color = item.Color;
        IsNew = isNew;
        _saved = saved;
        _cancelled = cancelled;

        var sp = new StackPanel();

        // ----- Header: tile, title, Cancel / Save -----
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        var cancel = new Button { Style = Ui.S("GhostButton"), Content = "Cancel", Margin = new Thickness(0, 0, 8, 0), ToolTip = "Cancel (Esc)" };
        cancel.Click += (_, _) => Cancel();
        var save = new Button { Style = Ui.S("PrimaryButton"), ToolTip = "Save (Ctrl+S)" };
        var saveRow = new StackPanel { Orientation = Orientation.Horizontal };
        saveRow.Children.Add(Ui.Icon(Ic.Save, 14).Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        saveRow.Children.Add(new TextBlock { Text = isNew ? "Add to vault" : "Save" });
        save.Content = saveRow;
        save.Click += (_, _) => Save();
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);

        _monogram.Margin = new Thickness(0, 0, 16, 0);
        DockPanel.SetDock(_monogram, Dock.Left);
        header.Children.Add(_monogram);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Ui.Text(isNew ? $"New {item.KindInfo.Name.ToLowerInvariant()}" : $"Editing {item.KindInfo.Name.ToLowerInvariant()}", muted: true, size: 12.5));
        TitleBox = new TextBox { Text = item.Title, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0), MaxLength = 120 };
        System.Windows.Automation.AutomationProperties.SetName(TitleBox, "Name");
        TitleBox.TextChanged += (_, _) => { Dirty(); UpdateMonogram(); };
        titles.Children.Add(TitleBox);
        header.Children.Add(titles);
        sp.Children.Add(header);

        _errorBar = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 14), Visibility = Visibility.Collapsed };
        _errorBar.SetResourceReference(Border.BackgroundProperty, "Brush.DangerSoft");
        var errRow = new DockPanel();
        errRow.Children.Add(Ui.Icon(Ic.Warning, 14, "Brush.Danger", filled: true).Also(i => { i.Margin = new Thickness(0, 1, 10, 0); i.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(i, Dock.Left); }));
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        errRow.Children.Add(_error);
        _errorBar.Child = errRow;
        sp.Children.Add(_errorBar);

        // ----- Login fields -----
        var main = new StackPanel();
        if (item.Kind == ItemKind.Login)
        {
            UsernameBox = Box(item.Username);
            main.Children.Add(Labeled("Username or email", UsernameBox));
            PasswordBox = new SecretBox(item.Password ?? "", withGenerator: true);
            PasswordBox.Changed += Dirty;
            main.Children.Add(Labeled("Password", PasswordBox));
            WebsiteBox = Box(item.Website, placeholder: "https://");
            main.Children.Add(Labeled("Website", WebsiteBox));
            TotpBox = Box(item.TotpSecret, mono: true);
            main.Children.Add(Labeled("One-time code setup key", TotpBox, "Optional. Paste the setup key or otpauth:// link a site shows when you turn on two-step sign-in."));
        }

        // ----- Other fields (every kind, plus custom fields) -----
        foreach (var f in item.Fields) AddFieldRow(f);
        main.Children.Add(_fieldRows);
        var addField = new Button { Style = Ui.S("GhostButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        var addRow = new StackPanel { Orientation = Orientation.Horizontal };
        addRow.Children.Add(Ui.Icon(Ic.Add, 13).Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        addRow.Children.Add(new TextBlock { Text = "Add a field" });
        addField.Content = addRow;
        addField.Click += (_, _) =>
        {
            var row = AddFieldRow(new Field("", ""));
            Dirty();
            row.LabelBox.Focus();
        };
        main.Children.Add(addField);
        sp.Children.Add(Ui.Card(main).Also(c => c.Margin = new Thickness(0, 0, 0, 16)));

        // ----- Organize -----
        var org = new StackPanel();
        org.Children.Add(new TextBlock { Text = "ORGANIZE", Style = Ui.S("SectionLabel") });
        var orgGrid = new Grid();
        orgGrid.ColumnDefinitions.Add(new ColumnDefinition());
        orgGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        orgGrid.ColumnDefinitions.Add(new ColumnDefinition());
        FolderBox = new ComboBox { IsEditable = true, Text = item.Folder };
        foreach (var f in Vault.Folders.Append("Personal").Distinct().OrderBy(f => f)) FolderBox.Items.Add(f);
        FolderBox.Text = item.Folder;
        FolderBox.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Dirty()));
        FolderBox.SelectionChanged += (_, _) => Dirty();
        System.Windows.Automation.AutomationProperties.SetName(FolderBox, "Folder");
        orgGrid.Children.Add(Labeled("Folder", FolderBox).At(0));
        TagsBox = Box(string.Join(", ", item.Tags));
        orgGrid.Children.Add(Labeled("Tags", TagsBox, "Separate tags with commas.").At(2));
        org.Children.Add(orgGrid);

        org.Children.Add(Ui.Text("Color", size: 13, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 4, 0, 6)));
        var swatches = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var hex in Kinds.Palette)
        {
            var b = new Button { Style = Ui.S("BaseButton"), Width = 30, Height = 30, MinHeight = 30, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 0), ToolTip = hex };
            b.Content = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(7), Background = Ui.Hex(hex) };
            System.Windows.Automation.AutomationProperties.SetName(b, "Color " + hex);
            var h = hex;
            b.Click += (_, _) => { _color = h; Dirty(); UpdateMonogram(); };
            swatches.Children.Add(b);
        }
        org.Children.Add(swatches);
        FavoriteBox = new CheckBox { Content = "Favorite (show on Home and in Favorites)", IsChecked = item.Favorite };
        FavoriteBox.Checked += (_, _) => Dirty();
        FavoriteBox.Unchecked += (_, _) => Dirty();
        org.Children.Add(FavoriteBox);
        sp.Children.Add(Ui.Card(org).Also(c => c.Margin = new Thickness(0, 0, 0, 16)));

        // ----- Notes -----
        var notes = new StackPanel();
        notes.Children.Add(new TextBlock { Text = "NOTES", Style = Ui.S("SectionLabel") });
        NotesBox = new TextBox { Text = item.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, VerticalContentAlignment = VerticalAlignment.Top };
        System.Windows.Automation.AutomationProperties.SetName(NotesBox, "Notes");
        NotesBox.TextChanged += (_, _) => Dirty();
        notes.Children.Add(NotesBox);
        notes.Children.Add(Ui.Text("Notes are encrypted with the rest of the item.", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        sp.Children.Add(Ui.Card(notes));

        Content = sp;
        UpdateMonogram();
        IsDirty = false;
        Loaded += (_, _) => { TitleBox.Focus(); if (isNew) TitleBox.SelectAll(); else TitleBox.CaretIndex = TitleBox.Text.Length; };
    }

    private void Dirty() => IsDirty = true;

    private void UpdateMonogram()
    {
        var preview = new VaultItem { Kind = _draft.Kind, Title = TitleBox?.Text.Length > 0 ? TitleBox.Text : "?", Color = _color };
        _monogram.Child = Ui.Monogram(preview, 56);
    }

    private TextBox Box(string? text, bool mono = false, string? placeholder = null)
    {
        var t = new TextBox { Text = text ?? "" };
        if (mono) t.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        if (placeholder != null && t.Text.Length == 0) t.ToolTip = placeholder;
        t.TextChanged += (_, _) => Dirty();
        return t;
    }

    private static FrameworkElement Labeled(string label, UIElement input, string? hint = null)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        sp.Children.Add(Ui.Text(label, size: 13, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 0, 0, 6)));
        sp.Children.Add(input);
        if (input is FrameworkElement fe && fe.GetValue(System.Windows.Automation.AutomationProperties.NameProperty) is null or "")
            System.Windows.Automation.AutomationProperties.SetName(fe, label);
        if (hint != null) sp.Children.Add(Ui.Wrap(hint, muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 5, 0, 0)));
        return sp;
    }

    // ----- Field rows -----

    /// <summary>One editable field: its label, its value, whether it's secret, and remove.</summary>
    internal sealed class FieldRow
    {
        public required TextBox LabelBox;
        public required TextBox? ValueBox;
        public required SecretBox? SecretValue;
        public bool Secret;
        public bool Monospace;
        public required FrameworkElement Element;

        public string Value => SecretValue?.Value ?? ValueBox?.Text ?? "";
    }

    internal IReadOnlyList<FieldRow> FieldRows => _fields;

    private FieldRow AddFieldRow(Field f)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBox { Text = f.Label, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Field name" };
        System.Windows.Automation.AutomationProperties.SetName(label, "Field name");
        label.TextChanged += (_, _) => Dirty();
        grid.Children.Add(label.At(0));

        FieldRow row = null!;
        var valueHost = new ContentControl { Focusable = false };
        grid.Children.Add(valueHost.At(2));

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, 0, 0, 0) };
        var secretToggle = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(8), MinHeight = 34, MinWidth = 34 };
        var remove = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(8), MinHeight = 34, MinWidth = 34, ToolTip = "Remove this field", Content = Ui.Icon(Ic.Dismiss, 12, "Brush.TextMuted") };
        System.Windows.Automation.AutomationProperties.SetName(remove, "Remove field");
        actions.Children.Add(secretToggle);
        actions.Children.Add(remove);
        grid.Children.Add(actions.At(3));

        void BuildValue(string value)
        {
            if (row.Secret && !f.Multiline)
            {
                row.SecretValue = new SecretBox(value, withGenerator: row.LabelBox.Text is "Password");
                row.SecretValue.Changed += Dirty;
                row.ValueBox = null;
                valueHost.Content = row.SecretValue;
            }
            else
            {
                var box = new TextBox { Text = value };
                bool multi = f.Multiline || value.Contains('\n');
                if (multi) { box.AcceptsReturn = true; box.TextWrapping = TextWrapping.Wrap; box.MinHeight = 76; box.VerticalContentAlignment = VerticalAlignment.Top; }
                if (row.Monospace || multi) box.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                box.TextChanged += (_, _) => Dirty();
                System.Windows.Automation.AutomationProperties.SetName(box, string.IsNullOrEmpty(f.Label) ? "Field value" : f.Label);
                row.ValueBox = box;
                row.SecretValue = null;
                valueHost.Content = box;
            }
            secretToggle.Content = Ui.Icon(row.Secret ? Ic.Lock : Ic.Unlock, 14, row.Secret ? "Brush.Accent" : "Brush.TextMuted");
            secretToggle.ToolTip = row.Secret ? "Secret: hidden until shown. Click to make it a normal field." : "Normal field. Click to make it secret (hidden until shown).";
            System.Windows.Automation.AutomationProperties.SetName(secretToggle, row.Secret ? "Make normal" : "Make secret");
        }

        row = new FieldRow { LabelBox = label, ValueBox = null, SecretValue = null, Secret = f.Secret, Monospace = f.Monospace, Element = grid };
        BuildValue(f.Value);
        secretToggle.Click += (_, _) => { string v = row.Value; row.Secret = !row.Secret; BuildValue(v); Dirty(); };
        remove.Click += (_, _) => { _fields.Remove(row); _fieldRows.Children.Remove(grid); Dirty(); };

        _fields.Add(row);
        _fieldRows.Children.Add(grid);
        return row;
    }

    // ----- Save / cancel -----

    public void Cancel() => _cancelled();

    /// <summary>Checks and saves. Returns the problem (also shown at the top), or null when it saved.</summary>
    public string? Save()
    {
        string? error = Build(out var item);
        _error.Text = error ?? "";
        _errorBar.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        if (error != null || item == null) return error;
        IsDirty = false;
        _saved(item);
        return null;
    }

    private string? Build(out VaultItem? result)
    {
        result = null;
        var d = _draft;
        string title = TitleBox.Text.Trim();
        if (title.Length == 0) return "Give the item a name.";

        string? totp = null;
        if (TotpBox != null && TotpBox.Text.Trim().Length > 0)
        {
            totp = Totp.Normalize(TotpBox.Text, out var totpError);
            if (totp == null) return totpError ?? "That setup key isn't valid.";
        }

        var fields = new List<Field>();
        foreach (var r in _fields)
        {
            string label = r.LabelBox.Text.Trim();
            string value = r.Value;
            if (label.Length == 0 && value.Trim().Length == 0) continue; // an empty new row
            if (label.Length == 0) return "Every field needs a name.";
            if (fields.Any(x => x.Label.Equals(label, StringComparison.CurrentCultureIgnoreCase))) return $"There are two fields called \"{label}\". Give one a different name.";
            fields.Add(new Field(label, value, r.Secret, r.Monospace || value.Contains('\n')));
        }

        var now = DateTime.Now;
        d.Title = title;
        d.Color = _color;
        d.Fields = fields;
        d.Folder = FolderBox.Text.Trim().Length > 0 ? FolderBox.Text.Trim() : "Personal";
        d.Tags = TagsBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
        d.Notes = NotesBox.Text.TrimEnd();
        d.Favorite = FavoriteBox.IsChecked == true;
        if (d.Kind == ItemKind.Login)
        {
            d.Username = NullIfEmpty(UsernameBox?.Text);
            d.Password = NullIfEmpty(PasswordBox?.Value);
            d.Website = NormalizeUrl(WebsiteBox?.Text);
            d.TotpSecret = totp;
        }

        // Keep the old password when it changes.
        string? oldSecret = _original.Secret, newSecret = d.Secret;
        if (!IsNew && oldSecret != newSecret && !string.IsNullOrEmpty(oldSecret))
        {
            d.PasswordHistory.Insert(0, new PasswordHistoryEntry(oldSecret, now));
            if (d.PasswordHistory.Count > 10) d.PasswordHistory.RemoveRange(10, d.PasswordHistory.Count - 10);
        }
        if (oldSecret != newSecret || (IsNew && newSecret != null)) d.PasswordChanged = newSecret == null ? null : now;

        d.Subtitle = Kinds.MakeSubtitle(d);
        d.Modified = now;
        if (IsNew) { d.Created = now; d.LastUsed = now; }
        result = d;
        return null;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>"example.com" becomes "https://example.com"; anything with a scheme is kept as typed.</summary>
    private static string? NormalizeUrl(string? s)
    {
        s = NullIfEmpty(s);
        if (s == null || s == "https://") return null;
        return s.Contains("://") ? s : "https://" + s;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Save(); return; }
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Cancel(); return; }
        base.OnPreviewKeyDown(e);
    }
}

/// <summary>A password box with a show/hide button (and optionally a generate button and strength meter).</summary>
public sealed class SecretBox : UserControl
{
    private readonly PasswordBox _hidden = new();
    private readonly TextBox _shown = new() { Visibility = Visibility.Collapsed };
    private readonly Button _eye;
    private readonly ContentControl _meter = new() { Focusable = false };
    private readonly bool _withMeter;
    private bool _visible;
    private bool _syncing;

    public event Action? Changed;

    public SecretBox(string value, bool withGenerator)
    {
        _withMeter = withGenerator;
        var mono = new FontFamily("Cascadia Mono, Consolas");
        _hidden.Password = value;
        _shown.Text = value;
        _shown.FontFamily = mono;
        System.Windows.Automation.AutomationProperties.SetName(_hidden, "Password");
        System.Windows.Automation.AutomationProperties.SetName(_shown, "Password");
        _hidden.PasswordChanged += (_, _) => { if (_syncing) return; _syncing = true; _shown.Text = _hidden.Password; _syncing = false; OnChanged(); };
        _shown.TextChanged += (_, _) => { if (_syncing) return; _syncing = true; _hidden.Password = _shown.Text; _syncing = false; OnChanged(); };

        var dock = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0) };
        _eye = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(8), MinHeight = 34, MinWidth = 34, ToolTip = "Show", Content = Ui.Icon(Ic.Eye, 15, "Brush.TextMuted") };
        System.Windows.Automation.AutomationProperties.SetName(_eye, "Show password");
        _eye.Click += (_, _) => SetVisible(!_visible);
        buttons.Children.Add(_eye);
        if (withGenerator)
        {
            var gen = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(8), MinHeight = 34, MinWidth = 34, ToolTip = "Generate a strong password (uses the Generator's settings)", Content = Ui.Icon(Ic.Refresh, 15, "Brush.Accent") };
            System.Windows.Automation.AutomationProperties.SetName(gen, "Generate password");
            gen.Click += (_, _) => { Value = PasswordGenerator.Generate(GeneratorView.Options); SetVisible(true); };
            buttons.Children.Add(gen);
        }
        DockPanel.SetDock(buttons, Dock.Right);
        dock.Children.Add(buttons);
        var g = new Grid();
        g.Children.Add(_hidden);
        g.Children.Add(_shown);
        dock.Children.Add(g);

        var sp = new StackPanel();
        sp.Children.Add(dock);
        if (withGenerator) { _meter.Margin = new Thickness(0, 8, 0, 0); sp.Children.Add(_meter); }
        Content = sp;
        UpdateMeter();
    }

    public string Value
    {
        get => _hidden.Password;
        set { _syncing = true; _hidden.Password = value; _shown.Text = value; _syncing = false; OnChanged(); }
    }

    private void OnChanged()
    {
        UpdateMeter();
        Changed?.Invoke();
    }

    private void UpdateMeter()
    {
        if (!_withMeter) return;
        _meter.Content = Value.Length == 0 ? null : Ui.StrengthMeter(PasswordStrength.Rate(Value), 140);
    }

    private void SetVisible(bool visible)
    {
        _visible = visible;
        _hidden.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        _shown.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _eye.Content = Ui.Icon(visible ? Ic.EyeOff : Ic.Eye, 15, "Brush.TextMuted");
        _eye.ToolTip = visible ? "Hide" : "Show";
    }

    public new void Focus()
    {
        if (_visible) _shown.Focus(); else _hidden.Focus();
    }
}
