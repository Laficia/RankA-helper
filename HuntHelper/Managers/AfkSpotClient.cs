using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace HuntHelper.Managers;

public enum AfkSpotStage { Forced, Open, Soon }

public sealed record AfkHuntDefinition(
    string HuntKey,
    string NameCn,
    string ZoneCn,
    string Expansion,
    uint TerritoryId,
    uint MapId,
    uint MobId,
    double MinHours = 84.0,
    double MaxHours = 132.0);

public sealed record AfkSpotPointCoord(int Id, float X, float Y);

public sealed record AfkSpotWorldEntry(
    string DataCenter,
    string WorldName,
    AfkSpotStage Stage,
    int Percent,
    string Tag,
    string ShortTag,
    string SubText,
    long RemainingToOpenSec,
    int GreenCount,
    int[] GreenPointIds);

public sealed record AfkSpotActivePoint(
    int Id,
    float X,
    float Y,
    IReadOnlyList<AfkSpotWorldEntry> Worlds);

public sealed record AfkSpotMultiPointWorld(
    string DataCenter,
    string WorldName,
    AfkSpotStage Stage,
    string ShortTag,
    int GreenCount,
    int[] PointIds);

public sealed record AfkSpotZoneBlock(
    AfkHuntDefinition Hunt,
    float GridDimension,
    IReadOnlyList<AfkSpotPointCoord> AllValidPoints,
    IReadOnlyList<AfkSpotActivePoint> ActivePoints,
    IReadOnlyList<AfkSpotMultiPointWorld> MultiPointWorlds,
    int OpenWorldCount,
    int ForcedWorldCount,
    int SoonWorldCount,
    IReadOnlyList<AfkSpotNearestPreview>? CoolingWorlds = null,
    IReadOnlyList<AfkSpotWorldEntry>? UnmappedOpenWorlds = null)
{
    public IReadOnlyList<AfkSpotNearestPreview> CoolingList => CoolingWorlds ?? Array.Empty<AfkSpotNearestPreview>();
    public IReadOnlyList<AfkSpotWorldEntry> UnmappedOpenList => UnmappedOpenWorlds ?? Array.Empty<AfkSpotWorldEntry>();
}

public sealed record AfkSpotNearestPreview(
    string DataCenter,
    string WorldName,
    string ZoneCn,
    string NameCn,
    DateTimeOffset OpensAt,
    long RemainingSec);

public sealed record AfkSpotSnapshot(
    DateTimeOffset FetchedAt,
    string DcScope,
    bool IncludeSoon,
    IReadOnlyList<AfkSpotZoneBlock> Blocks,
    IReadOnlyList<AfkSpotNearestPreview> Nearest,
    string? WarningNote = null,
    string? SourceSummary = null);

/// <summary>
/// Bear-first, Nest-fallback client for CN AFK S-rank spawn points (Ihnuxokiy / Burfurlur / Aglaope).
/// Shares the 5-minute BucketFeedCache with polite rate-limit protection for both upstream services.
/// </summary>
public sealed class AfkSpotClient : IDisposable
{
    public const string DefaultBaseUrl = NestDirectSpotService.DefaultNestBaseUrl;
    public const long SoonWindowSeconds = 3 * 3600;

    public static readonly IReadOnlyList<string> DataCenters = ["豆豆柴", "猫小胖", "陆行鸟", "莫古力"];

    public static readonly IReadOnlyDictionary<string, string[]> DcWorlds = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["豆豆柴"] = ["太阳海岸", "水晶塔", "伊修加德", "银泪湖", "红茶川"],
        ["猫小胖"] = ["紫水栈桥", "延夏", "静语庄园", "摩杜纳", "海猫茶屋", "柔风海湾", "琥珀原"],
        ["陆行鸟"] = ["红玉海", "神意之地", "拉诺西亚", "幻影群岛", "萌芽池", "宇宙和音", "沃仙曦染", "晨曦王座"],
        ["莫古力"] = ["白银乡", "白金幻象", "神拳痕", "潮风亭", "旅人栈桥", "拂晓之间", "龙巢神殿", "梦羽宝境"],
    };

    public static readonly IReadOnlyList<AfkHuntDefinition> AfkHunts =
    [
        new("Ihnuxokiy", "伊努索奇", "克扎玛乌卡湿地", "7.0", 1188, 858, 13444),
        new("Burfurlur the Canny", "布弗鲁", "迷津", "6.0", 956, 695, 10617),
        new("Aglaope", "阿格拉俄珀", "伊尔美格", "5.0", 816, 494, 8653),
    ];

    private static readonly Dictionary<string, string> WorldToDc = BuildWorldToDcMap();

    private static Dictionary<string, string> BuildWorldToDcMap()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in DcWorlds)
            foreach (var w in kv.Value)
                map[w] = kv.Key;
        return map;
    }

    public static string ResolveDataCenter(string worldName) =>
        !string.IsNullOrEmpty(worldName) && WorldToDc.TryGetValue(worldName, out var dc) ? dc : "";

    public static string DcShortBadge(string dc) => dc switch
    {
        "豆豆柴" => "狗",
        "猫小胖" => "猫",
        "陆行鸟" => "鸟",
        "莫古力" => "猪",
        _ => dc.Length > 0 ? dc[..1] : "?"
    };

    internal static string FormatDur(long seconds) =>
        BearRiftWindow.FormatDuration(TimeSpan.FromSeconds(Math.Max(0, seconds)));

    private readonly BucketFeedCache _cache;
    private readonly bool _ownsCache;
    private readonly NestDirectSpotService _direct;

    public AfkSpotClient(
        string baseUrl = DefaultBaseUrl,
        BucketFeedCache? sharedCache = null,
        Func<DateTimeOffset>? utcNow = null,
        string bearHuntMapUrl = NestDirectSpotService.DefaultBearHuntMapUrl)
    {
        var clock = utcNow ?? (() => DateTimeOffset.UtcNow);
        _ownsCache = sharedCache == null;
        _cache = sharedCache ?? new BucketFeedCache(utcNow: clock);
        _direct = new NestDirectSpotService(_cache, baseUrl, clock, bearHuntMapUrl);
    }

    public AfkSpotClient(
        HttpMessageHandler handler,
        string baseUrl = DefaultBaseUrl,
        Func<DateTimeOffset>? utcNow = null,
        string bearHuntMapUrl = NestDirectSpotService.DefaultBearHuntMapUrl)
    {
        var clock = utcNow ?? (() => DateTimeOffset.UtcNow);
        _ownsCache = true;
        _cache = new BucketFeedCache(handler, clock);
        _direct = new NestDirectSpotService(_cache, baseUrl, clock, bearHuntMapUrl);
    }

    public int GetRefreshCooldownSeconds() => _direct.GetAfkRefreshCooldownSeconds();

    public Task<AfkSpotSnapshot> FetchAsync(string dcFilter, bool includeSoon, CancellationToken token) =>
        FetchAsync(dcFilter, includeSoon, forceRefresh: false, token);

    public Task<AfkSpotSnapshot> FetchAsync(string dcFilter, bool includeSoon, bool forceRefresh, CancellationToken token) =>
        _direct.FetchAfkAsync(dcFilter, includeSoon, forceRefresh, token);

    public void Dispose()
    {
        if (_ownsCache) _cache.Dispose();
    }
}
