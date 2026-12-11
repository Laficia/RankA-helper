using HuntHelper.Gui;
using HuntHelper.Gui.Native;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;

internal static class NativeMacroChecks
{
    internal static void Run()
    {
        var settings = new HuntPointMacroSettings();
        var saves = 0; var sends = new List<(string Text, string Rank)>(); var legacy = 0;
        var ui = new HuntPointMacroUI(settings, () => saves++, () => false, () => "", () => { },
            (text, rank) => sends.Add((text, rank)), rank => "来源 " + rank) { NativePresentation = true, OpenLegacyUi = () => legacy++ };
        ui.Open("S"); var snapshot = ui.NativeSnapshot();
        CheckNativeTemplates();
        Check(snapshot.Visible && saves == 0 && sends.Count == 0);
        Console.WriteLine("PASS Native macro snapshot opens without saving or sending and retains HHS context");
        Check(snapshot.Toolbar.All(t => t.Id != "variables"));
        Check(snapshot.Rows.SkipWhile(r => r.Kind != NativeFormKind.Multiline).Take(4).Select(r => r.Key)
            .SequenceEqual(["text:s", "variables", "game-commands", "save-row"]));
        Check(snapshot.Rows.Single(r => r.Key == "variables").Label.Contains("<wait.数字>"));
        Check(snapshot.Rows.Where(r => r.Key is "variables" or "game-commands").All(r => r.WrapLabel));
        Check(snapshot.Rows.Single(r => r.Key == "game-commands").Tooltip.Contains("/micon"));
        Console.WriteLine("PASS Native macro editor opens with variable and command help beneath the template and above Save");
        ui.NativeDispatch(new("text:s", "/sh <name><flag> <wait.2>\n/echo 中文 <sever>"));
        Check(!ui.NativeSnapshot().Toolbar.Single(t => t.Id == "et").Selected);
        ui.NativeDispatch(new("et"));
        Check(ui.NativeSnapshot().Toolbar.Single(t => t.Id == "et").Selected);
        ui.NativeDispatch(new("et"));
        Check(!ui.NativeSnapshot().Toolbar.Single(t => t.Id == "et").Selected &&
              ui.NativeSnapshot().Rows.Single(r => r.Key == "text:s").Value.Contains("中文") && saves == 0 && sends.Count == 0);
        Console.WriteLine("PASS Native ET toolbar toggles its converter and preserves the unsaved S macro");
        ui.NativeDispatch(new("send", "s"));
        Check(sends.Single() == (HuntPointMacroSettings.DefaultSTemplate, "S") && saves == 0);
        ui.NativeDispatch(new("save")); ui.NativeDispatch(new("send", "s"));
        Check(sends.Last() == (settings.S, "S") && settings.S.Contains("\n") && settings.S.Contains("<wait.2>"));
        Console.WriteLine("PASS Native macro sends saved text only and preserves multiline wait commands and aliases");
        ui.NativeDispatch(new("add")); var custom = settings.Custom.Single().Id;
        ui.NativeDispatch(new("name:" + custom, "测试宏")); ui.NativeDispatch(new("text:" + custom, "/echo 自定义")); ui.NativeDispatch(new("save"));
        ui.NativeDispatch(new("pin", custom, "a", false));
        Check(settings.Collection[0] == custom && settings.Custom[0].Text == "/echo 自定义" && sends.Count == 2);
        ui.NativeDispatch(new("pin", custom, "s", true)); Check(settings.Collection.Last() == custom);
        Console.WriteLine("PASS Native macro page edits and forward or backward collection drops never send");
        ui.NativeDispatch(new("text:" + custom, "未保存草稿")); ui.NativeDispatch(new("legacy"));
        Check(legacy == 1 && ui.NativeSnapshot().Rows.Single(r => r.Key == "text:" + custom).Value == "未保存草稿");
        Console.WriteLine("PASS Native to legacy presentation switching retains the unsaved editor draft");
        ui.NativeDispatch(new("pages", "a"));
        ui.NativeDispatch(new("edit", custom));
        Check(ui.NativeSnapshot().Rows.Single(r => r.Key == "text:" + custom).Value == "未保存草稿");
        Check(settings.Custom.Single().Text == "/echo 自定义");
        Console.WriteLine("PASS Native Edit reopens the correct draft and leaves the saved macro intact");
        ui.NativeDispatch(new("delete", "a")); ui.NativeDispatch(new("delete-confirm")); Check(settings.Collection.Contains("a"));
        ui.NativeDispatch(new("delete", custom)); Check(settings.Custom.Count == 1);
        ui.NativeDispatch(new("delete-cancel")); Check(settings.Custom.Count == 1);
        ui.NativeDispatch(new("delete", custom)); ui.NativeDispatch(new("delete-confirm"));
        Check(settings.Custom.Count == 0 && !settings.Collection.Contains(custom));
        Console.WriteLine("PASS Native custom macro deletion requires confirmation and cannot delete built-in presets");
        ui.NativeDispatch(new("close")); Check(!ui.NativeSnapshot().Visible);
        ui.ToggleWindow("A");
        Check(ui.NativeSnapshot().Visible && ui.NativeSnapshot().Rows.Single(r => r.Key == "source").Value == "A");
        ui.NativeDispatch(new("source", "S"));
        ui.ToggleWindow("A");
        Check(!ui.NativeSnapshot().Visible);
        ui.ToggleWindow("A");
        ui.ToggleWindow("S");
        var switched = ui.NativeSnapshot();
        Check(switched.Visible && switched.Rows.Single(r => r.Key == "source").Value == "S" &&
            switched.Rows.Single(r => r.Key == "pages").Value == "s");
        ui.ToggleWindow("S");
        Check(!ui.NativeSnapshot().Visible && sends.Count == 2);
        Console.WriteLine("PASS A/S toolbar toggles the macro window, switches rank and reopens after title close without sending");
    }
    private static void CheckNativeTemplates()
    {
        var settings = new HuntPointMacroSettings();
        var library = new HuntMacroLibrary(settings);
        var recruit = library.AddTemplate(HuntSTrainTemplates.All.First(t => t.CopyOnly));
        library.Pin(recruit.Id);
        int sends = 0, saves = 0;
        var copied = new List<string>();
        HuntTrainMob? selectedS = null;
        var editor = new HuntPointMacroUI(settings, () => saves++, () => true, () => "", () => { },
            (text, rank) => sends++, copy: value => { copied.Add(value); return true; },
            selectedSMob: () => selectedS, currentWorld: () => 101) { NativePresentation = true };
        editor.Open("S");
        library.SaveSTrainTemplate("time-unset", "自定义", "/sh 50% \uE048 【<记录服务器>】<flag>\n/y 50%");
        var tooltips = editor.NativeSnapshot();
        Check(tooltips.Toolbar.Single(t => t.Id == "templates").Tooltip == library.GetSTrainTemplate("time-unset").Text);
        var pageTips = tooltips.Rows.Single(r => r.Key == "pages").Choices!;
        Check(pageTips.Single(c => c.Id == recruit.Id).Tooltip.StartsWith(recruit.Text + "\n") &&
            pageTips.Where(c => c.Id is "a" or "s").All(c => c.Tooltip.StartsWith((c.Id == "s" ? settings.S : settings.A) + "\n") && c.Tooltip.Contains("右键")) &&
            tooltips.Rows.Single(r => r.Key == "collection").Choices!.Single(c => c.Id == recruit.Id).Tooltip.Contains(recruit.Text));
        Console.WriteLine("PASS The native template button, saved template pages and collection chips expose complete macro text for hover");
        editor.NativeDispatch(new("templates"));
        Check(editor.NativeSnapshot().Toolbar.Single(x => x.Id == "templates").Selected);
        editor.NativeDispatch(new("templates")); Check(saves == 0 && copied.Count == 0 && sends == 0);
        editor.NativeDispatch(new("edit", recruit.Id)); editor.NativeDispatch(new("text:" + recruit.Id, "new draft"));
        editor.NativeDispatch(new("copy-text")); editor.NativeDispatch(new("send", recruit.Id));
        Check(copied.SequenceEqual(new[] { "new draft", recruit.Text }) && sends == 0 && saves == 0);
        Console.WriteLine("PASS Native S templates open from the toolbar, and copy-only pages never invoke the game chat sender");

        const string raw = "\uE0C0 50% <记录服务器> <sever> <name> <map> <lv> <ins>\n<t> <pos> <targethpp> <flag> <wait.2>";
        library.Save(recruit.Id, recruit.Name, raw);
        editor.NativeDispatch(new("text:" + recruit.Id, raw + "\n<map>"));
        editor.NativeDispatch(new("copy-text"));
        editor.NativeDispatch(new("send", recruit.Id));
        Check(copied.Count == 2 && editor.NativeSnapshot().Status.Contains("/hhs"));
        selectedS = new() { WorldID = 101, WorldName = "银泪湖", Name = "测试 S", MapName = "红玉海", Instance = 2 };
        var expected = "\uE0C0 50% 银泪湖 本地 测试 S 红玉海 S 2线\n<t> <pos> <targethpp> <flag> <wait.2>";
        var selectedTips = editor.NativeSnapshot();
        Check(selectedTips.Rows.Single(r => r.Key == "pages").Choices!.Single(c => c.Id == recruit.Id).Tooltip.StartsWith(expected + "\n") &&
              selectedTips.Rows.Single(r => r.Key == "collection").Choices!.Single(c => c.Id == recruit.Id).Tooltip.Contains(expected));
        editor.NativeDispatch(new("copy-text"));
        editor.NativeDispatch(new("send", recruit.Id));
        Check(copied.Count == 4 && copied[2] == expected + "\n红玉海" && copied[3] == expected);
        selectedS = new() { WorldID = 102, WorldName = "水晶塔", Name = "测试 S", MapName = "红玉海", Instance = 2 };
        editor.NativeDispatch(new("send", recruit.Id));
        Check(copied.Last() == expected.Replace("银泪湖 本地", "水晶塔 水晶塔") && sends == 0);
        Console.WriteLine("PASS Native recruitment hover, draft copy and saved collection copy resolve selected S-world, map, name and rank consistently while preserving native placeholders");

        var timed = library.AddTemplate(HuntSTrainTemplates.All.Single(template => template.Id == "time-et"));
        var shout = library.AddTemplate(HuntSTrainTemplates.All[0]);
        var calls = new List<(string Text, string Rank)>();
        var active = new HuntPointMacroUI(settings, () => {}, () => false, () => "", () => {},
            (text, rank) => calls.Add((text, rank))) { NativePresentation = true };
        active.Open("A");
        active.NativeDispatch(new("edit", timed.Id));
        Check(active.NativeSnapshot().Rows.Single(row => row.Key == "source") is { Value: "S", Enabled: false });
        active.NativeDispatch(new("send", timed.Id));
        Check(calls.Count == 0 && active.NativeSnapshot().Status.Contains("【时间】"));
        active.NativeDispatch(new("text:" + timed.Id, timed.Text.Replace("【时间】", "【12:00】")));
        active.NativeDispatch(new("save")); active.NativeDispatch(new("send", timed.Id));
        active.NativeDispatch(new("send", shout.Id)); active.NativeDispatch(new("send", "a"));
        Check(calls.Count == 3 && calls[0].Rank == "S" && calls[0].Text.Contains("<targethpp>") &&
              calls[1] == (shout.Text, "S") && calls[2] == (settings.A, "A"));
        Console.WriteLine("PASS S templates use HHS from the A train, keep native target tokens, and prompt before sending a blank planned time");
    }

    private static void Check(bool value) { if (!value) throw new Exception("Native macro model contract failed"); }
}
