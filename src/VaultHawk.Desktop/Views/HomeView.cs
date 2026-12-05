using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>Home: greeting with quick actions, favorites, recently used items, the vault's health, what's in each
/// category and what's coming next.</summary>
public sealed class HomeView : UserControl
{
    public HomeView()
    {
        var report = new SecurityReport(Vault.Items);
        var root = new StackPanel();
        root.Children.Add(Hero(report));
        if (Vault.Items.Count == 0)
        {
            root.Children.Add(GetStarted());
            Content = root;
            return;
        }

        root.Children.Add(SectionHeader("Favorites", "All favorites", () => MainWindow.Instance?.OpenCategory("favorites")));
        var favs = Vault.Items.Where(i => i.Favorite).OrderBy(i => i.Title).Take(5).ToList();
        var cards = new UniformGrid { Columns = 5, Margin = new Thickness(0, 0, -14, 22) };
        foreach (var f in favs) cards.Children.Add(FavoriteCard(f).Also(c => c.Margin = new Thickness(0, 0, 14, 0)));
        if (favs.Count == 0) cards.Children.Add(Ui.Card(Ui.Text("Star items in the vault to keep them here.", muted: true)).Also(c => c.Margin = new Thickness(0, 0, 14, 0)));
        root.Children.Add(cards);

        var mid = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        mid.ColumnDefinitions.Add(new ColumnDefinition());
        mid.Children.Add(RecentCard().At(0));
        mid.Children.Add(HealthCard(report).At(2));
        mid.Children.Add(CategoriesCard().At(4));
        root.Children.Add(mid);

        root.Children.Add(NextCard());
        Content = root;
    }

    private static FrameworkElement Hero(SecurityReport report)
    {
        var hero = new Border { CornerRadius = new CornerRadius(18), Padding = new Thickness(30, 26, 30, 26), Margin = new Thickness(0, 0, 0, 26) };
        hero.SetResourceReference(Border.BackgroundProperty, "Brush.Hero");
        var dock = new DockPanel();

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(HeroAction(Ic.Add, "New item", () => MainWindow.Instance?.NewItem(ItemKind.Login)));
        actions.Children.Add(HeroAction(Ic.Password, "Generate", () => MainWindow.Instance?.GoTo("generator")));
        actions.Children.Add(HeroAction(Ic.ShieldCheck, "Security", () => MainWindow.Instance?.GoTo("security")));
        actions.Children.Add(HeroAction(Ic.Lock, "Lock", Vault.Lock));
        DockPanel.SetDock(actions, Dock.Right);
        dock.Children.Add(actions);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        int hour = DateTime.Now.Hour;
        string greeting = hour < 12 ? "Good morning" : hour < 17 ? "Good afternoon" : "Good evening";
        var title = new TextBlock { Text = Vault.IsSample ? $"{greeting}, {SampleVault.Owner.Split(' ')[0]}" : greeting, FontSize = 30, FontWeight = FontWeights.Bold };
        title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        title.SetResourceReference(TextBlock.ForegroundProperty, "Brush.HeroText");
        text.Children.Add(title);
        text.Children.Add(Ui.Text($"{DateTime.Now:dddd, MMMM d}", size: 14, brushKey: "Brush.HeroMuted").Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        line.Children.Add(Ui.Icon(Ic.Unlock, 13, "Brush.Highlight").Also(i => i.Margin = new Thickness(0, 0, 7, 0)));
        string what = Vault.IsSample ? "Sample vault (nothing is saved)" : "Vault unlocked";
        string health = report.Checked.Count == 0 ? "" : $" · health {report.Score}/100 ({report.Rating.ToLowerInvariant()})";
        line.Children.Add(Ui.Text($"{what} · {Vault.Items.Count} item{(Vault.Items.Count == 1 ? "" : "s")}{health}", size: 13, brushKey: "Brush.HeroMuted"));
        text.Children.Add(line);
        dock.Children.Add(text);
        hero.Child = dock;
        return hero;
    }

    /// <summary>For a brand-new, empty vault: what to add first.</summary>
    private static FrameworkElement GetStarted()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Sparkle, "Fill your vault"));
        sp.Children.Add(Ui.Wrap("Your vault is empty and ready. Start with the accounts you use most, like your email and your bank. Everything you add is encrypted and saved on this PC.", muted: true, lineHeight: 20)
            .Also(t => t.Margin = new Thickness(0, -4, 0, 16)));
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, -12, 0) };
        foreach (var k in Kinds.All)
        {
            var b = new Button { Style = Ui.S("CardButton"), Margin = new Thickness(0, 0, 12, 12) };
            var inner = new StackPanel();
            inner.Children.Add(Ui.Icon(k.Glyph, 22, "Brush.Accent").Also(i => { i.HorizontalAlignment = HorizontalAlignment.Left; i.Margin = new Thickness(0, 0, 0, 10); }));
            inner.Children.Add(Ui.Text($"Add a {k.Name.ToLowerInvariant()}", size: 14, weight: FontWeights.SemiBold));
            b.Content = Ui.Card(inner, new Thickness(18, 16, 18, 16));
            var kind = k.Kind;
            b.Click += (_, _) => MainWindow.Instance?.NewItem(kind);
            System.Windows.Automation.AutomationProperties.SetName(b, $"Add a {k.Name.ToLowerInvariant()}");
            grid.Children.Add(b);
        }
        sp.Children.Add(grid);
        var import = new Button { Style = Ui.S("LinkButton"), Content = "Moving from another password manager or your browser? Import your passwords.", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        import.Click += (_, _) => MainWindow.Instance?.GoTo("import");
        sp.Children.Add(import);
        return Ui.Card(sp);
    }

    private static Button HeroAction(string glyph, string label, Action click)
    {
        var b = new Button { Style = Ui.S("BaseButton"), Width = 104, Padding = new Thickness(8, 12, 8, 10), Margin = new Thickness(8, 0, 0, 0) };
        b.SetResourceReference(BackgroundProperty, "Brush.SidebarCard");
        var sp = new StackPanel();
        sp.Children.Add(Ui.Icon(glyph, 22, "Brush.Highlight").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center));
        sp.Children.Add(Ui.Wrap(label, size: 12.5).Also(t => { t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.HeroText"); t.TextAlignment = TextAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 7, 0, 0); }));
        b.Content = sp;
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, label);
        return b;
    }

    private static DockPanel SectionHeader(string title, string? link, Action? onLink)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        if (link != null)
        {
            var b = new Button { Style = Ui.S("LinkButton"), Content = link };
            b.Click += (_, _) => onLink?.Invoke();
            DockPanel.SetDock(b, Dock.Right);
            dock.Children.Add(b);
        }
        dock.Children.Add(new TextBlock { Text = title, Style = Ui.S("CardTitle"), VerticalAlignment = VerticalAlignment.Center });
        return dock;
    }

    private static Button FavoriteCard(VaultItem item)
    {
        var sp = new StackPanel();
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        top.Children.Add(Ui.Icon(Ic.Star, 14, "Brush.Gold", filled: true).Also(i => { i.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(i, Dock.Right); }));
        top.Children.Add(Ui.Monogram(item, 42).Also(m => m.HorizontalAlignment = HorizontalAlignment.Left));
        sp.Children.Add(top);
        sp.Children.Add(Ui.Text(item.Title, size: 14.5, weight: FontWeights.SemiBold));
        sp.Children.Add(Ui.Text(item.Subtitle, muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 2, 0, 0)));
        var card = Ui.Card(sp, new Thickness(18, 16, 18, 16));
        var b = new Button { Style = Ui.S("CardButton"), Content = card };
        System.Windows.Automation.AutomationProperties.SetName(b, item.Title);
        b.Click += (_, _) => MainWindow.Instance?.OpenItem(item);
        return b;
    }

    private static Button Row(UIElement lead, string title, string subtitle, string right, Action click)
    {
        var b = new Button { Style = Ui.S("BaseButton"), HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(-10, 0, -10, 0) };
        var row = new DockPanel();
        if (lead is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 11, 0);
        DockPanel.SetDock(lead, Dock.Left);
        row.Children.Add(lead);
        row.Children.Add(Ui.Text(right, muted: true, size: 12).Also(x => { x.Margin = new Thickness(10, 0, 0, 0); DockPanel.SetDock(x, Dock.Right); }));
        var texts = new StackPanel();
        texts.Children.Add(Ui.Text(title, size: 13.5));
        texts.Children.Add(Ui.Text(subtitle, muted: true, size: 11.5));
        row.Children.Add(texts);
        b.Content = row;
        b.Click += (_, _) => click();
        System.Windows.Automation.AutomationProperties.SetName(b, title);
        return b;
    }

    private static FrameworkElement RecentCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.History, "Recently used"));
        foreach (var item in Vault.Items.OrderByDescending(i => i.LastUsed).Take(6))
        {
            var target = item;
            sp.Children.Add(Row(Ui.Monogram(item, 28), item.Title, item.Subtitle, When.Ago(item.LastUsed), () => MainWindow.Instance?.OpenItem(target)));
        }
        return Ui.Card(sp);
    }

    private static FrameworkElement HealthCard(SecurityReport r)
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.ShieldCheck, "Vault health", null, new Button { Style = Ui.S("LinkButton"), Content = "Details" }
            .Also(b => b.Click += (_, _) => MainWindow.Instance?.GoTo("security"))));
        var big = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        big.Children.Add(new TextBlock { Text = r.Score.ToString(), Style = Ui.S("BigNumber"), FontSize = 34, Margin = new Thickness(0) });
        big.Children.Add(Ui.Text($"/ 100 · {r.Rating}", size: 14, weight: FontWeights.SemiBold, brushKey: r.RatingBrushKey).Also(t => t.Margin = new Thickness(10, 8, 0, 0)));
        sp.Children.Add(big);
        sp.Children.Add(Ui.Progress(r.Score, 6).Also(p => p.Margin = new Thickness(0, 0, 0, 12)));
        void Line(string glyph, string label, int n, string key)
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            row.Children.Add(Ui.Text(n.ToString(), size: 14, weight: FontWeights.SemiBold, brushKey: n == 0 ? "Brush.Positive" : key).Also(t => DockPanel.SetDock(t, Dock.Right)));
            row.Children.Add(Ui.Icon(glyph, 14, n == 0 ? "Brush.Positive" : key).Also(i => { i.Width = 26; DockPanel.SetDock(i, Dock.Left); }));
            row.Children.Add(Ui.Text(label));
            sp.Children.Add(row);
        }
        Line(Ic.ShieldError, "Weak passwords", r.Weak.Count, "Brush.Danger");
        Line(Ic.Copy, "Reused passwords", r.Reused.Count, "Brush.Warn");
        Line(Ic.Clock, "Over a year old", r.Old.Count, "Brush.Warn");
        Line(Ic.PersonKey, "No two-step sign-in", r.No2Fa.Count, "Brush.Warn");
        return Ui.Card(sp);
    }

    private static FrameworkElement CategoriesCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.ShieldKeyhole, "In your vault", null, new Button { Style = Ui.S("LinkButton"), Content = "All items" }
            .Also(b => b.Click += (_, _) => MainWindow.Instance?.OpenCategory("all"))));
        foreach (var k in Kinds.All)
        {
            int n = Vault.Count(k.Key);
            if (n == 0) continue;
            var key = k.Key;
            sp.Children.Add(Row(Ui.Icon(k.Glyph, 16, "Brush.Accent").Also(i => i.Width = 22), k.Plural, Examples(k.Kind), n.ToString(), () => MainWindow.Instance?.OpenCategory(key)));
        }
        return Ui.Card(sp);
    }

    private static string Examples(ItemKind kind) =>
        string.Join(", ", Vault.Items.Where(i => i.Kind == kind).OrderByDescending(i => i.LastUsed).Take(2).Select(i => i.Title));

    private static FrameworkElement NextCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Sparkle, "Coming to VaultHawk", "ROADMAP"));
        var grid = new UniformGrid { Columns = 2 };
        foreach (var m in ModuleCatalog.Sidebar.Where(m => m.IsComingSoon))
        {
            var key = m.Key;
            grid.Children.Add(Row(Ui.Icon(m.Glyph, 16, "Brush.Accent").Also(i => i.Width = 22), m.Title, m.Tagline, "", () => MainWindow.Instance?.GoTo(key)).Also(b => b.Margin = new Thickness(-10, 0, 8, 0)));
        }
        sp.Children.Add(grid);
        return Ui.Card(sp);
    }
}
