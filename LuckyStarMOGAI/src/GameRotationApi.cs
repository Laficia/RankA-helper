// LuckyStarMOGAI, 2026-12-20. AGPL-3.0-or-later.
using System;
using Dalamud.Plugin.Ipc;
using ECommons.DalamudServices;

namespace LuckyStar;

/// <summary>Cached IPC gateway for rotation providers to avoid per-frame subscriber lookups.</summary>
public sealed class GameRotationApi : IRotationApi, IDisposable
{
    public event Action<int, string>? LeaseLost;
    private readonly ICallGateProvider<int, string, object> callback;

    private readonly ICallGateSubscriber<bool> rsrActive;
    private readonly ICallGateSubscriber<string, object> rsrMode;
    private readonly ICallGateSubscriber<bool> wrathReady;
    private readonly ICallGateSubscriber<bool> wrathJobReady;
    private readonly ICallGateSubscriber<string, string, string, Guid?> wrathRegister;
    private readonly ICallGateSubscriber<Guid, bool, int> wrathState;
    private readonly ICallGateSubscriber<Guid, object, object, int> wrathConfig;
    private readonly ICallGateSubscriber<Guid, object> wrathRelease;
    private readonly ICallGateSubscriber<bool> promeActive;
    private readonly ICallGateSubscriber<bool> promeStart;
    private readonly ICallGateSubscriber<bool> promeStop;
    private readonly ICallGateSubscriber<string> promeAcr;

    public GameRotationApi()
    {
        var pi = Svc.PluginInterface;
        callback = pi.GetIpcProvider<int, string, object>("LuckyStarMOGAI.WrathComboCallback");
        callback.RegisterAction((reason, info) => LeaseLost?.Invoke(reason, info));

        rsrActive = pi.GetIpcSubscriber<bool>("RotationSolverReborn.AutorotationActive");
        rsrMode = pi.GetIpcSubscriber<string, object>("RotationSolverReborn.ChangeOperatingMode");
        wrathReady = pi.GetIpcSubscriber<bool>("WrathCombo.IPCReady");
        wrathJobReady = pi.GetIpcSubscriber<bool>("WrathCombo.IsCurrentJobAutoRotationReady");
        wrathRegister = pi.GetIpcSubscriber<string, string, string, Guid?>("WrathCombo.RegisterForLeaseWithCallback");
        wrathState = pi.GetIpcSubscriber<Guid, bool, int>("WrathCombo.SetAutoRotationState");
        wrathConfig = pi.GetIpcSubscriber<Guid, object, object, int>("WrathCombo.SetAutoRotationConfigState");
        wrathRelease = pi.GetIpcSubscriber<Guid, object>("WrathCombo.ReleaseControl");
        promeActive = pi.GetIpcSubscriber<bool>("PromeRotation.IPC.IsRunning");
        promeStart = pi.GetIpcSubscriber<bool>("PromeRotation.IPC.Start");
        promeStop = pi.GetIpcSubscriber<bool>("PromeRotation.IPC.Stop");
        promeAcr = pi.GetIpcSubscriber<string>("PromeRotation.IPC.GetCurrentAcrName");
    }

    public void Dispose() => callback.UnregisterAction();

    public bool AeAvailable =>
        Svc.Commands.Commands.ContainsKey("/aeTargetSelector") &&
        Svc.Commands.Commands.ContainsKey("/aepull");

    public bool Has(RotationCall call) => call switch
    {
        RotationCall.RsrActive => rsrActive.HasFunction,
        RotationCall.RsrMode => rsrMode.HasAction,
        RotationCall.WrathReady => wrathReady.HasFunction,
        RotationCall.WrathJobReady => wrathJobReady.HasFunction,
        RotationCall.WrathRegister => wrathRegister.HasFunction,
        RotationCall.WrathState => wrathState.HasFunction,
        RotationCall.WrathConfig => wrathConfig.HasFunction,
        RotationCall.WrathRelease => wrathRelease.HasAction,
        RotationCall.PromeActive => promeActive.HasFunction,
        RotationCall.PromeStart => promeStart.HasFunction,
        RotationCall.PromeStop => promeStop.HasFunction,
        RotationCall.PromeAcr => promeAcr.HasFunction,
        _ => false
    };

    public object? Invoke(RotationCall call, params object[] a) => call switch
    {
        RotationCall.RsrActive => rsrActive.InvokeFunc(),
        RotationCall.RsrMode => InvokeAction(rsrMode, (string)a[0]),
        RotationCall.WrathReady => wrathReady.InvokeFunc(),
        RotationCall.WrathJobReady => wrathJobReady.InvokeFunc(),
        RotationCall.WrathRegister => wrathRegister.InvokeFunc((string)a[0], (string)a[1], (string)a[2]),
        RotationCall.WrathState => wrathState.InvokeFunc((Guid)a[0], (bool)a[1]),
        RotationCall.WrathConfig => wrathConfig.InvokeFunc((Guid)a[0], a[1], a[2]),
        RotationCall.WrathRelease => InvokeAction(wrathRelease, (Guid)a[0]),
        RotationCall.PromeActive => promeActive.InvokeFunc(),
        RotationCall.PromeStart => promeStart.InvokeFunc(),
        RotationCall.PromeStop => promeStop.InvokeFunc(),
        RotationCall.PromeAcr => promeAcr.InvokeFunc(),
        _ => throw new ArgumentOutOfRangeException(nameof(call))
    };

    private static object? InvokeAction<T>(ICallGateSubscriber<T, object> gate, T arg)
    {
        gate.InvokeAction(arg);
        return null;
    }

    public void SetAe(bool on)
    {
        if (!on)
        {
            try { Svc.Commands.ProcessCommand("/aeTargetSelector off"); }
            finally { Svc.Commands.ProcessCommand("/aepull off"); }
            return;
        }
        try
        {
            // FarmSession owns target selection so completed kinds cannot be selected by mode7.
            if (!AeAvailable || !Svc.Commands.ProcessCommand("/aeTargetSelector off") || !Svc.Commands.ProcessCommand("/aepull on"))
                throw new InvalidOperationException("AE 指定目标拉怪命令不可用");
        }
        catch { SetAe(false); throw; }
    }
}
