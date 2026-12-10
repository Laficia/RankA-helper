// The UI runner has no game client or object table. The editor only reads the selected record's world and status.
namespace HuntHelper.Managers.Hunts.Models;

public sealed class HuntTrainMob
{
    public uint WorldID { get; init; }
    public string WorldName { get; init; } = "";
    public bool Dead { get; set; }
}
