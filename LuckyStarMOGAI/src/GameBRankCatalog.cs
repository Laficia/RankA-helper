using ECommons.DalamudServices;
using Lumina.Excel.Sheets;
using System.Linq;

namespace LuckyStar;

internal static class GameBRankCatalog
{
    public static BRankMap? ForTerritory(uint territory)
    {
        if (BRankRoutes.ForTerritory(territory) is not { } route ||
            Svc.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory) is not { } zone ||
            zone.Map.ValueNullable is not { SizeFactor: > 0 } map ||
            zone.NotoriousMonsterTerritory.ValueNullable is not { } marks)
            return null;

        var names = Svc.Data.GetExcelSheet<BNpcName>();
        var targets = marks.NotoriousMonsters.Select(link => link.ValueNullable)
            .OfType<NotoriousMonster>()
            .Where(mark => mark.Rank == 1 && mark.BNpcBase.RowId != 0 && route.NameIds.Contains(mark.BNpcName.RowId))
            .Select(mark => new BRankMark(mark.BNpcName.RowId, mark.BNpcBase.RowId,
                names.GetRow(mark.BNpcName.RowId).Singular.ToString()))
            .Distinct().OrderBy(mark => mark.NameId).ToArray();
        if (targets.Length != route.NameIds.Length || targets.Select(mark => mark.NameId).Distinct().Count() != targets.Length)
            return null;
        return new(territory, zone.PlaceName.Value.Name.ToString(), targets, route.WorldPoints(map.SizeFactor));
    }
}
