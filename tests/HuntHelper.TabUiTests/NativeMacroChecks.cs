using HuntHelper.Gui;
using HuntHelper.Gui.Native;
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
        Check(sends.Single() == (HuntPointMacroSettings.DefaultTemplate, "S") && saves == 0);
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
        var editor = new HuntPointMacroUI(settings, () => saves++, () => true, () => "", () => { },
            (text, rank) => sends++, copy: value => { copied.Add(value); return true; }) { NativePresentation = true };
        editor.Open("S");
        editor.NativeDispatch(new("templates"));
        Check(editor.NativeSnapshot().Toolbar.Single(x => x.Id == "templates").Selected);
        editor.NativeDispatch(new("templates")); Check(saves == 0 && copied.Count == 0 && sends == 0);
        editor.NativeDispatch(new("edit", recruit.Id)); editor.NativeDispatch(new("text:" + recruit.Id, "new draft"));
        editor.NativeDispatch(new("copy-text")); editor.NativeDispatch(new("send", recruit.Id));
        Check(copied.SequenceEqual(new[] { "new draft", recruit.Text }) && sends == 0 && saves == 0);
        Console.WriteLine("PASS Native S templates open from the toolbar, and copy-only pages never invoke the game chat sender");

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
