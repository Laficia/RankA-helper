using System.Numerics;
using HuntHelper;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class MacroAliasChecks
{
    public static readonly (string Name, Action Run)[] Tests =
    [
        ("Requested English aliases expand identically to Chinese for name map rank world and instance", Aliases),
        ("English aliases retain local-world substitution and are case insensitive", LocalAndCase),
        ("Removed x and y variables fail clearly before a message can be submitted", RemovedCoordinates),
        ("Only missing A and S presets receive fresh defaults across all legacy versions", Defaults),
        ("Saving a real legacy configuration preserves macros, game glyphs, line endings and both shortcut orders", SavedMacros),
        ("Fresh installation seeds default A preset, 4 named custom macros, exact pinned order and all 7 S templates", FreshInstallDefaultMacros),
        ("Legacy empty custom list gets seeded once without overwriting A/S presets and stays empty if later deleted", LegacyEmptyCustomSeedOnce),
    ];
    private static HuntTrainMob Mob(uint line = 2) => new("女王蜂", 1, 134, 30, line, "基拉巴尼亚边区", new Vector2(20, 25),
        DateTime.UtcNow, worldId: 102, worldName: "水晶塔");
    private static string Expand(string template, uint current = 101, uint line = 2, string rank = "A") =>
        HuntPointChatDelivery.Build(HuntPointMacro.Expand(template, Mob(line), rank, current)).Single().Text;
    private static void Check(bool value) { if (!value) throw new Exception("Macro alias/default assertion failed"); }
    private static void Aliases()
    {
        const string chinese = "/sh <服务器>|<名字>|<地图>|<等级>|<分线><flag>";
        const string english = "/sh <sever>|<name>|<map>|<lv>|<ins><flag>";
        Check(Expand(chinese) == Expand(english));
        Check(Expand(english) == "/sh 水晶塔|女王蜂|基拉巴尼亚边区|A|2线<flag>");
        Check(Expand(english, rank: "S").Contains("|S|2线<flag>"));
        Check(Expand("/sh <world>|<rank>|<instance>") == "/sh 水晶塔|A|2线");
    }
    private static void LocalAndCase()
    {
        Check(Expand("/sh <SEVER>|<NAME>|<MAP>|<LV>|<INS>", current: 102, line: 0) == "/sh 本地|女王蜂|基拉巴尼亚边区|A|");
    }
    private static void RemovedCoordinates()
    {
        foreach (var template in new[] { "/sh <x>", "/sh <y>", "/sh <X>,<Y><flag>" })
        {
            var rejected = false;
            try { Expand(template); }
            catch (ArgumentException error) { rejected = error.Message.Contains("已取消") && error.Message.Contains("<flag>"); }
            Check(rejected);
        }
    }
    private static void Defaults()
    {
        const string expected = "/sh Make...狩猎..Gre..a...t..... (¦3[▓▓]<名字><flag>";
        const string oldDefault = "/sh 下一站【<服务器>】<名字><flag>";
        const string expectedS = "/sh 无下一站【<服务器>】<名字><flag>，请等待触发倒计时/定，不要抢开！";
        var fresh = new HuntPointMacroSettings(); Check(fresh.A == expected && fresh.S == expectedS);
        foreach (var json in new[] { "{}", """{"PointMacros":{}}""", """{"PointMacros":{"DefaultsVersion":1}}""", """{"PointMacros":{"DefaultsVersion":2}}""" })
        {
            var config = JsonConvert.DeserializeObject<Configuration>(json)!;
            config.PointMacros.UpgradeLegacyDefaults();
            Check(config.PointMacros.A == expected && config.PointMacros.S == expectedS);
        }
        foreach (int version in new[] { 0, 1, 2, 3 })
        foreach (var text in new[] {
            "/p 下一站【<服务器>】<名字><flag>",
            "/p 下一站【<服务器>】S怪<flag>，请等待触发倒计时/定，不要抢开！",
            "/sh 下一站【<服务器>】S怪<flag>，请等待触发倒计时/定，不要抢开！",
            "/echo 【<服务器>】<等级>怪 <名字><flag><分线>",
            oldDefault, expected, expectedS, "", "  ", "/p 自定义<name><flag>\r\n/y \uE0D2<wait.1>"
        })
        {
            var stored = new HuntPointMacroSettings { A = text, S = text, DefaultsVersion = version };
            Check(stored.UpgradeLegacyDefaults() == (version < HuntPointMacroSettings.CurrentDefaultsVersion));
            Check(stored.A == text && stored.S == text && !stored.UpgradeLegacyDefaults());
        }
    }

    private sealed class ConfigStore : Dalamud.Plugin.IDalamudPluginInterface
    {
        internal string Json { get; private set; } = "";
        public void SavePluginConfig(Dalamud.Configuration.IPluginConfiguration config) => Json = JsonConvert.SerializeObject(config);
    }

    private static void SavedMacros()
    {
        const string json = """
        {
          "PointMacros": {
            "A": "/p 下一站【<服务器>】<名字><flag>",
            "S": "/sh 下一站【<服务器>】<名字><flag>",
            "AName": " A车 ", "SName": "S 报点 \uE0DA",
            "TriggerThanksTemplate": "/y 谢谢【<ID>@<服务器>】",
            "JointThanksTemplate": "/p 感谢【<名单>】",
            "CurrentCallTemplate": "/sh \uE034【<t>】<pos>\uE034",
            "ReportTemplates": {"et": "/y \uE0D2【<时间>】", "lt": "/p <时间>开"},
            "SeparateFilteredHuntNames": false,
            "Custom": [
              {"Id":"home","Name":"集合","Text":" /sh \uE048<name><flag><wait.1>\r\n/y <地图>\n/echo 结束  "},
              {"Id":"time","Name":"招募","Text":"\uE0C0【<服务器>】<地图>","CopyOnly":true,"STrainTemplateId":"time-et"}
            ],
            "Collection": ["time","s","home","a"],
            "STrainTemplateOverrides": {"time-et":{"Name":"自定","Text":"/sh 第一行\n/y \uE0D2第二行","Label":" 出发 "}},
            "STrainTemplateOrder": ["time-lt","time-et"],
            "STrainLabelWidthRatio": 0.375
          },
          "RiftMacro": "/sh 下一站【<记录服务器>】<名字>踩点 <flag><分线>，请带上小异亚。"
        }
        """;
        foreach (int? version in new int?[] { null, 0, 1, 2, 3 })
        {
            var input = JObject.Parse(json);
            if (version.HasValue) input["PointMacros"]!["DefaultsVersion"] = version.Value;
            var config = JsonConvert.DeserializeObject<Configuration>(input.ToString())!;
            var store = new ConfigStore();
            config.Initialize(store);
            config.PointMacros.UpgradeLegacyDefaults();
            config.UpgradeRiftMacroDefault();
            Check(!new HuntMacroLibrary(config.PointMacros).Repair());
            config.Save();
            var saved = JObject.Parse(store.Json);
            foreach (var field in ((JObject)input["PointMacros"]!).Properties())
                if (field.Name != "DefaultsVersion" && !JToken.DeepEquals(field.Value, saved["PointMacros"]![field.Name]))
                    throw new Exception($"Version {version} modified PointMacros.{field.Name}");
            Check(JToken.DeepEquals(input["RiftMacro"], saved["RiftMacro"]));
            var reopened = JsonConvert.DeserializeObject<Configuration>(store.Json)!;
            Check(!reopened.PointMacros.UpgradeLegacyDefaults() && !reopened.UpgradeRiftMacroDefault());
            Check(JToken.DeepEquals(saved["PointMacros"], JObject.FromObject(reopened.PointMacros)));
        }
    }

    private static void FreshInstallDefaultMacros()
    {
        var config = new Configuration();
        var store = new ConfigStore();
        config.Initialize(store);
        Check(config.PointMacros.UpgradeLegacyDefaults(isFreshInstall: true));
        Check(config.PointMacros.DefaultsVersion == HuntPointMacroSettings.CurrentDefaultsVersion);
        Check(config.PointMacros.A == HuntPointMacroSettings.DefaultTemplate);
        Check(config.PointMacros.S == HuntPointMacroSettings.DefaultSTemplate);
        Check(config.PointMacros.STrainTemplateOrder == null);
        Check(config.PointMacros.Custom.Select(m => m.Name).SequenceEqual(new[] { "发车宏", "减速宏", "通知群广告", "转站宏" }));
        Check(config.PointMacros.Collection.SequenceEqual(HuntPointMacroSettings.DefaultCustomCollectionIds));

        var library = new HuntMacroLibrary(config.PointMacros);
        Check(!library.Repair());
        Check(library.STrainTemplates.Count == 7);
        Check(library.Collection.Select(id => library.Find(id)!.Name).SequenceEqual(new[] { "减速宏", "发车宏", "通知群广告", "转站宏" }));

        // Verify default A preset and all 4 seeded custom macros pass the real chat builder.
        var mob = Mob(line: 0);
        var aBuilt = HuntPointChatDelivery.Build(HuntPointMacro.Expand(config.PointMacros.A, mob, "A", 101));
        Check(aBuilt.Single().UsesFlag && aBuilt.Single().Text.Contains("女王蜂<flag>"));
        foreach (var macro in config.PointMacros.Custom)
        {
            var built = HuntPointChatDelivery.Build(HuntPointMacro.Expand(macro.Text, mob, "A", 101));
            Check(built.Count > 0 && built.All(l => l.Channel == "/sh"));
        }

        config.Save();
        var reloaded = JsonConvert.DeserializeObject<Configuration>(store.Json)!;
        Check(!reloaded.PointMacros.UpgradeLegacyDefaults(isFreshInstall: false));
        Check(reloaded.PointMacros.Custom.Count == 4);
        Check(reloaded.PointMacros.Collection.SequenceEqual(HuntPointMacroSettings.DefaultCustomCollectionIds));
    }

    private static void LegacyEmptyCustomSeedOnce()
    {
        const string legacyJson = """
        {
          "PointMacros": {
            "A": "/sh 下一站【<服务器>】<名字><flag>",
            "S": "/p 我的旧S宏<flag>",
            "Custom": [],
            "Collection": ["s", "a"],
            "STrainTemplateOrder": ["route", "recruit-et"],
            "DefaultsVersion": 2
          }
        }
        """;
        var config = JsonConvert.DeserializeObject<Configuration>(legacyJson)!;
        var store = new ConfigStore();
        config.Initialize(store);
        Check(config.PointMacros.UpgradeLegacyDefaults(isFreshInstall: false));
        // Existing A/S presets, S-train order, and original collection items stay intact.
        Check(config.PointMacros.A == "/sh 下一站【<服务器>】<名字><flag>");
        Check(config.PointMacros.S == "/p 我的旧S宏<flag>");
        Check(config.PointMacros.STrainTemplateOrder!.SequenceEqual(new[] { "route", "recruit-et" }));
        Check(config.PointMacros.Custom.Select(m => m.Name).SequenceEqual(new[] { "发车宏", "减速宏", "通知群广告", "转站宏" }));
        Check(config.PointMacros.Collection.SequenceEqual(new[] { "s", "a" }.Concat(HuntPointMacroSettings.DefaultCustomCollectionIds)));
        config.Save();

        // If the player later deletes every custom macro, restarting must never re-seed them.
        var reopened = JsonConvert.DeserializeObject<Configuration>(store.Json)!;
        reopened.Initialize(store);
        reopened.PointMacros.Custom.Clear();
        reopened.PointMacros.Collection.RemoveAll(id => HuntPointMacroSettings.DefaultCustomCollectionIds.Contains(id));
        reopened.Save();

        var afterDelete = JsonConvert.DeserializeObject<Configuration>(store.Json)!;
        Check(!afterDelete.PointMacros.UpgradeLegacyDefaults(isFreshInstall: false));
        Check(afterDelete.PointMacros.Custom.Count == 0 && afterDelete.PointMacros.Collection.SequenceEqual(new[] { "s", "a" }));
        Check(afterDelete.PointMacros.A == "/sh 下一站【<服务器>】<名字><flag>" && afterDelete.PointMacros.S == "/p 我的旧S宏<flag>");
    }
}
