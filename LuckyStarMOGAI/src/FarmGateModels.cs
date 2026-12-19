// LuckyStarMOGAI, 2026-12-20. AGPL-3.0-or-later.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;

namespace LuckyStar;

public sealed record FarmGateSpec(
    int FarmIndex,
    uint NameId,
    string EnglishName,
    string ChineseName,
    string TerritoryName,
    uint TerritoryId,
    string Expansion,
    double CooldownHours,
    double WindowHours,
    double MaintCooldownHours,
    double MaintWindowHours,
    string? ExtraHint = null);

public static class FarmGateSpecs
{
    public const string AllDcScope = "全大区";
    public static readonly string[] DcOrder = ["陆行鸟", "莫古力", "猫小胖", "豆豆柴"];
    public static readonly int[] DisplayOrder = [1, 2, 3, 0, 4, 5, 6];

    public static readonly FarmGateSpec[] All =
    [
        new(0, 5984,  "Okina",     "巨大鳐",     "红玉海",         613, "4.0", 84, 48, 50.4, 28.8, "需 ET 16-19 满月参考"),
        new(1, 10618, "Sphatika",  "颇胝迦",     "萨维奈岛",       957, "6.0", 84, 48, 50.4, 28.8),
        new(2, 10620, "Ruminator", "沉思之物",   "叹息海",         959, "6.0", 84, 48, 50.4, 28.8),
        new(3, 8890,  "Ixtab",     "伊休妲",     "拉凯提卡大森林", 817, "5.0", 84, 48, 50.4, 28.8),
        new(4, 5987,  "Udumbara",  "优昙婆罗花", "基拉巴尼亚边区", 612, "4.0", 84, 48, 50.4, 28.8),
        new(5, 4380,  "Leucrotta", "卢克洛塔",   "魔大陆阿济兹拉", 402, "3.0", 84, 48, 50.4, 28.8),
        new(6, 2961,  "Minhocao",  "蚓螈巨虫",   "北萨纳兰",       147, "2.0", 57, 6,  34.2, 4.8)
    ];

    public static readonly IReadOnlyDictionary<uint, FarmGateSpec> ByNameId =
        All.ToDictionary(s => s.NameId);

    public static readonly IReadOnlyDictionary<string, FarmGateSpec> ByEnglishName =
        All.ToDictionary(s => s.EnglishName, StringComparer.OrdinalIgnoreCase);

    public static readonly FarmGateWorldInfo[] DefaultCnWorlds =
    [
        // 陆行鸟 (8)
        new() { Name = "红玉海",   Label = "HongYuHai",        Dc = "陆行鸟" },
        new() { Name = "神意之地", Label = "ShenYiZhiDi",      Dc = "陆行鸟" },
        new() { Name = "拉诺西亚", Label = "LaNuoXiYa",        Dc = "陆行鸟" },
        new() { Name = "幻影群岛", Label = "HuanYingQunDao",   Dc = "陆行鸟" },
        new() { Name = "萌芽池",   Label = "MengYaChi",        Dc = "陆行鸟" },
        new() { Name = "宇宙和音", Label = "YuZhouHeYin",      Dc = "陆行鸟" },
        new() { Name = "沃仙曦染", Label = "WoXianXiRan",      Dc = "陆行鸟" },
        new() { Name = "晨曦王座", Label = "ChenXiWangZuo",    Dc = "陆行鸟" },
        // 莫古力 (8)
        new() { Name = "白银乡",   Label = "BaiYinXiang",      Dc = "莫古力" },
        new() { Name = "白金幻象", Label = "BaiJinHuanXiang",  Dc = "莫古力" },
        new() { Name = "神拳痕",   Label = "ShenQuanHen",      Dc = "莫古力" },
        new() { Name = "潮风亭",   Label = "ChaoFengTing",     Dc = "莫古力" },
        new() { Name = "旅人栈桥", Label = "LvRenZhanQiao",    Dc = "莫古力" },
        new() { Name = "拂晓之间", Label = "FuXiaoZhiJian",    Dc = "莫古力" },
        new() { Name = "龙巢神殿", Label = "LongChaoShenDian", Dc = "莫古力" },
        new() { Name = "梦羽宝境", Label = "MengYuBaoJing",    Dc = "莫古力" },
        // 猫小胖 (7)
        new() { Name = "紫水栈桥", Label = "ZiShuiZhanQiao",   Dc = "猫小胖" },
        new() { Name = "延夏",     Label = "YanXia",           Dc = "猫小胖" },
        new() { Name = "静语庄园", Label = "JingYuZhuangYuan", Dc = "猫小胖" },
        new() { Name = "摩杜纳",   Label = "MoDuNa",           Dc = "猫小胖" },
        new() { Name = "海猫茶屋", Label = "HaiMaoChaWu",      Dc = "猫小胖" },
        new() { Name = "柔风海湾", Label = "RouFengHaiWan",    Dc = "猫小胖" },
        new() { Name = "琥珀原",   Label = "HuPoYuan",         Dc = "猫小胖" },
        // 豆豆柴 (5)
        new() { Name = "水晶塔",   Label = "ShuiJingTa",       Dc = "豆豆柴" },
        new() { Name = "银泪湖",   Label = "YinLeiHu",         Dc = "豆豆柴" },
        new() { Name = "太阳海岸", Label = "TaiYangHaiAn",     Dc = "豆豆柴" },
        new() { Name = "伊修加德", Label = "YiXiuJiaDe",       Dc = "豆豆柴" },
        new() { Name = "红茶川",   Label = "HongChaChuan",     Dc = "豆豆柴" }
    ];

    private static readonly Dictionary<string, string> WorldToDc =
        DefaultCnWorlds.ToDictionary(w => w.Name, w => w.Dc, StringComparer.Ordinal);

    private static readonly Dictionary<string, int> WorldOrderIndex =
        DefaultCnWorlds.Select((w, i) => (w.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.Ordinal);

    private static readonly Dictionary<int, int> MobDisplayRank =
        DisplayOrder.Select((farmIdx, rank) => (farmIdx, rank)).ToDictionary(x => x.farmIdx, x => x.rank);

    public static FarmGateSpec? Match(uint id, string? englishName)
    {
        if (id != 0 && ByNameId.TryGetValue(id, out var byId)) return byId;
        if (!string.IsNullOrWhiteSpace(englishName) && ByEnglishName.TryGetValue(englishName.Trim(), out var byEn)) return byEn;
        return null;
    }

    public static string DcOfWorld(string? worldName) =>
        !string.IsNullOrWhiteSpace(worldName) && WorldToDc.TryGetValue(worldName.Trim(), out var dc) ? dc : "";

    public static string DcShortBadge(string dc) => dc switch
    {
        "陆行鸟" => "鸟",
        "莫古力" => "猪",
        "猫小胖" => "猫",
        "豆豆柴" => "狗",
        _ => string.IsNullOrEmpty(dc) ? "?" : dc[..1]
    };

    public static int DcRank(string dc)
    {
        var idx = Array.IndexOf(DcOrder, dc);
        return idx >= 0 ? idx : 99;
    }

    public static int WorldRank(string worldName) =>
        WorldOrderIndex.TryGetValue(worldName, out var idx) ? idx : 999;

    public static int MobRank(int farmIndex) =>
        MobDisplayRank.TryGetValue(farmIndex, out var rank) ? rank : 99;

    public static FarmGateWorldInfo[] WorldsInScope(string dcScope)
    {
        if (string.IsNullOrWhiteSpace(dcScope) || string.Equals(dcScope, AllDcScope, StringComparison.Ordinal))
            return DefaultCnWorlds;
        return DefaultCnWorlds.Where(w => string.Equals(w.Dc, dcScope, StringComparison.Ordinal)).ToArray();
    }

    public static string[] WorldNamesInScope(string dcScope) =>
        WorldsInScope(dcScope).Select(w => w.Name).ToArray();
}

public sealed class FarmGateWorldInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public string Dc { get; set; } = "";
}

public sealed class FarmGateTimerRecord
{
    public int Instance { get; set; } = 1;
    public string Anchor { get; set; } = "kill";
    public long AnchorAtUnix { get; set; }
    public long LastKilledAtUnix { get; set; }
    public long WindowStartUnix { get; set; }
    public long WindowEndUnix { get; set; }
}

public sealed class FarmGateMobWorldEntry
{
    public string WorldName { get; set; } = "";
    public int InstanceCount { get; set; } = 1;
    public List<FarmGateTimerRecord> Timers { get; set; } = [];
}

public sealed class FarmGateCacheData
{
    public int SchemaVersion { get; set; } = 1;
    public string Source { get; set; } = "";
    public long FetchedAtUnix { get; set; }
    public long ServerNowUnix { get; set; }
    public List<FarmGateWorldInfo> Worlds { get; set; } = [];
    public Dictionary<uint, Dictionary<string, FarmGateMobWorldEntry>> Mobs { get; set; } = [];
}

public enum FarmGateStatus
{
    Unknown,
    Cooldown,
    Open,
    OpenFull
}

public readonly record struct FarmGateEvaluation(
    FarmGateStatus Status,
    int Instance,
    bool IsReboot,
    double Percent,
    long RemainingSeconds,
    long LastKilledAtUnix,
    long WindowStartUnix,
    long WindowEndUnix)
{
    public const long SoonThresholdSeconds = 3 * 3600;

    public bool IsSoon3h => Status == FarmGateStatus.Cooldown && RemainingSeconds > 0 && RemainingSeconds <= SoonThresholdSeconds;

    public string StatusLabel => Status switch
    {
        FarmGateStatus.OpenFull => "强制 100%",
        FarmGateStatus.Open => $"进闸 {Math.Round(Percent):F0}%",
        FarmGateStatus.Cooldown when IsSoon3h => "3h内进闸",
        FarmGateStatus.Cooldown => "冷却中",
        _ => "未同步"
    };

    public string DetailText => Status switch
    {
        FarmGateStatus.OpenFull => "已满开 · 可随时触发",
        FarmGateStatus.Open => $"距满开 {FarmGateEvaluator.FormatCompactDuration(RemainingSeconds)}",
        FarmGateStatus.Cooldown => $"{FarmGateEvaluator.FormatCompactDuration(RemainingSeconds)}后进闸",
        _ => "点击刷新获取"
    };
}

public readonly record struct FarmGateRowItem(
    FarmGateSpec Spec,
    string Dc,
    string WorldName,
    bool MultiInstance,
    FarmGateTimerRecord? RawTimer,
    FarmGateEvaluation Eval);

public readonly record struct FarmGateSummaryCounts(
    int FullOpen,
    int Open,
    int Soon3h,
    int Cooldown,
    int Unknown)
{
    public int TotalOpen => FullOpen + Open;
    public int TotalClosed => Soon3h + Cooldown;
}

public enum FarmGateSortMode
{
    Urgency,
    Server,
    Mob
}

public readonly record struct OkinaMoonInfo(int EorzeaDay, int EorzeaHour, int EorzeaMinute, bool IsFullMoon)
{
    public string Summary => IsFullMoon
        ? $"ET 第 {EorzeaDay} 日 {EorzeaHour:00}:{EorzeaMinute:00}（满月窗口中）"
        : $"ET 第 {EorzeaDay} 日 {EorzeaHour:00}:{EorzeaMinute:00}（非满月 · 16-19日满月）";
}

public static class FarmGateQuery
{
    public static List<FarmGateRowItem> BuildRows(
        FarmGateCacheData? cache,
        string dcScope,
        uint? onlyMobNameId,
        long nowUnix)
    {
        var worlds = FarmGateSpecs.WorldsInScope(dcScope);
        var specs = onlyMobNameId is { } id && FarmGateSpecs.ByNameId.TryGetValue(id, out var single)
            ? [single]
            : FarmGateSpecs.DisplayOrder.Select(i => FarmGateSpecs.All[i]).ToArray();

        var result = new List<FarmGateRowItem>(worlds.Length * specs.Length);
        foreach (var spec in specs)
        {
            Dictionary<string, FarmGateMobWorldEntry>? byWorld = null;
            cache?.Mobs.TryGetValue(spec.NameId, out byWorld);

            foreach (var world in worlds)
            {
                if (byWorld != null && byWorld.TryGetValue(world.Name, out var entry) && entry.Timers.Count > 0)
                {
                    var multi = entry.Timers.Count > 1 || entry.InstanceCount > 1;
                    foreach (var timer in entry.Timers)
                    {
                        var eval = FarmGateEvaluator.Evaluate(timer, nowUnix);
                        result.Add(new(spec, world.Dc, world.Name, multi, timer, eval));
                    }
                }
                else
                {
                    var eval = FarmGateEvaluator.Evaluate(null, nowUnix);
                    result.Add(new(spec, world.Dc, world.Name, false, null, eval));
                }
            }
        }
        return result;
    }

    public static FarmGateSummaryCounts Summarize(IEnumerable<FarmGateRowItem> rows)
    {
        int full = 0, open = 0, soon = 0, cd = 0, unk = 0;
        foreach (var row in rows)
        {
            switch (row.Eval.Status)
            {
                case FarmGateStatus.OpenFull: full++; break;
                case FarmGateStatus.Open: open++; break;
                case FarmGateStatus.Cooldown when row.Eval.IsSoon3h: soon++; break;
                case FarmGateStatus.Cooldown: cd++; break;
                default: unk++; break;
            }
        }
        return new(full, open, soon, cd, unk);
    }

    public static void Sort(List<FarmGateRowItem> rows, FarmGateSortMode mode)
    {
        rows.Sort((a, b) => mode switch
        {
            FarmGateSortMode.Server => CompareByServer(a, b),
            FarmGateSortMode.Mob => CompareByMob(a, b),
            _ => CompareByUrgency(a, b)
        });
    }

    private static int StatusPriority(FarmGateEvaluation eval) => eval.Status switch
    {
        FarmGateStatus.OpenFull => 0,
        FarmGateStatus.Open => 1,
        FarmGateStatus.Cooldown when eval.IsSoon3h => 2,
        FarmGateStatus.Cooldown => 3,
        _ => 4
    };

    private static int CompareByUrgency(FarmGateRowItem a, FarmGateRowItem b)
    {
        var pa = StatusPriority(a.Eval);
        var pb = StatusPriority(b.Eval);
        if (pa != pb) return pa.CompareTo(pb);

        if (a.Eval.Status == FarmGateStatus.Open)
        {
            var pctCmp = b.Eval.Percent.CompareTo(a.Eval.Percent);
            if (pctCmp != 0) return pctCmp;
        }
        else if (a.Eval.Status == FarmGateStatus.Cooldown)
        {
            var remCmp = a.Eval.RemainingSeconds.CompareTo(b.Eval.RemainingSeconds);
            if (remCmp != 0) return remCmp;
        }

        var dcCmp = FarmGateSpecs.DcRank(a.Dc).CompareTo(FarmGateSpecs.DcRank(b.Dc));
        if (dcCmp != 0) return dcCmp;
        var wCmp = FarmGateSpecs.WorldRank(a.WorldName).CompareTo(FarmGateSpecs.WorldRank(b.WorldName));
        if (wCmp != 0) return wCmp;
        var mCmp = FarmGateSpecs.MobRank(a.Spec.FarmIndex).CompareTo(FarmGateSpecs.MobRank(b.Spec.FarmIndex));
        if (mCmp != 0) return mCmp;
        return a.Eval.Instance.CompareTo(b.Eval.Instance);
    }

    private static int CompareByServer(FarmGateRowItem a, FarmGateRowItem b)
    {
        var dcCmp = FarmGateSpecs.DcRank(a.Dc).CompareTo(FarmGateSpecs.DcRank(b.Dc));
        if (dcCmp != 0) return dcCmp;
        var wCmp = FarmGateSpecs.WorldRank(a.WorldName).CompareTo(FarmGateSpecs.WorldRank(b.WorldName));
        if (wCmp != 0) return wCmp;
        return CompareByUrgency(a, b);
    }

    private static int CompareByMob(FarmGateRowItem a, FarmGateRowItem b)
    {
        var mCmp = FarmGateSpecs.MobRank(a.Spec.FarmIndex).CompareTo(FarmGateSpecs.MobRank(b.Spec.FarmIndex));
        if (mCmp != 0) return mCmp;
        return CompareByUrgency(a, b);
    }
}

public static class FarmGateEvaluator
{
    public static FarmGateEvaluation Evaluate(FarmGateTimerRecord? record, long nowUnix)
    {
        if (record == null || record.WindowStartUnix <= 0 || record.WindowEndUnix <= record.WindowStartUnix)
            return new(FarmGateStatus.Unknown, record?.Instance ?? 1, false, 0, 0, record?.LastKilledAtUnix ?? 0, 0, 0);

        var isReboot = string.Equals(record.Anchor, "reboot", StringComparison.OrdinalIgnoreCase);
        if (nowUnix < record.WindowStartUnix)
        {
            return new(
                FarmGateStatus.Cooldown,
                Math.Max(1, record.Instance),
                isReboot,
                0,
                record.WindowStartUnix - nowUnix,
                record.LastKilledAtUnix,
                record.WindowStartUnix,
                record.WindowEndUnix);
        }

        var duration = (double)(record.WindowEndUnix - record.WindowStartUnix);
        var elapsed = (double)(nowUnix - record.WindowStartUnix);
        var ratio = Math.Clamp(elapsed / duration, 0.0, 1.0);
        if (nowUnix >= record.WindowEndUnix)
        {
            return new(
                FarmGateStatus.OpenFull,
                Math.Max(1, record.Instance),
                isReboot,
                100.0,
                0,
                record.LastKilledAtUnix,
                record.WindowStartUnix,
                record.WindowEndUnix);
        }

        return new(
            FarmGateStatus.Open,
            Math.Max(1, record.Instance),
            isReboot,
            ratio * 100.0,
            record.WindowEndUnix - nowUnix,
            record.LastKilledAtUnix,
            record.WindowStartUnix,
            record.WindowEndUnix);
    }

    public static (long WindowStartUnix, long WindowEndUnix) ComputeWindowFromAnchor(FarmGateSpec spec, long anchorUnix, bool isReboot)
    {
        if (anchorUnix <= 0) return (0, 0);
        var cd = isReboot ? spec.MaintCooldownHours : spec.CooldownHours;
        var win = isReboot ? spec.MaintWindowHours : spec.WindowHours;
        var start = anchorUnix + (long)Math.Round(cd * 3600.0);
        var end = start + (long)Math.Round(win * 3600.0);
        return (start, end);
    }

    public static OkinaMoonInfo EvaluateOkinaMoon(long nowUnix)
    {
        var etSec = nowUnix * 144 / 7;
        var day = (int)((etSec / 86400) % 32) + 1;
        var hour = (int)((etSec / 3600) % 24);
        var minute = (int)((etSec / 60) % 60);
        return new(day, hour, minute, day is >= 16 and <= 19);
    }

    public static string FormatDuration(long totalSeconds)
    {
        if (totalSeconds <= 0) return "0分";
        var days = totalSeconds / 86400;
        var hours = (totalSeconds % 86400) / 3600;
        var mins = (totalSeconds % 3600) / 60;
        if (days > 0) return $"{days}天{hours:00}小时";
        if (hours > 0) return $"{hours}小时{mins:00}分";
        if (mins > 0) return $"{mins}分{totalSeconds % 60:00}秒";
        return $"{totalSeconds}秒";
    }

    public static string FormatCompactDuration(long totalSeconds)
    {
        if (totalSeconds <= 0) return "0m";
        var days = totalSeconds / 86400;
        var hours = (totalSeconds % 86400) / 3600;
        var mins = (totalSeconds % 3600) / 60;
        if (days > 0) return $"{days}d{hours:00}h";
        if (hours > 0) return $"{hours}h{mins:00}m";
        if (mins > 0) return $"{mins}m";
        return $"{totalSeconds}s";
    }

    public static string FormatShortClock(long unix, long nowUnix)
    {
        try
        {
            var target = DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime();
            var now = DateTimeOffset.FromUnixTimeSeconds(nowUnix).ToLocalTime();
            var dayDiff = (target.Date - now.Date).Days;
            var prefix = dayDiff switch
            {
                0 => "今日",
                1 => "明日",
                2 => "后日",
                _ => target.ToString("MM-dd", CultureInfo.InvariantCulture)
            };
            return $"{prefix} {target:HH:mm}";
        }
        catch { return "-"; }
    }

    public static string FormatAge(long fetchedAtUnix, long nowUnix)
    {
        if (fetchedAtUnix <= 0) return "未同步";
        var age = Math.Max(0, nowUnix - fetchedAtUnix);
        if (age < 60) return "刚刚";
        if (age < 3600) return $"{age / 60} 分钟前";
        if (age < 86400) return $"{age / 3600} 小时前";
        return $"{age / 86400} 天前";
    }
}

/// <summary>
/// Strict client-side rate limiter to avoid burdening public community trackers.
/// Manual-only refresh, minimum 5-minute cooldown, and 5-minute failure/Retry-After backoff.
/// </summary>
public sealed class FarmGatePolicy
{
    public const long MinCooldownSeconds = 300;
    public const long MaxBackoffSeconds = 3600;

    public long NextAllowedUnix { get; private set; }
    public long LastSuccessUnix { get; private set; }

    public void SeedFromCache(long fetchedAtUnix)
    {
        if (fetchedAtUnix > LastSuccessUnix) LastSuccessUnix = fetchedAtUnix;
        var cooldownUntil = fetchedAtUnix + MinCooldownSeconds;
        if (cooldownUntil > NextAllowedUnix) NextAllowedUnix = cooldownUntil;
    }

    public bool CanRefresh(long nowUnix, out long waitSeconds)
    {
        if (nowUnix < NextAllowedUnix)
        {
            waitSeconds = NextAllowedUnix - nowUnix;
            return false;
        }
        waitSeconds = 0;
        return true;
    }

    public void RecordAttempt(long nowUnix)
    {
        var until = nowUnix + MinCooldownSeconds;
        if (until > NextAllowedUnix) NextAllowedUnix = until;
    }

    public void RecordSuccess(long nowUnix)
    {
        LastSuccessUnix = nowUnix;
        NextAllowedUnix = nowUnix + MinCooldownSeconds;
    }

    public void RecordFailure(long nowUnix, long? retryAfterSeconds = null)
    {
        var backoff = Math.Clamp(retryAfterSeconds ?? MinCooldownSeconds, MinCooldownSeconds, MaxBackoffSeconds);
        NextAllowedUnix = nowUnix + backoff;
    }
}

public static class FarmGateParser
{
    public static FarmGateCacheData ParseNest(JsonElement root, long fetchedAtUnix)
    {
        var cache = new FarmGateCacheData
        {
            SchemaVersion = 1,
            Source = "雀巢公开源（备用）",
            FetchedAtUnix = fetchedAtUnix,
            ServerNowUnix = TryParseIsoUnix(root, "now") is { } serverNow ? serverNow : fetchedAtUnix
        };

        if (root.TryGetProperty("worlds", out var worldsEl) && worldsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var w in worldsEl.EnumerateArray())
            {
                var name = GetString(w, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;
                cache.Worlds.Add(new FarmGateWorldInfo
                {
                    Id = GetInt(w, "id"),
                    Name = name,
                    Label = GetString(w, "label"),
                    Dc = GetString(w, "dc")
                });
            }
        }

        if (!root.TryGetProperty("results", out var resultsEl) || resultsEl.ValueKind != JsonValueKind.Array)
            return cache;

        foreach (var mob in resultsEl.EnumerateArray())
        {
            var id = GetUInt(mob, "id");
            string? enName = null;
            if (mob.TryGetProperty("names", out var namesEl) && namesEl.ValueKind == JsonValueKind.Object)
                enName = GetString(namesEl, "en");
            var spec = FarmGateSpecs.Match(id, enName);
            if (spec == null) continue;

            var byWorld = new Dictionary<string, FarmGateMobWorldEntry>(StringComparer.Ordinal);
            if (mob.TryGetProperty("worlds", out var mobWorlds) && mobWorlds.ValueKind == JsonValueKind.Array)
            {
                foreach (var mw in mobWorlds.EnumerateArray())
                {
                    var worldName = "";
                    if (mw.TryGetProperty("world", out var wObj) && wObj.ValueKind == JsonValueKind.Object)
                        worldName = GetString(wObj, "name");
                    if (string.IsNullOrWhiteSpace(worldName)) continue;

                    var entry = new FarmGateMobWorldEntry
                    {
                        WorldName = worldName,
                        InstanceCount = Math.Max(1, GetInt(mw, "instance_count", 1))
                    };

                    if (mw.TryGetProperty("timers", out var timersEl) && timersEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var t in timersEl.EnumerateArray())
                        {
                            var anchor = GetString(t, "anchor");
                            var isReboot = string.Equals(anchor, "reboot", StringComparison.OrdinalIgnoreCase);
                            var anchorAt = TryParseIsoUnix(t, "anchor_at") ?? 0;
                            var lastKilled = TryParseIsoUnix(t, "last_killed_at") ?? (isReboot ? 0 : anchorAt);
                            var winStart = TryParseIsoUnix(t, "window_start") ?? 0;
                            var winEnd = TryParseIsoUnix(t, "window_end") ?? 0;
                            if ((winStart <= 0 || winEnd <= winStart) && (anchorAt > 0 || lastKilled > 0))
                            {
                                var computed = FarmGateEvaluator.ComputeWindowFromAnchor(spec, anchorAt > 0 ? anchorAt : lastKilled, isReboot);
                                winStart = computed.WindowStartUnix;
                                winEnd = computed.WindowEndUnix;
                            }

                            entry.Timers.Add(new FarmGateTimerRecord
                            {
                                Instance = Math.Max(1, GetInt(t, "instance", 1)),
                                Anchor = string.IsNullOrWhiteSpace(anchor) ? "kill" : anchor,
                                AnchorAtUnix = anchorAt,
                                LastKilledAtUnix = lastKilled,
                                WindowStartUnix = winStart,
                                WindowEndUnix = winEnd
                            });
                        }
                    }

                    entry.Timers.Sort((a, b) => a.Instance.CompareTo(b.Instance));
                    byWorld[worldName] = entry;
                }
            }

            cache.Mobs[spec.NameId] = byWorld;
        }

        return cache;
    }

    public static FarmGateCacheData ParseBear(JsonElement root, string requestedWorld, long fetchedAtUnix, FarmGateCacheData? existing) =>
        ParseBear(root, string.IsNullOrWhiteSpace(requestedWorld) ? [] : [requestedWorld], fetchedAtUnix, existing);

    public static FarmGateCacheData ParseBear(JsonElement root, IReadOnlyCollection<string> requestedWorlds, long fetchedAtUnix, FarmGateCacheData? existing)
    {
        var cache = new FarmGateCacheData
        {
            SchemaVersion = 1,
            Source = "熊站公开源",
            FetchedAtUnix = fetchedAtUnix,
            ServerNowUnix = fetchedAtUnix,
            Worlds = existing?.Worlds.Select(w => new FarmGateWorldInfo { Id = w.Id, Name = w.Name, Label = w.Label, Dc = w.Dc }).ToList() ?? [],
            Mobs = existing?.Mobs.ToDictionary(
                kv => kv.Key,
                kv => new Dictionary<string, FarmGateMobWorldEntry>(kv.Value, StringComparer.Ordinal)) ?? []
        };

        var worldSet = new HashSet<string>(requestedWorlds.Where(w => !string.IsNullOrWhiteSpace(w)), StringComparer.Ordinal);
        foreach (var reqWorld in worldSet)
        {
            if (cache.Worlds.Any(w => w.Name == reqWorld)) continue;
            var def = FarmGateSpecs.DefaultCnWorlds.FirstOrDefault(w => w.Name == reqWorld);
            cache.Worlds.Add(new FarmGateWorldInfo { Name = reqWorld, Label = def?.Label ?? reqWorld, Dc = def?.Dc ?? "" });
        }

        if (!root.TryGetProperty("timers", out var timersEl) || timersEl.ValueKind != JsonValueKind.Array)
            return cache;

        var fallbackWorld = worldSet.Count == 1 ? worldSet.First() : "";

        // Deduplicate by (NameId, WorldName): keep latest timestamp, prefer isMaint on equal timestamps.
        var latest = new Dictionary<(uint NameId, string World), (FarmGateSpec Spec, long Timestamp, bool IsMaint)>();
        foreach (var item in timersEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var huntName = GetString(item, "huntName");
            var spec = FarmGateSpecs.Match(0, huntName);
            if (spec == null) continue;

            var worldName = GetString(item, "worldName");
            if (string.IsNullOrWhiteSpace(worldName)) worldName = fallbackWorld;
            if (string.IsNullOrWhiteSpace(worldName)) continue;
            if (worldSet.Count > 0 && !worldSet.Contains(worldName)) continue;

            var lastDeath = GetUnixSeconds(item, "lastDeathTime");
            if (lastDeath <= 0) continue;
            var isMaint = GetBool(item, "isMaint");
            var key = (spec.NameId, worldName);
            if (!latest.TryGetValue(key, out var prev) || lastDeath > prev.Timestamp || (lastDeath == prev.Timestamp && isMaint && !prev.IsMaint))
                latest[key] = (spec, lastDeath, isMaint);
        }

        foreach (var ((nameId, worldName), (spec, lastDeath, isMaint)) in latest)
        {
            var (winStart, winEnd) = FarmGateEvaluator.ComputeWindowFromAnchor(spec, lastDeath, isMaint);
            if (!cache.Mobs.TryGetValue(nameId, out var byWorld))
            {
                byWorld = new Dictionary<string, FarmGateMobWorldEntry>(StringComparer.Ordinal);
                cache.Mobs[nameId] = byWorld;
            }

            byWorld[worldName] = new FarmGateMobWorldEntry
            {
                WorldName = worldName,
                InstanceCount = 1,
                Timers =
                [
                    new FarmGateTimerRecord
                    {
                        Instance = 1,
                        Anchor = isMaint ? "reboot" : "kill",
                        AnchorAtUnix = lastDeath,
                        LastKilledAtUnix = isMaint ? 0 : lastDeath,
                        WindowStartUnix = winStart,
                        WindowEndUnix = winEnd
                    }
                ]
            };

            if (!cache.Worlds.Any(w => w.Name == worldName))
            {
                var def = FarmGateSpecs.DefaultCnWorlds.FirstOrDefault(w => w.Name == worldName);
                cache.Worlds.Add(new FarmGateWorldInfo { Name = worldName, Label = def?.Label ?? worldName, Dc = def?.Dc ?? "" });
            }
        }

        return cache;
    }

    public static string? ExtractBearCsrfToken(string html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(
            html,
            @"name=['""]csrfmiddlewaretoken['""][^>]*value=['""]([^'""]+)['""]|value=['""]([^'""]+)['""][^>]*name=['""]csrfmiddlewaretoken['""]",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var raw = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        return WebUtility.HtmlDecode(raw);
    }

    private static long? TryParseIsoUnix(JsonElement obj, string property)
    {
        if (!obj.TryGetProperty(property, out var el) || el.ValueKind != JsonValueKind.String) return null;
        var text = el.GetString();
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto))
            return dto.ToUnixTimeSeconds();
        return null;
    }

    private static string GetString(JsonElement obj, string property) =>
        obj.TryGetProperty(property, out var el) && el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : "";

    private static int GetInt(JsonElement obj, string property, int fallback = 0) =>
        obj.TryGetProperty(property, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var v) ? v : fallback;

    private static uint GetUInt(JsonElement obj, string property) =>
        obj.TryGetProperty(property, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetUInt32(out var v) ? v : 0;

    private static long GetUnixSeconds(JsonElement obj, string property)
    {
        if (!obj.TryGetProperty(property, out var el) || el.ValueKind != JsonValueKind.Number) return 0;
        if (!el.TryGetDouble(out var d) || !double.IsFinite(d) || d <= 0) return 0;
        if (d > 1_000_000_000_000d) d /= 1000.0;
        return (long)Math.Floor(d);
    }

    private static bool GetBool(JsonElement obj, string property) =>
        obj.TryGetProperty(property, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False && el.GetBoolean();
}
