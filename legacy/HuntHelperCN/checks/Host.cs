using System.Numerics;
using Dalamud.Bindings.ImGui;
using Ui = Dalamud.Bindings.ImGui.ImGui;

namespace Dalamud.Interface.Utility { public static class ImGuiHelpers { public static float GlobalScale => 1; } }
namespace Dalamud.Plugin.Services { public class IClientState { public bool IsLoggedIn { get; set; } } }
namespace Dalamud.Plugin
{
    public interface IDalamudPlugin : IDisposable {}
    public class IDalamudPluginInterface
    {
        public IDalamudPluginInterface UiBuilder => this;
        public event Action? Draw, OpenMainUi, OpenConfigUi;
        public void Frame() => Draw?.Invoke();
        public void MainWindow() => OpenMainUi?.Invoke();
        public void Settings() => OpenConfigUi?.Invoke();
        public bool Released => Draw == null && OpenMainUi == null && OpenConfigUi == null;
    }
}

namespace HuntHelperCN.Migration
{
    // Delegate drawing to the CN ImGui binary. Do not use the system clipboard in tests.
    internal static class ImGui
    {
        internal static string Clipboard = "", Click = "";
        internal static bool Fail, Close;
        internal static List<string> Lines = new();
        internal static Dictionary<string,Vector2> Buttons = new();
        internal static int Draws;
        internal static Vector2 Window, Size;
        public static ImGuiViewportPtr GetMainViewport() => Ui.GetMainViewport();
        public static ImGuiStylePtr GetStyle() => Ui.GetStyle();
        public static Vector2 GetCursorScreenPos() => Ui.GetCursorScreenPos();
        public static Vector2 GetContentRegionAvail() => Ui.GetContentRegionAvail();
        public static Vector2 GetItemRectMax() => Ui.GetItemRectMax();
        public static Vector2 CalcTextSize(string text) => Ui.CalcTextSize(text);
        public static void SetNextWindowPos(Vector2 pos, ImGuiCond cond, Vector2 pivot) => Ui.SetNextWindowPos(pos,cond,pivot);
        public static void SetNextWindowSize(Vector2 size, ImGuiCond cond) => Ui.SetNextWindowSize(size,cond);
        public static void SetNextWindowSizeConstraints(Vector2 min, Vector2 max) => Ui.SetNextWindowSizeConstraints(min,max);
        public static bool Begin(string name, ref bool visible, ImGuiWindowFlags flags)
        {
            ++Draws;
            Lines.Clear(); Buttons.Clear();
            var result = Ui.Begin(name, ref visible, flags);
            Window=Ui.GetWindowPos(); Size=Ui.GetWindowSize();
            if (Close) { visible=false; Close=false; }
            return result;
        }
        public static void TextUnformatted(string s) { Lines.Add(s); Ui.TextUnformatted(s); }
        public static void TextWrapped(string s) { Lines.Add(s); Ui.TextWrapped(s); }
        public static void Separator() => Ui.Separator();
        public static void SameLine() => Ui.SameLine();
        public static void End() => Ui.End();
        public static bool Button(string name)
        {
            var result = Ui.Button(name);
            Buttons[name] = Ui.GetItemRectMax();
            if (Click != name) return result;
            Click = ""; return true;
        }
        public static void SetClipboardText(string s)
        {
            if (Fail) throw new InvalidOperationException();
            Clipboard = s;
        }
    }
}
