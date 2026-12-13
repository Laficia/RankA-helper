using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;
using System.Linq;

namespace HuntHelper.Managers;

public sealed class HuntPointMacroManager : IDisposable
{
    private readonly Configuration _config;
    private readonly IPlayerState _player;
    private readonly IClientState _client;
    private readonly IFramework _framework;
    private readonly Queue<(HuntPointChatLine Line, HuntPointChatFlag Flag, Func<bool>? CanSend)> _queue = new();
    private readonly IHuntPointChatHost _chatHost;
    private readonly Func<long> _now;
    private long _nextSend;
    private long? _waitUntil;
    private string _completionStatus = "宏等待已完成（未发送聊天）";
    private uint _senderWorld;
    public string Status { get; private set; } = string.Empty;
    public bool Busy => _queue.Count != 0 || _waitUntil.HasValue;

    public HuntPointMacroManager(Configuration config, IPlayerState player, IClientState client, IFramework framework,
        IHuntPointChatHost? chatHost = null, Func<long>? now = null)
    {
        _config = config; _player = player; _client = client; _framework = framework;
        _chatHost = chatHost ?? new GameHuntPointChatHost(); _now = now ?? (() => Environment.TickCount64);
        _framework.Update += Tick;
    }

    internal Func<string, string>? FormatName { private get; set; }
    internal Func<HuntTrainMob, bool>? IsCurrentTarget { private get; set; }
    internal HuntPointMacroSettings Settings => _config.PointMacros;
    internal (string Template, uint World, bool Filter, int Revision) SPreviewKey =>
        (Settings.S, _player.IsLoaded ? _player.CurrentWorld.RowId : 0, Settings.SeparateFilteredHuntNames, Settings.ShoutRevision);

    internal string DisplayName(string name) => _config.PointMacros.SeparateFilteredHuntNames
        ? FormatName?.Invoke(name) ?? name : name;

    // Preserve the game's target token except for an affected name on the actual selected S.
    internal string FormatTarget(string text, HuntTrainMob station)
    {
        if (!text.Contains("<t>", StringComparison.OrdinalIgnoreCase) || !_config.PointMacros.SeparateFilteredHuntNames)
            return text;
        var name = DisplayName(station.Name);
        return name != station.Name && IsCurrentTarget?.Invoke(station) == true
            ? text.Replace("<t>", name, StringComparison.OrdinalIgnoreCase) : text;
    }

    private IReadOnlyList<HuntPointChatLine> Prepare(string template, HuntTrainMob? mob, string rank)
    {
        var lines = HuntPointMacro.Expand(template, mob, rank, _player.CurrentWorld.RowId, DisplayName);
        return HuntPointChatDelivery.Build(lines);
    }

    internal string PreviewNextS(HuntTrainMob next)
    {
        if (!_client.IsLoggedIn || !_player.IsLoaded) return "请先登录并等待角色加载";
        try
        {
            var lines = Prepare(_config.PointMacros.S, next, "S");
            var text = string.Join("\n", lines.Where(l => !l.IsWaitOnly).Select(l => l.Text));
            if (text.Length == 0) return "预设仅包含等待指令";
            if (!lines.Any(l => l.UsesFlag)) return text;
            var map = DisplayName(next.MapName);
            var instance = next.Instance == 0 ? "" : $" {next.Instance}线";
            return text + FormattableString.Invariant($"\n<flag>  {map}{instance} ({next.Position.X:0.0}, {next.Position.Y:0.0})");
        }
        catch (ArgumentException ex) { return ex.Message; }
    }

    public void Send(HuntTrainMob mob, string rank)
        => SendTemplate(rank == "S" ? _config.PointMacros.S : _config.PointMacros.A, mob, rank);

    internal void SendNextS(STrainLeader leader, string key, HuntTrainMob next)
    {
        // Keep the selected S preset and flag together. A Sonar update can arrive while the
        // click is pending, or between the lines of a user-defined macro.
        var position = next.Position;
        SendTemplate(_config.PointMacros.S, next, "S", () =>
        {
            if (!leader.StillNext(key, next) || next.Position != position)
                throw new InvalidOperationException("车序或点位已变更，已取消下一站坐标宏");
            return true;
        });
    }

    internal void SendRiftPoint(HuntRiftStore store, HuntRiftStop stop, bool requireSaved) =>
        SendTemplate(_config.RiftMacro, stop.AsMacroTarget(), "S",
            () => store.IsEligible(stop) && (!requireSaved || store.Contains(stop)));

    public void SendTemplate(string template, HuntTrainMob? mob, string rank)
        => SendTemplate(template, mob, rank, null);

    internal void SendTemplate(string template, HuntTrainMob? mob, string rank, Func<bool>? canSend)
    {
        if (Busy) { Status = "坐标宏正在发送，请稍候或取消"; return; }
        try
        {
            if (!_client.IsLoggedIn || !_player.IsLoaded) throw new InvalidOperationException("请先登录并等待角色加载");
            CheckEligibility(canSend);
            // Preview and submission expand and validate exactly the same lines.
            var pending = Prepare(template, mob, rank);
            HuntPointChatFlag flag = default;
            if (pending.Any(line => line.UsesFlag))
            {
                var target = mob ?? throw new InvalidOperationException("请先选中怪物记录");
                var link = new MapLinkPayload(target.TerritoryID, target.MapID, target.Position.X, target.Position.Y);
                flag = new(target.TerritoryID, target.MapID, link.RawX / 1000f, link.RawY / 1000f);
            }
            foreach (var line in pending) _queue.Enqueue((line, flag, canSend));
            _senderWorld = _player.CurrentWorld.RowId;
            _nextSend = 0;
            _waitUntil = null;
            _completionStatus = "宏等待已完成（未发送聊天）";
            Status = mob == null ? "已准备发送聊天宏" : $"已准备发送 {rank} 坐标宏：{mob.WorldName} · {mob.Name}";
        }
        catch (Exception ex) { Status = "坐标宏未发送：" + ex.Message; }
    }

    public void Cancel() { _queue.Clear(); _waitUntil = null; Status = "已取消剩余坐标宏"; }

    private static void CheckEligibility(Func<bool>? canSend)
    {
        if (canSend?.Invoke() == false)
            throw new InvalidOperationException("狭缝点位已移除或触发期未能核实，请刷新后重选。");
    }

    private void Tick(IFramework _)
    {
        if (!Busy) return;
        if (!_client.IsLoggedIn || !_player.IsLoaded || _player.CurrentWorld.RowId != _senderWorld) { Cancel(); return; }
        try
        {
            var now = _now();
            if (_waitUntil is { } until)
            {
                if (now < until)
                {
                    Status = $"坐标宏等待中，剩余 {(until - now + 999) / 1000} 秒 · 后续 {_queue.Count} 行";
                    return;
                }
                _waitUntil = null;
                if (_queue.Count == 0) { Status = _completionStatus; return; }
            }
            var nativeCommandSent = false;
            while (_queue.Count > 0)
            {
                var next = _queue.Peek();
                if (!next.Line.IsWaitOnly)
                {
                    if (nativeCommandSent) return;
                    var chat = HuntPointMacro.IsChatCommand(next.Line.Channel);
                    if (chat && now < _nextSend) return;
                    CheckEligibility(next.CanSend);
                    HuntPointChatDelivery.Send(next.Line, next.Flag, _chatHost);
                    if (chat) _nextSend = _now() + 1200;
                    else nativeCommandSent = true;
                    _completionStatus = next.Line.LocalOnly
                        ? "本地回显已执行（/echo，仅自己可见）"
                        : HuntPointMacro.IsChatCommand(next.Line.Channel)
                            ? $"已提交 {next.Line.Channel} 频道；是否送达以游戏反馈为准"
                            : $"已提交游戏命令 {next.Line.Channel}；执行结果以游戏反馈为准";
                }
                _queue.Dequeue();
                if (next.Line.WaitSeconds > 0)
                {
                    _waitUntil = _now() + next.Line.WaitSeconds * 1000L;
                    Status = $"坐标宏等待中，剩余 {next.Line.WaitSeconds} 秒 · 后续 {_queue.Count} 行";
                    return;
                }
                Status = Busy ? $"坐标宏发送中，剩余 {_queue.Count} 行" : _completionStatus;
                // A pure wait starts immediately after this line, without adding a chat interval.
                now = _now();
            }
        }
        catch (Exception ex) { _queue.Clear(); _waitUntil = null; Status = "坐标宏发送失败：" + ex.Message; }
    }

    public void Dispose() { _framework.Update -= Tick; _queue.Clear(); _waitUntil = null; }
}
