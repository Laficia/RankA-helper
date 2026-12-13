using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Gui;
using HuntHelper.Utilities;

internal static class ShoutTemplateChecks
{
    internal static void RenderPreview()
    {
        var settings = new HuntPointMacroSettings { S = "/sh 下一站【<服务器>】<名字><flag>，请等待开怪时间" };
        var ui = new HuntPointMacroUI(settings, () => { }, () => false, () => "", () => { })
            { NativePresentation = true };
        ui.Open("S");
        ui.NativeDispatch(new("shouts"));
        RosterPreviewRenderer.RenderWidget("obj/trigger-review/Shouts.png", 730, 650, () =>
        {
            ImGui.NewFrame();
            ui.Draw();
            ImGui.Render();
        });
    }

    internal static void Run()
    {
        var io = ImGui.GetIO();
        var previousSize = io.DisplaySize;
        io.DisplaySize = new(1400, 920);
        io.AddMouseButtonEvent(0, false);
        io.AddMousePosEvent(-99, -99);
        var settings = new HuntPointMacroSettings();
        var rift = HuntPointMacroSettings.DefaultRiftMacro;
        var fail = false;
        int saves = 0, sends = 0, copies = 0;
        var ui = new HuntPointMacroUI(settings,
            () => { if (fail) throw new IOException("Test write failure"); saves++; },
            () => false, () => "", () => { }, (_, _) => sends++, copy: _ => { copies++; return true; })
        {
            ReadRiftMacro = () => rift,
            WriteRiftMacro = value => { if (fail) throw new IOException("Test rift write failure"); rift = value; }
        };

        void Frame()
        {
            ImGui.NewFrame();
            if (!ui.NativePresentation)
            {
                ImGui.SetNextWindowPos(new Vector2(20, 20));
                ImGui.SetNextWindowSize(new Vector2(620, 710));
            }
            ui.ItemBounds.Clear();
            ui.Draw();
            ImGui.Render();
        }

        void Click(string id)
        {
            var (min, max) = ui.ItemBounds[id];
            var mid = (min + max) * .5f;
            io.AddMousePosEvent(mid.X, mid.Y);
            Frame();
            io.AddMouseButtonEvent(0, true); Frame();
            io.AddMouseButtonEvent(0, false); Frame(); Frame();
        }

        void Edit(string text, string id = "shout-text")
        {
            Click(id);
            io.AddKeyEvent(ImGuiKey.ModCtrl, true); io.AddKeyEvent(ImGuiKey.A, true); Frame();
            io.AddKeyEvent(ImGuiKey.A, false); io.AddKeyEvent(ImGuiKey.ModCtrl, false); Frame();
            foreach (var c in text) io.AddInputCharacter(c);
            Frame(); Frame();
        }

        void Toggle(bool open)
        {
            if (ui.NativePresentation)
            {
                var button = ui.NativeSnapshot().Toolbar.Single(t => t.Id == "shouts");
                Check(button.Label == "喊话模板" && button.Enabled && button.Selected != open, "native toolbar");
                ui.NativeDispatch(new("shouts"));
                Check(ui.NativeSnapshot().Toolbar.Single(t => t.Id == "shouts").Selected == open, "native selection");
            }
            else Click("shouts-button");
            Frame(); Frame(); Frame();
            var window = ImGuiP.FindWindowByName("###HHTShoutTemplates");
            Check(!window.IsNull && window.Active == open && (!open || !window.Collapsed), $"window open={open}");
            Check(ui.ItemBounds.ContainsKey("shout-group:0") == open, "picker visibility");
        }

        void Choose(string key)
        {
            var group = key switch { "unset" or "et" or "lt" or "countdown" => 1, "joint" or "thanks" => 2, _ => 0 };
            Click("shout-group:" + group);
            Check(ui.ItemBounds.ContainsKey("shout-choice:" + key), "group contains " + key);
            Click("shout-choice:" + key);
        }

        void AssertPreview(string rendered)
        {
            var (min, max) = ui.ItemBounds["shout-preview"];
            Check(max.Y > min.Y && Math.Abs(max.X - min.X - ImGui.CalcTextSize(rendered).X) < 1,
                $"preview of {rendered}");
        }

        try
        {
            foreach (var native in new[] { false, true })
            foreach (var rank in new[] { "A", "S" })
            {
                ui.NativePresentation = native;
                ui.Open(rank);
                Frame(); Frame();
                string Current() => rank == "A" ? settings.A : settings.S;
                string Other() => rank == "A" ? settings.S : settings.A;
                var original = Current();
                var other = Other();
                var key = rank.ToLowerInvariant();
                var fromOld = "/sh old " + rank + " <名字><flag>";
                if (rank == "A") settings.A = fromOld; else settings.S = fromOld;
                Check(!ui.NativeSnapshot().Rows.Any(r => r.Key is "text:a" or "text:s"), "custom editor excludes built-in presets");
                Toggle(true);
                AssertPreview(fromOld.Replace("<名字>", rank == "A" ? "女王蜂" : "虚无探索者"));
                var updated = "/sh new " + rank + " <名字><flag>";
                Edit(updated);
                Check(Current() == fromOld, "typing leaves saved preset untouched");
                Click("shout-save");
                Check(Current() == updated && Other() == other, $"correct {rank} default selection");
                Check(new HuntMacroLibrary(settings).Find(key)?.Text == updated, "point buttons use the saved template");
                Edit("快捷" + rank, "shout-name"); Click("shout-save");
                Check(new HuntMacroLibrary(settings).Find(key)?.Name == "快捷" + rank, "preserve shortcut name");
                Click("shout-pin");
                Check(!settings.Collection.Contains(key), "unpin built-in");
                Click("shout-pin");
                Check(settings.Collection.Contains(key), "restore built-in");
                Edit("/sh unsaved");
                Choose("joint");
                Choose(key);
                AssertPreview("/sh unsaved");
                Click("shout-undo");
                Check(Current() == updated, "undo preserves saved shout");
                var before = saves;
                Click("shout-reset");
                Check(Current() == updated && saves == before, "reset is a draft");
                Click("shout-save");
                Check(Current() == original && Other() == other, "reset restores only selected preset");
                Toggle(false);
            }
            Console.WriteLine("PASS Shout templates share original and native A and S buttons with shortcut names, drafts and pinning; reset requires Save");

            Toggle(true);
            Choose("current");
            const string current = "/sh 当前 <t> <pos> <targethpp>";
            Edit(current); Click("shout-save");
            Check(settings.CurrentCallTemplate == current, "game placeholders");
            Choose("unset");
            Edit("/sh 未定 <t>"); Click("shout-save");
            Check(settings.ReportTemplates["unset"] == "/sh 未定 <t>", "untimed report");
            foreach (var kind in new[] { "et", "lt", "countdown" })
            {
                Choose(kind);
                var before = saves;
                Edit("/sh missing time"); Click("shout-save");
                Check(saves == before && !settings.ReportTemplates.ContainsKey(kind), "reject missing time " + kind);
                Edit("/sh " + kind + " <时间>");
                AssertPreview("/sh " + kind + " 12:30");
                Click("shout-save");
                Check(settings.ReportTemplates[kind] == "/sh " + kind + " <时间>", "save report " + kind);
            }

            Choose("thanks");
            var beforeThanks = saves;
            Edit("/sh missing trigger"); Click("shout-save");
            Check(saves == beforeThanks && settings.TriggerThanksTemplate == HuntPointMacroSettings.DefaultTriggerThanksTemplate,
                "reject missing trigger");
            const string thanks = "/sh 多谢 <ID>@<服务器>";
            Edit(thanks);
            AssertPreview("/sh 多谢 甲@银泪湖、乙@水晶塔");
            Click("shout-save");
            Check(settings.TriggerThanksTemplate == thanks, "single thanks");
            Choose("joint");
            var count = saves;
            Edit("/sh missing names"); Click("shout-save");
            Check(saves == count && settings.JointThanksTemplate == HuntPointMacroSettings.DefaultJointThanksTemplate,
                "reject missing list");
            Edit("/sh 多谢<名单>");
            AssertPreview("/sh 多谢甲@银泪湖、乙@水晶塔");
            Click("shout-save");
            Check(settings.JointThanksTemplate == "/sh 多谢<名单>", "joint thanks");
            Console.WriteLine("PASS Shout picker preserves game commands and previews time and names; invalid placeholders cannot be saved");

            Choose("rift");
            const string customRift = "/sh 狭缝<记录服务器><flag>";
            Edit(customRift);
            fail = true; Click("shout-save");
            Check(rift == HuntPointMacroSettings.DefaultRiftMacro, "revert failed rift write");
            fail = false; Click("shout-save");
            Check(rift == customRift, "retry rift without retyping");
            Choose("s");
            const string retry = "/sh retry <名字><flag>";
            Edit(retry);
            fail = true; Click("shout-save");
            Check(settings.S == HuntPointMacroSettings.DefaultSTemplate, "revert failed preset write");
            fail = false; Click("shout-save");
            Check(settings.S == retry, "retry preset without retyping");
            Toggle(false);
            Check(sends == 0 && copies == 0, "template editing must not send or copy");
            Console.WriteLine("PASS Shout persistence failures roll back presets and rifts while keeping drafts for retry; no sends or copies");
        }
        finally
        {
            io.DisplaySize = previousSize;
            io.AddMousePosEvent(-99, -99);
        }
    }

    private static void Check(bool ok, string subject)
    {
        if (!ok) throw new InvalidOperationException("Shout templates: " + subject);
    }
}
