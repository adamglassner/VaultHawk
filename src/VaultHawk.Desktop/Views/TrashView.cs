using System.Windows;
using System.Windows.Controls;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>The Trash: deleted items stay for 30 days and can be restored or deleted for good.</summary>
public sealed class TrashView : UserControl
{
    private readonly StackPanel _list = new();
    private readonly Button _empty;

    public TrashView()
    {
        var root = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        _empty = new Button { Style = Ui.S("GhostButton"), VerticalAlignment = VerticalAlignment.Center };
        var emptyRow = new StackPanel { Orientation = Orientation.Horizontal };
        emptyRow.Children.Add(Ui.Icon(Ic.Delete, 14, "Brush.Danger").Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        emptyRow.Children.Add(Ui.Text("Empty trash", brushKey: "Brush.Danger"));
        _empty.Content = emptyRow;
        _empty.Click += (_, _) =>
        {
            int n = Vault.Trashed.Count;
            if (!Prompts.Confirm("Empty the Trash?", $"{n} item{(n == 1 ? "" : "s")} will be deleted for good. This can't be undone.", "Delete forever")) return;
            Vault.EmptyTrash();
            Toaster.Show("Trash emptied.");
        };
        DockPanel.SetDock(_empty, Dock.Right);
        header.Children.Add(_empty);
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Delete, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Trash", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = $"Deleted items stay here for {Vault.TrashDays} days, then they're cleared for good.", Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        root.Children.Add(header);
        root.Children.Add(Ui.Card(_list));
        Content = root;

        Vault.Changed += OnChanged;
        Unloaded += (_, _) => Vault.Changed -= OnChanged;
        Build();
    }

    private void OnChanged(object? sender, EventArgs e) => Build();

    /// <summary>Items listed right now (self-test).</summary>
    public int Count { get; private set; }

    private void Build()
    {
        _list.Children.Clear();
        var items = Vault.Trashed;
        Count = items.Count;
        _empty.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (items.Count == 0)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 30, 0, 30), HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(Ui.Icon(Ic.Delete, 30, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center));
            sp.Children.Add(Ui.Text("The Trash is empty", size: 15, weight: FontWeights.SemiBold).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 12, 0, 4); }));
            sp.Children.Add(Ui.Text("Items you delete show up here.", muted: true).Also(t => t.HorizontalAlignment = HorizontalAlignment.Center));
            _list.Children.Add(sp);
            return;
        }
        bool first = true;
        foreach (var item in items)
        {
            var row = new DockPanel();
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var restore = new Button { Style = Ui.S("GhostButton"), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 6, 12, 6), MinHeight = 32 };
            var rr = new StackPanel { Orientation = Orientation.Horizontal };
            rr.Children.Add(Ui.Icon(Ic.ArrowLeft, 13).Also(i => i.Margin = new Thickness(0, 0, 7, 0)));
            rr.Children.Add(new TextBlock { Text = "Restore" });
            restore.Content = rr;
            var target = item;
            restore.Click += (_, _) => { Vault.Restore(target); Toaster.Show($"{target.Title} is back in your vault."); };
            actions.Children.Add(restore);
            var delete = new Button { Style = Ui.S("LinkButton"), Content = "Delete forever" };
            delete.SetResourceReference(ForegroundProperty, "Brush.Danger");
            delete.Click += (_, _) =>
            {
                if (!Prompts.Confirm("Delete forever?", $"\"{target.Title}\" will be deleted for good. This can't be undone.", "Delete forever")) return;
                Vault.DeleteForever(target);
            };
            actions.Children.Add(delete);
            DockPanel.SetDock(actions, Dock.Right);
            row.Children.Add(actions);
            row.Children.Add(Ui.Monogram(item, 34).Also(m => { m.Margin = new Thickness(0, 0, 12, 0); m.Opacity = 0.75; DockPanel.SetDock(m, Dock.Left); }));
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(Ui.Text(item.Title, size: 14, weight: FontWeights.SemiBold));
            int left = Math.Max(0, Vault.TrashDays - (int)(DateTime.Now - item.Deleted!.Value).TotalDays);
            texts.Children.Add(Ui.Text($"{item.KindInfo.Name} · deleted {When.Ago(item.Deleted.Value).ToLowerInvariant()} · cleared in {left} day{(left == 1 ? "" : "s")}", muted: true, size: 12));
            row.Children.Add(texts);
            var line = new Border { BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(0, 10, 0, 10), Child = row };
            line.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
            _list.Children.Add(line);
            first = false;
        }
    }
}
