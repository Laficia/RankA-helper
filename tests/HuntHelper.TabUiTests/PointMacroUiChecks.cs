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
    private static void Reset()
    {
        Settings = new(); _saves = 0; _cancels = 0; _busy = false; Sent.Clear(); Copied.Clear(); SelectedS = null; _width = 700;
        ImGui.GetIO().DisplaySize = new(900, 760); ImGui.GetIO().AddMousePosEvent(-100, -100);
        ImGui.GetIO().AddMouseButtonEvent(0,false);
        Editor = new(Settings, () => _saves++, () => _busy, () => "", () => _cancels++,
            (text,rank) => Sent.Add((text,rank)), rank => "使用当前选中怪物：银泪湖 · 测试怪物（"+rank+"）",
            text => { Copied.Add(text); return true; }, selectedSMob: () => SelectedS);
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
        Check(Settings.A==HuntPointMacroSettings.DefaultTemplate && Settings.S==HuntPointMacroSettings.DefaultTemplate);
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
        Click("templates-button"); Frame(); Frame();
        Check(ImGuiP.FindWindowByName("###HHTSTrainTemplates").Active && _saves == 0 && Copied.Count == 0 && Sent.Count == 0);
        Click("template-copy"); Check(Copied.Count == 0 && Sent.Count == 0);
        SelectedS = new() { WorldID = 100, WorldName = "水晶塔" }; Frame();
        Click("template-copy");
        Check(HuntSTrainTemplates.All[0].TryGetNativeText(100, "水晶塔", out var water) && Copied.Single() == water &&
              Copied[0].Split('\n').All(line => line.Contains("【水晶塔】") && line.Contains("<flag>")) && Sent.Count == 0);
        SelectedS = new() { WorldID = 101, WorldName = "银泪湖" }; Frame(); Click("template-copy");
        Check(Copied.Count == 2 && Copied.Last().Split('\n').All(line => line.Contains("【银泪湖】") && !line.Contains("水晶塔")));
        SelectedS.Dead = true; Frame(); Click("template-copy");
        Check(Copied.Count == 3 && Copied.Last() == Copied[1]);
        SelectedS = null; Frame(); Click("template-copy"); Check(Copied.Count == 3);
        Console.WriteLine("PASS The A function window reads HHS, refreshes both chant lines on selection changes, supports historical records and preserves the clipboard without a server");
        Click("template-add");
        Check(_saves == 1 && Settings.Custom.Single().Text == HuntSTrainTemplates.All[0].Text &&
              Settings.Collection.SequenceEqual(new[] { "a", "s" }) && Settings.A == HuntPointMacroSettings.DefaultTemplate);
        Click("tab:a"); Click("save");
        Check(Settings.A == "/echo personal draft" && Sent.Count == 0);
        Console.WriteLine("PASS S train picker previews and copies exact game macros or creates a separate page without overwriting a draft or sending");

        Click("templates-button"); Frame(); Frame(); Click("template-select"); Frame();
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

        var raw = string.Join("\n", HuntSTrainTemplates.All.Take(5).Select(t => t.TryGetNativeText(100, "水晶塔", out var text) ? text : throw new Exception("Invalid S-world fixture")));
        PasteText("text", raw);
        Click("copy-text");
        Check(Copied.Last() == raw && Sent.Count == 0);
        Console.WriteLine("PASS A real ImGui Ctrl+V into the multiline editor preserves all six game glyphs and every native macro token");
    }

    private static void Check(bool ok){if(!ok)throw new Exception("Native macro UI assertion failed; saves="+_saves+" sent="+Sent.Count);}
    private static void Frame()
    {
        ImGui.NewFrame(); ImGui.SetNextWindowPos(new(20,20)); ImGui.SetNextWindowSize(new(_width,680));
        Editor.Draw(); ImGui.SetWindowSize(HuntPointMacroUI.WindowTitle, new(_width,680)); ImGui.Render();
    }
    private static Vector2 Center(string key){var b=Editor.ItemBounds[key];return(b.Min+b.Max)/2;}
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
