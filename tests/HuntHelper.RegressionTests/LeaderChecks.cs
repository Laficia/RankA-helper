using HuntHelper;
using HuntHelper.Utilities;
using Newtonsoft.Json;

internal static partial class Program
{
    private static readonly (string Name, Action Run)[] LeaderChecks =
    [
        ("S leader defaults off for new and existing profiles and does not mutate a disabled train", LeaderDefault),
        ("S leader follows server tabs, row order and instances independently of the browsed world", LeaderOrder),
        ("skip defers a living station, undo and resume do not write death state", LeaderSkip),
        ("advance backs up only the correct world and undo rejects a newer Sonar kill", LeaderAdvance),
        ("ET accepts both colons, freezes one deadline and remains at zero beyond the next ET day", LeaderTime),
        ("same-position imports never inherit an old clock or its queued UI actions", LeaderReplace),
        ("S leader reports use the record world even locally and reject unsafe names", LeaderReport)
    ];

    private static STrainLeader NewLeader(TrainFixture f) =>
        new(f.Manager, new HuntTrainSettings { STrainLeaderEnabled = true, HuntTrainWorldTabOrder = [101, 102] });

    private static void LeaderDefault()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob());
        var legacy = JsonConvert.DeserializeObject<HuntTrainSettings>("{}")!;
        var leader = new STrainLeader(f.Manager, legacy);
        True(!new HuntTrainSettings().STrainLeaderEnabled && !leader.View(Seen, true).Enabled);
        True(!leader.Advance("", true, Seen) && !f.Rows(101)[0].Dead);
        legacy.STrainLeaderEnabled = true;
        True(JsonConvert.DeserializeObject<HuntTrainSettings>(JsonConvert.SerializeObject(legacy))!.STrainLeaderEnabled);
    }

    private static void LeaderOrder()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 1)); f.Manager.AddMob(Mob(1, 2));
        f.VisitedWorld = WorldB;
        f.Manager.AddMob(Mob(1, 1));
        var settings = new HuntTrainSettings { STrainLeaderEnabled = true, HuntTrainWorldTabOrder = [102, 101] };
        var leader = new STrainLeader(f.Manager, settings);
        f.Manager.SelectWorld(101);
        var view = leader.View(Seen, true);
        True(view.Current.StartsWith("B服") && view.Next.StartsWith("A服"));
        Equal("【B服】地图 1线→【A服】地图 1线→地图 2线", leader.Route());
        settings.HuntTrainWorldTabOrder.Reverse();
        True(!leader.Advance(view.CurrentKey, true, Seen));
        var prior = leader.CurrentKey;
        f.Manager.SwapTrainMobs(0, 1);
        True(!leader.SetTime(prior, 60, Seen));
        True(leader.View(Seen, true).Current.EndsWith("2线"));
        f.Manager.SetDead(0, true);
        Equal("【A服】地图 1线→【B服】地图 1线", leader.Route());
        True(leader.View(Seen, false).Current.EndsWith("1线"));
    }

    private static void LeaderSkip()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 0)); f.Manager.AddMob(Mob(2, 2));
        var l = NewLeader(f);
        var first = l.View(Seen, true);
        True(l.Advance(first.CurrentKey, false, Seen));
        True(l.IsLater(f.Rows(101)[0]));
        Equal("【A服】地图 2线→地图", l.Route());
        True(!l.Advance(first.CurrentKey, true, Seen));
        True(l.Undo(l.CurrentKey, Seen));
        True(l.CurrentKey != first.CurrentKey && l.Current == f.Rows(101)[0]);
        True(l.Advance(l.CurrentKey, false, Seen) && l.Advance(l.CurrentKey, false, Seen));
        var end = l.View(Seen, true);
        True(end.CurrentKey == "" && end.HasLater && !end.CanReport);
        True(l.Resume("", Seen) && l.Current == f.Rows(101)[0]);
        True(f.Rows(101).All(m => !m.Dead));
    }

    private static void LeaderAdvance()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 0)); f.VisitedWorld = WorldB; f.Manager.AddMob(Mob(1, 0));
        var leader = NewLeader(f);
        var key = leader.View(Seen, true).CurrentKey;
        True(leader.SetTime(key, 720, Seen));
        True(leader.Advance(key, true, Seen));
        True(f.Rows(101)[0].Dead && !f.Rows(102)[0].Dead);
        True(!leader.Advance(key, true, Seen));
        Equal("【B服】地图", leader.Route());
        True(leader.Undo(leader.CurrentKey, Seen) && !f.Rows(101)[0].Dead);
        Equal("12:00", leader.Input);
        True(leader.Advance(leader.CurrentKey, true, Seen));
        True(f.Manager.MarkSonarKilled(Mob(1, 0), Seen.AddSeconds(2), out _));
        True(!leader.Undo(leader.CurrentKey, Seen.AddSeconds(3)) && f.Rows(101)[0].Dead);
    }

    private static void LeaderTime()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 0));
        var now = DateTimeOffset.UnixEpoch;
        var l = NewLeader(f);
        var key = l.View(now, true).CurrentKey;
        foreach (var text in new[] { "22:00", "22：00", "2200", "ET 22：00", "ＥＴ２２００" })
            True(EorzeaChatTime.TryParseInput(text, out var minute) && minute == 1320);
        True(!EorzeaChatTime.TryParseInput("24:00", out _) && !l.SetTime(key, 1440, now));
        True(l.SetTime(key, 1, now));
        Equal("00:01", l.View(now.AddSeconds(2.9), true).Countdown);
        Equal("00:00", l.View(now.AddSeconds(2.95), true).Countdown);
        True(l.SetTime(key, 1320, now));
        Equal("64:10", l.View(now, true).Countdown);
        Equal("00:01", l.View(now.AddSeconds(3849), true).Countdown);
        Equal("00:00", l.View(now.AddSeconds(3850), true).Countdown);
        Equal("00:00", l.View(now.AddMinutes(71), true).Countdown);
        True(l.SetTime(key, null, now));
        Equal("未定", l.View(now, true).Countdown);
        True(!f.Rows(101)[0].Dead);
    }

    private static void LeaderReplace()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob());
        var l = NewLeader(f);
        var key = l.View(Seen, true).CurrentKey;
        True(l.SetTime(key, 240, Seen));
        f.Rows(101).ReplaceWith([Mob()]);
        True(!l.Advance(key, true, Seen) && !l.SetTime(key, 720, Seen));
        Equal("未定", l.View(Seen, true).Countdown);
        True(!l.Current!.Dead);
    }

    private static void LeaderReport()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 2));
        var l = NewLeader(f);
        var key = l.View(Seen, true).CurrentKey;
        True(l.Announcement(key, Seen)!.Contains("未定"));
        True(l.SetTime(key, 1080, Seen));
        var template = l.Announcement(key, Seen)!;
        foreach (var world in new uint[] { 101, 102 })
        {
            var lines = HuntPointMacro.Expand(template, l.Current, "S", world);
            var message = string.Concat(lines.Single().Select(part => part.Text));
            True(message.StartsWith("/sh 【A服】地图 2线 · Mob 1") && message.Contains("ET 18:00") && message.Contains("本地"));
        }
        l.Current!.Name = "假名\n/sh test";
        True(l.Announcement(key, Seen) == null);
    }
}
