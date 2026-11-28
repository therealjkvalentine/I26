using Godot;
using I76.Formats.Shell;
using I76.Formats.Vfs;

namespace I76.Game.Shell;

/// <summary>
/// What a shell launch hands the game: the mission,
/// the game kind, the player's car (the shell's vehscn.vcf; null keeps the
/// mission's own).
/// </summary>
public sealed record ShellLaunch(string Mission, GameKind Kind, string? Car = null)
{
    /// <summary>An instant melee's A.I. drivers (MULTICAR.def's slots 1..n).</summary>
    public IReadOnlyList<MeleeOpponent> Opponents { get; init; } = [];
    /// <summary>The trip car's state as the shell's vsf carries it (damage between missions).</summary>
    public I76.Sim.Trip.CarState? State { get; init; }
    /// <summary>"No Salv. Manag.": no salvage pool in the mission.</summary>
    public bool NoSalvage { get; init; }
    /// <summary>The driver's name and the car's MAKE/MODEL (config +0x0e / +0x2e): the standings row's text, and the model's list index for victory.rec.</summary>
    public string Driver { get; init; } = "Unnamed";
    public string Model { get; init; } = "";
    public int ModelIndex { get; init; } = -1;
    /// <summary>A network melee (kind 5): host it or join it.</summary>
    public NetLaunch? Net { get; init; }
    /// <summary>A trip launch's trip as it stands at the mission's start (its mission number, its car and parts): what a checkpoint bookmark saved in the mission keeps.</summary>
    public TripStart? TripStart { get; init; }
    /// <summary>A checkpoint bookmark's checkpoint (its file's bytes): the mission resumes there (docs/savestate.md). The game reads it, and drops it if it cannot be used.</summary>
    public byte[]? Resume { get; init; }
    /// <summary>Trip+'s rules for a trip launch (the play fork's; docs/deviations.md "Trip+"); null, the original's trip.</summary>
    public I76.Sim.Trip.TripPlusRules? TripPlus { get; init; }
    /// <summary>A roguetrip's job (the play fork's; docs/remix-missions.md "Roguetrip"): the car's damage it carries in (null: as built), applied at load.</summary>
    public bool Roguetrip { get; init; }
    public I76.Formats.Remix.RunCar? Carry { get; init; }
    /// <summary>A roguetrip's job: the stock map it is on (its salvage pool's level: the job's wrecks as that trip mission's).</summary>
    public string? RunBase { get; init; }
    /// <summary>A generated job's reproduction label (RemixRun.Label: "RUN 004242 JOB 2/4 #637742" and its map, template and builder), for the pause pad's rows.</summary>
    public string? RemixLabel { get; init; }
}

/// <summary>
/// What a roguetrip's job hands back: won or not, the player's kills, the car's damage to carry on; how it ended (the failure line,
/// the player dead, walked away from), the line it ended on and the objectives as they stood (its debrief page); a won job's
/// salvage and the car's parts as the trip's (CarState) for the field salvage and the garage.
/// </summary>
public sealed record RunResult(bool Won, int Kills, I76.Formats.Remix.RunCar Car)
{
    public int FailMessage { get; init; } = -1;
    /// <summary>Civilians (the job's traffic) the player destroyed: recorded on the run, no penalty (docs/remix-missions.md "Civilian traffic").</summary>
    public int Civilians { get; init; }
    public bool PlayerDead { get; init; }
    public bool Aborted { get; init; }
    public string Why { get; init; } = "";
    public IReadOnlyList<(string Text, bool Done, bool Failed)> Objectives { get; init; } = [];
    public IReadOnlyList<I76.Sim.Trip.SalvageItem>? Salvage { get; init; }
    public I76.Sim.Trip.CarState? Parts { get; init; }
}

/// <summary>The trip at a mission's launch: the mission number (trip.cfg's) and the car with its parts (the bookmark .cmp body, <see cref="I76.Sim.Trip.TripInventory.Save"/>).</summary>
/// <param name="Lap">The Trip+ lap (the play fork's): 1 the original's trip.</param>
public sealed record TripStart(int Mission, string Car, int Lap = 1);

/// <summary>
/// A network melee from the MULTI MELEE forms (melee modes 3/4 host, 7/8
/// join): a listen server in the game's process on <see cref="Port"/> with the
/// host form's rules, or a join of the game at <see cref="Connect"/>. The
/// mission is the arena; the car and driver are the launch's.
/// </summary>
public sealed record NetLaunch(int Mode)
{
    /// <summary>host:port to join; null to host.</summary>
    public string? Connect { get; init; }
    public int Port { get; init; } = I76.Net.Protocol.DefaultPort;
    public string GameName { get; init; } = "";
    /// <summary>NO. DRIVERS: the seats.</summary>
    public int MaxPlayers { get; init; } = 4;
    public bool TeamPlay { get; init; }
    public bool InviteOnly { get; init; }
    /// <summary>Hosting: the game's password (blank is open); joining: the one to join with. Never saved.</summary>
    public string Password { get; init; } = "";
    /// <summary>Hosting: the host form's WEAPON RESTRICTIONS (docs/hidden-content.md), enforced by the server.</summary>
    public I76.Sim.Trip.WeaponRestrictions Restrictions { get; init; } = I76.Sim.Trip.WeaponRestrictions.None;
    /// <summary>Hosting: Hidden Weapons &amp; Cars, the host's setting, which decides for the game.</summary>
    public bool Hidden { get; init; }
    /// <summary>Hosting: Unlim. Turrets, the host form's option: cars may carry several roof turrets in this game.</summary>
    public bool Turrets { get; init; }
    /// <summary>The score to end on, 0 for none (MAX SCORE off).</summary>
    public int MaxScore { get; init; }
    /// <summary>CHOOSE A TEAM's pick, 1–8 (0 without team play).</summary>
    public int Team { get; init; }
    /// <summary>Nitro's arena kinds: the rules (combat, race, CTF), what ends the game, its value, and the CTF teams (2-4). Null: the arena's own.</summary>
    public I76.Sim.Missions.MeleeKind? Kind { get; init; }
    public I76.Sim.Missions.MeleeGoal Goal { get; init; }
    public int GoalValue { get; init; }
    public int CtfTeams { get; init; } = 2;
    /// <summary>A minutes limit (0 none): the game ends on the clock.</summary>
    public int Minutes { get; init; }
    /// <summary>Joining a game listed on an anet server: the server ("host" or "host:port") and the game's record there (the join goes through its introduction and the hole punch).</summary>
    public string? AnetServer { get; init; }
    public I76.Net.Anet.AnetSession? AnetGame { get; init; }
    /// <summary>Hosting: the anet server to list the game on ("host[:port]"); null: not listed.</summary>
    public string? ListOn { get; init; }
    /// <summary>Hosting: a custom arena is sent to players who lack it (the form's Share Maps).</summary>
    public bool ShareMaps { get; init; } = true;
    /// <summary>Hosting a map downloaded from another game (#207): its folder in user://downloaded_maps, which the server plays it from; null for the install's own.</summary>
    public string? MapDir { get; init; }
    /// <summary>Hosting: players may reset their car upright (the form's Car Reset; on, as the original's F12 trick worked online).</summary>
    public bool CarReset { get; init; } = true;
    /// <summary>Hosting: nobody switches their engine off in the game (the form's IGN. LOCK; off).</summary>
    public bool IgnitionStaysOn { get; init; }
    /// <summary>Hosting: the CB radio (voice chat) is on in the game (the form's CB Radio; on).</summary>
    public bool Cb { get; init; } = true;
    /// <summary>Hosting: the Handicaps rule (the form's Hcp; off): Manual, the host sets each player's level from the score window; Auto, the game sets them from the standings.</summary>
    public I76.Sim.Missions.HandicapMode Handicaps { get; init; }
    /// <summary>Hosting: the chase crosshair may show for the players who have it on (the form's Chase Crosshair; off).</summary>
    public bool Crosshair { get; init; }
    /// <summary>Hosting: the turrets turn as the 1997 CD build's (the form's Turrets; off: the 1998 build's).</summary>
    public bool Turrets1997 { get; init; }
    /// <summary>Hosting: the form's Bots, players the server drives (up to the free seats), and how well.</summary>
    public int Bots { get; init; }
    public I76.Sim.Missions.BotSkill BotSkill { get; init; } = I76.Sim.Missions.BotSkill.Normal;
    /// <summary>Hosting: the form's A.I. CARS, the car file of each bot seat (empty: Random).</summary>
    public IReadOnlyList<string> BotCars { get; init; } = [];
    /// <summary>Hosting: the game's simulation rate in Hz, the host form's choice (0: the Play Options' setting); everyone in the game plays at it.</summary>
    public int Rate { get; init; }
    /// <summary>The co-op form's game, a story mission (the launch's mission) for up to <see cref="MaxPlayers"/> (1-8) players: hosting it, or joining one (its briefing plays first).</summary>
    public bool Coop { get; init; }
    /// <summary>A co-op game's seat in the mission's own car (the launch's car is not used); joining a melee, ignored.</summary>
    public bool StoryCar { get; init; }
    /// <summary>Hosting a co-op game: the form's Co-op Scaling, the most extra copies of each enemy car (0 off).</summary>
    public int CoopScale { get; init; }
    /// <summary>Hosting a co-op game: the form's Co-op Damage, the factor on what the players' cars take (1, the original's).</summary>
    public float CoopDamage { get; init; } = 1f;
    /// <summary>Hosting a co-op game: the form's Rolling Start, a respawn or joiner at a moving teammate's speed (off: standing still).</summary>
    public bool CoopRollingStart { get; init; }
    /// <summary>Joining a co-op game the roster showed in its lobby: the briefing plays when the host starts the mission, not before the join. Hosting a co-op game always opens the lobby.</summary>
    public bool InLobby { get; init; }
}

/// <summary>One line of a network melee's STANDINGS: the driver, their car file (the screen names its model), deaths, kills, score.</summary>
public sealed record StandingRow(string Driver, string Car, int Deaths, int Kills, int Score, int Team = 0);

/// <summary>What a network melee hands back: the last scoreboard, and why it ended if it did not end well (a refused join, a lost server).</summary>
public sealed record NetResult(IReadOnlyList<StandingRow> Rows, string? Error, bool TeamPlay = false, I76.Sim.Missions.MeleeKind Kind = I76.Sim.Missions.MeleeKind.Combat);

/// <summary>A melee's or scenario's outcome: NSCR.DAT's row (driver, model, deaths, kills, score), whether it ended in state 1, and the car's built mass (victory.rec's weight).</summary>
public sealed record MeleeResult(string Driver, string Model, int Deaths, int Kills, int Score, bool Won, float Mass);

/// <summary>What a won trip mission hands back (the engine's vsf): the car's state (null after T12, which writes nothing) and the field salvage.</summary>
public sealed record TripResult(I76.Sim.Trip.CarState? State, List<I76.Sim.Trip.SalvageItem>? Salvage);

/// <summary>One A.I. driver of an instant melee: the name on the form and the car (a model's variant .vcf).</summary>
public sealed record MeleeOpponent(string Name, string Car);

/// <summary>The player-state block's +0x20, as the engine reads it.</summary>
public enum GameKind { Trip = 2, AutoMelee = 3, Scenario = 4, Multiplayer = 5 }

/// <summary>How the last mission ended, as the engine reports it to the shell.</summary>
public enum MissionResult { Failed = 0, Won = 1, Quit = 2, FirstEntry = 5, Reconfigure = 8 }

/// <summary>
/// The front end: the
/// 640x480 frame shown letterboxed at 4:3, one screen at a time with the
/// overlays (the Joe's Fish Shack notepad) over it, the menu music, and the
/// hand-over to a mission. Clicks act on press, as everywhere in the shell.
/// </summary>
public partial class Shell : CanvasLayer
{
    public required GameInstall Install { get; init; }
    /// <summary>How the last mission ended and what it was, to pick the first screen (the original front end's main loop).</summary>
    public MissionResult LastResult { get; init; } = MissionResult.FirstEntry;
    public ShellLaunch? LastLaunch { get; init; }
    /// <summary>Starts the game: the controller reloads the scene into the mission.</summary>
    public required Action<ShellLaunch> OnLaunch { get; init; }

    /// <summary>
    /// A trip screen knows the next mission (its stem: the world is built beside the shell from now, Boot.MissionPreload); null, the
    /// screens left another way than its launch (the main menu, a quit): the build is dropped.
    /// </summary>
    public Action<string?>? OnPreload { get; init; }
    /// <summary>The 1997 look: the frame sampled nearest.</summary>
    public bool Faithful { get => _faithful; init => _faithful = value; }
    private bool _faithful;
    /// <summary>
    /// The port's in-mission host (the escape menu's Control Configuration): a shell with no front end, only this overlay over a blank
    /// screen, on top of the paused game; <see cref="Options"/> (the overlay's way back to the Options Menu) ends it through <see cref="HostDone"/>.
    /// </summary>
    public ShellScreen? Hosted { get; init; }
    /// <summary><see cref="Hosted"/> is a whole screen of its own (the escape menu's Game Setup, the host form), not an overlay.</summary>
    public bool HostedFull { get; init; }
    /// <summary>The network host form being open with its UNLIM. TURRETS on: the garages it opens lift the one-turret rule for the game it hosts.</summary>
    public bool HostTurrets { get; set; }
    /// <summary>Whether the garages let a car carry several roof turrets: the Play Option, or the host form's option for its game.</summary>
    public bool UnlimTurrets => Settings.UnlimTurrets || HostTurrets;
    public Action? HostDone { get; init; }
    /// <summary>The canvas layer a hosted shell is on (over the game: 51); the co-op lobby is over the loading screen (100).</summary>
    public int? HostLayer { get; init; }

    /// <summary>Back to the Options Menu — or, hosted in a mission, back to the escape menu.</summary>
    public void Options()
    {
        if (Hosted is not null) HostDone?.Invoke();
        else Overlay(new OptionsScreen());
    }

    public ShellDatabase Db { get; private set; } = null!;
    public ShellFrame Frame { get; } = new();
    private Label? _build;
    private Control? _updateLink;
    public TripState Trip { get; private set; } = null!;
    public ShellSettings Settings { get; private set; } = null!;
    private I76.Formats.Vfs.AssetVfs? _vfs;
    /// <summary>The game's files, opened on first use.</summary>
    public I76.Formats.Vfs.AssetVfs Vfs => _vfs ??= new I76.Formats.Vfs.AssetVfs(Install);
    private MeleeData? _melee;
    /// <summary>The melee forms' models and lists, read from the install on first use, and again when Hidden Weapons &amp; Cars changes.</summary>
    public MeleeData Melee
    {
        get
        {
            if (_melee is { } m && m.Hidden == Settings.HiddenContent) return m;
            return _melee = Install.IsNitro ? new MeleeData(Vfs, NitroLists.MeleeCars(Install), NitroAddon, Settings.HiddenContent) : new MeleeData(Vfs, Settings.HiddenContent);
        }
    }
    /// <summary>Where Nitro's saved chassis variants go (the original's addon\&lt;stem&gt;&lt;n&gt;.vcf), apart from the base game's.</summary>
    public const string NitroAddon = "user://nitro/addon";
    private MeleeData? _scenarioCars;
    /// <summary>Nitro's scenario cars (nitscar.def, 31).</summary>
    public MeleeData ScenarioCars => _scenarioCars ??= new MeleeData(Vfs, NitroLists.ScenarioCars(Install), NitroAddon);
    /// <summary>A variant was deleted from one list: the other Nitro list (which reads the same folder) is read again on next use.</summary>
    public void CarListsChanged(MeleeData keep) { if (_melee != keep) _melee = null; if (_scenarioCars != keep) _scenarioCars = null; }
    private NitroProgress? _progress;
    /// <summary>Nitro's campaign progress (user://saves/nitro/scenario.dat).</summary>
    public NitroProgress NitroProgress => _progress ??= NitroProgress.Load(Install);
    private List<(string Name, string Msn)>? _arenas;
    /// <summary>Nitro's combat arenas for the instant melee.</summary>
    public List<(string Name, string Msn)> NitroArenas => _arenas ??= NitroLists.CombatArenas(Install);
    private List<(string Name, string Msn)>? _baseArenas;
    /// <summary>Base I76's arenas: the fifteen, then the addon\*.lvl levels.</summary>
    public List<(string Name, string Msn)> BaseArenas => _baseArenas ??= NitroLists.BaseArenas(Install);
    private I76.Sim.Trip.PartsDatabase? _parts;
    /// <summary>The parts database (callback [0]).</summary>
    public I76.Sim.Trip.PartsDatabase Parts => _parts ??= I76.Sim.Trip.PartsDatabase.Build(Vfs);
    /// <summary>What the last won trip mission handed back, applied on entry.</summary>
    public TripResult? LastTrip { get; init; }
    /// <summary>What the last melee or scenario handed back.</summary>
    public MeleeResult? LastMelee { get; init; }
    /// <summary>What the last roguetrip job handed back (RoguetripScreen).</summary>
    public RunResult? LastRun { get; init; }
    /// <summary>What the last network melee handed back.</summary>
    public NetResult? LastNet { get; init; }
    /// <summary>Why the last launch could not be built, or null.</summary>
    public string? LoadError { get; init; }
    private readonly Random _rand = new();
    /// <summary>The shell's rand().</summary>
    public int Rand() => _rand.Next(0x8000);
    /// <summary>Opens the plain mission list (the melee forms are not ported yet).</summary>
    public Action? OnMissionList { get; init; }
    /// <summary>Opens the map editor's map list (the main menu's Map Editor entry, F8).</summary>
    public Action? OnEditor { get; init; }
    public void OpenEditor() => OnEditor?.Invoke();
    /// <summary>--dev or I76_DEV=1 for this run; the setting (<see cref="ShellSettings.DeveloperTools"/>) turns the panel on as well.</summary>
    public bool Developer { get; init; }
    private CanvasLayer? _devPanel;

    /// <summary>The main menu's Developer panel (<see cref="ShellDevPanel"/>), or closes it.</summary>
    private void ToggleDevPanel()
    {
        if (_devPanel is not null) { _devPanel.QueueFree(); _devPanel = null; return; }
        _devPanel = new CanvasLayer { Layer = Layer + 1, Name = "DevPanel" };
        _devPanel.AddChild(new ShellDevPanel { Shell = this, Close = ToggleDevPanel });
        AddChild(_devPanel);
    }
    /// <summary>Seconds since the last tick.</summary>
    public double Delta { get; private set; }
    /// <summary>In a trip: the Options Menu offers Save Bookmark and Exit Trip (block +0x20 == 2).</summary>
    public bool InTrip => _screen is TripScreen and not GarageScreen { Melee: not null };   // a melee chassis form is not the trip (block +0x20 is 3 or 4 there)
    /// <summary>The screen under the overlays.</summary>
    public ShellScreen? Underneath => _screen;
    /// <summary>The one being ticked: a modal popup, else the overlay, else the screen.</summary>
    public ShellScreen? Current => _modal ?? _overlay ?? _screen;

    /// <summary>The mouse in shell coordinates, and whether its button went down since the last tick.</summary>
    public Vector2I Mouse { get; private set; }
    public bool Clicked { get; private set; }
    /// <summary>Mouse wheel notches this frame (positive: up), for the scrolling lists.</summary>
    public int Wheel { get; private set; }
    /// <summary>The rows a list scrolls this frame (positive: down; three a notch, as the list pop-ups do).</summary>
    public int WheelRows => -Math.Sign(Wheel) * 3;
    private int _wheelPending;
    private bool _clickPending, _rightPending, _scriptHeld;
    /// <summary>The switch guard's pointer (Boot/SwitchProbe.cs): the mouse to that shell point, and a click there if asked.</summary>
    internal void ProbePointer(Vector2I at, bool click) { Mouse = at; _clickPending |= click; }
    /// <summary>The left button is down (for the arrows that repeat while held; a capture's "hold:" counts).</summary>
    public bool MouseHeld => _scriptHeld || Input.IsMouseButtonPressed(MouseButton.Left);
    /// <summary>A right click this tick (Control Configuration's capture).</summary>
    public bool RightClicked { get; private set; }
    /// <summary>When set, the next key or mouse button goes here (by the original's input name) instead of to the screens.</summary>
    public Action<string?>? Capture { get; set; }
    private readonly Queue<Key> _keys = new();
    /// <summary>Keys pressed since the last tick.</summary>
    public IEnumerable<Key> Keys => _keys;
    private readonly System.Text.StringBuilder _typed = new();
    /// <summary>Printable characters typed since the last tick (for the text fields).</summary>
    public string Typed { get; private set; } = "";

    private AudioStreamPlayer _voice = null!;

    /// <summary>A voice record played async (callback 0x2c), replacing any voice still playing.</summary>
    public void Voice(int record)
    {
        if (WaveStream(record) is not { } s) return;
        _voice.Stream = s;
        _voice.Play();
    }

    public void StopVoice() => _voice.Stop();

    /// <summary>Opening Options re-reads the settings file: unsaved edits are gone, the shell and the mission agree.</summary>
    public void ReloadSettings()
    {
        Settings = ShellSettings.Load();
        I76.Game.Assets.MaterialLibrary.ApplyCabinsBehindGlass(Settings.CabinsBehindGlass);
        I76.Game.Assets.MaterialLibrary.ApplyHoodGloss(Settings.HoodGloss);
        I76.Game.MouseCamera.Confine = Settings.KeepMouseInWindow;
        I76.Game.Sim.ModernFx.ApplyLook(Settings);
        ApplyMusicLevel();
        I76.Game.Boot.Main.ApplyAudio(Settings);   // the SFX and voice levels Audio Control set live go back too
    }
    public bool VoicePlaying => _voice.Playing;

    private TextureRect _view = null!;
    /// <summary>The Impact labels drawn over the frame, or null in the 1997 look.</summary>
    public ImpactLayer? Impact { get; private set; }
    /// <summary>The upscaled backgrounds under the frame and its text over it at the window's resolution, or null in the 1997 look.</summary>
    private ShellBackdrop? _backdrop;
    private ShellTextLayer? _text;
    /// <summary>Whether the background shown is an upscale (record 16's then has no action names: the screen prints them).</summary>
    public bool Upscaled => _backdrop?.Has(Frame.Record, Frame.Native) == true;
    private readonly Dictionary<int, bool[]?> _kept = [];

    /// <summary>
    /// Where a background that borrows another's upscale differs from that one's
    /// original (by colour, grown by 2 px for the upscale's softer edges): those
    /// pixels stay the frame's own. Null when it shows its own upscale.
    /// </summary>
    private bool[]? Kept(int record, int native)
    {
        if (_backdrop is null || _backdrop.Source(record, native) is var src && (src == record || src <= 0)) return null;
        if (_kept.TryGetValue(record, out var k)) return k;
        Pcx a = Db.Background(record), b = Db.Background(src);
        const int W = ShellFrame.W, H = ShellFrame.H, Grow = 2;
        var diff = new bool[W * H];
        for (int y = 0; y < Math.Min(H, Math.Min(a.Height, b.Height)); y++)
            for (int x = 0; x < Math.Min(W, Math.Min(a.Width, b.Width)); x++)
            {
                int i = a.Pixels[y * a.Width + x] * 3, j = b.Pixels[y * b.Width + x] * 3;
                diff[y * W + x] = a.Palette[i] != b.Palette[j] || a.Palette[i + 1] != b.Palette[j + 1] || a.Palette[i + 2] != b.Palette[j + 2];
            }
        k = new bool[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                if (!diff[y * W + x]) continue;
                for (int yy = Math.Max(0, y - Grow); yy <= Math.Min(H - 1, y + Grow); yy++)
                    for (int xx = Math.Max(0, x - Grow); xx <= Math.Min(W - 1, x + Grow); xx++) k[yy * W + xx] = true;
            }
        return _kept[record] = k;
    }
    private ImageTexture? _tex;
    private ShellScreen? _screen, _overlay, _modal;
    private readonly Dictionary<(int Record, bool HiFi), AudioStream?> _sounds = [];
    private AudioStreamPlayer _sfx = null!, _music = null!;

    public override void _Ready()
    {
        Layer = Hosted is null ? 50 : HostLayer ?? 51;
        if (Hosted is not null) ProcessMode = ProcessModeEnum.Always;
        Db = ShellDatabase.Open(Install.FindFile("DATABASE.MW2") ?? Install.FindFile("database.tvf") ?? throw new FileNotFoundException("DATABASE.MW2 or database.tvf"));
        Trip = TripState.Load();
        ShellSettings.Nitro = Install.IsNitro;
        Settings = ShellSettings.Load();
        I76.Game.Assets.MaterialLibrary.ApplyCabinsBehindGlass(Settings.CabinsBehindGlass);
        I76.Game.Assets.MaterialLibrary.ApplyHoodGloss(Settings.HoodGloss);
        // the menus keep the pointer in the window too (Main's cursor state reads it every frame)
        I76.Game.MouseCamera.Confine = Settings.KeepMouseInWindow;
        I76.Game.Sim.ModernFx.ApplyLook(Settings);
        AddChild(new ColorRect { Color = Colors.Black, AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Ignore });
        _view = new TextureRect
        {
            AnchorRight = 1, AnchorBottom = 1, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        AddChild(_view);
        ApplyLook();
        AddChild(_focusLayer = new PadFocusLayer { Shell = this, Name = "PadFocus" });
        AddChild(_tip = new MenuTooltip { Faithful = Faithful, Name = "Tooltip" });
        // the version, small and dim, in the main menu's lower right corner
        _build = new Label { Text = I76.Game.Boot.BuildInfo.Line, Name = "Build", MouseFilter = Control.MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Right, Modulate = new Color(1, 1, 1, 0.35f) };
        _build.AddThemeFontSizeOverride("font_size", 11);
        _build.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight, Control.LayoutPresetMode.Minsize);
        _build.GrowHorizontal = Control.GrowDirection.Begin;
        _build.OffsetLeft = -300; _build.OffsetRight = -6; _build.OffsetTop = -20; _build.OffsetBottom = -4;
        AddChild(_build);
        AddChild(_updateLink = I76.Game.Boot.UpdateNotice.Link());
        I76.Game.Boot.UpdateNotice.Start(this);
        AddChild(_sfx = new AudioStreamPlayer { Name = "Click" });
        AddChild(_voice = new AudioStreamPlayer { Name = "Voice" });
        AddChild(_music = new AudioStreamPlayer { Name = "Music", VolumeDb = -8 });
        if (Hosted is not null)
        {
            // a whole screen (the in-game GAME SETUP's host form) is gone to; an overlay (Controls) goes over a blank screen
            if (HostedFull) { Go(Hosted); return; }
            Go(new HostScreen());
            Overlay(Hosted);
            return;
        }
        PlayMusic(13);
        ShellScreen first;
        try { TestThrow("FirstScreen"); first = FirstScreen(); }
        catch (Exception ex) { Recover(ex, "the way back from the mission"); return; }
        Go(first);
        // on the Compatibility renderer (no Vulkan or D3D12 on this machine), once a run: what is different
        if (I76.Game.Boot.RenderBackend.Compatibility && Settings.Renderer != I76.Game.Boot.RendererChoice.OpenGL && !I76.Game.Boot.RenderBackend.NoticeShown)
        {
            I76.Game.Boot.RenderBackend.NoticeShown = true;
            Modal(new NoticePopup { Sprite = 17, Ok = new Rect2I(119, 61, 42, 16), Closed = () => { _screen?.Repaint(); FontsNotice(); }, Text = I76.Game.Boot.RenderBackend.Notice });
        }
        else FontsNotice();
    }

    /// <summary>
    /// Once per user (a marker in user://; I76_FONTS_MISSING forces it every time and leaves no marker): Arial or Impact is not installed and not in the
    /// HD Menu Pack, so the menus draw a stand-in or the original sprites. Says how to get them.
    /// </summary>
    private void FontsNotice()
    {
        const string marker = "user://fonts_notice.done";
        bool forced = !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("I76_FONTS_MISSING"));
        if (Hosted is not null || (!forced && Godot.FileAccess.FileExists(marker))) return;
        var missing = HdAssets.MissingFonts();
        if (missing.Count == 0) return;
        if (!forced)
        {
            using var m = Godot.FileAccess.Open(marker, Godot.FileAccess.ModeFlags.Write);
            m?.StoreString("1");
        }
        GD.Print(HdAssets.FontsAdvice(missing));
        Modal(new NoticePopup { Sprite = 17, Ok = new Rect2I(119, 61, 42, 16), Closed = () => _screen?.Repaint(), Text = HdAssets.FontsNotice(missing) });
    }

    /// <summary>
    /// Builds or drops the layers of the modern look for <see cref="Faithful"/>: the upscaled backgrounds and sprites under the frame, the
    /// text and the main menu's Impact labels over it, and the frame's own filter. The frame's pixels stay; the screen paints itself again.
    /// </summary>
    private void ApplyLook()
    {
        foreach (var n in new Node?[] { _backdrop, _sprites, Impact, _text }) if (n is not null) { RemoveChild(n); n.QueueFree(); }
        _backdrop = null; _sprites = null; Impact = null; _text = null;
        _view.TextureFilter = Faithful ? CanvasItem.TextureFilterEnum.Nearest : CanvasItem.TextureFilterEnum.Linear;
        if (Faithful) { Frame.HdFonts = null; Frame.HasHdSprite = null; return; }
        AddChild(_backdrop = new ShellBackdrop { Name = "Backdrop" });
        // the strings in Lee and Arial from now on recorded, not blitted (ShellText.cs)
        ShellGlyphs.Load(Install.FindFile("Lee_____.ttf"));
        Frame.HdFonts = f => ShellGlyphs.Face(f.Record) is not null;
        // the popups' sprites at the window's resolution, over the backgrounds (the frame hides their pixels)
        AddChild(_sprites = new ShellSprites { Frame = Frame, Nitro = Install.IsNitro, Upscaled = () => Upscaled, Name = "Sprites" });
        MoveChild(_backdrop, 1);
        MoveChild(_sprites, 2);
        // the main menu's Impact labels at the window's resolution (the modern look; 1997 keeps the sprites)
        AddChild(Impact = new ImpactLayer { Name = "Impact" });
        AddChild(_text = new ShellTextLayer { Frame = Frame, Name = "Text" });
        MoveChild(Impact, _view.GetIndex() + 1);
        MoveChild(_text, _view.GetIndex() + 2);
    }

    /// <summary>The layer of the upscaled sprites (null in the 1997 look): a screen with a 3D view under the frame lifts it over that view.</summary>
    public Control? SpritesLayer => _sprites;
    private ShellSprites? _sprites;

    /// <summary>
    /// F12 on a screen that allows it (<see cref="ShellScreen.SwitchesLook"/>): the shell in the other look, kept with the settings as the
    /// game's own F12 keeps it. The screen is told (<see cref="ShellScreen.LookChanged"/>) and repaints.
    /// </summary>
    public void SwitchLook()
    {
        _faithful = !_faithful;
        ApplyLook();
        var ls = ShellSettings.Load();
        ls.Look1997 = Faithful;
        ls.Save();
        Settings.Look1997 = Faithful;
        _screen?.LookChanged();
        (_overlay ?? _screen)?.Repaint();
    }

    private bool _recovering;
    private int _recoveries;

    /// <summary>
    /// A screen that threw (a bug of the port's): logged, and the main menu comes up with a notice saying so, instead of
    /// the shell's black backdrop with no screen on it and nothing to press, which only closing the game got out of.
    /// </summary>
    private void Recover(Exception ex, string where)
    {
        GD.PrintErr($"shell: {where} failed: {ex}");
        // the main menu itself failing (or failing again and again): there is nothing better to go to
        if (_recovering || ++_recoveries > 5) return;
        _recovering = true;
        try
        {
            _modal = null;
            _overlay = null;
            // hosted over a mission (Control Configuration, Reconfigure): no front end to fall back to, the host closes
            if (Hosted is not null) { HostDone?.Invoke(); return; }
            Go(new MainMenuScreen());
            Modal(new NoticePopup { Sprite = 17, Ok = new Rect2I(119, 61, 42, 16), Closed = () => _screen?.Repaint(),
                Text = "SOMETHING WENT WRONG THERE (DETAILS IN THE LOG). LOAD A BOOKMARK TO GO ON." });
        }
        catch (Exception again) { GD.PrintErr($"shell: the main menu failed too: {again}"); }
        finally { _recovering = false; }
    }

    /// <summary>
    /// A pop-up that threw (ticking, or opening): it is closed and the screen under it stays, with a notice, rather than the
    /// whole front end going back to the main menu (or a pop-up left up that nothing closes).
    /// </summary>
    private void DropModal(Exception ex)
    {
        var bad = _modal;
        GD.PrintErr($"shell: the pop-up {bad?.GetType().Name} failed: {ex}");
        if (++_recoveries > 5) { Recover(ex, $"{bad?.GetType().Name}"); return; }
        _modal = null;
        try { bad?.Leave(); } catch (Exception again) { GD.PrintErr($"shell: closing {bad?.GetType().Name} failed: {again}"); }
        try
        {
            (_overlay ?? _screen)?.Repaint();
            Modal(new NoticePopup { Sprite = 17, Ok = new Rect2I(119, 61, 42, 16), Closed = () => (_overlay ?? _screen)?.Repaint(),
                Text = "SOMETHING WENT WRONG THERE (DETAILS IN THE LOG)." });
        }
        catch (Exception again) { Recover(again, "the screen under a failed pop-up"); }
    }

    /// <summary>The original front end's choice of the first screen from the last result.</summary>
    private ShellScreen FirstScreen()
    {
        // test hook: I76_SHELL_START=standings:combat|race|ctf:team|solo shows STANDINGS over made-up rows
        if (System.Environment.GetEnvironmentVariable("I76_SHELL_START") is { } st && st.StartsWith("standings:"))
        {
            var a = st.Split(':');
            var kind = a[1] switch { "race" => I76.Sim.Missions.MeleeKind.Race, "ctf" => I76.Sim.Missions.MeleeKind.Ctf, _ => I76.Sim.Missions.MeleeKind.Combat };
            StandingRow[] rows = [new("Ann", "", 2, 5, 900, 1), new("Bob", "", 1, 3, 400, 2), new("Cy", "", 4, 1, 300, 1), new("Di", "", 0, 6, 1200, 2), new("Ed", "", 3, 2, 100, 3)];
            return new StandingsScreen { Rows = rows, TeamPlay = a.Length > 2 && a[2] == "team", Kind = kind };
        }
        // test hook: I76_SHELL_START=melee:N opens that melee form (3 is the LAN host form)
        // (not on the way back from a roguetrip's job: the run's own screens follow, as a player's would)
        if (System.Environment.GetEnvironmentVariable("I76_SHELL_START") is { } ms && ms.StartsWith("melee:") && LastLaunch is not { Roguetrip: true })
            return new MeleeScreen { Mode = int.Parse(ms[6..]) };
        // test hook: I76_SHELL_START=garage:MODEL:VARIANT opens the melee chassis form (the 3D garage) on that model and variant (0 and 1 based)
        if (System.Environment.GetEnvironmentVariable("I76_SHELL_START") is { } gs && gs.StartsWith("garage:") && gs.Split(':') is [_, var gm, var gv]
            && int.TryParse(gm, out int gmi) && int.TryParse(gv, out int gvi))
            return ChassisForm.Create(this, new MeleeChassis(gmi, gvi, n => { }, () => { }));
        // test hook: I76_SHELL_START=playoptions opens the Play Options sheet
        if (System.Environment.GetEnvironmentVariable("I76_SHELL_START") == "playoptions") return new PlayOptionsScreen();
        // test hook: I76_SHELL_START=won17 comes up as a won T17 does after its credits (the play fork's New Game Plus offer), the trip
        // finished; a trip with no car yet gets T16's stock car to keep
        if (System.Environment.GetEnvironmentVariable("I76_SHELL_START") == "won17")
        {
            Trip.Mission = 17;
            if (Trip.Inventory(this) is null) Trip.StockCar(this, "vppt16.vcf");
            Trip.Finish();
            return new MainMenuScreen { OfferNewGamePlus = NewGamePlus.Offers(MissionResult.Won, Trip.Mission) };
        }
        // test hook: I76_SHELL_START=router comes up as if the trip's current mission had just been won
        if (System.Environment.GetEnvironmentVariable("I76_SHELL_START") == "router")
        {
            // with the finished mission's .fsi salvage, as a win with nothing killed hands back
            var pool = new I76.Sim.Trip.SalvagePool(Trip.Stem, (Settings.PlayOptions & 2) != 0, Trip.Plus.Active?.SalvageOffset ?? 0);
            var items = pool.Finish(Vfs.TryRead, Rand);
            Trip.Won();
            if (Trip.Inventory(this) is { } inv) { inv.MissionWon(null, items, Parts, Rand); Trip.Save(); }
            return new TripRouterScreen();
        }
        // Nitro: a won campaign mission marks itself done (not with cheats: that is state 0xb, which gets the end menu instead of a win)
        // and the scenario form comes back; a lost or quit one comes back with nothing marked
        if (Install.IsNitro && LastLaunch is { Kind: GameKind.Scenario } nl0)
        {
            if (LastResult == MissionResult.Won) NitroProgress.MarkDone(nl0.Mission);
            int ch = NitroProgress.Data.Characters.FindIndex(c => c.Missions.Any(m => m.Stem.Equals(nl0.Mission, StringComparison.OrdinalIgnoreCase)));
            return new ScenarioScreen { Character = Math.Max(0, ch) };
        }
        // back from a roguetrip's job (the play fork's): its reward, the next choice, or the run's end (docs/remix-missions.md "Roguetrip")
        if (LastLaunch is { Kind: GameKind.Scenario, Roguetrip: true }) return RoguetripScreen.Back(this, LastRun, LoadError);
        // back from a melee (the original front end's main loop decides by kind, whatever the state): STANDINGS, or the scenario form
        if (LastLaunch is { Kind: GameKind.Scenario } sl)
        {
            if (LastMelee is { Won: true } won) Victory.Record(sl.Mission, sl.ModelIndex, won.Mass);
            return new MeleeScreen { Mode = 1 };
        }
        // a launch that could not be built (a custom map missing its terrain): back to its form, saying why
        if (LoadError is { } err && LastLaunch is { Kind: GameKind.AutoMelee or GameKind.Scenario } fl && !(Install.IsNitro && fl.Kind == GameKind.Scenario))
            return new MeleeScreen { Mode = fl.Kind == GameKind.Scenario ? 1 : 0, Notice = err };
        if (LastLaunch is { Kind: GameKind.AutoMelee }) return new StandingsScreen { Result = LastMelee };
        // a network melee: its STANDINGS, then its form; a game that never started goes straight back to the form, saying why
        if (LastLaunch is { Kind: GameKind.Multiplayer, Net: { } nl })
        {
            if (LastNet is { Rows.Count: > 0 } nr)
                return new StandingsScreen { Rows = nr.Rows, TeamPlay = nr.TeamPlay, Kind = nr.Kind, Notice = nr.Error, Then = () => new MeleeScreen { Mode = nl.Mode } };
            return new MeleeScreen { Mode = nl.Mode, Notice = LastNet?.Error };
        }
        if (!Install.IsNitro && LastLaunch is { Kind: GameKind.Trip } l && !l.Mission.StartsWith("a01", StringComparison.OrdinalIgnoreCase))
        {
            switch (LastResult)
            {
                case MissionResult.Won when Trip.Mission >= 17:
                    Trip.Finish();   // the trip is finished (the play fork's record, for Trip+)
                    // a won trip offers its New Game Plus save on the menu the credits return to (once: this menu alone)
                    bool offer = NewGamePlus.Offers(LastResult, Trip.Mission);
                    return new CreditsScreen { Then = () => new MainMenuScreen { OfferNewGamePlus = offer } };
                case MissionResult.Won:
                    // T04 is a dream: with salvage management on, the original front end's main loop reloads trip4.spc (the car as it left the garage
                    // after T03) instead of taking the mission's damage (state 1, N == 4)
                    bool dream = Trip.Mission == 4 && (Settings.PlayOptions & 2) == 0;
                    Trip.Won();
                    // The original front end's main loop / the router's entry: the car's damage, the repairs that fit the last order, the field salvage
                    if (Trip.Inventory(this) is { } inv)
                    {
                        if (dream) inv.DreamOver();
                        else inv.MissionWon(LastTrip?.State, LastTrip?.Salvage, Parts, Rand);
                        Trip.Save();
                    }
                    return new TripRouterScreen();
                case MissionResult.Quit:
                    Trip.Quit();
                    break;
                case MissionResult.Reconfigure:
                    // the escape menu's Reconfigure (state 8): back through the router to the garage, the mission to be replayed
                    return new TripRouterScreen();
            }
        }
        return new MainMenuScreen();
    }

    /// <summary>Leaves the current screen for another (the next screen's message, posted).</summary>
    public void Go(ShellScreen next)
    {
        // out of the trip's screens to the main menu: the next mission's preload is not wanted
        if (next is MainMenuScreen) OnPreload?.Invoke(null);
        Impact?.Clear();
        try { _screen?.Leave(); }
        catch (Exception ex) { GD.PrintErr($"shell: leaving {_screen?.GetType().Name} failed: {ex}"); }
        _screen = next;
        next.Shell = this;
        var modal = _modal;
        try { TestThrow(next.GetType().Name); next.Enter(); }
        catch (Exception ex) when (_modal is not null && _modal != modal) { DropModal(ex); }   // a pop-up the screen opened failed: only it goes
        catch (Exception ex) { Recover(ex, $"{next.GetType().Name}"); }
    }

    /// <summary>Test hook: I76_SHELL_THROW=FieldSalvageScreen (a screen's or pop-up's class, or FirstScreen) fails there, to see the recovery.</summary>
    private static void TestThrow(string where)
    {
        if (System.Environment.GetEnvironmentVariable("I76_SHELL_THROW") == where) throw new InvalidOperationException($"I76_SHELL_THROW={where}");
    }

    private MenuTooltip? _tip;

    /// <summary>
    /// The menus' tooltip (MenuTooltip): the current screen's row under the pointer, near the pointer, or under the pad's focus,
    /// beside the row; kept on top of the shell's layers, in window pixels over the 4:3 frame however the window is shaped.
    /// </summary>
    private void TrackTip(double delta)
    {
        if (_tip is null) return;
        if (_tip.GetIndex() != GetChildCount() - 1) MoveChild(_tip, -1);
        if (Clicked || RightClicked || Capture is not null) _tip.Restart();
        var cur = Current;
        var t = Capture is null ? cur?.TipAt(Mouse) : null;
        var size = GetViewport().GetVisibleRect().Size;
        float scale = Math.Min(size.X / ShellFrame.W, size.Y / ShellFrame.H);
        var off = (size - new Vector2(ShellFrame.W, ShellFrame.H) * scale) / 2;
        var box = t is { } z ? new TipBox(off.X + z.Zone.Position.X * scale, off.Y + z.Zone.Position.Y * scale, z.Zone.Size.X * scale, z.Zone.Size.Y * scale) : default;
        _tip.Track(t is { } k ? (cur, k.Zone) : null, t?.Text, box, off + new Vector2(Mouse.X, Mouse.Y) * scale, PadFocus is not null || cur is { TipBesideRow: true }, scale, delta);
    }

    private PartTips? _partTips;
    private object? _partTipsFor;

    /// <summary>
    /// The garage's equipment tooltips (<see cref="I76.Game.Shell.PartTips"/>, the port's), built once from this install's parts; null while
    /// Play Options' Equip. Tooltips is off, so every list then shows none.
    /// </summary>
    public PartTips? PartTips
    {
        get
        {
            if (!Settings.EquipmentTips) return null;
            if (_partTips is null || !ReferenceEquals(_partTipsFor, Vfs)) { _partTips = new PartTips(Vfs, Install.IsNitro); _partTipsFor = Vfs; }
            return _partTips;
        }
    }

    /// <summary>Puts an overlay (the notepad screens) over the current screen, or takes it away (null): the screen underneath repaints.</summary>
    public void Overlay(ShellScreen? overlay)
    {
        _overlay?.Leave();
        _overlay = overlay;
        if (overlay is not null) { overlay.Shell = this; overlay.Enter(); }
        else _screen?.Repaint();
    }

    /// <summary>A modal popup over everything, or none: it is ticked instead of the overlay and the screen.</summary>
    /// <summary>A pop-up is up over the screen (which must not repaint under it).</summary>
    public bool ModalOpen => _modal is not null;
    /// <summary>An overlay (the notepad screens) is up over the screen: a screen's own layers over the frame hide under it.</summary>
    public bool OverlayOpen => _overlay is not null;

    public void Modal(ShellScreen? popup)
    {
        _modal?.Leave();
        _modal = popup;
        if (popup is not null) { popup.Shell = this; TestThrow(popup.GetType().Name); popup.Enter(); }
    }

    /// <summary>A control of a screen's own over the shell: under the frame (on the upscaled backgrounds, over them) or over it.</summary>
    public void AddLayer(Control c, bool underFrame)
    {
        AddChild(c);
        if (underFrame) MoveChild(c, _view.GetIndex());
    }

    /// <summary>A layer over the frame but under the text drawn at the window's resolution (the modern look's labels stay on top of it).</summary>
    /// <summary>A screen's layer moved under the frame or back over it (a layer drawn where the frame is see-through goes under it, so pop-ups cover it).</summary>
    public void PlaceLayer(Control c, bool underFrame)
    {
        if (c.GetParent() != this) return;
        int view = _view.GetIndex(), at = c.GetIndex();
        if (underFrame && at > view) MoveChild(c, view);
        else if (!underFrame && at < view) MoveChild(c, _view.GetIndex() + 1);
    }

    public void AddLayerOverFrame(Control c)
    {
        AddChild(c);
        MoveChild(c, _view.GetIndex() + 1);
    }

    public void MissionList() => OnMissionList?.Invoke();

    /// <summary>Hands over to the engine (0xc010: the shell returns 3).</summary>
    public void Launch(ShellLaunch l)
    {
        if (!Install.IsNitro) Trip.Save();    // Nitro has no trip
        CarryMusic();
        OnLaunch(l);
    }

    /// <summary>
    /// A trip launch (0xc010 after garage DONE, NEW TRIP, NEXT MISSION, CHOOSE
    /// YOUR VEHICLE): the car written as addon\vehscn.vcf and
    /// its state as the shell's vsf, the next mission in it. A checkpoint bookmark's load
    /// launches the same way, with its checkpoint (<paramref name="resume"/>).
    /// </summary>
    public void LaunchTrip(I76.Sim.Trip.TripInventory inv, byte[]? resume = null)
    {
        I76.Formats.Vfs.AssetVfs.Addon["vehscn.vcf"] = inv.ToCar().ToVcf();
        Launch(new ShellLaunch(Trip.Stem, GameKind.Trip, "vehscn.vcf")
        {
            State = inv.State(), NoSalvage = (Settings.PlayOptions & 2) != 0, TripStart = new TripStart(Trip.Mission, inv.Save(), Trip.Plus.Lap), Resume = resume,
            TripPlus = Trip.Plus.Active,
        });
    }

    /// <summary>Quit to the desktop (0xc002, the original front end's main loop returns 0xff).</summary>
    public void Quit() { Trip.Save(); OnPreload?.Invoke(null); I76.Game.Boot.EngineThreads.QuitWhenDone(GetTree()); }

    /// <summary>A database wave record as a stream: its samples, or HiFi Audio's in their place (<see cref="I76.Formats.Audio.AudioPack.ShellName"/>).</summary>
    private AudioStream? WaveStream(int record) =>
        I76.Formats.Audio.SoundFiles.Parse(Db.Wave(record)) is { } pcm
            ? Assets.HiFiAudio.Load(I76.Formats.Audio.AudioPack.ShellName(record), Install.IsNitro, false, pcm.Seconds) ?? Assets.AudioBank.ToStream(pcm)
            : null;

    /// <summary>Options' "Switch Game" (offered when the start showed the game chooser): back to the chooser in this window, then the other game (<see cref="I76.Game.Boot.GameSwitch"/>).</summary>
    public void SwitchGame() { Trip.Save(); OnPreload?.Invoke(null); I76.Game.Boot.GameSwitch.ToChooser(GetTree()); }

    /// <summary>A sound record (72–82), fire and forget (the original blocks until a click has played).</summary>
    public void Sound(int record)
    {
        var key = (record, Assets.HiFiAudio.Enabled);
        if (!_sounds.TryGetValue(key, out var s)) _sounds[key] = s = WaveStream(record);
        if (s is null) return;
        _sfx.Stream = s;
        _sfx.Play();
    }

    /// <summary>
    /// The CD music: the GOG shell asks for track numbers two below the
    /// disc's (the 1997 shell plays disc 2 track 15 where this one asks for 13),
    /// so 13, the menu, is disc track 15 and 8, the
    /// credits, disc track 10. Track numbers here are the shell's.
    /// </summary>
    public void PlayMusic(int shellTrack, bool loop = true)
    {
        // Nitro: the menu is track 10 and the credits 4, files music/N.mp3 as they are
        int disc = Install.IsNitro ? shellTrack switch { 13 => 10, 8 => 4, _ => shellTrack } : shellTrack + 2;
        if (Assets.CdMusic.Path(Install, disc) is not { } path) { _music.Stop(); return; }
        _music.Stream = new AudioStreamMP3 { Data = File.ReadAllBytes(path), Loop = loop };
        ApplyMusicLevel();
        _music.Play();
    }

    /// <summary>The Audio Control's music level (0..10, below 2 off) on the music.</summary>
    public void ApplyMusicLevel() => _music.VolumeDb = Settings.MusicDb;

    public void StopMusic() => _music.Stop();

    /// <summary>
    /// The menu track outlives the shell: handed to the tree root, it plays on through the scene reload and the mission build
    /// (the loading card), until Main drops it as the mission's own track starts. Freed with the shell, it left the card silent.
    /// </summary>
    public const string CarriedMusicName = "CarriedMusic";
    public void CarryMusic()
    {
        if (!_music.Playing) return;
        var root = GetTree().Root;
        root.GetNodeOrNull(CarriedMusicName)?.Free();
        _music.Name = CarriedMusicName;
        _music.ProcessMode = ProcessModeEnum.Always;   // the card's effects rehearsal and fade-out pause the tree: the track plays on through them
        _music.GetParent().RemoveChild(_music);
        root.AddChild(_music);
    }

    /// <summary>Ends a carried menu track (the mission's music, a briefing, or the shell coming back has taken over).</summary>
    public static void DropCarriedMusic(SceneTree tree) => tree.Root.GetNodeOrNull(CarriedMusicName)?.QueueFree();

    /// <summary>Real time (ms) since the player last moved the mouse, clicked, or pressed a key or a pad button (or a capture script acted).</summary>
    public ulong SinceInput => Time.GetTicksMsec() - _lastInput;
    private ulong _lastInput;

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouseButton or InputEventMouseMotion { Relative: not { X: 0, Y: 0 } } or InputEventKey or InputEventJoypadButton
            || e is InputEventJoypadMotion jm && Math.Abs(jm.AxisValue) > 0.5f)
            _lastInput = Time.GetTicksMsec();
        if (e is InputEventMouse m)
        {
            Mouse = ToShell(m.Position);
            // the mouse takes over from the pad's focus
            if (e is InputEventMouseButton || e is InputEventMouseMotion { Relative.X: not 0 } || e is InputEventMouseMotion { Relative.Y: not 0 }) PadFocusOff();
        }
        // a pad button or a lone D-pad direction too; one the virtual stick has no name for does not end the wait
        if (Capture is { } cap && (e is InputEventKey { Pressed: true, Echo: false } or InputEventMouseButton { Pressed: true }
            || e is InputEventJoypadButton { Pressed: true } && I76.Game.Controls.NameOf(e) is not null))
        {
            Capture = null;
            cap(I76.Game.Controls.NameOf(e));
            return;
        }
        // Ctrl+F8 (a debug key, as in a mission): the cars' material maps and glass against the old all-over clear coat, in the 3D garage
        if (e is InputEventKey { Pressed: true, Echo: false, CtrlPressed: true, AltPressed: false, ShiftPressed: false, Keycode: Key.F8 } && _screen?.SwitchesLook == true && _modal is null)
        {
            GetViewport().SetInputAsHandled();
            GD.Print($"car materials {(I76.Game.Assets.MaterialLibrary.ToggleCarMaterials() ? "on" : "off")}");
            return;
        }
        // F12: the other look, on the screens that can (the 3D garage)
        if (e is InputEventKey { Pressed: true, Echo: false } lk && _screen?.SwitchesLook == true && _modal is null && I76.Game.GameKeys.CommandOf(lk) == I76.Formats.Input.GameKey.ToggleVideoMode)
        {
            GetViewport().SetInputAsHandled();
            SwitchLook();
            return;
        }
        // the port's Developer panel over the main menu (Ctrl+F2 or Ctrl+`, as in a mission); it has the keyboard and mouse while up
        if (_devPanel is not null) return;
        if (e is InputEventKey { Pressed: true, Echo: false, CtrlPressed: true, Keycode: Key.F2 or Key.Quoteleft } && Current is MainMenuScreen
            && (Developer || Settings.DeveloperTools))
        {
            GetViewport().SetInputAsHandled();
            ToggleDevPanel();
            return;
        }
        // F9 on the main menu: the debug mission list (every mission in miss16, straight into it); Esc there comes back
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F9 } && Current is MainMenuScreen)
        {
            GetViewport().SetInputAsHandled();
            MissionList();
            return;
        }
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F8 } && Current is MainMenuScreen && OnEditor is not null)
        {
            GetViewport().SetInputAsHandled();
            OpenEditor();
            return;
        }
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp }) _wheelPending++;
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown }) _wheelPending--;
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) _clickPending = true;
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }) _rightPending = true;
        if (e is InputEventKey { Pressed: true } k)
        {
            if (!k.Echo) _keys.Enqueue(k.Keycode);
            else if (k.Keycode == Key.Backspace) _keys.Enqueue(Key.Backspace);
            if (I76.Formats.Shell.TextEntry.Typed((int)k.Unicode, (int)k.KeyLabel, k.ShiftPressed, k.CtrlPressed || k.AltPressed || k.MetaPressed) is var tc and not (char)0)
                _typed.Append(tc);
        }
    }

    private Vector2I ToShell(Vector2 p)
    {
        var size = GetViewport().GetVisibleRect().Size;
        float scale = Math.Min(size.X / ShellFrame.W, size.Y / ShellFrame.H);
        var off = (size - new Vector2(ShellFrame.W, ShellFrame.H) * scale) / 2;
        var q = (p - off) / scale;
        return new Vector2I((int)q.X, (int)q.Y);
    }

    // capture hook: I76_SHELL_INPUT="move:x,y@frame;click:x,y@frame;key:escape@frame" in shell coordinates ('|' separates as ';' does:
    // the farm's --env K=V;K=V list splits on ';')
    private readonly List<(int Frame, string Kind, string Arg)> _script = (System.Environment.GetEnvironmentVariable("I76_SHELL_INPUT") ?? "")
        .Split([';', '|'], StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('@')).Where(p => p.Length == 2 && p[0].Contains(':'))
        .Select(p => (int.Parse(p[1]), p[0][..p[0].IndexOf(':')], p[0][(p[0].IndexOf(':') + 1)..])).ToList();
    // shell frames counted across visits: after a mission the script carries on rather than replaying
    private static int _frame;
    // "wait:games=N@frame" holds the script (and the capture's frame count) at that frame until the roster lists N games
    private static Func<bool>? _waiting;
    internal static void ResetForGameSwitch() { _frame = 0; _waiting = null; }
    /// <summary>The capture script is held on a condition: the game does not count the frames towards --quit-after.</summary>
    public static bool ScriptWaiting => _waiting is not null;

    /// <summary>The capture script's series of pictures under way: the prefix, every how many frames, how many, from which frame, how many taken.</summary>
    private (string Prefix, int Every, int Count, int From, int Taken)? _series;
    private ulong _seriesNext;

    private void SaveShot(string path)
    {
        GetViewport().GetTexture().GetImage().SavePng(path);
        // (the wall clock too: two games' series are put side by side by it)
        GD.Print($"shell: screenshot {path} at frame {_frame}, {DateTime.UtcNow:HH:mm:ss.fff}");
    }

    private void Scripted()
    {
        // a series goes on through the script's sleeps, on the wall clock
        if (_series is { } s && Time.GetTicksMsec() >= _seriesNext)
        {
            _seriesNext = Time.GetTicksMsec() + (ulong)s.Every;
            SaveShot($"{s.Prefix}_{s.Taken:0000}.png");
            _series = s.Taken + 1 >= s.Count ? null : s with { Taken = s.Taken + 1 };
        }
        if (_waiting is { } w) { if (!w()) return; _waiting = null; }
        _frame++;
        foreach (var (f, kind, arg) in _script.Where(e => e.Frame == _frame))
        {
            _lastInput = Time.GetTicksMsec();
            GD.Print($"shell: script {kind}:{arg}@{f} on {Current?.GetType().Name}");
            if (kind is "move" or "click" or "rclick" && arg.Split(',') is [var x, var y]) Mouse = new Vector2I(int.Parse(x), int.Parse(y));
            if (kind == "click") _clickPending = true;
            // capture hook: "hold:x,y@frame" presses and keeps the button down, "release:@frame" lets go
            if (kind == "hold" && arg.Split(',') is [var hx, var hy]) { Mouse = new Vector2I(int.Parse(hx), int.Parse(hy)); _clickPending = true; _scriptHeld = true; }
            if (kind == "release") _scriptHeld = false;
            if (kind == "rclick") _rightPending = true;
            // capture hook: "wheel:up@frame" / "wheel:down@frame", a notch of the mouse wheel
            if (kind == "wheel") _wheelPending += arg == "up" ? 1 : -1;
            // capture hook: "press:Q@frame" answers a pending capture as if that key were pressed
            if (kind == "press" && Capture is { } cap) { Capture = null; cap(arg); }
            if (kind == "key" && Enum.TryParse<Key>(arg, true, out var k))
            {
                if (k == Key.F9 && Current is MainMenuScreen) MissionList();
                else if (k == Key.F8 && Current is MainMenuScreen) OpenEditor();
                else _keys.Enqueue(k);
            }
            // capture hook: "launch:scenario,p01,CAR.vcf" (also trip, melee) hands a mission to the game as the forms would
            if (kind == "launch" && arg.Split(',') is [var lk, var lm, var lc])
            {
                var gk = lk switch { "scenario" => GameKind.Scenario, "melee" => GameKind.AutoMelee, _ => GameKind.Trip };
                // a trip launch is that mission of the trip, so the router after it goes on from there (tNN → mission NN)
                if (gk == GameKind.Trip && lm.Length >= 3 && char.ToLowerInvariant(lm[0]) == 't' && int.TryParse(lm[1..3], out int tn)) Trip.Mission = tn;
                Launch(new ShellLaunch(lm, gk, lc) { Driver = "Capture" });
            }
            // capture hook: "trip:t03,CAR.vcf" starts that trip mission as NEW TRIP does (the car the trip's, its state the launch's),
            // so the win comes back through the router, the field salvage and the garage with the trip car
            if (kind == "trip" && arg.Split(',') is [var tm, var tc] && tm.Length >= 3 && int.TryParse(tm[1..3], out int tmn))
            {
                Trip.New();
                Trip.Mission = tmn;
                LaunchTrip(Trip.StockCar(this, tc));
            }
            // capture hook: "overlay:controls@frame" opens the Control Configuration over the screen
            // capture hook: "garage@frame" opens CONFIGURE CHASSIS (the 3D garage, or the 2D form) on the melee form's saved car, as its button does
            if (kind == "garage")
            {
                var st = MeleeSetup.Load();
                Go(ChassisForm.Create(this, new MeleeChassis(st.Model, st.Variant, _ => Go(new MainMenuScreen()), () => Go(new MainMenuScreen()))));
            }
            if (kind == "overlay" && arg == "controls") Overlay(new ControlsScreen());
            if (kind == "overlay" && arg == "mouse") Overlay(new MouseOptionsScreen());
            if (kind == "overlay" && arg == "controlsmenu") Overlay(new ControlsMenuScreen());
            if (kind == "overlay" && arg == "play") Overlay(new PlayOptionsScreen());
            if (kind == "overlay" && arg == "options") Overlay(new OptionsScreen());
            // Graphic Detail's pages by name ("display", "world", "car", "effects"; "advanced", the one page before them, is Display)
            if (kind == "overlay" && GraphicsPages.PageNamed(arg) is int gpage and > 0) Overlay(new GraphicsScreen { Page = gpage });
            if (kind == "overlay" && arg == "graphics") Overlay(new GraphicsScreen());
            if (kind == "overlay" && arg == "audio") Overlay(new AudioScreen());
            if (kind == "type") _typed.Append(arg);
            // capture hook: "pad:down@frame" (up, down, left, right, a, b, start) a press of the pad, through the pad's own navigation
            if (kind == "pad") _padScript.Enqueue(arg);
            // capture hook: "shot:PATH@frame" saves the window then, "series:PREFIX,MS,COUNT@frame" saves COUNT pictures MS milliseconds apart from then
            // (PREFIX_0000.png, ...), "quit:@frame" ends the game: a hosted shell's pictures (the co-op lobby's) on its own frames
            if (kind == "shot") SaveShot(arg);
            if (kind == "series" && arg.Split(',') is [var sp, var se, var sc] && int.TryParse(se, out int every) && int.TryParse(sc, out int count)) _series = (sp, Math.Max(1, every), count, _frame, 0);
            if (kind == "quit") GetTree().Quit();
            // capture hook: "sleep:SECONDS@frame" holds the script (and its frame count) that long on the wall clock: two games' steps in step
            if (kind == "sleep" && double.TryParse(arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double secs))
            {
                ulong until = Time.GetTicksMsec() + (ulong)(secs * 1000);
                _waiting = () => Time.GetTicksMsec() >= until;
            }
            // capture hook: "keyev:Semicolon,58,shift@frame" a key press as the window delivers it (keycode, Unicode, modifiers; Unicode 0 for none)
            if (kind == "keyev" && arg.Split(',') is [var kn, var ku, ..var km] && Enum.TryParse<Key>(kn, true, out var kk))
                Input.ParseInputEvent(new InputEventKey
                {
                    Keycode = kk, PhysicalKeycode = kk, KeyLabel = kk, Unicode = uint.Parse(ku), Pressed = true,
                    ShiftPressed = km.Contains("shift"), CtrlPressed = km.Contains("ctrl"), AltPressed = km.Contains("alt"),
                });
            if (kind == "wait" && arg.Split('=') is ["games", var n] && int.TryParse(n, out int games))
                _waiting = () => Current is MeleeScreen ms && ms.GamesFound >= games;
        }
    }

    public override void _Process(double delta)
    {
        using var _ = Hitch.Time(Hitch.Phase.Shell);
        if (_script.Count > 0) Scripted();
        Delta = delta;
        PadNavigate(delta);
        Typed = _typed.ToString();
        if (Typed.Length > 0 && _script.Count > 0) GD.Print($"shell: typed \"{Typed}\"");
        _typed.Clear();
        Clicked = _clickPending;
        Wheel = _wheelPending;
        _wheelPending = 0;
        _clickPending = false;
        RightClicked = _rightPending;
        _rightPending = false;
        // Esc anywhere opens the Options Menu unless an overlay is up
        if (_modal is null && _overlay is null && _keys.Contains(Key.Escape) && _screen is { EscapeOpensOptions: true })
        {
            _keys.Clear();
            // hosted over a mission there is no Options Menu: Reconfigure's chassis form cancels back to it instead
            if (Hosted is null) Overlay(new OptionsScreen());
            else if (_screen is IChassisForm g) g.CancelMelee();
        }
        var ticked = Current;
        var modal = _modal;
        try { ticked?.Tick(); }
        catch (Exception ex) when (_modal is not null && (_modal == ticked || _modal != modal)) { DropModal(ex); }
        catch (Exception ex) { Recover(ex, $"{ticked?.GetType().Name}"); }
        _keys.Clear();
        // a launch in the tick reloaded the scene, which took the shell out of the tree at once: nothing left to show this frame
        if (!IsInsideTree()) return;
        // the labels only over the screen that owns them: a pop-up or an overlay shows the sprites beneath
        if (Impact is not null) Impact.Visible = _modal is null && _overlay is null;
        if (_build is not null) _build.Visible = _screen is MainMenuScreen && _modal is null && _overlay is null;
        if (_updateLink is not null) _updateLink.Visible = _build?.Visible == true && I76.Game.Boot.UpdateNotice.Line is not null;
        // a screen over a 3D view of its own (the garage): the frame is see-through where it is still the background, and opaque where the screen says
        bool seeThrough = _screen is { TransparentFrame: true };
        Frame.Transparent = Upscaled || seeThrough;
        Frame.KeepDrawn = seeThrough && _screen!.FrameKeepsDrawn;
        Frame.Keep = seeThrough ? _screen!.FrameKeep : Kept(Frame.Record, Frame.Native);
        TrackTip(delta);
        if (Frame.Present() is { } img)
        {
            if (_tex is null) { _tex = ImageTexture.CreateFromImage(img); _view.Texture = _tex; }
            else _tex.Update(img);
            // the black present after a background load hides the upscale and the text too, beside the frame as on it
            _backdrop?.Show(Frame.ShowingBlack ? 0 : Frame.Record, Frame.ShowingBlack ? 0 : Frame.Native, Frame.Edits, Frame.EditsVersion, Frame);
            if (_text is not null) _text.Visible = !Frame.ShowingBlack;
        }
    }
}

/// <summary>The blank screen under a hosted overlay: no Esc menu of its own.</summary>
public sealed class HostScreen : ShellScreen
{
    public override bool EscapeOpensOptions => false;
    public override void Tick() { }
}

/// <summary>One shell screen: built on entry, ticked every loop (0xc004), torn down on leaving (0xc002).</summary>
public abstract class ShellScreen
{
    public Shell Shell { get; set; } = null!;
    protected ShellFrame Frame => Shell.Frame;
    /// <summary>Whether Esc on this screen opens the Options Menu (true for the screens, false for the overlays).</summary>
    public virtual bool EscapeOpensOptions => true;
    public virtual void Enter() { }
    public abstract void Tick();
    /// <summary>
    /// The regions the pad can focus now (the port's pad navigation, ShellPadNav.cs), in shell coordinates; the D-pad and the left
    /// stick move between them, A clicks the focused one's centre. Empty: the screen has no pad focus (a plain click on A).
    /// </summary>
    public virtual IReadOnlyList<PadRegion> PadRegions => [];
    /// <summary>A text field has the keyboard: the pad does not navigate (A on its region focuses it).</summary>
    public virtual bool TextEditing => false;
    /// <summary>The pad was used while a field had the keyboard: the field is done (the pad cannot type).</summary>
    public virtual void StopEditing() { }
    /// <summary>The screen reads the pad itself (a list pop-up, the controller screen): the shell's navigation stays out of it.</summary>
    public virtual bool OwnsPad => false;
    /// <summary>The screen lights what the mouse is over (so the focus is shown by moving the mouse there, with no outline of the shell's own).</summary>
    public virtual bool HoverShows => false;
    public virtual void Leave() { }
    /// <summary>The screen has a 3D view under the frame (<see cref="Shell.AddLayer"/>): the frame shows through wherever it is still the background, except where <see cref="FrameKeep"/> says it is not.</summary>
    public virtual bool TransparentFrame => false;
    /// <summary>With <see cref="TransparentFrame"/>: what the screen and its pop-ups draw stays opaque, even in the background's colours (ShellFrame.KeepDrawn).</summary>
    public virtual bool FrameKeepsDrawn => false;
    /// <summary>F12 switches the look on this screen (<see cref="Shell.SwitchLook"/>), which then has to redraw its own layers in <see cref="LookChanged"/>.</summary>
    public virtual bool SwitchesLook => false;
    public virtual void LookChanged() { }
    /// <summary>With <see cref="TransparentFrame"/>: the pixels (640x480) that stay opaque as the background, the paper the screen draws on.</summary>
    public virtual bool[]? FrameKeep => null;
    /// <summary>Redraws after an overlay came off it (the repaint hook).</summary>
    public virtual void Repaint() { }
    /// <summary>The tooltip for the point (the pointer, or the pad's focus, which puts the pointer on its region): its text and the row's zone, in shell coordinates; null for none.</summary>
    public virtual (string Text, Rect2I Zone)? TipAt(Vector2I m) => null;
    /// <summary>The tooltip goes beside the row it explains for the mouse too (the garage's part lists: a box under the pointer would cover the row being read).</summary>
    public virtual bool TipBesideRow => false;

    /// <summary>
    /// The equipment tooltip of a part (Play Options' Equip. Tooltips, <see cref="ShellSettings.EquipmentTips"/>; the port's), or null with
    /// the option off or for a part without one.
    /// </summary>
    protected string? PartTip(I76.Sim.Trip.PartDef? p) => p is null ? null : Shell.PartTips?.Text(p);
}

/// <summary>
/// A sprite widget (the sprite-widget constructor): a rectangle the size
/// of its sprite, drawn dim (its own sprite) or lit (the one before it),
/// with an optional banner shown while it is lit. The hit test is strict:
/// x0 &lt; mx &lt; x1, y0 &lt; my &lt; y1, with x1 = x + w − 1.
/// </summary>
public sealed class SpriteWidget(int id, int x, int y, SpriteBank bank, int sprite, SpriteWidget? banner = null)
{
    public int Id { get; } = id;
    public int X { get; } = x;
    public int Y { get; } = y;
    public int Width => _bank[_normal]?.Width ?? 0;
    public int Height => _bank[_normal]?.Height ?? 0;
    private readonly SpriteBank _bank = bank;
    private readonly int _normal = sprite;
    /// <summary>The lit sprite: the one before the dim one, unless given (OTHER's pair is 46/45).</summary>
    public int Hot { get; init; } = sprite - 1;
    public bool Lit { get; set; }
    /// <summary>The bank is Nitro's main menu bank 56 (dim sprite even, lit odd), its Impact labels the Nitro table's.</summary>
    public bool NitroBank { get; init; }
    private (ImpactLabels.Spec Spec, bool Lit)? LabelOf(int sprite) => NitroBank ? ImpactLabels.OfNitro(sprite) : ImpactLabels.Of(sprite);
    /// <summary>Stays lit while its row is open.</summary>
    public bool Selected { get; set; }
    public SpriteWidget? Banner { get; } = banner;
    /// <summary>Drawn crossed out (a menu item this port does not offer).</summary>
    public bool Struck { get; init; }
    /// <summary>The banner's words instead of its sprite, in Impact (or the shell's Lee in pixels without it).</summary>
    public string? Caption { get; init; }
    /// <summary>The shell font for a Caption drawn in pixels.</summary>
    public ShellFont? CaptionFont { get; init; }
    /// <summary>The label's words in Impact instead of the sprite's (IPX shown as LAN); the 1997 look keeps the sprite.</summary>
    public string? Text { get; init; }

    public bool Hit(Vector2I m) => X < m.X && m.X < X + Width - 1 && Y < m.Y && m.Y < Y + Height - 1;

    public void Draw(ShellFrame f, ImpactLayer? impact = null)
    {
        bool lit = Lit || Selected;
        f.Restore(X, Y, Width, Height);
        f.Blit(_bank[lit ? Hot : _normal], X, Y);
        if (Struck && LabelOf(lit ? Hot : _normal) is { } label)
        {
            var colour = label.Lit ? Colors.White : Color.Color8(109, 109, 109);
            // in pixels: across the lettering's own columns (the sprite's bright pixels), through its middle
            if (_bank[lit ? Hot : _normal] is { } sp)
            {
                // the lettering's own colour: within a quarter of the sprite's brightest (not its darker shadow)
                int Sum(int i) { int p = sp.Pixels[i] * 3; return f.Palette[p] + f.Palette[p + 1] + f.Palette[p + 2]; }
                int top = 0;
                for (int i = 0; i < sp.Pixels.Length; i++) if (sp.Opaque[i]) top = Math.Max(top, Sum(i));
                int x0 = sp.Width, x1 = -1, y0 = sp.Height, y1 = -1;
                for (int yy = 0; yy < sp.Height; yy++)
                    for (int xx = 0; xx < sp.Width; xx++)
                    {
                        int i = yy * sp.Width + xx;
                        if (!sp.Opaque[i] || Sum(i) < top * 3 / 4) continue;
                        x0 = Math.Min(x0, xx); x1 = Math.Max(x1, xx); y0 = Math.Min(y0, yy); y1 = Math.Max(y1, yy);
                    }
                if (x1 >= x0)
                {
                    // through the middle of the lettering, rising a pixel or two across it, two pixels thick
                    int mid = (y0 + y1) / 2, from = x0 - 1, to = x1 + 1, rise = 1;
                    byte ink = f.Nearest(colour);
                    for (int xx = from; xx <= to; xx++)
                        f.Fill(X + xx, Y + mid + rise - (int)MathF.Round(2f * rise * (xx - from) / Math.Max(1, to - from)), 1, 2, ink);
                }
            }
            impact?.Put(X, Y, Width, Height, label.Spec with { Strike = true }, colour);
        }
        else if (Text is not null && impact is not null && LabelOf(lit ? Hot : _normal) is { } relabel)
            impact.Put(X, Y, Width, Height, relabel.Spec with { Text = Text }, relabel.Lit ? Colors.White : Color.Color8(109, 109, 109));
        else impact?.Show(X, Y, Width, Height, lit ? Hot : _normal, NitroBank);
        if (Banner is null) return;
        f.Restore(Banner.X, Banner.Y, Banner.Width, Banner.Height);
        if (Lit && !Selected)
        {
            if (Caption is { } words)
            {
                if (impact is { Available: true })
                    impact.Put(Banner.X, Banner.Y, Banner.Width, Banner.Height, new ImpactLabels.Spec(words, 12f, 1f, 0f, 14.123f, 0f, Centre: true), Colors.White);
                else if (CaptionFont is { } font)
                {
                    // every glyph value white (font 0x45 draws in 15), its key and 0 transparent
                    var white = new byte[256];
                    Array.Fill(white, f.Nearest(Colors.White));
                    white[0] = 0xff;
                    white[font.Key & 0xff] = 0xff;
                    f.Text(font, Banner.X + Banner.Width / 2, Banner.Y + (Banner.Height - font.Height) / 2, "~" + words, white);
                }
            }
            else
            {
                f.Blit(Banner._bank[Banner._normal], Banner.X, Banner.Y);
                impact?.Show(Banner.X, Banner.Y, Banner.Width, Banner.Height, Banner._normal, Banner.NitroBank);
            }
        }
        else impact?.Hide(Banner.X, Banner.Y);
    }

    public void Erase(ShellFrame f, ImpactLayer? impact = null)
    {
        f.Restore(X, Y, Width, Height);
        impact?.Hide(X, Y);
        if (Banner is not null) { f.Restore(Banner.X, Banner.Y, Banner.Width, Banner.Height); impact?.Hide(Banner.X, Banner.Y); }
    }
}

/// <summary>
/// The trip's persistent state: the player-state block's mission number
/// (+0x18) and the highest reached (+0x1c). Kept in user://, never
/// in the install.
/// </summary>
public sealed class TripState
{
    private const string Path = "user://saves/trip.cfg", InventoryPath = "user://saves/trip_car.json";
    public int Mission { get; set; } = 1;
    public int Highest { get; set; } = 1;
    /// <summary>trip.cfg's Trip+ part (the play fork's): finished, the lap and its rules.</summary>
    public TripPlusSave Plus { get; set; } = new();
    private I76.Sim.Trip.TripInventory? _inventory;
    private bool _inventoryRead;
    /// <summary>The trip came from a bookmark this session: no tutorial voices or questions.</summary>
    public bool FromBookmark { get; set; }
    /// <summary>This session's first visits (the shell's own "first build" flags).</summary>
    public bool SalvageVisited { get; set; }
    public bool GarageVisited { get; set; }

    /// <summary>The trip's car and parts (user://saves/trip_car.json), or null before a trip has started.</summary>
    public I76.Sim.Trip.TripInventory? Inventory(Shell s)
    {
        if (_inventoryRead) return _inventory;
        _inventoryRead = true;
        using var f = Godot.FileAccess.Open(InventoryPath, Godot.FileAccess.ModeFlags.Read);
        if (f is not null) _inventory = I76.Sim.Trip.TripInventory.Load(f.GetAsText(), s.Parts, s.Vfs);
        return _inventory;
    }

    /// <summary>The car and parts of a loaded bookmark become the trip's.</summary>
    public void SetInventory(I76.Sim.Trip.TripInventory inv) { _inventory = inv; _inventoryRead = true; }

    /// <summary>A fresh car for the trip: the designers' stock car (vppt%02d.vcf, vppa01 for training).</summary>
    public I76.Sim.Trip.TripInventory StockCar(Shell s, string vcf)
    {
        var vfs = s.Vfs;
        var car = I76.Sim.Trip.TripCar.FromVcf(vfs.Read(vcf), n => I76.Sim.Vehicles.VehicleFactory.EngineCompId(vfs, n));
        _inventory = I76.Sim.Trip.TripInventory.FromCar(car, s.Parts, vfs);
        _inventoryRead = true;
        return _inventory;
    }

    public static TripState Load()
    {
        var t = new TripState();
        var c = new ConfigFile();
        if (c.Load(Path) == Error.Ok) t.ReadFrom(SettingsFile.From(c));
        if (t.Plus.Hooked(NewGamePlus.Env("I76_NEW_GAME_PLUS", "I76_TRIP_PLUS")) is { } hooked) t.Plus = hooked;   // docs/dev-hooks.md (the older spelling too)
        return t;
    }

    /// <summary>trip.cfg's keys into this trip (engine-free: <see cref="Load"/>'s reading, and the keys <see cref="File"/> knows).</summary>
    public void ReadFrom(SettingsFile c)
    {
        Mission = (int)c.GetValue("trip", "mission", 1);
        Highest = (int)c.GetValue("trip", "highest", 1);
        Plus = TripPlusSave.Read((s, k) => c.HasSectionKey(s, k) ? c.GetValue(s, k).Obj : null);
    }

    /// <summary>
    /// The trip.cfg <see cref="Save"/> writes over <paramref name="disk"/> (null: none): this trip's keys, and every key this build does not
    /// read kept as the file has it (an older or newer build shares the user folder; the Trip+ section is this build's whole). Engine-free.
    /// </summary>
    public SettingsFile File(SettingsFile? disk)
    {
        var c = new SettingsFile();
        c.SetValue("trip", "mission", Mission);
        c.SetValue("trip", "highest", Highest);
        foreach (var (s, k, v) in Plus.Entries()) c.SetValue(s, k, v switch { bool b => b, int i => (long)i, _ => v.ToString() ?? "" });
        if (disk is null) return c;
        var probe = disk.Copy().Track();
        new TripState().ReadFrom(probe);
        foreach (var (s, k, v) in disk.Entries)
            if (s != TripPlusSave.Section && !probe.Asked!.Contains((s, k)) && !c.TryGet(s, k, out _)) c.SetValue(s, k, v);
        return c;
    }

    public void Save()
    {
        DirAccess.MakeDirRecursiveAbsolute("user://saves");
        var old = new ConfigFile();
        var c = File(old.Load(Path) == Error.Ok ? SettingsFile.From(old) : null).ToConfig();
        c.Save(Path);
        if (_inventory is null) return;
        using var f = Godot.FileAccess.Open(InventoryPath, Godot.FileAccess.ModeFlags.Write);
        f?.StoreString(_inventory.Save());
    }

    /// <summary>NEW TRIP: back to T01.</summary>
    public void New() { Mission = 1; FromBookmark = false; SalvageVisited = false; GarageVisited = false; Save(); }

    /// <summary>A won trip mission: the number advances at the next launch (the original front end's 0xc001 exit).</summary>
    public void Won() { Mission = Math.Min(17, Mission + 1); Highest = Math.Max(Highest, Mission); Save(); }

    /// <summary>NEW TRIP's START OVER (and NEW TRIP before the trip is finished): T01 on lap 1, the original's trip; the car is the caller's (the stock car).</summary>
    public void StartOver() { Plus = Plus.OnLap(1); New(); }

    /// <summary>NEW TRIP's TRIP+ (the play fork's): T01 on the next lap, its rules the table's; the trip car (trip_car.json) is kept whole.</summary>
    public void StartTripPlus() { Plus = Plus.OnLap(Plus.NextLap); New(); }

    /// <summary>A T17 win (before the credits): the trip is finished, and this lap with it (the play fork's record, for Trip+).</summary>
    public void Finish() { Plus = Plus.Won17(); Save(); }

    /// <summary>Quit out of a mission (state 2): the trip stays where it was.</summary>
    public void Quit() => Save();

    public string Stem => $"t{Mission:00}";
}

/// <summary>
/// The rest of I76PLYR.DEF: the
/// graphics block (+0x40, 16 bytes), the audio levels (+0x50: music, sfx,
/// voice, channels), the play-option flags (+0x58) and the difficulty
/// (+0x5c). Kept in user://.
/// </summary>
public sealed class ShellSettings
{
    private const string Path = "user://shell.cfg";
    /// <summary>
    /// The game these settings are for: the Nitro Pack keeps its own Play Options flags and difficulty ([nitro] play /
    /// difficulty; the original's nitplyr.def beside I76PLYR.DEF), everything else is shared. Set when a shell or a mission
    /// starts on an install; Load and Save follow it. See I76.Formats.Shell.PlayProfile.
    /// </summary>
    public static bool Nitro { get; set; }
    /// <summary>
    /// The shipped I76PLYR.DEF's graphics block, but for the port's defaults: the
    /// rear mirror High (+0xd, full rather than objects only), the external
    /// instruments On (+0xe, the HUD readouts in the chase view), +0x8, a byte
    /// no screen of the original shows, the modern look's anti-aliasing (0 off,
    /// 1 MSAA 2x, the default, 2 MSAA 4x: 4x costs 12 % of a full-detail frame at
    /// 3440x1440, 2x 3 %, docs/perf/costs.md), Terrain Detail High (+0x2), the finest ground near the car (about 1 ms a frame over
    /// Low at 3440x1440 on a GTX 1080 Ti, docs/perf/costs.md), and Shadow Detail Low (+0x6), the sun's shadows to 600 m (High's
    /// 1500 m cost about 6 % of the frame rate on T05 at 3440x1440, docs/perf/plan.md's ladder; it was the default in round 5). A
    /// saved file keeps its own block whole (a 4x saved before 2x was the default stays 4x, a High Shadow Detail stays High), but
    /// for a Terrain Detail still at the earlier Low default, which version 14 moves to High.
    /// </summary>
    public static readonly byte[] DefaultGraphics = [5, 1, 1, 1, 1, 1, 1, 2, 1, 1, 1, 1, 3, 2, 1, 1];
    public byte[] Graphics { get; } = (byte[])DefaultGraphics.Clone();
    /// <summary>The port's own: Anti-Aliasing's SMAA over the +0x8 MSAA's Off or 2x ([port] screen_aa = smaa; AntiAliasingRow).</summary>
    public bool Smaa { get; set; }
    /// <summary>The port's own: Shadow Detail's Ultra over the +0x6 byte's High ([port] shadow_detail = ultra; ShadowDetailRow).</summary>
    public bool ShadowUltra { get; set; }
    public byte[] Audio { get; } = [8, 8, 8, 8];
    /// <summary>Bit 0x01 Arcade Phys., 0x02 No Salv. Manag., 0x04 Unlim. Ammo, 0x08 Armor, 0x10 Chas. Rein., 0x20 Wiper Fluid.</summary>
    public int PlayOptions { get; set; }
    /// <summary>0 Wimp, 1 Champion, 2 Badass; Wimp unless the player chose, as the shipped I76PLYR.DEF and nitplyr.def (+0x5c = 0).</summary>
    public int Difficulty { get; set; } = 0;
    /// <summary>The port's own: the player's car on the modern physics (docs/modern-physics.md); F7 in a mission flips it.</summary>
    public bool ModernPhysics { get; set; }
    /// <summary>The port's own: the HD Menu Pack's upscaled art in the modern look ([port] hd_menu_art, no row); on unless the file says false.</summary>
    public bool HdMenuArt { get; set; } = true;
    /// <summary>The port's own: Graphic Detail's Menu Width, the widescreen menu pack's sides beside the menu pages in a window wider than 4:3 (Wide, the default) or the pages alone (4:3); [port] menu_width. The row shows only with that pack installed.</summary>
    public bool MenuWide { get; set; } = true;
    /// <summary>The port's own: HiFi Audio's sounds and movie tracks in place of the original's (Audio Control, shown only when a pack is installed); on unless the player turned it off. Stored as [port] hd_sounds, its first name.</summary>
    public bool HiFiAudio { get; set; } = true;
    /// <summary>
    /// The port's own: the size the texture pack's world textures (the ground, buildings, props, sky) are drawn at in the modern look,
    /// 0 for the install's own (1997) or 4 (Graphic Detail's World Textures; the user folder's tex-world-4x), or another whole multiple
    /// the file or the Developer panel names (tex-world-3x, -2x; [port] world_textures; HdTextures.WorldSize). Applies from the next mission.
    /// </summary>
    public int WorldTextures { get; set; } = HdDefault.World;
    /// <summary>
    /// The port's own: the size the cars' textures and the cockpit's own art (the dash, gauges, panels) are drawn at, 0 (1997), 4 or 8
    /// (Graphic Detail's Car &amp; Dash Textures; tex-world-8x, a partial pack over the 4x; [port] car_textures; HdTextures.CarSize).
    /// Applies from the next mission. Files from before the key have hd_textures and the dash's and the cars' sizes (HdTextures.FromFile).
    /// </summary>
    public int CarTextures { get; set; } = HdDefault.Car;
    /// <summary>Any texture pack drawn: either row not 1997.</summary>
    public bool HdTextures => WorldTextures != 0 || CarTextures != 0;
    /// <summary>
    /// A fresh block's World Textures and Car &amp; Dash Textures, which the rows' Reset puts back: this machine's first-start choice
    /// (HdTextures.FirstStart: 4x with tex-world-4x and a 4 GB card, else 1997; the cars' and the dash's 8x with tex-world-8x on a 6 GB
    /// card or a 16 GB Mac, where the dash's half gigabyte fits), set by <see cref="Load"/>; 4x and 4x before it runs.
    /// </summary>
    public static (int World, int Car) HdDefault { get; set; } = (I76.Formats.Shell.HdPackFolders.DefaultSize, I76.Formats.Shell.HdPackFolders.DefaultSize);
    /// <summary>The port's own: Play Options' Keyboard Steering Assist (I76.Sim.Session.KeyStick), on unless the player turned it off ([port] assisted_steering, written when off; the older keyboard_steering key's "original" reads as off).</summary>
    public bool AssistedSteering { get; set; } = true;
    /// <summary>The port's own: the brake key on a stopped car shifts into reverse, accelerate on a reversing one into drive (Play Options; off, as the original).</summary>
    public bool AutoReverse { get; set; }
    /// <summary>
    /// Auto Reverse from shell.cfg's [port] auto_reverse (null when absent): the choice when the key is there, off when it is not.
    /// Up to settings version 11 the key was written only when on; from 12 it is written either way.
    /// </summary>
    public static bool AutoReverseFrom(bool? stored) => stored == true;
    /// <summary>The port's own: the pad's rumble for the original's force-feedback events (Play Options; on, and without a pad it does nothing; both looks).</summary>
    public bool ForceFeedback { get; set; } = true;
    /// <summary>The port's own: Force Feedback on a DirectInput wheel or stick instead of the pad (Play Options' Wheel; Windows only, without a device the pad).</summary>
    public bool ForceFeedbackWheel { get; set; }
    /// <summary>The port's own: the wheel's force-feedback strength, 0..100 % (Play Options).</summary>
    public int FfbStrength { get; set; } = 100;
    /// <summary>The port's own: part of the force-feedback wheel's name, to pick it among several; empty, the first. Only in the file.</summary>
    public string FfbDevice { get; set; } = "";
    /// <summary>
    /// Play Options' Force Feedback row: 0 Off, 1 Pad (the original's effects on the pad's motors), 2 Pad Enhanced (and the port's pulses,
    /// <see cref="RumbleMode"/>), 3 Wheel (read as Pad where there is no DirectInput). The three fields under it are the file's keys.
    /// </summary>
    public int ForceFeedbackMode
    {
        get => !ForceFeedback ? 0 : ForceFeedbackWheel && I76.Game.DirectInputForce.Supported ? 3 : RumbleMode == I76.Formats.Input.RumbleMode.Enhanced ? 2 : 1;
        set
        {
            ForceFeedback = value != 0;
            ForceFeedbackWheel = value == 3;
            RumbleMode = value == 2 ? I76.Formats.Input.RumbleMode.Enhanced : I76.Formats.Input.RumbleMode.Original;
        }
    }
    /// <summary>
    /// The row's values; Pad Enhanced and Wheel are marked as the port's (<see cref="PortMark"/>): the original drove a force-feedback
    /// stick from its effect table (Pad plays that table), never a wheel, whose one axis takes the effects as the port adapts them.
    /// </summary>
    public static readonly string[] ForceFeedbackNames = ["Off", "Pad", "Pad Enhanced" + PortMark, "Wheel" + PortMark];
    /// <summary>
    /// What marks a value the original game does not have, on every pad row that offers the original's (docs/playing.md): the shell's bitmap fonts and the pads' handwriting have no
    /// italics or second face, and the value columns are too narrow for a word, so one glyph, explained once in the docs.
    /// </summary>
    public const string PortMark = "*";
    /// <summary>The port's own: the pad's events, Original (the game's own effects) or Enhanced (and pulses for the events they do not cover): Force Feedback's Pad Enhanced ([port] rumble, written when enhanced; a file's "off", from the Rumble row of a build before the fold, reads as Force Feedback Off unless a wheel was chosen).</summary>
    public I76.Formats.Input.RumbleMode RumbleMode { get; set; }
    /// <summary>The port's own: Play Options' Rumble Strength, percent on every level sent to the pad (25 to 150; [port] rumble_strength, written when not 100).</summary>
    public int RumbleStrength { get; set; } = I76.Formats.Input.RumbleStrength.Default;
    /// <summary>The port's own: Audio Control's Output, Stereo (the default), Headphones (the same), 5.1 or 7.1 ([port] output, written when not Stereo; BassShaker).</summary>
    public I76.Formats.Input.AudioOutput Output { get; set; }
    /// <summary>The port's own: Audio Control's LFE Level, the shaker signal's (and the stereo mix's bass boost's) level, 0 (none, the default) to 200 % ([port] lfe_level, written when not 0 or with 5.1 and 7.1).</summary>
    public int LfeLevel { get; set; } = I76.Formats.Input.AudioOutputs.DefaultLevel;
    /// <summary>The port's own, no row: each source's share of the shaker signal, percent in TactileSource order ([port] lfe_engine ... lfe_strip, 0 to 200, each written when not its default: 100, the dev-only lfe_cracks and lfe_strip 0).</summary>
    public int[] LfeSources { get; set; } = I76.Formats.Input.TactileSources.Defaults();
    /// <summary>The port's own, no row: the game's sounds' and the movies' tone, "hz:db" points or "off" ([port] game_eq, movie_eq, written when set; empty is SoundEq's default).</summary>
    public string GameEq { get; set; } = "";
    public string MovieEq { get; set; } = "";
    /// <summary>The port's own, no row: the shaker signal's correction curve, "hz:db" points ([port] tactile_eq, written when set; none by default).</summary>
    public string TactileEq { get; set; } = "";
    /// <summary>The port's own, no row: the top of the shaker signal and of the stereo mix's bass boost, Hz ([port] crossover, written when not 90).</summary>
    public float Crossover { get; set; } = I76.Formats.Input.AudioOutputs.DefaultCrossover;
    /// <summary>The port's own: the simulation rate in Hz (Play Options; 20, 24, 25, 28, 30, 40 or 60, docs/frame-rate.md), applied from the next mission start; a network game runs at the server's.</summary>
    public int SimRate { get; set; } = I76.Sim.Session.SimRate.Default.Label;
    /// <summary>The port's own: the player has been told once that a rate other than 20 Hz can break the game (helicopters, AI, physics); it is not said again.</summary>
    public bool SimRateWarned { get; set; }
    /// <summary>The port's own: the 1997 look (Graphic Detail; F2 in a mission flips it; --1997 forces it for a run without changing this). Off: the modern look.</summary>
    public bool Look1997 { get; set; }
    /// <summary>The 3D dash (else the 2D dash; F1 in the cockpit toggles it). Kept as a port key: the original's byte, Graphic Detail +0x8, is the anti-aliasing here.</summary>
    public bool Dash3D { get; set; } = true;
    /// <summary>The port's own: Checkpoints (Play Options; off, as the original): a trip mission keeps its state at the start and at each objective done, and a failure can be retried from it (docs/savestate.md).</summary>
    public bool Checkpoints { get; set; }
    /// <summary>The port's own: the Developer panel in single-player missions (docs/dev-hooks.md). No menu sets it: <c>developer=true</c> under [port] in the file (<c>developer_tools</c>, its older name, is still read), or --dev / I76_DEV=1 for one run.</summary>
    public bool DeveloperTools { get; set; }
    /// <summary>[port] dev_fps: Graphic Detail's Show FPS (Display page) and the Developer panel's Settings, the frame rate and frame time in the window's top right corner. Off by default.</summary>
    public bool DevFps { get; set; }
    /// <summary>[port] menu_fps, without a row: Graphic Detail's last line, the frame rate measured behind the Esc menu's pads and estimated on the main menu's sheet (FrameRateEstimate). On by default; written only when off.</summary>
    public bool MenuFps { get; set; } = true;

    /// <summary>A hand-written flag's word: true, 1, on or yes (any case) turn it on; anything else, or nothing, leaves it off.</summary>
    public static bool DeveloperWord(string? word) => word?.Trim().ToLowerInvariant() is "true" or "1" or "on" or "yes";
    /// <summary>The port's own: the 1997 look draws as the original's software renderer did rather than its 3D card (Graphic Detail's 1997 Renderer; SoftwareLook). Off unless set: a file without the key is a 3D card.</summary>
    public bool SoftwareRenderer { get; set; }
    /// <summary>The port's own: the modern look's frame matched to the mission's 8-bit palette (Graphic Detail's Palette Grade; SoftwareLook). Off unless set.</summary>
    public bool PaletteGrade { get; set; }
    /// <summary>The port's own: Graphic Detail's Crash Blur, the software renderer's double image on a big cockpit hit (<see cref="I76.Sim.Views.CrashBlurMode"/>: On by default; the original's blit in the 1997 look, a smooth one in the modern look).</summary>
    public int CrashBlur { get; set; } = I76.Sim.Views.CrashBlurMode.On;
    /// <summary>The port's own: Graphic Detail's Motion Blur, the modern look's (Forward+ only; the 1997 look has none). Off by default ([port] motion_blur).</summary>
    public bool MotionBlur { get; set; }
    /// <summary>
    /// The port's own (upstream's row): Graphic Detail's Clouds, the modern look's sky (<see cref="I76.Formats.Imaging.CloudNoise"/>: Flat or
    /// Volumetric; Volumetric on Forward+ and Mobile only, the Compatibility renderer draws Flat and the 1997 look keeps its dome). [port]
    /// clouds, always written. Flat by default in the fork, and a file without the key gets Flat: upstream defaults to Volumetric, which
    /// under the fork's calibrated Lighting (1997, 1997 Sunlit) loses the dusk and dawn skies' colours (T10, T07); docs/deviations.md.
    /// </summary>
    public int Clouds { get; set; } = I76.Formats.Imaging.CloudNoise.Flat;
    /// <summary>The port's own: the mouse orbits the chase view (Mouse Options' Mouse Camera; <see cref="I76.Sim.Views.MouseLook"/>: 0 Off, 1 Slow, 2 Normal, 3 Fast). Normal unless the player chose; a file without the key gets it.</summary>
    public int MouseCamera { get; set; } = I76.Sim.Views.MouseLook.Normal;
    /// <summary>The port's own: fine-grained mouse sensitivity scale (10% to 200% in 10% steps; shell.cfg [port] mouse_sensitivity; 1.0 unless chosen, migrated from mouse_camera when absent).</summary>
    public float MouseSensitivity { get; set; } = I76.Sim.Views.MouseLook.DefaultSensitivity;
    /// <summary>The port's own: Mouse Camera's vertical flipped (shell.cfg [port] mouse_invert_y; off).</summary>
    public bool MouseInvertY { get; set; }
    /// <summary>The port's own: mouse free look in the F1 3D cockpit (shell.cfg [port] mouse_cockpit; off).</summary>
    public bool MouseCockpit { get; set; }
    /// <summary>The port's own: a 3D-projected aiming crosshair in the F2 chase view (shell.cfg [port] chase_crosshair; off).</summary>
    public bool ChaseCrosshair { get; set; }
    /// <summary>The port's own: the modern look draws the cockpit's gunsight ring as vector geometry at the window's resolution (shell.cfg [port] crosshair_drawn; on; false keeps the game's sprite).</summary>
    public bool CrosshairDrawn { get; set; } = true;
    /// <summary>
    /// The port's own: the turrets turn as the 1997 CD build's, 1.5 rad/s times their health ratio, rather than the 1998 build's (GOG's
    /// and the Nitro Pack's) 1.7 times 0.75 + 0.25 of it (Play Options' Turrets; shell.cfg [port] turret_slew, 1997 or 1998, always written;
    /// a file without it takes build-rules.cfg's turret_slew from before the key moved).
    /// Offline only: a network game's is the host's (<see cref="HostTurrets1997"/>).
    /// </summary>
    public bool Turrets1997 { get; set; }
    /// <summary>
    /// The port's own: Play Options' Skip Intro Movies leaves out the start-up's movies (introf01, credf01), and only those (shell.cfg
    /// [port] skip_intro, written only when on; upstream's settings version 13). Off: they play at every start, as the original's.
    /// </summary>
    public bool SkipIntro { get; set; }
    /// <summary>Skip Intro Movies from a file of settings version <paramref name="version"/> and its [port] skip_intro (null when absent): a file from before version 13 has none, so off.</summary>
    public static bool SkipIntroFrom(int version, bool? stored) => version >= 13 && stored == true;
    /// <summary>The port's own: the mouse wheel cycles weapons instead of zooming the external views (shell.cfg [port] wheel_cycle_weapon; off).</summary>
    public bool WheelCycleWeapon { get; set; }
    /// <summary>The port's own: Graphic Detail's Max FPS, a choice of <see cref="I76.Sim.Views.FrameLimit"/> (shell.cfg [port] max_fps in frames a second, 0 none). Unlimited unless the player chose.</summary>
    /// <summary>The port's own: Graphic Detail's Resolution (shell.cfg [port] resolution, "WxH", written only for a window size). Empty: the desktop, as the game starts.</summary>
    public string Resolution { get; set; } = "";
    /// <summary>The port's own: Graphic Detail's Hood Gloss, a <see cref="I76.Sim.Views.PaintFinish"/> level 0 (Matte, the original's) to 100 (Gloss), Satin at 50, 5 by default: the modern look's car paint and cockpit hood (shell.cfg [port] hood_gloss, any integer, written only when not 5, so a file from when Matte was the default and wrote no key starts at 5; a file without it keeps its earlier hood_finish word, matte 0, satin 50, gloss 100, or its older hood_matte = true's Matte).</summary>
    public int HoodGloss { get; set; } = I76.Sim.Views.PaintFinish.Default;
    /// <summary>The port's own: Graphic Detail's Render Scale (index into <see cref="I76.Game.Boot.RenderScale.Percents"/>: 50 to 200 %; shell.cfg [port] render_scale, written only when not 100).</summary>
    public int RenderScale { get; set; } = I76.Game.Boot.RenderScale.Default;
    /// <summary>The port's own, without a row: what the 3D view's buffers may take over 100 % (<see cref="I76.Game.Boot.RenderScale.ParseCap"/>: null by the card's video memory, 0 no cap, else MiB; shell.cfg [port] render_scale_cap, auto, off or MiB, written when not auto).</summary>
    public int? RenderScaleCap { get; set; }
    /// <summary>The port's own, without a row: a frame rate the 3D view's scale is lowered to hold while the graphics card is what keeps the game under it (I76.Game.Boot.FrameTarget; 0, the default, off; shell.cfg [port] target_fps, written when not 0).</summary>
    public int TargetFps { get; set; }
    public int MaxFps { get; set; } = I76.Sim.Views.FrameLimit.Unlimited;
    /// <summary>The port's own: Graphic Detail's VSync (shell.cfg [port] vsync). On, as the window has always run, unless the player chose.</summary>
    public bool VSync { get; set; } = true;
    /// <summary>The port's own: in a mission the hidden mouse cursor cannot leave the window (Mouse Options' Mouse In Window; shell.cfg [port] keep_mouse_in_window; off).</summary>
    public bool KeepMouseInWindow { get; set; }
    /// <summary>The port's own: the modern look's procedural plants (Graphic Detail; 0 Off, 1 Low, 2 High; docs/modern-vegetation.md). Low unless the player chose.</summary>
    public int Vegetation { get; set; } = 1;
    /// <summary>
    /// The port's own: the modern look's ambient occlusion (SSAO; Graphic Detail's Ambient Occlusion, Look page; [port] ambient_occlusion,
    /// written only when on). Off unless the player chose: it was Shadow Detail High's until it had a row, and it is the frame's costliest
    /// feature (docs/perf/costs.md: 29 % of a full-detail frame at 3440x1440, most of it the depth pre-pass drawing every surface's normals).
    /// </summary>
    public bool AmbientOcclusion { get; set; }
    /// <summary>The port's own: the modern look's added aerial haze (Graphic Detail's Haze, AirRows: 0 Off, 1 Light, 2 Southwest; [port] haze, written when not Off).</summary>
    public int Haze { get; set; }
    /// <summary>The port's own: the modern look's glow on lamps, flashes and fire (Graphic Detail's Glow, AirRows: 0 Off, 1 Lamps; [port] glow, written when not Off).</summary>
    public int Glow { get; set; }
    /// <summary>The port's own: the modern look's screen-space reflections, drawn only with Ambient Occlusion On (Graphic Detail's Reflections, AirRows; [port] reflections, written when on).</summary>
    public bool Reflections { get; set; }
    /// <summary>The port's own: Graphic Detail's Smoke Lighting (SmokeLightingRow), the modern look's smoke and dust lit by the sun's colour and direction and the sky's; [port] smoke_lighting, written only when on. Off unless the player chose.</summary>
    public bool SmokeLighting { get; set; }
    /// <summary>The port's own, without a row (the Developer panel): the light the modern look's lamps, flashes and fires throw (ThrownLight); [port] thrown_light="bright" the light as before the key, written only then. Original unless the player chose (the lamps by the scene's darkness, none by day; the flashes as the original's: none on the ground).</summary>
    public bool ThrownLightBright { get; set; }
    /// <summary>The port's own: Graphic Detail's Gun Smoke (GunSmokeRow), the modern look's smoke from firing guns (GunSmoke); [port] gun_smoke off, light or heavy, written when not the default (heavy).</summary>
    public I76.Game.Sim.GunSmoke.Level GunSmoke { get; set; } = I76.Game.Sim.GunSmoke.Default;
    /// <summary>The port's own: Graphic Detail's Road Detail (RoadDetailRow), the modern look's paved roads with a surface of their own near the camera (World/RoadDetail); [port] road_detail, written only when on. Off unless the player chose.</summary>
    public bool RoadDetail { get; set; }
    /// <summary>Road Detail's Strong (RoadDetailRow): with <see cref="RoadDetail"/>, the larger, rougher aggregate; [port] road_detail_strong, written only when on.</summary>
    public bool RoadDetailStrong { get; set; }
    /// <summary>The port's own: Graphic Detail's Heat Shimmer (HeatShimmerRow: 0 Off, 1 Fires, 2 Fires + Road); [port] heat_shimmer, written only when not Off. Off unless the player chose.</summary>
    public int HeatShimmer { get; set; }
    /// <summary>The port's own: Graphic Detail's Shimmer Strength (HeatStrengthRow: 0 Low, 1 Medium, 2 High, 3 Extreme); [port] heat_strength, written only when not Medium. Medium unless the player chose.</summary>
    public int HeatStrength { get; set; } = HeatStrengthRow.Default;
    /// <summary>
    /// The port's own: Graphic Detail's Terrain Shadows (TerrainShadowsRow: 0 Off, 1 On, 2 Fine; World/TerrainShade, the hills' own shadows
    /// baked from the drawn ground); [port] terrain_shadows, always written (off, on, fine). On unless the player chose; a file without the key is On.
    /// </summary>
    public int TerrainShadows { get; set; } = TerrainShadowsRow.On;
    /// <summary>
    /// Graphic Detail's Visibility Range (VisibilityRange): how far the world is drawn (I76.Formats.Imaging.DrawDistance: 0 the original's 600 m clip; 1 to
    /// 20 km; shell.cfg [port] draw_distance). Null while the file has no key: it follows the look, the original's in the 1997 look, 20 km in the modern one.
    /// </summary>
    public int? DrawDistanceChoice { get; set; }
    /// <summary>
    /// The port's own: a network host's custom map this game does not have (docs/multiplayer.md "Custom maps"): 0 asks
    /// (the loading screen's Download / Always / Cancel), 1 downloads it, 2 never does (Play Options' Map Downloads).
    /// </summary>
    public int MapDownloads { get; set; }
    /// <summary>The port's own: a hosted game sends its custom map to players who lack it (the host form's Share Maps; on).</summary>
    public bool ShareMaps { get; set; } = true;
    /// <summary>The port's own: a hosted game lets its players reset their car upright (the host form's Car Reset; on).</summary>
    public bool CarReset { get; set; } = true;
    /// <summary>The port's own: a hosted game keeps every engine on, the ignition key never switching one off (the host form's IGN. LOCK; shell.cfg [port] ignition_stays_on, written only when on).</summary>
    public bool IgnitionStaysOn { get; set; }
    /// <summary>The port's own: a hosted game has the CB radio on (the host form's CB Radio; shell.cfg [port] cb_radio, written only when off).</summary>
    public bool CbRadio { get; set; } = true;
    /// <summary>The port's own: a hosted game's Handicaps rule (the host form's Hcp; shell.cfg [port] handicaps, "manual" or "auto", written only when on; an older file's true is manual).</summary>
    public I76.Sim.Missions.HandicapMode Handicaps { get; set; }
    /// <summary>The port's own: a hosted game allows the chase crosshair (the host form's Chase Crosshair; shell.cfg [port] host_crosshair, written only when on).</summary>
    public bool HostCrosshair { get; set; }
    /// <summary>The port's own: a hosted game's turrets turn as the 1997 CD build's (the host form's Turrets; shell.cfg [port] host_turret_slew = 1997, written only then).</summary>
    public bool HostTurrets1997 { get; set; }
    /// <summary>
    /// The port's own: the host form's Bot Skill is Difficulty (the bots drive at the host's Difficulty Level), not one of melee.cfg's
    /// Easy, Normal or Hard ([port] host_bot_skill_difficulty, written only when on: melee.cfg's bot_skill stays a value upstream reads).
    /// </summary>
    public bool HostBotSkillDifficulty { get; set; }
    /// <summary>The port's own: CB Voice (Play Options; shell.cfg [port] cb_voice, written only when off): push-to-talk voice in network games. Off neither sends nor plays it.</summary>
    public bool CbVoice { get; set; } = true;
    /// <summary>
    /// The port's own: Equip. Tooltips (Play Options; shell.cfg [port] equipment_tips, written only when off): the garage's part lists
    /// say what each part does in the game when the pointer or the pad's focus rests on it. Off shows none; the menus' own tooltips stay.
    /// </summary>
    public bool EquipmentTips { get; set; } = true;
    /// <summary>The port's own: the microphone CB Voice uses (shell.cfg [port] cb_mic; Play Options steps through the sound system's list). Empty is the system default.</summary>
    /// <summary>The CB voice chat's input device: empty is none, the default for anyone who has not chosen (the audio input is never opened); "Default" is the system's.</summary>
    public string CbMic { get; set; } = "";
    public static readonly string[] MapDownloadNames = ["Ask", "Always", "Never"];
    /// <summary>
    /// The port's own: Hidden Weapons &amp; Cars (Play Options; off, the stock game). The complete hidden weapons join CONFIGURE
    /// CHASSIS's pickers and the complete hidden models MAKE / MODEL, and a hosted game allows them (docs/hidden-content.md).
    /// </summary>
    public bool HiddenContent { get; set; }
    /// <summary>The port's own: Unlim. Turrets (Play Options; off, as the original): any number of turrets on a car, each on a roof mount (docs/deviations.md).</summary>
    public bool UnlimTurrets { get; set; }
    /// <summary>The port's own: Check for Updates (Play Options; shell.cfg [port] update_check, written only when off). On: each start asks GitHub, once, whether a newer release exists and says so under the version in the corner.</summary>
    public bool UpdateCheck { get; set; } = true;
    /// <summary>
    /// The port's own: Head Tracking (the Controls sheet; shell.cfg [port] head_track = analog / digital, written only when
    /// not off): opentrack's "UDP over network" or FreeTrack output turns the head in the car (<see cref="I76.Game.HeadLook"/>). Off, as the original.
    /// </summary>
    public I76.Game.HeadTrackMode HeadTrack { get; set; }
    /// <summary>Head tracking's sensitivity: the full look comes at a head turn of reach ÷ sensitivity (the Controls sheet; [port] head_track_sensitivity, written only when not 7, and then with the reach and centre beside it).</summary>
    public float HeadTrackSensitivity { get; set; } = I76.Game.HeadLook.DefaultSensitivity;
    /// <summary>Head Track Reach: degrees of view each side at the full head turn, 80 / 120 / 160 / 180 ([port] head_track_reach, written only when not 180).</summary>
    public int HeadTrackReach { get; set; } = I76.Game.HeadLook.DefaultReach;
    /// <summary>Head Track Centre: the still zone and curve round straight ahead ([port] head_track_centre = off / light / snap / strong, written only when not snap).</summary>
    public I76.Game.HeadTrackCentre HeadTrackCentre { get; set; } = I76.Game.HeadLook.DefaultCentre;
    /// <summary>The UDP port opentrack sends to ([port] head_track_port, written only when not 4242; kept out of the menus).</summary>
    public int HeadTrackPort { get; set; } = I76.Game.HeadLook.DefaultPort;
    /// <summary>The address head tracking listens on ([port] head_track_bind, written only when not 127.0.0.1; 0.0.0.0 takes a tracker on another machine).</summary>
    public string HeadTrackBind { get; set; } = "127.0.0.1";
    /// <summary>Where the poses come from ([port] head_track_source = auto / udp / freetrack, written only when not auto; kept out of the menus): <see cref="I76.Game.HeadTrackSources.Choose"/>.</summary>
    public I76.Game.HeadTrackSource HeadTrackSource { get; set; }
    /// <summary>The tracked x, y, z move the eye up to 10 cm each way ([port] head_track_position, written only when on; off).</summary>
    public bool HeadTrackPosition { get; set; }
    /// <summary>Where opentrack is ([port] opentrack_path: the program, its folder or its .app; empty: the usual places, <see cref="I76.Game.OpenTrack.Find"/>).</summary>
    public string OpenTrackPath { get; set; } = "";
    /// <summary>
    /// The smarter opponents ([port] smart_ai, written only when set; docs/deviations.md "Smarter opponents"): the computer cars'
    /// behaviours the original does not have, as written (names, groups or a number: <see cref="I76.Sim.Missions.SmartAiNames.Parse"/>);
    /// empty, the original's AI. A rule of the simulation: offline the player's, in a network game the host's.
    /// </summary>
    public string SmartAiText { get; set; } = "";
    /// <summary>The bits of <see cref="SmartAiText"/> (unknown words add none).</summary>
    public I76.Sim.Missions.SmartAi SmartAi => I76.Sim.Missions.SmartAiNames.Parse(SmartAiText, out _);

    /// <summary>
    /// Sets the rule as Play Options' Smart A.I. row and the Developer panel's check boxes write it: none leaves the key out, every
    /// behaviour is "all" ("everything" with any_target too, the rule's first form), some are their names (<see cref="I76.Sim.Missions.SmartAiNames.Describe"/>).
    /// </summary>
    public void SetSmartAi(I76.Sim.Missions.SmartAi bits)
    {
        bits &= I76.Sim.Missions.SmartAi.Known;
        SmartAiText = bits == I76.Sim.Missions.SmartAi.None ? "" : bits == I76.Sim.Missions.SmartAi.All ? "all"
            : bits == I76.Sim.Missions.SmartAi.Known ? "everything" : I76.Sim.Missions.SmartAiNames.Describe(bits);
    }

    /// <summary>Play Options' Smart A.I. values: Off (the original's AI), On (every behaviour), Custom (some, set on the Developer panel; a click does not step to it).</summary>
    public static readonly string[] SmartAiRowNames = ["Off", "On" + PortMark, "Custom" + PortMark];

    /// <summary>The Smart A.I. row's value for a rule: 0 Off, 1 On, 2 Custom.</summary>
    public static int SmartAiRowIndex(I76.Sim.Missions.SmartAi bits) =>
        (bits & I76.Sim.Missions.SmartAi.Known) switch { I76.Sim.Missions.SmartAi.None or I76.Sim.Missions.SmartAi.AnyTarget => 0, I76.Sim.Missions.SmartAi.All => 1, _ => 2 };

    /// <summary>The Smart A.I. row's next value from <paramref name="index"/> (Off to On; On and Custom to Off).</summary>
    public static I76.Sim.Missions.SmartAi SmartAiRowNext(int index) => index == 0 ? I76.Sim.Missions.SmartAi.All : I76.Sim.Missions.SmartAi.None;

    /// <summary>Play Options' Solid Cliffs values: Off (the original's) and On.</summary>
    public static readonly string[] SolidCliffsRowNames = ["Off", "On" + PortMark];
    /// <summary>The Controls sheet's Opentrack Auto ([port] opentrack_auto, written only when on): with Head Tracking on, the game's start starts opentrack (in the tray, without the focus) when none runs, and the game closes the one it started when it exits.</summary>
    public bool OpenTrackAuto { get; set; }
    /// <summary>The port's own: Graphic Detail's Log File (user://logs/godot.log; off). Godot reads it at start, so a change shows from the next start (<see cref="I76.Game.Boot.LogFile"/>).</summary>
    public bool LogFile { get; set; }
    /// <summary>The port's own: a bug report's inputs.csv, the last seconds of the player's inputs kept in memory while a mission runs ([port] bug_report_inputs; on, written when off; Boot/BugReport.cs).</summary>
    public bool BugReportInputs { get; set; } = true;
    /// <summary>The play fork's developer switch [port] new_game_plus_unlocked (written only when on; trip_plus_unlocked read too): NEW TRIP offers New Game Plus before the trip is finished (docs/deviations.md "New Game Plus").</summary>
    public bool TripPlusUnlocked { get; set; }
    /// <summary>The port's own: Graphic Detail's Renderer (Auto, Vulkan, D3D12, OpenGL; shell.cfg [port] renderer, written only when not Auto). Godot reads it at start, so a change shows from the next start (<see cref="I76.Game.Boot.StartupSettings"/>).</summary>
    public I76.Game.Boot.RendererChoice Renderer { get; set; }
    /// <summary>A co-op seat is in the mission's own car (the default) rather than the player's pick on the melee forms' car panel.</summary>
    public bool CoopOwnCar { get; set; } = true;
    /// <summary>
    /// The port's own: a hosted co-op game's Extra Enemies (the host form's; Co-op Scaling in docs/deviations.md; shell.cfg [port] coop_scale,
    /// always written, Off as 0, as a fork build from before upstream's default read an absent key as the cap): each enemy car gets a copy
    /// per player past the first, up to this many. Off by default
    /// (upstream's: a co-op game starts as the mission is written); the cap is one more of each enemy per extra player.
    /// </summary>
    public int CoopScale { get; set; }
    /// <summary>The port's own: a hosted co-op game's Damage Taken (the host form's; Co-op Damage in docs/deviations.md; shell.cfg [port] coop_damage, written only when not 1): the players' cars take this times the damage.</summary>
    public float CoopDamage { get; set; } = 1f;
    /// <summary>
    /// The port's own: a hosted co-op game's Rolling Start (docs/deviations.md "Co-op Rolling Start"): a respawn or a joiner beside a
    /// teammate driving along comes in at the teammate's speed. On by default; no row on any form (docs/playing.md "Settings without a
    /// row"): shell.cfg [port] coop_rolling_start, always written (upstream's build reads an absent key as off).
    /// </summary>
    public bool CoopRollingStart { get; set; } = true;
    /// <summary>
    /// The play fork's: a co-op game you host copies the cars the mission is about too, the fork's earlier Co-op Scaling rule
    /// (<see cref="I76.Sim.Missions.CoopSetup.CopyKeyCars"/>; docs/multiplayer.md "Co-op Scaling"). Off by default (upstream's rule: a
    /// key car stays one of a kind, T09's Callisto gets escort cars); no row (docs/playing.md "Settings without a row"): shell.cfg
    /// [port] coop_copy_key_cars, written only when on.
    /// </summary>
    public bool CoopCopyKeyCars { get; set; }
    /// <summary>
    /// The port's own: Play Options' Melee A.I. (shell.cfg [port] melee_ai, written only when not Original): the skill an
    /// Instant Melee's computer cars open at (<see cref="I76.Sim.Missions.MeleeAiSkill"/>: the original's, the Difficulty Level's, easy or hard).
    /// </summary>
    public I76.Sim.Missions.MeleeAiSkill MeleeAi { get; set; }
    /// <summary>The row's values: the original's opening step is the bots' Normal tier (MeleeGame.OriginalOpeningStep).</summary>
    public static readonly string[] MeleeAiNames = ["Normal", "Difficulty" + PortMark, "Easy" + PortMark, "Hard" + PortMark];
    /// <summary>
    /// The port's own, config only (no row): the modern look's weapon effects as a percentage of their drawn size, brightness and
    /// opacity (shell.cfg [port] effects_size, effects_brightness, effects_opacity; 25 to 150, written only when not 100; <see cref="I76.Sim.Views.EffectsLook"/>).
    /// </summary>
    public int EffectsSize { get; set; } = I76.Sim.Views.EffectsLook.Default;
    public int EffectsBrightness { get; set; } = I76.Sim.Views.EffectsLook.Default;
    public int EffectsOpacity { get; set; } = I76.Sim.Views.EffectsLook.Default;
    /// <summary>The port's own, config only (no row): the modern look's scattered plants as a percentage of the Vegetation level's cover (shell.cfg [port] vegetation_density; 10 to 150, written only when not 60; <see cref="I76.Formats.Vegetation.VegetationDensity"/>).</summary>
    public int VegetationDensity { get; set; } = I76.Formats.Vegetation.VegetationDensity.Default;
    /// <summary>The port's own: CONFIGURE CHASSIS as a 3D garage (Graphic Detail's 3D Garage; shell.cfg [port] garage_3d, written only when off). On unless the player turned it off; off is the original's 2D form.</summary>
    public bool Garage3D { get; set; } = true;
    /// <summary>The port's own, without a row: the modern look's effects made while the main menu stands idle, so a mission's start finds them made (MenuWarmup; [port] menu_warmup, written only when on). Off by default: no measurable saving and a 48-69 ms menu frame (docs/perf/loadtime-plan.md).</summary>
    public bool MenuWarmup { get; set; }
    /// <summary>The port's own, without a row: the 3D garage's boombox ([port] garage_radio, written only when on). Off: the menu track goes on through the garage, as through the original's form.</summary>
    public bool GarageRadio { get; set; }
    /// <summary>
    /// The port's own: Play Options' Spliced Voices ([port] spliced_voice, written only when on). Off by default: Roguetrip's spoken radio
    /// lines and briefings, new sentences assembled from the original recordings in the player's own copy of the game, are lettered only,
    /// as when a line's clip is missing. Each player's own (co-op: no wire change); the simulation's timing is the table's either way.
    /// </summary>
    public bool SplicedVoice { get; set; }
    /// <summary>The port's own, without a row: the modern look's ignition plays the engine start-up cut from the INT03 briefing movie (I76.Formats.Audio.MovieClip) in place of the kit's ignition sound ([port] movie_ignition, written only when on). Off by default until listened to.</summary>
    public bool MovieIgnition { get; set; }
    /// <summary>
    /// The port's own (upstream's Load During Briefing): a mission's briefing plays while the mission builds (I76.Game.Boot.BriefingOverlap;
    /// [port] briefing_while_loading, on, written as upstream writes it, <c>false</c>, only when off; the fork's older card_first and
    /// movie_first read as on). Off: the build behind the loading card, then the briefing, as the original's.
    /// </summary>
    public bool BriefingWhileLoading { get; set; } = true;
    /// <summary>
    /// The port's own, without a row: under a briefing played while the mission loads, the rest of the load (the world into the tree,
    /// the look, the cars, the first tick) runs too, a few milliseconds of steps between the movie's frames, so the line under PLEASE
    /// STAND BY goes on to the world's first frames; off, only once the picture stands still, as before ([port] load_under_briefing,
    /// written only when off; Main.BuildBehindCard).
    /// </summary>
    public bool LoadUnderBriefing { get; set; } = true;
    /// <summary>
    /// The port's own: what plays an upscaled .ogv movie ([port] movie_decode, written only when engine): thread, the movie player's
    /// own decoder thread through the native library (native/ogv), ahead of the picture with its sound buffered, as the original
    /// Smacker movies are; engine, the engine's video player (decoding on the main thread), as before. Thread falls back to the
    /// engine's player without the library (I76.Formats.Video.MovieDecode).
    /// </summary>
    public I76.Formats.Video.MovieDecodeMode MovieDecode { get; set; } = I76.Formats.Video.MovieDecode.Default;
    /// <summary>
    /// The port's own, without a row: how long the loading card stays up before a briefing played while the mission loads, the build
    /// going on behind it from the start (I76.Game.Boot.BriefingOverlap.ParseHold; [port] briefing_card_hold, seconds, written only when
    /// not the default; upstream's 0.7).
    /// </summary>
    public double BriefingCardHold { get; set; } = I76.Game.Boot.BriefingOverlap.DefaultCardHold;
    /// <summary>The port's own, without a row: the modern look's scattered plants answer the fighting (World/BrushImpacts.cs; [port] brush_impacts, written only when off).</summary>
    public bool BrushImpacts { get; set; } = true;
    /// <summary>
    /// The port's own, without a row: the knock a car going through a bush makes ([port] bush_knock, written when not h): "off" (none,
    /// as the original, which has no such plants) or a letter of I76.Formats.Vegetation.BrushKnock.Variants, the reviews' A to H.
    /// </summary>
    public string BushKnock { get; set; } = DefaultBushKnock;
    public const string DefaultBushKnock = "h";
    /// <summary>[port] bush_knock's value as read: "off" or a variant's letter, lower case; anything else the default.</summary>
    public static string ParseBushKnock(string? text) =>
        text?.Trim().ToLowerInvariant() is { } t && (t == "off" || I76.Formats.Vegetation.BrushKnock.VariantOf(t) is not null) ? t : DefaultBushKnock;
    /// <summary>
    /// The port's own (Graphic Detail &gt; Effects' Lighting, LightingRow): the modern look's lighting calibrated against the 1997 look's
    /// ([port] lighting_calibration, written only when not on; the earlier look_colour_match key is read when it is absent): each
    /// mission's sky light, exposure and ground and object tints solved so its ground and cars show the 1997 look's light
    /// (I76.Formats.Imaging.LightingCalibration), the frame shown through the 3D card's curve and the sky in its texture's colours.
    /// </summary>
    public bool LightingCalibration { get; set; } = true;

    /// <summary>[port] lighting_calibration=filmic: the calibration solved under the Filmic tonemap, the sky in the modern look's own colours (as before the card's curve).</summary>
    public bool LightingFilmic { get; set; }

    /// <summary>
    /// [port] lighting_calibration=sunlit: as on, with the sun's strength also solved by day so the ground keeps the 1997 look's
    /// contrast (sunlit ground as bright as the 1997 look's, the faces turned from the sun as dim: LightingCalibration.SolveSunlit),
    /// and the palette grade, when on, toward the mission's 16-bit palette (the 3D card's colours: its sky's) instead of the
    /// software renderer's 256 colours. A file of an earlier version reads the word as on.
    /// </summary>
    public bool LightingSunlit { get; set; }

    /// <summary>
    /// The port's own, without a row: the modern look's night as dialled on the Developer panel's Night sliders (I76.Game.World.NightDial):
    /// [port] night_moon, night_road and night_sky scale the moon's light on the ground, the road's share of it and the sky's gain as
    /// solved (1; the moon's and the sky's 1.4 by default, NightDial.MoonDefault), night_chroma and night_warm set how much of the ground's colour the moon's light keeps and how warm it is (1, 1);
    /// each written only when not the default.
    /// </summary>
    public I76.Game.World.NightDial.Dial Night { get; set; } = new();

    /// <summary>The Night keys; <paramref name="value"/> gives a key's text, or null (absent: the default).</summary>
    public void ReadNight(Func<string, string?> value) => Night = new(
        I76.Game.World.NightDial.ParseScale(value("night_moon"), I76.Game.World.NightDial.MoonDefault), I76.Game.World.NightDial.ParseScale(value("night_road")),
        I76.Game.World.NightDial.ParseScale(value("night_sky"), I76.Game.World.NightDial.SkyDefault),
        I76.Game.World.NightDial.ParseMix(value("night_chroma"), I76.Formats.Imaging.LightingCalibration.NightChroma),
        I76.Game.World.NightDial.ParseMix(value("night_warm"), I76.Formats.Imaging.LightingCalibration.NightWarm));

    /// <summary>The Night keys, each only when not the default; <paramref name="set"/> writes a [port] key.</summary>
    public void WriteNight(Action<string, double> set)
    {
        var d = new I76.Game.World.NightDial.Dial();
        if (Night.Moon != d.Moon) set("night_moon", Night.Moon);
        if (Night.Road != d.Road) set("night_road", Night.Road);
        if (Night.Sky != d.Sky) set("night_sky", Night.Sky);
        if (Night.Chroma != d.Chroma) set("night_chroma", Night.Chroma);
        if (Night.Warm != d.Warm) set("night_warm", Night.Warm);
    }

    /// <summary>[port] lighting_calibration's word is "filmic".</summary>
    public static bool LightingFilmicOn(string? word) => string.Equals(word?.Trim(), "filmic", StringComparison.OrdinalIgnoreCase);

    /// <summary>[port] lighting_calibration's word is "sunlit".</summary>
    public static bool LightingSunlitOn(string? word) => string.Equals(word?.Trim(), "sunlit", StringComparison.OrdinalIgnoreCase);

    /// <summary>[port] lighting_calibration's word, or when absent the earlier look_colour_match's: on unless "off".</summary>
    public static bool LightingCalibrationOn(string? word, string? earlier) =>
        !string.Equals((word ?? earlier)?.Trim(), "off", StringComparison.OrdinalIgnoreCase);
    /// <summary>
    /// The port's own: the modern look draws a dim cabin and a driver behind the other cars' windows (a shader's box behind the glass, not
    /// a model). No row (Car Interiors' until round 5): a key, upstream's shell.cfg [port] car_interiors, written only when off (the fork's
    /// own name for it, cabins_behind_glass, still read). Off: the windows are plain reflective glass.
    /// </summary>
    public bool CabinsBehindGlass { get; set; } = true;
    /// <summary>The port's own: the chase view eases back behind the car a few seconds after the mouse or stick last moved (Mouse Options' Camera Return); off, it stays where it was left.</summary>
    public bool CameraReturn { get; set; } = true;
    /// <summary>The port's own: a switch of view and a respawn put the external views' wheel zoom back to the original's framing (Mouse Options' View Zoom Reset; shell.cfg [port] zoom_reset, written only when off). Off: each view keeps its zoom until the mission ends.</summary>
    public bool ZoomReset { get; set; } = true;
    /// <summary>
    /// The port's own: Graphic Detail's Field of View for the main 3D views (index into <see cref="I76.Sim.Views.ViewFov.Across"/>, Monitor
    /// or degrees across the window; shell.cfg [port] fov_window, written only when not Monitor). [port] fov is upstream's key, degrees across
    /// a 4:3 view (90 the original's): written beside it in that meaning (ViewFov.ToFourByThree, the nearest height in the window
    /// now; left out at 90, so a fork build from before fov_window reads Monitor) and read when fov_window is absent
    /// (<see cref="FovFromFile"/>), so a shell.cfg both builds read is not misread by either.
    /// </summary>
    public int FieldOfView { get; set; }

    /// <summary>
    /// The choice for a file's fov keys: fov_window when present; else fov, which a file of the fork's from before fov_window (its
    /// settings steps 12 to 14, <paramref name="forkFov"/>) wrote in the fork's meaning, and anything else in upstream's (degrees
    /// across 4:3: ViewFov.ParseFourByThree, 90 and absent Monitor).
    /// </summary>
    public static int FovFromFile(int? fovWindow, int? fov, bool forkFov) =>
        fovWindow is { } w ? I76.Sim.Views.ViewFov.Parse(w)
        : forkFov ? I76.Sim.Views.ViewFov.Parse(fov)
        : I76.Sim.Views.ViewFov.ParseFourByThree(fov);
    /// <summary>The port's own: Ctrl+T "show all names" in a network or co-op game starts on, as the player left it (shell.cfg [port] net_names, written only when off). The original's table started off.</summary>
    public bool NetNames { get; set; } = true;
    /// <summary>The port's own: the map editor plays the game's soundtrack while you edit (the editor's MUSIC button; shell.cfg [port] editor_music, written only when off).</summary>
    public bool EditorMusic { get; set; } = true;
    /// <summary>
    /// The port's own, without a row (OriginalRecipe, the words): the rear-view mirror's far clip (I76.Game.Sim.OriginalBehavior:
    /// 0 Original, the original's 100 m; 1 Full, the whole view; shell.cfg [port] mirror_range). Null while the file has no key:
    /// it follows the look, Original in the 1997 look and Full in the modern one.
    /// </summary>
    public int? MirrorRangeChoice { get; set; }
    /// <summary>The port's own, Graphic Detail's Side Mirrors row (I76.Game.Sim.SideMirrorRow): the modern look's side-view mirrors: off, left (the driver's door mirror alone), auto (Both: the door mirrors' painted glass where the car has it), or on, set by hand (also two glasses added to a car without) (shell.cfg [port] side_mirrors; written only when not auto).</summary>
    public I76.Game.Sim.SideMirrorMode SideMirrors { get; set; } = I76.Game.Sim.SideMirrorMode.Auto;
    /// <summary>The port's own, Graphic Detail's Mirror Rate row (I76.Game.Sim.MirrorRateRow): how often the modern look's mirrors are drawn, alternate (the default: the rear every second frame, the side mirrors in turn), half (every mirror every second frame) or full (every frame) (shell.cfg [port] mirror_rate; written only when not alternate).</summary>
    public I76.Game.Sim.MirrorRate MirrorRate { get; set; } = I76.Game.Sim.MirrorRate.Alternate;
    /// <summary>The port's own, Graphic Detail's Mirror Haze row (I76.Game.Sim.MirrorHazeRow): the modern look's mirror glass a little milky and soft, 0 off, 1 low (the default), 2 med, 3 high (shell.cfg [port] mirror_haze: off, med, high; written only when not low, so a file from before it takes the default; the first release's slight reads as low, more as high).</summary>
    public int MirrorHaze { get; set; } = I76.Game.Sim.MirrorHazeRow.Default;
    /// <summary>The port's own, Graphic Detail's Radar Sweep row (I76.Game.Sim.RadarSweepRow): 0 stepped, the original's 30 frames (the default), 1 smooth, drawn every frame from a pack's sweep layers (shell.cfg [port] radar_sweep; written only when smooth).</summary>
    public int RadarSweep { get; set; } = I76.Game.Sim.RadarSweepRow.Default;
    /// <summary>The port's own, Graphic Detail's Mirror AA row (I76.Game.Sim.MirrorAaRow): the modern look's mirror renders' anti-aliasing, 0 off (the default, the mirrors as before), 2x, 4x, 8x, SMAA, 2x+SMAA, As View (shell.cfg [port] mirror_aa; written only when not off).</summary>
    public int MirrorAa { get; set; } = I76.Game.Sim.MirrorAaRow.Default;
    /// <summary>The port's own, without a row: the modern look's rear mirror's corners, that many of its art's pixels round (I76.Game.Sim.MirrorRound; 0, the default, the art's own; shell.cfg [port] mirror_round, 0 to 24; written only when not 0).</summary>
    public int MirrorRound { get; set; } = I76.Game.Sim.MirrorRound.DefaultRadius;
    /// <summary>The port's own, without a row: the modern look's door mirrors' glass with its corners rounded by that percent of its shorter side, at most (the moulding's even outer edge rounds them as far as its reach past the housing allows; I76.Game.Sim.GlassRound; 0 the glass's own corners, 50 round ends; shell.cfg [port] side_mirror_round; written only when not the default).</summary>
    public int SideMirrorRound { get; set; } = I76.Game.Sim.GlassRound.DefaultShare;
    /// <summary>The port's own, without a row: the modern look's door mirrors' moulding with its outer edge rounded too, that many of its own widths past the housing's outline (one smooth edge, the band one width all round; GlassRound.EvenShape), the housing's corners outside it cut away (I76.Game.Sim.GlassRound.RimOut; 0, the default, the housing's straight outline, as the 1997 look's; 2 until the heads stayed where the art places them; shell.cfg [port] side_mirror_rim_out; written only when not the default).</summary>
    public int SideMirrorRimOut { get; set; } = I76.Game.Sim.GlassRound.DefaultRimOut;
    /// <summary>The port's own, without a row: the modern look's door mirrors' heads where the original's art places them, as the 1997 look draws them (false, the default), or turned to face the driver (I76.Game.Sim.MirrorAim.HeadTurned; shell.cfg [port] side_mirror_head = art / turned; written only when turned).</summary>
    public bool SideMirrorHeadTurned { get; set; }
    /// <summary>The port's own, without a row: with the heads where the art places them, each door mirror's glass alone turned that many degrees toward the driver inside its housing, the housing unchanged (I76.Game.Sim.MirrorAim.Tilt; shell.cfg [port] side_mirror_tilt_right, 15 by default, and side_mirror_tilt_left, 0; 0 to 45, at most the turn that faces the whole head to the driver; written only when not the default).</summary>
    public int SideMirrorTiltRight { get; set; } = I76.Game.Sim.MirrorAim.DefaultTiltRight;
    public int SideMirrorTiltLeft { get; set; } = I76.Game.Sim.MirrorAim.DefaultTiltLeft;
    /// <summary>The port's own, without a row: the modern look's door mirrors' face (I76.Game.Sim.DoorFace; shell.cfg [port] side_mirror_face): turned, the default, the turned head's glass and rounded ring (side_mirror_head=turned's) on the housing where the art places it (SideMirrorFaceTurned); proud, the glass and its rim a rounded plate of its own as tall as the housing's end and standing out past its sides (SideMirrorFaceProud; the default of sections JK to the turned glass), side_mirror_tilt_right / _left turning it toward the driver; inset, the glass inside the housing's end (both false). Written only when not turned.</summary>
    public bool SideMirrorFaceProud { get; set; }
    public bool SideMirrorFaceTurned { get; set; } = true;
    /// <summary>The port's own, without a row, experimental: the modern look's cockpit trim, a procedural vinyl on the cockpit model's flat grey roof, pillar and door faces (I76.Game.Sim.CockpitTrim; shell.cfg [port] cockpit_trim = off / perforated / charcoal / basket / accent / moulded; off, the default, the original's flat grey; written only when not off). From the next mission.</summary>
    public I76.Game.Sim.CockpitTrim.Style CockpitTrim { get; set; }
    /// <summary>[port] cockpit_trim from a key's text (absent or unknown: off).</summary>
    public void ReadCockpitTrim(Func<string, string?> value) => CockpitTrim = I76.Game.Sim.CockpitTrim.Parse(value("cockpit_trim"));
    /// <summary>[port] cockpit_trim, written only when not off.</summary>
    public void WriteCockpitTrim(Action<string, string> set)
    {
        if (CockpitTrim != I76.Game.Sim.CockpitTrim.Style.Off) set("cockpit_trim", I76.Game.Sim.CockpitTrim.Word(CockpitTrim));
    }
    /// <summary>The port's own, without a row: how far each proud face's rounded sides stand past the least that covers the housing end's corners, percent of its height (I76.Game.Sim.DoorFace.DefaultOverLeft / Right; shell.cfg [port] side_mirror_face_over_left and _right, 0 to 60; written only when not the default).</summary>
    public int SideMirrorFaceOverLeft { get; set; } = I76.Game.Sim.DoorFace.DefaultOverLeft;
    public int SideMirrorFaceOverRight { get; set; } = I76.Game.Sim.DoorFace.DefaultOverRight;
    /// <summary>With the side mirrors on, the one mirror render's field across in degrees, 45 to 135 ([port] mirror_fov, 90; written only when not 90).</summary>
    public int MirrorFov { get; set; } = (int)I76.Game.Sim.MirrorBands.DefaultFov;
    /// <summary>How much of the render outside the rear mirror's band each side mirror shows, percent from the rear's edge outward ([port] side_mirror_share, 100; written only when not 100).</summary>
    public int SideMirrorShare { get; set; } = 100;
    /// <summary>Where the side mirrors sit, degrees from straight ahead, kept inside the window's view ([port] side_mirror_angle, 45; written only when not 45).</summary>
    public int SideMirrorAngle { get; set; } = (int)I76.Game.Sim.MirrorBands.DefaultYaw;
    /// <summary>How far below the rear mirror's row the side mirrors hang, percent of the rear mirror's height ([port] side_mirror_drop, 125; written only when not 125).</summary>
    public int SideMirrorDrop { get; set; } = (int)(I76.Game.Sim.MirrorBands.DefaultDrop * 100);
    /// <summary>How far into the rear mirror's view each side mirror reaches, degrees in from the rear's edge ([port] side_mirror_overlap, 6; written only when not 6).</summary>
    public int SideMirrorOverlap { get; set; } = (int)I76.Game.Sim.MirrorBands.DefaultOverlap;
    /// <summary>How the side mirrors are drawn: a band of the rear mirror's one render, or a camera of their own each ([port] side_mirror_render, own; written only when shared).</summary>
    public I76.Game.Sim.SideMirrorRender SideMirrorRender { get; set; } = I76.Game.Sim.SideMirrorRender.Own;
    /// <summary>The port's own, without a row: the brake lamps, 0 Original (lit only while braking), 1 Held (0.15 s after); null follows the look ([port] brake_lamps).</summary>
    public int? BrakeLampChoice { get; set; }
    /// <summary>The port's own, without a row: a machine gun's round in the modern look, 0 Original (the one-pixel line), 1 Bolts; null follows the look ([port] mg_tracers).</summary>
    public int? MgTracerChoice { get; set; }
    /// <summary>The port's own, without a row: the 3D dash's specials panel in the modern look, 0 Original (the model's mapping, its texels 1.63 times as tall as wide), 1 Square (the art's shape); null follows the look ([port] specials_panel).</summary>
    public int? SpecialsPanelChoice { get; set; }

    /// <summary>
    /// The port's own, without a row: a helicopter's rotor loop, 0 Original (a car engine's voice: held at -32 dB from 400 m, parked at
    /// 600 m), 1 Far (heard overhead, at medium range and faintly out to 2 km; I76.Sim.Sound.HeliHearing); null follows the look
    /// ([port] helicopter_hearing).
    /// </summary>
    public int? HelicopterHearingChoice { get; set; }
    /// <summary>
    /// The port's own, without a row: a destroyed computer car's wreck, 0 Original (out of the collisions when its 10 s wreck timer ends,
    /// though still drawn), 1 Drawn (it goes on stopping the players' cars and rounds for as long as it is drawn; I76.Sim.SimWorld.WrecksStaySolid);
    /// null follows the look ([port] wreck_solid). A rule of the simulation: offline the player's, in a network game the host's.
    /// </summary>
    public int? WreckSolidChoice { get; set; }
    /// <summary>Wrecks stay solid as these settings have it now: the choice, or the look's (Original in the 1997 look, Drawn in the modern one).</summary>
    public bool WrecksStaySolid => I76.Formats.Shell.LookChoice.Resolve(WreckSolidChoice, Look1997) == I76.Formats.Shell.LookChoice.Updated;
    /// <summary>
    /// The port's own, without a row: terrain steeper than 60 degrees is a wall for the player's car (and the other humans' and the
    /// computer cars driving freely) rather than lifting a car that runs into it onto the face ([port] solid_cliffs=on, written only
    /// when on; I76.Sim.SimWorld.SolidCliffs; docs/deviations.md "Solid cliffs"). Off, the original's, in both looks. A rule of the
    /// simulation, taken at each mission start: offline the player's, in a network game the host's.
    /// </summary>
    public bool SolidCliffs { get; set; }
    /// <summary>
    /// The port's own, without a row: the 1997 sky's clouds, 0 Original (a second step a tick with the full mirror up, as the original's, which
    /// drifts them twice as fast then), 1 Steady, the default in both looks ([port] sky_drift, written when original; docs/deviations.md "Sky scroll").
    /// </summary>
    public int SkyDrift { get; set; } = 1;
    /// <summary>The port's own, without a row: the death orbit, 0 Original (8 degrees a tick), 1 Smooth (20 degrees a second) ([port] death_orbit, written when not original).</summary>
    public int DeathOrbit { get; set; }
    /// <summary>The port's own, without a row: the clouds' drift in percent of the earlier rate, 0 to 200 ([port] sky_speed, written when not 50). Drawn only.</summary>
    public int SkySpeed { get; set; } = I76.Sim.Views.PresentationSpeed.Default;
    /// <summary>The port's own, without a row: the death orbit's turn in percent of the earlier rate, 0 to 200 ([port] death_orbit_speed, written when not 25). Drawn only.</summary>
    public int DeathOrbitSpeed { get; set; } = I76.Sim.Views.PresentationSpeed.DefaultOrbit;
    /// <summary>The port's own, without a row: in the 1997 look a change of the keys runs the next sim tick at once instead of waiting for it (TickPacer; [port] early_tick, written when off).</summary>
    public bool EarlyTick { get; set; } = true;
    /// <summary>The port's own, without a row: the player's car (and the cameras on it) drawn at the newest sim tick carried forward by the time since it, not between the last two ticks; both looks, offline (DrawAhead; [port] draw_ahead, written when on).</summary>
    public bool DrawAhead { get; set; }
    /// <summary>The port's own, without a row: the head sway takes a height under 0.005 from its target at once, as the original (HeadSway.SnapSmall; [port] sway_snap, written when on).</summary>
    public bool SwaySnap { get; set; }
    /// <summary>The port's own, without a row: the modern look's paved roads carry the asphalt scan's aggregate near the camera (OriginalBehavior.RoadGrain; [port] road_grain, written when on). Off: the roads as upstream draws them.</summary>
    public bool RoadGrain { get; set; }
    /// <summary>The port's own, without a row: with VSync on, the newest finished frame is shown at each refresh (the mailbox swap) instead of each frame queued for one in turn (FrameLimit.SwapFor; [port] low_latency_present, written when off).</summary>
    public bool LowLatencyPresent { get; set; } = true;
    /// <summary>The port's own, without a row: a 5 ms audio output buffer (next start) and Godot's physics step at 240 a second, so a car's sounds start sooner (StartupSettings.AudioLatency; [port] low_latency_audio, written when off).</summary>
    public bool LowLatencyAudio { get; set; } = true;
    /// <summary>The port's own, without a row: the 1997 look takes Graphic Detail's Anti-Aliasing as the modern one does; off, none, as the 3D card drew it ([port] aa_1997, written when off).</summary>
    public bool Antialias1997 { get; set; } = true;
    /// <summary>The port's own, without a row: with a texture pack, both looks' pictures kept in video memory from the first change of look (F12) to the mission's end, so later changes are a swap (TextureFactory.KeepBothLooks); off, each change sends them again, for a card short of video memory ([port] fast_look_switch, written when off).</summary>
    public bool FastLookSwitch { get; set; } = true;
    /// <summary>The port's own, without a row: the 1997 look's muzzle flash, each gun's one sprite lit again at the shot's place in its tick ([port] even_flash, written when off).</summary>
    public bool EvenFlash { get; set; } = true;
    /// <summary>The port's own, without a row: the modern look's lamps warm up and cool down as 1976's incandescent bulbs did instead of switching in one frame (LampRamp; [port] lamp_ramp, written when off).</summary>
    public bool LampRamp { get; set; } = true;
    /// <summary>The port's own, without a row: the modern look's lamp lens glows and glares in percent (LampHalo.Factor; [port] lamp_halo, 65, written when not the default).</summary>
    public int LampHalo { get; set; } = I76.Game.Sim.LampHalo.Default;
    /// <summary>The port's own, without a row: the modern look's dash lamps behind the speedometer's and tachometer's needles at night, in percent: 100 as light as by day (DashLight; [port] dash_light, 100, written when not the default).</summary>
    public int DashLight { get; set; } = I76.Game.Sim.DashLight.Default;

    /// <summary>[port] dash_light; <paramref name="value"/> gives the key's text, or null (absent: the default).</summary>
    public void ReadDashLight(Func<string, string?> value) => DashLight = I76.Game.Sim.DashLight.Parse(value("dash_light"));

    /// <summary>[port] dash_light, only when not the default; <paramref name="set"/> writes a [port] key.</summary>
    public void WriteDashLight(Action<string, int> set)
    {
        if (DashLight != I76.Game.Sim.DashLight.Default) set("dash_light", DashLight);
    }

    /// <summary>The port's own, without a row: the modern look's night-lit scenery, its lights and lit faces, in percent (StationLight; [port] night_station_light, 100, written when not the default).</summary>
    public int NightStationLight { get; set; } = I76.Game.World.StationLight.Default;
    /// <summary>The port's own, without a row: how far down the road the modern look's headlamps reach, in percent (HeadlampThrow; [port] headlamp_throw, 100, written when not the default; 75 the throw before the key).</summary>
    public int HeadlampThrow { get; set; } = I76.Game.Sim.HeadlampThrow.Default;

    /// <summary>[port] headlamp_throw; <paramref name="value"/> gives the key's text, or null (absent: the default).</summary>
    public void ReadHeadlampThrow(Func<string, string?> value) => HeadlampThrow = I76.Game.Sim.HeadlampThrow.Parse(value("headlamp_throw"));

    /// <summary>[port] headlamp_throw, only when not the default; <paramref name="set"/> writes a [port] key.</summary>
    public void WriteHeadlampThrow(Action<string, int> set)
    {
        if (HeadlampThrow != I76.Game.Sim.HeadlampThrow.Default) set("headlamp_throw", HeadlampThrow);
    }

    /// <summary>The port's own, without a row: how far the modern look's muzzle light reaches round a firing gun, in percent: 100 the road, the ground and the cars about it at night, 0 the light before the key, on the firing car alone (MuzzleReach; [port] muzzle_reach, 100, written when not the default).</summary>
    public int MuzzleReach { get; set; } = I76.Game.Sim.MuzzleReach.Default;

    /// <summary>[port] muzzle_reach; <paramref name="value"/> gives the key's text, or null (absent: the default).</summary>
    public void ReadMuzzleReach(Func<string, string?> value) => MuzzleReach = I76.Game.Sim.MuzzleReach.Parse(value("muzzle_reach"));

    /// <summary>[port] muzzle_reach, only when not the default; <paramref name="set"/> writes a [port] key.</summary>
    public void WriteMuzzleReach(Action<string, int> set)
    {
        if (MuzzleReach != I76.Game.Sim.MuzzleReach.Default) set("muzzle_reach", MuzzleReach);
    }

    /// <summary>
    /// The port's own: Graphic Detail's Smoke Linger (SmokeLingerRow), how many seconds the modern look's smoke hangs in the air, every kind
    /// of smoke's life taken from it (SmokeLinger; [port] smoke_hang, 300 = 5 min, written when not the default). A file without it carries
    /// the keys it replaced forward (SmokeLinger.FromOld: smoke_linger, smoke_haze and smoke_fade, then dropped at a save: Migrated).
    /// </summary>
    public int SmokeSeconds { get; set; } = I76.Game.Sim.SmokeLinger.Default;

    /// <summary>[port] smoke_hang, else the keys it replaced; <paramref name="value"/> gives a key's text, or null (absent).</summary>
    public void ReadSmokeLinger(Func<string, string?> value) =>
        SmokeSeconds = I76.Game.Sim.SmokeLinger.Parse(value("smoke_hang")) ?? I76.Game.Sim.SmokeLinger.FromOld(value("smoke_linger"), value("smoke_haze"), value("smoke_fade"));

    /// <summary>[port] smoke_hang, only when not the default; <paramref name="set"/> writes a [port] key.</summary>
    public void WriteSmokeLinger(Action<string, int> set)
    {
        if (SmokeSeconds != I76.Game.Sim.SmokeLinger.Default) set("smoke_hang", SmokeSeconds);
    }

    /// <summary>The port's own (Graphic Detail's Own Smoke, OwnSmokeRow): where the player's own damage smoke starts in the modern look's cockpit view (I76.Game.Sim.OwnSmoke; [port] own_smoke, written when engine): false, any, the engine bay whatever is damaged; true, engine, behind the car unless the engine is damaged.</summary>
    public bool OwnSmokeEngine { get; set; }

    /// <summary>The port's own, without a row: the haze's fresh smoke (SmokeStart; [port] smoke_start_dark, smoke_start_density, smoke_start_width, each written when not the default; the haze's time is smoke_hang's).</summary>
    public int SmokeStartDark { get; set; } = I76.Game.Sim.SmokeStart.DefaultDark;
    public int SmokeStartDensity { get; set; } = I76.Game.Sim.SmokeStart.DefaultDensity;
    public int SmokeStartWidth { get; set; } = I76.Game.Sim.SmokeStart.DefaultWidth;

    /// <summary>The three SmokeStart keys; <paramref name="value"/> gives a key's text, or null (absent: the default).</summary>
    public void ReadSmokeStart(Func<string, string?> value)
    {
        SmokeStartDark = I76.Game.Sim.SmokeStart.ParseDark(value("smoke_start_dark"));
        SmokeStartDensity = I76.Game.Sim.SmokeStart.ParseDensity(value("smoke_start_density"));
        SmokeStartWidth = I76.Game.Sim.SmokeStart.ParseWidth(value("smoke_start_width"));
    }

    /// <summary>The three SmokeStart keys, each only when not the default.</summary>
    public void WriteSmokeStart(Action<string, int> set)
    {
        if (SmokeStartDark != I76.Game.Sim.SmokeStart.DefaultDark) set("smoke_start_dark", SmokeStartDark);
        if (SmokeStartDensity != I76.Game.Sim.SmokeStart.DefaultDensity) set("smoke_start_density", SmokeStartDensity);
        if (SmokeStartWidth != I76.Game.Sim.SmokeStart.DefaultWidth) set("smoke_start_width", SmokeStartWidth);
    }

    /// <summary>The SmokeStart keys into the drawing (OriginalBehavior.Apply and the Developer panel).</summary>
    public void ApplySmokeStart()
    {
        I76.Game.Sim.SmokeStart.DarkPercent = SmokeStartDark;
        I76.Game.Sim.SmokeStart.DensityPercent = SmokeStartDensity;
        I76.Game.Sim.SmokeStart.WidthPercent = SmokeStartWidth;
    }
    /// <summary>The port's own, without a row: mission music, 0 Original (on through track 14, then 2 again), 1 All (on through the disc's last) ([port] music_tracks, written when not original).</summary>
    public int MusicTracks { get; set; }
    /// <summary>The port's own: Play Options' Unlim. Ordnance, live rounds per ordnance kind, 0 Original (160, 40 online for the droppers), 1 Unlimited; offline only ([port] ordnance_limit, written when not original).</summary>
    public int OrdnanceLimit { get; set; }

    /// <summary>The port's own, kept out of the menus: [port] seed fixes every mission's rand seed, as --seed does (absent: the clock's, as the original).</summary>
    public uint? Seed { get; set; }
    /// <summary>The port's own, kept out of the menus: [port] telemetry, the telemetry feed's targets as I76_TELEMETRY_UDP takes them, and [port] telemetry_format (docs/dev-hooks.md). Absent: no feed.</summary>
    public string? Telemetry { get; set; }
    public string? TelemetryFormat { get; set; }

    /// <summary>The music level as a volume: off below 2, else −8 dB at 8 and 2 dB a step either side.</summary>
    public float MusicDb => Audio[0] < 2 ? -80f : -8f + (Audio[0] - 8) * 2f;

    /// <summary>
    /// The Play Options the simulation reads, onto a mission's combat: Unlim. Ammo (0x04), Unlim. Armor (0x08) and
    /// Unlim. Chas. Rein. (0x10), and the difficulty, the factor on the player's own rounds and flame. Ammo and the
    /// difficulty stay out of a network game, as the original keeps them (a network game plays Champion's ×1).
    /// The mission runs it at its start, on resuming from the pad and over a restored checkpoint's copies.
    /// </summary>
    public void ApplyTo(I76.Sim.Weapons.Combat c)
    {
        c.UnlimitedAmmo = (PlayOptions & 4) != 0 && !c.NetSession;
        if (c.Damage is I76.Sim.Damage.DamageModel dm)
        {
            dm.UnlimitedArmour = (PlayOptions & 8) != 0;
            dm.UnlimitedChassis = (PlayOptions & 0x10) != 0;
        }
        c.Difficulty = c.NetworkGame ? 1 : Math.Clamp(Difficulty, 0, 2);
        // Turrets: a network game's is the host's (the server's build, a client's join accept)
        if (!c.NetSession && !c.RemoteSim) c.TurretSlew1997 = Turrets1997;
    }

    /// <summary>
    /// A file from before version 14, when Terrain Detail started Low: a byte still at that earlier default is not a choice, so it
    /// moves to the new default (High). Shadow Detail is never moved: Low is its default again (version 14 raised it to High, which
    /// a version 14 file cannot tell from a choice, so its High is kept), and any other value is the player's.
    /// </summary>
    public static void RaiseOldDetailDefaults(byte[] g, int version)
    {
        if (version >= 14) return;
        if (g[0x2] == 0) g[0x2] = DefaultGraphics[0x2];
    }

    /// <summary>
    /// The [shell] version of upstream's steps: 1 to 11 are the same in both builds, and upstream's 12 writes Auto Reverse either
    /// way (<see cref="AutoReverseFrom"/>: off when the key is missing). The fork's own steps (12: the
    /// Far 0.11.0 wrote on every save is no choice; 13: the sky's drift Steady, Rumble folded into Force Feedback; 14: Terrain Detail
    /// High) are counted under [port] fork_version (<see cref="ForkVersion"/>), so they do not clash with upstream's 12 and 13 (13: Skip
    /// Intro Movies, <see cref="SkipIntroFrom"/>).
    /// </summary>
    public const int Version = 13;
    /// <summary>Upstream's [shell] version when the fork's steps moved to fork_version: a file without fork_version and a [shell] version above it is the fork's (12 to 14 written there).</summary>
    public const int VersionAtForkKey = 12;
    /// <summary>Upstream's last step the fork's own steps (numbered on from it) were counted after: a file of upstream's has had these and none of the fork's.</summary>
    public const int ForkStepsAfter = 11;
    /// <summary>The [port] fork_version <see cref="Save"/> writes: the fork's steps, numbered on from upstream's.</summary>
    public const int ForkVersion = 14;

    /// <summary>
    /// The steps a file has had, for <see cref="Load"/>: [port] fork_version when present; else a [shell] version above upstream's
    /// (the fork wrote 12 to 14 there before the key); else the file's [shell] version (upstream's own, or an older one of ours),
    /// whose steps after it are still due: upstream's 12 is not the fork's, so a file of upstream's 12 has had the fork's steps
    /// up to <see cref="ForkStepsAfter"/>. Engine-free, for the tests.
    /// </summary>
    public static int StepsDone(int shellVersion, int? forkVersion) => forkVersion ?? (shellVersion > VersionAtForkKey ? shellVersion : Math.Min(shellVersion, ForkStepsAfter));

    /// <summary>Whether the file's [port] fov is the fork's (degrees across the window): a file of the fork's from before fov_window, which wrote [shell] version 12 to 14 and no fork_version (12 is now upstream's: read as upstream's).</summary>
    public static bool ForkFovKey(int shellVersion, int? forkVersion) => forkVersion is null && shellVersion > VersionAtForkKey;

    /// <summary>
    /// A file's graphics block onto <paramref name="into"/> (a fresh block's defaults), with the steps for its version; a block that is not
    /// 16 bytes leaves the defaults. Engine-free, for the tests: <see cref="Load"/>'s reading of [shell] graphics.
    /// </summary>
    public static void ReadGraphics(byte[] into, byte[] file, int version)
    {
        if (file.Length == 16) Array.Copy(file, into, 16);
        // files from before the mirror and the external instruments did anything carry the shipped Low / Off: the port's defaults instead
        if (version < 2) { into[0xd] = DefaultGraphics[0xd]; into[0xe] = DefaultGraphics[0xe]; }
        // and from before +0x8 was the anti-aliasing: the shipped byte is not a choice, so the default (2x)
        if (version < 3) into[0x8] = DefaultGraphics[0x8];
        RaiseOldDetailDefaults(into, version);
    }

    // the start-up log says once that the texture rows took the packs installed since the file was saved (Load runs often)
    private static bool _newPacksSaid;

    /// <summary>
    /// I76_SETTINGS="section.key=value,...": those keys over the file's for the run, and the file never written (a capture's settings
    /// on a shared scratch user folder: the owner's look without their file). A value reads as a bool, a whole number, a number, else text.
    /// </summary>
    public static readonly IReadOnlyList<(string Section, string Key, object Value)> Overrides = ParseOverrides(System.Environment.GetEnvironmentVariable("I76_SETTINGS"));

    /// <summary>I76_SETTINGS's text as keys and values (see <see cref="Overrides"/>); entries without a section, a key or a value are passed over.</summary>
    public static List<(string Section, string Key, object Value)> ParseOverrides(string? text)
    {
        var list = new List<(string, string, object)>();
        foreach (var e in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (e.Split('=', 2) is not [var sk, var v] || sk.Split('.', 2) is not [var sec, var key] || sec.Length == 0 || key.Length == 0) continue;
            v = v.Trim().Trim('"');
            object value = bool.TryParse(v, out bool b) ? b
                : long.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long n) ? n
                : double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? d
                : v;
            list.Add((sec.Trim(), key.Trim(), value));
        }
        return list;
    }

    private static bool _overridesSaid;

    public static ShellSettings Load()
    {
        // the HD textures' first-start choice (by the user folder and the adapter: HdTextures.FirstStart), a fresh block's and the rows' Reset's
        HdDefault = I76.Game.Assets.HdTextures.FirstStart;
        var cfg = new ConfigFile();
        bool found = cfg.Load(Path) == Error.Ok;
        if (Overrides.Count > 0)
        {
            // over a file as this build writes it when there is none (no migration steps run on it)
            if (!found) { cfg.SetValue("shell", "version", WrittenVersion); cfg.SetValue("port", "fork_version", ForkVersion); }
            foreach (var (sec, key, value) in Overrides)
                cfg.SetValue(sec, key, value switch { bool b => b, long n => n, double d => d, _ => Variant.From(value.ToString() ?? "") });
            if (!_overridesSaid) { _overridesSaid = true; GD.Print($"settings: I76_SETTINGS over {(found ? "the file" : "no file")}: {string.Join(", ", Overrides.Select(o => $"{o.Section}.{o.Key}={o.Value}"))} (the file is not written)"); }
            found = true;
        }
        if (!found)
        {
            // a first start: the fresh block's textures (4x where the 4x fits; the cars' and the dash's 8x where the dash's fits)
            var fresh = new ShellSettings { Turrets1997 = BuildRules.OldTurrets1997(BuildRules.ReadText()) ?? false };
            I76.Game.Assets.HdTextures.WorldSize = fresh.WorldTextures;
            I76.Game.Assets.HdTextures.CarSize = fresh.CarTextures;
            return fresh;
        }
        var s = Read(SettingsFile.From(cfg), BuildRules.ReadText(), I76.Game.Assets.HdTextures.PacksFound);
        HdAssets.Enabled = s.HdMenuArt;
        WideMenus.Enabled = s.MenuWide;
        I76.Game.Assets.HiFiAudio.Enabled = s.HiFiAudio;
        I76.Game.Assets.RemixVoiceBank.Enabled = s.SplicedVoice;
        I76.Game.Sim.SimDriver.AssistedSteering = s.AssistedSteering;
        I76.Game.Assets.HdTextures.WorldSize = s.WorldTextures;
        I76.Game.Assets.HdTextures.CarSize = s.CarTextures;
        return s;
    }

    /// <summary>
    /// The settings a file holds, with the steps for its version; <paramref name="buildRules"/> is build-rules.cfg's text, whose
    /// turret_slew from before the key moved to shell.cfg is taken while the file has none; <paramref name="packs"/> the texture packs
    /// found now (HdTextures.PacksFound; null, none). Engine-free (no globals set, nothing logged without packs), for the tests:
    /// <see cref="Load"/>'s reading.
    /// </summary>
    public static ShellSettings Read(SettingsFile c, string? buildRules = null, (int[] Sizes, bool Plain)? packs = null)
    {
        var s = new ShellSettings();
        int shellVersion = (int)c.GetValue("shell", "version", 1);
        int? forkVersion = c.HasSectionKey("port", "fork_version") ? (int)c.GetValue("port", "fork_version") : null;
        int version = StepsDone(shellVersion, forkVersion);
        ReadGraphics(s.Graphics, (byte[])c.GetValue("shell", "graphics", s.Graphics), version);
        // no version step: the bytes keep their meaning, the port's choices over them are keys (absent: none)
        s.Smaa = AntiAliasingRow.FromFile(c.HasSectionKey("port", "screen_aa") ? c.GetValue("port", "screen_aa").ToString() : null);
        s.ShadowUltra = ShadowDetailRow.FromFile(c.HasSectionKey("port", "shadow_detail") ? c.GetValue("port", "shadow_detail").ToString() : null);
        var a = (byte[])c.GetValue("shell", "audio", s.Audio);
        if (a.Length == 4) Array.Copy(a, s.Audio, 4);
        (int, int)? Read(string section) => c.HasSectionKey(section, "play") || c.HasSectionKey(section, "difficulty")
            ? ((int)c.GetValue(section, "play", 0), (int)c.GetValue(section, "difficulty", 0)) : null;
        (s.PlayOptions, s.Difficulty) = I76.Formats.Shell.PlayProfile.Resolve(Nitro, Nitro ? Read("nitro") : Read("shell"), Read("shell"));
        s.ModernPhysics = (bool)c.GetValue("port", "modern_physics", false);
        // version 4 added the HD menu art switch: older files have none, so it is on
        s.HdMenuArt = HdAssets.FromFile(c.HasSectionKey("port", "hd_menu_art") ? (bool)c.GetValue("port", "hd_menu_art") : null, version);
        // no version step: Menu Width is Wide unless the file says 4:3
        s.MenuWide = MenuWidthRow.FromFile(c.HasSectionKey("port", "menu_width") ? c.GetValue("port", "menu_width").ToString() : null);
        // no version step: world_textures and car_textures when the file has them; a file from before them has hd_textures (absent, the
        // menu art's switch, which turned the textures off too before they had a row), the dash's and the cars' sizes or the older
        // single hd_texture_size, read as HdTextures.FromFile says; a saved size is kept, whatever the first start would pick
        string? Word(string key) => c.HasSectionKey("port", key) ? c.GetValue("port", key).ToString() : null;
        int? Size(string key) => c.HasSectionKey("port", key) ? (int)c.GetValue("port", key) : null;
        (s.WorldTextures, s.CarTextures) = I76.Game.Assets.HdTextures.FromFile(Word("world_textures"), Word("car_textures"),
            c.HasSectionKey("port", "hd_textures") ? (bool)c.GetValue("port", "hd_textures") : null, s.HdMenuArt,
            Size("hd_dash_size"), Size("hd_car_size"), Size("hd_texture_size"), HdDefault);
        // no version step: [port] texture_packs names the packs there were at the save. A row at 1997 saved with no pack there had
        // nothing else to choose: with a pack installed since, it takes the first start's choice (HdTextures.WithNewPacks)
        var stored = (s.WorldTextures, s.CarTextures);
        var (sizesNow, plainNow) = packs ?? ([], false);
        (s.WorldTextures, s.CarTextures) = I76.Game.Assets.HdTextures.WithNewPacks(stored, I76.Game.Assets.HdTextures.ParsePacks(Word("texture_packs")),
            sizesNow, sizesNow.Length > 0 || plainNow, HdDefault);
        if (packs is not null && (s.WorldTextures, s.CarTextures) != stored && !_newPacksSaid && (_newPacksSaid = true))
            GD.Print($"HD textures: the settings were saved with {Word("texture_packs") ?? "no texture pack (or before the packs were noted)"}; now world {I76.Game.Assets.HdTextures.Word(s.WorldTextures)}, cars and dash {I76.Game.Assets.HdTextures.Word(s.CarTextures)} (was {I76.Game.Assets.HdTextures.Word(stored.Item1)}, {I76.Game.Assets.HdTextures.Word(stored.Item2)})");
        // version 5 added Auto Reverse (written only when on; from version 12 either way): AutoReverseFrom, off when the key is missing
        s.AutoReverse = AutoReverseFrom(c.HasSectionKey("port", "auto_reverse") ? (bool)c.GetValue("port", "auto_reverse") : null);
        // upstream's version 13 added Skip Intro Movies: older files have none, so it is off and the intro plays, as before (by the
        // [shell] version, upstream's steps: a fork file's is WrittenVersion, past 13)
        s.SkipIntro = SkipIntroFrom(shellVersion, c.HasSectionKey("port", "skip_intro") ? (bool)c.GetValue("port", "skip_intro") : null);
        // version 6 added the look: older files have none, so it is off
        s.Look1997 = version >= 6 && (bool)c.GetValue("port", "look_1997", false);
        // version 7 added Force Feedback: older files have none, so it is on
        s.ForceFeedback = version < 7 || (bool)c.GetValue("port", "force_feedback", true);
        // no version step: absent, the pad at full strength on the first device, as before the keys
        s.ForceFeedbackWheel = (bool)c.GetValue("port", "ffb_wheel", false);
        s.FfbStrength = Math.Clamp((int)c.GetValue("port", "ffb_strength", 100), 0, 100);
        s.FfbDevice = (string)c.GetValue("port", "ffb_device", "");
        // no version step: absent, the game's own effects at full strength. Before version 13 a Rumble row of its own could be Off with
        // Force Feedback on: that is Force Feedback Off now, unless the wheel was chosen (the pad was silent under a wheel anyway)
        s.RumbleMode = Enum.TryParse<I76.Formats.Input.RumbleMode>((string)c.GetValue("port", "rumble", "original"), true, out var rm) ? rm : I76.Formats.Input.RumbleMode.Original;
        if (s.RumbleMode == I76.Formats.Input.RumbleMode.Off) { s.RumbleMode = I76.Formats.Input.RumbleMode.Original; if (!s.ForceFeedbackWheel) s.ForceFeedback = false; }
        s.RumbleStrength = I76.Formats.Input.RumbleStrength.Clamp((int)c.GetValue("port", "rumble_strength", I76.Formats.Input.RumbleStrength.Default));
        // no version step: absent, Stereo. A build before the Output row had [port] tactile = lfe for the LFE path: that is 5.1 now;
        // 2.1, the stereo mix, is Stereo with the level above 0
        string? output = c.HasSectionKey("port", "output") ? c.GetValue("port", "output", "").ToString()
            : string.Equals(c.GetValue("port", "tactile", "off").ToString(), "lfe", StringComparison.OrdinalIgnoreCase) ? "5.1" : null;
        s.Output = I76.Formats.Input.AudioOutputs.Parse(output);
        // absent, 0 (none); before that default an absent level was 100, which a file that chose 2.1, 5.1 or 7.1 keeps
        s.LfeLevel = I76.Formats.Input.AudioOutputs.ClampLevel((int)c.GetValue("port", "lfe_level",
            I76.Formats.Input.AudioOutputs.HadShaker(output) ? I76.Formats.Input.AudioOutputs.OldDefaultLevel : I76.Formats.Input.AudioOutputs.DefaultLevel));
        // no version step: absent, 100 (each source as made)
        s.LfeSources = [.. I76.Formats.Input.TactileSources.Keys.Select((k, i) => I76.Formats.Input.TactileSources.Clamp((int)c.GetValue("port", k, I76.Formats.Input.TactileSources.DefaultOf(i))))];
        s.TactileEq = c.GetValue("port", "tactile_eq", "").ToString();
        // no version step: absent, the defaults (the game's sounds and the movies set to sit together)
        s.GameEq = c.GetValue("port", "game_eq", "").ToString();
        s.MovieEq = c.GetValue("port", "movie_eq", "").ToString();
        s.Crossover = I76.Formats.Input.AudioOutputs.ClampCrossover((float)c.GetValue("port", "crossover", I76.Formats.Input.AudioOutputs.DefaultCrossover));
        // version 8 added the simulation rate: older files have none, so it is the default (20)
        s.SimRate = version < 8 ? I76.Sim.Session.SimRate.Default.Label : I76.Sim.Session.SimRate.FromLabel((int)c.GetValue("port", "sim_rate", I76.Sim.Session.SimRate.Default.Label)).Label;
        // the warning flag has no version: an older file has none, so the warning is still due
        s.SimRateWarned = (bool)c.GetValue("port", "sim_rate_warned", false);
        // version 9 added Checkpoints: older files have none, so it is off
        s.Checkpoints = version >= 9 && (bool)c.GetValue("port", "checkpoints", false);
        // version 10 added Vegetation: older files have none, so it is Low (the default)
        // as 0.2.0 left it, so they are Off (High, chosen, stays)
        s.Vegetation = version < 10 ? 1 : Math.Clamp((int)c.GetValue("port", "vegetation", 1), 0, 2);
        s.Dash3D = (bool)c.GetValue("port", "dash_3d", true);
        // no version step: absent, off (Shadow Detail High turned SSAO on before the row; the row's default is off)
        s.AmbientOcclusion = (bool)c.GetValue("port", "ambient_occlusion", false);
        // no version step: a file without the key is On (the default; Off is written, so a player who turned it off stays off; an unreleased build's terrain_shading is dropped)
        s.TerrainShadows = c.HasSectionKey("port", "terrain_shadows") ? TerrainShadowsRow.FromFile(c.GetValue("port", "terrain_shadows").ToString()) : TerrainShadowsRow.On;
        // no version step: absent, off (the rows came after the keys they would read)
        s.Haze = AirRows.ClampHaze((int)c.GetValue("port", "haze", 0));
        s.Glow = AirRows.ClampGlow((int)c.GetValue("port", "glow", 0));
        s.Reflections = (bool)c.GetValue("port", "reflections", false);
        // no version step: a file without these keys has them off, as they were before they existed
        s.SmokeLighting = (bool)c.GetValue("port", "smoke_lighting", false);
        s.ThrownLightBright = c.GetValue("port", "thrown_light", "").ToString() == "bright";
        s.GunSmoke = I76.Game.Sim.GunSmoke.Parse(c.GetValue("port", "gun_smoke", "").ToString(), null) ?? I76.Game.Sim.GunSmoke.Default;
        s.RoadDetail = (bool)c.GetValue("port", "road_detail", false);
        // (the key asked about whatever road_detail says: a save keeps only keys a build does not ask about, SaveFile)
        s.RoadDetailStrong = (bool)c.GetValue("port", "road_detail_strong", false) && s.RoadDetail;
        s.HeatShimmer = HeatShimmerRow.FromFile(c.HasSectionKey("port", "heat_shimmer") ? c.GetValue("port", "heat_shimmer").ToString() : null);
        // no version step: a file without the key (before the row) has Medium, the strength it had
        s.HeatStrength = HeatStrengthRow.FromFile(c.HasSectionKey("port", "heat_strength") ? c.GetValue("port", "heat_strength").ToString() : null);
        // a file without the key has no choice, and the look's default applies; version 12 drops the Far 0.11.0 wrote on every save
        s.DrawDistanceChoice = I76.Formats.Imaging.DrawDistance.FromFile(c.HasSectionKey("port", "draw_distance") ? (int)c.GetValue("port", "draw_distance") : null, version);
        // [port] map_edge (Hide Map Edge Cliffs, withdrawn: docs/deviations.md) is no longer read, as any key this version does not know; Save drops it
        // no version step: a file without these keys has them off, which is what they were before they existed
        s.SoftwareRenderer = (bool)c.GetValue("port", "software_renderer", false);
        s.PaletteGrade = (bool)c.GetValue("port", "palette_grade", false);
        s.CrashBlur = I76.Sim.Views.CrashBlurMode.Parse((string)c.GetValue("port", "crash_blur", "on"));
        // no version step: a file without the key has it on, the default
        s.MotionBlur = I76.Sim.Views.MotionBlurRules.From(c.HasSectionKey("port", "motion_blur") ? (bool)c.GetValue("port", "motion_blur") : null);
        // no version step: a file without the key gets the fork's default, Flat, written at the next save (a word there that is not
        // flat reads as Volumetric, CloudNoise.Parse)
        s.Clouds = c.HasSectionKey("port", "clouds") ? I76.Formats.Imaging.CloudNoise.Parse((string)c.GetValue("port", "clouds")) : I76.Formats.Imaging.CloudNoise.Flat;
        // no version step: absent, the mouse camera is on at Normal, and mouse_sensitivity migrates from mouse_camera
        s.MouseCamera = Math.Clamp((int)c.GetValue("port", "mouse_camera", I76.Sim.Views.MouseLook.Normal), 0, I76.Sim.Views.MouseLook.Names.Length - 1);
        s.MouseSensitivity = c.HasSectionKey("port", "mouse_sensitivity")
            ? I76.Sim.Views.MouseLook.ClampSensitivity((float)c.GetValue("port", "mouse_sensitivity", I76.Sim.Views.MouseLook.DefaultSensitivity))
            : I76.Sim.Views.MouseLook.SensitivityFromLevel(s.MouseCamera);
        s.MouseInvertY = (bool)c.GetValue("port", "mouse_invert_y", false);
        s.MouseCockpit = (bool)c.GetValue("port", "mouse_cockpit", false);
        s.ChaseCrosshair = (bool)c.GetValue("port", "chase_crosshair", false);
        s.CrosshairDrawn = (bool)c.GetValue("port", "crosshair_drawn", true);
        s.WheelCycleWeapon = (bool)c.GetValue("port", "wheel_cycle_weapon", false);
        // no version step: absent (a new player, or a file from before the key), on; the branch-era keyboard_steering key's "original" is off
        s.AssistedSteering = c.HasSectionKey("port", "assisted_steering")
            ? (bool)c.GetValue("port", "assisted_steering", true)
            : I76.Sim.Session.KeyStick.AssistedFromKeyboardSteering(c.GetValue("port", "keyboard_steering", "").ToString());
        // no version step: absent, no cap and vsync on, as before the keys
        // no version step: absent, the desktop
        s.Resolution = I76.Game.Boot.WindowSizes.Parse((string)c.GetValue("port", "resolution", "")) is { } rs ? I76.Game.Boot.WindowSizes.Format(rs.W, rs.H) : "";
        // no version step: hood_gloss, else the earlier hood_finish's word, else the older hood_matte (each read only, as look_colour_match)
        s.HoodGloss = I76.Sim.Views.PaintFinish.Parse(c.HasSectionKey("port", "hood_gloss") ? c.GetValue("port", "hood_gloss").ToString() : null,
            c.HasSectionKey("port", "hood_finish") ? c.GetValue("port", "hood_finish").ToString() : null, (bool)c.GetValue("port", "hood_matte", false));
        // no version step: absent, 100 %
        s.RenderScale = I76.Game.Boot.RenderScale.Parse((int)c.GetValue("port", "render_scale", 100));
        s.RenderScaleCap = c.HasSectionKey("port", "render_scale_cap") ? I76.Game.Boot.RenderScale.ParseCap(c.GetValue("port", "render_scale_cap").ToString()) : null;
        s.TargetFps = Math.Clamp((int)c.GetValue("port", "target_fps", 0), 0, 1000);
        s.MaxFps = I76.Sim.Views.FrameLimit.Parse(c.HasSectionKey("port", "max_fps") ? (int)c.GetValue("port", "max_fps") : null);
        s.VSync = (bool)c.GetValue("port", "vsync", true);
        s.KeepMouseInWindow = (bool)c.GetValue("port", "keep_mouse_in_window", false);
        if (c.HasSectionKey("port", "seed")) s.Seed = unchecked((uint)(long)c.GetValue("port", "seed"));
        if (c.HasSectionKey("port", "telemetry")) s.Telemetry = (string)c.GetValue("port", "telemetry");
        if (c.HasSectionKey("port", "telemetry_format")) s.TelemetryFormat = (string)c.GetValue("port", "telemetry_format");
        // no version step either: absent, a host's map is asked about and a hosted one shared, as before the keys
        s.MapDownloads = Math.Clamp((int)c.GetValue("port", "map_downloads", 0), 0, 2);
        s.ShareMaps = (bool)c.GetValue("port", "share_maps", true);
        s.CarReset = (bool)c.GetValue("port", "car_reset", true);
        s.IgnitionStaysOn = (bool)c.GetValue("port", "ignition_stays_on", false);
        s.CbRadio = (bool)c.GetValue("port", "cb_radio", true);
        var hcp = c.GetValue("port", "handicaps", false).Obj;
        s.Handicaps = hcp is bool hb ? (hb ? I76.Sim.Missions.HandicapMode.Manual : I76.Sim.Missions.HandicapMode.Off)
            : hcp is "auto" ? I76.Sim.Missions.HandicapMode.Auto
            : hcp is "manual" ? I76.Sim.Missions.HandicapMode.Manual : I76.Sim.Missions.HandicapMode.Off;
        s.HostCrosshair = (bool)c.GetValue("port", "host_crosshair", false);
        // no version step: absent, build-rules.cfg's turret_slew where a player set it before the key moved here (read once: Write
        // always puts the key in), else the 1998 build's turrets (upstream's keys)
        s.Turrets1997 = c.HasSectionKey("port", "turret_slew") ? (int)c.GetValue("port", "turret_slew") == 1997 : BuildRules.OldTurrets1997(buildRules) ?? false;
        s.HostTurrets1997 = (int)c.GetValue("port", "host_turret_slew", 1998) == 1997;
        s.HostBotSkillDifficulty = (bool)c.GetValue("port", "host_bot_skill_difficulty", false);
        s.CbVoice = (bool)c.GetValue("port", "cb_voice", true);
        s.EquipmentTips = (bool)c.GetValue("port", "equipment_tips", true);
        // no version step: absent (never chosen, or the old implicit default) is none; a saved device stays
        s.CbMic = (string)c.GetValue("port", "cb_mic", "");
        // no version step: absent, it is off, the stock game
        s.HiddenContent = (bool)c.GetValue("port", "hidden_content", false);
        s.UnlimTurrets = (bool)c.GetValue("port", "unlim_turrets", false) || System.Environment.GetEnvironmentVariable("I76_UNLIM_TURRETS") == "1";
        s.UpdateCheck = (bool)c.GetValue("port", "update_check", true);
        // no version step: absent, head tracking is off at its defaults
        s.HeadTrack = Enum.TryParse<I76.Game.HeadTrackMode>((string)c.GetValue("port", "head_track", "off"), true, out var ht) ? ht : I76.Game.HeadTrackMode.Off;
        s.HeadTrackSensitivity = Math.Clamp((float)(double)c.GetValue("port", "head_track_sensitivity", (double)I76.Game.HeadLook.DefaultSensitivity), 0.1f, 10f);
        // a sensitivity saved before the reach and the centre existed was tuned on the first mapping (in proportion, held to 80°): kept so
        // (this version writes the reach and centre beside any sensitivity it writes)
        bool legacyHead = c.HasSectionKey("port", "head_track_sensitivity") && !c.HasSectionKey("port", "head_track_reach");
        s.HeadTrackReach = Math.Clamp((int)c.GetValue("port", "head_track_reach", legacyHead ? (int)I76.Formats.Input.FreeLook.MaxYaw : I76.Game.HeadLook.DefaultReach), 30, 180);
        s.HeadTrackCentre = legacyHead && !c.HasSectionKey("port", "head_track_centre") ? I76.Game.HeadTrackCentre.Off
            : Enum.TryParse<I76.Game.HeadTrackCentre>(((string)c.GetValue("port", "head_track_centre", "snap")).Trim(), true, out var hc) && Enum.IsDefined(hc) ? hc : I76.Game.HeadLook.DefaultCentre;
        s.HeadTrackPort = Math.Clamp((int)c.GetValue("port", "head_track_port", I76.Game.HeadLook.DefaultPort), 1, 65535);
        s.HeadTrackBind = (string)c.GetValue("port", "head_track_bind", "127.0.0.1");
        s.HeadTrackPosition = (bool)c.GetValue("port", "head_track_position", false);
        s.HeadTrackSource = I76.Game.HeadTrackSources.Parse((string)c.GetValue("port", "head_track_source", "auto"));
        s.OpenTrackPath = (string)c.GetValue("port", "opentrack_path", "");
        s.SmartAiText = c.GetValue("port", "smart_ai", "").ToString();
        s.OpenTrackAuto = (bool)c.GetValue("port", "opentrack_auto", false);
        s.CoopOwnCar = (bool)c.GetValue("port", "coop_own_car", true);
        // no version step: absent, off (upstream's default; the fork's earlier default, the cap, was left out of the file, so an
        // untouched one moves to off with the default, as a chosen one is kept)
        s.CoopScale = Math.Clamp((int)c.GetValue("port", "coop_scale", 0), 0, I76.Sim.Missions.CoopSetup.MaxExtraEnemies);
        // no version step: absent, the original's damage
        s.CoopDamage = (float)(double)c.GetValue("port", "coop_damage", 1.0) is var cd && System.Array.IndexOf(I76.Sim.Missions.CoopSetup.DamageFactors, cd) >= 0 ? cd : 1f;
        // no version step: absent, on (a fresh car beside a moving teammate goes at its speed)
        s.CoopRollingStart = (bool)c.GetValue("port", "coop_rolling_start", true);
        // no version step: absent, upstream's rule
        s.CoopCopyKeyCars = (bool)c.GetValue("port", "coop_copy_key_cars", false);
        // no version step: absent, the original's opening skill
        s.MeleeAi = (I76.Sim.Missions.MeleeAiSkill)Math.Clamp((int)c.GetValue("port", "melee_ai", 0), 0, MeleeAiNames.Length - 1);
        // no version step: absent, the effects as drawn (100)
        string? Pct(string key) => c.HasSectionKey("port", key) ? c.GetValue("port", key).ToString() : null;
        s.EffectsSize = I76.Sim.Views.EffectsLook.Parse(Pct("effects_size"));
        s.EffectsBrightness = I76.Sim.Views.EffectsLook.Parse(Pct("effects_brightness"));
        s.EffectsOpacity = I76.Sim.Views.EffectsLook.Parse(Pct("effects_opacity"));
        // no version step: absent, 60 (the plants were placed at the full level before the key)
        s.VegetationDensity = I76.Formats.Vegetation.VegetationDensity.Parse(Pct("vegetation_density"));
        // no version step: absent, the 3D garage is on
        s.Garage3D = (bool)c.GetValue("port", "garage_3d", true);
        s.MenuWarmup = string.Equals(c.GetValue("port", "menu_warmup", "off").ToString(), "on", StringComparison.OrdinalIgnoreCase);
        s.GarageRadio = string.Equals(c.GetValue("port", "garage_radio", "off").ToString(), "on", StringComparison.OrdinalIgnoreCase);
        s.SplicedVoice = string.Equals(c.GetValue("port", "spliced_voice", "off").ToString(), "on", StringComparison.OrdinalIgnoreCase);
        s.MovieIgnition = string.Equals(c.GetValue("port", "movie_ignition", "off").ToString(), "on", StringComparison.OrdinalIgnoreCase);
        s.SolidCliffs = string.Equals(c.GetValue("port", "solid_cliffs", "off").ToString(), "on", StringComparison.OrdinalIgnoreCase);
        s.BriefingWhileLoading = I76.Game.Boot.BriefingOverlap.Parse(c.GetValue("port", "briefing_while_loading", true).ToString());
        s.LoadUnderBriefing = I76.Game.Boot.BriefingOverlap.Parse(c.GetValue("port", "load_under_briefing", true).ToString());
        s.MovieDecode = I76.Formats.Video.MovieDecode.Parse(c.HasSectionKey("port", I76.Formats.Video.MovieDecode.Key) ? c.GetValue("port", I76.Formats.Video.MovieDecode.Key).ToString() : null);
        s.BriefingCardHold = I76.Game.Boot.BriefingOverlap.ParseHold(c.HasSectionKey("port", "briefing_card_hold") ? c.GetValue("port", "briefing_card_hold").ToString() : null);
        s.BrushImpacts = !string.Equals(c.GetValue("port", "brush_impacts", "on").ToString(), "off", StringComparison.OrdinalIgnoreCase);
        s.BushKnock = ParseBushKnock(c.HasSectionKey("port", "bush_knock") ? c.GetValue("port", "bush_knock").ToString() : null);
        // [port] load_progress (the loading card's progress wheel, withdrawn for the line under PLEASE STAND BY) is no longer read, as any key this version does not know; Save drops it
        string? lighting = c.HasSectionKey("port", "lighting_calibration") ? c.GetValue("port", "lighting_calibration").ToString() : null;
        s.LightingCalibration = LightingCalibrationOn(lighting, c.HasSectionKey("port", "look_colour_match") ? c.GetValue("port", "look_colour_match").ToString() : null);
        s.LightingFilmic = s.LightingCalibration && LightingFilmicOn(lighting);
        s.LightingSunlit = s.LightingCalibration && LightingSunlitOn(lighting);
        // the fork's cabins_behind_glass where a file of ours has it, else upstream's car_interiors (the key written)
        s.CabinsBehindGlass = (bool)c.GetValue("port", "cabins_behind_glass", c.GetValue("port", "car_interiors", true)) && System.Environment.GetEnvironmentVariable("I76_CAR_INTERIORS") != "0";
        s.CameraReturn = (bool)c.GetValue("port", "camera_return", true);
        s.ZoomReset = (bool)c.GetValue("port", "zoom_reset", true);
        // fov_window, else fov in the meaning of the build that wrote it (FovFromFile); absent, Monitor
        s.FieldOfView = FovFromFile(c.HasSectionKey("port", "fov_window") ? (int)c.GetValue("port", "fov_window") : null,
            c.HasSectionKey("port", "fov") ? (int)c.GetValue("port", "fov") : null, ForkFovKey(shellVersion, forkVersion));
        s.NetNames = (bool)c.GetValue("port", "net_names", true);
        s.EditorMusic = (bool)c.GetValue("port", "editor_music", true);
        // the settings without a row (docs/playing.md). No version step: absent, the original's (the look's for the three that follow it),
        // but the sky's drift, Steady: version 13 made that the default, and the key was only ever written for Steady before it
        s.MirrorRangeChoice = OriginalRecipe.ReadChoice(c, "mirror_range", OriginalRecipe.MirrorRangeNames);
        // no version step: absent, the rear mirror alone (the original's), 90 degrees across, the whole outer band, 45 degrees to each side
        // absent, auto (the door mirrors' own glass where the car has it); before it, absent was off; left, the driver's alone (the Side Mirrors row)
        s.SideMirrors = I76.Game.Sim.SideMirrorRow.Parse(c.GetValue("port", "side_mirrors", "auto").ToString());
        s.MirrorRate = I76.Game.Sim.MirrorRateRow.Parse(c.GetValue("port", "mirror_rate", "alternate").ToString());
        s.MirrorHaze = I76.Game.Sim.MirrorHazeRow.Parse(c.GetValue("port", "mirror_haze", "").ToString());
        s.RadarSweep = I76.Game.Sim.RadarSweepRow.Parse(c.GetValue("port", "radar_sweep", "").ToString());
        s.MirrorAa = I76.Game.Sim.MirrorAaRow.Parse(c.GetValue("port", "mirror_aa", "").ToString());
        s.MirrorRound = Math.Clamp((int)c.GetValue("port", "mirror_round", I76.Game.Sim.MirrorRound.DefaultRadius), 0, 24);
        s.SideMirrorRound = Math.Clamp((int)c.GetValue("port", "side_mirror_round", I76.Game.Sim.GlassRound.DefaultShare), 0, I76.Game.Sim.GlassRound.MaxShare);
        s.SideMirrorHeadTurned = I76.Game.Sim.MirrorAim.HeadTurned(c.GetValue("port", "side_mirror_head", "").ToString());
        s.SideMirrorTiltRight = Math.Clamp((int)c.GetValue("port", "side_mirror_tilt_right", I76.Game.Sim.MirrorAim.DefaultTiltRight), 0, I76.Game.Sim.MirrorAim.MaxTilt);
        s.SideMirrorTiltLeft = Math.Clamp((int)c.GetValue("port", "side_mirror_tilt_left", I76.Game.Sim.MirrorAim.DefaultTiltLeft), 0, I76.Game.Sim.MirrorAim.MaxTilt);
        s.SideMirrorFaceProud = I76.Game.Sim.DoorFace.Proud(c.GetValue("port", "side_mirror_face", "").ToString());
        s.SideMirrorFaceTurned = I76.Game.Sim.DoorFace.Turned(c.GetValue("port", "side_mirror_face", "").ToString());
        s.ReadCockpitTrim(k => c.HasSectionKey("port", k) ? c.GetValue("port", k).ToString() : null);
        s.SideMirrorFaceOverLeft = Math.Clamp((int)c.GetValue("port", "side_mirror_face_over_left", I76.Game.Sim.DoorFace.DefaultOverLeft), 0, I76.Game.Sim.DoorFace.MaxOver);
        s.SideMirrorFaceOverRight = Math.Clamp((int)c.GetValue("port", "side_mirror_face_over_right", I76.Game.Sim.DoorFace.DefaultOverRight), 0, I76.Game.Sim.DoorFace.MaxOver);
        s.SideMirrorRimOut = Math.Clamp((int)c.GetValue("port", "side_mirror_rim_out", I76.Game.Sim.GlassRound.DefaultRimOut), 0, I76.Game.Sim.GlassRound.MaxRimOut);
        s.MirrorFov = Math.Clamp((int)c.GetValue("port", "mirror_fov", (int)I76.Game.Sim.MirrorBands.DefaultFov), (int)I76.Game.Sim.MirrorCameraSettings.MinFov, (int)I76.Game.Sim.MirrorCameraSettings.MaxFov);
        s.SideMirrorShare = Math.Clamp((int)c.GetValue("port", "side_mirror_share", 100), 10, 100);
        s.SideMirrorAngle = Math.Clamp((int)c.GetValue("port", "side_mirror_angle", (int)I76.Game.Sim.MirrorBands.DefaultYaw), 15, 75);
        s.SideMirrorDrop = Math.Clamp((int)c.GetValue("port", "side_mirror_drop", (int)(I76.Game.Sim.MirrorBands.DefaultDrop * 100)), 0, 400);
        s.SideMirrorOverlap = Math.Clamp((int)c.GetValue("port", "side_mirror_overlap", (int)I76.Game.Sim.MirrorBands.DefaultOverlap), 0, (int)I76.Game.Sim.MirrorBands.MaxOverlap);
        s.SideMirrorRender = string.Equals(c.GetValue("port", "side_mirror_render", "own").ToString().Trim(), "shared", StringComparison.OrdinalIgnoreCase) ? I76.Game.Sim.SideMirrorRender.Shared : I76.Game.Sim.SideMirrorRender.Own;
        s.BrakeLampChoice = OriginalRecipe.ReadChoice(c, "brake_lamps", OriginalRecipe.BrakeLampNames);
        s.MgTracerChoice = OriginalRecipe.ReadChoice(c, "mg_tracers", OriginalRecipe.MgTracerNames);
        s.SpecialsPanelChoice = OriginalRecipe.ReadChoice(c, "specials_panel", OriginalRecipe.SpecialsPanelNames);
        s.HelicopterHearingChoice = OriginalRecipe.ReadChoice(c, "helicopter_hearing", OriginalRecipe.HelicopterHearingNames);
        s.WreckSolidChoice = OriginalRecipe.ReadChoice(c, "wreck_solid", OriginalRecipe.WreckSolidNames);
        s.SkyDrift = OriginalRecipe.ReadChoice(c, "sky_drift", OriginalRecipe.SkyDriftNames) ?? 1;
        s.DeathOrbit = OriginalRecipe.ReadChoice(c, "death_orbit", OriginalRecipe.DeathOrbitNames) ?? 0;
        s.EarlyTick = (bool)c.GetValue("port", "early_tick", true);
        s.ReadSpeeds(k => c.HasSectionKey("port", k) ? c.GetValue("port", k).ToString() : null);
        s.ReadNight(k => c.HasSectionKey("port", k) ? System.Convert.ToString(c.GetValue("port", k).Obj, System.Globalization.CultureInfo.InvariantCulture) : null);
        s.DrawAhead = (bool)c.GetValue("port", "draw_ahead", false);
        s.SwaySnap = (bool)c.GetValue("port", "sway_snap", false);
        // no version step: absent, off (upstream's roads)
        s.RoadGrain = (bool)c.GetValue("port", "road_grain", false);
        s.LowLatencyPresent = (bool)c.GetValue("port", "low_latency_present", true);
        s.LowLatencyAudio = (bool)c.GetValue("port", "low_latency_audio", true);
        s.Antialias1997 = (bool)c.GetValue("port", "aa_1997", true);
        s.FastLookSwitch = (bool)c.GetValue("port", "fast_look_switch", true);
        s.EvenFlash = (bool)c.GetValue("port", "even_flash", true);
        s.LampRamp = !string.Equals(c.GetValue("port", "lamp_ramp", "on").ToString(), "off", StringComparison.OrdinalIgnoreCase);
        s.LampHalo = I76.Game.Sim.LampHalo.Parse(Pct("lamp_halo"));
        s.ReadDashLight(Pct);
        s.NightStationLight = I76.Game.World.StationLight.Parse(Pct("night_station_light"));
        s.ReadHeadlampThrow(Pct);
        s.ReadMuzzleReach(Pct);
        s.ReadSmokeLinger(Pct);
        s.ReadSmokeStart(Pct);
        s.OwnSmokeEngine = I76.Game.Sim.OwnSmoke.Parse(c.GetValue("port", "own_smoke", "").ToString());
        s.MusicTracks = OriginalRecipe.ReadChoice(c, "music_tracks", OriginalRecipe.MusicTrackNames) ?? 0;
        s.OrdnanceLimit = OriginalRecipe.ReadChoice(c, "ordnance_limit", OriginalRecipe.OrdnanceNames) ?? 0;

        // no version step: absent, it is off. The override file is what Godot reads; the setting is the player's word for it
        s.LogFile = (bool)c.GetValue("port", "log_file", false);
        s.BugReportInputs = (bool)c.GetValue("port", "bug_report_inputs", true);
        // no version step: absent, it is off; trip_plus_unlocked is the key's older name, still read
        s.TripPlusUnlocked = (bool)c.GetValue("port", "new_game_plus_unlocked", false) || (bool)c.GetValue("port", "trip_plus_unlocked", false);
        // no version step: absent, it is off (players never see the panel); developer_tools is the key's older name, still read
        s.DeveloperTools = DeveloperWord(c.GetValue("port", "developer", false).ToString()) || DeveloperWord(c.GetValue("port", "developer_tools", false).ToString());
        s.DevFps = (bool)c.GetValue("port", "dev_fps", false);
        s.MenuFps = (bool)c.GetValue("port", "menu_fps", true);
        s.Renderer = Enum.TryParse<I76.Game.Boot.RendererChoice>((string)c.GetValue("port", "renderer", "Auto"), true, out var rc) ? rc : I76.Game.Boot.RendererChoice.Auto;
        // no version step: absent, a pack's audio plays
        s.HiFiAudio = (bool)c.GetValue("port", "hd_sounds", true);
        return s;
    }

    /// <summary>[port] sky_speed and death_orbit_speed: absent, 50 for the sky and 25 for the orbit (docs/deviations.md "Sky scroll", "Death orbit"). <paramref name="value"/> gives a key's text, or null.</summary>
    public void ReadSpeeds(Func<string, string?> value)
    {
        SkySpeed = I76.Sim.Views.PresentationSpeed.Parse(value("sky_speed"));
        DeathOrbitSpeed = I76.Sim.Views.PresentationSpeed.Parse(value("death_orbit_speed"), I76.Sim.Views.PresentationSpeed.DefaultOrbit);
    }

    /// <summary>The two keys, each only when not its default (sky 50, orbit 25); <paramref name="set"/> writes a [port] key.</summary>
    public void WriteSpeeds(Action<string, int> set)
    {
        if (SkySpeed != I76.Sim.Views.PresentationSpeed.Default) set("sky_speed", I76.Sim.Views.PresentationSpeed.Clamp(SkySpeed));
        if (DeathOrbitSpeed != I76.Sim.Views.PresentationSpeed.DefaultOrbit) set("death_orbit_speed", I76.Sim.Views.PresentationSpeed.Clamp(DeathOrbitSpeed));
    }

    public void Save()
    {
        if (Overrides.Count > 0) return;   // I76_SETTINGS: a capture's keys, never the file's
        var old = new ConfigFile();
        SaveFile(old.Load(Path) == Error.Ok ? SettingsFile.From(old) : null, I76.Game.Assets.HdTextures.PacksFound).ToConfig().Save(Path);
        I76.Game.Boot.StartupSettings.Write(LogFile, Renderer, MicNames.OpensInput(CbMic), LowLatencyAudio);
    }

    /// <summary>
    /// Keys this build reads only to carry them into a key it writes (an older name, an older form) and drops at a save, and keys of
    /// withdrawn settings it drops: never kept as a key it does not know. The round-trip test fails while a key Read asks about and
    /// Write never writes is missing here.
    /// </summary>
    public static readonly IReadOnlySet<(string Section, string Key)> Migrated = new HashSet<(string, string)>
    {
        ("port", "hd_textures"), ("port", "hd_dash_size"), ("port", "hd_car_size"), ("port", "hd_texture_size"), ("port", "tactile"),
        ("port", "keyboard_steering"), ("port", "hood_finish"), ("port", "hood_matte"), ("port", "look_colour_match"),
        ("port", "cabins_behind_glass"), ("port", "trip_plus_unlocked"), ("port", "developer_tools"),
        ("port", "map_edge"), ("port", "load_progress"),
        // folded into [port] smoke_hang (SmokeLinger.FromOld)
        ("port", "smoke_linger"), ("port", "smoke_haze"), ("port", "smoke_fade"),
    };

    /// <summary>Keys that are always this build's own word: the packs found now (the version steps take the larger number, <see cref="SaveFile"/>).</summary>
    private static readonly (string, string)[] OwnWord = [("port", "texture_packs")];
    private static readonly (string, string)[] StepCounts = [("shell", "version"), ("port", "fork_version")];

    /// <summary>
    /// The file <see cref="Save"/> writes over <paramref name="disk"/>, the file as it is now (null: none). An older or newer build may
    /// share the user folder (a family build, upstream's), so a save changes only what this run changed and keeps the rest as the file has it:
    /// a key whose value this run did not change (it writes it as it writes the file read untouched) keeps the file's own text (a word a newer build added to
    /// the row, a value this build clamps); a key this build does not know, and a section, is kept as it is, after this build's keys. A key
    /// this run changed is written as <see cref="Write"/> writes it, left out when that is the default. A file that has not had this build's version
    /// steps (an older build's or upstream's) takes them: its known keys as <see cref="Write"/> writes them, its unknown ones kept.
    /// <see cref="Migrated"/> keys are dropped. Engine-free, for the tests.
    /// </summary>
    public SettingsFile SaveFile(SettingsFile? disk, (int[] Sizes, bool Plain)? packs = null)
    {
        var mine = Write(disk, packs);
        if (disk is null) return mine;
        var probe = disk.Copy().Track();
        var untouched = Read(probe, null, packs).Write(disk, packs);
        int shellVersion = disk.TryGet("shell", "version", out var sv) ? (int)new SettingsValue(sv) : 1;
        int? forkVersion = disk.TryGet("port", "fork_version", out var fv) ? (int)new SettingsValue(fv) : null;
        bool migrate = StepsDone(shellVersion, forkVersion) < ForkVersion;
        var o = new SettingsFile();
        foreach (var (s, k, v) in mine.Entries)
        {
            bool onDisk = disk.TryGet(s, k, out var d);
            if (Array.IndexOf(StepCounts, (s, k)) >= 0)
                o.SetValue(s, k, onDisk && d is long dl && v is long ml && dl > ml ? d : v);   // a newer build's steps stay done
            else if (onDisk && !migrate && Array.IndexOf(OwnWord, (s, k)) < 0 && untouched.TryGet(s, k, out var u) && SettingsFile.Same(u, v))
                o.SetValue(s, k, d);   // not changed in this run: the file's own text
            else o.SetValue(s, k, v);
        }
        foreach (var (s, k, d) in disk.Entries)
        {
            if (mine.TryGet(s, k, out _) || Migrated.Contains((s, k))) continue;
            if (untouched.TryGet(s, k, out _)) continue;                      // this run set it to what is left out (its default)
            if (migrate && probe.Asked!.Contains((s, k))) continue;           // a known key of an older file: as Write writes it
            o.SetValue(s, k, d);                                              // a key or section this build does not know, or does not write now
        }
        return o;
    }

    /// <summary>
    /// The [shell] version <see cref="Write"/> puts in the file: the larger of upstream's and the fork's. Upstream's build only asks
    /// whether a file is older than each of its steps, so it reads this as all of its steps done; a fork build from before
    /// fork_version reads it as its own steps 12 to 14 done, and does not run them again on a file this build saved.
    /// </summary>
    public const int WrittenVersion = Version > ForkVersion ? Version : ForkVersion;

    /// <summary>The file <see cref="Save"/> writes; <paramref name="old"/> is the file on disk (the other game's Play Options stay). Engine-free, for the tests.</summary>
    public SettingsFile Write(SettingsFile? old, (int[] Sizes, bool Plain)? packs = null)
    {
        var c = new SettingsFile();
        // [shell] version: WrittenVersion; the fork's steps go under [port] fork_version (13: the sky's drift is Steady unless the file says
        // original, and the Rumble row is folded into Force Feedback (the keys are the same); 14: Terrain Detail starts High (Shadow Detail
        // did too, until it went back to Low with no step: a saved byte is kept))
        c.SetValue("shell", "version", WrittenVersion);
        c.SetValue("port", "fork_version", ForkVersion);
        c.SetValue("port", "vegetation", Vegetation);
        if (DrawDistanceChoice is { } dd) c.SetValue("port", "draw_distance", dd);
        c.SetValue("port", "checkpoints", Checkpoints);
        c.SetValue("port", "force_feedback", ForceFeedback);
        if (ForceFeedbackWheel) c.SetValue("port", "ffb_wheel", true);
        if (FfbStrength != 100) c.SetValue("port", "ffb_strength", FfbStrength);
        if (FfbDevice.Length > 0) c.SetValue("port", "ffb_device", FfbDevice);
        if (RumbleMode != I76.Formats.Input.RumbleMode.Original) c.SetValue("port", "rumble", RumbleMode.ToString().ToLowerInvariant());
        if (Output != I76.Formats.Input.AudioOutput.Stereo) c.SetValue("port", "output", I76.Formats.Input.AudioOutputs.Key(Output));
        if (LfeLevel != I76.Formats.Input.AudioOutputs.DefaultLevel || I76.Formats.Input.AudioOutputs.Discrete(Output)) c.SetValue("port", "lfe_level", LfeLevel);
        for (int i = 0; i < I76.Formats.Input.TactileSources.Keys.Length; i++)
            if (i < LfeSources.Length && LfeSources[i] != I76.Formats.Input.TactileSources.DefaultOf(i)) c.SetValue("port", I76.Formats.Input.TactileSources.Keys[i], LfeSources[i]);
        if (TactileEq.Length > 0) c.SetValue("port", "tactile_eq", TactileEq);
        if (GameEq.Length > 0) c.SetValue("port", "game_eq", GameEq);
        if (MovieEq.Length > 0) c.SetValue("port", "movie_eq", MovieEq);
        if (Crossover != I76.Formats.Input.AudioOutputs.DefaultCrossover) c.SetValue("port", "crossover", (double)Crossover);
        if (RumbleStrength != I76.Formats.Input.RumbleStrength.Default) c.SetValue("port", "rumble_strength", RumbleStrength);
        c.SetValue("port", "sim_rate", SimRate);
        if (SimRateWarned) c.SetValue("port", "sim_rate_warned", true);
        c.SetValue("port", "auto_reverse", AutoReverse);
        if (Look1997) c.SetValue("port", "look_1997", true);
        if (!Dash3D) c.SetValue("port", "dash_3d", false);
        if (AmbientOcclusion) c.SetValue("port", "ambient_occlusion", true);
        c.SetValue("port", "terrain_shadows", TerrainShadowsRow.Word(TerrainShadows));
        if (Haze != 0) c.SetValue("port", "haze", Haze);
        if (Glow != 0) c.SetValue("port", "glow", Glow);
        if (Reflections) c.SetValue("port", "reflections", true);
        if (SmokeLighting) c.SetValue("port", "smoke_lighting", true);
        if (ThrownLightBright) c.SetValue("port", "thrown_light", "bright");
        if (GunSmoke != I76.Game.Sim.GunSmoke.Default) c.SetValue("port", "gun_smoke", I76.Game.Sim.GunSmoke.Words[(int)GunSmoke]);
        if (RoadDetail) c.SetValue("port", "road_detail", true);
        if (RoadDetail && RoadDetailStrong) c.SetValue("port", "road_detail_strong", true);
        if (HeatShimmer != HeatShimmerRow.Off) c.SetValue("port", "heat_shimmer", HeatShimmerRow.Word(HeatShimmer));
        if (HeatStrength != HeatStrengthRow.Default) c.SetValue("port", "heat_strength", HeatStrengthRow.Word(HeatStrength));
        if (SoftwareRenderer) c.SetValue("port", "software_renderer", true);
        if (PaletteGrade) c.SetValue("port", "palette_grade", true);
        if (CrashBlur != I76.Sim.Views.CrashBlurMode.On) c.SetValue("port", "crash_blur", I76.Sim.Views.CrashBlurMode.Word(CrashBlur));
        c.SetValue("port", "motion_blur", MotionBlur);
        c.SetValue("port", "clouds", I76.Formats.Imaging.CloudNoise.Word(Clouds));
        c.SetValue("port", "mouse_camera", MouseCamera);
        c.SetValue("port", "mouse_sensitivity", I76.Sim.Views.MouseLook.ClampSensitivity(MouseSensitivity));
        if (MouseInvertY) c.SetValue("port", "mouse_invert_y", true);
        if (Resolution.Length > 0) c.SetValue("port", "resolution", Resolution);
        if (I76.Sim.Views.PaintFinish.FileValue(HoodGloss) is { } hoodGloss) c.SetValue("port", "hood_gloss", hoodGloss);
        if (TargetFps > 0) c.SetValue("port", "target_fps", TargetFps);
        if (RenderScaleCap is not null) c.SetValue("port", "render_scale_cap", I76.Game.Boot.RenderScale.CapWord(RenderScaleCap));
        if (RenderScale != I76.Game.Boot.RenderScale.Default) c.SetValue("port", "render_scale", I76.Game.Boot.RenderScale.Percents[Math.Clamp(RenderScale, 0, I76.Game.Boot.RenderScale.Percents.Length - 1)]);
        if (MouseCockpit) c.SetValue("port", "mouse_cockpit", true);
        if (ChaseCrosshair) c.SetValue("port", "chase_crosshair", true);
        if (!CrosshairDrawn) c.SetValue("port", "crosshair_drawn", false);
        if (WheelCycleWeapon) c.SetValue("port", "wheel_cycle_weapon", true);
        if (SkipIntro) c.SetValue("port", "skip_intro", true);
        if (!AssistedSteering) c.SetValue("port", "assisted_steering", false);
        c.SetValue("port", "max_fps", I76.Sim.Views.FrameLimit.Fps(MaxFps));
        c.SetValue("port", "vsync", VSync);
        if (KeepMouseInWindow) c.SetValue("port", "keep_mouse_in_window", true);
        if (DeveloperTools) c.SetValue("port", "developer", true);
        if (DevFps) c.SetValue("port", "dev_fps", true);
        if (!MenuFps) c.SetValue("port", "menu_fps", false);
        c.SetValue("port", "hd_menu_art", HdMenuArt);
        if (!MenuWide) c.SetValue("port", "menu_width", MenuWidthRow.Word(MenuWide));
        if (!HiFiAudio) c.SetValue("port", "hd_sounds", false);
        c.SetValue("port", "world_textures", I76.Game.Assets.HdTextures.Word(WorldTextures));
        c.SetValue("port", "car_textures", I76.Game.Assets.HdTextures.Word(CarTextures));
        c.SetValue("port", "texture_packs", I76.Game.Assets.HdTextures.PacksWord(packs?.Sizes ?? [], packs?.Plain ?? false));
        c.SetValue("shell", "graphics", Graphics);
        if (AntiAliasingRow.SmaaOn(this)) c.SetValue("port", "screen_aa", AntiAliasingRow.Word);
        if (ShadowDetailRow.UltraOn(this)) c.SetValue("port", "shadow_detail", ShadowDetailRow.Word);
        c.SetValue("shell", "audio", Audio);
        // the other game's flags and difficulty stay as the file has them
        if (old is not null)
        {
            string other = Nitro ? "shell" : "nitro";
            foreach (var k in new[] { "play", "difficulty" })
                if (old.HasSectionKey(other, k)) c.SetValue(other, k, old.GetValue(other, k));
        }
        string mine = Nitro ? "nitro" : "shell";
        c.SetValue(mine, "play", I76.Formats.Shell.PlayProfile.Mask(Nitro, PlayOptions));
        c.SetValue(mine, "difficulty", Difficulty);
        if (ModernPhysics) c.SetValue("port", "modern_physics", true);
        if (Seed is { } seed) c.SetValue("port", "seed", (long)seed);
        if (Telemetry is { Length: > 0 } telemetry) c.SetValue("port", "telemetry", telemetry);
        if (TelemetryFormat is { Length: > 0 } telemetryFormat) c.SetValue("port", "telemetry_format", telemetryFormat);
        if (MapDownloads != 0) c.SetValue("port", "map_downloads", MapDownloads);
        if (!ShareMaps) c.SetValue("port", "share_maps", false);
        if (!CarReset) c.SetValue("port", "car_reset", false);
        if (IgnitionStaysOn) c.SetValue("port", "ignition_stays_on", true);
        if (!CbRadio) c.SetValue("port", "cb_radio", false);
        if (Handicaps != I76.Sim.Missions.HandicapMode.Off) c.SetValue("port", "handicaps", Handicaps == I76.Sim.Missions.HandicapMode.Auto ? "auto" : "manual");
        if (HostCrosshair) c.SetValue("port", "host_crosshair", true);
        // always: a file without it takes build-rules.cfg's old turret_slew (Read)
        c.SetValue("port", "turret_slew", Turrets1997 ? 1997 : 1998);
        if (HostTurrets1997) c.SetValue("port", "host_turret_slew", 1997);
        if (HostBotSkillDifficulty) c.SetValue("port", "host_bot_skill_difficulty", true);
        if (!CbVoice) c.SetValue("port", "cb_voice", false);
        if (!EquipmentTips) c.SetValue("port", "equipment_tips", false);
        if (CbMic.Length > 0) c.SetValue("port", "cb_mic", CbMic);
        if (HiddenContent) c.SetValue("port", "hidden_content", true);
        if (UnlimTurrets) c.SetValue("port", "unlim_turrets", true);
        if (!UpdateCheck) c.SetValue("port", "update_check", false);
        if (HeadTrack != I76.Game.HeadTrackMode.Off) c.SetValue("port", "head_track", HeadTrack.ToString().ToLowerInvariant());
        bool sens = HeadTrackSensitivity != I76.Game.HeadLook.DefaultSensitivity;
        if (sens) c.SetValue("port", "head_track_sensitivity", (double)HeadTrackSensitivity);
        if (sens || HeadTrackReach != I76.Game.HeadLook.DefaultReach) c.SetValue("port", "head_track_reach", HeadTrackReach);
        if (sens || HeadTrackCentre != I76.Game.HeadLook.DefaultCentre) c.SetValue("port", "head_track_centre", HeadTrackCentre.ToString().ToLowerInvariant());
        if (HeadTrackPort != I76.Game.HeadLook.DefaultPort) c.SetValue("port", "head_track_port", HeadTrackPort);
        if (HeadTrackBind != "127.0.0.1") c.SetValue("port", "head_track_bind", HeadTrackBind);
        if (HeadTrackPosition) c.SetValue("port", "head_track_position", true);
        if (HeadTrackSource != I76.Game.HeadTrackSource.Auto) c.SetValue("port", "head_track_source", I76.Game.HeadTrackSources.Key(HeadTrackSource));
        if (OpenTrackPath.Length > 0) c.SetValue("port", "opentrack_path", OpenTrackPath);
        if (SmartAiText.Length > 0) c.SetValue("port", "smart_ai", SmartAiText);
        if (OpenTrackAuto) c.SetValue("port", "opentrack_auto", true);
        if (!CoopOwnCar) c.SetValue("port", "coop_own_car", false);
        // always: upstream reads an absent key as off, a fork build from before upstream's default as the cap
        c.SetValue("port", "coop_scale", CoopScale);
        if (CoopDamage != 1f) c.SetValue("port", "coop_damage", (double)CoopDamage);
        // always: upstream reads an absent key as off, the fork as on
        c.SetValue("port", "coop_rolling_start", CoopRollingStart);
        if (CoopCopyKeyCars) c.SetValue("port", "coop_copy_key_cars", true);
        if (MeleeAi != I76.Sim.Missions.MeleeAiSkill.Original) c.SetValue("port", "melee_ai", (int)MeleeAi);
        if (EffectsSize != I76.Sim.Views.EffectsLook.Default) c.SetValue("port", "effects_size", EffectsSize);
        if (EffectsBrightness != I76.Sim.Views.EffectsLook.Default) c.SetValue("port", "effects_brightness", EffectsBrightness);
        if (EffectsOpacity != I76.Sim.Views.EffectsLook.Default) c.SetValue("port", "effects_opacity", EffectsOpacity);
        if (VegetationDensity != I76.Formats.Vegetation.VegetationDensity.Default) c.SetValue("port", "vegetation_density", VegetationDensity);
        if (!Garage3D) c.SetValue("port", "garage_3d", false);
        if (MenuWarmup) c.SetValue("port", "menu_warmup", "on");
        if (GarageRadio) c.SetValue("port", "garage_radio", "on");
        if (SplicedVoice) c.SetValue("port", "spliced_voice", "on");
        if (MovieIgnition) c.SetValue("port", "movie_ignition", "on");
        if (SolidCliffs) c.SetValue("port", "solid_cliffs", "on");
        if (!BriefingWhileLoading) c.SetValue("port", "briefing_while_loading", false);
        if (!LoadUnderBriefing) c.SetValue("port", "load_under_briefing", false);
        if (MovieDecode != I76.Formats.Video.MovieDecode.Default) c.SetValue("port", I76.Formats.Video.MovieDecode.Key, I76.Formats.Video.MovieDecode.Name(MovieDecode));
        if (BriefingCardHold != I76.Game.Boot.BriefingOverlap.DefaultCardHold) c.SetValue("port", "briefing_card_hold", BriefingCardHold);
        if (!BrushImpacts) c.SetValue("port", "brush_impacts", "off");
        if (ParseBushKnock(BushKnock) != DefaultBushKnock) c.SetValue("port", "bush_knock", ParseBushKnock(BushKnock));
        if (!LightingCalibration) c.SetValue("port", "lighting_calibration", "off");
        else if (LightingFilmic) c.SetValue("port", "lighting_calibration", "filmic");
        else if (LightingSunlit) c.SetValue("port", "lighting_calibration", "sunlit");
        if (!CabinsBehindGlass) c.SetValue("port", "car_interiors", false);
        if (!CameraReturn) c.SetValue("port", "camera_return", false);
        if (!ZoomReset) c.SetValue("port", "zoom_reset", false);
        if (FieldOfView != I76.Sim.Views.ViewFov.Monitor) c.SetValue("port", "fov_window", I76.Sim.Views.ViewFov.Across[Math.Clamp(FieldOfView, 0, I76.Sim.Views.ViewFov.Across.Length - 1)]);
        // fov in upstream's meaning, left out at its 90 (the original's height), as upstream's build writes it: absent is then
        // Monitor to a fork build from before fov_window too, which reads fov as degrees across the window
        if (I76.Sim.Views.ViewFov.ToFourByThree(FieldOfView, I76.Sim.Views.ViewFov.Aspect) is var fov43 && fov43 != 90) c.SetValue("port", "fov", fov43);
        if (!NetNames) c.SetValue("port", "net_names", false);
        if (!EditorMusic) c.SetValue("port", "editor_music", false);
        OriginalRecipe.WriteChoice(c, "mirror_range", OriginalRecipe.MirrorRangeNames, MirrorRangeChoice);
        if (I76.Game.Sim.SideMirrorRow.Word(SideMirrors) is { } sideMirrors) c.SetValue("port", "side_mirrors", sideMirrors);
        if (I76.Game.Sim.MirrorRateRow.Word(MirrorRate) is { } mirrorRate) c.SetValue("port", "mirror_rate", mirrorRate);
        if (I76.Game.Sim.MirrorHazeRow.Word(MirrorHaze) is { } mirrorHaze) c.SetValue("port", "mirror_haze", mirrorHaze);
        if (I76.Game.Sim.RadarSweepRow.Word(RadarSweep) is { } radarSweep) c.SetValue("port", "radar_sweep", radarSweep);
        if (I76.Game.Sim.MirrorAaRow.Word(MirrorAa) is { } mirrorAa) c.SetValue("port", "mirror_aa", mirrorAa);
        if (MirrorRound != I76.Game.Sim.MirrorRound.DefaultRadius) c.SetValue("port", "mirror_round", MirrorRound);
        if (SideMirrorRound != I76.Game.Sim.GlassRound.DefaultShare) c.SetValue("port", "side_mirror_round", SideMirrorRound);
        if (SideMirrorRimOut != I76.Game.Sim.GlassRound.DefaultRimOut) c.SetValue("port", "side_mirror_rim_out", SideMirrorRimOut);
        if (SideMirrorHeadTurned) c.SetValue("port", "side_mirror_head", "turned");
        if (SideMirrorTiltRight != I76.Game.Sim.MirrorAim.DefaultTiltRight) c.SetValue("port", "side_mirror_tilt_right", SideMirrorTiltRight);
        if (SideMirrorTiltLeft != I76.Game.Sim.MirrorAim.DefaultTiltLeft) c.SetValue("port", "side_mirror_tilt_left", SideMirrorTiltLeft);
        if (SideMirrorFaceProud) c.SetValue("port", "side_mirror_face", "proud");
        else if (!SideMirrorFaceTurned) c.SetValue("port", "side_mirror_face", "inset");
        WriteCockpitTrim((k, v) => c.SetValue("port", k, v));
        if (SideMirrorFaceOverLeft != I76.Game.Sim.DoorFace.DefaultOverLeft) c.SetValue("port", "side_mirror_face_over_left", SideMirrorFaceOverLeft);
        if (SideMirrorFaceOverRight != I76.Game.Sim.DoorFace.DefaultOverRight) c.SetValue("port", "side_mirror_face_over_right", SideMirrorFaceOverRight);
        if (MirrorFov != (int)I76.Game.Sim.MirrorBands.DefaultFov) c.SetValue("port", "mirror_fov", MirrorFov);
        if (SideMirrorShare != 100) c.SetValue("port", "side_mirror_share", SideMirrorShare);
        if (SideMirrorAngle != (int)I76.Game.Sim.MirrorBands.DefaultYaw) c.SetValue("port", "side_mirror_angle", SideMirrorAngle);
        if (SideMirrorDrop != (int)(I76.Game.Sim.MirrorBands.DefaultDrop * 100)) c.SetValue("port", "side_mirror_drop", SideMirrorDrop);
        if (SideMirrorOverlap != (int)I76.Game.Sim.MirrorBands.DefaultOverlap) c.SetValue("port", "side_mirror_overlap", SideMirrorOverlap);
        if (SideMirrorRender == I76.Game.Sim.SideMirrorRender.Shared) c.SetValue("port", "side_mirror_render", "shared");
        OriginalRecipe.WriteChoice(c, "brake_lamps", OriginalRecipe.BrakeLampNames, BrakeLampChoice);
        OriginalRecipe.WriteChoice(c, "mg_tracers", OriginalRecipe.MgTracerNames, MgTracerChoice);
        OriginalRecipe.WriteChoice(c, "specials_panel", OriginalRecipe.SpecialsPanelNames, SpecialsPanelChoice);
        OriginalRecipe.WriteChoice(c, "helicopter_hearing", OriginalRecipe.HelicopterHearingNames, HelicopterHearingChoice);
        OriginalRecipe.WriteChoice(c, "wreck_solid", OriginalRecipe.WreckSolidNames, WreckSolidChoice);
        OriginalRecipe.WriteChoice(c, "sky_drift", OriginalRecipe.SkyDriftNames, SkyDrift == 1 ? null : SkyDrift);
        OriginalRecipe.WriteChoice(c, "death_orbit", OriginalRecipe.DeathOrbitNames, DeathOrbit == 0 ? null : DeathOrbit);
        if (!EarlyTick) c.SetValue("port", "early_tick", false);
        WriteSpeeds((k, v) => c.SetValue("port", k, v));
        WriteNight((k, v) => c.SetValue("port", k, v));
        if (DrawAhead) c.SetValue("port", "draw_ahead", true);
        if (SwaySnap) c.SetValue("port", "sway_snap", true);
        if (RoadGrain) c.SetValue("port", "road_grain", true);
        if (!LowLatencyPresent) c.SetValue("port", "low_latency_present", false);
        if (!LowLatencyAudio) c.SetValue("port", "low_latency_audio", false);
        if (!Antialias1997) c.SetValue("port", "aa_1997", false);
        if (!FastLookSwitch) c.SetValue("port", "fast_look_switch", false);
        if (!EvenFlash) c.SetValue("port", "even_flash", false);
        if (!LampRamp) c.SetValue("port", "lamp_ramp", "off");
        if (LampHalo != I76.Game.Sim.LampHalo.Default) c.SetValue("port", "lamp_halo", LampHalo);
        WriteDashLight((k, v) => c.SetValue("port", k, v));
        if (NightStationLight != I76.Game.World.StationLight.Default) c.SetValue("port", "night_station_light", NightStationLight);
        WriteHeadlampThrow((k, v) => c.SetValue("port", k, v));
        WriteMuzzleReach((k, v) => c.SetValue("port", k, v));
        WriteSmokeLinger((k, v) => c.SetValue("port", k, v));
        WriteSmokeStart((k, v) => c.SetValue("port", k, v));
        if (OwnSmokeEngine) c.SetValue("port", "own_smoke", I76.Game.Sim.OwnSmoke.Engine);
        OriginalRecipe.WriteChoice(c, "music_tracks", OriginalRecipe.MusicTrackNames, MusicTracks == 0 ? null : MusicTracks);
        OriginalRecipe.WriteChoice(c, "ordnance_limit", OriginalRecipe.OrdnanceNames, OrdnanceLimit == 0 ? null : OrdnanceLimit);

        if (LogFile) c.SetValue("port", "log_file", true);
        if (!BugReportInputs) c.SetValue("port", "bug_report_inputs", false);
        if (TripPlusUnlocked) c.SetValue("port", "new_game_plus_unlocked", true);
        if (Renderer != I76.Game.Boot.RendererChoice.Auto) c.SetValue("port", "renderer", Renderer.ToString());
        return c;
    }
}
