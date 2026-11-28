using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using I76.Formats.Audio;

namespace I76.Formats.Remix;

/// <summary>One phrase of the briefings' grammar (src/I76.Formats/Remix/Voice/brief.json): our text, its slot, its recipe or line.</summary>
public sealed class BriefPhrase
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    /// <summary>taurus or skeeter.</summary>
    [JsonPropertyName("voice")] public string Voice { get; set; } = "";
    /// <summary>The grammar's key: slot, kind and fill ("job.intercept.take_out_truck", "where.of_here_west").</summary>
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("slot")] public string Slot { get; set; } = "";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    /// <summary>good (the owner rated it, or the spoken line it is, good), okay, bad or unrated.</summary>
    [JsonPropertyName("rating")] public string Rating { get; set; } = "";
    /// <summary>The spoken line of lines.json this phrase is (its recipe is that line's), or null.</summary>
    [JsonPropertyName("line")] public string? Line { get; set; }
    [JsonPropertyName("nitro")] public bool Nitro { get; set; }
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("gain")] public double Gain { get; set; } = 1;
    [JsonPropertyName("pieces")] public List<SplicePiece> Pieces { get; set; } = [];

    /// <summary>Its pieces are Nitro Pack takes (the 1998 session).</summary>
    [JsonIgnore] public bool IsNitro => Recipe.Pieces.Any(p => p.Game == "nitro");

    /// <summary>The recipe: its own, or the line's.</summary>
    [JsonIgnore] public (IReadOnlyList<SplicePiece> Pieces, int Total, double Gain) Recipe =>
        Line is { } id && RemixVoice.ById(id) is { } l ? (l.Pieces, l.Total, l.Gain) : (Pieces, Total, Gain);
}

/// <summary>
/// Roguetrip briefings (docs/remix-missions.md "Briefings"): each generated job opens with a spoken briefing over the radio, Taurus
/// saying what the notes say (the job, where its place lies, what to watch for, the way out) and the friend parked at the way out
/// saying where he is when it is Skeeter. A briefing is a few phrases of a small grammar, each spliced from the speaker's own game
/// audio (a recipe, as the spoken lines are), joined into one transmission per speaker a sentence's pause apart, with one CB
/// treatment over the whole. The phrase sequence is the job's facts read from its own notes (so it says nothing they do not) and
/// the phrases rated good; it is a sound name ("rxbt@3_17_40": the voice and the phrases), so every machine builds it from the
/// table and the simulation sees its length from the table's numbers alone. A job whose job sentence no good phrase says gets none
/// (its notes and the lettered radio stay as they were).
/// </summary>
public static class RemixBrief
{
    public sealed class Table
    {
        [JsonPropertyName("clips")] public Dictionary<string, uint> Clips { get; set; } = [];
        [JsonPropertyName("phrases")] public List<BriefPhrase> Phrases { get; set; } = [];
    }

    private static Table? _table;
    private static Dictionary<string, BriefPhrase>? _byKey, _byId;
    private static readonly Dictionary<string, VoiceLine?> Composites = new(StringComparer.OrdinalIgnoreCase);

    public static Table Data => _table ??= Load();
    public static IReadOnlyList<BriefPhrase> Phrases => Data.Phrases;

    private static Table Load()
    {
        using var s = typeof(RemixBrief).Assembly.GetManifestResourceStream("remix-voice/brief.json") ?? throw new RemixError("the briefing table is not embedded");
        return JsonSerializer.Deserialize<Table>(s) ?? throw new RemixError("an empty briefing table");
    }

    /// <summary>A phrase by voice and key ("taurus", "where.of_here_west").</summary>
    public static BriefPhrase? Of(string voice, string key) =>
        (_byKey ??= Phrases.ToDictionary(p => p.Voice + ":" + p.Key, StringComparer.Ordinal)).GetValueOrDefault(voice + ":" + key);

    public static BriefPhrase? ById(string id) => (_byId ??= Phrases.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase)).GetValueOrDefault(id);

    /// <summary>
    /// I76_ROGUE_BRIEF_ALL=1: every phrase not rated bad may be said (to hear the unrated ones in a job). A dev hook: it changes the
    /// rolled jobs' radio, so in co-op every machine must have the same.
    /// </summary>
    public static bool All { get; set; } = Environment.GetEnvironmentVariable("I76_ROGUE_BRIEF_ALL") == "1";

    /// <summary>A phrase a job may say: rated good (the default), or any not rated bad with <see cref="All"/>.</summary>
    public static bool Usable(BriefPhrase p) => p.Rating == "good" || (All && p.Rating != "bad");

    // ------------------------------------------------------------------ the job's facts, from its own notes

    /// <summary>What a briefing may say of a job: its words are the notes' own (compass words, distances, who waits where).</summary>
    public sealed record Facts(string Template, string? Target, bool Law, bool Civilians, bool Hurry,
        string? PlaceDir, double PlaceKm, string? FromDir, string? Friend, bool FriendAtStart, string? FriendDir);

    private static readonly Regex DirOfStart = new(@"([\d.]+) (km|m) (north|south|east|west|northeast|northwest|southeast|southwest) of the start", RegexOptions.CultureInvariant);
    private static readonly Regex ComesFrom = new(@"comes from the (north|south|east|west|northeast|northwest|southeast|southwest), ", RegexOptions.CultureInvariant);
    private static readonly Regex Target = new(@"(van|milk truck|bus|trucks|goods|pumps)", RegexOptions.CultureInvariant);
    private static readonly Regex Clock = new(@"\d+ s once the last one falls", RegexOptions.CultureInvariant);

    public static Facts FactsOf(RemixSpec spec)
    {
        string t = spec.Objective.Template, objs = string.Join("\n", spec.Text.Objectives);
        var notes = spec.Text.Notes;
        string? target = Target.Match(objs) is { Success: true } m ? (m.Groups[1].Value == "milk truck" ? "truck" : m.Groups[1].Value) : null;
        string? placeDir = null, fromDir = null, friend = null, friendDir = null;
        double placeKm = 1;
        bool atStart = false;
        foreach (var n in notes)
        {
            if (n.StartsWith("Taurus: ", StringComparison.Ordinal) || n.StartsWith("Skeeter: ", StringComparison.Ordinal))
            {
                friend = n[..n.IndexOf(':')];
                atStart = n.Contains("where you started", StringComparison.Ordinal) || n.Contains("where you waited", StringComparison.Ordinal);
                if (DirOfStart.Match(n) is { Success: true } d) friendDir = d.Groups[3].Value;
                continue;
            }
            if (placeDir is null && !n.StartsWith("Job", StringComparison.Ordinal) && DirOfStart.Match(n) is { Success: true } p)
            {
                placeDir = p.Groups[3].Value;
                double v = double.Parse(p.Groups[1].Value, CultureInfo.InvariantCulture);
                placeKm = p.Groups[2].Value == "m" ? v / 1000 : v;
            }
            if (ComesFrom.Match(n) is { Success: true } a) fromDir = a.Groups[1].Value;
        }
        bool hurry = t is "deliver" or "defend" || notes.Any(n => Clock.IsMatch(n));
        return new Facts(t, target, objs.Contains("the law", StringComparison.Ordinal), spec.Traffic is { Count: > 0 }, hurry,
            placeDir, placeKm, fromDir, friend, atStart, friendDir);
    }

    /// <summary>The compass words a direction may be said as: itself, or either half of a diagonal (each within 45 degrees).</summary>
    private static string[] Cardinal(string? d) => d switch
    {
        "north" or "south" or "east" or "west" => [d],
        "northeast" => ["north", "east"], "northwest" => ["north", "west"],
        "southeast" => ["south", "east"], "southwest" => ["south", "west"],
        _ => [],
    };

    // ------------------------------------------------------------------ the briefing

    /// <summary>
    /// The briefing's phrases in order, as (voice, key): Taurus opens and gives the job, where its place lies and how far, what to
    /// watch for and the clock; the way out is said by whoever waits there (Taurus, or Skeeter himself where he has a phrase for
    /// it); the last speaker signs off. Empty when no usable phrase says the job.
    /// </summary>
    public static List<BriefPhrase> Plan(Facts f, Func<BriefPhrase, bool>? usable = null)
    {
        usable ??= Usable;
        bool? nitro = null;   // the job sentence's recording session: the other phrases from the same one where they can be
        BriefPhrase? Pick(string voice, IEnumerable<string> keys)
        {
            var ks = keys.ToList();
            if (nitro is { } n) foreach (var k in ks) if (Of(voice, k) is { } p && usable(p) && p.IsNitro == n) return p;
            foreach (var k in ks) if (Of(voice, k) is { } p && usable(p)) return p;
            return null;
        }
        var seq = new List<BriefPhrase>();
        void Add(BriefPhrase? p) { if (p is not null) seq.Add(p); }
        string tg = f.Target ?? "";
        string[] job = f.Template switch
        {
            "tail" => ["job.tail.creepers", "job.tail.dont_follow", "job.tail.dont_lead"],
            "deliver" => ["job.deliver.get_goods", "job.deliver.get_stuff", "job.deliver.pick_it_up"],
            "intercept" => [$"job.intercept.take_out_{tg}", $"job.intercept.dont_let_{tg}", "job.intercept.dont_let_them"],
            "ambush" => [$"job.ambush.hit_{tg}", $"job.ambush.take_out_{tg}", "job.ambush.wait"],
            "escort" => [$"job.escort.stay_{tg}", $"job.escort.follow_{tg}", "job.escort.dont_let"],
            "raid" => ["job.raid.trucks", "job.raid.hit", "job.raid.every"],
            "defend" => ["job.defend.before", "job.defend.dont_let", "job.defend.hold"],
            _ => [],
        };
        if (f.Template == "tail" && f.Law) job = ["job.tail.cops", .. job];
        var said = Pick("taurus", job);
        if (said is null) return seq;
        nitro = said.IsNitro;
        Add(Pick("taurus", ["open.listen_up", "open.listen"]));
        Add(said);
        if (f.Template == "tail") Add(Pick("taurus", ["job.tail.shake", "job.tail.lose"]));
        if (f.Template == "ambush" && f.FromDir is { } fd) Add(Pick("taurus", Cardinal(fd).Select(d => $"job.ambush.from_{d}")));
        if (f.PlaceDir is { } pd)
        {
            Add(Pick("taurus", Cardinal(pd).SelectMany(d => new[] { $"where.of_here_{d}", $"where.head_{d}" })));
            Add(Pick("taurus", [f.PlaceKm <= 1.2 ? "far.not_far" : f.PlaceKm <= 2.4 ? "far.mile" : "far.couple"]));
        }
        if (f.Civilians) Add(Pick("taurus", ["expect.civilians"]));
        if (f.Hurry) Add(Pick("taurus", ["clock.hurry"]));
        if (f.Friend == "Taurus")
            Add(f.FriendAtStart ? Pick("taurus", ["out.get_on_back", "out.get_back_here"])
                : Pick("taurus", Cardinal(f.FriendDir).SelectMany(d => new[] { $"out.waiting_{d}", $"out.meet_us_{d}" })));
        else if (f.Friend == "Skeeter")
        {
            var k = f.FriendAtStart ? Pick("skeeter", ["me.here"]) ?? Pick("taurus", ["out.skeeter_waiting"])
                : Pick("skeeter", Cardinal(f.FriendDir).Select(d => $"me.of_your_20_{d}")) ?? Pick("taurus", Cardinal(f.FriendDir).Select(d => $"out.skeeter_{d}"));
            Add(k);
            if (k?.Voice == "skeeter") Add(Pick("skeeter", ["me.wait"]));
        }
        Add(seq[^1].Voice == "taurus" ? Pick("taurus", ["sign.over"]) : Pick("skeeter", ["sign.over_out", "sign.on_it"]));
        return seq;
    }

    /// <summary>The phrases as transmissions: a run of one speaker's phrases is one transmission.</summary>
    public static List<List<BriefPhrase>> Transmissions(IReadOnlyList<BriefPhrase> seq)
    {
        var o = new List<List<BriefPhrase>>();
        foreach (var p in seq)
            if (o.Count > 0 && o[^1][0].Voice == p.Voice) o[^1].Add(p);
            else o.Add([p]);
        return o;
    }

    /// <summary>A transmission's sound name: "rxb", the voice's letter, "@", its phrases' numbers ("rxbt@3_17_40"). The '@' keeps it whole in the CB queue; no '.' (a script's sound key).</summary>
    public static string Name(IReadOnlyList<BriefPhrase> t) =>
        "rxb" + t[0].Voice[0] + "@" + string.Join("_", t.Select(p => p.Id[(p.Id.IndexOf("-b", StringComparison.Ordinal) + 2)..]));

    /// <summary>
    /// The opening's briefing put on the job's radio: each transmission's sound first in the start's lines, its words for the
    /// lettering. Phrases that are a spoken line the job already says elsewhere are left out (no line twice in a job).
    /// </summary>
    public static List<string> Apply(RemixSpec spec)
    {
        var said = spec.Voice.Where(v => v.Line is not null).Select(v => v.Line!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seq = Plan(FactsOf(spec), p => Usable(p) && (p.Line is null || !said.Contains(p.Line)));
        var names = new List<string>();
        foreach (var t in Transmissions(seq))
        {
            var name = Name(t);
            names.Add(name);
            spec.Radio.Words[name] = string.Join(" ", t.Select(p => p.Text));
        }
        spec.Radio.Start.InsertRange(0, names);
        return names;
    }

    // ------------------------------------------------------------------ a transmission as a spoken line

    /// <summary>Speech edge to speech edge between two phrases of a transmission: Taurus's own median pause between sentences.</summary>
    public const double Gap = 0.42;
    /// <summary>The silence a phrase's recipe keeps after its speech (its last word's release and the line's end).</summary>
    public const double Tail = 0.10;

    /// <summary>
    /// A transmission as one spoken line (by its sound name, or null when the name is not one): each phrase's pieces laid after the
    /// last's speech at a sentence's pause, its own gain folded into theirs, peak-limited as a line is, one CB treatment. The same
    /// steps as the splice work's compose() (briefings/render_phrases.py).
    /// </summary>
    public static VoiceLine? Composite(string name)
    {
        if (!name.StartsWith("rxb", StringComparison.OrdinalIgnoreCase)) return null;
        int dot = name.LastIndexOf(".wav", StringComparison.OrdinalIgnoreCase);
        var n = dot > 0 ? name[..dot] : name;
        lock (Composites)
        {
            if (Composites.TryGetValue(n, out var c)) return c;
            Composites[n] = c = Build(n);
            return c;
        }
    }

    private static VoiceLine? Build(string n)
    {
        int at = n.IndexOf('@');
        if (at != 4) return null;
        string voice = char.ToLowerInvariant(n[3]) switch { 't' => "taurus", 's' => "skeeter", _ => "" };
        if (voice.Length == 0) return null;
        var phrases = new List<BriefPhrase>();
        foreach (var num in n[(at + 1)..].Split('_'))
            if (ById($"{voice}-b{num}") is { } p) phrases.Add(p);
            else return null;
        if (phrases.Count == 0) return null;
        int lead = RemixVoice.Data.Lead, gap = (int)(Gap * SpliceRender.Rate), tail = (int)(Tail * SpliceRender.Rate);
        var pieces = new List<SplicePiece>();
        int pos = 0;
        for (int i = 0; i < phrases.Count; i++)
        {
            var (ps, total, gain) = phrases[i].Recipe;
            int shift = i == 0 ? 0 : pos + gap - lead;
            double g = SpliceRender.Db(gain);   // the phrase's level folded into its pieces' (audio only: the length is the table's)
            foreach (var p in ps)
                pieces.Add(new SplicePiece
                {
                    Game = p.Game, Clip = p.Clip, Start = p.Start, End = p.End, At = p.At + shift, GainDb = p.GainDb + g, FadeIn = p.FadeIn, FadeOut = p.FadeOut,
                    TiltDb = p.TiltDb, Stretch = p.Stretch, Match = p.Match, FadeBeforeMatch = p.FadeBeforeMatch,
                });
            pos = shift + total - tail;
        }
        return new VoiceLine
        {
            Id = n, SoundName = n, Voice = voice, Text = string.Join(" ", phrases.Select(p => p.Text)),
            Rating = phrases.All(p => p.Rating == "good") ? "good" : "unrated", Nitro = phrases.Any(p => p.Recipe.Pieces.Any(q => q.Game == "nitro")),
            Moments = ["brief"], Total = pos + tail, Gain = 0, Seed = Seed(n), Pieces = pieces,
        };
    }

    /// <summary>The radio treatment's seed for a transmission: the CRC-32 of its name, mod 100000 (as the splice work's samples).</summary>
    public static long Seed(string name)
    {
        var c = new Installers.Crc32();
        c.Update(System.Text.Encoding.ASCII.GetBytes(name.ToLowerInvariant()));
        return c.Value % 100000;
    }
}
