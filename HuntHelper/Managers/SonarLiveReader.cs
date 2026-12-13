using Dalamud.Plugin.Services;
using HuntHelper.Utilities;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;

namespace HuntHelper.Managers;

/// <summary>Copies hunt data already held by the local Sonar plugin. Never dispatches a command or subscribes to Sonar.</summary>
internal sealed class SonarLiveReader(ICommandManager commands)
{
    private const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance;

    internal bool TryRead(bool sRank, out List<SonarLiveEntry> entries, out string error)
    {
        entries = [];
        error = "";
        try
        {
            if (!commands.Commands.TryGetValue("/sonar", out var command) || command.Handler.Target is not { } host)
            {
                error = "Sonar 未加载";
                return false;
            }

            // Sonar 15.757 exposes no IPC for listing hunts. Its registered delegate belongs to
            // SonarCommands. Only the two root properties are private. Don't retain plugin objects
            // or reflection handles across calls, as Sonar may be reloaded independently.
            var type = host.GetType();
            if (type.FullName != "SonarPlugin.SonarCommands" || type.Assembly.GetName().Name != "SonarPlugin" ||
                HuntStates(type.GetProperty("Client", Public | BindingFlags.NonPublic)?.GetValue(host)) is not { } states)
            {
                error = "当前 Sonar 版本不支持读取狩猎列表";
                return false;
            }

            // Match Sonar's display lifetime for S and A hunts, not its shorter B-rank timer.
            var plugin = type.GetProperty("Plugin", Public | BindingFlags.NonPublic)?.GetValue(host);
            var timer = Read(Read(plugin, "Configuration"), "DisplayHuntUpdateTimer");
            var lifetimeMs = 1000d * (timer is int seconds ? Math.Clamp(seconds, 60, 604800) : 3600);
            var rank = sRank ? "S" : "A";
            foreach (var state in states)
            {
                if (state != null && TryCopy(state, rank, lifetimeMs, out var entry)) entries.Add(entry);
            }
            return true;
        }
        catch (Exception)
        {
            // A disappearing tracker or a changed layout must never result in a partial import.
            entries.Clear();
            error = "Sonar 狩猎列表暂时不可用";
            return false;
        }
    }

    private static IEnumerable? HuntStates(object? client)
    {
        var hunts = Read(Read(client, "Trackers"), "Hunts");
        var states = Read(Read(hunts, "Data"), "States");
        return Read(states, "Values") as IEnumerable;
    }

    private static bool TryCopy(object state, string rank, double lifetimeMs, out SonarLiveEntry entry)
    {
        entry = default;
        if (Read(state, "LastSeenAgo") is not double age || !double.IsFinite(age) || age > lifetimeMs || age < -60000 ||
            Read(state, "LastSeen") is not double seen || Read(state, "LastFound") is not double found ||
            Read(state, "LastKilled") is not double killed || !double.IsFinite(killed) || killed < 0 ||
            !double.IsFinite(seen) || !double.IsFinite(found) || found <= killed || seen < found ||
            seen > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() ||
            Read(state, "Status")?.ToString() is not ("Found" or "Updated")) return false;

        // RelayState<T>.Relay hides the untyped base property, so request only the derived member.
        var relay = state.GetType().GetProperty("Relay", Public | BindingFlags.DeclaredOnly)?.GetValue(state);
        var info = Read(relay, "Info");
        if (Read(info, "Rank")?.ToString() != rank || Read(relay, "Id") is not uint id || id == 0 ||
            Read(relay, "WorldId") is not uint world || world == 0 ||
            Read(relay, "ZoneId") is not uint zone || zone == 0 ||
            Read(info, "ZoneIds") is not IReadOnlySet<uint> zones || !zones.Contains(zone) ||
            Read(relay, "InstanceId") is not uint instance || instance > 9 ||
            Read(relay, "ActorId") is not uint actor || actor is 0 or 0xE0000000 ||
            // An unpopulated HuntRelay starts with 1/1 HP, even though IsAlive() would be true.
            Read(relay, "CurrentHp") is not uint hp || hp == 0 ||
            Read(relay, "MaxHp") is not uint maxHp || maxHp <= 1 || hp > maxHp ||
            Read(relay, "Release")?.ToString() == "Hold") return false;

        // SonarHuntProvider records world coordinates using SwapYZ(), not map flag coordinates.
        var coords = Read(relay, "Coords");
        if (Read(coords, "X") is not float x || Read(coords, "Z") is not float y || Read(coords, "Y") is not float z ||
            !float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) || (x == 0 && y == 0 && z == 0)) return false;

        // Trackers update in the background. Drop a torn snapshot and try again on the next poll.
        if (!Equals(Read(state, "LastSeen"), seen) || !Equals(Read(state, "LastKilled"), killed) ||
            !Equals(Read(relay, "ActorId"), actor) || !Equals(Read(relay, "CurrentHp"), hp)) return false;
        entry = new(id, world, zone, instance, new Vector3(x, y, z),
            DateTimeOffset.FromUnixTimeMilliseconds((long)found).UtcDateTime,
            DateTimeOffset.FromUnixTimeMilliseconds((long)seen).UtcDateTime);
        return true;
    }

    private static object? Read(object? source, string member)
    {
        if (source == null) return null;
        var type = source.GetType();
        return type.GetProperty(member, Public)?.GetValue(source) ?? type.GetField(member, Public)?.GetValue(source);
    }
}
