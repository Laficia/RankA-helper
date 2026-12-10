using System;
using System.Collections.Generic;
using System.Linq;

namespace HuntHelper.Gui.Native;

// Immutable UI snapshots cross from the ImGui/model tick to the native framework tick.
// Native event handlers only enqueue commands; they never mutate train storage.
internal sealed record NativeTrainTab(uint Id, string Text, bool Selected);
internal sealed record NativeTrainRow(string Key, uint Territory, uint Instance, string Map, string Name,
    bool Missing, bool Dead, bool Selected, bool CanTeleport, bool CanMove, string MoveReason, string Tooltip,
    string TeleportTooltip = "", uint WorldId = 0, string WorldName = "");
internal sealed record NativeTrainGroup(uint Territory, uint Instance, string Title, IReadOnlyList<NativeTrainRow> Rows);
internal sealed record NativeTrainSnapshot(bool Visible, string Rank, uint World, string CurrentWorld, string NearbyPlayersText,
    bool Recording, bool Patrol, bool Moving, bool GroupByMap, string Status,
    IReadOnlyList<NativeTrainTab> Worlds, IReadOnlyList<NativeTrainTab> Versions, IReadOnlyList<NativeTrainRow> Rows,
    NativeClearSnapshot? Clear = null, bool AllWorlds = false)
{
    internal uint? SelectedVersion => Versions.FirstOrDefault(tab => tab.Selected)?.Id;
    internal IReadOnlyList<NativeTrainGroup> DisplayGroups => GroupByMap ? Groups
        : AllWorlds ? Rows.GroupBy(row => row.WorldId)
            .Select(server => new NativeTrainGroup(0, 0, server.First().WorldName, server.ToList())).ToList()
        : new[] { new NativeTrainGroup(0, 0, "", Rows) };

    internal bool SameRowOrder(NativeTrainSnapshot other) =>
        Visible && other.Visible && World == other.World && SelectedVersion == other.SelectedVersion &&
        GroupByMap == other.GroupByMap && Rows.Count == other.Rows.Count &&
        Rows.Select(row => row.Key).SequenceEqual(other.Rows.Select(row => row.Key));

    internal IReadOnlyList<NativeTrainGroup> Groups
    {
        get
        {
            var groups = new List<NativeTrainGroup>();
            var lastByMap = new Dictionary<(uint WorldId, uint Territory, uint Instance), List<NativeTrainRow>>();
            List<NativeTrainRow> AddGroup(NativeTrainRow row)
            {
                var rows = new List<NativeTrainRow>();
                var title = row.Map + (row.Instance == 0 ? "" : $" · {row.Instance} 线");
                if (AllWorlds) title = $"{row.WorldName} · {title}";
                groups.Add(new(row.Territory, row.Instance, title, rows));
                lastByMap[(row.WorldId, row.Territory, row.Instance)] = rows;
                return rows;
            }
            List<NativeTrainRow>? run = null;
            foreach (var row in Rows.Where(row => !row.Missing))
            {
                if (run == null || (run[0].WorldId, run[0].Territory, run[0].Instance) != (row.WorldId, row.Territory, row.Instance))
                    run = AddGroup(row);
                run.Add(row);
            }
            foreach (var row in Rows.Where(row => row.Missing))
            {
                if (!lastByMap.TryGetValue((row.WorldId, row.Territory, row.Instance), out var group)) group = AddGroup(row);
                group.Add(row);
            }
            return groups;
        }
    }
}

internal enum NativeTrainAction
{
    Close, Finder, Recording, Macros, OtherRank, World,
    // 6 was the current-world shortcut. The compact toolbar stores these IDs in player settings.
    Version = 7, Legacy,
    Select, Map, Teleport, Move, Coordinates, Dead, Import, Export, Backups, Settings,
    ClearDead, Revive, Clear, ReorderRow, ReorderWorld, ReorderVersion,
    SelectOnly, RowUp, RowDown, RemoveRow, ShiftWorld, DeleteWorld, ShiftVersion, ClearVersion,
    ClearAll, ConfirmClear, CancelClear, ToggleHuntMap, AllWorlds,
}

internal sealed record NativeClearSnapshot(string Token, string Rank, string Scope, int Count, int WorldCount, bool AllWorlds);

internal sealed record NativeTrainRequest(NativeTrainAction Action, uint World = 0, string Key = "", string Target = "", bool Value = false, uint? VersionTab = null);
