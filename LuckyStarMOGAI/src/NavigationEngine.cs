// LuckyStarMOGAI, 2026-12-20. AGPL-3.0-or-later.
using System;
using System.Numerics;

namespace LuckyStar;

public enum NavigationBackend
{
    None,
    Navex,
    Vnavmesh
}

public readonly record struct NavigationStatus(
    NavigationBackend Active,
    bool NavexLoaded,
    bool NavexReady,
    bool VnavLoaded,
    bool VnavReady,
    bool Ready,
    bool Busy,
    bool PathRunning,
    bool MovementAllowed,
    bool Locked,
    float? BuildProgress = null,
    string? LastTerminationReason = null)
{
    public string EngineLabel => Active switch
    {
        NavigationBackend.Navex => "Navex",
        NavigationBackend.Vnavmesh => "vnavmesh",
        _ => "未检测到寻路引擎"
    };

    public string Summary => Active switch
    {
        NavigationBackend.None => "未检测到寻路引擎（请启用 Navex 或 vnavmesh）",
        _ when !Ready && BuildProgress is { } pct => $"{EngineLabel} · 网格加载 {Math.Clamp((int)Math.Round(pct * 100f), 0, 99)}%",
        _ when !Ready => $"{EngineLabel} · 网格加载中",
        _ when !MovementAllowed => $"{EngineLabel} · 已暂停",
        _ when Busy => $"{EngineLabel} · 寻路中",
        _ => $"{EngineLabel} · 就绪"
    };
}

internal interface INavigationProvider
{
    NavigationBackend Kind { get; }
    bool IsLoaded { get; }
    bool IsReady { get; }
    bool IsPathRunning { get; }
    bool IsBusy { get; }
    bool IsMovementAllowed { get; }
    float? BuildProgress => null;
    string? LastTerminationReason => null;
    bool? HasGroundLineOfSight(Vector3 from, Vector3 to) => null;
    bool Move(Vector3 destination, bool fly);
    bool MoveDirect(Vector3 destination, bool fly);
    void Stop();
    Vector3? GroundPoint(Vector3 position);
    Vector3? NavigationPoint(Vector3 candidate, bool fly);
    Vector3? ResolveHuntPoint(Vector2 point, float playerHeight);
}

/// <summary>
/// Automatically selects Navex when installed and loaded, otherwise falls back to vnavmesh.
/// Locks the active backend during a running session so start/stop never split across engines.
/// </summary>
internal sealed class NavigationRouter(INavigationProvider navex, INavigationProvider vnavmesh)
{
    private NavigationBackend? lockedBackend;

    public NavigationBackend ActiveBackend => SelectProvider()?.Kind ?? NavigationBackend.None;

    public bool IsLocked => lockedBackend.HasValue;

    public bool PreferHostFlight => ActiveBackend == NavigationBackend.Navex;

    public string EngineName => ActiveBackend switch
    {
        NavigationBackend.Navex => "Navex",
        NavigationBackend.Vnavmesh => "vnavmesh",
        _ => "Navex / vnavmesh"
    };

    public NavigationStatus GetStatus()
    {
        var navexLoaded = navex.IsLoaded;
        var navexReady = navexLoaded && navex.IsReady;
        var vnavLoaded = vnavmesh.IsLoaded;
        var vnavReady = vnavLoaded && vnavmesh.IsReady;
        var provider = SelectProvider();
        var active = provider?.Kind ?? NavigationBackend.None;
        var ready = provider?.IsReady ?? false;
        var running = provider?.IsPathRunning ?? false;
        var busy = provider?.IsBusy ?? false;
        var allowed = provider?.IsMovementAllowed ?? false;
        var progress = !ready ? provider?.BuildProgress : null;
        var reason = provider?.LastTerminationReason;
        return new(active, navexLoaded, navexReady, vnavLoaded, vnavReady, ready, busy, running, allowed, lockedBackend.HasValue, progress, reason);
    }

    public NavigationBackend Lock()
    {
        var chosen = DetectPreferredBackend();
        lockedBackend = chosen == NavigationBackend.None ? null : chosen;
        return chosen;
    }

    public void Unlock() => lockedBackend = null;

    public bool NavigationReady => SelectProvider()?.IsReady ?? false;
    public bool PathRunning => SelectProvider()?.IsPathRunning ?? false;
    public bool NavigationBusy => SelectProvider()?.IsBusy ?? false;
    public bool MovementAllowed => SelectProvider()?.IsMovementAllowed ?? false;
    public string? LastTerminationReason => SelectProvider()?.LastTerminationReason;

    public bool? HasGroundLineOfSight(Vector3 from, Vector3 to) => SelectProvider()?.HasGroundLineOfSight(from, to);
    public bool Move(Vector3 destination, bool fly) => SelectProvider()?.Move(destination, fly) ?? false;
    public bool MoveDirect(Vector3 destination, bool fly) => SelectProvider()?.MoveDirect(destination, fly) ?? false;
    public void StopMovement() => SelectProvider()?.Stop();
    public Vector3? GroundPoint(Vector3 position) => SelectProvider()?.GroundPoint(position);
    public Vector3? NavigationPoint(Vector3 candidate, bool fly) => SelectProvider()?.NavigationPoint(candidate, fly);

    public Vector3? ResolveHuntPoint(Vector2 point, float playerHeight)
    {
        var provider = SelectProvider();
        if (provider == null)
            throw new InvalidOperationException("未检测到可用的寻路插件，请安装并启用 Navex 或国服 vnavmesh");
        return provider.ResolveHuntPoint(point, playerHeight);
    }

    private NavigationBackend DetectPreferredBackend()
    {
        if (navex.IsLoaded) return NavigationBackend.Navex;
        if (vnavmesh.IsLoaded) return NavigationBackend.Vnavmesh;
        return NavigationBackend.None;
    }

    private INavigationProvider? SelectProvider()
    {
        var target = lockedBackend ?? DetectPreferredBackend();
        return target switch
        {
            NavigationBackend.Navex => navex.IsLoaded ? navex : null,
            NavigationBackend.Vnavmesh => vnavmesh.IsLoaded ? vnavmesh : null,
            _ => null
        };
    }
}
