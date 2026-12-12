using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Gui;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;

internal static class PointMacroUiChecks
{
    private static HuntPointMacroSettings Settings = new();
    private static HuntPointMacroUI Editor = null!;
    private static int _saves, _cancels;
    private static bool _busy;
    private static readonly List<(string Text,string Rank)> Sent = new();
    private static readonly List<string> Copied = new();
    private static HuntTrainMob? SelectedS;
    private static float _width = 700;
    private static void Reset(Action? save = null, HuntPointMacroSettings? settings = null)
    {
        Settings = settings ?? new(); _saves = 0; _cancels = 0; _busy = false; Sent.Clear(); Copied.Clear(); SelectedS = null; _width = 700;
        ImGui.GetIO().DisplaySize = new(900, 760); ImGui.GetIO().AddMousePosEvent(-100, -100);
        ImGui.GetIO().AddMouseButtonEvent(0,false);
        Editor = new(Settings, save ?? (() => _saves++), () => _busy, () => "", () => _cancels++,
            (text,rank) => Sent.Add((text,rank)), rank => "使用当前选中怪物：银泪湖 · 测试怪物（"+rank+"）",
            text => { Copied.Add(text); return true; }, selectedSMob: () => SelectedS, currentWorld: () => 17);
        Editor.Open(); Frame(); Frame();
    }
    public static void Run()
    {
        Reset(); Check(_saves == 0 && _cancels == 0 && Sent.Count == 0);
        Console.WriteLine("PASS Native compact macro editor opens without saving or sending");
        var bounds = Editor.ItemBounds;
        Check(bounds["text"].Max.Y <= bounds["variables"].Min.Y && bounds["variables"].Max.Y <= bounds["game-commands"].Min.Y
            && bounds["game-commands"].Max.Y <= bounds["save"].Min.Y);
        Console.WriteLine("PASS Compact macro help is displayed below the editor and above Save on first open");
        TestSTrainTemplates();
        TestTriggerThanks();
        TestSTrainTemplateEdits();
        TestSingleLineTemplateAlignment();
        TestTemplateColumns();
        TestTemplateColumnResize();
        TestSTrainTemplateOrder();
        TestSTrainSaveRetry();
        Reset();
        Click("et-button"); Frame(); Frame();
        var et = ImGuiP.FindWindowByName("###HHTEtConverter");
        Check(!et.IsNull && et.Active && !et.Collapsed && Editor.ItemBounds.ContainsKey("et-input"));
        SetText("et-input", "1200");
        Click("et-button"); Frame();
        Check(!et.Active && _saves == 0 && Sent.Count == 0 && ImGuiP.FindWindowByName(HuntPointMacroUI.WindowTitle).Active);
        Console.WriteLine("PASS Compact function toolbar opens a focused editable ET window and closes it without changing macros");
        Check(Editor.ItemBounds.Where(p => p.Key.StartsWith("tab:") || p.Key.StartsWith("collection:") || p.Key == "add")
            .All(p => Math.Abs(p.Value.Max.Y - p.Value.Min.Y - 28 * ImGui.GetFontSize() / 14f) < .1f));
        Console.WriteLine("PASS Compact macro collection pages and add button share one 28-pixel height");
        Click("collection:a"); Check(Sent.Single() == (Settings.A,"A") && _saves == 0);
        Console.WriteLine("PASS Native macro collection click sends the saved template in its source module context");
        Editor.Open("S"); Frame(); Frame(); Click("collection:a"); Check(Sent.Last().Rank == "S");
        Console.WriteLine("PASS Opening from HHS retains HHS target context independently of the selected editor page");
        Reset(); Click("add"); Check(Settings.Custom.Count == 1 && _saves == 1 && Sent.Count == 0);
        var id=Settings.Custom.Single().Id; Frame();
        Start("tab:"+id); Drop("drop"); Check(Settings.Collection.Last()==id && _saves==2 && Sent.Count==0);
        Check(ImGui.GetDragDropPayload().IsNull);
        Console.WriteLine("PASS Native plus adds a custom page and dragging its tab pins it exactly once without sending");
        Start("collection:"+id); Drop("collection:a",false); Check(Settings.Collection.First()==id && _saves==3 && Sent.Count==0);
        Start("collection:"+id); Drop("collection:s",true); Check(Settings.Collection.Last()==id && _saves==4 && Sent.Count==0);
        Console.WriteLine("PASS Native macro collection forward and backward drags reorder saved IDs without yellow targets");
        Start("collection:"+id); Drop("drop"); Check(_saves==4);
        Start("collection:a"); Point(new(870,740)); Mouse(false); Check(_saves==4 && Sent.Count==0);
        Console.WriteLine("PASS Unchanged and outside macro drops create no save or accidental send");
        Start("collection:a"); ImGui.GetIO().AddKeyEvent(ImGuiKey.Escape,true); Frame();
        ImGui.GetIO().AddKeyEvent(ImGuiKey.Escape,false); Frame(); Drop("collection:s",true);
        Check(_saves==4 && Sent.Count==0);
        Console.WriteLine("PASS Escape cancels macro drags until mouse release");
        Click("tab:"+id); SetText("name","Countdown"); SetText("text","/sh Wait for countdown");
        Check(Settings.Custom.Single().Name!="Countdown" && Sent.Count==0);
        Click("save"); Check(Settings.Custom.Single().Name=="Countdown" && Settings.Custom.Single().Text=="/sh Wait for countdown");
        Check(Settings.A==HuntPointMacroSettings.DefaultTemplate && Settings.S==HuntPointMacroSettings.DefaultSTemplate);
        Click("collection:"+id); Check(Sent.Single().Text=="/sh Wait for countdown");
        Console.WriteLine("PASS Native editing saves the named custom macro without changing A/S and sends its saved content");
        _busy=true; Click("collection:a"); Check(Sent.Count==1);
        Console.WriteLine("PASS Busy macro queues block a second collection submission");
        _busy=false; _width=320; Frame(); Frame();
        var all=Editor.ItemBounds; Check(all.Where(p=>p.Key.StartsWith("tab:")||p.Key.StartsWith("collection:")||p.Key=="add").All(p=>p.Value.Max.X<=340.1f));
        Console.WriteLine("PASS Native compact macro tiles and extensible tabs wrap inside a narrow window");
    }
    private static void TestSTrainTemplates()
    {
        SetText("text", "/echo personal draft");
        var library = new HuntMacroLibrary(Settings);
        library.SaveSTrainTemplate("time-unset", "集合测试", "/sh 【<记录服务器>】<flag>\n/y 【<记录服务器>】<flag>");
        var selectedTemplate = library.GetSTrainTemplate("time-unset");
        Click("templates-button"); Frame(); Frame();
        Check(ImGuiP.FindWindowByName("###HHTSTrainTemplates").Active && _saves == 0 && Copied.Count == 0 && Sent.Count == 0);
        Click("template-copy"); Check(Copied.Count == 0 && Sent.Count == 0);
        SelectedS = new() { WorldID = 100, WorldName = "水晶塔" }; Frame();
        Click("template-copy");
        Check(selectedTemplate.TryRenderNativeText(SelectedS, 100, out var water) && Copied.Single() == water &&
              Copied[0].Split('\n').All(line => line.Contains("【水晶塔】") && line.Contains("<flag>")) && Sent.Count == 0);
        SelectedS = new() { WorldID = 101, WorldName = "银泪湖" }; Frame(); Click("template-copy");
        Check(Copied.Count == 2 && Copied.Last().Split('\n').All(line => line.Contains("【银泪湖】") && !line.Contains("水晶塔")));
        SelectedS.Dead = true; Frame(); Click("template-copy");
        Check(Copied.Count == 3 && Copied.Last() == Copied[1]);
        SelectedS = null; Frame(); Click("template-copy"); Check(Copied.Count == 3);
        Console.WriteLine("PASS The A function window reads HHS, refreshes both chant lines on selection changes, supports historical records and preserves the clipboard without a server");
        Click("template-add");
        Check(_saves == 1 && Settings.Custom.Single().Text == selectedTemplate.Text &&
              Settings.Collection.SequenceEqual(new[] { "a", "s" }) && Settings.A == HuntPointMacroSettings.DefaultTemplate);
        Click("tab:a"); Click("save");
        Check(Settings.A == "/echo personal draft" && Sent.Count == 0);
        Console.WriteLine("PASS S train picker previews and copies exact game macros or creates a separate page without overwriting a draft or sending");

        Click("templates-button"); Frame(); Frame();
        Click("template-choice:route"); Click("template-add");
        var route = Settings.Custom.Single(x => x.CopyOnly);
        Click("text");
        var io = ImGui.GetIO();
        io.AddKeyEvent(ImGuiKey.ModCtrl, true); io.AddKeyEvent(ImGuiKey.End, true); Frame();
        io.AddKeyEvent(ImGuiKey.End, false); io.AddKeyEvent(ImGuiKey.ModCtrl, false); Frame();
        foreach (var ch in "水晶塔") io.AddInputCharacter(ch);
        Frame(); Click("copy-text");
        Check(Copied.Last() == route.Text + "水晶塔" && Sent.Count == 0 && route.Text == HuntSTrainTemplates.All.Last().Text);
        Click("save"); Start("tab:" + route.Id); Drop("drop"); Click("collection:" + route.Id);
        Check(Copied.Count == 5 && Copied.Last() == route.Text && Sent.Count == 0);
        Console.WriteLine("PASS Plain route template can be edited, copied, saved and pinned; its compact tile only copies saved text");

        var waterRecord = new HuntTrainMob { WorldID = 100, WorldName = "水晶塔", Name = "测试 S" };
        Check(HuntPointMacro.TryRenderNativeText(HuntPointMacroSettings.DefaultSTemplate, waterRecord, "S", 101, out var nextStop));
        var raw = string.Join("\n", HuntSTrainTemplates.All.Where(t => !t.CopyOnly).Select(t => t.Text).Prepend(nextStop));
        PasteText("text", raw);
        Click("copy-text");
        Check(Copied.Last() == raw && Sent.Count == 0);
        Console.WriteLine("PASS A real ImGui Ctrl+V into the multiline editor preserves all six game glyphs and every native macro token");
    }

    private static void TestSTrainTemplateEdits()
    {
        Reset();
        Click("templates-button"); Frame(); Frame();
        var library = new HuntMacroLibrary(Settings);
        var before = library.GetSTrainTemplate("time-unset");
        const string name = "集合##50%";
        const string custom = "/sh \uE048【<记录服务器>】<flag> <sever> <name>/<map>/<lv>/<ins>\n/y 50% <t> <targethpp> <pos> <wait.2> \uE0D2";
        Click("template-edit");
        SetText("template-name", name); PasteText("template-text", custom);
        Click("template-choice:route");
        SetText("template-name", "本团车序"); PasteText("template-text", "水晶塔→拉诺西亚");
        Click("template-choice:time-unset"); Frame(); Frame();
        Check(_saves == 0 && Copied.Count == 0 && Sent.Count == 0 && library.GetSTrainTemplate(before.Id) == before);
        Click("template-save"); Frame(); Frame();
        Check(_saves == 1 && library.GetSTrainTemplate(before.Id) is { Name: name, Text: custom });

        SelectedS = new() { WorldID = 17, WorldName = "银泪湖", Name = "测试 S", MapName = "红玉海", Instance = 2 };
        Click("template-copy"); Check(Copied.Single() == "/sh \uE048【银泪湖】<flag> 本地 测试 S/红玉海/S/2线\n/y 50% <t> <targethpp> <pos> <wait.2> \uE0D2");
        var routePos = Center("template-choice:route");
        Point(routePos); Frame(); Frame();
        Check(HasTooltip() && _saves == 1 && Sent.Count == 0 && Copied.Count == 1);
        Point(Center("template-choice:time-unset")); Frame(); Frame();
        Check(HasTooltip()); Click("template-copy");
        Check(Copied.Count == 2 && Copied.Last() == Copied.First());
        Console.WriteLine("PASS Hover on either the selected or an unselected catalog row previews text without copying or saving");
        Click("template-add"); Frame(); Frame();
        Check(Settings.Custom.Single().Name == name && Settings.Custom.Single().Text == custom);
        Click("templates-button"); Frame(); Frame(); Click("template-edit"); Click("template-reset");
        Check(library.GetSTrainTemplate(before.Id).Text == custom);
        Click("template-save"); Frame(); Frame();
        Check(library.GetSTrainTemplate(before.Id) == before && _saves == 3 && Settings.Custom.Single().Text == custom);
        Click("template-choice:route"); Click("template-edit"); Click("template-save");
        Check(_saves == 4 && library.GetSTrainTemplate("route").Text == "水晶塔→拉诺西亚" && Sent.Count == 0);
        Console.WriteLine("PASS Editing preserves separate unsaved template drafts, game symbols and stable IDs, saves new page snapshots and resets only one template");
    }

    private static void TestSingleLineTemplateAlignment()
    {
        Reset();
        const string id = "time-unset";
        new HuntMacroLibrary(Settings).SaveSTrainTemplate(id, "集合", "/sh <flag>");
        Click("templates-button"); Frame(); Frame();
        var label = Editor.ItemBounds["template-label:" + id];
        var body = Editor.ItemBounds["template-body:" + id];
        var hit = Editor.ItemBounds["template-choice:" + id];
        Check(Math.Abs((label.Min.Y + label.Max.Y - body.Min.Y - body.Max.Y) / 2) <= 1);
        Check(hit.Min.Y <= body.Min.Y && hit.Max.Y >= body.Max.Y && label.Max.X <= body.Min.X);
        Console.WriteLine("PASS Single-line S template text is centered on its label within the original selectable row");
    }

    private static void TestTemplateColumns()
    {
        Reset();
        var library = new HuntMacroLibrary(Settings);
        const string id = "time-et";
        const string body = "/sh 集合##等待 100% <t> <pos>\n/y 请在地图旗标附近等待触发者就位，请带队者核对本次开怪时间。请在地图旗标附近等待触发者就位，请带队者核对本次开怪时间。\n/echo 完整末行";
        library.SaveSTrainTemplate(id, "开怪时间", body);
        Click("templates-button"); Frame(); Frame();
        float CheckLayout()
        {
            var label = Editor.ItemBounds["template-label:" + id];
            var text = Editor.ItemBounds["template-body:" + id];
            var choice = Editor.ItemBounds["template-choice:" + id];
            var next = Editor.ItemBounds["template-choice:time-lt"];
            var table = Editor.ItemBounds["template-list"];
            float height = text.Max.Y - text.Min.Y;
            float minHeight = ImGui.CalcTextSize(body, false, choice.Max.X - choice.Min.X + 1).Y;
            Check(label.Max.X <= text.Min.X && text.Max.X <= table.Max.X && text.Min.Y >= choice.Min.Y - 1 &&
                height >= minHeight - 1 && height >= 3 * ImGui.GetTextLineHeight() - 1 && text.Max.Y <= next.Min.Y + 1);
            return height;
        }
        float wide = CheckLayout();
        ImGui.GetIO().DisplaySize = new(340, 760); Frame(); Frame(); Frame();
        Check(CheckLayout() > wide);
        SetText("template-label:" + id, "晚车");
        Check(_saves == 0 && library.GetSTrainTemplateLabel(id) == "");
        Key(ImGuiKey.Enter);
        Check(_saves == 1 && library.GetSTrainTemplateLabel(id) == "晚车" && library.GetSTrainTemplate(id).Text == body);
        SetText("template-label:" + id, "晚车二队");
        Click("template-choice:" + id);
        Check(_saves == 2 && library.GetSTrainTemplateLabel(id) == "晚车二队" && library.GetSTrainTemplate(id).Name == "开怪时间");
        Click("template-copy");
        Check(Copied.Single() == body && Sent.Count == 0);
        Console.WriteLine("PASS Narrow two-column template rows wrap every macro line including game glyphs, ## and percent signs; Enter and blur save the separate row label");
    }

    private static void TestTemplateColumnResize()
    {
        var saved = new List<string>();
        void Save() => saved.Add(Newtonsoft.Json.JsonConvert.SerializeObject(Settings));
        Reset(Save);
        var library = new HuntMacroLibrary(Settings);
        var ids = library.STrainTemplates.Select(t => t.Id).ToArray();
        var macro = "/sh " + string.Concat(Enumerable.Repeat("等待触发倒计时，请携带小异亚。", 22)) + "<flag> ";
        library.SaveSTrainTemplate(ids[0], "触发时间", macro);
        library.TryPersistSTrainTemplateLabel(ids[0], "晚车", () => {});
        Click("templates-button"); Frame(); Frame();
        Click("template-choice:" + ids[1]);

        (float Label, float Body, float Height) Geometry()
        {
            var label = Editor.ItemBounds["template-label:" + ids[0]];
            var body = Editor.ItemBounds["template-body:" + ids[0]];
            var choice = Editor.ItemBounds["template-choice:" + ids[0]];
            return (label.Max.X - label.Min.X, choice.Max.X - choice.Min.X, body.Max.Y - body.Min.Y);
        }

        Vector2 Divider(bool header)
        {
            var hit = Editor.ItemBounds["template-divider"];
            var label = Editor.ItemBounds["template-label:" + ids[0]];
            return new((hit.Min.X + hit.Max.X) / 2,
                header ? hit.Min.Y + 5 : (label.Min.Y + label.Max.Y) / 2);
        }

        void Drag(bool header, float delta)
        {
            var start = Divider(header);
            Point(start); Mouse(true);
            for (int i = 0; i < 32; i++) Frame();
            Point(start + new Vector2(delta / 2, 0)); Point(start + new Vector2(delta, 0)); Frame(); Frame();
        }

        var initial = Geometry();
        Drag(true, 135);
        var wider = Geometry();
        Check(wider.Label > initial.Label + 45 && wider.Body < initial.Body - 45 &&
            wider.Height > initial.Height && saved.Count == 0);
        Mouse(false); Frame(); Frame();
        Check(saved.Count == 1 && MathF.Abs(Geometry().Label - wider.Label) < 2);
        Drag(false, -50);
        var narrower = Geometry();
        Check(narrower.Label < wider.Label - 25 && narrower.Body > wider.Body + 25 && saved.Count == 1);
        Mouse(false); Frame(); Frame();
        Check(saved.Count == 2 && library.STrainTemplates.Select(t => t.Id).SequenceEqual(ids) &&
            library.GetSTrainTemplateLabel(ids[0]) == "晚车" && library.GetSTrainTemplate(ids[0]).Text == macro &&
            Sent.Count == 0 && Copied.Count == 0);
        Click("template-copy");
        Check(Copied.Single() == library.GetSTrainTemplate(ids[1]).Text);

        Reset(Save, Newtonsoft.Json.JsonConvert.DeserializeObject<HuntPointMacroSettings>(saved[^1]));
        Click("templates-button"); Frame(); Frame();
        Check(MathF.Abs(Geometry().Label - narrower.Label) < 2 && saved.Count == 2);
        Drag(true, -45);
        Key(ImGuiKey.Escape); Mouse(false); Frame();
        Check(MathF.Abs(Geometry().Label - narrower.Label) < 2 && saved.Count == 2);
        ImGui.GetIO().DisplaySize = new(280, 760); Frame(); Frame(); Frame();
        var table = Editor.ItemBounds["template-list"];
        Drag(false, 1000);
        var limited = Geometry();
        Check(limited.Label > 10 && limited.Body >= ImGui.GetFontSize() * 4 &&
            limited.Label + limited.Body <= table.Max.X - table.Min.X + 2 && saved.Count == 2);
        Mouse(false); Frame(); Frame();
        Console.WriteLine("PASS Dragging the template divider in its header or a row reflows complete macro text, preserves row labels and order, saves once per release and restores the width on a fresh editor");
    }

    private static void TestSTrainTemplateOrder()
    {
        Reset();
        var library = new HuntMacroLibrary(Settings);
        var prior = new HuntCustomMacro { Id = "old-page", Name = "我的下一站", Text = "/sh 【<记录服务器>】<flag>", STrainTemplateId = "next-world" };
        Settings.Custom.Add(prior);
        library.Pin(prior.Id);
        Click("templates-button"); Frame(); Frame();
        Check(library.STrainTemplates.Count == 7 && !Editor.ItemBounds.ContainsKey("template-choice:next-world")
              && !Editor.ItemBounds.ContainsKey("template-choice:next-local"));
        SetText("template-label:time-unset", "未定");
        Key(ImGuiKey.Enter);
        Start("template-choice:time-unset");
        for (int i = 0; i < 32; i++) Frame();
        var target = Editor.ItemBounds["template-choice:time-et"];
        Point(new Vector2((target.Min.X + target.Max.X) / 2, target.Max.Y - 2)); Mouse(false); Frame();
        Check(library.STrainTemplates[1].Id == "time-unset" && _saves == 2 && Sent.Count == 0 &&
              library.GetSTrainTemplateLabel("time-unset") == "未定");
        for (int i = 0; i < 7; i++) Click("template-delete");
        Check(library.STrainTemplates.Count == 0 && _saves == 9 && !Editor.ItemBounds.ContainsKey("template-add"));
        Editor.NativePresentation = true;
        Check(Editor.NativeSnapshot().Toolbar.Single(c => c.Id == "templates").Tooltip == "暂无 S 车模板");
        Editor.NativeDispatch(new("templates")); Editor.NativeDispatch(new("templates"));
        Check(Editor.NativeSnapshot().Toolbar.Single(c => c.Id == "templates").Selected && _saves == 9);
        Editor.NativeDispatch(new("send", prior.Id));
        Check(Sent.Single() == (prior.Text, "S") && Settings.Collection.Contains(prior.Id));
        Console.WriteLine("PASS Seven visible templates support long-press row reordering and deletion down to empty in both views, preserving a historical pinned next-stop page");
    }

    private static bool HasTooltip()
    {
        var tooltip = ImGuiP.FindWindowByName("##Tooltip_00");
        return !tooltip.IsNull && tooltip.Active && !tooltip.Hidden && tooltip.Size.X > 0;
    }

    private static void TestSTrainSaveRetry()
    {
        int attempts = 0;
        var diskCopies = new List<string>();
        Reset(() =>
        {
            if (++attempts % 2 == 1) throw new IOException("Fixture write failure");
            diskCopies.Add(new HuntMacroLibrary(Settings).GetSTrainTemplate("time-unset").Text);
        });
        var library = new HuntMacroLibrary(Settings);
        var original = library.GetSTrainTemplate("time-unset");
        library.SaveSTrainTemplate("route", "车序", "另一个模板");
        Click("templates-button"); Frame(); Frame(); Click("template-edit");
        SetText("template-name", "重试测试"); PasteText("template-text", "/y <t> <pos> 50%");
        Click("template-save");
        Check(attempts == 1 && library.GetSTrainTemplate("time-unset") == original &&
              !library.IsSTrainTemplateCustomized("time-unset") && Editor.ItemBounds.ContainsKey("template-save"));
        Click("template-save");
        var custom = library.GetSTrainTemplate("time-unset");
        Check(attempts == 2 && custom is { Name: "重试测试", Text: "/y <t> <pos> 50%" } && diskCopies.Single() == custom.Text);
        Click("template-edit"); Click("template-reset"); Click("template-save");
        Check(attempts == 3 && library.GetSTrainTemplate("time-unset") == custom &&
              library.IsSTrainTemplateCustomized("time-unset") && Editor.ItemBounds.ContainsKey("template-save"));
        Click("template-save");
        Check(attempts == 4 && diskCopies.Last() == original.Text && library.GetSTrainTemplate("time-unset") == original &&
              library.GetSTrainTemplate("route").Text == "另一个模板" && Copied.Count == 0 && Sent.Count == 0);
        Console.WriteLine("PASS A failed template save or reset rolls back just its override and retries the same editable draft");
    }

    private static void TestTriggerThanks()
    {
        Reset();
        var catalog = HuntFinderWorldCatalog.ForTriggerThanks(WorldPickerChecks.Worlds.Worlds, true);
        var delivered = new List<string>();
        Editor.ThanksWorlds = () => catalog;
        Editor.SendThanks = text => { delivered.Add(text); return "已发送"; };
        Check(!Editor.ItemBounds.ContainsKey("thanks-button"));
        Editor.Open("S");
        Frame(); Frame(); Click("thanks-button"); Frame(); Frame();
        Check(ImGuiP.FindWindowByName("###HHSTriggerThanks").Active);
        Click("thanks-send");
        Check(delivered.Count == 0);
        SetText("thanks-name", "远行旅人");
        Click("thanks-world");
        var visibleChoices = catalog.DataCenters.Select(group => catalog.VisibleWorlds(group)[0])
            .Select(row => Editor.ItemBounds["thanks-world:" + row.WorldID].Min.Y).ToArray();
        Check(visibleChoices.Length == 4 && visibleChoices.SequenceEqual(visibleChoices.OrderBy(y => y)) &&
              Editor.ItemBounds.Keys.Count(k => k.StartsWith("thanks-world:")) == 28);
        uint world = catalog.VisibleWorlds("陆行鸟")[0].WorldID;
        Click("thanks-world:" + world);
        Check(delivered.Count == 0);
        _busy = true; Frame();
        Click("thanks-send");
        Check(delivered.Count == 0);
        _busy = false; Frame();
        Click("thanks-send");
        Check(delivered.SequenceEqual(new[] { $"/sh 感谢本S的触发【远行旅人@{catalog.Find(world)!.WorldName}】" }));
        Click("thanks-edit"); Frame(); Frame();
        SetText("thanks-template", "/p 谢谢<ID>@<服务器>");
        Click("thanks-save"); Frame();
        Check(_saves == 1 && Settings.TriggerThanksTemplate == "/p 谢谢<ID>@<服务器>" && delivered.Count == 1);
        Click("thanks-send");
        Check(delivered.Count == 2 && delivered[1] == $"/p 谢谢远行旅人@{catalog.Find(world)!.WorldName}");
        Click("thanks-button");
        Frame();
        Check(!ImGuiP.FindWindowByName("###HHSTriggerThanks").Active && _saves == 1);
        Editor.NativePresentation = true;
        Check(Editor.NativeSnapshot().Toolbar.Any(button => button.Id == "thanks"));
        Editor.NativeDispatch(new("thanks"));
        Frame(); Frame();
        Check(Editor.NativeSnapshot().Toolbar.Single(button => button.Id == "thanks").Selected);
        SetText("thanks-name", "未发送");
        Editor.Open("A");
        Frame();
        Check(!ImGuiP.FindWindowByName("###HHSTriggerThanks").Active &&
              Editor.NativeSnapshot().Toolbar.All(button => button.Id != "thanks") && delivered.Count == 2);
        Console.WriteLine("PASS S thanks toolbar and shared native form require a name, a world and explicit send; busy, close and rank changes send nothing");
    }

    private static void Check(bool ok){if(!ok)throw new Exception("Native macro UI assertion failed; saves="+_saves+" sent="+Sent.Count);}
    private static void Frame()
    {
        ImGui.NewFrame(); ImGui.SetNextWindowPos(new(20,20)); ImGui.SetNextWindowSize(new(_width,680));
        Editor.Draw(); ImGui.SetWindowSize(HuntPointMacroUI.WindowTitle, new(_width,680)); ImGui.Render();
    }
    private static Vector2 Center(string key)
    {
        if (key.StartsWith("template-choice:") || key.StartsWith("template-label:"))
        {
            for (int i = 0; i < 40; i++)
            {
                var list = Editor.ItemBounds["template-list"];
                var row = Editor.ItemBounds[key];
                var center = (row.Min + row.Max) / 2;
                if (center.Y > list.Min.Y + ImGui.GetFrameHeightWithSpacing() && center.Y < list.Max.Y - 2)
                    return center;
                Point((list.Min + list.Max) / 2);
                ImGui.GetIO().AddMouseWheelEvent(0, center.Y < list.Min.Y + ImGui.GetFrameHeightWithSpacing() ? 1 : -1);
                Frame(); Frame();
            }
            throw new Exception("Could not scroll template control into view: " + key);
        }
        var bounds = Editor.ItemBounds[key];
        return (bounds.Min + bounds.Max) / 2;
    }
    private static void Key(ImGuiKey key)
    {
        ImGui.GetIO().AddKeyEvent(key, true); Frame();
        ImGui.GetIO().AddKeyEvent(key, false); Frame();
    }
    private static void Point(Vector2 p){ImGui.GetIO().AddMousePosEvent(p.X,p.Y);Frame();}
    private static void Mouse(bool down){ImGui.GetIO().AddMouseButtonEvent(0,down);Frame();}
    private static void Click(string key){Point(Center(key));Mouse(true);Mouse(false);Frame();}
    private static void Start(string key){var p=Center(key);Point(p);Mouse(true);Point(p+new Vector2(9,0));}
    private static void Drop(string key,bool after=true)
    {var b=Editor.ItemBounds[key];Point(new(after?b.Max.X-3:b.Min.X+3,(b.Min.Y+b.Max.Y)/2));Mouse(false);Frame();}
    private static void SetText(string key,string text)
    {
        Click(key);var io=ImGui.GetIO();io.AddKeyEvent(ImGuiKey.ModCtrl,true);io.AddKeyEvent(ImGuiKey.A,true);Frame();
        io.AddKeyEvent(ImGuiKey.A,false);io.AddKeyEvent(ImGuiKey.ModCtrl,false);Frame();foreach(var c in text)io.AddInputCharacter(c);Frame();
    }
    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    private static unsafe byte* ReadFixtureClipboard(void* data) => (byte*)data;

    private static unsafe void PasteText(string key, string text)
    {
        Click(key);
        var io = ImGui.GetIO();
        var previousRead = io.Handle->GetClipboardTextFn;
        var previousData = io.Handle->ClipboardUserData;
        var utf8 = System.Text.Encoding.UTF8.GetBytes(text + "\0");
        fixed (byte* data = utf8)
        {
            io.Handle->GetClipboardTextFn = (delegate* unmanaged[Cdecl]<void*, byte*>)&ReadFixtureClipboard;
            io.Handle->ClipboardUserData = data;
            try
            {
                io.AddKeyEvent(ImGuiKey.ModCtrl, true); io.AddKeyEvent(ImGuiKey.A, true); Frame();
                io.AddKeyEvent(ImGuiKey.A, false); Frame();
                io.AddKeyEvent(ImGuiKey.V, true); Frame();
                io.AddKeyEvent(ImGuiKey.V, false); io.AddKeyEvent(ImGuiKey.ModCtrl, false); Frame();
            }
            finally
            {
                io.Handle->GetClipboardTextFn = previousRead;
                io.Handle->ClipboardUserData = previousData;
            }
        }
    }

    public static void RenderPreview()
    {
        Reset();var library=new HuntMacroLibrary(Settings);var custom=library.Add();library.Save(custom.Id,"集合通知","/sh 【<服务器>】请到<flag>集合。");library.Pin(custom.Id);
        RosterPreviewRenderer.RenderWidget("obj/previews/point-macros/a-preset.png",760,730,Frame);
        Editor.Open("S");RosterPreviewRenderer.RenderWidget("obj/previews/point-macros/s-preset.png",760,730,Frame);
        _width=320;RosterPreviewRenderer.RenderWidget("obj/previews/point-macros/narrow.png",380,730,Frame);
        ImGui.GetIO().DisplaySize = new(900,760);
    }
}
