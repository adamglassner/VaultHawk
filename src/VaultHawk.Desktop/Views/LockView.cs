using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>
/// The lock screen that covers the window until the vault is unlocked. In this preview there's no master password
/// yet: the sample vault opens with any password (or none). Windows Hello and real encryption are coming soon.
/// </summary>
public sealed class LockView : UserControl
{
    private readonly PasswordBox _password;

    public LockView()
    {
        var root = new Grid();
        root.SetResourceReference(BackgroundProperty, "Brush.Lock");

        // Soft teal glow behind the card
        root.Children.Add(new Border
        {
            Width = 760, Height = 760, CornerRadius = new CornerRadius(380), Opacity = 0.35, IsHitTestVisible = false,
            Background = new RadialGradientBrush(Color.FromArgb(180, 20, 150, 158), Colors.Transparent),
        });

        var card = new Border
        {
            Width = 420, CornerRadius = new CornerRadius(22), Padding = new Thickness(40, 36, 40, 30),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 8, Opacity = 0.35 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "Brush.LockCard");
        var sp = new StackPanel();

        sp.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/vaulthawk.png")),
            Width = 76, Height = 76, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14),
        }.Also(i => RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality)));
        var title = new TextBlock { Text = "VaultHawk is locked", FontSize = 24, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
        title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        title.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        sp.Children.Add(title);
        sp.Children.Add(Ui.Text(SampleVault.Email, muted: true, size: 13).Also(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 4, 0, 24); }));

        sp.Children.Add(new TextBlock { Text = "MASTER PASSWORD", Style = Ui.S("SectionLabel") });
        _password = new PasswordBox { Margin = new Thickness(0, 0, 0, 14) };
        System.Windows.Automation.AutomationProperties.SetName(_password, "Master password");
        _password.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Unlock(); } };
        sp.Children.Add(_password);

        var unlock = new Button { Style = Ui.S("PrimaryButton"), HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(18, 11, 18, 11) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon(Ic.Unlock, 15).Also(i => i.Margin = new Thickness(0, 0, 9, 0)));
        row.Children.Add(new TextBlock { Text = "Unlock", FontSize = 14.5 });
        unlock.Content = row;
        unlock.Click += (_, _) => Unlock();
        System.Windows.Automation.AutomationProperties.SetName(unlock, "Unlock");
        sp.Children.Add(unlock);

        var hello = Ui.SoonButton("Unlocking with Windows Hello", Ic.Fingerprint, "Use Windows Hello");
        hello.HorizontalAlignment = HorizontalAlignment.Stretch;
        hello.Margin = new Thickness(0, 10, 0, 0);
        hello.Padding = new Thickness(18, 10, 18, 10);
        sp.Children.Add(hello);

        var note = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 11, 14, 12), Margin = new Thickness(0, 22, 0, 0) };
        note.SetResourceReference(Border.BackgroundProperty, "Brush.GoldSoft");
        var noteRow = new DockPanel();
        noteRow.Children.Add(Ui.Icon(Ic.Info, 15, "Brush.Gold").Also(i => { i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(0, 1, 10, 0); DockPanel.SetDock(i, Dock.Left); }));
        noteRow.Children.Add(Ui.Wrap("Preview: this opens a made-up sample vault with any password. Your real vault, encrypted with your master password, is coming soon.", size: 12.5, lineHeight: 18));
        note.Child = noteRow;
        sp.Children.Add(note);

        var links = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        links.Children.Add(Ui.SoonButton("Password hints and the recovery kit", null, "Forgot password?", "LinkButton").Also(b => DockPanel.SetDock(b, Dock.Left)));
        links.Children.Add(Ui.SoonButton("Switching accounts", null, "Switch account", "LinkButton").Also(b => DockPanel.SetDock(b, Dock.Right)));
        sp.Children.Add(links);

        card.Child = sp;
        root.Children.Add(card);

        var footer = Ui.Text($"VaultHawk {App.VersionText} · © 2026 Bytehawk Studio", size: 11.5, brushKey: "Brush.SidebarMuted");
        footer.HorizontalAlignment = HorizontalAlignment.Center;
        footer.VerticalAlignment = VerticalAlignment.Bottom;
        footer.Margin = new Thickness(0, 0, 0, 18);
        footer.Opacity = 0.75;
        root.Children.Add(footer);

        Content = root;
        Loaded += (_, _) => _password.Focus();
    }

    public void Unlock()
    {
        _password.Clear();
        Vault.Unlock();
    }
}
