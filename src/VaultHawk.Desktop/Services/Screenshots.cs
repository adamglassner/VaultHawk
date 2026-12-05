using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VaultHawk.Models;
using VaultHawk.Views;

namespace VaultHawk.Services;

/// <summary>
/// <c>VaultHawk.exe --screenshots &lt;folder&gt;</c>: captures the create and unlock screens, every page, vault items, the editor and the Trash, in
/// light and dark mode, as PNGs, then exits. Used by CI to publish screenshots.
/// </summary>
public static class Screenshots
{
    public static string? OutputFolder { get; set; }
    public static bool IsRunning => OutputFolder != null;

    private const double Width = 1440, Height = 920, Scale = 1.25;
    private static int _failures;

    public static async Task<int> RunAsync(MainWindow window)
    {
        Directory.CreateDirectory(OutputFolder!);
        window.WindowState = WindowState.Normal;
        window.Left = 0; window.Top = 0;
        window.Width = Width; window.Height = Height;
        await SelfTest.Idle();

        int n = 1;
        foreach (var mode in new[] { AppTheme.Light, AppTheme.Dark })
        {
            App.ApplyTheme(mode);
            string m = mode.ToLowerInvariant();

            // The lock screen: first run (create), then unlocking an existing vault
            Vault.Lock();
            if (File.Exists(Vault.FilePath)) File.Delete(Vault.FilePath);
            window.LockHost.Content = new LockView();
            await Capture(window, $"{n++:00}-create-vault-{m}");
            await Vault.CreateAsync("otter-lamp-violet-canyon", KdfParams.NewForTests());
            await SelfTest.Idle();
            window.GoTo("home", force: true);
            await Capture(window, $"{n++:00}-new-vault-home-{m}");
            Vault.Lock();
            await Capture(window, $"{n++:00}-unlock-{m}");
            Vault.OpenSample();
            foreach (var module in ModuleCatalog.All)
            {
                window.GoTo(module.Key, force: true);
                await Capture(window, $"{n++:00}-{module.Key}-{m}");
            }

            foreach (var id in new[] { "codeforge", "card-brightline", "identity", "wifi-home", "ssh-homeserver" })
            {
                window.OpenItem(Vault.Find(id)!);
                await Capture(window, $"{n++:00}-item-{id}-{m}");
            }

            window.OpenItem(Vault.Find("router")!);
            if (window.CurrentPage is VaultView v) v.ToggleReveal("Password");
            await Capture(window, $"{n++:00}-item-router-revealed-{m}");

            // The editor: editing a login, and a new card
            window.OpenItem(Vault.Find("codeforge")!);
            if (window.CurrentPage is VaultView ve) ve.BeginEdit();
            await Capture(window, $"{n++:00}-edit-login-{m}");
            if (window.CurrentPage is VaultView vc) { vc.LeaveEditor(); }
            window.NewItem(ItemKind.Card);
            await Capture(window, $"{n++:00}-new-card-{m}");
            if (window.CurrentPage is VaultView vn) vn.LeaveEditor();

            // The Trash with a couple of items in it
            var trashed = new[] { Vault.Find("harbor-hardware")!, Vault.Find("wifi-guest")! };
            foreach (var t in trashed) Vault.Trash(t);
            window.GoTo("trash", force: true);
            await Capture(window, $"{n++:00}-trash-full-{m}");
            foreach (var t in trashed) Vault.Restore(t);
        }
        return _failures;
    }

    private static string Slug(string title) => System.Text.RegularExpressions.Regex.Replace(title.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

    private static async Task Capture(Window window, string name)
    {
        try
        {
            await SelfTest.Idle();
            await Task.Delay(150);
            await SelfTest.Idle();
            var root = (FrameworkElement)window.Content;
            var bmp = new RenderTargetBitmap((int)(root.ActualWidth * Scale), (int)(root.ActualHeight * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            bmp.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var file = File.Create(Path.Combine(OutputFolder!, name + ".png"));
            png.Save(file);
        }
        catch (Exception ex)
        {
            _failures++;
            File.WriteAllText(Path.Combine(OutputFolder!, name + ".error.txt"), ex.ToString());
        }
    }
}
