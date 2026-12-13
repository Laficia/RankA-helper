// The UI runner uses the selected record's fields without a game client or an object table.
namespace HuntHelper.Managers.Hunts.Models;

public sealed partial class HuntTrainMob
{
    public uint WorldID { get; init; }
    public string WorldName { get; init; } = "";
    public bool Dead { get; set; }
    public string Name { get; init; } = "";
    public string MapName { get; init; } = "";
    public uint Instance { get; init; }
    public uint TerritoryID { get; init; }
    public uint MapID { get; init; }
    public System.Numerics.Vector2 Position { get; init; }
}
