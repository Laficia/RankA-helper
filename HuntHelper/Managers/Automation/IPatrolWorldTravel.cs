using HuntHelper.Managers.Hunts.Models;

namespace HuntHelper.Managers.Automation;

internal interface IPatrolWorldTravel
{
    string Name { get; }
    string Error { get; }
    string StopHint { get; }
    bool Busy { get; }
    string VisitProblem(HuntTrainWorld world);
    bool Change(HuntTrainWorld world, out string error);
    void ReleaseOwnedRequest();
    void AbortOwnedRequest();
}
