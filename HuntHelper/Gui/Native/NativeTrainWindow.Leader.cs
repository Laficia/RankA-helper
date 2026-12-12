using System;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Classes;
using KamiToolKit.Nodes;

namespace HuntHelper.Gui.Native;

internal sealed partial class NativeTrainWindow
{
    private NativeScrollViewport? sHeader;
    private TextButtonNode? leaderToggle;
    private LeaderPanel? leaderPanel;

    private sealed class LeaderPanel
    {
        private readonly ResNode root = new();
        private readonly ColorImageNode background = new(), divider = new(), timerRule = new();
        private readonly TextNode currentLabel, current, nextLabel, next, timerLabel, countdown, feedback;
        private readonly TextButtonNode clock, copy, report, skip, advance, resume, undo;
        private readonly NativeLeaderPress press = new();
        private string currentKey = "";

        internal LeaderPanel(NativeTrainWindow owner, NativeScrollViewport header)
        {
            root.AttachNode(header.ContentNode);
            background.AttachNode(root);
            divider.AttachNode(root);
            timerRule.AttachNode(root);
            currentLabel = Label(root, "当前站", 13);
            current = Label(root, "");
            nextLabel = Label(root, "下一站", 13);
            next = Label(root, "", 13);
            timerLabel = Label(root, "距开怪", 12);
            countdown = Label(root, "", 20);
            countdown.AlignmentType = timerLabel.AlignmentType = AlignmentType.Center;
            feedback = Label(root, "", 12);
            currentLabel.AlignmentType = nextLabel.AlignmentType = current.AlignmentType = next.AlignmentType =
                feedback.AlignmentType = AlignmentType.Left;

            TextButtonNode ActionButton(string text, NativeTrainAction action, string hint)
            {
                var button = Button(root, text, () =>
                {
                    if (press.Take(action, owner.snapshot?.Leader?.CurrentKey) is { } key)
                        owner.Send(action, key);
                });
                button.TextTooltip = hint;
                unsafe
                {
                    button.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) =>
                    {
                        if (data != null && data->MouseData.ButtonId == 0)
                            press.Begin(action, currentKey);
                        else press.Cancel();
                    });
                    button.AddLinkedEvent(header.ScrollBarNode, 5, AtkEventType.MouseWheel);
                }
                return button;
            }
            clock = ActionButton("设置开怪时间", NativeTrainAction.LeaderTime, "编辑当前站的开怪时间");
            copy = ActionButton("复制车序", NativeTrainAction.LeaderCopy, "按车序复制未击杀站点");
            report = ActionButton("报时", NativeTrainAction.LeaderReport, "播报当前站开怪时间");
            skip = ActionButton("跳站", NativeTrainAction.LeaderSkip, "暂跳当前站，保留存活标记");
            advance = ActionButton("击杀并推进", NativeTrainAction.LeaderAdvance, "标记当前怪物死亡并切换下一站");
            resume = ActionButton("继续暂跳", NativeTrainAction.LeaderResume, "继续暂跳的站点");
            undo = ActionButton("撤回", NativeTrainAction.LeaderUndo, "撤回上一次带车操作");
        }

        internal bool Visible => root.IsVisible;
        internal void CancelPress() => press.Cancel();
        internal void Hide()
        {
            CancelPress();
            root.IsVisible = false;
        }

        internal float Arrange(TrainLeaderView view, float y, float width)
        {
            if (currentKey != view.CurrentKey) CancelPress();
            currentKey = view.CurrentKey;
            var hasCurrent = currentKey.Length != 0;
            var bounds = new NativeLeaderLayout(width, hasCurrent, view.HasLater, view.CanUndo || view.Feedback.Length > 0);
            Place(root, 0, y, width, bounds.Height);
            background.Size = root.Size;
            background.Color = DarkText() ? new(.21f, .16f, .09f, .09f) : new(0, 0, 0, .14f);
            timerRule.Color = divider.Color = ColorHelper.GetColor(8) with { W = .18f };
            var line = bounds.TextHeight;
            var labelWidth = hasCurrent ? width - 144 : width - 66;
            Place(currentLabel, 8, 4, 46, line);
            Place(nextLabel, 8, 4 + line, 46, line);
            currentLabel.TextColor = Accent();
            nextLabel.TextColor = Muted();
            Place(current, 58, 4, labelWidth, line);
            Place(next, 58, 4 + line, labelWidth, line);
            current.TextColor = next.TextColor = ColorHelper.GetColor(8);
            current.String = view.Current.Length == 0 ? "本轮已结束" : view.Current;
            next.String = view.Next;
            current.TextTooltip = current.String;
            next.TextTooltip = next.String;
            var wrap = TextFlags.MultiLine | TextFlags.WordWrap;
            current.TextFlags = next.TextFlags = line > 24
                ? (current.TextFlags & ~TextFlags.Ellipsis) | wrap
                : (current.TextFlags & ~wrap) | TextFlags.Ellipsis;
            timerRule.IsVisible = timerLabel.IsVisible = countdown.IsVisible = hasCurrent;
            clock.IsVisible = copy.IsVisible = report.IsVisible = skip.IsVisible = advance.IsVisible = hasCurrent;
            divider.IsVisible = hasCurrent || view.HasLater || bounds.HasNotice;
            if (divider.IsVisible) Place(divider, 6, bounds.ClockY - 4, width - 12, 1);
            if (hasCurrent)
            {
                Place(timerRule, width - 81, 7, 1, line * 2 - 6);
                Place(timerLabel, width - 80, line - 18, 78, 18);
                Place(countdown, width - 80, line, 78, 26);
                timerLabel.TextColor = Muted();
                countdown.TextColor = Accent();
                countdown.String = view.Countdown;
                Place(clock, NativeLeaderLayout.Padding, bounds.ClockY,
                    bounds.Wrapped ? width - 2 * NativeLeaderLayout.Padding : NativeLeaderLayout.ClockWidth);
                clock.String = view.Clock;
                var x = bounds.ActionX;
                void Action(TextButtonNode button, float size)
                {
                    Place(button, x, bounds.ActionY, size);
                    x += size + NativeLeaderLayout.Gap;
                }
                Action(copy, NativeLeaderLayout.CopyWidth);
                Action(report, NativeLeaderLayout.ReportWidth);
                Action(skip, NativeLeaderLayout.SkipWidth);
                Action(advance, NativeLeaderLayout.AdvanceWidth);
                advance.LabelNode.TextColor = Accent(true);
                report.IsEnabled = view.CanReport;
            }
            resume.IsVisible = !hasCurrent && view.HasLater;
            if (resume.IsVisible) Place(resume, 6, bounds.ActionY, 96);
            undo.IsVisible = view.CanUndo;
            if (view.CanUndo) Place(undo, width - 66, bounds.NoticeY, 60);
            feedback.IsVisible = view.Feedback.Length > 0;
            if (feedback.IsVisible)
            {
                Place(feedback, 8, bounds.NoticeY, width - (view.CanUndo ? 80 : 16));
                feedback.String = feedback.TextTooltip = view.Feedback;
                feedback.TextColor = ColorHelper.GetColor(8);
            }
            return y + bounds.Height + 6;
        }
    }
}
