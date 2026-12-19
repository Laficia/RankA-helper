using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using HuntHelper.Utilities;

namespace HuntHelper.Managers;

internal sealed class NearbyPlayerCounter(IClientState client, IPlayerState player, ICondition condition, IObjectTable objects)
{
    internal const string Unavailable = "附近人数：—";
    private (uint World, uint Territory, uint Map, uint Instance) _location;
    private long _nextSample;
    private string _label = Unavailable;
    internal int LastCount { get; private set; } = -1;

    internal string Read(bool windowOpen, long now)
    {
        if (!windowOpen || !client.IsLoggedIn || !player.IsLoaded || condition[ConditionFlag.BetweenAreas] ||
            condition[ConditionFlag.BetweenAreas51] || client.TerritoryType == 0 || player.CurrentWorld.RowId == 0 ||
            objects.LocalPlayer is not { GameObjectId: > 0 } local)
        {
            _location = default;
            LastCount = -1;
            return Unavailable;
        }

        var location = (player.CurrentWorld.RowId, (uint)client.TerritoryType, client.MapId, MapHelpers.CurrentInstance);
        if (location == _location && now < _nextSample) return _label;

        var localId = local.GameObjectId;
        var count = 0;
        foreach (var actor in objects.PlayerObjects)
            if (actor is IPlayerCharacter && actor.GameObjectId != localId)
                count++;

        _location = location;
        _nextSample = now + 1_000;
        LastCount = count;
        _label = $"附近人数：{count}";
        return _label;
    }
}
