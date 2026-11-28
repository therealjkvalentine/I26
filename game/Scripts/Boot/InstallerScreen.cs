using Godot;
using I76.Formats.Installers;
using I76.Formats.Input;

namespace I76.Game.Boot;

/// <summary>
/// The no-install page, in the port's own 70s dress (no 1997 art, sound or font: a palette, stripes and Roboto Bold from
/// game/Fonts). It opens on "Looking for Interstate '76..." while the player's Downloads folder is searched for a GOG offline
/// installer (DownloadsScan); one found is offered as "Unpack and play". Otherwise: "I have the GOG installer..." (pick a
/// setup_*.exe, extracted as before into i76/ or nitro/ next to the executable or in the local user folder), "I have the game in
/// a folder..." (checked by GameFolder; offered as a private copy into the local user folder's i76/ or nitro/, where every start
/// looks, or played from where it is for this run only: nothing is remembered), "Where do I get it?" (GOG, opened in the browser)
/// and "Details" (the places checked). --from-installer and the chooser's installer-only game use the same page for the
/// extraction. Mouse, keyboard (arrows, Enter, Esc) and pad (D-pad, A, B) all work. Copy and extraction run on a worker
/// thread; their progress is polled here, on the main thread.
/// Capture hooks (docs/dev-hooks.md): I76_DOWNLOADS, I76_PICK_FOLDER, I76_SEARCH_HOLD_MS, I76_FIRST_RUN_KEYS.
/// </summary>
public partial class InstallerScreen : CanvasLayer
{
    /// <summary>The no-install text for the log (null when started from --from-installer or the chooser).</summary>
    public string? Message { get; init; }
    /// <summary>The folders the start-up search looked at (Details).</summary>
    public IReadOnlyList<string> Checked { get; init; } = [];
    /// <summary>Called on the main thread with the install folder.</summary>
    public Action<string>? OnInstalled { get; init; }
    /// <summary>Started from the game chooser: a failed or cancelled extraction offers "Back" to it.</summary>
    public Action? OnBack { get; init; }
    /// <summary>--from-installer: the installer to extract at once, and --to's folder.</summary>
    public string? AutoInstaller { get; init; }
    public string? AutoTarget { get; init; }

    /// <summary>Set once --from-installer was handled this run (Main's _Ready runs again at each scene reload).</summary>
    public static bool CommandLineHandled;

    /// <summary>An extraction or copy is running (the game's keys, Esc's quit among them, wait).</summary>
    public static bool Busy { get; private set; }

    public const string StoreUrl = "https://www.gog.com/en/game/interstate76";

    /// <summary>The project's notice, as README.md and the release README give it (ProjectNoticeTests keeps them alike).</summary>
    public const string Notice =
        "I26 is an unofficial, fan-made engine for Interstate '76. It is not affiliated with, endorsed by or sponsored by Activision or Microsoft. " +
        "Interstate '76 and related names are trademarks of their respective owners. I26 contains none of the game's data: to play, you need your own purchased copy of the game.";

    // the palette: a 70s dashboard, browns with orange, amber and rust stripes
    static readonly Color Ground = new("1c110b"), Panel = new("2e1c12"), Cream = new("f4e4c1"), Amber = new("f0a830"),
        Orange = new("e0701e"), Rust = new("b2401f"), Dim = new("c9b393");

    private Control _root = null!;
    private Label _title = null!, _text = null!, _hint = null!;
    private ProgressBar _bar = null!;
    private VBoxContainer _buttons = null!;
    private ScrollContainer _scroll = null!;
    private Label _details = null!;
    private float _k = 1;
    private FontFile? _font;
    private Action? _back;

    private GogInstaller? _installer;
    private string? _target;
    private bool _targetChosen;
    private Task<GogExtractResult>? _task;
    private string _working = "";
    private CancellationTokenSource? _cancel;
    private readonly object _lock = new();
    private InnoProgress _progress;
    private double _printed = -1;
    private Task<List<FoundInstaller>>? _scan;
    private ulong _scanStarted;
    private List<FoundInstaller> _downloads = [];
    private List<string> _downloadFolders = [];
    private FolderCheck? _picked;
    private readonly Queue<(string Src, string Dst, string Title)> _copies = new();
    private string? _copiedFirst;
    private readonly PadRepeater _pad = new();
    private readonly List<(int Frame, Key Key)> _keys = [];
    private int _frame;
    private string? _shotPath;
    private int _shotFrame = -1;

    public override void _Ready()
    {
        Layer = 100;
        _font = LoadFont();
        _root = new Control { Name = "FirstRun" };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
        var bg = new ColorRect { Color = Ground, MouseFilter = Control.MouseFilterEnum.Ignore };
        bg.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(bg);
        _root.AddChild(new Stripes { MouseFilter = Control.MouseFilterEnum.Ignore });
        var col = new VBoxContainer { Name = "Column", Alignment = BoxContainer.AlignmentMode.Begin };
        _root.AddChild(col);
        _title = new Label { HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        col.AddChild(_title);
        var gap = new Control { Name = "Gap" };
        col.AddChild(gap);
        _text = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, HorizontalAlignment = HorizontalAlignment.Center };
        col.AddChild(_text);
        _bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0, Visible = false, ShowPercentage = false };
        col.AddChild(_bar);
        _scroll = new ScrollContainer { Visible = false, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _details = new Label { AutowrapMode = TextServer.AutowrapMode.Arbitrary, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _scroll.AddChild(_details);
        col.AddChild(_scroll);
        _buttons = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        col.AddChild(_buttons);
        _hint = new Label { Text = "Mouse, arrow keys or D-pad to choose · Enter or A to pick · Esc or B to go back", HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.AddChild(_hint);
        var build = new Label { Text = BuildInfo.Line, Name = "Build", HorizontalAlignment = HorizontalAlignment.Right, MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = new Color(1, 1, 1, 0.4f) };
        _root.AddChild(build);
        GetViewport().SizeChanged += Layout;
        Layout();
        _pad.Settle();
        foreach (var part in (System.Environment.GetEnvironmentVariable("I76_FIRST_RUN_KEYS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (part.Split('@') is [var k, var f] && int.TryParse(f, out int fr) && Enum.TryParse<Key>(k, true, out var key)) _keys.Add((fr, key));
        if (System.Environment.GetEnvironmentVariable("I76_FIRST_RUN_SHOT") is { } shot && shot.LastIndexOf('@') is var at and > 0 && int.TryParse(shot[(at + 1)..], out int sf))
            (_shotPath, _shotFrame) = (shot[..at], sf);

        if (AutoInstaller is { } exe) { _target = AutoTarget; _targetChosen = AutoTarget is not null; Pick(exe, start: true); }
        else Search();
    }

    static FontFile? LoadFont()
    {
        using var st = typeof(InstallerScreen).Assembly.GetManifestResourceStream("RobotoBold.ttf");
        if (st is null) return null;
        using var ms = new MemoryStream();
        st.CopyTo(ms);
        return new FontFile { Data = ms.ToArray() };
    }

    /// <summary>Sizes from the window's height (1080 = 1): the same page at 1280x720 and 3440x1440, its column centred.</summary>
    private void Layout()
    {
        var size = GetViewport().GetVisibleRect().Size;
        _k = Math.Max(0.5f, size.Y / 1080f);
        float w = Math.Min(1180 * _k, size.X - 64 * _k);
        var col = _root.GetNode<VBoxContainer>("Column");
        col.Position = new Vector2((size.X - w) / 2, size.Y * 0.075f);
        col.Size = new Vector2(w, size.Y * 0.84f);
        col.AddThemeConstantOverride("separation", (int)(22 * _k));
        col.GetNode<Control>("Gap").CustomMinimumSize = new Vector2(0, size.Y * 0.105f);
        var theme = new Theme();
        if (_font is not null)
        {
            theme.DefaultFont = _font;
            // the headline heavier and a little wider spaced (a skew bobs the letters: each glyph is slanted about its own origin)
            var heavy = new FontVariation { BaseFont = _font, VariationEmbolden = 0.5f, SpacingGlyph = (int)(2 * _k) };
            _title.AddThemeFontOverride("font", heavy);
        }
        theme.DefaultFontSize = (int)(28 * _k);
        theme.SetColor("font_color", "Label", Cream);
        StyleBoxFlat Pill(Color fill, Color edge) => new()
        {
            BgColor = fill, BorderColor = edge, BorderWidthLeft = (int)(3 * _k), BorderWidthRight = (int)(3 * _k), BorderWidthTop = (int)(3 * _k), BorderWidthBottom = (int)(3 * _k),
            CornerRadiusTopLeft = (int)(32 * _k), CornerRadiusTopRight = (int)(32 * _k), CornerRadiusBottomLeft = (int)(32 * _k), CornerRadiusBottomRight = (int)(32 * _k),
            ContentMarginLeft = 28 * _k, ContentMarginRight = 28 * _k, ContentMarginTop = 10 * _k, ContentMarginBottom = 10 * _k,
        };
        theme.SetStylebox("normal", "Button", Pill(Panel, Amber));
        theme.SetStylebox("hover", "Button", Pill(Orange, Amber));
        theme.SetStylebox("focus", "Button", Pill(Orange, Cream));
        theme.SetStylebox("pressed", "Button", Pill(Rust, Cream));
        theme.SetStylebox("disabled", "Button", Pill(Panel, Dim));
        theme.SetColor("font_color", "Button", Cream);
        theme.SetColor("font_hover_color", "Button", Ground);
        theme.SetColor("font_focus_color", "Button", Ground);
        theme.SetColor("font_pressed_color", "Button", Cream);
        theme.SetColor("font_hover_pressed_color", "Button", Cream);
        var trough = Pill(Panel, Amber); trough.ContentMarginTop = trough.ContentMarginBottom = 0;
        var fill = Pill(Orange, Orange); fill.ContentMarginTop = fill.ContentMarginBottom = 0;
        theme.SetStylebox("background", "ProgressBar", trough);
        theme.SetStylebox("fill", "ProgressBar", fill);
        var box = new StyleBoxFlat { BgColor = Panel, ContentMarginLeft = 24 * _k, ContentMarginRight = 24 * _k, ContentMarginTop = 16 * _k, ContentMarginBottom = 16 * _k,
            CornerRadiusTopLeft = (int)(14 * _k), CornerRadiusTopRight = (int)(14 * _k), CornerRadiusBottomLeft = (int)(14 * _k), CornerRadiusBottomRight = (int)(14 * _k) };
        theme.SetStylebox("panel", "ScrollContainer", box);
        _root.Theme = theme;
        _title.AddThemeFontSizeOverride("font_size", (int)(66 * _k));
        _title.AddThemeColorOverride("font_color", Cream);
        _text.AddThemeColorOverride("font_color", Cream);
        _details.AddThemeFontSizeOverride("font_size", (int)(20 * _k));
        _details.AddThemeColorOverride("font_color", Dim);
        _scroll.CustomMinimumSize = new Vector2(0, size.Y * 0.44f);
        _bar.CustomMinimumSize = new Vector2(Math.Min(760 * _k, w), 30 * _k);
        _bar.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        _buttons.AddThemeConstantOverride("separation", (int)(16 * _k));
        foreach (var b in _buttons.GetChildren().OfType<Button>()) b.CustomMinimumSize = new Vector2(620 * _k, 66 * _k);
        _hint.AddThemeFontSizeOverride("font_size", (int)(19 * _k));
        _hint.AddThemeColorOverride("font_color", Dim);
        _hint.Position = new Vector2(0, size.Y - 62 * _k);
        _hint.Size = new Vector2(size.X, 30 * _k);
        var build = _root.GetNode<Label>("Build");
        build.AddThemeFontSizeOverride("font_size", (int)(14 * _k));
        build.Position = new Vector2(size.X - 420 * _k, size.Y - 46 * _k);
        build.Size = new Vector2(410 * _k, 22 * _k);
    }

    /// <summary>One page: a headline, a few lines, the buttons (the first focused), and what Esc / B does.</summary>
    private void Page(string title, string text, Action? back, params (string Text, Action Pressed)[] list)
    {
        _title.Text = title;
        _text.Text = text;
        _text.Visible = text.Length > 0;
        _bar.Visible = false;
        _scroll.Visible = false;
        _back = back;
        foreach (var c in _buttons.GetChildren()) { _buttons.RemoveChild(c); c.QueueFree(); }
        Button? first = null;
        foreach (var (t, a) in list)
        {
            var b = new Button { Text = t, CustomMinimumSize = new Vector2(620 * _k, 66 * _k), FocusMode = Control.FocusModeEnum.All };
            b.Pressed += a;
            b.MouseEntered += () => b.GrabFocus();
            _buttons.AddChild(b);
            first ??= b;
        }
        var bs = _buttons.GetChildren().OfType<Button>().ToList();
        for (int i = 0; i < bs.Count; i++)
        {
            bs[i].FocusNeighborTop = bs[(i + bs.Count - 1) % bs.Count].GetPath();
            bs[i].FocusNeighborBottom = bs[(i + 1) % bs.Count].GetPath();
        }
        _hint.Visible = list.Length > 0;
        first?.CallDeferred(Control.MethodName.GrabFocus);
    }

    // --- searching and the home page

    private void Search()
    {
        Page("Looking for Interstate '76...", "Checking your Downloads folder for a GOG installer.", null);
        _downloadFolders = DownloadsScan.Folders();
        _scanStarted = Time.GetTicksMsec();
        var folders = _downloadFolders.ToList();
        _scan = Task.Run(() => DownloadsScan.FindTimed(folders, s => GD.Print(s)));
    }

    private void Home()
    {
        Page("We couldn't find Interstate '76",
            "I26 is an unofficial, fan-made engine and contains none of the game's data: it plays your own purchased copy of the game. Where is it?",
            () => GetTree().Quit(),
            ("I have the GOG installer...", ChooseInstaller),
            ("I have the game in a folder...", ChooseGameFolder),
            ("Where do I get it?", WhereToGet),
            ("Details", Details),
            ("Quit", () => GetTree().Quit()));
    }

    private void Found()
    {
        var buttons = new List<(string, Action)>();
        var lines = new List<string>();
        foreach (var f in _downloads)
        {
            lines.Add($"{f.Title} ({GogInstaller.Mb(f.Bytes)})\n{Path.GetFileName(f.Path)} in {Path.GetDirectoryName(f.Path)}");
            var path = f.Path;
            buttons.Add((_downloads.Count == 1 ? "Unpack and play" : $"Unpack {f.Title} and play", () => Pick(path, start: true)));
        }
        buttons.Add(("Other options", Home));
        Page(_downloads.Count == 1 ? "Found your GOG installer" : "Found your GOG installers",
            string.Join("\n\n", lines) + "\n\nI26 takes the game's files out of it into its own folder, once. The installer stays as it is.",
            Home, [.. buttons]);
    }

    private void WhereToGet()
    {
        Page("Where do I get it?",
            "Interstate '76 is sold by GOG.com, together with its Nitro Pack.\n\n" +
            "With GOG Galaxy: install the game there, then start I26 again. It finds it.\n" +
            "Without Galaxy: on your GOG library page, download the offline backup installer (setup_interstate76_...exe) into Downloads, then start I26 again.\n\n" +
            Notice,
            Home,
            ("Open the GOG store page", () => OS.ShellOpen(StoreUrl)),
            ("Back", Home));
    }

    private void Details()
    {
        Page("Places checked", "", Home, ("Back", Home));
        var lines = new List<string> { "Game folders:" };
        lines.AddRange(Checked.Count > 0 ? Checked.Select(c => "   " + c) : ["   (none)"]);
        lines.Add("");
        lines.Add("GOG's own records: the registry, GOG Galaxy's config.json, Heroic, Wine and CrossOver.");
        lines.Add("");
        lines.Add("Downloads (GOG installers, and one folder down):");
        lines.AddRange(_downloadFolders.Count > 0 ? _downloadFolders.Select(c => "   " + c) : ["   (none)"]);
        _details.Text = string.Join("\n", lines);
        _scroll.Visible = true;
    }

    // --- "I have the game in a folder..."

    private void ChooseGameFolder()
    {
        if (System.Environment.GetEnvironmentVariable("I76_PICK_FOLDER") is { Length: > 0 } given) { Picked(given); return; }
        var dlg = new FileDialog
        {
            Title = "The folder you installed Interstate '76 into (it holds I76.ZFS)",
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
        };
        dlg.DirSelected += d => { dlg.QueueFree(); Picked(d); };
        dlg.Canceled += () => dlg.QueueFree();
        AddChild(dlg);
        dlg.PopupCentered(new Vector2I(960, 600));
    }

    private void Picked(string dir)
    {
        _picked = GameFolder.Inspect(dir);
        GD.Print($"first run: picked {dir}: {(_picked.Ok ? string.Join(", ", _picked.Found.Select(f => $"{f.Game} in {f.Dir}")) : _picked.Problem)}");
        if (!_picked.Ok)
        {
            Page("That folder isn't the game", $"{_picked.Problem}\n\n{dir}", Home,
                ("Pick another folder...", ChooseGameFolder), ("Back", Home));
            return;
        }
        var local = LaunchOptions.LocalRoot();
        var plans = _picked.Found.Select(f => (f.Dir, f.Game, Dst: ExtractionPlaces.Local(local, f.Game), Refused: GameCopy.Refusal(f.Dir, ExtractionPlaces.Local(local, f.Game)))).ToList();
        string Name(GogGame g) => g == GogGame.Nitro ? "Interstate '76 Nitro Pack" : "Interstate '76";
        var what = string.Join(" and ", plans.Select(p => Name(p.Game)));
        var where = string.Join("\n", plans.Select(p => p.Dir).Distinct());
        var play = plans[0].Dir;
        if (plans.Any(p => p.Refused is not null))
        {
            Page($"Found {what}", $"{where}\n\n{plans.First(p => p.Refused is not null).Refused}", Home,
                ("Play from there", () => Done(play)), ("Back", Home));
            return;
        }
        long bytes = 0;
        try { bytes = plans.Sum(p => GameCopy.Plan(p.Dir).Sum(x => x.Bytes)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        Page($"Found {what}",
            $"{where}\n\nCopy it into I26's own folder ({GogInstaller.Mb(bytes)}), so it's found every time? Your folder stays as it is.",
            Home,
            ("Copy and play", () => { foreach (var p in plans) _copies.Enqueue((p.Dir, p.Dst, Name(p.Game))); _copiedFirst = null; NextCopy(); }),
            ("Play from there this time", () => Done(play)),
            ("Back", Home));
    }

    private void NextCopy()
    {
        if (!_copies.TryDequeue(out var c)) { Done(_copiedFirst!); return; }
        _target = c.Dst;
        Work($"Copying {c.Title}...", () => _copiedFirst ??= c.Dst, token => GameCopy.CopyTo(c.Src, c.Dst, p => { lock (_lock) _progress = p; }, token));
    }

    // --- "I have the GOG installer..." and the extraction

    private void ChooseInstaller()
    {
        var dlg = new FileDialog
        {
            Title = "The GOG offline installer of Interstate '76 or the Nitro Pack",
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
            Filters = ["setup_*.exe ; GOG offline installers", "*.exe ; Programs"],
            CurrentDir = _downloadFolders.FirstOrDefault(Directory.Exists) ?? "",
        };
        dlg.FileSelected += p => { dlg.QueueFree(); Pick(p, start: false); };
        dlg.Canceled += () => dlg.QueueFree();
        AddChild(dlg);
        dlg.PopupCentered(new Vector2I(960, 600));
    }

    private void ChooseFolder()
    {
        var dlg = new FileDialog
        {
            Title = "Where to put the game data",
            FileMode = FileDialog.FileModeEnum.OpenDir,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
            CurrentDir = Path.GetDirectoryName(_target ?? "") ?? "",
        };
        dlg.DirSelected += d => { dlg.QueueFree(); _target = GogInstaller.TargetIn(d, _installer!.Game); _targetChosen = true; Confirm(); };
        dlg.Canceled += () => dlg.QueueFree();
        AddChild(dlg);
        dlg.PopupCentered(new Vector2I(960, 600));
    }

    private void Pick(string exe, bool start)
    {
        try
        {
            _installer = GogInstaller.Open(exe);
        }
        catch (Exception ex) when (ex is InstallerException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Fail(ex is FileNotFoundException ? $"{exe} doesn't exist." : ex.Message);
            return;
        }
        if (!_targetChosen) _target = LaunchOptions.DefaultExtractFolder(_installer.Game, _installer.WantedBytes);
        if (start)
        {
            if (_installer.AlreadyIn(_target!))
            {
                GD.Print($"installer: {_target} already holds {_installer.Title} from {Path.GetFileName(exe)}");
                Done(_target!);
                return;
            }
            Extract();
        }
        else Confirm();
    }

    private void Confirm()
    {
        var g = _installer!;
        Page(g.Title, $"{Path.GetFileName(g.Setup.Path)}\n\n{g.Wanted.Count()} files, {GogInstaller.Mb(g.WantedBytes)} of game data, into:\n{_target}",
            Home, ("Unpack and play", Extract), ("Choose folder...", ChooseFolder), ("Back", Home));
    }

    private void Extract()
    {
        var g = _installer!;
        var dir = _target!;
        GD.Print($"installer: extracting {g.Title} from {g.Setup.Path} into {dir} ({g.Wanted.Count()} files, {GogInstaller.Mb(g.WantedBytes)})");
        Work($"Unpacking {g.Title}...", () => { }, token => g.ExtractTo(dir, p => { lock (_lock) _progress = p; }, token));
    }

    /// <summary>A copy or extraction on a worker thread, with the bar and Cancel.</summary>
    private void Work(string title, Action succeeded, Func<CancellationToken, GogExtractResult> job)
    {
        _cancel = new CancellationTokenSource();
        var token = _cancel.Token;
        _working = title;
        _printed = -1;
        lock (_lock) _progress = default;
        Page(title, "", null, ("Cancel", () => _cancel?.Cancel()));
        _back = () => _cancel?.Cancel();
        _bar.Visible = true;
        _bar.Value = 0;
        Busy = true;
        _onSuccess = succeeded;
        _task = Task.Run(() => job(token));
    }

    private Action? _onSuccess;

    public override void _Process(double delta)
    {
        _frame++;
        foreach (var (f, key) in _keys)
            if (f == _frame)
            {
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
                Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            }
        PollPad(delta);
        // capture hook I76_FIRST_RUN_SHOT=PATH@FRAME: this page's own frame count (Main's runs on its own clock, and a copy can end before it)
        if (_shotFrame == _frame && _shotPath is not null) GetViewport().GetTexture().GetImage().SavePng(_shotPath);
        if (_scan is not null)
        {
            var hold = ulong.TryParse(System.Environment.GetEnvironmentVariable("I76_SEARCH_HOLD_MS"), out var h) ? h : 0;
            if (_scan.IsCompleted && Time.GetTicksMsec() - _scanStarted >= hold)
            {
                _downloads = _scan.IsCompletedSuccessfully ? _scan.Result : [];
                _scan = null;
                if (_downloads.Count > 0) Found(); else Home();
            }
        }
        if (_task is null) return;
        InnoProgress p;
        lock (_lock) p = _progress;
        if (p.BytesTotal > 0)
        {
            double f = (double)p.Bytes / p.BytesTotal;
            _bar.Value = f;
            _text.Visible = true;
            _text.Text = $"{p.Files} / {p.FilesTotal} files, {GogInstaller.Mb(p.Bytes)} / {GogInstaller.Mb(p.BytesTotal)}\n{p.Current}";
            if (f - _printed >= 0.1) { _printed = f; GD.Print($"first run: {_working} {f * 100:0}% ({p.Files}/{p.FilesTotal} files)"); }
        }
        if (!_task.IsCompleted) return;
        var task = _task;
        _task = null;
        Busy = false;
        if (task.IsCompletedSuccessfully)
        {
            var r = task.Result;
            GD.Print($"first run: {r.Files} files, {GogInstaller.Mb(r.Bytes)} in {r.Elapsed.TotalSeconds:0.0} s into {r.Folder}");
            _onSuccess?.Invoke();
            // a copy: the next game's, else the first one copied starts
            if (_copiedFirst is not null) { NextCopy(); return; }
            Done(r.Folder);
            return;
        }
        _copies.Clear();
        _copiedFirst = null;
        var ex = task.Exception?.GetBaseException();
        Fail(ex switch
        {
            OperationCanceledException => "Cancelled. The folder holds a partial copy; starting again replaces it.",
            InstallerException ie => ie.Message,
            UnauthorizedAccessException or IOException => $"Couldn't write to {_target}: {ex.Message}",
            _ => $"That didn't work: {ex?.Message}",
        });
        if (ex is not (OperationCanceledException or InstallerException)) GD.PrintErr(ex?.ToString());
    }

    /// <summary>
    /// The pad, polled as the shell and the chooser do (Godot's own ui_* actions never reach us from a pad here): the D-pad or stick
    /// moves through the buttons, A presses the focused one, B goes back.
    /// </summary>
    private void PollPad(double delta)
    {
        var pads = I76.Game.Controls.PadSource.Read();
        var step = _pad.Update(pads.Count > 0 && I76.Game.Controls.Focused() ? pads[0] : default, delta);
        if (!step.Any) return;
        var focus = GetViewport().GuiGetFocusOwner() as Button;
        if (step.Dir is NavDir.Up or NavDir.Down)
        {
            var bs = _buttons.GetChildren().OfType<Button>().ToList();
            if (bs.Count > 0)
            {
                int i = focus is null ? -1 : bs.IndexOf(focus);
                bs[((i < 0 ? 0 : i + (step.Dir == NavDir.Down ? 1 : -1)) + bs.Count) % bs.Count].GrabFocus();
            }
        }
        if ((step.Buttons & PadRepeater.Btn.Accept) != 0) focus?.EmitSignal(BaseButton.SignalName.Pressed);
        else if ((step.Buttons & PadRepeater.Btn.Back) != 0) _back?.Invoke();
    }

    public override void _Input(InputEvent e)
    {
        if (e.IsActionPressed("ui_cancel") && GetChildren().OfType<FileDialog>().Count() == 0)
        {
            _back?.Invoke();
            GetViewport().SetInputAsHandled();
        }
    }

    private void Done(string dir)
    {
        if (!I76.Formats.Vfs.InstallSearch.IsInstall(dir))
        {
            Fail($"{dir} isn't an Interstate '76 install after all.");
            return;
        }
        LaunchOptions.Extracted = dir;
        // deferred: this can run inside _Ready, where the scene can't be reloaded yet
        Callable.From(() => OnInstalled?.Invoke(dir)).CallDeferred();
    }

    private void Fail(string why)
    {
        GD.PrintErr($"first run: {why}");
        if (DisplayServer.GetName() == "headless") { GetTree().Quit(1); return; }
        if (OnBack is not null)
            Page("That didn't work", why, OnBack, ("Back to the games", OnBack), ("Quit", () => GetTree().Quit()));
        else if (AutoInstaller is not null && Message is null)
            Page("That didn't work", why, () => GetTree().Quit(), ("Use another installer...", ChooseInstaller), ("Quit", () => GetTree().Quit()));
        else
            Page("That didn't work", why, Home, ("Back", Home), ("Quit", () => GetTree().Quit()));
    }

    public override void _ExitTree()
    {
        _cancel?.Cancel();
        Busy = false;
    }

    /// <summary>The page's decoration: three bands, amber, orange and rust, across the window under the headline, with a sun setting into them on the left.</summary>
    private sealed partial class Stripes : Control
    {
        public override void _Ready()
        {
            SetAnchorsPreset(LayoutPreset.FullRect);
            GetViewport().SizeChanged += QueueRedraw;
        }

        public override void _Draw()
        {
            var s = GetViewportRect().Size;
            float k = s.Y / 1080f, top = s.Y * 0.215f, band = 18 * k, gap = 8 * k;
            var sun = new Vector2(s.X * 0.5f, top + 2 * (band + gap) + band);
            // the sun behind the bands, its lower half hidden by them
            DrawCircle(sun, 150 * k, new Color(Amber, 0.16f));
            DrawCircle(sun, 104 * k, new Color(Orange, 0.22f));
            var colours = new[] { Amber, Orange, Rust };
            for (int i = 0; i < 3; i++)
                DrawRect(new Rect2(0, top + i * (band + gap), s.X, band), colours[i]);
            DrawRect(new Rect2(0, top + 3 * (band + gap) - gap, s.X, s.Y), Ground);
            // the same bands, thin, along the bottom
            for (int i = 0; i < 3; i++)
                DrawRect(new Rect2(0, s.Y - 18 * k + i * 5 * k, s.X, 3 * k), new Color(colours[i], 0.7f));
        }
    }
}
