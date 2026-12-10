using HuntHelper.Managers.Hunts.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace HuntHelper.Utilities;

/// <summary>Per-server, per-territory display rules. Never switches instances or edits records.</summary>
public sealed class HuntInstanceLayout
{
    // Index zero represents one unnumbered area, not numbered instance 1.
    private static readonly uint[][] Lines = Enumerable.Range(0, 10)
        .Select(count => count == 0 ? new uint[] { 0 } : Enumerable.Range(1, count).Select(i => (uint)i).ToArray())
        .ToArray();
    private readonly Dictionary<(uint World, uint Territory), uint> _observed = new();

    public void Observe(uint world, uint territory, uint instance)
    {
        if (world == 0 || territory == 0 || instance > 9) return;
        var key = (world, territory);
        lock (_observed)
        {
            // A ready visit with instance zero supersedes older numbered sightings.
            _observed[key] = instance == 0 ? 0 : Math.Max(instance, _observed.GetValueOrDefault(key));
        }
    }

    public IReadOnlyList<uint> Instances(uint world, uint territory, IEnumerable<HuntTrainMob> records)
    {
        if (world == 0 || territory == 0) return Lines[0];
        var key = (world, territory);
        lock (_observed)
        {
            if (_observed.TryGetValue(key, out var highest) && highest == 0) return Lines[0];
            // Numbered reports (including imports) prove a lower bound for this world and map only.
            foreach (var mob in records)
                if (mob.WorldID == world && mob.TerritoryID == territory && mob.Instance <= 9)
                    highest = Math.Max(highest, mob.Instance);
            if (highest > 0) _observed[key] = highest;
            return Lines[highest];
        }
    }
}
