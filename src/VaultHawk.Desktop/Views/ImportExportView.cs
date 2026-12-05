using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>Import from browsers and other password managers (with a preview and duplicate check first), and export
/// to an encrypted backup, JSON or CSV.</summary>
public sealed class ImportExportView : UserControl
{
    private readonly ContentControl _importHost = new() { Focusable = false };
    private string? _pendingPath;
    private bool _pendingIsBackup;
    private readonly HashSet<VaultItem> _excluded = [];

    /// <summary>What the last chosen file contained (self-test).</summary>
    public ImportResult? Pending { get; private set; }
    public bool KeepFolders { get; set; } = true;
    public bool SkipDuplicates { get; set; } = true;

    public ImportExportView()
    {
        var root = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Import, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Import & export", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = "Move in from another password manager or browser, back up your vault, or take your data with you.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        root.Children.Add(header);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(_importHost.At(0));
        grid.Children.Add(ExportCard().At(2));
        root.Children.Add(grid);
        root.Children.Add(HowToCard());
        Content = root;
        ShowChooser();
    }

    // ===== Import =====

    private void ShowChooser(string? done = null)
    {
        Pending = null;
        _excluded.Clear();
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Import, "Import"));
        if (done != null)
        {
            var ok = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 14) };
            ok.SetResourceReference(Border.BackgroundProperty, "Brush.PositiveSoft");
            ok.Child = Ui.Wrap(done, size: 13, lineHeight: 19).Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Positive"));
            sp.Children.Add(ok);
        }
        sp.Children.Add(Ui.Wrap("Choose an export file. VaultHawk shows what it found and flags anything already in your vault before adding it.", muted: true, lineHeight: 20).Also(t => t.Margin = new Thickness(0, 0, 0, 14)));
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 16) };
        foreach (var src in new[] { "Chrome", "Edge", "Firefox", "Bitwarden", "1Password", "KeePass", "KeePassXC", "LastPass", "Dashlane", "Any CSV", "VaultHawk backup" })
            chips.Children.Add(Ui.Chip(src, Ic.Check).Also(c => c.Margin = new Thickness(0, 0, 6, 6)));
        sp.Children.Add(chips);
        var choose = new Button { Style = Ui.S("PrimaryButton"), HorizontalAlignment = HorizontalAlignment.Left };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(Ic.FolderOpen, 14).Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        row.Children.Add(new TextBlock { Text = "Choose a file…" });
        choose.Content = row;
        choose.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Filter = Importer.FileFilter, Title = "Import into VaultHawk" };
            if (dlg.ShowDialog() == true) _ = LoadFileAsync(dlg.FileName);
        };
        sp.Children.Add(choose);
        _importHost.Content = Ui.Card(sp);
    }

    /// <summary>Reads an export file and shows the preview. Returns an error, or null.</summary>
    public async Task<string?> LoadFileAsync(string path, string? backupPassword = null)
    {
        ImportResult result;
        try
        {
            if (Importer.IsEncryptedBackup(path))
            {
                List<VaultItem>? items;
                if (backupPassword != null) items = await Vault.ReadBackupAsync(path, backupPassword);
                else
                {
                    var dlg = new OpenBackupDialog(path);
                    if (dlg.ShowDialog() != true) return "Cancelled.";
                    items = dlg.Items;
                }
                if (items == null) return "That password isn't right.";
                result = new ImportResult { Source = "VaultHawk backup" };
                result.Items.AddRange(items.Where(i => i.Deleted == null));
                _pendingIsBackup = true;
            }
            else
            {
                result = Importer.Read(path);
                _pendingIsBackup = false;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            Toaster.Show(ex.Message);
            return ex.Message;
        }
        if (result.Items.Count == 0) { Toaster.Show("Nothing to import in that file."); return "Nothing to import."; }
        _pendingPath = path;
        Pending = result;
        _excluded.Clear();
        if (SkipDuplicates) foreach (var i in result.Items.Where(i => Importer.IsDuplicate(i, Vault.Items))) _excluded.Add(i);
        ShowPreview();
        return null;
    }

    private void ShowPreview()
    {
        var r = Pending!;
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Import, $"Import from {r.Source}", null, new Button { Style = Ui.S("LinkButton"), Content = "Choose another file" }.Also(b => b.Click += (_, _) => ShowChooser())));
        int dupes = r.Items.Count(i => Importer.IsDuplicate(i, Vault.Items));
        var summary = string.Join(" · ", r.Items.GroupBy(i => i.Kind).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {(g.Count() == 1 ? Kinds.Of(g.Key).Name : Kinds.Of(g.Key).Plural).ToLowerInvariant()}"));
        sp.Children.Add(Ui.Wrap($"Found {r.Items.Count} item{(r.Items.Count == 1 ? "" : "s")}: {summary}." + (dupes > 0 ? $" {dupes} {(dupes == 1 ? "is" : "are")} already in your vault." : "") + (r.Skipped.Count > 0 ? $" {r.Skipped.Count} couldn't be read." : ""), lineHeight: 20)
            .Also(t => t.Margin = new Thickness(0, -4, 0, 12)));

        var keep = new CheckBox { Content = "Keep the folders from the file (otherwise everything goes in an \"Imported\" folder)", IsChecked = KeepFolders };
        keep.Checked += (_, _) => KeepFolders = true;
        keep.Unchecked += (_, _) => KeepFolders = false;
        sp.Children.Add(keep);
        var skip = new CheckBox { Content = "Skip items that are already in my vault", IsChecked = SkipDuplicates, Margin = new Thickness(0, 4, 0, 12) };
        skip.Checked += (_, _) => { SkipDuplicates = true; foreach (var i in r.Items.Where(i => Importer.IsDuplicate(i, Vault.Items))) _excluded.Add(i); ShowPreview(); };
        skip.Unchecked += (_, _) => { SkipDuplicates = false; _excluded.RemoveWhere(i => Importer.IsDuplicate(i, Vault.Items)); ShowPreview(); };
        sp.Children.Add(skip);

        var list = new StackPanel();
        foreach (var item in r.Items.Take(300))
        {
            var rowDock = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var include = new CheckBox { IsChecked = !_excluded.Contains(item), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            var target = item;
            include.Checked += (_, _) => { _excluded.Remove(target); UpdateImportButton(); };
            include.Unchecked += (_, _) => { _excluded.Add(target); UpdateImportButton(); };
            System.Windows.Automation.AutomationProperties.SetName(include, "Import " + item.Title);
            DockPanel.SetDock(include, Dock.Left);
            rowDock.Children.Add(include);
            rowDock.Children.Add(Ui.Monogram(item, 28).Also(m => { m.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(m, Dock.Left); }));
            if (Importer.IsDuplicate(item, Vault.Items))
                rowDock.Children.Add(Ui.Badge("Already in vault", "Brush.Warn", "Brush.WarnSoft").Also(b => DockPanel.SetDock(b, Dock.Right)));
            else
                rowDock.Children.Add(Ui.Text(item.Folder, muted: true, size: 12).Also(t => { t.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(t, Dock.Right); }));
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(Ui.Text(item.Title, size: 13.5, weight: FontWeights.SemiBold));
            texts.Children.Add(Ui.Text(item.Subtitle, muted: true, size: 11.5));
            rowDock.Children.Add(texts);
            list.Children.Add(rowDock);
        }
        if (r.Items.Count > 300) list.Children.Add(Ui.Text($"…and {r.Items.Count - 300} more (they'll be imported too).", muted: true, size: 12));
        var scroll = new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Margin = new Thickness(0, 0, 0, 14) };
        sp.Children.Add(scroll);

        _importButton = new Button { Style = Ui.S("PrimaryButton"), HorizontalAlignment = HorizontalAlignment.Left };
        _importButton.Click += (_, _) => ImportNow();
        sp.Children.Add(_importButton);
        UpdateImportButton();
        _importHost.Content = Ui.Card(sp);
    }

    private Button? _importButton;

    private void UpdateImportButton()
    {
        if (_importButton == null || Pending == null) return;
        int n = Pending.Items.Count - _excluded.Count;
        _importButton.Content = $"Import {n} item{(n == 1 ? "" : "s")}";
        _importButton.IsEnabled = n > 0;
    }

    /// <summary>Adds the chosen items to the vault. Returns how many.</summary>
    public int ImportNow()
    {
        if (Pending == null) return 0;
        string stamp = $"Imported {DateTime.Now:MMM d}";
        var items = Pending.Items.Where(i => !_excluded.Contains(i)).ToList();
        foreach (var i in items)
        {
            i.Id = Guid.NewGuid().ToString("N"); // never clash with what's there
            if (!KeepFolders || i.Folder.Length == 0) i.Folder = stamp;
        }
        Vault.AddRange(items);
        var path = _pendingPath;
        string msg = $"Imported {items.Count} item{(items.Count == 1 ? "" : "s")} from {Pending.Source}.";
        ShowChooser(_pendingIsBackup ? msg : msg + " The file you imported from isn't encrypted, so delete it now.");
        if (!_pendingIsBackup && path != null && File.Exists(path)) OfferDelete(path);
        Toaster.Show(msg);
        return items.Count;
    }

    private void OfferDelete(string path)
    {
        if (_importHost.Content is not Border { Child: StackPanel sp }) return;
        var del = new Button { Style = Ui.S("GhostButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(Ic.Delete, 14, "Brush.Danger").Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        row.Children.Add(Ui.Text($"Delete {Path.GetFileName(path)}", brushKey: "Brush.Danger"));
        del.Content = row;
        del.Click += (_, _) =>
        {
            if (!Prompts.Confirm("Delete the export file?", $"{path}\n\nIt has your passwords in plain text. It will be deleted for good (not sent to the Recycle Bin). Delete any copies you made too.", "Delete")) return;
            try { File.Delete(path); Toaster.Show("Export file deleted."); del.IsEnabled = false; }
            catch (Exception ex) { Toaster.Show("Couldn't delete it: " + ex.Message); }
        };
        sp.Children.Add(del);
    }

    // ===== Export =====

    private FrameworkElement ExportCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Export, "Export"));
        sp.Children.Add(Option(Ic.ShieldLock, "Encrypted backup (.vaulthawk)", "Recommended. A full copy, encrypted like your vault. Restore it here with Import.", "Back up…", async () => await ExportBackupAsync()));
        sp.Children.Add(Option(Ic.Code, "JSON", "Everything, in VaultHawk's format. Not encrypted.", "Export JSON…", () => ExportPlain("json")));
        sp.Children.Add(Option(Ic.Document, "CSV", "Works with most password managers and spreadsheets. Not encrypted.", "Export CSV…", () => ExportPlain("csv")));
        var warn = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 10), Margin = new Thickness(0, 8, 0, 0) };
        warn.SetResourceReference(Border.BackgroundProperty, "Brush.WarnSoft");
        warn.Child = Ui.Wrap("JSON and CSV files have every password in plain text. Keep them only as long as you need them, then delete them.", size: 12, lineHeight: 17).Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Warn"));
        sp.Children.Add(warn);
        return Ui.Card(sp);
    }

    private static FrameworkElement Option(string glyph, string title, string note, string button, Action click)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var b = new Button { Style = Ui.S("GhostButton"), Content = button, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        b.Click += (_, _) => click();
        DockPanel.SetDock(b, Dock.Right);
        dock.Children.Add(b);
        dock.Children.Add(Ui.Icon(glyph, 18, "Brush.Accent").Also(i => { i.Width = 30; i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(0, 2, 0, 0); DockPanel.SetDock(i, Dock.Left); }));
        var t = new StackPanel();
        t.Children.Add(Ui.Text(title, size: 13.5, weight: FontWeights.SemiBold));
        t.Children.Add(Ui.Wrap(note, muted: true, size: 12, lineHeight: 17));
        dock.Children.Add(t);
        return dock;
    }

    private async Task ExportBackupAsync()
    {
        string? password;
        if (Vault.IsSample) password = "sample-vault-backup";
        else
        {
            var dlg = new BackupPasswordDialog();
            if (dlg.ShowDialog() != true) return;
            password = dlg.Password;
        }
        var save = new SaveFileDialog { Filter = "VaultHawk backup|*.vaulthawk", FileName = $"VaultHawk backup {DateTime.Now:yyyy-MM-dd}.vaulthawk" };
        if (save.ShowDialog() != true || password == null) return;
        try
        {
            await Vault.WriteBackupAsync(save.FileName, password, Vault.Items);
            Toaster.Show($"Backup saved: {Path.GetFileName(save.FileName)}" + (Vault.IsSample ? " (sample vault; its password is sample-vault-backup)." : "."));
        }
        catch (Exception ex) { Toaster.Show("Couldn't save the backup: " + ex.Message); }
    }

    private void ExportPlain(string format)
    {
        if (!Vault.IsSample && new ConfirmPasswordDialog("Export without encryption?", $"The {format.ToUpperInvariant()} file will have every password in plain text. Enter your master password to go ahead.", "Export").ShowDialog() != true) return;
        var save = new SaveFileDialog
        {
            Filter = format == "json" ? "JSON|*.json" : "CSV|*.csv",
            FileName = $"VaultHawk export {DateTime.Now:yyyy-MM-dd}.{format}",
        };
        if (save.ShowDialog() != true) return;
        try
        {
            if (format == "json") Importer.WriteJson(save.FileName, Vault.Items);
            else Importer.WriteCsv(save.FileName, Vault.Items);
            Toaster.Show($"Exported {Vault.Items.Count} items. Delete the file when you're done with it.");
        }
        catch (Exception ex) { Toaster.Show("Couldn't export: " + ex.Message); }
    }

    // ===== How to =====

    private static FrameworkElement HowToCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Help, "Getting an export file"));
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        foreach (var (name, how) in new[]
        {
            ("Chrome / Edge", "Settings › Passwords (Password Manager) › Export passwords. Saves a CSV."),
            ("Firefox", "Passwords (about:logins) › ••• menu › Export passwords. Saves a CSV."),
            ("Bitwarden", "Tools › Export vault › File format: .json (not encrypted)."),
            ("1Password", "File › Export › choose 1PUX (or CSV) for your account."),
            ("KeePass / KeePassXC", "KeePass: File › Export › KeePass XML (2.x). KeePassXC: Database › Export › CSV."),
            ("LastPass", "Advanced options › Export › LastPass CSV file."),
            ("Dashlane", "Settings › Export data › CSV. Import credentials.csv."),
            ("Anything else", "Export to CSV with a header row; VaultHawk matches name, url, username, password, notes, totp and folder columns."),
        })
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 20, 12) };
            cell.Children.Add(Ui.Text(name, size: 13.5, weight: FontWeights.SemiBold));
            cell.Children.Add(Ui.Wrap(how, muted: true, size: 12.5, lineHeight: 18));
            grid.Children.Add(cell);
        }
        sp.Children.Add(grid);
        return Ui.Card(sp).Also(c => c.Margin = new Thickness(0, 18, 0, 0));
    }
}
