using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using HuntHelper.Utilities;
using System;

namespace HuntHelper.Managers;

/// <summary>
/// Samples AgentWorldTravel and NearbyPlayerCounter on the game thread and feeds WorldTravelQueueModel.
/// </summary>
internal sealed class WorldTravelQueueEstimator
{
    private readonly IClientState _client;
    private readonly IPlayerState _player;
    private readonly ICondition _condition;
    private readonly Configuration _config;
    private readonly NearbyPlayerCounter _nearby;
    private readonly WorldTravelQueueModel _model;

    private long _nextPollMs;
    private WorldTravelLiveState _cachedLive;
    private WorldTravelQueueEstimate _cachedEstimate = WorldTravelQueueEstimate.Empty;
    private uint _cachedTargetWorldId;
    private uint _cachedCurrentWorldId;
    private int _cachedNearbyCount = -1;

    internal WorldTravelQueueEstimator(
        IClientState client,
        IPlayerState player,
        ICondition condition,
        Configuration config,
        NearbyPlayerCounter nearby)
    {
        _client = client;
        _player = player;
        _condition = condition;
        _config = config;
        _nearby = nearby;
        _config.WorldTravelQueueSamples ??= new();
        _model = new WorldTravelQueueModel(_config.WorldTravelQueueSamples);
    }

    internal void TickBackground(long nowMs)
    {
        if (!_client.IsLoggedIn || !_player.IsLoaded) return;
        var traveling = _condition[ConditionFlag.WaitingToVisitOtherWorld] ||
            _condition[ConditionFlag.ReadyingVisitOtherWorld];
        var interval = traveling || _cachedLive.IsInQueue ? 500 : 1_500;
        if (nowMs < _nextPollMs) return;
        PollLive(nowMs, interval);
    }

    internal WorldTravelQueueEstimate Read(bool active, uint targetWorldId, string targetWorldName, long nowMs)
    {
        if (!active || !_client.IsLoggedIn || !_player.IsLoaded)
            return WorldTravelQueueEstimate.Empty;

        var currentWorldId = _player.CurrentWorld.RowId;
        if (currentWorldId == 0)
            return WorldTravelQueueEstimate.Empty;

        var currentWorldName = _player.CurrentWorld.ValueNullable?.Name.ToString() ?? string.Empty;
        var nearby = _nearby.LastCount;
        var needPoll = nowMs >= _nextPollMs || currentWorldId != _cachedCurrentWorldId;
        if (needPoll)
            PollLive(nowMs, _cachedLive.IsInQueue ? 500 : 1_000);

        if (!needPoll && _cachedEstimate.Available &&
            targetWorldId == _cachedTargetWorldId &&
            currentWorldId == _cachedCurrentWorldId &&
            nearby == _cachedNearbyCount)
            return _cachedEstimate;

        _cachedTargetWorldId = targetWorldId;
        _cachedCurrentWorldId = currentWorldId;
        _cachedNearbyCount = nearby;
        _cachedEstimate = _model.Estimate(
            _cachedLive,
            currentWorldId,
            currentWorldName,
            targetWorldId,
            targetWorldName,
            nearby,
            nowMs,
            DateTime.UtcNow);
        return _cachedEstimate;
    }

    internal void ResetSamples()
    {
        _model.ClearSamples();
        _config.Save();
        _cachedEstimate = WorldTravelQueueEstimate.Empty;
        _nextPollMs = 0;
    }

    private void PollLive(long nowMs, int nextIntervalMs)
    {
        _nextPollMs = nowMs + nextIntervalMs;
        var currentWorldId = _player.CurrentWorld.RowId;
        var currentWorldName = _player.CurrentWorld.ValueNullable?.Name.ToString() ?? string.Empty;
        _cachedLive = ReadAgentWorldTravel();
        if (_model.UpdateLiveState(_cachedLive, currentWorldId, currentWorldName, _nearby.LastCount, nowMs, DateTime.UtcNow, out _))
        {
            try { _config.Save(); }
            catch (Exception ex) { PluginLog.Warning(ex, "Unable to save world travel queue calibration sample"); }
        }
        // Invalidate cached estimate so next Read reflects fresh queue/time state.
        _cachedEstimate = WorldTravelQueueEstimate.Empty;
    }

    private unsafe WorldTravelLiveState ReadAgentWorldTravel()
    {
        try
        {
            var agent = AgentWorldTravel.Instance();
            if (agent == null) return default;
            var inQueue = agent->IsInQueue || _condition[ConditionFlag.WaitingToVisitOtherWorld];
            var ready = agent->IsReady || _condition[ConditionFlag.ReadyingVisitOtherWorld];
            if (!inQueue && !ready) return default;
            var destName = agent->DestinationWorldName.ToString();
            return new WorldTravelLiveState(
                IsInQueue: true,
                IsReady: ready,
                DestinationWorldId: agent->DestinationWorldId,
                DestinationWorldName: destName,
                QueuePosition: agent->QueuePosition,
                QueueElapsedSeconds: agent->QueueElapsedSeconds,
                QueueEstimatedWaitSeconds: agent->QueueEstimatedWait);
        }
        catch
        {
            return default;
        }
    }
}
