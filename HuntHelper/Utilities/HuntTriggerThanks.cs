using System;
using System.Globalization;
using System.Linq;

namespace HuntHelper.Utilities;

internal static class HuntTriggerThanks
{
    internal const string DefaultTemplate = HuntPointMacroSettings.DefaultTriggerThanksTemplate;

    internal static bool TryRender(string template, string playerName, HuntFinderWorldCatalog catalog, uint worldId,
        out string command, out string error)
    {
        command = "";
        if (string.IsNullOrWhiteSpace(playerName)) { error = "请输入触发者的角色名。"; return false; }
        if (playerName.Any(c => IsUnsafeText(c) || c is '<' or '>' or '@' or '＠' or '【' or '】' or '/'))
        { error = "角色名中含有无效字符，请只输入角色名。"; return false; }
        var world = catalog.Find(worldId);
        if (worldId == 0 || world == null) { error = "请选择触发者所在的服务器。"; return false; }
        return TryFormat(template, playerName.Trim(), world.WorldName, out command, out error);
    }

    internal static bool TryValidateTemplate(string template, out string error) =>
        TryFormat(template, "A", "红玉海", out _, out error);

    private static bool IsUnsafeText(char ch) => char.IsControl(ch)
        || char.GetUnicodeCategory(ch) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    private static bool TryFormat(string template, string id, string world, out string command, out string error)
    {
        command = "";
        if (string.IsNullOrWhiteSpace(template) || template.Any(IsUnsafeText))
        { error = "请填写单行聊天宏。"; return false; }
        if (!template.Contains("<ID>", StringComparison.OrdinalIgnoreCase) || !template.Contains("<服务器>", StringComparison.Ordinal))
        { error = "模板中需要包含 <ID> 和 <服务器>。"; return false; }
        var text = template.Trim().Replace("<ID>", id, StringComparison.OrdinalIgnoreCase).Replace("<服务器>", world, StringComparison.Ordinal);
        try
        {
            var line = HuntPointChatDelivery.Build(HuntPointMacro.Expand(text, null, "S", 0))[0];
            if (!HuntPointMacro.IsChatCommand(line.Channel) || line.WaitSeconds != 0)
            { error = "请使用单行聊天命令，例如 /sh 感谢【<ID>@<服务器>】。"; return false; }
            command = line.Text;
            error = "";
            return true;
        }
        catch (ArgumentException ex) { error = ex.Message; return false; }
    }
}
