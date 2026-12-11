using HuntHelper.Utilities;
using HuntHelper.Managers.Hunts.Models;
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
        ("The S train catalog retains the seven current texts, FF14 glyphs and native target tokens", STrainCatalog),
        ("S train templates create independent unpinned pages and preserve Unicode and copy behavior on reload", STrainPages),
        ("S preset provenance locks S source and checks unset time only on the two timed announcement templates", STrainSendRules),
        ("Cross-server S announcements retain the exact S record world in both channels and refuse an invalid world", RecordWorld),
        ("All seven S catalog templates can be edited, copied into independent pages, and reloaded without changing existing pages", EditCatalog),
        ("S catalog edits reset one template at a time and only require a world when the saved text references it", ResetCatalog),
        ("Custom S copy text resolves every HHT field, preserves raw native parameters, and rejects injected record fields", NativeCatalogFields),
        ("Deleting and sorting S templates persists across reload, including an intentionally empty catalog", CatalogOrder),
        ("Failed template moves and deletions keep their order and overrides; retired templates keep their existing pinned pages", CatalogOrderRollback),
        ("Template labels start empty, migrate former custom names, and remain independent of edited macro text", TemplateLabels),
        ("Row label changes survive sorting and reload, and failed saves preserve the previous label", LabelPersistence),
    ];
    internal static readonly HuntSTrainTemplate LegacyNextWorld = new("next-world", "跨服下一站",
        "/sh 无下一站【<记录服务器>】怪<flag>，请等待触发倒计时/定，不要抢开！\n" +
        "/y 无下一站【<记录服务器>】怪<flag>，请等待触发倒计时/定，不要抢开！");
    private static void Check(bool ok) { if (!ok) throw new Exception("Macro collection assertion failed"); }

    private static void TemplateLabels()
    {
        var library = new HuntMacroLibrary(new());
        Check(library.STrainTemplates.All(t => library.GetSTrainTemplateLabel(t.Id) == ""));
        Check(library.SaveSTrainTemplate("route", "新名字", "正文"));
        Check(library.GetSTrainTemplateLabel("route") == "");

        var settings = JsonConvert.DeserializeObject<HuntPointMacroSettings>("""
            {"STrainTemplateOverrides":{"route":{"Name":"自订车序","Text":"旧正文"}}}
            """)!;
        library = new(settings);
        Check(library.GetSTrainTemplateLabel("route") == "自订车序");
        Check(library.SaveSTrainTemplate("route", "修改后的名字", "新正文"));
        Check(library.GetSTrainTemplateLabel("route") == "自订车序");
        Check(library.TryPersistSTrainTemplateLabel("route", "晚车", () => { }));
        Check(library.GetSTrainTemplate("route") is { Name: "修改后的名字", Text: "新正文" });
        Check(library.ResetSTrainTemplate("route") && !library.IsSTrainTemplateCustomized("route"));
        Check(library.GetSTrainTemplateLabel("route") == "晚车");
    }

    private static void LabelPersistence()
    {
        var settings = JsonConvert.DeserializeObject<HuntPointMacroSettings>("""
            {"STrainTemplateOverrides":{"route":{"Name":"旧名字","Text":"正文"}}}
            """)!;
        var library = new HuntMacroLibrary(settings);
        void Fail() => throw new IOException();
        Check(!library.TryPersistSTrainTemplateLabel("route", "", Fail));
        Check(library.GetSTrainTemplateLabel("route") == "旧名字");
        Check(library.TryPersistSTrainTemplateLabel("route", " ", () => { }));
        Check(library.TryPersistSTrainTemplateLabel("time-unset", "等人", () => { }));
        Check(library.TryMoveSTrainTemplate("route", "time-unset", false, () => { }));
        var loaded = new HuntMacroLibrary(JsonConvert.DeserializeObject<HuntPointMacroSettings>(JsonConvert.SerializeObject(settings))!);
        Check(loaded.STrainTemplates[0].Id == "route" && loaded.GetSTrainTemplateLabel("route") == "");
        Check(loaded.GetSTrainTemplate("route") is { Name: "旧名字", Text: "正文" });
        Check(loaded.GetSTrainTemplateLabel("time-unset") == "等人");
        Check(!loaded.TryPersistSTrainTemplate("time-unset", "改名", "/y 正文", Fail));
        Check(loaded.GetSTrainTemplateLabel("time-unset") == "等人");
        Check(loaded.TryDeleteSTrainTemplate("time-unset", () => { }));
        Check(!loaded.TryPersistSTrainTemplateLabel("time-unset", "已删", () => { }));
    }

    private static void CatalogOrder()
    {
        var settings = JsonConvert.DeserializeObject<HuntPointMacroSettings>("{}")!;
        var library = new HuntMacroLibrary(settings);
        var original = library.STrainTemplates.ToArray();
        Check(original.SequenceEqual(HuntSTrainTemplates.All) && !original.Any(t => t.Id is "next-world" or "next-local"));
        var item = library.AddTemplate(original[0]);
        Check(library.Pin(item.Id));
        string stored = "";
        void Save() => stored = JsonConvert.SerializeObject(settings);
        Check(library.TryMoveSTrainTemplate("route", "time-unset", false, Save));
        Check(library.TryMoveSTrainTemplate("time-unset", "time-lt", true, Save));
        var reordered = new[] { "route", "time-et", "time-lt", "time-unset", "recruit-unset", "recruit-lt", "recruit-et" };
        Check(library.STrainTemplates.Select(t => t.Id).SequenceEqual(reordered));
        Check(!library.TryMoveSTrainTemplate("time-et", "time-lt", false, Save));
        Check(library.TryDeleteSTrainTemplate(item.STrainTemplateId!, Save));
        Check(!library.TryDeleteSTrainTemplate(item.STrainTemplateId!, Save));
        var reloaded = new HuntMacroLibrary(JsonConvert.DeserializeObject<HuntPointMacroSettings>(stored)!);
        Check(reloaded.STrainTemplates.Select(t => t.Id).SequenceEqual(reordered.Where(id => id != item.STrainTemplateId)));
        Check(reloaded.Find(item.Id) == item && reloaded.Collection.Contains(item.Id));
        foreach (var template in library.STrainTemplates)
            Check(library.TryDeleteSTrainTemplate(template.Id, Save));
        var empty = new HuntMacroLibrary(JsonConvert.DeserializeObject<HuntPointMacroSettings>(stored)!);
        empty.Repair();
        Check(empty.STrainTemplates.Count == 0 && empty.Find(item.Id) == item);
    }

    private static void CatalogOrderRollback()
    {
        var settings = JsonConvert.DeserializeObject<HuntPointMacroSettings>("""
            {"Custom":[{"Id":"world","Text":"/sh 【手打服务器】<flag>","STrainTemplateId":"next-world"},
                       {"Id":"here","Text":"/p 【本服】<flag>","STrainTemplateId":"next-local"}],
             "Collection":["here","world"],"STrainTemplateOverrides":{"next-world":{"Name":"旧名称"}}}
            """)!;
        var library = new HuntMacroLibrary(settings);
        Check(library.SaveSTrainTemplate("route", "自己的车序", "<地图>"));
        var before = library.STrainTemplates.ToArray();
        var writes = 0;
        void Fail() { writes++; throw new IOException(); }
        Check(!library.TryMoveSTrainTemplate("route", "time-et", true, Fail));
        Check(!library.TryDeleteSTrainTemplate("route", Fail));
        Check(writes == 2 && library.STrainTemplates.SequenceEqual(before) && library.IsSTrainTemplateCustomized("route"));
        Check(library.Find("world")!.SendText == "/sh 【<记录服务器>】<flag>" && library.Find("world")!.SendRank("A") == "S");
        Check(library.Find("here")!.SendText == "/p 【本服】<flag>" && library.Find("here")!.SendRank("A") == "S");
        Check(library.Collection.SequenceEqual(new[] { "here", "world" }));
    }
    private static HuntTrainMob WorldRecord(uint id = 102, string name = "水晶塔") =>
        new("S", 1, 134, 30, 0, "地图", new(20, 25), DateTime.UtcNow, worldId: id, worldName: name);
    private static void NativeCatalogFields()
    {
        var library = new HuntMacroLibrary(new());
        var mob = new HuntHelper.Managers.Hunts.Models.HuntTrainMob("女王蜂", 1, 134, 30, 2, "边区", new(20, 25),
            DateTime.UtcNow, worldId: 102, worldName: "水晶塔");
        const string tokens = "<服务器>/<SEVER>/<world> 【<记录服务器>】 <名字>/<name> <地图>/<MAP> <等级>/<lv>/<rank> <分线>/<ins>/<instance>";
        const string native = "\r\n/y  <flag> <pos> <t> <targethpp> <wait.2>\r\n/wait 1  ";
        foreach (var id in new[] { "time-unset", "route" })
        {
            Check(library.SaveSTrainTemplate(id, "模板", tokens + native));
            var template = library.GetSTrainTemplate(id);
            Check(template.RequiresRecord && !template.TryRenderNativeText(null, 102, out var none) && none == "");
            foreach (var (world, name) in new[] { (101u, "水晶塔"), (102u, "本地") })
            {
                Check(template.TryRenderNativeText(mob, world, out var actual));
                Check(actual == $"{name}/{name}/{name} 【水晶塔】 女王蜂/女王蜂 边区/边区 S/S/S 2线/2线/2线" + native);
            }
            mob.Name = "异常<t>名称";
            Check(!template.TryRenderNativeText(mob, 102, out var bad) && bad == "");
            mob.Name = "女王蜂";
        }
        var noLine = new HuntHelper.Managers.Hunts.Models.HuntTrainMob("S 怪", 2, 134, 30, 0, "边区", new(20, 25),
            DateTime.UtcNow, worldId: 102, worldName: "水晶塔");
        Check(HuntPointMacro.TryRenderNativeText("[<ins>]", noLine, "S", 102, out var instance) && instance == "[]");
        Check(library.SaveSTrainTemplate("time-et", "", native));
        var standalone = library.GetSTrainTemplate("time-et");
        Check(!standalone.RequiresRecord && standalone.TryRenderNativeText(null, 0, out var untouched) && untouched == native);
    }

    private static void EditCatalog()
    {
        var settings = JsonConvert.DeserializeObject<HuntPointMacroSettings>("{}")!;
        var library = new HuntMacroLibrary(settings);
        var otherPlayer = new HuntMacroLibrary(new());
        var oldPage = library.AddTemplate(HuntSTrainTemplates.All[0]);
        library.Pin(oldPage.Id);
        var originalOrder = library.Collection.ToArray();

        foreach (var original in HuntSTrainTemplates.All)
        {
            var name = "我的 " + original.Name;
            var text = original.Text + "\r\n <t> <targethpp> <pos> <flag>  ";
            Check(library.SaveSTrainTemplate(original.Id, name, text));
            Check(!library.SaveSTrainTemplate(original.Id, name, text));
            Check(library.IsSTrainTemplateCustomized(original.Id));
            var current = library.GetSTrainTemplate(original.Id);
            Check(current.Name == name && current.Text == text && current.CopyOnly == original.CopyOnly);
            Check(otherPlayer.GetSTrainTemplate(original.Id) == original);
            var newPage = library.AddTemplate(original);
            Check(newPage.Name == name && newPage.Text == text && newPage.STrainTemplateId == original.Id);
        }

        var loaded = new HuntMacroLibrary(JsonConvert.DeserializeObject<HuntPointMacroSettings>(JsonConvert.SerializeObject(settings))!);
        Check(loaded.Collection.SequenceEqual(originalOrder) && loaded.Find(oldPage.Id) == oldPage);
        foreach (var original in HuntSTrainTemplates.All)
            Check(loaded.GetSTrainTemplate(original.Id) == library.GetSTrainTemplate(original.Id));
    }

    private static void ResetCatalog()
    {
        var settings = new HuntPointMacroSettings();
        var library = new HuntMacroLibrary(settings);
        var original = library.GetSTrainTemplate("time-unset");
        Check(!library.SaveSTrainTemplate("unknown", "未知", "文本"));
        Check(library.SaveSTrainTemplate("time-unset", "固定站", "/sh 原生 <t> <flag>"));
        var fixedTemplate = library.GetSTrainTemplate("time-unset");
        Check(!fixedTemplate.RequiresRecord && fixedTemplate.TryRenderNativeText(null, 0, out var fixedText) && fixedText == fixedTemplate.Text);
        Check(library.SaveSTrainTemplate("route", "车序", "【<记录服务器>】地图→<记录服务器>"));
        var route = library.GetSTrainTemplate("route");
        Check(route.RequiresRecord && !route.TryRenderNativeText(null, 12, out _));
        Check(route.TryRenderNativeText(WorldRecord(12), 12, out var worldText) && worldText == "【水晶塔】地图→水晶塔");
        Check(library.ResetSTrainTemplate("time-unset") && !library.ResetSTrainTemplate("time-unset"));
        Check(library.GetSTrainTemplate("time-unset") == original && library.GetSTrainTemplate("route") == route);
        Check(!library.IsSTrainTemplateCustomized("time-unset") && library.IsSTrainTemplateCustomized("route"));
        Check(library.SaveSTrainTemplate("route", "", "") && library.GetSTrainTemplate("route").Text.Length == 0);
        var defaultRoute = HuntSTrainTemplates.All.Single(t => t.Id == "route");
        Check(library.SaveSTrainTemplate("route", defaultRoute.Name, defaultRoute.Text));
        Check(!library.IsSTrainTemplateCustomized("route") && library.GetSTrainTemplate("route") == defaultRoute);
    }

    private static void STrainCatalog()
    {
        var expected = new Dictionary<string, string>
        {
            ["time-unset"] = " 》<pos> 恶名精英》级【 <t> 】，当前HP》<targethpp>《， /【未定】",
            ["time-et"] = " 》<pos> 恶名精英》级【 <t> 】，当前HP》<targethpp>《， 【时间】",
            ["time-lt"] = " 》<pos> 恶名精英》级【 <t> 】，当前HP》<targethpp>《， 【时间】开始倒计时",
            ["recruit-unset"] = " 》【服务器】 地图 恶名精英》级，《/ 【未定】",
            ["recruit-lt"] = " 》【服务器】 地图 恶名精英》级，《【时间】开始倒计时",
            ["recruit-et"] = " 》【服务器】 地图 恶名精英》级，《【时间】开怪",
            ["route"] = " 》【服务器】地图→地图→【服务器】地图→",
        };
        Check(HuntSTrainTemplates.All.Select(t => t.Id).SequenceEqual(expected.Keys));
        var record = WorldRecord();
        foreach (var template in HuntSTrainTemplates.All)
        {
            var message = expected[template.Id];
            var copyOnly = template.Id == "route" || template.Id.StartsWith("recruit-", StringComparison.Ordinal);
            Check(template.CopyOnly == copyOnly);
            Check(template.Text == (copyOnly ? message : "/sh " + message + "\n/y " + message));
            var nativeMessage = message.Replace("【<记录服务器>】", "【水晶塔】", StringComparison.Ordinal);
            Check(template.TryRenderNativeText(record, 102, out var text));
            Check(text == (copyOnly ? nativeMessage : "/sh " + nativeMessage + "\n/y " + nativeMessage));
            Check(template.TryRenderNativeText(null, 0, out var standalone) && standalone == text);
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
        var template = LegacyNextWorld;
        var mob = WorldRecord();
        Check(template.TryRenderNativeText(mob, 102, out var expected));
        foreach (var playerWorld in new uint[] { 101, 102 })
        {
            var send = HuntPointChatDelivery.Build(HuntPointMacro.Expand(template.Text, mob, "S", playerWorld));
            Check(send.All(l => l.UsesFlag) && send.Select(l => l.Text).SequenceEqual(expected.Split('\n')));
        }
        var settings = new HuntPointMacroSettings();
        var library = new HuntMacroLibrary(settings);
        var legacy = new HuntCustomMacro { Id = "copied-cross-world", Name = template.Name, Text = template.Text, STrainTemplateId = template.Id };
        settings.Custom.Add(legacy);
        Check(library.Find(legacy.Id)!.SendRank("A") == "S");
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
        Check(!template.TryRenderNativeText(WorldRecord(0), 102, out var missingId) && missingId == "");
        var missingName = new HuntTrainMob("S", 1, 134, 30, 0, "地图", new(20, 25), DateTime.UtcNow, worldId: 102) { WorldName = "" };
        var relative = template with { Text = "/p <服务器>" };
        Check(!relative.TryRenderNativeText(missingName, 102, out var unresolved) && unresolved == "");
        var rejectedRelative = false;
        try { HuntPointMacro.Expand(relative.Text, missingName, "S", 102); }
        catch (ArgumentException) { rejectedRelative = true; }
        Check(rejectedRelative);
        foreach (var unsafeName in new[] { "", "水晶塔\n/sh 文字", "水晶塔\u2028/y 文字", "<targethpp>", "【手打服务器】", "区服 102", "本地", "水晶塔\u200B" })
        {
            var invalid = mob.WithWorld(new(102, unsafeName, "", 0));
            Check(!template.TryRenderNativeText(invalid, 102, out var text) && text.Length == 0);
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
