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

    internal bool TryRenderNativeText(HuntTrainMob? record, uint currentWorld, out string text, Func<string, string>? formatName = null) =>
        HuntPointMacro.TryRenderNativeText(NormalizeWorldField(Id, Text), record, "S", currentWorld, out text, formatName);

}

internal static class HuntSTrainTemplates
{
    // Keep the exact private-use characters from the in-game macros. The game font supplies their glyphs.
    private const string CurrentTarget = "\uE0C0 》<pos> 恶名精英》\uE083级【 <t> 】，当前HP》<targethpp>《， ";
    private const string Recruitment = "\uE0C0 》【服务器】 地图 恶名精英》\uE083级，《";

    private const string TimeUnset = CurrentTarget + "\uE0D2/\uE0D0【未定】";
    private const string TimeEt = CurrentTarget + "\uE0D2【时间】";
    private const string TimeLt = CurrentTarget + "\uE0D0【时间】";

    // The leader button sends just the shout. Preserve game placeholders for the actual target.
    internal static string PullShout(string? time, bool local = false, bool countdown = false)
    {
        if (time == null) return "/sh " + TimeUnset;
        var line = (local ? TimeLt : TimeEt).Replace("【时间】", $"【{time}】", StringComparison.Ordinal);
        return "/sh " + line + (local && countdown ? "开始倒计时" : "");
    }

    internal static string DefaultReport(string key) => key switch
    {
        "unset" => PullShout(null),
        "et" => PullShout("<时间>"),
        "lt" => PullShout("<时间>", true),
        "countdown" => PullShout("<时间>", true, true),
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

    internal static string RenderReport(HuntPointMacroSettings? settings, string? time, bool local = false, bool countdown = false)
    {
        var key = time == null ? "unset" : !local ? "et" : countdown ? "countdown" : "lt";
        var text = settings?.ReportTemplates?.GetValueOrDefault(key);
        if (string.IsNullOrWhiteSpace(text)) return PullShout(time, local, countdown);
        return text.Replace("<时间>", time ?? "未定", StringComparison.Ordinal);
    }

    internal static IReadOnlyList<HuntSTrainTemplate> All { get; } = Array.AsReadOnly(new[]
    {
        InBothChannels("time-unset", "S 怪时间未定", TimeUnset),
        InBothChannels("time-et", "S 怪 ET 开怪", TimeEt),
        InBothChannels("time-lt", "S 怪 LT 倒计时", TimeLt + "开始倒计时"),
        new HuntSTrainTemplate("recruit-unset", "招募 · 未定", Recruitment + "\uE0D2/\uE0D0 【未定】", CopyOnly: true),
        new HuntSTrainTemplate("recruit-lt", "招募 · LT 倒计时", Recruitment + "\uE0D0【时间】开始倒计时", CopyOnly: true),
        new HuntSTrainTemplate("recruit-et", "招募 · ET 开怪", Recruitment + "\uE0D2【时间】开怪", CopyOnly: true),
        new HuntSTrainTemplate("route", "车序", "\uE0C0 》【服务器】地图→地图→【服务器】地图→", CopyOnly: true),
    });

    private static HuntSTrainTemplate InBothChannels(string id, string name, string message) =>
        new(id, name, "/sh " + message + "\n/y " + message);
}
