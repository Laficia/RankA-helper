using HuntHelper;
using HuntHelper.Utilities;
using HuntHelper.Managers.Hunts.Models;
using Newtonsoft.Json;

internal static partial class Program
{
    private static readonly (string Name, Action Run)[] LeaderChecks =
    [
        ("S leader defaults off for new and existing profiles and does not mutate a disabled train", LeaderDefault),
        ("S leader follows server tabs, row order and instances independently of the browsed world", LeaderOrder),
        ("S route hover previews the exact clipboard text and follows living stops", LeaderCopy),
        ("S death holds the current station, next macro and thanks until explicit advancement", LeaderWaitForAdvance),
        ("S pending death survives reorder but stale keys and removed records cannot advance", LeaderPendingOrder),
        ("S undo of an already dead last station restores progress without reviving the hunt", LeaderLastDead),
        ("S public ET is scoped to a living station and avoids duplicate rollover", LeaderPublicEt),
        ("S manual clocks win through undo and clearing a time reopens public ET capture", LeaderManualEt),
        ("Hunt names space only masked runs and keep original game fields intact", FilteredNames),
        ("S leader hover matches copy, report, next and thanks without sending or advancing", LeaderPreviews),
        ("S all-world order interleaves servers, survives reload and preserves hidden version slots", LeaderInterleave),
        ("Editing an S trigger binds it to one instance, survives reload and never leaks in a share", LeaderTrigger),
        ("Joint triggers keep each player's world, reject duplicate IDs and stay out of exports", JointTrigger),
        ("S leader next sends the saved S macro and next living station's flag without advancing", LeaderNext),
        ("advance backs up only the correct world and undo rejects a newer Sonar kill", LeaderAdvance),
        ("ET accepts both colons, freezes one deadline and remains at zero beyond the next ET day", LeaderTime),
        ("LT picks the next local date, rejects the wrong clock and preserves the station on undo", LeaderLocalTime),
        ("LT report has a native local glyph and only an explicit LT countdown adds the suffix", LeaderLocalReport),
        ("same-position imports never inherit an old clock or its queued UI actions", LeaderReplace),
        ("Current station sends the exact game tokens, fails closed on an advanced stop and never advances", LeaderCall),
        ("S leader reports use only the requested native shout and correct unset or ET marker", LeaderReport)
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
        True(!leader.Advance("", Seen) && !f.Rows(101)[0].Dead);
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
        True(!leader.Advance(view.CurrentKey, Seen));
        var prior = leader.CurrentKey;
        f.Manager.SwapTrainMobs(0, 1);
        True(!leader.SetTime(prior, 60, Seen));
        True(leader.View(Seen, true).Current.EndsWith("2线"));
        f.Manager.SetDead(0, true);
        Equal("【A服】地图 1线→【B服】地图 1线", leader.Route());
        True(leader.View(Seen, false).Current.EndsWith("2线"));
        True(leader.View(Seen, false).Next.EndsWith("1线"));
        True(leader.Advance(leader.CurrentKey, Seen));
        True(leader.View(Seen, false).Current.EndsWith("1线"));
    }

    private static void LeaderWaitForAdvance()
    {
        using var f = new TrainFixture();
        using var chat = new MacroQueueChecks.Fixture();
        f.Manager.AddMob(Mob(1, 1));
        f.VisitedWorld = WorldB;
        f.Manager.AddMob(Mob(2, 1, position: new(18, 12)));
        f.Manager.AddMob(Mob(3, 1, position: new(21, 15)));
        var a = f.Rows(101)[0];
        var b = f.Rows(102)[0];
        var c = f.Rows(102)[1];
        True(f.Manager.SaveTrigger(a, "小乙", 102, "B服"));
        var leader = NewLeader(f);
        leader.ThanksState = m => (true, "/sh 感谢 " + m.TriggerLabel);
        var key = leader.View(Seen, true).CurrentKey;
        True(leader.SetTime(key, 720, Seen));
        chat.Config.PointMacros.S = "/sh 下一站【<服务器>】<名字><flag>";
        chat.Sender.SendNextS(leader, key, b);
        True(f.Manager.MarkSonarKilled(Mob(1, 1), Seen.AddSeconds(1), out _));
        var held = leader.View(Seen.AddSeconds(1), true);
        True(held.CurrentKey == key && leader.Current == a && leader.Next == b && a.Dead);
        True(held.CanNext && held.CanThank && !held.CanReport && leader.Announcement(key) == null);
        Equal("已击杀 1 · 剩余 2", held.Progress);
        Equal("小乙@B服", held.CurrentTrigger);
        Equal("/sh 感谢 小乙@B服", held.ThanksPreview);
        Equal("12:00", leader.Input);
        chat.Framework.Tick();
        var sent = chat.Host.Submitted.Single();
        Equal("/sh 下一站【B服】Mob 2<flag>", sent.Text);
        True(sent.Flag is { X: 18, Z: 12 });
        True(!leader.TryApplyPublicEt(840, 101, 134, 1, Seen));
        True(leader.Advance(key, Seen) && leader.Current == b && leader.Next == c && !b.Dead);
        True(!leader.Advance(key, Seen));
        True(leader.Undo(leader.CurrentKey, Seen) && leader.Current == a && a.Dead && !b.Dead);
        Equal("12:00", leader.Input);
        True(leader.Advance(leader.CurrentKey, Seen) && leader.Current == b && !b.Dead);
        True(f.Manager.TrainRemoveDead() == 1);
        True(!leader.Undo(leader.CurrentKey, Seen));
    }

    private static void LeaderPendingOrder()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 1)); f.Manager.AddMob(Mob(2, 1)); f.Manager.AddMob(Mob(3, 1));
        var leader = NewLeader(f);
        var key = leader.View(Seen, true).CurrentKey;
        var a = f.Rows(101)[0];
        var b = f.Rows(101)[1];
        var c = f.Rows(101)[2];
        f.Manager.SetDead(a, true);
        True(leader.Matches(key) && leader.Current == a && leader.Next == b);
        f.Manager.SwapTrainMobs(b, c);
        True(!leader.Advance(key, Seen) && leader.Current == a && leader.Next == c);
        var reordered = leader.CurrentKey;
        True(leader.StillNext(reordered, c) && !leader.StillNext(key, b));
        True(f.Manager.TrainRemoveDead() == 1);
        True(!leader.Advance(reordered, Seen) && leader.Current == c && !c.Dead && leader.Next == b);
    }

    private static void LeaderLastDead()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob());
        var leader = NewLeader(f);
        var key = leader.View(Seen, true).CurrentKey;
        f.Manager.SetDead(0, true);
        var held = leader.View(Seen, true);
        True(held.CurrentKey == key && !held.CanNext && !held.CanReport);
        True(leader.Advance(key, Seen) && leader.Current == null && !leader.Advance(key, Seen));
        True(leader.Undo(leader.CurrentKey, Seen) && leader.Current == f.Rows(101)[0]);
        True(f.Rows(101)[0].Dead && leader.CurrentKey != key);
    }

    private static void LeaderPublicEt()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 2));
        var now = DateTimeOffset.UnixEpoch;
        var settings = new HuntTrainSettings();
        var leader = new STrainLeader(f.Manager, settings);
        bool Apply(int minute) => leader.TryApplyPublicEt(minute, 101, 134, 2, now);
        True(!Apply(720));
        settings.STrainLeaderEnabled = true;
        True(!Apply(-1) && !Apply(1440));
        True(!leader.TryApplyPublicEt(1, 102, 134, 2, now));
        True(!leader.TryApplyPublicEt(1, 101, 133, 2, now));
        True(!leader.TryApplyPublicEt(1, 101, 134, 1, now));
        True(!leader.TryApplyPublicEt(1, 101, 134, 0, now));
        True(Apply(1) && leader.Input == "00:01" && !leader.LocalInput && !leader.CountdownInput);
        True(!Apply(1439) && leader.Input == "00:01");
        Equal("00:03", leader.View(now, true).Countdown);
        now = now.AddSeconds(10);
        True(!Apply(1));
        Equal("00:00", leader.View(now, true).Countdown);
        True(!Apply(900) && leader.Input == "00:01");
        f.Manager.SetDead(0, true);
        True(!Apply(901) && leader.Input == "00:01");
        f.Rows(101).ReplaceWith([Mob(1, 2)]);
        True(Apply(901) && leader.Input == "15:01");
    }

    private static void LeaderManualEt()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 0)); f.Manager.AddMob(Mob(2, 0));
        var leader = NewLeader(f);
        bool Apply(int minute) => leader.TryApplyPublicEt(minute, 101, 134, 0, Seen);
        True(Apply(600));
        var key = leader.CurrentKey;
        True(leader.SetTime(key, 720, Seen) && !Apply(721) && leader.Input == "12:00");
        True(leader.SetTime(key, 840, Seen, true, true) && !Apply(841) && leader.LocalInput && leader.CountdownInput);
        True(leader.Advance(key, Seen) && Apply(901));
        True(leader.Undo(leader.CurrentKey, Seen));
        True(!Apply(902) && leader.Input == "14:00" && leader.LocalInput && leader.CountdownInput);
        True(leader.SetTime(leader.CurrentKey, null, Seen) && leader.Input == "");
        True(Apply(900) && !Apply(903) && leader.Input == "15:00" && !leader.LocalInput);
    }

    private static void LeaderCopy()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 0)); f.Manager.AddMob(Mob(2, 2));
        var l = NewLeader(f);
        string? pasted = null;
        var hover = l.View(Seen, true).RoutePreview;
        l.CopyRoute(text => { pasted = text; return true; }, Seen);
        Equal("【A服】地图→地图 2线", pasted);
        Equal(pasted, l.View(Seen.AddSeconds(60), true).RoutePreview);
        Equal(hover, pasted);
        l.CopyRoute(_ => false, Seen);
        True(l.View(Seen, true).Feedback.Contains("失败"));
        Equal(pasted, l.View(Seen, true).RoutePreview);
        f.Manager.SetDead(0, true);
        Equal("【A服】地图 2线", l.View(Seen, true).RoutePreview);
        Equal("【A服】地图 2线", l.Route());
    }

    private static void FilteredNames()
    {
        int calls = 0;
        var spaced = new HuntNameSpacing(s =>
        {
            calls++;
            return s switch
            {
                "测试本名" => "**本名",
                "甲乙丙丁戊" => "**丙**",
                "甲乙丙" => "*丙",
                "𠀀字" => "**",
                "临时" => null,
                _ => s
            };
        });
        Equal("测.试本名", spaced.Format("测试本名"));
        Equal("测.试本名", spaced.Format("测试本名"));
        Equal(1, calls);
        Equal("甲.乙丙丁.戊", spaced.Format("甲乙丙丁戊"));
        Equal("甲.乙丙", spaced.Format("甲乙丙"));
        Equal("𠀀.字", spaced.Format("𠀀字"));
        Equal("正常", spaced.Format("正常"));
        Equal("临时", spaced.Format("临时"));
        Equal("<flag>", spaced.Format("<flag>"));
        Equal(6, calls);
        var mob = new HuntTrainMob("测试本名",1,134,30,1,"甲乙丙丁戊",new(15,18),Seen,worldId: 102,worldName: "测试本名");
        const string template = "/sh 测试本名【<服务器>】<名字> <map><flag>";
        var s = HuntPointChatDelivery.Build(HuntPointMacro.Expand(template, mob, "S", 101, spaced.Format)).Single();
        Equal("/sh 测试本名【测试本名】测.试本名 甲.乙丙丁.戊<flag>", s.Text);
        True(s.UsesFlag);
        var a = HuntPointChatDelivery.Build(HuntPointMacro.Expand(template, mob, "A", 101, spaced.Format)).Single();
        Equal("/sh 测试本名【测试本名】测试本名 甲.乙丙丁.戊<flag>", a.Text);
        Equal("/target 测试本名", HuntPointChatDelivery.Build(HuntPointMacro.Expand("/target <name>", mob, "S", 101, spaced.Format)).Single().Text);
        Equal("测试本名", mob.Name);
        Equal("甲乙丙丁戊", mob.MapName);
    }

    private static void LeaderPreviews()
    {
        using var f = new TrainFixture();
        using var chat = new MacroQueueChecks.Fixture();
        f.Manager.AddMob(Mob(1,0));
        f.VisitedWorld = WorldB;
        f.Manager.AddMob(Mob(2,1,position:new(12,17)));
        var first = f.Rows(101)[0];
        var next = f.Rows(102)[0];
        first.Name = next.Name = "测试本名";
        True(f.Manager.SaveTrigger(first, "甲乙", 102, "B服"));
        chat.Config.PointMacros.S = "/sh <名字>【<服务器>】<flag><wait.1>\n/y <name>";
        chat.Sender.FormatName = new HuntNameSpacing(s => s.Replace("测试","**").Replace("地图","**")).Format;
        chat.Sender.IsCurrentTarget = mob => mob == first;
        var l = new STrainLeader(f.Manager, new HuntTrainSettings { STrainLeaderEnabled = true }, chat.Sender);
        l.ThanksState = m => (true, "/sh 感谢【" + m.TriggerLabel + "】");
        var hover = l.View(Seen, true);
        True(hover.CanThank && hover.ThanksPreview == "/sh 感谢【甲乙@B服】");
        Equal("【A服】地.图→【B服】地.图 1线", hover.RoutePreview);
        Equal(hover.RoutePreview, l.Route());
        Equal(hover.ReportPreview, l.Announcement(hover.CurrentKey));
        True(hover.ReportPreview.Contains("【 测.试本名 】") && hover.ReportPreview.Contains("<targethpp>"));
        True(hover.NextPreview.StartsWith("/sh 测.试本名【B服】<flag>\n/y 测.试本名\n") &&
             hover.NextPreview.EndsWith("(12.0, 17.0)") && !hover.NextPreview.Contains("wait"));
        True(!chat.Sender.Busy && chat.Host.Submitted.Count == 0 && l.Current == first);
        chat.Sender.SendNextS(l,hover.CurrentKey,next);
        chat.Framework.Tick();
        Equal(hover.NextPreview.Split('\n')[0],chat.Host.Submitted.Single().Text);
        True(!l.View(Seen, false).CanThank);
        chat.Sender.IsCurrentTarget = _ => false;
        True(l.Announcement(hover.CurrentKey)!.Contains("<t>"));
        chat.Config.PointMacros.SeparateFilteredHuntNames = false;
        var plain = l.View(Seen, true);
        True(plain.NextPreview.Contains("测试本名") && !plain.RoutePreview.Contains('.'));
        chat.Config.PointMacros.S = "/sh 改动<服务器>";
        Equal("/sh 改动B服",l.View(Seen,true).NextPreview);
        True(!first.Dead && !next.Dead && first.Name == "测试本名");
    }

    private static void LeaderInterleave()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 1)); f.Manager.AddMob(Mob(1, 2));
        f.VisitedWorld = WorldB;
        f.Manager.AddMob(Mob(1, 1)); f.Manager.AddMob(Mob(1, 2));
        var l = NewLeader(f);
        var rows = f.Manager.GetAllTrainRecords([101,102]);
        var a = rows[0]; var b = rows[1]; var c = rows[2]; var d = rows[3];
        var key = l.View(Seen, true).CurrentKey;
        True(!f.Manager.ReorderSAll([101,102], rows, [a,c,b,b]));
        True(f.Manager.ReorderSAll([101,102], rows, [a,c,b,d]));
        True(!l.Matches(key) && l.Next == c && l.Current == a);
        True(f.Manager.GetAllTrainRecords([102,101]).SequenceEqual([a,c,b,d]));
        True(!f.Manager.ReorderSAll([101,102], rows, [d,c,b,a]));
        True(f.Manager.ReorderSAll([101,102], [a,b,d], [d,b,a]));
        True(f.Manager.GetAllTrainRecords().SequenceEqual([d,c,b,a]));
        True(f.Rows(101).SequenceEqual([b,a]) && f.Rows(102).SequenceEqual([d,c]));
        f.Manager.SwapTrainMobs(b,a);
        True(f.Manager.GetAllTrainRecords().SequenceEqual([d,c,a,b]));
        Equal("【B服】地图 2线→地图 1线→【A服】地图 1线→地图 2线", l.Route());
        f.Manager.LoadHuntTrainRecord();
        Equal("【B服】地图 2线→地图 1线→【A服】地图 1线→地图 2线", l.Route());
        f.Manager.AddMob(Mob(9, 0));
        True(f.Manager.GetAllTrainRecords().Last().MobID == 9);
        True(f.Manager.GetAllTrainRecords().All(x=>f.Rows(x.WorldID).Contains(x)));
    }

    private static void LeaderTrigger()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 1)); f.Manager.AddMob(Mob(1, 2));
        f.VisitedWorld = WorldB; f.Manager.AddMob(Mob(1, 1));
        var l = NewLeader(f);
        var key = l.View(Seen, true).CurrentKey;
        var one = f.Rows(101)[0];
        True(f.Manager.SaveTrigger(one, "晚风拂月", 102, "B服"));
        var shown = l.View(Seen, true);
        Equal(key, shown.CurrentKey);
        Equal("晚风拂月@B服", shown.CurrentTrigger);
        Equal("", shown.NextTrigger);
        Equal("", f.Rows(102)[0].TriggerLabel);
        True(!f.Manager.SaveTrigger(one, "a<flag>", 102, "B服"));
        var share = ExportImport.Import(f.Manager.ExportAllTrains(), new List<HuntTrainMob>());
        True(share.Count == 3 && share.All(m => m.TriggerName == "" && m.TriggerWorldID == 0 && m.TriggerWorldName == ""));
        f.Manager.LoadHuntTrainRecord();
        True(!f.Manager.SaveTrigger(one, "过期", 101, "A服"));
        Equal("晚风拂月@B服", l.View(Seen, true).CurrentTrigger);
        True(f.Manager.SaveTrigger(f.Rows(101)[0], "", 0, ""));
        Equal("", l.View(Seen, true).CurrentTrigger);
        True(f.Manager.RestoreSnapshot(f.Manager.Snapshots.List().First().Id));
        Equal("晚风拂月@B服", l.View(Seen, true).CurrentTrigger);
    }

    private static void JointTrigger()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 1));
        var mob = f.Rows(101)[0];
        HuntTrigger[] people = [new("甲", 101, "A服"), new("甲", 102, "B服"), new("乙", 101, "A服")];
        True(f.Manager.SaveTrigger(mob, people));
        True(!f.Manager.SaveTrigger(mob, [people[0], people[0] with { Name = " 甲 " }]));
        True(!f.Manager.SaveTrigger(mob, [people[0], people[1] with { Name = "<flag>" }]));
        True(mob.MatchesTriggers(people));
        Equal("甲@A服、甲@B服、乙@A服", mob.TriggerLabel);
        var catalog = new HuntFinderWorldCatalog([new(101, "A服", "", 0), new(102, "B服", "", 0)], false);
        True(HuntTriggerThanks.TryRenderStandard(people, catalog, out var standard, out _));
        Equal("/sh 感谢本S的触发【甲@A服、甲@B服、乙@A服】", standard);
        True(HuntTriggerThanks.TryRenderJoint(people, catalog, out var line, out _));
        Equal("/sh 感谢【甲@A服、甲@B服、乙@A服】的共同触发", line);
        True(!HuntTriggerThanks.TryRenderJoint([people[0] with { WorldName = "B服" }], catalog, out _, out _));
        True(!HuntTriggerThanks.TryRenderJoint([people[0], people[0]], catalog, out _, out _));
        True(!HuntTriggerThanks.TryRenderJoint(Enumerable.Range(1, 100)
            .Select(i => people[0] with { Name = "触发者" + i }).ToArray(), catalog, out _, out _));
        var shared = ExportImport.Import(f.Manager.ExportAllTrains(), new List<HuntTrainMob>()).Single();
        True(!JsonConvert.SerializeObject(shared).Contains("Trigger"));
        True(mob.MatchesTriggers(people));
        f.Manager.LoadHuntTrainRecord();
        True(f.Rows(101)[0].MatchesTriggers(people));
        True(f.Manager.SaveTrigger(f.Rows(101)[0], []));
        True(f.Rows(101)[0].GetTriggers().Count == 0);
        True(f.Manager.RestoreSnapshot(f.Manager.Snapshots.List().First().Id));
        True(f.Rows(101)[0].MatchesTriggers(people));
    }

    private static void LeaderNext()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1,0)); f.Manager.AddMob(Mob(2,0));
        f.Manager.SetDead(1,true);
        f.VisitedWorld = WorldB;
        f.Manager.AddMob(Mob(3,2,position:new(18,12)));
        var l = NewLeader(f);
        var view = l.View(Seen, true);
        True(view.CanNext && !l.View(Seen, false).CanNext);
        using var chat = new MacroQueueChecks.Fixture();
        chat.Config.PointMacros.S = "/sh 车头【<服务器>】<名字><flag>";
        var target = l.Next!;
        chat.Sender.SendNextS(l,view.CurrentKey,target);
        chat.Framework.Tick();
        var sent = chat.Host.Submitted.Single();
        Equal("/sh 车头【B服】Mob 3<flag>", sent.Text);
        True(sent.Flag is { X: 18, Z: 12 } && !l.Current!.Dead && l.Current.MobID == 1 && !target.Dead);
        chat.Sender.SendNextS(l,view.CurrentKey,target);
        f.Manager.SetDead(target,true);
        chat.Framework.Tick();
        True(chat.Host.Submitted.Count == 1 && !chat.Sender.Busy && !l.View(Seen,true).CanNext);
        True(!l.Advance(view.CurrentKey, Seen));
        True(!f.Rows(101)[0].Dead);
    }

    private static void LeaderAdvance()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 0)); f.VisitedWorld = WorldB; f.Manager.AddMob(Mob(1, 0));
        var leader = NewLeader(f);
        var key = leader.View(Seen, true).CurrentKey;
        True(leader.SetTime(key, 720, Seen));
        True(leader.Advance(key, Seen));
        True(f.Rows(101)[0].Dead && !f.Rows(102)[0].Dead);
        True(!leader.Advance(key, Seen));
        Equal("【B服】地图", leader.Route());
        True(leader.Undo(leader.CurrentKey, Seen) && !f.Rows(101)[0].Dead);
        Equal("12:00", leader.Input);
        True(leader.Advance(leader.CurrentKey, Seen));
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

    private static void LeaderLocalTime()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 0)); f.Manager.AddMob(Mob(2, 0));
        var now = new DateTimeOffset(new DateTime(2026, 12, 13, 23, 58, 0, DateTimeKind.Local)).ToUniversalTime();
        var l = NewLeader(f);
        var key = l.View(now, true).CurrentKey;
        foreach (var input in new[] { "00:03", "０：０３", "0003", "LT 00：03", "ＬＴ０００３", "\uE0D000:03" })
            True(EorzeaChatTime.TryParseInput(input, out var minute, local: true) && minute == 3);
        foreach (var invalid in new[] { "ET 00:03", "\uE0D200:03", "24:00", "12:60", "00:03:00", "LT" })
            True(!EorzeaChatTime.TryParseInput(invalid, out _, local: true));
        True(!EorzeaChatTime.TryParseInput("LT 1800", out _));
        True(!l.LocalInput && !l.CountdownInput);
        True(l.SetTime(key, 1438, now, local: true));
        Equal("00:00", l.View(now, true).Countdown);
        True(l.SetTime(key, 1437, now, local: true));
        Equal("23:59:00", l.View(now, true).Countdown);
        True(l.SetTime(key, 3, now, local: true, countdown: true));
        var view = l.View(now, true);
        Equal("LT 12-14 00:03", view.Clock);
        Equal("05:00", view.Countdown);
        Equal("本地 12-14 00:03 开始倒计时", STrainLeader.PreviewLocal(3,now,true));
        True(view.StartsCountdown && l.LocalInput && l.CountdownInput);
        True(l.Advance(key, now));
        True(!l.LocalInput && !l.CountdownInput && l.Input == "");
        True(l.Undo(l.CurrentKey, now.AddMinutes(1)));
        True(l.LocalInput && l.CountdownInput && l.Input == "00:03");
        Equal("04:00", l.View(now.AddMinutes(1), true).Countdown);
        Equal("00:00", l.View(now.AddDays(1), true).Countdown);
    }

    private static void LeaderLocalReport()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 0));
        var l = NewLeader(f);
        var key = l.View(Seen, true).CurrentKey;
        const string prefix = "/sh \uE0C0 》<pos> 恶名精英》\uE083级【 <t> 】，当前HP》<targethpp>《， ";
        foreach (var (minute, local, countdown, expected) in new (int?,bool,bool,string)[]
        {
            (1080, true, false, "\uE0D0【18:00】"),
            (1080, true, true, "\uE0D0【18:00】开始倒计时"),
            (1080, false, true, "\uE0D2【18:00】"),
            (null, true, true, "\uE0D2/\uE0D0【未定】")
        })
        {
            True(l.SetTime(key, minute, Seen, local, countdown));
            Equal(minute.HasValue && local && countdown, l.View(Seen,true).StartsCountdown);
            using var chat = new MacroQueueChecks.Fixture();
            chat.Sender.SendTemplate(l.Announcement(key)!, l.Current, "S");
            chat.Framework.Tick();
            var sent = chat.Host.Submitted.Single();
            Equal(prefix + expected, sent.Text);
            True(sent.Flag == null && !chat.Sender.Busy);
        }
    }

    private static void LeaderReplace()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob());
        var l = NewLeader(f);
        var key = l.View(Seen, true).CurrentKey;
        True(l.SetTime(key, 240, Seen));
        f.Rows(101).ReplaceWith([Mob()]);
        True(!l.Advance(key, Seen) && !l.SetTime(key, 720, Seen));
        Equal("未定", l.View(Seen, true).Countdown);
        True(!l.Current!.Dead);
    }

    private static void LeaderCall()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 2));
        var leader = NewLeader(f);
        var key = leader.View(Seen, true).CurrentKey;
        var station = leader.Current!;
        using var chat = new MacroQueueChecks.Fixture();
        const string template = HuntHelper.Gui.Native.TrainLeaderView.CurrentCall;
        bool Valid() => leader.Matches(key) && leader.Current == station && !station.Dead;
        chat.Sender.SendTemplate(template, station, "S", Valid);
        chat.Framework.Tick();
        var sent = chat.Host.Submitted.Single();
        Equal("/sh \uE034【<t>】这是什么库啵？原来是\uE071/\uE083级恶名精英在<pos>，血量<targethpp>\uE034", sent.Text);
        True(sent.Flag == null && !chat.Sender.Busy && Valid());
        chat.Sender.SendTemplate(template, station, "S", Valid);
        f.Manager.SetDead(0, true);
        chat.Framework.Tick();
        True(chat.Host.Submitted.Count == 1 && !chat.Sender.Busy);
    }

    private static void LeaderReport()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 2));
        var l = NewLeader(f);
        var key = l.View(Seen, true).CurrentKey;
        const string prefix = "/sh \uE0C0 》<pos> 恶名精英》\uE083级【 <t> 】，当前HP》<targethpp>《， ";
        Equal(prefix + "\uE0D2/\uE0D0【未定】", l.Announcement(key));
        True(l.SetTime(key, 1080, Seen));
        var template = l.Announcement(key)!;
        Equal(prefix + "\uE0D2【18:00】", template);
        using var chat = new MacroQueueChecks.Fixture();
        chat.Sender.SendTemplate(template, l.Current, "S");
        chat.Framework.Tick();
        var sent = chat.Host.Submitted.Single();
        Equal(template, sent.Text);
        True(sent.Flag == null && !chat.Sender.Busy);
        f.Manager.SetDead(0, true);
        True(l.Announcement(key) == null);
    }
}
