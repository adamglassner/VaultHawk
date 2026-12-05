using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>Security: the vault's health score and the items behind it (weak, reused, old passwords and logins
/// without two-step sign-in). Breach checks are coming soon.</summary>
public sealed class SecurityView : UserControl
{
    public SecurityReport Report { get; } = new(Vault.Items);

    /// <summary>Sections shown, by title (self-test).</summary>
    public List<string> Sections { get; } = [];

    public SecurityView()
    {
        var r = Report;
        var root = new StackPanel();

        // Title
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.ShieldCheck, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Security", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = ModuleCatalog.Security.Tagline, Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        root.Children.Add(header);

        // Score + tiles
        var top = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.Children.Add(ScoreCard(r).At(0));
        var tiles = new UniformGrid { Columns = 3, Rows = 2, Margin = new Thickness(0, 0, -14, -14) };
        tiles.Children.Add(Tile(Ic.ShieldError, "Weak passwords", r.Weak.Count, "Brush.Danger"));
        tiles.Children.Add(Tile(Ic.Copy, "Reused passwords", r.Reused.Count, "Brush.Warn"));
        tiles.Children.Add(Tile(Ic.Clock, "Over a year old", r.Old.Count, "Brush.Warn"));
        tiles.Children.Add(Tile(Ic.PersonKey, "No two-step sign-in", r.No2Fa.Count, "Brush.Warn"));
        tiles.Children.Add(Tile(Ic.Fingerprint, "Passkeys saved", r.Passkeys.Count, "Brush.Positive"));
        tiles.Children.Add(BreachTile());
        top.Children.Add(tiles.At(2));
        root.Children.Add(top);

        root.Children.Add(Section(Ic.ShieldError, "Weak passwords", "Easy to guess. Swap them for generated ones.", r.Weak, "Brush.Danger", "Brush.DangerSoft"));
        root.Children.Add(Section(Ic.Copy, "Reused passwords", "If one site leaks, every site with the same password is at risk.", r.Reused, "Brush.Warn", "Brush.WarnSoft"));
        root.Children.Add(Section(Ic.Clock, "Old passwords", $"Not changed in over {SecurityReport.OldAfterDays / 365} year.", r.Old, "Brush.Warn", "Brush.WarnSoft"));
        root.Children.Add(Section(Ic.PersonKey, "No two-step sign-in", "Add a one-time code or a passkey where the site offers it.", r.No2Fa, "Brush.Warn", "Brush.WarnSoft"));
        Content = root;
    }

    private static FrameworkElement ScoreCard(SecurityReport r)
    {
        var card = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(24, 22, 24, 22) };
        card.SetResourceReference(Border.BackgroundProperty, "Brush.Hero");
        var sp = new StackPanel();
        sp.Children.Add(Ui.Text("VAULT HEALTH", size: 11, weight: FontWeights.SemiBold, brushKey: "Brush.HeroMuted"));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var big = new TextBlock { Text = r.Score.ToString(), FontSize = 56, FontWeight = FontWeights.Bold };
        big.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        big.SetResourceReference(TextBlock.ForegroundProperty, "Brush.HeroText");
        row.Children.Add(big);
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 6, 0, 0) };
        right.Children.Add(Ui.Text("/ 100", size: 15, brushKey: "Brush.HeroMuted"));
        right.Children.Add(Ui.Text(r.Rating, size: 15, weight: FontWeights.SemiBold, brushKey: "Brush.Highlight"));
        row.Children.Add(right);
        sp.Children.Add(row);
        sp.Children.Add(Ui.Progress(r.Score, 8).Also(p => p.Margin = new Thickness(0, 12, 0, 12)));
        int atRisk = r.AtRisk.Count();
        sp.Children.Add(Ui.Wrap(r.Checked.Count == 0
            ? "Add logins to your vault and VaultHawk will check their passwords here."
            : atRisk == 0
            ? $"All {r.Checked.Count} passwords look good."
            : $"{atRisk} of {r.Checked.Count} passwords need attention. Fix the weak and reused ones first; they count the most.", size: 13, lineHeight: 19)
            .Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.HeroMuted")));
        card.Child = sp;
        return card;
    }

    private static FrameworkElement Tile(string glyph, string label, int count, string brushKey)
    {
        var sp = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(Ui.Icon(glyph, 15, count == 0 && brushKey != "Brush.Positive" ? "Brush.Positive" : brushKey).Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        head.Children.Add(Ui.Text(label, muted: true, size: 13));
        sp.Children.Add(head);
        sp.Children.Add(new TextBlock { Text = count.ToString(), Style = Ui.S("BigNumber") });
        return Ui.Card(sp, new Thickness(18, 16, 18, 14)).Also(c => c.Margin = new Thickness(0, 0, 14, 14));
    }

    private static FrameworkElement BreachTile()
    {
        var sp = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(Ui.Icon(Ic.GlobeShield, 15, "Brush.Accent").Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        head.Children.Add(Ui.Text("Found in data breaches", muted: true, size: 13));
        sp.Children.Add(head);
        sp.Children.Add(Ui.Pill().Also(p => { p.Margin = new Thickness(0, 12, 0, 6); p.HorizontalAlignment = HorizontalAlignment.Left; }));
        var card = Ui.Card(sp, new Thickness(18, 16, 18, 14)).Also(c => { c.Margin = new Thickness(0, 0, 14, 14); c.Cursor = System.Windows.Input.Cursors.Hand; });
        card.ToolTip = "Checks passwords against known breaches without sending them: only the first 5 characters of each password's hash leave your PC.";
        card.MouseLeftButtonUp += (_, _) => Toaster.Soon("Breach checks");
        return card;
    }

    private FrameworkElement Section(string glyph, string title, string note, IReadOnlyList<VaultItem> items, string fgKey, string bgKey)
    {
        Sections.Add(title);
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(glyph, title, null, Ui.Badge(items.Count == 0 ? "All clear" : $"{items.Count}", items.Count == 0 ? "Brush.Positive" : fgKey, items.Count == 0 ? "Brush.PositiveSoft" : bgKey)));
        sp.Children.Add(Ui.Text(note, muted: true, size: 13).Also(t => t.Margin = new Thickness(0, -6, 0, 10)));
        foreach (var item in items.OrderBy(i => i.Title))
        {
            var row = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (item.Kind == ItemKind.Login)
                actions.Children.Add(Ui.SoonButton($"Changing the {item.Title} password from VaultHawk", Ic.KeyReset, "Change password").Also(b => { b.Margin = new Thickness(0, 0, 8, 0); b.Padding = new Thickness(12, 6, 12, 6); b.MinHeight = 32; }));
            var open = new Button { Style = Ui.S("LinkButton"), Content = "Open" };
            var target = item;
            open.Click += (_, _) => MainWindow.Instance?.OpenItem(target);
            actions.Children.Add(open);
            DockPanel.SetDock(actions, Dock.Right);
            row.Children.Add(actions);
            row.Children.Add(Ui.Monogram(item, 32).Also(m => { m.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(m, Dock.Left); }));
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(Ui.Text(item.Title, size: 14, weight: FontWeights.SemiBold));
            foreach (var issue in Report.Issues(item))
                titleRow.Children.Add(Ui.Badge(issue, issue == "Weak" ? "Brush.Danger" : "Brush.Warn", issue == "Weak" ? "Brush.DangerSoft" : "Brush.WarnSoft").Also(b => b.Margin = new Thickness(8, 0, 0, 0)));
            texts.Children.Add(titleRow);
            texts.Children.Add(Ui.Text(item.Subtitle, muted: true, size: 12));
            row.Children.Add(texts);
            var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 10), Child = row };
            line.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
            sp.Children.Add(line);
        }
        return Ui.Card(sp).Also(c => c.Margin = new Thickness(0, 0, 0, 16));
    }
}
