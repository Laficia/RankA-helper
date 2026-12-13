using System;
using System.Linq;
using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Client.System.String;
using HuntHelper.Utilities;

namespace HuntHelper.Managers;

// CN client reference: DailyRoutines.ModulesPublic/System/AutoAntiCensorship.cs,
// blob a2b17fca77bd20b2987ef6f0fa68a37da4e93a20. Query a temporary, owned copy
// of a single game name. No changes to chat, incoming messages or recruitment.
internal static unsafe class GameHuntNameMask
{
    private const string MaskText = "48 89 74 24 ?? 57 48 83 EC ?? 48 83 79 ?? ?? 48 8B FA 48 8B F1 0F 84 ?? ?? ?? ?? 48 89 5C 24";
    private const string ReadContext = "48 8B 81 ?? ?? ?? ?? 48 85 C0 74 ?? 48 8B D3";

    internal static Func<string, string>? Create(ISigScanner scanner, IClientState client, IPluginLog log)
    {
        if ((int)client.ClientLanguage != 4) return null;
        try
        {
            var functions = scanner.ScanAllText(MaskText).Take(2).ToArray();
            var getters = scanner.ScanAllText(ReadContext).Select(p => Marshal.ReadInt32(p, 3))
                .Distinct().Take(2).ToArray();
            if (functions.Length != 1 || getters.Length != 1 || getters[0] < IntPtr.Size ||
                getters[0] > sizeof(Framework) - IntPtr.Size || getters[0] % IntPtr.Size != 0)
            {
                log.Warning("国服名称检查接口与当前版本不匹配，保留原名。");
                return null;
            }
            var address = functions[0];
            var offset = getters[0];
            var verified = false;
            string? GetMask(string name)
            {
                if (!client.IsLoggedIn) return null;
                var framework = Framework.Instance();
                if (framework == null) return null;
                var context = Marshal.ReadIntPtr((nint)framework, offset);
                if (context == 0) return null;
                using var text = new Utf8String(name);
                ((delegate* unmanaged<nint, Utf8String*, void>)address)(context, &text);
                if (!verified)
                {
                    log.Information("国服狩猎名称检查已就绪。");
                    verified = true;
                }
                return text.ToString();
            }
            return new HuntNameSpacing(GetMask).Format;
        }
        catch (Exception ex)
        {
            log.Warning(ex, "无法启用国服狩猎名称检查，保留原名。");
            return null;
        }
    }
}
