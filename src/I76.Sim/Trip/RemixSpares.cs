namespace I76.Sim.Trip;

/// <summary>
/// A roguetrip's spare parts in the van at the run's start (docs/remix-missions.md "Spares"; the owner: "the player should start with some
/// extra equipment in the van so that the stuff that gets damaged can be swapped out after the first mission ... but not everything/exactly the
/// same stuff (let them feel it a bit)"). Copies of the car's own parts, not new ones: one of its guns, and one or two of its engine, suspension,
/// brakes or a pair of its tyres, each worn (half to full; the gun half or three quarters), which and how worn drawn from the run's number (and,
/// in co-op, the player's name), so no two runs start alike. No armour: the van holds parts only, and the car's armour is mended by the plate
/// scrapped from the field after a won job (RemixRun.Patch). A tool of the run, not of the simulation: it fills a garage that has just been made.
/// </summary>
public static class RemixSpares
{
    /// <summary>The spares of a garage just made from its car (<see cref="TripInventory.FromCar"/>), added to its van. Returns what was added.</summary>
    public static List<PartNode> Stock(TripInventory inv, int run, string player = "")
    {
        uint h = 2166136261u;
        foreach (char ch in $"{run}/{player}") { h ^= ch; h *= 16777619u; }
        int Next(int n) { h ^= h << 13; h ^= h >> 17; h ^= h << 5; return (int)(h % (uint)n); }
        var fitted = inv.Nodes.Where(n => n.State == PartState.Car && n.Slot >= 0).ToList();
        var o = new List<PartNode>();
        void Add(PartDef p, int quarters) => o.Add(new PartNode(p, System.Math.Max(1, p.MaxHp * quarters / 4), PartState.Van));
        // one of its guns (a weapon or a turret, not a dropper or a special)
        var guns = fitted.Where(n => n.Part.Type is 6 or 7 or 9 or 10 or 11).ToList();
        if (guns.Count > 0) Add(guns[Next(guns.Count)].Part, 2 + Next(2));
        // one or two of its components: the engine, the suspension, the brakes or a pair of its tyres
        var kinds = new List<List<PartDef>>();
        foreach (int type in new[] { 2, 3, 4 })
            if (fitted.FirstOrDefault(n => n.Part.Type == type || (type == 4 && n.Part.Type == 1)) is { } c) kinds.Add([c.Part]);
        if (fitted.FirstOrDefault(n => n.Part.Type == 5) is { } tyre) kinds.Add([tyre.Part, tyre.Part]);
        for (int k = 1 + Next(2); k > 0 && kinds.Count > 0; k--)
        {
            var pick = kinds[Next(kinds.Count)];
            kinds.Remove(pick);
            int q = 2 + Next(3);
            foreach (var p in pick) Add(p, q);
        }
        inv.Nodes.AddRange(o);
        return o;
    }
}
