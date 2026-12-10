using HuntHelper.Utilities;

internal static class EorzeaChatTimeChecks
{
    internal static (string Name, Action Run)[] Tests =>
    [
        ("ET chat accepts full-width and ASCII times and deduplicates in message order", Parse),
        ("ET chat skips unrelated numbers, invalid clock values and embedded English words", Reject),
        ("ET schedules the current minute now and passed minutes on the next 70-minute cycle", Schedule),
        ("ET formats the target in local time and marks the new date at midnight", LocalDate),
    ];

    private static void Parse()
    {
        var minutes = EorzeaChatTime.ParseMinutes("集合ＥＴ　１０：００，et: 0:05、再报ET10:00和Et 23:59");
        if (!minutes.SequenceEqual(new[] { 600, 5, 1439 })) throw new Exception("Wrong ET mentions or order");
    }

    private static void Reject()
    {
        if (EorzeaChatTime.ParseMinutes("12:55 NET10:00 set 10:05 ET24:00 ET10:60 ET-2:40 ET1:705 ET10:00:45 ET9:00pm").Count != 0)
            throw new Exception("An invalid or unrelated time was converted");
    }

    private static void Schedule()
    {
        var start = DateTimeOffset.UnixEpoch.AddSeconds(4200 * 321L);
        if (EorzeaChatTime.NextOccurrence(600, start) != start.AddSeconds(1750) ||
            EorzeaChatTime.NextOccurrence(600, start.AddSeconds(1751)) != start.AddSeconds(1751) ||
            EorzeaChatTime.NextOccurrence(600, start.AddSeconds(1753)) != start.AddSeconds(5950) ||
            EorzeaChatTime.NextOccurrence(0, start.AddSeconds(4199)) != start.AddSeconds(4200))
            throw new Exception("Wrong occurrence within an ET day or at its boundary");
    }

    private static void LocalDate()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("CN", TimeSpan.FromHours(8), "CN", "CN");
        var now = DateTimeOffset.UnixEpoch.AddHours(15).AddMinutes(50);
        var text = EorzeaChatTime.Format(new[] { 0, 420 }, now, zone);
        if (text != "ET 00:00 → 本地 01-02 00:20，ET 07:00 → 本地 01-02 00:40")
            throw new Exception($"Unexpected local date or time: {text}");
    }
}
