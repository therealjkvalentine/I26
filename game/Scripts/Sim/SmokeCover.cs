namespace I76.Game.Sim;

/// <summary>
/// I76_SMOKE_STATS=1's "smoke cover" line: how much of the main view the smoke layer covers, read back from the layer's targets
/// every two seconds (SmokeLayer.Render): the mean opacity over the screen and over its centre (the middle third each way: the
/// windscreen from the cockpit), the share of the screen over half and over nine tenths opaque, and the peak (the densest 3x3
/// patch of layer pixels: by a smoking car, its source). The opacity is the one the composite lays over the scene
/// (<paramref name="opacity"/> from the layer pixel's colour and distance targets). No engine: the tests check it.
/// </summary>
public static class SmokeCover
{
    public readonly record struct Stats(float Mean, float Centre, float Over50, float Over90, float Peak);

    /// <summary>
    /// The cover of a layer of <paramref name="w"/> x <paramref name="h"/> pixels from its two targets as RGBA half floats
    /// (<paramref name="t0"/> the colour, <paramref name="t1"/> the distance), each pixel's opacity by <paramref name="opacity"/> (t0, t1).
    /// </summary>
    public static Stats Measure(ReadOnlySpan<byte> t0, ReadOnlySpan<byte> t1, int w, int h, Func<System.Numerics.Vector4, System.Numerics.Vector4, float> opacity)
    {
        if (w <= 0 || h <= 0 || t0.Length < w * h * 8) return default;
        var a = new float[w * h];
        double sum = 0, centre = 0;
        int over50 = 0, over90 = 0, nc = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                var c0 = Pixel(t0, i);
                var c1 = t1.Length >= (i + 1) * 8 ? Pixel(t1, i) : default;
                float o = Math.Clamp(opacity(c0, c1), 0f, 1f);
                a[i] = o;
                sum += o;
                if (o > 0.5f) over50++;
                if (o > 0.9f) over90++;
                if (x >= w / 3 && x < w - w / 3 && y >= h / 3 && y < h - h / 3) { centre += o; nc++; }
            }
        float peak = 0f;
        for (int y = 1; y < h - 1; y++)
            for (int x = 1; x < w - 1; x++)
            {
                float s = 0f;
                for (int j = -1; j <= 1; j++) for (int k = -1; k <= 1; k++) s += a[(y + j) * w + x + k];
                peak = MathF.Max(peak, s / 9f);
            }
        float n = w * h;
        return new((float)(sum / n), nc > 0 ? (float)(centre / nc) : 0f, over50 / n, over90 / n, peak);
    }

    private static System.Numerics.Vector4 Pixel(ReadOnlySpan<byte> t, int i)
    {
        int o = i * 8;
        return new((float)BitConverter.ToHalf(t.Slice(o, 2)), (float)BitConverter.ToHalf(t.Slice(o + 2, 2)), (float)BitConverter.ToHalf(t.Slice(o + 4, 2)), (float)BitConverter.ToHalf(t.Slice(o + 6, 2)));
    }

    public static string Line(Stats s) =>
        $"smoke cover: mean {s.Mean:0.000}, centre {s.Centre:0.000}, over 50% {s.Over50 * 100f:0.0}% of the screen, over 90% {s.Over90 * 100f:0.0}%, peak {s.Peak:0.000}";
}
