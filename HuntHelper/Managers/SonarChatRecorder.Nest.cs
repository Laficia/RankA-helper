using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HuntHelper.Managers;

public sealed partial class SonarChatRecorder
{
    internal NestLiveReader? NestReader { get; set; }
    internal Func<CancellationToken, Task<IReadOnlyList<NestLiveEntry>>>? ReadNest { get; set; }
    private CancellationTokenSource? _nestSession;
    private Task<IReadOnlyList<NestLiveEntry>>? _nestRequest;
    private long _nextNest;
    private bool _nestError;
    private string _nestStatus = string.Empty;
    internal string CombinedSStatus => string.IsNullOrEmpty(_nestStatus) ? SStatus :
        string.IsNullOrEmpty(SStatus) ? _nestStatus : $"{SStatus} · {_nestStatus}";
    private readonly HashSet<(uint World, uint Mob, uint Instance)> _nestSeen = new();

    private void StopNest()
    {
        if (_nestSession == null) return;
        _nestSession.Cancel();
        _nestSession.Dispose();
        _nestSession = null;
        _nestRequest = null;
        _nestSeen.Clear();
        _nextNest = 0;
        _nestStatus = string.Empty;
        _nestError = false;
    }

    // The HTTP task only returns data. Matching and persisting the current session happen on the UI thread.
    private void TickNest(long now)
    {
        if (!_s.RecordTrain || !_config.SRankTrain.HuntTrainCaptureNest || !_client.IsLoggedIn ||
            ResolveMap == null || (NestReader == null && ReadNest == null))
        {
            StopNest();
            return;
        }
        if (_nestRequest is { IsCompleted: false } || _nestRequest == null && now < _nextNest) return;
        try
        {
            if (_s.CurrentWorldId == 0) return;
            _nestSession ??= new CancellationTokenSource();
            if (_nestRequest == null)
            {
                _nextNest = now + 30_000;
                _nestRequest = (ReadNest ?? NestReader!.ReadAsync)(_nestSession.Token);
                // A stopped session may no longer be polled when an HTTP timeout arrives.
                _ = _nestRequest.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return;
            }
            var pending = _nestRequest;
            _nestRequest = null;
            var entries = pending.GetAwaiter().GetResult();
            var count = AddNestEntries(entries);
            _nestStatus = entries.Count == 0 ? $"雀窝：暂无存活播报 · {DateTime.Now:HH:mm:ss}" :
                $"雀窝：存活播报 {entries.Count}，新增 {count} · {DateTime.Now:HH:mm:ss}";
            _nestError = false;
        }
        catch (Exception ex)
        {
            if (!_nestError)
            {
                _nestStatus = "雀窝暂时不可用，稍后自动重试";
                PluginLog.Warning(ex, "Unable to add live S hunts from Nest");
            }
            _nestError = true;
            _nextNest = now + 30_000;
        }
    }

    private int AddNestEntries(IReadOnlyList<NestLiveEntry> entries)
    {
        if (entries.Count == 0 || !_s.RecordTrain || ResolveMap == null) return 0;
        var worlds = _worlds.Get(_s.CurrentWorldId, []).ToDictionary(w => w.WorldID);
        var now = DateTime.UtcNow;
        var candidates = new List<HuntTrainMob>();
        foreach (var entry in entries.OrderBy(e => e.SeenUtc))
        {
            var key = (entry.WorldId, entry.MobId, entry.Instance);
            if (StaleSReport(entry.WorldId, entry.MobId, entry.Instance, entry.SeenUtc)) continue;
            if (_nestSeen.Contains(key) || !worlds.TryGetValue(entry.WorldId, out var world) ||
                world.WorldName != entry.WorldName || entry.Instance > 9 || entry.TerritoryId == 0 ||
                entry.SeenUtc < now.AddMinutes(-2) || entry.SeenUtc > now.AddSeconds(10)) continue;
            var species = _hunts.RelaySpecies.FirstOrDefault(h => h.NameId == entry.MobId && h.Rank == "S");
            if (species == null || species.TerritoryId != 0 && species.TerritoryId != entry.TerritoryId) continue;
            var map = ResolveMap(entry.TerritoryId);
            if (map.MapId == 0 || map.Expansion + 2 != species.Version || !float.IsFinite(map.Scale) || map.Scale <= 0) continue;
            var max = MapHelpers.MapScaleToMaxCoord((ushort)map.Scale) + 1;
            var pos = entry.Position;
            if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y) || pos.X < 1 || pos.Y < 1 || pos.X > max || pos.Y > max) continue;
            if (entry.Instance == 0 && _mapInstances(entry.WorldId, entry.TerritoryId).Any(i => i > 0)) continue;
            candidates.Add(new(species.Name, entry.MobId, entry.TerritoryId, map.MapId, entry.Instance, map.Name,
                pos, entry.SeenUtc, false, entry.WorldId, world.WorldName, world.DataCenterName,
                source: HuntRecordSource.Nest, recordedAtUtc: now));
        }
        if (candidates.Count == 0) return 0;
        var added = _s.AddLiveSnapshot(candidates);
        if (added < 0) throw new InvalidOperationException(_s.ActionError);
        // Repeated broadcasts do not bring back a row that was removed or marked dead by the conductor.
        foreach (var row in candidates) _nestSeen.Add((row.WorldID, row.MobID, row.Instance));
        if (added > 0) SynchronizeWorlds(candidates);
        return added;
    }
}
