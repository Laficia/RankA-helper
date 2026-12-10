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

    [GeneratedRegex(@"(?<![A-Za-z0-9_])ET[\p{Zs}\t]*:?[\p{Zs}\t]*(?<hour>[01]?[0-9]|2[0-3])[\p{Zs}\t]*:[\p{Zs}\t]*(?<minute>[0-5][0-9])(?![A-Za-z0-9_]|:[0-9])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EtTimePattern();

    internal static IReadOnlyList<int> ParseMinutes(string text)
    {
        // Avoid normalizing ordinary chat. NFKC folds full-width ET, numerals, colon and spaces.
        if (text.AsSpan().IndexOfAnyInRange('！', '～') >= 0 || text.Contains('　'))
            text = text.Normalize(NormalizationForm.FormKC);
        if (!text.Contains("ET", StringComparison.OrdinalIgnoreCase)) return Array.Empty<int>();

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

    internal static DateTimeOffset NextOccurrence(int minuteOfDay, DateTimeOffset receivedAt)
    {
        // ET midnight repeats every 4,200 real seconds from Unix epoch.
        long unixTicks = receivedAt.UtcTicks - DateTimeOffset.UnixEpoch.Ticks;
        long elapsed = (unixTicks % TicksPerEtDay + TicksPerEtDay) % TicksPerEtDay;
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
