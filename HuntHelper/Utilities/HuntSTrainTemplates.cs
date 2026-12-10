using System;
using System.Collections.Generic;
using HuntHelper.Managers.Hunts.Models;

namespace HuntHelper.Utilities;

internal sealed record HuntSTrainTemplate(string Id, string Name, string Text, bool CopyOnly = false)
{
    // Legacy next-world pages used either a relative world token or a hand-filled prompt.
    internal static string NormalizeWorldField(string id, string text) => id == "next-world"
        ? text.Replace("【<服务器>】", "【<记录服务器>】", StringComparison.Ordinal)
              .Replace("【手打服务器】", "【<记录服务器>】", StringComparison.Ordinal)
        : text;

    internal bool RequiresRecord => HuntPointMacro.RequiresRecordForNativeText(NormalizeWorldField(Id, Text));

    internal bool TryRenderNativeText(HuntTrainMob? record, uint currentWorld, out string text) =>
        HuntPointMacro.TryRenderNativeText(NormalizeWorldField(Id, Text), record, "S", currentWorld, out text);

}

internal static class HuntSTrainTemplates
{
    // Keep the exact private-use characters from the in-game macros. The game font supplies their glyphs.
    private const string NextStopPrefix = "\uE048无\uE083\uE083下一站\uE0DA";
    private const string NextStopSuffix = "\uE083怪<flag>，请等待触发倒计时/定\uE0D2，不要抢开！\uE048";
    private const string CurrentTarget = "\uE0C0 》<pos> 恶名精英》\uE083级【 <t> 】，当前HP》<targethpp>《， ";
    private const string Recruitment = "\uE0C0 》【服务器】 地图 恶名精英》\uE083级，《";

    internal static IReadOnlyList<HuntSTrainTemplate> All { get; } = Array.AsReadOnly(new[]
    {
        InBothChannels("next-world", "跨服下一站", NextStopPrefix + "【<记录服务器>】" + NextStopSuffix),
        InBothChannels("next-local", "本服下一站", NextStopPrefix + "【本服】" + NextStopSuffix),
        InBothChannels("time-unset", "S 怪时间未定", CurrentTarget + "\uE0D2/\uE0D0【未定】"),
        InBothChannels("time-et", "S 怪 ET 开怪", CurrentTarget + "\uE0D2【时间】"),
        InBothChannels("time-lt", "S 怪 LT 倒计时", CurrentTarget + "\uE0D0【时间】开始倒计时"),
        new HuntSTrainTemplate("recruit-unset", "招募 · 未定", Recruitment + "\uE0D2/\uE0D0 【未定】", CopyOnly: true),
        new HuntSTrainTemplate("recruit-lt", "招募 · LT 倒计时", Recruitment + "\uE0D0【时间】开始倒计时", CopyOnly: true),
        new HuntSTrainTemplate("recruit-et", "招募 · ET 开怪", Recruitment + "\uE0D2【时间】开怪", CopyOnly: true),
        new HuntSTrainTemplate("route", "车序", "\uE0C0 》【服务器】地图→地图→【服务器】地图→", CopyOnly: true),
    });

    private static HuntSTrainTemplate InBothChannels(string id, string name, string message) =>
        new(id, name, "/sh " + message + "\n/y " + message);
}
