using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Gui;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;

internal static partial class TriggerBindingChecks
{
    private static void TriggerChoicesTests()
    {
        var catalog = HuntFinderWorldCatalog.ForTriggerThanks(WorldPickerChecks.Worlds.Worlds, true);
        var a = catalog.Worlds[0];
        var b = catalog.Worlds[1];
        var person = new HuntTrigger("Alice", a.WorldID, a.WorldName);
        var other = new HuntTrigger("Bob", b.WorldID, b.WorldName);
        var mob = new HuntTrainMob { Name = "Test", WorldID = a.WorldID, WorldName = a.WorldName };
        var sent = new List<string>();
        Func<bool>? last = null;
        var current = true;
        var busy = false;
        var ui = new HuntPointMacroUI(new(), () => {}, () => busy, () => "", () => {});
        ui.ThanksWorlds = () => catalog;
        ui.SendBoundThanks = (line, guard) =>
        {
            Check(guard(), "enqueue on right row");
            last = guard;
            sent.Add(line);
            return "queued";
        };
        var io = ImGui.GetIO();
        io.DisplaySize = new(900, 760);
        io.AddMouseButtonEvent(0, false);
        io.AddMousePosEvent(-100, -100);
        void Frame() { ImGui.NewFrame(); ui.Draw(); ImGui.Render(); }
        void Click(string name)
        {
            var (min, max) = ui.ItemBounds[name];
            var p = (min + max) * .5f;
            io.AddMousePosEvent(p.X, p.Y); Frame();
            io.AddMouseButtonEvent(0, true); Frame();
            io.AddMouseButtonEvent(0, false); Frame(); Frame(); Frame();
        }
        void Open() { ui.OpenThanksChoices(mob, () => current); Frame(); Frame(); Frame(); }
        mob.SetTriggers([person]);
        Open();
        Check(sent.Count == 0, "opening is not sending");
        Click("thanks-joint");
        Check(sent.Single() == $"/sh 感谢【{person.Label}】的共同触发", "joint wording available for one player");
        mob.SetTriggers([person, other]); Frame();
        Check(last!() == false, "old queued shout drops after names change");
        Open();
        Check(sent.Count == 1, "opening for multiple people does not shout");
        Click("thanks-standard");
        Check(sent.Count == 2 && sent.Last() == $"/sh 感谢本S的触发【{person.Label}、{other.Label}】", "standard includes everyone without inferring a joint trigger");
        Click("thanks-joint");
        Check(sent.Count == 3 && sent.Last() == $"/sh 感谢【{person.Label}、{other.Label}】的共同触发", "all names with own servers");
        busy = true;
        Click("thanks-joint");
        Check(sent.Count == 3, "busy queue blocks duplicate input");
        busy = false;
        Click("thanks-joint");
        Check(sent.Count == 4, "may thank again");
        current = false; Frame(); Frame();
        Check(!last!() && !ImGuiP.FindWindowByName("###HHSThanksChoices").Active, "stale selection closes");
        Console.WriteLine("PASS Row icon previews both thank-you shouts for the full roster, guards stale rows and permits repeat sends");
    }
}
