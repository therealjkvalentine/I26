using Godot;
using I76.Formats.Imaging;
using I76.Formats.Vfs;
using I76.Game.Shell;

namespace I76.Game.Ui;

/// <summary>What the escape menu leaves behind: the game state it sets.</summary>
public enum MenuOutcome { Resume, Replay, Reconfigure, Abort, Exit, RetryCheckpoint, Developer, SelfDestruct,
    /// <summary>The fork's co-op host's choices (docs/multiplayer.md "On to the next mission"): the next mission now, back to the lobby.</summary>
    CoopNext, CoopLobby, CoopReplay,
    /// <summary>A roguetrip's job (the fork's): the run started again from job one (RoguetripScreen.RestartPending), the job not counted.</summary>
    RestartRun }

/// <summary>
/// The engine's own 2D menu, the "Spanner's Cafe" order pad:
/// Esc in a mission opens the Options Menu over the frozen last frame; its
/// pads (Abort Mission, Play Options, Graphic Detail, Audio Control, the
/// exit confirmation, the cheater warning) edit the settings block the
/// shell shares (I76PLYR.DEF, here user://shell.cfg). The mission-end menu
/// (failed, or won with cheats) is the same machinery. Everything is placed
/// in pad coordinates of the 296x425 art, centred as the original's 1:1 blit
/// at 640x480 is, and scaled with the window; text in the game's own Lee
/// handwriting and Arial Bold, ink (16,16,16), the selection a grey bar.
/// </summary>
public sealed partial class EscapeMenu : Control
{
    // item types and modifiers
    private const int Button = 0x002, Command = 0x004, Cycle = 0x008, Static = 0x010, Check = 0x040, Slider = 0x080, Numeric = 0x100, Act = 0x200,
        OwnStep = 0x800, Min1 = 0x1000, WrapAround = 0x2000, OneIsNumber = 0x4000;

    private sealed class Item
    {
        public int Flags;
        public string? Label;
        public int Pair;
        public int N;
        public string[]? Names;
        public int Value;
        /// <summary>The item's callback (msg 2/3 own step, 4 activate, 6 opened, 7 changed, 8 done, 9 cancel); null = not selectable.</summary>
        public Action<Item, int>? Cb;
        /// <summary>One of the port's rows in the scrolling part of a pad: Pair is its place in the list, the pad row is Pair minus the screen's scroll.</summary>
        public bool Scrolls;
        /// <summary>Refused for now (drawn grey, not selectable): the network game's Self Destruct while dead or decided.</summary>
        public Func<bool>? Refused;
        public int Type => Flags & 0x3ff;
    }

    private sealed class Screen
    {
        public required string Key;
        public Screen? Parent;
        public bool EscIgnored;
        public required string Art;
        /// <summary>The port's own pad on another pad's art: its title printed over the art's (null keeps the art's).</summary>
        public string? Title;
        public List<Item> Items = [];
        public int Order;
        /// <summary>The scrolling rows' first pad row, how many show at once (the port's rows under the original's six by default), and how far they are scrolled (in rows).</summary>
        public int FirstRow { get; set; } = 7;
        public int VisibleRows { get; set; } = 8;
        public int Scroll;
        public int Scrollable => Items.Count(i => i.Scrolls);
        public int MaxScroll => Math.Max(0, Scrollable - VisibleRows);
        /// <summary>Screen +0x20: remembered for the whole session.</summary>
        public int Selected { get => Selection.GetValueOrDefault(Key); set => Selection[Key] = value; }
    }

    private static readonly Dictionary<string, int> Selection = [];
    private static int _orderMission = -1, _orderBase;
    internal static void ResetForGameSwitch() { Selection.Clear(); _orderMission = -1; _orderBase = 0; }

    public required AssetVfs Vfs { get; init; }
    public required Palette Palette { get; init; }
    public required string InstallDir { get; init; }
    public required string Mission { get; init; }
    /// <summary>The 4-item Abort pad / 5-item end menu: no shell trip to go back to, No Salv. Manag., or t01/t13/t17.</summary>
    public required bool NoReconfigure { get; init; }
    /// <summary>A roguetrip's job (the play fork's): played once, so the Abort pad has no Replay (docs/remix-missions.md "Busts").</summary>
    public bool Roguetrip { get; init; }
    /// <summary>
    /// A generated job's reproduction label (docs/remix-missions.md "Reproducing a job"): two lines, written on the main pad's free
    /// rows 9 and 10, under Controls and above Report a Bug, so the run and the job can be read off a screenshot.
    /// </summary>
    public string? RemixLabel { get; init; }
    public bool Faithful { get; init; }
    /// <summary>A network melee: the game runs on under it, so there is no Play Options (the cheats) and no replay; Leave Match goes back to the shell.</summary>
    public bool Net { get; init; }
    /// <summary>The menu closed with this outcome; the settings are saved by then.</summary>
    public required Action<MenuOutcome> Closed { get; init; }
    /// <summary>A setting that applies at once changed (the audio levels).</summary>
    public Action<ShellSettings>? Live { get; init; }
    /// <summary>For the end menu: the failure line (or null), and whether the mission was won with cheats on.</summary>
    public (string? Message, bool Cheated)? End { get; init; }
    /// <summary>The end menu's "Turn off Cheater Options".</summary>
    public Action? CheatsOff { get; init; }
    /// <summary>The port's Checkpoints: a checkpoint is kept, so the end menu after a failure and the Abort pad offer "Retry from Checkpoint".</summary>
    public bool CanRetry { get; init; }
    /// <summary>
    /// The port's checkpoint bookmarks: in a trip mission, wherever Retry from Checkpoint is offered, Save Bookmark on the free line under
    /// it saves a new Load Bookmark entry with the checkpoint (true when it was written); null: not offered.
    /// </summary>
    public Func<bool>? SaveBookmark { get; init; }
    /// <summary>The port's Developer panel is on (docs/dev-hooks.md): the main pad offers it on the free line under Controls.</summary>
    public bool Developer { get; init; }
    /// <summary>
    /// The fork's co-op host (docs/multiplayer.md "On to the next mission"): the next mission's title when the group can go on to it now
    /// (Next Mission), and whether it can go back to the lobby (Back to Lobby); rows 7 and 9 of the network pad, under Controls.
    /// </summary>
    public string? CoopNextTitle { get; init; }
    public bool CoopLobby { get; init; }
    /// <summary>The fork's co-op host can replay the mission for everyone (Replay Mission, row 8 of the network pad, and of the end menu after a failure).</summary>
    public bool CoopReplay { get; init; }
    /// <summary>A co-op player whose host chooses what follows a failure (the fork's): the end menu says so, over Leave Match and Exit I76.</summary>
    public bool CoopWaitHost { get; init; }
    /// <summary>
    /// The fork's in-game GAME SETUP (docs/multiplayer.md "Changing the game for the next round"), the melee host's alone: the game as it is
    /// and its next round's setup, for the host form opened over the game (Game Setup, row 7 of the network pad); <see cref="ChangeGame"/>
    /// takes its APPLY. Null: not offered (a guest, or not a melee).
    /// </summary>
    public Func<(I76.Server.ServerOptions Now, I76.Server.RoundSetup Next)?>? GameSetup { get; init; }
    public Action<I76.Server.RoundSetup>? ChangeGame { get; init; }
    /// <summary>The co-op host: Game Setup is shown greyed (row 10), the lobby's GAME SETUP being where a story mission's game is changed.</summary>
    public bool GameSetupInLobby { get; init; }
    /// <summary>A network game: Self Destruct is refused now (the car dead, or the game decided).</summary>
    public Func<bool>? SelfDestructRefused { get; init; }
    /// <summary>Once a frame while the tree is paused under the menu: what play would draw that a paused node does not (the rear mirror), so the measured frame rate is play's.</summary>
    public Action? PausedFrame { get; init; }
    /// <summary>The frame rate of the last seconds played before the menu opened (Graphic Detail's frame-rate tooltip), null without one.</summary>
    public Func<double?>? PlayFps { get; init; }
    /// <summary>The port's Report a Bug (Boot/BugReport.cs): writes the report and returns the words for the pad and the folder to open, or the failure.</summary>
    public Func<(bool Ok, string Text, string? Folder)>? BugReport { get; init; }

    public ShellSettings Settings { get; private set; } = null!;
    private ShellSettings _snap = null!;
    private Screen _main = null!, _abort = null!, _exit = null!, _play = null!, _graphics = null!, _audio = null!, _cheater = null!, _end = null!, _bug = null!;
    /// <summary>Graphic Detail's pages (GraphicsPages): pads under <see cref="_graphics"/>, each the port's rows of one page.</summary>
    private readonly List<Screen> _graphicsPages = [];
    /// <summary>The Options Menu pad's rows for the port's Report a Bug and (under it) Developer: down by the Done line, away from the original's rows 1 to 6.</summary>
    private const int BugRow = 13;

    private Screen _screen = null!;
    private MenuOutcome _exitYes;
    private readonly Dictionary<string, ImageTexture?> _art = [];
    /// <summary>The modern look's upscaled pads (none shipped): name → texture and the pad's rectangle in it; null when there is none.</summary>
    private readonly Dictionary<string, (ImageTexture Tex, Rect2 Src)?> _hd = [];
    private Dictionary<string, (string? File, float[]? Affine)>? _hdIndex;
    private ImageTexture? _x;
    private Font _lee = null!, _arial = null!;
    private Color _grey;
    private static readonly Color Ink = Color.Color8(16, 16, 16);
    private Item? _pressed;
    private int _pressedMark = -1;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        Settings = ShellSettings.Load();
        _snap = ShellSettings.Load();
        var lee = new FontFile { Antialiasing = Faithful ? TextServer.FontAntialiasing.None : TextServer.FontAntialiasing.Gray };
        if (lee.LoadDynamicFont((new I76.Formats.Vfs.GameInstall(InstallDir).FindFile("Lee_____.ttf") ?? System.IO.Path.Combine(InstallDir, "Lee_____.ttf"))) != Error.Ok) lee = null;
        _arial = HdAssets.Arial(true, Faithful ? TextServer.FontAntialiasing.None : TextServer.FontAntialiasing.Gray)
            ?? new SystemFont { FontWeight = 700 };
        _lee = (Font?)lee ?? _arial;
        // the stock GRAY_BRUSH resolved against the mission palette: its nearest to RGB 128
        int best = 0, bestD = int.MaxValue;
        for (int i = 0; i < 256; i++)
        {
            var (r, g, b) = Palette[i];
            int d = (r - 128) * (r - 128) + (g - 128) * (g - 128) + (b - 128) * (b - 128);
            if (d < bestD) (best, bestD) = (i, d);
        }
        _grey = Color.Color8(Palette[best].R, Palette[best].G, Palette[best].B);
        AddChild(_tip = new MenuTooltip { Faithful = Faithful, Name = "Tooltip" });
        _x = Art("x1", key: true);
        Build();
        _playFps = PlayFps?.Invoke();
        _padNav.Settle();    // the Start that opened it
        Switch(End is null ? _main : _end);
    }

    // ---- the screens -------------------------------------------------------------------------

    private Item Action(string label, int pair, Action then, string? price = null) =>
        new() { Flags = Act, Label = label, Pair = pair, N = 1, Names = price is null ? null : [price], Cb = (_, m) => { if (m == 4) then(); } };

    private Item Text(string? text, int pair) => new() { Flags = Static, Label = text, Pair = pair };
    private Item DoneButton() => new() { Flags = Button, Label = "Done", Pair = 15, Cb = (_, m) => { if (m == 4) Done(); } };
    private Item CancelButton(string label = "Cancel") => new() { Flags = Button, Label = label, Pair = 16, Cb = (_, m) => { if (m == 4) Cancel(); } };

    /// <summary>
    /// An item over one value of the settings block: msg 6 loads it, msg 7
    /// writes it when <paramref name="live"/>, msg 8 commits it (and its
    /// snapshot byte), msg 9 restores it from the snapshot.
    /// </summary>
    private Item Setting(int flags, string label, int pair, int n, string[]? names, Func<ShellSettings, int> get, Action<ShellSettings, int> put,
        bool live = true, Action? apply = null, Action? applyDone = null, Action? changed = null)
    {
        return new Item
        {
            Flags = flags, Label = label, Pair = pair, N = n, Names = names,
            Cb = (it, m) =>
            {
                switch (m)
                {
                    case 6: it.Value = get(Settings); break;
                    case 7: if (live) { put(Settings, it.Value); apply?.Invoke(); changed?.Invoke(); } break;
                    case 8: put(Settings, it.Value); put(_snap, it.Value); applyDone?.Invoke(); break;
                    case 9: put(Settings, get(_snap)); it.Value = get(Settings); apply?.Invoke(); break;
                }
            },
        };
    }

    /// <summary>A Setting in the scrolling part of the pad (<paramref name="at"/> is its place in the list, counted from the screen's FirstRow).</summary>
    private Item Scrolling(int at, int flags, string label, int n, string[]? names, Func<ShellSettings, int> get, Action<ShellSettings, int> put,
        bool live = true, Action? apply = null)
    {
        var it = Setting(flags, label, at, n, names, get, put, live, apply);
        it.Scrolls = true;
        return it;
    }

    private void Build()
    {
        bool four = NoReconfigure;
        _main = new Screen { Key = "main", Art = "mainmn1" };
        _abort = new Screen { Key = four ? "abort4" : "abort5", Art = "abrtms1", Parent = _main };
        _exit = new Screen { Key = "exit", Art = "extgme1" };
        _play = new Screen { Key = "play", Art = "plyopt1", Parent = _main };
        _graphics = new Screen { Key = "graphics", Art = "grxdet1", Parent = _main };
        _audio = new Screen { Key = "audio", Art = "audcon1", Parent = _main };
        _cheater = new Screen { Key = "cheater", Art = "plyopt1", EscIgnored = true };
        _end = new Screen { Key = four ? "end5" : "end6", Art = "extgme1", EscIgnored = true };
        // the port's bug report notice: the Options Menu's pad under its own title, filled when a report is written
        _bug = new Screen { Key = "bug", Art = "mainmn1", Title = "Bug Report", Parent = _main };

        _main.Items = Net ? [
            Action(I76.Net.Hud.NetMenu.Leave, 1, () => AskExit(_main, MenuOutcome.Abort, LeaveLine)),
            // the free row between them: in a network game the original's Replay item sets the self-destruct flag (Ctrl+Del's),
            // the car blown up and the player back in a new one; here under a label that says so
            new Item { Flags = Act, Label = "Self Destruct (new car)", Pair = 2, N = 1, Refused = SelfDestructRefused,
                Cb = (_, m) => { if (m == 4) AskExit(_main, MenuOutcome.SelfDestruct, "Blow up your own car? (a death, -500 points)"); } },
            Action(I76.Net.Hud.NetMenu.Exit, 3, () => AskExit(_main, MenuOutcome.Exit, QuitLine)),
            Action("Graphic Detail", 4, () => Switch(_graphics), "$8.98"),
            Action("Audio Control", 5, () => Switch(_audio), "$9.01"),
            Action("Controls", 6, OpenControls, "$7.65"),
            Action("Report a Bug", BugRow, ReportBug, "$0.00"),
            CancelButton("Resume"),
        ] : [
            Action("Abort Mission", 1, () => Switch(_abort), "$6.78"),
            Action("Play Options", 3, () => Switch(_play), "$5.34"),
            Action("Graphic Detail", 4, () => Switch(_graphics), "$8.98"),
            Action("Audio Control", 5, () => Switch(_audio), "$9.01"),
            // the port's own, on the free ruled line (row 6) under Audio Control: Controls (force feedback, Mouse Options and the key
            // map under it), the shell's sheet over the paused game
            Action("Controls", 6, OpenControls, "$7.65"),
            // the port's own, down by the Done line, away from the original rows: a bug report of this moment (Boot/BugReport.cs), free of charge
            Action("Report a Bug", BugRow, ReportBug, "$0.00"),
            CancelButton("Exit"),
        ];
        // the port's Developer panel, only when it is on (--dev, I76_DEV=1 or shell.cfg's developer=true): the bottom of the pad's
        // list, the line under Report a Bug (row 14)
        if (Developer && !Net) _main.Items.Insert(_main.Items.Count - 1, Action("Developer Tools", BugRow + 1, () => Close(MenuOutcome.Developer)));
        // a generated job's run and job numbers on the free rows 9 and 10 (the original's rows are untouched)
        if (RemixLabel is { Length: > 0 } rl && !Net)
        {
            // (each line's last word in the value column, where the prices are: the rest stays left of its rule)
            var two = rl.Split('\n');
            for (int k = 0; k < Math.Min(2, two.Length); k++)
            {
                var (words, value) = MenuFit.Split(two[k]);
                var row = Text(words, 9 + k);
                if (value is not null) row.Names = [value];
                _main.Items.Insert(_main.Items.Count - 1, row);
            }
        }
        // the co-op host's choices for the whole group (the fork's), on the free rows under Controls, apart from Leave Match and Exit I76
        if (Net) InsertCoopRows();

        // (a roguetrip's job is played once: no Replay; its row restarts the whole run from job one, asked first)
        _abort.Items = Roguetrip ? [Action("Restart Run", 1, () => AskExit(_abort, MenuOutcome.RestartRun, "Restart the run?"))]
            : [Action("Replay", 1, () => Close(MenuOutcome.Replay))];
        if (!four) _abort.Items.Add(Action("Reconfigure", 3, () => Close(MenuOutcome.Reconfigure)));
        _abort.Items.Add(Action("Abort Mission", four ? 3 : 5, () => AskExit(_abort, MenuOutcome.Abort)));
        _abort.Items.Add(Action("Exit Game", four ? 5 : 7, () => AskExit(_abort, MenuOutcome.Exit)));
        // the port's own: the checkpoint on the next free line under Exit Game
        if (CanRetry) _abort.Items.Add(Action("Retry from Checkpoint", four ? 7 : 9, () => Close(MenuOutcome.RetryCheckpoint)));
        if (CanRetry && SaveBookmark is not null) _abort.Items.Add(SaveBookmarkItem(_abort, four ? 9 : 11));
        _abort.Items.Add(CancelButton());

        _exit.Items = [
            Action("Yes", 27, () => Close(_exitYes)),
            Text(SweetheartLine, 2),
            Text(null, 28),
            Action("No", 29, () => Switch(_exit.Parent)),
        ];

        // Play Options: the six check boxes commit on Done (msg 7 does nothing), Cancel restores the whole dword. Every row is one list
        // over the pad's fourteen rows, in the shell's order (the original's check rows, Difficulty, the port's), which scrolls when
        // it outgrows them; Done and Cancel stay put
        _play.FirstRow = 1;
        _play.VisibleRows = 14;
        string[] checks = ["Arcade Phys.", "No Salv. Manag.", "Unlim. Ammo", "Unlim. Armor", "Unlim. Chas. Rein.", "Unlim. Wiper Fluid"];
        for (int k = 0; k < 6; k++)
        {
            int bit = 1 << k;
            // Nitro has only Arcade Phys. and Unlim. Wiper Fluid (PlayProfile.NitroMask): no salvage management, no cheats
            if (ShellSettings.Nitro && (bit & I76.Formats.Shell.PlayProfile.NitroMask) == 0) continue;
            _play.Items.Add(new Item
            {
                Flags = Check, Label = checks[k], Pair = 18 + k, N = 2,
                Cb = (it, m) =>
                {
                    if (m == 6) it.Value = (Settings.PlayOptions & bit) != 0 ? 1 : 0;
                    else if (m == 8) { Settings.PlayOptions = it.Value != 0 ? Settings.PlayOptions | bit : Settings.PlayOptions & ~bit; _snap.PlayOptions = Settings.PlayOptions; }
                    else if (m == 9) { Settings.PlayOptions = _snap.PlayOptions; it.Value = (Settings.PlayOptions & bit) != 0 ? 1 : 0; }
                },
            });
        }
        // Difficulty, the original's last row, after them
        _play.Items.Add(Setting(Cycle, "Difficulty Level", 24, 3, ["Wimp", "Champ", "Badass"], s => s.Difficulty, (s, v) => s.Difficulty = v));
        // the port's own rows after the original's, in the shell's order
        _play.Items.Add(new Item
        {
            Flags = Check, Label = "Modern Physics", Pair = 26, N = 2,
            Cb = (it, m) =>
            {
                if (m == 6) it.Value = Settings.ModernPhysics ? 1 : 0;
                else if (m == 8) { Settings.ModernPhysics = it.Value != 0; _snap.ModernPhysics = Settings.ModernPhysics; }
                else if (m == 9) { Settings.ModernPhysics = _snap.ModernPhysics; it.Value = Settings.ModernPhysics ? 1 : 0; }
            },
        });
        // Simulation Rate: from the next mission start
        var rates = I76.Sim.Session.SimRate.Offered;
        _play.Items.Add(Setting(Cycle, "Simulation Rate", 8, rates.Length, System.Array.ConvertAll(rates, r => $"{r.Label} Hz"),
            st => System.Math.Max(0, System.Array.FindIndex(rates, r => r.Label == st.SimRate)), (st, v) => st.SimRate = rates[v].Label, live: false));
        // Checkpoints: from the next checkpoint on (a kept one stays)
        _play.Items.Add(new Item
        {
            Flags = Check, Label = "Checkpoints", Pair = 31, N = 2,
            Cb = (it, m) =>
            {
                if (m == 6) it.Value = Settings.Checkpoints ? 1 : 0;
                else if (m == 8) { Settings.Checkpoints = it.Value != 0; _snap.Checkpoints = Settings.Checkpoints; }
                else if (m == 9) { Settings.Checkpoints = _snap.Checkpoints; it.Value = Settings.Checkpoints ? 1 : 0; }
            },
        });
        // (Force Feedback, row 10 until round 5, is the Controls sheet's)
        _play.Items.Add(new Item
        {
            Flags = Check, Label = "Auto Reverse", Pair = 25, N = 2,
            Cb = (it, m) =>
            {
                if (m == 6) it.Value = Settings.AutoReverse ? 1 : 0;
                else if (m == 8) { Settings.AutoReverse = it.Value != 0; _snap.AutoReverse = Settings.AutoReverse; }
                else if (m == 9) { Settings.AutoReverse = _snap.AutoReverse; it.Value = Settings.AutoReverse ? 1 : 0; }
            },
        });
        // Keyboard Steering Assist: from the resume on
        _play.Items.Add(new Item
        {
            Flags = Check, Label = "Keyboard Steering Assist", Pair = 25, N = 2,
            Cb = (it, m) =>
            {
                if (m == 6) it.Value = Settings.AssistedSteering ? 1 : 0;
                else if (m == 8) { Settings.AssistedSteering = _snap.AssistedSteering = it.Value != 0; I76.Game.Sim.SimDriver.AssistedSteering = Settings.AssistedSteering; }
                else if (m == 9) { Settings.AssistedSteering = _snap.AssistedSteering; it.Value = Settings.AssistedSteering ? 1 : 0; I76.Game.Sim.SimDriver.AssistedSteering = Settings.AssistedSteering; }
            },
        });
        // Chase Crosshair: the F2 chase view's aiming mark, from the resume on (Play Options is not on a network game's pad)
        _play.Items.Add(new Item
        {
            Flags = Check, Label = "Chase Crosshair", Pair = 33, N = 2,
            Cb = (it, m) =>
            {
                if (m == 6) it.Value = Settings.ChaseCrosshair ? 1 : 0;
                else if (m == 8) { Settings.ChaseCrosshair = it.Value != 0; _snap.ChaseCrosshair = Settings.ChaseCrosshair; }
                else if (m == 9) { Settings.ChaseCrosshair = _snap.ChaseCrosshair; it.Value = Settings.ChaseCrosshair ? 1 : 0; }
            },
        });
        // Load During Briefing: from the next mission start (the shell's row); the modern look's only, grey in the 1997 look
        _play.Items.Add(new Item
        {
            Flags = Check, Label = "Load During Briefing", Pair = 34, N = 2, Refused = () => Faithful,
            Cb = (it, m) =>
            {
                if (m == 6) it.Value = Settings.BriefingWhileLoading ? 1 : 0;
                else if (m == 8) { Settings.BriefingWhileLoading = it.Value != 0; _snap.BriefingWhileLoading = Settings.BriefingWhileLoading; }
                else if (m == 9) { Settings.BriefingWhileLoading = _snap.BriefingWhileLoading; it.Value = Settings.BriefingWhileLoading ? 1 : 0; }
            },
        });
        // Turrets: the 1998 build's slew or the 1997 CD's, from the resume on (ShellSettings.ApplyTo; Play Options is not on a network game's pad)
        _play.Items.Add(Setting(Cycle, "Turrets", 35, 2, ["1998", "1997 CD"], s => s.Turrets1997 ? 1 : 0, (s, v) => s.Turrets1997 = v == 1));
        // Solid Cliffs and Smart A.I. (the shell's rows): rules of the session's build, from the next mission start, so committed by Done
        // only. Smart A.I. steps Off and On; Custom (some behaviours, set on the Developer panel) shows but a step leaves it, and Done keeps it
        _play.Items.Add(Setting(Cycle, "Solid Cliffs", 37, 2, ShellSettings.SolidCliffsRowNames, s => s.SolidCliffs ? 1 : 0, (s, v) => s.SolidCliffs = v == 1, live: false));
        _play.Items.Add(Setting(Cycle, "Smart A.I.", 38, 2, ShellSettings.SmartAiRowNames, s => ShellSettings.SmartAiRowIndex(s.SmartAi),
            (s, v) => { if (v < 2) s.SetSmartAi(v == 1 ? I76.Sim.Missions.SmartAi.All : I76.Sim.Missions.SmartAi.None); }, live: false));
        // Skip Intro Movies: from the next start
        _play.Items.Add(new Item
        {
            Flags = Check, Label = PlayOptionsScreen.SkipIntroRow, Pair = 36, N = 2,
            Cb = (it, m) =>
            {
                if (m == 6) it.Value = Settings.SkipIntro ? 1 : 0;
                else if (m == 8) { Settings.SkipIntro = it.Value != 0; _snap.SkipIntro = Settings.SkipIntro; }
                else if (m == 9) { Settings.SkipIntro = _snap.SkipIntro; it.Value = Settings.SkipIntro ? 1 : 0; }
            },
        });
        // Spliced Voices: Roguetrip's spoken lines and briefings (the shell's row): from the next job, as its lines are built when it loads
        _play.Items.Add(new Item
        {
            Flags = Check, Label = PlayOptionsScreen.SplicedVoiceRow, Pair = 39, N = 2,
            Cb = (it, m) =>
            {
                if (m == 6) it.Value = Settings.SplicedVoice ? 1 : 0;
                else if (m == 8) { Settings.SplicedVoice = it.Value != 0; _snap.SplicedVoice = Settings.SplicedVoice; I76.Game.Assets.RemixVoiceBank.Enabled = Settings.SplicedVoice; }
                else if (m == 9) { Settings.SplicedVoice = _snap.SplicedVoice; it.Value = Settings.SplicedVoice ? 1 : 0; I76.Game.Assets.RemixVoiceBank.Enabled = Settings.SplicedVoice; }
            },
        });
        // every row in the list, its place from 1 in the order added
        int place = 1;
        foreach (var it in _play.Items) { it.Pair = place++; it.Scrolls = true; }
        _play.Items.Add(DoneButton());
        _play.Items.Add(CancelButton());

        _cheater.Items = [
            Text("You have chosen an option that would make you a cheater. Cheaters aren't allowed to advance.", 47),
            Action("I'm a cheater", 11, () => { _snap.PlayOptions = Settings.PlayOptions; Switch(_main); }),
            Action("I'm a swinger", 13, () => Switch(_play)),
        ];

        // Graphic Detail: 1997 Mode, then an entry for each page (GraphicsPages: the original's rows on the pages they belong to, as the shell's sheet),
        // each a pad of its own on the same art with the page's name as its title, offering the rows a mission can take (Screen
        // Resolution, Renderer, 3D Garage and Menu Width are the shell's alone). Each page's Done, Cancel and Reset are its own rows';
        // the sheet's Reset is every page's.
        // the sheet's own row, 1997 Mode (applied on resume), over a blank row and the entries
        int sheetRow = 1;
        List<GraphicsRow> allOffered = [];
        foreach (var r in GraphicsPages.Rows[GraphicsPages.Sheet]) if (PortRow(r) is { } it) { it.Pair = sheetRow++; _graphics.Items.Add(it); allOffered.Add(r); _rowOf[it] = r; }
        var sheetPlace = GraphicsLayout.Pad(GraphicsPages.Sheet, sheetRow - 1, Settings.MenuFps);
        for (int p = GraphicsPages.FirstPage; p < GraphicsPages.Names.Length; p++)
        {
            var page = new Screen { Key = $"graphics{p}", Art = "grxdet1", Title = GraphicsPages.Names[p], Parent = _graphics };
            int row = 1, pg = p;
            List<GraphicsRow> offered = [];
            foreach (var r in GraphicsPages.Rows[p]) if (PortRow(r) is { } it) { it.Pair = row++; page.Items.Add(it); offered.Add(r); _rowOf[it] = r; }
            allOffered.AddRange(offered);
            ScrollIfOver(page, [.. page.Items], GraphicsLayout.Pad(p, row - 1, Settings.MenuFps));
            // Reset puts back the pad's own rows only: Cancel could not restore a row the pad does not show (the window, the renderer)
            page.Items.Add(new Item { Flags = Command, Label = "Reset", Pair = 17, Cb = (_, m) => { if (m == 4) { GraphicsPages.Reset(Settings, pg, offered); Live?.Invoke(Settings); _fps.Changed(); Switch(page); } } });
            page.Items.Add(DoneButton());
            page.Items.Add(CancelButton());
            _graphicsPages.Add(page);
            _graphics.Items.Add(Action(GraphicsPages.Names[p] + "...", sheetPlace.Entries[p - GraphicsPages.FirstPage], () => Switch(page)));
        }
        _graphics.Items.Add(new Item { Flags = Command, Label = "Reset", Pair = 17, Cb = (_, m) => { if (m == 4) { GraphicsPages.Reset(Settings, GraphicsPages.Sheet, allOffered); Live?.Invoke(Settings); _fps.Changed(); Switch(_graphics); } } });
        // the frame rate measured behind the pad, on the last line of the sheet and of each page ([port] menu_fps)
        if (Settings.MenuFps)
            foreach (var pad in _graphicsPages.Prepend(_graphics))
            {
                var line = new Item { Flags = Static, Label = FpsLabels.Measured(null, null), Pair = GraphicsLayout.PadRows };
                pad.Items.Add(line);
                _fpsLines.Add(line);
            }
        _graphics.Items.Add(DoneButton());
        _graphics.Items.Add(CancelButton());

        Item Level(string label, int row, int n, int at, bool live) =>
            Setting(Slider | Min1, label, row, n, null, s => Math.Clamp((int)s.Audio[at], 1, n - 1), (s, v) => s.Audio[at] = (byte)v, live,
                apply: () => Live?.Invoke(Settings), changed: () => LevelPreview.Play(this, Vfs, at));   // the preview on a change only, not on Cancel's restore (msg 9)
        _audio.Items = [
            Level("Music Level", 2, 11, 0, true),
            Level("SFX Level", 5, 11, 1, true),
            Level("Voice Level", 8, 11, 2, true),
            // the port's own, on the pad's last two rows: what the output carries (the bass shaker's signal mixed into stereo, or on the LFE of 5.1 and 7.1) and
            // the shaker signal's level, live (the shell's Audio Control has the same two)
            Setting(Cycle, "Output", 13, I76.Formats.Input.AudioOutputs.Names.Length, I76.Formats.Input.AudioOutputs.Names,
                s => (int)s.Output, (s, v) => s.Output = (I76.Formats.Input.AudioOutput)v, apply: () => Live?.Invoke(Settings)),
            Setting(Cycle, "LFE Level", 14, I76.Formats.Input.AudioOutputs.Levels.Length, I76.Formats.Input.AudioOutputs.LevelNames,
                s => Math.Max(0, Array.IndexOf(I76.Formats.Input.AudioOutputs.Levels, s.LfeLevel)), (s, v) => s.LfeLevel = I76.Formats.Input.AudioOutputs.Levels[v],
                apply: () => Live?.Invoke(Settings)),
            DoneButton(),
            CancelButton(),
        ];

        if (I76.Game.Assets.HiFiAudio.Installed)
        {
            // the port's own, only with a pack installed: HiFi Audio on or off (the shell's Audio Control row), live: sounds and movies started
            // after a change follow it. Under the levels with a blank row between (the network pad's CB Microphone takes rows 11 and 12: row 10 there)
            _audio.Items.Insert(3, Setting(Cycle, AudioControlRows.HiFiAudio, Net ? 10 : 11, 2, ["Off", "On"], s => s.HiFiAudio ? 1 : 0, (s, v) => s.HiFiAudio = v == 1,
                apply: () => { I76.Game.Assets.HiFiAudio.Enabled = Settings.HiFiAudio; Live?.Invoke(Settings); }));
        }

        if (Net)
        {
            // the port's own, on the row under the levels: the CB voice chat's microphone (the same setting as the shell's Audio Control), live
            var mics = PlayOptionsScreen.MicChoices();
            if (!mics.Contains(Settings.CbMic)) mics.Add(Settings.CbMic);
            var names = mics.Select(PlayOptionsScreen.MicLabel).ToArray();
            _audio.Items.Insert(3, Setting(Cycle, "CB Microphone", 32, mics.Count, names, s => Math.Max(0, mics.IndexOf(s.CbMic)), (s, v) => s.CbMic = mics[v],
                apply: () => Live?.Invoke(Settings)));
        }

        if (End is { } netEnd && Net)
        {
            // a network co-op mission's end: nothing to reconfigure here; the fork's host replays it or takes everyone back to the lobby for the
            // whole group (rows 8 and 9, where the single-player end menu has Replay and Reconfigure), the others are told the host chooses
            _end.Items = [Text(netEnd.Message, 47)];
            if (CoopReplay) _end.Items.Add(Action(I76.Net.Hud.NetMenu.Replay, 8, () => AskExit(_end, MenuOutcome.CoopReplay, I76.Net.Hud.NetMenu.ReplayQuestion)));
            if (CoopLobby) _end.Items.Add(Action(I76.Net.Hud.NetMenu.Lobby, 9, () => AskExit(_end, MenuOutcome.CoopLobby, I76.Net.Hud.NetMenu.LobbyQuestion)));
            if (CoopWaitHost) _end.Items.Add(Text(I76.Net.Hud.NetMenu.WaitingForHost, 8));
            _end.Items.Add(Action(I76.Net.Hud.NetMenu.Leave, 10, () => AskExit(_end, MenuOutcome.Abort, LeaveLine)));
            _end.Items.Add(Action(I76.Net.Hud.NetMenu.Exit, 11, () => AskExit(_end, MenuOutcome.Exit, QuitLine)));
            _end.Selected = 1;
        }
        else if (End is { } end)
        {
            _end.Items = [
                Text(end.Cheated ? "Congratulations! You won! Not too bad for a cheater. Sorry, but you can't advance." : end.Message, 47),
                // the cheater's line, or the port's checkpoint on the free line over Replay after a failure
                end.Cheated ? Action("Turn off Cheater Options", four ? 8 : 7, CheaterOff)
                    : CanRetry ? Action("Retry from Checkpoint", four ? 8 : 7, () => Close(MenuOutcome.RetryCheckpoint)) : Text(null, four ? 8 : 7),
                Action("Replay", four ? 9 : 8, () => Close(MenuOutcome.Replay)),
            ];
            if (!four) _end.Items.Add(Action("Reconfigure", 9, () => Close(MenuOutcome.Reconfigure)));
            _end.Items.Add(Action("Abort Mission", 10, () => AskExit(_end, MenuOutcome.Abort)));
            _end.Items.Add(Action("Exit Game", 11, () => AskExit(_end, MenuOutcome.Exit)));
            if (!end.Cheated && CanRetry && SaveBookmark is not null) _end.Items.Add(SaveBookmarkItem(_end, 12));
            _end.Selected = end.Cheated || CanRetry ? 1 : 2;
        }

        // the order numbers: regenerated when the mission number changes, for t/m/n/s/p missions
        if (Mission.Length >= 3 && "tmnsp".Contains(char.ToLowerInvariant(Mission[0])) && int.TryParse(Mission.AsSpan(1, 2), out int no))
        {
            if (no != _orderMission) { _orderMission = no; _orderBase = new Random().Next(0x8000) % 992 + (no + 900) * 1000; }
            Screen?[] order = [_main, null, _abort, _play, _graphics, _audio, _exit];
            for (int k = 0; k < order.Length; k++) if (order[k] is { } sc) sc.Order = _orderBase + k;
            foreach (var page in _graphicsPages) page.Order = _graphics.Order;
        }
    }

    /// <summary>
    /// A Graphic Detail pad whose <paramref name="rows"/> (Pair 1..n) outnumber its lines (<paramref name="place"/>): every one of them
    /// becomes the list over its first rows that scrolls (upstream's scrolling pads), the rest of the pad staying put. Rows that fit
    /// are left as they are. All of them: a row past pair 14 left out of the list would sit on a button's pair (15 to 17).
    /// </summary>
    private static void ScrollIfOver(Screen pad, List<Item> rows, GraphicsLayout.Place place)
    {
        if (!place.Scrolls) return;
        pad.FirstRow = place.First;
        pad.VisibleRows = place.Shown;
        foreach (var it in rows) it.Scrolls = true;
    }

    /// <summary>A row over a key that may be absent or over two keys (Visibility Range, HD Textures): Done and Cancel copy the row's keys whole (GraphicsPages.Copy).</summary>
    private Item Keyed(GraphicsRow r, string label, string[] names, Func<ShellSettings, int> get, Action<ShellSettings, int> put, Action apply, Func<ShellSettings, string[]>? namesNow = null) => new()
    {
        Flags = Cycle, Label = label, N = names.Length, Names = names,
        Cb = (it, m) =>
        {
            switch (m)
            {
                case 6: it.Value = get(Settings); break;
                case 7: put(Settings, it.Value); apply(); break;
                case 8: GraphicsPages.Copy(r, Settings, _snap); break;
                case 9: GraphicsPages.Copy(r, _snap, Settings); it.Value = get(Settings); apply(); break;
            }
            // a row whose words follow the keys (HD Textures: a size set in the file shows as itself until the row is changed)
            if (namesNow is not null) it.Names = namesNow(Settings);
        },
    };

    /// <summary>One of Graphic Detail's rows as a pad item (its row set by the page), or null for a row the pad does not offer: the shell's window, start-up and garage rows, and HD Textures with no pack.</summary>
    private Item? PortRow(GraphicsRow r)
    {
        string[] offOn = ["Off", "On"];
        string mark = ShellSettings.PortMark;
        Action live = () => { Live?.Invoke(Settings); _fps.Changed(); };
        Item G(int flags, string label, int n, string[]? names, int at) =>
            Setting(flags, label, 0, n, names, s => s.Graphics[at], (s, v) => s.Graphics[at] = (byte)v, apply: live);
        switch (r)
        {
            // the original's rows in the graphics block
            // the port's preset over the costly rows (QualityPreset): its word read back from the rows, a step sets every row of the next
            // column, live; Done and Cancel commit or restore its rows
            case GraphicsRow.Quality:
                var qs = I76.Game.Assets.HdTextures.AvailableSizes;
                bool qPacks = TextureRow.Offered(qs, qs.Length > 0 || I76.Game.Assets.HdTextures.Installed);
                string[] custom = [.. QualityPreset.Names.Select(_ => QualityPreset.Custom)];
                return new Item
                {
                    Flags = Cycle, Label = QualityPreset.Label, N = QualityPreset.Names.Length, Names = QualityPreset.Names,
                    Cb = (it, m) =>
                    {
                        switch (m)
                        {
                            case 7: QualityPreset.Apply(Settings, it.Value, qs, qPacks); live(); break;
                            case 8: QualityPreset.Copy(Settings, _snap); break;
                            case 9: QualityPreset.Copy(_snap, Settings); live(); break;
                        }
                        // Custom shows on every step's place, the step from it going to Original
                        int c = QualityPreset.Match(Settings, qs, qPacks);
                        it.Value = c < 0 ? QualityPreset.Names.Length - 1 : c;
                        it.Names = c < 0 ? custom : QualityPreset.Names;
                    },
                };
            case GraphicsRow.MonitorBrightness: return G(Numeric | Min1 | WrapAround | OneIsNumber, "Monitor Brightness", 11, null, 0xc);
            case GraphicsRow.TerrainDetail: return G(Cycle, "Terrain Detail", 2, ["Low", "High"], 0x2);
            case GraphicsRow.ShadowDetail: return Keyed(r, "Shadow Detail", ShadowDetailRow.Names, ShadowDetailRow.Index, ShadowDetailRow.Put, live);   // Ultra*: [port] shadow_detail over High
            case GraphicsRow.ExtInstruments: return G(Cycle, "Ext. Instrum. Disp.", 2, offOn, 0xe);
            // the original's Rear Mirror (+0xd) and [port] side_mirrors in one row (MirrorsRow: Off, Rear, Rear + Left, All; the rear's
            // Low and an on set by hand are kept unless the row is changed), live
            case GraphicsRow.Mirrors:
                return Keyed(r, "Mirrors", I76.Game.Sim.MirrorsRow.Names, I76.Game.Sim.MirrorsRow.Index, I76.Game.Sim.MirrorsRow.Put, live);
            // [port] mirror_rate (MirrorRateRow: Alternate, Half, Full), live
            case GraphicsRow.MirrorRate: return Setting(Cycle, "Mirror Rate", 0, I76.Game.Sim.MirrorRateRow.Names.Length, I76.Game.Sim.MirrorRateRow.Names, s => (int)s.MirrorRate, (s, v) => s.MirrorRate = (I76.Game.Sim.MirrorRate)v, apply: live);
            // [port] radar_sweep (RadarSweepRow: Stepped, Smooth), live; shown when a pack is there
            case GraphicsRow.RadarSweep:
                if (!I76.Game.Assets.HdTextures.Installed) return null;
                return Setting(Cycle, "Radar Sweep", 0, I76.Game.Sim.RadarSweepRow.Names.Length, I76.Game.Sim.RadarSweepRow.Names, s => I76.Game.Sim.RadarSweepRow.Clamp(s.RadarSweep), (s, v) => s.RadarSweep = v, apply: live);
            // [port] mirror_haze (MirrorHazeRow: Off, Low, Med, High), live
            case GraphicsRow.MirrorHaze: return Setting(Cycle, "Mirror Haze", 0, I76.Game.Sim.MirrorHazeRow.Names.Length, I76.Game.Sim.MirrorHazeRow.Names, s => I76.Game.Sim.MirrorHazeRow.Clamp(s.MirrorHaze), (s, v) => s.MirrorHaze = v, apply: live);
            // [port] mirror_aa (MirrorAaRow: Off, 2x, 4x, 8x, SMAA, 2x+SMAA, As View), live
            case GraphicsRow.MirrorAa: return Setting(Cycle, "Mirror AA", 0, I76.Game.Sim.MirrorAaRow.Names.Length, I76.Game.Sim.MirrorAaRow.Names, s => I76.Game.Sim.MirrorAaRow.Clamp(s.MirrorAa), (s, v) => s.MirrorAa = v, apply: live);
            // [port] draw_distance in the mission's look (VisibilityRange: Far the original's 600 m, Max* 20 km), live
            case GraphicsRow.VisibilityRange:
                return Keyed(r, "Visibility Range", VisibilityRange.Names, s => VisibilityRange.Index(s, Faithful), (s, v) => VisibilityRange.Put(s, Faithful, v), live);
            // the port's MSAA in +0x8 (the shell's list, 8x too), live
            case GraphicsRow.AntiAliasing: return Keyed(r, "Anti-Aliasing", AntiAliasingRow.Names, AntiAliasingRow.Index, AntiAliasingRow.Put, live);   // SMAA*: [port] screen_aa over Off or 2x
            // [port] world_textures and car_textures (TextureRow): 1997 or a size when a pack is there; both to or from 1997 live, a size from the next mission
            case GraphicsRow.WorldTextures:
            case GraphicsRow.CarTextures:
                var sizes = I76.Game.Assets.HdTextures.AvailableSizes;
                if (!TextureRow.Offered(sizes, sizes.Length > 0 || I76.Game.Assets.HdTextures.Installed)) return null;
                var words = TextureRow.Names(Settings, r, sizes);
                return Keyed(r, TextureRow.Label(r), words, s => TextureRow.Index(s, r, sizes), (s, v) => TextureRow.Put(s, r, sizes, v), live, s => TextureRow.Names(s, r, sizes));
            // the frame rate limiter and vsync (drawing only; the simulation keeps its own rate), live
            case GraphicsRow.VSync: return Setting(Cycle, "VSync", 0, 2, offOn, s => s.VSync ? 1 : 0, (s, v) => s.VSync = v != 0, apply: live);
            case GraphicsRow.MaxFps: return Setting(Cycle, "Max FPS", 0, I76.Sim.Views.FrameLimit.Names.Length, I76.Sim.Views.FrameLimit.Names, s => s.MaxFps, (s, v) => s.MaxFps = v, apply: live);
            // [port] dev_fps: the frame rate and frame time in the window's top right corner, live (Main's ApplyGraphics)
            case GraphicsRow.ShowFps: return Setting(Cycle, "Show FPS", 0, 2, offOn, s => s.DevFps ? 1 : 0, (s, v) => s.DevFps = v != 0, apply: live);
            // the 3D view drawn at 50 to 200 % of the window (the HUD and menus are not scaled), live: the shell's Render Scale row
            case GraphicsRow.RenderScale: return Setting(Cycle, "Render Scale", 0, I76.Game.Boot.RenderScale.Names.Length, I76.Game.Boot.RenderScale.Shown, s => s.RenderScale, (s, v) => s.RenderScale = v, apply: live);
            // the modern look's plants, live
            case GraphicsRow.Vegetation: return Setting(Cycle, "Vegetation", 0, 3, ["Off", "Low" + mark, "High" + mark], s => s.Vegetation, (s, v) => s.Vegetation = v, apply: live);
            // the modern look's SSAO ([port] ambient_occlusion), live
            case GraphicsRow.AmbientOcclusion: return Setting(Cycle, "Ambient Occlusion", 0, 2, ["Off", "On" + mark], s => s.AmbientOcclusion ? 1 : 0, (s, v) => s.AmbientOcclusion = v != 0, apply: live, changed: () => _reflections?.Cb?.Invoke(_reflections, 6));
            // the modern look's aerial haze, glow and screen-space reflections (AirRows), live; Reflections reads Needs AO and keeps its
            // value while Ambient Occlusion is Off
            case GraphicsRow.Haze: return Setting(Cycle, "Haze", 0, AirRows.HazeNames.Length, AirRows.HazeNames, s => AirRows.ClampHaze(s.Haze), (s, v) => s.Haze = v, apply: live);
            case GraphicsRow.Glow: return Setting(Cycle, "Glow", 0, AirRows.GlowNames.Length, AirRows.GlowNames, s => AirRows.ClampGlow(s.Glow), (s, v) => s.Glow = v, apply: live);
            case GraphicsRow.Reflections:
                return _reflections = Keyed(r, "Reflections", AirRows.ReflectionNames, s => s.Reflections ? 1 : 0, (s, v) => { if (s.AmbientOcclusion) s.Reflections = v != 0; }, live,
                    s => s.AmbientOcclusion ? AirRows.ReflectionNames : [AirRows.NeedsAo, AirRows.NeedsAo]);
            // the main 3D views' field of view (ViewFov: Monitor, or degrees across the window; the 2D dash, mirror and binoculars keep their own), live
            case GraphicsRow.FieldOfView: return Setting(Cycle, "Field of View", 0, I76.Sim.Views.ViewFov.Names.Length, I76.Sim.Views.ViewFov.Names, s => s.FieldOfView, (s, v) => s.FieldOfView = v, apply: live);
            // the modern look's car paint and cockpit hood: 0 (Matte, the default) to 100 (Gloss) in fives, Satin at 50, live: the shell's Hood Gloss row
            // (a level set by hand in the file shows as the nearest step and is kept unless the row is stepped)
            case GraphicsRow.HoodGloss:
                return Setting(Cycle, "Hood Gloss", 0, I76.Sim.Views.PaintFinish.Steps.Length, I76.Sim.Views.PaintFinish.StepNames, s => I76.Sim.Views.PaintFinish.NearestStep(s.HoodGloss),
                    (s, v) => { if (I76.Sim.Views.PaintFinish.NearestStep(s.HoodGloss) != v) s.HoodGloss = I76.Sim.Views.PaintFinish.Steps[v]; }, apply: live);
            // the 1997 look: off, the original's 3D card or its software renderer, applied on resume (as F2)
            case GraphicsRow.Look1997: return Setting(Cycle, "1997 Mode", 0, 3, ["Off" + mark, "3D Card", "Software"], s => !s.Look1997 ? 0 : s.SoftwareRenderer ? 2 : 1, (s, v) => { s.Look1997 = v != 0; s.SoftwareRenderer = v == 2; }, live: false);
            // [port] lighting_calibration (LightingRow): the modern look's, live (the calibration solved again)
            case GraphicsRow.Lighting: return Setting(Cycle, LightingRow.Label, 0, LightingRow.Names.Length, LightingRow.Names, LightingRow.Index, LightingRow.Put, apply: live);
            // the modern look's palette grade (SoftwareLook), live
            case GraphicsRow.PaletteGrade: return Setting(Cycle, "1997 Palette Grade", 0, 2, offOn, s => s.PaletteGrade ? 1 : 0, (s, v) => s.PaletteGrade = v != 0, apply: live);
            // the software renderer's double image on a big cockpit hit (the original's in the 1997 look, smooth in the modern look), live
            case GraphicsRow.CrashBlur: return Setting(Cycle, "Crash Blur", 0, 2, I76.Sim.Views.CrashBlurMode.Names, s => Math.Clamp(s.CrashBlur, 0, 1), (s, v) => s.CrashBlur = v, apply: live);
            // upstream's: the modern look's motion blur (Forward+ only) and clouds (Flat or Volumetric, Forward+ and Mobile), live
            case GraphicsRow.MotionBlur: return Setting(Cycle, "Motion Blur", 0, 2, ["Off", "On" + mark], s => s.MotionBlur ? 1 : 0, (s, v) => s.MotionBlur = v != 0, apply: live);
            case GraphicsRow.Clouds: return Setting(Cycle, "Clouds", 0, 2, CloudsRow.Names, CloudsRow.Index, (s, v) => s.Clouds = v, apply: live);
            // [port] smoke_lighting and heat_shimmer (HeatRows): the modern look's, live
            case GraphicsRow.SmokeLighting: return Setting(Cycle, SmokeLightingRow.Label, 0, 2, SmokeLightingRow.Names, SmokeLightingRow.Index, SmokeLightingRow.Put, apply: live);
            // [port] smoke_hang (SmokeLingerRow), gun_smoke and own_smoke: the modern look's, live (a new life with the puffs made after it)
            case GraphicsRow.SmokeLinger: return Setting(Cycle, SmokeLingerRow.Label, 0, SmokeLingerRow.Names.Length, SmokeLingerRow.Names, SmokeLingerRow.Index, SmokeLingerRow.Put, apply: live);
            case GraphicsRow.GunSmoke: return Setting(Cycle, GunSmokeRow.Label, 0, GunSmokeRow.Names.Length, GunSmokeRow.Names, GunSmokeRow.Index, GunSmokeRow.Put, apply: live);
            case GraphicsRow.OwnSmoke: return Setting(Cycle, OwnSmokeRow.Label, 0, OwnSmokeRow.Names.Length, OwnSmokeRow.Names, OwnSmokeRow.Index, OwnSmokeRow.Put, apply: live);
            case GraphicsRow.HeatShimmer: return Setting(Cycle, HeatShimmerRow.Label, 0, 3, HeatShimmerRow.Names, HeatShimmerRow.Index, HeatShimmerRow.Put, apply: live);
            case GraphicsRow.HeatStrength: return Setting(Cycle, HeatStrengthRow.Label, 0, HeatStrengthRow.Names.Length, HeatStrengthRow.Names, HeatStrengthRow.Index, HeatStrengthRow.Put, apply: live);
            // [port] terrain_shadows (TerrainShadowsRow): the modern look's, live (a bake starts on a worker and eases in)
            case GraphicsRow.TerrainShadows: return Setting(Cycle, TerrainShadowsRow.Label, 0, 3, TerrainShadowsRow.Names, TerrainShadowsRow.Index, TerrainShadowsRow.Put, apply: live);
            // [port] road_detail (RoadDetailRow): the modern look's, live
            case GraphicsRow.RoadDetail: return Setting(Cycle, RoadDetailRow.Label, 0, 3, RoadDetailRow.Names, RoadDetailRow.Index, RoadDetailRow.Put, apply: live);
            // Screen Resolution, Renderer, 3D Garage, Menu Width (the menu pages only): the shell's alone
            default: return null;
        }
    }

    /// <summary>Save Bookmark: once written, the line says so and is no longer chosen (a second press would only save the same checkpoint again).</summary>
    private Item SaveBookmarkItem(Screen on, int pair)
    {
        Item it = null!;
        it = Action("Save Bookmark", pair, () =>
        {
            if (SaveBookmark?.Invoke() != true) return;
            int at = on.Items.IndexOf(it);
            if (at < 0) return;
            on.Items[at] = Text("Bookmark Saved", pair);
            if (on.Selected == at) on.Selected = Next(on, at, -1);
            QueueRedraw();
        });
        return it;
    }

    private void CheaterOff()
    {
        Settings.PlayOptions &= ~0x1c;
        _snap.PlayOptions = Settings.PlayOptions;
        Settings.Save();
        CheatsOff?.Invoke();
        _end.Items[0].Label = "Yeah! Now you're respectable. What next?";
        _end.Items[1] = Text(null, _end.Items[1].Pair);
        _end.Selected = 2;
        QueueRedraw();
    }

    /// <summary>
    /// Report a Bug (the row, or Ctrl+F11): the report is written at once (the game is paused under the menu already) and the
    /// pad says where it went, with Open Folder (the file browser on the bug-reports folder) and Done back to the Options Menu.
    /// </summary>
    private void ReportBug()
    {
        if (BugReport is null) return;
        var (ok, text, folder) = BugReport();
        _bug.Items = [Text(text, 47)];
        if (ok && folder is not null)
            _bug.Items.Add(new Item { Flags = Command, Label = "Open Folder", Pair = 17, Cb = (_, m) => { if (m == 4) OS.ShellOpen(folder); } });
        _bug.Items.Add(new Item { Flags = Button, Label = "Done", Pair = 15, Cb = (_, m) => { if (m == 4) Switch(_main); } });
        _bug.Selected = _bug.Items.Count - 1;
        Switch(_bug);
    }

    /// <summary>The co-op host's rows on the network pad (rows 7 to 9), before Report a Bug: the pad's order is its rows' order.</summary>
    private void InsertCoopRows()
    {
        var rows = new List<Item>();
        if (CoopNextTitle is not null) rows.Add(Action(I76.Net.Hud.NetMenu.Next, 7, () => Close(MenuOutcome.CoopNext)));
        if (CoopReplay) rows.Add(Action(I76.Net.Hud.NetMenu.Replay, 8, () => AskExit(_main, MenuOutcome.CoopReplay, I76.Net.Hud.NetMenu.ReplayQuestion)));
        if (CoopLobby) rows.Add(Action(I76.Net.Hud.NetMenu.Lobby, 9, () => AskExit(_main, MenuOutcome.CoopLobby, I76.Net.Hud.NetMenu.LobbyQuestion)));
        // the fork's in-game GAME SETUP: the melee host's form for the next round (row 7, free in a melee); a co-op host's is the lobby's
        if (GameSetup is not null) rows.Add(Action(GameSetupLabel, 7, OpenGameSetup, "$0.00"));
        else if (GameSetupInLobby) rows.Add(new Item { Flags = Act, Label = GameSetupLobbyLabel, Pair = 10, N = 1, Refused = () => true, Cb = (_, _) => { } });
        int at = _main.Items.FindIndex(i => i.Pair == BugRow);
        _main.Items.InsertRange(at < 0 ? _main.Items.Count - 1 : at, rows);
    }

    public const string GameSetupLabel = "Game Setup", GameSetupLobbyLabel = "Game Setup (in the lobby)";

    /// <summary>
    /// Game Setup: the host form (MeleeScreen with <c>FromGame</c>) as a whole screen of a hosted shell over the running game, as Controls is
    /// hosted; APPLY hands the next round's setup to <see cref="ChangeGame"/>, CANCEL or Esc nothing; either comes back to the pad.
    /// </summary>
    private void OpenGameSetup()
    {
        if (GameSetup?.Invoke() is not { } now) return;
        _gameSetupOpen = true;
        OpenHosted(new MeleeScreen
        {
            Mode = 3, FromGame = now,
            RoundDone = s => { if (s is not null) ChangeGame?.Invoke(s); Callable.From(CloseControls).CallDeferred(); },
        }, full: true);
    }

    private bool _gameSetupOpen;

    private const string SweetheartLine = "Are you gonna leave me, Sweetheart?";
    /// <summary>The network game's own questions (the port's): leaving the game is not quitting the program.</summary>
    private const string LeaveLine = I76.Net.Hud.NetMenu.LeaveQuestion, QuitLine = I76.Net.Hud.NetMenu.ExitQuestion;

    private void AskExit(Screen from, MenuOutcome yes, string? question = null)
    {
        _exit.Parent = from;
        _exitYes = yes;
        _exit.Items[1].Label = question ?? SweetheartLine;
        Switch(_exit);
    }

    // ---- flow ------------------------------------------------------------------------------------

    /// <summary>Force Feedback changed in the pad: the pad's rumble, the wheel or nothing at once (the wheel opened or released).</summary>
    private void ApplyForce()
    {
        I76.Game.ForceFeedback.UseWheel = Settings.ForceFeedbackWheel;
        I76.Game.ForceFeedback.Enabled = Settings.ForceFeedback;
        I76.Game.ForceFeedback.Mode = Settings.RumbleMode;
    }

    /// <summary>The menu screen switch: every item told msg 6, the selection kept; null closes the menu (resume).</summary>
    private void Switch(Screen? s)
    {
        if (s is null) { Close(_screen == _end ? MenuOutcome.Abort : MenuOutcome.Resume); return; }
        _screen = s;
        foreach (var it in s.Items) it.Cb?.Invoke(it, 6);
        if (s == _cheater) s.Selected = 2;
        if (s.Selected >= s.Items.Count || !Usable(s.Items[s.Selected])) s.Selected = Next(s, s.Selected, +1);
        EnsureVisible();
        QueueRedraw();
    }

    /// <summary>MenuDone: msg 8 to every item but the buttons, then the parent — or the cheater warning from Play Options with a cheat on.</summary>
    private void Done()
    {
        // the sheet's Done commits its pages' rows too: each read back first (the sheet's Reset or Quality may have set them since the page was shown)
        if (_screen == _graphics) foreach (var it in _graphicsPages.SelectMany(p => p.Items)) if (it.Type != Button) it.Cb?.Invoke(it, 6);
        foreach (var it in Committed()) if (it.Type != Button) it.Cb?.Invoke(it, 8);
        if (_screen == _play && (Settings.PlayOptions & 0x1c) != 0) { Switch(_cheater); return; }
        Switch(_screen.Parent);
    }

    /// <summary>MenuCancel: msg 9 to every item but the buttons, then the parent.</summary>
    private void Cancel()
    {
        foreach (var it in Committed()) if (it.Type != Button) it.Cb?.Invoke(it, 9);
        Switch(_screen.Parent);
    }

    /// <summary>
    /// The items a pad's Done and Cancel commit or restore: its own; Graphic Detail's sheet, which has no rows of its own but whose Reset
    /// is every page's, its pages' too (a page's Done has already committed its rows, so the sheet's Cancel undoes only what is newer).
    /// </summary>
    private IEnumerable<Item> Committed() => _screen == _graphics ? _graphics.Items.Concat(_graphicsPages.SelectMany(p => p.Items)) : _screen.Items;

    private bool _closed;

    private void Close(MenuOutcome outcome)
    {
        if (_closed) return;
        _closed = true;
        Settings.Save();
        Live?.Invoke(Settings);
        Closed(outcome);
        QueueFree();
    }

    private static bool Usable(Item? it) => it?.Cb is not null && it.Refused?.Invoke() != true;

    private static int Next(Screen s, int from, int dir)
    {
        int n = s.Items.Count;
        for (int k = 1; k <= n; k++)
        {
            int i = ((from + dir * k) % n + n) % n;
            if (Usable(s.Items[i])) return i;
        }
        return Math.Clamp(from, 0, n - 1);
    }

    /// <summary>+ and − with clamping for sliders and numbers (unless they wrap), wrapping for everything else; msg 7 after.</summary>
    private static void Step(Item it, int dir)
    {
        if ((it.Flags & OwnStep) != 0) { it.Cb?.Invoke(it, dir > 0 ? 2 : 3); StepPlain(it, dir); it.Cb?.Invoke(it, 7); return; }
        StepPlain(it, dir);
        it.Cb?.Invoke(it, 7);
    }

    private static void StepPlain(Item it, int dir)
    {
        int min = (it.Flags >> 12) & 1;
        if (it.N <= 1) { it.Value = 0; return; }
        bool clamp = (it.Flags & (Slider | Numeric)) != 0 && (it.Flags & WrapAround) == 0;
        int v = it.Value + dir;
        if (v >= it.N) v = clamp ? it.N - 1 : min;
        else if (v < min) v = clamp ? min : it.N - 1;
        it.Value = v;
    }

    // ---- input ------------------------------------------------------------------------------

    private I76.Game.Shell.Shell? _host;

    /// <summary>
    /// Controls (and from it Mouse Options, the key map and the controller screen) as the shell's own screens: a shell with nothing but
    /// that overlay on the pad's place over the paused game. The pad hides while it is up and takes no input; each screen's Done saves
    /// its own (the key map's Done puts the bindings in use, Controls.Save), Cancel and Esc come back unchanged. The menu commits nothing
    /// of its own on the way there and takes only those settings back (<see cref="ControlsMenuScreen.CopyControls"/>: force feedback
    /// and head tracking, applied at once, and the mouse's), so its own Done and Cancel still decide the rest.
    /// </summary>
    private void OpenControls() => OpenHosted(new ControlsMenuScreen());

    private void OpenHosted(ShellScreen screen, bool full = false)
    {
        if (_host is not null || GetParent() is not { } parent) return;
        Visible = false;
        _pressed = null;
        _host = new I76.Game.Shell.Shell
        {
            Install = new GameInstall(InstallDir), OnLaunch = _ => { }, Faithful = Faithful, Name = full ? "GameSetupHost" : "ControlsHost",
            Hosted = screen, HostedFull = full,
            HostDone = () => Callable.From(CloseControls).CallDeferred(),
        };
        parent.AddChild(_host);
    }

    private void CloseControls()
    {
        if (_host?.Settings is { } hosted)
        {
            // force feedback and the mouse's settings as the Controls sheet and Mouse Options left them (their Done saved them; their
            // Cancel put them back), into what the menu holds, force feedback applied at once
            ControlsMenuScreen.CopyControls(hosted, Settings);
            ControlsMenuScreen.CopyControls(hosted, _snap);
            ApplyForce();
            I76.Game.HeadTracker.Apply(Settings);   // head tracking as the sheet left it (it applied each click already)
            // the host form's rules as Game Setup left them (its APPLY saved them, its CANCEL put them back): the menu's own save keeps them
            if (_gameSetupOpen)
                foreach (var s in new[] { Settings, _snap })
                    (s.CarReset, s.CbRadio, s.IgnitionStaysOn, s.HostCrosshair, s.HostTurrets1997, s.Handicaps, s.ShareMaps, s.HiddenContent, s.HostBotSkillDifficulty)
                        = (hosted.CarReset, hosted.CbRadio, hosted.IgnitionStaysOn, hosted.HostCrosshair, hosted.HostTurrets1997, hosted.Handicaps, hosted.ShareMaps, hosted.HiddenContent, hosted.HostBotSkillDifficulty);
        }
        _gameSetupOpen = false;
        _host?.QueueFree();
        _host = null;
        _padNav.Settle();
        Visible = true;
        QueueRedraw();
    }

    public override void _Input(InputEvent e)
    {
        if (_closed || _host is not null) return;
        if (e is InputEventKey { Pressed: true } k)
        {
            GetViewport().SetInputAsHandled();
            // Ctrl+F11, the bug report key in play, on the pad too
            if (k is { Keycode: Key.F11, CtrlPressed: true, AltPressed: false, ShiftPressed: false, Echo: false }) { ReportBug(); return; }
            if (!Navigate(k.Keycode, k.ShiftPressed)) return;
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown, Pressed: true } wheel)
        {
            GetViewport().SetInputAsHandled();
            if (_pressed is not null || _screen.MaxScroll == 0) return;
            _screen.Scroll = Math.Clamp(_screen.Scroll + (wheel.ButtonIndex == MouseButton.WheelUp ? -1 : 1), 0, _screen.MaxScroll);
            QueueRedraw();
        }
        else if (e is InputEventMouseMotion mm)
        {
            // the tooltip follows the mouse over the rows (else the selection, for the keys and the pad)
            (_hover, _) = Hit(ToPad(mm.Position));
            // the frame rate's line is not a row to pick, but it has a tooltip
            if (_hover is null && _fpsLines.FirstOrDefault(_screen.Items.Contains) is { } fl && Inside(Rects(fl).A, ToPad(mm.Position))) _hover = fl;
            _pointer = mm.Position;
            _byPointer = true;
        }
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
        {
            GetViewport().SetInputAsHandled();
            var p = ToPad(mb.Position);
            var (hit, mark) = Hit(p);
            if (mb.Pressed)
            {
                _tip?.Restart();
                if (hit is null) return;
                _screen.Selected = _screen.Items.IndexOf(hit);
                if (mark >= 0) hit.Value = mark + 1;
                (_pressed, _pressedMark) = (hit, mark);
                QueueRedraw();
                return;
            }
            var was = _pressed;
            int wasMark = _pressedMark;
            (_pressed, _pressedMark) = (null, -1);
            if (was is null || hit != was) return;
            if (wasMark >= 0) { if (mark == wasMark) was.Cb?.Invoke(was, 7); }
            else if (was.Type is Act or Button or Command) { if (Usable(was)) was.Cb?.Invoke(was, 4); }
            else Step(was, +1);
            QueueRedraw();
        }
    }

    /// <summary>
    /// The keyboard's navigation (and the pad's, which presses the same keys): arrows and Tab move, Right/Left/Space step a value,
    /// Enter acts or is Done, Esc cancels. Returns whether the key did anything (a redraw follows).
    /// </summary>
    private bool Navigate(Key key, bool shift = false)
    {
        if (_pressed is not null) return false;
        _byPointer = false;
        _tip?.Restart();
        var s = _screen;
        var it = s.Items.Count > 0 ? s.Items[Math.Clamp(s.Selected, 0, s.Items.Count - 1)] : null;
        switch (key)
        {
            case Key.Down or Key.Kp2: s.Selected = Next(s, s.Selected, +1); break;
            case Key.Up or Key.Kp8: s.Selected = Next(s, s.Selected, -1); break;
            case Key.Tab: s.Selected = Next(s, s.Selected, shift ? -1 : +1); break;
            case (Key.Right or Key.Kp6 or Key.Space) when Usable(it) && !shift: Step(it!, +1); break;
            case (Key.Left or Key.Kp4) when Usable(it) && !shift: Step(it!, -1); break;
            case Key.Enter or Key.KpEnter when Usable(it):
                if (it!.Type is Act or Button or Command) it.Cb!(it, 4);
                else Done();
                break;
            case Key.Escape when !s.EscIgnored: Cancel(); break;
            default: return false;
        }
        EnsureVisible();
        QueueRedraw();
        return true;
    }

    private readonly I76.Formats.Input.PadRepeater _padNav = new();
    private bool? _sdRefused;

    /// <summary>
    /// The pad (the port's): the D-pad and the left stick press the arrow keys (auto-repeating), A is Enter, B and Start are Esc.
    /// Polled, not event driven, so that a held stick repeats; the press that opened the menu (Start) is ignored until released.
    /// </summary>
    public override void _Process(double delta)
    {
        using var __fs = I76.Game.Boot.FrameSections.Time(I76.Game.Boot.FrameSections.Sec.Ui);
        if (_closed) return;
        using var _ = Hitch.Time(Hitch.Phase.Shell);
        MeasureFps();
        // the game runs on under a network menu: Self Destruct greys out the moment the car dies or the game is decided
        if (SelfDestructRefused?.Invoke() is { } refused && refused != _sdRefused)
        {
            _sdRefused = refused;
            if (_screen.Items.Count > 0 && !Usable(_screen.Items[Math.Clamp(_screen.Selected, 0, _screen.Items.Count - 1)])) _screen.Selected = Next(_screen, _screen.Selected, +1);
            QueueRedraw();
        }
        if (_host is not null) { _padNav.Settle(); return; }
        TrackTip(delta);
        var pads = Controls.PadSource.Read();
        var raw = pads.Count > 0 && Controls.Focused() ? pads[0] : default;
        var step = _padNav.Update(raw, delta);
        if (!step.Any) return;
        var dir = step.Dir switch { I76.Formats.Input.NavDir.Up => Key.Up, I76.Formats.Input.NavDir.Down => Key.Down, I76.Formats.Input.NavDir.Left => Key.Left, I76.Formats.Input.NavDir.Right => Key.Right, _ => Key.None };
        if (dir != Key.None) Navigate(dir);
        if ((step.Buttons & I76.Formats.Input.PadRepeater.Btn.Accept) != 0) Navigate(Key.Enter);
        else if ((step.Buttons & (I76.Formats.Input.PadRepeater.Btn.Back | I76.Formats.Input.PadRepeater.Btn.Start)) != 0) Navigate(Key.Escape);
    }

    /// <summary>The first selectable item whose rect A or B holds the point (edges inclusive), or one of a slider's marks.</summary>
    private (Item?, int) Hit(Vector2 p)
    {
        foreach (var it in _screen.Items)
        {
            if (!Usable(it) || !Shown(it)) continue;
            var (a, b) = Rects(it);
            if (Inside(a, p) || (b is { } bb && Inside(bb, p))) return (it, -1);
            if (it.Type == Slider)
                for (int k = 0; k < it.N - 1; k++)
                    if (Inside(new Rect4(a.X0 + 5 + 17 * k, a.Y0 + 28, a.X0 + 5 + 17 * k + 17, a.Y0 + 28 + 17), p)) return (it, k);
        }
        return (null, -1);
    }

    private static bool Inside(Rect4 r, Vector2 p) => p.X >= r.X0 && p.X <= r.X1 && p.Y >= r.Y0 && p.Y <= r.Y1;

    // ---- layout ---------------------------------------------------------------------------

    private readonly record struct Rect4(int X0, int Y0, int X1, int Y1);

    private static int RowY(int r) => 84 + 23 * (r - 1);
    private static Rect4 RowA(int r) => new(21, RowY(r), 296, RowY(r) + 24);

    /// <summary>The 640-wide menu layout, pair p: rect A (label and hit box) and rect B (the value column), in pad pixels.</summary>
    private static (Rect4 A, Rect4? B) Layout(int p) => p switch
    {
        >= 1 and <= 14 => (RowA(p), new Rect4(226, RowY(p), 301, RowY(p) + 24)),
        15 => (new(158, 407, 218, 426), null),
        16 => (new(229, 407, 289, 426), null),
        17 => (new(87, 407, 147, 426), null),
        >= 18 and <= 23 => Box(1 + (p - 18)),          // the original's six check rows, on rows 1..6 (the original spaced them every other row)
        26 => Box(7),                                  // the port's own after them: Modern Physics, (Simulation Rate on row 8), Checkpoints,
        31 => Box(9),                                  // Force Feedback, Auto Reverse, Chase Crosshair
        30 => Box(10),
        25 => Box(11),
        33 => Box(12),
        32 => (RowA(11), new Rect4(24, RowY(12), 301, RowY(12) + 24)),   // the net game's CB Microphone: the label on the row, the device's name under it
        24 => (RowA(13), new Rect4(226, 360, 301, 384)),
        27 => (new(40, 245, 80, 269), null),
        28 => (new(130, 245, 180, 269), null),
        29 => (new(222, 245, 262, 269), null),
        47 => (new(21, 107, 296, 347), null),
        _ => (new(40, 25, 265, 55), null),
    };

    private static (Rect4 A, Rect4? B) Box(int row) => (RowA(row), new Rect4(2, RowY(row), 32, RowY(row) + 30));

    /// <summary>Whether the item is on the pad now: a scrolling row is only when it is within the window of rows.</summary>
    private bool Shown(Item it) => !it.Scrolls || (it.Pair - _screen.Scroll >= _screen.FirstRow && it.Pair - _screen.Scroll < _screen.FirstRow + _screen.VisibleRows);

    private (Rect4 A, Rect4? B) Rects(Item it)
    {
        // a list row on pad row r: a check row as the original's check rows are laid out, any other as a row of the 640-wide menu
        int r = it.Pair - _screen.Scroll;
        var (a, b) = !it.Scrolls ? Layout(it.Pair) : it.Type == Check ? Box(r) : Layout(Math.Clamp(r, 1, 14));
        if (it.Type == Check) a = a with { X0 = a.X0 + 2 + 13 };
        return (a, b);
    }

    private static bool Centred(int pair) => pair is 15 or 16 or 17 or 27 or 29;

    // ---- drawing ----------------------------------------------------------------------------

    private const int PadW = 296, PadH = 425;
    private float _s = 1;
    /// <summary>The pad being drawn is an upscale: the check marks are drawn as strokes.</summary>
    private bool _hdPad;
    private Vector2 _origin;

    private void Place()
    {
        var size = GetViewportRect().Size;
        // the pad as it sits on the original's 640x480 frame (at (172, 27)), that frame fitted to the window
        _s = Mathf.Min(size.X / 640f, size.Y / 480f);
        var frame = new Vector2(640, 480) * _s;
        _origin = (size - frame) / 2 + new Vector2(172, 27) * _s;
    }

    private Vector2 ToPad(Vector2 screen) { Place(); return (screen - _origin) / _s; }
    private Vector2 At(float x, float y) => _origin + new Vector2(x, y) * _s;

    private ImageTexture? Art(string name, bool key = false)
    {
        string file = $"6{name}.vqm";
        if (_art.TryGetValue(file, out var t)) return t;
        ImageTexture? tex = null;
        if (Indices(name) is { } px)
        {
            // Audio Control's Number Of Channels boxes (row 12's eight, the dotted box under it) belong to an option this
            // port does not have: from y 338 down the Options Menu's pad, whose rows there are the same but clean
            if (name == "audcon1" && Indices("mainmn1") is { } clean && clean.Stride == px.Stride)
                Array.Copy(clean.Indices, ChannelsY * clean.Stride, px.Indices, ChannelsY * px.Stride,
                    Math.Min(clean.Indices.Length, px.Indices.Length) - ChannelsY * px.Stride);
            var img = Image.CreateEmpty(px.Width, px.Height, false, Image.Format.Rgba8);
            for (int y = 0; y < px.Height; y++)
                for (int x = 0; x < px.Width; x++)
                {
                    int i = px.Indices[y * px.Stride + x];
                    var (r, g, b) = Palette[i];
                    img.SetPixel(x, y, key && i == 255 ? Colors.Transparent : Color.Color8(r, g, b));
                }
            tex = ImageTexture.CreateFromImage(img);
        }
        _art[file] = tex;
        return tex;
    }

    /// <summary>The first pad row of Audio Control's unused channel boxes (row 12's top rule is at 337).</summary>
    private const int ChannelsY = 338;

    /// <summary>A pad's palette indices, 6&lt;name&gt;.vqm decoded (each row the whole blocks wide), or null.</summary>
    private (byte[] Indices, int Stride, int Width, int Height)? Indices(string name)
    {
        if (Vfs.TryRead($"6{name}.vqm") is not { } d) return null;
        var v = new VqmImage(d);
        if (Vfs.TryRead(v.CodebookName) is not { } cbk) return null;
        var px = v.Decode(new Codebook(cbk));
        return (px.Indices, px.Width, v.Width, v.Height);
    }

    /// <summary>
    /// An upscale of the pad <c>6&lt;name&gt;.vqm</c> for the modern look, read from the
    /// same place as the shell's backgrounds (HdAssets): 6&lt;name&gt;.webp,
    /// .png or .jpg, placed by pads.json's affine [ax, bx, ay, by] (image = a·pad + b,
    /// continuous coordinates) or, without one, the whole picture over the pad.
    /// Null in the 1997 look or when there is none.
    /// </summary>
    private (ImageTexture Tex, Rect2 Src)? HdArt(string name)
    {
        if (Faithful || !HdAssets.Enabled) return null;
        if (_hd.TryGetValue(name, out var hit)) return hit;
        if (_hdIndex is null)
        {
            _hdIndex = [];
            const string manifest = "pads.json";
            try
            {
                if (HdAssets.Read(manifest) is { } mbytes)
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(mbytes);
                    foreach (var e in doc.RootElement.EnumerateObject())
                    {
                        if (e.Value.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                        string? file = e.Value.TryGetProperty("file", out var f) ? f.GetString() : null;
                        float[]? a = e.Value.TryGetProperty("affine", out var af) && af.GetArrayLength() == 4 ? [.. af.EnumerateArray().Select(v => v.GetSingle())] : null;
                        _hdIndex[e.Name.ToLowerInvariant()] = (file, a);
                    }
                }
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException or System.IO.IOException)
            {
                GD.PushWarning($"escape menu pads: {manifest} unreadable ({ex.Message})");
            }
        }
        (ImageTexture, Rect2)? result = null;
        _hdIndex.TryGetValue(name.ToLowerInvariant(), out var m);
        var path = new[] { m.File, $"6{name}.webp", $"6{name}.png", $"6{name}.jpg" }
            .Where(f => f is not null).FirstOrDefault(f => HdAssets.Exists(f!));
        if (path is not null && HdAssets.LoadImage(path) is { } img)
        {
            img.GenerateMipmaps();
            var size = new Vector2(img.GetWidth(), img.GetHeight());
            var src = m.Affine is [var ax, var bx, var ay, var by]
                ? new Rect2(bx, by, ax * PadW, ay * PadH) : new Rect2(Vector2.Zero, size);
            result = (ImageTexture.CreateFromImage(img), src);
        }
        return _hd[name] = result;
    }

    /// <summary>The check mark over an upscaled pad: x1's pencil cross as two strokes (the sprite carries the low-resolution paper around it), in its 16x16 cell at (x, y).</summary>
    private void Cross(float x, float y)
    {
        var ink = Color.Color8(48, 48, 48);
        float w = Mathf.Max(1, 1.5f * _s);
        DrawLine(At(x + 2.5f, y + 1.5f), At(x + 10.5f, y + 13.5f), ink, w, true);
        DrawLine(At(x + 12.5f, y + 1.5f), At(x + 1.5f, y + 14.5f), ink, w, true);
    }

    /// <summary>A GDI font of the given cell height (lfHeight > 0), at the pad's scale.</summary>
    private int Size(Font f, int cell)
    {
        float h = f.GetHeight(cell);
        return Math.Max(1, (int)MathF.Round(cell * _s * cell / Math.Max(1f, h)));
    }

    private void Print(Font f, int cell, float x, float y, string s, Color? ink = null)
    {
        int size = Size(f, cell);
        DrawString(f, At(x, y) + new Vector2(0, f.GetAscent(size)), s, HorizontalAlignment.Left, -1, size, ink ?? Ink);
    }

    private float Width(Font f, int cell, string s) => f.GetStringSize(s, HorizontalAlignment.Left, -1, Size(f, cell)).X / _s;

    public override void _Draw()
    {
        Place();
        TextureFilter = Faithful ? TextureFilterEnum.Nearest : TextureFilterEnum.LinearWithMipmaps;
        var hd = HdArt(_screen.Art);
        _hdPad = hd is not null;
        if (hd is { } h) DrawTextureRectRegion(h.Tex, new Rect2(At(0, 0), new Vector2(PadW, PadH) * _s), h.Src);
        else if (Art(_screen.Art) is { } bg) DrawTextureRect(bg, new Rect2(At(0, 0), new Vector2(PadW, PadH) * _s), false);
        if (_screen.Title is { } title) DrawTitle(title);
        if (_screen.Order > 0) Print(_arial, 16, 226, 60, $"{_screen.Order / 1000:00000}-{_screen.Order % 1000:000}");
        // the port's button on the foot's left (Graphic Detail's Reset, the bug report's Open Folder) stands where the pad prints
        // "Coffee Tea Milk": that paper is cleared under it, so the words do not show through the button's
        if (_screen.Items.Any(i => i.Pair == 17 && !i.Scrolls && i.Type == Command && i.Label is { Length: > 0 })) DrawRect(new Rect2(At(FootWords.X0, FootWords.Y0), new Vector2(FootWords.X1 - FootWords.X0, FootWords.Y1 - FootWords.Y0) * _s), FootPaper());
        for (int i = 0; i < _screen.Items.Count; i++) DrawItem(_screen.Items[i], i == _screen.Selected);
        DrawScrollMark();
    }

    // ---- the frame rate behind Graphic Detail's pads (LiveFps): measured from the menu's opening, shown on their last line ----

    private readonly LiveFps _fps = new();
    /// <summary>The play's frame rate as the menu opened (the recorder runs on in a network game, so it is read once).</summary>
    private double? _playFps;
    private readonly List<Item> _fpsLines = [];
    private ulong _fpsLast;

    /// <summary>Every frame: the real time since the last one into the reading; the pads' line follows it. Paused, the mirror is kept drawing.</summary>
    private void MeasureFps()
    {
        ulong now = Time.GetTicksUsec();
        if (_fpsLast != 0) _fps.Add((now - _fpsLast) / 1e6);
        _fpsLast = now;
        if (GetTree().Paused) PausedFrame?.Invoke();
        if (_fpsLines.Count == 0) return;
        var text = FpsLabels.Measured(_fps.Fps, _fps.First);
        if (text == _fpsLines[0].Label) return;
        foreach (var l in _fpsLines) l.Label = text;
        if (_fpsLines.Any(_screen.Items.Contains)) QueueRedraw();
    }

    // ---- the tooltips (MenuTooltip): every row's, by the pointer, or beside the selected row for the keys and the pad ----

    /// <summary>Graphic Detail's items and the rows they are (GraphicsHelp has their tooltips; every other item's is MenuTips', by its label).</summary>
    private readonly Dictionary<Item, GraphicsRow> _rowOf = [];
    /// <summary>The Reflections row, whose words follow Ambient Occlusion's (AirRows.NeedsAo while it is Off).</summary>
    private Item? _reflections;
    private Item? _hover;
    private Vector2 _pointer;
    /// <summary>The mouse moved last (the tooltip by the pointer, for the row under it); else the keys or the pad (beside the selected row).</summary>
    private bool _byPointer;
    private MenuTooltip? _tip;

    /// <summary>An item's tooltip: Graphic Detail's row's, else its label's; none for the buttons (Done, Cancel) and the pads' text.</summary>
    private string? TipOf(Item it) => _fpsLines.Contains(it) ? GraphicsHelp.MeasuredFps(Net, _playFps)
        : _rowOf.TryGetValue(it, out var row) ? GraphicsHelp.Text(row, Faithful)
        : it.Type is Static or Button ? null : MenuTips.Of(it.Label);

    private void TrackTip(double delta)
    {
        if (_tip is null) return;
        Place();
        var it = _byPointer ? (_hover is not null && _screen.Items.Contains(_hover) ? _hover : null)
            : _screen.Selected >= 0 && _screen.Selected < _screen.Items.Count && Usable(_screen.Items[_screen.Selected]) ? _screen.Items[_screen.Selected] : null;
        TipBox box = default;
        if (it is not null && Shown(it))
        {
            var (a, _) = Rects(it);
            var p0 = At(a.X0, a.Y0);
            box = new TipBox(p0.X, p0.Y, (a.X1 - a.X0) * _s, (a.Y1 - a.Y0) * _s);
        }
        _tip.Track(it is null ? null : (_screen, it), it is null ? null : TipOf(it), box, _pointer, !_byPointer, _s, delta);
    }

    /// <summary>
    /// A title over the art's own, right of the cup: the header's paper (sampled above SPANNER'S CAFE) laid over the old one, the
    /// new one in Arial Bold, centred, in the header's grey.
    /// </summary>
    private void DrawTitle(string title)
    {
        var paper = Color.Color8(232, 222, 190);
        if (Indices(_screen.Art) is { } px && px.Stride * 4 + 140 < px.Indices.Length) { var (r, g, b) = Palette[px.Indices[3 * px.Stride + 140]]; paper = Color.Color8(r, g, b); }
        const float x0 = 72, x1 = 293, y0 = 23, y1 = 55;
        DrawRect(new Rect2(At(x0, y0), new Vector2(x1 - x0, y1 - y0) * _s), paper);
        int size = Size(_arial, 30);
        float w = _arial.GetStringSize(title, HorizontalAlignment.Left, -1, size).X;
        var at = At((x0 + x1) / 2, y0 + 1) + new Vector2(-w / 2, _arial.GetAscent(size));
        DrawString(_arial, at, title, HorizontalAlignment.Left, -1, size, Color.Color8(64, 64, 64));
    }

    /// <summary>The scroll bar's left edge in pad pixels: the pad's right margin, after the value column (the pad is 296 wide).</summary>
    private const int BarX = 291;
    /// <summary>The right end a value may reach on a pad with no scroll bar: inside the pad's 296 px, short of its edge.</summary>
    private const int ValueRight = 294;

    /// <summary>The scrolling rows: a thin track in the pad's ink down its right edge, after the values, with a thumb for the rows shown, and an arrow at an end where there is more.</summary>
    private void DrawScrollMark()
    {
        int max = _screen.MaxScroll;
        if (max <= 0) return;
        float top = RowY(_screen.FirstRow) + 10, bottom = RowY(_screen.FirstRow + _screen.VisibleRows - 1) + 14, h = bottom - top;
        const float x = BarX;
        float thumb = h * _screen.VisibleRows / _screen.Scrollable, at = top + (h - thumb) * _screen.Scroll / max;
        DrawRect(new Rect2(At(x + 2, top), new Vector2(1, h) * _s), Ink with { A = 0.35f });
        DrawRect(new Rect2(At(x, at), new Vector2(5, thumb) * _s), Ink);
        // the arrows inside the list's span, so the top one stays off the header
        if (_screen.Scroll > 0) DrawColoredPolygon([At(x + 2.5f, top - 8), At(x - 1, top - 2), At(x + 6, top - 2)], Ink);
        if (_screen.Scroll < max) DrawColoredPolygon([At(x + 2.5f, bottom + 8), At(x - 1, bottom + 2), At(x + 6, bottom + 2)], Ink);
    }

    /// <summary>Scroll the port's rows so the selected one shows.</summary>
    private void EnsureVisible()
    {
        var s = _screen;
        if (s.Items.Count == 0 || s.MaxScroll == 0) return;
        var it = s.Items[Math.Clamp(s.Selected, 0, s.Items.Count - 1)];
        if (!it.Scrolls) return;
        int row = it.Pair - s.FirstRow;
        s.Scroll = Math.Clamp(s.Scroll, Math.Max(0, row - s.VisibleRows + 1), Math.Min(row, s.MaxScroll));
    }

    /// <summary>The original's menu-item drawing: the selection bar, the label (wrapped, or centred on the buttons), then column B.</summary>
    private void DrawItem(Item it, bool selected)
    {
        if (!Shown(it)) return;
        var (font, cell) = it.Type switch { Button or Command => (_arial, 14), _ => (_lee, 18) };
        var (a, b) = Rects(it);
        if (selected && Usable(it))
        {
            // GDI Rectangle: a 1-px black outline on x0..x1−1, y0..y1−1, GRAY_BRUSH inside
            var r = new Rect2(At(a.X0, a.Y0), new Vector2(a.X1 - a.X0, a.Y1 - a.Y0) * _s);
            DrawRect(r, _grey);
            DrawRect(r, Colors.Black, false, Mathf.Max(1, _s));
        }
        if (it.Label is { Length: > 0 } label)
        {
            float x = a.X0 + 3, y = a.Y0 + 3;
            // a refused row (the network Self Destruct while dead or decided) in pencil grey
            Color? ink = it.Refused?.Invoke() == true ? Ink with { A = 0.35f } : null;
            if (!it.Scrolls && Centred(it.Pair)) { x += ((a.X1 - x) - Width(font, cell, label)) / 2; Print(font, cell, x, y, label, ink); }
            else if (Ruled(it, a) is { } room)
            {
                // a row of the ruled pads: the words stay left of the value column's rule (MenuFit), on their row or the free one under it
                var fit = MenuFit.Label(label, room, RowFree(a.Y0 + 23), cell, (c, s) => Width(font, c, s));
                foreach (var line in fit.Lines) { Print(font, fit.Cell, x, y, line, ink); y += 23; }
            }
            else foreach (var line in Wrap(font, cell, label, a.X1 - x)) { Print(font, cell, x, y, line, ink); y += 24; }
        }
        if (b is not { } bb && it.Type != Slider) return;
        string? value = null;
        if (it.Type == Check)
        {
            if (it.Value != 0 && b is { } cb)
            {
                if (_hdPad) Cross(cb.X0 + 5 + 13, cb.Y0 + 3);
                else if (_x is not null) DrawTextureRect(_x, new Rect2(At(cb.X0 + 5 + 13, cb.Y0 + 3), _x.GetSize() * _s), false);
            }
        }
        else if (it.Type is Slider or Numeric)
        {
            value = it.Value == 0 || ((it.Flags & Min1) != 0 && it.Value == 1 && (it.Flags & OneIsNumber) == 0) ? "Off" : $"{it.Value}.00";
            if (it.Type == Slider && (_x is not null || _hdPad))
                for (int k = 0; k < it.Value; k++)
                {
                    if (_hdPad) Cross(a.X0 + 5 + 17 * k, a.Y0 + 28);
                    else DrawTextureRect(_x!, new Rect2(At(a.X0 + 5 + 17 * k, a.Y0 + 28), _x!.GetSize() * _s), false);
                }
        }
        else if (it.Names is { } names && it.Value >= 0 && it.Value < names.Length) value = names[it.Value];
        if (value is { Length: > 0 } && b is { } vb)
        {
            float w = Width(font, cell, value), x = vb.X0;
            // a value that would run under the scroll bar (Unlimited) moves left to clear it; one that would run off the pad (the value
            // column's box reaches 301, past the pad's 296: Southwest*, Needs AO) ends inside its edge
            float limit = it.Scrolls && _screen.MaxScroll > 0 ? BarX - 1 : Math.Min(vb.X1, ValueRight);
            // on a ruled pad never back over the rule (a roguetrip's job number): the hand made smaller to fit the column
            int vcell = cell;
            if (RuledPads.Contains(_screen.Art) && vb.X0 > MenuFit.Rule) { vcell = MenuFit.Value(value, limit - (MenuFit.Rule + 2), cell, (c, s) => Width(font, c, s)); w = Width(font, vcell, value); }
            if (x + w > limit) x = limit - w;
            Print(font, vcell, x, vb.Y0, value);
        }
    }

    /// <summary>The foot's printed "Coffee Tea Milk", in pad pixels (left of Done's box at 158), with a pixel round it.</summary>
    private static readonly Rect4 FootWords = new(24, 408, 153, 424);

    /// <summary>The foot's paper: the pad's own pixel between Milk and Done.</summary>
    private Color FootPaper()
    {
        if (Indices(_screen.Art) is { } px && 416 * px.Stride + 155 < px.Indices.Length) { var (r, g, b) = Palette[px.Indices[416 * px.Stride + 155]]; return Color.Color8(r, g, b); }
        return Colors.White;
    }

    /// <summary>The pads printed with a value column (its rule at <see cref="MenuFit.Rule"/>): the Options Menu, Play Options, Graphic Detail, Audio Control.</summary>
    private static readonly HashSet<string> RuledPads = ["mainmn1", "plyopt1", "grxdet1", "audcon1"];

    /// <summary>The width a row's words have on a ruled pad (from their start to short of the rule), or null for any other place.</summary>
    private float? Ruled(Item it, Rect4 a) =>
        RuledPads.Contains(_screen.Art) && _screen.Title is null && a.Y1 - a.Y0 == 24 && a.Y0 >= RowY(1) && a.Y0 <= RowY(14) ? MenuFit.Rule - 2 - (a.X0 + 3) : null;

    /// <summary>Whether no item on the pad is drawn on the row starting at <paramref name="y"/> (a long label may take it).</summary>
    private bool RowFree(int y) => y <= RowY(14) && !_screen.Items.Any(o => Shown(o) && Rects(o).A.Y0 == y);

    /// <summary>The word-wrapping TextOut loop: lines broken at spaces to the width.</summary>
    private List<string> Wrap(Font f, int cell, string text, float width)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' '))
        {
            var t = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Width(f, cell, t) > width) { lines.Add(line); line = word; }
            else line = t;
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }
}
