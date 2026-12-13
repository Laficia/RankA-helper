using System.Collections.Generic;
using Newtonsoft.Json;

namespace HuntHelper.Utilities;

public sealed class HuntPointMacroSettings
{
    public const string DefaultTemplate = "/sh 下一站【<服务器>】<名字><flag>";
    public const string DefaultSTemplate = "/sh \uE048无\uE083\uE083下一站\uE0DA【<服务器>】<名字><flag>，请等待触发倒计时/定\uE0D2，不要抢开！\uE048";
    public const string DefaultTriggerThanksTemplate = "/sh 感谢本S的触发【<ID>@<服务器>】";
    public const string DefaultJointThanksTemplate = "/sh 感谢【<名单>】的共同触发";
    public const string DefaultCurrentCall = "/sh \uE034【<t>】这是什么库啵？原来是\uE071/\uE083级恶名精英在<pos>，血量<targethpp>\uE034";
    public const string DefaultRiftMacro = "/sh 请有小异亚的玩家携带小异亚前往\uE0DA<记录服务器><flag>触发";
    public string TriggerThanksTemplate { get; set; } = DefaultTriggerThanksTemplate;
    public string JointThanksTemplate { get; set; } = DefaultJointThanksTemplate;
    public string CurrentCallTemplate { get; set; } = DefaultCurrentCall;
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace, NullValueHandling = NullValueHandling.Ignore)]
    public Dictionary<string, string> ReportTemplates { get; set; } = new();
    [JsonIgnore] internal int ShoutRevision { get; set; }
    public bool SeparateFilteredHuntNames { get; set; } = true;
    public string A { get; set; } = DefaultTemplate;
    public string S { get; set; } = DefaultSTemplate;
    public string AName { get; set; } = "A 报点";
    public string SName { get; set; } = "S 报点";
    public List<HuntCustomMacro> Custom { get; set; } = new();
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<string> Collection { get; set; } = new() { "a", "s" };
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    internal Dictionary<string, HuntSTrainTemplateOverride> STrainTemplateOverrides { get; set; } = new();
    // Older settings have no order. An explicitly saved empty list means the player removed every template.
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace, NullValueHandling = NullValueHandling.Ignore)]
    internal List<string>? STrainTemplateOrder { get; set; }
    public float? STrainLabelWidthRatio { get; set; }
    public int DefaultsVersion { get; set; }

    public bool UpgradeLegacyDefaults()
    {
        if (DefaultsVersion >= 2) return false;
        // Initializers supply missing presets. Saved text may intentionally match an old default.
        DefaultsVersion = 2;
        return true;
    }
}

internal sealed record HuntSTrainTemplateOverride(string? Name, string? Text, string? Label = null)
{
    // Before row labels existed, only the player's edited name was available.
    internal string RowLabel => Label ?? Name ?? string.Empty;
}

public sealed class HuntCustomMacro
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "自定义宏";
    public string Text { get; set; } = HuntPointMacroSettings.DefaultTemplate;
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public bool CopyOnly { get; set; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? STrainTemplateId { get; set; }
}
