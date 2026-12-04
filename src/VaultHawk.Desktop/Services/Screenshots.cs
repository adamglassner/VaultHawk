using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VaultHawk.Models;
using VaultHawk.Views;

namespace VaultHawk.Services;

/// <summary>
/// <c>VaultHawk.exe --screenshots &lt;folder&gt;</c>: captures the lock screen, every page and a few vault items, in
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

            Vault.Lock();
            await Capture(window, $"{n++:00}-lock-{m}");
            Vault.Unlock();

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
