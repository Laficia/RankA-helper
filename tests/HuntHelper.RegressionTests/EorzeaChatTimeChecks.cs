using HuntHelper.Utilities;
using HuntHelper.Managers;
using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;

internal static class EorzeaChatTimeChecks
{
    internal static (string Name, Action Run)[] Tests =>
    [
        ("ET chat accepts full-width and ASCII times and deduplicates in message order", Parse),
        ("ET chat skips unrelated numbers, invalid clock values and embedded English words", Reject),
        ("ET schedules the current minute now and passed minutes on the next 70-minute cycle", Schedule),
        ("Manual ET converter accepts marked and unmarked clocks and returns the next local time across midnight", ManualInput),
        ("Manual ET converter rejects incomplete, invalid or multiple times and clears an empty result", InvalidInput),
        ("ET formats the target in local time and marks the new date at midnight", LocalDate),
        ("Reported ET12：00 and spaced chat forms produce one compact local time annotation", ReportedLinkshellMessage),
        ("ET1200 and localized ET glyphs accept compact, colon and full-width clock times", CompactAndIcons),
        ("A standalone ET glyph reports the current ET and local clock at the message timestamp", StandaloneIcon),
        ("ET annotates the original CWLS row locally with its map payload and supports a private Echo test", SameChatLine),
        ("ET1200 and boxed clock messages annotate the original row exactly once", AnnotateGameClocks),
    ];

    private static void ManualInput()
    {
        var now = DateTimeOffset.UnixEpoch.AddHours(15).AddMinutes(50);
        var zone = TimeZoneInfo.CreateCustomTimeZone("CN", TimeSpan.FromHours(8), "CN", "CN");
        foreach (var text in new[] { "  ET 07:00 ", "７：００", "７００", "07：00", "ＥＴ０７００", "\uE0DB0700" })
            if (EorzeaChatTime.FormatInput(text, now, zone) != "ET 07:00 → 本地 01-02 00:40")
                throw new Exception($"Incorrect local date or time for {text}");
        if (EorzeaChatTime.FormatInput("0000", DateTimeOffset.UnixEpoch, zone) != "ET 00:00 → 本地 08:00")
            throw new Exception("Current ET minute should use the current local time");
    }

    private static void InvalidInput()
    {
        var now = DateTimeOffset.UnixEpoch;
        foreach (var text in new[] { "24:00", "1260", "ET", "12:", "ET12:00 ET13:00", "12345", "test 1200", "12:00am", "12:00," })
            if (EorzeaChatTime.FormatInput(text, now, TimeZoneInfo.Utc) != "请输入有效时间（00:00～23:59）。")
                throw new Exception($"Invalid ET input was accepted: {text}");
        if (EorzeaChatTime.FormatInput("  ", now, TimeZoneInfo.Utc) != "")
            throw new Exception("Empty input retained a calculated time");
    }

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

    private static void ReportedLinkshellMessage()
    {
        var received = DateTimeOffset.UnixEpoch.AddSeconds(4200 * 321L);
        foreach (var text in new[] { "ET12：00", "ET 12 : 00", "ET\u202f12:\u00a000" })
        {
            var times = EorzeaChatTime.ParseMinutes(text);
            if (!times.SequenceEqual(new[] { 720 }) ||
                EorzeaChatTime.Format(times, received, TimeZoneInfo.Utc) != "本地 15:05")
                throw new Exception($"Unexpected linkshell conversion for {text}");
        }
    }

    private static void CompactAndIcons()
    {
        foreach (var marker in new[] { "ET", "\uE0D2", "\uE0D5", "\uE0D8", "\uE0DB" })
        {
            string msg = $"{marker}1200、{marker} 930、{marker}２３５９、{marker} ００：００、{marker}12:00";
            if (!EorzeaChatTime.ParseMinutes(msg).SequenceEqual(new[] { 720, 570, 1439, 0 }))
                throw new Exception($"Invalid times for marker {marker}");
        }

        if (!EorzeaChatTime.ParseMinutes("集合ＥＴ１２００").SequenceEqual(new[] { 720 }))
            throw new Exception("Full-width ET1200 not recognized");
        foreach (var text in new[] {
            "NET1200", "ET12000", "ET1260", "ET 2400", "ET99", "ET12 00", "ET12:00 : 05",
            "ET1200pm", "\uE0DB2460", "\uE0DB00000", "\uE0D01200", "\uE0D11200",
            "\uE0D912:00", "\uE0DA12:00", "艾1200", "单纯数字1200" })
        {
            if (EorzeaChatTime.ParseMinutes(text).Count != 0)
                throw new Exception($"Unexpected ET time in {text}");
        }
    }

    private static void StandaloneIcon()
    {
        foreach (var text in new[] { "\uE0D2", " \uE0DB　", "\uE0D5", "\uE0D8" })
            if (!EorzeaChatTime.IsStandaloneEtIcon(text) || EorzeaChatTime.ParseMinutes(text).Count != 0)
                throw new Exception($"Not recognized as a standalone ET glyph: {text}");

        foreach (var other in new[] { "ET", "艾", "\uE0DB1200", "\uE0DB2460", "看\uE0D2", "\uE0D2\uE0D2", "\uE0D1", "\uE0D9", "\uE0DA", "" })
            if (EorzeaChatTime.IsStandaloneEtIcon(other))
                throw new Exception($"Invalid standalone ET glyph: {other}");

        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
        var start = DateTimeOffset.UnixEpoch;
        if (EorzeaChatTime.FormatCurrent(start.AddSeconds(2100), zone) != "当前 ET 12:00 · 本地 08:35" ||
            EorzeaChatTime.FormatCurrent(start.AddSeconds(4200).AddTicks(-1), zone) != "当前 ET 23:59 · 本地 09:09" ||
            EorzeaChatTime.FormatCurrent(start.AddSeconds(4200), zone) != "当前 ET 00:00 · 本地 09:10")
            throw new Exception("Wrong clocks for a standalone ET glyph");
    }

    private sealed class ChatHost : IChatGui
    {
        public event Action<IHandleableChatMessage>? CheckMessageHandled;
        public void Show(IHandleableChatMessage message) => CheckMessageHandled?.Invoke(message);
        public void Print(SeString _) => throw new Exception("ET output must stay on the original chat line");
    }

    private sealed class ChatLine(XivChatType kind, SeString body) : IHandleableChatMessage
    {
        public XivChatType LogKind => kind;
        public SeString Sender { get; } = new();
        public SeString OriginalMessage => body;
        public SeString Message { get; set; } = body;
    }

    private static void SameChatLine()
    {
        var host = new ChatHost();
        var body = new SeString();
        var link = new MapLinkPayload(134, 30, 8, 12);
        body.Payloads.Add(new TextPayload("ET12：00"));
        body.Payloads.Add(link);
        var suffix = " 〔" + EorzeaChatTime.Format([720], DateTimeOffset.FromUnixTimeSeconds(4200 * 321), TimeZoneInfo.Local) + "〕";
        using (var clock = new EorzeaChatClock(host))
        {
            foreach (var channel in new[] { XivChatType.CrossLinkShell1, XivChatType.Echo })
            {
                var line = new ChatLine(channel, body);
                host.Show(line);
                host.Show(line);
                if (line.Message.TextValue != "ET12：00" + suffix || line.Message.Payloads.Count != 3 ||
                    !ReferenceEquals(line.Message.Payloads[1], link) || line.OriginalMessage.TextValue != "ET12：00")
                    throw new Exception("Original channel text/link or a single ET suffix was lost");
            }
            var unrelated = new ChatLine(XivChatType.ErrorMessage, body);
            host.Show(unrelated);
            if (!ReferenceEquals(body, unrelated.Message)) throw new Exception("Unexpected system message annotation");
        }
        var afterDispose = new ChatLine(XivChatType.CrossLinkShell1, body);
        host.Show(afterDispose);
        if (!ReferenceEquals(body, afterDispose.Message)) throw new Exception("ET hook survived unload");
    }

    private static void AnnotateGameClocks()
    {
        var host = new ChatHost();
        var time = DateTimeOffset.FromUnixTimeSeconds(4200 * 321);
        string current = EorzeaChatTime.FormatCurrent(time, TimeZoneInfo.Local);
        string noon = EorzeaChatTime.Format([720], time, TimeZoneInfo.Local);
        using var clock = new EorzeaChatClock(host);
        foreach (var (input, annotation) in new[] {
            ("ET1200", noon), ("\uE0D2 1200", noon), ("\uE0DB１２：００", noon),
            ("\uE0D2", current), (" \uE0DB ", current),
            ("\uE0DA", ""), ("\uE0D11200", ""), ("\uE0DB2460", "") })
        {
            var body = new SeString();
            body.Payloads.Add(new TextPayload(input));
            var line = new ChatLine(XivChatType.CrossLinkShell1, body);
            host.Show(line);
            host.Show(line);
            var expected = annotation.Length == 0 ? input : input + $" 〔{annotation}〕";
            if (line.Message.TextValue != expected || line.OriginalMessage.TextValue != input)
                throw new Exception($"Wrong chat annotation for {input}");
        }
    }
}
