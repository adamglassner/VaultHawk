using System.IO;
using System.Text.Json;

namespace VaultHawk.Services;

public static class AppTheme
{
    public const string System = "System";
    public const string Light = "Light";
    public const string Dark = "Dark";
}

/// <summary>Per-user preferences saved to %AppData%\VaultHawk\settings.json.</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = AppTheme.System;

    // Locking
    /// <summary>Lock after this many minutes without using the PC (0 = never).</summary>
    public int AutoLockMinutes { get; set; } = 15;
    public bool LockOnWindowsLock { get; set; } = true;
    public bool LockOnSleep { get; set; } = true;
    public bool LockOnMinimize { get; set; }

    /// <summary>Clear copied secrets after this many seconds (0 = never).</summary>
    public int ClipboardSeconds { get; set; } = 30;

    /// <summary>The Generator's settings, kept between runs.</summary>
    public GeneratorOptions Generator { get; set; } = new();

    /// <summary>How the Vault list is sorted: "name", "used", "edited" or "created".</summary>
    public string Sort { get; set; } = "name";

    /// <summary>Browsers whose VaultHawk extension you've allowed ("origin|browser name").</summary>
    public List<string> BrowserPairings { get; set; } = [];

    // Auto-type (fills the active window from a global hotkey)
    public bool AutoTypeEnabled { get; set; } = true;
    /// <summary>"Ctrl+Alt+A", "Ctrl+Shift+Alt+A" or "Ctrl+Alt+V".</summary>
    public string AutoTypeHotkey { get; set; } = "Ctrl+Alt+A";
    /// <summary>What gets typed: {USERNAME} {PASSWORD} {TOTP} {TAB} {ENTER} {DELAY 500} and plain text.</summary>
    public string AutoTypeSequence { get; set; } = "{USERNAME}{TAB}{PASSWORD}{ENTER}";

    // Window position and size, restored on the next start.
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>The VaultHawk Server address last signed in to (to fill in the sign-in form).</summary>
    public string? LastSyncServer { get; set; }

    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VaultHawk");
    private static string FilePath => Path.Combine(Root, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
            // Corrupt or unreadable settings fall back to defaults.
        }
        return new AppSettings();
    }

    public void Save()
    {
        if (SelfTest.IsRunning || Screenshots.IsRunning) return; // automated runs never touch real settings
        try
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Settings are a convenience; never crash over them.
        }
    }
}
