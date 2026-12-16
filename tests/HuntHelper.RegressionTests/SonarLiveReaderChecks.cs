using HuntHelper.Managers;
using System.Numerics;

internal static class SonarLiveReaderChecks
{
    public static readonly (string Name, Action Run)[] Tests =
    [
        ("Sonar A kill snapshots use the reported death time, including kill-only relays", Kill),
        ("Sonar rejects stale, inconsistent and non-A death states", InvalidKill),
        ("Sonar live A and S rows retain their coordinates and ignore earlier kills", Respawn),
    ];

    private const double Now = 1_800_000_000_000;
    private const double Lifetime = 3_600_000;
    private sealed record HuntInfo(string Rank, IReadOnlySet<uint> ZoneIds);
    private sealed record RelayData(HuntInfo Info, uint Id = 42, uint WorldId = 1183, uint ZoneId = 134,
        uint InstanceId = 2, uint ActorId = 501, uint CurrentHp = 0, uint MaxHp = 500,
        string Release = "Public", Vector3 Coords = default);
    private sealed record State(RelayData Relay, double LastSeenAgo = 100, double LastSeen = Now,
        double LastFound = Now - 60000, double LastKilled = Now, string Status = "Killed");
    private static readonly State Killed = new(new(new("A", new HashSet<uint> { 134 })));

    private static void Kill()
    {
        var time = DateTimeOffset.FromUnixTimeMilliseconds((long)Now).UtcDateTime;
        foreach (var state in new[] { Killed, Killed with { LastFound = 0 } })
            if (!SonarLiveReader.TryCopy(state, "A", Lifetime, out var row) ||
                row.MobId != 42 || row.WorldId != 1183 || row.TerritoryId != 134 || row.Instance != 2 ||
                row.KilledUtc != time || row.SeenUtc != time || row.Position != default)
                throw new Exception("Valid A kill was dropped or lost its identity");
    }

    private static void InvalidKill()
    {
        var s = Killed with { Relay = Killed.Relay with { Info = Killed.Relay.Info with { Rank = "S" } } };
        if (SonarLiveReader.TryCopy(s, "S", Lifetime, out _)) throw new Exception("S tracker emitted a kill");
        State[] invalid =
        [
            s, Killed with { Status = "Updated" }, Killed with { LastFound = Now },
            Killed with { LastKilled = Now - 1000 }, Killed with { LastKilled = double.NaN },
            Killed with { LastSeenAgo = Lifetime + 1 }, Killed with { LastSeenAgo = -61000 },
            Killed with { Relay = Killed.Relay with { CurrentHp = 1 } },
            Killed with { Relay = Killed.Relay with { InstanceId = 10 } },
            Killed with { Relay = Killed.Relay with { ZoneId = 135 } },
            Killed with { Relay = Killed.Relay with { WorldId = 0 } },
            Killed with { Relay = Killed.Relay with { Release = "Hold" } },
        ];
        foreach (var state in invalid)
            if (SonarLiveReader.TryCopy(state, "A", Lifetime, out _))
                throw new Exception($"Invalid Sonar death accepted: {state}");
    }

    private static void Respawn()
    {
        foreach (var rank in new[] { "A", "S" })
        {
            var live = Killed with
            {
                LastKilled = Now - 120000, Status = "Updated",
                Relay = Killed.Relay with
                {
                    CurrentHp = 100, Coords = new Vector3(5, 6, 7), Info = Killed.Relay.Info with { Rank = rank }
                }
            };
            if (!SonarLiveReader.TryCopy(live, rank, Lifetime, out var row) ||
                row.KilledUtc != null || row.Position != new Vector3(5, 7, 6) ||
                SonarLiveReader.TryCopy(live with { Relay = live.Relay with { CurrentHp = 0 } }, rank, Lifetime, out _))
                throw new Exception($"Sonar {rank} confused an older kill with the latest live report");
        }
    }
}
