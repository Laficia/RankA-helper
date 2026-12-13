using HuntHelper.Managers.Hunts.Models;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Managers.Automation;

public readonly record struct HuntObservation(uint NameId, Vector3 Position, uint Hp, uint MaxHp);

public sealed class HuntDeathMonitor
{
    private sealed class Track
    {
        public bool Seen, Damaged, AutomaticDeath, SuppressCorpse;
        public long MissingSince = -1;
    }
    private readonly Dictionary<HuntTrainMob, Track> _tracks = new();
    private (uint World, uint Territory, uint Map, uint Instance)? _stay;
    public void ManualChange(HuntTrainMob mob) => _tracks[mob] = new Track { SuppressCorpse = !mob.Dead };
    public void Reset()
    {
        // Disabling monitoring or unloading a zone must not undo an explicit manual revival.
        foreach (var entry in _tracks.ToList())
            if (entry.Value.SuppressCorpse) _tracks[entry.Key] = new Track { SuppressCorpse = true };
            else _tracks.Remove(entry.Key);
        _stay = null;
    }

    public bool Update(PatrolContext context, IReadOnlyList<HuntTrainMob> records, IReadOnlyList<HuntObservation> seen, long now, bool allowRevival = true,
        System.Func<uint, uint, uint, bool>? inScope = null)
    {
        if (!context.LoggedIn) { Reset(); return false; }
        if (!context.Ready)
        {
            foreach (var track in _tracks.Values) { track.Seen = false; track.Damaged = false; track.MissingSince = -1; }
            _stay = null;
            return false;
        }
        var stay = (context.World, context.Territory, context.Map, context.Instance);
        if (_stay != stay)
        {
            foreach (var track in _tracks.Values) { track.Seen = false; track.Damaged = false; track.MissingSince = -1; }
            _stay = stay;
        }
        if (records.Count == 0)
        {
            if (_tracks.Count > 0) _tracks.Clear();
            return false;
        }
        if (_tracks.Count > 0)
        {
            var existing = records.ToHashSet();
            foreach (var removed in _tracks.Keys.Where(m => !existing.Contains(m)).ToList()) _tracks.Remove(removed);
        }

        List<HuntTrainMob>? inZone = null;
        foreach (var mob in records)
        {
            if (mob.WorldID != context.World || mob.WorldID == 0 || mob.TerritoryID != context.Territory ||
                mob.MapID != context.Map || mob.Instance != context.Instance) continue;
            (inZone ??= new List<HuntTrainMob>()).Add(mob);
        }
        if (inZone == null) return false;

        Dictionary<uint, List<HuntObservation>>? candidates = null;
        if (seen.Count > 0)
        {
            candidates = new Dictionary<uint, List<HuntObservation>>();
            foreach (var obs in seen)
            {
                if (!candidates.TryGetValue(obs.NameId, out var list))
                    candidates[obs.NameId] = list = new List<HuntObservation>();
                list.Add(obs);
            }
        }
        var changed = false;
        foreach (var mob in inZone)
        {
            if (!_tracks.TryGetValue(mob, out var track)) _tracks[mob] = track = new();
            HuntObservation? match = null;
            if (candidates != null && candidates.TryGetValue(mob.MobID, out var found))
            {
                var anchor = mob.WorldPosition ?? context.Position;
                var bestDist = float.MaxValue;
                for (var i = 0; i < found.Count; i++)
                {
                    var o = found[i];
                    if (mob.WorldPosition.HasValue && Vector3.DistanceSquared(o.Position, mob.WorldPosition.Value) >= 200 * 200)
                        continue;
                    var dist = Vector3.DistanceSquared(o.Position, anchor);
                    if (!match.HasValue || dist < bestDist)
                    {
                        bestDist = dist;
                        match = o;
                    }
                }
            }
            if (match is { } observation)
            {
                // During load the game can expose an actor before it supplies either HP value.
                if (observation is { Hp: 0, MaxHp: 0 })
                {
                    track.Seen = track.Damaged = false;
                    track.MissingSince = -1;
                    continue;
                }
                track.Seen = true; track.MissingSince = -1;
                if (observation.MaxHp > 0 && (double)observation.Hp / observation.MaxHp < .8) track.Damaged = true;
                if (observation.Hp > 0)
                {
                    track.SuppressCorpse = false;
                    if (allowRevival && track.AutomaticDeath && mob.Dead && !mob.HasConfirmedKill &&
                        (inScope == null || inScope(mob.WorldID, mob.MobID, mob.TerritoryID)))
                    { mob.Dead = false; track.AutomaticDeath = false; changed = true; }
                }
                else if (!track.SuppressCorpse && !mob.Dead)
                { mob.Dead = true; track.AutomaticDeath = true; changed = true; }
            }
            else if (track.Seen && track.Damaged && !track.SuppressCorpse && !context.Dead &&
                mob.WorldPosition is { } position && Vector3.DistanceSquared(context.Position, position) <= 80 * 80)
            {
                if (track.MissingSince < 0) track.MissingSince = now;
                else if (now - track.MissingSince >= 2000 && !mob.Dead)
                { mob.Dead = true; track.AutomaticDeath = true; changed = true; }
            }
            else track.MissingSince = -1;
        }
        return changed;
    }
}
