using System;
using System.Collections.Generic;
using System.Linq;

namespace HuntHelper.Gui.Native;

internal enum NativeFormKind { Label, Heading, Check, Number, Choice, Buttons, CheckList, Collection, Pages, Input, Multiline }
internal sealed record NativeFormChoice(string Id, string Label, bool Selected = false, string Tooltip = "", bool Enabled = true);
internal sealed record NativeFormRow(string Key, string Label, NativeFormKind Kind, string Value = "",
    bool Enabled = true, IReadOnlyList<NativeFormChoice>? Choices = null, int Min = 0, int Max = 100, string Tooltip = "", bool WrapLabel = false)
{
    internal bool ContentEquals(NativeFormRow? other) =>
        other != null &&
        Key == other.Key &&
        Label == other.Label &&
        Kind == other.Kind &&
        Value == other.Value &&
        Enabled == other.Enabled &&
        Min == other.Min &&
        Max == other.Max &&
        Tooltip == other.Tooltip &&
        WrapLabel == other.WrapLabel &&
        (ReferenceEquals(Choices, other.Choices) ||
            (Choices != null && other.Choices != null && Choices.SequenceEqual(other.Choices)));
}
internal sealed record NativeFormSnapshot(bool Visible, IReadOnlyList<NativeFormChoice> Toolbar,
    IReadOnlyList<NativeFormRow> Rows, string Status = "", NativeFormChoice? PrimaryAction = null, int FocusRequest = 0)
{
    internal static NativeFormSnapshot Hidden { get; } = new(false, Array.Empty<NativeFormChoice>(), Array.Empty<NativeFormRow>());

    internal bool ContentEquals(NativeFormSnapshot? other)
    {
        if (other == null) return false;
        if (Visible != other.Visible || Status != other.Status || PrimaryAction != other.PrimaryAction ||
            FocusRequest != other.FocusRequest || !Toolbar.SequenceEqual(other.Toolbar) || Rows.Count != other.Rows.Count)
            return false;
        for (int i = 0; i < Rows.Count; i++)
            if (!Rows[i].ContentEquals(other.Rows[i])) return false;
        return true;
    }
}
internal sealed record NativeFormRequest(string Key, string Value = "", string Target = "", bool After = true);
