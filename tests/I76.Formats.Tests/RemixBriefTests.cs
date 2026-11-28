using I76.Formats.Audio;
using I76.Formats.Remix;
using I76.Formats.Vfs;
using Xunit;

namespace I76.Formats.Tests;

/// <summary>Roguetrip briefings (docs/remix-missions.md "Briefings"): the phrase table, the plan from a job's notes, the transmissions' names and audio.</summary>
public class RemixBriefTests
{
    [Fact]
    public void TheTableHoldsTaurusAndSkeeterPhrasesAndNumbersOnly()
    {
        var ps = RemixBrief.Phrases;
        Assert.True(ps.Count > 50);
        Assert.Equal(ps.Count, ps.Select(p => p.Id).Distinct().Count());
        Assert.Equal(ps.Count, ps.Select(p => p.Voice + ":" + p.Key).Distinct().Count());
        foreach (var p in ps)
        {
            Assert.Contains(p.Voice, new[] { "taurus", "skeeter" });     // Jade is dead by Groove's time
            Assert.Matches(@"^(taurus|skeeter)-b\d+$", p.Id);
            Assert.Contains(p.Rating, new[] { "good", "okay", "bad", "unrated" });
            Assert.False(string.IsNullOrWhiteSpace(p.Text));
            var (pieces, total, gain) = p.Recipe;
            Assert.NotEmpty(pieces);
            Assert.True(total > 0 && gain > 0, p.Id);
            Assert.All(pieces, q => Assert.True(RemixVoice.Data.Clips.ContainsKey(q.Game + ":" + q.Clip), q.Clip));
            if (p.Line is { } id)
            {
                var l = RemixVoice.ById(id)!;
                Assert.Null(l.SilenceFrom);                                // a transmission keeps each phrase whole
                Assert.Equal(l.Rating == "good" ? "good" : "unrated", p.Rating);
            }
        }
        // the owner has rated none of the new phrases yet: only lines already rated good are said by default
        Assert.All(ps.Where(p => p.Rating == "good"), p => Assert.NotNull(p.Line));
    }

    [Fact]
    public void ATransmissionIsASpokenLineByItsName()
    {
        var seq = new[] { RemixBrief.Of("taurus", "open.listen_up")!, RemixBrief.Of("taurus", "where.of_here_west")!, RemixBrief.Of("taurus", "expect.civilians")! };
        var name = RemixBrief.Name(seq);
        Assert.StartsWith("rxbt@", name);
        var l = RemixVoice.Of(name + ".WAV")!;
        Assert.Same(l, RemixVoice.Of(name));
        Assert.Equal(name, l.Sound);
        Assert.Equal("taurus", l.Voice);
        Assert.Equal(string.Join(" ", seq.Select(p => p.Text)), l.Text);
        Assert.Equal(name, I76.Sim.Missions.CbRadio.Queued(name));        // kept whole in the CB queue
        // its length: the phrases one after another at a sentence's pause, from the table's numbers only
        int lead = RemixVoice.Data.Lead, gap = (int)(RemixBrief.Gap * 11025), tail = (int)(RemixBrief.Tail * 11025);
        int expect = seq.Select(p => p.Recipe.Total).Aggregate(0, (pos, t) => pos == 0 ? t - tail : pos + gap - lead + t - tail) + tail;
        Assert.Equal(expect, l.Total);
        Assert.True(RemixVoice.Seconds(l) > l.Total / 11025f);
        Assert.Null(RemixVoice.Of("rxbt@99999"));
        Assert.DoesNotContain('.', name);
        Assert.Null(RemixVoice.Of("rxbj@1"));
    }

    /// <summary>
    /// 300 rolled jobs: by default a briefing says only phrases rated good and never a line the job says elsewhere; with every phrase
    /// the most jobs get one, and every compass word said is one the notes give for that place.
    /// </summary>
    [Fact]
    public void BriefingsSayWhatTheNotesSay()
    {
        var tables = RemixNodes.Builtin();
        int briefed = 0, briefedAll = 0;
        for (int seed = 1; seed <= 300; seed++)
        {
            var map = tables[(seed - 1) % tables.Count];
            var spec = RemixDirector.Roll(seed, new RemixDirector.JobAsk { Tables = tables, Map = map.Base });
            var names = spec.Radio.Start.Where(n => n.StartsWith("rxb", StringComparison.Ordinal)).ToList();
            if (names.Count > 0) briefed++;
            var said = spec.Voice.Where(v => v.Line is not null).Select(v => v.Line!).ToHashSet();
            foreach (var n in names)
            {
                var l = RemixVoice.Of(n)!;
                Assert.Equal(l.Text, spec.Radio.Words[n]);
                foreach (var num in n[5..].Split('_'))
                {
                    var p = RemixBrief.ById(l.Voice + "-b" + num)!;
                    Assert.Equal("good", p.Rating);
                    Assert.True(p.Line is null || !said.Contains(p.Line), $"seed {seed}: {p.Line} twice");
                }
            }
            // every phrase not rated bad: what a briefing would be once the owner approves them
            var f = RemixBrief.FactsOf(spec);
            var seq = RemixBrief.Plan(f, p => p.Rating != "bad");
            if (seq.Count == 0) continue;
            briefedAll++;
            Assert.DoesNotContain(seq, p => p.Voice is not ("taurus" or "skeeter"));
            Assert.Equal(seq[^1].Voice == "taurus" ? "sign.over" : seq[^1].Key, seq[^1].Key);
            foreach (var p in seq)
            {
                string? dir = new[] { "north", "south", "east", "west" }.FirstOrDefault(d => p.Key.EndsWith("_" + d, StringComparison.Ordinal));
                if (dir is null) continue;
                string? of = p.Slot switch { "where" => f.PlaceDir, "out" or "where_me" => f.FriendDir, "job" => f.FromDir, _ => null };
                Assert.True(of is not null && of.Contains(dir, StringComparison.Ordinal), $"seed {seed}: {p.Key} for {of}");
            }
        }
        Assert.True(briefedAll >= 270, $"{briefedAll} of 300 with every phrase");
        Assert.True(briefed < briefedAll, $"{briefed} by default");
    }

    [Fact]
    public void TheSameSeedBriefsTheSame()
    {
        var a = RemixDirector.Roll(58, new RemixDirector.JobAsk { Map = "t01" });
        var b = RemixDirector.Roll(58, new RemixDirector.JobAsk { Map = "t01" });
        Assert.Equal(a.Radio.Start, b.Radio.Start);
        Assert.Equal(RemixBrief.Plan(RemixBrief.FactsOf(a), p => true).Select(p => p.Id), RemixBrief.Plan(RemixBrief.FactsOf(b), p => true).Select(p => p.Id));
    }

    /// <summary>
    /// Transmissions against the splice work's reference (briefings/make_refs.py over render_recipe.py), I76_BRIEF_REF holding its
    /// renders (NAME-plain.wav, NAME-radio.wav; never in the repository): plain sample for sample, the radio within 1.5 dB a 50 ms window.
    /// </summary>
    [NitroFact]
    public void TransmissionsMatchTheReference()
    {
        if (Environment.GetEnvironmentVariable("I76_BRIEF_REF") is not { Length: > 0 } refDir || !Directory.Exists(refDir)) return;
        var src = new RemixVoice.Source(TestInstall.Vfs, new AssetVfs(new GameInstall(NitroFactAttribute.Dir!)));
        int n = 0;
        foreach (var f in Directory.GetFiles(refDir, "rxb*-plain.wav"))
        {
            var name = Path.GetFileName(f)[..^"-plain.wav".Length];
            var l = RemixVoice.Of(name)!;
            var plain = RemixVoice.Plain(l, src.Clip)!;
            var radio = RemixVoice.Render(l, src)!;
            var (rp, rr) = (RemixVoiceTestsIo.Read16(f), RemixVoiceTestsIo.Read16(Path.Combine(refDir, name + "-radio.wav")));
            Assert.Equal(rp.Length, plain.Length);
            Assert.Equal(rr.Length, radio.Length);
            double snr = RemixVoiceTestsIo.Snr(rp, RemixVoiceTestsIo.Quant(plain));
            Assert.True(l.Pieces.Any(p => p.Match is not null) ? snr > 20 : snr > 90, $"{name} plain {snr:0.0} dB");
            Assert.True(RemixVoiceTestsIo.Windows(rr, RemixVoiceTestsIo.Quant(radio)) < 1.5, $"{name} radio");
            n++;
        }
        Assert.True(n > 0);
    }
}

internal static class RemixVoiceTestsIo
{
    public static double[] Quant(double[] x) => x.Select(v => (short)(Math.Clamp(v, -1, 1) * 32767) / 32768.0).ToArray();

    public static double Snr(double[] r, double[] x)
    {
        double s = 0, d = 0;
        for (int i = 0; i < r.Length; i++) { s += r[i] * r[i]; d += (r[i] - x[i]) * (r[i] - x[i]); }
        return 10 * Math.Log10(s / Math.Max(d, 1e-20));
    }

    public static double Windows(double[] r, double[] x)
    {
        const int w = 551;
        double worst = 0;
        for (int a = 0; a + w <= r.Length; a += w)
        {
            double er = 0, ex = 0;
            for (int i = a; i < a + w; i++) { er += r[i] * r[i]; ex += x[i] * x[i]; }
            double dr = 10 * Math.Log10(er / w + 1e-18), dx = 10 * Math.Log10(ex / w + 1e-18);
            if (dr > -45) worst = Math.Max(worst, Math.Abs(dr - dx));
        }
        return worst;
    }

    public static double[] Read16(string path)
    {
        var b = File.ReadAllBytes(path);
        int p = 12;
        while (p + 8 <= b.Length && !(b[p] == 'd' && b[p + 1] == 'a' && b[p + 2] == 't' && b[p + 3] == 'a')) p += 8 + BitConverter.ToInt32(b, p + 4);
        int n = BitConverter.ToInt32(b, p + 4) / 2;
        var x = new double[n];
        for (int i = 0; i < n; i++) x[i] = BitConverter.ToInt16(b, p + 8 + 2 * i) / 32768.0;
        return x;
    }
}
