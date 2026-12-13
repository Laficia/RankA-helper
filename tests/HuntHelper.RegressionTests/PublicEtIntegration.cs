using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using HuntHelper.Managers;

internal static partial class Program
{
    private static void PublicEtIntegration()
    {
        using var f = new TrainFixture();
        f.Manager.AddMob(Mob(1, 1));
        f.Manager.AddMob(Mob(2, 2));
        var leader = NewLeader(f);
        var host = new EorzeaChatTimeChecks.ChatHost();
        using var clock = new EorzeaChatClock(host);
        uint line = 1;
        clock.PublicEtAnnounced += minute => leader.TryApplyPublicEt(minute, 101, 134, line, Seen);
        void Call(string body) => host.Show(new EorzeaChatTimeChecks.ChatLine(XivChatType.Shout,
            new SeStringBuilder().AddText(body).BuiltString) { SourceKind = XivChatRelationKind.OtherPlayer });
        var key = leader.View(Seen, true).CurrentKey;
        // CN public chat can carry the sender as plain text without a relation or link payload.
        var shout = new EorzeaChatTimeChecks.ChatLine(XivChatType.Shout,
            new SeStringBuilder().AddText("ET1040").BuiltString) { SourceKind = XivChatRelationKind.None };
        shout.Sender.Payloads.Add(new TextPayload("银河"));
        host.Show(shout);
        True(shout.Message.TextValue.Contains("本地"));
        Equal("10:40", leader.Input);
        True(leader.View(Seen, true).ReportPreview.Contains("【10:40】"));
        Call("ET12：30");
        Equal("10:40", leader.Input);
        True(leader.SetTime(key, 750, Seen));
        Call("ET13:30");
        Equal("12:30", leader.Input);
        var report = leader.View(Seen, true).ReportPreview;
        True(report.Contains("【12:30】") && report == leader.Announcement(key));
        True(f.Manager.MarkSonarKilled(Mob(1, 1), Seen.AddSeconds(1), out _));
        Call("ET14:20");
        Equal("12:30", leader.Input);
        True(leader.CurrentKey == key && leader.Advance(key, Seen));
        Call("ET1420");
        True(leader.Input != "14:20");
        line = 2;
        Call("ET1420");
        Equal("14:20", leader.Input);
    }
}
