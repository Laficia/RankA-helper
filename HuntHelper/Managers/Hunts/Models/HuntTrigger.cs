using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace HuntHelper.Managers.Hunts.Models;

public sealed record HuntTrigger(string Name, uint WorldId, string WorldName)
{
    [JsonIgnore]
    public string Label => $"{Name}@{WorldName}";

    internal static bool IsValidName(string name) => !string.IsNullOrWhiteSpace(name) &&
        !name.Any(c => char.IsControl(c) || c is '<' or '>' or '@' or '＠' or '【' or '】' or '/' ||
            char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);
}

public partial class HuntTrainMob
{
    // Keep the first player in the original fields so old local records need no migration.
    public string TriggerName { get; set; } = "";
    public uint TriggerWorldID { get; set; }
    public string TriggerWorldName { get; set; } = "";
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    private HuntTrigger[]? AdditionalTriggers { get; set; }

    public bool ShouldSerializeTriggerName() => !string.IsNullOrWhiteSpace(TriggerName);
    public bool ShouldSerializeTriggerWorldID() => TriggerWorldID != 0;
    public bool ShouldSerializeTriggerWorldName() => !string.IsNullOrWhiteSpace(TriggerWorldName);
    private bool HasTrigger => ShouldSerializeTriggerName() && ShouldSerializeTriggerWorldID() && ShouldSerializeTriggerWorldName();

    [JsonIgnore]
    public string TriggerLabel => !HasTrigger ? "" : AdditionalTriggers is not { Length: > 0 }
        ? $"{TriggerName}@{TriggerWorldName}"
        : string.Join("、", GetTriggers().Select(person => person.Label));

    internal IReadOnlyList<HuntTrigger> GetTriggers()
    {
        if (!HasTrigger) return Array.Empty<HuntTrigger>();
        var first = new HuntTrigger(TriggerName, TriggerWorldID, TriggerWorldName);
        return AdditionalTriggers is not { Length: > 0 } ? [first] : [first, .. AdditionalTriggers.Where(p => p != null)];
    }

    internal bool MatchesTriggers(IReadOnlyList<HuntTrigger> people)
    {
        if (!HasTrigger) return people.Count == 0;
        if (people.Count != 1 + (AdditionalTriggers?.Length ?? 0) ||
            people[0].Name != TriggerName || people[0].WorldId != TriggerWorldID || people[0].WorldName != TriggerWorldName) return false;
        for (var i = 1; i < people.Count; i++)
            if (people[i] != AdditionalTriggers![i - 1]) return false;
        return true;
    }

    internal void SetTriggers(IReadOnlyList<HuntTrigger> people)
    {
        var first = people.Count > 0 ? people[0] : null;
        TriggerName = first?.Name ?? "";
        TriggerWorldID = first?.WorldId ?? 0;
        TriggerWorldName = first?.WorldName ?? "";
        AdditionalTriggers = people.Count > 1 ? people.Skip(1).ToArray() : null;
    }

    internal void ClearTrigger() => SetTriggers([]);

    internal HuntTrainMob Clone()
    {
        var copy = (HuntTrainMob)MemberwiseClone();
        if (AdditionalTriggers != null)
            copy.AdditionalTriggers = (HuntTrigger[])AdditionalTriggers.Clone();
        return copy;
    }
}
