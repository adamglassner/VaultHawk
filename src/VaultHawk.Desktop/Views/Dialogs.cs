using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>"Are you sure?" for deleting things. Red badge.</summary>
public sealed class ConfirmDialog : DialogShell
{
    public ConfirmDialog(string title, string message, string confirmText, bool danger = true)
        : base(title, "", allowDelete: false, confirmText, width: 460)
    {
        if (danger) UseDangerTone();
        Body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 0, 0, 10) });
    }

    protected override string? TrySave() => null;
}

/// <summary>A message with a single OK button.</summary>
public sealed class InfoDialog : DialogShell
{
    public InfoDialog(string title, string message, string glyph)
        : base(title, "", allowDelete: false, "OK", width: 480)
    {
        HeaderGlyph = glyph;
        HideCancel();
        Body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 0, 0, 10) });
    }

    protected override string? TrySave() => null;
}

/// <summary>Earlier passwords for a login (or Wi-Fi network), newest first, each hidden until shown.</summary>
public sealed class PasswordHistoryDialog : DialogShell
{
    public PasswordHistoryDialog(VaultItem item)
        : base("Password history", $"Earlier passwords for {item.Title}. VaultHawk keeps the last ten.", allowDelete: false, "Done", width: 520)
    {
        HeaderGlyph = Ic.History;
        HideCancel();
        if (item.PasswordHistory.Count == 0)
            Body.Children.Add(new TextBlock { Text = "No earlier passwords yet. When you change this password, the old one is kept here.", TextWrapping = TextWrapping.Wrap, LineHeight = 21, Margin = new Thickness(0, 0, 0, 10) }
                .Also(t => t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted")));
        foreach (var entry in item.PasswordHistory)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var value = new TextBlock { Text = new string('•', 12), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var show = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(8), MinHeight = 32, MinWidth = 32, ToolTip = "Show", Content = Ui.Icon(Ic.Eye, 15, "Brush.TextMuted") };
            bool shown = false;
            show.Click += (_, _) =>
            {
                shown = !shown;
                value.Text = shown ? entry.Password : new string('•', 12);
                show.Content = Ui.Icon(shown ? Ic.EyeOff : Ic.Eye, 15, "Brush.TextMuted");
            };
            var copy = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(8), MinHeight = 32, MinWidth = 32, ToolTip = "Copy", Content = Ui.Icon(Ic.Copy, 15, "Brush.TextMuted") };
            copy.Click += (_, _) => SecureClipboard.Copy(entry.Password, "Old password");
            buttons.Children.Add(show);
            buttons.Children.Add(copy);
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(value);
            texts.Children.Add(Ui.Text($"Replaced {When.Full(entry.Replaced)}", muted: true, size: 12));
            row.Children.Add(texts);
            var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 6, 0, 8), Child = row };
            line.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
            Body.Children.Add(line);
        }
    }

    protected override string? TrySave() => null;
}

/// <summary>Shortcuts for the dialogs used around the app. The self-test never shows dialogs.</summary>
public static class Prompts
{
    public static bool Confirm(string title, string message, string confirmText, bool danger = true) =>
        SelfTest.IsRunning || Screenshots.IsRunning || new ConfirmDialog(title, message, confirmText, danger).ShowDialog() == true;

    public static void Info(string title, string message, string glyph)
    {
        if (SelfTest.IsRunning || Screenshots.IsRunning) return;
        new InfoDialog(title, message, glyph).ShowDialog();
    }
}
