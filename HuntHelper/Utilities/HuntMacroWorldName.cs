using System;
using System.Globalization;
using System.Linq;

namespace HuntHelper.Utilities;

internal static class HuntMacroWorldName
{
    internal static bool IsValid(uint worldId, string? name)
    {
        if (worldId == 0 || string.IsNullOrWhiteSpace(name) || name != name.Trim() ||
            name is "本服" or "本地" or "手打服务器" or "未标注区服" or "未知服务器" ||
            name == $"区服 {worldId}") return false;
        // The result is embedded directly in a native game command. Accept name characters,
        // never command delimiters, game placeholders, line breaks or invisible controls.
        return name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '\'' or '’' ||
            char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark);
    }
}
