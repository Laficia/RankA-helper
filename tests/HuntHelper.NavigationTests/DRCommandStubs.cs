namespace Dalamud.Plugin.Services;

public sealed record DRTestCommandInfo(string HelpMessage);

public interface ICommandManager
{
    IReadOnlyDictionary<string, DRTestCommandInfo> Commands { get; }
    bool ProcessCommand(string command);
}
