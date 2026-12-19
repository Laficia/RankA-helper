// LuckyStarMOGAI, 2026-12-20. AGPL-3.0-or-later.
using FFXIVClientStructs.FFXIV.Client.Game;
using System;

namespace LuckyStar;

internal readonly record struct DurabilitySnapshot(bool HasEquipped, int LowestPercent, int LowCount);

internal static unsafe class EquipmentDurability
{
    // FFXIV stores item condition in [0, 30000] representing 0%..100%.
    public static int ConditionToPercent(ushort condition) => Math.Clamp((int)Math.Floor(condition / 300.0), 0, 100);

    public static DurabilitySnapshot Inspect(int warningThresholdPercent)
    {
        var manager = InventoryManager.Instance();
        if (manager == null) return default;
        var container = manager->GetInventoryContainer(InventoryType.EquippedItems);
        if (container == null || !container->IsLoaded) return default;

        var hasAny = false;
        var lowest = 100;
        var lowCount = 0;
        var size = container->GetSize();
        for (var i = 0; i < size; i++)
        {
            var item = container->GetInventorySlot(i);
            if (item == null || item->ItemId == 0) continue;
            // Soul crystal slot (index 13) does not degrade in combat.
            if (i == 13) continue;
            var pct = ConditionToPercent(item->Condition);
            hasAny = true;
            if (pct < lowest) lowest = pct;
            if (warningThresholdPercent > 0 && pct <= warningThresholdPercent) lowCount++;
        }
        return new(hasAny, hasAny ? lowest : 100, lowCount);
    }
}
