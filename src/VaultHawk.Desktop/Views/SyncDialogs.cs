using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using VaultHawk.Models;
using VaultHawk.Services;
using VaultHawk.Sync;

namespace VaultHawk.Views;

/// <summary>Asks for one line of text (a collection name…).</summary>
public sealed class TextPromptDialog : DialogShell
{
    private readonly TextBox _box = new();
    public string Value { get; private set; } = "";

    public TextPromptDialog(string title, string subtitle, string label, string value, string saveText)
        : base(title, subtitle, allowDelete: false, saveText, width: 460)
    {
        HeaderGlyph = Ic.Team;
        _box.Text = value;
        AddField(label, _box, required: true);
        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
    }

    protected override string? TrySave()
    {
        Value = _box.Text.Trim();
        return Value.Length == 0 ? "Type a name." : Value.Length > 60 ? "Keep it under 60 characters." : null;
    }
}

/// <summary>Invite someone to a shared collection.</summary>
public sealed class InviteDialog : DialogShell
{
    private readonly TextBox _user = new();
    private readonly WrapPanel _role;
    public string Username { get; private set; } = "";
    public string Role { get; private set; } = "editor";

    public InviteDialog(string collection)
        : base($"Invite to {collection}", "They need an account on your VaultHawk Server. Items are encrypted to them; the server can't read them.", allowDelete: false, "Invite", width: 500)
    {
        HeaderGlyph = Ic.People;
        AddField("Username", _user, required: true);
        _role = new WrapPanel();
        SetChips(_role, [("viewer", "View only"), ("editor", "Can edit"), ("manager", "Can manage")], "editor");
        AddField("Access", _role, "Can manage: can also invite and remove people.");
        Loaded += (_, _) => _user.Focus();
    }

    protected override string? TrySave()
    {
        Username = _user.Text.Trim();
        Role = Selected(_role) ?? "editor";
        return Username.Length == 0 ? "Type their username." : null;
    }
}

/// <summary>Moves an item into a shared collection, or back into your own vault.</summary>
public sealed class ShareItemDialog : DialogShell
{
    private readonly WrapPanel _where = new();
    public string? ShareId { get; private set; }

    public ShareItemDialog(VaultItem item)
        : base("Share item", $"Move {item.Title} into a shared collection. Everyone in it can use it, depending on their access.", allowDelete: false, "Move", width: 500)
    {
        HeaderGlyph = Ic.Share;
        var options = new List<(string, string)> { ("", "Only me (my vault)") };
        foreach (var (id, s) in SyncService.State?.Shares.Where(s => Roles.CanEdit(s.Value.Role)).OrderBy(s => s.Value.Name) ?? Enumerable.Empty<KeyValuePair<string, ShareState>>())
            options.Add((id, s.Name));
        SetChips(_where, options, item.ShareId ?? "");
        AddField("Collection", _where);
        if (options.Count == 1)
            Body.Children.Add(Ui.Wrap("You don't have any shared collections yet. Make one in Sharing & family.", muted: true, size: 12.5, lineHeight: 18));
    }

    protected override string? TrySave()
    {
        var s = Selected(_where);
        ShareId = string.IsNullOrEmpty(s) ? null : s;
        return null;
    }
}

/// <summary>What changed in a shared collection.</summary>
public sealed class ShareActivityDialog : DialogShell
{
    public ShareActivityDialog(string collection, List<ShareActivity> activity)
        : base($"{collection} activity", "Who joined, left and changed things. Item contents aren't shown; the server can't read them.", allowDelete: false, "Done", width: 520)
    {
        HeaderGlyph = Ic.History;
        HideCancel();
        if (activity.Count == 0) Body.Children.Add(SyncUi.Empty("Nothing yet."));
        foreach (var a in activity.Take(60))
            Body.Children.Add(SyncUi.Row(Ic.Clock, a.Detail, $"{a.Username ?? "Someone"} · {SyncUi.Ago(a.At)}"));
    }

    protected override string? TrySave() => null;
}

/// <summary>Makes a send: text or a file, how long it lasts, view limit, optional password.</summary>
public sealed class NewSendDialog : DialogShell
{
    private readonly TextBox _name = new(), _text = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, MaxHeight = 200, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly WrapPanel _kind = new(), _lasts = new(), _views = new();
    private readonly PasswordBox _password = new();
    private readonly Button _pick = new() { Content = "Choose a file…", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly FrameworkElement _textRow, _fileRow;
    private string? _file;
    public string? Link { get; private set; }

    public NewSendDialog(string? name, string? text)
        : base("New send", "Encrypted on this PC. Only people with the link can open it, and only until it expires.", allowDelete: false, "Create link", width: 540)
    {
        HeaderGlyph = Ic.SendClock;
        _pick.Style = Ui.S("GhostButton");
        _name.Text = name ?? "";
        _text.Text = text ?? "";
        AddField("Name (only you see this)", _name, required: true);
        SetChips(_kind, [("text", "Text"), ("file", "File")], "text");
        AddField("What to send", _kind);
        _textRow = AddField("Text", _text);
        _fileRow = AddField("File", _pick, $"Up to {Protocol.MaxFileBytes / 1024 / 1024} MB.");
        ShowField(_fileRow, false);
        foreach (var c in _kind.Children.OfType<RadioButton>())
            c.Click += (_, _) => { bool file = Selected(_kind) == "file"; ShowField(_textRow, !file); ShowField(_fileRow, file); };
        _pick.Click += (_, _) =>
        {
            var d = new OpenFileDialog { Title = "Send a file" };
            if (d.ShowDialog() != true) return;
            _file = d.FileName;
            _pick.Content = System.IO.Path.GetFileName(_file);
            if (_name.Text.Trim().Length == 0) _name.Text = System.IO.Path.GetFileName(_file);
        };
        SetChips(_lasts, [("1h", "1 hour"), ("1d", "1 day"), ("7d", "7 days"), ("30d", "30 days")], "7d");
        AddField("Link expires after", _lasts);
        SetChips(_views, [("", "No limit"), ("1", "1 view"), ("5", "5 views"), ("10", "10 views")], "");
        AddField("Views", _views);
        AddField("Password (optional)", _password, "Whoever opens the link must type it. Tell them separately.");
        Loaded += (_, _) => (_name.Text.Length == 0 ? (Control)_name : _text).Focus();
    }

    protected override string? TrySave()
    {
        if (_name.Text.Trim().Length == 0) return "Give the send a name.";
        if (Selected(_kind) == "file") return _file == null ? "Choose a file." : null;
        return _text.Text.Trim().Length == 0 ? "Type what to send." : null;
    }

    protected override Task<string?>? SaveAsync() => Create();

    private async Task<string?> Create()
    {
        var lasts = Selected(_lasts) switch { "1h" => TimeSpan.FromHours(1), "1d" => TimeSpan.FromDays(1), "30d" => TimeSpan.FromDays(30), _ => TimeSpan.FromDays(7) };
        int? views = int.TryParse(Selected(_views), out int v) ? v : null;
        bool file = Selected(_kind) == "file";
        try
        {
            Link = await SyncService.CreateSendAsync(_name.Text.Trim(), file ? null : _text.Text, file ? _file : null, lasts, views, _password.Password);
            return null;
        }
        catch (SyncApiException e) { return e.Message; }
        catch (System.IO.IOException e) { return e.Message; }
    }
}

/// <summary>Adds a trusted contact for emergency access.</summary>
public sealed class EmergencyInviteDialog : DialogShell
{
    private readonly TextBox _user = new();
    private readonly WrapPanel _access = new(), _wait = new();
    public string Username { get; private set; } = "";
    public string Access { get; private set; } = "view";
    public int WaitDays { get; private set; } = 7;

    public EmergencyInviteDialog()
        : base("Add trusted contact", "Someone with an account on your VaultHawk Server who can ask for your vault in an emergency.", allowDelete: false, "Invite", width: 520)
    {
        HeaderGlyph = Ic.PersonHeart;
        AddField("Their username", _user, required: true);
        SetChips(_access, [("view", "View only"), ("takeover", "Take over")], "view");
        AddField("Access", _access, "Take over: they can also set a new password for your VaultHawk Server account.");
        SetChips(_wait, [("1", "1 day"), ("3", "3 days"), ("7", "7 days"), ("14", "14 days"), ("30", "30 days"), ("90", "90 days")], "7");
        AddField("Waiting period", _wait, "How long you have to turn a request down before they get in.");
        Loaded += (_, _) => _user.Focus();
    }

    protected override string? TrySave()
    {
        Username = _user.Text.Trim();
        Access = Selected(_access) ?? "view";
        WaitDays = int.TryParse(Selected(_wait), out int d) ? d : 7;
        return Username.Length == 0 ? "Type their username." : null;
    }
}

/// <summary>Someone else's vault, opened with emergency access: read-only.</summary>
public sealed class EmergencyVaultDialog : DialogShell
{
    public EmergencyVaultDialog(string grantor, List<VaultItem> items)
        : base($"{grantor}'s vault", $"Read-only, with emergency access. {items.Count} item{(items.Count == 1 ? "" : "s")}.", allowDelete: false, "Close", width: 620)
    {
        HeaderGlyph = Ic.PersonHeart;
        HideCancel();
        if (items.Count == 0) Body.Children.Add(SyncUi.Empty("Their vault is empty."));
        foreach (var item in items)
        {
            var buttons = new List<UIElement>();
            void CopyButton(string label, string? value, bool secret)
            {
                if (string.IsNullOrEmpty(value) || buttons.Count >= 2) return;
                var b = new Button { Style = Ui.S("LinkButton"), Content = $"Copy {label.ToLowerInvariant()}", Margin = new Thickness(12, 0, 0, 0) };
                b.Click += (_, _) => SecureClipboard.Copy(value, label, secret);
                buttons.Add(b);
            }
            CopyButton("Username", item.Username, false);
            CopyButton("Password", item.Password, true);
            foreach (var f in item.Fields.Where(f => f.Secret || f.Label is "Username" or "Email")) CopyButton(f.Label, f.Value, f.Secret);
            var row = SyncUi.Row(Ic.Key, item.Title, item.Subtitle, buttons.ToArray());
            Body.Children.Add(row);
        }
    }

    protected override string? TrySave() => null;
}

/// <summary>Takeover access: a new password for someone's VaultHawk Server account.</summary>
public sealed class TakeoverDialog : DialogShell
{
    private readonly PasswordBox _new = new(), _confirm = new();
    private readonly string _id;

    public TakeoverDialog(string grantor, string id)
        : base($"Take over {grantor}'s account", $"Sets a new password for {grantor}'s VaultHawk Server account. Their devices are signed out; sign in with the new password to use the vault.", allowDelete: false, "Set password", width: 520)
    {
        _id = id;
        UseDangerTone(Ic.KeyReset);
        AddField("New account password", _new, "At least 10 characters.", required: true);
        AddField("Type it again", _confirm, required: true);
        Loaded += (_, _) => _new.Focus();
    }

    protected override string? TrySave() =>
        _new.Password.Length < 10 ? "Use at least 10 characters." : _new.Password != _confirm.Password ? "The passwords don't match." : null;

    protected override Task<string?>? SaveAsync() => SyncService.TakeoverAsync(_id, _new.Password);
}
