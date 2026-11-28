using Godot;
using I76.Formats.Input;
using I76.Formats.Shell;

namespace I76.Game.Shell;

/// <summary>
/// One of the Joe's Fish Shack notepad overlays: a full 640x480 picture with its own palette, an item
/// table of text rows (font 0x46, ink 1 drawn as palette 200), hit-tested
/// x &lt;= mx &lt; x + w on press, the whole table redrawn after any click
/// and no hover feedback. Esc goes back to the Options Menu.
/// </summary>
public abstract class OverlayScreen : ShellScreen
{
    protected abstract int Record { get; }
    public override bool EscapeOpensOptions => false;
    protected ShellFont Label = null!, Small = null!;
    protected readonly List<Item> Items = [];

    /// <summary>A row: text at (x, y) in a font, its rectangle from the text unless given, and what a click does.</summary>
    protected sealed class Item
    {
        public int X, Y, W = -1, H = -1;
        public Func<string> Text = () => "";
        public ShellFont? Font;
        public Action? Click;
        /// <summary>A scroll arrow: held, it clicks again (HoldRepeat).</summary>
        public bool Repeats;
        /// <summary>Scrolled out of view: not drawn, not hit, not focusable.</summary>
        public bool Hidden;
        /// <summary>The right edge a text may reach (the value column before the scroll bar): a longer one moves left to end there.</summary>
        public int Right = -1;
        /// <summary>The row's tooltip (MenuTooltip), over its zone: x from TipX0 to TipX1 (the item's own when -1), TipDy below the item's y, TipH high (the item's when -1).</summary>
        public Func<string?>? Tip;
        public int TipX0 = -1, TipX1 = -1, TipDy, TipH = -1;
        public Rect2I TipZone
        {
            get
            {
                int x0 = TipX0 >= 0 ? TipX0 : X, x1 = TipX1 >= 0 ? TipX1 : X + Math.Max(W, 1);
                return new Rect2I(x0, Y + TipDy, x1 - x0, TipH > 0 ? TipH : Math.Max(H, 1));
            }
        }
        public bool Hit(Vector2I m) => Click is not null && !Hidden && X <= m.X && m.X < X + W && Y <= m.Y && m.Y < Y + H;
    }

    protected Item Add(int x, int y, Func<string> text, Action? click, ShellFont? font = null, int w = -1, int h = -1)
    {
        var it = new Item { X = x, Y = y, Text = text, Click = click, Font = font, W = w, H = h };
        Items.Add(it);
        return it;
    }

    private readonly I76.Formats.Input.HoldRepeat _hold = new();

    protected Item Add(int x, int y, string text, Action? click, ShellFont? font = null) => Add(x, y, () => text, click, font);

    /// <summary>A tooltip on an item, over its zone (see <see cref="Item.Tip"/>).</summary>
    protected Item Tip(Item it, Func<string?> text, int x0 = -1, int x1 = -1, int dy = 0, int h = -1)
    {
        (it.Tip, it.TipX0, it.TipX1, it.TipDy, it.TipH) = (text, x0, x1, dy, h);
        return it;
    }

    /// <summary>A tooltip by the row's label (<see cref="MenuTips"/>) over a sheet's ruled line, x 200 to 462.</summary>
    protected Item TipLine(Item it, string label, int dy = -2) => Tip(it, () => MenuTips.Of(label), 200, 462, dy, 23);

    public override (string Text, Rect2I Zone)? TipAt(Vector2I m)
    {
        foreach (var it in Items)
        {
            if (it.Tip is null || it.Hidden) continue;
            var z = it.TipZone;
            if (z.HasPoint(m) && it.Tip() is { Length: > 0 } t) return (t, z);
        }
        return null;
    }

    public override void Enter()
    {
        Label = Shell.Db.Font(0x46);
        Small = Shell.Db.Font(0x47);
        // no black frame between the screens: the sheet and its text come up together, a flash of black is a flicker
        Frame.LoadBackground(Shell.Db, Record, black: false);
        Build();
        Redraw();
    }

    protected abstract void Build();

    /// <summary>The background back, every row drawn again.</summary>
    protected virtual void Redraw()
    {
        Frame.RestoreAll();
        foreach (var it in Items)
        {
            if (it.Hidden) continue;
            var f = it.Font ?? Label;
            var s = it.Text();
            if (it.W < 0) it.W = Math.Max(1, f.Measure(s.TrimStart('~')));
            if (it.H < 0) it.H = f.Height;
            int x = it.Right > 0 ? Math.Min(it.X, it.Right - f.Measure(s.TrimStart('~'))) : it.X;
            Frame.Text(f, x, it.Y, s, ShellFrame.OverlayInk);
        }
        DrawExtra();
    }

    protected virtual void DrawExtra() { }

    public override IReadOnlyList<PadRegion> PadRegions =>
        [.. Items.Where(i => i.Click is not null && i.W > 0 && !i.Hidden).Select(i => PadRegion.Of(i.X, i.Y, i.W, i.H))];

    public override void Tick()
    {
        if (Shell.Keys.Contains(Key.Escape)) { Escape(); return; }
        if (Shell.Wheel != 0 && Wheeled(Shell.WheelRows)) Redraw();
        int held = _hold.Id;
        if (_hold.Update(Shell.MouseHeld, Items.FindIndex(i => i.Repeats && i.Hit(Shell.Mouse)), Shell.Delta) is var reps and > 0)
        {
            for (int r = 0; r < reps; r++) Items[held].Click!();
            Redraw();
        }
        if (!Shell.Clicked) return;
        var m = Shell.Mouse;
        var hit = Items.FirstOrDefault(i => i.Hit(m));
        if (hit is null) { ClickElsewhere(m); return; }
        if (hit.Repeats) _hold.Begin(Items.IndexOf(hit));
        hit.Click!();
        if (Shell.Current == this) Redraw();
    }

    protected virtual void ClickElsewhere(Vector2I m) { }

    /// <summary>The mouse wheel turned (rows to scroll, positive down): true when the screen needs drawing again.</summary>
    protected virtual bool Wheeled(int rows) => false;

    protected virtual void Escape() => Shell.Overlay(new OptionsScreen());

    protected string Check(bool on) => on ? "x" : "";
}

/// <summary>Options Menu, overlay 0: record 6, three item tables by where it was opened.</summary>
public sealed class OptionsScreen : OverlayScreen
{
    protected override int Record => 6;

    public override void Enter()
    {
        Shell.ReloadSettings();                // I76PLYR.DEF is read again, so Esc out of an edit screen discards its changes
        Shell.StopVoice();                     // The salvage intro (0x49) and garage (0x4e) voices end
        base.Enter();
        Shell.Sound(72);       // once on entry
    }

    protected override void Build()
    {
        bool inTrip = Shell.InTrip, fromMain = Shell.Underneath is MainMenuScreen;
        if (Shell.Install.IsNitro)
        {
            // Nitro's one table: Play Options wherever it is opened, no bookmarks, no trip
            Entry(119, "Play Options", () => Shell.Overlay(new PlayOptionsScreen()));
            Entry(142, "Graphic Detail", () => Shell.Overlay(new GraphicsScreen()));
            Entry(165, "Audio Control", () => Shell.Overlay(new AudioScreen()));
            Entry(211, "Controls", () => Shell.Overlay(new ControlsMenuScreen()));
            Entry(280, "Credits", () => Shell.Overlay(new CreditsScreen { FromOptions = true }));
            if (fromMain && I76.Game.Boot.GameChooser.SwitchAvailable) Entry(303, "Switch Game", () => Shell.SwitchGame());
            Entry(326, "Exit Interstate '76", () => Shell.Overlay(new ExitScreen()));
            Add(402, 438, () => "Done", () => Shell.Overlay(null), Small, w: 100);
            return;
        }
        if (inTrip || fromMain) Entry(119, "Play Options", () => Shell.Overlay(new PlayOptionsScreen()));
        Entry(142, "Graphic Detail", () => Shell.Overlay(new GraphicsScreen()));
        Entry(165, "Audio Control", () => Shell.Overlay(new AudioScreen()));
        // the original's Control Configuration, now the port's Controls sheet: force feedback, then Mouse Options and the key map under it
        Entry(211, "Controls", () => Shell.Overlay(new ControlsMenuScreen()));
        Entry(280, "Load Bookmark", () => Shell.Overlay(new LoadBookmarkScreen()));
        if (inTrip) Entry(303, "Save Bookmark", () => Shell.Overlay(new SaveBookmarkScreen()));
        Entry(349, "Credits", () => Shell.Overlay(new CreditsScreen { FromOptions = true }));
        if (fromMain && I76.Game.Boot.GameChooser.SwitchAvailable) Entry(372, "Switch Game", () => Shell.SwitchGame());
        Entry(395, "Exit Interstate '76", () => Shell.Overlay(new ExitScreen()));
        if (inTrip) Entry(418, "Exit Trip", () => { Shell.Overlay(null); Shell.Go(new MainMenuScreen()); });
        Add(402, 438, () => "Done", () => Shell.Overlay(null), Small, w: 100);
    }

    /// <summary>An entry of the menu on its line, with its tooltip.</summary>
    private void Entry(int y, string label, Action open) => Tip(Add(202, y, label, open), () => MenuTips.Of(label), 200, 462, -2, 23);

    protected override void Escape() => Shell.Overlay(null);
}

/// <summary>
/// An overlay whose rows are a scrolling list on the sheet's ruled lines (Play Options: every row, the original's and the port's;
/// Graphic Detail's pages when their rows overflow the sheet): the mouse wheel, Up/Down and Page Up/Down, or the pad past the
/// first or last visible row move the list; a thin bar in the sheet's ink, with an arrow at an end where there is more, marks it.
/// The rest of the sheet (Reset, Done, Cancel, a page's entries) stays put.
/// </summary>
public abstract class ScrollingOverlayScreen : OverlayScreen
{
    protected readonly ScrollRows<Item> List = new();
    /// <summary>The scroll mark's x: a thumb 5 px wide, its track on x + 2.</summary>
    protected abstract int MarkX { get; }

    /// <summary>An item of the scrolling list, in its slot, <paramref name="dy"/> px below its line.</summary>
    protected Item Listed(Item it, int slot, int dy = 0) => List.Add(it, slot, dy);

    protected override void Redraw()
    {
        foreach (var (it, y, shows) in List.Layout()) { it.Y = y; it.Hidden = !shows; }
        PrepareLines();
        base.Redraw();
    }

    /// <summary>The sheet under the visible lines made ready for the rows now on them (before anything is drawn).</summary>
    protected virtual void PrepareLines() { }

    protected override bool Wheeled(int rows) => List.ScrollBy(Math.Sign(rows));

    public override void Tick()
    {
        var k = Shell.Keys;
        int by = List.KeyStep(k.Contains(Key.Up), k.Contains(Key.Down), k.Contains(Key.Pageup), k.Contains(Key.Pagedown));
        bool moved = by != 0 && List.ScrollBy(by);
        base.Tick();
        if (moved && Shell.Current == this) Redraw();
    }

    // a press past the top or bottom visible row scrolls the list a row
    public override IReadOnlyList<PadRegion> PadRegions =>
        [.. Items.Where(i => i.Click is not null && i.W > 0 && !i.Hidden)
            .Select(i => PadRegion.Of(i.X, i.Y, i.W, i.H, List.SlotOf(i) < 0 ? null : d => List.EdgeStep(i, d) is var by && by != 0 && ScrollThenDraw(by)))];

    private bool ScrollThenDraw(int by)
    {
        if (!List.ScrollBy(by)) return false;
        Redraw();
        return true;
    }

    protected override void DrawExtra()
    {
        if (List.Mark() is not { } m) return;
        int x = MarkX;
        Frame.Fill(x + 2, m.Top, 1, m.H, 200);
        Frame.Fill(x, m.ThumbAt, 5, m.Thumb, 200);
        for (int k = 0; k < 4; k++)
        {
            if (m.MoreAbove) Frame.Fill(x + 2 - k, m.Top - 7 + k, 1 + 2 * k, 1, 200);
            if (m.MoreBelow) Frame.Fill(x + 2 - (3 - k), m.Top + m.H + 3 + k, 1 + 2 * (3 - k), 1, 200);
        }
    }
}

/// <summary>Play Options, overlay 4: record 10, the cheat and salvage flags and the difficulty.</summary>
public sealed class PlayOptionsScreen : ScrollingOverlayScreen
{
    protected override int Record => 10;
    // in the value column's right end: the labels run up to the column's rule
    protected override int MarkX => 458;
    private int _savedFlags;
    private bool _savedAutoReverse, _savedModern, _savedCheckpoints, _savedHidden, _savedTurrets, _savedCb, _savedUpdate, _savedCrosshair, _savedEquipTips, _savedBriefing, _savedTurrets1997, _savedSkipIntro, _savedSolidCliffs;
    private string _savedSmartAi = "";
    private int _savedOrdnance;
    private I76.Sim.Missions.MeleeAiSkill _savedMeleeAi;
    private bool _savedSteering, _savedSpliced;
    private int _savedRate, _savedDownloads;
    /// <summary>The original's six check rows and their bits (Nitro's sheet has only Arcade Phys. and Unlim. Wiper Fluid).</summary>
    private static readonly (string Label, int Bit)[] Checks =
    [
        ("Arcade Phys.", 0x01), ("No Salv. Manag.", 0x02), ("Unlim. Ammo", 0x04),
        ("Unlim. Armor", 0x08), ("Unlim. Chas. Rein.", 0x10), ("Unlim. Wiper Fluid", 0x20),
    ];
    private static int NextRate(int hz)
    {
        var o = I76.Sim.Session.SimRate.Offered;
        int i = Array.FindIndex(o, r => r.Label == hz);
        return o[(i + 1) % o.Length].Label;
    }
    private static readonly string[] Levels = ["Wimp", "Champion", "Badass"];
    /// <summary>The list slots that are check rows (the others a value): their line gets the sheet's check box.</summary>
    private readonly HashSet<int> _checks = [];

    /// <summary>
    /// Where the list scrolls: every row, one to a ruled line, over the sheet's lines from the original's first row (139) to its
    /// last (415), thirteen of them, in both games (the sheet's first line, 116, stays blank, as the original left it).
    /// </summary>
    public static (int Top, int Shown) ListLines(bool nitro) => (139, 13);

    public const string Difficulty = "Difficulty Level";

    /// <summary>
    /// The port's rows, in the list's order after the original's (a check row, or a value row stepped by a click): upstream's, then
    /// the play fork's own (Unlim. Ordnance, Melee A.I., Equip. Tooltips, Solid Cliffs, Smart A.I.). Force Feedback, Rumble and Rumble Strength are the Controls
    /// sheet's (<see cref="ControlsMenuScreen"/>), with Wheel Strength, and so are Head Tracking, its sensitivity and the opentrack rows.
    /// </summary>
    public static readonly string[] PortRows =
    [
        "Hidden Wpns & Cars", "Modern Physics", "Simulation Rate", "Checkpoints", "Auto Reverse", "Map Downloads",
        "Unlim. Turrets", "CB Voice", "Check for Updates", "Chase Crosshair", "Load During Briefing", "Turrets", "Keyboard Steering Assist",
        "Unlim. Ordnance", "Melee A.I.", "Equip. Tooltips", SolidCliffsRow, SmartAiRow,
        SkipIntroRow, SplicedVoiceRow,
    ];
    /// <summary>The fork's Spliced Voices row (<see cref="ShellSettings.SplicedVoice"/>): Roguetrip's spoken lines and briefings, off by default.</summary>
    public const string SplicedVoiceRow = "Spliced Voices";
    /// <summary>The fork's Solid Cliffs row (<see cref="ShellSettings.SolidCliffs"/>): Off or On, from the next mission start.</summary>
    public const string SolidCliffsRow = "Solid Cliffs";
    /// <summary>The fork's Smart A.I. row (<see cref="ShellSettings.SmartAiText"/>): Off, On (every behaviour) or Custom (some, the Developer panel's), from the next mission start.</summary>
    public const string SmartAiRow = "Smart A.I.";
    /// <summary>The port's Skip Intro Movies row (<see cref="ShellSettings.SkipIntro"/>), in the front end's and the mission menu's Play Options.</summary>
    public const string SkipIntroRow = "Skip Intro Movies";

    /// <summary>Every row of the list, in order: the original's check rows (Nitro's two), Difficulty, then the port's rows.</summary>
    public static string[] ListRows(bool nitro) =>
        [.. Checks.Where(c => !nitro || (c.Bit & PlayProfile.NitroMask) != 0).Select(c => c.Label), Difficulty, .. PortRows];

    protected override void Build()
    {
        var s = Shell.Settings;
        _savedFlags = s.PlayOptions;
        _savedAutoReverse = s.AutoReverse;
        _savedModern = s.ModernPhysics;
        _savedCheckpoints = s.Checkpoints;
        _savedRate = s.SimRate;
        _savedDownloads = s.MapDownloads;
        _savedHidden = s.HiddenContent;
        _savedTurrets = s.UnlimTurrets;
        _savedCb = s.CbVoice;
        _savedUpdate = s.UpdateCheck;
        _savedCrosshair = s.ChaseCrosshair;
        _savedOrdnance = s.OrdnanceLimit;
        _savedMeleeAi = s.MeleeAi;
        _savedEquipTips = s.EquipmentTips;
        _savedBriefing = s.BriefingWhileLoading;
        _savedTurrets1997 = s.Turrets1997;
        _savedSteering = s.AssistedSteering;
        _savedSkipIntro = s.SkipIntro;
        _savedSolidCliffs = s.SolidCliffs;
        _savedSmartAi = s.SmartAiText;
        _savedSpliced = s.SplicedVoice;
        bool nitro = Shell.Install.IsNitro;
        (List.Top, List.Shown) = ListLines(nitro);

        // every row in one list, one to a ruled line: a check row (its label, and the check strip x 205..404, y+1..y+12, "x" at
        // (205, y+1) when set; the sheet's printed box drawn on its line wherever it scrolls to, PrepareLines) or a value row (its
        // label, a click strip, the value at 398), each with its tooltip. To add a row, add it here in its place (and its label to PortRows)
        int slot = 0;
        void Toggle(string label, Func<bool> get, Action flip)
        {
            _checks.Add(slot);
            Listed(Add(222, 0, label, null), slot);
            Listed(TipLine(Add(205, 0, () => Check(get()), flip, Small, w: 200, h: 12), label, -3), slot, 1);
            slot++;
        }
        void Step(string label, Action click, Func<string> value)
        {
            Listed(Add(222, 0, label, null), slot);
            Listed(TipLine(Add(205, 0, () => "", click, Small, w: 300, h: 12), label, -3), slot, 1);
            // a long value ("Custom*") ends short of the scroll mark rather than running under it
            var shown = Add(398, 0, value, null);
            shown.Right = 455;
            Listed(shown, slot, 2);
            slot++;
        }
        // the original's six check rows (Nitro's sheet: Arcade Phys. and Unlim. Wiper Fluid; the salvage-management and cheat rows
        // are the base game's), then Difficulty, the original's last row
        foreach (var (label, bit) in Checks)
            if (!nitro || (bit & PlayProfile.NitroMask) != 0) Toggle(label, () => (s.PlayOptions & bit) != 0, () => s.PlayOptions ^= bit);
        Step(Difficulty, () => s.Difficulty = s.Difficulty >= 2 ? 0 : s.Difficulty + 1, () => Levels[Math.Clamp(s.Difficulty, 0, 2)]);

        // the port's own rows
        // Hidden Weapons & Cars (docs/hidden-content.md)
        Toggle(PortRows[0], () => s.HiddenContent, () => s.HiddenContent = !s.HiddenContent);
        Toggle(PortRows[1], () => s.ModernPhysics, () => s.ModernPhysics = !s.ModernPhysics);   // Ctrl+F7 flips it in play
        // Simulation Rate (docs/frame-rate.md): a click steps to the next rate
        Step(PortRows[2], () => { s.SimRate = NextRate(s.SimRate); WarnRate(); }, () => $"{s.SimRate} Hz");
        Toggle(PortRows[3], () => s.Checkpoints, () => s.Checkpoints = !s.Checkpoints);            // docs/savestate.md
        Toggle(PortRows[4], () => s.AutoReverse, () => s.AutoReverse = !s.AutoReverse);
        // Map Downloads (docs/multiplayer.md "Custom maps"): a network host's map this game lacks is asked about, always
        // downloaded or never; a click steps
        Step(PortRows[5], () => s.MapDownloads = (s.MapDownloads + 1) % 3, () => ShellSettings.MapDownloadNames[Math.Clamp(s.MapDownloads, 0, 2)]);
        Toggle(PortRows[6], () => s.UnlimTurrets, () => s.UnlimTurrets = !s.UnlimTurrets);
        // CB Voice: push-to-talk in network games (the Poem key); its microphone is chosen in Audio Control
        Toggle(PortRows[7], () => s.CbVoice, () => s.CbVoice = !s.CbVoice);
        // Check for Updates: whether the next start asks GitHub if a newer release exists (a line under the version says so)
        Toggle(PortRows[8], () => s.UpdateCheck, () => s.UpdateCheck = !s.UpdateCheck);
        // Chase Crosshair: the aiming mark in the F2 chase view (a network game shows it only when the host allows it)
        Toggle(PortRows[9], () => s.ChaseCrosshair, () => s.ChaseCrosshair = !s.ChaseCrosshair);
        // Load During Briefing (docs/deviations.md): a mission's briefing plays while the mission builds, the loading card before it
        // (and after it, while the build finishes, if it is skipped); off, the original's order: the load, then the briefing. The modern
        // look's only (BriefingOverlap.Threaded): in the 1997 look the row shows no check and a click does nothing, the tooltip says why
        Toggle(PortRows[10], () => !s.Look1997 && s.BriefingWhileLoading, () => { if (!s.Look1997) s.BriefingWhileLoading = !s.BriefingWhileLoading; });
        // Turrets (docs/deviations.md): the turret slew of the 1998 build (GOG's and the Nitro Pack's, the default) or the 1997 CD
        // build's; a network game plays the host's
        Step(PortRows[11], () => s.Turrets1997 = !s.Turrets1997, () => HostFormLayout.TurretsShort(s.Turrets1997));
        // Keyboard Steering Assist (docs/deviations.md): the steer keys eased, held inside the grip and steering into a slide; off, the original's ramp; in play at once
        Toggle(PortRows[12], () => s.AssistedSteering, () => I76.Game.Sim.SimDriver.AssistedSteering = s.AssistedSteering = !s.AssistedSteering);
        // Unlim. Ordnance: no cap on the live rounds of a kind (the original's 160; single player only, docs/deviations.md "Live ordnance")
        Toggle(PortRows[13], () => s.OrdnanceLimit != 0, () => s.OrdnanceLimit = s.OrdnanceLimit != 0 ? 0 : 1);
        // Melee A.I.: the skill an Instant Melee's computer cars open at (the original's, the Difficulty Level's, easy, hard); a click steps
        Step(PortRows[14], () => s.MeleeAi = (I76.Sim.Missions.MeleeAiSkill)(((int)s.MeleeAi + 1) % ShellSettings.MeleeAiNames.Length),
            () => ShellSettings.MeleeAiNames[Math.Clamp((int)s.MeleeAi, 0, ShellSettings.MeleeAiNames.Length - 1)]);
        // Equip. Tooltips: the garage's part lists explain each part in a tooltip (PartTips); off shows none there
        Toggle(PortRows[15], () => s.EquipmentTips, () => s.EquipmentTips = !s.EquipmentTips);
        // Solid Cliffs (docs/deviations.md): a face steeper than 60 degrees is a wall; from the next mission start, online the host's
        Step(PortRows[16], () => s.SolidCliffs = !s.SolidCliffs, () => ShellSettings.SolidCliffsRowNames[s.SolidCliffs ? 1 : 0]);
        // Smart A.I. (docs/deviations.md "Smarter opponents"): Off or On, every behaviour; Custom when the Developer panel's check boxes
        // set some but not all (a click goes to Off). From the next mission start; online the host's
        Step(PortRows[17], () => s.SetSmartAi(ShellSettings.SmartAiRowNext(ShellSettings.SmartAiRowIndex(s.SmartAi))),
            () => ShellSettings.SmartAiRowNames[ShellSettings.SmartAiRowIndex(s.SmartAi)]);
        // Skip Intro Movies: the next start goes straight to the menu (briefings, outros and cut-scenes still play)
        Toggle(PortRows[18], () => s.SkipIntro, () => s.SkipIntro = !s.SkipIntro);
        // Spliced Voices: Roguetrip's radio sentences assembled from the original recordings in the player's own copy; off, lettered only
        Toggle(PortRows[19], () => s.SplicedVoice, () => I76.Game.Assets.RemixVoiceBank.Enabled = s.SplicedVoice = !s.SplicedVoice);
        Add(350, 438, "Done", Done, Small);
        Add(402, 438, "Cancel", Cancel, Small);
    }

    /// <summary>
    /// Each visible line of the list is wiped to blank paper (the sheet prints check boxes only on some lines, on Nitro's sheet
    /// fewer) and gets the sheet's printed check box (Arcade Phys.'s, copied) when a check row is on it, so a row's box moves with it.
    /// </summary>
    protected override void PrepareLines()
    {
        for (int line = 0; line < List.Shown; line++)
        {
            int y = List.Top + List.LineH * line;
            Frame.CopyBackground(300, y, 22, 18, 200, y);
            if (_checks.Contains(List.SlotOn(line))) Frame.CopyOriginal(200, 139, 22, 18, 200, y);   // the line it comes from may be wiped by now
        }
    }

    /// <summary>The CB Microphone choices: none (the empty string), the system's default, then each input device.</summary>
    internal static List<string> MicChoices()
    {
        try { return MicNames.Choices(Godot.AudioServer.GetInputDeviceList()); } catch { return MicNames.Choices([]); }
    }

    /// <summary>The choice after the current one (none, the default, each device, then none again).</summary>
    internal static string NextMic(string now)
    {
        var all = MicChoices();
        int i = all.IndexOf(now);
        return all[(i + 1) % all.Count];
    }

    internal static string MicLabel(string mic)
    {
        string t = MicNames.Of(mic);
        return t.Length > 26 ? t[..25] + "." : t;
    }

    private void Cancel()
    {
        var s = Shell.Settings;
        s.CbVoice = _savedCb; s.UpdateCheck = _savedUpdate; s.ChaseCrosshair = _savedCrosshair; s.BriefingWhileLoading = _savedBriefing; s.Turrets1997 = _savedTurrets1997;
        s.MeleeAi = _savedMeleeAi; s.OrdnanceLimit = _savedOrdnance; s.EquipmentTips = _savedEquipTips; s.SkipIntro = _savedSkipIntro;
        s.SolidCliffs = _savedSolidCliffs; s.SmartAiText = _savedSmartAi;
        I76.Game.Assets.RemixVoiceBank.Enabled = s.SplicedVoice = _savedSpliced;
        I76.Game.Sim.SimDriver.AssistedSteering = s.AssistedSteering = _savedSteering;
        s.PlayOptions = _savedFlags; s.AutoReverse = _savedAutoReverse; s.ModernPhysics = _savedModern; s.Checkpoints = _savedCheckpoints;
        s.SimRate = _savedRate; s.MapDownloads = _savedDownloads; s.HiddenContent = _savedHidden; s.UnlimTurrets = _savedTurrets;   // the difficulty is not restored
        Shell.Overlay(new OptionsScreen());
    }

    /// <summary>The first time the rate leaves 20 Hz, once ever: it can break the game (docs/frame-rate.md); going back to 20 never warns.</summary>
    private void WarnRate()
    {
        var s = Shell.Settings;
        if (s.SimRateWarned || s.SimRate == I76.Sim.Session.SimRate.Default.Label) return;
        s.SimRateWarned = true;
        Shell.Modal(new NoticePopup
        {
            Sprite = 17, Ok = new Rect2I(119, 61, 42, 16), Closed = Redraw,
            Text = "This can break the game. Leave it at 20 Hz for the best results.",
        });
    }

    private void Done()
    {
        if ((Shell.Settings.PlayOptions & 0x1c) == 0) { Shell.Settings.Save(); Shell.Overlay(new OptionsScreen()); return; }
        Shell.Modal(new ConfirmPopup
        {
            Lines = ["You have chosen an option which", "will not allow you to advance in", "the trip. Do you wish to continue?"],
            Answer = yes => { if (yes) { Shell.Settings.Save(); Shell.Overlay(new OptionsScreen()); } else Redraw(); },
        });
    }
}

/// <summary>
/// The port's rows under Audio Control's levels: the CB microphone, then (the fork's) Output and LFE Level, and HiFi Audio's switch
/// only when a pack is installed (the front end's and the mission menu's).
/// </summary>
public static class AudioControlRows
{
    public const string Mic = "CB Microphone", HiFiAudio = "HiFi Audio", Output = "Output", Lfe = "LFE Level";
    /// <summary>Upstream's rows (the CB microphone, HiFi Audio with a pack).</summary>
    public static IReadOnlyList<string> Labels(bool pack) => pack ? [Mic, HiFiAudio] : [Mic];
    /// <summary>The dotted box's rows under the microphone, in order: Output, LFE Level, and HiFi Audio with a pack.</summary>
    public static IReadOnlyList<string> BoxRows(bool pack) => pack ? [Output, Lfe, HiFiAudio] : [Output, Lfe];
    /// <summary>The box rows' baselines: the two at 395 and 414 (19 apart), three at 389, 406 and 423 (17 apart) above Done's line.</summary>
    public static int[] BoxY(bool pack) => pack ? [389, 406, 423] : [395, 414];
}

/// <summary>Audio Control, overlay 6: record 7, the music, effects and voice levels with a value and a row of check boxes each.</summary>
public sealed class AudioScreen : OverlayScreen
{
    protected override int Record => 7;
    private byte[] _saved = [];
    private string _savedMic = "";
    private I76.Formats.Input.AudioOutput _savedOutput;
    private int _savedLfe;
    private bool _savedHiFi;
    // Number Of Channels (+0x53, 347) is gone: it capped the sound hardware's voices, and this port plays every sound
    private static readonly (int Y, string Label, int Boxes)[] Rows = [(140, "Music Level", 10), (209, "Sfx Level", 10), (278, "Voice Level", 10)];

    protected override void Build()
    {
        var s = Shell.Settings;
        _saved = (byte[])s.Audio.Clone();
        _savedMic = s.CbMic;
        _savedOutput = s.Output;
        _savedLfe = s.LfeLevel;
        _savedHiFi = s.HiFiAudio;
        for (int r = 0; r < Rows.Length; r++)
        {
            int row = r;
            var (y, label, boxes) = Rows[r];
            Add(204, y, label, null);
            Tip(Add(400, y, () => s.Audio[row] < 2 ? "Off" : $"{s.Audio[row]}.00", () => { s.Audio[row] = (byte)(s.Audio[row] >= boxes ? 0 : s.Audio[row] + 1); Apply(row); }),
                () => MenuTips.Of(label), 200, 462, -2, 46);
            for (int i = 1; i <= boxes; i++)
            {
                int n = i;
                Add(202 + 17 * (i - 1), y + 24, () => Check(s.Audio[row] >= n), () => { s.Audio[row] = (byte)n; Apply(row); }, Small, w: 12, h: 15);
            }
        }
        // the port's: the microphone the CB voice chat uses (network games), under the levels; a click steps through the input devices
        Frame.CopyBackground(200, 324, 150, 18, 200, 371);      // (the sheet's unused check boxes on that line, wiped)
        Add(204, 347, AudioControlRows.Mic, null);
        Tip(Add(204, 371, () => PlayOptionsScreen.MicLabel(s.CbMic), () => s.CbMic = PlayOptionsScreen.NextMic(s.CbMic), w: 300, h: 18), () => MenuTips.Of(AudioControlRows.Mic), 200, 462, -26, 46);
        // the port's: what the output carries (the bass shaker's signal mixed into stereo, or on the LFE of 5.1 and 7.1) and that signal's level (0 none), live; a click steps each,
        // and with a sound pack HiFi Audio's sounds and movie tracks on or off (sounds and movies started after a change follow it).
        // In the dotted box under the sheet's rows, its two unused check boxes wiped; with the third row the lines close up
        Frame.CopyBackground(250, 403, 22, 20, 202, 403);
        Frame.CopyBackground(250, 403, 22, 20, 330, 403);
        var levels = I76.Formats.Input.AudioOutputs.Levels;
        bool pack = I76.Game.Assets.HiFiAudio.Installed;
        int[] boxY = AudioControlRows.BoxY(pack);
        int tipH = pack ? 17 : 19;
        Add(204, boxY[0], AudioControlRows.Output, null);
        TipLine(Add(400, boxY[0], () => I76.Formats.Input.AudioOutputs.Names[(int)s.Output],
            () => { s.Output = (I76.Formats.Input.AudioOutput)(((int)s.Output + 1) % I76.Formats.Input.AudioOutputs.Names.Length); I76.Game.Boot.Main.ApplyOutput(s); }), AudioControlRows.Output, -1).TipH = tipH;
        Add(204, boxY[1], AudioControlRows.Lfe, null);
        TipLine(Add(400, boxY[1], () => $"{s.LfeLevel} %",
            () => { s.LfeLevel = levels[(Math.Max(0, Array.IndexOf(levels, s.LfeLevel)) + 1) % levels.Length]; I76.Game.Boot.Main.ApplyOutput(s); }), AudioControlRows.Lfe, 0).TipH = tipH;
        if (pack)
        {
            Add(204, boxY[2], AudioControlRows.HiFiAudio, null);
            // the pack's name in the tooltip (upstream prints it under the row; the box has no line for it here)
            Tip(Add(400, boxY[2], () => s.HiFiAudio ? "On" : "Off", () => ApplyHiFi(!s.HiFiAudio)),
                () => $"{MenuTips.Of(AudioControlRows.HiFiAudio)} ({I76.Game.Assets.HiFiAudio.Label})", 200, 462, 0, tipH);
        }
        Add(350, 438, "Done", () => { s.Save(); Shell.Overlay(new OptionsScreen()); }, Small);
        // Cancel puts the four bytes back but resets only the music live (as written)
        Add(402, 438, "Cancel", () =>
        {
            Array.Copy(_saved, s.Audio, 4); s.CbMic = _savedMic; s.Output = _savedOutput; s.LfeLevel = _savedLfe; ApplyHiFi(_savedHiFi);
            I76.Game.Boot.Main.ApplyOutput(s); Apply(0); Shell.Overlay(new OptionsScreen());
        }, Small);
    }

    private void ApplyHiFi(bool on) { Shell.Settings.HiFiAudio = on; I76.Game.Assets.HiFiAudio.Enabled = on; }

    // the music level is live; the SFX and voice levels reach their buses and play their preview (cammo.wav for the SFX level, croger.wav for the voice level)
    private void Apply(int row)
    {
        if (row == 0) Shell.ApplyMusicLevel();
        else { I76.Game.Boot.Main.ApplyAudio(Shell.Settings); I76.Game.Ui.LevelPreview.Play(Shell, Shell.Vfs, row); }
    }
}

/// <summary>
/// Graphic Detail, overlay 5: record 9, the sixteen-byte graphics block. The original has one sheet of rows; the fork's sheet holds
/// 1997 Mode (the switch between the looks) and under a blank line the entries for the pages, Display, World, Car &amp; Cockpit and Effects (<see cref="GraphicsPages"/>), each row, the original's
/// too, on its page; a page is the same sheet with its name on the first line, its rows under it and a Back, each row on its own
/// ruled line (<see cref="GraphicsLayout"/>). Reset on a page puts its rows back; on the sheet every page's (the original's rows and
/// the block to the default profile, as the original's Reset); Done and Cancel, on any page, save or restore every page. Every row
/// has a tooltip (<see cref="GraphicsHelp"/>). A page whose rows overflowed its lines would scroll them (upstream's scrolling list,
/// <see cref="ScrollRows{T}"/>, its mark past the values); none does.
/// </summary>
public sealed class GraphicsScreen : ScrollingOverlayScreen
{
    protected override int Record => 9;
    protected override int MarkX => 463;    // past the values' right end (461), inside the sheet's edge: long values run left into the label column
    /// <summary><see cref="GraphicsPages.Sheet"/>, or the page shown.</summary>
    public int Page { get; init; }
    /// <summary>The settings as Graphic Detail was opened, which Cancel restores on any page: taken on the sheet, handed on to a page and back.</summary>
    public ShellSettings? Snapshot { get; init; }
    private ShellSettings _saved = null!;

    // the sheet's fourteen 23 px lines
    private const int LineH = GraphicsLayout.LineH;
    private static int LineY(int line) => GraphicsLayout.LineY(line);
    /// <summary>A row's tooltip zone: the whole ruled line, label and value.</summary>
    private const int RowX0 = GraphicsLayout.RowX0, RowX1 = GraphicsLayout.RowX1;

    /// <summary>The line the page's rows start on: the list's first slot.</summary>
    private int _firstLine;

    /// <summary>One row on a line: its label and its value (a click on the value is <paramref name="click"/>), the row's tooltip over the line; in the list's slot for that line.</summary>
    private Item Row(GraphicsRow r, int line, string label, Func<string> value, Action click)
    {
        Listed(Add(200, LineY(line), label, null), line - _firstLine);
        // a long value ("Monitor*") ends short of the sheet's edge; a label longer than its column ("Keep Mouse In Window") pushes
        // its value along past the rule
        var it = Add(Math.Max(397, 200 + Label.Measure(label) + 16), LineY(line), value, click);
        it.Right = 461;
        Tip(it, () => GraphicsHelp.Text(r, Shell.Settings.Look1997), RowX0, RowX1, -2, LineH);
        Listed(it, line - _firstLine);
        return it;
    }

    protected override void Build()
    {
        _saved = Snapshot ?? GraphicsPages.CopyAll(Shell.Settings, new ShellSettings());
        int line = _firstLine = Page == GraphicsPages.Sheet ? 0 : GraphicsPages.FirstRowLine;
        if (Page != GraphicsPages.Sheet) Add(200, LineY(GraphicsPages.HeadingLine), GraphicsPages.Names[Page], null);
        foreach (var r in GraphicsPages.Rows[Page])
        {
            if (Array.IndexOf(GraphicsPages.BlankBefore, r) >= 0) line++;
            if (PortRow(r, line)) line++;
        }
        // the rows' lines (GraphicsLayout): on the sheet 1997 Mode over a blank line and the entries, on a page down to the blank line over the frame rate's;
        // rows past them would scroll there
        var place = GraphicsLayout.Shell(Page, line - _firstLine, Shell.Settings.MenuFps);
        (List.Top, List.Shown) = (LineY(place.First), GraphicsLayout.Shell(Page, GraphicsPages.Lines, Shell.Settings.MenuFps).Shown);
        // the pages' entries, each the whole line
        for (int k = 0; k < place.Entries.Length; k++)
        {
            int page = GraphicsPages.FirstPage + k;
            var entry = Add(200, LineY(place.Entries[k]), () => GraphicsPages.Names[page] + "...", () => Shell.Overlay(new GraphicsScreen { Page = page, Snapshot = _saved }), w: 262, h: 18);
            Tip(entry, () => GraphicsHelp.Entry(page), RowX0, RowX1, -2, LineH);
        }
        if (Page != GraphicsPages.Sheet) Add(246, GraphicsLayout.ButtonY, "Back", Back, Small);
        // the last line: the frame rate these settings would give, from the last mission's ([port] menu_fps; the modern look's only)
        if (place.Fps >= 0)
        {
            var record = I76.Game.Ui.FpsRecord.Read(ProjectSettings.GlobalizePath(I76.Game.Ui.FpsRecord.File));
            var fps = Add(200, LineY(place.Fps), () => Shell.Settings.Look1997 ? "" : I76.Game.Ui.FpsLabels.Estimated(Estimate(record)), null);
            Tip(fps, () => Shell.Settings.Look1997 ? null : GraphicsHelp.EstimatedFps(record), RowX0, RowX1, -2, LineH);
        }
        Tip(Add(288, GraphicsLayout.ButtonY, "Reset", Reset, Small), () => Page == GraphicsPages.Sheet ? GraphicsHelp.ResetAll : GraphicsHelp.Reset);
        Add(350, GraphicsLayout.ButtonY, "Done", Done, Small);
        Add(402, GraphicsLayout.ButtonY, "Cancel", Cancel, Small);
    }

    /// <summary>The frame rate the settings now would give in the window now, from <paramref name="record"/> (FrameCostModel); null without one.</summary>
    private double? Estimate(I76.Game.Ui.FpsRecord? record)
    {
        var size = DisplayServer.WindowGetSize();
        var now = I76.Game.Ui.FrameCostSettings.Of(Shell.Settings, size.X, size.Y);
        return I76.Game.Ui.FrameCostModel.Estimate(record, now) is { } f ? Math.Min(f, I76.Game.Ui.FrameCostModel.Cap(Shell.Settings, DisplayServer.ScreenGetRefreshRate()) ?? f) : null;
    }

    /// <summary>A row of the graphics block: the byte's value word, a click the next.</summary>
    private void ByteRow(GraphicsRow r, int line, string label, int at, string[] values)
    {
        var g = Shell.Settings.Graphics;
        Row(r, line, label, () => values[Math.Min(g[at], values.Length - 1)], () => g[at] = (byte)((g[at] + 1) % values.Length));
    }

    /// <summary>A row on a line; false for a row not shown (the texture rows with no pack).</summary>
    private bool PortRow(GraphicsRow r, int line)
    {
        var st = Shell.Settings;
        string mark = ShellSettings.PortMark;
        switch (r)
        {
            // the original's first row: Desktop (fullscreen, as the game starts) or a window of that size, applied at once
            case GraphicsRow.Resolution:
                Row(r, line, "Screen Resolution", () => I76.Game.Boot.WindowSizes.Label(I76.Game.Boot.WindowSizes.Parse(st.Resolution)), () =>
                {
                    var (dw, dh) = I76.Game.Boot.WindowApplier.Desktop;
                    var n = I76.Game.Boot.WindowSizes.Next(I76.Game.Boot.WindowSizes.Parse(st.Resolution), dw, dh);
                    st.Resolution = n is { } z ? I76.Game.Boot.WindowSizes.Format(z.W, z.H) : "";
                    I76.Game.Boot.WindowApplier.Apply(st);
                });
                break;
            case GraphicsRow.MonitorBrightness:
                ByteRow(r, line, "Monitor Brightness", 0xc, ["0.00", "1.00", "2.00", "3.00", "4.00", "5.00", "6.00", "7.00", "8.00", "9.00", "10.00"]);
                break;
            // [port] draw_distance (VisibilityRange): Far the original's 600 m, Max* 20 km; with no key the look the next mission starts in
            case GraphicsRow.VisibilityRange:
                Row(r, line, "Visibility Range", () => VisibilityRange.Names[VisibilityRange.Index(st, st.Look1997)], () => VisibilityRange.Step(st, st.Look1997));
                break;
            // the modern look's cost (Main.ApplyModernQuality), the original's own rows and bytes
            case GraphicsRow.TerrainDetail:
                ByteRow(r, line, "Terrain Detail", 0x2, ["Low", "High"]);
                break;
            case GraphicsRow.ShadowDetail:
                Row(r, line, "Shadow Detail", () => ShadowDetailRow.Names[ShadowDetailRow.Index(st)], () => ShadowDetailRow.Step(st));   // Ultra*: [port] shadow_detail over High
                break;
            case GraphicsRow.ExtInstruments:
                ByteRow(r, line, "Ext. Instrum. Disp.", 0xe, ["Off", "On"]);
                break;
            // the original's Rear Mirror (+0xd) and [port] side_mirrors in one row (MirrorsRow): Off, Rear, Rear + Left, All
            case GraphicsRow.Mirrors:
                Row(r, line, "Mirrors", () => I76.Game.Sim.MirrorsRow.Names[I76.Game.Sim.MirrorsRow.Index(st)], () => I76.Game.Sim.MirrorsRow.Step(st));
                break;
            // the port's MSAA in +0x8, a byte no screen of the original showed
            case GraphicsRow.AntiAliasing:
                Row(r, line, "Anti-Aliasing", () => AntiAliasingRow.Names[AntiAliasingRow.Index(st)], () => AntiAliasingRow.Step(st));   // SMAA*: [port] screen_aa over Off or 2x
                break;
            // [port] world_textures and car_textures (TextureRow): 1997 or a size, shown when a pack is there; both to or from 1997 at
            // once (Main's ApplyGraphics swaps the pictures), a size from the next mission
            case GraphicsRow.WorldTextures:
            case GraphicsRow.CarTextures:
                var sizes = I76.Game.Assets.HdTextures.AvailableSizes;
                if (!TextureRow.Offered(sizes, sizes.Length > 0 || I76.Game.Assets.HdTextures.Installed)) return false;
                Row(r, line, TextureRow.Label(r), () => TextureRow.Names(st, r, sizes)[TextureRow.Index(st, r, sizes)], () =>
                {
                    TextureRow.Step(st, r, sizes);
                    I76.Game.Assets.HdTextures.WorldSize = st.WorldTextures;
                    I76.Game.Assets.HdTextures.CarSize = st.CarTextures;
                });
                break;
            // [port] menu_width (MenuWidthRow): the widescreen menu pack's sides beside the pages, shown only with that pack; from the next page shown
            case GraphicsRow.MenuWidth:
                if (!MenuWidthRow.Offered(WideMenus.Installed)) return false;
                Row(r, line, MenuWidthRow.Label, () => MenuWidthRow.Names[MenuWidthRow.Index(st)], () => { MenuWidthRow.Step(st); WideMenus.Enabled = st.MenuWide; });
                break;
            // the frame rate limiter and vsync: drawing only, the simulation keeps the Play Options rate; both live (the engine's, so the shell shows it too)
            case GraphicsRow.VSync:
                Row(r, line, "VSync", () => st.VSync ? "On" : "Off", () => { st.VSync = !st.VSync; I76.Game.FrameLimiter.Apply(st); });
                break;
            case GraphicsRow.MaxFps:
                Row(r, line, "Max FPS", () => I76.Sim.Views.FrameLimit.Names[Math.Clamp(st.MaxFps, 0, I76.Sim.Views.FrameLimit.Names.Length - 1)], () => { st.MaxFps = (st.MaxFps + 1) % I76.Sim.Views.FrameLimit.Names.Length; I76.Game.FrameLimiter.Apply(st); });
                break;
            // [port] dev_fps: the frame rate and frame time in the window's top right corner (FpsOverlay), over the menus too, live
            case GraphicsRow.ShowFps:
                Row(r, line, "Show FPS", () => st.DevFps ? "On" : "Off", () => { st.DevFps = !st.DevFps; I76.Game.Ui.FpsOverlay.Apply(Shell.GetTree(), st.DevFps); });
                break;
            // the 3D view drawn at 50 to 200 % of the window, live (the HUD and menus are not scaled)
            case GraphicsRow.RenderScale:
                Row(r, line, "Render Scale", () => I76.Game.Boot.RenderScale.Label(st.RenderScale), () => { st.RenderScale = (st.RenderScale + 1) % I76.Game.Boot.RenderScale.Names.Length; I76.Game.Boot.RenderScale.Apply(st); });
                break;
            // the renderer: Auto, Vulkan, D3D12 (Windows only) or OpenGL, read by Godot at start (an unavailable choice falls back there);
            // the value says what runs: "Auto (Vulkan)", or "OpenGL (fallback)" when the choice did not start (RenderBackend.RowText)
            case GraphicsRow.Renderer:
                (string Value, string? Note) RendererText() => I76.Game.Boot.RenderBackend.RowText(st.Renderer, I76.Game.Boot.RenderBackend.StartChoice,
                    I76.Game.Boot.RenderBackend.Driver, I76.Game.Boot.StartupSettings.D3D12Offered);
                var rend = Row(r, line, "Renderer", () => RendererText().Value, () =>
                {
                    var all = I76.Game.Boot.StartupSettings.D3D12Offered ? new[] { I76.Game.Boot.RendererChoice.Auto, I76.Game.Boot.RendererChoice.Vulkan, I76.Game.Boot.RendererChoice.D3D12, I76.Game.Boot.RendererChoice.OpenGL }
                        : new[] { I76.Game.Boot.RendererChoice.Auto, I76.Game.Boot.RendererChoice.Vulkan, I76.Game.Boot.RendererChoice.OpenGL };
                    st.Renderer = all[(Math.Max(0, Array.IndexOf(all, st.Renderer)) + 1) % all.Length];
                });
                Tip(rend, () => GraphicsHelp.Text(r, Shell.Settings.Look1997) + (RendererText().Note is { } note ? " " + note : ""), RowX0, RowX1, -2, LineH);
                break;
            // the modern look's plants (docs/modern-vegetation.md)
            case GraphicsRow.Vegetation:
                string[] veg = ["Off", "Low" + mark, "High" + mark];
                Row(r, line, "Vegetation", () => veg[Math.Clamp(st.Vegetation, 0, 2)], () => st.Vegetation = (st.Vegetation + 1) % 3);
                break;
            // the modern look's SSAO ([port] ambient_occlusion); applies in a mission
            // [port] mirror_rate (MirrorRateRow): how often the modern look's mirrors are drawn; from the next mission
            case GraphicsRow.MirrorRate:
                Row(r, line, "Mirror Rate", () => I76.Game.Sim.MirrorRateRow.Names[(int)st.MirrorRate], () => st.MirrorRate = (I76.Game.Sim.MirrorRate)(((int)st.MirrorRate + 1) % I76.Game.Sim.MirrorRateRow.Names.Length));
                break;
            // [port] mirror_haze (MirrorHazeRow): the modern look's mirror glass a little milky and soft
            case GraphicsRow.MirrorHaze:
                Row(r, line, "Mirror Haze", () => I76.Game.Sim.MirrorHazeRow.Names[I76.Game.Sim.MirrorHazeRow.Clamp(st.MirrorHaze)], () => I76.Game.Sim.MirrorHazeRow.Step(st));
                break;
            // [port] radar_sweep (RadarSweepRow): the radar's beam stepped as the original's or smooth, shown when a pack is there
            case GraphicsRow.RadarSweep:
                if (!I76.Game.Assets.HdTextures.Installed) return false;
                Row(r, line, "Radar Sweep", () => I76.Game.Sim.RadarSweepRow.Names[I76.Game.Sim.RadarSweepRow.Clamp(st.RadarSweep)], () => I76.Game.Sim.RadarSweepRow.Step(st));
                break;
            // [port] mirror_aa (MirrorAaRow): the modern look's mirror renders' anti-aliasing
            case GraphicsRow.MirrorAa:
                Row(r, line, "Mirror AA", () => I76.Game.Sim.MirrorAaRow.Names[I76.Game.Sim.MirrorAaRow.Clamp(st.MirrorAa)], () => I76.Game.Sim.MirrorAaRow.Step(st));
                break;
            case GraphicsRow.AmbientOcclusion:
                Row(r, line, "Ambient Occlusion", () => st.AmbientOcclusion ? "On" + mark : "Off", () => st.AmbientOcclusion = !st.AmbientOcclusion);
                break;
            // the modern look's aerial haze, glow and screen-space reflections (AirRows; Reflections only with Ambient Occlusion On); in a mission
            case GraphicsRow.Haze:
                Row(r, line, "Haze", () => AirRows.HazeNames[AirRows.ClampHaze(st.Haze)], () => AirRows.StepHaze(st));
                break;
            case GraphicsRow.Glow:
                Row(r, line, "Glow", () => AirRows.GlowNames[AirRows.ClampGlow(st.Glow)], () => AirRows.StepGlow(st));
                break;
            case GraphicsRow.Reflections:
                Row(r, line, "Reflections", () => AirRows.ReflectionWord(st), () => AirRows.StepReflections(st));
                break;
            // [port] smoke_lighting and heat_shimmer (HeatRows): the modern look's; apply in a mission
            case GraphicsRow.SmokeLighting:
                Row(r, line, SmokeLightingRow.Label, () => SmokeLightingRow.Names[SmokeLightingRow.Index(st)], () => SmokeLightingRow.Step(st));
                break;
            // [port] smoke_hang (SmokeLingerRow), gun_smoke (GunSmokeRow), own_smoke (OwnSmokeRow): the modern look's; apply in a mission
            case GraphicsRow.SmokeLinger:
                Row(r, line, SmokeLingerRow.Label, () => SmokeLingerRow.Names[SmokeLingerRow.Index(st)], () => SmokeLingerRow.Step(st));
                break;
            case GraphicsRow.GunSmoke:
                Row(r, line, GunSmokeRow.Label, () => GunSmokeRow.Names[GunSmokeRow.Index(st)], () => GunSmokeRow.Step(st));
                break;
            case GraphicsRow.OwnSmoke:
                Row(r, line, OwnSmokeRow.Label, () => OwnSmokeRow.Names[OwnSmokeRow.Index(st)], () => OwnSmokeRow.Step(st));
                break;
            case GraphicsRow.HeatShimmer:
                Row(r, line, HeatShimmerRow.Label, () => HeatShimmerRow.Names[HeatShimmerRow.Index(st)], () => HeatShimmerRow.Step(st));
                break;
            // [port] heat_strength (HeatStrengthRow): fire, ripple and mirage together; in a mission
            case GraphicsRow.HeatStrength:
                Row(r, line, HeatStrengthRow.Label, () => HeatStrengthRow.Names[HeatStrengthRow.Index(st)], () => HeatStrengthRow.Step(st));
                break;
            // [port] terrain_shadows (TerrainShadowsRow): the modern look's, baked in a mission when chosen
            case GraphicsRow.TerrainShadows:
                Row(r, line, TerrainShadowsRow.Label, () => TerrainShadowsRow.Names[TerrainShadowsRow.Index(st)], () => TerrainShadowsRow.Step(st));
                break;
            // [port] road_detail (RoadDetailRow): the modern look's, live in a mission
            case GraphicsRow.RoadDetail:
                Row(r, line, RoadDetailRow.Label, () => RoadDetailRow.Names[RoadDetailRow.Index(st)], () => RoadDetailRow.Step(st));
                break;
            // the main 3D views' field of view: Monitor (the original's height, the width from the window) or degrees across the window (the original's 90); the 2D dash, mirror and binoculars keep their own, live
            case GraphicsRow.FieldOfView:
                Row(r, line, "Field of View", () => I76.Sim.Views.ViewFov.Names[Math.Clamp(st.FieldOfView, 0, I76.Sim.Views.ViewFov.Names.Length - 1)], () => { st.FieldOfView = (st.FieldOfView + 1) % I76.Sim.Views.ViewFov.Names.Length; I76.Sim.Views.ViewFov.Apply(st.FieldOfView); });
                break;
            // the modern look's car paint and cockpit hood: 0 (Matte, the original's) to 100 (Gloss, the full clear coat) in fives, 5 by
            // default, Satin at 50, live; a level set by hand in the file shows as it is and a click goes to the next step above it
            case GraphicsRow.HoodGloss:
                Row(r, line, "Hood Gloss", () => I76.Sim.Views.PaintFinish.Name(st.HoodGloss), () => { st.HoodGloss = I76.Sim.Views.PaintFinish.NextStep(st.HoodGloss); I76.Game.Assets.MaterialLibrary.ApplyHoodGloss(st.HoodGloss); });
                break;
            // CONFIGURE CHASSIS as the 3D garage (on) or the original's 2D form (off)
            case GraphicsRow.Garage3D:
                Row(r, line, "3D Garage", () => st.Garage3D ? "On" + mark : "Off", () => st.Garage3D = !st.Garage3D);
                break;
            // the 1997 look: off, the original's 3D card or its software renderer (the shell keeps the look it started in; a change shows
            // from the next start or mission), the sheet's own row over the pages' entries (its palette grade for the modern look is on Effects)
            // the port's preset over the costly rows (QualityPreset): its word read back from them, a click the next column, each row
            // set and applied as its own click would
            case GraphicsRow.Quality:
                var qs = I76.Game.Assets.HdTextures.AvailableSizes;
                bool qPacks = TextureRow.Offered(qs, qs.Length > 0 || I76.Game.Assets.HdTextures.Installed);
                Row(r, line, QualityPreset.Label, () => QualityPreset.Word(st, qs, qPacks), () => { QualityPreset.Step(st, qs, qPacks); Apply(QualityPreset.Rows); });
                break;
            case GraphicsRow.Look1997:
                string[] modes = ["Off" + mark, "3D Card", "Software"];
                Row(r, line, "1997 Mode", () => modes[!st.Look1997 ? 0 : st.SoftwareRenderer ? 2 : 1], () =>
                {
                    int m = ((!st.Look1997 ? 0 : st.SoftwareRenderer ? 2 : 1) + 1) % 3;
                    st.Look1997 = m != 0; st.SoftwareRenderer = m == 2;
                });
                break;
            // [port] lighting_calibration (LightingRow): the modern look's, live
            case GraphicsRow.Lighting:
                Row(r, line, LightingRow.Label, () => LightingRow.Names[LightingRow.Index(st)], () => LightingRow.Step(st));
                break;
            case GraphicsRow.PaletteGrade:
                Row(r, line, "1997 Palette Grade", () => st.PaletteGrade ? "On" : "Off", () => st.PaletteGrade = !st.PaletteGrade);
                break;
            // the software renderer's double image on a big cockpit hit: Off, On
            case GraphicsRow.CrashBlur:
                Row(r, line, "Crash Blur", () => I76.Sim.Views.CrashBlurMode.Names[Math.Clamp(st.CrashBlur, 0, 1)], () => st.CrashBlur = 1 - Math.Clamp(st.CrashBlur, 0, 1));
                break;
            // upstream's: the modern look's motion blur (Forward+ only); in a mission
            case GraphicsRow.MotionBlur:
                Row(r, line, "Motion Blur", () => st.MotionBlur ? "On" + mark : "Off", () => st.MotionBlur = !st.MotionBlur);
                break;
            // upstream's: the modern look's clouds, the flat layer or volumetric (Forward+ and Mobile); in a mission
            case GraphicsRow.Clouds:
                Row(r, line, "Clouds", () => CloudsRow.Names[CloudsRow.Index(st)], () => st.Clouds = 1 - CloudsRow.Index(st));
                break;
        }
        return true;
    }

    /// <summary>A page's live rows applied after Reset or Cancel put them back (a click applies its own); the graphics block's bytes apply in a mission.</summary>
    private void Apply(int page) => Apply(GraphicsPages.Rows[page]);

    /// <summary>Rows' live parts applied after something other than their own click set them (Reset, Cancel, the Quality preset).</summary>
    private void Apply(IEnumerable<GraphicsRow> rows)
    {
        var st = Shell.Settings;
        foreach (var r in rows)
            switch (r)
            {
                case GraphicsRow.Resolution: I76.Game.Boot.WindowApplier.Apply(st); break;
                case GraphicsRow.VSync or GraphicsRow.MaxFps: I76.Game.FrameLimiter.Apply(st); break;
                case GraphicsRow.FieldOfView: I76.Sim.Views.ViewFov.Apply(st.FieldOfView); break;
                case GraphicsRow.WorldTextures: I76.Game.Assets.HdTextures.WorldSize = st.WorldTextures; break;
                case GraphicsRow.CarTextures: I76.Game.Assets.HdTextures.CarSize = st.CarTextures; break;
                case GraphicsRow.MenuWidth: WideMenus.Enabled = st.MenuWide; break;
                case GraphicsRow.ShowFps: I76.Game.Ui.FpsOverlay.Apply(Shell.GetTree(), st.DevFps); break;
                case GraphicsRow.RenderScale: I76.Game.Boot.RenderScale.Apply(st); break;
                case GraphicsRow.HoodGloss: I76.Game.Assets.MaterialLibrary.ApplyHoodGloss(st.HoodGloss); break;
            }
    }

    private void Reset()
    {
        GraphicsPages.Reset(Shell.Settings, Page);
        // the sheet's Reset is every page's
        for (int p = 0; p < GraphicsPages.Names.Length; p++) if (Page == GraphicsPages.Sheet || p == Page) Apply(p);
    }

    private void Back() => Shell.Overlay(new GraphicsScreen { Snapshot = _saved });

    private void Done() { Shell.Settings.Save(); Shell.Overlay(new OptionsScreen()); }

    private void Cancel()
    {
        GraphicsPages.CopyAll(_saved, Shell.Settings);
        for (int p = 0; p < GraphicsPages.Names.Length; p++) Apply(p);
        Shell.Overlay(new OptionsScreen());
    }

    protected override void Escape() { if (Page == GraphicsPages.Sheet) base.Escape(); else Back(); }
}

/// <summary>Exit Game, overlay 2: record 8, the only quit confirmation.</summary>
public sealed class ExitScreen : OverlayScreen
{
    protected override int Record => 8;

    protected override void Build()
    {
        Add(213, 142, "Are you gonna", null);
        Add(208, 164, "leave me, Sweetheart ?", null);
        Add(218, 254, "Yes", () => Shell.Quit());
        Add(318, 254, "No", () => Shell.Overlay(new OptionsScreen()));
    }
}

/// <summary>
/// Credits, overlay 9: record 13 (black), record 83's lines
/// centred at 320 (measured in font 0x46, drawn in 0x42, as written), from
/// y = 480 + 17·i, scrolling up 1 px whenever 30 ms have passed. Ends when
/// the last line is gone, on a click or on Esc. The CD plays track 8 under
/// it, then track 13 again.
/// </summary>
public sealed class CreditsScreen : OverlayScreen
{
    protected override int Record => 13;
    public bool FromOptions { get; init; }
    /// <summary>Where the end of the campaign's credits leads (the main menu).</summary>
    public Func<ShellScreen>? Then { get; init; }
    private readonly List<(string Text, int Y)> _lines = [];
    private ShellFont _measure = null!, _draw = null!;
    private double _since;

    public override bool EscapeOpensOptions => false;

    protected override void Build()
    {
        _measure = Label;
        _draw = Shell.Db.Font(0x42);
        var lines = Shell.Db.Credits();
        for (int i = 0; i < lines.Length; i++) _lines.Add((lines[i], 480 + (_draw.Height + 2) * i));
        Shell.StopMusic();
        Shell.PlayMusic(8, loop: false);
    }

    protected override void Redraw() => Frame.RestoreAll();

    public override void Tick()
    {
        if (Shell.Clicked || Shell.Keys.Contains(Key.Escape) || _lines.Count == 0) { End(); return; }
        _since += Shell.Delta;
        if (_since < 0.030) return;
        _since = 0;
        int step = _draw.Height + 2;
        for (int i = _lines.Count - 1; i >= 0; i--)
        {
            var (text, y) = _lines[i];
            if (y < 480) Frame.Restore(0, y, 640, step);
            y--;
            if (y < -step) { _lines.RemoveAt(i); continue; }
            _lines[i] = (text, y);
        }
        foreach (var (text, y) in _lines)
            if (y < 480 && text.Length > 0) Frame.Text(_draw, 320 - _measure.Measure(text) / 2, y, text);
    }

    private void End()
    {
        Shell.StopMusic();
        Shell.PlayMusic(13);
        if (FromOptions) Shell.Overlay(new OptionsScreen());
        else { Shell.Overlay(null); Shell.Go(Then?.Invoke() ?? new MainMenuScreen()); }
    }
}

/// <summary>
/// The confirm dialog: bank 0x24 sprite 11, the "Tad's Auto
/// Salvage" receipt, at (115, 130) with a 6 px shadow, its text from
/// (224, 166) in font 0x45; YES and NO rectangles relative to the dialog.
/// </summary>
public sealed class ConfirmPopup : ShellScreen
{
    public required string[] Lines { get; init; }
    public required Action<bool> Answer { get; init; }
    /// <summary>Esc (the pad's B and Start) when it is not an answer: closes the dialog and calls this instead of answering No (the port's, for a NO that does something).</summary>
    public Action? Cancelled { get; init; }
    /// <summary>Where each line goes, when the caller places them itself (the garage's "Groove…" at (225, 180), (215, 200), (265, 220)).</summary>
    public Vector2I[]? At { get; init; }
    public override bool EscapeOpensOptions => false;
    private static readonly Rect2I Yes = new(369, 245, 49, 27), No = new(428, 245, 44, 27);   // screen coordinates: the buttons are drawn into the 410x220 receipt at (115, 130)

    public override void Enter()
    {
        Frame.Blit(Shell.Db.Bank(0x24)[11], 115, 130);
        Frame.Fill(121, 350, 410, 6, 0x0f);
        Frame.Fill(525, 136, 6, 220, 0x0f);
        var f = Shell.Db.Font(0x45);
        for (int i = 0; i < Lines.Length; i++)
        {
            var at = At is { } a && i < a.Length ? a[i] : new Vector2I(224, 166 + 15 * i);
            Frame.Text(f, at.X, at.Y, Lines[i]);
        }
    }

    public override IReadOnlyList<PadRegion> PadRegions => [PadRegion.Of(Yes), PadRegion.Of(No)];

    public override void Tick()
    {
        bool esc = Shell.Keys.Contains(Key.Escape);        // the pad's B and Start: No
        if (!Shell.Clicked && !esc) return;
        bool yes = !esc && Yes.HasPoint(Shell.Mouse), no = esc || No.HasPoint(Shell.Mouse);
        if (!yes && !no) return;
        Frame.Restore(115, 130, 428, 238);
        Shell.Modal(null);
        if (esc && Cancelled is { } cancelled) cancelled();
        else Answer(yes);
    }
}

/// <summary>A notice: a bank 0x24 sprite (282x93) at (179, 194) with a shadow, closed by a press on its OK.</summary>
public sealed class NoticePopup : ShellScreen
{
    public required int Sprite { get; init; }
    /// <summary>A Nitro notice with no base twin: its sprite in the Nitro shell's popup bank (30).</summary>
    public int? NativeSprite { get; init; }
    /// <summary>The OK rectangle, relative to the notice.</summary>
    public required Rect2I Ok { get; init; }
    /// <summary>Text drawn on a blank notice (sprite 17), for messages the original never had.</summary>
    public string? Text { get; init; }
    /// <summary>What happens once it is closed (the screen's repaint, or the next screen).</summary>
    public Action? Closed { get; init; }
    public override bool EscapeOpensOptions => false;

    public override void Enter()
    {
        var s = NativeSprite is { } ns ? Shell.Db.BankNative(30)[ns] : Shell.Db.Bank(0x24)[Sprite];
        Frame.Blit(s, 179, 194);
        int w = s?.Width ?? 282, h = s?.Height ?? 93;
        Frame.Fill(185, 194 + h, w, 6, 0x0f);
        Frame.Fill(179 + w, 200, 6, h, 0x0f);
        if (Text is null) return;
        // a long message (a custom map's missing terrain) is wrapped into up to three centred lines above OK
        var font = Shell.Db.Font(0x45);
        var lines = Wrap(font, Text, w - 24, 3);
        int y0 = 194 + 22 - (lines.Count - 1) * 8;
        for (int i = 0; i < lines.Count; i++) Frame.Text(font, 179 + w / 2, y0 + i * 15, "~" + lines[i]);
    }

    /// <summary>Words into lines no wider than <paramref name="width"/>, at most <paramref name="max"/> (the last one cut to fit).</summary>
    public static List<string> Wrap(ShellFont f, string text, int width, int max)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = line.Length == 0 ? word : line + " " + word;
            if (f.Measure(next) <= width || line.Length == 0) { line = next; continue; }
            lines.Add(line);
            line = word;
        }
        if (line.Length > 0) lines.Add(line);
        if (lines.Count > max) { lines = lines.Take(max).ToList(); lines[^1] += "..."; }
        for (int i = 0; i < lines.Count; i++) lines[i] = AddressBookPopup.Fit(f, lines[i], width);
        return lines;
    }

    public override IReadOnlyList<PadRegion> PadRegions => [PadRegion.Of(new Rect2I(179 + Ok.Position.X, 194 + Ok.Position.Y, Ok.Size))];

    public override void Tick()
    {
        bool esc = Shell.Keys.Contains(Key.Escape);        // the pad's B and Start
        if (!esc && (!Shell.Clicked || !new Rect2I(179 + Ok.Position.X, 194 + Ok.Position.Y, Ok.Size).HasPoint(Shell.Mouse))) return;
        Frame.Restore(179, 194, 300, 110);
        Shell.Modal(null);
        Closed?.Invoke();
    }
}
