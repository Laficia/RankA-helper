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
        ("ET formats the target in local time and marks the new date at midnight", LocalDate),
        ("Reported ET12：00 and spaced chat forms produce one compact local time annotation", ReportedLinkshellMessage),
        ("ET annotates the original CWLS row locally with its map payload and supports a private Echo test", SameChatLine),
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
}
