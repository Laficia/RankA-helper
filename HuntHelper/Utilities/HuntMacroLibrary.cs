using System;
using System.Collections.Generic;
using System.Linq;

namespace HuntHelper.Utilities;

public sealed record HuntMacroEntry(string Id, string Name, string Text, string Tab, bool BuiltIn,
    bool CopyOnly = false, string? STrainTemplateId = null)
{
    internal string SendRank(string fallbackRank) =>
        STrainTemplateId != null && !CopyOnly ? "S" : fallbackRank;

    internal bool NeedsTime => STrainTemplateId is "time-et" or "time-lt" &&
        Text.Contains("【时间】", StringComparison.Ordinal);

    // 1.0.0.58 copies used the relative server token in this field. Expand the original
    // field with the record's actual server at send time, preserving the player's saved text.
    internal string SendText => STrainTemplateId is { } id ? HuntSTrainTemplate.NormalizeWorldField(id, Text) : Text;
}

/// <summary>A/S retain their existing fields. Custom pages and collection reference stable IDs.</summary>
public sealed class HuntMacroLibrary(HuntPointMacroSettings settings)
{
    public IReadOnlyList<HuntMacroEntry> Entries
    {
        get
        {
            var entries = new HuntMacroEntry[2 + settings.Custom.Count];
            entries[0] = AEntry();
            entries[1] = SEntry();
            for (var i = 0; i < settings.Custom.Count; i++)
                entries[2 + i] = CustomEntry(settings.Custom[i]);
            return entries;
        }
    }
    public IReadOnlyList<string> Collection => settings.Collection;
    internal IReadOnlyList<HuntSTrainTemplate> STrainTemplates =>
        settings.STrainTemplateOrder == null && settings.STrainTemplateOverrides.Count == 0
            ? HuntSTrainTemplates.All
            : VisibleTemplateIds().Select(GetSTrainTemplate).ToArray();

    private IEnumerable<string> VisibleTemplateIds()
    {
        var defaults = HuntSTrainTemplates.All.Select(t => t.Id);
        return settings.STrainTemplateOrder is { } order ? order.Intersect(defaults, StringComparer.Ordinal) : defaults;
    }
    public HuntMacroEntry? Find(string id)
    {
        if (id == "a") return AEntry();
        if (id == "s") return SEntry();
        foreach (var macro in settings.Custom)
            if (macro.Id == id) return CustomEntry(macro);
        return null;
    }

    private HuntMacroEntry AEntry() => new("a", settings.AName, settings.A, "A预设", true);
    private HuntMacroEntry SEntry() => new("s", settings.SName, settings.S, "S预设", true);

    private static HuntMacroEntry CustomEntry(HuntCustomMacro macro) =>
        new(macro.Id, macro.Name, macro.Text, macro.Name, false, macro.CopyOnly, macro.STrainTemplateId);

    public bool Repair()
    {
        var changed = false;
        if (settings.STrainTemplateOverrides == null) { settings.STrainTemplateOverrides = new(); changed = true; }
        if (settings.Custom == null) { settings.Custom = new(); changed = true; }
        if (settings.Collection == null) { settings.Collection = new() { "a", "s" }; changed = true; }
        if (settings.A == null) { settings.A = ""; changed = true; }
        if (settings.S == null) { settings.S = ""; changed = true; }
        if (string.IsNullOrWhiteSpace(settings.AName)) { settings.AName = "A 报点"; changed = true; }
        if (string.IsNullOrWhiteSpace(settings.SName)) { settings.SName = "S 报点"; changed = true; }
        var ids = new HashSet<string> { "a", "s" };
        foreach (var macro in settings.Custom.ToArray())
        {
            if (macro == null) { settings.Custom.Remove(macro!); changed = true; continue; }
            if (string.IsNullOrWhiteSpace(macro.Id) || !ids.Add(macro.Id))
            { macro.Id = Guid.NewGuid().ToString("N"); ids.Add(macro.Id); changed = true; }
            if (string.IsNullOrWhiteSpace(macro.Name)) { macro.Name = "自定义宏"; changed = true; }
            if (macro.Text == null) { macro.Text = ""; changed = true; }
        }
        var pinned = settings.Collection.Where(id => id != null && ids.Contains(id)).Distinct().ToList();
        if (!pinned.SequenceEqual(settings.Collection)) { settings.Collection = pinned; changed = true; }
        return changed;
    }

    public HuntMacroEntry Add()
    {
        var number = 1;
        while (Entries.Any(m => m.Name == $"自定义 {number}")) number++;
        return AddCustom(new HuntCustomMacro { Name = $"自定义 {number}" });
    }

    internal HuntSTrainTemplate GetSTrainTemplate(string id)
    {
        var original = HuntSTrainTemplates.All.First(template => template.Id == id);
        if (!settings.STrainTemplateOverrides.TryGetValue(id, out var edit) || edit == null) return original;
        return original with { Name = edit.Name ?? original.Name, Text = edit.Text ?? original.Text };
    }

    internal bool IsSTrainTemplateCustomized(string id) =>
        settings.STrainTemplateOverrides.GetValueOrDefault(id) is { Name: not null } or { Text: not null };

    internal string GetSTrainTemplateLabel(string id) =>
        settings.STrainTemplateOverrides.GetValueOrDefault(id)?.RowLabel ?? string.Empty;

    internal bool TryPersistSTrainTemplateLabel(string id, string label, Action save)
    {
        if (!VisibleTemplateIds().Contains(id)) return false;
        var previous = settings.STrainTemplateOverrides.GetValueOrDefault(id);
        label = label.Trim();
        if (label == (previous?.RowLabel ?? string.Empty)) return true;
        var edit = new HuntSTrainTemplateOverride(previous?.Name, previous?.Text, label);
        SetSTrainTemplateOverride(id, edit);
        return PersistTemplateChange(id, previous, save);
    }

    internal bool TryDeleteSTrainTemplate(string id, Action save)
    {
        var order = VisibleTemplateIds().ToList();
        if (!order.Remove(id)) return false;
        var removedOverride = settings.STrainTemplateOverrides.Remove(id, out var previous);
        if (TryPersistTemplateOrder(order, save)) return true;
        if (removedOverride) settings.STrainTemplateOverrides[id] = previous!;
        return false;
    }

    internal bool TryMoveSTrainTemplate(string id, string targetId, bool after, Action save)
    {
        var order = VisibleTemplateIds().ToList();
        var from = order.IndexOf(id);
        var target = order.IndexOf(targetId);
        if (from < 0 || target < 0 || from == target) return false;
        var to = target + (after ? 1 : 0) - (from < target ? 1 : 0);
        if (from == to) return false;
        order.RemoveAt(from);
        order.Insert(to, id);
        return TryPersistTemplateOrder(order, save);
    }

    private bool TryPersistTemplateOrder(List<string> order, Action save)
    {
        var previous = settings.STrainTemplateOrder;
        settings.STrainTemplateOrder = order;
        try { save(); return true; }
        catch (Exception) { settings.STrainTemplateOrder = previous; return false; }
    }

    internal bool SaveSTrainTemplate(string id, string name, string text)
    {
        var original = HuntSTrainTemplates.All.FirstOrDefault(template => template.Id == id);
        if (original == null) return false;
        name = string.IsNullOrWhiteSpace(name) ? original.Name : name.Trim();
        // Store only changed fields, so later catalog updates still reach untouched fields.
        var edit = new HuntSTrainTemplateOverride(name == original.Name ? null : name,
            text == original.Text ? null : text, GetSTrainTemplateLabel(id));
        return SetSTrainTemplateOverride(id, edit);
    }

    private bool SetSTrainTemplateOverride(string id, HuntSTrainTemplateOverride edit)
    {
        if (edit.Name == null && edit.Text == null && string.IsNullOrEmpty(edit.Label))
            return settings.STrainTemplateOverrides.Remove(id);
        if (settings.STrainTemplateOverrides.GetValueOrDefault(id) == edit) return false;
        settings.STrainTemplateOverrides[id] = edit;
        return true;
    }

    internal bool ResetSTrainTemplate(string id) =>
        SetSTrainTemplateOverride(id, new(null, null, GetSTrainTemplateLabel(id)));

    internal bool TryPersistSTrainTemplate(string id, string name, string text, Action save)
    {
        var previous = settings.STrainTemplateOverrides.GetValueOrDefault(id);
        if (!SaveSTrainTemplate(id, name, text)) return true;
        return PersistTemplateChange(id, previous, save);
    }

    private bool PersistTemplateChange(string id, HuntSTrainTemplateOverride? previous, Action save)
    {
        try
        {
            save();
            return true;
        }
        catch (Exception)
        {
            if (previous != null) settings.STrainTemplateOverrides[id] = previous;
            else settings.STrainTemplateOverrides.Remove(id);
            return false;
        }
    }

    internal HuntMacroEntry AddTemplate(HuntSTrainTemplate template)
    {
        var current = GetSTrainTemplate(template.Id);
        return AddCustom(new HuntCustomMacro { Name = current.Name, Text = current.Text, CopyOnly = current.CopyOnly, STrainTemplateId = current.Id });
    }

    private HuntMacroEntry AddCustom(HuntCustomMacro item)
    {
        item.Id = Guid.NewGuid().ToString("N");
        settings.Custom.Add(item);
        return CustomEntry(item);
    }

    public bool Save(string id, string name, string text)
    {
        var entry = Find(id); if (entry == null) return false;
        name = string.IsNullOrWhiteSpace(name) ? entry.Name : name.Trim();
        if (entry.Name == name && entry.Text == text) return false;
        if (id == "a") { settings.AName = name; settings.A = text; }
        else if (id == "s") { settings.SName = name; settings.S = text; }
        else { var custom = settings.Custom.Single(m => m.Id == id); custom.Name = name; custom.Text = text; }
        return true;
    }

    public bool Pin(string id, string? target = null, bool after = true)
    {
        if (Find(id) == null || target == id || target != null && !settings.Collection.Contains(target)) return false;
        var order = settings.Collection.Where(m => m != id).ToList();
        var index = target == null ? order.Count : order.IndexOf(target) + (after ? 1 : 0);
        order.Insert(index, id);
        if (order.SequenceEqual(settings.Collection)) return false;
        settings.Collection = order;
        return true;
    }
    public bool Unpin(string id) => settings.Collection.Remove(id);
    public bool Delete(string id)
    {
        if (id is "a" or "s") return false;
        if (settings.Custom.RemoveAll(m => m.Id == id) == 0) return false;
        settings.Collection.RemoveAll(m => m == id);
        return true;
    }
}
