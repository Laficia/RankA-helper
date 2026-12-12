using HuntHelper.Gui.Native;
using HuntHelper.Managers.Hunts;
using HuntHelper.Managers.Hunts.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HuntHelper.Utilities;

// One session per S train, shared by both presentations. Transient state belongs to the
// actual record, so a replacement imported at the same location cannot inherit its timer.
internal sealed class STrainLeader(TrainManager manager, HuntTrainSettings settings)
{
    private sealed record Schedule(int Minute, DateTimeOffset Due);
    private sealed record LastAction(HuntTrainMob Stop, bool Killed, DateTime? SonarKill, Schedule? Time);
    private readonly Dictionary<HuntTrainMob, Schedule> times = new();
    private readonly HashSet<HuntTrainMob> later = new();
    private List<HuntTrainMob> rows = new();
    private uint[] worldOrder = [];
    private long revision = -1, generation;
    private HuntTrainMob? current, next;
    private int dead;
    private LastAction? undo;
    private string feedback = "";
    private DateTimeOffset clearAt;
    private TrainLeaderView? cached;
    private long lastSecond, lastRemaining;
    private static readonly TrainLeaderView Off = new(false, "", "", "", "", "", "", false, false, "", false);

    internal string CurrentKey { get; private set; } = "";
    internal HuntTrainMob? Current => current;
    internal bool IsLater(HuntTrainMob row) => later.Contains(row);
    internal bool Enabled => settings.STrainLeaderEnabled;
    internal string Input => current != null && times.TryGetValue(current, out var time) ? Et(time.Minute) : "";

    internal void Refresh()
    {
        var order = settings.HuntTrainWorldTabOrder;
        if (revision != manager.RecordsRevision || !order.SequenceEqual(worldOrder))
        {
            revision = manager.RecordsRevision;
            worldOrder = order.ToArray();
            rows = manager.GetAllTrainRecords(order);
            later.RemoveWhere(m => !rows.Contains(m));
            foreach (var m in times.Keys.Where(m => !rows.Contains(m)).ToArray()) times.Remove(m);
            if (undo != null && !rows.Contains(undo.Stop)) undo = null;
            cached = null;
        }

        // Health can change without a structural list revision, e.g. a Sonar kill.
        HuntTrainMob? first = null, second = null;
        int killed = 0;
        foreach (var row in rows)
        {
            if (row.Dead)
            {
                killed++;
                if (later.Remove(row)) cached = null;
                if (times.Remove(row)) cached = null;
                continue;
            }
            if (later.Contains(row)) continue;
            if (first == null) first = row;
            else second ??= row;
        }
        if (undo != null && (undo.Stop.Dead != undo.Killed || undo.Stop.SonarKilledUtc != undo.SonarKill))
        {
            undo = null;
            feedback = "";
            cached = null;
        }
        if (current != first)
        {
            // Reject delayed native events and repeat clicks, including a skip followed by undo.
            current = first;
            CurrentKey = first == null ? "" : (++generation).ToString(CultureInfo.InvariantCulture);
            cached = null;
        }
        if (next != second || killed != dead) cached = null;
        next = second;
        dead = killed;
    }

    internal TrainLeaderView View(DateTimeOffset now, bool canSend)
    {
        if (!Enabled) return Off;
        Refresh();
        var second = now.ToUnixTimeSeconds();
        var time = current == null ? null : times.GetValueOrDefault(current);
        // ET minute boundaries can land between real-world seconds. Do not show zero early.
        long remaining = time == null ? 0 : Math.Max(0, (long)Math.Ceiling((time.Due - now).TotalSeconds));
        if (cached != null && lastSecond == second && lastRemaining == remaining && cached.CanReport == (canSend && current != null))
            return cached;
        lastSecond = second;
        lastRemaining = remaining;
        var clock = "设置开怪时间";
        var count = current == null ? "已结束" : "未定";
        if (time != null)
        {
            clock = $"ET {Et(time.Minute)} → 本地 {Local(time, now)}";
            // Use total minutes: an ET day is 70 minutes. Never roll an expired station into another day.
            count = FormattableString.Invariant($"{remaining / 60:00}:{remaining % 60:00}");
        }
        var progress = $"已击杀 {dead} · 剩余 {rows.Count - dead}" + (later.Count == 0 ? "" : $" · 暂跳 {later.Count}");
        return cached = new(true, CurrentKey, current == null ? (rows.Count == 0 ? "暂无记录" : later.Count > 0 ? "还有暂跳站点" : "本轮已结束") : Describe(current),
            next == null ? (current == null ? "—" : "已是最后一站") : Describe(next),
            clock, count, progress, later.Count != 0, undo != null, now < clearAt ? feedback : "", canSend && current != null);
    }

    internal void Notify(string message, DateTimeOffset now)
    {
        feedback = message;
        clearAt = now.AddSeconds(6);
        cached = null;
    }

    internal bool Matches(string expected)
    {
        if (!Enabled) return false;
        Refresh();
        return expected == CurrentKey;
    }

    internal bool SetTime(string expected, int? minute, DateTimeOffset now)
    {
        if (!Matches(expected) || current == null || minute is < 0 or >= 1440) return false;
        if (minute is int value) times[current] = new(value, EorzeaChatTime.NextOccurrence(value, now));
        else times.Remove(current);
        Notify("", now);
        return true;
    }

    internal bool Advance(string expected, bool markDead, DateTimeOffset now)
    {
        if (!Matches(expected) || current is not { } row) return false;
        var action = new LastAction(row, markDead, row.SonarKilledUtc, times.GetValueOrDefault(row));
        if (markDead)
        {
            // Use the normal single-record backup, persistence and manual-death notifications.
            manager.SetDead(row, true);
            if (manager.ActionError != null || !row.Dead)
            {
                Notify(manager.ActionError ?? "标记失败，车序未推进", now);
                return false;
            }
        }
        else later.Add(row);
        undo = action;
        Notify($"{row.WorldName} · {row.Name} " + (markDead ? "已标记死亡" : "暂跳，保留存活"), now);
        Refresh();
        return true;
    }

    internal bool Undo(string expected, DateTimeOffset now)
    {
        if (!Matches(expected) || undo is not { } action) return false;
        if (action.Killed)
        {
            manager.SetDead(action.Stop, false);
            if (manager.ActionError != null || action.Stop.Dead)
            {
                Notify(manager.ActionError ?? "未能恢复本次标记", now);
                return false;
            }
            if (action.Time != null) times[action.Stop] = action.Time;
        }
        else later.Remove(action.Stop);
        undo = null;
        Notify("已撤回上一步", now);
        Refresh();
        return true;
    }

    internal bool Resume(string expected, DateTimeOffset now)
    {
        if (!Matches(expected) || current != null || later.Count == 0) return false;
        later.Clear();
        undo = null;
        Notify("继续暂跳的站点", now);
        Refresh();
        return true;
    }

    internal string Route()
    {
        Refresh();
        var route = new StringBuilder();
        HuntTrainMob? previous = null;
        foreach (var row in rows.Where(m => !m.Dead).OrderBy(m => later.Contains(m)))
        {
            if (previous != null) route.Append('→');
            if (row.WorldID != previous?.WorldID || row.WorldName != previous?.WorldName)
                route.Append('【').Append(row.WorldName).Append('】');
            route.Append(Place(row));
            previous = row;
        }
        return route.ToString();
    }

    internal string? Announcement(string expected, DateTimeOffset now)
    {
        if (!Matches(expected) || current is not { } row || !HuntMacroWorldName.IsValid(row.WorldID, row.WorldName)) return null;
        var place = Place(row);
        if (UnsafeText(row.Name) || UnsafeText(place)) return null;
        var when = times.TryGetValue(row, out var time)
            ? $"ET {Et(time.Minute)}（本地 {Local(time, now)}）开怪" : "开怪时间未定";
        return $"/sh 【<记录服务器>】{place} · <名字>　{when}";
    }

    private static bool UnsafeText(string text) => string.IsNullOrWhiteSpace(text) ||
        text.Any(c => char.IsControl(c) || c is '<' or '>' or '\u2028' or '\u2029');
    private static string Et(int minute) => FormattableString.Invariant($"{minute / 60:00}:{minute % 60:00}");
    private static string Local(Schedule time, DateTimeOffset now) =>
        time.Due.ToLocalTime().ToString(time.Due.LocalDateTime.Date == now.LocalDateTime.Date ? "HH:mm" : "MM-dd HH:mm", CultureInfo.InvariantCulture);
    private static string Describe(HuntTrainMob row) => $"{row.WorldName} · {row.Name} · {Place(row)}";
    private static string Place(HuntTrainMob row)
    {
        var map = MapHelpers.GetMapName(row.TerritoryID);
        if (string.IsNullOrWhiteSpace(map) || map == "未知地区") map = row.MapName;
        return row.Instance == 0 ? map : $"{map} {row.Instance}线";
    }
}
