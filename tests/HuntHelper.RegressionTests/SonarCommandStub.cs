namespace Dalamud.Plugin.Services;

internal interface ICommandManager
{
    IReadOnlyDictionary<string, SonarCommandStub> Commands { get; }
}

internal sealed record SonarCommandStub(Action Handler);
