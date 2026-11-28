using Godot;
using I76.Formats.Input;
using Environment = Godot.Environment;
using I76.Formats.Vfs;
using I76.Game.Camera;
using I76.Game.Sim;
using I76.Game.Ui;
using I76.Game.World;
using I76.Sim.Views;
using System.Linq;
using System.Collections.Generic;

namespace I76.Game.Boot;

/// <summary>
/// M1: a mission flyover straight from the install.
///
/// Rendering is modern by default: lit terrain, sun shadows, a sky. F2 (or
/// --1997) switches to 1997 mode, which draws the terrain with the engine's
/// own light model and drops the modern effects. F4 shows the 1997 terrain
/// light alone.
/// </summary>
public partial class Main : Node3D
{
	private LaunchOptions _opt = null!;
	private MissionBuilder? _builder;
	private Node3D _worldRoot = null!;
	private FlyCamera _cam = null!;
	/// <summary>The map editor (game/Scripts/Editor): this scene is the editor, with its camera, brushes and windows.</summary>
	private I76.Game.Editor.MapEditor? _editor;
	private bool _editorMode;
	private ChaseCamera? _chase;
	private PresetCamera? _preset;
	private TargetViewCamera? _tv;
	private CarNode? _car;
	private SimDriver? _sim;
	/// <summary>I76_SPAWN_AT's timed stops: mission second, then x, z, yaw.</summary>
	private readonly Queue<(float At, float[] Stop)> _spawnStops = new();

	/// <summary>The player's car put at x, z (on the terrain) facing yaw degrees from +Z toward +X, at rest: a capture hook.</summary>
	private static void PlacePlayer(I76.Sim.Vehicles.Vehicle pv, I76.Sim.Terrain.IGround ground, float[] a)
	{
		float yaw = Mathf.DegToRad(a[2]);
		var f = new System.Numerics.Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw));
		pv.Pos = new I76.Sim.Math.Double3(a[0], ground.BareHeight(a[0], a[1]), a[1]);
		pv.Rot = new I76.Sim.Math.Rows(System.Numerics.Vector3.Cross(System.Numerics.Vector3.UnitY, f), System.Numerics.Vector3.UnitY, f);
		pv.Vel = default;
	}
	private I76.Sim.Missions.MissionScript? _script;
	private I76.Formats.Mission.ObjectiveText? _objectives;
	private Camera3D? _scriptCam;
	private bool _cockpitBeforeScript, _presetBeforeScript, _tvBeforeScript;
	private static bool _backToMenu;
	private bool _inMenu;
	private DebugOverlay? _overlay;
	private DirectionalLight3D _sun = null!;
	private WorldEnvironment _env = null!;
	private Environment _modernEnv = null!, _env1997 = null!;
	private bool _mode1997, _lookSaved;
	private I76.Game.Sim.Cockpit? _pit;
	private int _lastShotTick = -1;
	private int _tickShots;
	// capture hook: I76_SHOT_PIPE=PATH sends the series frames (I76_SHOT_SERIES) there as raw RGB24, one after another, instead
	// of PNGs: a FIFO an encoder reads (ffmpeg -f rawvideo -pix_fmt rgb24 -s WxH), so no PNG is compressed on the main thread
	private static readonly string? ShotPipe = System.Environment.GetEnvironmentVariable("I76_SHOT_PIPE");
	private System.IO.Stream? _shotPipe;

	/// <summary>One frame of a capture series: a PNG at the path, or the next raw frame down I76_SHOT_PIPE.</summary>
	private void SaveSeriesFrame(string path)
	{
		var img = GetViewport().GetTexture().GetImage();
		if (ShotPipe is null) { img.SavePng(path); return; }
		if (img.GetFormat() != Image.Format.Rgb8) img.Convert(Image.Format.Rgb8);
		_shotPipe ??= new System.IO.FileStream(ShotPipe, System.IO.FileMode.Open, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite, 1 << 20);
		_shotPipe.Write(img.GetData());
		_shotPipe.Flush();
	}
	private (System.Numerics.Vector3 Centre, float Radius) _playerCollider = (new(0, 0.7f, 0), 2.5f);

	/// <summary>The two headlamps: the centres of the HLGT part's left and right halves, or null without one.</summary>
	private static System.Numerics.Vector3[]? HeadlampCentres(I76.Formats.Assembly.AssembledModel m) => LampCentres(m, "HLGT", rear: false);

	/// <summary>
	/// How far the body reaches behind each rear lamp under it (a bumper, a pickup's bed or tailgate, a rear weapon), 0 where
	/// nothing does: the lamp's light on the ground stands that far back so its cone falls on the road and not on the car.
	/// </summary>
	private static float[] RearOverhangs(I76.Formats.Assembly.AssembledModel m, System.Numerics.Vector3[] lamps)
	{
		var pts = m.Parts.Where(p => !CarNode.IsLamp(p.NodeName)).SelectMany(p => p.Mesh.Vertices.Select(x => p.ToModel.Apply(x))).ToList();
		return lamps.Select(a => pts.Where(q => MathF.Abs(q.X - a.X) < 0.6f && q.Y <= a.Y + 0.05f && q.Z < a.Z).Select(q => a.Z - q.Z).DefaultIfEmpty(0f).Max()).ToArray();
	}

	/// <summary>A lamp part's two halves (left and right of centre), each at its centre, pushed to its outer face (front or back).</summary>
	private static System.Numerics.Vector3[]? LampCentres(I76.Formats.Assembly.AssembledModel m, string code, bool rear)
	{
		var pts = m.Parts.Where(p => CarNode.IsLamp(p.NodeName, code)).SelectMany(p => p.Mesh.Vertices.Select(x => p.ToModel.Apply(x))).ToList();
		var left = pts.Where(q => q.X < 0).ToList();
		var right = pts.Where(q => q.X > 0).ToList();
		if (left.Count == 0 || right.Count == 0) return null;
		System.Numerics.Vector3 Centre(List<System.Numerics.Vector3> l) =>
			(l.Aggregate(System.Numerics.Vector3.Zero, (a, b) => a + b) / l.Count) with { Z = rear ? l.Min(q => q.Z) : l.Max(q => q.Z) };
		return [Centre(left), Centre(right)];
	}

	/// <summary>
	/// The collider record's centre and radius: the midpoint
	/// of the hierarchy's box, the farthest point of it from there, raised
	/// for a car to its farthest COLP corner + 0.1. The chase
	/// camera stands a multiple of it behind that centre.
	/// </summary>
	private static (System.Numerics.Vector3 Centre, float Radius) Collider(I76.Formats.Assembly.AssembledModel m, I76.Sim.Vehicles.Vehicle v)
	{
		// the whole hierarchy: body, weapons and the wheels at their WLOCs (measured in the original game: centre y 0.826 on a01's
		// Piranha = (wheel bottom 0.001 + roof gun top 1.651) / 2, and radius 2.753)
		var pts = m.Parts.SelectMany(p => p.Mesh.Vertices.Select(x => p.ToModel.Apply(x))).ToList();
		foreach (var loc in m.Locations.Where(l => l.Tag == "WLOC"))
			if (m.WheelGeos.TryGetValue(loc.Index, out var wg))
			{
				var at = new System.Numerics.Vector3(loc.Transform.Translation[0], loc.Transform.Translation[1], loc.Transform.Translation[2]);
				if (at.LengthSquared() < 1e-12f) continue;
				// the wheel mesh hangs from its top; the WDF node's height brings its hub to the WLOC
				var lift = new System.Numerics.Vector3(0, wg.Node.T.Y, 0);
				pts.AddRange(wg.Intact.Vertices.Select(x => at + wg.Node.Rotate(x) + lift));
			}
		if (pts.Count == 0) return (new(0, 0.7f, 0), 2.5f);
		var min = pts.Aggregate(System.Numerics.Vector3.Min);
		var max = pts.Aggregate(System.Numerics.Vector3.Max);
		var c = (min + max) * 0.5f;
		float r = pts.Max(x => System.Numerics.Vector3.Distance(x, c));
		foreach (var x in new[] { v.BoxX[0], v.BoxX[3] })
			foreach (var y in new[] { v.BoxY[1], v.BoxY[3] })
				foreach (var z in new[] { v.BoxZ[0], v.BoxZ[3] })
					r = MathF.Max(r, System.Numerics.Vector3.Distance(new(x, y, z), c) + 0.1f);
		return (c, r);
	}

	/// <summary>GRPF/GLPF, the parts the handguns fire from (types 0x2b/0x2c): the engine hides them.</summary>
	private static bool HandgunMuzzle(string node) => node.Length >= 8 && node[4..8].ToUpperInvariant() is "GRPF" or "GLPF";
	private bool _lightOnly;
	private int _frames, _ptFrames;
	private double? _errorTestAt;
	private int _errorTestFrame = -1;
	private long _errorTestLast;
	/// <summary>I76_END_MISSION at "Ns" ended the mission once.</summary>
	private bool _endedByHook;
	/// <summary>The missions loaded in this run (I76_ABORT_AT's count): kept across the scene's reloads.</summary>
	private static int _missionLoads;
	/// <summary>Game-space position of the Godot origin (floating origin).</summary>
	private System.Numerics.Vector3 _origin;
	private const float RebaseDistance = 2000f;

	/// <summary>The game's sun as measured in s01.</summary>
	private static readonly System.Numerics.Vector3 GameLight = new(0.9659f, 0.2588f, 0f);

	/// <summary>The mission the menu picked; the scene reloads into it.</summary>
	public static string? NextMission;
	/// <summary>The F9 list's car (an addon .vcf name): the missions it starts, and their replays, are driven in it. A shell launch clears it.</summary>
	public static string? DebugCar;
	/// <summary>The Developer panel's Scene car (MainDev.cs): over --drive's for the missions it starts and their replays; "" is the mission's own. A shell launch or the F9 list clears it.</summary>
	public static string? DevCar;
	/// <summary>A mission launched from the shell failed to build: back to the shell (the form it came from), which shows <paramref name="error"/>.</summary>
	private void BackFromLoadFailure(string error)
	{
		GD.PrintErr($"back to the shell: {error}");
		_lastLoadError = error;
		(_lastLaunch, _launch, _lastResult, _lastTrip, _lastMelee) = (_launch, null, I76.Game.Shell.MissionResult.Quit, null, null);
		_backToMenu = true;
		GetTree().Paused = false;
		HoldGameSound(false);
		GetTree().ReloadCurrentScene();
	}

	/// <summary>The shell launch that started the current mission (null for one named on the command line).</summary>
	private static I76.Game.Shell.ShellLaunch? _launch;
	/// <summary>What the shell is told when it comes back: the launch and how it ended (the original's start-up state).</summary>
	private static I76.Game.Shell.ShellLaunch? _lastLaunch;
	private static I76.Game.Shell.MissionResult _lastResult = I76.Game.Shell.MissionResult.FirstEntry;
	private static I76.Game.Shell.TripResult? _lastTrip;
	private static I76.Game.Shell.MeleeResult? _lastMelee;
	/// <summary>What a roguetrip's job hands back to the shell: won, the kills, the car's damage (RoguetripScreen).</summary>
	private static I76.Game.Shell.RunResult? _lastRun;
	/// <summary>What a network melee hands back to the shell: the standings, or why it did not start.</summary>
	private static I76.Game.Shell.NetResult? _lastNet;
	/// <summary>Why a mission launched from the shell could not be built (a custom map without its terrain, say): the shell says it.</summary>
	private static string? _lastLoadError;
	/// <summary>The typed cheats' buffer: a global of the original, kept for the whole run.</summary>
	private static I76.Sim.Session.CheatTyper _typer = new();
	private EscapeMenu? _menu;
	private System.Func<bool>? _held;
	private bool _endMenuShown;
	private bool _ended;
	/// <summary>This trip mission's field salvage, fed by every non-player car that dies.</summary>
	private I76.Sim.Trip.SalvagePool? _salvage;
	private static bool _menuShown;
	/// <summary>The program was started on a mission (--mission): it has no shell to go back to. Fixed at the first start, so a shell launch's reload is never mistaken for it.</summary>
	private static bool _cmdLine;
	private static bool _cmdLineKnown;

	/// <summary>The loading screen is up and the mission is being built: frames and keys wait.</summary>
	private bool _loading;

	private static bool _buildPrinted;
	private static bool _bugReportOpened;

	/// <summary>For the switch guard (<see cref="SwitchProbe"/>): the install this scene runs, and whether a mission is built and running.</summary>
	internal string? InstallPath => _opt?.Install;
	internal string? MissionName => _opt?.Mission;
	internal bool MissionRunning => _sim is not null && !_loading && !_inMenu;

	/// <summary>A game switch (<see cref="GameSwitch"/>): everything of the running game that lives in statics, as a fresh process has it.</summary>
	internal static void ResetForGameSwitch()
	{
		NextMission = null; DebugCar = null; DevCar = null;
		_launch = null; _lastLaunch = null; _lastResult = I76.Game.Shell.MissionResult.FirstEntry;
		_lastTrip = null; _lastMelee = null; _lastNet = null; _lastLoadError = null; _lastRun = null;
		I76.Game.Shell.CheatMarker.Clear(); _typer = new();
		_menuShown = false; _backToMenu = false;
		_cmdLine = false; _cmdLineKnown = false;
		_checkpoint = null; _retry = null;
	}

	/// <summary>A hand-over between the two games' front ends (<see cref="NitroVisit"/>), after the reset: no start-up movies, as the menu was shown.</summary>
	internal static void SkipStartup() => _menuShown = true;

	/// <summary>The switch guard's end of a mission (Boot/SwitchProbe.cs), as the mission's own end or the escape menu's Abort.</summary>
	internal void EndForProbe(bool won) => EndMission(won);

	/// <summary>A scene has built a world before in this run (so there is a finished one to let go of).</summary>
	private static bool _sceneBuilt;

	public override async void _Ready()
	{
		I76.Game.Editor.SwitchTimer.Mark("scene ready");
		QuietWindow.Early();   // I76_QUIET_WINDOW: the foreground given back, the window to the back, before anything else
		// the port's own text in Godot's controls (the Developer panel and its tooltips, the loading screen's status line, the
		// frame-rate counter, the build line) in Arial, the menus' face, rather than Godot's own: a theme on the root window, which
		// every control without a font of its own inherits and which outlives the scene's reloads
		GetWindow().Theme ??= new Theme { DefaultFont = I76.Game.Net.HudStyle.Bold };
		LoadProfiler.SetMain();
		HoldGameSound(false);   // (a scene left during a load behind the card)
		// capture hook I76_AUDIO_SILENT=1: the Master bus turned down 80 dB at the end of its effects, once a run, so that a capture of the
		// game's sound (I76_AUDIO_REC, a capture effect added after it: multiply its samples by 10000) plays nothing through the speakers
		if (!_audioSilent && System.Environment.GetEnvironmentVariable("I76_AUDIO_SILENT") == "1")
		{
			_audioSilent = true;
			AudioServer.AddBusEffect(0, new AudioEffectAmplify { VolumeDb = -80 });
		}
		PausedClock.StartAudioRec();   // (I76_AUDIO_REC from the run's start)
		LoadProfiler.Mark("scene ready");
		HeapTrim.Configure();
		GcStress.Install();
		MainThread.Mark();
		if (!I76.Game.Editor.EditorSession.Active) Stash.Drop();   // no editor session: nothing to wait for
		LogFile.InstallForced();
		BugReportLog.Install();   // the last lines of the output, for a bug report's log.txt, whether or not the log file is on
		VramWatch.Install(GetTree());   // --log / I76_LOG=1: the log file even where the setting is off
		// the log's first line from us: the build, so a bug report's godot.log says which one it came from
		if (!_buildPrinted)
		{
			_buildPrinted = true;
			GD.Print(BuildInfo.Line);
			RenderBackend.NoteStart(I76.Game.Shell.ShellSettings.Load().Renderer, StartupSettings.D3D12Offered);
			// I76_TARGET_LOG=1 (docs/dev-hooks.md): a line for every Q (target ahead) press this game's session applies (a host's: every seat's)
			if (System.Environment.GetEnvironmentVariable("I76_TARGET_LOG") is { Length: > 0 } and not "0") I76.Sim.Session.SimSession.TargetLog = m => GD.Print(m);
			GD.Print(RenderBackend.Describe());
			if (RenderBackend.Compatibility)
				GD.Print("renderer: Compatibility (OpenGL): SSAO and some finer effects are off (docs/compatibility-renderer.md)");
			// Renderer Auto's own pick for this machine (D3D12 on Windows with an AMD card), from the next start
			var boot = I76.Game.Shell.ShellSettings.Load();
			StartupSettings.PickAtStart(boot.LogFile, boot.Renderer, I76.Game.Shell.MicNames.OpensInput(boot.CbMic), boot.LowLatencyAudio);
			I76.Game.Assets.HiFiAudio.Probe();
		}
		// release.sh, before the export: the terrain's compressed material pack, for builds that cannot compress (World/TerrainMaterials.WritePrebaked)
		if (OS.GetCmdlineUserArgs() is var cl && Array.IndexOf(cl, "--bake-ground-pack") is var bk and >= 0 && bk + 1 < cl.Length)
		{
			SetProcess(false);
			int rc = I76.Game.World.TerrainMaterials.WritePrebaked(cl[bk + 1]) ? 0 : 1;
			GetTree().Quit(rc);
			return;
		}
		_opt = LaunchOptions.Parse(OS.GetCmdlineUserArgs());
		// --bug-report-open ZIP: the report's mission, car and state (once: a scene reload keeps what it set)
		if (_opt.BugReportOpen is { } reportZip && !_bugReportOpened) { _bugReportOpened = true; OpenBugReport(reportZip); }
		// an --install (or I76_INSTALL) that is not a game: say so and stop, rather than fail every frame after (no camera, no world)
		if (_opt.Install is { Length: > 0 } given && !I76.Formats.Vfs.InstallSearch.IsInstall(given))
		{
			GD.PrintErr($"I26: {given} is not an Interstate '76 install (no such folder, or no I76.ZFS / nitro.zfs in it)");
			SetProcess(false);
			GetTree().Quit(1);
			return;
		}
		var first = I76.Game.Shell.ShellSettings.Load();
		FrameLimiter.Apply(first);   // Max FPS and VSync, from the first frame
		FpsOverlay.Apply(GetTree(), first.DevFps);   // Show FPS, over the menus too
		if (QuietWindow.Active) QuietWindow.Apply(first, needsFrames: _opt.Screenshot is not null || FrameProfiler.Enabled);   // I76_QUIET_WINDOW: a window of the size asked for, behind the others
		else WindowApplier.Apply(first, atStart: true);   // Resolution: a saved window size
		I76.Sim.Views.ViewFov.Apply(first.FieldOfView);
		if (VolumetricSupported && CloudsMode(first) == I76.Formats.Imaging.CloudNoise.Volumetric) StartCloudNoise();   // MainClouds.cs: ready before the first sky
		RenderScale.Apply(first);
		if (ShaderSmoke.Requested) { SetProcess(false); AddChild(new ShaderSmoke()); return; }
		SwitchProbe.Install(GetTree());
		// --from-installer: the game data out of a GOG offline installer first, then this scene again on it
		if (_opt.FromInstaller is { } setupExe && !InstallerScreen.CommandLineHandled)
		{
			InstallerScreen.CommandLineHandled = true;
			_installerOnly = true;
			AddChild(new InstallerScreen { AutoInstaller = setupExe, AutoTarget = _opt.InstallerTarget, OnInstalled = _ => GetTree().ReloadCurrentScene() });
			return;
		}
		// both games available: choose one first (an installer-only game is extracted when chosen), then this scene again on it
		if (_opt.Choose)
		{
			_chooser = true; _installerOnly = true;
			ShowChooser();
			return;
		}
		// the saved look (Graphic Detail's 1997 Mode); --1997 forces it on for this run without touching the setting
		// the settings' game (Nitro keeps its own play flags) before any Load or Save; a wrong --install fails later, as before
		try { I76.Game.Shell.ShellSettings.Nitro = _opt.Install is { } profileDir && new GameInstall(profileDir).IsNitro; }
		catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException) { I76.Game.Shell.ShellSettings.Nitro = false; }
		// Opentrack Auto: opentrack started now, once a run, in the tray and without the focus, so it is tracking long before a mission is
		I76.Game.OpenTrackLauncher.AtStartup(I76.Game.Shell.ShellSettings.Load());
		// an install unpacked by an earlier I26 lacks the game's executable: restore it from the GOG installer if one is at hand (an existence check otherwise)
		if (_opt.Install is { Length: > 0 } fixDir)
		{
			var fixExe = I76.Formats.Installers.ExtractionPlaces.AppFolder(OS.GetExecutablePath());
			I76.Formats.Installers.ExeRepair.Repair(fixDir, [fixExe, fixExe is null ? null : System.IO.Path.GetDirectoryName(fixExe), I76.Game.Boot.LaunchOptions.LocalRoot()], GD.Print);
		}
		I76.Formats.Audio.CompanionSounds.Locator = I76.Game.Boot.LaunchOptions.FindI76Install;
		_lookSaved = I76.Game.Shell.ShellSettings.Load().Look1997;
		_opt.Mode1997 |= _lookSaved;
		if (_opt.Install is not null) I76.Game.Editor.EditorSession.Install = new GameInstall(_opt.Install);
		if (_opt.ExportTextures is { } exportDir && _opt.Install is not null) { TextureExport.Run(new GameInstall(_opt.Install), exportDir, _opt.Palette); GetTree().Quit(); return; }
		// I76_EDITOR=<mission>: the map editor on that mission (docs/dev-hooks.md); the shell's Map Editor entry does the same through EditorSession
		if (!I76.Game.Editor.EditorSession.EnvTaken && System.Environment.GetEnvironmentVariable("I76_EDITOR") is { Length: > 0 } editorMission)
		{
			I76.Game.Editor.EditorSession.EnvTaken = true;
			I76.Game.Editor.EditorSession.Begin(editorMission);
			_opt.MissionGiven = true;
		}
		if (!_cmdLineKnown) { _cmdLine = _opt.MissionGiven; _cmdLineKnown = true; }
		// once a run, under the root: sees the engine's exit through (an exit hang of Godot's on Wayland)
		ExitWatchdog.Install(GetTree());
		HitchWatch.Install(GetTree());
		FrameSections.Install(GetTree());
		GcPacer.Install();
		MusicProbe.Install(GetTree());
		Controls.InstallDir = _opt.Install;
		GameKeys.InstallDir = _opt.Install;
		// over the engine's boot splash: this install's loadgame.pcx
		if (_opt.Install is not null) { I76.Game.Shell.ShellSettings.Load(); BootSplash.Show(this, _opt.Install, _opt.Mode1997); }
		// a network melee from the shell's MULTI MELEE forms: the launch says what --host-listen / --connect would
		if (NextMission is not null && _launch is { Kind: I76.Game.Shell.GameKind.Multiplayer, Net: { } nl })
		{
			NextMission = null;
			ApplyNetLaunch(_launch, nl);
		}
		// The original's start-up shows addon\loadscr.pcx while a mission loads ("SOMEWHERE IN THE SOUTHWEST..."); a network game's is up
		// while it hosts or joins, then the same screen goes on through the build
		LoadingScreen? loading = null;
		// a network melee: the server names the arena and the car (MainNet.cs)
		if (_opt.Network && _opt.Install is not null)
		{
			_loading = true;
			AddChild(loading = new LoadingScreen { Install = new GameInstall(_opt.Install), Faithful = _opt.Mode1997, Name = "Loading" });
			await loading.FadeIn();
			BootSplash.Dismiss();
			// a co-op story mission's briefing, as single player's before the mission: each player's own, before hosting or joining, so
			// that nobody's mission waits for it (the server holds a new mission for its first player's inputs, and a late joiner would
			// stand in a running one); Esc skips it
			// (a joiner of a game the roster showed in its lobby, or a host, has it when the mission starts, in StartNetwork)
			// (not again for a co-op game that goes on to its next mission on this connection: StartNetwork plays that one's, MainNetCoop.cs)
			if (_launch is { Kind: I76.Game.Shell.GameKind.Multiplayer, Net: { Coop: true, Connect: not null, InLobby: false } } && !_opt.SkipMovies && _carriedNet is null) await CoopBriefing(_launch.Mission);
			if (!await StartNetwork(loading)) return;
		}
		// the map editor, or a playtest of the map in it: the mission is the editor's, with its edited heights (EditorSession.Prepare)
		if (I76.Game.Editor.EditorSession.Active)
		{
			_opt.Mission = I76.Game.Editor.EditorSession.Mission; _opt.MissionGiven = true; NextMission = null;
			if (I76.Game.Editor.EditorSession.Playtest) { _opt.Drive ??= ""; _opt.Melee = true; }
			else { _opt.Drive = null; _editorMode = true; }
			_opt.NoMusic = true; _opt.SkipMovies = true;
		}
		if (NextMission is { } next)
		{
			_opt.Mission = next; _opt.MissionGiven = true; _opt.Drive ??= _launch?.Car ?? DebugCar ?? ""; NextMission = null;
			// a mission from the Developer panel runs as one from the F9 list: its script, in the panel's car
			if (DevCar is { } devCar) { _opt.Drive = devCar; _opt.Melee = false; }
			// Nitro's melee files (.cbt, .cf2-4, .rac) have no script: they run as an auto melee, as --melee does
			if (_opt.Install is not null && new GameInstall(_opt.Install).FindMission(next) is { } mp && !mp.EndsWith(".msn", System.StringComparison.OrdinalIgnoreCase))
				_opt.Melee = true;
		}
		else if (!_opt.MissionGiven && _opt.Install is not null)
		{
			var install = new GameInstall(_opt.Install);
			// the Nitro Pack's campaign played from the base menu (NitroVisit): a mission's end hands the window back to the base game, a
			// won campaign mission marked done first as the Nitro front end marks it
			if (NitroVisit.Current is not null && install.IsNitro
				&& NitroVisit.HandBackAfter(_lastResult, _lastLaunch is not null, _lastLoadError is not null))
			{
				if (_lastLaunch is { } vl && NitroVisit.MarksDone(_lastResult, vl.Kind)) I76.Game.Shell.NitroProgress.Load(install).MarkDone(vl.Mission);
				_inMenu = true;
				Callable.From(() => GameSwitch.BackFromNitro(GetTree())).CallDeferred();
				return;
			}
			// The original's start-up plays introf01 then credf01 before the shell, at every start (--movie names one instead; Play Options'
			// Skip Intro Movies leaves them out)
			var startup = IntroMovies.Startup(_opt.Movie, _menuShown, _opt.SkipMovies, !_menuShown && I76.Game.Shell.ShellSettings.Load().SkipIntro);
			_menuShown = true; _backToMenu = false;
			_inMenu = true;
			MissionPreload.Cancel("back to the shell");
			var lastNet = _lastNet;
			_lastNet = null;
			var loadError = _lastLoadError;
			_lastLoadError = null;
			I76.Game.Shell.Shell.DropCarriedMusic(GetTree());
			// the last mission's kit stays for the mission chosen again, unless it is over its ceiling or memory is short (World.RestartCache)
			if (MissionBuilder.Kept.Trim())
			{
				if (!I76.Game.Editor.EditorSession.Active) SessionStore.Clear();
				GD.Print($"restart cache: dropped ({MissionBuilder.Kept.Dropped})");
			}
			PlayMovies(install, startup, () => AddChild(new I76.Game.Shell.Shell
			{
				Install = install, Name = "Shell", Faithful = _opt.Mode1997,
				Developer = _opt.Dev || System.Environment.GetEnvironmentVariable("I76_DEV") == "1",
				LastResult = _lastResult, LastLaunch = _lastLaunch, LastTrip = _lastTrip, LastMelee = _lastMelee, LastNet = lastNet, LoadError = loadError, LastRun = _lastRun,
				// the next mission known on a trip screen (salvage, garage, CHOOSE YOUR VEHICLE): its world built beside it (MissionPreload)
				OnPreload = mission => { if (mission is null) MissionPreload.Cancel("the screen left"); else PreloadMission(mission); },
				OnLaunch = l =>
				{
					LoadProfiler.Click();
					MissionBuilder.Trace($"shell: launch {l.Mission}");
					GD.Print($"shell: launch {l.Mission} ({l.Kind})");
					// a checkpoint bookmark's: taken once, for this start (a Replay of it starts the mission over)
					if (l.Resume is { } resume) { l = l with { Resume = null }; ResumeFromBookmark(l, resume); }
					else (_retry, _resumeNotice) = (null, null);
					_launch = l; DebugCar = null; DevCar = null; NextMission = l.Mission; GetTree().ReloadCurrentScene();
				},
				// (none on a visit's Nitro menu: the base game's own menu has it)
				OnEditor = NitroVisit.Active ? null : () =>
				{
					GetNodeOrNull("Shell")?.QueueFree();
					var layer = new CanvasLayer { Name = "EditorPicker", Layer = 40 };
					AddChild(layer);
					layer.AddChild(new I76.Game.Editor.EditorPicker
					{
						Install = install,
						Picked = mission =>
						{
							GD.Print($"shell: map editor on {mission}");
							I76.Game.Editor.EditorSession.Install = install;
							I76.Game.Editor.EditorSession.Begin(mission);
							_launch = null; DebugCar = null; DevCar = null;
							GetTree().ReloadCurrentScene();
						},
						Cancelled = () => { _backToMenu = true; GetTree().ReloadCurrentScene(); },
					});
				},
				OnMissionList = () =>
				{
					GetNodeOrNull("Shell")?.QueueFree();
					AddChild(new MainMenu { Install = install, Name = "Menu", OnBack = () => { _backToMenu = true; GetTree().ReloadCurrentScene(); } });
				},
			}));
			_lastResult = I76.Game.Shell.MissionResult.FirstEntry;
			return;
		}
		// a single-player start in the modern look builds its world on a thread of its own from here, before the card is drawn, under
		// its briefing (briefing_while_loading, docs/deviations.md: as upstream's, the card held a moment, then the briefing while the
		// world builds, a skip or the movie's end kept under "PLEASE STAND BY" until the mission is ready); the rest of the load
		// follows on the main thread once the picture stands still (the port's: never under a playing movie, which it would stutter)
		bool threaded = loading is null && _opt.Install is not null && _opt.Mission is not null
			&& BriefingOverlap.Threaded(_opt.Mode1997, _net is not null || _opt.Network, I76.Game.Editor.EditorSession.Active, _retry is not null);
		string? briefing = threaded ? BriefingDuringLoad() : null;
		// with no briefing to build under, the main thread builds behind the card as the original loads: the thread would only add its
		// queued renderer calls (t01 and t05 1-2 s slower threaded, docs/perf/loadtime.md)
		threaded &= briefing is not null;
		// a world preloaded on a shell screen for this start (MissionPreload): taken, on the threaded path, with or without a briefing;
		// one for another start is cancelled
		MissionPreload.Job? preloaded = null;
		if (loading is null && _opt.Install is not null && _opt.Mission is not null)
		{
			preloaded = BriefingOverlap.Threaded(_opt.Mode1997, _net is not null || _opt.Network, I76.Game.Editor.EditorSession.Active, _retry is not null) ? MissionPreload.Take(PreloadKey()) : null;
			if (preloaded is null) MissionPreload.Cancel("not taken by this start");
			threaded |= preloaded is not null;
		}
		// the load's progress (LoadProgress, the line under PLEASE STAND BY: StandByTag) from 0: the load's stamps move it from here, the build's thread's among them
		if (_opt.Install is not null && _opt.Mission is not null) { I76.Game.Ui.LoadProgress.Begin(); StartErrors.Begin(); }
		BuildJob? job = threaded ? StartBuildJob(preloaded) : null;
		// up, and drawn once, before the build (a threaded build: already going)
		if (_opt.Install is not null && _opt.Mission is not null)
		{
			_loading = true;
			if (loading is null)
			{
				AddChild(loading = new LoadingScreen { Install = new GameInstall(_opt.Install), Mission = _opt.Mission, Faithful = _opt.Mode1997, Name = "Loading", FadeSeconds = I76.Game.Editor.EditorSession.Active ? 0.1 : 0.32 });
				MissionBuilder.Trace("loading card made");
				_cardClock = System.Diagnostics.Stopwatch.StartNew();
				OnNextDraw(() => LoadProfiler.Event("card first frame"));
				await loading.FadeIn();
			}
			MissionBuilder.Trace("loading card up");
			BootSplash.Dismiss(now: true);
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			if (!IsInsideTree()) return;
		}
		// the scene before this one is gone (a restart, the next mission, the shell): its meshes and textures are held by wrappers until a
		// collection, and its native memory stays with the allocator until trimmed; let both go before the next build takes its share
		if (_sceneBuilt && !Stash.Holds) HeapTrim.Run();
		_sceneBuilt = true;
		_worldRoot = new Node3D { Name = "WorldRoot" };
		AddChild(_worldRoot);
		SetupEnvironment();
		_cam = _editorMode ? new I76.Game.Editor.EditorCamera { Name = "Camera", Far = 20000, Near = 0.25f, Fov = 60 } : new FlyCamera { Name = "Camera", Far = 20000, Near = 0.25f, Fov = 60 };
		AddChild(_cam);
		_overlay = new DebugOverlay { Text = OverlayText, Visible = false };   // Ctrl+F3 shows it
		AddChild(_overlay);
		if (GpuTimer.Enabled) AddChild(new GpuTimer { Name = "GpuTimer" });
		if (FrameProfiler.Enabled) AddChild(new FrameProfiler { Name = "FrameProfiler" });

		if (_opt.Install is null)
		{
			var checkedDirs = string.Join("\n", _opt.Checked.Select(d => "    " + d));
			_status = "I26 could not find Interstate '76.\n\n"
				+ "Copy your game folder into the I26 folder as  i76  (and  nitro  for the Nitro Pack),\n"
				+ "or unpack the I26 folder into your game's folder, or put the GOG setup_*.exe next to i26,\n"
				+ "or start it with:  --install <your Interstate '76 folder>\n\n"
				+ "The folder must contain I76.ZFS (or nitro.zfs).\n\nFolders checked:\n"
				+ (checkedDirs.Length > 0 ? checkedDirs : "    (none)");
			GD.PrintErr(_status);
			// the no-install page (Downloads searched, an installer or a game folder picked): with a game, this scene starts again on it
			AddChild(new InstallerScreen { Message = _status, Checked = [.. _opt.Checked], OnInstalled = _ => GetTree().ReloadCurrentScene() });
			return;
		}
		(Load Start, Node3D? World, System.Exception? Error)? built = null;
		if (job is not null && loading is not null)
		{
			built = await BuildBehindCard(job, briefing, loading);
			if (!IsInsideTree()) return;
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			if (!IsInsideTree()) return;
		}
		// the rest of the load: under the briefing it ran already, a few milliseconds a frame (BuildBehindCard, AttachSteps); else here
		if (built is null || !_attachedUnderMovie)
		{
			// straight through, no frame between the steps (the card, PLEASE STAND BY and its line drawn at the load's stamps)
			I76.Game.Ui.LoadProgress.Blocking = loading is not null;
			// behind the card the game's own sounds are held silent (HoldGameSound) until the mission's first picture: the cars'
			// engines and wind, started as they are made, played behind the card and stopped for the effects rehearsal; from tick 0
			// the world itself is held still (AttachSteps) as under a briefing
			if (loading is not null && HoldToFirstPicture) HoldGameSound(true);
			try { await RunSteps(AttachSteps(built, loading), 0); }
			finally { I76.Game.Ui.LoadProgress.Blocking = false; _holdPaused = false; }
		}
		if (!IsInsideTree() || _attachFailed) { HoldGameSound(false); return; }
		MissionBuilder.Trace("effects rehearsal");
		I76.Game.Ui.LoadProgress.Finish();   // the progress full as the card goes
		if (loading is not null && _cardDown)
		{
			// the briefing over and the load done under it: the mission at once (the card was never brought back)
			loading.QueueFree();
			MissionBuilder.Trace("loading card gone");
			await GoAfterFirstPicture(hold: !MovieAfterLoad(built is not null));
			if (!IsInsideTree()) return;
		}
		else if (loading is not null)
		{
			// back out to black with the mission held still, then the briefing or the mission itself
			GetTree().Paused = true;
			MissionBuilder.Trace("loading card: fade out");
			await loading.FadeOut();
			loading.QueueFree();
			MissionBuilder.Trace("loading card gone");
			await GoAfterFirstPicture(hold: !MovieAfterLoad(built is not null));
			if (!IsInsideTree()) return;
		}
		LoadProfiler.Finish(_opt.Mission ?? "-");
		RunLog.Flush();   // (I76_RUN_LOG: the load's lines written now, once)
		if (AuditOn && built is not null) AuditAfter();   // I76_BRIEFING_AUDIT: the first seconds after the briefing (MainBriefing.cs)
		if (LoadProfiler.QuitAfter) QuitSoon();
		_loading = false;
		if (_playtestNote is { } note && _opt.Install is not null) { AddChild(new CheckpointNotice { InstallDir = _opt.Install, Faithful = _mode1997, Text = note, Hold = 4.0, Name = "PlaytestNote" }); _playtestNote = null; }
		ShowResumeNotice();
		ShowHeadTrackNotice();
		// a checkpoint's retry goes on from where it was: the music there, no briefing
		if (_resumed) { ResumeMusic(); return; }
		if (_editorMode) return;
		// The original's start-up plays the mission's briefing (WRLD +0x04) before it starts, and the music after it
		// (a network co-op mission has none: its host's mission runs from the first player in, docs/deviations.md)
		if (NetBriefingAfterLoad()) return;   // a network co-op game's briefing over the built mission, the music after it (MainNetCoop.cs)
		if (built is not null) StartMissionMusic();   // its briefing played over the build
		else if (_builder?.Settings is { Briefing.Length: > 0 } ws && !_opt.SkipMovies && _net is null && MoviePlayer.Find(new GameInstall(_opt.Install), ws.Briefing) is not null)
			MissionMovie(new GameInstall(_opt.Install), ws.Briefing);
		else StartMissionMusic();
	}

	/// <summary>
	/// The mission is over and the player moves on: a win plays the outro
	/// (WRLD +0x11) as the original's start-up does for state 1, then the shell comes
	/// back with the result; anything else goes back as a quit (state 2: the
	/// end menu's or escape menu's Abort Mission).
	/// </summary>
	/// <summary>
	/// The escape menu over the frozen frame: the
	/// world stops (single player), the music plays on. With <paramref name="end"/>,
	/// the mission-end menu instead.
	/// </summary>
	private void OpenMenu((string? Message, bool Cheated)? end = null)
	{
		if (_menu is not null || _ended || _builder?.ActPalette is not { } pal || _opt.Install is null) return;
		// a network game runs on under its menu (the server does not wait); the player's own input is held back instead (SimDriver.InputHeld)
		if (_net is null) GetTree().Paused = true;
		if (GetNodeOrNull<AudioStreamPlayer>("Music") is { } music) music.ProcessMode = ProcessModeEnum.Always;
		// the original flushes the CB queue when the menu opens with the Voice level off
		if (VoiceLevel < 2 && _net is null) _script?.Host.Cb.Kill();
		var mission = _opt.Mission ?? "";
		// no Reconfigure without a trip to go back to, with salvage management off, or in t01, t13 and t17
		bool four = _launch is not { Kind: I76.Game.Shell.GameKind.Trip } || mission.StartsWith("a01", System.StringComparison.OrdinalIgnoreCase)
			|| (I76.Game.Shell.ShellSettings.Load().PlayOptions & 2) != 0 || mission.ToLowerInvariant() is "t01" or "t13" or "t17";
		// the frame the player saw, for a bug report's picture (nothing of the pad is drawn yet); kept while the menu is up
		_menuFrame = GrabFrame();
		var layer = new CanvasLayer { Layer = 50, ProcessMode = ProcessModeEnum.Always, Name = "EscapeMenu" };
		_menu = new EscapeMenu
		{
			BugReport = () => WriteBugReport(_menuFrame),
			Vfs = _builder.Vfs, Palette = pal, InstallDir = _opt.Install, Mission = mission, NoReconfigure = four, Faithful = _mode1997, End = end, Net = _net is not null,
			Roguetrip = _launch is { Roguetrip: true }, RemixLabel = RemixLabel(),
			Live = s => { ApplyAudio(s); ApplyGraphics(s); }, CheatsOff = I76.Game.Shell.CheatMarker.Clear, CanRetry = CanRetry, Developer = DevOn,
			PausedFrame = () => _pit?.MirrorWhilePaused(), PlayFps = () => _fpsRecorder?.Recent,
			SelfDestructRefused = _net is null ? null : () => !I76.Net.Hud.NetMenu.CanSelfDestruct(PlayerDead || _ended, _netHud?.Decided == true),
			CoopNextTitle = NetCoopNextTitle(), CoopLobby = NetCoopHost, CoopReplay = NetCoopHost, CoopWaitHost = end is not null && NetCoopFlow && !NetCoopHost,
			SaveBookmark = CanSaveBookmark ? SaveCheckpointBookmark : null,
			GameSetup = NetMeleeHost ? NetGameSetup : null, ChangeGame = NetChangeGame, GameSetupInLobby = NetCoopHost,
			Closed = o => { layer.QueueFree(); _menu = null; MenuClosed(o); },
		};
		layer.AddChild(_menu);
		AddChild(layer);
	}

	private CanvasLayer? _picture;

	/// <summary>A texture member's picture as it is meant to be seen: opaque (index 255 is a colour here) and the right way up.</summary>
	private Texture2D? Picture(string stem)
	{
		if (_builder?.Resolver?.FindByStem(stem) is not { } m || _builder.Textures?.GetRgba(m) is not { } t) return null;
		var rgba = (byte[])t.Rgba.Clone();
		for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
		var img = Image.CreateFromData(t.Width, t.Height, false, Image.Format.Rgba8, rgba);
		// .map and .m16 rows are stored bottom up (as the handset's are); a .vqm's top down
		if (!m.EndsWith(".vqm", System.StringComparison.OrdinalIgnoreCase)) img.FlipY();
		return ImageTexture.CreateFromImage(img);
	}

	/// <summary>
	/// The map or the notepad (MissionPicture, re-m2): the game paused under it, the music playing on; the map
	/// plays cmap2 and gdsgc26 and stops them when it goes. Any key closes it and then acts as it would.
	/// </summary>
	private int DriverVariant() => GameInstall.DriverVariant(_opt.Mission, _opt.Install is { } i && new GameInstall(i).IsNitro);

	/// <summary>
	/// The modern look's upscale of the map or the notepad from the HD menu art (HdAssets): maps/&lt;stem&gt; or &lt;stem&gt;
	/// (.webp, .png or .jpg), the picture the right way up; null in the 1997 look or when there is none.
	/// </summary>
	private Texture2D? HdPicture(string stem, bool map)
	{
		if (_mode1997 || I76.Game.Shell.HdAssets.LoadImage(I76.Game.Shell.HdAssets.Find(map ? $"maps/{stem}" : stem)) is not { } img) return null;
		img.GenerateMipmaps();
		return ImageTexture.CreateFromImage(img);
	}

	/// <summary>The notepad's hand font (Lee, the install's), hard-edged in the 1997 look; null without an install or the file.</summary>
	private Font? LeeFont()
	{
		if (_opt.Install is null) return null;
		var f = new FontFile { Antialiasing = _mode1997 ? TextServer.FontAntialiasing.None : TextServer.FontAntialiasing.Gray };
		return f.LoadDynamicFont(new I76.Formats.Vfs.GameInstall(_opt.Install).FindFile("Lee_____.ttf") ?? System.IO.Path.Combine(_opt.Install, "Lee_____.ttf")) == Error.Ok ? f : null;
	}

	/// <summary>
	/// I76_REMIX_SAY=ID (docs/dev-hooks.md): that spoken line said once a generated job has opened, for checking it by ear or by its
	/// dump; I76_REMIX_SAY=all: every line the job's moments chose, one after another (each lettered as it plays).
	/// </summary>
	private IEnumerable<I76.Formats.Remix.VoiceLine> RemixSayHook()
	{
		if (System.Environment.GetEnvironmentVariable("I76_REMIX_SAY") is not { Length: > 0 } id) return [];
		if (id != "all") return I76.Formats.Remix.RemixVoice.ById(id) is { } one ? [one] : [];
		return (I76.Formats.Remix.RemixMarks.For(_opt.Mission ?? "")?.Words.Keys ?? Enumerable.Empty<string>()).Select(I76.Formats.Remix.RemixVoice.Of).OfType<I76.Formats.Remix.VoiceLine>();
	}

	/// <summary>The session a remix's opening (the notepad at the start, RemixOpening) was last decided for.</summary>
	private object? _remixOpened;

	/// <summary>
	/// A remix opens on the notepad (docs/remix-missions.md "Briefing"): once a generated mission's first half second has run with
	/// no cut-scene, menu or picture up, the objectives page opens, as a stock mission's briefing presents its objectives; any key
	/// closes it. Single player only (a remix is never a network game). Then each objective as it opens is lettered at the top
	/// of the screen (RemixRadioLine).
	/// </summary>
	private void RemixOpening()
	{
		if (_sim?.Session is not { } session || ReferenceEquals(_remixOpened, session) || _script is null) return;
		if (!I76.Formats.Remix.RemixMarks.IsRemix(_opt.Mission)) { _remixOpened = session; return; }
		// a co-op roguetrip (every machine built the job, its lines with it): the spoken lines lettered as they go on the air; the
		// notepad and the objectives' lettering stay single player's
		if (_net is not null)
		{
			if (_loading) return;
			_remixOpened = session;
			var netLayer = new CanvasLayer { Layer = 30, Name = "RemixRadio" };
			var netLine = new I76.Game.Ui.RemixRadioLine { Lee = LeeFont() };
			netLayer.AddChild(netLine);
			_sim.AddChild(netLayer);
			RemixSpoken(netLine);
			return;
		}
		if (_loading || _inMenu || _menu is not null || _picture is not null || CameraHeld || _script.Host.Now < 0.5) return;
		_remixOpened = session;
		var layer = new CanvasLayer { Layer = 30, Name = "RemixRadio" };
		var line = new I76.Game.Ui.RemixRadioLine { Lee = LeeFont() };
		layer.AddChild(line);
		_sim.AddChild(layer);
		var ob = _script.Host.Objectives;
		int shown = -1;
		var steps = I76.Formats.Remix.RemixMarks.For(_opt.Mission!)?.Steps ?? [];
		void SayOpen()
		{
			// the first objective neither done nor hidden: when it changes, say it, and how far and which way its place is from the
			// player now (docs/remix-missions.md "Finding the places": the stock game has no objective marker on the radar)
			int open = System.Array.FindIndex(ob.Flags, f => (f & (I76.Sim.Missions.Objectives.Hidden | I76.Sim.Missions.Objectives.Succeeded | I76.Sim.Missions.Objectives.Failed)) == 0);
			if (open < 0 || open == shown || !GodotObject.IsInstanceValid(line)) return;
			shown = open;
			string t = I76.Formats.Remix.RemixBuilder.Plain(ob.Text.Objectives[open].Text);
			if (t.Length > 0) t = char.ToUpperInvariant(t[0]) + t[1..];
			if (steps.FirstOrDefault(st => st.Objective == open + 1) is { Objective: > 0 } step && _sim?.World.Player is { } me)
			{
				double[] from = [me.Pos.X, me.Pos.Z], to = [step.At.X, step.At.Y];
				if (System.Math.Sqrt((to[0] - from[0]) * (to[0] - from[0]) + (to[1] - from[1]) * (to[1] - from[1])) > 120)
					t += $" ({I76.Formats.Remix.RemixDirector.Distance(from, to)} {I76.Formats.Remix.RemixDirector.Compass(from, to)})";
			}
			line.Say(t);
		}
		ob.Sound += _ => SayOpen();
		SayOpen();
		RemixSpoken(line);
		foreach (var hook in RemixSayHook()) _script.Host.CbSay(hook.Sound, hook.PlayerSpeaks ? _script.Host.Player : null, 3);
		// a radio clip the install lacks: its words lettered instead (the description's radio.words)
		var words = I76.Formats.Remix.RemixMarks.For(_opt.Mission!)?.Words;
		_script.Host.Cb.Missing += name =>
		{
			if (words is not null && words.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(name), out var w) && GodotObject.IsInstanceValid(line)) line.Say(w);
		};
		// (a capture of the spoken lines runs on without the notepad's key)
		if (I76.Game.Ui.RemixStart.OpensNotepad(_launch is { Roguetrip: true }, System.Environment.GetEnvironmentVariable("I76_REMIX_VOICE_SHOTS") is { Length: > 0 })) OpenPicture(MissionPicture.Kind.Notepad);
	}

	/// <summary>A spoken line on the air (docs/remix-missions.md "Spoken lines"): its words lettered under the objective's, with who says it, whether or not its audio was built.</summary>
	private void RemixSpoken(I76.Game.Ui.RemixRadioLine line)
	{
		// the stock leave-map routine's warnings (its clips, said as the player nears an exit): lettered in the remix's own words
		var leave = _script!.Vm is { } vm ? I76.Game.Ui.RemixLeaveLines.Of(vm.Program) : new Dictionary<string, (string, string)>();
		void Spoken(I76.Sim.Missions.CbRadio.Line l)
		{
			if (!GodotObject.IsInstanceValid(line)) return;
			if (I76.Formats.Remix.RemixVoice.Of(l.Name) is not { } v)
			{
				if (leave.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(l.Name), out var w))
				{
					GD.Print($"[voice] leaving the map: {l.Name} ({w.Item1}): {w.Item2}");
					line.Radio(w.Item1, w.Item2, l.Length);
					Shot(System.IO.Path.GetFileNameWithoutExtension(l.Name), l.Length);
				}
				return;
			}
			GD.Print($"[voice] on the air: {v.Id} ({v.Speaker}, {l.Length:0.00} s): {v.Text}");
			line.Radio(v.Speaker, v.Text, l.Length);
			Shot(v.Id, l.Length);
		}
		void Shot(string id, float seconds)
		{
			// I76_REMIX_VOICE_SHOTS=PREFIX (docs/dev-hooks.md): the screen a second into each spoken line (half way into a shorter one), PREFIX-NNN-ID.png
			if (System.Environment.GetEnvironmentVariable("I76_REMIX_VOICE_SHOTS") is { Length: > 0 } prefix)
			{
				int n = ++_voiceShots;
				GetTree().CreateTimer(System.Math.Min(1.0, seconds * 0.5), processAlways: true).Timeout += () =>
				{
					var path = $"{prefix}-{n:000}-{id}.png";
					GetViewport().GetTexture().GetImage().SavePng(path);
					GD.Print($"[voice] shot {path}");
				};
			}
		}
		_script.Host.Cb.Started += Spoken;
		if (_script.Host.Cb.Current is { } now) Spoken(now);
	}

	/// <summary>Starts building a generated job's spoken lines (RemixVoiceBank) as it loads: single player's and a co-op roguetrip's alike.</summary>
	private void PrepareRemixVoices()
	{
		if (!I76.Formats.Remix.RemixMarks.IsRemix(_opt.Mission) || _builder is null) return;
		I76.Game.Assets.RemixVoiceBank.FindNitro = NitroVisit.FindNitro;
		var said = (I76.Formats.Remix.RemixMarks.For(_opt.Mission!)?.Words.Keys ?? Enumerable.Empty<string>()).ToList();
		if (_net is null) said.AddRange(RemixSayHook().Select(h => h.Sound));
		I76.Game.Assets.RemixVoiceBank.Prepare(_builder.Vfs, said);
	}

	private static int _voiceShots;

	private void OpenPicture(MissionPicture.Kind kind)
	{
		Texture2D? pic;
		string stem;
		// a generated remix's map: the port's sketch with its own marks, never the base mission's painted ones (docs/remix-missions.md)
		var remix = kind == MissionPicture.Kind.Map ? RemixMapPicture.For(_opt.Install, _opt.Mission, _mode1997) : null;
		if (remix is not null) stem = "";
		else if (kind == MissionPicture.Kind.Map)
		{
			// WRLD +0x79 names it; none ("No map specified for this mission"): nothing happens
			if (_builder?.Settings?.Overview is not { Length: > 0 } name) return;
			stem = System.IO.Path.GetFileNameWithoutExtension(name);
		}
		else stem = $"ZNPD6{DriverVariant()}01";
		Texture2D? hd = null;
		if (remix is { } rm) pic = rm.Picture;
		else
		{
			// the install's own first: no picture there, no map (an upscale alone does not make one)
			if (Picture(stem) is not { } low) return;
			hd = HdPicture(stem, kind == MissionPicture.Kind.Map);
			pic = hd ?? low;
		}
		if (_net is null) GetTree().Paused = true;
		if (GetNodeOrNull<AudioStreamPlayer>("Music") is { } music) music.ProcessMode = ProcessModeEnum.Always;
		var layer = new CanvasLayer { Layer = 40, ProcessMode = ProcessModeEnum.Always, Name = "MissionPicture" };
		Font? lee = kind == MissionPicture.Kind.Notepad || remix is not null ? LeeFont() : null;
		// a remix's notes (where its places are, in words, and its job number) under the objectives and along the map's foot
		var notes = I76.Formats.Remix.RemixMarks.IsRemix(_opt.Mission) ? I76.Formats.Remix.RemixMarks.For(_opt.Mission!)?.Notes ?? [] : [];
		var objectives = new List<(string, int)>();
		if (_script?.Host.Objectives is { } ob)
			for (int i = 0; i < ob.Flags.Length; i++) objectives.Add((ob.Text.Objectives[i].Text, ob.Flags[i]));
		var view = new MissionPicture
		{
			What = kind, Picture = pic, Objectives = objectives, Lee = lee,
			Marks = remix?.Marks ?? [], Title = remix?.Title, Routes = remix?.Lines ?? [], Notes = notes, Landmarks = remix?.Landmarks ?? [], Inked = remix?.Inked,
			// the art's pixels kept in both looks (the text is set at the window's scale); an upscale filtered smooth
			TextureFilter = hd is null ? CanvasItem.TextureFilterEnum.Nearest : CanvasItem.TextureFilterEnum.LinearWithMipmaps,
			Closed = k =>
			{
				layer.QueueFree();
				_picture = null;
				GetTree().Paused = false;
				// the key then acts: N on the map swaps to the notepad, M back, Esc the menu
				if (Controls.Pressed(k, "SHOW_MAP")) { if (kind != MissionPicture.Kind.Map) OpenPicture(MissionPicture.Kind.Map); }
				else if (Controls.Pressed(k, "SHOW_NOTEPAD")) { if (kind != MissionPicture.Kind.Notepad) OpenPicture(MissionPicture.Kind.Notepad); }
				else if (k.Keycode == Key.Escape) OpenMenu();
				else Callable.From(() => Input.ParseInputEvent(k)).CallDeferred();
			},
		};
		layer.AddChild(view);
		if (kind == MissionPicture.Kind.Map && _sim?.Audio is { } bank)
			foreach (var (snd, bus) in new[] { ("cmap2.wav", "SFX"), ("gdsgc26.wav", "SFX") })
				if (bank.Get(snd) is { } st) layer.AddChild(new AudioStreamPlayer { Stream = st, Bus = bus, Autoplay = true, ProcessMode = ProcessModeEnum.Always });
		_picture = layer;
		AddChild(layer);
	}

	/// <summary>
	/// A generated job's two label lines for the pause pad (docs/remix-missions.md "Reproducing a job"): the shell's for a roguetrip
	/// or a RANDOM JOB, else read off the built job's description beside it (a remix started from the command line).
	/// </summary>
	private string? RemixLabel()
	{
		if (_launch?.RemixLabel is { Length: > 0 } l) return l;
		if (!I76.Formats.Remix.RemixMarks.IsRemix(_opt.Mission) || GameInstall.UserMissionDir is not { } dir) return null;
		try
		{
			var p = System.IO.Path.Combine(dir, (_opt.Mission ?? "").ToLowerInvariant() + ".job.yaml");
			if (!System.IO.File.Exists(p)) return $"{(_opt.Mission ?? "").ToUpperInvariant()} v{I76.Formats.Remix.RemixBuilder.Version}";
			var spec = I76.Formats.Remix.RemixSpec.Load(p);
			return $"JOB #{spec.Seed}\n({spec.Base} {spec.Objective.Template}) v{I76.Formats.Remix.RemixBuilder.Version}";
		}
		catch (System.Exception ex) when (ex is System.IO.IOException or I76.Formats.Remix.RemixError) { return null; }
	}

	/// <summary>The menu's outcome as the game state it set: resume (5), replay (7; T17's becomes 8), reconfigure (8), abort (2), exit (10).</summary>
	private void MenuClosed(MenuOutcome o)
	{
		_menuFrame = null;
		var settings = I76.Game.Shell.ShellSettings.Load();
		I76.Game.Shell.CheatMarker.Read(settings.PlayOptions);
		if (o == MenuOutcome.Replay && (_opt.Mission ?? "").Equals("t17", System.StringComparison.OrdinalIgnoreCase)) o = MenuOutcome.Reconfigure;
		// a roguetrip's job is played once: Replay leaves it as Abort does (the run counts it lost; docs/remix-missions.md "Roguetrip")
		if (o == MenuOutcome.Replay && _launch is { Roguetrip: true }) o = MenuOutcome.Abort;
		// a mission given on the command line: every outcome but resume and replay ends the program
		if (_cmdLine && _launch is null && o is MenuOutcome.Abort or MenuOutcome.Reconfigure) o = MenuOutcome.Exit;
		switch (o)
		{
			case MenuOutcome.Resume:
			case MenuOutcome.Developer:
			case MenuOutcome.SelfDestruct:
				ApplyPlayOptions(settings);
				SetCheckpointPolicy(settings, resumed: true);   // Checkpoints from Play Options: from the next one on
				if (settings.Look1997 != _lookSaved) { _lookSaved = settings.Look1997; SetMode1997(_lookSaved); }   // 1997 Mode on the Graphic Detail pad, as F2
				GetTree().Paused = false;
				if (o == MenuOutcome.Developer) OpenDevPanel();
				// the network menu's Self Destruct (new car): Ctrl+Del's command, the server's to apply; asked again here, the game ran on under the menu
				if (o == MenuOutcome.SelfDestruct && _net is not null && I76.Net.Hud.NetMenu.SelfDestruct(PlayerDead || _ended, _netHud?.Decided == true) is var c && c != 0) _sim?.Cheat(c);
				break;
			case MenuOutcome.RetryCheckpoint:
				RetryCheckpoint();
				break;
			case MenuOutcome.CoopNext or MenuOutcome.CoopLobby or MenuOutcome.CoopReplay:
				GetTree().Paused = false;
				NetCoopChoose(o);   // the co-op host's choice for the group (MainNetCoop.cs)
				break;
			case MenuOutcome.Replay:
				LoadProfiler.Again("replay");
				_ended = true;
				_checkpoint = null;   // a new attempt
				// the same mission, car and launch kind; a shell launch lost from here goes back to the shell, never to a default mission
				// a mission from the debug list (F9) or the command line has no launch: it replays as itself
				NextMission = _launch?.Mission ?? _opt.Mission;
				if (NextMission is null && !_cmdLine) { _backToMenu = true; _lastResult = I76.Game.Shell.MissionResult.Quit; }
				GetTree().Paused = false;
				GetTree().ReloadCurrentScene();
				break;
			case MenuOutcome.Reconfigure:
				_ended = true;
				_checkpoint = null;
				(_lastLaunch, _launch, _lastResult, _lastTrip, _lastMelee) = (_launch, null, I76.Game.Shell.MissionResult.Reconfigure, null, null);
				_backToMenu = true;
				GetTree().Paused = false;
				GetTree().ReloadCurrentScene();
				break;
			case MenuOutcome.Abort when _net is not null:
				BackFromNetwork(NetRows(), null);   // Leave Match: the tree's exit says goodbye (a host's closes the game for the others)
				break;
			case MenuOutcome.Abort:
				EndMission(false);
				break;
			case MenuOutcome.RestartRun:
				// a roguetrip's RESTART RUN: back to the shell as an abort, where the run starts again from job one instead of counting the job
				I76.Game.Shell.RoguetripScreen.RestartPending = _launch is { Roguetrip: true };
				EndMission(false);
				break;
			case MenuOutcome.Exit:
				GetTree().Quit();
				break;
		}
	}

	/// <summary>The play options the mission uses: Unlim. Ammo for the player's guns, Arcade Phys. as the car's 0x10000.</summary>
	private Func<I76.Game.Sim.Modern.ModernPhysics>? _modernSetup;
	private I76.Game.Sim.Modern.ModernPhysics? _modern;

	/// <summary>The player's car on the modern physics (docs/modern-physics.md) or back on the original's model.</summary>
	private void EnableModern(bool on)
	{
		on &= _sim?.Session.Options.ModernPhysics != false && _sim?.World.Player?.ObjectClass == 1;   // a helicopter flies its own model   // a session may keep to the original's physics (multiplayer)
		if (on && _modern is null && _modernSetup is not null && _car is not null)
		{
			_modern = _modernSetup();
			AddChild(_modern);
			_car.LivePose = _modern.LivePose;
		}
		if (_modern is not null) _modern.Enabled = on;
	}

	private void ApplyPlayOptions(I76.Game.Shell.ShellSettings s)
	{
		if (_sim is not null) _sim.AutoReverse = s.AutoReverse;
		// [port] music_tracks (all: on past track 14), from the next track on
		if (_musicSeq is not null && _musicInstall is not null)
			_musicSeq = new I76.Formats.Audio.MissionMusic(I76.Game.Assets.CdMusic.LastTrack(_musicInstall),
				I76.Formats.Audio.MissionMusic.For(System.Environment.GetEnvironmentVariable("I76_MUSIC_SEQUENCE"), s.MusicTracks != 0), nitro: _musicInstall.IsNitro);
		I76.Game.ForceFeedback.WheelName = s.FfbDevice;
		I76.Game.ForceFeedback.Strength = s.FfbStrength;
		I76.Game.ForceFeedback.UseWheel = s.ForceFeedbackWheel;
		I76.Game.ForceFeedback.Enabled = s.ForceFeedback;
		I76.Game.ForceFeedback.Mode = s.RumbleMode;
		I76.Game.ForceFeedback.PadStrength = s.RumbleStrength;
		I76.Game.Ui.ChaseCrosshair.Enabled = s.ChaseCrosshair;
		I76.Game.Ui.ReticleArt.Drawn = s.CrosshairDrawn;
		I76.Game.ForceFeedback.Held = () => _menu is not null || _picture is not null || _ended || _loading;     // and nothing behind the loading card
		I76.Game.BassShaker.Held = I76.Game.ForceFeedback.Held;
		// Modern Physics, flipped from Play Options as by F7 (EnableModern keeps a network session on the original's)
		if (_modernSetup is not null && s.ModernPhysics != (_modern?.Enabled == true)) EnableModern(s.ModernPhysics);
		// the cheats (Unlim. Ammo / Armor / Chas. Rein.), the Difficulty Level (upstream's ShellSettings.ApplyTo) and Unlim. Ordnance
		if (_sim?.Combat is { } c) PlayOptionsCombat.Apply(s, c);
		// the rules that differ between the original's builds, user://build-rules.cfg (the 1998 build's by default)
		if (_sim?.Combat is { } bc) I76.Game.Shell.BuildRules.Load().Apply(bc, _sim.Script?.Host);
		// the Developer panel's God mode outlasts the options applied again (DevTools.SetGodMode)
		if (_devGod && _sim?.Session is { } gs) I76.Sim.Session.DevTools.SetGodMode(gs, true);
		if (_sim?.World.Player is { } p)
			p.Flags = (s.PlayOptions & 1) != 0 ? p.Flags | I76.Sim.Vehicles.VehicleFlags.LoadBasedCornering : p.Flags & ~I76.Sim.Vehicles.VehicleFlags.LoadBasedCornering;
	}

	/// <summary>
	/// Graphic Detail as this port honours it: Monitor Brightness (+0xc, 3 as
	/// recorded; the 1997 look's transfer curve, MonitorBrightness.CardCurve, the
	/// modern look's brightness 7% a step), Rear Mirror
	/// (+0xd, the mirror's starting mode) and Ext. Instrum. Disp. (+0xe, the
	/// 2D panels outside the cockpit).
	/// </summary>
	private void ApplyGraphics(I76.Game.Shell.ShellSettings s) { foreach (var _ in ApplyGraphicsSteps(s)) { } }

	/// <summary><see cref="ApplyGraphics"/> in parts, a <c>null</c> between them (a mission attaching under its briefing).</summary>
	private IEnumerable<object?> ApplyGraphicsSteps(I76.Game.Shell.ShellSettings s)
	{
		ApplyDevFps(s);
		I76.Game.Assets.MaterialLibrary.ApplyCabinsBehindGlass(s.CabinsBehindGlass);
		I76.Game.Assets.MaterialLibrary.ApplyHoodGloss(s.HoodGloss);
		I76.Game.Sim.ModernFx.ApplyLook(s);
		yield return null;
		// HD Textures: the modern look's textures swapped in place, as a flip of the look does (the 1997 look keeps the originals)
		I76.Game.Assets.HdTextures.WorldSize = s.WorldTextures;
		I76.Game.Assets.HdTextures.CarSize = s.CarTextures;
		I76.Game.Assets.TextureFactory.FastLookSwitch = s.FastLookSwitch;
		_builder?.Textures?.SetHd(!_mode1997 && s.HdTextures);
		yield return null;
		_brightnessLevel = s.Graphics[0xc];
		_nightDial = s.Night;
		I76.Game.World.StationLight.Percent = s.NightStationLight;
		if (_lighting != LightingOf(s)) { _lighting = LightingOf(s); SolveLightingCalibration(); }
		else ApplyLightingCalibration();
		yield return null;
		if (_env1997 is not null)
		{
			_env1997.AdjustmentEnabled = true;
			_env1997.AdjustmentBrightness = 1f;
			_env1997.AdjustmentColorCorrection = CardCurve(s.Graphics[0xc]);
		}
		I76.Game.Sim.OriginalBehavior.Apply(s);   // before the mirror: its far clip is one of them
		I76.Game.Sim.DashLight.Refresh();   // [port] dash_light, live from the Developer panel
		if (_pit is not null) { _pit.MirrorSetting = s.Graphics[0xd]; _pit.ApplySideMirrors(s); _pit.RadarSweep = s.RadarSweep; }
		yield return null;
		_extInstruments = s.Graphics[0xe] != 0;
		_shadowDetail = s.Graphics[0x6];
		_shadowUltra = I76.Game.Shell.ShadowDetailRow.UltraOn(s);   // ShadowUltra.cs
		_ambientOcclusion = s.AmbientOcclusion;
		_terrainShadows = s.TerrainShadows;
		(_haze, _glow, _reflections) = (s.Haze, s.Glow, I76.Game.Shell.AirRows.ReflectionsActive(s));
		I76.Game.Sim.SmokeLight.Apply(s.SmokeLighting, _mode1997);
		I76.Game.World.HeatShimmer.Apply(s.HeatShimmer, _mode1997, I76.Game.Shell.HeatStrengthRow.Factor(s.HeatStrength));
		I76.Game.World.RoadDetail.Apply(s.RoadDetail, s.RoadDetailStrong);
		_terrainDetail = s.Graphics[0x2];
		_antialias = s.Graphics[0x8];
		MouseCamera.Apply(s);
		FrameLimiter.Apply(s);
		I76.Sim.Views.ViewFov.Apply(s.FieldOfView);
		RenderScale.Apply(s);
		yield return null;
		// [port] target_fps: the 3D scale lowered while the graphics card holds the frame rate under it (off by default)
		_fpsRecorder?.Apply(s);
		if (s.TargetFps > 0) { if (_frameTarget is null) AddChild(_frameTarget = new FrameTargetNode()); _frameTarget.Reset(s); }
		else if (_frameTarget is not null) { _frameTarget.QueueFree(); _frameTarget = null; }
		_vegetation = s.Vegetation;
		float vegDensity = I76.Formats.Vegetation.VegetationDensity.Factor(s.VegetationDensity);
		if (vegDensity != VegetationNode.DensityFactor)
		{
			VegetationNode.DensityFactor = vegDensity;
			if (_veg is not null && _vegLevel > 0) { _veg.SetLevel(_vegLevel); if (_loaded) _veg.Prewarm(); }
		}
		_drawChoice = s.DrawDistanceChoice;
		yield return null;
		ApplyDrawDistance();
		yield return null;
		foreach (var step in ApplyModernQualitySteps()) yield return step;
		yield return null;
		ApplySoftware(s);   // MainSoftware.cs
	}

	/// <summary>
	/// The multisampling in a look: the Anti-Aliasing row's in the modern one; in the 1997 look the same unless [port] aa_1997 is off
	/// (the 3D card drew none) or the Software renderer draws (its 480-line palette grid), docs/deviations.md "Anti-aliasing (1997 look)".
	/// </summary>
	private Viewport.Msaa Msaa1997(bool look1997) =>
		look1997 && (!I76.Game.Sim.OriginalBehavior.Antialias1997 || SoftwareLook.Active) ? Viewport.Msaa.Disabled : RenderScale.Msaa(_antialias, RenderBackend.Compatibility);

	// Graphic Detail's rows that trade the modern look's cost: Shadow Detail (+0x6: Off, Low, High), Terrain Detail
	// (+0x2: Low, High), Anti-Aliasing (+0x8, the port's: Off, 2x, 4x), Ambient Occlusion (the port's). The 1997 look ignores them.
	private int _shadowDetail = 1, _terrainDetail = 0, _antialias = 1, _vegetation = 1;
	private bool _ambientOcclusion;
	private int _terrainShadows;   // Terrain Shadows (TerrainShadowsRow), the port's, World
	// Haze, Glow and Reflections (the port's, World and Effects; EnvExtras), Off by default
	private int _haze, _glow;
	private bool _reflections;
	private AerialHaze? _aerialHaze;

	/// <summary>
	/// The modern look's quality settings (docs/perf/plan.md): Shadow Detail Low is the sun's shadow map in two splits to
	/// 600 m, High in four to 1500 m, Off none; Ambient Occlusion is the SSAO, a row of its own (it makes the depth pre-pass
	/// draw every surface's normals, the terrain's whole material for them: 5 ms of a 17 ms frame at 3440x1440 on a 1080 Ti);
	/// Terrain Detail Low leaves out the 1.25 m level near the camera; Anti-Aliasing is the MSAA. Then the I76_* overrides (RenderTweaks).
	/// </summary>
	private void ApplyModernQuality() { foreach (var _ in ApplyModernQualitySteps()) { } }

	/// <summary><see cref="ApplyModernQuality"/> in parts, a <c>null</c> between them (SetMode1997Steps under a briefing).</summary>
	private IEnumerable<object?> ApplyModernQualitySteps()
	{
		if (_mode1997 || _sun is null) yield break;
		_sun.ShadowEnabled = _shadowDetail > 0;
		var (splits, reach) = ShadowReach.For(_shadowDetail);
		_sun.DirectionalShadowMode = splits == 4 ? DirectionalLight3D.ShadowMode.Parallel4Splits : DirectionalLight3D.ShadowMode.Parallel2Splits;
		_sun.DirectionalShadowMaxDistance = reach;
		ApplyShadowUltra();   // ShadowUltra.cs
		UpdateDrops();
		MissionBuilder.Trace("quality: shadows");
		yield return null;
		_modernEnv.SsaoEnabled = _ambientOcclusion && !RenderBackend.Compatibility;   // Compatibility has no SSAO
		if (_builder?.Terrain is { } t) t.FinestLevel = _terrainDetail > 0 ? 0 : 1;
		if (_msaaAhead is not null) _msaaAhead = RenderScale.Msaa(_antialias, RenderBackend.Compatibility);
		else GetViewport().Msaa3D = RenderScale.Msaa(_antialias, RenderBackend.Compatibility);
		World.VegShaders.SetCoverage(World.VegShaders.CoverageFor(_antialias));   // the plants' alpha-to-coverage at 4x and 8x
		RenderTweaks.ApplyModern(_modernEnv, _sun, GetViewport());
		EnvExtras.Apply(_modernEnv, _glow, _reflections, IsCard(_lighting) ? (float)I76.Formats.Imaging.LightingCalibration.Headroom : 1f);
		if (EnvExtras.HazeLevel(_haze) > 0 && _aerialHaze is null) { AddChild(_aerialHaze = AerialHaze.Create()); ApplyDrawDistance(); }
		if (_aerialHaze is not null) _aerialHaze.Level = _haze;
		MissionBuilder.Trace("quality: msaa, tweaks");
		yield return null;
		if (_builder?.Terrain is { } tc) tc.CasterReach = ShadowReach.CasterReach(_sun.DirectionalShadowMaxDistance);   // after the I76_SHADOW_DIST hook
		World.TerrainShade.Set(World.TerrainShade.TexelFor(_terrainShadows), false, _sun.ShadowEnabled ? _sun.DirectionalShadowMaxDistance : 0f);
		UpdateVegetation();
	}

	private VegetationNode? _veg;
	private int _vegLevel = -1;
	/// <summary>The plants made on a worker for the level they were made at (SetMode1997Steps, a mission attaching under its briefing), for UpdateVegetation to take.</summary>
	private (VegetationNode? Node, int Level)? _vegAhead;
	/// <summary>The mission is built and its first tick done: from now on a vegetation (re)build places its near chunks at once.</summary>
	private bool _loaded;

	/// <summary>
	/// The modern look's plants (docs/modern-vegetation.md) at Graphic Detail's Vegetation (I76_VEG over it): made the
	/// first time the modern look shows with them on (a 1997 start makes none until the switch), hidden in the 1997 look.
	/// </summary>
	private void UpdateVegetation()
	{
		// the placed trees (Seminole's pines) are the map's, not the setting's: tinted for the ground once the modern look shows
		if (!_mode1997 && _builder is { ModernReady: true } tb) tb.Scenery?.Trees.Show(tb);
		MissionBuilder.Trace("trees shown");
		int level = VegetationNode.LevelFor(_vegetation);
		if (_mode1997 || level == 0)
		{
			if (_veg is not null) { if (level == 0 && _vegLevel != 0) _veg.SetLevel(0); _veg.Visible = false; }
			if (level == 0) _vegLevel = 0;
			return;
		}
		if (_veg is null)
		{
			if (_builder is not { ModernReady: true } b || b.Terrain?.Surface is null) return;
			_veg = _vegAhead is { } ahead && ahead.Level == level ? ahead.Node : VegetationNode.Create(b, level);
			_vegAhead = null;
			if (_veg is null) return;
			_worldRoot.AddChild(_veg);
			MissionBuilder.Trace("veg: in tree");
			_vegLevel = level;
			_status += "\n" + _veg.Stats;
			if (_loaded) _veg.Prewarm();
			return;
		}
		if (level != _vegLevel) { _veg.SetLevel(level); _vegLevel = level; if (_loaded) _veg.Prewarm(); }
		_veg.Visible = true;
	}

	private bool _extInstruments = true;
	/// <summary>TextureFactory.KeepAhead has textures left to take (a new scene starts with it on).</summary>
	private bool _keepAhead = true;
	private FrameTargetNode? _frameTarget;
	private PlayFpsRecorder? _fpsRecorder;
	private int _skippedTick = int.MinValue;

	/// <summary>The Voice level last applied (8 until audio is set).</summary>
	public static int VoiceLevel { get; private set; } = 8;

	/// <summary>The audio levels on their buses: Music, SFX and Voice, level 1 off, 8 as recorded; Music 2 dB a step, SFX and Voice the original's 4 dB per halving (AudioLevels); the driver's cues at the SFX level. Makes the buses (AudioMix) the first time.</summary>
	public static void ApplyAudio(I76.Game.Shell.ShellSettings s)
	{
		// the buses sum past full scale (an explosion over the engine peaks at +18 dB, ordinary driving at +1): with nothing on
		// Master the output stage hard-clips them, which is a crackle, loudest on headphones. A look-ahead limiter keeps the peak under -1 dB
		if (!Enumerable.Range(0, AudioServer.GetBusEffectCount(0)).Any(e => AudioServer.GetBusEffect(0, e) is AudioEffectHardLimiter))
			AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = AudioMix.CeilingDb, PreGainDb = 0f, Release = 0.1f }, 0);
		foreach (var (name, send) in AudioMix.Buses)
		{
			if (AudioServer.GetBusIndex(name) >= 0) continue;
			AudioServer.AddBus();
			int i = AudioServer.BusCount - 1;
			AudioServer.SetBusName(i, name);
			AudioServer.SetBusSend(i, send);
		}
		void Level(string name, float db, bool off)
		{
			int i = AudioServer.GetBusIndex(name);
			AudioServer.SetBusMute(i, off);
			AudioServer.SetBusVolumeDb(i, db);
		}
		I76.Game.Net.CbVoice.Active?.ApplyMic(s.CbMic);
		I76.Game.Assets.HiFiAudio.Enabled = s.HiFiAudio;
		AudioServer.SetBusMute(0, LaunchOptions.Muted);   // --mute
		Level(AudioMix.Music, (s.Audio[0] - 8) * 2f, s.Audio[0] < 2);
		Level(AudioMix.Sfx, AudioLevels.EffectDb(s.Audio[1]), s.Audio[1] < 2);
		Level(AudioMix.Voice, AudioLevels.EffectDb(s.Audio[2]), s.Audio[2] < 2);
		Level(AudioMix.Cues, AudioLevels.EffectDb(s.Audio[1]), s.Audio[1] < 2);   // the driver's cues at the SFX level
		VoiceLevel = s.Audio[2];
		ApplyEq(AudioMix.Sfx, s.GameEq, I76.Formats.Audio.SoundEq.GameDefault);
		ApplyEq(AudioMix.Cues, s.GameEq, I76.Formats.Audio.SoundEq.GameDefault);   // the driver's cues were effects on SFX: game_eq stays on them
		ApplyEq(MovieBus(), s.MovieEq, I76.Formats.Audio.SoundEq.MovieDefault);
		ApplyOutput(s);
		if (_soundHeld) HoldGameSound(true);   // a bus made during a load behind the card
		AudioWatch.Attach();   // (I76_AUDIO_WATCH: its captures on the buses, once)
	}

	/// <summary>The movies' bus (into Master at 0 dB: the levels do not reach the movies, as in the original), made with its EQ the first time.</summary>
	public static string MovieBus()
	{
		const string name = "Movie";
		if (AudioServer.GetBusIndex(name) >= 0) return name;
		AudioServer.AddBus();
		int i = AudioServer.BusCount - 1;
		AudioServer.SetBusName(i, name);
		AudioServer.SetBusSend(i, "Master");
		ApplyEq(name, I76.Game.Shell.ShellSettings.Load().MovieEq, I76.Formats.Audio.SoundEq.MovieDefault);
		return name;
	}

	/// <summary>
	/// [port] game_eq or movie_eq on a bus: a low and a high shelf at its head, bypassed for "off". Shelves, not Godot's
	/// ten-band EQ: that one measured +3.3 dB at its centres and +0.3 to +1.6 between them with every band at 0.
	/// </summary>
	private static void ApplyEq(string bus, string text, string defaults)
	{
		int b = AudioServer.GetBusIndex(bus);
		if (b < 0) return;
		var shelves = I76.Formats.Audio.SoundEq.Parse(text, defaults);
		var (low, lowAt) = BusEffect<AudioEffectLowShelfFilter>(b, "eq_low", 0);
		var (high, highAt) = BusEffect<AudioEffectHighShelfFilter>(b, "eq_high", 1);
		if (shelves is { } sh)
		{
			var (l, h) = sh;
			low.CutoffHz = l.Hz; low.Gain = l.GodotGain;
			high.CutoffHz = h.Hz; high.Gain = h.GodotGain;
		}
		AudioServer.SetBusEffectEnabled(b, lowAt, shelves is not null);
		AudioServer.SetBusEffectEnabled(b, highAt, shelves is not null);
	}

	/// <summary>The bus's effect of that name (made at <paramref name="at"/> the first time) and where it is.</summary>
	private static (T Effect, int At) BusEffect<T>(int bus, string name, int at) where T : AudioEffect, new()
	{
		for (int k = 0; k < AudioServer.GetBusEffectCount(bus); k++)
			if (AudioServer.GetBusEffect(bus, k) is T e && e.ResourceName == name) return (e, k);
		at = Math.Min(at, AudioServer.GetBusEffectCount(bus));
		AudioServer.AddBusEffect(bus, new T { ResourceName = name }, at);
		return ((T)AudioServer.GetBusEffect(bus, at), at);
	}

	/// <summary>Audio Control's Output and LFE Level (and [port] tactile_eq, crossover, lfe_engine and the other sources), live.</summary>
	public static void ApplyOutput(I76.Game.Shell.ShellSettings s)
	{
		// Output and LFE Level: the shaker signal (BassShaker); mixed into stereo, the effects' bass under the crossover boosted by the level's
		// share once more. Godot's low shelf gives the square of its gain well below the corner and the gain itself at it (measured:
		// gain 2 is 4.0x at 20 Hz, 2.0x at the corner, 1.0x at 1 kHz), so it takes the factor's square root
		var output = s.Output;
		float crossover = I76.Formats.Input.AudioOutputs.ClampCrossover(s.Crossover);
		I76.Game.BassShaker.Apply(output, s.LfeLevel, I76.Formats.Input.TactileEq.Parse(s.TactileEq), crossover, s.LfeSources);
		int sfx = AudioServer.GetBusIndex("SFX");
		if (sfx < 0) return;
		var (low, shelf) = BusEffect<AudioEffectLowShelfFilter>(sfx, "lfe_boost", int.MaxValue);
		low.CutoffHz = crossover;
		low.Gain = MathF.Sqrt(I76.Formats.Input.AudioOutputs.BassBoost(s.LfeLevel));
		AudioServer.SetBusEffectEnabled(sfx, shelf, !I76.Formats.Input.AudioOutputs.Discrete(output) && I76.Formats.Input.AudioOutputs.Tactile(s.LfeLevel));
	}

	private void EndMission(bool won)
	{
		if (_ended) return;
		_ended = true;
		_checkpoint = null;   // the attempt is over, won or abandoned
		// a melee or scenario: NSCR.DAT's row and the car's mass go back with it
		_lastMelee = null;
		if (_launch is { Kind: I76.Game.Shell.GameKind.AutoMelee or I76.Game.Shell.GameKind.Scenario } ml && _sim?.World.Player is { } mp)
		{
			var game = _script?.Melee;
			int deaths = game?.PlayerDestroyed == true || I76.Sim.Damage.DamageModel.IsDead(mp) ? 1 : 0;
			_lastMelee = new I76.Game.Shell.MeleeResult(ml.Driver, ml.Model, deaths, game?.Kills ?? 0, game?.Score ?? 0, won, mp.P.Mass);
		}
		// a roguetrip's job: won or not, the player's kills, the car's damage to carry into the next (docs/remix-missions.md "Roguetrip")
		_lastRun = null;
		if (_launch is { Roguetrip: true } && _sim?.World.Player is { } rp)
		{
			// (civilians, nobody's cars, apart: recorded, no penalty; docs/remix-missions.md "Civilian traffic")
			var (kills, civilians) = _sim.Script is { } ks ? I76.Sim.Missions.RemixKills.Count(ks.Host.Entities.Where(e => e.Vehicle is not null), rp) : (0, 0);
			// how it ended, for the run's bust rule and the debrief page: the failure line (none: walked away), the objectives as they stood
			int fm = _script?.Host.End is { Success: false } fe ? fe.FailMessage : -1;
			bool aborted = !won && _script?.Result is null;
			string why = aborted ? "You walked away from the job."
				: !won && _objectives is { } ft && fm >= 0 && fm < ft.Failures.Count ? ft.Failures[fm] : "";
			var obs = new List<(string, bool, bool)>();
			if (_objectives is { } ot && _script?.Host.Objectives is { } of)
				for (int i = 0; i < ot.Objectives.Count && i < of.Flags.Length; i++)
				{
					if ((of.Flags[i] & I76.Sim.Missions.Objectives.Hidden) != 0) continue;
					obs.Add((I76.Formats.Remix.RemixBuilder.Plain(ot.Objectives[i].Text), (of.Flags[i] & I76.Sim.Missions.Objectives.Succeeded) != 0, (of.Flags[i] & I76.Sim.Missions.Objectives.Failed) != 0));
				}
			// a won job's wrecks: the trip's thinning, without the stock mission's own scripted salvage
			// (its .fsi); the job's prize (its lead car's best part, at challenge 1.0 and over) beside them, never in the red
			List<I76.Sim.Trip.SalvageItem>? items = null;
			if (won && _salvage is { } rpool && _builder?.Vfs is { } rvfs)
			{
				try
				{
					var rng = new System.Random();
					items = rpool.Finish(n => n.EndsWith(".fsi", System.StringComparison.OrdinalIgnoreCase) ? null : rvfs.TryRead(n), () => rng.Next(0x8000));
					if (items is not null) items.AddRange(I76.Formats.Remix.RemixRun.JobPrize(I76.Formats.Remix.RemixRun.Stem).Select(k => new I76.Sim.Trip.SalvageItem(k, I76.Sim.Trip.SalvageItem.Prize, true)));
				}
				catch (System.Exception ex) { GD.PrintErr($"roguetrip salvage: not taken: {ex.Message}"); }
			}
			_lastRun = new I76.Game.Shell.RunResult(won, kills, I76.Sim.Trip.RunCarry.Capture(rp))
			{
				FailMessage = fm, PlayerDead = PlayerDead || I76.Sim.Damage.DamageModel.IsDead(rp), Aborted = aborted, Why = why, Objectives = obs,
				Salvage = items, Parts = I76.Sim.Trip.CarState.Capture(rp), Civilians = civilians,
			};
			GD.Print($"remix: roguetrip job ended: {(won ? "won" : aborted ? "walked away" : $"failed on line {fm + 1}")}, {kills} kills{(civilians > 0 ? $", {civilians} civilians" : "")}{(items is null ? "" : $", {items.Count} salvage items")}");
			_salvage = null;   // the trip's own salvage hand-back below is the trip's alone
		}
		_lastLaunch = _launch;
		_launch = null;
		_lastResult = won ? I76.Game.Shell.MissionResult.Won : I76.Game.Shell.MissionResult.Quit;
		// a won trip mission hands back the car's state and the thinned salvage (T12 writes nothing)
		_lastTrip = null;
		if (won && _salvage is { } pool && _builder?.Vfs is { } vfs && _sim?.World.Player is { } p)
		{
			// (a failure here goes on without the salvage: the mission is over either way, and _ended keeps the menu shut)
			try
			{
				var rng = new System.Random();
				var items = pool.Finish(vfs.TryRead, () => rng.Next(0x8000));
				_lastTrip = new I76.Game.Shell.TripResult(items is null ? null : I76.Sim.Trip.CarState.Capture(p), items);
				GD.Print($"field salvage: {(items is null ? "none (no state written)" : $"{items.Count} items: " + string.Join(' ', items.Select(i => $"{i.Name}:{i.Health}")))}");
			}
			catch (System.Exception ex) { GD.PrintErr($"field salvage: not taken: {ex}"); }
		}
		_backToMenu = true;
		// a mission given on the command line has no shell to go back to: every state but replay ends the program
		// Reloading would only build the same mission again, its frame count from 0, so a melee whose player
		// dies started over five seconds later and a capture never reached --quit-after.
		bool commandLine = _cmdLine && _lastLaunch is null;
		void Back()
		{
			GetTree().Paused = false;
			if (commandLine)
			{
				GD.Print($"mission over ({(won ? "won" : "quit")}) at frame {_frames}: a command-line mission ends the program");
				GetTree().Quit();
			}
			else GetTree().ReloadCurrentScene();
		}
		if (won && !_opt.SkipMovies && _builder?.Settings is { Outro.Length: > 0 } ws && _opt.Install is { } dir)
		{
			GetNodeOrNull<AudioStreamPlayer>("Music")?.Stop();
			GetTree().Paused = true;
			try { PlayMovies(new GameInstall(dir), [ws.Outro], Back); }
			catch (System.Exception ex) { GD.PrintErr($"movie {ws.Outro}: not played: {ex}"); Back(); }
		}
		else Back();
	}

	/// <summary>An input recording (I76_INPUT), or null with the reason printed when it cannot be read.</summary>
	private static I76.Sim.Session.InputTrace? LoadReplay(string path)
	{
		try { using var r = System.IO.File.OpenText(path); return I76.Sim.Session.InputTrace.Read(r); }
		catch (System.Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or System.FormatException or System.UnauthorizedAccessException)
		{ GD.PrintErr($"input replay {path}: not read: {ex.Message}"); return null; }
	}

	/// <summary>A dev or capture launch (--mission on the command line, --quit-after, --screenshot): no one is there to see a fallback.</summary>
	private bool ScriptedLaunch => _opt.QuitAfter > 0 || _opt.Screenshot is not null || (_opt.MissionGiven && _launch is null && NextMission is null && DebugCar is null && DevCar is null);

	/// <summary>
	/// The mission made drivable (MissionSetup): every placed car simulated,
	/// the player's at its placement (or the requested car), and the mission
	/// script running the rest unless --ai says otherwise.
	/// </summary>
	private void SpawnCar(string requested) { foreach (var _ in SpawnCarSteps(requested)) { } }

	/// <summary>
	/// <see cref="SpawnCar"/> as steps (a <c>null</c> between them: where a caller with a frame budget may let a frame be drawn,
	/// AttachSteps under the briefing); run straight through it is SpawnCar.
	/// </summary>
	private IEnumerable<object?> SpawnCarSteps(string requested)
	{
		if (_net is not null && _netAccept is { } accept) { SpawnNetwork(accept); yield break; }
		// capture hook I76_ADDON_CARS=a.vcf,b.vcf (paths): those car files in the addon overlay under their file names (a saved variant to --drive)
		if (System.Environment.GetEnvironmentVariable("I76_ADDON_CARS") is { Length: > 0 } addons)
			foreach (var path in addons.Split(',', System.StringSplitOptions.RemoveEmptyEntries)) AssetVfs.Addon[System.IO.Path.GetFileName(path)] = System.IO.File.ReadAllBytes(path);
		// capture hook I76_VCF_SWAP=car.vcf:old=new,old=new (weapon files without the .gdf): that car with other weapons, each
		// WEPN's fixed name field rewritten (a text replace changed the file's length with a shorter name and broke its chunks)
		if (System.Environment.GetEnvironmentVariable("I76_VCF_SWAP")?.Split(':', 2) is { Length: 2 } swap && _builder!.Vfs.TryRead(swap[0]) is { } swapped)
		{
			var pairs = swap[1].Split(',', System.StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=')).Where(x => x.Length == 2)
				.GroupBy(x => x[0], System.StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last()[1], System.StringComparer.OrdinalIgnoreCase);
			AssetVfs.Addon[swap[0]] = I76.Formats.Bwd2.Bwd2File.WithWeapons(swapped, pairs);
		}
		// a car asked for that the install does not have: a scripted run stops (it would run on with no player, no chase camera), else the mission's own car
		if (MissingCarPolicy.FileName(requested) is { } carFile)
		{
			var carOutcome = MissingCarPolicy.Decide(requested, _builder!.Vfs.Locate(carFile) is not null, ScriptedLaunch);
			if (carOutcome != MissingCarPolicy.Outcome.Load)
			{
				var carMsg = MissingCarPolicy.Message(carFile, $"the install ({_opt.Install}) or the addon overlay", carOutcome);
				if (carOutcome == MissingCarPolicy.Outcome.Fail) { GD.PrintErr(carMsg); SetProcess(false); GetTree().Quit(2); yield break; }
				GD.PushWarning(carMsg); GD.Print(carMsg);
				requested = ""; _opt.Drive = "";
			}
		}
		var w = _builder!.World!;
		// I76_INPUT=file: a recorded run replayed from the mission's start, on its seed and rate (not a checkpoint's retry)
		var replay = _retry is null && System.Environment.GetEnvironmentVariable("I76_INPUT") is { Length: > 0 } replayPath ? LoadReplay(replayPath) : null;
		// srand(time(NULL)) at each mission's start, as the original (RandSeed); --seed N or [port] seed fixes it
		uint randSeed = replay?.Seed ?? I76.Sim.Rng.RandSeed.Pick(_opt.FixedSeed);
		_randSeed = randSeed;
		GD.Print($"mission {_opt.Mission}: rand seed {randSeed}{(replay is not null ? " (the input replay's)" : _opt.FixedSeed is null ? " (clock)" : "")}");
		// a bug report's state reopened (--bug-report-open): its melee roster, so the snapshot's build matches the session's
		System.Collections.Generic.List<string>? roster = _reportRoster is { } reported ? reported
			: _launch is { Kind: I76.Game.Shell.GameKind.AutoMelee } ml ? ml.Opponents.Select(o => o.Car).ToList()
			// I76_MELEE_OPPONENTS=a.vcf,b.vcf: --melee with those opponents, for captures of a fight
			: _opt.Melee ? [.. (System.Environment.GetEnvironmentVariable("I76_MELEE_OPPONENTS") ?? "").Split(',', System.StringSplitOptions.RemoveEmptyEntries)] : null;
		// the simulation's world (no engine calls) on a worker: under a playing briefing the main thread goes on drawing it meanwhile
		var origin = _origin;
		bool scriptAi = _opt.Ai == "script";
		// Trip+'s rules (the play fork's; docs/deviations.md "Trip+"): the trip launch's, or a reopened bug report's state's; null for the original's
		var tripPlus = TripPlusRules(roster is not null);
		// the smarter opponents (the play fork's; docs/deviations.md "Smarter opponents"): a retry's or a reopened report's, else the settings'
		var smartAi = replay?.SmartAi ?? SmartAiRule();
		var setupJob = I76.Game.Boot.Beside.Run(() => I76.Sim.Missions.MissionSetup.Build(_builder.Vfs, w, _builder.Assembler!, requested, origin, script: scriptAi,
			rand: new I76.Sim.Rng.CrtRand(randSeed), melee: roster,
			// one player at one machine: the poems may come in any order (from the same seed, so a run repeats)
			seed: unchecked((int)randSeed), tripPlus: tripPlus, smartAi: smartAi));
		yield return setupJob;
		var setup = setupJob.GetAwaiter().GetResult();
		MissionBuilder.Trace("spawn: sim world set up");
		var world = setup.World;
		// solid cliffs ([port] solid_cliffs; docs/deviations.md "Solid cliffs"): the player's setting as the mission starts, an input
		// replay's recorded rule (a restored checkpoint or bug report goes on under its snapshot's rule instead: SimSession.Restore)
		world.SolidCliffs = replay?.SolidCliffs ?? I76.Game.Shell.ShellSettings.Load().SolidCliffs;
		_devStart = world.Player is { } startCar ? (startCar.Pos.X, startCar.Pos.Z, I76.Sim.Session.DevTools.HeadingOf(startCar.Rot.Forward)) : null;
		// the session (the simulation's own objects: no engine resource) and the install's identity for its snapshots (the install's
		// files read and hashed) made on a worker, the main thread's settings read here first
		var rate = _retry is { } retryOf ? I76.Sim.Save.SnapshotHeader.Read(retryOf.Snapshot).Rate
			: I76.Sim.Session.SimRate.FromLabel(replay?.Rate ?? I76.Game.Shell.ShellSettings.Load().SimRate);   // a checkpoint's retry runs at the checkpoint's rate
		var build = new I76.Sim.Save.SessionBuild
		{
			// what the mission was built from, which its snapshots carry and a restore checks (docs/savestate.md)
			Mission = (_opt.Mission ?? "").ToLowerInvariant(),
			Car = string.IsNullOrEmpty(requested) ? null : requested, Script = _opt.Ai == "script", Melee = roster, TripPlus = tripPlus, SmartAi = smartAi,
		};
		string? installDir = _opt.Install, missionName = _opt.Mission ?? "";
		I76.Sim.Session.SimSession session = null!;
		var making = I76.Game.Boot.Beside.Run(() =>
		{
			if (installDir is not null) build = build with { Install = I76.Sim.Save.SessionBuild.InstallIdentity(new GameInstall(installDir), missionName) };
			session = new I76.Sim.Session.SimSession(setup, I76.Sim.Session.SessionOptions.SinglePlayer, rate) { Build = build };
		});
		yield return making;
		making.GetAwaiter().GetResult();
		yield return null;
		I76.Game.Sim.SimClock.Rate = session.Rate;
		GD.Print($"sim rate: {session.Rate.Label} Hz, tick {session.TickSeconds.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)} s");
		// a trip mission: the car's carried damage (the vsf, applied at load in trip games), and its salvage pool
		if (_launch is { Kind: I76.Game.Shell.GameKind.Trip } tl && tl.Mission.StartsWith("t", System.StringComparison.OrdinalIgnoreCase))
		{
			if (tl.State is { } carState && world.Player is { } tp) carState.Apply(tp);
			_salvage = new I76.Sim.Trip.SalvagePool(tl.Mission, tl.NoSalvage, tripPlus?.SalvageOffset ?? 0);   // Trip+'s Loot up
			_salvage.Watch(setup.Damage, world.Player);
			if (setup.Script is { } salvScript) { var pool = _salvage; salvScript.Host.Salvaged += f => pool.Add(f, -1, true); }
		}
		// a roguetrip's job: the parts' state from the run's garage (the trip's CarState), then the damage carried from the last job
		// (RunCarry: armour and chassis too, the port's); its wrecks feed a salvage pool without the trip's tier clamp (the roster set the
		// cars at the player's gear: docs/remix-missions.md "Rosters and salvage")
		if (_launch is { Roguetrip: true } rtl && world.Player is { } rtp)
		{
			if (rtl.State is { } rts) rts.Apply(rtp);
			if (rtl.Carry is { } carry) I76.Sim.Trip.RunCarry.Apply(carry, rtp);
			if (rtl.RunBase is { Length: > 0 } rb)
			{
				_salvage = I76.Sim.Trip.SalvagePool.Roguetrip(I76.Formats.Remix.RemixRun.SalvageStem(rb));
				var rtPlayer = world.Player;
				_salvage.WatchRoguetrip(setup, v => v == rtPlayer);   // not the player's side: Skeeter's van, Taurus' car
			}
		}
		MissionBuilder.Trace("spawn: session");
		var ground = setup.Ground;
		var audio = new I76.Game.Assets.AudioBank(_builder.Vfs);
		I76.Game.World.BrushImpacts.Audio = audio;
		// a generated job's spoken lines (docs/remix-missions.md "Spoken lines"): rebuilt from the clips on a worker as it loads
		if (_net is null) PrepareRemixVoices();
		_script = setup.Script;
		// Voice Level 0 or 1: the original queues no CB line, so scripts do not wait on silent ones (a network game keeps its radio on)
		if (_script is not null && _net is null) _script.Host.Cb.Enabled = () => VoiceLevel >= 2;
		if (_script is not null) _script.Host.Movie += name => MissionMovie(new GameInstall(_opt.Install!), name);
		_objectives = setup.ObjectiveText;
		// the player drives the session's one car; I76_BOOM=tick[,effect]: an explosion 15 m ahead of the player at that tick, for captures
		// (effect "kill": the player's car destroyed then, "kill-ai": the nearest other car, "hit-ai[:N]": the nearest other car hit by the player for N, default 1,
		// "hit-me[:N[:zone]]": the player's car hit for N in a zone, default the rear)
		if (world.Player is { } driven) session.AddDriver(driven);
		if (session.Options.DebugHooks) session.DebugBoom = System.Environment.GetEnvironmentVariable("I76_BOOM");
		_sim = new SimDriver { Session = session, Name = "Sim", HoldThrottle = _opt.HoldThrottle, HoldFire = _opt.HoldFire, Origin = () => _origin, Audio = audio };
		// the 1997 look's Early Tick (TickPacer), not under Modern Physics (its own steps read the keys live)
		_sim.EarlyTick = () => _mode1997 && I76.Game.Sim.OriginalBehavior.EarlyTick && _modern?.Enabled != true;
		// Draw Ahead (both looks): the player's car at the newest tick carried forward; not under Modern Physics (its body is drawn live)
		// nor online (the client's own car is placed by its prediction, SimDriver's remote path)
		_sim.DrawAhead = () => I76.Game.Sim.OriginalBehavior.DrawAhead && _modern?.Enabled != true;
		// the sim ticks before Main reads the script camera, so a cut-scene owns the very first frame
		_sim.ProcessPriority = -1;
		_sim.FlyCameraActive = () => _cam.Current;
		_sim.Replay = replay;
		// this run as an input trace's header: what a recording names, and what a replay is checked against
		var traceSettings = I76.Game.Shell.ShellSettings.Load();
		var thisRun = new I76.Sim.Session.InputTrace
		{
			Mission = (_opt.Mission ?? "").ToLowerInvariant(), Car = string.IsNullOrEmpty(requested) ? null : requested,
			Seed = randSeed, Rate = session.Rate.Label, Melee = roster,
			Build = I76.Game.Boot.BuildInfo.Version, Install = session.Build.Install, Options = traceSettings.PlayOptions, Difficulty = traceSettings.Difficulty,
			ModernPhysics = _opt.ModernPhysics || traceSettings.ModernPhysics, Ai = _opt.Ai, SolidCliffs = world.SolidCliffs, SmartAi = smartAi,
		};
		_reportRoster = null;
		_reportTripPlus = null;
		// the last seconds of the player's inputs, for a bug report's inputs.csv ([port] bug_report_inputs; a few kilobytes)
		if (traceSettings.BugReportInputs) _sim.Inputs = new InputRing(thisRun, System.Math.Max(1, (int)System.Math.Round(InputRing.Seconds / session.TickSeconds)));
		if (replay is not null)
		{
			if (replay.Differences(thisRun).ToList() is { Count: > 0 } diff)
				GD.PrintErr($"input replay: recorded under {string.Join("; ", diff)}: it will not follow the recording");
			if (replay.Dev.Count > 0)
				GD.PrintErr($"input replay: the recording has a Developer panel {replay.Dev[0].Action} before tick {replay.Dev[0].Tick}: it cannot be followed past it");
			GD.Print($"input replay: {replay.Count} ticks, seed {replay.Seed}, {replay.Rate} Hz");
		}
		// I76_INPUT_RECORD=file: every tick's input of the player, and the state hash after it (docs/dev-hooks.md, "Input traces")
		if (_retry is null && System.Environment.GetEnvironmentVariable("I76_INPUT_RECORD") is { Length: > 0 } recordPath)
		{
			_sim.RecordPath = recordPath;
			_sim.Recording = thisRun;
		}
		// I76_MOTION_CSV=file: a row a tick of the player's motion
		if (System.Environment.GetEnvironmentVariable("I76_MOTION_CSV") is { Length: > 0 } motionPath) _sim.MotionPath = motionPath;
		// the Developer panel's Signals record from the start, so the panel shows the seconds before it opened
		I76.Game.Ui.DevSignals.Reset();
		I76.Game.Ui.DevSignals.Watching = DevOn;
		ShowSignals();
		// behind the card with the game's sound held, the sim's tick 0 is the one AttachSteps runs (FirstTick), not its first frame here
		if (_soundHeld && _net is null && !_resumed) _sim.AwaitFirstTick = true;
		AddChild(_sim);
		AddChild(new PausedClock { Owner = this, Name = "PausedClock" });
		var playSettings = I76.Game.Shell.ShellSettings.Load();
		// a mission started fresh is a new attempt: the Developer panel's mark goes (a checkpoint's retry keeps it); then the
		// original reads the options back after every shell return (its own marker stays once set)
		if (_retry is null) I76.Game.Shell.CheatMarker.NewAttempt();
		I76.Game.Shell.CheatMarker.Read(playSettings.PlayOptions);
		ApplyAudio(playSettings);
		yield return null;
		ApplyPlayOptions(playSettings);
		yield return null;
		foreach (var step in ApplyGraphicsSteps(playSettings)) yield return step;
		MissionBuilder.Trace("spawn: settings applied");
		yield return null;
		var carNodes = _carNodes = new System.Collections.Generic.Dictionary<I76.Sim.Vehicles.Vehicle, CarNode>();
		_audio = audio;
		// its effects' materials made a part at a time (a mission attaching under its briefing lets frames through between them)
		foreach (var step in AddCombatView(setup.Combat, staged: true).ReadySteps()) yield return step;
		MissionBuilder.Trace("spawn: combat view");
		yield return null;
		System.Numerics.Vector3 pos = default;
		string def = "";
		CarNode MakeNode(I76.Sim.Vehicles.Vehicle vehicle, string carDef) => MakeCarNode(vehicle, carDef, ground);
		int others = setup.Cars.Count(c => c.Item3 != world.Player), otherMade = 0;
		foreach (var (p, carDef, vehicle) in setup.Cars)
		{
			long c0 = System.Diagnostics.Stopwatch.GetTimestamp();
			var node = MakeNode(vehicle, carDef);
			long c1 = System.Diagnostics.Stopwatch.GetTimestamp();
			MissionBuilder.Trace($"spawn: car {carDef}");
			if (vehicle != world.Player) I76.Game.Ui.LoadProgress.Part(I76.Game.Ui.LoadProgressModel.CarsMade, ++otherMade, others);   // the progress a car at a time
			if (SlowStepMs > 0) RunLog.Print($"car step {carDef}: made {(c1 - c0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms, stamped {(System.Diagnostics.Stopwatch.GetTimestamp() - c1) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms");
			yield return null;   // a car a step
			if (vehicle != world.Player) continue;
			pos = vehicle.Pos.ToVector3(); def = carDef;
			foreach (var step in SetupPlayerCarSteps(node, vehicle, carDef, setup.Combat, handguns: true)) yield return step;
			MissionBuilder.Trace("spawn: the player's car set up");
			yield return null;
		}
		MissionBuilder.Trace("spawn: cars made");
		if (_car is null) { _status += "\nno drivable car"; yield break; }
		var damageView = new DamageView { Staged = true, Damage = setup.Damage, Origin = () => _origin, Builder = _builder, Cars = carNodes, PlacementOf = setup.PlacementOf, LinksOf = setup.LinksOf, Audio = audio, Ground = setup.Ground, Alpha = () => _sim?.Alpha ?? 1f, Name = "Damage" };
		AddChild(damageView);
		foreach (var step in damageView.ReadySteps()) yield return step;
		_damageView = damageView;
		damageView.OpenRemoved();   // a generated mission's doors taken off before the start (docs/remix-missions.md "Places")
		MissionBuilder.Trace("spawn: damage view");
		// the player's car's wreck and the other cars' (built once): their models assembled on a worker while the fire's materials are
		// made here, their meshes built here after (the mission's materials are this thread's while its frames run: DamageView.PrewarmWrecksBeside)
		var (wrecks, wrecksBuild) = damageView.PrewarmWrecksBeside(_car, setup.Cars.Where(c => !c.Item3.IsHeli).Select(c => c.Item2), _car?.Modern ?? true);
		MissionBuilder.Trace("spawn: wrecks started");
		yield return null;
		if (_car is not null && I76.Game.Sim.WreckFire.Enabled) foreach (var step in I76.Game.Sim.WreckFire.Shared.InitSteps()) yield return step;
		MissionBuilder.Trace("spawn: fire prewarmed");
		MissionBuilder.Trace("spawn: car prewarmed");
		yield return wrecks;
		MissionBuilder.Trace("spawn: wrecks assembled");
		foreach (var step in wrecksBuild) yield return step;
		MissionBuilder.Trace("spawn: wrecks prewarmed");
		yield return null;
		// the gates the script slides (type-7 nodes): their meshes follow the sim's colliders
		if (_builder.Scenery is { } gateScenery)
		{
			var gateOf = new Dictionary<(I76.Formats.Assembly.Placement, string), I76.Sim.Collision.GateMotion>();
			foreach (var (so, gp) in setup.PlacementOf)
				foreach (var n in so.Nodes) if (n.Gate is { } g) gateOf[(gp, n.Name)] = g;
			if (gateOf.Count > 0) gateScenery.GateShift = (gp, name) => gateOf.TryGetValue((gp, name), out var g) ? g.Shift : default;
		}
		// Trip+'s Posse makes copies of enemy cars as the script sets them going (the play fork's): each gets its node then
		if (setup.Script?.Host.Solo is { } posse)
		{
			posse.Spawned += (v, d) => carNodes[v] = MakeNode(v, d);
			// the copies the script's first frame already made (an enemy ordered at once: T01's, T03's)
			foreach (var v in world.Vehicles.ToList())
				if (!carNodes.ContainsKey(v) && setup.Script.Host.Of(v) is { ExtraOf: not null } && v.Definition is { Length: > 0 } cd) carNodes[v] = MakeNode(v, cd);
		}
		// a melee builds its cars as it goes: the roster now and every wave, a fresh car on a regen pad
		if (setup.Melee is { } melee)
		{
			melee.Spawned += (v, d) => carNodes[v] = MakeNode(v, d);
			melee.Removed += v => { if (carNodes.Remove(v, out var n)) { _sim.Cars.Remove(n); n.QueueFree(); } };
			melee.PlayerRenewed += v => { if (carNodes.GetValueOrDefault(v) is { } n) damageView.Restore(n); if (v == world.Player) I76.Game.Sim.MotionBlur.Cut(); };
			// Play Options' Melee A.I. (the port's; docs/deviations.md): the opponents' opening skill, the original's 3 unless the player chose
			melee.OpenAt(I76.Sim.Missions.MeleeGame.OpeningStep(playSettings.MeleeAi, playSettings.Difficulty));
			melee.Start();
			MissionBuilder.Trace("spawn: melee started");
			damageView.PrewarmWrecks(melee.Roster.Concat(carNodes.Values.Select(n => n.Definition)), _car?.Modern ?? true);   // every kind of car that will fall, built once
		}
		// I76_SPAWN_AT=x,z,yaw[;x,z,yaw@s...] (game units, degrees from +Z toward +X): put the player's car there, for captures
		// (after a melee's own spawn); a stop with @s waits for mission second s (SpawnStops, _Process)
		if (session.Options.DebugHooks && System.Environment.GetEnvironmentVariable("I76_SPAWN_AT") is { } at && world.Player is { } pv)
		{
			_spawnStops.Clear();
			foreach (var stop in at.Split(';'))
			{
				var parts = stop.Split('@');
				if (parts[0].Split(',').Select(t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray() is not { Length: 3 } a) continue;
				if (parts.Length > 1) _spawnStops.Enqueue((float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), a));
				else PlacePlayer(pv, setup.Ground, a);
			}
		}
		// I76_LIGHTS_OFF=1: the player's headlamps off from the start, for captures (a night's scenery by its own lights)
		if (session.Options.DebugHooks && System.Environment.GetEnvironmentVariable("I76_LIGHTS_OFF") == "1" && world.Player is { } dark)
			dark.Flags &= ~I76.Sim.Vehicles.VehicleFlags.Lights;
		// a playtest from the map editor: the car under the editor's cursor if a car can stand there, else where the camera's pivot was (after a melee's own spawn)
		if (I76.Game.Editor.EditorSession.Playtest && I76.Game.Editor.EditorSession.PlaytestAt is { } ptAt && world.Player is { } ptv)
		{
			float? ptY = null;
			string? why = I76.Game.Editor.EditorSession.PlaytestNoRay;
			if (I76.Game.Editor.EditorSession.PlaytestRay is { } ray)
			{
				var doc = I76.Game.Editor.EditorSession.Doc;
				var plan = I76.Sim.Terrain.PlaytestSpawn.FromRay(setup.Ground, setup.Statics, (x, z) => doc is null || doc.Has((int)System.Math.Floor(x * I76.Formats.Assembly.MissionWorld.SampleScale), (int)System.Math.Floor(z * I76.Formats.Assembly.MissionWorld.SampleScale)), ray.Origin, ray.Dir);
				if (plan.Ok) { ptAt = [plan.At.X, plan.At.Z, ptAt[2]]; ptY = plan.At.Y; why = null; }
				else why = plan.Why;
			}
			PlacePlayer(ptv, setup.Ground, ptAt);
			if (ptY is { } hy) ptv.Pos = new I76.Sim.Math.Double3(ptAt[0], hy, ptAt[1]);   // on a bridge's deck, the deck
			// I76_PLAYTEST_DECK=1: onto the highest drive-on surface there (a bridge's deck) instead of the bare ground, for a capture of a bridge
			if (session.Options.DebugHooks && System.Environment.GetEnvironmentVariable("I76_PLAYTEST_DECK") is { Length: > 0 })
				ptv.Pos = new I76.Sim.Math.Double3(ptAt[0], setup.Ground.Query(ptAt[0], 1e4, ptAt[1]).Height, ptAt[1]);
			pos = ptv.Pos.ToVector3();
			_playtestNote = why is null ? null : $"Car at the camera's pivot: {why}";
			GD.Print($"editor playtest: car at {ptAt[0]:0}, {ptAt[1]:0} (ground {setup.Ground.BareHeight(ptAt[0], ptAt[1]):0.00}) heading {ptAt[2]:0} {(why is null ? "under the cursor" : "at the pivot (" + why + ")")}, {Time.GetTicksMsec() - I76.Game.Editor.EditorSession.SwitchedAtMs} ms after F5");
		}
		// Placeholder behaviour without the script: chase the player when within 400 units.
		if (_opt.Ai == "chase")
			foreach (var v in world.Vehicles.Where(v => v != world.Player))
				world.Ai[v] = (new I76.Sim.Ai.AiBlock { CommandSpeed = 35 }, me =>
				{
					var p = world.Player!.Pos.ToVector3();
					var d = me.Pos.ToVector3() - p;
					return d.X * d.X + d.Z * d.Z < 400f * 400f ? p : null;
				});
		// a checkpoint's retry: its state over the mission just built, before the views (docs/savestate.md)
		if (ResumeCheckpoint(session, setup, damageView))
		{
			pos = world.Player!.Pos.ToVector3();
			ApplyPlayOptions(playSettings);   // the options as they are now, over the checkpoint's copies
		}
		yield return null;
		Rebase(pos);
		// the HUD made a part at a time (a mission attaching under its briefing lets frames through between them)
		foreach (var step in AddPlayerViews(world, setup.Combat).ReadySteps()) yield return step;
		ResumeViews();
		yield return null;
		// the optional modern physics for the player's car (--modern-physics, or the setting; F7 flips it in play)
		_modernSetup = () => new I76.Game.Sim.Modern.ModernPhysics
		{
			Name = "ModernPhysics", World = world, Car = world.Player!, Statics = setup.Statics, Ground = setup.Ground,
			Cutscene = () => _sim?.Script?.Host.View.Active == true,
			Live = dt => _sim?.LiveDriving(dt),
			Rate = session.Rate,
		};
		// (after a retry's restore: the body takes the restored car's pose and motion, ModernCar.TakeOver)
		if (_opt.ModernPhysics || playSettings.ModernPhysics) EnableModern(true);
		SetCheckpointPolicy(playSettings, _resumed);
		// the capture hook's held scene holds the body still too (it would drive on under the held sim)
		if (_resumed && _modern is not null && System.Environment.GetEnvironmentVariable("I76_CHECKPOINT_HOLD") == "1") _modern.Enabled = false;
		var statics = setup.Statics;
		_status += $"\n{statics.Objects.Count} colliders ({statics.Objects.Sum(o => o.Polys.Count)} polygons, {statics.Objects.Count(o => o.Surfaces.Count > 0)} drive-on structures)";
		_status += $"\n{world.Vehicles.Count} cars simulated; AI: {(_script is not null ? $"the mission script ({_script.Vm?.Threads.Count ?? 0} threads)" : _opt.Ai == "chase" ? "placeholder chase" : "parked")}";
		_status += $"\ndriving {def} at {pos.X:0},{pos.Y:0.0},{pos.Z:0} -- keys as Control Configuration has them (input.map; the original drives on the numpad), Ctrl+F5 free camera, C poetry, ` mirror, Esc menu, Ctrl+Q quit";
	}

	private string? _playtestNote;
	/// <summary>The looks (1 modern, 2 1997) whose effects have been rehearsed in this run.</summary>
	private static int _warmedLooks;
	private bool _switchFrameLogged;
	private int _playFrames;
	private static readonly int _debugReturn = int.TryParse(System.Environment.GetEnvironmentVariable("I76_PLAYTEST_RETURN"), out int dr) ? dr : 0;

	/// <summary>Back from a playtest to the map editor (F5, Esc, or I76_PLAYTEST_RETURN's frame).</summary>
	private void LeavePlaytest()
	{
		I76.Game.Editor.EditorSession.Playtest = false;
		I76.Game.Editor.EditorSession.PlaytestAt = null;
		I76.Game.Editor.EditorSession.SwitchedAtMs = Time.GetTicksMsec();
		if (ReturnToStashedEditor()) return;   // the editor's scene was waiting (MainStash.cs)
		GetTree().Paused = false;
		ReleaseCursor();
		GetTree().ReloadCurrentScene();
	}

	private System.Collections.Generic.Dictionary<I76.Sim.Vehicles.Vehicle, CarNode> _carNodes = [];
	private I76.Game.Assets.AudioBank? _audio;

	/// <summary>Combat's looks and sounds for the session's rounds and events.</summary>
	private CombatView? _combatView;

	/// <summary>The combat view; <paramref name="staged"/>: made by its ReadySteps, which the caller runs.</summary>
	private CombatView AddCombatView(I76.Sim.Weapons.Combat combat, Func<float>? predictedAlpha = null, bool staged = false)
	{
		AddChild(_combatView = new CombatView { Staged = staged, Combat = combat, Origin = () => _origin, Audio = _audio, Sprites = new EffectSprites(_builder!), CarOf = v => _carNodes.GetValueOrDefault(v),
			Alpha = () => _sim?.Alpha ?? 1f, PredictedAlpha = predictedAlpha, Modern = () => !_mode1997, Builder = _builder, Name = "Combat",
			Inside = v => _car is { } c && c.Sim == v && c.CockpitCamera?.Current == true,
			SceneLight = Mathf.Clamp(_builder!.Light.Intensity * 1.5f, 0.25f, 1f) });
		return _combatView;
	}

	/// <summary>
	/// The first explosion, the first death and the first fire of a mission each cost the renderer a compile of their materials
	/// (and the game the first run of the code behind them): hundreds of milliseconds in the frame that showed them. Rehearsed here
	/// for a few frames, behind the loading card (the world is paused and drawn under it), then taken away: nothing of it is left.
	/// </summary>
	private System.Threading.Tasks.Task WarmEffects() => RunSteps(WarmEffectsSteps(), 0);

	/// <summary><see cref="WarmEffects"/> as steps: a <c>null</c> between the rehearsal's parts, <see cref="DrawnFrame"/> for its frames.</summary>
	private IEnumerable<object?> WarmEffectsSteps()
	{
		if (System.Environment.GetEnvironmentVariable("I76_NO_WARMUP") == "1" || GetViewport().GetCamera3D() is not { } cam) yield break;
		// a second playtest in a run: the renderer has made these pipelines and the views' code has run, in this look, once already
		if (I76.Game.Editor.EditorSession.Playtest && (_warmedLooks & (_mode1997 ? 2 : 1)) != 0 && System.Environment.GetEnvironmentVariable("I76_WARM_AGAIN") != "1") { GD.Print("effects warm-up: done already in this look"); yield break; }
		_warmedLooks |= _mode1997 ? 2 : 1;
		long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
		GetTree().Paused = true;
		// all of it at a spot far below the world, out of sight (the renderer makes a material's pipelines when its instance is made, seen
		// or not), and on stand-ins of its own: nothing of the game's is touched, nothing is left to take away but what was made
		var away = cam.GlobalPosition + Vector3.Down * 400f;
		I76.Game.Sim.SceneSun.Of(this);   // the smoke's sun, found once (a walk of the whole tree) here rather than at the first puff
		if (_combatView is { } cv)
		{
			foreach (var step in cv.WarmSteps(away)) yield return step;
			MissionBuilder.Trace("rehearsal: combat");
			yield return null;
			// the impacts' and explosions' looks decoded on a worker (the view is held still meanwhile), the impact's sprite here
			I76.Game.Sim.EffectSprites.Look? look = null;
			yield return I76.Game.Boot.Beside.Run(() => look = CombatView.PrepareImpacts(cv.Combat, cv.Sprites, cv.Audio));
			cv.WarmImpacts(look, away);
			MissionBuilder.Trace("rehearsal: impacts");
			yield return null;
			yield return I76.Game.Boot.Beside.Run(() => CombatView.PrepareExplosions(cv.Combat, cv.Sprites));
			MissionBuilder.Trace("rehearsal: explosions");
			yield return null;
			foreach (var step in cv.WarmRoundsSteps(away)) yield return step;
			MissionBuilder.Trace("rehearsal: rounds");
			yield return null;
		}
		// the plants' answer to a blast (a bush set alight) in the modern look
		if (!_mode1997) { I76.Game.World.BrushImpacts.Warm(away); MissionBuilder.Trace("rehearsal: plants"); yield return null; }
		// under a playing briefing (the rest of the load running under it, BuildBehindCard): its frames draw the world into a small
		// viewport of its own, the main one's 3D still off (the renderer's pipelines for the world are made there: 124 of them in a
		// frame of about 90 ms at 3440x1440), and the views' first runs come one a frame; the mission's first frame after it then
		// costs little (a press on READY to driving 0.25 s). Else, as before, only behind a still picture, the main 3D drawn for it.
		// I76_REHEARSE_UNDER=0: the still picture always.
		bool under = _rehearseUnder && System.Environment.GetEnvironmentVariable("I76_REHEARSE_UNDER") != "0";
		if (under) { SmallWorldView(cam); yield return null; }
		else yield return StillPicture;
		// the death is rehearsed on a stand-in for the player's car (never in the sim's list, freed after)
		// so the real car is never burnt and restored
		CarNode? stage = null;
		if (_car is { Definition: { } def, Sim: { IsHeli: false } sv } && _builder is { } sb && sb.CarParts.Get(def, false) is { } sp)
		{
			stage = new CarNode { Name = "WarmStage", Definition = def, Modern = !_mode1997 };
			AddChild(stage);
			stage.Init(sv, sp.Body);
			stage.GlobalPosition = away;
			MissionBuilder.Trace("rehearsal: stand-in");
			yield return null;
			if (_damageView is { } dv)
			{
				foreach (var step in dv.WarmLooksSteps(stage, wreck: false)) yield return step;
				foreach (var step in dv.WarmSteps(stage)) yield return step;
			}
			MissionBuilder.Trace("rehearsal: stand-in burnt");
			yield return null;
		}
		// the other kinds of car on the field: a stand-in of each, damaged and burnt out (no fire) as its first hits and death would be
		var others = new List<CarNode>();
		if (_damageView is { } odv && _builder is { } ob)
			foreach (var (osv, on) in _carNodes)
			{
				if (osv.IsHeli || on == _car || on.Definition is not { } odef || odef.Equals(_car?.Definition, System.StringComparison.OrdinalIgnoreCase)
					|| others.Any(o => o.Definition.Equals(odef, System.StringComparison.OrdinalIgnoreCase)) || ob.CarParts.Get(odef, false) is not { } op) continue;
				var kind = new CarNode { Name = "WarmStage" + others.Count, Definition = odef, Modern = !_mode1997 };
				AddChild(kind);
				kind.Init(osv, op.Body);
				kind.GlobalPosition = away + Vector3.Right * 8f * (others.Count + 1);
				others.Add(kind);
				yield return null;
				foreach (var step in odv.WarmLooksSteps(kind, wreck: true)) yield return step;
				MissionBuilder.Trace($"rehearsal: stand-in {odef}");
			}
		// each kind of structure's destroyed look, and a piece of debris
		if (_damageView is { } sdv) { foreach (var step in sdv.WarmStructuresSteps(away)) yield return step; MissionBuilder.Trace("rehearsal: structures"); }
		// the views' own per-frame code (the cockpit's panels, the HUD, the shadows, the weeds, the combat and damage views) runs for these
		// frames too: its first run is the first frame of play, a 150 ms stall (the code compiled, the panels' textures made)
		var views = new List<Node>();
		void Collect(Node n)
		{
			foreach (var c in n.GetChildren())
			{
				if (c.GetType().Name is "Cockpit" or "Hud" or "TumbleweedNode" or "DropShadows" or "Vegetation" or "SkidMarks" or "GroundClutterView" or "CombatView" or "DamageView" or "DamageSmoke" or "SmokeLayer" or "WreckFire" or "RocketSmoke")
					views.Add(c);
				if (c is not CarNode) Collect(c);
			}
		}
		Collect(this);
		var was = views.Select(v => v.ProcessMode).ToList();
		if (under)
			foreach (var v in views)
			{
				// the cockpit's first frame (every panel drawn and sent to the card) a part at a time, before it runs on its own
				if (v is I76.Game.Sim.Cockpit pitView) foreach (var step in pitView.FirstFrameSteps()) yield return step;
				v.ProcessMode = Node.ProcessModeEnum.Always;
				yield return DrawnFrame;
				MissionBuilder.Trace($"rehearsal: view {v.Name}");
			}
		foreach (var v in views) v.ProcessMode = Node.ProcessModeEnum.Always;
		MissionBuilder.Trace("rehearsal: made");
		for (int i = 0; i < 4; i++) { yield return DrawnFrame; MissionBuilder.Trace($"rehearsal: frame {i}"); }
		for (int i = 0; i < views.Count; i++) if (IsInstanceValid(views[i])) views[i].ProcessMode = was[i];
		yield return null;
		if (stage is not null) { _damageView?.EndWarm(stage); yield return null; stage.QueueFree(); yield return null; }
		foreach (var kind in others) kind.QueueFree();
		_damageView?.EndWarmStructures();
		I76.Game.World.BrushImpacts.EndWarm();
		// the small view stopped, not freed: its freeing was a frame of 0.18 s under the briefing; it goes with the next one made or with Main
		if (_rehearsalView is { } rv)
		{
			rv.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
			if (rv.GetCamera3D() is { } rc) rc.Current = false;
			_spentView = rv; _rehearsalView = null;
			MissionBuilder.Trace("rehearsal: under the briefing, its view freed");
		}
		yield return null;
		_combatView?.EndWarm();
		GetTree().Paused = _holdPaused;
		GD.Print($"effects warmed up in {(System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0} ms");
	}

	/// <summary>The VLOC kind that places a car's headlight pool and night light.</summary>
	private const int LightPoolVloc = 38;
	private (Mesh, Material)? _lightPool;
	private bool _lightPoolTried;

	/// <summary>
	/// The headlight pool every lit car lays ahead of it at night: the object "hdlt_msk", whose
	/// hdlt_msk.geo is its shape (hdlv_msk.geo, twice as wide, goes into its slot 4 and is not used here), drawn as
	/// light_pool_1997.gdshader; null if the shape is missing.
	/// </summary>
	private (Mesh, Material)? LightPool()
	{
		if (_lightPoolTried) return _lightPool;
		_lightPoolTried = true;
		if (_builder!.Vfs.TryRead("hdlt_msk.geo") is not { } gd) return null;
		var g = I76.Formats.Geo.GeoMesh.Parse(gd);
		var st = new SurfaceTool();
		st.Begin(Mesh.PrimitiveType.Triangles);
		foreach (var f in g.Faces)
			for (int i = 1; i + 1 < f.Vertices.Length; i++)
				foreach (var fv in new[] { f.Vertices[0], f.Vertices[i], f.Vertices[i + 1] })
					st.AddVertex(Coords.ToGodot(g.Vertices[fv.Index]));
		return _lightPool = (st.Commit(), new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/light_pool_1997.gdshader") });
	}

	/// <summary>A car on screen: its body, lamps, turrets, wheels, headlights and engine sound, drawn by the SimDriver.</summary>
	/// <summary>Make a kind of car's meshes ahead of its first spawn (behind the loading card): the first of a kind also loads its textures and makes its materials.</summary>
	private void PrewarmCars(IEnumerable<string> carDefs)
	{
		foreach (var def in carDefs.Distinct(System.StringComparer.OrdinalIgnoreCase))
		{
			try { _builder!.CarParts.Get(def); }
			catch (System.Exception e) { GD.Print($"car prewarm {def}: {e.Message}"); }
		}
	}

	private CarNode MakeCarNode(I76.Sim.Vehicles.Vehicle vehicle, string carDef, I76.Sim.Collision.WorldGround ground)
	{
		var builder = _builder!;
		long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); string tl = "";
		void Lap(string n) { long t = System.Diagnostics.Stopwatch.GetTimestamp(); tl += $" {n} {(t - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0}"; }
		// I76_CAR_CONDITION=N: every car shows damage level N, for off-screen captures of the damage looks
		char? cond = System.Environment.GetEnvironmentVariable("I76_CAR_CONDITION") is { Length: 1 } cs ? cs[0] : null;
		CarPartsCache.Parts parts;
		if (cond is { } cc)
		{
			var model = new I76.Formats.Assembly.ModelAssembler(builder.Vfs) { SkipParts = [], PartCondition = _ => cc }.Assemble(carDef)!;
			parts = builder.CarParts.Make(model, vehicle.IsHeli, CarNode.BuildLamps(builder.Meshes!, model, new I76.Formats.Assembly.ModelAssembler(builder.Vfs) { SkipParts = [] }.Assemble(carDef)));
		}
		else parts = builder.CarParts.Get(carDef, vehicle.IsHeli);
		var model2 = parts.Model;
		Lap("parts");
		var node = new CarNode { Name = System.IO.Path.GetFileNameWithoutExtension(carDef), Definition = carDef, GroundForDisplay = (x, z) => ground.Query(x, 1e6, z).Height };
		_carNodes[vehicle] = node;
		AddChild(node);
		Lap("addchild");
		node.Init(vehicle, parts.Body);
		Lap("init");
		node.SetLamps(parts.Lamps);
		Lap("setlamps");
		foreach (var (w, m) in parts.Weapons) node.AddWeapon(w, m);
		Lap("addweapons");
		// a turret's gun on its own node; its base is among the weapon's fixed parts
		foreach (var (w, m, pivot) in parts.Turrets) node.AddTurret(w, m, pivot);
		if (vehicle.IsHeli && parts.Rotors is { } rm)
		{
			// a helicopter's blades are the animated flat discs; the modern look draws a spinning, blurred disc instead
			node.AddRotors(rm, CarNode.Rotors(model2), Mathf.Clamp(builder.Light.Intensity * 1.5f, 0.25f, 1f));
		}
		Lap("meshes");
		// a helicopter rides on its skids: the .vcf's WLOC slots are the car format's, with nothing to draw
		if (parts.Wheels is { } shared) { foreach (var (slot, wm, centre) in shared) node.AddWheel(slot, wm, centre); }
		else foreach (var loc in model2.Locations.Where(l => !vehicle.IsHeli && l.Tag == "WLOC"))
		{
			var t = loc.Transform.Translation;
			if (MathF.Abs(t[0]) + MathF.Abs(t[1]) + MathF.Abs(t[2]) < 1e-6f) continue;
			if (builder.Meshes!.BuildWheel(model2, loc.Index) is { } wm) node.AddWheel(loc.Index, wm, new System.Numerics.Vector3(t[0], t[1], t[2]));
		}
		Lap("wheels");
		bool player = vehicle == _sim!.World.Player;
		// a gun emplacement (type 8) has no lamps and no engine: the emplacement's post-load starts no sound
		if (!vehicle.IsEmplacement)
		{
			node.AddHeadlights(player, HeadlampCentres(model2));
			// the modern look's police light bar (every Sheriff car, the player's, an AI's or a remote one: all come through here)
			if (I76.Game.Sim.SirenBar.Build(builder.Meshes!, model2, night: !builder.Light.IsDay) is { } siren) node.AddSirenBar(siren);
			var rear = LampCentres(model2, "BLGT", rear: true) ?? LampCentres(model2, "TLGT", rear: true);
			node.AddRearLamps(rear, rear is null ? null : RearOverhangs(model2, rear));
			// VLOC kind 38: the headlight pool, made only under a night preset
			if (!builder.Light.IsDay && model2.Locations.FirstOrDefault(l => l.Tag == "VLOC" && l.Index == LightPoolVloc) is { } pv
				&& LightPool() is var (poolMesh, poolMat))
				node.AddLightPool(poolMesh, poolMat, Coords.ToGodot(new System.Numerics.Vector3(pv.Transform.Translation[0], pv.Transform.Translation[1], pv.Transform.Translation[2])));
		}
		Lap("lights");
		node.Modern = !_mode1997;
		// a respray: the car's own colours (a network game's, from its car list), else the variant's sidecar (a local game's cars); the factory paint costs nothing
		if ((vehicle.Paint ?? (_net is null ? I76.Game.Shell.CarPaints.Of(builder.Vfs, carDef) : null)) is { IsNone: false } paint) builder.Meshes!.Paint(node, model2, paint);
		if (!vehicle.IsEmplacement && I76.Sim.Vehicles.VehicleFactory.EngineSound(builder.Vfs, vehicle.EngineNumber) is { } snd)
			node.SetEngineSound(_audio?.Get(snd, loop: true), player, I76.Sim.Vehicles.VehicleFactory.EngineRevable(builder.Vfs, vehicle.EngineNumber), _audio?.Volume(snd) ?? 100,
				rotor: I76.Sim.Sound.HeliHearing.IsRotorLoop(vehicle.IsHeli, snd));
		if (!vehicle.IsEmplacement)
			Voice3D.Trace($"car {vehicle.Definition}{(player ? " (player)" : "")}: engsnd row {vehicle.EngineNumber}, engine {I76.Sim.Vehicles.VehicleFactory.EngineSound(builder.Vfs, vehicle.EngineNumber) ?? "none"}"
				+ $"{(I76.Sim.Vehicles.VehicleFactory.EngineRevable(builder.Vfs, vehicle.EngineNumber) ? "" : " (not revable)")}, horn and siren {I76.Sim.Vehicles.VehicleFactory.HornSound(builder.Vfs, vehicle.EngineNumber) ?? "none"}");
		_sim.Cars.Add(node);
		Lap("audio");
		if (I76.Game.Hitch.LimitMs < 200) RunLog.Print($"spawn {carDef} frame {Engine.GetProcessFrames()}:{tl}");
		return node;
	}

	/// <summary>
	/// The player's own car: the chase camera's collider, the in-car view
	/// (interior, gauge needles, the live dashboard) and, with
	/// <paramref name="handguns"/>, the driver's handguns.
	/// </summary>
	private void SetupPlayerCar(CarNode node, I76.Sim.Vehicles.Vehicle vehicle, string carDef, I76.Sim.Weapons.Combat combat, bool handguns)
	{ foreach (var _ in SetupPlayerCarSteps(node, vehicle, carDef, combat, handguns)) { } }

	/// <summary>The player's car's cockpit, collider and dashboard, as steps (a <c>null</c> where a frame may be drawn: AttachSteps).</summary>
	private IEnumerable<object?> SetupPlayerCarSteps(CarNode node, I76.Sim.Vehicles.Vehicle vehicle, string carDef, I76.Sim.Weapons.Combat combat, bool handguns)
	{
		var builder = _builder!;
		// the intact model as the car's parts assembled it (CarPartsCache, made on the build's thread under a briefing), else made here
		var model = builder.CarParts.Has(carDef) ? builder.CarParts.Get(carDef).Model : new I76.Formats.Assembly.ModelAssembler(builder.Vfs) { SkipParts = [] }.Assemble(carDef)!;
		_car = node; _sim!.Player = node;
		_playerCollider = Collider(model, vehicle);
		if (System.Environment.GetEnvironmentVariable("I76_DEBUG_CAM") is not null)
		{
			GD.Print($"collider centre {_playerCollider.Centre} radius {_playerCollider.Radius}");
		}
		// the interior's model (the archive read and assembled: no engine resource) on a worker
		I76.Formats.Assembly.AssembledModel? interior = null;
		var assembling = I76.Game.Boot.Beside.Run(() => interior = new I76.Formats.Assembly.ModelAssembler(builder.Vfs) { Detail = '5' }.Assemble(carDef));
		yield return assembling;
		assembling.GetAwaiter().GetResult();
		MissionBuilder.Trace("spawn: cockpit assembled");
		yield return null;
		var vloc = model.Locations.FirstOrDefault(l => l.Tag == "VLOC" && l.Index == 40) ?? model.Locations.FirstOrDefault(l => l.Tag == "VLOC");
		var eye = vloc is null ? new System.Numerics.Vector3(-0.4f, 1.25f, 0) : new System.Numerics.Vector3(vloc.Transform.Translation[0], vloc.Transform.Translation[1], vloc.Transform.Translation[2]);
		static bool Ring(I76.Formats.Assembly.ModelPart p, char n) => p.NodeName.Length == 8 && p.NodeName[4..7].Equals("RTC", System.StringComparison.OrdinalIgnoreCase) && p.NodeName[7] == n;
		// the roof panels (weapons, specials, damage, radar) drawn nearer than the body: see I76.Formats.Assembly.PanelPriority
		if (interior is not null)
			for (int i = 0; i < interior.Parts.Count; i++)
				if (I76.Formats.Assembly.PanelPriority.PullForward(interior.Parts[i], eye))
					interior.Parts[i] = interior.Parts[i] with { ToModel = interior.Parts[i].ToModel.ScaledAbout(eye, I76.Formats.Assembly.PanelPriority.Scale) };
		// the hood (V5 FT TP, the front zone's damage texture) apart, to be rebuilt as the front is hit
		static bool Hood(I76.Formats.Assembly.ModelPart p) => p.Mesh.Faces.Any(f => I76.Formats.Assembly.DamageTextures.Zone(f.Texture) >= 0);
		// the door mirrors' heads apart (each its own mesh: the modern look's side mirrors turn them to the driver, MirrorAim)
		static bool? Head(I76.Formats.Assembly.ModelPart p) => I76.Formats.Assembly.MirrorGlass.Side(p.NodeName);
		// its painted glass a mesh of its own (the modern look's door mirrors with the moulding's outer edge rounded hide it where the
		// housing's corners are cut away)
		// the cockpit's meshes (no node, nothing drawn) built here a few at a step, not on a worker: the mission's materials and textures
		// are the main thread's while its frames run (they animate the scenery's textures from the material library every frame); the
		// player's car held still meanwhile
		var heads = new List<(Mesh Mesh, Mesh? Paint, bool Left)>();
		ArrayMesh? cabin = null, ring1 = null, ring6 = null;
		if (interior is not null)
		{
			foreach (var n in interior.Parts.Where(p => Head(p) is not null && !LowResTwin(interior, p.NodeName) && !Hood(p)).Select(p => p.NodeName).Distinct())
			{
				bool Part(I76.Formats.Assembly.ModelPart p) => p.NodeName == n && !LowResTwin(interior, p.NodeName) && !Hood(p);
				var housing = builder.Meshes!.Build(interior, wheels: false, include: Part, skipFace: (_, f) => I76.Formats.Assembly.MirrorGlass.IsGlass(f));
				var paint = builder.Meshes!.Build(interior, wheels: false, include: Part, skipFace: (_, f) => !I76.Formats.Assembly.MirrorGlass.IsGlass(f));
				if (paint is { } pm && pm.GetSurfaceCount() == 0) paint = null;
				if (housing is null || housing.GetSurfaceCount() == 0) { housing = paint; paint = null; }
				if (housing is not null) heads.Add((housing, paint, I76.Formats.Assembly.MirrorGlass.Side(n) == true));
				yield return null;
			}
			heads.Sort((a, b) => (a.Left ? 0 : 1) - (b.Left ? 0 : 1));
			// a helicopter's interior carries its main rotor (RotorBlades): apart, so the modern look can draw its disc there instead
			// the modern look's cockpit trim ([port] cockpit_trim, off by default; I76_COCKPIT_TRIM for the run): the roof and side parts' flat faces' own materials
			var trim = I76.Game.Sim.CockpitTrim.Hook() ?? I76.Game.Shell.ShellSettings.Load().CockpitTrim;
			cabin = builder.Meshes!.Build(interior, wheels: false, include: p => !LowResTwin(interior, p.NodeName) && !HandgunMuzzle(p.NodeName) && !Ring(p, '6') && !Hood(p) && Head(p) is null && !CarNode.IsRotor(p), trim: trim);
			yield return null;
			ring1 = builder.Meshes!.Build(interior, wheels: false, include: p => Ring(p, '1'));
			ring6 = builder.Meshes!.Build(interior, wheels: false, include: p => Ring(p, '6'));
		}
		MissionBuilder.Trace("spawn: cockpit meshes built");
		yield return null;
		node.AddCockpit(cabin, eye, ring1, ring6,
			interior is null ? null : frameOf => builder.Meshes!.Build(interior, wheels: false, include: p => !LowResTwin(interior, p.NodeName) && Hood(p), frameOf: frameOf),
			heads);
		if (interior is not null && vehicle.IsHeli && I76.Formats.Assembly.RotorBlades.Places(interior) is { Count: > 0 } rotorsInside)
			node.AddCockpitRotor(builder.Meshes!.Build(interior, wheels: false, include: CarNode.IsRotor), rotorsInside);
		MissionBuilder.Trace("spawn: cockpit meshes");
		yield return null;
		// the gauge needles: needle.geo at the VLOCs of kind 35 (speedo) and 36 (tacho), turned every frame
		if (interior is not null && builder.Assembler?.Geo("needle") is { } needleGeo)
		{
			var nm = new I76.Formats.Assembly.AssembledModel { Definition = "needle", Kind = "sdf", ObjectCode = interior.ObjectCode };
			// turned off its middle, the reading side the longer (CockpitNeedle)
			nm.Parts.Add(new I76.Formats.Assembly.ModelPart("needle", needleGeo, I76.Formats.Assembly.Affine.Identity with { T = new System.Numerics.Vector3(0, 0, I76.Formats.Assembly.CockpitNeedle.Shift(needleGeo)) }));
			var needleMesh = builder.Meshes!.Build(nm, wheels: false);
			// lit like any object face, as the original draws them (a dark red on the dial: measured on T01 by day, the speedometer's
			// needle at shade rows 22..31 of its entry, the tachometer's at 31), in the colour the original's palette lookup gives
			if (builder.ActPalette is { } np && needleGeo.Faces.Length > 0)
			{
				var (nr, ng, nb) = I76.Formats.Imaging.SoftwarePalette.FlatColour(np, needleGeo.Faces[0].R, needleGeo.Faces[0].G, needleGeo.Faces[0].B);
				for (int si = 0; si < needleMesh.GetSurfaceCount(); si++)
					if (needleMesh.SurfaceGetMaterial(si) is ShaderMaterial needleMat && builder.Materials?.StripCopy(needleMat) is { } own)
					{
						own.SetShaderParameter("albedo_color", Color.Color8(nr, ng, nb));
						// the modern look's dash lamp shows the needle's colour at night (DashLight)
						own.SetShaderParameter(I76.Game.Sim.DashLight.Uniform, true);
						needleMesh.SurfaceSetMaterial(si, own);
					}
			}
			foreach (var l in model.Locations.Where(l => l.Tag == "VLOC" && l.Index is 35 or 36))
				node.AddNeedle(l.Index - 35, needleMesh, Coords.ToGodot(I76.Formats.Assembly.Affine.From(l.Transform)));
		}
		yield return null;
		// the live dashboard: the layout the car's VDF names at VDFC +0x40, vpit_1.elt for every car
		string eltName = "vpit_1.elt";
		if (builder.Vfs.TryRead(carDef) is { } vcfData && new I76.Formats.Bwd2.Bwd2File(vcfData).First("VCFC") is { } vc
			&& builder.Vfs.TryRead(I76.Formats.Bin.CStr(vcfData, vc.PayloadOffset + 0x10, 13)) is { } vdfData
			&& new I76.Formats.Bwd2.Bwd2File(vdfData).First("VDFC") is { } vd && I76.Formats.Bin.CStr(vdfData, vd.PayloadOffset + 0x40, 13) is { Length: > 0 } named)
			eltName = named;
		if (builder.Vfs.TryRead(eltName.Length > 0 ? eltName : "vpit_1.elt") is { } eltData && builder.Resolver is { } res && builder.Textures is { } texf && builder.Materials is { } mats)
		{
			var layout = I76.Formats.Cockpit.EltLayout.Parse(System.Text.Encoding.Latin1.GetString(eltData));
			// the specials face's shape on the model (the modern look shows its art square: [port] specials_panel)
			var specials = interior is not null && res.FindByStem("zbks_") is { } zbks && res.Load(zbks) is { } zt
				? I76.Formats.Assembly.PanelAspect.Of(interior, "zbks_", zt.Width, zt.Height, p => !LowResTwin(interior, p.NodeName)) : null;
			yield return null;
			var pit = new I76.Game.Sim.Cockpit
			{
				Car = vehicle, Node3D = node, Panels = new I76.Game.Sim.CockpitPanels(layout, res, texf, mats),
				Resolver = res, Textures = texf, Materials = mats, Combat = combat, Palette = builder.ActPalette, Audio = _audio, Name = "Cockpit",
				LightVariant = DriverVariant(), Instruments = () => _extInstruments,
				SpecialsTexelAspect = specials?.Aspect ?? 1, SpecialsMinV = specials?.MinV ?? 0,
				Glass = interior is null ? [] : I76.Formats.Assembly.MirrorGlass.Find(interior),
				MirrorBackground = builder.ActPalette is { } ap ? Color.Color8(ap[0xea].R, ap[0xea].G, ap[0xea].B) : Colors.Black,
				Staged = true,   // (made below a part at a time: a mission attaching under its briefing lets frames through between them)
			};
			pit.MirrorSetting = I76.Game.Shell.ShellSettings.Load().Graphics[0xd];
			pit.ApplySideMirrors(I76.Game.Shell.ShellSettings.Load());
			pit.RadarSweep = I76.Game.Shell.ShellSettings.Load().RadarSweep;
			node.Dash3D = I76.Game.Shell.ShellSettings.Load().Dash3D;
			yield return null;
			AddChild(pit);
			MissionBuilder.Trace("spawn: cockpit in tree");
			yield return null;
			foreach (var step in pit.ReadySteps()) yield return step;
			MissionBuilder.Trace("spawn: cockpit made");
			yield return null;
			pit.Faithful = _mode1997;
			_pit = pit;
			_sim.InCockpit = () => node.CockpitCamera?.Current == true;
			_sim.ArmWanted = pit.WantArm;
			// the driver's handguns, one per arm the cockpit has
			if (handguns && interior is not null && builder.Vfs.TryRead(carDef) is { } vcfBytes && new I76.Formats.Bwd2.Bwd2File(vcfBytes).First("VCFC") is { } vcc
				&& builder.Vfs.TryRead(I76.Formats.Bin.CStr(vcfBytes, vcc.PayloadOffset + 0x10, 13)) is { } vdfBytes)
			{
				bool Has(string code) => interior.Parts.Any(p => p.NodeName.Length >= 8 && p.NodeName[4..8].Equals(code, StringComparison.OrdinalIgnoreCase));
				vehicle.Armory ??= new I76.Sim.Weapons.Armory();
				vehicle.Armory.AddHandguns(new I76.Formats.Bwd2.Bwd2File(vdfBytes), Has("GUNR"), Has("GUNL"));
			}
		}
	}

	/// <summary>The views of the player's car: the HUD, the chase camera (the current one), the script's camera, and the cockpit if asked for.</summary>
	/// <summary>The mission the views' wheel zoom was last reset for (static: a retry rebuilds the scene): with View Zoom Reset off, a retry keeps it.</summary>
	private static string? _zoomMission;

	/// <summary>Returns the HUD, staged: its ReadySteps are the caller's to run.</summary>
	private Hud AddPlayerViews(I76.Sim.SimWorld world, I76.Sim.Weapons.Combat combat)
	{
		AddChild(new CabClip { Name = "CabClip", Player = () => _car, Cars = () => _carNodes.Values });
		var wiggle = new Wiggle { Name = "Wiggle", InCockpit = () => _car?.CockpitCamera?.Current == true, Player = () => _car?.Sim };
		AddChild(wiggle);
		AddChild(new I76.Game.Sim.MotionBlur { Name = "MotionBlur", Faithful = () => _mode1997 });   // the modern look's motion blur
		if (combat.Damage is I76.Sim.Damage.DamageModel wdm) wdm.Damaging += wiggle.Damaging;
		Hud hud;
		AddChild(hud = new Hud { Staged = true, Car = () => _car?.Sim, Debug = () => _overlay?.Visible == true, Combat = combat, Origin = () => _origin, CarOf = v => _carNodes.GetValueOrDefault(v), InCockpit = () => _car?.CockpitCamera?.Current == true, ExtInstruments = () => _extInstruments, Pit = () => _pit, Cutscene = () => _scriptCam?.Current == true, Transmitting = () => _netHud?.CbTransmitting == true, Network = () => _net is not null, HostAllowsCrosshair = () => _net?.Client.CrosshairAllowed == true, Script = _script, Objectives = _objectives, Name = "Hud", Visible = System.Environment.GetEnvironmentVariable("I76_NO_OVERLAY") != "1",
			Texture = n => _builder?.Resolver?.FindByStem(n) is { } m ? _builder.Textures?.Get(m)?.Texture : null, Faithful = () => _mode1997, Palette = _builder?.ActPalette, Variant = DriverVariant(), ReadFile = n => _builder?.Vfs.TryRead(n) });
		AddMirrorTarget(combat);
		// a mission (or, with View Zoom Reset, a respawn) starts every view at the original's framing
		if (!MouseCamera.KeepZoom || _zoomMission != _opt.Mission) { MouseCamera.ResetAllZooms(); _zoomMission = _opt.Mission; }
		_zoomView = null;
		_chase = new ChaseCamera { Target = _car, Far = 20000, Near = 0.25f, Name = "Chase",
			LocalCentre = Coords.ToGodot(_playerCollider.Centre), Radius = _playerCollider.Radius,
			// the camera works relative to the floating origin: the terrain is asked at the world point and answered relative again
			Ground = (x, z) => world.Ground.BareHeight(x + _origin.X, z + _origin.Z) - _origin.Y,
			// the death orbit; in a network game the winner's too (the original's start-up: camera 0xfefe, mode 8)
			Orbit = () => _car is { } c && ((c.Sim.Flags & I76.Sim.Vehicles.VehicleFlags.Dead) != 0 || _netWinOrbit),
			Lent = () => CameraHeld };
		AddChild(_chase);
		_preset = new PresetCamera { Target = _car, Name = "Preset", LocalCentre = _chase.LocalCentre, Radius = _chase.Radius, Ground = _chase.Ground, Head = () => _pit?.HeadAngles ?? default };
		AddChild(_preset);
		_tv = new TargetViewCamera
		{
			Name = "TargetView", PlayerNode = () => _car, CarOf = v => _carNodes.GetValueOrDefault(v), Origin = () => _origin, Alpha = () => _sim?.Alpha ?? 1f,
			Ground = _chase.Ground, RadarTarget = RadarTargetNow, LatestRound = () => _latestRound, InFlight = r => _sim?.Combat is { } cb && (cb.Rounds.Contains(r) || cb.PredictedRounds.Contains(r)),
			Expired = PopViewStack,
		};
		AddChild(_tv);
		_chase.Position = _car!.Position + new Vector3(0, 4, 9);
		_chase.MakeCurrent();
		// the engine's one projection (the original's camera projection, fov π/2 across a 4:3 view): 73.7° high
		_scriptCam = new Camera3D { Far = 20000, Near = 0.25f, Fov = 73.74f, Name = "ScriptCamera" };
		AddChild(_scriptCam);
		// The world camera rebuild starts every mission in view 0x1a, whose setup is the cockpit's;
		// the external-view choice is never kept (it is not saved), the 3D/2D dash is (I76PLYR.DEF, ShellSettings.Dash3D)
		if (!_opt.Chase && _car.HasInterior) { _car.SetCockpit(true); _cockpitFlag = true; }
		return hud;
	}

	/// <summary>The same brackets and health bar inside the rear-view mirror (inMirror = 1), on the cockpit there is.</summary>
	private void AddMirrorTarget(I76.Sim.Weapons.Combat combat) =>
		_pit?.AddMirrorOverlay(new TargetIndicator { Player = () => _car?.Sim, Combat = combat, Origin = () => _origin, CarOf = v => _carNodes.GetValueOrDefault(v), Name = "MirrorTarget", Mirror = true, Material = I76.Game.Ui.HudToneMaterial.Material,
			Look1997 = new TargetIndicator1997 { On = () => _mode1997, Combat = combat, Origin = () => _origin, CarOf = v => _carNodes.GetValueOrDefault(v), Texture = n => _builder?.Resolver?.FindByStem(n) is { } m ? _builder.Textures?.Get(m)?.Texture : null, Palette = _builder?.ActPalette } });

	/// <summary>
	/// A dead car's view: the original turns the player's camera to the death orbit
	/// whatever view it was in, so the in-car view gives way to the chase camera's orbit round the wreck, and stays so.
	/// </summary>
	private void LeaveDeadCockpit()
	{
		if (_car is { } c && (c.Wrecked || _netWinOrbit) && (c.CockpitCamera?.Current == true || _preset?.Current == true || _tv?.Current == true) && _chase is not null)
		{
			// a network player who is coming back (not the winner's orbit) gets the view they had when they died back with the new car (#109)
			if (_net is not null && c.Wrecked && !_netWinOrbit) _viewBeforeDeath ??= CurrentViewCmd();
			c.SetCockpit(false); _chase.Fixed = null; _tvMode = 0; _chase.MakeCurrent(); _cockpitFlag = false;
		}
		if (_viewBeforeDeath is { } was && _car is { Wrecked: false } && !PlayerDead && !_netWinOrbit)
		{
			_viewBeforeDeath = null;
			SelectView(was is 0xd ? 0xe : was is 0x12 or 0x18 or 0x19 ? 0xf : was);
		}
	}

	/// <summary>The view (CurrentViewCmd) a network player was in when their car was destroyed, put back when the next one is up.</summary>
	private int? _viewBeforeDeath;

	/// <summary>
	/// The cockpit model carries each dashboard panel twice, a low-resolution
	/// part (CMP3, SPC3, SYS3, WEP3, RTC1: the 320 textures) and its '6' twin
	/// (the 640 ones) at the same place; only the high-resolution one is drawn.
	/// </summary>
	private static bool LowResTwin(I76.Formats.Assembly.AssembledModel interior, string node)
	{
		if (node.Length < 8 || node[7] == '6' || !char.IsDigit(node[7])) return false;
		var twin = node[..7] + "6";
		return interior.Parts.Any(p => p.NodeName.Equals(twin, System.StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>The script's camera, while it holds the view (pushCam ... popCam).</summary>
	private int _scriptCuts;

	private void UpdateScriptCamera()
	{
		if (_script is null || _scriptCam is null || System.Environment.GetEnvironmentVariable("I76_NO_SCRIPT_CAM") == "1") return;   // the capture hook: keep the cockpit through the intro cutscene
		var view = _script.Host.View;
		if (_car is not null) _car.SeenFromOutside = view.Active;
		if (view.Cuts != _scriptCuts) { _scriptCuts = view.Cuts; I76.Game.Sim.MotionBlur.Cut(); }   // a cut between the scene's shots: no blur across it
		if (!view.Active)
		{
			if (_scriptCam.Current) (_car?.CockpitCamera is { } k && _cockpitBeforeScript ? k : _presetBeforeScript ? _preset : _tvBeforeScript && _tvMode != 0 ? _tv : (Camera3D?)_chase)?.MakeCurrent();
			return;
		}
		if (!_scriptCam.Current)
		{
			// pushCam presses B first when the binoculars are up: the cockpit is what is saved
			if (_pit?.Binoculars == true) { _pit.SetBinoculars(false); _cockpitFlag = false; _lastPreset = 0xd; }
			_cockpitBeforeScript = _car?.CockpitCamera?.Current == true;
			_presetBeforeScript = _preset?.Current == true;
			_tvBeforeScript = _tv?.Current == true;
			_scriptCam.MakeCurrent();
		}
		float a = _sim?.Alpha ?? 1f;
		var eye = Coords.ToGodot(System.Numerics.Vector3.Lerp(view.PrevEye, view.Eye, a) - _origin);
		if (view.LookAt is { } at)
		{
			var target = Coords.ToGodot((view.PrevLookAt is { } pa ? System.Numerics.Vector3.Lerp(pa, at, a) : at) - _origin);
			if ((target - eye).LengthSquared() > 1e-4f) _scriptCam.LookAtFromPosition(eye, target, Vector3.Up);
			else _scriptCam.Position = eye;
		}
		else if (view.Basis is { } b) _scriptCam.Transform = new Transform3D(Coords.ToGodot(b), eye);
		else _scriptCam.Position = eye;
	}

	private string _status = "";

	/// <summary>I76_BUILD_TRACE: stamps the next frames' draws, to see what the first frames after the build cost.</summary>
	private async void TraceFrames(int n)
	{
		for (int i = 0; i < n; i++)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			MissionBuilder.Trace($"frame drawn ({Engine.GetFramesDrawn()})");
		}
	}

	/// <summary>A mission load begun: the builder made, its world still to build from <see cref="Msn"/>.</summary>
	private sealed record Load(GameInstall Install, AssetVfs Vfs, string Msn, System.Diagnostics.Stopwatch Clock, MissionBuilder Builder);

	private Load StartLoad()
	{
		var install = new GameInstall(_opt.Install!);
		var sw = System.Diagnostics.Stopwatch.StartNew();
		JitWarm.Start();
		var vfs = new AssetVfs(install);
		var msn = MissionPath(install);
		var builder = new MissionBuilder(vfs) { SkipVehicles = _opt.Drive is not null, DeferModern = _opt.Mode1997, Look1997 = _opt.Mode1997, EarlyHorizon = Horizon3D, WorldLoaded = I76.Game.Editor.EditorSession.Active ? w => I76.Game.Editor.EditorSession.Prepare(w, _builder!.Assembler!.ResolveDefinition) : null };
		return new Load(install, vfs, msn, sw, builder);
	}

	/// <summary>What this start's build is made from (the mission, the install, the look, the car's being the player's, the settings it reads): a preload of the same is taken.</summary>
	private MissionPreload.Key PreloadKey() =>
		new(_opt.Install!, _opt.Mission!.ToLowerInvariant(), _opt.Mode1997, _opt.Drive is not null, MissionPreload.Key.SettingsOf(I76.Game.Shell.ShellSettings.Load()), MissionPreload.Key.StampOf(_opt.Mission!));

	/// <summary>
	/// A trip screen knows the next mission: its world built beside the shell (MissionPreload), as that start's StartLoad would make it
	/// (a trip start drives the trip's car: SkipVehicles); the modern look only (the 1997 look's start builds behind its card, the original's order).
	/// </summary>
	private void PreloadMission(string mission)
	{
		if (_opt.Install is not { } dir) return;
		var settings = I76.Game.Shell.ShellSettings.Load();
		bool look1997 = _opt.Mode1997 || settings.Look1997;
		if (look1997 || I76.Game.Editor.EditorSession.Active) return;
		// (a generated mission's: the stamp of the job written for it, so another offer's xrun is never taken for this one)
		var key = new MissionPreload.Key(dir, mission.ToLowerInvariant(), look1997, true, MissionPreload.Key.SettingsOf(settings), MissionPreload.Key.StampOf(mission));
		MissionPreload.Start(key, () =>
		{
			var install = new GameInstall(dir);
			var vfs = new AssetVfs(install);
			var msn = install.FindMission(mission) ?? throw new System.IO.FileNotFoundException($"miss16/{mission}");
			var builder = new MissionBuilder(vfs) { SkipVehicles = true, DeferModern = false, Look1997 = false, EarlyHorizon = Horizon3D, VegetationSetting = settings.Vegetation };
			return new MissionPreload.Job { Key = key, Install = install, Vfs = vfs, Msn = msn, Builder = builder, Clock = System.Diagnostics.Stopwatch.StartNew() };
		});
	}

	private void LoadMission()
	{
		var start = StartLoad();
		_builder = start.Builder;
		AttachWorld(start, _builder.Build(start.Msn));
	}

	/// <summary>
	/// The briefing a mission start plays while its world builds, or null for the original's order (the build, then the
	/// briefing): the setting on, the modern look, a single-player start behind the loading card with a briefing movie that
	/// is there, and no checkpoint to resume (BriefingOverlap.Plan).
	/// </summary>
	private string? BriefingDuringLoad()
	{
		if (_opt.Install is null || _opt.Mission is null) return null;
		var install = new GameInstall(_opt.Install);
		string? name = null;
		try
		{
			if (install.FindMission(_opt.Mission) is { } path)
				name = I76.Formats.Mission.WorldSettings.Read(new I76.Formats.Mission.MissionFile(path))?.Briefing;
		}
		catch (System.Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or System.ArgumentException) { return null; }
		bool on = BriefingOverlap.Plan(I76.Game.Shell.ShellSettings.Load().BriefingWhileLoading, true, name, name is { Length: > 0 } && MoviePlayer.Find(install, name) is not null, _opt.SkipMovies);
		return on ? name : null;
	}

	/// <summary>A step that must end the frame: the next one is drawn first (the effects rehearsal's frames).</summary>
	private static readonly object DrawnFrame = new();

	/// <summary>The rest of the load ran under the briefing (BuildBehindCard): _Ready goes on from the rehearsal's end.</summary>
	private bool _attachedUnderMovie;
	/// <summary>The load failed in AttachSteps and went back to the shell (or on to an empty world).</summary>
	private bool _attachFailed;
	/// <summary>What the rehearsal leaves the tree's pause at: held under the briefing, else running.</summary>
	private bool _holdPaused;

	/// <summary>
	/// The load after the build, on the main thread: the world into the tree, the sky, the look, the cars and the views, the first
	/// tick, the prewarms and the effects rehearsal, as steps. A <c>null</c> is a point where a frame may be drawn; a
	/// <see cref="DrawnFrame"/> must be; a Task is waited for. Run straight through (<see cref="RunSteps"/> with no budget) it is
	/// the load as it always was; under the briefing it runs a few milliseconds a frame.
	/// </summary>
	// a step that throws past the world's attach (the car's files, the look, the first tick) ends the load as a failed one: an
	// exception out of the steps faulted the load's task, and the card stayed up over a paused tree for good
	private IEnumerable<object?> AttachSteps((Load Start, Node3D? World, System.Exception? Error)? built, LoadingScreen? loading) =>
		GuardedSteps.Of(AttachStepsCore(built, loading), ex => FailAttach(ex, loading));

	/// <summary>
	/// A load that failed after the world was built (<see cref="AttachSteps"/>): back to the shell saying why, a network game back
	/// through its own way out, one named on the command line ended with exit code 2 (nothing to go back to; a capture's run ends
	/// at once rather than at its timeout).
	/// </summary>
	private void FailAttach(System.Exception ex, LoadingScreen? loading)
	{
		_attachFailed = true;
		_status = $"failed to load: {ex.Message}";
		GD.PrintErr(ex.ToString());
		var why = ex is System.IO.FileNotFoundException ? ex.Message : $"{_opt.Mission} could not be loaded: {ex.Message}";
		_holdPaused = false;
		GetTree().Paused = false;
		HoldGameSound(false);
		if (loading is not null && IsInstanceValid(loading)) loading.QueueFree();
		_loading = false;
		if (_net is not null) BackFromNetwork([], why);
		else if (_launch is not null) BackFromLoadFailure(why);
		else
		{
			GD.PrintErr($"{why}: a command-line mission ends the program");
			GetTree().Quit(2);
		}
	}

	private IEnumerable<object?> AttachStepsCore((Load Start, Node3D? World, System.Exception? Error)? built, LoadingScreen? loading)
	{
		// the build is one long frame behind the loading card: timed as a phase, so its hitch line says what it was
		var load = Hitch.Time(Hitch.Phase.Load);
		System.Exception? failed = null;
		IEnumerator<object?>? parts = null;
		try
		{
			if (built is not { } b) LoadMission();
			else if (b.Error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(b.Error).Throw();
			else { _sliceHorizon = true; parts = AttachWorldParts(b.Start, b.World!).GetEnumerator(); }
		}
		catch (System.Exception caught) { failed = caught; }
		// the world into the tree, its sky and its look, a frame let through between them (a mission attaching under its briefing)
		while (failed is null && parts is not null)
		{
			bool more;
			try { more = parts.MoveNext(); }
			catch (System.Exception caught) { failed = caught; break; }
			if (!more) break;
			yield return null;
		}
		parts?.Dispose();
		_sliceHorizon = false;
		if (failed is { } ex)
		{
			_status = $"failed to load: {ex.Message}";
			GD.PrintErr(ex.ToString());
			// from the shell, back to it saying why, rather than an empty world (a custom map missing its terrain)
			if (_launch is { Kind: not I76.Game.Shell.GameKind.Multiplayer })
			{
				load.Dispose();
				if (loading is not null) loading.QueueFree();
				_loading = false;
				BackFromLoadFailure(ex is System.IO.FileNotFoundException ? ex.Message : $"{_opt.Mission} could not be loaded: {ex.Message}");
				_attachFailed = true;
				yield break;
			}
		}
		MissionBuilder.Trace("mission loaded");
		yield return null;
		// the 3D horizon's meshes, a couple a step (AddHorizonTerrain left them)
		if (failed is null && _horizon is { } ring) { while (ring.Finish(2) > 0) yield return null; MissionBuilder.Trace("horizon: meshes"); }
		foreach (var step in AddDropShadowsSteps()) yield return step;
		MissionBuilder.Trace("drop shadows");
		yield return null;
		var loaded = I76.Game.Shell.ShellSettings.Load();
		_drawChoice = loaded.DrawDistanceChoice;
		_vegetation = loaded.Vegetation;   // SpawnCar applies all the settings; a mission without a car has only this
		foreach (var step in SetMode1997Steps(_opt.Mode1997, sliced: true)) yield return step;
		MissionBuilder.Trace("look set");
		yield return null;
		if (_opt.Drive is not null && _builder?.World is not null)
		{
			foreach (var step in SpawnCarSteps(_opt.Drive)) yield return step;
			MissionBuilder.Trace("car spawned");
			yield return null;
			if (_car is { } drv && _damageView is not null) _damageView.Prewarm(drv);   // as a mission's own car gets it (the capture path)
			MissionBuilder.Trace("damage view prewarmed");
			yield return null;
			if (_builder.Scenery is { } sc) sc.Markers.Visible = false;   // the original draws no marker for its keywords
		}
		if (_editorMode && _builder?.World is not null) { StartEditor(); StartRingBuild(); }
		// From the menu the scene is rebuilt after the frame's _Process calls and that frame is still
		// drawn, so tick 0 and the camera choice happen here, or the chase view flashes before a cut-scene.
		if (_sim is not null)
		{
			if (_resumed)
			{
				_sim.Resume();
				_sim.Hold = System.Environment.GetEnvironmentVariable("I76_CHECKPOINT_HOLD") == "1";
				// the CB line on the air picked up where it was: held, as tick 0's sounds are
				if (loading is not null && HoldToFirstPicture) { _holdPaused = true; GetTree().Paused = true; }
			}
			else
			{
				if (_net is null) _sim.Session.SettleCars();
				yield return null;
				// tick 0 runs with the game going, as behind the card: a CB line or sound its script starts then is held by the pause
				// that follows (under a briefing played while loading, at once, in this same step), not heard under the movie
				bool held = GetTree().Paused;
				GetTree().Paused = false;
				MissionBuilder.Trace("first tick: settled");
				_sim.FirstTick();
				MissionBuilder.Trace("first tick: ticked");
				// behind the card too (no briefing, a melee, the 1997 look, a network game), as under a briefing: what tick 0 started
				// (the opening CB line, the first sounds) and the ticks themselves wait, paused, for the mission's first picture
				if (loading is not null && HoldToFirstPicture) _holdPaused = true;
				GetTree().Paused = held || _holdPaused;
				yield return null;
			}
			UpdateScriptCamera();
			MissionBuilder.Trace("first tick: camera");
			yield return null;
		}
		// the plants about the first view, behind the loading card
		_loaded = true;
		StartErrors.Loaded();
		FrameProfiler.MarkLoaded();
		RenderScale.Refresh();   // Render Scale's video memory cap with the mission's textures in
		GD.Print($"view at play: {RenderScale.Describe(GetViewport(), _msaaAhead)}");   // (the multisampling as it applies at the briefing's end)
		MissionBuilder.Trace("first tick: render scale");
		yield return null;
		// the mission's frame rate for the main menu's estimate (Graphic Detail's last line)
		if (!_editorMode && _fpsRecorder is null)
		{
			AddChild(_fpsRecorder = new PlayFpsRecorder { Mission = _opt.Mission ?? "", Look1997 = () => _mode1997 });
			_fpsRecorder.Apply(I76.Game.Shell.ShellSettings.Load());
		}
		MissionBuilder.Trace("first tick done");
		yield return null;
		// the placing on workers, the chunks attached a few milliseconds at a time (a mission loading under its briefing)
		if (_veg is not null) foreach (var step in _veg.PrewarmSteps()) yield return step;
		MissionBuilder.Trace("vegetation prewarmed");
		yield return null;
		_builder?.Scenery?.Trees.Prewarm();
		MissionBuilder.Trace("trees prewarmed");
		load.Dispose();
		MissionBuilder.Trace("car, first tick");
		yield return FinishLightingCalibration();
		MissionBuilder.Trace("lighting calibration applied");
		if (MissionBuilder.TraceOn) TraceFrames(6);
		if (loading is not null) foreach (var step in WarmEffectsSteps()) yield return step;
		// (no rehearsal drew the world: the antialiasing the look set, now)
		if (_msaaAhead is { } msaa) { GetViewport().Msaa3D = msaa; _msaaAhead = null; }
	}

	/// <summary>The longest a step ran past its frame's budget under the briefing, and how many steps did (the movie's late frames' cause).</summary>
	public static double AttachWorstStepMs, AttachStepsOverBudget;

	/// <summary>
	/// Runs <paramref name="steps"/>: a Task is waited for a frame at a time, a <see cref="DrawnFrame"/> waits a frame, and with a
	/// <paramref name="budgetMs"/> over 0 a frame is let through whenever the steps since the last one took that long
	/// (<see cref="_stepBudget"/> may change it meanwhile). With no budget the steps run in the same frame, as plain code would.
	/// </summary>
	private async System.Threading.Tasks.Task RunSteps(IEnumerable<object?> steps, double budgetMs, System.Func<bool>? gate = null, System.Func<bool>? still = null)
	{
		if (budgetMs > 0) _stepBudget = budgetMs;
		var sw = System.Diagnostics.Stopwatch.StartNew();
		double last = 0;
		using var e = steps.GetEnumerator();
		while (true)
		{
			// the gate shut (the card fading, the briefing playing): no step until it opens, the frames drawn meanwhile
			if (gate is not null && !gate())
			{
				while (!gate()) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (!IsInsideTree()) return; }
				sw.Restart(); last = 0;
			}
			// under a playing movie: a step starts only with room before its next frame is due (right after one went up), a few frames at most
			if (budgetMs > 0 && gate is not null && MoviePlayer.NextFrameMs is { } room && room < StepRoomMs)
			{
				for (int w = 0; w < 6 && MoviePlayer.NextFrameMs is { } r && r < StepRoomMs; w++)
				{
					await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
					if (!IsInsideTree()) return;
				}
				sw.Restart(); last = 0;
			}
			_stepRunning = true;
			string before = SlowStepMs > 0 ? MissionBuilder.LastStage : "";
			var (jit0, gc0) = SlowStepMs > 0 ? (System.Runtime.JitInfo.GetCompilationTime(true), System.GC.GetTotalPauseDuration()) : default;
			bool more = e.MoveNext();
			_stepRunning = false;
			double now = sw.Elapsed.TotalMilliseconds, took = now - last;
			// I76_SLOW_STEP_MS: a step that took longer printed with the stamps it ran between, its JIT and GC time
			if (SlowStepMs > 0 && took > SlowStepMs)
				RunLog.Print($"slow step: {took:0} ms from '{before}' to '{MissionBuilder.LastStage}' (jit {(System.Runtime.JitInfo.GetCompilationTime(true) - jit0).TotalMilliseconds:0} ms, gc {(System.GC.GetTotalPauseDuration() - gc0).TotalMilliseconds:0} ms)");
			if (!more) break;
			var step = e.Current;
			last = now;
			if (budgetMs > 0 && took > AttachWorstStepMs) AttachWorstStepMs = took;
			if (budgetMs > 0 && took > _stepBudget) AttachStepsOverBudget++;
			if (step == StillPicture)
			{
				// what follows draws the world: it waits for a still picture (BuildBehindCard's), the 3D back on for it
				_stillWanted = true;
				if (still is not null && !still()) MissionBuilder.Trace("attach: the world's first frames wait for a still picture");
				if (still is not null) while (!still()) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (!IsInsideTree()) return; }
				_stillWanted = false;
				_worldDrawn = true;
				if (_msaaAhead is { } msaa) { GetViewport().Msaa3D = msaa; _msaaAhead = null; }
				SetWorld3D(true);
				sw.Restart(); last = 0;
			}
			else if (step is System.Threading.Tasks.Task t)
			{
				while (!t.IsCompleted) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (!IsInsideTree()) return; }
				sw.Restart(); last = 0;
			}
			else if (step == DrawnFrame || (budgetMs > 0 && sw.Elapsed.TotalMilliseconds >= _stepBudget
				// under a playing movie, steps go on in the same frame while its next picture is far enough off (I76_STEP_FILL=0: one budget a frame)
				&& !(StepFill && gate is not null && _stepBudget < AttachAfterMovieBudgetMs && sw.Elapsed.TotalMilliseconds < StepFillMs && MoviePlayer.NextFrameMs is { } left && left >= StepRoomMs)))
			{
				await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
				if (!IsInsideTree()) return;
				sw.Restart(); last = 0;
			}
			if (_holdPaused) GetTree().Paused = true;
		}
	}

	private double _stepBudget;
	/// <summary>
	/// The load's steps under a playing movie fill the frame up to the room its next picture needs (StepRoomMs), not stopping at the
	/// budget: the steps are short now, and each frame between them cost the .ogv's decode and the frame's own work again
	/// (I76_STEP_FILL=0: a frame ends at the budget, as before).
	/// </summary>
	private static readonly bool StepFill = System.Environment.GetEnvironmentVariable("I76_STEP_FILL") != "0";
	/// <summary>I76_STEP_FILL_MS: the most milliseconds of steps a filled frame runs (default: no limit but the movie's room).</summary>
	private static readonly double StepFillMs = double.TryParse(System.Environment.GetEnvironmentVariable("I76_STEP_FILL_MS"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sf) ? sf : double.PositiveInfinity;
	/// <summary>I76_SLOW_STEP_MS (0: off): a load step longer than this printed with where it ran (RunSteps).</summary>
	private static readonly double SlowStepMs = double.TryParse(System.Environment.GetEnvironmentVariable("I76_SLOW_STEP_MS"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double ss) ? ss : 0;
	/// <summary>The room a step needs before the playing movie's next frame to start (MoviePlayer.NextFrameMs), milliseconds.</summary>
	private const double StepRoomMs = 20;
	/// <summary>The engine calls a sliced step makes before it lets a frame through (SetMode1997Steps and the like), milliseconds.</summary>
	private const double SliceMs = 8;

	/// <summary>
	/// The world drawn into a small viewport of its own while the main one's 3D is off (the effects rehearsal under a playing
	/// briefing): the renderer's pipelines for it made there, the main viewport's settings copied so that they are the same ones.
	/// Made and left drawing; the rehearsal stops it (_spentView), the next load frees it on its card.
	/// </summary>
	private SubViewport SmallWorldView(Camera3D cam)
	{
		var vp = GetViewport();
		var sv = new SubViewport
		{
			Name = "RehearsalView", Size = new Vector2I(344, 144), Msaa3D = _msaaAhead ?? vp.Msaa3D, ScreenSpaceAA = vp.ScreenSpaceAA, UseTaa = vp.UseTaa,
			UseDebanding = vp.UseDebanding, UseHdr2D = vp.UseHdr2D, Scaling3DMode = vp.Scaling3DMode, Scaling3DScale = vp.Scaling3DScale,
			PositionalShadowAtlasSize = vp.PositionalShadowAtlasSize, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
		};
		var c2 = new Camera3D { Fov = cam.Fov, Near = cam.Near, Far = cam.Far, CullMask = cam.CullMask, Environment = cam.Environment, Attributes = cam.Attributes };
		sv.AddChild(c2);
		AddChild(sv);
		c2.GlobalTransform = cam.GlobalTransform;
		c2.Current = true;
		_rehearsalView = sv;
		return sv;
	}

	private SubViewport? _rehearsalView;
	/// <summary>The last rehearsal's small view, stopped (its 3D no longer drawn) and kept: freed with the next one made, or with Main.</summary>
	private SubViewport? _spentView;
	/// <summary>The rest of the load runs under a playing briefing (BuildBehindCard): the effects rehearsal draws into a small viewport of its own.</summary>
	private bool _rehearseUnder;
	/// <summary>A step of AttachSteps after which the steps draw the world (the effects rehearsal's frames): they wait for a still picture.</summary>
	private static readonly object StillPicture = new();
	/// <summary>The steps wait for a still picture (StillPicture): all that is left is the world's own frames.</summary>
	private bool _stillWanted;
	/// <summary>The steps have reached the world's own frames (the rehearsal): its 3D is drawn from here on.</summary>
	private bool _worldDrawn;
	private bool _world3DOff;
	/// <summary>The 3D antialiasing the look set while the world was not drawn (SetMode1997Steps), applied when it is (StillPicture).</summary>
	private Viewport.Msaa? _msaaAhead;

	/// <summary>
	/// The root viewport's 3D drawn or not. While the mission attaches behind a picture that covers the whole window (the playing
	/// briefing, the loading card) the world under it is not drawn: each of those frames drew the whole world for nothing, a frame of
	/// 0.1 to 1.8 s at 3440x1440 under a briefing (the movie's late frames) or behind the card.
	/// </summary>
	private void SetWorld3D(bool on)
	{
		if (_world3DOff != on) return;
		_world3DOff = !on;
		var vp = GetViewport();
		RenderingServer.ViewportSetDisable3D(vp.GetViewportRid(), !on || vp.Disable3D);
	}
	/// <summary>A step of AttachSteps is running (the card's hold is held past its time for it, never cut: BuildBehindCard).</summary>
	private bool _stepRunning;

	/// <summary>A mission's world being built on a thread of its own (<see cref="StartBuildJob"/>); <see cref="World"/> and <see cref="Error"/> once it is done.</summary>
	private sealed class BuildJob(Load start, System.Threading.Thread thread)
	{
		public Load Start { get; } = start;
		public System.Threading.Thread Thread { get; } = thread;
		public Node3D? World;
		public System.Exception? Error;
		public bool Done => !Thread.IsAlive;
		public bool Noted;
	}

	private System.Diagnostics.Stopwatch? _cardClock;

	/// <summary>
	/// The game's sounds and ticks wait for the mission's first picture: the loading card gone, the tree is held still (the sounds
	/// tick 0 started paused with it) until the first frame with the world in it has been drawn, then goes, and the sim does not count
	/// that frame's time as play. That frame is the costliest of the start (the main view's first draw of the world, more so on the
	/// run's first mission), and the sounds used to play over the black or still screen meanwhile. I76_HOLD_FIRST_PICTURE=0: as before.
	/// </summary>
	private async System.Threading.Tasks.Task GoAfterFirstPicture(bool hold)
	{
		if (hold && HoldToFirstPicture)
		{
			GetTree().Paused = true;
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			if (!IsInsideTree()) return;
			_sim?.SkipFrameTime();
		}
		HoldGameSound(false);
		GetTree().Paused = false;
		MissionBuilder.Trace("mission going");
	}

	private static bool _soundHeld;
	/// <summary>The game's buses are held silent for a load (HoldGameSound): a voice line started meanwhile waits for the hold's end (SimDriver).</summary>
	internal static bool GameSoundHeld => _soundHeld;

	/// <summary>
	/// The game's own buses (SFX, Voice, Cues: not the music, a movie's or the shaker's) silenced while a mission loads behind the
	/// card, by a -80 dB stage at the head of each (kept, switched off after); ApplyAudio puts it back on a bus made meanwhile.
	/// </summary>
	private static void HoldGameSound(bool on)
	{
		if (!on && !_soundHeld) return;
		_soundHeld = on;
		foreach (var name in new[] { AudioMix.Sfx, AudioMix.Voice, AudioMix.Cues })
		{
			int bus = AudioServer.GetBusIndex(name);
			if (bus < 0) continue;
			int at = -1;
			for (int k = 0; k < AudioServer.GetBusEffectCount(bus) && at < 0; k++)
				if (AudioServer.GetBusEffect(bus, k) is AudioEffectAmplify { ResourceName: "load_hold" }) at = k;
			if (at < 0)
			{
				if (!on) continue;
				AudioServer.AddBusEffect(bus, new AudioEffectAmplify { VolumeDb = -80, ResourceName = "load_hold" }, 0);
				at = 0;
			}
			AudioServer.SetBusEffectEnabled(bus, at, on);
		}
	}

	private static readonly bool HoldToFirstPicture = System.Environment.GetEnvironmentVariable("I76_HOLD_FIRST_PICTURE") != "0";

	/// <summary>
	/// A movie follows the card (the briefing after a load behind it, as the 1997 look's start; a network co-op game's briefing): it
	/// holds the game itself and covers the world, whose first picture comes after it, so the world is not shown for a frame first.
	/// </summary>
	private bool MovieAfterLoad(bool builtUnderBriefing) => !_resumed && !_editorMode && _opt.Install is not null
		&& (_net is not null ? _netAccept?.Coop is not null && _netBriefing is not null
			: !builtUnderBriefing && _builder?.Settings is { Briefing.Length: > 0 } ws && !_opt.SkipMovies && MoviePlayer.Find(new GameInstall(_opt.Install), ws.Briefing) is not null);

	/// <summary>Runs <paramref name="then"/> after the next frame is drawn (once).</summary>
	private static void OnNextDraw(System.Action then)
		=> RenderingServer.Singleton.Connect(RenderingServer.SignalName.FramePostDraw, Callable.From(then), (uint)GodotObject.ConnectFlags.OneShot);

	/// <summary>
	/// The mission's world built on a thread of its own from now, before the card is drawn (the build makes nodes outside the tree
	/// and touches none in it; the props' material maps are held and put on after, on the main thread). The builder is the game's
	/// (_builder, which the overlay and the views read each frame) only once the thread is done with it.
	/// </summary>
	private BuildJob StartBuildJob(MissionPreload.Job? pre = null)
	{
		var start = pre is { } p ? new Load(p.Install, p.Vfs, p.Msn, p.Clock, p.Builder) : StartLoad();
		if (pre is not null) JitWarm.Start();
		var builder = start.Builder;
		builder.OffMainThread = true;
		builder.VegetationSetting = I76.Game.Shell.ShellSettings.Load().Vegetation;   // (the sward's texture reserved on the thread, VegetationNode.ReserveSward)
		MissionBuilder.Trace(pre is null ? "build: on its own thread" : "build: preloaded on the shell, taken");
		BuildJob? job = null;
		string? requested = _opt.Drive is { Length: > 0 } d ? (d.EndsWith(".vcf", System.StringComparison.OrdinalIgnoreCase) ? d : d + ".vcf") : null;
		int variant = DriverVariant();
		var thread = new System.Threading.Thread(() =>
		{
			LoadProfiler.Open();
			MainThread.Allowed = true;   // (the debug builds' check of the map editor's workers: this thread's engine work is the renderer's queued calls)
			I76.Game.Assets.TextureFactory.PrefetchThreads = System.Math.Max(1, System.Environment.ProcessorCount / 2);   // the briefing's frames first
			try
			{
				// a preload's world: its build waited for (still going, or done on the shell), then the parts the player's pick on the
				// screen decided (the car's, the cockpit's frames), which the preload left out
				if (pre is not null)
				{
					pre.Thread.Join();
					if (pre.Error is { } preError) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(preError).Throw();
					job!.World = pre.World ?? throw new System.InvalidOperationException("the preload made no world");
				}
				else job!.World = builder.Build(start.Msn);
				PrefetchCars(builder, requested); PrefetchCockpitArt(builder, variant);
			}
			catch (System.Exception ex) { job!.Error = ex; }
			start.Clock.Stop();   // the status line's time is the build's, not the card's or the movie's
			LoadProfiler.Event("build done");
		}, 64 << 20) { IsBackground = true, Priority = System.Threading.ThreadPriority.Normal, Name = "mission-build" };
		job = new BuildJob(start, thread);
		if (System.Environment.GetEnvironmentVariable("I76_BUILD_PACE") != "0") FrameLimiter.ForBuild();
		EngineThreads.Start(thread);   // (a quit meanwhile waits for it: the engine must not go from under it)
		return job;
	}

	/// <summary>
	/// The mission's cars' parts (the assembled model, the body, weapon, lamp and wheel meshes and their textures: CarPartsCache), made
	/// on the build's thread after the world, so that the spawn on the main thread only makes their nodes (it was 3 to 6 s of the
	/// main thread's load in t01 and t05, docs/perf/loadtime.md): every placement's .vcf and the car asked for. A car the spawn does
	/// not use costs its parts' memory for the mission; a helicopter's are made again at the spawn (its node edits its rotor).
	/// I76_CAR_PREFETCH=0 leaves them to the spawn.
	/// </summary>
	private static void PrefetchCars(MissionBuilder builder, string? requested)
	{
		if (System.Environment.GetEnvironmentVariable("I76_CAR_PREFETCH") == "0" || builder.World is not { } w || builder.Meshes is null) return;
		var defs = w.Placements.Select(p => p.Definition).Where(d => d is not null && d.EndsWith(".vcf", System.StringComparison.OrdinalIgnoreCase)).Cast<string>()
			.Append(requested).OfType<string>().Distinct(System.StringComparer.OrdinalIgnoreCase).ToList();
		int made = 0;
		foreach (var def in defs)
		{
			try { if (builder.Vfs.Exists(def) && !builder.CarParts.Has(def)) { builder.CarParts.Get(def); made++; } }
			catch (System.Exception ex) { GD.Print($"car prefetch {def}: {ex.Message}"); }   // the spawn makes it, or says why
		}
		MissionBuilder.Trace($"cars prefetched ({made} of {defs.Count})");
	}

	/// <summary>
	/// The player's cockpit's frames (the wheel, the arms, the radar: ~130 pictures, a pack's upscales decoded) on the build's thread
	/// after the cars, which the cockpit's first frame decoded on the main thread (most of the player's car's 1.1 s set-up).
	/// </summary>
	private static void PrefetchCockpitArt(MissionBuilder builder, int variant)
	{
		if (System.Environment.GetEnvironmentVariable("I76_CAR_PREFETCH") == "0" || builder.Textures is not { } tf || builder.Resolver is not { } res) return;
		tf.Prefetch(I76.Game.Sim.Cockpit.ArtStems(variant).Select(res.FindByStem).OfType<string>());   // a .dds of them goes to the GPU as stored
		I76.Game.Sim.RadarFrames.Prefetch(tf, res);
		MissionBuilder.Trace("cockpit art prefetched");
	}

	/// <summary>
	/// The modern look's effects (ModernFx: the explosion, fire and smoke flipbooks into its texture cache, their pipelines) made
	/// under the card while the world builds, a part a frame on a stage far below: none of it needs the mission's world, and the
	/// card is a still picture, so the frames it takes show nothing. The rehearsal after the build finds them made.
	/// </summary>
	private async void WarmModernFxUnderCard()
	{
		if (System.Environment.GetEnvironmentVariable("I76_NO_WARMUP") == "1" || _mode1997) return;
		var stage = new Node3D { Name = "CardFxStage", Position = new Vector3(0, -20000, 0) };
		AddChild(stage);
		try
		{
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			var fx = new I76.Game.Sim.ModernFx { Name = "WarmFx", SceneLight = 1f, ProcessMode = ProcessModeEnum.Always };
			stage.AddChild(fx);
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			foreach (var _ in fx.WarmSteps(stage.GlobalPosition)) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			MissionBuilder.Trace("card: modern effects made");
		}
		catch (System.Exception ex) { GD.PushWarning($"effects under the card: {ex.Message}"); }
		finally { if (IsInstanceValid(stage)) stage.QueueFree(); }
	}

	/// <summary>
	/// The shaders a mission's build makes its materials with, in the order it comes to them (the ground, sky and horizon, the roads,
	/// the modern ground, the scenery's objects, their shadows, the plants). A shader first loaded on the build's thread is made on
	/// the main thread with the frame's other queued calls, under the briefing if the card is gone; loaded here instead, one a
	/// frame behind the still card, and kept for the run, the build finds them made (docs/perf/loadtime.md "The briefing's pace").
	/// </summary>
	private static readonly string[] BuildShaders =
	[
		"terrain_faithful", "sky_dome", "sky_fog", "sky_modern", "horizon_terrain", "horizon_rim", "horizon_near", "road",
		"terrain_modern", "terrain_modern_night", "outside_1997", "object_translucent", "object_back", "object_back_key",
		"object_disabled", "object_open", "drop_shadow_soft", "vegetation", "vegetation_a2c", "vegetation_shade",
		// and those the rest of the load makes under the briefing (the views, the cockpit, the effects): loaded here, on the still card
		"horizon_ring_depth", "cockpit_mirror", "mirror_rim", "binocular_mask", "drop_shadow_1997", "tracer", "tracer_line_1997", "muzzle_flash",
		"fire_patch", "fireball_tail", "flipbook", "damage_smoke", "damage_smoke_modern", "smoke_layer", "skid_mark", "headlight_glare", "rotor_disc",
		"wreck_flame", "wreck_smoke", "cluster_fire", "napalm_stream", "static_flame", "cab_clip", "mirror_2d", "panel_edge_2d", "hud_tone",
	];
	private static readonly List<Shader> _builtShaders = [];

	/// <summary>The port's: <see cref="BuildShaders"/> loaded one a frame while the card is up (<paramref name="cardStill"/>), before the build's thread asks for them.</summary>
	private async void WarmShadersUnderCard(System.Func<bool> cardStill)
	{
		if (System.Environment.GetEnvironmentVariable("I76_CARD_SHADERS") == "0" || _builtShaders.Count > 0) return;
		int made = 0;
		foreach (var name in BuildShaders)
		{
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			if (!IsInsideTree() || !cardStill()) break;
			if (ResourceLoader.Exists($"res://Shaders/{name}.gdshader") && GD.Load<Shader>($"res://Shaders/{name}.gdshader") is { } sh) { _builtShaders.Add(sh); made++; }
		}
		MissionBuilder.Trace($"card: {made} of the build's {BuildShaders.Length} shaders made");
	}

	/// <summary>
	/// The card and the briefing while the world builds (CardSequence), as upstream's 0.12 shows them: the card held
	/// ([port] briefing_card_hold, the port's 1.5 s to upstream's 0.7, the build going behind it from the start; a new press once the
	/// build is done skips the briefing there, none counts before), then black and the briefing while the build goes on; a skip before the mission is
	/// ready is kept with "PLEASE STAND BY" faded in (StandByTag), a movie that runs out holds its last frame under it, and the
	/// mission starts by itself the moment it is ready. The port's (the movie must play clean, docs/perf/loadtime-plan.md round 2):
	/// the rest of the load on the main thread never runs under the playing picture, only behind the card or the held frame (after a
	/// skip it stops where it is for the rest: MoviePlayer.HoldPicture); and while the build's thread works under the playing picture
	/// the same line shows faint over it and no press skips (none kept for later: MovieSkipGate), a new one after it fades does. A movie that could not play brings the card back until the mission is ready. No
	/// briefing: the card until the build is done.
	/// </summary>
	private async System.Threading.Tasks.Task<(Load, Node3D?, System.Exception?)> BuildBehindCard(BuildJob job, string? briefing, LoadingScreen loading)
	{
		// the last rehearsal's small view (stopped under its briefing) freed here, behind the card
		if (_spentView is { } spent && IsInstanceValid(spent)) spent.QueueFree();
		_spentView = null;
		// the look's 3D antialiasing on the main viewport now, on the still card: a change remakes its 3D buffers (about 0.1 s at
		// 3440x1440), which under the playing briefing froze its picture; the look's own setting of it later is then no change
		_antialias = I76.Game.Shell.ShellSettings.Load().Graphics[0x8];
		GetViewport().Msaa3D = Msaa1997(_opt.Mode1997);
		double cardHold = I76.Game.Shell.ShellSettings.Load().BriefingCardHold;
		double hold = 2 * loading.FadeSeconds + cardHold;   // (Step is given the card's time plus its fade-out: in, held, out)
		var seq = new CardSequence(briefing is not null, hold);
		MissionBuilder.Trace($"card: held {cardHold:0.0} s before the briefing");
		// the card's skip: the presses made on it (MovieSkipGate: none counts while the build works, a key still down from the menu
		// must be let go first); one once the build is done skips the briefing, the card up for the rest of the load
		var cardGate = new I76.Game.Ui.MovieSkipGate();
		cardGate.HeldAtStart(MoviePlayer.HeldSkipInputs());
		bool cardSkipped = false;
		// capture hook: I76_CARD_INPUT="click@500;esc@4000" presses (and lets go a frame later) a skip input that many ms after the card came up
		var cardScript = (System.Environment.GetEnvironmentVariable("I76_CARD_INPUT") ?? "").Split(';', System.StringSplitOptions.RemoveEmptyEntries)
			.Select(t => t.Split('@')).Where(p => p.Length == 2 && int.TryParse(p[1], out _)).Select(p => (What: p[0], At: int.Parse(p[1]))).ToList();
		string? cardRelease = null;
		var cardListener = new CardInput { Owner = this, Name = "CardInput" };
		AddChild(cardListener);
		_cardInput = e =>
		{
			if (e is InputEventKey { AltPressed: true } || MoviePlayer.SkipInput(e) is not { } input) return;   // (Alt+Enter is the window's)
			GetViewport().SetInputAsHandled();
			if (!e.IsPressed()) { cardGate.Release(input); return; }
			if (e is InputEventKey { Echo: true }) return;
			if (cardGate.Press(input, loading: !job.Done)) cardSkipped = true;
			else GD.Print($"card: {input} {(job.Done ? "was down as it came up" : "pressed while the mission loads")}, not a skip");
		};
		var over = new System.Threading.Tasks.TaskCompletionSource();
		_cardClock ??= System.Diagnostics.Stopwatch.StartNew();
		bool cardUp = true, movieStarted = false, held = false;
		System.Threading.Tasks.Task? attach = null;
		void Noted()
		{
			if (job.Noted || !job.Done) return;
			job.Noted = true;
			FrameLimiter.Apply(I76.Game.Shell.ShellSettings.Load());
			MissionBuilder.Trace($"build: done ({job.Start.Clock.ElapsedMilliseconds} ms)");
		}
		// The rest of the load (AttachSteps) as soon as the build is done, with the world held still: under the playing briefing too,
		// a few milliseconds of steps between its frames (the world under it not drawn meanwhile: SetWorld3D), so that the line goes on
		// to full and READY comes up over the movie; the steps that draw the world (the effects rehearsal) wait for a still picture
		// (StillPicture: the card, the briefing's held frame, or its end). I76_ATTACH_UNDER_MOVIE=0: none of it under the playing
		// briefing, as before (behind the card or the held frame only), as does [port] load_under_briefing=false; =1 runs it whatever the
		// setting. I76_ATTACH_EARLY=0: all of it after the briefing, as round 1.
		bool early = System.Environment.GetEnvironmentVariable("I76_ATTACH_EARLY") != "0";
		bool underMovie = BriefingOverlap.LoadUnder(I76.Game.Shell.ShellSettings.Load().LoadUnderBriefing, System.Environment.GetEnvironmentVariable("I76_ATTACH_UNDER_MOVIE"));
		_rehearseUnder = underMovie;
		double budget = double.TryParse(System.Environment.GetEnvironmentVariable("I76_ATTACH_BUDGET_MS"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var bm) ? bm : AttachBudgetMs;
		bool fading = false;
		// the briefing's picture stands still under "PLEASE STAND BY" (skipped, or run out, before the mission is ready)
		bool Held() => GetNodeOrNull<MoviePlayer>("Movie") is { Held: true };
		// the mission can start: the rest of the load done (or there is none to do here: a failed build, I76_ATTACH_EARLY=0)
		bool Ready() => attach is { IsCompleted: true } || (job.Done && (job.Error is not null || !early));
		// a step may run: the card up and still (not fading), the briefing held or over; under the playing briefing only with the hook
		bool Gate() => !fading && (cardUp || held || over.Task.IsCompleted || (underMovie && movieStarted));
		// a still picture over the world: the card up and not fading, the briefing held or over
		bool Still() => (cardUp && !fading) || held || over.Task.IsCompleted;
		WarmModernFxUnderCard();
		WarmShadersUnderCard(() => cardUp && !fading);
		void StartAttach()
		{
			if (attach is not null || !early || !job.Done || job.Error is not null) return;
			job.Thread.Join();
			Noted();
			Adopt(job);
			_holdPaused = true;
			GetTree().Paused = true;
			_attachedUnderMovie = true;
			MissionBuilder.Trace($"attach: begins ({(cardUp ? "behind the card" : held ? "behind the briefing's held frame" : "when the briefing stands still")})");
            attach = RunSteps(AttachSteps((job.Start, job.World, job.Error), loading), cardUp || held || over.Task.IsCompleted ? AttachAfterMovieBudgetMs : budget, Gate, Still);
        }
        while (true)
        {
            Noted();
            if (AuditOn) Audit();
			// the world under the card or the briefing is not drawn from the attach's start until the steps draw it (the rehearsal)
			SetWorld3D(_worldDrawn || attach is null);
			if (cardRelease is { } up) { if (MoviePlayer.Scripted(up, false) is { } ue) Input.ParseInputEvent(ue); cardRelease = null; }
			if (_cardInput is not null && cardScript.Count > 0 && _cardClock.Elapsed.TotalMilliseconds >= cardScript[0].At)
			{
				GD.Print($"card: I76_CARD_INPUT sends {cardScript[0].What} at {_cardClock.Elapsed.TotalMilliseconds:0} ms (the build {(job.Done ? "done" : "going")})");
				if (MoviePlayer.Scripted(cardScript[0].What, true) is { } de) { Input.ParseInputEvent(de); cardRelease = cardScript[0].What; }
				cardScript.RemoveAt(0);
			}
			// a skip kept (made once the build's thread is done: none counts while it works) with the rest of the load still to run:
			// the briefing ends and the card comes back with PLEASE STAND BY and its progress line for the rest (the line said PLEASE STAND BY, not
			// READY: a press then is not a promise that the mission starts at once)
			if (movieStarted && !held && job.Done && GetNodeOrNull<MoviePlayer>("Movie") is { SkipWanted: true, Held: false } skipped)
			{
				// all that is left is the world's first frames (StillPicture, about a second): behind the briefing's frame, held
				if (_stillWanted)
				{
					MissionBuilder.Trace("briefing skipped with the world's first frames to draw: its picture held for them");
					skipped.HoldPicture();
				}
				else
				{
					MissionBuilder.Trace("briefing skipped before the mission is ready: the card again, with its progress");
					LoadProfiler.Event("skip to the card");
					skipped.End();
				}
			}
			if (movieStarted && !held && Held())
			{
				held = true;
				try { if (job.Thread.IsAlive) job.Thread.Priority = System.Threading.ThreadPriority.Normal; } catch (System.Threading.ThreadStateException) { }
				LoadProfiler.Event("movie held");
				MissionBuilder.Trace("briefing held: the rest of the load behind its still frame");
				_stepBudget = AttachAfterMovieBudgetMs;   // nothing to keep smooth now but the line's fade
			}
			StartAttach();
			if (_attachFailed) break;   // (FailAttach: back to the shell or out; no briefing for a mission that is not there)
			var was = seq.Now;
			// the card's time is to the movie's first frame: it starts fading out that much before
			var now = seq.Step(_cardClock.Elapsed.TotalSeconds + (cardUp ? loading.FadeSeconds : 0), job.Done, over.Task.IsCompleted, cardSkipped && !fading);
			if (now != CardSequence.Stage.Card) _cardInput = null;
			if (seq.SkippedOnCard && was == CardSequence.Stage.Card)
			{
				LoadProfiler.Event("skipped on the card");
				MissionBuilder.Trace("card: the briefing skipped on it: the rest of the load behind it");
			}
			if (now == CardSequence.Stage.Movie && !movieStarted)
			{
				if (cardUp)
				{
					// (a step in flight finished first: the steps run between frames, so the hold ends at the frame after it)
					double late = _cardClock.Elapsed.TotalSeconds + loading.FadeSeconds - hold;
					CardOverrunMs = System.Math.Max(0, late * 1000);
					MissionBuilder.Trace($"card: held {CardOverrunMs:0} ms past its time");
					fading = true;
					await loading.FadeOut(); cardUp = false; fading = false;
					if (!IsInsideTree()) break;
					MissionBuilder.Trace("loading card: black for the briefing");
				}
				movieStarted = true;
				// under the movie the build gives way to its decoding (at the normal priority behind the card)
				try { if (job.Thread.IsAlive) job.Thread.Priority = System.Threading.ThreadPriority.BelowNormal; } catch (System.Threading.ThreadStateException) { }
				MissionBuilder.Trace("briefing starts");
				OnNextDraw(() => LoadProfiler.Event("movie start"));
				try { PlayMovies(job.Start.Install, [briefing!], () => over.TrySetResult(), waiting: () => !Ready(), loading: () => !job.Done); }
				catch (System.Exception ex) { GD.PrintErr($"movie {briefing}: not played: {ex}"); over.TrySetResult(); }
			}
			if (was == CardSequence.Stage.Movie && now != CardSequence.Stage.Movie)
			{
				try { if (job.Thread.IsAlive) job.Thread.Priority = System.Threading.ThreadPriority.Normal; } catch (System.Threading.ThreadStateException) { }
				LoadProfiler.Event("movie over");
				MissionBuilder.Trace("briefing over");
				_stepBudget = AttachAfterMovieBudgetMs;   // nothing to keep smooth now but the card's ramp
			}
			// the briefing over and the rest of the load done: straight on to the mission, no card
			if (now is CardSequence.Stage.CardAgain or CardSequence.Stage.Attach && attach is { IsCompleted: true } && !cardUp) break;
			// the card back: the briefing gone before the mission is ready (it could not be played; one that runs out is held)
			if (now is CardSequence.Stage.CardAgain or CardSequence.Stage.Attach && !cardUp)
			{
				cardUp = true;
				loading.ShowStandBy();
				OnNextDraw(() => LoadProfiler.Event("card again"));
				fading = true;
				await loading.FadeIn();
				fading = false;
				MissionBuilder.Trace("loading card up, after the briefing");
				if (!IsInsideTree()) break;
				continue;
			}
			if (now == CardSequence.Stage.Attach && (attach is null || attach.IsCompleted)) break;
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			if (!IsInsideTree()) break;
		}
		_cardInput = null;
		cardListener.QueueFree();
		_cardDown = !cardUp;
		SetWorld3D(true);
		if (attach is not null)
		{
			await attach;   // (done, or the briefing's end found it short of its end: it finishes behind the card, at the after-movie budget)
			_holdPaused = false;
			MissionBuilder.Trace("attach: done");
			return (job.Start, job.World, job.Error);
		}
		job.Thread.Join();
		Noted();
		Adopt(job);
		MissionBuilder.Trace("build: behind the card, over");
		return (job.Start, job.World, job.Error);
	}

	/// <summary>The main thread's milliseconds a frame for the rest of the load under the briefing with I76_ATTACH_UNDER_MOVIE=1 (I76_ATTACH_BUDGET_MS).</summary>
	public const double AttachBudgetMs = 4;
	/// <summary>How long the card stayed past its hold, the last start (a step finishing): the load profile's line.</summary>
	public static double CardOverrunMs;
	/// <summary>... and after it, behind the card: long enough to finish soon, short enough for the card's ramp.</summary>
	public const double AttachAfterMovieBudgetMs = 250;
	/// <summary>The briefing ended with the rest of the load done: no card after it (_Ready skips the card's fade out).</summary>
	private bool _cardDown;
	/// <summary>The loading card's skip presses while it leads a briefing (BuildBehindCard), or null.</summary>
	private System.Action<InputEvent>? _cardInput;

	/// <summary>The card's presses, taken while the tree is paused too (the rest of the load can run behind the card, the world held still).</summary>
	private sealed partial class CardInput : Node
	{
		public required Main Owner { get; init; }
		public override void _Ready() => ProcessMode = ProcessModeEnum.Always;
		public override void _Input(InputEvent e) => Owner._cardInput?.Invoke(e);
	}

	/// <summary>The thread's builder becomes the game's, the props' maps put on (here as at the end of a built frame).</summary>
	private void Adopt(BuildJob job)
	{
		if (_builder == job.Start.Builder) return;
		var builder = job.Start.Builder;
		_builder = builder;
		if (builder.Materials is { } mats) { mats.HoldFlush = false; mats.FlushPropMaps(); }
	}

	private static bool _audioSilent;

	/// <summary>I76_LOAD_PROFILE_QUIT=1: quits 3 s into the mission (the harness's run is its load).</summary>
	private async void QuitSoon()
	{
		await ToSignal(GetTree().CreateTimer(3.0, processAlways: true), SceneTreeTimer.SignalName.Timeout);
		// I76_LOAD_PROFILE_NEXT=t05,t01: those missions after it in the same run (the command line's kind: --melee stays), as the shell launches one: what a second load finds made
		if (System.Environment.GetEnvironmentVariable("I76_LOAD_PROFILE_NEXT") is { Length: > 0 } next)
		{
			var rest = next.Split(',', System.StringSplitOptions.RemoveEmptyEntries);
			System.Environment.SetEnvironmentVariable("I76_LOAD_PROFILE_NEXT", string.Join(',', rest.Skip(1)));
			LoadProfiler.Again(rest[0]);
			NextMission = rest[0];
			GetTree().ReloadCurrentScene();
			return;
		}
		GetTree().Quit();
	}

	/// <summary>The rest of the load on the main thread: the built world into the tree, the sky, the music, the camera.</summary>
	private void AttachWorld(Load start, Node3D world) { foreach (var _ in AttachWorldParts(start, world)) { } }

	/// <summary><see cref="AttachWorld"/> in parts, a <c>null</c> between them (AttachSteps).</summary>
	private IEnumerable<object?> AttachWorldParts(Load start, Node3D world)
	{
		var install = start.Install;
		var sw = start.Clock;
		var vfs = start.Vfs;
		_worldRoot.AddChild(world);
		MissionBuilder.Trace("world in tree");
		yield return null;
		foreach (var step in _builder.Scenery!.ModernSteps(!_mode1997, SliceMs)) yield return step;
		yield return null;
		var w = _builder.World!;
		_status = $"{w.Mission.Name}: {sw.ElapsedMilliseconds} ms, {_builder.Terrain!.ChunkCount} chunks, " +
				  $"{_builder.Roads!.Quads} road quads ({_builder.RoadChunks} chunks painted{(_builder.OutsideRoadChunks > 0 ? $", {_builder.OutsideRoadChunks} of them past the tiles" : "")}, {_builder.RoadBakeMs} ms), {_builder.Scenery!.Loaded}/{w.Placements.Count + w.LinePlacements.Count} placements incl. {w.LinePlacements.Count} fence links ({_builder.Scenery.Keywords} keywords, {_builder.Scenery.Failed} failed)";
		GD.Print(_status);
		foreach (var step in ApplySkySteps()) yield return step;
		yield return null;
		AddSoftwareLook(install, vfs);   // MainSoftware.cs
		yield return null;
		MissionBuilder.Trace("sky");
		if (!_opt.NoMusic) PlayMusic(install, _builder.Settings);   // started after the card and the briefing

		// Start over the terrain centre, or where --cam says.
		var c = w.Centre();
		if (_opt.Cam is { Length: >= 3 } cam)
		{
			Rebase(new System.Numerics.Vector3(cam[0], cam[1], cam[2]));
			_cam.Position = Vector3.Zero;
			_cam.SetYawPitch(cam.Length > 3 ? cam[3] : 0, cam.Length > 4 ? cam[4] : 0);
		}
		else
		{
			Rebase(new System.Numerics.Vector3(c.X, c.Y + 60, c.Z));
			_cam.Position = Vector3.Zero;
			_cam.SetYawPitch(0, -15);
		}
		// I76_CAM_AT_LIGHT=1: looking at the mission's sun or moon instead (a capture of the sky's light)
		if (System.Environment.GetEnvironmentVariable("I76_CAM_AT_LIGHT") == "1")
		{
			GD.Print($"camera: at the light {_lightDir}");
			_cam.SetYawPitch(Mathf.RadToDeg(Mathf.Atan2(-_lightDir.X, -_lightDir.Z)), Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(_lightDir.Y, -1, 1))));
		}
	}

	/// <summary>Plays the named movies from smk/ one after another (any missing are passed over), then runs <paramref name="then"/>.</summary>
	/// <param name="waiting">A briefing played while its mission loads: true until the mission can start (MoviePlayer.Waiting: a
	/// skip kept, a movie that runs out held, under "PLEASE STAND BY"); <paramref name="loading"/> true while the load goes on under the
	/// playing picture (the line shown faint over it meanwhile, the port's).</param>
	private void PlayMovies(GameInstall install, IReadOnlyList<string> names, System.Action then, int i = 0, System.Func<bool>? waiting = null, System.Func<bool>? loading = null)
	{
		while (i < names.Count && MoviePlayer.Find(install, names[i]) is null) i++;
		if (i >= names.Count) { then(); BootSplash.Dismiss(); return; }
		DropMenuMusic();   // a briefing or cut-scene has its own sound; the menu track carried over the loading card ends here
		var player = new MoviePlayer
		{
			Path = MoviePlayer.Find(install, names[i])!, Faithful = _opt.Mode1997, Nitro = install.IsNitro, Name = "Movie",
			Waiting = waiting, Loading = loading,
			WaitingTag = waiting is null ? null : new StandByTag { Install = install, Name = "StandBy" },
		};
		GD.Print($"movie: {names[i]}");
		player.Finished += () => { GD.Print($"movie: {names[i]} over"); PlayMovies(install, names, then, i + 1, waiting, loading); };
		AddChild(player);
		BootSplash.Dismiss();
	}

	/// <summary>
	/// A mission script's movie request (opcode 51): the original's start-up plays it at
	/// the top of its next loop, so the mission stands still under it and
	/// the CD music pauses and resumes after.
	/// </summary>
	private void MissionMovie(GameInstall install, string name)
	{
		if (_opt.SkipMovies || MoviePlayer.Find(install, name) is null) return;
		var music = GetNodeOrNull<AudioStreamPlayer>("Music");
		if (music is not null) music.StreamPaused = true;
		// a network game's server does not stop for it: the movie plays over the running game, the car held (SimDriver.InputHeld)
		if (_net is null) GetTree().Paused = true;
		void Resume()
		{
			MissionBuilder.Trace($"movie {name} over: the mission goes on");
			GetTree().Paused = false;
			if (music is null || !IsInstanceValid(music)) return;
			music.StreamPaused = false;
			if (!music.Playing) StartMissionMusic();
		}
		// a movie that cannot be put up leaves the mission going rather than held still under nothing
		try { PlayMovies(install, [name], Resume); }
		catch (System.Exception ex) { GD.PrintErr($"movie {name}: not played: {ex}"); Resume(); }
	}

	/// <summary>A co-op mission's briefing movie (WRLD +0x04) over the loading card, until it ends or is skipped; none when the mission has none.</summary>
	private async System.Threading.Tasks.Task CoopBriefing(string mission)
	{
		var install = new GameInstall(_opt.Install!);
		string? name = null;
		try
		{
			if (install.FindMission(mission) is { } path)
				name = I76.Formats.Mission.WorldSettings.Read(new I76.Formats.Mission.MissionFile(path))?.Briefing;
		}
		catch (System.Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or System.ArgumentException) { }
		if (name is not { Length: > 0 } || MoviePlayer.Find(install, name) is null) return;
		var over = new System.Threading.Tasks.TaskCompletionSource();
		try { PlayMovies(install, [name], () => over.TrySetResult()); }
		catch (System.Exception ex) { GD.PrintErr($"movie {name}: not played: {ex}"); return; }
		await over.Task;
	}

	private string _musicNote = "";

	private string MissionPath(GameInstall install)
	{
		return install.FindMission(_opt.Mission!) ?? throw new System.IO.FileNotFoundException($"miss16/{_opt.Mission}");
	}

	/// <summary>
	/// The mission's CD track (WRLD +0x00, verbatim: a01 asks MCI for track 7), which the GOG install ships as music/N.mp3,
	/// four of them out of disc order (CdMusic). It is made here but starts in <see cref="StartMissionMusic"/>: the original
	/// calls the music start after the load and the briefing (the original's start-up), not while the card is up. What follows
	/// it is MissionMusic's (on to the next track at once through track 14, then track 2, never the shell's; [port] music_tracks=all on through the disc's last; I76_MUSIC_SEQUENCE=retail or gog for the originals' 60 s poll).
	/// </summary>
	private void PlayMusic(GameInstall install, I76.Formats.Mission.WorldSettings? s)
	{
		if (s is null) return;
		if (GetNodeOrNull("Music") is not null) { _status += _musicNote; return; }
		_musicSeq = new I76.Formats.Audio.MissionMusic(I76.Game.Assets.CdMusic.LastTrack(install),
			I76.Formats.Audio.MissionMusic.For(System.Environment.GetEnvironmentVariable("I76_MUSIC_SEQUENCE"), I76.Game.Shell.ShellSettings.Load().MusicTracks != 0), nitro: install.IsNitro);
		_musicTrack = _musicSeq.First((int)s.CdTrack);
		if (I76.Game.Assets.CdMusic.Path(install, _musicTrack) is null) return;
		ApplyAudio(I76.Game.Shell.ShellSettings.Load());
		_musicInstall = install;
		var player = new AudioStreamPlayer { VolumeDb = -8, Name = "Music", Bus = "Music",
			ProcessMode = ProcessModeEnum.Always }; // the card's fade-out pauses the tree; the track plays on through it
		AddChild(player);
		player.Finished += OnMusicFinished;
		// the track's file read and parsed now, behind the loading card, not in the first frame of play
		if (I76.Game.Assets.CdMusic.Path(install, _musicTrack) is { } first)
			_musicReady = (_musicTrack, new AudioStreamMP3 { Data = System.IO.File.ReadAllBytes(first), Loop = false });
		_status += _musicNote = $"\nmusic: track {_musicTrack}";
	}

	private I76.Formats.Audio.MissionMusic? _musicSeq;
	private I76.Formats.Audio.ExtraMusic? _extraMusic;
	private bool _extraMusicRead;

	/// <summary>The next of the player's own songs when this start is one of theirs (ExtraMusic), else null; a file that will not load is skipped.</summary>
	private AudioStream? ExtraSong()
	{
		if (!_extraMusicRead)
		{
			_extraMusicRead = true;
			var files = I76.Formats.Audio.ExtraMusic.Scan(I76.Formats.Audio.ExtraMusic.FolderFor(_opt.MusicExtra ?? System.Environment.GetEnvironmentVariable("I76_MUSIC_EXTRA"), LaunchOptions.LocalRoot()));
			if (files.Count > 0)
			{
				_extraMusic = new I76.Formats.Audio.ExtraMusic(files, I76.Formats.Audio.ExtraMusic.ParseEvery(System.Environment.GetEnvironmentVariable("I76_MUSIC_EXTRA_EVERY")), new System.Random());
				GD.Print($"music-extra: {files.Count} songs");
			}
		}
		if (_extraMusic?.Start() is not { } path) return null;
		try
		{
			var data = System.IO.File.ReadAllBytes(path);
			return path.EndsWith(".ogg", System.StringComparison.OrdinalIgnoreCase) ? AudioStreamOggVorbis.LoadFromBuffer(data) : new AudioStreamMP3 { Data = data, Loop = false };
		}
		catch (System.Exception ex) when (ex is System.IO.IOException or System.UnauthorizedAccessException) { return null; }
	}
	private GameInstall? _musicInstall;
	private int _musicTrack;
	private (int Track, AudioStreamMP3 Stream)? _musicReady;
	private ulong _musicStartedMs;

	/// <summary>Starts the mission's track (once, with the mission under way) and drops the menu track still carried.</summary>
	private void StartMissionMusic(double from = 0)
	{
		if (GetNodeOrNull<AudioStreamPlayer>("Music") is { } p && !p.Playing && p.Stream is null) PlayMusicTrack(p, _musicTrack, from);
		I76.Game.Shell.Shell.DropCarriedMusic(GetTree());
	}

	/// <summary>Ends the menu track carried through the scene reload (a briefing or a cut-scene has taken over); logs when one was playing.</summary>
	private void DropMenuMusic()
	{
		if (GetTree().Root.GetNodeOrNull(I76.Game.Shell.Shell.CarriedMusicName) is null) return;
		GD.Print("music: the menu track stops");
		I76.Game.Shell.Shell.DropCarriedMusic(GetTree());
	}

	private void PlayMusicTrack(AudioStreamPlayer p, int track, double from = 0)
	{
		if (_musicInstall is null || I76.Game.Assets.CdMusic.Path(_musicInstall, track) is not { } file) return;
		_musicTrack = track;
		// the player's own song in place of the disc track on every Nth start (not when resuming into one); the track number stays the
		// disc's, so the sequence goes on from it afterwards
		var own = from == 0 ? ExtraSong() : null;
		if (own is not null) p.Stream = own;
		else if (_musicReady is { } ready && ready.Track == track) { p.Stream = ready.Stream; _musicReady = null; }
		else p.Stream = new AudioStreamMP3 { Data = System.IO.File.ReadAllBytes(file), Loop = false };
		if (_musicStartedMs == 0) _musicStartedMs = Time.GetTicksMsec() - (ulong)(from * 1000);
		p.Play((float)from);
		GD.Print(own is null ? $"music: track {track}" : $"music: track {track} (your own song)");
	}

	/// <summary>A track ended: the next one after the poller's wait (MissionMusic).</summary>
	private async void OnMusicFinished()
	{
		if (_musicSeq is null || GetNodeOrNull<AudioStreamPlayer>("Music") is not { } p) return;
		int next = _musicSeq.Next(_musicTrack);
		double wait = _musicSeq.Wait(_musicTrack, (Time.GetTicksMsec() - _musicStartedMs) / 1000.0);
		if (wait > 0.05)
		{
			await ToSignal(GetTree().CreateTimer(wait, processAlways: true), SceneTreeTimer.SignalName.Timeout);
			if (!IsInstanceValid(p) || p.Playing) return;
		}
		PlayMusicTrack(p, next);
	}

	/// <summary>The mission's sky texture on the engine's dome, in both modes; modern fogs toward its average colour.</summary>
	private void ApplySky() { foreach (var _ in ApplySkySteps()) { } }

	/// <summary><see cref="ApplySky"/> as steps, a <c>null</c> between its parts (AttachWorldParts).</summary>
	private IEnumerable<object?> ApplySkySteps()
	{
		var shellNow = I76.Game.Shell.ShellSettings.Load();
		I76.Game.Sim.OriginalBehavior.SkySpeed = I76.Sim.Views.PresentationSpeed.Factor(shellNow.SkySpeed);   // [port] sky_speed, before the materials take it
		_lighting = LightingOf(shellNow);   // the calibration is solved here, before ApplyGraphics
		if (_builder?.SkyTexture is not { } tex) yield break;
		if (VolumetricSupported && CloudsMode(shellNow) == I76.Formats.Imaging.CloudNoise.Volumetric) StartCloudNoise();   // MainClouds.cs
		var mat = _sky1997 = new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/sky_dome.gdshader") };
		mat.SetShaderParameter("clouds", tex);
		mat.SetShaderParameter("far_clip", Far1997);
		mat.SetShaderParameter("origin_y", _origin.Y);
		mat.SetShaderParameter("scroll_per_second", I76.Game.Sim.SimClock.SkyRate(I76.Game.Sim.SimClock.SkyScrollPerSecond));   // the 1997 sky scrolls a fixed amount a frame, the sim tick
		var light = _builder.Light;
		var l = Coords.ToGodot(light.Direction).Normalized();
		if (_builder.Horizon1997 is { } hz) { mat.SetShaderParameter("horizon", hz); mat.SetShaderParameter("has_horizon", true); }
		if (_builder.Sprite is { } sp)
		{
			mat.SetShaderParameter("sprite", sp);
			mat.SetShaderParameter("has_sprite", true);
			mat.SetShaderParameter("sprite_dir", l);
			mat.SetShaderParameter("sprite_radius", light.IsDay ? 0.06f : 0.08f);
		}
		// The mission's sun or moon: direction from the preset, strength from its intensity.
		_sun.LookAt(-l, Mathf.Abs(l.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
		_sun.LightEnergy = _sunEnergy = 1.3f * light.Intensity;
		_sun.LightColor = light.IsDay ? new Color(1f, 0.96f, 0.88f) : new Color(0.6f, 0.7f, 1f);
		_modernEnv.AmbientLightEnergy = _ambientEnergy = light.IsDay ? 0.6f : 0.25f;
		I76.Game.World.ObjectLight.Set("i76_light_dir", l);
		_lightDir = l;
		I76.Game.World.ObjectLight.Set("i76_light_intensity", light.Intensity);
		I76.Game.Sim.LampStrength.Set(I76.Game.Sim.Daylight.Of(light.IsDay, light.Intensity), I76.Game.Sim.Daylight.GroundOf(light.Intensity, light.Direction.Y));
		GD.Print($"lamps: daylight {I76.Game.Sim.Daylight.Current:0.###}, ground light {I76.Game.Sim.Daylight.Ground:0.###}, thrown share {I76.Game.Sim.ThrownLight.Lamp(I76.Game.Sim.Daylight.Current, I76.Game.Sim.LampStrength.HeadDayFloor, false, I76.Game.Sim.Daylight.Ground):0.###} (bright {I76.Game.Sim.ThrownLight.Lamp(I76.Game.Sim.Daylight.Current, I76.Game.Sim.LampStrength.HeadDayFloor, true, 0f):0.###})");
		I76.Game.World.ObjectLight.Set("i76_ambient", light.Ambient);
		I76.Game.World.ObjectLight.Set("i76_night", !light.IsDay);
		I76.Game.World.ObjectLight.Set("i76_fade", new Vector2(I76.Formats.Mission.Lighting.FadeA, I76.Formats.Mission.Lighting.FadeB));
		I76.Game.World.ObjectLight.SetRamp(_cardRamp = LumaRamp());
		var sky = new Sky { SkyMaterial = mat, ProcessMode = Sky.ProcessModeEnum.Realtime };
		var modernSky = ModernSky(mat, light);
		modernSky.SetShaderParameter("scroll_per_second", I76.Game.Sim.SimClock.SkyRate(I76.Game.Sim.SimClock.ModernSkyScrollPerSecond));   // [port] sky_speed
		yield return null;
		foreach (var step in AddHorizonTerrainSteps(modernSky, light)) yield return step;
		yield return null;
		// the modern sky's clouds move (TIME), so its radiance (ambient light and reflections) is redone all the
		// time: Incremental spreads each redo over a few frames (0.45 ms a frame less than Realtime's every frame);
		// the sky itself is drawn every frame either way. I76_SKY_REALTIME=1 for the old way.
		_calibratedSky = modernSky;
		_calibratedLight = light;
		MissionBuilder.Trace("sky materials");
		yield return null;
		// at a load: its arithmetic beside the rest of the load (I76_CALIBRATION_BESIDE=0: here, as before)
		SolveLightingCalibration(background: System.Environment.GetEnvironmentVariable("I76_CALIBRATION_BESIDE") != "0");
		MissionBuilder.Trace("lighting calibration");
		yield return null;
		_modernEnv.Sky = new Sky { SkyMaterial = modernSky,
			ProcessMode = System.Environment.GetEnvironmentVariable("I76_SKY_REALTIME") == "1" ? Sky.ProcessModeEnum.Realtime : Sky.ProcessModeEnum.Incremental };
		yield return null;
		AddSkyFog(modernSky);
		yield return null;
		ApplyLightingCalibration();   // (the fog's copy of the sky)
		yield return null;
		_env1997.BackgroundMode = Environment.BGMode.Sky;
		_env1997.Sky = sky;
		// no ambient: the 1997 shaders carry the engine's own light, and light() adds only the sun's shadow
		_env1997.AmbientLightSource = Environment.AmbientSource.Disabled;
		_env1997.ReflectedLightSource = Environment.ReflectionSource.Disabled;
	}

	/// <summary>
	/// [port] lighting_calibration: off, the calibration under Filmic, (on) under the card's curve with the sky in the texture's colours,
	/// or (sunlit) as on with the sun's energy solved too by day, for the 1997 look's contrast (LightingCalibration.SolveSunlit), and the
	/// palette grade toward the mission's 16-bit palette.
	/// </summary>
	private enum Lighting { Off, Filmic, Card, Sunlit }

	/// <summary>Through the card's curve, the sky in the texture's colours: on and sunlit.</summary>
	private static bool IsCard(Lighting l) => l is Lighting.Card or Lighting.Sunlit;

	private static Lighting LightingOf(I76.Game.Shell.ShellSettings s) => _moodCal ?? (!s.LightingCalibration ? Lighting.Off : s.LightingFilmic ? Lighting.Filmic : s.LightingSunlit ? Lighting.Sunlit : Lighting.Card);

	private Lighting _lighting = Lighting.Card;
	private I76.Formats.Imaging.LightingCalibration.Result _calibration = I76.Formats.Imaging.LightingCalibration.Result.None;
	private float _ambientEnergy = 0.6f;
	private float _sunEnergy = 1.3f;
	private int _brightnessLevel = I76.Formats.Imaging.MonitorBrightness.Default;
	private ShaderMaterial? _calibratedSky;
	private I76.Formats.Mission.LightPreset? _calibratedLight;

	/// <summary>
	/// The modern sky's colours (sky_modern.gdshaderinc): zenith, horizon, clouds and their shade, its gain, the gain its ambient
	/// light was tuned at (the scene's light from the sky is its colours times that and the ambient energy), and whether each point
	/// of the dome takes the texture's own colour; Albedo, upstream's cloud_albedo: how much the clouds are drawn in the texture's own
	/// colours by the modern sky's own rule (the original's sky takes them through Texture instead, and the volumetric clouds then
	/// take them whole, sky_volumetric.gdshaderinc).
	/// </summary>
	private readonly record struct SkyColours(Color Zenith, Color Horizon, Color Cloud, Color Shade, float Gain, float AmbientGain, bool Texture, float Albedo = 0f);

	/// <summary>The modern look's own sky colours (lighting_calibration off or filmic) and the original's (on).</summary>
	private SkyColours _skyModern, _skyOriginal;

	private SkyColours SkyFor(Lighting l) => IsCard(l) ? _skyOriginal : _skyModern;

	/// <summary>
	/// The modern look's lighting calibration (LightingCalibration, [port] lighting_calibration): the exposure, the ground's
	/// tint, the objects' share of the sky light and their tint that show this mission, over its own map and on a car's faces,
	/// as the 1997 look lights it, from its ground texture, light ramp, sun and sky. The modern light is the sun's
	/// (energy·colour on the normal) and the sky's, taken as its energy times the mean of the sky's zenith, horizon and cloud
	/// colours (linear) from above the horizon and the horizon panels' foot (what the radiance map holds there) from below.
	/// By day only: a night's light is the cars' and the moon's (left as tuned).
	/// </summary>
	private void SolveLightingCalibration(bool background = false)
	{
		_calibration = I76.Formats.Imaging.LightingCalibration.Result.None;
		_calibrationJob = null;
		if (_lighting == Lighting.Off || _calibratedSky is null || _calibratedLight is not { } light || (!light.IsDay && !IsCard(_lighting)) || _builder?.World is not { } world
			|| _builder.TerrainMaterial?.GetShaderParameter("ground_tex").As<Texture2D>()?.GetImage() is not { } img) { ApplyLightingCalibration(); return; }
		var sw = System.Diagnostics.Stopwatch.StartNew();
		if (img.IsCompressed()) img.Decompress();
		img.Convert(Image.Format.Rgb8);
		img.Resize(8, 8, Image.Interpolation.Lanczos);
		static I76.Formats.Imaging.LightingCalibration.Rgb Lin(Color c, float k) { var x = c.SrgbToLinear(); return new(x.R * k, x.G * k, x.B * k); }
		// the sky's light as the radiance map holds it: its colours times the gain its ambient was set for, times the ambient energy
		var sc = SkyFor(_lighting);
		float gain = sc.AmbientGain * _ambientEnergy / 3;
		double chroma = RadianceChroma(_lighting);
		static I76.Formats.Imaging.LightingCalibration.Rgb Grey(I76.Formats.Imaging.LightingCalibration.Rgb c, double k) { double l = c.Luminance * (1 - k); return new(l + c.R * k, l + c.G * k, l + c.B * k); }
		var skyUp = Grey(Lin(sc.Zenith, gain) + Lin(sc.Horizon, gain) + Lin(sc.Cloud, gain), chroma);
		var skyDown = Grey(Lin(HorizonFoot() ?? sc.Horizon * 0.8f, _horizonFootFound ? _ambientEnergy : sc.AmbientGain * _ambientEnergy), chroma);
		var sun = Lin(_sun.LightColor, _sunEnergy);
		var curve = IsCard(_lighting) ? I76.Formats.Imaging.LightingCalibration.ToneCurve.Card : I76.Formats.Imaging.LightingCalibration.ToneCurve.Filmic;
		bool card = curve == I76.Formats.Imaging.LightingCalibration.ToneCurve.Card;
		bool sunlit = _lighting == Lighting.Sunlit && light.IsDay;
		// (I76_MOOD sunlitkeep=X: another share of the plain exposure kept, for the comparisons)
		double keep = _mood.TryGetValue("sunlitkeep", out var sk) && double.TryParse(sk, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double kv) ? kv : I76.Formats.Imaging.LightingCalibration.SunlitKeep;
		double Num(string k, double d) => _mood.TryGetValue(k, out var t) && double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : d;
		double expGain = Num("sunlitexp", I76.Formats.Imaging.LightingCalibration.SunlitExposure), sunBoost = Num("sunlitsun", I76.Formats.Imaging.LightingCalibration.SunlitBoost);
		bool floorTop = _mood.TryGetValue("sunlitfloor", out var sfl) ? sfl != "mean" : I76.Formats.Imaging.LightingCalibration.SunlitFloorOnTop;
		double minGain = _mood.TryGetValue("sunlitmin", out var sm) && double.TryParse(sm, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double mv) ? mv : I76.Formats.Imaging.LightingCalibration.SunlitMinGain;
		// the objects' sky light as the solve takes it: with the sky's light at its energy (SkyLightFixed) the estimate itself; else as measured before
		double objectSky = SkyLightFixed ? I76.Formats.Imaging.LightingCalibration.HonestObjectSky
			: card ? I76.Formats.Imaging.LightingCalibration.CardObjectSky : I76.Formats.Imaging.LightingCalibration.ObjectSky;
		var luma = LumaBytes();
		var pixels = img.GetData();
		// the cells and the solve are the Formats library's arithmetic: at a mission's load on a worker while the rest of the load
		// goes on behind the card (FinishLightingCalibration applies it before the card goes), else here
		// kept in the bake cache by everything the solve reads (CalibrationCache): a mission started again skips it; I76_CALIBRATION_CACHE=0 solves every time
		var cache = System.Environment.GetEnvironmentVariable("I76_CALIBRATION_CACHE") == "0" ? null : MissionBuilder.Cache;
		long solveMs = 0;
		I76.Formats.Imaging.LightingCalibration.Result Solve(out int kinds)
		{
			string key = I76.Formats.Imaging.CalibrationCache.KeyOf(pixels, world.Terrain.ContentHash(), luma, light.Direction, light.Intensity, light.Ambient, light.IsDay, sun, skyUp, skyDown, curve, $"{(sunlit ? $"sunlit {keep} {minGain} {floorTop} {expGain} {sunBoost} " : "")}objects {objectSky}");
			int n = 0;
			var r = I76.Formats.Imaging.CalibrationCache.GetOrSolve(cache, key, () => Solved(out n), out bool hit);
			kinds = hit ? -1 : n;
			solveMs = sw.ElapsedMilliseconds;
			return r;
		}
		I76.Formats.Imaging.LightingCalibration.Result Solved(out int kinds)
		{
			// (the sunlit look's ground with the terrain's cast shadows, which the modern look draws and the original has not)
			var ground = I76.Formats.Imaging.LightingCalibration.Cells(world.Terrain, 8, light.Direction, luma, light.Ambient, sun, skyUp, card ? I76.Formats.Imaging.LightingCalibration.CardFlatWeight : 0, castShadows: sunlit);
			kinds = ground.Count;
			// a night through the card's curve: the moon's share alone (NightLight)
			if (!light.IsDay) return I76.Formats.Imaging.LightingCalibration.Result.None with { Moon = I76.Formats.Imaging.LightingCalibration.NightMoon(pixels, ground, sun * I76.Formats.Imaging.LightingCalibration.GroundGlint) };
			var objects = I76.Formats.Imaging.LightingCalibration.ObjectCells(light.Direction, luma, light.Intensity, light.Ambient, sun, skyUp, skyDown, objectSky);
			kinds = ground.Count;
			if (sunlit)
			{
				// the sun's share too, for the 1997 look's contrast over the map's slopes as they are (each cell alike)
				var contrast = I76.Formats.Imaging.LightingCalibration.Cells(world.Terrain, 8, light.Direction, luma, light.Ambient, sun, skyUp, castShadows: true);
				return I76.Formats.Imaging.LightingCalibration.SolveSunlit(pixels, ground, objects, contrast, curve, keep, minGain, floorTop, expGain, sunBoost);
			}
			return I76.Formats.Imaging.LightingCalibration.Solve(pixels, ground, objects, curve);
		}
		void Done(I76.Formats.Imaging.LightingCalibration.Result c, int kinds)
		{
			_calibration = c;
			GD.Print($"lighting calibration ({curve}): {(kinds < 0 ? "kept" : $"{kinds} kinds of cell")}, exposure {c.Exposure:0.000}, sky light {c.Sky:0.000}, ground tint {c.GroundTint.R:0.000} {c.GroundTint.G:0.000} {c.GroundTint.B:0.000}, "
				+ $"object tint {c.ObjectTint.R:0.000} {c.ObjectTint.G:0.000} {c.ObjectTint.B:0.000}, moon {c.Moon:0.000}, sun x{c.SunGain:0.000}, {solveMs} ms{(background ? $" (beside the load, applied at {sw.ElapsedMilliseconds} ms)" : "")}");
			ApplyLightingCalibration();
		}
		if (background)
		{
			var job = System.Threading.Tasks.Task.Run(() => { var r = Solve(out int k); return (r, k); });
			_calibrationJob = job;
			_calibrationDone = () => { if (job.IsCompletedSuccessfully) Done(job.Result.r, job.Result.k); else GD.PrintErr($"lighting calibration: {job.Exception?.GetBaseException().Message}"); };
			ApplyLightingCalibration();   // (uncalibrated until it is done: behind the card)
			return;
		}
		var res = Solve(out int n);
		Done(res, n);
	}

	private System.Threading.Tasks.Task? _calibrationJob;
	private System.Action? _calibrationDone;

	/// <summary>The load's lighting calibration (solved beside the rest of the load, SolveLightingCalibration) applied, once it is done.</summary>
	private async System.Threading.Tasks.Task FinishLightingCalibration()
	{
		if (_calibrationJob is not { } job) return;
		if (!job.IsCompleted)
		{
			// the world held still meanwhile, as under the effects rehearsal: the mission does not start behind the card
			bool was = GetTree().Paused;
			GetTree().Paused = true;
			while (!job.IsCompleted) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); if (!IsInsideTree()) return; }
			GetTree().Paused = was;
		}
		if (_calibrationJob != job) return;   // (solved again meanwhile: a setting changed)
		_calibrationJob = null;
		_calibrationDone?.Invoke();
		_calibrationDone = null;
	}

	private bool _horizonFootFound;

	/// <summary>The horizon panels' foot row (sRGB, by coverage), which the sky's radiance map carries on below the horizon; null without panels.</summary>
	private Color? HorizonFoot()
	{
		_horizonFootFound = false;
		if (_builder?.Horizon is not { } hz) return null;
		double r = 0, g = 0, b = 0, a = 0;
		int n = 0;
		for (int i = 0; i < hz.GetLayers(); i++)
		{
			if (hz.GetLayerData(i) is not { } im) continue;
			if (im.IsCompressed()) im.Decompress();
			int y = (int)(0.002f * im.GetHeight());
			for (int x = 0; x < im.GetWidth(); x++)
			{
				var p = im.GetPixel(x, y);
				r += p.R * p.A; g += p.G * p.A; b += p.B * p.A; a += p.A; n++;
			}
		}
		if (a <= 0) return null;
		_horizonFootFound = true;
		return new Color((float)(r / a), (float)(g / a), (float)(b / a));
	}

	/// <summary>
	/// The calibration in the modern look, or none ([port] lighting_calibration=off). Through the card's curve (on) the frame is
	/// tonemapped linearly at the exposure over the curve's headroom and shown through LightingCalibration.CardToneTable as the
	/// colour correction (Monitor Brightness's palette curve in it, as in the 1997 look), and the sky, which is not lit, takes the
	/// whole exposure back, so it shows the texture's colours as the 1997 dome does. Through Filmic (filmic, off) the sky takes half
	/// the exposure's change (in log), which kept the measured skies (T01, T05, M01, T10) near the 1997 dome's lightness. Either way
	/// the ambient energy undoes the sky's gain, so the light it gives is what the solve took.
	/// </summary>
	private void ApplyLightingCalibration()
	{
		var c = _lighting != Lighting.Off ? _calibration : I76.Formats.Imaging.LightingCalibration.Result.None;
		bool card = IsCard(_lighting);
		var sc = SkyFor(_lighting);
		float back = card ? 1f / (float)c.Exposure : 1f / Mathf.Sqrt((float)c.Exposure);
		// at night, whatever the calibration: the moon the ground's light, the roads at the original's share of it, the sky darkened
		// over it (NightLight); by day nothing
		var night = _calibratedLight is { IsDay: false } n ? NightLight(n, c.Moon) : I76.Game.World.NightDial.Levels.Neutral;
		float moon = night.Moon;
		// (sunlit, by day: the sun's energy times its solved factor; 1 otherwise)
		if (_sun is not null) _sun.LightEnergy = _sunEnergy * moon * (float)c.SunGain;
		foreach (var (name, value) in I76.Game.World.NightDial.Globals(night)) RenderingServer.GlobalShaderParameterSet(name, value);
		back *= night.Sky;
		if (_modernEnv is not null)
		{
			_modernEnv.AdjustmentEnabled = true;
			_modernEnv.TonemapMode = card ? Environment.ToneMapper.Linear : Environment.ToneMapper.Filmic;
			_modernEnv.TonemapExposure = (float)(card ? c.Exposure / I76.Formats.Imaging.LightingCalibration.Headroom : c.Exposure);
			_modernEnv.AdjustmentColorCorrection = card ? CardTone(_brightnessLevel) : null;
			_modernEnv.AdjustmentBrightness = card ? 1f : ModernBrightness(_brightnessLevel);
			if (_calibratedSky is not null)
			{
				float ambient = _ambientEnergy * moon * sc.AmbientGain / (sc.Gain * back);
				_modernEnv.AmbientLightEnergy = ambient;
				// the sky's light at that energy: Godot ignores ambient_light_energy while the sky's contribution is 1 (the whole
				// radiance reached the scene, about ten times the light the calibration solved for by day: the shadows filled in),
				// and mixes the radiance by the contribution with the ambient colour (black) by the rest; the reflections keep the
				// whole radiance. Over 1 (a night's dark sky) the contribution stays 1, the radiance as before. I76_MOOD skyfix=0: the old way.
				_modernEnv.AmbientLightColor = Colors.Black;
				_modernEnv.AmbientLightSkyContribution = SkyLightFixed ? SkyContribution(ambient) : 1f;
			}
		}
		if (_calibratedSky is not null)
		{
			foreach (var m in new[] { _calibratedSky, _skyFog?.MaterialOverride as ShaderMaterial })
			{
				m?.SetShaderParameter("zenith_color", sc.Zenith);
				m?.SetShaderParameter("horizon_color", sc.Horizon);
				m?.SetShaderParameter("cloud_color", sc.Cloud);
				m?.SetShaderParameter("cloud_shade", sc.Shade);
				m?.SetShaderParameter("texture_colours", sc.Texture);
				m?.SetShaderParameter("cloud_albedo", sc.Albedo);
				m?.SetShaderParameter("sky_gain", sc.Gain * back);
				m?.SetShaderParameter("radiance_chroma", (float)RadianceChroma(_lighting));
			}
			if (_horizon?.Material is not null) { _horizon.Set("horizon_color", sc.Horizon); _horizon.Set("haze_gain", card ? sc.Gain * back : 1f); }
			// (and the ground past the map near the camera, whose material copies the ring's parameters when given it)
			if (_horizon?.Material is not null && _builder?.OutsideNode is { Modern: not null } outside) outside.Modern = _horizon.Material;
		}
		RenderingServer.GlobalShaderParameterSet("i76_ground_tint", new Vector3((float)c.GroundTint.R, (float)c.GroundTint.G, (float)c.GroundTint.B));
		RenderingServer.GlobalShaderParameterSet("i76_object_tint", new Vector3((float)c.ObjectTint.R, (float)c.ObjectTint.G, (float)c.ObjectTint.B));
		RenderingServer.GlobalShaderParameterSet("i76_prelit_gain", 1f / (float)c.Exposure);
		I76.Game.Sim.LampStrength.SetExposure((float)c.Exposure);   // the lamps' light set on the screen (LampStrength.Gain)
		// the scenery's own night lights and its full-bright faces (StationLight): the faces as painted, through the exposure as the prelit art is
		I76.Game.World.StationLight.Apply(night: _calibratedLight is { IsDay: false }, gain: 1f / (float)c.Exposure);
		RenderingServer.GlobalShaderParameterSet("i76_object_sky", (float)c.Sky);
		RenderingServer.GlobalShaderParameterSet("i76_glass_pane", card && _calibratedSky is not null ? (float)I76.Formats.Imaging.LightingCalibration.CardGlassPane : 0.3f);
		ApplyHudTone();
		MoodApply();   // the mood prototypes (MainMood.cs; nothing unless I76_MOOD or I76_SHOT_SEQ asks)
	}

	/// <summary>
	/// A night preset's light in the modern look (I76.Game.World.NightDial), under every lighting_calibration: through the card's curve
	/// (on) the moon's share of its own light is <paramref name="solved"/> (LightingCalibration.NightMoon: what shows the map's ground
	/// under the moon as the modern look's own night shows it through Filmic, the ground near black, as chosen at the console); through
	/// Filmic (off, filmic) the whole moon, which is that level. Then how much of the original's light the ground takes besides
	/// (LightingCalibration.NightGround: 0), the share of the ground's light a road keeps (LightingCalibration.NightRoad through the
	/// curve in use: the original lights its roads by the preset's intensity through the ramp, near its floor, and the ground by the
	/// light's direction alone, so the road is the darker band and the headlamps show it; the modern moon lit both alike, so the roads
	/// shone over the ground), the sky's gain over its own (LightingCalibration.NightSky, NightSkyFilmic), how much of the ground's own
	/// colour the moon's light on it keeps (NightChroma) and how far that light is turned toward moonlight's warm white (NightWarm).
	/// The Developer panel's Night sliders scale the first three and set the colour's ([port] night_moon ...); I76_NIGHT_MOON,
	/// I76_NIGHT_GROUND, I76_NIGHT_ROAD, I76_NIGHT_SKY, I76_NIGHT_CHROMA and I76_NIGHT_WARM set each outright for a comparison
	/// (1, 0, 1, 1, 0, 0: the modern look's own night but for the tone curve; 1, 1, 1, 1, 0, 0: the 1997 look's levels).
	/// </summary>
	private I76.Game.World.NightDial.Levels NightLight(I76.Formats.Mission.LightPreset light, double solved)
	{
		var c = (_sun?.LightColor ?? Colors.White).SrgbToLinear();
		double lum = 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
		bool card = IsCard(_lighting);
		var curve = card ? I76.Formats.Imaging.LightingCalibration.ToneCurve.Card : I76.Formats.Imaging.LightingCalibration.ToneCurve.Filmic;
		var luma = LumaBytes();
		return I76.Game.World.NightDial.Night(card, solved,
			moon => I76.Formats.Imaging.LightingCalibration.NightRoad(luma, light.Intensity, light.Direction.Y, light.Ambient, _sunEnergy * moon * lum, curve),
			_nightDial, I76.Game.World.NightDial.Env, _nightSkyNorm);
	}

	/// <summary>The Developer panel's Night sliders ([port] night_moon ...), from the settings at ApplyGraphics.</summary>
	private I76.Game.World.NightDial.Dial _nightDial = new();

	/// <summary>The mission's night sky gain over the reference's (NightDial.SkyNorm), from its sky texture at the load; I76_NIGHT_NORM=0 leaves it 1.</summary>
	private double _nightSkyNorm = 1;

	/// <summary>How much of the sky's colour its light on the scene keeps (sky_modern.gdshaderinc radiance_chroma).</summary>
	/// <summary>The sky's light at the energy asked for (always, but for I76_MOOD skyfix=0, the comparisons' old way).</summary>
	private bool SkyLightFixed => !_mood.TryGetValue("skyfix", out var sf) || sf != "0";

	/// <summary>The sky's contribution that gives the scene <paramref name="energy"/> times the sky's radiance (0..1).</summary>
	public static float SkyContribution(float energy) => float.IsFinite(energy) ? Mathf.Clamp(energy, 0f, 1f) : 1f;

	private static double RadianceChroma(Lighting l) => IsCard(l) ? I76.Formats.Imaging.LightingCalibration.CardRadianceChroma : 1;

	private readonly Dictionary<int, ImageTexture> _cardTones = [];

	/// <summary>The modern look's colour correction through the card's curve for Monitor Brightness <paramref name="level"/> (LightingCalibration.CardToneTable).</summary>
	private ImageTexture CardTone(int level)
	{
		level = I76.Formats.Imaging.MonitorBrightness.Level(level);
		if (_cardTones.TryGetValue(level, out var t)) return t;
		const int n = 1024;
		var curve = I76.Formats.Imaging.LightingCalibration.CardToneTable(n, level);
		var img = Image.CreateEmpty(n, 1, false, Image.Format.Rgbf);
		for (int i = 0; i < n; i++) img.SetPixel(i, 0, new Color((float)curve[i], (float)curve[i], (float)curve[i]));
		return _cardTones[level] = ImageTexture.CreateFromImage(img);
	}

	/// <summary>
	/// The modern look's sky (sky_modern.gdshader): the same texture, horizon
	/// and sprite as the dome, with the colours measured from the texture.
	/// </summary>
	private ShaderMaterial ModernSky(ShaderMaterial dome, I76.Formats.Mission.LightPreset light)
	{
		var m = _modernSkyMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/sky_modern.gdshader") };
		_cloudCover = _cloudAlbedo = null;   // the mission's own (MainClouds.cs)
		foreach (var p in new[] { "clouds", "horizon", "has_horizon", "sprite", "has_sprite", "sprite_dir", "sprite_radius" })
			m.SetShaderParameter(p, dome.GetShaderParameter(p));
		// the panels a pack serves (the dome's are the originals' then, MissionBuilder.Horizon1997)
		if (_builder?.Horizon is { } hz) m.SetShaderParameter("horizon", hz);
		// and their smooth outline, the original's key as curves (the 1997 look's dome keeps the texels' key)
		if (_builder?.HorizonEdge is { } he) { m.SetShaderParameter("horizon_edge", he); m.SetShaderParameter("smooth_horizon", true); }
		bool day = light.IsDay;
		if (_builder?.Palette is { } pal)
		{
			// the modern look's own (upstream's): by day the haze and the clouds are lifted toward white; a night sky keeps the
			// texture's own dark blues (the original's night is navy with violet clouds, and the lift greyed it), scaled against
			// Filmic's toe. Only pale clouds brighter than the sky are lifted, and the less the more coloured they are: a sunset's
			// rust-red clouds, darker than its blue, stay rust-red, a blue-grey sky's slate clouds stay slate, and orange-pink ones
			// do not turn peach-white
			float lift = pal.Cloud.Luminance > pal.Sky.Luminance ? 0.4f * (1f - pal.Cloud.S) : 0f;
			// clouds of their own colour, unlike the sky's (a sunset's orange to red-brown under lavender): drawn in the texture's own
			// colours, its variation inside them kept, with a horizon that darkens as the original's does rather than paling (day
			// clouds white or of the sky's own hue keep the measured colours)
			float hueGap = Mathf.Abs(Mathf.Wrap(pal.Cloud.H - pal.Sky.H + 0.5f, 0f, 1f) - 0.5f) * 360f;
			float albedo = day ? Mathf.SmoothStep(0.15f, 0.35f, pal.Cloud.S) * Mathf.SmoothStep(30f, 60f, hueGap) : 0f;
			GD.Print($"sky: clouds in the texture's own colours {albedo:0.00} (cloud hue {hueGap:0} deg from the sky's, saturation {pal.Cloud.S:0.00})");
			var darkHorizon = pal.Sky.Lerp(_builder.SkyAverage, 0.4f).Darkened(0.25f);
			_skyModern = day
				? new SkyColours(pal.Sky.Darkened(0.12f), pal.Sky.Lerp(_builder.SkyAverage, 0.6f).Lerp(Colors.White, 0.25f).Lerp(darkHorizon, albedo), pal.Cloud.Lerp(Colors.White, lift),
					pal.Shade.Lerp(pal.Sky, 0.35f).Darkened(0.1f), 1f, 1f, false, albedo)
				: new SkyColours(pal.Sky, pal.Sky.Lerp(_builder.SkyAverage, 0.5f), pal.Cloud, pal.Shade.Lerp(pal.Cloud, 0.5f), NightSkyGain, NightSkyGain, false);
			// the original's: the texture's colours as measured (by brightness, as the calibration was tuned: SkyPalette.Sorted),
			// its average at the horizon (what the dome's far texels average to), and each point of the dome in the texture's own
			// colour there, by day and by night, unscaled (the card's curve has no toe to undo); the light it gives as tuned
			var (oSky, oCloud, oShade) = pal.Sorted;
			_skyOriginal = new SkyColours(oSky, _builder.SkyAverage, oCloud, oShade, 1f, _skyModern.AmbientGain, true);
			// a texel's cloudiness: its place on the sky-to-cloud colour line (upstream's; was its brightness)
			m.SetShaderParameter("sky_ref", new Vector3(pal.SkyRef.X, pal.SkyRef.Y, pal.SkyRef.Z));
			m.SetShaderParameter("cloud_ref", new Vector3(pal.CloudRef.X, pal.CloudRef.Y, pal.CloudRef.Z));
			_nightSkyNorm = 1;
			if (!day)
			{
				// the mission's own night levels as measured (the log's table), and its sky's gain over the reference's
				static float L(Color c) { var x = c.SrgbToLinear(); return 0.2126f * x.R + 0.7152f * x.G + 0.0722f * x.B; }
				float gl = -1;
				if (_builder.TerrainMaterial?.GetShaderParameter("ground_tex").As<Texture2D>()?.GetImage() is { } gi)
				{
					if (gi.IsCompressed()) gi.Decompress();
					gi.Convert(Image.Format.Rgb8); gi.Resize(1, 1, Image.Interpolation.Lanczos); gl = L(gi.GetPixel(0, 0));
				}
				_nightSkyNorm = System.Environment.GetEnvironmentVariable("I76_NIGHT_NORM") == "0" ? 1 : I76.Game.World.NightDial.SkyNorm(L(_builder.SkyAverage));
				GD.Print($"night levels: sky {L(oSky):0.0000} average {L(_builder.SkyAverage):0.0000} cloud {L(oCloud):0.0000} shade {L(oShade):0.0000} ground {gl:0.0000} preset {light.Index} intensity {light.Intensity:0.000} ambient {light.Ambient:0.000} sky norm {_nightSkyNorm:0.00}");
			}
		}
		else _skyModern = _skyOriginal = new SkyColours(new Color(0.25f, 0.42f, 0.75f), new Color(0.7f, 0.75f, 0.8f), Colors.White, new Color(0.55f, 0.58f, 0.65f), 1f, 1f, false);
		var sc = SkyFor(_lighting);
		m.SetShaderParameter("zenith_color", sc.Zenith);
		m.SetShaderParameter("horizon_color", sc.Horizon);
		m.SetShaderParameter("cloud_color", sc.Cloud);
		m.SetShaderParameter("cloud_shade", sc.Shade);
		m.SetShaderParameter("texture_colours", sc.Texture);
		m.SetShaderParameter("cloud_albedo", sc.Albedo);
		m.SetShaderParameter("sky_gain", sc.Gain);
		m.SetShaderParameter("light_strength", light.IsDay ? light.Intensity : 0.3f);
		// by day a drawn sun in place of the sprite; by night a drawn moon (NASA's map of it) in place of the mission's moon sprite
		m.SetShaderParameter("procedural_sun", light.IsDay);
		if (!light.IsDay && System.Environment.GetEnvironmentVariable("I76_MODERN_MOON") != "0" && MoonTexture() is { } moon) { m.SetShaderParameter("moon_tex", moon); m.SetShaderParameter("procedural_moon", true); }
		m.SetShaderParameter("sprite_dir", Coords.ToGodot(light.Direction).Normalized());   // the sun's place, sprite or not
		return m;
	}

	/// <summary>The modern night sky's gain over its colours (sky_gain): the Filmic tonemap's toe darkens the texture's navy, which the
	/// original showed through the card's gamma ramp; matched on P04 (I76_NIGHT_SKY_GAIN to tune).</summary>
	private static readonly float NightSkyGain = float.TryParse(System.Environment.GetEnvironmentVariable("I76_NIGHT_SKY_GAIN"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var g) ? g : 2.5f;

	private static ImageTexture? _moon;
	/// <summary>The moon's surface for the modern sky: NASA SVS's CGI Moon Kit colour map (public domain), embedded in the assembly.</summary>
	private static ImageTexture? MoonTexture()
	{
		if (_moon is not null) return _moon;
		using var s = typeof(Main).Assembly.GetManifestResourceStream("moon_lroc_1k.jpg");
		if (s is null) return null;
		var b = new byte[s.Length];
		s.ReadExactly(b);
		var img = new Image();
		if (img.LoadJpgFromBuffer(b) != Error.Ok) return null;
		img.GenerateMipmaps();
		return _moon = ImageTexture.CreateFromImage(img);
	}

	private HorizonTerrain? _horizon;
	/// <summary>The attach makes the 3D horizon's meshes itself, a few a step (AttachSteps), rather than AddHorizonTerrain all at once.</summary>
	private bool _sliceHorizon;
	/// <summary>Whether the modern look draws 3D distant terrain (HorizonTerrain) in place of the sky's horizon panels.</summary>
	private static readonly bool Horizon3D = System.Environment.GetEnvironmentVariable("I76_HORIZON_PANELS") != "1";

	/// <summary>
	/// The modern look's distant terrain (HorizonTerrain), shaped and coloured
	/// from the mission's horizon panels, which the modern sky then leaves out;
	/// it hazes into that sky's horizon colour. The 1997 look keeps the panels.
	/// </summary>
	private void AddHorizonTerrain(ShaderMaterial sky, I76.Formats.Mission.LightPreset light) { foreach (var _ in AddHorizonTerrainSteps(sky, light)) { } }

	/// <summary><see cref="AddHorizonTerrain"/> as steps: the build's horizon waited for a frame at a time, a <c>null</c> before it is placed.</summary>
	private IEnumerable<object?> AddHorizonTerrainSteps(ShaderMaterial sky, I76.Formats.Mission.LightPreset light)
	{
		if (!Horizon3D || _builder?.World is not { } world || world.Terrain.Huge) yield break;   // (a huge map keeps the panels' horizon)
		if (_builder.DeferModern) { _horizonSky = sky; _horizonLight = light; yield break; }   // ModernJob builds it in the background
		if (_builder.HorizonBuild is { } early)
		{
			if (!early.IsCompleted) yield return early;   // (computed on its thread during the build: waited for without holding the frame)
			// computed during the build (MissionBuilder.EarlyHorizon)
			_horizon?.QueueFree();
			_horizon = early.GetAwaiter().GetResult();
			MissionBuilder.Trace("horizon: computed");
			_horizon.Visible = !_mode1997;
			// its material now, its meshes a few at a time by the attach under a briefing (AttachSteps), else all of them here
			_horizon.Finish(_sliceHorizon ? 0 : int.MaxValue);
			MissionBuilder.Trace("horizon built");
			yield return null;
			foreach (var step in PlaceHorizonSteps(sky, light)) yield return step;
			MissionBuilder.Trace("horizon placed");
			yield break;
		}
		var profile = HorizonTerrain.Measure(_builder.Horizon) ?? HorizonTerrain.Default();
		var ground = new Color(0.5f, 0.32f, 0.2f);
		if (_builder.TerrainMaterial?.GetShaderParameter("ground_tex").As<Texture2D>() is { } gt && gt.GetImage() is { } gi)
		{
			if (gi.IsCompressed()) gi.Decompress();
			gi.Resize(1, 1, Image.Interpolation.Lanczos);
			ground = gi.GetPixel(0, 0);
		}
		_horizon?.QueueFree();
		_horizon = new HorizonTerrain { Name = "HorizonTerrain", Visible = !_mode1997 };
		_horizon.Build(world, profile, light.Direction, ground);
		MissionBuilder.Trace("horizon built");
		PlaceHorizon(sky, light);
	}

	private bool _horizonEyeSet;

	/// <summary>
	/// The 3D horizon ring's debug hooks, once it is in the scene. Its sinking for the mission (the original moves its ring with the eye's
	/// height, foot 10.2 x camY below it; the modern look keeps one height for the mission, HorizonEdge.Ring) is in its heights already
	/// (OutsideGround): nothing follows the camera.
	/// </summary>
	private void SetHorizonEye()
	{
		if (_horizonEyeSet || _horizon?.Material is not { } m || _builder?.World is not { } world) return;
		_horizonEyeSet = true;
		if (System.Environment.GetEnvironmentVariable("I76_HORIZON_TINT") == "1") _horizon.Set("debug_tint", 1f);
		if (System.Environment.GetEnvironmentVariable("I76_HORIZON_DEBUG") == "1" && world.Outside is { } o)
			GD.Print($"horizon: ring sunk for an eye at game height {o.Sink.EyeY:0.0} (counted from {o.Sink.Low:0.0})");
	}

	/// <summary>The finished ring into the scene, and the sky told it is there.</summary>
	private void PlaceHorizon(ShaderMaterial sky, I76.Formats.Mission.LightPreset light) { foreach (var _ in PlaceHorizonSteps(sky, light)) { } }

	/// <summary><see cref="PlaceHorizon"/> in parts, a <c>null</c> between them (a mission attaching under its briefing: one step was up to 0.2 s).</summary>
	private IEnumerable<object?> PlaceHorizonSteps(ShaderMaterial sky, I76.Formats.Mission.LightPreset light)
	{
		var _horizon = this._horizon!;
		_horizon.Position = Coords.ToGodot(_horizon.Centre.X, 0, _horizon.Centre.Y);
		_worldRoot.AddChild(_horizon);
		yield return null;
		_horizonEyeSet = false;
		SetHorizonEye();
		foreach (var p in new[] { "horizon_color", "sprite_dir", "light_strength" })
			_horizon.Set(p, sky.GetShaderParameter(p));
		// night air: the dark rock shows as silhouettes against the sky, as the night panels drew it
		if (!light.IsDay) _horizon.Set("haze_reach", 20000f);
		// the ground past the map near the camera: the ring's shading, its parameters as now set
		if (_builder?.OutsideNode is { } outside) { outside.Ring = _horizon; outside.Modern = _horizon.Material; }
		// out of view, but still in the sky's light: the ring is lit by it as the panels' scene was (sky_modern.gdshaderinc)
		sky.SetShaderParameter("horizon_light", sky.GetShaderParameter("has_horizon"));
		sky.SetShaderParameter("has_horizon", false);
		sky.SetShaderParameter("ground_haze", true);
		yield return null;
		ApplyDrawDistance();
		yield return null;
		ApplyLightingCalibration();   // (the haze's gain)
		var msg = $"horizon: 3D, {_horizon.Vertices} vertices, {_horizon.InnerRadius:0}-{_horizon.OuterRadius:0} m, built in {_horizon.BuildMs} ms ({_horizon.Timing})";
		_status += "\n" + msg;
		if (_builder?.DeferModern == true || MissionBuilder.TraceOn) GD.Print(msg);
	}

	// ---- the modern look's deferred build (a mission that starts in the 1997 look) ----------------------------------------

	private ShaderMaterial? _horizonSky;
	private I76.Formats.Mission.LightPreset _horizonLight;
	private IEnumerator<object?>? _modernJob;
	private System.Threading.Tasks.Task? _modernWait;
	/// <summary>The modern look was asked for before it was built: the 1997 view stays until the build ends, then it switches.</summary>
	private bool _wantModern;
	private CanvasLayer? _standBy;
	private readonly System.Diagnostics.Stopwatch _modernClock = new();

	/// <summary>
	/// A mission that starts in the 1997 look builds none of the modern terrain: the first switch to the modern look does,
	/// a few milliseconds a frame on the main thread (the textures, meshes and nodes) and the rest on a thread of its own,
	/// with the 1997 view and a stand-by notice meanwhile; see MissionBuilder.ModernSteps.
	/// </summary>
	private void StartModernBuild()
	{
		if (_modernJob is not null || _builder is not { DeferModern: true, ModernReady: false }) return;
		_modernJob = ModernJob().GetEnumerator();
		_modernClock.Restart();
	}

	private IEnumerable<object?> ModernJob()
	{
		foreach (var step in _builder!.ModernSteps()) yield return step;
		// the ring: the map editor's 1997 view may have it already, or be making it (StartRingBuild), which this job then finishes
		if (_ringJob is { } ring)
		{
			_ringJob = null;
			while (ring.MoveNext()) yield return ring.Current;
		}
		else if (_horizon is null) foreach (var step in RingJob()) yield return step;
	}

	/// <summary>The distant ring for a mission that started in the 1997 look (it waits for the modern look otherwise): its heights off the main thread, its meshes a few a frame.</summary>
	private IEnumerable<object?> RingJob()
	{
		if (_horizonSky is not { } sky || _builder?.World is not { } world) yield break;
		var light = _horizonLight;
		var ground = new Color(0.5f, 0.32f, 0.2f);
		if (_builder.TerrainMaterial?.GetShaderParameter("ground_tex").As<Texture2D>() is { } gt && gt.GetImage() is { } gi)
		{
			if (gi.IsCompressed()) gi.Decompress();
			gi.Resize(1, 1, Image.Interpolation.Lanczos);
			ground = gi.GetPixel(0, 0);
		}
		yield return null;
		var panels = _builder.HorizonImages;
		var h = new HorizonTerrain { Name = "HorizonTerrain", Visible = false };
		var work = MissionBuilder.Background(() =>
		{
			var profile = (panels is null ? null : HorizonTerrain.Measure(panels)) ?? HorizonTerrain.Default();
			h.Compute(world, profile, light.Direction, ground);
		});
		while (!work.IsCompleted) yield return work;
		if (work.IsFaulted) throw work.Exception!.GetBaseException();
		while (h.Finish(3) > 0) yield return null;
		_horizon?.QueueFree();
		_horizon = h;
		PlaceHorizon(sky, light);
	}

	private IEnumerator<object?>? _ringJob;
	private System.Threading.Tasks.Task? _ringWait;

	/// <summary>
	/// The map editor's own view started in the 1997 look: the ring is made now, in the background (as the modern look's build would, a
	/// couple of milliseconds a frame), as that view draws it too (ApplyEditorOutside).
	/// </summary>
	private void StartRingBuild()
	{
		if (!_editorMode || _ringJob is not null || _horizon is not null || _horizonSky is null || _builder is not { DeferModern: true }) return;
		_ringJob = RingJob().GetEnumerator();
	}

	private void PumpRingBuild()
	{
		if (_ringJob is null || _ringWait is { IsCompleted: false }) return;
		var sw = System.Diagnostics.Stopwatch.StartNew();
		try
		{
			while (_ringJob is not null)
			{
				if (!_ringJob.MoveNext()) { _ringJob = null; _ringWait = null; return; }
				if (_ringJob.Current is System.Threading.Tasks.Task t) { _ringWait = t; return; }
				if (sw.Elapsed.TotalMilliseconds >= 2) return;
			}
		}
		catch (System.Exception e)
		{
			GD.PrintErr($"horizon ring build failed: {e}");
			_ringJob = null; _ringWait = null;
		}
	}

	private void PumpModernBuild()
	{
		if (_modernJob is null || _modernWait is { IsCompleted: false }) return;
		// a few ms a frame, more when the player is waiting for it
		double budget = _wantModern ? 10 : 2;
		var sw = System.Diagnostics.Stopwatch.StartNew();
		try
		{
			while (true)
			{
				if (!_modernJob.MoveNext()) { EndModernBuild(); return; }
				if (_modernJob.Current is System.Threading.Tasks.Task t) { _modernWait = t; return; }
				if (sw.Elapsed.TotalMilliseconds >= budget) return;
			}
		}
		catch (System.Exception e)
		{
			GD.PrintErr($"modern terrain build failed: {e}");
			_modernJob = null; _modernWait = null;
			_wantModern = false; _standBy?.QueueFree(); _standBy = null;   // the 1997 look stays
		}
		finally
		{
			double ms = sw.Elapsed.TotalMilliseconds;
			_modernMainMs += ms; _modernMaxSlice = System.Math.Max(_modernMaxSlice, ms);
		}
	}
	private double _modernMainMs, _modernMaxSlice;

	private void EndModernBuild()
	{
		_modernJob = null; _modernWait = null;
		GD.Print($"modern terrain built on demand: {_modernClock.ElapsedMilliseconds} ms, {_modernMainMs:0} ms of it on the main thread, the longest frame's share {_modernMaxSlice:0.0} ms");
		if (!_wantModern) return;
		_standBy?.QueueFree(); _standBy = null;
		_wantModern = false;
		GD.Print($"modern look switched on, {_modernClock.ElapsedMilliseconds} ms after it was asked for");
		SetMode1997(false);
	}

	/// <summary>The modern look was asked for while it builds: the boot screen's look (black, "PLEASE STAND BY . . ." in Impact) until it can switch.</summary>
	private void ShowStandBy()
	{
		if (_standBy is not null) return;
		_standBy = new CanvasLayer { Layer = 90, Name = "StandBy" };
		var black = new ColorRect { Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
		black.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		_standBy.AddChild(black);
		var impact = new I76.Game.Shell.ImpactLayer { Name = "Impact" };
		_standBy.AddChild(impact);
		AddChild(_standBy);
		bool nitro = _opt.Install is { } dir && new GameInstall(dir).IsNitro;
		var (box, spec) = BootSplash.StandBy(nitro);
		if (impact.Available) { impact.Put(box.Position.X, box.Position.Y, box.Size.X, box.Size.Y, spec, Colors.White); return; }
		// no Impact on this system: the words plainly, where the line would be
		impact.QueueFree();
		var l = new Label { Text = spec.Text, HorizontalAlignment = HorizontalAlignment.Center };
		l.AddThemeFontSizeOverride("font_size", 28);
		l.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
		l.OffsetTop = -120; l.OffsetLeft = -300; l.OffsetRight = 300; l.OffsetBottom = -80;
		_standBy.AddChild(l);
	}

	private MeshInstance3D? _skyFog;
	/// <summary>
	/// Draw Distance on the scene: the modern look at Original fades into the sky by 560 m and shows the sky's horizon
	/// panels, in place of the 3D horizon ring, which the 600 m clip would cut; Far has the ring and no fade. The 1997 look
	/// only changes its camera's far plane (and keeps the panels).
	/// </summary>
	private void ApplyDrawDistance()
	{
		bool original = I76.Formats.Imaging.DrawDistance.ModernFog(DrawDistanceNow);
		// a map that fills the grid has ground only as far as the terrain streams (TerrainNode.StreamRadius): at Far it fades into the sky there
		bool hugeMap = _builder?.World?.Terrain.Huge == true;
		if (_skyFog is not null)
		{
			_skyFog.Visible = !_mode1997 && (original || hugeMap);
			if (_skyFog.MaterialOverride is ShaderMaterial fm)
			{
				var (fb, fe) = I76.Formats.Imaging.DrawDistance.ModernFogRange(DrawDistanceNow);
				fm.SetShaderParameter("fog_begin", original ? fb : World.TerrainNode.StreamRadius * 0.6f);
				fm.SetShaderParameter("fog_end", original ? fe : World.TerrainNode.StreamRadius * 0.95f);
			}
		}
		if (_horizon is not null) _horizon.Visible = !_mode1997 && !original;
		if (_aerialHaze is not null) { _aerialHaze.Ring = _horizon; _aerialHaze.Allowed = !_mode1997 && !original; }
		ApplyFade1997();
		ApplyEditorOutside();
		if (_modernEnv?.Sky?.SkyMaterial is ShaderMaterial sky && _horizon is not null && _horizon.IsInsideTree())
		{
			// the panels stand in for the ring: the sky draws them itself, and the haze below the horizon is the ring's.
			// A mission with no panels of its own (Nitro's n01, n03, n35, n65) has none to draw, as in the original (an
			// unset texture array reads as white, a white band over the mountains' place), and the sky is plain to the ground
			bool panels = I76.Formats.Imaging.DrawDistance.ModernPanels(DrawDistanceNow, _builder?.Horizon is not null);
			foreach (var m in new[] { sky, _skyFog?.MaterialOverride as ShaderMaterial })
			{
				m?.SetShaderParameter("has_horizon", panels);
				m?.SetShaderParameter("ground_haze", !panels);
			}
		}
	}

	/// <summary>
	/// The 1997 look at the Faded draw distance: the ground and everything on it fade into the horizon panels' foot colour from
	/// 1725 m to the 2300 m clip (the engine's depth fog, linear, the sky left alone), as the patch kit fades the original into its
	/// horizon strips' colour; no fog at the other distances or in the modern look (which fades into its own sky, AddSkyFog).
	/// </summary>
	private void ApplyFade1997()
	{
		if (_env1997 is null) return;
		bool on = _mode1997 && I76.Formats.Imaging.DrawDistance.Fade1997(DrawDistanceNow) && !SoftwareLook.Active;
		_env1997.FogEnabled = on;
		if (!on) return;
		_env1997.FogMode = Environment.FogModeEnum.Depth;
		_env1997.FogDepthBegin = I76.Formats.Imaging.DrawDistance.FadedFogBegin;
		_env1997.FogDepthEnd = I76.Formats.Imaging.DrawDistance.FadedClip;
		_env1997.FogDepthCurve = 1f;
		_env1997.FogDensity = 1f;
		_env1997.FogSkyAffect = 0f;
		_env1997.FogAerialPerspective = 0f;
		_env1997.FogSunScatter = 0f;
		_env1997.FogLightEnergy = 1f;
		// a mission without panels fades into the 1997 environment's own background
		_env1997.FogLightColor = _builder?.HorizonFadeColour ?? _env1997.BackgroundColor;
	}

	/// <summary>I76_DRAW_DISTANCE=0|1|2, a capture hook: Original, Far or Faded whatever the settings say.</summary>
	private static readonly int? DrawDistanceHook = int.TryParse(OS.GetEnvironment("I76_DRAW_DISTANCE"), out int dd) ? I76.Formats.Imaging.DrawDistance.Parse(dd) : null;

	/// <summary>The player's Draw Distance, null for the look's default (which follows the look as it flips).</summary>
	private int? _drawChoice;
	private int _drawDistance => DrawDistanceHook ?? I76.Formats.Imaging.DrawDistance.Resolve(_drawChoice, _mode1997);

	/// <summary>The Draw Distance in use: the setting's, but Far in the map editor's own view (its playtest is a mission and keeps the setting), which shows everything.</summary>
	private int DrawDistanceNow => _editorMode ? I76.Formats.Imaging.DrawDistance.Far : _drawDistance;

	/// <summary>
	/// The map editor's own view draws the ground past the map's tiles whole in the 1997 look too (OutsideTerrain.EditorView): the
	/// outside ground's chunks as far as the modern look's, unclipped, and the distant ring in the 1997 terrain's light (horizon_1997.gdshader).
	/// A mission (and the editor's playtest) keeps the original's clip.
	/// </summary>
	private void ApplyEditorOutside()
	{
		if (!_editorMode) return;
		var outside = _builder?.OutsideNode;
		if (outside is not null) outside.EditorView = true;
		if (_horizon is null || _builder?.TerrainMaterial is not ShaderMaterial faithful) return;
		var ring1997 = _horizon.Material1997(faithful);
		if (outside is not null) outside.Ring1997 = ring1997;
		_horizon.Use1997(_mode1997 ? ring1997 : null);
		if (_mode1997) _horizon.Visible = true;
	}

	/// <summary>
	/// The modern look's distance fog (sky_fog.gdshader). The original never
	/// shows the whole map: its far clip is 600 (the world camera rebuild, Visibility
	/// Range on) with the sky's horizon panels beyond, so the walls at the map's
	/// edges are seldom seen. Here the ground fades over the same reach into the
	/// very sky behind it, the same shader function with the same parameters, so
	/// by FogEnd the terrain is the sky and its horizon panels and no edge shows.
	/// </summary>
	private void AddSkyFog(ShaderMaterial sky)
	{
		var fog = new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/sky_fog.gdshader"), RenderPriority = (int)Material.RenderPriorityMin };
		foreach (var u in sky.Shader.GetShaderUniformList())
		{
			var name = u.AsGodotDictionary()["name"].AsString();
			fog.SetShaderParameter(name, sky.GetShaderParameter(name));
		}
		fog.SetShaderParameter("fog_begin", I76.Formats.Imaging.DrawDistance.FogBegin);
		fog.SetShaderParameter("fog_end", I76.Formats.Imaging.DrawDistance.FogEnd);
		_skyFog?.QueueFree();
		_skyFog = new MeshInstance3D
		{
			Name = "SkyFog", Mesh = new QuadMesh { Size = Vector2.One }, MaterialOverride = fog, Visible = false,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(new Vector3(-1e6f, -1e6f, -1e6f), new Vector3(2e6f, 2e6f, 2e6f)),
			Layers = 1 | World.TerrainNode.SkyFogLayer,
		};
		AddChild(_skyFog);
		ApplyDrawDistance();
	}

	/// <summary>Move the Godot origin to a game-space point, keeping everything else where it is.</summary>
	private void Rebase(System.Numerics.Vector3 gameOrigin)
	{
		_origin = gameOrigin;
		_worldRoot.Position = -Coords.ToGodot(gameOrigin);
		I76.Game.Sim.MotionBlur.Cut();   // everything moved at once: no frame to blend from
		_sky1997?.SetShaderParameter("origin_y", gameOrigin.Y);   // the horizon ring sinks with the eye's game height
		_modernSkyMat?.SetShaderParameter("world_origin", new Vector3(gameOrigin.X, gameOrigin.Y, gameOrigin.Z));   // the volumetric clouds stand in the world
	}

	private float _skyExtra;

	/// <summary>The 1997 sky's cloud scroll steps again for the mirror's full-mode pass (<see cref="I76.Sim.Views.SkyScroll"/>): the extra step is added to the shader's offset, so the rate never makes it jump.</summary>
	private void UpdateSkyScroll(float delta)
	{
		if (!_mode1997 || _sky1997 is null) { _skyExtra = 0; return; }
		// the default, one step a tick whatever the mirror does; [port] sky_drift=original gives the original's second step with the full mirror up
		int steps = I76.Game.Sim.OriginalBehavior.SteadySky ? 1 : I76.Sim.Views.SkyScroll.StepsPerTick(_car?.CockpitCamera?.Current == true, _pit?.HasMirror == true, _pit?.MirrorMode ?? 0);
		_skyExtra += (steps - 1) * I76.Game.Sim.SimClock.SkyRate(I76.Game.Sim.SimClock.SkyScrollPerSecond) * delta;
		_sky1997.SetShaderParameter("scroll_extra", _skyExtra);
	}

	/// <summary>The 1997 look's sky (sky_dome.gdshader).</summary>
	private ShaderMaterial? _sky1997;

	private void SetupEnvironment()
	{
		// The sun shines along -L.
		var l = Coords.ToGodot(GameLight).Normalized();
		_sun = new DirectionalLight3D { Name = "Sun", ShadowEnabled = true, LightEnergy = 1.2f,
			DirectionalShadowMaxDistance = 800 };
		AddChild(_sun);
		_sun.LookAt(-l, l.Cross(Vector3.Right).LengthSquared() > 1e-6 ? Vector3.Up : Vector3.Forward);

		var sky = new Sky { SkyMaterial = new ProceduralSkyMaterial
		{
			SkyTopColor = new Color(0.32f, 0.47f, 0.72f), SkyHorizonColor = new Color(0.78f, 0.72f, 0.62f),
			GroundHorizonColor = new Color(0.6f, 0.55f, 0.48f), GroundBottomColor = new Color(0.3f, 0.27f, 0.22f),
		} };
		_modernEnv = new Environment
		{
			BackgroundMode = Environment.BGMode.Sky, Sky = sky,
			AmbientLightSource = Environment.AmbientSource.Sky, AmbientLightEnergy = 0.6f,
			TonemapMode = Environment.ToneMapper.Filmic,
			// no Godot fog: the modern look fades distance into the sky itself (AddSkyFog)
			SsaoEnabled = true, FogEnabled = false,
		};
		_env1997 = new Environment
		{
			BackgroundMode = Environment.BGMode.Color, BackgroundColor = new Color(0.55f, 0.6f, 0.7f),
			AmbientLightSource = Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = 0.35f,
			TonemapMode = Environment.ToneMapper.Linear,
			// the frame as the 3D card showed it: through the Glide driver's default gamma ramp (ZGLIDE sets none of its
			// own), Monitor Brightness's palette curve before it (ApplyGraphics)
			AdjustmentEnabled = true, AdjustmentColorCorrection = CardCurve(I76.Formats.Imaging.MonitorBrightness.Default),
		};
		_env = new WorldEnvironment { Environment = _modernEnv };
		AddChild(_env);
	}


	/// <summary>The 1997 look's far clip: the world camera rebuild's 600 with Visibility Range on (DrawDistance.OriginalClip).</summary>
	private const float Far1997 = I76.Formats.Imaging.DrawDistance.OriginalClip;

	private DropShadows? _drops;
	private Vector3 _lightDir = new(0.7071f, 0.7071f, 0);
	private List<(Mesh, Transform3D, bool)> _sceneryCasters = [];
	private double _sceneryAt = -1;
	private List<(Mesh, Transform3D, bool)> _sceneryNext = [];
	private readonly StepWalk<Node> _sceneryWalk = new(n => n.GetChildren());
	/// <summary>The main thread's time a frame for the drop shadows' walk of the scenery after the first (Casters).</summary>
	private const double WalkBudgetMs = 0.5;

	/// <summary>
	/// The 1997 look's drop shadows (DropShadows): the scenery's meshes (gathered
	/// once a second, so a destroyed building's remains take over) and the cars'
	/// parts, darkening the ground under them as the software renderer's shadow table did.
	/// </summary>
	private void AddDropShadows() { foreach (var _ in AddDropShadowsSteps()) { } }

	/// <summary><see cref="AddDropShadows"/> as steps: its layers' materials made a part at a time (DropShadows.ReadySteps).</summary>
	private IEnumerable<object?> AddDropShadowsSteps()
	{
		if (_builder?.World is not { } w) yield break;
		// the bare ground the cars stand on (the outside ground's past the map's tiles), else the map's own
		float Bare(double x, double z) => _sim?.Session?.World.Ground is { } sg ? sg.BareHeight(x, z) : (float)w.BilinearHeight(x, z);
		// a night preset: the cars' lights (NightLights), which also pick the shadows' light near them
		NightLights? night = null;
		if (!_builder.Light.IsDay)
		{
			float GroundGodot(float x, float z)
			{
				var g = Coords.ToGame(new Vector3(x, 0, z)) + _origin;
				return Bare(g.X, g.Z) - _origin.Y;
			}
			AddChild(night = new NightLights { Name = "NightLights", Cars = () => _sim?.Cars ?? [], Ground = GroundGodot, MoonIntensity = _builder.Light.Intensity,
				Statics = _builder.Scenery?.Lights ?? [] });
			// the modern look's road signs send the lit headlamps' light back toward them (RetroLamps; the 1997 look's shader reads none of it)
			if (Retroreflection.On) AddChild(new RetroLamps { Name = "RetroLamps", Lamps = CarNode.LitHeadlamps });
		}
		_drops = new DropShadows
		{
			Staged = true,   // (its layers made below, a part at a time)
			Name = "DropShadows", Ground = (x, z) => Bare(x, z), Origin = () => _origin,
			Casters = Casters, Light = () => _lightDir,
			Surface = (x, y, z) => _sim?.Session?.World.Ground is { } g ? g.Query(x, y, z).Height : (float)w.BilinearHeight(x, z), LightAt = night is null ? null : night.ShadowLight,
		};
		AddChild(_drops);
		foreach (var step in _drops.ReadySteps()) yield return step;
		UpdateDrops();
	}

	/// <summary>
	/// 1997: the flat polygon. Modern: the same projection feathered (DropShadows.Soft), for Shadow Detail Low
	/// and High, and the cars and scenery then stay out of the sun's shadow map (the terrain's shadows, which
	/// fall on them, stay there). I76_DROP_SHADOWS=0 brings back the shadow-map shadows for them.
	/// </summary>
	private void UpdateDrops()
	{
		if (_drops is null) return;
		bool mapShadows = System.Environment.GetEnvironmentVariable("I76_DROP_SHADOWS") == "0";
		_drops.Soft = !_mode1997;
		_drops.SoftReach = float.TryParse(System.Environment.GetEnvironmentVariable("I76_DROP_REACH"), out var dr) ? dr : _shadowDetail > 1 ? 500f : 250f;   // Shadow Detail High casts far, Low a moderate distance (the cost is the casters in reach)
		_drops.Visible = _mode1997 || (_shadowDetail > 0 && !mapShadows);
		_dropsOffMap = !mapShadows;
		_sceneryAt = -1;
		_carCastersSeen = -1;
		if (_builder?.Light is { } l) _drops.Strength = 0.9f * Mathf.Sqrt(Mathf.Clamp(l.Intensity, 0f, 1f));
	}

	private bool _dropsOffMap = true;

	private IEnumerable<(Mesh, Transform3D, bool)> Casters()
	{
		double now = Time.GetTicksMsec() / 1000.0;
		if (!_sceneryWalk.Walking && now - _sceneryAt > 1 && _builder?.Scenery is { } sc)
		{
			_sceneryAt = now;
			_sceneryNext = [];
			_sceneryWalk.Start(sc);
		}
		if (_sceneryWalk.Walking && _builder?.Scenery is { } sc2)
		{
			// the scenery's tree in the tree's order: the first walk whole, the later ones (once a second) spread over frames at
			// WalkBudgetMs each (T05's scenery took 10 ms in one frame, a stutter every second)
			bool whole = _sceneryCasters.Count == 0;
			long until = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(WalkBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000);
			bool Visit(Node n)
			{
				if (!IsInstanceValid(n) || n == sc2.Markers || n == sc2.RoadPieces || n.IsInGroup(ScenerySpawner.NoDropShadowName)) return false;
				if (n is MeshInstance3D { Visible: true, Mesh: { } m } mi)
				{
					_sceneryNext.Add((m, mi.GlobalTransform, true));
					if (_dropsOffMap) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
				}
				else if (n is MultiMeshInstance3D { Visible: true, Multimesh: { Mesh: { } mm } multi } mmi)
				{
					if (_dropsOffMap) mmi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
					for (int i = 0; i < multi.InstanceCount; i++)
					{
						var t = multi.GetInstanceTransform(i);
						if (t.Basis.Determinant() != 0) _sceneryNext.Add((mm, mmi.GlobalTransform * t, true));
					}
				}
				return true;
			}
			if (_sceneryWalk.Step(Visit, () => whole || System.Diagnostics.Stopwatch.GetTimestamp() < until)) _sceneryCasters = _sceneryNext;
		}
		foreach (var x in _sceneryCasters) yield return x;
		if (_sim is null) yield break;
		// the cars' parts are kept off the shadow map once per list (CarNode.DropCasters finds them again when a mesh enters or leaves a car)
		bool fresh = _carCastersSeen != CarNode.PartsVersion;
		_carCastersSeen = CarNode.PartsVersion;
		foreach (var car in _sim.Cars)
		{
			// by index: a foreach over the list interface was an enumerator object a car a frame
			var casters = car.DropCasters;
			for (int k = 0; k < casters.Count; k++)
			{
				var mi = casters[k];
				if (fresh && _dropsOffMap && mi.CastShadow == GeometryInstance3D.ShadowCastingSetting.On) mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
				if (mi.IsVisibleInTree() && mi.Mesh is ArrayMesh m)
					yield return (m, mi.GlobalTransform, false);
			}
		}
	}
	private int _carCastersSeen = -1;

	/// <summary>The mission's light ramp (LumaTable), or null without its palette or .lum.</summary>
	private byte[]? LumaBytes() =>
		_builder?.ActPalette is { } pal && _builder.Settings?.Luminance is { Length: > 0 } ln && _builder.Vfs.TryRead(ln) is { } lum
			? I76.Formats.Imaging.LumaTable.Build(pal, lum) : null;

	/// <summary>
	/// The mission's light ramp as a 32x1 texture (LumaTable, built from
	/// its palette and .lum); without them a plain light^0.4 curve.
	/// </summary>
	private float[] LumaRamp()
	{
		byte[]? table = LumaBytes();
		var ab = new float[64];
		for (int j = 0; j < 32; j++) ab[2 * j] = (table?[j] ?? (byte)(255 * Mathf.Pow(j / 31f, 0.4f))) / 255f;
		return ab;
	}

	/// <summary>The modern look's Monitor Brightness: 7% a step either side of the shipped 3.</summary>
	private static float ModernBrightness(int level) => 1f + (level - 3) * 0.07f;

	/// <summary>
	/// The HUD's colours through the view's display (HudTone): the 2D overlays as the 3D dash's art shows, through the card's curve or
	/// Filmic in the modern look, the 3D card's curve or the software renderer's palette curve in the 1997 look, at Monitor Brightness.
	/// </summary>
	private void ApplyHudTone()
	{
		var d = _mode1997 ? (I76.Game.World.SoftwareLook.Active ? I76.Formats.Imaging.HudTone.Display.Software1997 : I76.Formats.Imaging.HudTone.Display.Card1997)
			: IsCard(_lighting) ? I76.Formats.Imaging.HudTone.Display.ModernCard : I76.Formats.Imaging.HudTone.Display.ModernFilmic;
		I76.Game.Ui.HudToneMaterial.Set(I76.Formats.Imaging.HudTone.Table(d, _brightnessLevel, ModernBrightness(_brightnessLevel)));
		// the mirrors' glass: their picture is already through this display (a copy of the view's environment), so the glass undoes it
		// (I76_MIRROR_TONE=0: drawn as before, through it twice, for a before | after)
		if (System.Environment.GetEnvironmentVariable("I76_MIRROR_TONE") != "0")
			I76.Game.Ui.HudToneMaterial.SetGlass(I76.Formats.Imaging.HudTone.Undo(d, _brightnessLevel, ModernBrightness(_brightnessLevel)));
	}

	private readonly Dictionary<int, ImageTexture> _cardCurves = [];

	/// <summary>
	/// The 1997 look's (3D card) colour-correction curve for Monitor Brightness <paramref name="level"/>, the same for
	/// each channel: MonitorBrightness.CardCurve, the Glide driver's default ramp after the level's palette curve.
	/// </summary>
	private ImageTexture CardCurve(int level)
	{
		level = I76.Formats.Imaging.MonitorBrightness.Level(level);
		if (_cardCurves.TryGetValue(level, out var t)) return t;
		byte[] curve = I76.Formats.Imaging.MonitorBrightness.CardCurve(level);
		var img = Image.CreateEmpty(256, 1, false, Image.Format.Rgb8);
		for (int i = 0; i < 256; i++) img.SetPixel(i, 0, Color.Color8(curve[i], curve[i], curve[i]));
		return _cardCurves[level] = ImageTexture.CreateFromImage(img);
	}

	private void SetMode1997(bool on) { foreach (var _ in SetMode1997Steps(on, sliced: false)) { } }

	/// <summary>
	/// <see cref="SetMode1997"/> as steps (a mission attaching under its briefing, AttachSteps): a <c>null</c> between its parts, the
	/// terrain's chunks a slice at a time (a Task to wait for: its levels built on workers). Not sliced, it runs as one call.
	/// </summary>
	private IEnumerable<object?> SetMode1997Steps(bool on, bool sliced)
	{
		// the modern look not built yet (a 1997 start builds none of it): build it now, showing 1997 meanwhile
		_wantModern = false;
		if (!on && (_modernJob is not null || _builder is { DeferModern: true, ModernReady: false }))
		{
			StartModernBuild();
			_wantModern = true;
			GD.Print("modern look asked for while it builds: standing by");
			ShowStandBy();
			yield break;
		}
		_standBy?.QueueFree(); _standBy = null;
		// a pack's roads are the modern look's: the 1997 look's are baked from the originals the first time it is drawn (kept after)
		if (on && _builder is { FaithfulRoadsPending: true } roadsFor) { roadsFor.BakeFaithfulRoads(); MissionBuilder.Trace("look: 1997 roads"); }
		_mode1997 = on;
		I76.Game.World.ObjectLight.Set("i76_mode_1997", on);
		I76.Game.World.TerrainShade.Set(I76.Game.World.TerrainShade.TexelFor(_terrainShadows), on, _shadowDetail > 0 ? ShadowReach.For(_shadowDetail).Reach : 0f);
		I76.Game.Sim.SmokeLight.SetLook1997(on);
		I76.Game.World.HeatShimmer.Look1997 = on;
		if (!sliced) _builder?.Terrain?.UseModern(!on);
		else if (_builder?.Terrain is { } terrain)
			foreach (var step in terrain.UseModernSteps(!on, SliceMs))
			{
				if (step is System.Threading.Tasks.Task job) while (!job.IsCompleted) yield return job;
				else yield return step;
			}
		_builder?.OutsideNode?.UseModern(!on);
		_builder?.Roads?.SetMode1997(on);
		_builder?.RoadsOffGround?.SetMode1997(on);
		// both looks paint the roads and the road pieces into the terrain (RoadRaster); their meshes stay hidden
		if (_builder?.Scenery is { } scn) scn.RoadPieces.Visible = false;
		if (_builder?.Roads is { } r) r.Visible = false;
		MissionBuilder.Trace("look: roads, terrain");
		if (sliced) yield return null;
		_env.Environment = on ? _env1997 : _modernEnv;
		ApplyHudTone();
		// 1997: no shadow map (the original had none: its drop shadows are projected polygons, DropShadows)
		_sun.ShadowEnabled = !on;
		UpdateDrops();
		ApplyDrawDistance();
		// (each is a change of the renderer's shadow settings, which it pays for even when the value is the one it has: only when it is not.
		// The 1997 look's sun casts none, so a change to it keeps the modern look's once they are set: going back to the modern look then
		// changes nothing, where the two changes back cost the first frame about 0.13 s at 3440x1440)
		bool shadowsSet = !on || _shadowFilterSet is null;
		if (shadowsSet && _shadowFilterSet != on) RenderingServer.DirectionalSoftShadowFilterSetQuality(on ? RenderingServer.ShadowQuality.Hard : ShadowUltra.Filter(_shadowUltra));
		// crisp: a bigger atlas, no blur and a shorter reach, so the near texels are fine
		if (shadowsSet && _atlasSet != on) RenderingServer.DirectionalShadowAtlasSetSize(on ? 8192 : ShadowUltra.Atlas(_shadowUltra), true);
		if (shadowsSet) _shadowFilterSet = _atlasSet = on;
		if (shadowsSet && !on) _ultraSent = _shadowUltra;
		_sun.ShadowBlur = on ? 0f : ShadowUltra.Blur(_shadowUltra);
		_sun.DirectionalShadowBlendSplits = !on && ShadowUltra.Blend(_shadowUltra);
		_sun.DirectionalShadowMaxDistance = on ? 600 : ShadowReach.For(_shadowDetail).Reach;   // the modern look's: ApplyModernQuality's
		MissionBuilder.Trace("look: shadows, draw distance");
		if (sliced) yield return null;
		_builder?.Materials?.SetMode1997(on);
		if (sliced) yield return null;
		if (_builder?.Scenery is { } scenery)
		{
			if (sliced) foreach (var step in scenery.ModernSteps(!on, SliceMs)) yield return step;
			else scenery.Modern = !on;
		}
		MissionBuilder.Trace("look: materials, scenery");
		if (sliced) yield return null;
		if (_pit is not null) _pit.Faithful = on;
		MissionBuilder.Trace("look: cockpit");
		if (sliced) yield return null;
		if (_sim is not null)
			foreach (var c in _sim.Cars)
			{
				c.Modern = !on; if (c.Wrecked) _damageView?.Rebuild(c);   // the wreck's shape: modern shell or the 1997 box
				if (sliced) yield return null;
			}
		MissionBuilder.Trace("look: cars");
		// (under a briefing the world is not drawn yet: its antialiasing's buffers are remade when the steps draw it, StillPicture)
		if (sliced) _msaaAhead = Msaa1997(on); else GetViewport().Msaa3D = Msaa1997(on);
		MissionBuilder.Trace("look: msaa");
		if (sliced) yield return null;
		// the plants' node (their meshes made, nothing in the tree) on a worker, for UpdateVegetation to take
		if (sliced && !on && _veg is null && VegetationNode.LevelFor(_vegetation) is var vl and > 0 && _builder is { ModernReady: true } vb && vb.Terrain?.Surface is not null)
		{
			var made = I76.Game.Boot.Beside.Run(() => VegetationNode.Create(vb, vl));
			yield return made;
			_vegAhead = (made.GetAwaiter().GetResult(), vl);
		}
		if (sliced) foreach (var step in ApplyModernQualitySteps()) yield return step;
		else ApplyModernQuality();
		MissionBuilder.Trace("look: modern quality");
		ApplySoftware();   // MainSoftware.cs
		if (on) UpdateVegetation();   // ApplyModernQuality leaves the 1997 look alone: hide the plants here
	}

	private DamageView? _damageView;
	/// <summary>The look the renderer's shadow filter and atlas were last set for (null: not yet this run).</summary>
	private static bool? _shadowFilterSet, _atlasSet;

	// ---- the keys ----------------------------------------------------------

	/// <summary>The original's V state: the eye is in the cockpit; and the last external preset (F2..F11 and B store it; the start stores the chase).</summary>
	private bool _cockpitFlag;
	private int _lastPreset = 0xf;
	private bool _gamePaused;
	private static int _shotCounter;

	/// <summary>
	/// Mouse Camera: the mouse is the chase view's while a mission runs in it, with no menu, pause, cut-scene or picture up and the window
	/// focused. The cursor is captured (hidden) only then, and let go for the menus (kept in the window with Mouse In Window on) and when the window loses focus; the buttons still reach the
	/// key bindings. Runs every frame, paused or not.
	/// </summary>
	private void UpdateMouseCapture()
	{
		if (_editor is not null) return;   // the editor camera captures the pointer for its own drags
		bool inMission = _sim is not null && !_inMenu && _menu is null && !_loading && _picture is null && !_installerOnly && _reconfig is null && _dev is null
			&& _opt.Install is not null;
		bool chase = !CameraHeld && _chase is { Current: true, Fixed: null };
		bool cockpit = !CameraHeld && _car?.CockpitCamera?.Current == true && _pit is { Binoculars: false } && I76.Formats.Input.DashToggle.FreeLookAllowed(_pit.Dash3D);
		// (a capture's off-screen window is never focused; I76_QUIET_WINDOW's counts as unfocused, whatever Windows says, but for I76_MOUSE's scripted motion)
		bool focused = (!QuietWindow.Active && DisplayServer.WindowIsFocused()) || System.Environment.GetEnvironmentVariable("I76_MOUSE") is not null;
		// the network game's standings locked up show the pointer, as a menu does (the view's zoom is left as it is)
		var mode = CursorPolicy.For(inMission && _netHud?.Pointer != true, chase, MouseCamera.Level, focused, MouseCamera.Confine, cockpit, MouseCamera.CockpitLook);
		// the mouse orbits the chase view (or turns the head in the 3D cockpit) only while captured, unpaused and no orbit key is held
		MouseCamera.CockpitActive = mode == CursorMode.Captured && !_gamePaused && cockpit;
		MouseCamera.Active = mode == CursorMode.Captured && !_gamePaused && (cockpit || _chase?.Orbit?.Invoke() != true);
		// the wheel zooms the external view on screen, whether or not the mouse orbits it
		MouseCamera.WheelView = inMission && !CameraHeld && !_gamePaused && _chase?.Orbit?.Invoke() != true ? WheelViewNow() : null;
		TrackViewForZoom(inMission);
		ApplyCursor(QuietWindow.Active ? CursorMode.Visible : mode);   // the quiet window never confines or captures the pointer (scripted motion still orbits)
	}

	/// <summary>The zoom the wheel turns in the view on screen; null in the cockpit (and binoculars), where the wheel stays free.</summary>
	private I76.Sim.Views.ViewZoom.Kind? WheelViewNow()
	{
		if (_car?.CockpitCamera?.Current == true) return null;
		if (_tv?.Current == true) return _tv.Mode == TargetViewCamera.View.Projectile ? I76.Sim.Views.ViewZoom.Kind.Projectile : I76.Sim.Views.ViewZoom.Kind.Target;
		if (_preset?.Current == true) return _preset.Mode switch { PresetCamera.View.Orbit => I76.Sim.Views.ViewZoom.Kind.Bumper, PresetCamera.View.Overhead => I76.Sim.Views.ViewZoom.Kind.Overhead, _ => I76.Sim.Views.ViewZoom.Kind.Side };
		return _chase?.Current == true ? I76.Sim.Views.ViewZoom.Kind.Chase : null;
	}

	private I76.Sim.Views.ViewZoom.Kind? _zoomView;
	/// <summary>
	/// The wheel's zoom lasts as long as the view it was made in: a switch into a view starts it at the original's framing. A menu over the
	/// mission (the Escape menu and its Options pages, a picture, the Developer panel) or the pause is not a switch (#190), nor is a cut-scene
	/// (a jump's camera) handing back the view it took (#222).
	/// </summary>
	private void TrackViewForZoom(bool inMission)
	{
		bool overlaid = _sim is not null && !_inMenu && !_loading && (_menu is not null || _picture is not null || _reconfig is not null || _dev is not null || _gamePaused);
		var now = inMission && !CameraHeld ? WheelViewNow() : null;
		(_zoomView, bool reset) = MouseCamera.TrackView(_zoomView, now, overlaid, MouseCamera.KeepZoom, CameraHeld);
		if (reset) MouseCamera.ResetAllZooms();
	}

	/// <summary>
	/// Sets the pointer for a mode, whatever it is now. Compared with the engine's own mode rather than a remembered one, so a mode left behind
	/// by a scene that is gone (a mission's capture) is undone. Static: any code may call <see cref="ReleaseCursor"/> on a path out of a mission.
	/// </summary>
	private static void ApplyCursor(CursorMode mode)
	{
		var want = mode switch
		{
			CursorMode.Captured => Input.MouseModeEnum.Captured,
			CursorMode.ConfinedHidden => Input.MouseModeEnum.ConfinedHidden,
			CursorMode.Confined => Input.MouseModeEnum.Confined,
			CursorMode.Hidden => Input.MouseModeEnum.Hidden,
			_ => Input.MouseModeEnum.Visible,
		};
		if (Input.MouseMode == want) return;
		if (System.Environment.GetEnvironmentVariable("I76_CURSOR_LOG") is not null) GD.Print($"[cursor] {Input.MouseMode} -> {want}");
		Input.MouseMode = want;
	}

	/// <summary>The pointer shown and free: for any path that leaves a mission (a failed or dropped game, an exception) to call; the per-frame state function does the same from the screen that is up.</summary>
	public static void ReleaseCursor() => ApplyCursor(CursorMode.Visible);

	/// <summary>
	/// Every way out of a mission (the menu, a lost connection, a failed host migration, the next round, an exception's reload) takes this scene
	/// out of the tree: the pointer is given back here, through the one cursor function. The mouse mode is the window's, not the scene's, and the
	/// next scene sets what its own screen wants on its first frame.
	/// </summary>
	public override void _ExitTree()
	{
		ErrorFlood.Restore();   // (the engine's error messages never left off past Main)
		RunLog.Flush();
		if (Controls.Held == _held) Controls.Held = null;   // (a reloaded scene may have set its own already)
		// the other look's pictures kept for F12 go with the mission (the restart cache keeps the look shown)
		if (_builder?.Textures?.ReleaseOtherLook() is > 0 and var freed) GD.Print($"look change: the other look's pictures let go, {freed >> 20} MB");
		if (I76.Game.ForceFeedback.Held?.Target == this) I76.Game.ForceFeedback.Held = null;   // it would keep this scene, and all it built, alive
		MouseCamera.Active = false;
		MouseCamera.CockpitActive = false;
		MouseCamera.WheelView = null;
		ReleaseCursor();
		// the calibration's globals outlive the scene: the shell's garage draws its cars with the same shader
		_calibration = I76.Formats.Imaging.LightingCalibration.Result.None;
		_calibratedSky = null;
		_calibratedLight = null;
		ApplyLightingCalibration();
	}

	private static void ToggleFullscreen() =>
		DisplayServer.WindowSetMode(DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Fullscreen ? DisplayServer.WindowMode.Windowed : DisplayServer.WindowMode.Fullscreen);

	/// <summary>The script holds the camera (pushCam ... popCam): no view can be selected (the camera view selection at mode 5).</summary>
	private bool CameraHeld => _scriptCam?.Current == true;

	/// <summary>Gate (1): the script polled isKeypress this tick (a skippable cut-scene): Esc is the skip; while the script also holds the camera, only Esc and Pause act.</summary>
	/// (A network co-op mission's script is the host's: its cut-scene is skippable here while it holds the view, and the skip the
	/// host's alone, which the server decides.)
	private bool SkipPolled => _sim?.Script is { } sc && sc.Melee is null && (NetCoop ? sc.Host.View.Active && !sc.Host.View.Personal : sc.Host.SkipPolled >= sc.Host.FsmTick - 1);

	/// <summary>A network game of a co-op story mission (docs/multiplayer.md "Co-op over the network").</summary>
	private bool NetCoop => _net is not null && _netAccept?.Coop is not null;

	/// <summary>Esc (or the pad's B) skips a cut-scene from this game: a single player's, or the seat the server takes the skip from (the host's); another player's Esc opens the menu.</summary>
	private bool SkipsCutscenes => !NetCoop || _netHud is null || _netHud.CanSkip(_netAccept!.Slot);

	/// <summary>Gate (2): the script drives the player's car (the AI drive of its orders): every key does nothing.</summary>
	private bool ScriptDrivesPlayer => _sim?.Script is { } sc && _sim.World.Player is { } p && sc.Host.Entities.Any(x => x.Vehicle == p && x.ScriptDriven);

	/// <summary>Alt+Enter (the port's fullscreen), and the gates of a cut-scene: runs before every node's own input, so a swallowed key reaches the sim's commands no more than the views.</summary>
	public override void _Input(InputEvent e)
	{
		Controls.Observe(e);
		if (e is InputEventKey { Pressed: true, AltPressed: true, Keycode: Key.Enter or Key.KpEnter } ak)
		{
			if (!ak.Echo) ToggleFullscreen();
			GetViewport().SetInputAsHandled();   // so that weapon_cycle (Enter; the exclusions have no Alt) never sees it
			return;
		}
		// a single-player mission under a movie (its briefing, a script's) takes no input: the movie's skip keys are the movie's,
		// and nothing else may open a menu, a picture or the pause, whose closing would let the game go on under the movie
		if (BriefingUp) return;
		if (e is InputEventMouseMotion mm) { MouseCamera.Motion(mm.Relative); return; }
		if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wb && MouseCamera.WheelActive)
		{
			MouseCamera.Wheel((wb.ButtonIndex == MouseButton.WheelUp ? 1 : -1) * (wb.Factor > 0 ? wb.Factor : 1));
			GetViewport().SetInputAsHandled();
			return;
		}
		// a playtest from the map editor: F5 or Esc goes back to the editor, the camera where it was
		if (I76.Game.Editor.EditorSession.Playtest && _sim is not null && !_loading && e is InputEventKey { Pressed: true, Echo: false, CtrlPressed: false, Keycode: Key.F5 or Key.Escape })
		{
			GetViewport().SetInputAsHandled();
			LeavePlaytest();
			return;
		}
		if (_sim is null || _inMenu || _menu is not null || _loading || _picture is not null || _gamePaused) return;
		// the pad's B skips a skippable cut-scene as Esc does (Start already is the menu key, which skips there)
		if (e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.B } skipB && GodotPads.IsStandard(skipB.Device) && SkipPolled && (_net is null || NetCoop) && SkipsCutscenes)
		{
			_sim.SkipLatch = true;
			GetViewport().SetInputAsHandled();
			return;
		}
		if (e is not (InputEventKey { Pressed: true } or InputEventMouseButton { Pressed: true })) return;
		if (e is InputEventKey { CtrlPressed: true, Keycode: (>= Key.F1 and <= Key.F12) or Key.Quoteleft }) return;   // the port's own debug keys
		// F12 flips the look in a cut-scene too (the port's: the original's renderer cycle obeyed the gates)
		if (e is InputEventKey vk && GameKeys.CommandOf(vk) == GameKey.ToggleVideoMode)
		{
			if (!vk.Echo) ToggleLook();
			GetViewport().SetInputAsHandled();
			return;
		}
		if (ScriptDrivesPlayer) { GetViewport().SetInputAsHandled(); return; }
		// (a script still asking for the skip key after it gave the camera back takes Esc alone: CutsceneKeys)
		if (CutsceneKeys.Swallowed(SkipPolled, CameraHeld, e is InputEventKey sk ? GameKeys.CommandOf(sk) : GameKey.None)) GetViewport().SetInputAsHandled();
	}

	/// <summary>
	/// A typed cheat word. None of them marks the player a cheater. wiggleburger is the
	/// view's; getdown and the flat tyres go to the sim with the next tick, in single player only; freelance and
	/// thirdnostril do nothing, in the original too.
	/// </summary>
	private void TypedCheat(I76.Sim.Session.Cheat cheat)
	{
		if (cheat == I76.Sim.Session.Cheat.None) return;
		GD.Print($"cheat: {cheat}");
		if (cheat == I76.Sim.Session.Cheat.WiggleBurger) Wiggle.Toggle();
		else if (I76.Sim.Session.CheatTyper.Command(cheat) is var c && c != 0 && _net is null) _sim?.Cheat(c);
	}

	/// <summary>The port's debug keys, behind Ctrl (unbound in the original). Returns whether it was one.</summary>
	private bool DebugKey(InputEventKey k)
	{
		if (!k.CtrlPressed || k.AltPressed || k.ShiftPressed || !k.Pressed || k.Echo) return false;
		switch (k.Keycode)
		{
			case Key.F3 when _overlay is not null: _overlay.Visible = !_overlay.Visible; return true;
			// the port's Developer panel, when it is on (MainDev.cs)
			// (Ctrl+` too: an F-key on a Mac keyboard needs fn, and Ctrl+F2 is the Godot editor's menu bar when the game runs in it)
			case Key.F2 or Key.Quoteleft when DevOn && _net is null && !_ended: OpenDevPanel(); return true;
			// the cars' material maps and glass against the old all-over clear coat
			case Key.F8: GD.Print($"car materials {(I76.Game.Assets.MaterialLibrary.ToggleCarMaterials() ? "on" : "off")}"); return true;
			// a bug report of this moment (the Esc menu's Report a Bug row, without the menu; MainBugReport.cs)
			case Key.F11: BugReportKey(); return true;
			case Key.F4:
				_lightOnly = !_lightOnly;
				_builder?.TerrainMaterial?.SetShaderParameter("show_light_only", _lightOnly);
				return true;
			// the free camera (a debug view; C is the original's POETRY)
			case Key.F5 when _chase is not null:
				_car?.SetCockpit(false);
				_cockpitFlag = false;
				if (_chase.Current) { _cam.GlobalTransform = _chase.GlobalTransform; _cam.MakeCurrent(); }
				else _chase.MakeCurrent();
				return true;
			// the port's modern physics for the player's car, on or off (kept with the settings)
			case Key.F7 when _sim is not null && _modernSetup is not null:
				bool modern = _modern?.Enabled != true;
				EnableModern(modern);
				var ms = I76.Game.Shell.ShellSettings.Load();
				ms.ModernPhysics = modern;
				ms.Save();
				return true;
			// a campaign trip mission won on the spot (debug): the script's own end (success, no failure message), so the
			// end-of-mission flow runs as for a real win: the outro, the trip result, the shell's salvage screen
			case Key.F9 when _net is null && !_ended && _launch is { Kind: I76.Game.Shell.GameKind.Trip } && _script is { Melee: null } ws:
				ws.Host.EndMission(true, 0, -2);
				return true;
			// a network melee's way out (F10 in the original is the overhead view)
			// (from the command line, BackFromNetwork ends the program, as F10 used to)
			case Key.F10 when _net is not null && !_ended: BackFromNetwork(NetRows(), null); return true;
		}
		return false;
	}

	/// <summary>
	/// The 1997 look on or off, kept with the settings (Graphic Detail's 1997 Mode): TOGGLE_VIDEOMODE (F12), the
	/// nearest thing to the original's renderer cycle.
	/// </summary>
	private void ToggleLook()
	{
		bool to1997 = _wantModern || !_mode1997;   // a second press while the modern look builds cancels it
		long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
		SetMode1997(to1997);
		var ls = I76.Game.Shell.ShellSettings.Load();
		ls.Look1997 = _lookSaved = to1997;
		ls.Save();
		LookSwitchTiming(to1997, t0);
	}

	/// <summary>
	/// The log's "look switch" line: how long the key's frame and the three after it took from the press (a frame of the new look
	/// is on screen at the first), and the memory a second later.
	/// </summary>
	private async void LookSwitchTiming(bool to1997, long t0)
	{
		double set = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
		var at = new double[4];
		for (int i = 0; i < at.Length; i++)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			at[i] = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
		}
		GD.Print($"look switch: to the {(to1997 ? "1997" : "modern")} look, set in {set:0} ms, frames drawn at {string.Join(", ", at.Select(a => a.ToString("0")))} ms");
		for (int i = 0; i < 60 && IsInstanceValid(this); i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
		if (IsInstanceValid(this)) GD.Print($"look switch memory: {I76.Game.Editor.SwitchTimer.Memory()}");
	}

	private bool PlayerDead => _car is { } c && (c.Sim.Flags & I76.Sim.Vehicles.VehicleFlags.Dead) != 0;

	/// <summary>A movie over a single-player mission (a network game's runs on under its own, with Esc its menu).</summary>
	private bool BriefingUp => _net is null && !_inMenu && GetNodeOrNull("Movie") is not null;

	public override void _UnhandledInput(InputEvent e)
	{
		if (_inMenu || _menu is not null || _loading || _picture is not null || _installerOnly || InstallerScreen.Busy || _reconfig is not null || BriefingUp) return;
		// the typed cheats first, as the original hands every code to the cheat matcher before the menus and the game keys
		if (_sim is not null && e is InputEventKey { Pressed: true } ck && GameKeys.CodeOf(ck) is var cc && (cc & 0xff00) == 0x300)
			TypedCheat(_typer.Push(cc));
		if (e is InputEventKey dk && DebugKey(dk)) return;
		// a co-op listen host after a won mission: Enter takes everyone on to the next mission now (the notice says so; Esc stays the menu)
		if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter } && NetCoopHost && I76.Net.CoopPlan.NowKeyGoes(_net!.Server!.CoopPlanNow, true) && !_ended)
		{
			NetCoopChoose(MenuOutcome.CoopNext);
			GetViewport().SetInputAsHandled();
			return;
		}
		// a listen host on the standings: Next Round now, without waiting out the pause
		if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter } && _net?.Server is { } hostServer && _netOverAt is not null && !_ended)
		{
			hostServer.SkipPause();
			GetViewport().SetInputAsHandled();
			return;
		}
		// a dead network player: Enter opens Reconfigure (I26's: the car to come back in)
		if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter } && _net is not null && PlayerDead && _netHud?.CanComeBack == true && !_ended)
		{
			OpenReconfigure();
			GetViewport().SetInputAsHandled();
			return;
		}
		// the same two ways back on a pad (the port's, shown on the modern look's death card): A comes back, Y reconfigures
		if (e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.A or JoyButton.Y } pb && GodotPads.IsStandard(pb.Device)
			&& _net is not null && PlayerDead && _netHud?.CanComeBack == true && !_ended)
		{
			if (pb.ButtonIndex == JoyButton.Y) OpenReconfigure();
			else _sim?.RaiseDead();
			GetViewport().SetInputAsHandled();
			return;
		}
		var g = e is InputEventKey gk ? GameKeys.CommandOf(gk) : e is InputEventJoypadButton gb ? GameKeys.CommandOf(gb) : GameKey.None;
		if (_sim is null)
		{
			if (_editor is not null) return;   // the map editor's own keys (MapEditor)
			// the bare viewer: Esc and F10 leave
			if (g == GameKey.MainMenu || e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F10 }) GetTree().Quit();
			return;
		}
		bool held = CameraHeld;
		// group A (whenever the game runs): Esc, Pause, Ctrl+Q, Ctrl+P and the instrument toggle; group B (a living player) the rest
		switch (g)
		{
			case GameKey.MainMenu:
				// Esc is the menu key; while the script is asking isKeypress (a cut-scene) it is the skip instead (in a network
				// co-op game the host's alone: the other players' Esc is still the menu)
				if (SkipPolled && SkipsCutscenes) _sim.SkipLatch = true;
				else OpenMenu();
				return;
			case GameKey.PauseGame when _net is null && !_ended: TogglePause(); return;
			case GameKey.ExitSimFail when !_ended:
				// quit straight to the shell's main menu, no confirmation (the escape menu's Abort Mission)
				if (_net is null) MenuClosed(MenuOutcome.Abort);
				else BackFromNetwork(NetRows(), null);
				return;
			case GameKey.SaveScreen: SaveScreen(); return;
			// TOGGLE_2DGPIT_EXT ('[' in gamekey.map, command 0x5d): flips Ext. Instrum. Disp.'s own byte, so it is kept with the settings
			case GameKey.Toggle2DCockpitExt: ToggleExtInstruments(); return;
			// TOGGLE_GOSTPIT_DETAIL (']'): the ghost cockpit exists only in render mode 1; on the hardware renderers it is forced off
			case GameKey.ToggleGhostCockpit: return;
			case GameKey.ToggleFramerate: return;   // a no-op in the release too
			// RAISE_DEAD (case 0x26): a dead network player asks the server for a new car; the server refuses
			// it before 5 s and once the game is decided
			case GameKey.RaiseDead when _net is not null && PlayerDead && !_ended && _netHud?.Decided != true: _sim.RaiseDead(); return;
		}
		// the script camera alone refuses only the views (SelectView); the mirror and self-destruct still act (F12: _Input)
		// a network game's group B also needs the game undecided (no winner yet)
		if (g != GameKey.None && !PlayerDead && _netHud?.Decided != true)
		{
			if (GameKeys.ViewOf(g) is > 0 and var view) { SelectView(view); return; }
			switch (g)
			{
				case GameKey.ToggleRearview: _pit?.CycleMirror(); return;
				case GameKey.SelfDestruct: _sim.SelfDestruct(); return;
				// the port's RESET_UPRIGHT (U): once a press, not on the key's repeat; the session refuses it in a cut-scene and where the host turned it off
				case GameKey.ResetUpright: if (e is InputEventKey { Echo: false }) _sim.ResetUpright(); return;
				// the listen host's answers to an invite-only join and its boots (cases 0x29..0x32; the host alone)
				case GameKey.InviteAccept or GameKey.InviteDecline or GameKey.InviteSkip when _netHud is { Server: not null } hh: hh.HostKey(g); return;
				case >= GameKey.Boot1 and <= GameKey.Boot1 + 6 when _netHud is { Server: not null } hb: hb.HostKey(g, g - GameKey.Boot1 + 1); return;
			}
		}
		// the port's BOOT_8 and BOOT_9 (Ctrl+8, Ctrl+9: the rest of a score window page of nine numbered rows)
		if (e is InputEventKey { Pressed: true, Echo: false, CtrlPressed: true, AltPressed: false, ShiftPressed: false, Keycode: Key.Key8 or Key.Key9 } bk
			&& _netHud is { Server: not null } hk && !PlayerDead && !hk.Decided)
		{
			hk.HostKey(GameKey.None, bk.Keycode == Key.Key8 ? 8 : 9);
			return;
		}
		// M and N: the mission map and the objectives notepad, not while the script holds the view
		// (not in a network melee: the pictures pause the game, and the server does not stop; a co-op mission's go on over the
		// running game, the car held, as its objectives are the point)
		if (!held && !_ended && (_net is null || NetCoop))
		{
			if (Controls.Pressed(e, "SHOW_MAP")) { OpenPicture(MissionPicture.Kind.Map); return; }
			if (Controls.Pressed(e, "SHOW_NOTEPAD")) { OpenPicture(MissionPicture.Kind.Notepad); return; }
		}
		// toggle_binoculars (B): not while the script holds the camera
		if (!held && Controls.Pressed(e, "TOGGLE_BINOCULARS") && !PlayerDead) { SelectView(0xd); return; }
		// toggle_cmbt_view (V): the cockpit and the last external view (the combat-view toggle); no view changes while the script holds the camera
		if (!held && Controls.Pressed(e, "toggle_cmbt_view") && _car is not null && _chase is not null)
		{
			if (_cockpitFlag) SelectView(_lastPreset);
			else SelectView(0xe);
		}
	}

	/// <summary>Pause (PAUSE_GAME, single player): the world and the sound stop; only Pause starts them.</summary>
	private void TogglePause()
	{
		_gamePaused = !_gamePaused;
		GetTree().Paused = _gamePaused;
		if (GetNodeOrNull<AudioStreamPlayer>("Music") is { } music) music.StreamPaused = _gamePaused;
	}

	/// <summary>Ctrl+P: the frame as a picture, SCR0000.png ... (the original's SCR%04d.pcx), at the first free number, so an earlier run's pictures stay.</summary>
	private void SaveScreen()
	{
		DirAccess.MakeDirRecursiveAbsolute("user://screenshots");
		while (Godot.FileAccess.FileExists($"user://screenshots/SCR{_shotCounter:0000}.png")) _shotCounter++;
		var path = $"user://screenshots/SCR{_shotCounter++:0000}.png";
		GetViewport().GetTexture().GetImage().SavePng(path);
		GD.Print($"screen saved: {path}");
	}

	private readonly HashSet<int> _loggedViews = [];

	/// <summary>
	/// The camera view selection for a PRESET_VIEW command (0xe..0x19; 0xd is the binoculars): the V state is set as
	/// The original's game-key dispatch sets it (F1 the cockpit; F2..F11 an external view, remembered); refused while the script holds the camera.
	/// </summary>
	/// <summary>TOGGLE_2DGPIT_EXT ('[', command 0x5d; and F2 twice): Ext. Instrum. Disp.'s own byte, so it is kept with the settings.</summary>
	private void ToggleExtInstruments()
	{
		var gs = I76.Game.Shell.ShellSettings.Load();
		gs.Graphics[0xe] ^= 1;
		gs.Save();
		_extInstruments = gs.Graphics[0xe] != 0;
	}

	private void SelectView(int cmd)
	{
		if (CameraHeld || _car is null || _chase is null) return;
		I76.Game.Sim.MotionBlur.Cut();   // a view key: the next frame is another view, not a move
		if (cmd is 0x18 or 0x19 or 0x12) { EnterFollowView(cmd); return; }
		if (cmd is 0xe or 0xd && !_car.HasInterior) cmd = 0xf;   // no cockpit model (the Armadillo): the chase view stands in
		// every other view's setup first pops the camera stack when the camera is in mode 4 (a target view); the projectile camera
		// (mode 8) is just replaced, its stack entry stays
		if (_tvMode == 4 && _viewStack.Count > 0) _viewStack.RemoveAt(_viewStack.Count - 1);
		_tvMode = 0;
		if (cmd == 0xd)
		{
			// The binocular view set-up: the V state first (the cockpit next, the binoculars after), then the toggle, from the cockpit or the binoculars only
			_cockpitFlag = false;
			_lastPreset = 0xd;
			if (_pit is not null && _car.CockpitCamera?.Current == true && !_car.Wrecked) _pit.SetBinoculars(!_pit.Binoculars);
			return;
		}
		if (cmd == 0xe)
		{
			_cockpitFlag = true;
			if (_pit?.Binoculars == true && !_car.Wrecked) { _pit.SetBinoculars(false); return; }   // F1 / V from the binoculars: the cockpit
			// F1 while already in the cockpit toggles the 3D/2D dash, kept with the settings; from another view it enters in the mode it has
			if (_car.Wrecked) return;
			bool inCar = _car.CockpitCamera?.Current == true;
			bool dash = I76.Formats.Input.DashToggle.OnF1(inCar, _car.Dash3D);
			if (dash != _car.Dash3D)
			{
				_car.Dash3D = dash;
				var ds = I76.Game.Shell.ShellSettings.Load();
				ds.Dash3D = dash;
				ds.Save();
			}
			if (inCar) return;
			_car.SetCockpit(true);
			return;
		}
		// the port's: F2 while already in the chase view toggles the external instruments, as '[' does
		if (cmd == 0xf && _lastPreset == 0xf && _chase.Current && _chase.Fixed is null && _car.CockpitCamera?.Current != true) { ToggleExtInstruments(); return; }
		_cockpitFlag = false;
		_lastPreset = cmd;
		_car.SetCockpit(false);
		_chase.Fixed = null;
		ApplyExternalView(cmd);
	}


	// ---- F4, F5 and F11: the views that follow something, and the original's 8-deep camera stack ----

	/// <summary>The camera stack: the views these push (F4, F5, F11 when the camera is not already a target view) and pop when the thing is gone.</summary>
	private readonly List<int> _viewStack = [];
	/// <summary>The camera mode as far as these views go: 4 a target view, 8 the projectile camera, 0 anything else.</summary>
	private int _tvMode;
	/// <summary>The latest round the player fired that the projectile camera can follow, until it is gone.</summary>
	private I76.Sim.Weapons.Round? _latestRound;
	private readonly HashSet<I76.Sim.Weapons.Round> _seenRounds = [];

	/// <summary>The radar's target (none once it is dead; the radar drops it when it leaves its range).</summary>
	private I76.Sim.Vehicles.Vehicle? RadarTargetNow() =>
		_car is { } c && _sim?.Combat is { } cb && cb.RadarTarget.GetValueOrDefault(c.Sim) is { } t && !I76.Sim.Weapons.Combat.IsDead(t) ? t : null;

	private void TrackLatestRound()
	{
		if (_sim?.Combat is not { } cb || _car is null) return;
		var rounds = cb.Rounds;
		// a network client draws its own bullets and missiles from its prediction (PredictedRounds), not from the server's
		// rounds, so F11 follows those too (#109)
		var predicted = cb.PredictedRounds;
		if (_latestRound is not null && !rounds.Contains(_latestRound) && !predicted.Contains(_latestRound)) _latestRound = null;
		if (rounds.Count == 0 && predicted.Count == 0 && _seenRounds.Count == 0) return;
		foreach (var r in rounds.Concat(predicted))
			if (_seenRounds.Add(r) && r.Shooter == _car.Sim && I76.Sim.Views.TargetViews.Followable(r.Kind)) _latestRound = r;
		if (_seenRounds.Count > 256) { _seenRounds.IntersectWith(rounds); _seenRounds.UnionWith(predicted); }
	}

	/// <summary>The command of the view on screen, for the stack.</summary>
	private int CurrentViewCmd()
	{
		if (_car?.CockpitCamera?.Current == true) return _pit?.Binoculars == true ? 0xd : 0xe;
		if (_tv?.Current == true) return _tv.Mode switch { TargetViewCamera.View.Target => 0x19, TargetViewCamera.View.Reverse => 0x18, _ => 0x12 };
		if (_preset?.Current == true) return _preset.Mode switch { PresetCamera.View.Orbit => 0x11, PresetCamera.View.Side => 0x13, PresetCamera.View.SideBack => 0x14, _ => 0x17 };
		if (_chase?.Fixed is { } fx) return Mathf.Abs(fx.Yaw - Mathf.Pi) < 0.01f ? 0x10 : Mathf.Abs(fx.Yaw - Mathf.DegToRad(30)) < 0.01f ? 0x16 : 0x15;
		return 0xf;
	}

	/// <summary>
	/// F4 (0x19), F5 (0x18) and F11 (0x12). The V state is stored first, as the key dispatch does
	/// before the camera view selection, which refuses without a radar target (F4, F5) or a round (F11), when the stack is full, and for F11 when it
	/// is already the camera. Otherwise the view on screen is pushed (not when the camera is already a target view) and this one begins.
	/// </summary>
	private void EnterFollowView(int cmd)
	{
		if (_car is null || _chase is null || _tv is null) return;
		int current = CurrentViewCmd();
		_cockpitFlag = false;
		_lastPreset = cmd;
		if (cmd == 0x12 ? _latestRound is null || _tvMode == 8 : RadarTargetNow() is null) return;
		if (cmd == 0x12 || _tvMode != 4)
		{
			if (_viewStack.Count >= 8) return;
			_viewStack.Add(current);
		}
		_car.SetCockpit(false);
		_chase.Fixed = null;
		_tvMode = cmd == 0x12 ? 8 : 4;
		_tv.Start(cmd == 0x19 ? TargetViewCamera.View.Target : cmd == 0x18 ? TargetViewCamera.View.Reverse : TargetViewCamera.View.Projectile, cmd == 0x12 ? _latestRound : null);
		_tv.MakeCurrent();
	}

	/// <summary>The grace ran out: the camera stack pops and the view that was pushed comes back (a restored copy of its camera state).</summary>
	private void PopViewStack()
	{
		int cmd = 0xf;
		if (_viewStack.Count > 0) { cmd = _viewStack[^1]; _viewStack.RemoveAt(_viewStack.Count - 1); }
		_tvMode = 0;
		if (_car is null || _chase is null) return;
		if (cmd is 0xe or 0xd && !_car.Wrecked)
		{
			_car.SetCockpit(true);
			if (cmd == 0xd) _pit?.SetBinoculars(true);
			return;
		}
		_car.SetCockpit(false);
		_chase.Fixed = null;
		ApplyExternalView(cmd is 0xe or 0xd or 0x12 or 0x18 or 0x19 ? 0xf : cmd);
	}

	private void ApplyExternalView(int cmd)
	{
		if (_car is null || _chase is null) return;
		I76.Game.Sim.MotionBlur.Cut();
		switch (cmd)
		{
			case 0xf: _chase.MakeCurrent(); break;                                                     // F2: chase
			case 0x10: FixedFront(15, 180); break;                                                     // F3: front
			case 0x15: FixedFront(15, 150); break;                                                     // F9: front quarter
			case 0x16: FixedFront(15, 30); break;                                                      // PRESET_VIEW_9: the same view at yaw 30; unbound in the shipped gamekey.map
			case 0x11: Preset(PresetCamera.View.Orbit); break;                                         // F6
			case 0x13: Preset(PresetCamera.View.Side); break;                                          // F7
			case 0x14: Preset(PresetCamera.View.SideBack); break;                                      // F8
			case 0x17: Preset(PresetCamera.View.Overhead); break;                                      // F10
			default:
				if (_loggedViews.Add(cmd)) GD.Print($"view 0x{cmd:x} is not implemented; showing the chase camera");
				_chase.MakeCurrent();
				break;
		}
		void FixedFront(float pitchDeg, float yawDeg) { _chase.Fixed = (Mathf.DegToRad(pitchDeg), Mathf.DegToRad(yawDeg), 2f); _chase.MakeCurrent(); }
		void Preset(PresetCamera.View v) { _preset!.Start(v); _preset.MakeCurrent(); }
	}

	private string OverlayText()
	{
		var g = CameraGame();
		var s = _status + $"\nmode: {(_mode1997 ? "1997 (F12)" : "modern (F12)")}  physics: {(_modern is { Enabled: true } mp ? (mp.Active ? "modern (Ctrl+F7)" : "modern, the script drives (Ctrl+F7)") : "original (Ctrl+F7)")}  hour {_builder?.Settings?.Hour} (preset {_builder?.Light.Index}, intensity {_builder?.Light.Intensity:0.###})\ncamera (game): {g.X:0.0} {g.Y:0.0} {g.Z:0.0}";
		if (_car is not null)
		{
			var c = _car.Sim;
			s += $"\ncar: {c.Speed:0.0} u/s ({c.Speed * 2.237f:0} mph if units are metres)  {(c.Gear < 0 ? "R" : c.Engine.Gear.ToString())} {c.Engine.Rpm:0} rpm  flags 0x{(uint)c.Flags:x}  surface {c.Surface}  mass {c.P.Mass:0}";
		}
		if (_builder?.World is { } w)
		{
			s += $"  ground {w.GroundHeight(g.X, g.Z):0.00}";
			s += $"\nground texture: {_builder.GroundTexture ?? "none"}";
			if (_builder.Meshes!.Unresolved.Count > 0) s += $"\nunresolved textures: {string.Join(" ", _builder.Meshes.Unresolved.Take(8))}";
			if (_builder.Scenery!.FailedNames.Count > 0) s += $"\nunresolved objects: {string.Join(" ", _builder.Scenery.FailedNames.Take(8))}";
		}
		return s;
	}

	/// <summary>
	/// I76_SPAWN_AI_AT=right,ahead[,yaw[,speed]][;right,ahead...][@frame[-until]]: the nearest other car moved there in the
	/// player's frame (game units; yaw in degrees off the player's heading; launched at that speed), at that sim tick
	/// (default 3, once a melee has spawned its opponents), for captures of a fight at close range. Several places: the
	/// nearest cars, one each, in order. Held up to `until`, a car stays where it was first put (in the player's frame as it
	/// was then), so a moving player drives past it. Stages separated by `|`, each with its own `@from-until`, move the same
	/// cars again (a target held at several distances in one run); I76_SPAWN_AI_DEF=prefix takes only the cars whose
	/// definition starts with it, and I76_SPAWN_AI_TARGET=1 makes the first one the player's target.
	/// </summary>
	private void ApplySpawnAi(string ai)
	{
		if (_sim?.Session is not { } session || !session.Options.DebugHooks) return;
		var world = session.World;
		if (world.Player is not { } pp) return;
		if (ai.Split('@') is { Length: 2 } parts) ai = parts[0];
		_spawnAiFrame ??= (pp.Pos.ToVector3(), pp.Rot.Right, pp.Rot.Forward);
		var (at, right, fwd) = _spawnAiFrame.Value;
		var def = System.Environment.GetEnvironmentVariable("I76_SPAWN_AI_DEF");
		var others = world.Vehicles.Where(v => v != pp && !v.IsEmplacement && (def is null || (v.Definition?.StartsWith(def, StringComparison.OrdinalIgnoreCase) ?? false))).OrderBy(v => System.Numerics.Vector3.Distance(v.Pos.ToVector3(), at)).ToList();
		if (_spawnAiCars is null) GD.Print($"spawn ai: {others.Count} cars{(def is null ? "" : $" of {def}")}, nearest {(others.Count > 0 ? others[0].Definition : "none")}; all: {string.Join(' ', world.Vehicles.Select(v => v.Definition))}");
		_spawnAiCars ??= others;
		var places = ai.Split(';', StringSplitOptions.RemoveEmptyEntries);
		for (int i = 0; i < places.Length && i < _spawnAiCars.Count; i++)
		{
			var other = _spawnAiCars[i];
			if (places[i].Split(',').Select(t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray() is not { Length: >= 2 } b) continue;
			var p = at + right * b[0] + fwd * b[1];
			float yaw = b.Length > 2 ? Mathf.DegToRad(b[2]) : 0;
			var f = fwd * Mathf.Cos(yaw) + right * Mathf.Sin(yaw);
			f = System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(f.X, 0, f.Z));
			other.Pos = new I76.Sim.Math.Double3(p.X, world.Ground.BareHeight(p.X, p.Z), p.Z);
			other.Rot = new I76.Sim.Math.Rows(System.Numerics.Vector3.Cross(System.Numerics.Vector3.UnitY, f), System.Numerics.Vector3.UnitY, f);
			float speed = b.Length > 3 ? b[3] : 0;
			other.Vel = f * speed; other.Speed = speed;
			// I76_SPAWN_AI_TARGET=1: the first car placed is the player's radar target (any side; a capture of the target box)
			if (i == 0 && System.Environment.GetEnvironmentVariable("I76_SPAWN_AI_TARGET") == "1" && session.Combat is { } cb) cb.RadarTarget[pp] = other;
		}
	}

	/// <summary>The player's place and heading when I76_SPAWN_AI_AT first applied, and the cars it took (nearest first).</summary>
	private (System.Numerics.Vector3 At, System.Numerics.Vector3 Right, System.Numerics.Vector3 Forward)? _spawnAiFrame;
	private System.Collections.Generic.List<I76.Sim.Vehicles.Vehicle>? _spawnAiCars;

	/// <summary>I76_SPAWN_AI_AT's stages (`|`): the places, the tick it applies at (default 3) and, held, the tick it is placed again every frame up to (a target that stays put).</summary>
	private static readonly (string Places, int From, int Until)[] SpawnAiStages = (System.Environment.GetEnvironmentVariable("I76_SPAWN_AI_AT") ?? "")
		.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(st => st.Split('@') is { Length: 2 } sp
			? (sp[0], int.TryParse(sp[1].Split('-')[0], out int f) ? f : 3, sp[1].Split('-') is [_, var u] && int.TryParse(u, out int un) ? un : -1)
			: (st, 3, -1)).ToArray();
	private readonly bool[] _spawnAiDone = new bool[SpawnAiStages.Length];

	private double _orbitTime;

	/// <summary>
	/// I76_CAP_ORBIT's camera at time <paramref name="t"/>: its offset from the car (radius orbit[0], height orbit[1], turned orbit[2] degrees
	/// a second from orbit[3], Godot axes; the radius changing by orbit[4] metres a second, no nearer than 0.5 m) and the yaw and pitch
	/// that look at the car (its body about 0.6 m up).
	/// </summary>
	public static (Vector3 Offset, float Yaw, float Pitch) OrbitPose(float[] orbit, double t)
	{
		float a = Mathf.DegToRad((orbit.Length > 3 ? orbit[3] : 0) + orbit[2] * (float)t);
		float r = Mathf.Max(0.5f, orbit[0] + (orbit.Length > 4 ? orbit[4] * (float)t : 0));
		var off = new Vector3(r * Mathf.Sin(a), orbit[1], r * Mathf.Cos(a));
		return (off, Mathf.RadToDeg(Mathf.Atan2(off.X, off.Z)), -Mathf.RadToDeg(Mathf.Atan2(orbit[1] - 0.6f, r)));
	}

	private void ApplyCapCam()
	{
		// I76_CAP_CAM="dx,dy,dz,yaw,pitch": a fixed capture camera at that offset from the player's car (Godot axes, degrees)
		// I76_CAP_CAM_ON=ODEF: the offset is from the first car of that definition (a prefix: vcpolic) instead of the player's
		var on = System.Environment.GetEnvironmentVariable("I76_CAP_CAM_ON") is { Length: > 0 } pre
			? _sim?.Cars.FirstOrDefault(c => c.Definition.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) : null;
		// I76_CAP_ORBIT="radius,height,degrees per second[,start[,metres per second]]": the camera circles the same car at that radius and
		// height, looking at it (an orbit for a clip of a car's sides: 36 for one turn in 10 s), from the start angle (0: ahead of the car's
		// +Z, Godot axes), the radius changing at the last rate (negative: an approach)
		var orbit = System.Environment.GetEnvironmentVariable("I76_CAP_ORBIT")?.Split(',').Select(t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
		if ((on ?? _car) is { } orbited && orbit is { Length: >= 3 })
		{
			_orbitTime += GetProcessDeltaTime();
			var (off, yaw, pitch) = OrbitPose(orbit, _orbitTime);
			_cam.Position = orbited.Position + off;
			_cam.SetYawPitch(yaw, pitch);
			_car?.SetCockpit(false);
			if (!_cam.Current) _cam.MakeCurrent();
		}
		else if ((on ?? _car) is { } target && System.Environment.GetEnvironmentVariable("I76_CAP_CAM")?.Split(',').Select(t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray() is { Length: 5 } cc)
		{
			_cam.Position = new Vector3(cc[0], cc[1], cc[2]) + target.Position;
			_cam.SetYawPitch(cc[3], cc[4]);
			// the cockpit's panels off, as I76_FREECAM does (a skipped intro hands the view back to the cockpit)
			_car?.SetCockpit(false);
			if (!_cam.Current) _cam.MakeCurrent();
		}
	}

	private System.Numerics.Vector3 CameraGame() => _origin + Coords.ToGame(ActiveCamera.GlobalPosition);
	private Camera3D ActiveCamera => _scriptCam is { Current: true } s ? s : _car?.CockpitCamera is { Current: true } k ? k : _preset is { Current: true } pc ? pc : _tv is { Current: true } tc ? tc : _chase is { } c && c.Current ? c : _cam;

	/// <summary>
	/// How far I76_AUDIO_REC's recording has got (seconds), or null with none: the movie player logs it at its first frame and its
	/// end, so the recording's silent gaps can be put on the movie's own time.
	/// </summary>
	public static double? AudioRecSeconds() => PausedClock._recRun is var (cap, file)
		? (file.GetPosition() / 4 / (System.Environment.GetEnvironmentVariable("I76_AUDIO_REC_STEREO") == "1" ? 2UL : 1UL) + (ulong)cap.GetFramesAvailable()) / (double)AudioServer.GetMixRate()
		: null;

	/// <summary>
	/// Runs while the tree is paused (the escape menu): the capture hooks keep
	/// counting frames, and I76_GAME_KEYS="escape@40;down@44;enter@48" presses
	/// keys at this node's own frame numbers, for captures of the menus.
	/// </summary>
	private sealed partial class PausedClock : Node
	{
		public required Main Owner { get; init; }
		// counted across scenes: after a replay the key script carries on rather than starting over
		private static int _n;
		// KEY@frame, or KEY@from-to to hold it; KEY may carry modifiers: ctrl+q, alt+x, ctrl+alt+x, shift+f1
		private readonly List<(int Frame, int Until, Key Key, int Mods)> _keys = (System.Environment.GetEnvironmentVariable("I76_GAME_KEYS") ?? "")
			.Split([';', '|'], System.StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('@'))
			.Where(p => p.Length == 2 && ParseKey(p[0]) is not null)
			.Select(p => (p[1].Split('-') is [var a, var b] ? (int.Parse(a), int.Parse(b)) : (int.Parse(p[1]), int.Parse(p[1])), ParseKey(p[0])!.Value))
			.Select(x => (x.Item1.Item1, x.Item1.Item2, x.Value.Key, x.Value.Mods)).ToList();

		// I76_MOUSE="frame@dx,dy;..." moves the mouse by that much at those frames (a capture of the Mouse Camera)
		private readonly List<(int Frame, float Dx, float Dy)> _mouse = (System.Environment.GetEnvironmentVariable("I76_MOUSE") ?? "")
			.Split(';', System.StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('@', ',')).Where(p => p.Length == 3 && !p[1].StartsWith('c'))
			.Select(p => (int.Parse(p[0]), float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture), float.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture))).ToList();

		// I76_MOUSE also takes "frame@wN": N wheel notches at that frame (positive up, nearer), the external view on screen's zoom
		private readonly List<(int Frame, int Notches)> _wheel = (System.Environment.GetEnvironmentVariable("I76_MOUSE") ?? "")
			.Split(';', System.StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('@')).Where(p => p.Length == 2 && p[1].StartsWith('w') && int.TryParse(p[1][1..], out _))
			.Select(p => (int.Parse(p[0]), int.Parse(p[1][1..]))).ToList();

		// I76_MOUSE also takes "frame@cX,Y": a left click at window pixel (X, Y), pressed that frame and released the next (the Developer panel's buttons)
		private readonly List<(int Frame, Vector2 At)> _clicks = (System.Environment.GetEnvironmentVariable("I76_MOUSE") ?? "")
			.Split(';', System.StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('@')).Where(p => p.Length == 2 && p[1].StartsWith('c') && p[1][1..].Split(',').Length == 2)
			.Select(p => (int.Parse(p[0]), p[1][1..].Split(',').Select(t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray()))
			.Select(x => (x.Item1, new Vector2(x.Item2[0], x.Item2[1]))).ToList();

		// I76_GAME_SHOTS="PATH@frame;...": the window saved at those frames of this clock (several menu pads in one run)
		private readonly List<(int Frame, string Path)> _shots = (System.Environment.GetEnvironmentVariable("I76_GAME_SHOTS") ?? "")
			.Split([';', '|'], System.StringSplitOptions.RemoveEmptyEntries).Select(e => (At: e.LastIndexOf('@'), Text: e))
			.Where(x => x.At > 0 && int.TryParse(x.Text[(x.At + 1)..], out _)).Select(x => (int.Parse(x.Text[(x.At + 1)..]), x.Text[..x.At])).ToList();

		private static (Key Key, int Mods)? ParseKey(string text)
		{
			var terms = text.Split('+');
			int mods = 0;
			foreach (var t in terms[..^1]) mods |= t.ToLowerInvariant() switch { "ctrl" or "control" => 1, "alt" => 2, "shift" => 4, _ => 8 };
			return mods < 8 && System.Enum.TryParse<Key>(terms[^1], true, out var k) ? (k, mods) : null;
		}

		private static void Post(Key k, int mods, bool pressed) =>
			// a scripted modifier held (shift@40-90) is in the flags of the keys pressed under it, as a real one is
			Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, KeyLabel = k, Pressed = pressed, CtrlPressed = (mods & 1) != 0 || Input.IsKeyPressed(Key.Ctrl),
				AltPressed = (mods & 2) != 0 || Input.IsKeyPressed(Key.Alt), ShiftPressed = (mods & 4) != 0 || Input.IsKeyPressed(Key.Shift) });

		public override void _Ready()
		{
			ProcessMode = ProcessModeEnum.Always;
			// I76_AUDIO_REC=file.f32: the Master bus's left channel as little-endian float32 (44100 Hz), for checking a sound for clicks;
			// I76_AUDIO_REC_STEREO=1 writes left and right interleaved (for checking a sound's panning)
			_rec = _recRun ??= StartAudioRec();
		}

		/// <summary>The capture and its file, made once a run (Main._Ready makes it as the run starts; a scene reload takes it on), 4 s of buffer.</summary>
		internal static (AudioEffectCapture Cap, Godot.FileAccess File)? StartAudioRec()
		{
			if (_recRun is not null || System.Environment.GetEnvironmentVariable("I76_AUDIO_REC") is not { Length: > 0 } path) return _recRun;
			var cap = new AudioEffectCapture { BufferLength = 4f };
			AudioServer.AddBusEffect(0, cap);
			_recRun = (cap, Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Write));
			RenderingServer.FramePostDraw += DrainAudioRec;
			return _recRun;
		}

		private (AudioEffectCapture Cap, Godot.FileAccess File)? _rec;
		internal static (AudioEffectCapture Cap, Godot.FileAccess File)? _recRun, _recPre;

		private void Record() => DrainAudioRec();

		/// <summary>The capture's frames so far into its file (each drawn frame too, from the run's start: RenderingServer.FramePostDraw).</summary>
		internal static void DrainAudioRec()
		{
			// I76_AUDIO_REC_PRE=file.f32: the same taken ahead of Master's limiter (first on the bus, once the limiter is there), so a
			// recording beside I76_AUDIO_REC's shows what the limiter took off (the two start a mix block or so apart: align them)
			if (_recPre is null && System.Environment.GetEnvironmentVariable("I76_AUDIO_REC_PRE") is { Length: > 0 } prePath
				&& Enumerable.Range(0, AudioServer.GetBusEffectCount(0)).Any(e => AudioServer.GetBusEffect(0, e) is AudioEffectHardLimiter))
			{
				var pre = new AudioEffectCapture { BufferLength = 1f };
				AudioServer.AddBusEffect(0, pre, 0);
				_recPre = (pre, Godot.FileAccess.Open(prePath, Godot.FileAccess.ModeFlags.Write));
			}
			bool stereo = System.Environment.GetEnvironmentVariable("I76_AUDIO_REC_STEREO") == "1";
			Drain(_recRun, stereo);
			Drain(_recPre, stereo);
		}

		private static void Drain((AudioEffectCapture Cap, Godot.FileAccess File)? r, bool stereo)
		{
			if (r is not var (cap, file)) return;
			foreach (var f in cap.GetBuffer(cap.GetFramesAvailable())) { file.StoreFloat(f.X); if (stereo) file.StoreFloat(f.Y); }
			file.Flush();
		}

		// while the tree is paused only these run: Alt+Enter, and Pause to start the game again (Esc, M and N do nothing then)
		public override void _Input(InputEvent e)
		{
			if (GetTree().Paused && e is InputEventKey { Pressed: true, AltPressed: true, Keycode: Key.Enter or Key.KpEnter } ak)
			{
				if (!ak.Echo) ToggleFullscreen();
				GetViewport().SetInputAsHandled();
			}
		}

		public override void _UnhandledInput(InputEvent e)
		{
			if (Owner._gamePaused && Owner._menu is null && Owner._picture is null && e is InputEventKey k && GameKeys.CommandOf(k) == GameKey.PauseGame)
			{
				Owner.TogglePause();
				// handled: Main, a parent, gets the unhandled event after this node and would pause again now that it runs
				GetViewport().SetInputAsHandled();
			}
		}

		public override void _Process(double delta)
		{
			using var __fs = I76.Game.Boot.FrameSections.Time(I76.Game.Boot.FrameSections.Sec.Recorders);
			_n++;
			Record();
			Owner.UpdateMouseCapture();
			foreach (var (f, dx, dy) in _mouse.Where(e => e.Frame == _n)) Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(dx, dy) });
			foreach (var (f, at) in _clicks.Where(e => e.Frame == _n || e.Frame == _n - 1))
			{
				bool down = f == _n;
				if (down) Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
				Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at, ButtonMask = down ? MouseButtonMask.Left : 0 });
			}
			foreach (var (f, n) in _wheel.Where(e => e.Frame == _n))
				for (int i = 0; i < Math.Abs(n); i++) Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = n > 0 ? MouseButton.WheelUp : MouseButton.WheelDown, Pressed = true, Factor = 1 });
			// each key is down for one frame, so held-key checks see it too
			foreach (var (f, u, k, m) in _keys.Where(e => e.Until == _n - 1)) Post(k, m, false);
			foreach (var (f, u, k, m) in _keys.Where(e => e.Frame == _n)) Post(k, m, true);
			// ({L} in a path: the run's mission load, so a roguetrip's jobs keep their own pictures)
			foreach (var (f, p0) in _shots.Where(e => e.Frame == _n)) { var path = p0.Replace("{L}", _missionLoads.ToString(System.Globalization.CultureInfo.InvariantCulture)); GetViewport().GetTexture().GetImage().SavePng(path); GD.Print($"game shot {path} at frame {_n}"); }
			if (!GetTree().Paused || (Owner._menu is null && Owner._picture is null && Owner._dev is null)) return;
			var o = Owner._opt;
			if (o.Screenshot is not null && ++Owner._frames == System.Math.Max(o.QuitAfter, 10) - 2) GetViewport().GetTexture().GetImage().SavePng(o.Screenshot);
			if (o.QuitAfter > 0 && Owner._frames >= o.QuitAfter) GetTree().Quit();
		}
	}

	/// <summary>The frame clock the animated textures step by (the rotors' blades, the default texture animation tick).</summary>
	private double _animClock;

	/// <summary>This scene shows only the game chooser (and an extraction started from it).</summary>
	private bool _chooser;

	private void ShowChooser()
	{
		GetNodeOrNull("Installer")?.QueueFree();
		AddChild(new GameChooser
		{
			Name = "Chooser", Games = _opt.Games.ToList(),
			OnChosen = g =>
			{
				GetNodeOrNull("Chooser")?.QueueFree();
				if (g.InstallDir is { } dir) { LaunchOptions.Extracted = dir; GetTree().ReloadCurrentScene(); return; }
				AddChild(new InstallerScreen { Name = "Installer", AutoInstaller = g.InstallerPath, OnInstalled = _ => GetTree().ReloadCurrentScene(), OnBack = ShowChooser });
			},
		});
	}

	/// <summary>This scene shows only the --from-installer extraction (the game follows on a scene reload).</summary>
	private bool _installerOnly;

	public override void _Process(double delta)
	{
		using var __fs = I76.Game.Boot.FrameSections.Time(I76.Game.Boot.FrameSections.Sec.Main);
		if (_opt.ExportTextures is not null) return;   // --export-textures: nothing was built, the tree is quitting
		FrameLimiter.Pace();
		I76.Game.World.TerrainShade.Poll(delta);   // the baked terrain shadows into their textures when the worker is done, eased in
		// the terrain's shadow casters, which Terrain Shadows' NoCast hand-over (a hook's) takes out while its bake shows
		if (I76.Game.World.TerrainShade.Mode == I76.Game.World.TerrainShade.Combine.NoCast && _builder?.Terrain is { } tcs && _sun is not null)
		{
			float casters = I76.Game.World.TerrainShade.TerrainCasts ? ShadowReach.CasterReach(_sun.DirectionalShadowMaxDistance) : 0f;
			if (tcs.CasterReach != casters) tcs.CasterReach = casters;
		}
		StartErrors.Frame(GetTree());   // the start's engine errors, counted to a few seconds into the mission
		RemixOpening();
		UpdateMouseCapture();
		// [port] wreck_solid follows the look in use and the key as they are now (F12, the Developer panel), between ticks
		if (_sim?.Combat is { } wc) I76.Game.Sim.OriginalBehavior.ApplyWrecks(wc, _mode1997);
		// the window's shape, for Field of View's Monitor and degree choices (the 3D view is scaled uniformly, so its shape is the window's)
		if (GetViewport().GetVisibleRect().Size is { X: > 0, Y: > 0 } vs) I76.Sim.Views.ViewFov.Aspect = vs.X / vs.Y;
		I76.Formats.Input.CockpitReach.ViewHeight = I76.Sim.Views.ViewFov.Main;   // the free head's reach below (#165)
		if (_sim?.World.Player is { } ptp && OS.GetEnvironment("I76_PLAYTEST_LOG") is { Length: > 0 } && ++_ptFrames % 20 == 0)
			GD.Print($"playtest car: frame {_ptFrames} at {ptp.Pos.X:0.0}, {ptp.Pos.Z:0.0} speed {ptp.Vel.Length():0.0}");
		if (_installerOnly || _opt.Install is null)
		{
			// the installer screens: --from-installer's capture goes to OUT_installer.png and its --quit-after counts from
			// the game's start (a scene reload away); the no-install screen's are the usual ones
			if (_chooser && GameChooser.Loading) return;
			if (_opt.Screenshot is not null && ++_frames == System.Math.Max(_opt.QuitAfter, 10) - 2)
				GetViewport().GetTexture().GetImage().SavePng(_installerOnly && !_chooser ? _opt.Screenshot.Replace(".png", "_installer.png") : _opt.Screenshot);
			if ((!_installerOnly || _chooser) && !InstallerScreen.Busy && _opt.QuitAfter > 0 && _frames >= _opt.QuitAfter) GetTree().Quit();
			return;
		}
		if (_loading) return;
		// the textures with an upscale take their pictures as kept ones, two a frame, ahead of the first F12 (TextureFactory.KeepAhead)
		if (_keepAhead && _loaded && _frames > 60) _keepAhead = _builder?.Textures?.KeepAhead(2) == true;
		if (!_switchFrameLogged) { _switchFrameLogged = true; I76.Game.Editor.SwitchTimer.Mark(I76.Game.Editor.EditorSession.Playtest ? "playtest: first interactive frame" : "editor: first interactive frame", true); }
		// I76_PLAYTEST_RETURN=N (capture): F5 is pressed N frames after a playtest opened
		if (I76.Game.Editor.EditorSession.Playtest && _sim is not null && _debugReturn > 0 && ++_playFrames == _debugReturn) Input.ParseInputEvent(new InputEventKey { Keycode = Key.F5, PhysicalKeycode = Key.F5, Pressed = true });
		// --skip-cutscenes: Esc's skip, once per script tick while the script asks for it
		if (_opt.SkipCutscenes && _net is null && _sim is not null && !_ended && SkipPolled && _sim.Script!.Host.FsmTick != _skippedTick)
		{
			_skippedTick = _sim.Script.Host.FsmTick;
			_sim.SkipLatch = true;
		}
		PumpModernBuild();
		PumpRingBuild();
		if (!_horizonEyeSet) SetHorizonEye();
		_animClock += delta;
		_builder?.Materials?.Animate(_animClock);
		if (_inMenu)
		{
			if (I76.Game.Shell.Shell.ScriptWaiting) return;
			if (_opt.Screenshot is not null && System.Environment.GetEnvironmentVariable("I76_SHOT_SERIES") is { } ser && _frames + 1 > System.Math.Max(_opt.QuitAfter, 10) - 2 - int.Parse(ser))
				SaveSeriesFrame(_opt.Screenshot.Replace(".png", $"_{_frames + 1}.png"));
			if (_opt.Screenshot is not null && ++_frames == System.Math.Max(_opt.QuitAfter, 10) - 2) GetViewport().GetTexture().GetImage().SavePng(_opt.Screenshot);
			if (_opt.QuitAfter > 0 && _frames >= _opt.QuitAfter) GetTree().Quit();
			return;
		}
		// Draw Distance: Original clips where the original did (the world camera rebuild's 600), in either look (not the map editor's view)
		ActiveCamera.Far = I76.Formats.Imaging.DrawDistance.CameraFar(DrawDistanceNow);
		UpdateSkyScroll((float)delta);
		UpdateSoftwareBand();   // MainSoftware.cs
		UpdateClouds(delta);   // MainClouds.cs
		if (_pit?.Binoculars == true && ActiveCamera == _car?.CockpitCamera) ActiveCamera.Far = System.Math.Min(ActiveCamera.Far * 8, 100000f);   // Far = zoom * far, zoom 8
		bool free = ActiveCamera == _cam;   // the fly camera (--cam): the origin follows it, not the car, or a far view loses depth precision
		if (_car is not null && !free && _car.Position.Length() > RebaseDistance)
		{
			// keep the origin near the car; everything in Main space shifts with it
			var shift = Coords.ToGodot(_car.GamePosition - _origin);
			Rebase(_car.GamePosition);
			_cam.Position -= shift;
			if (_chase is not null) _chase.Position -= shift;
			_sim?.PlaceCars();   // the sim placed them against the old origin earlier this frame: the camera follows the car, the ground would be a rebase away
		}
		else if ((_car is null || free) && _editor is null && _cam.Position.Length() > RebaseDistance)
		{
			var g = CameraGame();
			Rebase(g);
			_cam.Position = Vector3.Zero;
		}
		UpdateScriptCamera();
		// capture hook: I76_FREECAM=x,y,z,yaw,pitch[,fov] (game units, degrees; fov vertical) holds the fly camera there while a mission
		// runs (--drive), so that cars elsewhere on the map are seen with the camera, not the player, deciding which are near
		if (_sim is not null && _scriptCam is not { Current: true } && System.Environment.GetEnvironmentVariable("I76_FREECAM") is { } fc
			&& fc.Split(',').Select(t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray() is { Length: 5 or 6 } fa)
		{
			if (fa.Length == 6) _cam.Fov = fa[5];
			_car?.SetCockpit(false);
			if (!_cam.Current) _cam.MakeCurrent();
			// I76_FREECAM_VEL=vx,vy,vz[,yaw] (game units, degrees a second) moves and turns it on the mission's clock: a capture of the camera travelling
			var held = new System.Numerics.Vector3(fa[0], fa[1], fa[2]);
			float yaw = fa[3];
			if (System.Environment.GetEnvironmentVariable("I76_FREECAM_VEL") is { } fv && fv.Split(',').Select(t => float.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray() is { Length: 3 or 4 } va)
			{
				float secs = I76.Game.Sim.SimClock.Now * I76.Game.Sim.SimClock.Tick;
				held += new System.Numerics.Vector3(va[0], va[1], va[2]) * secs;
				if (va.Length == 4) yaw += va[3] * secs;
			}
			Rebase(held);
			_cam.Position = Vector3.Zero;
			_cam.SetYawPitch(yaw, fa[4]);
		}
		LeaveDeadCockpit();
		if (PlayerDead && _net is null && (FrameProfiler.Enabled || FrameSections.On)) FrameProfiler.PlayerDied();
		if (_car is not null) _car.HoodView = _preset is { Current: true, Mode: PresetCamera.View.Orbit };   // F6 does not draw the player's car
		TrackLatestRound();
		CheckpointFrame();
		// test hook: I76_CHECKPOINT_RETRY=frame chooses "Retry from Checkpoint" at that frame (once: not again in the retry)
		if (!_resumed && int.TryParse(System.Environment.GetEnvironmentVariable("I76_CHECKPOINT_RETRY"), out int retryAt) && _frames == retryAt && CanRetry && _menu is null)
		{
			RetryCheckpoint();
			return;
		}
		if (_frames == 0) _missionLoads++;
		// test hook: I76_ABORT_AT=frame:load chooses Abort Mission (back to the menu) at that frame of that mission load (1 the first)
		if (System.Environment.GetEnvironmentVariable("I76_ABORT_AT") is { } abortAt && abortAt.Split(':') is [var af, var al]
			&& int.TryParse(af, out int abortFrame) && int.TryParse(al, out int abortLoad) && _frames == abortFrame && _missionLoads == abortLoad && !_ended && _menu is null)
		{
			GD.Print($"abort: load {_missionLoads}, frame {_frames}");
			MenuClosed(MenuOutcome.Abort);
			return;
		}
		// test hook: I76_ERROR_TEST=Ns: at N s of mission time one harmless engine error (a node asked for by a name that is not there),
		// its frame's time logged with the frames before and after it: what one engine error costs a frame in play (docs/dev-hooks.md)
		if (_errorTestAt is null && System.Environment.GetEnvironmentVariable("I76_ERROR_TEST") is { Length: > 1 } et && et.EndsWith('s')
			&& double.TryParse(et[..^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double etS))
			_errorTestAt = etS;
		if (_errorTestAt is { } etAt && _sim?.Session.World is { } etWorld)
		{
			long nowT = System.Diagnostics.Stopwatch.GetTimestamp();
			if (_errorTestFrame >= 0 && _errorTestFrame < 8) RunLog.Print($"error test: frame {_errorTestFrame} after the error {(nowT - _errorTestLast) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms");
			if (_errorTestFrame >= 0) _errorTestFrame++;
			if (_errorTestFrame < 0 && etWorld.Time >= etAt)
			{
				long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
				_ = GetNode("__i76_error_test__");   // (an engine error: "Node not found", the node's call returns null)
				RunLog.Print($"error test: one engine error raised at {etWorld.Time:0.0} s, {(System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.00} ms in the call");
				_errorTestFrame = 0;
			}
			_errorTestLast = nowT;
		}
		// test hook: I76_REPLAY_AT=frame chooses Replay Mission from the menu at that frame (every load: a run of restarts)
		if (int.TryParse(System.Environment.GetEnvironmentVariable("I76_REPLAY_AT"), out int replayAt) && _frames == replayAt && !_ended && _menu is null)
		{
			GD.Print($"replay: {I76.Game.Editor.SwitchTimer.Memory()}");
			if (System.Environment.GetEnvironmentVariable("I76_REPLAY_ORPHANS") == "1") PrintOrphanNodes();   // each with its name and class (debug builds)
			MenuClosed(MenuOutcome.Replay);
			return;
		}
		if (_spawnStops.Count > 0 && _sim?.Session is { } stopSess && stopSess.World.Player is { } sp && stopSess.World.Time >= _spawnStops.Peek().At)
		{
			var (stopAt, stop) = _spawnStops.Dequeue();
			PlacePlayer(sp, stopSess.World.Ground, stop);
			if (System.Environment.GetEnvironmentVariable("I76_LIGHTS_OFF") == "1") sp.Flags &= ~I76.Sim.Vehicles.VehicleFlags.Lights;
			GD.Print($"spawn stop at {stopAt} s: {stop[0]}, {stop[1]}");
		}
		for (int st = SpawnAiStages.Length - 1; st >= 0; st--)
			if (_sim?.Session is { } sess && sess.Ticks >= SpawnAiStages[st].From && (!_spawnAiDone[st] || sess.Ticks <= SpawnAiStages[st].Until)) { _spawnAiDone[st] = true; ApplySpawnAi(SpawnAiStages[st].Places); break; }
		ShotSeqFrame();   // capture hook: I76_SHOT_SEQ (MainMood.cs)
		if (_frames >= 4) ApplyCapCam();
		_frames++;
		if (_net is not null && _launch is null or { Kind: I76.Game.Shell.GameKind.Multiplayer } && !_ended) { NetWatch(); NetReconfigureAnswers(); }
		// the game ended (back to the shell, the next round): ReloadCurrentScene took this scene out of the tree at once
		if (!IsInsideTree()) return;
		if (_net?.Server is not null) { NetHurt(); RoguetripWreck(); }
		// a melee ends by itself (state 1) five seconds after the player is destroyed
		if (_script?.Melee is { Over: true }) EndMission(true);
		// the script's end: a win goes on (the outro, the shell); a failure, or a win with cheats, gets the end menu
		else if (_script?.Result is { } result && !_ended && !_endMenuShown && _menu is null)
		{
			// a network game runs on under the map or the notepad: the end comes over them, so they go
			if (_net is not null && _picture is not null) { _picture.QueueFree(); _picture = null; }
			// a co-op game that goes on after its mission (the fork's, MainNetCoop.cs): no way back to the menus, the next mission follows
			if (NetCoopEnded(result)) _endMenuShown = true;
			else if (result && !I76.Game.Shell.CheatMarker.Set) EndMission(true);
			// a roguetrip's job failed: no end menu (no Replay: a job is played once), straight to its debrief page in the shell
			else if (!result && _launch is { Roguetrip: true }) { _endMenuShown = true; EndMission(false); }
			else
			{
				if (result) GD.Print("mission won with the cheats marker set: the cheater's end menu");
				_endMenuShown = true;
				int m = _script.Host.End?.FailMessage ?? -1;
				OpenMenu((result ? null : _objectives is { } t && m >= 0 && m < t.Failures.Count ? t.Failures[m] : null, result));
			}
		}
		// test hook: I76_SCRIPT_MOVIE=name.smk@frame asks for that movie as the script's playMovie does (T05 and T06 play one part way)
		if (_script is not null && System.Environment.GetEnvironmentVariable("I76_SCRIPT_MOVIE") is { } sm && sm.Split('@') is [var smName, var smAt]
			&& int.TryParse(smAt, out int smFrame) && _frames == smFrame)
			_script.Host.PlayMovie(smName);
		// test hook: I76_END_MISSION=win@frame (or fail@frame, or fail:K@frame on failure line K) ends the mission as the script would
		// (at "Ns": once the mission has run N seconds of its own time, whatever the frames its load took)
		// (a comma list ends each mission load in turn: "win@20s,fail:3@20s,fail@20s" wins the first, fails the second on line 3...)
		if ((_launch is not null || _script is not null) && System.Environment.GetEnvironmentVariable("I76_END_MISSION") is { } endAll
			&& endAll.Split(',') is { Length: > 0 } ends && ends[System.Math.Clamp(_missionLoads - 1, 0, ends.Length - 1)] is var end && end.Split('@') is [var how, var at]
			&& (int.TryParse(at, out int endFrame) && _frames == endFrame
				|| at.EndsWith('s') && double.TryParse(at[..^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double endS)
					&& !_endedByHook && _sim?.Session.World is { } endWorld && endWorld.Time >= endS && (_endedByHook = true)))
		{
			// through the script's own end where there is one (a failure with its first message), so the end menu comes up as it would;
			// a network co-op mission's is the listen server's script (a client's comes as the server's end)
			int failLine = how.StartsWith("fail:", System.StringComparison.Ordinal) && int.TryParse(how[5..], out int fk) && fk > 0 ? fk - 1 : 0;
			if (NetCoop) _net!.Server?.Invoke(h => h.Setup.Script!.Host.EndMission(how == "win", 0, how == "win" ? -2 : failLine));
			else if (_script is { Melee: null } es) es.Host.EndMission(how == "win", 0, how == "win" ? -2 : failLine);
			else EndMission(how == "win");
		}
		// test hook: I76_NET_TEST holds the capture's frame count through a network game (MainNet.cs)
		if (_net is not null && NetTest is not null) { NetTestFrame(); return; }
		// capture hooks: I76_QUIT_TICK=N quits at that sim tick; I76_SHOT_TICKS=from-to saves every frame drawn while the sim tick is
		// in [from, to] (OUT_0000.png on, or down I76_SHOT_PIPE), then quits: a clip of an event at a known tick, at the --fixed-fps rate
		if (int.TryParse(System.Environment.GetEnvironmentVariable("I76_QUIT_TICK"), out int qt) && _sim is { } sq && sq.Ticks >= qt) { GetTree().Quit(); return; }
		if (_opt.Screenshot is not null && System.Environment.GetEnvironmentVariable("I76_SHOT_TICKS") is { } stw && stw.Split('-') is [var stA, var stB]
			&& _sim is { } sdt && sdt.Ticks >= int.Parse(stA))
		{
			if (sdt.Ticks > int.Parse(stB)) { GetTree().Quit(); return; }
			SaveSeriesFrame(_opt.Screenshot.Replace(".png", $"_{_tickShots++:0000}.png"));
		}
		// capture hook: I76_SHOT_EVERY=N saves every Nth frame as OUT_<frame>.png (frames as the sim counts them: ticks)
		if (_opt.Screenshot is not null && int.TryParse(System.Environment.GetEnvironmentVariable("I76_SHOT_EVERY"), out int every) && every > 0
			&& _sim is { } sd && sd.Ticks != _lastShotTick && sd.Ticks % every == 0)
		{
			_lastShotTick = sd.Ticks;
			GetViewport().GetTexture().GetImage().SavePng(_opt.Screenshot.Replace(".png", $"_t{sd.Ticks:00000}.png"));
		}
		if (_opt.Screenshot is not null && System.Environment.GetEnvironmentVariable("I76_SHOT_SERIES") is { } series && _frames > System.Math.Max(_opt.QuitAfter, 10) - 2 - int.Parse(series))
			SaveSeriesFrame(_opt.Screenshot.Replace(".png", $"_{_frames}.png"));
		if (_opt.Screenshot is not null && _frames == System.Math.Max(_opt.QuitAfter, 10) - 2)
		{
			var img = GetViewport().GetTexture().GetImage();
			img.SavePng(_opt.Screenshot);
			GD.Print($"screenshot: {_opt.Screenshot}");
			// which sizes of a pack were drawn: a capture's check that the chosen size loads
			var served = Enumerable.Range(1, 16).Where(n => I76.Game.Assets.TextureFactory.ServedAt(n) > 0).Select(n => $"{n}x {I76.Game.Assets.TextureFactory.ServedAt(n)}");
			GD.Print($"HD textures served: {(served.Any() ? string.Join(", ", served) : "none")}");
		}
		if (_opt.QuitAfter > 0 && _frames >= _opt.QuitAfter) GetTree().Quit();
	}
}
