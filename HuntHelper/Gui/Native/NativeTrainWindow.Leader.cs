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

    private TextNode? sProgress;
    private SColumns? sColumns;

    private sealed class SColumns
    {
        private readonly ResNode root = new();
        private readonly TextNode name, world, map, actions, dead;

        internal SColumns(ResNode parent)
        {
            root.AttachNode(parent);
            name = Label(root, "怪物", 12);
            world = Label(root, "区服", 12);
            map = Label(root, "地点", 12);
            actions = Label(root, "操作", 12);
            dead = Label(root, "死亡", 12);
            name.AlignmentType = world.AlignmentType = map.AlignmentType = actions.AlignmentType = dead.AlignmentType =
                AlignmentType.Left;
        }

        internal float Arrange(NativeTrainRowLayout row, bool visible)
        {
            root.IsVisible = visible;
            if (!visible) return 0;
            root.Size = new(row.Width, 24);
            world.IsVisible = row.ShowWorld;
            map.IsVisible = !row.Stacked;
            Place(name, 10, 0, row.NameWidth - 8, 22);
            if (row.ShowWorld) Place(world, row.WorldX, 0, row.WorldWidth, 22);
            if (!row.Stacked) Place(map, row.MapX + 6, 0, row.MapWidth, 22);
            Place(actions, row.ActionX, 0, 46, 22);
            Place(dead, row.Width - 30, 0, 30, 22);
            return root.Height;
        }
    }

    private sealed class LeaderPanel
    {
        private readonly ResNode root = new();
        private readonly ColorImageNode background = new(), divider = new(), timerRule = new();
        private readonly TextNode current, nextLabel, next, timerLabel, countdown, feedback;
        private readonly TextNode currentTrigger, nextTrigger;
        private readonly TextButtonNode currentLabel, clock, report, copy, sendNext, advance, thanks, undo;
        private TrainLeaderView? shown;
        private readonly NativeLeaderPress press = new();
        private string currentKey = "";

        internal LeaderPanel(NativeTrainWindow owner, NativeScrollViewport header)
        {
            root.AttachNode(header.ContentNode);
            background.AttachNode(root);
            divider.AttachNode(root);
            timerRule.AttachNode(root);
            current = Label(root, "");
            nextLabel = Label(root, "下一站", 13);
            next = Label(root, "", 13);
            currentTrigger = Label(root, "", 13);
            nextTrigger = Label(root, "", 13);
            foreach (var field in new[] { current, next, currentTrigger, nextTrigger })
            {
                field.TextFlags = (field.TextFlags & ~TextFlags.Ellipsis) | TextFlags.MultiLine | TextFlags.WordWrap;
                field.AlignmentType = AlignmentType.Left;
            }
            timerLabel = Label(root, "距开怪", 12);
            countdown = Label(root, "", 20);
            countdown.AlignmentType = timerLabel.AlignmentType = AlignmentType.Center;
            feedback = Label(root, "", 12);
            nextLabel.AlignmentType =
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
            currentLabel = ActionButton("当前站", NativeTrainAction.LeaderCall, TrainLeaderView.CurrentCall);
            currentLabel.LabelNode.FontSize = 12;
            clock = ActionButton("设置开怪时间", NativeTrainAction.LeaderTime, "设置当前站的 ET、LT 或 LT 倒计时时间");
            copy = ActionButton("复制车序", NativeTrainAction.LeaderCopy, "复制剩余车序");
            report = ActionButton("报时", NativeTrainAction.LeaderReport, "播报当前站开怪时间");
            sendNext = ActionButton("下一站", NativeTrainAction.LeaderNext, "发送下一站 S 车宏，不标记死亡");
            advance = ActionButton("击杀并推进", NativeTrainAction.LeaderAdvance, "标记当前怪物死亡并切换下一站");
            thanks = ActionButton("感谢触发", NativeTrainAction.LeaderThank, "感谢当前站的触发人");
            undo = ActionButton("撤回", NativeTrainAction.LeaderUndo, "撤回上一次带车操作");
        }

        internal bool Visible => root.IsVisible;
        internal void CancelPress() => press.Cancel();
        internal void Hide()
        {
            CancelPress();
            root.IsVisible = false;
        }

        // Fit the contributor after the station if possible. On narrow windows it
        // gets a dedicated line rather than competing with the countdown.
        private static float Station(TextNode station, TextNode trigger,
            string text, string contributor, float y, float width, TextButtonNode? thanks = null)
        {
            const float start = NativeLeaderLayout.StationX;
            Place(station, start, y, width, 24);
            station.String = station.TextTooltip = text;
            station.TextColor = ColorHelper.GetColor(8);
            var size = station.GetTextDrawSize(considerScale: false);
            var height = MathF.Max(24, size.Y + 4);
            station.Height = height;
            trigger.IsVisible = contributor.Length != 0;
            if (!trigger.IsVisible) return height;

            var hasButton = thanks != null;
            Place(trigger, start, y, NativeLeaderTriggerLayout.Available(width, hasButton), 24);
            trigger.String = "触发人 " + contributor;
            trigger.TextTooltip = "触发人：" + contributor;
            trigger.TextColor = Accent();
            var person = trigger.GetTextDrawSize(considerScale: false);
            var layout = new NativeLeaderTriggerLayout(width, size.X, height, person.X, person.Y + 4, hasButton);
            if (layout.Inline)
            {
                station.Width = size.X + 4;
                station.Height = layout.LineHeight;
            }
            Place(trigger, start + layout.X, y + layout.Y, layout.TextWidth, layout.LineHeight);
            if (thanks != null)
                Place(thanks, start + layout.ButtonX, y + layout.ButtonY, NativeLeaderTriggerLayout.ButtonWidth);
            return layout.Height;
        }

        private void SetHints(TrainLeaderView view)
        {
            if (shown?.CurrentCallPreview != view.CurrentCallPreview)
                currentLabel.TextTooltip = NativeLeaderHints.CurrentCall(view);
            if (shown?.RoutePreview != view.RoutePreview)
                copy.TextTooltip = NativeLeaderHints.Route(view.RoutePreview);
            if (shown?.ReportPreview != view.ReportPreview)
                report.TextTooltip = view.ReportPreview.Length > 0 ? view.ReportPreview : "暂无可发送的报时信息";
            if (shown?.NextPreview != view.NextPreview)
                sendNext.TextTooltip = view.NextPreview.Length > 0 ? view.NextPreview : "暂无下一站";
            if (shown?.ThanksPreview != view.ThanksPreview)
                thanks.TextTooltip = view.ThanksPreview.Length > 0 ? view.ThanksPreview : "暂无可发送的感谢信息";
            shown = view;
        }

        internal float Arrange(TrainLeaderView view, float y, float width)
        {
            if (currentKey != view.CurrentKey || (view.CurrentKey.Length > 0 && shown?.CurrentTrigger != view.CurrentTrigger))
                CancelPress();
            currentKey = view.CurrentKey;
            var hasCurrent = currentKey.Length != 0;
            var labelWidth = width - (hasCurrent ? 144 : 66);
            Place(currentLabel, NativeLeaderLayout.CallX, 4, NativeLeaderLayout.CallWidth, NativeLeaderLayout.CallHeight);
            currentLabel.IsEnabled = hasCurrent && view.CanReport;
            currentLabel.LabelNode.TextColor = currentLabel.IsEnabled ? Accent(true) : Muted(true);
            nextLabel.TextColor = Muted();
            thanks.IsVisible = hasCurrent && view.CurrentTrigger.Length > 0;
            if (thanks.IsVisible)
            {
                thanks.IsEnabled = view.CanThank;
                thanks.LabelNode.TextColor = Accent(true);
            }
            var stopsHeight = Station(current, currentTrigger,
                view.Current.Length == 0 ? "本轮已结束" : view.Current, view.CurrentTrigger, 4, labelWidth,
                thanks.IsVisible ? thanks : null);
            nextLabel.IsVisible = next.IsVisible = hasCurrent;
            if (hasCurrent)
            {
                Place(nextLabel, 8, 4 + stopsHeight, 46, 24);
                stopsHeight += Station(next, nextTrigger, view.Next, view.NextTrigger, 4 + stopsHeight, labelWidth);
            }
            else nextTrigger.IsVisible = false;

            var bounds = new NativeLeaderLayout(width, hasCurrent, view.CanUndo || view.Feedback.Length > 0, stopsHeight);
            Place(root, 0, y, width, bounds.Height);
            background.Size = root.Size;
            background.Color = DarkText() ? new(.21f, .16f, .09f, .09f) : new(0, 0, 0, .14f);
            timerRule.Color = divider.Color = ColorHelper.GetColor(8) with { W = .18f };
            timerRule.IsVisible = timerLabel.IsVisible = countdown.IsVisible = hasCurrent;
            clock.IsVisible = copy.IsVisible = report.IsVisible = sendNext.IsVisible = advance.IsVisible = hasCurrent;
            divider.IsVisible = hasCurrent || bounds.HasNotice;
            if (divider.IsVisible) Place(divider, 6, bounds.ActionY - 4, width - 12, 1);
            if (hasCurrent)
            {
                var middle = stopsHeight / 2;
                Place(timerRule, width - 81, 7, 1, stopsHeight - 6);
                Place(timerLabel, width - 80, middle - 18, 78, 18);
                Place(countdown, width - 80, middle, 78, 26);
                timerLabel.String = view.StartsCountdown ? "距倒计时" : "距开怪";
                timerLabel.TextColor = Muted();
                countdown.TextColor = Accent();
                countdown.FontSize = view.Countdown.Length > 5 ? 15u : 20u;
                countdown.String = countdown.TextTooltip = view.Countdown;
                var buttons = NativeLeaderButtons.Arrange(width, view.Clock);
                Place(clock, buttons.Padding, bounds.ActionY, buttons.ClockWidth);
                Place(report, buttons.ReportX, bounds.ActionY, buttons.ReportWidth);
                Place(copy, buttons.CopyX, bounds.ActionY, buttons.CopyWidth);
                Place(sendNext, buttons.NextX, bounds.ActionY, buttons.NextWidth);
                Place(advance, buttons.AdvanceX, bounds.ActionY, buttons.AdvanceWidth);
                clock.String = buttons.Clock;
                clock.TextTooltip = view.Clock + "\n设置 ET、LT 或 LT 倒计时时间";
                copy.String = buttons.Copy;
                sendNext.String = buttons.Next;
                advance.String = buttons.Advance;
                advance.LabelNode.TextColor = Accent(true);
                report.IsEnabled = view.CanReport;
                sendNext.IsEnabled = view.CanNext;
                SetHints(view);
            }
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
