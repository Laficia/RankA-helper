using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace HuntHelper.Utilities;

internal static partial class EorzeaChatTime
{
    private const int MinutesPerEtDay = 24 * 60;
    private const long TicksPerEtDay = 70 * TimeSpan.TicksPerMinute;

    // The game font has four localized ET glyphs. The last one displays as boxed 艾 on CN.
    private const string EtIcons = "\uE0D2\uE0D5\uE0D8\uE0DB";
    private const string Marker = @"(?:(?<![A-Za-z0-9_])ET|[" + EtIcons + @"])[\p{Zs}\t]*:?[\p{Zs}\t]*";
    private const string Clock = @"(?<hour>[01]?[0-9]|2[0-3])(?:[\p{Zs}\t]*:[\p{Zs}\t]*)?(?<minute>[0-5][0-9])";

    [GeneratedRegex(Marker + Clock + @"(?![A-Za-z0-9_]|[\p{Zs}\t]*:[\p{Zs}\t]*[0-9])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EtTimePattern();

    // Station scheduling accepts the in-game bracketed shout, independently of the chat annotation grammar.
    [GeneratedRegex(Marker + @"(?:【\s*" + Clock + @"\s*】|\[\s*" + Clock + @"\s*\]|" + Clock +
        @")(?![A-Za-z0-9_]|[\p{Zs}\t]*:[\p{Zs}\t]*[0-9])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PublicEtPattern();

    [GeneratedRegex(@"[?\r\n吗嗎么麼呢嘛]|多少|几点|幾點|何时|什么时候|请问|誰知|谁知|是不是|还是|或者|要不|能否|可否|" +
        @"暂定|待定|未定|没定|未确定|未确认|没确定|未安排|未知|不确定|尚未|可能|大概|也许|估计|左右|预计|如果|假如|" +
        @"不(?!要抢开)|别(?!抢开)|取消|作废|无效|错误|错了|改期|延后|推迟|暂停|撤回|勿开|未开|没开|当地时间|本地|现实时间|北京时间|" +
        @"[\uE0D0\uE0D3\uE0D6\uE0D9]|(?<![A-Za-z])(?:LT|not|no|never|cancel(?:led|ed)?|maybe|tbd|when|what|or)(?![A-Za-z])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UncertainOrLocalTimePattern();

    [GeneratedRegex(Marker + @"|(?<![0-9])(?:[0-9]{1,2}\s*:\s*[0-9]{2}|[0-9]{3,4})(?![0-9.%])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AdditionalClockPattern();

    [GeneratedRegex(@"\A(?:" + Marker + ")?" + Clock + @"\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SingleEtTimePattern();

    [GeneratedRegex(@"\A(?:(?:LT|\uE0D0)\s*:?\s*)?" + Clock + @"\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SingleLocalTimePattern();

    internal static string FormatInput(string input, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        if (!TryParseInput(input, out var minute)) return "请输入有效时间（00:00～23:59）。";
        return FormattableString.Invariant($"ET {minute / 60:00}:{minute % 60:00} → ") + Format([minute], now, zone);
    }

    internal static bool TryParseInput(string input, out int minute, bool local = false)
    {
        var pattern = local ? SingleLocalTimePattern() : SingleEtTimePattern();
        var match = pattern.Match(input.Normalize(NormalizationForm.FormKC).Trim());
        minute = match.Success ? ReadMinute(match) : 0;
        return match.Success;
    }

    private static int ReadMinute(Match match) =>
        int.Parse(match.Groups["hour"].ValueSpan, CultureInfo.InvariantCulture) * 60 +
        int.Parse(match.Groups["minute"].ValueSpan, CultureInfo.InvariantCulture);

    private static bool HasEtMarker(ref string text)
    {
        // Avoid normalizing ordinary chat. NFKC folds full-width ET, numerals, colon and spaces.
        if (text.AsSpan().IndexOfAnyInRange('！', '～') >= 0 || text.Contains('　'))
            text = text.Normalize(NormalizationForm.FormKC);
        return text.Contains("ET", StringComparison.OrdinalIgnoreCase) || text.AsSpan().IndexOfAny(EtIcons) >= 0;
    }

    internal static bool TryReadPublicAnnouncement(string text, out int minute)
    {
        minute = 0;
        if (!HasEtMarker(ref text)) return false;
        var match = PublicEtPattern().Match(text);
        if (!match.Success || UncertainOrLocalTimePattern().IsMatch(text)) return false;
        var other = AdditionalClockPattern();
        if (other.IsMatch(text.AsSpan(0, match.Index)) || other.IsMatch(text.AsSpan(match.Index + match.Length)))
            return false;
        minute = ReadMinute(match);
        return true;
    }

    internal static IReadOnlyList<int> ParseMinutes(string text)
    {
        if (!HasEtMarker(ref text)) return Array.Empty<int>();

        var times = new List<int>();
        foreach (Match match in EtTimePattern().Matches(text))
        {
            int target = ReadMinute(match);
            if (!times.Contains(target)) times.Add(target);
        }
        return times;
    }

    internal static bool IsStandaloneEtIcon(string text)
    {
        var marker = text.AsSpan().Trim();
        return marker.Length == 1 && EtIcons.Contains(marker[0]);
    }

    private static long ElapsedEtDayTicks(DateTimeOffset time)
    {
        // ET midnight repeats every 4,200 real seconds from Unix epoch.
        long unixTicks = time.UtcTicks - DateTimeOffset.UnixEpoch.Ticks;
        return (unixTicks % TicksPerEtDay + TicksPerEtDay) % TicksPerEtDay;
    }

    internal static string FormatCurrent(DateTimeOffset receivedAt, TimeZoneInfo zone)
    {
        long minute = ElapsedEtDayTicks(receivedAt) * MinutesPerEtDay / TicksPerEtDay;
        var local = TimeZoneInfo.ConvertTime(receivedAt, zone);
        return FormattableString.Invariant($"当前 ET {minute / 60:00}:{minute % 60:00} · 本地 {local:HH:mm}");
    }

    internal static DateTimeOffset NextOccurrence(int minuteOfDay, DateTimeOffset receivedAt)
    {
        long elapsed = ElapsedEtDayTicks(receivedAt);
        if (minuteOfDay == elapsed * MinutesPerEtDay / TicksPerEtDay) return receivedAt;

        long target = (minuteOfDay * TicksPerEtDay + MinutesPerEtDay - 1) / MinutesPerEtDay;
        long wait = (target - elapsed + TicksPerEtDay) % TicksPerEtDay;
        return receivedAt.AddTicks(wait);
    }

    internal static string Format(IReadOnlyList<int> times, DateTimeOffset receivedAt, TimeZoneInfo zone)
    {
        var today = TimeZoneInfo.ConvertTime(receivedAt, zone).Date;
        var parts = new List<string>(times.Count);
        foreach (int minutes in times)
        {
            var local = TimeZoneInfo.ConvertTime(NextOccurrence(minutes, receivedAt), zone);
            string clock = local.ToString(local.Date == today ? "HH:mm" : "MM-dd HH:mm", CultureInfo.InvariantCulture);
            if (times.Count == 1) return $"本地 {clock}";
            parts.Add(FormattableString.Invariant($"ET {minutes / 60:00}:{minutes % 60:00} → 本地 {clock}"));
        }
        return string.Join("，", parts);
    }
}
