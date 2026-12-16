using System;
using System.Numerics;

namespace HuntHelper.Utilities;

public readonly record struct SonarLiveEntry(uint MobId, uint WorldId, uint TerritoryId, uint Instance,
    Vector3 Position, DateTime FoundUtc, DateTime SeenUtc, DateTime? KilledUtc = null);
