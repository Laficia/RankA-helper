using System.Collections.Generic;

namespace HuntHelper.Utilities;

/// <summary>
/// Display and default search ordering for hunt finder maps:
/// newest expansion first (7.0 -> 2.0), matching the default A-rank train map order within each expansion.
/// </summary>
public static class HuntFinderMapOrder
{
    private static readonly Dictionary<uint, int> MapPositions = BuildPositions();

    private static Dictionary<uint, int> BuildPositions()
    {
        var order = new Dictionary<uint, int>();
        void Add(params uint[] territories)
        {
            for (var i = 0; i < territories.Length; i++) order[territories[i]] = i;
        }

        // 7.0 Dawntrail (Urqopacha -> Kozama'uka -> Yak T'el -> Shaaloani -> Heritage Found -> Living Memory)
        Add(1187, 1188, 1189, 1190, 1191, 1192);
        // 6.0 Endwalker (Thavnair -> Labyrinthos -> Garlemald -> Mare Lamentorum -> Elpis -> Ultima Thule)
        Add(957, 956, 958, 959, 961, 960);
        // 5.0 Shadowbringers (Lakeland -> Kholusia -> Amh Araeng -> Il Mheg -> Rak'tika -> Tempest)
        Add(813, 814, 815, 816, 817, 818);
        // 4.0 Stormblood (Fringes -> Peaks -> Lochs -> Ruby Sea -> Yanxia -> Azim Steppe)
        Add(612, 620, 621, 613, 614, 622);
        // 3.0 Heavensward (Coerthas West -> Dravanian Forelands -> Churning Mists -> Sea of Clouds -> Dravanian Hinterlands -> Azys Lla)
        Add(397, 398, 400, 401, 399, 402);
        // 2.0 A Realm Reborn (La Noscea -> Shroud -> Thanalan -> Coerthas Central -> Mor Dhona)
        Add(134, 135, 137, 138, 139, 180, 148, 152, 153, 154, 140, 141, 145, 146, 147, 155, 156);
        return order;
    }

    public static (int ExpansionDescending, int MapPosition, uint TerritoryId) SortKey(int expansion, uint territoryId) =>
        (-expansion, MapPositions.TryGetValue(territoryId, out var pos) ? pos : int.MaxValue, territoryId);
}
