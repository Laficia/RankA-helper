using System;
using System.Collections.Generic;
using System.Linq;

namespace HuntHelper.Utilities;

public static class WorldTabOrder
{
    public static bool Synchronize(List<uint> order, IEnumerable<uint> visibleWorlds) =>
        SynchronizeUnique(order, visibleWorlds.Distinct().ToArray());

    // Tab strips and the fixed toolbar already have unique keys. Keep valid user order in place.
    internal static bool SynchronizeUnique(List<uint> order, IReadOnlyList<uint> visible)
    {
        var kept = 0;
        for (int i = 0; i < order.Count; i++)
        {
            var id = order[i];
            if (!visible.Contains(id) || order.IndexOf(id, 0, kept) >= 0) continue;
            if (kept != i) order[kept] = id;
            kept++;
        }
        if (kept == order.Count && kept == visible.Count) return false;
        order.RemoveRange(kept, order.Count - kept);
        for (int i = 0; i < visible.Count; i++)
            if (!order.Contains(visible[i])) order.Add(visible[i]);
        return true;
    }

    public static bool MoveRelative(List<uint> order, uint source, uint target, bool after)
    {
        if (source == target || !order.Contains(source) || !order.Contains(target)) return false;
        var updated = order.ToList();
        updated.Remove(source);
        updated.Insert(updated.IndexOf(target) + (after ? 1 : 0), source);
        if (order.SequenceEqual(updated)) return false;
        order.Clear();
        order.AddRange(updated);
        return true;
    }

    public static bool MoveBy(List<uint> order, uint world, int direction)
    {
        var index = order.IndexOf(world);
        var target = index + Math.Sign(direction);
        if (index < 0 || target < 0 || target >= order.Count || target == index) return false;
        (order[index], order[target]) = (order[target], order[index]);
        return true;
    }
}
