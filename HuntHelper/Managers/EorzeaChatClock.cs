using Dalamud.Game.Chat;
using Dalamud.Game.Text;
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
        chat.ChatMessageUnhandled += OnChat;
    }

    private void OnChat(IChatMessage message)
    {
        if (!IsPlayerChat(message.LogKind)) return;
        var times = EorzeaChatTime.ParseMinutes(message.OriginalMessage.ExtractText());
        if (times.Count == 0) return;

        long serverTime = Framework.GetServerTime();
        var receivedAt = serverTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(serverTime) : DateTimeOffset.UtcNow;
        chat.Print(new XivChatEntry
        {
            Type = XivChatType.Echo,
            Silent = true,
            Message = $"[狩猎助手] {EorzeaChatTime.Format(times, receivedAt, TimeZoneInfo.Local)}",
        });
    }

    private static bool IsPlayerChat(XivChatType type) => type is
        XivChatType.Say or XivChatType.Shout or XivChatType.Yell or XivChatType.TellIncoming or XivChatType.TellOutgoing or
        XivChatType.Party or XivChatType.CrossParty or XivChatType.Alliance or XivChatType.FreeCompany or
        XivChatType.NoviceNetwork or XivChatType.PvPTeam or XivChatType.CustomEmote or
        >= XivChatType.Ls1 and <= XivChatType.Ls8 or XivChatType.CrossLinkShell1 or
        >= XivChatType.CrossLinkShell2 and <= XivChatType.CrossLinkShell8;

    public void Dispose() => chat.ChatMessageUnhandled -= OnChat;
}
