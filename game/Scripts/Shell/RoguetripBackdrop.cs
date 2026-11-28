using Godot;

namespace I76.Game.Shell;

/// <summary>
/// The player's road map as the whole background of ROGUETRIP's choice (the modern look; docs/remix-missions.md "A road map under the
/// region"): the same picture and control points as the atlas (<see cref="RoguetripAtlas"/>: remix/roguetrip-atlas.* and .txt in the
/// user folder, never shipped), in its own colours, behind the frame from edge to edge of the window. Registered by the control points
/// (the region's view to latitude and longitude, the fit to the picture), so the run's road and the offers' rings sit on the real
/// places; the part of the country around the sheet fills the window's sides at 16:9 and 21:9 (the shell's 640 x 480 is centred, its
/// paper made see-through: <see cref="ShellScreen.TransparentFrame"/>). Read and resampled off the main thread, kept beside the picture
/// (roguetrip-atlas.full1-*.png) so later sessions load it at once. Until it is ready, and without it, the paper sheet and the drawn map.
/// </summary>
public static class RoguetripBackdrop
{
    /// <summary>The shell's area the backdrop covers: the 640 x 480 sheet and 300 px each side (wider than 21:9's 1147).</summary>
    public static readonly RoguetripLayout.Box Extent = new(-300, 0, 1240, 480);
    /// <summary>Texels a shell pixel (3: 1:1 at 3440 x 1440; the scan's own detail is about 5 px a shell pixel).</summary>
    public const int Scale = 3;
    /// <summary>The picture's own colours, darkened this much (1 = as scanned) so the lettering over it reads.</summary>
    public const float Dim = 1f;

    private static System.Threading.Tasks.Task<(byte[] Rgba, int W, int H)?>? _job;
    private static ImageTexture? _tex;
    private static string? _from;

    public static RoguetripLayout.AtlasState State(string dir)
    {
        if (RoguetripAtlas.Files(dir) is not { } f) return RoguetripLayout.AtlasState.Absent;
        if (_from != f.Picture) { _from = f.Picture; _tex = null; _job = null; }
        _job ??= System.Threading.Tasks.Task.Run(() => Fit(Path.GetDirectoryName(f.Picture)!, f.Picture, f.Points));
        if (!_job.IsCompleted) return RoguetripLayout.AtlasState.Loading;
        return _job.IsCompletedSuccessfully && _job.Result is not null ? RoguetripLayout.AtlasState.Ready : RoguetripLayout.AtlasState.Failed;
    }

    /// <summary>
    /// Waits a little for the map to be read (a kept fit is a fraction of a second; a first fit from the scan takes longer and is not
    /// waited for): the screen's first drawing then has it, also under a pop-up that comes up at once (the run menu, the stale run's question).
    /// </summary>
    public static void Settle(string dir, int ms)
    {
        if (State(dir) == RoguetripLayout.AtlasState.Loading) _job?.Wait(ms);
    }

    public static ImageTexture? Texture(string dir)
    {
        if (State(dir) != RoguetripLayout.AtlasState.Ready) return null;
        if (_tex is not null) return _tex;
        var r = _job!.Result!.Value;
        var img = Image.CreateFromData(r.W, r.H, false, Image.Format.Rgba8, r.Rgba);
        img.GenerateMipmaps();
        return _tex = ImageTexture.CreateFromImage(img);
    }

    private static uint Fnv(string s)
    {
        uint h = 2166136261;
        foreach (char c in s) h = (h ^ c) * 16777619;
        return h;
    }

    /// <summary>The extent's part of the picture, each texel through the region's view and the fit, 2 x 2 bilinear samples; off the picture, clear.</summary>
    private static (byte[] Rgba, int W, int H)? Fit(string dir, string picture, string points)
    {
        int w = (int)Extent.W * Scale, h = (int)Extent.H * Scale;
        try
        {
            var info = new FileInfo(picture);
            string kept = Path.Combine(dir, $"{RoguetripAtlas.Picture}.full1-{info.Length}-{info.LastWriteTimeUtc.Ticks}-{w}x{h}-{Fnv(File.ReadAllText(points)):x8}-{Dim:0.00}.png");
            if (File.Exists(kept) && Image.LoadFromFile(kept) is { } done && done.GetWidth() == w && done.GetHeight() == h)
            {
                done.Convert(Image.Format.Rgba8);
                GD.Print($"roguetrip: backdrop {Path.GetFileName(picture)} (fitted before)");
                return (done.GetData(), w, h);
            }
            if (RoguetripLayout.AtlasFit.Parse(File.ReadAllText(points)) is not { } fit) { GD.PrintErr($"roguetrip: {points}: three control points or more needed"); return null; }
            var img = Image.LoadFromFile(picture);
            if (img is null || img.IsEmpty()) return null;
            img.Convert(Image.Format.Rgb8);
            int sw = img.GetWidth(), sh = img.GetHeight();
            var src = img.GetData();
            img.Dispose();
            var view = RoguetripLayout.View;
            var o = new byte[w * h * 4];
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    float r = 0, g = 0, b = 0, n = 0;
                    for (int j = 0; j < 2; j++)
                        for (int i = 0; i < 2; i++)
                        {
                            var (lat, lon) = view.Unproject(Extent.X + (x + 0.25 + 0.5 * i) / Scale, Extent.Y + (y + 0.25 + 0.5 * j) / Scale);
                            var (px, py) = fit.ToPicture(lat, lon);
                            px -= 0.5; py -= 0.5;
                            int x0 = (int)Math.Floor(px), y0 = (int)Math.Floor(py);
                            if (x0 < 0 || y0 < 0 || x0 + 1 >= sw || y0 + 1 >= sh) continue;
                            float fx = (float)(px - x0), fy = (float)(py - y0);
                            int a = (y0 * sw + x0) * 3, c = a + sw * 3;
                            r += (src[a] * (1 - fx) + src[a + 3] * fx) * (1 - fy) + (src[c] * (1 - fx) + src[c + 3] * fx) * fy;
                            g += (src[a + 1] * (1 - fx) + src[a + 4] * fx) * (1 - fy) + (src[c + 1] * (1 - fx) + src[c + 4] * fx) * fy;
                            b += (src[a + 2] * (1 - fx) + src[a + 5] * fx) * (1 - fy) + (src[c + 2] * (1 - fx) + src[c + 5] * fx) * fy;
                            n++;
                        }
                    if (n == 0) continue;
                    int k = (y * w + x) * 4;
                    o[k] = (byte)Math.Clamp(r / n * Dim + 0.5f, 0, 255);
                    o[k + 1] = (byte)Math.Clamp(g / n * Dim + 0.5f, 0, 255);
                    o[k + 2] = (byte)Math.Clamp(b / n * Dim + 0.5f, 0, 255);
                    o[k + 3] = (byte)(n * 255 / 4);
                }
            });
            GD.Print($"roguetrip: backdrop {Path.GetFileName(picture)} {sw}x{sh}, {fit.Points} points, fit within {fit.MedianMiss:0} px (median), {fit.MaxMiss:0} px (worst)");
            try { Image.CreateFromData(w, h, false, Image.Format.Rgba8, o).SavePng(kept); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return (o, w, h);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            GD.PrintErr($"roguetrip: backdrop not read: {ex.Message}");
            return null;
        }
    }
}

/// <summary>
/// The road map behind the whole window (under the frame, whose paper is see-through on the choice): a dark table where the picture
/// ends, the map, and soft shadows under the scrap and the notepad laid on it (their own pictures are over the frame).
/// </summary>
public partial class RoguetripBackdropLayer : Control
{
    public required Func<Texture2D?> Picture { get; init; }
    /// <summary>The papers laid on the map (shell pixels): each gets a soft shadow on it.</summary>
    public Func<IEnumerable<RoguetripLayout.Box>>? Papers { get; init; }
    /// <summary>The words set straight on the map (the title, the help line; shell pixels): a soft wash of paper under each, so they read.</summary>
    public Func<IEnumerable<RoguetripLayout.Box>>? Words { get; init; }
    public static readonly Color Wash = Color.Color8(244, 232, 200);

    public static readonly Color Table = Color.Color8(34, 28, 22);

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        if (Picture() is not { } tex) return;
        var size = GetViewportRect().Size;
        float s = Mathf.Min(size.X / ShellFrame.W, size.Y / ShellFrame.H);
        var off = (size - new Vector2(ShellFrame.W, ShellFrame.H) * s) / 2;
        DrawRect(new Rect2(Vector2.Zero, size), Table);
        var e = RoguetripBackdrop.Extent;
        DrawTextureRect(tex, new Rect2(off + new Vector2(e.X, e.Y) * s, new Vector2(e.W, e.H) * s), false);
        // the words' wash: the paper's colour, solid in the middle, fading out over 8 px
        foreach (var p in Words?.Invoke() ?? [])
            for (int i = 0; i < 8; i++)
            {
                float g = i;
                DrawRect(new Rect2(off + new Vector2(p.X - g, p.Y - g) * s, new Vector2(p.W + 2 * g, p.H + 2 * g) * s), new Color(Wash, i == 0 ? 0.7f : 0.1f));
            }
        // the papers' shadows: a few widening, fading rectangles a little down and right
        foreach (var p in Papers?.Invoke() ?? [])
            for (int i = 0; i < 6; i++)
            {
                float g = 0.6f + i * 0.9f;
                var r = new Rect2(off + new Vector2(p.X - g + 2.5f, p.Y - g + 3.5f) * s, new Vector2(p.W + 2 * g, p.H + 2 * g) * s);
                DrawRect(r, new Color(0.08f, 0.06f, 0.04f, 0.09f));
            }
    }
}
