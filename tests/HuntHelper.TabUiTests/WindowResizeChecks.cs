using System.Numerics;
using Dalamud.Bindings.ImGui;
using HuntHelper.Gui;

internal static class WindowResizeChecks
{
    private static Vector2 _size = new(680, 350);
    private static Vector2 _position = new(8, 8);
    private static Vector2 _resetMin, _resetMax;
    private static float _scale = 1;
    private static bool _visible = true;
    private static bool _showSizeControls;
    private static bool _applyBounds;

    public static void Run()
    {
        Frame(); Frame();
        DragCorner(new Vector2(-200, -110));
        Require(_size.X < 620 && _size.Y < 300, $"Window cannot shrink below the old limits: {_size}");
        Console.WriteLine("PASS Native resize corner shrinks the train window below its old minimum");
        var smaller = _size;
        DragCorner(new Vector2(100, 60));
        Require(_size.X > smaller.X + 80 && _size.Y > smaller.Y + 40, "Corner cannot enlarge the window");
        Console.WriteLine("PASS Native resize corner enlarges both window dimensions");
        DragCorner(new Vector2(20, 30) - (_position + _size - new Vector2(4)));
        Require(Vector2.Distance(_size, new Vector2(280, 160)) < 3, $"Wrong compact minimum: {_size}");
        Console.WriteLine("PASS Compact minimum preserves usable width and height");

        var io = ImGui.GetIO();
        _showSizeControls = true;
        Frame(); Frame();
        var button = (_resetMin + _resetMax) / 2;
        io.AddMousePosEvent(button.X, button.Y); Frame();
        io.AddMouseButtonEvent(0, true); Frame();
        io.AddMouseButtonEvent(0, false); Frame(); Frame();
        Require(Vector2.Distance(_size, new Vector2(520, 300)) < 3, $"Default-size control failed: {_size}");
        Console.WriteLine("PASS Restoring size from a separate settings panel resizes the train window");
        _showSizeControls = false;

        _scale = 1.5f; Frame(); Frame();
        Require(_size.X >= 360 && _size.Y >= 240 && _size.X < 930 && _size.Y <= 376,
            $"Scaled size limits exceed the viewport or retain the old wide minimum: {_size}");
        Console.WriteLine("PASS Size limits adapt to UI scale and stay within the viewport");
        var original=ImGui.GetStyle().WindowMinSize;
        ImGui.GetStyle().WindowMinSize=new(420,180);
        DragCorner(new Vector2(-900,-900));Frame();
        Require(_size.X<420 && ImGui.GetStyle().WindowMinSize.X==420,$"Host minimum or UI scaling blocks compact width: {_size}");
        ImGui.GetStyle().WindowMinSize=original;
        Console.WriteLine("PASS Native window shrinks below 420 despite a host minimum and 150% UI scale");
        CheckFunctionWindowSize();
    }

    private static void CheckFunctionWindowSize()
    {
        var io = ImGui.GetIO();
        var originalDisplay = io.DisplaySize;
        var originalFontScale = io.FontGlobalScale;
        var settings = new HuntHelper.Utilities.HuntPointMacroSettings();
        var library = new HuntHelper.Utilities.HuntMacroLibrary(settings);
        var custom = library.Add();
        library.Unpin("a");
        library.Pin(custom.Id);
        var editor = new HuntPointMacroUI(settings, () => { }, () => false, () => "", () => { }) { OpenNativeUi = () => { } };
        float scale = 1;
        void Draw()
        {
            ImGui.NewFrame();
            scale = ImGui.GetFontSize() / 14f;
            editor.Draw();
            ImGui.Render();
        }
        try
        {
            io.DisplaySize = new(1000, 900);
            editor.Open(); Draw(); Draw();
            var window = ImGuiP.FindWindowByName(HuntPointMacroUI.WindowTitle);
            var wanted = Vector2.Max(new(300,330), new Vector2(355,428) * scale);
            Require(!window.Collapsed && Vector2.Distance(window.Size, wanted) <= 2, "Incorrect initial function window size");
            io.FontGlobalScale = originalFontScale * 20 / (14 * scale);
            ImGui.SetWindowSize(HuntPointMacroUI.WindowTitle, new(507, 612)); Draw(); Draw();
            Require(editor.ItemBounds.Keys.Single(k => k.StartsWith("tab:")) == "tab:" + custom.Id,
                "Only the user's custom macro belongs in the lower editor");
            Require(editor.ItemBounds["templates-button"].Min.Y == editor.ItemBounds["et-button"].Min.Y,
                "S templates must fit on the existing toolbar at the saved reference size");
            Require(editor.ItemBounds["save"].Max.Y <= window.Pos.Y + window.Size.Y &&
                editor.ItemBounds["text"].Max.Y - editor.ItemBounds["text"].Min.Y >= 3 * scale * 14,
                $"Viewport {window.Pos} + {window.Size}, editor {editor.ItemBounds["text"]}, save {editor.ItemBounds["save"]}, scale {scale}");
            ImGui.SetWindowSize(HuntPointMacroUI.WindowTitle, new(460, 520));
            ImGui.SetWindowCollapsed(HuntPointMacroUI.WindowTitle, true); Draw();
            Require(window.Collapsed, "Active window must still allow manual collapse");
            editor.ToggleWindow("A"); Draw();
            editor.Open(); Draw(); Draw();
            Require(!window.Collapsed && window.Size == new Vector2(460, 520), "Reopening should expand and keep the resized dimensions");
            io.DisplaySize = new(284, 250); Draw(); Draw();
            Require(window.Size.X <= io.DisplaySize.X && window.Size.Y <= io.DisplaySize.Y, "Function window exceeds a small viewport");
            Console.WriteLine("PASS Function window opens at the scaled reference size, retains resizing on reopen and fits small viewports");
        }
        finally
        {
            editor.ToggleWindow("A");
            io.FontGlobalScale = originalFontScale;
            io.DisplaySize = originalDisplay;
            Draw();
        }
    }

    private static void Frame()
    {
        ImGui.NewFrame();
        if (HuntTrainWindowLayout.Begin("TrainWindowResizeTest", ref _visible, _size, _position, _scale, _applyBounds))
        {
            _size = ImGui.GetWindowSize(); _position = ImGui.GetWindowPos();
        }
        _applyBounds = false;
        HuntTrainWindowLayout.End();
        if (_showSizeControls)
        {
            ImGui.SetNextWindowPos(new(430, 8));
            ImGui.SetNextWindowSize(new(440, 180));
            if (ImGui.Begin("TrainWindowResizeSettingsTest"))
            {
                _applyBounds = HuntTrainWindowLayout.DrawSizeControls(_scale, ref _size, ref _position);
                _resetMin = ImGui.GetItemRectMin();
                _resetMax = ImGui.GetItemRectMax();
                Require(ImGui.GetWindowSize() == new Vector2(440, 180), "Settings must keep its own dimensions");
            }
            ImGui.End();
        }
        ImGui.Render();
    }

    private static void DragCorner(Vector2 delta)
    {
        var io = ImGui.GetIO();
        var corner = _position + _size - new Vector2(4);
        io.AddMousePosEvent(corner.X, corner.Y); Frame();
        io.AddMouseButtonEvent(0, true); Frame();
        io.AddMousePosEvent(corner.X + delta.X, corner.Y + delta.Y); Frame();
        io.AddMouseButtonEvent(0, false); Frame();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
