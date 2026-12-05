using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using VaultHawk.Models;
using VaultHawk.Services;

namespace VaultHawk.Views;

/// <summary>The password generator: passwords, passphrases and PINs from the system's cryptographic random number
/// generator, with the real strength of the chosen options and a list of what was generated this session.</summary>
public sealed class GeneratorView : UserControl
{
    /// <summary>Kept for the session, so leaving the page and coming back keeps the settings and history.</summary>
    private static GeneratorOptions SessionOptions => App.Settings.Generator;
    private static readonly List<string> History = [];

    private readonly TextBlock _output;
    private readonly StackPanel _strength = new() { Orientation = Orientation.Horizontal };
    private readonly ContentControl _optionsHost = new() { Focusable = false };
    private readonly StackPanel _history = new();

    /// <summary>The generator's current settings (also used by the Generate button in the item editor).</summary>
    public static GeneratorOptions Options => SessionOptions;
    public string Current { get; private set; } = "";

    public GeneratorView()
    {
        var root = new StackPanel();

        // Title
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
        var tile = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 16, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Brush.AccentSoft");
        tile.Child = Ui.Icon(Ic.Password, 24, "Brush.Accent").Also(i => i.HorizontalAlignment = HorizontalAlignment.Center);
        header.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Generator", Style = Ui.S("PageTitle") });
        titles.Children.Add(new TextBlock { Text = ModuleCatalog.Generator.Tagline, Style = Ui.S("Muted"), FontSize = 14, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(titles);
        root.Children.Add(header);

        // Output card
        var outCard = new StackPanel();
        var modes = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
        foreach (var (mode, label, glyph) in new[] { (GeneratorMode.Password, "Password", Ic.Password), (GeneratorMode.Passphrase, "Passphrase", Ic.TextT), (GeneratorMode.Pin, "PIN", Ic.NumberSymbol) })
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(Ui.Icon(glyph, 13).Also(i => i.Margin = new Thickness(0, 0, 7, 0)));
            content.Children.Add(new TextBlock { Text = label });
            var r = new RadioButton { Style = Ui.S("ChipRadio"), Content = content, GroupName = "GenMode", IsChecked = SessionOptions.Mode == mode };
            var m = mode;
            r.Checked += (_, _) => SetMode(m);
            modes.Children.Add(r);
        }
        outCard.Children.Add(modes);

        var outBox = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(20, 18, 14, 18), MinHeight = 76 };
        outBox.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        var outDock = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var regen = new Button { Style = Ui.S("GhostButton"), ToolTip = "Generate another", Margin = new Thickness(10, 0, 8, 0), Content = Ui.Icon(Ic.Refresh, 16) };
        System.Windows.Automation.AutomationProperties.SetName(regen, "Generate another");
        regen.Click += (_, _) => Regenerate();
        buttons.Children.Add(regen);
        var copy = new Button { Style = Ui.S("PrimaryButton") };
        var copyRow = new StackPanel { Orientation = Orientation.Horizontal };
        copyRow.Children.Add(Ui.Icon(Ic.Copy, 15).Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        copyRow.Children.Add(new TextBlock { Text = "Copy" });
        copy.Content = copyRow;
        copy.Click += (_, _) => SecureClipboard.Copy(Current, SessionOptions.Mode == GeneratorMode.Pin ? "PIN" : "Password");
        buttons.Children.Add(copy);
        var saveAs = new Button { Style = Ui.S("GhostButton"), Margin = new Thickness(8, 0, 0, 0), ToolTip = "Start a new login with this password" };
        var saveRow = new StackPanel { Orientation = Orientation.Horizontal };
        saveRow.Children.Add(Ui.Icon(Ic.Add, 14).Also(i => i.Margin = new Thickness(0, 0, 8, 0)));
        saveRow.Children.Add(new TextBlock { Text = "New login" });
        saveAs.Content = saveRow;
        saveAs.Click += (_, _) => MainWindow.Instance?.NewItem(ItemKind.Login, Current);
        buttons.Children.Add(saveAs);
        DockPanel.SetDock(buttons, Dock.Right);
        outDock.Children.Add(buttons);
        _output = new TextBlock { FontSize = 22, FontFamily = new FontFamily("Cascadia Mono, Consolas"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        _output.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        outDock.Children.Add(_output);
        outBox.Child = outDock;
        outCard.Children.Add(outBox);
        _strength.Margin = new Thickness(2, 14, 0, 0);
        outCard.Children.Add(_strength);
        root.Children.Add(Ui.Card(outCard, new Thickness(24, 22, 24, 20)).Also(c => c.Margin = new Thickness(0, 0, 0, 18)));

        // Options + history
        var lower = new Grid();
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        lower.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var opts = new StackPanel();
        opts.Children.Add(Ui.CardHeader(Ic.Options, "Options"));
        opts.Children.Add(_optionsHost);
        lower.Children.Add(Ui.Card(opts).At(0));

        var hist = new StackPanel();
        hist.Children.Add(Ui.CardHeader(Ic.History, "Generated this session", null,
            new Button { Style = Ui.S("LinkButton"), Content = "Clear" }.Also(b => b.Click += (_, _) => { History.Clear(); BuildHistory(); })));
        hist.Children.Add(_history);
        hist.Children.Add(Ui.Wrap("Only kept until VaultHawk closes.", muted: true, size: 12, lineHeight: 17).Also(t => t.Margin = new Thickness(0, 12, 0, 0)));
        lower.Children.Add(Ui.Card(hist).At(2));
        root.Children.Add(lower);

        Content = root;
        BuildOptions();
        Regenerate();
    }

    public void SetMode(GeneratorMode mode)
    {
        SessionOptions.Mode = mode;
        BuildOptions();
        Regenerate();
    }

    public void Regenerate()
    {
        App.Settings.Save();
        Current = PasswordGenerator.Generate(SessionOptions);
        ShowOutput();
        History.Remove(Current);
        History.Insert(0, Current);
        if (History.Count > 8) History.RemoveAt(History.Count - 1);
        BuildHistory();
    }

    /// <summary>Digits in the accent color and symbols in gold, like most password managers, so they're easy to read out.</summary>
    private void ShowOutput()
    {
        _output.Inlines.Clear();
        foreach (char c in Current)
        {
            var run = new Run(c.ToString());
            if (char.IsDigit(c)) run.SetResourceReference(TextElement.ForegroundProperty, "Brush.Accent");
            else if (!char.IsLetter(c)) run.SetResourceReference(TextElement.ForegroundProperty, "Brush.Gold");
            _output.Inlines.Add(run);
        }

        _strength.Children.Clear();
        double bits = PasswordGenerator.Bits(SessionOptions);
        int score = bits switch { < 28 => 0, < 40 => 1, < 60 => 2, < 80 => 3, _ => 4 };
        string label = score switch { 0 => "Very weak", 1 => "Weak", 2 => "Fair", 3 => "Strong", _ => "Very strong" };
        var s = new Strength(score, bits, label, PasswordStrength.CrackTime(bits));
        _strength.Children.Add(Ui.StrengthMeter(s, 200));
        _strength.Children.Add(Ui.Text($"{bits:0} bits · about {s.CrackTime} to crack with a fast offline attack", muted: true, size: 12.5).Also(t => t.Margin = new Thickness(14, 0, 0, 0)));
        if (SessionOptions.Mode == GeneratorMode.Pin)
            _strength.Children.Add(Ui.Badge("PINs are for devices that lock out wrong guesses", "Brush.Warn", "Brush.WarnSoft", Ic.Info).Also(b => b.Margin = new Thickness(12, 0, 0, 0)));
    }

    private void BuildHistory()
    {
        _history.Children.Clear();
        if (History.Count == 0)
        {
            _history.Children.Add(Ui.Text("Nothing yet.", muted: true));
            return;
        }
        foreach (var h in History)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var b = new Button { Style = Ui.S("BaseButton"), Padding = new Thickness(6), MinHeight = 28, MinWidth = 28, ToolTip = "Copy", Content = Ui.Icon(Ic.Copy, 13, "Brush.TextMuted") };
            System.Windows.Automation.AutomationProperties.SetName(b, "Copy");
            var value = h;
            b.Click += (_, _) => SecureClipboard.Copy(value, "Password");
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
            row.Children.Add(Ui.Text(h, size: 13).Also(t => t.FontFamily = new FontFamily("Cascadia Mono, Consolas")));
            _history.Children.Add(row);
        }
    }

    private void BuildOptions()
    {
        var o = SessionOptions;
        var sp = new StackPanel();
        switch (o.Mode)
        {
            case GeneratorMode.Password:
                sp.Children.Add(SliderRow("Length", 8, 64, o.Length, v => o.Length = v));
                sp.Children.Add(Check("Uppercase (A–Z)", o.Upper, v => o.Upper = v));
                sp.Children.Add(Check("Lowercase (a–z)", o.Lower, v => o.Lower = v));
                sp.Children.Add(Check("Numbers (0–9)", o.Digits, v => o.Digits = v));
                sp.Children.Add(Check($"Symbols ({PasswordGenerator.SymbolSet})", o.Symbols, v => o.Symbols = v));
                sp.Children.Add(Check("Avoid look-alikes (I, l, 1, O, 0)", o.AvoidAmbiguous, v => o.AvoidAmbiguous = v));
                break;
            case GeneratorMode.Passphrase:
                sp.Children.Add(SliderRow("Words", 3, 10, o.Words, v => o.Words = v));
                var seps = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
                seps.Children.Add(Ui.Text("Separator", size: 13.5).Also(t => { t.Width = 90; t.Margin = new Thickness(0, 0, 0, 8); }));
                foreach (var (sep, name) in new[] { ("-", "Hyphen"), (" ", "Space"), (".", "Period"), ("_", "Underscore"), ("", "None") })
                {
                    var r = new RadioButton { Style = Ui.S("ChipRadio"), Content = name, GroupName = "Sep", IsChecked = o.Separator == sep };
                    var s = sep;
                    r.Checked += (_, _) => { o.Separator = s; Regenerate(); };
                    seps.Children.Add(r);
                }
                sp.Children.Add(seps);
                sp.Children.Add(Check("Capitalize each word", o.Capitalize, v => o.Capitalize = v));
                sp.Children.Add(Check("Add a number", o.IncludeNumber, v => o.IncludeNumber = v));
                sp.Children.Add(Ui.Wrap($"Words come from a built-in list of {Wordlist.Count} short, common words.", muted: true, size: 12).Also(t => t.Margin = new Thickness(0, 8, 0, 0)));
                break;
            default:
                sp.Children.Add(SliderRow("Digits", 4, 12, o.PinLength, v => o.PinLength = v));
                break;
        }
        _optionsHost.Content = sp;
    }

    private FrameworkElement SliderRow(string label, int min, int max, int value, Action<int> set)
    {
        var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var number = Ui.Text(value.ToString(), size: 15, weight: FontWeights.SemiBold).Also(t => { t.Width = 34; t.TextAlignment = TextAlignment.Right; });
        DockPanel.SetDock(number, Dock.Right);
        dock.Children.Add(number);
        dock.Children.Add(Ui.Text(label, size: 13.5).Also(t => { t.Width = 90; DockPanel.SetDock(t, Dock.Left); }));
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, e) =>
        {
            int v = (int)Math.Round(e.NewValue);
            number.Text = v.ToString();
            set(v);
            Regenerate();
        };
        dock.Children.Add(slider);
        return dock;
    }

    private CheckBox Check(string label, bool value, Action<bool> set)
    {
        var c = new CheckBox { Content = label, IsChecked = value };
        c.Checked += (_, _) => { set(true); Regenerate(); };
        c.Unchecked += (_, _) =>
        {
            set(false);
            var o = SessionOptions;
            // Keep at least one character set on.
            if (o.Mode == GeneratorMode.Password && !o.Upper && !o.Lower && !o.Digits && !o.Symbols)
            {
                set(true);
                c.IsChecked = true;
                Toaster.Show("Keep at least one kind of character.");
                return;
            }
            Regenerate();
        };
        return c;
    }
}
