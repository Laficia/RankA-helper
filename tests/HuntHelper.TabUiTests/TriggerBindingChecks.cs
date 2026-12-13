using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Gui;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;

internal static partial class TriggerBindingChecks
{
    internal static void RenderTriggerRoster()
    {
        var catalog = HuntFinderWorldCatalog.ForTriggerThanks(WorldPickerChecks.Worlds.Worlds, true);
        var first = catalog.Worlds[0];
        var mob = new HuntTrainMob { WorldID = first.WorldID, WorldName = first.WorldName,
            Name = "南迪", MapName = "拉诺西亚高地" };
        mob.SetTriggers(new[] { "银河", "月色", "小星辰" }
            .Select((n, i) => new HuntTrigger(n, catalog.Worlds[i].WorldID, catalog.Worlds[i].WorldName)).ToArray());
        var ui = new HuntPointMacroUI(new(), () => {}, () => false, () => "", () => {}, selectedSMob: () => mob)
            { ThanksWorlds = () => catalog, SaveTrigger = (_, _) => false };
        ui.OpenTriggerEditor(mob);
        RosterPreviewRenderer.RenderWidget("obj/trigger-review/TriggerRoster.png", 650, 336, () =>
        {
            ImGui.NewFrame();
            ui.Draw();
            ImGui.Render();
        });
    }

    internal static void Run()
    {
        var catalog = HuntFinderWorldCatalog.ForTriggerThanks(WorldPickerChecks.Worlds.Worlds, true);
        var source = catalog.Worlds[0];
        var other = catalog.Worlds[1];
        HuntTrainMob Create(uint instance) => new()
        {
            WorldID = source.WorldID, WorldName = source.WorldName, Name = "测试怪物", MapName = "测试地图", Instance = instance
        };
        var first = Create(1);
        var second = Create(2);
        var selected = first;
        var settings = new HuntPointMacroSettings();
        var sent = new List<string>();
        bool busy = false;
        bool persist = true;
        int saved = 0;
        Func<bool>? pending = null;
        var editor = new HuntPointMacroUI(settings, () => { }, () => busy, () => "", () => {},
            selectedSMob: () => selected, currentWorld: () => other.WorldID);
        editor.ThanksWorlds = () => catalog;
        editor.SaveTrigger = (mob, people) =>
        {
            if (!persist) return false;
            saved++;
            mob.SetTriggers(people);
            return true;
        };
        editor.SendBoundThanks = (line, guard) =>
        {
            Check(guard(), "valid selection on enqueue");
            pending = guard;
            sent.Add(line);
            return "queued";
        };

        var io = ImGui.GetIO();
        io.DisplaySize = new(900, 760);
        io.AddMouseButtonEvent(0, false);
        io.AddMousePosEvent(-100, -100);
        void Frame()
        {
            ImGui.NewFrame();
            editor.Draw();
            ImGui.Render();
        }
        void Press(string key)
        {
            var bounds = editor.ItemBounds[key];
            var pt = Vector2.Lerp(bounds.Min, bounds.Max, .5f);
            io.AddMousePosEvent(pt.X, pt.Y); Frame();
            io.AddMouseButtonEvent(0, true); Frame();
        }
        void Release() { io.AddMouseButtonEvent(0, false); Frame(); Frame(); }
        void Click(string key) { Press(key); Release(); }
        void Name(string text, int index = 0)
        {
            Click("trigger-name:" + index);
            io.AddKeyEvent(ImGuiKey.ModCtrl, true); io.AddKeyEvent(ImGuiKey.A, true); Frame();
            io.AddKeyEvent(ImGuiKey.A, false); io.AddKeyEvent(ImGuiKey.ModCtrl, false); Frame();
            foreach (var c in text) io.AddInputCharacter(c);
            Frame(); Frame();
        }
        // The right-click editor works before the function window has ever opened.
        editor.OpenTriggerEditor(first); Frame(); Frame(); Frame();
        Name("Bad@ID"); Click("trigger-save"); Check(saved == 0, "unsafe ID");
        Name("Person"); persist = false; Click("trigger-save"); Check(saved == 0, "retry after failure");
        persist = true; Click("trigger-save");
        Check(saved == 1 && first.TriggerName == "Person" && first.TriggerWorldID == source.WorldID &&
              first.TriggerWorldName == source.WorldName && sent.Count == 0, "defaults to record world, saves without sending");
        editor.OpenTriggerEditor(first); Frame(); Frame(); Name("Wrong");
        selected = second; Frame(); Frame();
        Check(!ImGuiP.FindWindowByName("###HHSTriggerThanks").Active && first.TriggerName == "Person" && saved == 1, "stale form");
        editor.OpenTriggerEditor(second); Frame(); Frame(); Name("Other"); Click("trigger-world:0");
        var groupOrder = catalog.DataCenters.Select(group => catalog.VisibleWorlds(group)[0])
            .Select(row => editor.ItemBounds["thanks-world:" + row.WorldID].Min.Y).ToArray();
        Check(groupOrder.Length == 4 && groupOrder.SequenceEqual(groupOrder.OrderBy(y => y)) &&
            editor.ItemBounds.Keys.Count(k => k.StartsWith("thanks-world:")) == 28, "all home worlds grouped by data center");
        Click("thanks-world:" + other.WorldID); Click("trigger-save");
        Check(saved == 2 && second.TriggerName == "Other" && second.TriggerWorldID == other.WorldID &&
              first.TriggerName == "Person", "different player world and instance");
        Console.WriteLine("PASS S trigger editor saves only its own record, defaults to the hunt world and closes stale drafts");

        editor.OpenTriggerEditor(second); Frame(); Frame(); Click("trigger-clear");
        Check(saved == 2 && second.TriggerName == "Other", "clear is staged until save");
        Click("trigger-save");
        Check(saved == 3 && second.TriggerName.Length == 0 && second.TriggerWorldID == 0 &&
              second.TriggerWorldName.Length == 0 && first.TriggerName == "Person", "clear only selected");
        settings.TriggerThanksTemplate = "/p 谢谢<ID>@<服务器>";
        foreach (var native in new[] { false, true })
        {
            var reads = 0;
            var previous = sent.Count;
            var count = saved;
            var station = selected = Create(1);
            (string Name, uint WorldId, string WorldName)? target = ("Visitor", other.WorldID, other.WorldName);
            editor.TargetPlayer = () => { reads++; return target; };
            editor.NativePresentation = native;
            editor.Open("S");
            editor.ToggleWindow("S");
            editor.ItemBounds.Clear();
            editor.OpenTriggerEditor(station); Frame(); Frame(); Frame();
            Check(editor.ItemBounds.ContainsKey("trigger-target:0") && editor.ItemBounds.ContainsKey("trigger-save") &&
                !editor.ItemBounds.ContainsKey("thanks-edit") && !editor.ItemBounds.ContainsKey("thanks-send") &&
                !editor.ItemBounds.ContainsKey("trigger-save-thanks"), "record editor contains no chat or template controls");
            target = ("Next", source.WorldID, source.WorldName);
            Check(reads == 1 && station.TriggerName == "" && sent.Count == previous, "target only prefills an empty draft");
            Click("trigger-name:0");
            io.AddKeyEvent(ImGuiKey.Enter, true); Frame(); io.AddKeyEvent(ImGuiKey.Enter, false); Frame(); Frame();
            Check(reads == 1 && station.TriggerName == "Visitor" && station.TriggerWorldID == other.WorldID &&
                station.TriggerWorldName == other.WorldName && sent.Count == previous, "enter saves the initial target without a shout");

            editor.Open("S"); Frame(); Frame();
            if (native)
            {
                var snapshot = editor.NativeSnapshot();
                Check(snapshot.Toolbar.All(b => b.Id != "thanks") && snapshot.Rows.All(r => !r.Key.StartsWith("trigger-")),
                    "no obsolete editor or manual thanks in native functions");
            }
            else Check(!editor.ItemBounds.ContainsKey("thanks-button") && !editor.ItemBounds.ContainsKey("trigger-edit")
                && !editor.ItemBounds.ContainsKey("trigger-send"), "no obsolete editor or manual thanks in compact functions");
            editor.ToggleWindow("S"); Frame();
            void OpenSelected() { editor.OpenTriggerEditor(selected); Frame(); Frame(); Frame(); }
            OpenSelected();
            Check(reads == 1, "opening a saved recipient never samples the target");
            Click("trigger-target:0");
            target = null;
            Click("trigger-target:0");
            target = ("Wrong", source.WorldID, other.WorldName);
            Click("trigger-target:0");
            target = ("Bad@ID", other.WorldID, other.WorldName);
            Click("trigger-target:0");
            Check(reads == 5 && station.TriggerName == "Visitor" && sent.Count == previous, "no implicit commits");
            persist = false; Frame(); Click("trigger-save"); persist = true;
            Check(station.TriggerName == "Visitor" && sent.Count == previous, "failed save never sends the old recipient");
            busy = true; Frame(); Click("trigger-save"); busy = false; Frame(); Frame();
            Check(station.TriggerName == "Next" && station.TriggerWorldID == source.WorldID && saved == count + 2 &&
                reads == 5 && sent.Count == previous, "save remains independent of the chat queue, invalid targets preserve draft");
            var line = $"/p 谢谢Next@{source.WorldName}";
            Check(editor.LeaderThanksState(station) == (true, line), "leader sees the saved recipient without sending");
            editor.ThankLeader(station, () => ReferenceEquals(station, selected));
            Check(sent.Count == previous + 1 && sent[^1] == line && pending!(), "explicit thanks uses the saved recipient");
            selected = Create(1);
            Check(!pending!(), "a replaced station cancels queued thanks");
            Frame(); OpenSelected(); Name("Manual");
            Press("trigger-save"); selected = station; Frame(); Release();
            Check(saved == count + 2 && sent.Count == previous + 1 && station.TriggerName == "Next", "stale click cannot submit");
            Console.WriteLine($"PASS {(native ? "Native" : "Compact")} right-click target capture preserves drafts, Enter and save never send");

            var sentBefore = sent.Count;
            var savesBefore = saved;
            var savedFirst = new HuntTrigger("Next", source.WorldID, source.WorldName);
            var visitor = new HuntTrigger("Next", other.WorldID, other.WorldName);
            OpenSelected(); Click("trigger-add"); Frame();
            Check(!editor.ItemBounds.ContainsKey("trigger-members") &&
                editor.ItemBounds["trigger-name:0"].Max.Y < editor.ItemBounds["trigger-name:1"].Min.Y,
                "both names visible without a roster dropdown");
            foreach (var i in new[] { 0, 1 })
            {
                var fields = new[] { "trigger-name:", "trigger-world:", "trigger-target:", "trigger-remove:" }
                    .Select(k => editor.ItemBounds[k + i]).ToArray();
                Check(fields.All(b => Math.Abs(b.Min.Y - fields[0].Min.Y) <= 1) &&
                    fields.Zip(fields.Skip(1)).All(p => p.First.Max.X < p.Second.Min.X), "independent inline trigger controls");
            }
            Name("next", 1); Click("trigger-save");
            Check(saved == savesBefore && station.MatchesTriggers([savedFirst]), "reject duplicate player on one home world");
            target = (visitor.Name, visitor.WorldId, visitor.WorldName);
            Click("trigger-target:1");
            Name("Updated");
            Check(saved == savesBefore && station.MatchesTriggers([savedFirst]), "member edits stay in the draft");
            var replacement = savedFirst with { Name = "Updated" };
            Click("trigger-save"); Frame();
            Check(saved == savesBefore + 1 && sent.Count == sentBefore && station.MatchesTriggers([replacement, visitor]),
                "member changes save in one batch with independent worlds");
            var roster = $"{replacement.Label}、{visitor.Label}";
            Check(editor.LeaderThanksState(station) == (true, $"/p 谢谢{roster}"), "leader uses custom wording for the roster");
            settings.TriggerThanksTemplate = HuntTriggerThanks.DefaultTemplate;
            Check(editor.LeaderThanksState(station) == (true, $"/sh 感谢本S的触发【{roster}】"),
                "multiple players never imply a joint trigger");
            settings.TriggerThanksTemplate = "/p 谢谢<ID>@<服务器>";
            station.Dead = true;
            editor.ThankLeader(station, () => true); Frame(); Frame(); Frame();
            Check(ImGuiP.FindWindowByName("###HHSThanksChoices").Active && sent.Count == sentBefore,
                "multi-player leader button opens options without sending on a dead station");
            editor.OpenTriggerEditor(station); Frame(); Frame();
            Check(!ImGuiP.FindWindowByName("###HHSThanksChoices").Active, "editor closes previous choices");
            Click("trigger-remove:1"); Click("trigger-cancel");
            Check(saved == savesBefore + 1 && station.MatchesTriggers([replacement, visitor]), "cancel discards removal");
            OpenSelected(); Click("trigger-clear"); Click("trigger-cancel");
            Check(saved == savesBefore + 1 && station.MatchesTriggers([replacement, visitor]), "cancel discards clearing");
            OpenSelected(); Click("trigger-remove:0"); Click("trigger-save"); Frame();
            Check(saved == savesBefore + 2 && station.MatchesTriggers([visitor]) && sent.Count == sentBefore,
                "removing the first player promotes the next with their home world");
            OpenSelected(); Click("trigger-clear"); Click("trigger-save"); Frame();
            Check(saved == savesBefore + 3 && station.MatchesTriggers([]) && sent.Count == sentBefore, "explicit save clears all");
            Console.WriteLine($"PASS {(native ? "Native" : "Compact")} multi-player trigger edits save together, validate home worlds and only open shout choices");
        }
        selected = Create(2);
        var group = Enumerable.Range(1, 6).Select(i => new HuntTrigger("Player" + i, source.WorldID, source.WorldName)).ToArray();
        selected.SetTriggers(group);
        editor.OpenTriggerEditor(selected); Frame(); Frame(); Frame();
        Click("trigger-add"); Frame(); Frame(); Frame();
        var view = ImGuiP.FindWindowByName("###HHSTriggerThanks");
        var last = editor.ItemBounds["trigger-name:6"];
        Check(last.Min.Y > view.Pos.Y && last.Max.Y < editor.ItemBounds["trigger-save"].Min.Y &&
            last.Max.Y < view.Pos.Y + view.Size.Y, "new row scrolls into view above the save button");
        Name("Player7", 6); Click("trigger-save"); Frame();
        Check(selected.GetTriggers().Count == 7 && selected.GetTriggers()[6].Name == "Player7",
            "seventh player can be edited and committed");
        selected.SetTriggers([group[0]]);
        editor.OpenTriggerEditor(selected); Frame(); Frame(); Frame();
        Click("trigger-remove:0");
        Check(selected.MatchesTriggers([group[0]]), "last removal remains a draft");
        Click("trigger-save");
        Check(selected.MatchesTriggers([]), "last row can be removed, then saved");
        Console.WriteLine("PASS Flat trigger roster scrolls to the new row and permits staged removal of the last player");
        CheckLeaderThanks(catalog, false);
        CheckLeaderThanks(catalog, true);
        TriggerChoicesTests();
    }

    private static void CheckLeaderThanks(HuntFinderWorldCatalog catalog, bool native)
    {
        var hunt = catalog.Worlds[0];
        var home = catalog.Worlds[1];
        HuntTrainMob Station(string name) => new()
        {
            Name = "S", WorldID = hunt.WorldID, WorldName = hunt.WorldName, TriggerName = name,
            TriggerWorldID = home.WorldID, TriggerWorldName = home.WorldName
        };
        var first = Station("First");
        var selected = Station("Selected");
        var settings = new HuntPointMacroSettings { TriggerThanksTemplate = "/p 谢谢<ID>@<服务器>" };
        var expected = $"/p 谢谢First@{home.WorldName}";
        var queued = new List<string>();
        var reads = 0;
        var selectedReads = 0;
        bool busy = false;
        Func<bool>? pending = null;
        var ui = new HuntPointMacroUI(settings, () => {}, () => busy, () => "", () => {},
            selectedSMob: () => { selectedReads++; return selected; }, currentWorld: () => hunt.WorldID)
        {
            NativePresentation = native,
            SaveTrigger = (_, _) => throw new Exception("leader must not save an edit"),
            ThanksWorlds = () => { reads++; return catalog; },
            SendBoundThanks = (line, guard) =>
            {
                Check(guard(), "valid leader on enqueue");
                pending = guard; queued.Add(line);
                return "queued";
            }
        };
        var current = first;
        bool StillFirst() => ReferenceEquals(current, first);

        for (int i = 0; i < 100; i++)
            Check(ui.LeaderThanksState(first) == (true, expected), "cached leader preview");
        Check(reads == 1 && selectedReads == 0, "no catalogue reload or selection lookups");
        busy = true;
        Check(!ui.LeaderThanksState(first).CanThank, "busy leader");
        ui.ThankLeader(first, StillFirst); busy = false;
        Check(queued.Count == 0, "busy click ignored");
        Check(ui.ThankLeader(first, StillFirst) == "queued" && pending!() && queued.Single() == expected &&
              !ui.NativeSnapshot().Visible && selectedReads == 0, "thank current while function window closed");
        first.Dead = true;
        Check(pending!() && ui.LeaderThanksState(first) == (true, expected), "death alone keeps the current station active");
        current = Station("First");
        Check(!pending!(), "re-imported identical station rejected");
        ui.ThankLeader(first, StillFirst);
        Check(queued.Count == 1, "outdated station cannot start a send");

        current = first;
        ui.Open("S");
        if (native) _ = ui.NativeSnapshot();
        ui.ThankLeader(first, StillFirst);
        Check(queued.Count == 2 && queued[^1] == expected && pending!(), "thank the dead station before advancing even when another row is selected");
        current = selected;
        Check(!pending!(), "manual advancement cancels queued thanks");
        current = first;
        first.Dead = false;
        first.TriggerWorldName = hunt.WorldName;
        Check(!pending!() && !ui.LeaderThanksState(first).CanThank &&
              ui.LeaderThanksState(first).Preview.Contains("服务器信息有变"), "recipient world mismatch");
        first.TriggerWorldName = home.WorldName;
        ui.ThankLeader(first, StillFirst);
        first.TriggerName = "Changed";
        Check(!pending!() && ui.LeaderThanksState(first).Preview == $"/p 谢谢Changed@{home.WorldName}", "name edited while queued");
        ui.ThankLeader(first, StillFirst);
        settings.TriggerThanksTemplate = "/sh <ID>@<服务器>";
        Check(!pending!(), "template changed during queue");
        first.TriggerName = "";
        Check(!ui.LeaderThanksState(first).CanThank && ui.LeaderThanksState(first).Preview.Contains("尚未填写"), "empty recipient");
        first.TriggerName = "New";
        ui.ThankLeader(first, StillFirst);
        ui.ToggleWindow("S");
        Check(pending!() && queued[^1] == $"/sh New@{home.WorldName}", "closing functions does not cancel leader send");
        var count = queued.Count;
        busy = true;
        ui.ThankLeader(first, StillFirst);
        Check(queued.Count == count, "pending station submission cannot be duplicated");
        busy = false;
        ui.ThankLeader(first, StillFirst);
        Check(queued.Count == count + 1 && queued[^1] == queued[^2] &&
              ui.LeaderThanksState(first) == (true, queued[^1]), "repeat current-station thanks after submission");
        selected = first;
        first.TriggerName = "Newer";
        ui.OpenTriggerEditor(first);
        Check(!ui.LeaderThanksState(first).CanThank, "open editor blocks unsaved same-station thanks");
        Console.WriteLine($"PASS {(native ? "Native" : "Compact")} leader thanks uses a cached independent preview, live send guard and repeat submissions");
    }

    private static void Check(bool value, string name)
    {
        if (!value) throw new Exception("Trigger binding: " + name);
    }
}
