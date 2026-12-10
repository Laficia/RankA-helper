using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using HuntHelper.Utilities;
using System;

namespace HuntHelper.Managers;

internal sealed class EorzeaChatClock : IDisposable
{
    private readonly IChatGui chat;

    internal EorzeaChatClock(IChatGui chat)
    {
        this.chat = chat;
        chat.CheckMessageHandled += Annotate;
    }

    private static void Annotate(IHandleableChatMessage message)
    {
        // Echo also lets a player try /echo ET12：00 privately.
        if (message.IsHandled || (message.LogKind != XivChatType.Echo && !IsPlayerChat(message.LogKind))) return;
        var text = message.OriginalMessage.ExtractText();
        var times = EorzeaChatTime.ParseMinutes(text);
        if (times.Count == 0 && !EorzeaChatTime.IsStandaloneEtIcon(text)) return;

        long serverTime = message.Timestamp > 0 ? message.Timestamp : Framework.GetServerTime();
        var receivedAt = serverTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(serverTime) : DateTimeOffset.UtcNow;
        var current = message.Message;
        var annotation = times.Count == 0
            ? EorzeaChatTime.FormatCurrent(receivedAt, TimeZoneInfo.Local)
            : EorzeaChatTime.Format(times, receivedAt, TimeZoneInfo.Local);
        var suffix = $" 〔{annotation}〕";
        if (current.TextValue.EndsWith(suffix, StringComparison.Ordinal)) return;
        message.Message = new SeStringBuilder().Append(current).AddText(suffix).BuiltString;
    }

    private static bool IsPlayerChat(XivChatType type) => type is
        XivChatType.Say or XivChatType.Shout or XivChatType.Yell or XivChatType.TellIncoming or XivChatType.TellOutgoing or
        XivChatType.Party or XivChatType.CrossParty or XivChatType.Alliance or XivChatType.FreeCompany or
        XivChatType.NoviceNetwork or XivChatType.PvPTeam or XivChatType.CustomEmote or
        >= XivChatType.Ls1 and <= XivChatType.Ls8 or XivChatType.CrossLinkShell1 or
        >= XivChatType.CrossLinkShell2 and <= XivChatType.CrossLinkShell8;

    public void Dispose() => chat.CheckMessageHandled -= Annotate;
}
