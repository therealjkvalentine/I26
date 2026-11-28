using Godot;
using I76.Formats.Imaging;

namespace I76.Game.Shell;

/// <summary>
/// The offer's notes on the in-game notepad (the modern look; docs/remix-missions.md "The choice map"): the page of Groove's pad the
/// objectives are read on in a mission (N: ZNPD6101, MissionPicture), cut from the player's install at run time (never shipped) and
/// made to the slip's size: its spiral binding down the left side at a fixed size, repeated ring by ring for a taller slip, and its
/// paper stretched to the rest (the hand that holds it in the mission painted out with the paper above it). An HD menu pack's
/// upscale of the pad is used where the player has one. A soft shadow is baked round it so it stands off the map under it.
/// </summary>
public static class RoguetripNotepad
{
    /// <summary>The spiral's width on the slip, shell pixels (the slip's writing starts right of it: RoguetripLayout.NotepadPadLeft).</summary>
    public const float Spiral = 11;
    /// <summary>Texels a shell pixel the page is made at; the shadow's margin round it, shell pixels.</summary>
    public const int K = 4, Margin = 4;
    public const string Stem = "ZNPD6101";

    // the pad on the 640 x 480 art: the page (its paper from the spiral to the right edge's shading, top to bottom), the spiral's strip,
    // one ring's height (measured: 17 px), where the hand covers it (from x 330, y 250: painted from row 240), the left edge of the paper
    private const int PageX0 = 60, PageX1 = 566, PageY0 = 84, PageY1 = 394, StripX0 = 16, StripX1 = 64, Ring = 17, RingFrom = 120;
    private const int HandX = 330, HandY = 250, CleanRow = 240;
    // the page's rows: its top edge to 96, its plain middle to 250 (above the hand), its foot from 370 (the bottom edge's crumple)
    private const int TopTo = 96, MidTo = 250, FootFrom = 370, EdgeFrom = 540;

    private static (byte[] Px, int W, int H, float U)? _art;
    private static bool _tried;
    private static readonly Dictionary<(int, int), ImageTexture> Made = [];

    /// <summary>The pad's art as RGBA (the HD pack's upscale if any, else the install's), null when the install has none.</summary>
    private static (byte[] Px, int W, int H, float U)? Art(Shell shell)
    {
        if (_tried) return _art;
        _tried = true;
        try
        {
            if (HdAssets.LoadImage(HdAssets.Find(Stem)) is { } hd && hd.GetWidth() >= 640)
            {
                hd.Convert(Image.Format.Rgba8);
                return _art = (hd.GetData(), hd.GetWidth(), hd.GetHeight(), hd.GetWidth() / 640f);
            }
            var vfs = shell.Vfs;
            var res = new I76.Formats.Assembly.TextureResolver(vfs);
            if (res.FindByStem(Stem) is not { } member || res.Load(member) is not { } t || t.Width != 640) return null;
            // (the pad's colours are the same in every trip mission's palette; the first mission's, else the shell's own)
            var pal = vfs.TryRead("t01.act") is { } p ? new Palette(p) : vfs.TryRead("superpal.act") is { } q ? new Palette(q) : null;
            var rgba = TextureReader.ToRgba(t, pal);
            for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
            return _art = (rgba, t.Width, t.Height, 1f);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException)
        {
            GD.PrintErr($"roguetrip: the notepad's art: {ex.Message}");
            return null;
        }
    }

    /// <summary>Whether the notepad can be drawn (the install has the pad).</summary>
    public static bool Available(Shell shell) => Art(shell) is not null;

    /// <summary>The notepad page for a slip of w x h shell pixels, with its shadow's margin (<see cref="Margin"/>) round it; null without the art.</summary>
    public static ImageTexture? Page(Shell shell, int w, int h)
    {
        if (Made.TryGetValue((w, h), out var have)) return have;
        if (Art(shell) is not { } a || w < 20 || h < 20) return null;
        var img = Image.CreateFromData((w + 2 * Margin) * K, (h + 2 * Margin) * K, false, Image.Format.Rgba8, Compose(a.Px, a.W, a.H, a.U, w, h));
        img.GenerateMipmaps();
        return Made[(w, h)] = ImageTexture.CreateFromImage(img);
    }

    /// <summary>The art's colour at a point of the 640 x 480 art (bilinear), the hand painted out.</summary>
    private static (float R, float G, float B) At(byte[] px, int aw, int ah, float u, float x, float y)
    {
        // under the hand: the clean paper of the same column, shaded as the row's left part is (the bottom edge's darkening)
        float shade = 1;
        if (x >= HandX && y >= HandY)
        {
            float row = Lum(px, aw, ah, u, 200, y), clean = Lum(px, aw, ah, u, 200, CleanRow);
            shade = Math.Clamp(row / Math.Max(1, clean), 0, 1.1f);
            y = CleanRow;
        }
        float sx = x * u - 0.5f, sy = y * u - 0.5f;
        int x0 = Math.Clamp((int)MathF.Floor(sx), 0, aw - 2), y0 = Math.Clamp((int)MathF.Floor(sy), 0, ah - 2);
        float fx = Math.Clamp(sx - x0, 0, 1), fy = Math.Clamp(sy - y0, 0, 1);
        float C(int c) => (px[(y0 * aw + x0) * 4 + c] * (1 - fx) + px[(y0 * aw + x0 + 1) * 4 + c] * fx) * (1 - fy)
                        + (px[((y0 + 1) * aw + x0) * 4 + c] * (1 - fx) + px[((y0 + 1) * aw + x0 + 1) * 4 + c] * fx) * fy;
        return (C(0) * shade, C(1) * shade, C(2) * shade);
    }

    private static float Lum(byte[] px, int aw, int ah, float u, float x, float y)
    {
        int xi = Math.Clamp((int)(x * u), 0, aw - 1), yi = Math.Clamp((int)(y * u), 0, ah - 1), o = (yi * aw + xi) * 4;
        return 0.3f * px[o] + 0.59f * px[o + 1] + 0.11f * px[o + 2];
    }

    /// <summary>The page at the slip's size (straight alpha), its shadow round it.</summary>
    private static byte[] Compose(byte[] px, int aw, int ah, float u, int w, int h)
    {
        int W = (w + 2 * Margin) * K, H = (h + 2 * Margin) * K, M = Margin * K;
        var o = new byte[W * H * 4];
        var cover = new float[W * H];
        float strip = Spiral * K, f = strip / (StripX1 - StripX0);   // texels per art pixel in the spiral
        float bodyX = strip * 0.55f;                                 // the paper's left edge, under the spiral's right half
        for (int y = 0; y < h * K; y++)
            for (int x = 0; x < w * K; x++)
            {
                float r = 0, g = 0, b = 0, a = 0;
                if (x >= bodyX)
                {
                    // the paper, stretched from the art's page (left of the hand) to the slip
                    // its rows: the top edge, the clean middle of the page stretched, the bottom edge's last few rows (its crumple not stretched)
                    // its columns: the page stretched, its right edge's shading kept to the last 4 px (not under the writing)
                    float edgeW = 4f * K, xx = x + 0.5f, ay;
                    float ax = xx > w * K - edgeW ? EdgeFrom + (xx - (w * K - edgeW)) / edgeW * (PageX1 - EdgeFrom)
                        : PageX0 + (xx - bodyX) / (w * K - edgeW - bodyX) * (EdgeFrom - PageX0);
                    float top = 5f * K, foot = MathF.Min(h * K * 0.2f, 9f * K), yy = y + 0.5f;
                    if (yy < top) ay = PageY0 + yy / top * (TopTo - PageY0);
                    else if (yy > h * K - foot) ay = FootFrom + (yy - (h * K - foot)) / foot * (PageY1 - FootFrom);
                    else ay = TopTo + (yy - top) / (h * K - foot - top) * (MidTo - TopTo);
                    (r, g, b) = At(px, aw, ah, u, ax, ay);
                    a = 1;
                }
                if (x < strip)
                {
                    // the spiral at its own scale: the art's top rings, then ring after ring, then its foot (the strip's last rings)
                    float sy = (y + 0.5f) / f, total = (PageY1 - PageY0), slip = h * K / f;
                    float ay = sy < RingFrom - PageY0 ? PageY0 + sy
                        : slip - sy < PageY1 - (RingFrom + 4 * Ring) ? PageY1 - (slip - sy)
                        : RingFrom + (sy - (RingFrom - PageY0)) % (4 * Ring);
                    if (slip <= total) ay = PageY0 + sy;
                    float ax = StripX0 + (x + 0.5f) / f;
                    var (sr, sg, sb) = At(px, aw, ah, u, ax, ay);
                    // the dark behind the pad (and through its punched holes) is left out
                    float l = 0.3f * sr + 0.59f * sg + 0.11f * sb, sa = Math.Clamp((l - 34) / 26f, 0, 1);
                    float na = sa + a * (1 - sa);
                    if (na > 0)
                    {
                        r = (sr * sa + r * a * (1 - sa)) / na;
                        g = (sg * sa + g * a * (1 - sa)) / na;
                        b = (sb * sa + b * a * (1 - sa)) / na;
                    }
                    a = na;
                }
                int i = (y + M) * W + x + M;
                cover[i] = a;
                o[i * 4] = (byte)Math.Clamp(r, 0, 255); o[i * 4 + 1] = (byte)Math.Clamp(g, 0, 255); o[i * 4 + 2] = (byte)Math.Clamp(b, 0, 255);
            }
        // the shadow: the page's cover moved down and right and blurred (a box blur each way, twice), dark brown, under the page
        int dx = (int)(1.5f * K), dy = (int)(2f * K), rad = (int)(1.6f * K);
        var sh = new float[W * H];
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int sx = x - dx, sy = y - dy; if (sx >= 0 && sy >= 0) sh[y * W + x] = cover[sy * W + sx]; }
        for (int pass = 0; pass < 2; pass++) { sh = Blur(sh, W, H, rad, true); sh = Blur(sh, W, H, rad, false); }
        for (int i = 0; i < W * H; i++)
        {
            float a = cover[i], s = sh[i] * 0.45f * (1 - a), t = a + s;
            if (t <= 0) continue;
            o[i * 4] = (byte)Math.Clamp((o[i * 4] * a + 30 * s) / t, 0, 255);
            o[i * 4 + 1] = (byte)Math.Clamp((o[i * 4 + 1] * a + 22 * s) / t, 0, 255);
            o[i * 4 + 2] = (byte)Math.Clamp((o[i * 4 + 2] * a + 14 * s) / t, 0, 255);
            o[i * 4 + 3] = (byte)Math.Clamp(t * 255 + 0.5f, 0, 255);
        }
        return o;
    }

    private static float[] Blur(float[] src, int w, int h, int r, bool rows)
    {
        var d = new float[src.Length];
        int n = rows ? h : w, len = rows ? w : h;
        for (int j = 0; j < n; j++)
        {
            float acc = 0;
            int Idx(int t) => rows ? j * w + t : t * w + j;
            for (int t = -r; t <= r; t++) acc += src[Idx(Math.Clamp(t, 0, len - 1))];
            for (int t = 0; t < len; t++)
            {
                d[Idx(t)] = acc / (2 * r + 1);
                acc += src[Idx(Math.Min(len - 1, t + r + 1))] - src[Idx(Math.Max(0, t - r))];
            }
        }
        return d;
    }
}
