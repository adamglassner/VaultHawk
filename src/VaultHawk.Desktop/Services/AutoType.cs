using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using VaultHawk.Models;

namespace VaultHawk.Services;

/// <summary>
/// Auto-type: press the hotkey (Ctrl+Alt+A by default) in any app or browser sign-in window and VaultHawk types the
/// matching login's username and password into it. It matches the window's title against item names and website
/// addresses; when more than one login fits, it asks which. Typing uses Windows' SendInput with Unicode characters,
/// so it works with any keyboard layout. The sequence is set in Settings.
/// </summary>
public static class AutoType
{
    private const int HotkeyId = 0x5648; // "VH"
    private const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion u; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    private const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;
    private const ushort VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;

    public static readonly string[] Hotkeys = ["Ctrl+Alt+A", "Ctrl+Shift+Alt+A", "Ctrl+Alt+V", "Ctrl+Shift+Alt+V"];

    private static IntPtr _hwnd;
    private static HwndSource? _source;
    private static IntPtr _lastOther;

    /// <summary>The last window (not VaultHawk) that was in front, for "Auto-type into the last window".</summary>
    public static void NoteForeground()
    {
        var fg = GetForegroundWindow();
        GetWindowThreadProcessId(fg, out uint pid);
        if (fg != IntPtr.Zero && pid != (uint)Environment.ProcessId) _lastOther = fg;
    }

    /// <summary>Registers (or re-registers) the global hotkey for this window. Returns false if another app has it.</summary>
    public static bool Register(Window window)
    {
        Unregister();
        if (!App.Settings.AutoTypeEnabled || SelfTest.IsRunning || Screenshots.IsRunning) return true;
        _hwnd = new WindowInteropHelper(window).EnsureHandle();
        _source ??= HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(Hook);
        var (mods, vk) = ParseHotkey(App.Settings.AutoTypeHotkey);
        return RegisterHotKey(_hwnd, HotkeyId, mods | MOD_NOREPEAT, vk);
    }

    public static void Unregister()
    {
        if (_hwnd != IntPtr.Zero) UnregisterHotKey(_hwnd, HotkeyId);
        _source?.RemoveHook(Hook);
    }

    public static (uint Mods, uint Vk) ParseHotkey(string text)
    {
        uint mods = 0, vk = 'A';
        foreach (var part in text.Split('+'))
        {
            switch (part.Trim().ToLowerInvariant())
            {
                case "ctrl": mods |= MOD_CONTROL; break;
                case "alt": mods |= MOD_ALT; break;
                case "shift": mods |= MOD_SHIFT; break;
                case var k when k.Length == 1: vk = char.ToUpperInvariant(k[0]); break;
            }
        }
        return (mods, vk);
    }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_HOTKEY = 0x0312;
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            _ = OnHotkeyAsync();
        }
        return IntPtr.Zero;
    }

    private static string WindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>Logins whose name or website appears in a window title, best matches first.</summary>
    public static List<VaultItem> Match(string windowTitle, IEnumerable<VaultItem> items)
    {
        var title = windowTitle.ToLowerInvariant();
        var scored = new List<(VaultItem Item, int Score)>();
        foreach (var i in items.Where(i => i.Kind == ItemKind.Login && (i.Username != null || i.Password != null)))
        {
            int score = 0;
            if (Importer.HostOf(i.Website) is { } host)
            {
                if (title.Contains(host.ToLowerInvariant())) score = Math.Max(score, 3);
                // "mail.northwind.example" → "northwind"
                var parts = host.Split('.');
                var main = parts.Length >= 2 ? parts[^2] : parts[0];
                if (main.Length >= 4 && Regex.IsMatch(title, $@"\b{Regex.Escape(main.ToLowerInvariant())}\b")) score = Math.Max(score, 2);
            }
            if (i.Title.Length >= 3 && title.Contains(i.Title.ToLowerInvariant())) score = Math.Max(score, 2);
            if (score > 0) scored.Add((i, score));
        }
        return scored.OrderByDescending(s => s.Score).ThenByDescending(s => s.Item.LastUsed).Select(s => s.Item).ToList();
    }

    private static async Task OnHotkeyAsync()
    {
        var target = GetForegroundWindow();
        string title = WindowTitle(target);
        if (Vault.IsLocked)
        {
            MainWindow.Instance?.BringToFront();
            Toaster.Show("Unlock VaultHawk first, then press the auto-type keys again.");
            return;
        }
        var matches = Match(title, Vault.Items);
        VaultItem? item;
        if (matches.Count == 1) item = matches[0];
        else
        {
            var picker = new Views.AutoTypePicker(title, matches.Count > 0 ? matches : Vault.Items.Where(i => i.Kind == ItemKind.Login).OrderByDescending(i => i.LastUsed).ToList());
            if (picker.ShowDialog() != true || picker.Chosen == null) return;
            item = picker.Chosen;
        }
        await TypeAsync(target, item);
    }

    /// <summary>Hides VaultHawk and types the item into the window that was in front before it.</summary>
    public static async void TypeIntoPreviousWindow(VaultItem item)
    {
        if (_lastOther == IntPtr.Zero) { Toaster.Show("Click into the sign-in window first, then come back and choose Auto-type, or use the auto-type keys."); return; }
        MainWindow.Instance!.WindowState = WindowState.Minimized;
        await Task.Delay(250);
        await TypeAsync(_lastOther, item);
    }

    /// <summary>Turns a sequence like "{USERNAME}{TAB}{PASSWORD}{ENTER}" into steps (text, keys and pauses).</summary>
    public static List<(string Kind, string Value)> Parse(string sequence, VaultItem item)
    {
        var steps = new List<(string, string)>();
        foreach (System.Text.RegularExpressions.Match m in Regex.Matches(sequence, @"\{([A-Z]+)(?: (\d+))?\}|[^{]+|\{", RegexOptions.IgnoreCase))
        {
            if (!m.Groups[1].Success) { steps.Add(("text", m.Value)); continue; }
            switch (m.Groups[1].Value.ToUpperInvariant())
            {
                case "USERNAME": steps.Add(("text", item.Username ?? "")); break;
                case "PASSWORD": steps.Add(("text", item.Password ?? "")); break;
                case "TOTP": if (item.TotpSecret != null) steps.Add(("text", Totp.Now(item.TotpSecret))); break;
                case "URL": steps.Add(("text", item.Website ?? "")); break;
                case "TAB": steps.Add(("key", "tab")); break;
                case "ENTER": steps.Add(("key", "enter")); break;
                case "DELAY": steps.Add(("delay", m.Groups[2].Success ? m.Groups[2].Value : "300")); break;
                default: steps.Add(("text", m.Value)); break;
            }
        }
        return steps;
    }

    private static async Task TypeAsync(IntPtr target, VaultItem item)
    {
        // Wait for the hotkey's Ctrl/Alt/Shift to be let go, or they'd mix with the typing.
        for (int i = 0; i < 40 && ((GetAsyncKeyState(VK_CONTROL) | GetAsyncKeyState(VK_MENU) | GetAsyncKeyState(VK_SHIFT)) & 0x8000) != 0; i++)
            await Task.Delay(25);
        SetForegroundWindow(target);
        await Task.Delay(120);
        if (GetForegroundWindow() != target) { Toaster.Show("Couldn't switch to that window to type into it."); return; }

        foreach (var (kind, value) in Parse(App.Settings.AutoTypeSequence, item))
        {
            if (GetForegroundWindow() != target) { Toaster.Show("Auto-type stopped because another window came to the front."); return; }
            switch (kind)
            {
                case "text": SendText(value); break;
                case "key": SendKey(value == "tab" ? VK_TAB : VK_RETURN); break;
                case "delay": await Task.Delay(Math.Clamp(int.Parse(value), 0, 10000)); break;
            }
            await Task.Delay(30);
        }
        Vault.Touch(item);
    }

    private static void SendText(string text)
    {
        var inputs = new List<INPUT>();
        foreach (char c in text)
        {
            if (c == '\n') { inputs.AddRange(Key(VK_RETURN)); continue; }
            if (c == '\r') continue;
            inputs.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = KEYEVENTF_UNICODE } } });
            inputs.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } });
        }
        if (inputs.Count > 0) SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    private static IEnumerable<INPUT> Key(ushort vk) =>
    [
        new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk } } },
        new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = KEYEVENTF_KEYUP } } },
    ];

    private static void SendKey(ushort vk)
    {
        var arr = Key(vk).ToArray();
        SendInput((uint)arr.Length, arr, Marshal.SizeOf<INPUT>());
    }
}
