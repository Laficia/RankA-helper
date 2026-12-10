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

    internal static IReadOnlyList<int> ParseMinutes(string text)
    {
        // Avoid normalizing ordinary chat. NFKC folds full-width ET, numerals, colon and spaces.
        if (text.AsSpan().IndexOfAnyInRange('！', '～') >= 0 || text.Contains('　'))
            text = text.Normalize(NormalizationForm.FormKC);
        if (!text.Contains("ET", StringComparison.OrdinalIgnoreCase) && text.AsSpan().IndexOfAny(EtIcons) < 0)
            return Array.Empty<int>();

        var times = new List<int>();
        foreach (Match match in EtTimePattern().Matches(text))
        {
            int hour = int.Parse(match.Groups["hour"].ValueSpan, CultureInfo.InvariantCulture);
            int minute = int.Parse(match.Groups["minute"].ValueSpan, CultureInfo.InvariantCulture);
            int target = hour * 60 + minute;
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
