using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using HuntHelper.Managers.Hunts;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using Newtonsoft.Json;

internal static class RecoveryChecks
{
    public static readonly (string Name, Action Run)[] Tests =
    [
        ("drag reorder inserts visible records without moving hidden versions or other servers", DragReorder),
        ("drag reorder ignores invalid, stale, foreign and unchanged record sets", InvalidReorder),
        ("S drag order persists and undo restores the previous server order", SReorder),
        ("Sonar failures distinguish name map world coordinates and conflicting instances", Diagnostics),
        ("legacy records never fabricate an origin or local observation time", LegacyTimes),
        ("upgrade restores unambiguous platform times without relabeling Sonar chat receipts", LegacySnapshotTimes),
        ("train tooltips follow the newer platform timestamp independently of origin and local receipt", LatestReport),
        ("live patrol verifies exactly one record and retains external reports after a restart", PatrolReport),
        ("live observations record real scan provenance without losing Sonar receipt time", ScanTimes),
        ("Sonar receipt does not overwrite a known actual observation time", SonarTimes),
        ("imports stamp import provenance and retain supplied observation evidence", ImportTimes),
        ("record deletion captures a frozen snapshot before mutation", DeleteUndo),
        ("server restoration preserves later edits to unrelated servers", ScopedRestore),
        ("importing a new server can be undone back to an empty destination", ImportUndo),
        ("A and S histories cannot restore each other's files", IndependentHistories),
        ("recovery snapshots and their scope survive a manager restart", Reload),
        ("manual changes retain only ten recovery snapshots and scans create none", Rotation),
        ("snapshot creation failure prevents destructive mutation", BackupFailure),
        ("live record save failure rolls the in-memory mutation back", SaveFailure),
        ("invalid snapshot identifiers and corrupt snapshots preserve current data", InvalidSnapshot),
        ("restoring a backup also backs up the present and preserves manual death guards", RestoreAgain),
        ("clear-all atomically clears all servers and can restore them with one snapshot", ClearAllUndo),
        ("clear-all keeps records added after confirmation opened and ignores foreign rows", ClearAllCaptured),
        ("clear-all save failure preserves all servers and recording state", ClearAllFailure),
        ("clear-all in A storage cannot erase independent S records", ClearAllRankIsolation),
        ("all-world cleanup removes only dead records across expansions and can be undone once", ClearDeadUndo),
        ("death cleanup preserves unchecked twins and historical Sonar deaths in stored order", ClearDeadKeepsUnchecked),
        ("all-world cleanup preserves recording and every record when the backup or save fails", ClearDeadFailure),
        ("aggregate rows honor world-tab order and mutations use their original world", AggregateActions),
    ];
    private static readonly DateTime Seen = new(2026,10,24,10,0,0,DateTimeKind.Utc);
    private static readonly HuntTrainWorld A=new(101,"A服","",0), B=new(102,"B服","",0);
    private static void Check(bool value){if(!value)throw new Exception("Recovery/provenance assertion failed");}
    private static HuntTrainMob Mob(uint id=1,uint world=101) => new("测试",id,134,30,1,"地图",new(20,20),Seen,false,world,world==101?"A服":"B服");
    private sealed class Host:IChatGui,IGameGui
    {
        public void Print(SeString _) => throw new Exception("Unexpected chat send");
        public void OpenMapWithMapLink(MapLinkPayload _) => throw new Exception("Unexpected map UI");
    }
    private sealed record Npc(uint NameId,Vector3 Position):IBattleNpc {public SeString Name=>new(){TextValue="测试"};}
    private sealed class Fixture:IDisposable
    {
        public TemporaryDirectory Dir {get;}=new();
        public string FilePath=>Path.Combine(Dir.Path,"HuntTrain.json");
        public HuntTrainWorld World=A;
        public TrainManager M {get;}
        public Fixture(){M=new(new Host(),new Host(),FilePath,()=>World);}
        public void Dispose(){M.Dispose();Dir.Dispose();}
    }
    private static void DragReorder()
    {
        using var f=new Fixture();foreach(var id in new uint[]{1,90,2,91,3})f.M.AddMob(Mob(id));
        f.World=B;f.M.AddMob(Mob(7));f.M.SelectWorld(101);
        var rows=f.M.HuntTrain.Where(m=>m.MobID<90).ToArray();
        Check(f.M.ReorderTrainMobs(rows,new[]{rows[1],rows[2],rows[0]}));
        Check(f.M.HuntTrain.Select(m=>m.MobID).SequenceEqual(new uint[]{2,90,3,91,1}));
        Check(f.M.GetTrainRecords(102).Single().MobID==7 && ReferenceEquals(f.M.HuntTrain[4],rows[0]));
        var snapshot=f.M.Snapshots.List().Single();Check(snapshot.Operation=="拖拽调整车序");
        Check(f.M.RestoreSnapshot(snapshot.Id) && f.M.HuntTrain.Select(m=>m.MobID).SequenceEqual(new uint[]{1,90,2,91,3}));
    }

    private static void ClearDeadUndo()
    {
        using var f = new Fixture();
        using var s = new TrainManager(new Host(), new Host(), Path.Combine(f.Dir.Path, "SRankTrain.json"), () => A);
        var m = f.M;
        m.AddMob(Mob(1)); m.AddMob(Mob(2)); m.AddMob(Mob(3));
        m.SelectWorld(A.WorldID); m.SetDead(0, true); m.SetDead(2, true);
        f.World = B;
        m.AddMob(Mob(1)); m.SetDead(m.GetTrainRecords(B.WorldID).Single(), true);
        s.AddMob(Mob(4)); s.SetDead(0, true);
        m.RecordTrain = true;
        var snapshots = m.Snapshots.List().Count;
        Check(m.TrainRemoveDead() == 3 && m.RecordTrain);
        Check(m.GetWorlds().Single().WorldID == A.WorldID && m.GetTrainRecords(A.WorldID).Single().MobID == 2);
        Check(m.TrainRemoveDead() == 0 && m.Snapshots.List().Count == snapshots + 1);
        Check(s.HuntTrain.Single().Dead);
        var undo = m.Snapshots.List().Single(x => x.Operation == "清理死亡");
        Check(undo.Worlds.Order().SequenceEqual(new[] { A.WorldID, B.WorldID }) && m.RestoreSnapshot(undo.Id));
        Check(m.GetTrainRecords(A.WorldID).Select(x => x.Dead).SequenceEqual(new[] { true, false, true }));
        Check(m.GetTrainRecords(B.WorldID).Single().Dead);
    }

    private static void ClearDeadKeepsUnchecked()
    {
        using var f = new Fixture();
        f.M.RecordTrain = true;
        f.M.AddMob(Mob(10));
        f.M.AddMob(Mob(20));
        f.M.SetDead(f.M.GetTrainRecords(A.WorldID)[1], true);
        f.World = B;
        f.M.AddMob(Mob(20));
        f.M.AddMob(Mob(11));
        var living = f.M.GetTrainRecords(B.WorldID).ToArray();
        living[0].SonarKilledUtc = DateTime.UtcNow.AddDays(-1);
        Check(f.M.TrainRemoveDead() == 1);
        Check(f.M.GetTrainRecords(B.WorldID).SequenceEqual(living));
        Check(f.M.GetTrainRecords(A.WorldID).Single().MobID == 10);
        var snapshotCount = f.M.Snapshots.List().Count;
        Check(f.M.TrainRemoveDead() == 0 && f.M.Snapshots.List().Count == snapshotCount);
    }

    private static void ClearDeadFailure()
    {
        using var f = new Fixture();
        f.M.AddMob(Mob(1)); f.M.SetDead(0, true);
        f.World = B; f.M.AddMob(Mob(2)); f.M.SetDead(0, true);
        f.M.RecordTrain = true;
        using (var locked = File.Open(f.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Check(f.M.TrainRemoveDead() == 0 && f.M.ActionError != null && f.M.RecordTrain);
            Check(f.M.GetAllTrainRecords().Count(x => x.Dead) == 2);
        }

        using var blocked = new Fixture();
        var dead = Mob(3); dead.Dead = true;
        blocked.M.AddMob(dead);
        File.WriteAllText(Path.Combine(blocked.Dir.Path, "Backups"), "阻止备份目录创建");
        blocked.M.RecordTrain = true;
        Check(blocked.M.TrainRemoveDead() == 0 && blocked.M.ActionError != null && blocked.M.RecordTrain);
        Check(blocked.M.HuntTrain.Single().Dead);
    }

    private static void AggregateActions()
    {
        using var f = new Fixture();
        var m = f.M;
        m.AddMob(Mob(1)); m.AddMob(Mob(2));
        f.World = B; m.AddMob(Mob(1)); m.AddMob(Mob(3));
        m.SelectWorld(A.WorldID);
        var order = new[] { B.WorldID, A.WorldID };
        var rows = m.GetAllTrainRecords(order);
        Check(rows.Select(x => x.MobID).SequenceEqual(new uint[] { 1, 3, 1, 2 }));
        Check(rows[0] == m.GetTrainRecords(B.WorldID)[0] && rows[2] == m.HuntTrain[0]);
        m.SetDead(rows[0], true);
        Check(rows[0].Dead && !rows[2].Dead && m.SelectedWorldId == A.WorldID);
        var rev = m.RecordsRevision;
        m.SwapTrainMobs(rows[0], rows[2]);
        Check(m.RecordsRevision == rev);
        Check(!m.ReorderTrainMobs(rows, new[] { rows[0], rows[2], rows[1], rows[3] }, allWorlds: true));
        Check(m.ReorderTrainMobs(rows, new[] { rows[1], rows[0], rows[2], rows[3] }, allWorlds: true));
        Check(m.RecordsRevision != rev && m.GetTrainRecords(B.WorldID)[1] == rows[0]);
        Check(m.RestoreRecords(new[] { rows[0] }, true) == 1 && !rows[0].Dead);
        m.TrainRemove(rows[0]);
        Check(m.GetTrainRecords(B.WorldID).Single() == rows[1] && m.HuntTrain[0] == rows[2]);
        Check(m.GetAllTrainRecords(order.Reverse()).SequenceEqual(new[] { rows[2], rows[3], rows[1] }));
    }
    private static void InvalidReorder()
    {
        using var f=new Fixture();f.M.AddMob(Mob(1));f.M.AddMob(Mob(2));var rows=f.M.HuntTrain.ToArray();
        Check(!f.M.ReorderTrainMobs(rows,rows));
        Check(!f.M.ReorderTrainMobs(rows,new[]{rows[0],rows[0]}));
        Check(!f.M.ReorderTrainMobs(rows,new[]{rows[1],Mob(9)}));
        Check(!f.M.ReorderTrainMobs(new[]{rows[1],rows[0]},rows));
        f.World=B;f.M.AddMob(Mob(8));f.M.SelectWorld(102);
        Check(!f.M.ReorderTrainMobs(rows,new[]{rows[1],rows[0]}));
        Check(f.M.Snapshots.List().Count==0 && f.M.GetTrainRecords(101).Select(m=>m.MobID).SequenceEqual(new uint[]{1,2}));
    }
    private static void SReorder()
    {
        using var dir=new TemporaryDirectory();var path=Path.Combine(dir.Path,"SRankTrain.json");
        using(var s=new TrainManager(new Host(),new Host(),path,()=>A,m=>m.MobID>=20))
        {
            s.AddMob(Mob(20));s.AddMob(Mob(21));var rows=s.HuntTrain.ToArray();
            Check(s.ReorderTrainMobs(rows,new[]{rows[1],rows[0]}) && s.Snapshots.List().Count==1);
        }
        using var reload=new TrainManager(new Host(),new Host(),path,()=>A,m=>m.MobID>=20);
        Check(reload.HuntTrain.Select(m=>m.MobID).SequenceEqual(new uint[]{21,20}));
        Check(reload.RestoreSnapshot(reload.Snapshots.List().Single().Id) && reload.HuntTrain[0].MobID==20);
    }
    private static void Diagnostics()
    {
        HuntRelaySpecies[] species=[new("A",1,"测试","Test",134,7)];
        foreach(var (prefix,suffix,map,expected) in new (string,string,HuntRelayMap,string)[]{
            ("Rank A: 未知"," <A服>",new(134,30,new(20,20),42),"名称"),
            ("Rank A: 测试"," <A服>",new(135,30,new(20,20),42),"地图不匹配"),
            ("Rank A: 测试","",new(134,30,new(20,20),42),"缺少明确区服"),
            ("Rank A: 测试"," <未知服>",new(134,30,new(20,20),42),"服务器无法识别"),
            ("Rank A: 测试"," i1 i2 <A服>",new(134,30,new(20,20),42),"分线信息冲突"),
            ("Rank A: 测试"," <A服>",new(134,30,new(float.NaN,20),42),"坐标无效")})
        {
            Check(!HuntRelayParser.TryParse(prefix,suffix,map,species,new[]{A},new Dictionary<char,uint>(),Seen,out var result,out var failure));
            Check(result==null && failure.Contains(expected));
        }
        Check(HuntRelayParser.RankHint("Rank S: 测试 ")=="S" && HuntRelayParser.RankHint("普通聊天")==null);
    }
    private static void LegacyTimes()
    {
        var old=JsonConvert.DeserializeObject<HuntTrainMob>("{\"Name\":\"旧怪\",\"MobID\":1,\"TerritoryID\":134,\"MapID\":30,\"Position\":{\"X\":20,\"Y\":20},\"LastSeenUTC\":\"2026-10-24T10:00:00Z\"}")!;
        Check(old.Source==HuntRecordSource.Unknown && old.LastObservedUtc==null && old.SonarReceivedUtc==null);
        var tooltip = HuntRecordInfo.Describe(old);
        Check(tooltip.Contains("历史记录") && tooltip.Contains("尚无确认时间") && !tooltip.Contains("Sonar 接收"));
        Check(!tooltip.Contains("导入时间") && !tooltip.Contains("兼容字段") && !tooltip.Contains("历史时间不推断"));
        Check(old.WithWorld(A).LastObservedUtc==null);
    }
    private static void LegacySnapshotTimes()
    {
        using var f = new Fixture();
        var received = Seen.AddMinutes(3);
        var nest = Mob(1);
        nest.Source = HuntRecordSource.Nest;
        nest.RecordedAtUtc = received;
        var sonar = Mob(2);
        sonar.Source = HuntRecordSource.Sonar;
        sonar.RecordedAtUtc = sonar.SonarReceivedUtc = received;
        sonar.WorldPosition = new Vector3(1,2,3);
        var chat = Mob(3);
        chat.Source = HuntRecordSource.Sonar;
        chat.RecordedAtUtc = chat.SonarReceivedUtc = chat.LastSeenUTC;
        File.WriteAllText(f.FilePath, JsonConvert.SerializeObject(new[] { nest, sonar, chat }));
        f.M.LoadHuntTrainRecord();
        var rows = f.M.GetTrainRecords(A.WorldID);
        Check(rows.Single(m => m.MobID == 1).NestUpdatedUtc == Seen);
        Check(rows.Single(m => m.MobID == 2).SonarUpdatedUtc == Seen);
        Check(rows.Single(m => m.MobID == 3).SonarUpdatedUtc == null);
    }
    private static void LatestReport()
    {
        var mob = Mob();
        mob.Source = HuntRecordSource.Sonar;
        mob.SonarReceivedUtc = Seen.AddHours(1);
        mob.RecordedAtUtc = Seen.AddHours(1);
        mob.SonarKilledUtc = Seen.AddHours(2);
        Check(HuntRecordInfo.Describe(mob, out var latest) == "来源：Sonar\n最后更新：尚无确认时间" &&
            latest == HuntRecordSource.Unknown);
        mob.NestUpdatedUtc = Seen;
        mob.SonarUpdatedUtc = Seen.AddMinutes(-1);
        Check(HuntRecordInfo.Describe(mob, out latest) == $"来源：Sonar\n最后更新：{Seen.ToLocalTime():yyyy-MM-dd HH:mm:ss}" &&
            latest == HuntRecordSource.Nest);
        mob.Source = HuntRecordSource.Nest;
        mob.SonarUpdatedUtc = Seen.AddMinutes(1);
        Check(HuntRecordInfo.Describe(mob, out latest) == $"来源：雀窝\n最后更新：{Seen.AddMinutes(1).ToLocalTime():yyyy-MM-dd HH:mm:ss}" &&
            latest == HuntRecordSource.Sonar);
        var share = JsonConvert.SerializeObject(mob.ForSharing());
        Check(!share.Contains("SonarUpdatedUtc") && !share.Contains("NestUpdatedUtc"));
        Check(mob.WithWorld(B).SonarUpdatedUtc == null && mob.WithWorld(A).NestUpdatedUtc == Seen);
        mob.Source = HuntRecordSource.Scan;
        mob.LastObservedUtc = Seen;
        mob.ClearReportTimes();
        Check(HuntRecordInfo.Describe(mob, out latest).Contains("现场确认：") && latest == HuntRecordSource.Unknown);
    }
    private static void PatrolReport()
    {
        using var f = new Fixture();
        f.M.RecordTrain = true;
        var sonar = Mob();
        sonar.Source = HuntRecordSource.Sonar;
        sonar.SonarUpdatedUtc = Seen;
        var nest = Mob();
        nest.Source = HuntRecordSource.Nest;
        nest.NestUpdatedUtc = Seen.AddMinutes(1);
        nest.Position = new(31, 32);
        Check(f.M.AddLiveSnapshot([sonar, nest]) == 1);
        f.M.RecordTrain = false;
        Check(!f.M.ConfirmPatrolAlive(102, 1, 134, 30, 1) && !f.M.ConfirmPatrolAlive(101, 1, 134, 30, 2) &&
            !f.M.ConfirmPatrolAlive(101, 1, 134, 31, 1) && !f.M.ConfirmPatrolAlive(101, 1, 135, 30, 1));
        Check(f.M.HuntTrain.Single().Source == HuntRecordSource.Sonar);
        Check(f.M.ConfirmPatrolAlive(101, 1, 134, 30, 1));
        f.M.LoadHuntTrainRecord();
        var row = f.M.HuntTrain.Single();
        Check(row.LastObservedUtc.HasValue && row.Source == HuntRecordSource.Scan && row.Position == new Vector2(20,20));
        Check(row.SonarUpdatedUtc == Seen && row.NestUpdatedUtc == nest.NestUpdatedUtc);
        Check(HuntRecordInfo.Describe(row, out var latest).StartsWith("来源：现场扫描\n最后更新：") && latest == HuntRecordSource.Nest);
        row.Dead = true;
        Check(!f.M.ConfirmPatrolAlive(101, 1, 134, 30, 1) && row.Dead);
    }
    private static void ScanTimes()
    {
        using var f=new Fixture();f.M.RecordTrain=true;f.M.RecordRelay(Mob());
        var row=f.M.HuntTrain.Single();var received=row.SonarReceivedUtc;
        f.M.ObserveMob(new Npc(1,new(10,5,20)),true,134,30,1,"地图",100);
        Check(row.Source==HuntRecordSource.Scan && row.LastObservedUtc.HasValue && row.LastObservedUtc==row.LastSeenUTC && row.SonarReceivedUtc==received);
        var scan=new Npc(2,new(10,5,20)).ToHuntTrainMob(134,30,1,"地图",100);
        Check(scan.Source==HuntRecordSource.Scan && scan.LastObservedUtc.HasValue);
    }
    private static void SonarTimes()
    {
        using var f=new Fixture();var original=Mob();original.Source=HuntRecordSource.Scan;original.LastObservedUtc=Seen;original.WorldPosition=new(10,5,20);
        f.M.AddMob(original);f.M.RecordTrain=true;
        var relay=Mob();relay.LastSeenUTC=Seen.AddHours(1);f.M.RecordRelay(relay);
        var row=f.M.HuntTrain.Single();Check(row.LastObservedUtc==Seen && row.SonarReceivedUtc==Seen.AddHours(1) && row.Source==HuntRecordSource.Scan);
        relay.Position=new(35,35);relay.LastSeenUTC=Seen.AddHours(2);relay.SonarReceivedUtc=relay.LastSeenUTC;f.M.RecordRelay(relay);
        Check(row.Source==HuntRecordSource.Sonar && row.WorldPosition==null && row.LastObservedUtc==Seen);
    }
    private static void ImportTimes()
    {
        using var f=new Fixture();var row=Mob();row.Source=HuntRecordSource.Scan;row.LastObservedUtc=Seen;row.RecordedAtUtc=Seen;
        f.M.Import(new[]{row});f.M.SetImportWorld(B);var preview=f.M.ImportedTrain.Single();
        Check(preview.Source==HuntRecordSource.Import && preview.ImportedAtUtc>Seen && preview.LastObservedUtc==Seen && preview.LastSeenUTC==Seen);
        Check(row.Source==HuntRecordSource.Scan && row.ImportedAtUtc==null);
    }
    private static void DeleteUndo()
    {
        using var f=new Fixture();f.M.AddMob(Mob());f.M.AddMob(Mob(2));var original=f.M.HuntTrain[0];
        f.M.TrainRemove(original);var snapshot=f.M.Snapshots.List().Single();original.Name="修改了旧对象";
        Check(snapshot.Records.Count==2 && snapshot.Records[0].Name=="测试");
        Check(f.M.RestoreSnapshot(snapshot.Id) && f.M.HuntTrain.Count==2 && f.M.HuntTrain[0].Name=="测试");
    }
    private static void ScopedRestore()
    {
        using var f=new Fixture();f.M.AddMob(Mob());f.World=B;f.M.AddMob(Mob(2));f.M.SelectWorld(101);
        f.M.DeleteWorld(101);var snapshot=f.M.Snapshots.List().Single();
        f.M.SelectWorld(102);f.M.AddMob(Mob(3));f.M.SetDead(0,true);f.M.RecordTrain=true;
        Check(f.M.RestoreSnapshot(snapshot.Id));
        Check(f.M.GetTrainRecords(101).Count==1 && f.M.GetTrainRecords(102).Count==2 && f.M.GetTrainRecords(102)[0].Dead && f.M.RecordTrain);
    }
    private static void ImportUndo()
    {
        using var f=new Fixture();f.M.AddMob(Mob());f.M.Import(new[]{Mob(2,102)});Check(f.M.ImportTrainAll());
        var snapshot=f.M.Snapshots.List().Single();Check(snapshot.Worlds.SequenceEqual(new uint[]{102}) && snapshot.Records.Count==0);
        Check(f.M.RestoreSnapshot(snapshot.Id) && f.M.GetTrainRecords(102).Count==0 && f.M.GetTrainRecords(101).Count==1);
    }
    private static void IndependentHistories()
    {
        using var dir=new TemporaryDirectory();using var a=new TrainManager(new Host(),new Host(),Path.Combine(dir.Path,"HuntTrain.json"),()=>A);
        using var s=new TrainManager(new Host(),new Host(),Path.Combine(dir.Path,"SRankTrain.json"),()=>A,m=>m.MobID==20);
        a.AddMob(Mob());s.AddMob(Mob(20));a.SetDead(0,true);s.SetDead(0,true);
        Check(!s.RestoreSnapshot(a.Snapshots.List()[0].Id) && s.HuntTrain.Single().Dead);
        Check(s.RestoreSnapshot(s.Snapshots.List()[0].Id) && !s.HuntTrain.Single().Dead && a.HuntTrain.Single().Dead);
    }
    private static void Reload()
    {
        using var dir=new TemporaryDirectory();var file=Path.Combine(dir.Path,"HuntTrain.json");string id;
        using(var first=new TrainManager(new Host(),new Host(),file,()=>A)){first.AddMob(Mob());first.DeleteWorld(101);id=first.Snapshots.List().Single().Id;}
        using var reload=new TrainManager(new Host(),new Host(),file,()=>A);
        Check(reload.Snapshots.List().Single().Id==id && reload.RestoreSnapshot(id) && reload.HuntTrain.Count==1);
    }
    private static void Rotation()
    {
        using var f=new Fixture();f.M.AddMob(Mob());Check(f.M.Snapshots.List().Count==0);
        for(var i=0;i<22;i++)f.M.SetDead(0,i%2==0);
        Check(f.M.Snapshots.List().Count==10 && Directory.GetFiles(Path.Combine(f.Dir.Path,"Backups","HuntTrain"),"*.json").Length==10);
    }
    private static void BackupFailure()
    {
        using var f=new Fixture();f.M.AddMob(Mob());var original=File.ReadAllText(f.FilePath);
        File.WriteAllText(Path.Combine(f.Dir.Path,"Backups"),"阻止目录创建");f.M.DeleteWorld(101);
        Check(f.M.HuntTrain.Count==1 && File.ReadAllText(f.FilePath)==original && f.M.ActionError!.Contains("备份失败"));
    }
    private static void SaveFailure()
    {
        using var f=new Fixture();f.M.AddMob(Mob());
        using(var locked=File.Open(f.FilePath,FileMode.Open,FileAccess.Read,FileShare.None))
        { f.M.DeleteWorld(101);Check(f.M.HuntTrain.Count==1 && f.M.ActionError!.Contains("保存失败")); }
        Check(JsonConvert.DeserializeObject<List<HuntTrainMob>>(File.ReadAllText(f.FilePath))!.Count==1);
    }
    private static void InvalidSnapshot()
    {
        using var f=new Fixture();f.M.AddMob(Mob());f.M.SetDead(0,true);var id=f.M.Snapshots.List()[0].Id;
        Check(!f.M.RestoreSnapshot("../HuntTrain") && f.M.HuntTrain.Single().Dead);
        File.WriteAllText(Path.Combine(f.Dir.Path,"Backups","HuntTrain",id+".json"),"corrupt");
        Check(!f.M.RestoreSnapshot(id) && f.M.HuntTrain.Single().Dead);
    }
    private static void RestoreAgain()
    {
        using var f=new Fixture();f.M.AddMob(Mob());f.M.SetDead(0,true);var id=f.M.Snapshots.List()[0].Id;
        var manual=0;f.M.ManualDeadStateChanged+=_=>manual++;f.M.RecordTrain=true;
        Check(f.M.RestoreSnapshot(id) && !f.M.HuntTrain.Single().Dead && !f.M.RecordTrain && manual==1);
        var redo=f.M.Snapshots.List()[0];Check(redo.Operation=="恢复备份前" && f.M.RestoreSnapshot(redo.Id) && f.M.HuntTrain.Single().Dead);
    }
    private static void ClearAllUndo()
    {
        using var f=new Fixture();f.M.AddMob(Mob());f.M.AddMob(Mob(2));
        f.World=B;f.M.AddMob(Mob(3));f.M.SelectWorld(101);f.M.RecordTrain=true;
        var deleted=new List<uint>();f.M.WorldDeleted+=deleted.Add;
        Check(f.M.RemoveRecordsAcrossWorlds(f.M.GetAllTrainRecords())==3);
        Check(f.M.GetAllTrainRecords().Count==0 && f.M.GetWorlds().Count==0 && !f.M.RecordTrain && f.M.SelectedWorldId==101);
        var snapshot=f.M.Snapshots.List().Single();
        Check(snapshot.Operation=="清除全部" && snapshot.Records.Count==3 && deleted.Order().SequenceEqual(new uint[]{101,102}));
        Check(f.M.RestoreSnapshot(snapshot.Id) && f.M.GetTrainRecords(101).Count==2 && f.M.GetTrainRecords(102).Count==1);
    }
    private static void ClearAllCaptured()
    {
        using var f=new Fixture();f.M.AddMob(Mob());f.World=B;f.M.AddMob(Mob(2));
        var captured=f.M.GetAllTrainRecords();f.M.AddMob(Mob(3));
        Check(f.M.RemoveRecordsAcrossWorlds(captured)==2 && f.M.GetAllTrainRecords().Single().MobID==3);
        var count=f.M.Snapshots.List().Count;f.M.RecordTrain=true;
        Check(f.M.RemoveRecordsAcrossWorlds(new[]{Mob(3,102)})==0 && f.M.GetAllTrainRecords().Single().MobID==3);
        Check(f.M.Snapshots.List().Count==count && f.M.RecordTrain);
    }
    private static void ClearAllFailure()
    {
        using var f=new Fixture();f.M.AddMob(Mob());f.World=B;f.M.AddMob(Mob(2));f.M.RecordTrain=true;
        var before=File.ReadAllText(f.FilePath);var deleted=0;f.M.WorldDeleted+=_=>deleted++;
        using(var locked=File.Open(f.FilePath,FileMode.Open,FileAccess.Read,FileShare.None))
        {Check(f.M.RemoveRecordsAcrossWorlds(f.M.GetAllTrainRecords())==0);}
        Check(f.M.GetAllTrainRecords().Count==2 && File.ReadAllText(f.FilePath)==before && f.M.RecordTrain && deleted==0);
        Check(f.M.ActionError!.Contains("保存失败"));
    }
    private static void ClearAllRankIsolation()
    {
        using var f=new Fixture();f.M.AddMob(Mob());
        using var s=new TrainManager(new Host(),new Host(),Path.Combine(f.Dir.Path,"SRankTrain.json"),()=>A,m=>m.MobID==20);
        s.AddMob(Mob(20));
        Check(f.M.RemoveRecordsAcrossWorlds(s.GetAllTrainRecords())==0 && f.M.GetAllTrainRecords().Count==1);
        Check(f.M.RemoveRecordsAcrossWorlds(f.M.GetAllTrainRecords())==1 && s.GetAllTrainRecords().Single().MobID==20);
    }
}
