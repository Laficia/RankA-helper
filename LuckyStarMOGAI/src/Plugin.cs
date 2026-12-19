using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using ECommons;
using ECommons.DalamudServices;
using System;
using System.Globalization;

namespace LuckyStar;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/luckystar";
    private const string LegacyCommandName = "/luckystarmogai";
    private readonly System.Collections.Generic.List<string> registeredCommands = [];
    public static Configuration Configuration = null!;
    public readonly WindowSystem WindowSystem = new("LuckyStarMOGAI");
    private MainWindow MainWindow { get; init; }
    private readonly ICallGateProvider<string> status;
    private readonly ICallGateProvider<string, bool> resume;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        ECommonsMain.Init(pluginInterface, this);

        Configuration = Svc.PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Configuration.Initialize(Svc.PluginInterface);

        MainWindow = new MainWindow();
        status = Svc.PluginInterface.GetIpcProvider<string>("LuckyStarMOGAI.GetStatus");
        status.RegisterFunc(MainWindow.StatusJson);
        resume = Svc.PluginInterface.GetIpcProvider<string, bool>("LuckyStarMOGAI.ResumeFromCheckpoint");
        resume.RegisterFunc(MainWindow.ResumeFromCheckpoint);
        WindowSystem.AddWindow(MainWindow);

        RegisterCommand(CommandName);
        RegisterCommand(LegacyCommandName);

        Svc.PluginInterface.UiBuilder.Draw += DrawUI;
        Svc.PluginInterface.UiBuilder.OpenConfigUi += ToggleMainUI;
        Svc.PluginInterface.UiBuilder.OpenMainUi += ToggleMainUI;
    }

    public void Dispose()
    {
        Svc.PluginInterface.UiBuilder.Draw -= DrawUI;
        Svc.PluginInterface.UiBuilder.OpenConfigUi -= ToggleMainUI;
        Svc.PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUI;
        WindowSystem.RemoveAllWindows();
        status.UnregisterFunc();
        resume.UnregisterFunc();
        MainWindow.Dispose();
        foreach (var command in registeredCommands) Svc.Commands.RemoveHandler(command);
        registeredCommands.Clear();
        ECommonsMain.Dispose();
    }

    private void RegisterCommand(string command)
    {
        if (Svc.Commands.AddHandler(command, new CommandInfo(OnCommand)
        { HelpMessage = "打开窗口；start 开始农怪；b [次数] 开始当前地图 B 怪巡航；stop 停止；nav 查看寻路引擎；status 查看状态；help 帮助" }))
            registeredCommands.Add(command);
        else Svc.Log.Warning($"LuckyStarMOGAI：{command} 已被其他插件占用；请停用原版 LuckyStar 后重载本插件。");
    }

    private void OnCommand(string command, string args)
    {
        var trimmed = args.Trim();
        if (trimmed.Equals("stop", StringComparison.OrdinalIgnoreCase))
        {
            MainWindow.Stop();
            return;
        }
        if (trimmed.Equals("start", StringComparison.OrdinalIgnoreCase))
        {
            MainWindow.StartSelected();
            return;
        }
        if (trimmed.Equals("status", StringComparison.OrdinalIgnoreCase))
        {
            Svc.Chat.Print("[LuckyStarMOGAI] " + MainWindow.StatusJson());
            return;
        }
        if (trimmed.Equals("nav", StringComparison.OrdinalIgnoreCase))
        {
            Svc.Chat.Print("[LuckyStarMOGAI] " + MainWindow.NavigationSummary());
            return;
        }
        if (trimmed.Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            Svc.Chat.Print("[LuckyStarMOGAI] 可用命令：/luckystar 打开窗口 | start 开始上次农怪 | b [次数] 开始当前图 B 怪巡航 | stop 停止 | nav 查看当前寻路引擎 | status 查看状态 JSON");
            return;
        }
        if (trimmed.Equals("b", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("b ", StringComparison.OrdinalIgnoreCase))
        {
            int? goal = null;
            var rest = trimmed.Length > 1 ? trimmed[1..].Trim() : "";
            if (rest.Length > 0)
            {
                if (int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
                    goal = parsed;
                else
                {
                    Svc.Chat.PrintError("[LuckyStarMOGAI] 用法：/luckystar b [正整数次数]");
                    return;
                }
            }
            MainWindow.StartBRankCommand(goal);
            return;
        }
        ToggleMainUI();
    }

    private void DrawUI() => WindowSystem.Draw();

    public void ToggleMainUI() => MainWindow.Toggle();
}
