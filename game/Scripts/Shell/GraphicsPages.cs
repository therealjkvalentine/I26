namespace I76.Game.Shell;

/// <summary>A row of Graphic Detail: the original's rows the port honours and the port's own, each on one page (the shell's pages have them all, the in-game pad's the ones a mission can take).</summary>
public enum GraphicsRow
{
    Resolution, MonitorBrightness, VisibilityRange, TerrainDetail, ShadowDetail, ExtInstruments, Mirrors,
    AntiAliasing, FieldOfView, VSync, MaxFps,
    Look1997, PaletteGrade, CrashBlur, WorldTextures, CarTextures, Vegetation, AmbientOcclusion, MirrorRate, HoodGloss,
    RenderScale, ShowFps, Renderer, Garage3D, MenuWidth, Haze, Glow, Reflections, SmokeLighting, HeatShimmer, TerrainShadows, MirrorHaze,
    RadarSweep, SmokeLinger, HeatStrength, RoadDetail, MirrorAa, Lighting,
    /// <summary>The modern look's smoke from the guns ([port] gun_smoke) and where the player's own damage smoke starts in the cockpit ([port] own_smoke).</summary>
    GunSmoke, OwnSmoke,
    /// <summary>Upstream's rows: the modern look's motion blur ([port] motion_blur) and its clouds ([port] clouds, Flat or Volumetric).</summary>
    MotionBlur, Clouds,
    /// <summary>The preset over the costly rows (QualityPreset): nothing of its own, read back from the rows.</summary>
    Quality,
}

/// <summary>
/// Graphic Detail's pages (the port's). The original has one sheet (grxdet1.map: Screen Resolution, Monitor Brightness, Visibility
/// Range, ..., Terrain Detail, ..., Shadow Detail, Ext. Instrum. Disp., Rear Mirror; the 1997 renderer's own detail rows are gone;
/// Rear Mirror is Mirrors, the rear mirror and the port's door mirrors in one row, MirrorsRow). In the fork the sheet holds 1997 Mode
/// (the switch between the two looks, which decides which pages' rows apply) and under a blank line an entry for each page, by what a
/// row changes; every other row, the original's too, is on the page it belongs to: Display (the window and the frame: Screen
/// Resolution, Monitor Brightness, anti-aliasing, render scale, the frame rate, the renderer, the
/// menus' width), World (what is drawn of the world: Visibility Range, Terrain Detail, Shadow Detail beside the terrain's shadows,
/// textures, plants, ambient occlusion, reflections, haze), Car &amp; Cockpit (the view and the car: field of view, Ext. Instrum.
/// Disp., Mirrors beside the mirrors' rate and haze, the car's and the dash's textures, the paint, the 3D garage) and Effects (the
/// modern look's light and sky, its grade and its effects: upstream's Clouds beside Lighting, its Motion Blur beside Crash Blur). The original's rows lead their pages in the original's order. Each page fits one sheet
/// without scrolling, with the frame-rate line under a blank line (<see cref="GraphicsLayout"/>). (Until the owner's playtest the
/// sheet kept the original's seven rows over the entries; upstream's PR keeps them there.) A page is the same sheet with its name,
/// its rows and a way back. The shell's sheet and the in-game pad build from this table, so a row sits on the same page in both, and
/// Reset, Cancel and the shell's snapshot copy a page's rows through <see cref="Copy(int, ShellSettings, ShellSettings)"/>. No engine
/// here: the tests check the table, the layout and the copies without one.
/// </summary>
public static class GraphicsPages
{
    public const int Sheet = 0, Display = 1, World = 2, CarCockpit = 3, Effects = 4;
    /// <summary>The first of the port's pages (the sheet's first entry).</summary>
    public const int FirstPage = Display;
    public static readonly string[] Names = ["Graphic Detail", "Display", "World", "Car & Cockpit", "Effects"];
    /// <summary>Each page's rows in order, the most used first and related rows together; the sheet's, 1997 Mode and the Quality preset, over the pages' entries.</summary>
    public static readonly GraphicsRow[][] Rows =
    [
        [GraphicsRow.Look1997, GraphicsRow.Quality],
        [GraphicsRow.Resolution, GraphicsRow.MonitorBrightness, GraphicsRow.AntiAliasing, GraphicsRow.RenderScale, GraphicsRow.VSync, GraphicsRow.MaxFps, GraphicsRow.ShowFps, GraphicsRow.Renderer, GraphicsRow.MenuWidth],
        [GraphicsRow.VisibilityRange, GraphicsRow.TerrainDetail, GraphicsRow.ShadowDetail, GraphicsRow.TerrainShadows, GraphicsRow.RoadDetail, GraphicsRow.WorldTextures, GraphicsRow.Vegetation, GraphicsRow.AmbientOcclusion, GraphicsRow.Reflections, GraphicsRow.Haze],
        [GraphicsRow.FieldOfView, GraphicsRow.ExtInstruments, GraphicsRow.Mirrors, GraphicsRow.MirrorRate, GraphicsRow.MirrorHaze, GraphicsRow.MirrorAa, GraphicsRow.RadarSweep, GraphicsRow.OwnSmoke, GraphicsRow.CarTextures, GraphicsRow.HoodGloss, GraphicsRow.Garage3D],
        [GraphicsRow.Lighting, GraphicsRow.Clouds, GraphicsRow.PaletteGrade, GraphicsRow.CrashBlur, GraphicsRow.MotionBlur, GraphicsRow.Glow, GraphicsRow.SmokeLinger, GraphicsRow.GunSmoke, GraphicsRow.SmokeLighting, GraphicsRow.HeatShimmer, GraphicsRow.HeatStrength],
    ];

    /// <summary>
    /// Rows a page shows only with a pack installed (the texture rows and Radar Sweep with a world pack, Menu Width with the widescreen menu pack).
    /// </summary>
    public static readonly GraphicsRow[] PackRows = [GraphicsRow.WorldTextures, GraphicsRow.CarTextures, GraphicsRow.MenuWidth, GraphicsRow.RadarSweep];

    /// <summary>The original's sheet's rows the port honours, in grxdet1.map's order (now on Display, World and Car &amp; Cockpit).</summary>
    public static readonly GraphicsRow[] Original =
        [GraphicsRow.Resolution, GraphicsRow.MonitorBrightness, GraphicsRow.VisibilityRange, GraphicsRow.TerrainDetail, GraphicsRow.ShadowDetail, GraphicsRow.ExtInstruments, GraphicsRow.Mirrors];

    /// <summary>Rows with a blank line over them on the shell's sheet (none).</summary>
    public static readonly GraphicsRow[] BlankBefore = [];

    /// <summary>
    /// The graphics block's bytes a row owns (Terrain Detail +0x2, Shadow Detail +0x6, Anti-Aliasing +0x8, Monitor Brightness +0xc,
    /// Mirrors +0xd, Ext. Instrum. Disp. +0xe); the rest, the 1997 renderer's detail rows the port does not show, are the sheet's own.
    /// </summary>
    public static readonly int[] RowBytes = [0x2, 0x6, 0x8, 0xc, 0xd, 0xe];

    /// <summary>The sheet's lines: fourteen, 23 px apart from y 118 on the shell's sheet, the pad's rows 1 to 14.</summary>
    public const int Lines = 14;
    /// <summary>The sheet's first page entry: its line (0-based), under a blank line under the sheet's rows (1997 Mode), the first had it none.</summary>
    public static int FirstEntryLine => Rows[Sheet].Length == 0 ? 0 : Math.Min(Rows[Sheet].Length + 1, Lines - Rows.Length);
    /// <summary>A page on the shell's sheet: its name on the first line, its rows from the next; the pad prints the name over the art's title and starts its rows on row 1.</summary>
    public const int HeadingLine = 0, FirstRowLine = 1;

    /// <summary>A page by its name's first word, any case ("car" for Car &amp; Cockpit; "advanced", the one page before them, is Display); -1 for none.</summary>
    public static int PageNamed(string word)
    {
        if (string.Equals(word, "advanced", StringComparison.OrdinalIgnoreCase)) return Display;
        for (int p = 0; p < Names.Length; p++)
            if (string.Equals(Names[p].Split(' ')[0], word, StringComparison.OrdinalIgnoreCase)) return p;
        return -1;
    }

    public static int PageOf(GraphicsRow row)
    {
        for (int p = 0; p < Rows.Length; p++) if (Array.IndexOf(Rows[p], row) >= 0) return p;
        return -1;
    }

    /// <summary>The shell's line of each of a page's rows (a page's start on <see cref="FirstRowLine"/>, the sheet's on 0), the blank lines skipped.</summary>
    public static int[] LinesOf(int page)
    {
        var rows = Rows[page];
        var lines = new int[rows.Length];
        int line = page == Sheet ? 0 : FirstRowLine;
        for (int k = 0; k < rows.Length; k++)
        {
            if (Array.IndexOf(BlankBefore, rows[k]) >= 0) line++;
            lines[k] = line++;
        }
        return lines;
    }

    /// <summary>
    /// A page's rows copied from one settings block to another; the sheet's, the graphics block's bytes no row shows (the original's
    /// Reset and Cancel treat the block whole: with every page's rows that is the whole block).
    /// </summary>
    public static void Copy(int page, ShellSettings from, ShellSettings to)
    {
        if (page == Sheet) CopyUnshownBytes(from, to);
        foreach (var r in Rows[page]) Copy(r, from, to);
    }

    private static void CopyUnshownBytes(ShellSettings from, ShellSettings to)
    {
        for (int i = 0; i < 16; i++) if (Array.IndexOf(RowBytes, i) < 0) to.Graphics[i] = from.Graphics[i];
    }

    /// <summary>Every page's rows copied (the shell's snapshot on opening, and Cancel's restore from it).</summary>
    public static ShellSettings CopyAll(ShellSettings from, ShellSettings to)
    {
        for (int p = 0; p < Rows.Length; p++) Copy(p, from, to);
        return to;
    }

    /// <summary>
    /// Reset: on a page its rows to the defaults; on the sheet every page's (the original's sheet's rows and the whole graphics block
    /// to the default profile, as the original's Reset, and every port row to its default).
    /// </summary>
    public static void Reset(ShellSettings s, int page)
    {
        if (page == Sheet) CopyAll(new ShellSettings(), s);
        else Copy(page, new ShellSettings(), s);
    }

    /// <summary>Reset of one row: the in-game pad's pages, which offer only some of a page's rows, reset only those.</summary>
    public static void Reset(ShellSettings s, GraphicsRow row) => Copy(row, new ShellSettings(), s);

    /// <summary>
    /// Reset on the in-game pad: the rows it offers (on the sheet every page's offered rows and the graphics block's bytes no row shows,
    /// as the shell's, but not the window, the renderer or the menus, which the pad does not show and its Cancel could not put back).
    /// </summary>
    public static void Reset(ShellSettings s, int page, IEnumerable<GraphicsRow> offered)
    {
        var d = new ShellSettings();
        if (page == Sheet) CopyUnshownBytes(d, s);
        foreach (var r in offered) Copy(r, d, s);
    }

    /// <summary>One row's keys copied (also the pad's Done and Cancel for a row over two keys, or a key that may be absent).</summary>
    public static void Copy(GraphicsRow r, ShellSettings f, ShellSettings t)
    {
        switch (r)
        {
            case GraphicsRow.Resolution: t.Resolution = f.Resolution; break;
            // absent (null) follows the look: the copy keeps that, and Reset goes back to it
            case GraphicsRow.VisibilityRange: t.DrawDistanceChoice = f.DrawDistanceChoice; break;
            case GraphicsRow.MonitorBrightness: t.Graphics[0xc] = f.Graphics[0xc]; break;
            case GraphicsRow.TerrainDetail: t.Graphics[0x2] = f.Graphics[0x2]; break;
            case GraphicsRow.ShadowDetail: t.Graphics[0x6] = f.Graphics[0x6]; t.ShadowUltra = f.ShadowUltra; break;
            case GraphicsRow.ExtInstruments: t.Graphics[0xe] = f.Graphics[0xe]; break;
            // one row over two keys (MirrorsRow): the rear mirror's mode and [port] side_mirrors
            case GraphicsRow.Mirrors: t.Graphics[0xd] = f.Graphics[0xd]; t.SideMirrors = f.SideMirrors; break;
            case GraphicsRow.MirrorRate: t.MirrorRate = f.MirrorRate; break;
            case GraphicsRow.MirrorHaze: t.MirrorHaze = f.MirrorHaze; break;
            case GraphicsRow.RadarSweep: t.RadarSweep = f.RadarSweep; break;
            case GraphicsRow.MirrorAa: t.MirrorAa = f.MirrorAa; break;
            case GraphicsRow.AntiAliasing: t.Graphics[0x8] = f.Graphics[0x8]; t.Smaa = f.Smaa; break;
            case GraphicsRow.VSync: t.VSync = f.VSync; break;
            case GraphicsRow.MaxFps: t.MaxFps = f.MaxFps; break;
            case GraphicsRow.RenderScale: t.RenderScale = f.RenderScale; break;
            case GraphicsRow.Renderer: t.Renderer = f.Renderer; break;
            case GraphicsRow.ShowFps: t.DevFps = f.DevFps; break;
            // the texture packs' sizes, 0 for the originals
            case GraphicsRow.WorldTextures: t.WorldTextures = f.WorldTextures; break;
            case GraphicsRow.CarTextures: t.CarTextures = f.CarTextures; break;
            case GraphicsRow.Vegetation: t.Vegetation = f.Vegetation; break;
            case GraphicsRow.AmbientOcclusion: t.AmbientOcclusion = f.AmbientOcclusion; break;
            case GraphicsRow.Haze: t.Haze = f.Haze; break;
            case GraphicsRow.Glow: t.Glow = f.Glow; break;
            case GraphicsRow.Reflections: t.Reflections = f.Reflections; break;
            case GraphicsRow.FieldOfView: t.FieldOfView = f.FieldOfView; break;
            case GraphicsRow.HoodGloss: t.HoodGloss = f.HoodGloss; break;
            case GraphicsRow.Garage3D: t.Garage3D = f.Garage3D; break;
            case GraphicsRow.MenuWidth: t.MenuWide = f.MenuWide; break;
            case GraphicsRow.SmokeLighting: t.SmokeLighting = f.SmokeLighting; break;
            case GraphicsRow.SmokeLinger: t.SmokeSeconds = f.SmokeSeconds; break;
            case GraphicsRow.GunSmoke: t.GunSmoke = f.GunSmoke; break;
            case GraphicsRow.OwnSmoke: t.OwnSmokeEngine = f.OwnSmokeEngine; break;
            case GraphicsRow.HeatShimmer: t.HeatShimmer = f.HeatShimmer; break;
            case GraphicsRow.HeatStrength: t.HeatStrength = f.HeatStrength; break;
            case GraphicsRow.TerrainShadows: t.TerrainShadows = f.TerrainShadows; break;
            case GraphicsRow.RoadDetail: t.RoadDetail = f.RoadDetail; t.RoadDetailStrong = f.RoadDetailStrong; break;
            // one row: off, the original's 3D card or its software renderer
            case GraphicsRow.Look1997: t.Look1997 = f.Look1997; t.SoftwareRenderer = f.SoftwareRenderer; break;
            case GraphicsRow.PaletteGrade: t.PaletteGrade = f.PaletteGrade; break;
            // one row over [port] lighting_calibration's words (LightingRow)
            case GraphicsRow.Lighting: t.LightingCalibration = f.LightingCalibration; t.LightingFilmic = f.LightingFilmic; t.LightingSunlit = f.LightingSunlit; break;
            case GraphicsRow.CrashBlur: t.CrashBlur = f.CrashBlur; break;
            case GraphicsRow.MotionBlur: t.MotionBlur = f.MotionBlur; break;
            case GraphicsRow.Clouds: t.Clouds = f.Clouds; break;
            // derived from its rows, each copied by its own page (QualityPreset.Copy copies them for the pad's row)
            case GraphicsRow.Quality: break;
        }
    }
}

/// <summary>
/// Where a Graphic Detail page's rows, its page entries and its frame-rate line go, on the shell's sheet (its fourteen ruled lines, 23 px
/// apart from y 118, the original's row pitch, the buttons on the foot line at y 438) and on the in-game pad (its rows 1 to 14, the
/// buttons on pairs 15 to 17). Rows that outnumber their lines scroll (a list over the first lines; <see cref="ScrollRows{T}"/>, the
/// pad's scrolling rows): every page fits today, so the list is a fallback. Pure, so the tests check every page at every row count.
/// </summary>
public static class GraphicsLayout
{
    public const int ListY = 118, LineH = 23, ButtonY = 438;
    /// <summary>The ruled lines' x span (a row's tooltip zone, its label and value).</summary>
    public const int RowX0 = 200, RowX1 = 462;
    public static int LineY(int line) => ListY + LineH * line;

    /// <summary>The pad's rows (pairs 1..14) and its buttons' pairs (Done, Cancel, Reset).</summary>
    public const int PadRows = 14;
    public static readonly int[] PadButtons = [15, 16, 17];

    /// <summary>
    /// A page's places: its rows on <see cref="Shown"/> lines (or pad rows) from <see cref="First"/>, scrolling when there are more
    /// (<see cref="Scrolls"/>), each page entry's line and the frame-rate line (-1: none).
    /// </summary>
    public readonly record struct Place(int First, int Shown, bool Scrolls, int[] Entries, int Fps)
    {
        /// <summary>The line (or pad row) row k shows on at scroll 0; -1 when it is scrolled out of view.</summary>
        public int LineOf(int k) => k < Shown ? First + k : -1;
    }

    /// <summary>
    /// The shell's sheet: the entries from <see cref="GraphicsPages.FirstEntryLine"/> (line 0: the sheet has no rows), a page's rows from
    /// line 1 under its name, with a blank line over the frame-rate line on the last (<paramref name="fps"/>, [port] menu_fps).
    /// </summary>
    public static Place Shell(int page, int rows, bool fps)
    {
        int last = GraphicsPages.Lines - 1;
        if (page == GraphicsPages.Sheet)
        {
            int room = GraphicsPages.FirstEntryLine;
            var entries = Enumerable.Range(GraphicsPages.FirstEntryLine, GraphicsPages.Names.Length - GraphicsPages.FirstPage).ToArray();
            return new(0, Math.Min(rows, room), rows > room, entries, fps && entries[^1] < last ? last : -1);
        }
        int pageRoom = GraphicsPages.Lines - GraphicsPages.FirstRowLine - (fps ? 2 : 0);
        return new(GraphicsPages.FirstRowLine, Math.Min(rows, pageRoom), rows > pageRoom, [], fps ? last : -1);
    }

    /// <summary>
    /// The in-game pad: the sheet's entries from row 1 (under its rows and a blank row, had it rows), the frame-rate line on row 14; a page's rows from row 1
    /// (its name is the pad's title), the frame-rate line on row 14.
    /// </summary>
    public static Place Pad(int page, int rows, bool fps)
    {
        int entries = page == GraphicsPages.Sheet ? GraphicsPages.Names.Length - GraphicsPages.FirstPage : 0;
        int room = PadRows - (fps ? 1 : 0) - (entries > 0 ? entries + 1 : 0);
        int shown = Math.Min(rows, room);
        // the entries from row 1 on a sheet without rows (the fork's), else under a blank row under them
        return new(1, shown, rows > room, [.. Enumerable.Range(shown > 0 ? 1 + shown + 1 : 1, entries)], fps ? PadRows : -1);
    }
}

/// <summary>
/// Visibility Range: the original's row, over the port's [port] draw_distance. The original's values are Near, Med. and Far
/// (grxdet1.map's third item, its value names at 0x5a60e0; options byte +0xa): Near clipped at 150 m, Med. and Far both at the
/// mission's own far distance (600 in every mission). The port has that 600 m clip, shown as Far, and its own 20 km, Max*; no Near.
/// With no key the value follows the look, and the row shows the look's.
/// </summary>
public static class VisibilityRange
{
    /// <summary>
    /// Indexed by DrawDistance's setting: Original (600 m) is the original's Far, DrawDistance.Far (20 km) the port's Max, DrawDistance.Faded
    /// the patch kit's 2300 m faded into the horizon (2.3 km).
    /// </summary>
    public static readonly string[] Names = ["Far", "Max" + ShellSettings.PortMark, "2.3 km" + ShellSettings.PortMark];

    /// <summary>A click's order, nearest first: Far, 2.3 km, Max.</summary>
    private static readonly int[] Order = [I76.Formats.Imaging.DrawDistance.Original, I76.Formats.Imaging.DrawDistance.Faded, I76.Formats.Imaging.DrawDistance.Far];

    public static int Index(ShellSettings s, bool look1997) => I76.Formats.Imaging.DrawDistance.Resolve(s.DrawDistanceChoice, look1997);

    /// <summary>A click: the next value outward (Max goes back to Far), written as a choice (which then holds in either look).</summary>
    public static void Step(ShellSettings s, bool look1997) => s.DrawDistanceChoice = Order[(System.Array.IndexOf(Order, Index(s, look1997)) + 1) % Order.Length];

    /// <summary>A value picked on the pad: written only when it is not what shows, so an untouched row keeps following the look.</summary>
    public static void Put(ShellSettings s, bool look1997, int v) { if (Index(s, look1997) != v) s.DrawDistanceChoice = v; }
}

/// <summary>
/// World Textures and Car &amp; Dash Textures: the texture pack in two rows ([port] world_textures and car_textures), each the size its
/// textures are drawn at or 1997, the install's own (the original's, so unmarked). World Textures is 1997 or 4x* (the ground, the
/// buildings, the props and the sky); Car &amp; Dash Textures is 1997, 4x* or 8x* (the cars and the cockpit's own art, the dash, its
/// gauges and panels: one row, since the cars' 8x is tens of megabytes and the dash's half a gigabyte), the 8x when tex-world-8x is
/// beside the 4x. Shown when a pack of any kind was found: no pack, no rows. A size the file names that the row does not offer (a 2x
/// or 3x, an 8x whose folder has gone) shows as itself in the 4x's place until the row is stepped. The defaults (ShellSettings.HdDefault,
/// HdTextures.FirstStart) are 4x and 8x, the 8x only where the dash's half gigabyte fits; Reset puts them back. Both going to or from
/// 1997 swaps the pictures at once; a size applies from the next mission.
/// </summary>
public static class TextureRow
{
    /// <summary>The install's own textures: the original's, unmarked.</summary>
    public const string Original = "1997";
    /// <summary>The size the pack is drawn at by default, and the larger one Car &amp; Dash Textures offers when its folder is there.</summary>
    public const int Size = I76.Formats.Shell.HdPackFolders.DefaultSize, Large = 8;

    public static string Label(GraphicsRow r) => r == GraphicsRow.WorldTextures ? "World Textures" : "Car & Dash Textures";

    /// <summary>The rows are shown when a pack was found (<paramref name="available"/>: the sizes whose folders are there; <paramref name="anyPack"/>: a plain folder or a zip too).</summary>
    public static bool Offered(int[] available, bool anyPack) => anyPack || available.Length > 0;

    /// <summary>
    /// The sizes a row steps through (0 the originals): World 1997 and 4x; Car &amp; Dash the 8x too when its pack is there, 1997 and 8x
    /// alone when the 8x is there without the 4x (it holds every car and cockpit texture; its 4x would be the 8x read again).
    /// </summary>
    public static int[] Sizes(GraphicsRow r, int[] available) =>
        r != GraphicsRow.CarTextures || !available.Contains(Large) ? [0, Size]
        : available.Any(s => s != Large) ? [0, Size, Large] : [0, Large];

    public static int SizeOf(ShellSettings s, GraphicsRow r) => r == GraphicsRow.WorldTextures ? s.WorldTextures : s.CarTextures;

    public static string Word(int size) => size == 0 ? Original : $"{size}x" + ShellSettings.PortMark;

    /// <summary>The value shown: the size's place among <see cref="Sizes"/>, a size not among them in the 4x's.</summary>
    public static int Index(ShellSettings s, GraphicsRow r, int[] available)
    {
        int i = Array.IndexOf(Sizes(r, available), SizeOf(s, r));
        return i >= 0 ? i : 1;
    }

    /// <summary>The row's words: the sizes', the 4x's place showing a size set by hand (3x*) until the row is stepped.</summary>
    public static string[] Names(ShellSettings s, GraphicsRow r, int[] available)
    {
        var sizes = Sizes(r, available);
        var names = sizes.Select(Word).ToArray();
        if (Array.IndexOf(sizes, SizeOf(s, r)) < 0) names[1] = Word(SizeOf(s, r));
        return names;
    }

    /// <summary>A value picked: nothing when it is what shows (a size set by hand stays until the row is changed).</summary>
    public static void Put(ShellSettings s, GraphicsRow r, int[] available, int v)
    {
        if (Index(s, r, available) == v) return;
        int size = Sizes(r, available)[v];
        if (r == GraphicsRow.WorldTextures) s.WorldTextures = size; else s.CarTextures = size;
    }

    /// <summary>A click: the next size, past the last back to 1997.</summary>
    public static void Step(ShellSettings s, GraphicsRow r, int[] available) => Put(s, r, available, (Index(s, r, available) + 1) % Sizes(r, available).Length);
}

/// <summary>
/// Menu Width ([port] menu_width): with the widescreen menu pack installed (tex-menu-wide, WideMenus), Wide* draws the pack's sides
/// beside the menu pages in a window wider than 4:3 (the default) and 4:3 the pages alone between bars, as without the pack. Shown
/// only with the pack. The pages, their hotspots and everything on them stay where they are either way; the 1997 look is unchanged.
/// </summary>
public static class MenuWidthRow
{
    public static readonly string[] Names = ["4:3", "Wide" + ShellSettings.PortMark];
    public const string Label = "Menu Width";

    public static bool Offered(bool packInstalled) => packInstalled;
    public static int Index(ShellSettings s) => s.MenuWide ? 1 : 0;
    public static void Put(ShellSettings s, int v) => s.MenuWide = v != 0;
    public static void Step(ShellSettings s) => s.MenuWide = !s.MenuWide;

    /// <summary>The file's word: "4:3" turns it off; anything else (or none) is Wide.</summary>
    public static bool FromFile(string? word) => word?.Trim() != "4:3";
    public static string Word(bool wide) => wide ? "wide" : "4:3";
}

/// <summary>
/// Clouds (upstream's [port] clouds, <see cref="I76.Formats.Imaging.CloudNoise"/>): the modern look's sky, Flat (the sky texture's
/// clouds on the dome, as the original paints them) or Volumetric* (a layer of clouds lit in the world, drawn from the sky texture's
/// colours). The 1997 look keeps its dome either way.
/// </summary>
public static class CloudsRow
{
    public static readonly string[] Names = ["Flat", "Volumetric" + ShellSettings.PortMark];
    public static int Index(ShellSettings s) => Math.Clamp(s.Clouds, 0, 1);
}
