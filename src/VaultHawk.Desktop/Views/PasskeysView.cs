using System.Windows;
using System.Windows.Controls;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>Passkeys: every passkey in the vault, by website, with when it was made and last used. Passkeys are made
/// and used through the browser extension; they can be removed here.</summary>
public sealed class PasskeysView : UserControl
{
    private readonly StackPanel _list = new();

    /// <summary>Passkeys listed (self-test).</summary>
    public int Count { get; private set; }

    public PasskeysView()
    {
        var root = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Fingerprint, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Passkeys", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = "Sign in without passwords. VaultHawk keeps the keys; websites only ever see the public half.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        root.Children.Add(header);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.5, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(Ui.Card(_list).At(0));

        var how = new StackPanel();
        how.Children.Add(Ui.CardHeader(Ic.Help, "How passkeys work"));
        foreach (var (title, text) in new[]
        {
            ("Making one", "On a site that offers passkeys (often under Security › Passkeys), choose to add one. The VaultHawk extension offers to save it in VaultHawk."),
            ("Signing in", "Choose \"Sign in with a passkey\". The extension shows your VaultHawk passkeys for that site; pick one and you're in."),
            ("Where they're kept", "In the login for that site, encrypted with the rest of your vault and included in backups."),
            ("When VaultHawk is locked", "Unlock it first, or pick \"Use another device\" to use your browser's or phone's passkeys instead."),
        })
        {
            how.Children.Add(Ui.Text(title, size: 13.5, weight: FontWeights.SemiBold).Also(t => t.Margin = new Thickness(0, 4, 0, 2)));
            how.Children.Add(Ui.Wrap(text, muted: true, size: 12.5, lineHeight: 18).Also(t => t.Margin = new Thickness(0, 0, 0, 10)));
        }
        var ext = new Button { Style = Ui.S("LinkButton"), Content = "Set up the browser extension", HorizontalAlignment = HorizontalAlignment.Left };
        ext.Click += (_, _) => MainWindow.Instance?.GoTo("autofill");
        how.Children.Add(ext);
        grid.Children.Add(Ui.Card(how).At(2));
        root.Children.Add(grid);
        Content = root;

        Vault.Changed += OnChanged;
        Unloaded += (_, _) => Vault.Changed -= OnChanged;
        Build();
    }

    private void OnChanged(object? sender, EventArgs e) => Build();

    private void Build()
    {
        _list.Children.Clear();
        var all = Vault.Items.SelectMany(i => i.Passkeys.Select(p => (Item: i, Passkey: p))).OrderBy(x => x.Passkey.RpId).ThenBy(x => x.Passkey.UserName).ToList();
        Count = all.Count;
        int legacy = Vault.Items.Count(i => i.HasPasskey && i.Passkeys.Count == 0);
        _list.Children.Add(Ui.CardHeader(Ic.Fingerprint, "Your passkeys", Count > 0 ? Count.ToString() : null));
        if (all.Count == 0)
        {
            _list.Children.Add(Ui.Wrap(legacy > 0
                ? $"{legacy} login{(legacy == 1 ? " is" : "s are")} marked as having a passkey elsewhere (sample data), but no passkeys are kept in VaultHawk yet. Passkeys you save through the browser extension show here."
                : "No passkeys yet. When a site offers one, the VaultHawk browser extension can save it here.", muted: true, lineHeight: 20));
            return;
        }
        bool first = true;
        foreach (var (item, pk) in all)
        {
            var row = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var open = new Button { Style = Ui.S("LinkButton"), Content = "Open", Margin = new Thickness(0, 0, 12, 0) };
            open.Click += (_, _) => MainWindow.Instance?.OpenItem(item);
            actions.Children.Add(open);
            var remove = new Button { Style = Ui.S("LinkButton"), Content = "Remove" };
            remove.SetResourceReference(ForegroundProperty, "Brush.Danger");
            remove.Click += (_, _) =>
            {
                if (!Prompts.Confirm("Remove passkey?", $"The passkey for {pk.UserName} on {pk.RpId} will be deleted from VaultHawk. Make sure you can still sign in another way, and remove it from the site's security settings too.", "Remove")) return;
                Passkeys.Remove(item, pk);
                Toaster.Show("Passkey removed.");
            };
            actions.Children.Add(remove);
            DockPanel.SetDock(actions, Dock.Right);
            row.Children.Add(actions);
            row.Children.Add(Ui.Monogram(item, 34).Also(m => { m.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(m, Dock.Left); }));
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(Ui.Text($"{pk.RpName} · {pk.UserName}", size: 14, weight: FontWeights.SemiBold));
            texts.Children.Add(Ui.Text($"{pk.RpId} · made {When.Ago(pk.Created).ToLowerInvariant()}" + (pk.LastUsed is DateTime d ? $" · last used {When.Ago(d).ToLowerInvariant()}" : " · not used yet"), muted: true, size: 12));
            row.Children.Add(texts);
            var line = new Border { BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(0, 10, 0, 10), Child = row };
            line.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
            _list.Children.Add(line);
            first = false;
        }
    }
}
