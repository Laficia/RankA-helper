using HuntHelper.Utilities;
using Newtonsoft.Json;

internal static class MacroLibraryChecks
{
    public static readonly (string Name, Action Run)[] Tests =
    [
        ("Existing A/S macros migrate to the collection without changing their text", Existing),
        ("Adding and renaming custom pages preserves stable collection identities", Custom),
        ("Collection supports before after append and unchanged drops without duplicates", Reorder),
        ("Unpinning preserves macro content while deleting a custom macro removes its button", Removal),
        ("Collection order names templates and independent A/S fields survive serialization", Persistence),
        ("Malformed collection entries repair safely without replacing an intentionally empty collection", Repair),
        ("Plain custom reminders can send without selecting a monster", PlainMacro),
        ("Record-dependent macros require a selected monster and never fabricate a target", MissingTarget),
        ("The S train catalog retains the nine supplied texts, FF14 glyphs and native target tokens", STrainCatalog),
        ("S train templates create independent unpinned pages and preserve Unicode and copy behavior on reload", STrainPages),
        ("S preset provenance locks S source and checks unset time only on the two timed announcement templates", STrainSendRules),
        ("Cross-server S announcements retain the exact S record world in both channels and refuse an invalid world", RecordWorld),
    ];
    private static void Check(bool ok) { if (!ok) throw new Exception("Macro collection assertion failed"); }
    private static void STrainCatalog()
    {
        var expected = new Dictionary<string, string>
        {
            ["next-world"] = "无下一站【<记录服务器>】怪<flag>，请等待触发倒计时/定，不要抢开！",
            ["next-local"] = "无下一站【本服】怪<flag>，请等待触发倒计时/定，不要抢开！",
            ["time-unset"] = " 》<pos> 恶名精英》级【 <t> 】，当前HP》<targethpp>《， /【未定】",
            ["time-et"] = " 》<pos> 恶名精英》级【 <t> 】，当前HP》<targethpp>《， 【时间】",
            ["time-lt"] = " 》<pos> 恶名精英》级【 <t> 】，当前HP》<targethpp>《， 【时间】开始倒计时",
            ["recruit-unset"] = " 》【服务器】 地图 恶名精英》级，《/ 【未定】",
            ["recruit-lt"] = " 》【服务器】 地图 恶名精英》级，《【时间】开始倒计时",
            ["recruit-et"] = " 》【服务器】 地图 恶名精英》级，《【时间】开怪",
            ["route"] = " 》【服务器】地图→地图→【服务器】地图→",
        };
        Check(HuntSTrainTemplates.All.Select(t => t.Id).SequenceEqual(expected.Keys));
        foreach (var template in HuntSTrainTemplates.All)
        {
            var message = expected[template.Id];
            var copyOnly = template.Id == "route" || template.Id.StartsWith("recruit-", StringComparison.Ordinal);
            Check(template.CopyOnly == copyOnly);
            Check(template.Text == (copyOnly ? message : "/sh " + message + "\n/y " + message));
            var nativeMessage = message.Replace("【<记录服务器>】", "【水晶塔】", StringComparison.Ordinal);
            Check(template.TryGetNativeText(102, "水晶塔", out var text));
            Check(text == (copyOnly ? nativeMessage : "/sh " + nativeMessage + "\n/y " + nativeMessage));
            if (template.Id != "next-world") Check(template.TryGetNativeText(0, null, out var standalone) && standalone == text);
        }
        // Verify that ordinary game placeholders and icon characters survive the actual send formatter.
        var announcement = HuntSTrainTemplates.All.Single(t => t.Id == "time-unset");
        var built = HuntPointChatDelivery.Build(HuntPointMacro.Expand(announcement.Text, null, "S", 0));
        Check(built.Select(line => line.Text).SequenceEqual(announcement.Text.Split('\n')));
    }

    private static void STrainPages()
    {
        var settings = new HuntPointMacroSettings { SName = "我的预设", S = "/p 自己的宏" };
        var library = new HuntMacroLibrary(settings);
        var existing = library.Add();
        library.Save(existing.Id, "已有", "/y 原来的正文");
        var before = library.Entries.ToArray();
        var collection = library.Collection.ToArray();
        var created = HuntSTrainTemplates.All.Select(library.AddTemplate).ToArray();
        Check(library.Entries.Take(before.Length).SequenceEqual(before) && library.Collection.SequenceEqual(collection));
        Check(created.Select(t => t.Id).Distinct().Count() == created.Length && created.All(t => !t.BuiltIn));
        var copy = library.AddTemplate(HuntSTrainTemplates.All[0]);
        Check(copy.Id != created[0].Id && library.Save(copy.Id, "已编辑", "/sh 另外一份"));
        Check(library.Find(created[0].Id)!.Text == HuntSTrainTemplates.All[0].Text);
        Check(library.Pin(created[^1].Id));
        var restored = JsonConvert.DeserializeObject<HuntPointMacroSettings>(JsonConvert.SerializeObject(settings))!;
        var loaded = new HuntMacroLibrary(restored);
        Check(!loaded.Repair() && loaded.Collection.Last() == created[^1].Id);
        Check(created.All(t => loaded.Find(t.Id) == t) && loaded.Entries.SequenceEqual(library.Entries));
    }

    private static void STrainSendRules()
    {
        var settings = new HuntPointMacroSettings();
        var library = new HuntMacroLibrary(settings);
        var pages = HuntSTrainTemplates.All.Select(library.AddTemplate).ToArray();
        var ordinary = library.Add();
        library.Save(ordinary.Id, "S 怪 ET 开怪", "/sh 【时间】");
        library.Save("a", "S 怪 ET 开怪", "/sh 【时间】");
        var restored = JsonConvert.DeserializeObject<HuntPointMacroSettings>(JsonConvert.SerializeObject(settings))!;
        var loaded = new HuntMacroLibrary(restored);
        foreach (var created in pages)
        {
            var page = loaded.Find(created.Id)!;
            Check(page.SendRank("A") == (page.CopyOnly ? "A" : "S") && page.SendRank("S") == "S");
            var timed = page.STrainTemplateId is "time-et" or "time-lt";
            Check(page.NeedsTime == timed);
            if (!timed) continue;
            loaded.Save(page.Id, "已改名", page.Text.Replace("【时间】", "【21:35】", StringComparison.Ordinal));
            Check(!loaded.Find(page.Id)!.NeedsTime && loaded.Find(page.Id)!.SendRank("A") == "S");
        }
        foreach (var id in new[] { ordinary.Id, "a", "s" })
            Check(!loaded.Find(id)!.NeedsTime && loaded.Find(id)!.SendRank("A") == "A");
    }

    private static void RecordWorld()
    {
        var template = HuntSTrainTemplates.All.Single(t => t.Id == "next-world");
        var mob = new HuntHelper.Managers.Hunts.Models.HuntTrainMob("S", 1, 134, 30, 0, "地图", new(20, 25),
            DateTime.UtcNow, worldId: 102, worldName: "水晶塔");
        Check(template.TryGetNativeText(102, "水晶塔", out var expected));
        foreach (var playerWorld in new uint[] { 101, 102 })
        {
            var send = HuntPointChatDelivery.Build(HuntPointMacro.Expand(template.Text, mob, "S", playerWorld));
            Check(send.All(l => l.UsesFlag) && send.Select(l => l.Text).SequenceEqual(expected.Split('\n')));
        }
        var settings = new HuntPointMacroSettings();
        var library = new HuntMacroLibrary(settings);
        var legacy = library.AddTemplate(template);
        var oldText = template.Text.Replace("<记录服务器>", "<服务器>", StringComparison.Ordinal) + "\n/p <服务器>";
        library.Save(legacy.Id, "旧版改名", oldText);
        var old = library.Find(legacy.Id)!;
        Check(old.Text == oldText && old.SendText == template.Text + "\n/p <服务器>");
        var local = HuntPointChatDelivery.Build(HuntPointMacro.Expand(old.SendText, mob, "S", 102));
        Check(local.Take(2).Select(l => l.Text).SequenceEqual(expected.Split('\n')) && local.Last().Text == "/p 本地");
        var ordinary = library.Add();
        library.Save(ordinary.Id, "旧版改名", oldText);
        Check(library.Find(ordinary.Id)!.SendText == oldText);
        var pasted = "/sh 【手打服务器】<flag>\n/y 【伊修加德】<flag>";
        library.Save(legacy.Id, "旧版游戏宏", pasted);
        library.Save(ordinary.Id, "自己的游戏宏", pasted);
        Check(library.Find(legacy.Id)!.SendText == "/sh 【<记录服务器>】<flag>\n/y 【伊修加德】<flag>");
        Check(library.Find(legacy.Id)!.Text == pasted && library.Find(ordinary.Id)!.SendText == pasted);
        Check(!template.TryGetNativeText(0, "水晶塔", out var missingId) && missingId == "");
        foreach (var unsafeName in new[] { "", "水晶塔\n/sh 文字", "水晶塔\u2028/y 文字", "<targethpp>", "【手打服务器】", "区服 102", "本地", "水晶塔\u200B" })
        {
            Check(!template.TryGetNativeText(102, unsafeName, out var text) && text.Length == 0);
            var invalid = mob.WithWorld(new(102, unsafeName, "", 0));
            var rejected = false;
            try { HuntPointMacro.Expand(template.Text, invalid, "S", 102); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected);
        }
    }
    private static void Existing()
    {
        var settings = JsonConvert.DeserializeObject<HuntPointMacroSettings>("{\"A\":\"/p old A<flag>\",\"S\":\"/sh old S<flag>\"}")!;
        var lib = new HuntMacroLibrary(settings); lib.Repair();
        Check(lib.Collection.SequenceEqual(new[] { "a", "s" }) && settings.A == "/p old A<flag>" && settings.S == "/sh old S<flag>");
    }
    private static void Custom()
    {
        var settings = new HuntPointMacroSettings(); var lib = new HuntMacroLibrary(settings); var page = lib.Add();
        Check(!page.BuiltIn && page.Id is not ("a" or "s") && !lib.Collection.Contains(page.Id));
        Check(lib.Pin(page.Id) && lib.Save(page.Id, "倒计时提醒", "/sh 请等待倒计时"));
        Check(lib.Collection.Last() == page.Id && lib.Find(page.Id)!.Name == "倒计时提醒" && settings.A == HuntPointMacroSettings.DefaultTemplate);
    }
    private static void Reorder()
    {
        var lib = new HuntMacroLibrary(new()); var custom = lib.Add(); lib.Pin(custom.Id);
        Check(lib.Pin(custom.Id, "a", false) && lib.Collection.SequenceEqual(new[] { custom.Id, "a", "s" }));
        Check(lib.Pin(custom.Id, "s", true) && lib.Collection.SequenceEqual(new[] { "a", "s", custom.Id }));
        Check(!lib.Pin(custom.Id) && !lib.Pin("a", "a") && !lib.Pin("missing") && !lib.Pin("a", "missing"));
        Check(lib.Pin("a") && lib.Collection.SequenceEqual(new[] { "s", custom.Id, "a" }));
    }
    private static void Removal()
    {
        var lib = new HuntMacroLibrary(new()); var custom = lib.Add(); lib.Pin(custom.Id);
        Check(lib.Unpin(custom.Id) && lib.Find(custom.Id) != null);
        lib.Pin(custom.Id); Check(lib.Delete(custom.Id) && lib.Find(custom.Id) == null && !lib.Collection.Contains(custom.Id));
        Check(!lib.Delete("a") && !lib.Delete("s") && lib.Entries.Count == 2);
    }
    private static void Persistence()
    {
        var settings = new HuntPointMacroSettings(); var lib = new HuntMacroLibrary(settings); var page = lib.Add();
        lib.Save("a", "队长A", "/p A<name><flag>"); lib.Save("s", "S喊话", "/sh <sever><name><flag>");
        lib.Save(page.Id, "集合", "/sh <map>集合<flag>"); lib.Pin(page.Id, "a", false);
        var restored = JsonConvert.DeserializeObject<HuntPointMacroSettings>(JsonConvert.SerializeObject(settings))!;
        var copy = new HuntMacroLibrary(restored); Check(!copy.Repair());
        Check(copy.Collection.SequenceEqual(lib.Collection) && copy.Entries.SequenceEqual(lib.Entries));
    }
    private static void Repair()
    {
        var settings = new HuntPointMacroSettings { Collection = new() { "a", "a", "missing" } };
        settings.Custom.Add(new() { Id = "a", Name = "重复ID", Text = "/sh reminder" });
        var lib = new HuntMacroLibrary(settings); Check(lib.Repair());
        Check(lib.Collection.SequenceEqual(new[] { "a" }) && lib.Entries.Select(m => m.Id).Distinct().Count() == 3);
        settings.Collection.Clear(); Check(!lib.Repair() && lib.Collection.Count == 0 && settings.Custom.Single().Text == "/sh reminder");
    }
    private static void PlainMacro()
    {
        var lines = HuntPointChatDelivery.Build(HuntPointMacro.Expand("/sh 请等待倒计时，不要抢开！", null, "A", 101));
        Check(lines.Single().Channel == "/sh" && !lines.Single().UsesFlag);
    }
    private static void MissingTarget()
    {
        foreach (var variable in new[] { "<flag>", "<name>", "<sever>", "<map>", "<lv>", "<ins>" })
        {
            var failed = false;
            try { HuntPointMacro.Expand("/sh " + variable, null, "S", 101); }
            catch (ArgumentException error) { failed = error.Message.Contains("选中怪物"); }
            Check(failed);
        }
    }
}
