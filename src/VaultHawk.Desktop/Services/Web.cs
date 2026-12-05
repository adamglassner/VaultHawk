using System.Diagnostics;

namespace VaultHawk.Services;

/// <summary>Opens web pages in the default browser (http and https only, so a saved "website" can't run anything).</summary>
public static class Web
{
    /// <summary>The last address opened (the self-test checks this instead of starting a browser).</summary>
    public static string? LastOpened { get; private set; }

    public static bool Open(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var u = url.Trim();
        if (!u.Contains("://")) u = "https://" + u;
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            Toaster.Show("Only http and https websites can be opened.");
            return false;
        }
        LastOpened = uri.AbsoluteUri;
        if (SelfTest.IsRunning || Screenshots.IsRunning) return true;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            Toaster.Show("Couldn't open the website: " + ex.Message);
            return false;
        }
    }
}
