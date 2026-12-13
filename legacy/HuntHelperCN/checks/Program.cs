using System.Numerics;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Bindings.ImGui;
using Hint = HuntHelperCN.Migration.Plugin;
using Probe = HuntHelperCN.Migration.ImGui;
using System.IO.Compression;
using System.Text.Json;

internal static unsafe class Program
{
    static int count;
    static void Check(bool condition,string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine($"PASS {++count}  {name}");
    }
    static void Main()
    {
        var host = new IDalamudPluginInterface();
        var client = new IClientState();
        var hint = new Hint(host, client);
        ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.DeltaTime = 1f/60;
            void Frame()
            {
                ImGui.NewFrame();
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(17,14));
                ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12,7));
                ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 7);
                ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4);
                ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(9,10));
                ImGui.PushStyleColor(ImGuiCol.WindowBg,new Vector4(.104f,.12f,.167f,1));
                ImGui.PushStyleColor(ImGuiCol.TitleBgActive,new Vector4(.157f,.19f,.266f,1));
                ImGui.PushStyleColor(ImGuiCol.Text,new Vector4(.945f,.965f,.99f,1));
                ImGui.PushStyleColor(ImGuiCol.Button,new Vector4(.207f,.42f,.66f,1));
                ImGui.PushStyleColor(ImGuiCol.Border,new Vector4(.21f,.26f,.335f,1));
                ImGui.PushStyleColor(ImGuiCol.Separator,new Vector4(.23f,.278f,.36f,1));
                host.Frame();
                ImGui.PopStyleColor(6);
                ImGui.PopStyleVar(5);
                ImGui.Render();
            }
            host.Frame();
            Check(Probe.Draws == 0, "登录前不打扰");
            client.IsLoggedIn = true;
            PreviewRenderer.RenderWidget("migration.png",502,320,Frame);
            Console.WriteLine($"Size {Probe.Size} Position {Probe.Window}");
            Check(Probe.Draws>0 && Probe.Lines.Any(t=>t.Contains("RankA/S Helper")), "登录显示新版名称");
            Check(Probe.Buttons.Count==3 && Probe.Buttons.Values.All(p=>p.X < (Probe.Window+Probe.Size).X && p.Y < (Probe.Window+Probe.Size).Y), "三个操作都在窗口内");
            Check(Probe.Clipboard=="", "打开不自动写剪贴板");
            Probe.Click="复制新版名称"; Frame();
            Check(Probe.Clipboard == "RankA/S Helper" && Probe.Lines.Contains("已复制新版名称"), "复制新名称");
            Probe.Click="复制订阅地址"; Frame();
            Check(Probe.Clipboard == "https://raw.githubusercontent.com/Laficia/DalamudPlugins/main/pluginmaster.json" && Probe.Lines.Contains("已复制订阅地址"), "复制订阅地址");
            Probe.Fail = true; Probe.Click="复制新版名称"; Frame();
            Check(Probe.Clipboard==Hint.Feed && Probe.Lines.Contains("剪贴板不可用，请稍后重试。"), "剪贴板失败可恢复");
            Probe.Fail=false;
            Probe.Click="知道了"; Frame(); var n=Probe.Draws;
            Frame(); Frame(); Check(n==Probe.Draws, "关闭后保持隐藏");
            host.MainWindow(); Frame(); Check(Probe.Draws>n && Probe.Lines.Count==6, "卫月打开可重新查看且清空反馈");
            Probe.Close=true; Frame(); n=Probe.Draws; Frame(); Check(n==Probe.Draws, "标题栏关闭后保持隐藏");
            host.Settings(); Frame(); Check(Probe.Draws>n, "设置可重新查看");
            Probe.Close=true; Frame(); Frame(); host.Settings();
            io.DisplaySize=new Vector2(340,480);
            for(var i=0;i<5;i++)Frame();
            Check(Probe.Buttons.Count==3 && Probe.Buttons.Values.All(p=>p.X < (Probe.Window+Probe.Size).X && p.Y < (Probe.Window+Probe.Size).Y), "窄屏按钮自动换行");
            hint.Dispose(); Check(host.Released, "卸载后移除全部事件");
        }
        finally { ImGui.DestroyContext(); }
        using var zip=ZipFile.OpenRead("build/HuntHelperCN/latest.zip");
        Check(zip.Entries.Select(e=>e.FullName).Order().SequenceEqual(new[]{"HuntHelperCN.deps.json","HuntHelperCN.dll","HuntHelperCN.json"}), "包内没有玩家配置、记录或新版 DLL");
        using var manifest=JsonDocument.Parse(zip.GetEntry("HuntHelperCN.json")!.Open());
        var root=manifest.RootElement;
        var version = System.Reflection.AssemblyName.GetAssemblyName("build/HuntHelperCN.dll").Version!;
        Check(root.GetProperty("InternalName").GetString()=="HuntHelperCN" && root.GetProperty("DalamudApiLevel").GetInt32()==15 && root.GetProperty("AssemblyVersion").GetString()==version.ToString() && version > new Version(1,0,0,44),"迁移包保留旧标识，版本高于旧版并匹配 API 15");
        using var buf=new MemoryStream();
        zip.GetEntry("HuntHelperCN.dll")!.Open().CopyTo(buf);
        Check(buf.ToArray().SequenceEqual(File.ReadAllBytes("build/HuntHelperCN.dll")), "压缩包使用本次编译结果");
    }
}
