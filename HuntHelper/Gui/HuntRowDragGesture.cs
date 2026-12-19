using Dalamud.Bindings.ImGui;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace HuntHelper.Gui;

/// <summary>Name-cell drag with the same blue feedback as server/version tabs.</summary>
internal sealed class HuntRowDragGesture<T> where T : class
{
    private T? _pressed;
    private double _pressedAt;
    private bool _moved;
    private bool _cancelled;
    private string? _scope;
    private List<T> _rows = new();
    private readonly List<(T Row, Vector2 Min, Vector2 Max)> _bounds = new();
    internal bool Dragging => _pressed != null && ImGui.GetTime() - _pressedAt >= .35;
    internal bool IsDragging(T row) => ReferenceEquals(_pressed, row) && Dragging;

    public void Begin(string scope, IReadOnlyList<T> rows)
    {
        // A scan, deletion, restore or tab change must never retarget an ongoing drag.
        if (_scope != scope || !_rows.SequenceEqual(rows))
        {
            Cancel();
            _scope = scope;
            _rows = rows.ToList();
        }
        if (ImGui.IsKeyPressed(ImGuiKey.Escape)) Cancel();
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && !ImGui.IsMouseReleased(ImGuiMouseButton.Left))
        { _pressed = null; _cancelled = false; }
        if (_pressed != null) _moved |= ImGui.IsMouseDragging(ImGuiMouseButton.Left);
        _bounds.Clear();
    }

    public bool Selectable(T row, string label, bool selected, float? rowTop = null, float rowHeight = 0, Vector2 size = default)
    {
        var clicked = ImGui.Selectable(label, selected || (ReferenceEquals(_pressed, row) && Dragging), ImGuiSelectableFlags.None, size);
        if (!_cancelled && ImGui.IsItemClicked(ImGuiMouseButton.Left))
        { _pressed = row; _pressedAt = ImGui.GetTime(); _moved = false; }
        if (ImGui.IsItemVisible())
        {
            var min = ImGui.GetItemRectMin();
            var max = ImGui.GetItemRectMax();
            if (rowTop.HasValue) { min.Y = rowTop.Value; max.Y = min.Y + rowHeight; }
            _bounds.Add((row, min, max));
        }
        return clicked && !Dragging && !_cancelled && (_pressed == null || !_moved);
    }

    public List<T>? Finish(float scale, System.Func<T, T, bool>? canDropOn = null)
    {
        if (FinishDrop(scale, canDropOn) is not {} drop) return null;
        var order = _rows.ToList();
        order.Remove(drop.Source);
        order.Insert(order.IndexOf(drop.Target) + (drop.After ? 1 : 0), drop.Source);
        return order.SequenceEqual(_rows) ? null : order;
    }

    public (T Source, T Target, bool After)? FinishDrop(float scale, System.Func<T, T, bool>? canDropOn = null, int dragColumn = 0)
    {
        // Hit testing and draw commands must use the name column's clip rectangle,
        // rather than the last action/death column rendered by the caller.
        ImGui.TableSetColumnIndex(dragColumn);
        (T Source, T Target, bool After)? result = null;
        if (Dragging && _pressed is { } source && ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem))
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNs);
            var draw = ImGui.GetWindowDrawList();
            var clipMin = draw.GetClipRectMin();
            var clipMax = draw.GetClipRectMax();
            var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
            var mouse = ImGui.GetMousePos();
            foreach (var target in _bounds)
            {
                if (!_moved || ReferenceEquals(source, target.Row) || canDropOn?.Invoke(source, target.Row) == false || mouse.Y < clipMin.Y || mouse.Y >= clipMax.Y ||
                    !ImGui.IsMouseHoveringRect(target.Min, new(right, target.Max.Y), false)) continue;
                var after = mouse.Y >= (target.Min.Y + target.Max.Y) / 2;
                var cue = TrainTheme.DragColor(.65f);
                var y = after ? target.Max.Y : target.Min.Y;
                draw.PushClipRect(clipMin, new(right, clipMax.Y));
                draw.AddLine(new(target.Min.X, y), new(right, y), cue, 2 * scale);
                draw.PopClipRect();
                if (ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                    result = (source, target.Row, after);
                break;
            }
            // Scroll the table while holding a record near its top/bottom edge.
            if (_moved && ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                var mouseY = ImGui.GetMousePos().Y;
                var top = ImGui.GetWindowPos().Y + 48 * scale;
                var bottom = ImGui.GetWindowPos().Y + ImGui.GetWindowSize().Y - 24 * scale;
                if (mouseY < top) ImGui.SetScrollY(ImGui.GetScrollY() - 360 * scale * ImGui.GetIO().DeltaTime);
                else if (mouseY > bottom) ImGui.SetScrollY(ImGui.GetScrollY() + 360 * scale * ImGui.GetIO().DeltaTime);
            }
        }
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) { _pressed = null; _cancelled = false; }
        return result;
    }

    public void Cancel() { _cancelled |= _pressed != null; _pressed = null; }
}
