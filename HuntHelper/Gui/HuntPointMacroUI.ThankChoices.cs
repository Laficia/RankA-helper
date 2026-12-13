using Dalamud.Bindings.ImGui;
using HuntHelper.Managers.Hunts.Models;
using HuntHelper.Utilities;
using System;
using System.Collections.Generic;

namespace HuntHelper.Gui;

public sealed partial class HuntPointMacroUI
{
    private sealed record ThanksChoices(HuntTrainMob Mob, IReadOnlyList<HuntTrigger> People,
        Func<bool> StillCurrent, string Standard, string StandardError, string Joint, string JointError)
    {
        internal bool Valid() => StillCurrent() && Mob.MatchesTriggers(People);
    }

    private readonly TrainToolWindow _choiceWindow = new("感谢触发###HHSThanksChoices", 27);
    private ThanksChoices? _choices;
    private int _choiceSession;
    private string _choiceStatus = "";

    internal void OpenThanksChoices(HuntTrainMob mob, Func<bool> stillCurrent)
    {
        var people = mob.GetTriggers();
        if (people.Count == 0 || !stillCurrent()) return;
        // An unsaved draft must never be substituted for the names on this row.
        if (_thanksWindow.IsOpen) return;
        CloseThanksChoices();
        var catalog = ThanksWorlds?.Invoke() ?? HuntFinderWorldCatalog.Empty;
        var standardText = _settings.TriggerThanksTemplate;
        var jointText = _settings.JointThanksTemplate;
        HuntTriggerThanks.TryRenderStandard(standardText, people, catalog, out var standard, out var standardError);
        HuntTriggerThanks.TryRenderStandard(jointText, people, catalog, out var joint, out var jointError);
        _choices = new(mob, people, () => stillCurrent() && standardText == _settings.TriggerThanksTemplate &&
            jointText == _settings.JointThanksTemplate, standard, standardError, joint, jointError);
        _choiceSession++;
        _choiceStatus = "";
        _choiceWindow.Toggle();
    }

    private void CloseThanksChoices()
    {
        if (_choiceWindow.IsOpen) _choiceWindow.Toggle();
        _choices = null;
    }

    private void DrawThanksChoices()
    {
        if (_choices is not { } choices) return;
        if (!choices.Valid()) { CloseThanksChoices(); return; }
        _choiceWindow.Draw(() =>
        {
            ImGui.PushID(_choiceSession);
            ImGui.PushTextWrapPos(0);
            ImGui.TextUnformatted(Station(choices.Mob));
            ImGui.Separator();
            DrawAction("感谢触发", "thanks-standard", choices.Standard, choices.StandardError);
            ImGui.Separator();
            DrawAction("共同触发", "thanks-joint", choices.Joint, choices.JointError);
            if (_choiceStatus.Length > 0) ImGui.TextUnformatted(_choiceStatus);
            ImGui.PopTextWrapPos();
            ImGui.PopID();
        });
        if (!_choiceWindow.IsOpen) CloseThanksChoices();

        void DrawAction(string label, string key, string command, string error)
        {
            ImGui.TextUnformatted(command.Length > 0 ? command : error);
            bool enabled = command.Length > 0 && SendBoundThanks != null && !_busy();
            ImGui.BeginDisabled(!enabled);
            if (ImGui.Button(label, new(-1, 0)) && enabled && choices.Valid())
                _choiceStatus = SendBoundThanks!(command, choices.Valid);
            Remember(key);
            ImGui.EndDisabled();
        }
    }
}
