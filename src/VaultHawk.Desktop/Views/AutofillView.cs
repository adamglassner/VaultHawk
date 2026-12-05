using System.Windows;
using System.Windows.Controls;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>Autofill: auto-type into any window from a hotkey, and the browser extension (filling logins, cards and
/// identities on the right sites, saving new logins, passkeys).</summary>
public sealed class AutofillView : UserControl
{
    private readonly StackPanel _matches = new();

    public AutofillView()
    {
        var root = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Extension, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Autofill & browser", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = "Fill logins in your browser and in desktop apps.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        root.Children.Add(header);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(BrowserCard().At(0));
        grid.Children.Add(AutoTypeCard().At(2));
        root.Children.Add(grid);
        Content = root;
    }

    private FrameworkElement AutoTypeCard()
    {
        var s = App.Settings;
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Keyboard, "Auto-type", s.AutoTypeEnabled ? "ON" : "OFF"));
        sp.Children.Add(Ui.Wrap($"Click into a sign-in box in any app or website, press {s.AutoTypeHotkey}, and VaultHawk types the matching login: {s.AutoTypeSequence}. When more than one login matches the window, it asks which.", lineHeight: 20)
            .Also(t => t.Margin = new Thickness(0, -4, 0, 12)));
        sp.Children.Add(Ui.Wrap("You can also pick a login and choose More › Auto-type into the last window.", muted: true, size: 12.5, lineHeight: 18).Also(t => t.Margin = new Thickness(0, 0, 0, 14)));

        sp.Children.Add(Ui.Text("Try the matching", size: 13.5, weight: FontWeights.SemiBold));
        sp.Children.Add(Ui.Text("Type a window title to see which logins it would match.", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 2, 0, 6)));
        var title = new TextBox { Text = "Sign in · Codeforge — Mozilla Firefox" };
        System.Windows.Automation.AutomationProperties.SetName(title, "Window title");
        title.TextChanged += (_, _) => ShowMatches(title.Text);
        sp.Children.Add(title);
        _matches.Margin = new Thickness(0, 10, 0, 12);
        sp.Children.Add(_matches);
        ShowMatches(title.Text);

        var settings = new Button { Style = Ui.S("LinkButton"), Content = "Change the hotkey or what gets typed", HorizontalAlignment = HorizontalAlignment.Left };
        settings.Click += (_, _) => MainWindow.Instance?.GoTo("settings");
        sp.Children.Add(settings);
        return Ui.Card(sp);
    }

    /// <summary>Logins matched for a sample title (self-test).</summary>
    public List<VaultItem> LastMatches { get; private set; } = [];

    public void ShowMatches(string windowTitle)
    {
        _matches.Children.Clear();
        LastMatches = AutoType.Match(windowTitle, Vault.Items);
        if (LastMatches.Count == 0)
        {
            _matches.Children.Add(Ui.Text("No logins match. Auto-type would ask which one to use.", muted: true, size: 12.5));
            return;
        }
        foreach (var item in LastMatches.Take(4))
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(Ui.Monogram(item, 26).Also(m => { m.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(m, Dock.Left); }));
            row.Children.Add(Ui.Text($"{item.Title} · {item.Subtitle}", size: 13).Also(t => t.VerticalAlignment = VerticalAlignment.Center));
            _matches.Children.Add(row);
        }
    }

    private readonly StackPanel _paired = new();

    private FrameworkElement BrowserCard()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardHeader(Ic.Extension, "Browser extension", BrowserBridge.IsRegistered || SelfTest.IsRunning ? "READY" : null));
        sp.Children.Add(Ui.Wrap("The VaultHawk extension for Chrome, Edge, Brave and Firefox fills logins and one-time codes on the sites they were saved for, fills cards and addresses at checkout, offers to save new logins and password changes, suggests strong passwords on sign-up forms, and keeps your passkeys.", lineHeight: 20)
            .Also(t => t.Margin = new Thickness(0, -4, 0, 14)));

        sp.Children.Add(Ui.Text("Set it up", size: 13.5, weight: FontWeights.SemiBold));
        var steps = new StackPanel { Margin = new Thickness(0, 6, 0, 14) };
        int n = 1;
        foreach (var step in new[]
        {
            "In the Bytehawk Studio Launcher, open Browser Extensions and install VaultHawk.",
            "Chrome, Edge or Brave: click Add to browser and follow the steps (Load unpacked). Firefox: open the -firefox.zip from the release in about:debugging, or install the signed .xpi when there is one.",
            "Click the VaultHawk button in the browser's toolbar and choose Connect, then allow it here.",
        })
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var num = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top };
            num.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
            num.Child = Ui.Text((n++).ToString(), size: 11.5, weight: FontWeights.Bold, brushKey: "Brush.Accent").Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; });
            DockPanel.SetDock(num, Dock.Left);
            row.Children.Add(num);
            row.Children.Add(Ui.Wrap(step, size: 12.5, lineHeight: 18));
            steps.Children.Add(row);
        }
        sp.Children.Add(steps);

        sp.Children.Add(Ui.Text("Connected browsers", size: 13.5, weight: FontWeights.SemiBold));
        _paired.Margin = new Thickness(0, 6, 0, 8);
        sp.Children.Add(_paired);
        BuildPaired();
        BrowserBridge.PairingsChanged += OnPairings;
        Unloaded += (_, _) => BrowserBridge.PairingsChanged -= OnPairings;

        sp.Children.Add(Ui.Wrap($"Extension id (Chrome, Edge, Brave): {BrowserBridge.ChromeExtensionId}. Firefox: {BrowserBridge.FirefoxExtensionId}.", muted: true, size: 11.5, lineHeight: 16).Also(t => t.Margin = new Thickness(0, 6, 0, 0)));
        return Ui.Card(sp);
    }

    private void OnPairings(object? sender, EventArgs e) => BuildPaired();

    private void BuildPaired()
    {
        _paired.Children.Clear();
        if (App.Settings.BrowserPairings.Count == 0)
        {
            _paired.Children.Add(Ui.Text("None yet.", muted: true, size: 12.5));
            return;
        }
        foreach (var key in App.Settings.BrowserPairings.ToList())
        {
            var browser = key.Split('|').ElementAtOrDefault(1) ?? key;
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var remove = new Button { Style = Ui.S("LinkButton"), Content = "Remove" };
            remove.SetResourceReference(ForegroundProperty, "Brush.Danger");
            remove.Click += (_, _) => { BrowserBridge.Unpair(key); Toaster.Show($"{browser} can no longer use your vault. Connect it again from the extension."); };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(Ui.Icon(Ic.Globe, 14, "Brush.Accent").Also(i => { i.Width = 24; DockPanel.SetDock(i, Dock.Left); }));
            row.Children.Add(Ui.Text(browser, size: 13));
            _paired.Children.Add(row);
        }
    }
}
