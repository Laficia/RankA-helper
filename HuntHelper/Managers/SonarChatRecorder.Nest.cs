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
    private sealed class NestCapture(uint world, long generation = 0)
    {
        // Zero is the all-world S stream. Only a finder run is bound to a particular visit.
        public uint World { get; } = world;
        public long Generation { get; } = generation;
        public string Status { get; set; } = string.Empty;
        public bool Error { get; set; }
        public bool HistoryChecked { get; set; }
        public string HistoryStatus { get; set; } = "";
        public HashSet<(uint World, uint Mob, uint Territory, uint Instance)> Seen { get; } = new();
    }

    private CancellationTokenSource? _nestSession;
    private Task<IReadOnlyList<NestLiveEntry>>? _nestRequest;
    private IReadOnlyList<NestLiveEntry>? _latestNest;
    private NestCapture? _nestA, _nestS, _requestA, _requestS;
    private long _nextNest, _nextNestWorldCheck, _nextALiveAllowed, _lastManualNestRequest;
    internal string CombinedAStatus => CombinedStatus(CombinedStatus(AStatus, _nestA?.Status), _nestA?.HistoryStatus);
    internal string CombinedSStatus => CombinedStatus(SStatus, _nestS?.Status);
    internal string CompactAStatus => FormatCompactSyncStatus(AStatus, _nestA?.Status, _config.HuntTrainCaptureSonar, _config.HuntTrainCaptureNest);
    internal string CompactSStatus => FormatCompactSyncStatus(SStatus, _nestS?.Status, _config.SRankTrain.HuntTrainCaptureSonar, _config.SRankTrain.HuntTrainCaptureNest);

    private static string CombinedStatus(string sonar, string? nest) => string.IsNullOrEmpty(nest) ? sonar :
        string.IsNullOrEmpty(sonar) ? nest : $"{sonar} · {nest}";

    internal static string FormatCompactSyncStatus(string? sonar, string? nest, bool sonarEnabled, bool nestEnabled)
    {
        var parts = new List<string>(2);
        if (sonarEnabled)
        {
            var s = ShortenSonarStatus(sonar);
            if (s.Length > 0) parts.Add(s);
        }
        if (nestEnabled)
        {
            var n = ShortenNestStatus(nest);
            if (n.Length > 0) parts.Add(n);
        }
        return string.Join(" · ", parts);
    }

    private static string ShortenSonarStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return string.Empty;
        if (status.Contains("未加载")) return "Sonar未加载";
        if (status.Contains("追踪范围")) return "Sonar已请求(限范围)";
        if (status.Contains("暂时无法请求")) return "Sonar本地读取";
        if (status.Contains("已请求同步"))
        {
            var idx = status.IndexOf("已补录 ", StringComparison.Ordinal);
            if (idx >= 0)
            {
                var rest = status[(idx + 4)..];
                var end = rest.IndexOf(' ');
                if (end > 0 && int.TryParse(rest[..end], out var count) && count > 0)
                    return $"Sonar+{count}";
            }
            return "Sonar已请求";
        }
        if (status.Contains("已补录 "))
        {
            var idx = status.IndexOf("已补录 ", StringComparison.Ordinal);
            var rest = status[(idx + 4)..];
            var end = rest.IndexOf(' ');
            if (end > 0 && int.TryParse(rest[..end], out var count))
                return count > 0 ? $"Sonar+{count}" : "Sonar已同步";
        }
        if (status.Contains("已录入") || status.Contains("已更新")) return "Sonar已收录";
        if (status.Contains("暂无存活")) return "Sonar已同步";
        return string.Empty;
    }

    private static string ShortenNestStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return string.Empty;
        if (status.Contains("正在同步")) return "雀巢同步中";
        if (status.Contains("不可用")) return "雀巢重试中";
        if (status.Contains("暂无存活")) return "雀巢0";
        var idx = status.IndexOf("新增 ", StringComparison.Ordinal);
        if (idx >= 0)
        {
            var rest = status[(idx + 3)..];
            var end = rest.IndexOf(' ');
            if (end > 0 && int.TryParse(rest[..end], out var added))
                return added > 0 ? $"雀巢+{added}" : "雀巢已同步";
        }
        return string.Empty;
    }

    private void RequestManualNestSync(bool sRank, long now)
    {
        if (!_client.IsLoggedIn || ResolveMap == null || (NestReader == null && ReadNest == null)) return;
        if (sRank && !CaptureNestS || !sRank && !CaptureNestA) return;
        if (sRank)
        {
            _nestS ??= new(0);
            if (_nestRequest is { IsCompleted: false })
            {
                _requestS = _nestS;
                if (string.IsNullOrEmpty(_nestS.Status)) _nestS.Status = "雀巢：正在同步…";
                return;
            }
            if (_lastManualNestRequest == 0 || now - _lastManualNestRequest >= ManualSyncCooldownMs)
            {
                // Drain any already-completed prior transfer before issuing a fresh manual request.
                if (_nestRequest is { IsCompleted: true }) TickNest(now);
                _nestS = new(0) { Status = "雀巢：正在同步…" };
                _requestS = null;
                if (now < _nextNest) _nextNest = now;
                if (now < _nextALiveAllowed) _nextALiveAllowed = now;
                _lastManualNestRequest = now;
                TickNest(now);
            }
            else if (_latestNest != null)
            {
                ApplyNest(_nestS, _latestNest);
            }
            return;
        }
        if (_nestRequest is { IsCompleted: false })
        {
            if (_nestA != null) _requestA = _nestA;
            return;
        }
        if (_lastManualNestRequest == 0 || now - _lastManualNestRequest >= ManualSyncCooldownMs)
        {
            if (_nestRequest is { IsCompleted: true }) TickNest(now);
            if (now < _nextNest) _nextNest = now;
            if (now < _nextALiveAllowed) _nextALiveAllowed = now;
            _lastManualNestRequest = now;
            TickNest(now);
        }
    }

    private void StopNest()
    {
        _nestSession?.Cancel();
        _nestSession?.Dispose();
        _nestSession = null;
        _nestA = _nestS = _requestA = _requestS = null;
        _latestNest = null;
        // A quick off/on must not start a second HTTP transfer while cancellation drains.
        if (_nestRequest is { IsCompleted: true }) _nestRequest = null;
        _nextNest = _nextNestWorldCheck = 0;
    }

    private bool CaptureNestA => _a.CanRecord && _config.HuntTrainCaptureNest;
    private bool CaptureNestS => _s.RecordTrain && _config.SRankTrain.HuntTrainCaptureNest;

    private void JoinNest(NestCapture capture, ref NestCapture? subscriber, long now)
    {
        // The other rank may already have requested the all-world board this interval.
        // Never reuse an earlier subscription after a stop or a world change.
        if (subscriber == null && _nestSession != null && now < _nextNest &&
            (_nestRequest != null || _latestNest != null))
        {
            subscriber = capture;
            if (_nestRequest == null) ApplyNest(capture, _latestNest!);
        }
        else if (_nestSession == null) _nextNest = 0;
    }

    // Only the HTTP read runs in the background. Each subscriber is tied to a single
    // recording session, so stopping A cannot cancel S or consume an old world's reply.
    private void TickNest(long now)
    {
        var a = CaptureNestA;
        var s = CaptureNestS;
        if ((!a && !s) || !_client.IsLoggedIn || ResolveMap == null || (NestReader == null && ReadNest == null))
        {
            if (_nestSession != null || _nestRequest != null || _nestA != null || _nestS != null) StopNest();
            return;
        }
        if (!a) { _nestA = null; _nextNestWorldCheck = 0; }
        if (!s) _nestS = null;
        if (s && _nestS == null)
        {
            _nestS = new(0);
            JoinNest(_nestS, ref _requestS, now);
        }

        try
        {
            // CurrentWorldId resolves game sheet strings. Check it at most once per second
            // while idle, and always recheck before scheduling or applying a response.
            var scopeChanged = _nestA != null && _nestA.Generation != _a.RecordingGeneration;
            if (a && (scopeChanged || now >= _nextNestWorldCheck || _nestRequest is { IsCompleted: true } ||
                _nestRequest == null && now >= _nextNest))
            {
                _nextNestWorldCheck = now + 1000;
                var world = _a.CurrentWorldId;
                // Manual recording keeps its selected worlds and Seen set across travel.
                if (scopeChanged || _nestA == null || !_a.ManualARecording && world != _nestA.World)
                {
                    _nestA = world == 0 ? null : new(world, _a.RecordingGeneration);
                    _nextKillCheck = 0;
                    if (_nestA != null) JoinNest(_nestA, ref _requestA, now);
                }
            }

            if (_nestRequest is { IsCompleted: false }) return;
            if (_nestSession == null) _nestRequest = null;
            if (_nestRequest == null)
            {
                if (now < _nextNest || a && now < _nextALiveAllowed) return;
                if (_nestA == null && (_nestS == null || _s.CurrentWorldId == 0))
                {
                    _nextNest = now + 1000;
                    return;
                }
                _nestSession ??= new CancellationTokenSource();
                _nextNest = now + 30_000;
                _nextALiveAllowed = _nextNest;
                _requestA = _nestA;
                _requestS = _nestS;
                _latestNest = null;
                _nestRequest = (ReadNest ?? NestReader!.ReadAsync)(_nestSession.Token);
                // A stopped session may no longer be polled when an HTTP timeout arrives.
                _ = _nestRequest.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return;
            }

            var pending = _nestRequest;
            _nestRequest = null;
            _latestNest = pending.GetAwaiter().GetResult();
            if (_nestS != null && _nestS == _requestS) ApplyNest(_nestS, _latestNest);
            if (_nestA != null && _nestA == _requestA) ApplyNest(_nestA, _latestNest);
        }
        catch (Exception ex)
        {
            if (_nestA != null) NestFailure(_nestA, ex);
            if (_nestS != null) NestFailure(_nestS, ex);
            _nextNest = now + 30_000;
        }
    }

    private static void NestFailure(NestCapture capture, Exception error)
    {
        if (capture.Error) return;
        capture.Status = "雀巢暂时不可用，稍后自动重试";
        capture.Error = true;
        PluginLog.Warning(error, "Unable to add live hunts from Nest");
    }

    private void ApplyNest(NestCapture capture, IReadOnlyList<NestLiveEntry> entries)
    {
        try
        {
            var s = capture.World == 0;
            var manager = s ? _s : _a;
            var current = manager.CurrentWorldId;
            if (current == 0 || !s && (capture.Generation != _a.RecordingGeneration ||
                !_a.ManualARecording && current != capture.World)) return;
            var relevant = entries.Where(e => e.KilledUtc == null && (s ? e.Rank == "S" || (e.Rank == "SS" && HuntMobMarkerPalette.IsSSMain(e.MobId)) : e.Rank == "A" &&
                    (_a.ManualARecording || e.WorldId == current) && _a.AllowsRecording(e.WorldId, e.MobId, e.TerritoryId)))
                .OrderByDescending(e => e.SeenUtc).DistinctBy(e => (e.WorldId, e.MobId, e.TerritoryId, e.Instance))
                .OrderBy(e => e.SeenUtc).ToList();
            if (!s && relevant.Count > 0) RecoverNestAKills();
            var added = AddNestEntries(capture, current, relevant);
            capture.Status = relevant.Count == 0 ? $"雀巢：暂无存活播报 · {DateTime.Now:HH:mm:ss}" :
                $"雀巢：存活播报 {relevant.Count}，新增 {added} · {DateTime.Now:HH:mm:ss}";
            capture.Error = false;
        }
        catch (Exception ex) { NestFailure(capture, ex); }
    }

    private int AddNestEntries(NestCapture capture, uint current, IReadOnlyList<NestLiveEntry> entries)
    {
        if (entries.Count == 0 || ResolveMap == null) return 0;
        var s = capture.World == 0;
        var manager = s ? _s : _a;
        var worlds = _worlds.Get(current, []).ToDictionary(w => w.WorldID);
        var now = DateTime.UtcNow;
        var candidates = new List<HuntTrainMob>();
        foreach (var entry in entries)
        {
            var key = SpawnKey(entry.WorldId, entry.MobId, entry.TerritoryId, entry.Instance);
            if (s ? StaleSReport(entry.WorldId, entry.MobId, entry.TerritoryId, entry.Instance, entry.SeenUtc)
                : StaleAReport(entry.WorldId, entry.MobId, entry.Instance, entry.SeenUtc)) continue;
            if (!worlds.TryGetValue(entry.WorldId, out var world) ||
                world.WorldName != entry.WorldName || entry.Instance > 9 || entry.TerritoryId == 0 ||
                entry.SeenUtc < now.AddMinutes(-2) || entry.SeenUtc > now.AddSeconds(10)) continue;
            // Allow fresher lastUpdated values, but never recreate a removed stop or revive a dead one.
            if (capture.Seen.Contains(key) && !manager.GetTrainRecords(entry.WorldId).Any(m =>
                    m.IsSameAs(entry.MobId, entry.Instance, entry.WorldId) && m.TerritoryID == entry.TerritoryId &&
                    !m.Dead && entry.SeenUtc > m.NestUpdatedUtc.GetValueOrDefault())) continue;
            if (entry.Rank == "SS" && !HuntMobMarkerPalette.IsSSMain(entry.MobId)) continue;
            var species = _hunts.RelaySpecies.FirstOrDefault(h => h.NameId == entry.MobId && h.Rank == entry.Rank);
            if (species == null || species.TerritoryId != 0 && species.TerritoryId != entry.TerritoryId) continue;
            var map = ResolveMap(entry.TerritoryId);
            if (map.MapId == 0 || map.Expansion + 2 != species.Version || !float.IsFinite(map.Scale) || map.Scale <= 0) continue;
            if (!s && !_a.ManualARecording && AcceptPatrolA != null &&
                !AcceptPatrolA(entry.WorldId, entry.TerritoryId, map.MapId, map.Expansion)) continue;
            var max = MapHelpers.MapScaleToMaxCoord((ushort)map.Scale) + 1;
            var pos = entry.Position;
            if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y) || pos.X < 1 || pos.Y < 1 || pos.X > max || pos.Y > max) continue;
            if (entry.Instance == 0 && _mapInstances(entry.WorldId, entry.TerritoryId).Any(i => i > 0)) continue;
            candidates.Add(new(species.Name, entry.MobId, entry.TerritoryId, map.MapId, entry.Instance, map.Name,
                pos, entry.SeenUtc, false, entry.WorldId, world.WorldName, world.DataCenterName,
                source: HuntRecordSource.Nest, recordedAtUtc: now) { NestUpdatedUtc = entry.SeenUtc });
        }
        if (candidates.Count == 0 || !_client.IsLoggedIn || manager.CurrentWorldId != current ||
            !(s ? CaptureNestS : CaptureNestA && capture.Generation == _a.RecordingGeneration)) return 0;
        var added = manager.AddLiveSnapshot(candidates);
        if (added < 0) throw new InvalidOperationException(manager.ActionError);
        foreach (var row in candidates) capture.Seen.Add(SpawnKey(row.WorldID, row.MobID, row.TerritoryID, row.Instance));
        if (s && added > 0) SynchronizeWorlds(candidates);
        return added;
    }

    private readonly Dictionary<(uint World, uint Mob, uint Instance), DateTime> _nestAKills = new();

    private bool StaleAReport(uint world, uint mob, uint instance, DateTime sighting) =>
        _nestAKills.TryGetValue((world, mob, instance), out var killed) &&
        sighting - killed < TimeSpan.FromMinutes(30);

    private void RememberNestAKill(HuntTrainMob mob, DateTime time)
    {
        var key = (mob.WorldID, mob.MobID, mob.Instance);
        if (!_nestAKills.TryGetValue(key, out var previous) || previous < time) _nestAKills[key] = time;
    }

    // Clearing dead rows must not allow an older public sighting to recreate the same A.
    private void RecoverNestAKills()
    {
        var cutoff = DateTime.UtcNow.AddMinutes(-32);
        foreach (var snapshot in _a.Snapshots.List())
        {
            if (snapshot.CreatedUtc < cutoff) continue;
            foreach (var row in snapshot.Records)
                if (row.HasConfirmedKill) RememberNestAKill(row, row.LatestKillUtc!.Value);
                else if (row.Dead && snapshot.Operation == "清理死亡") RememberNestAKill(row, snapshot.CreatedUtc);
        }
    }
}
