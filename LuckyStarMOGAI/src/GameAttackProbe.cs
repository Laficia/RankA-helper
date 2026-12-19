using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using System;
using ActionRow = Lumina.Excel.Sheets.Action;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace LuckyStar;

internal sealed unsafe partial class GameFarmHost
{
    private bool attackProbeErrorLogged;

    // Probe a repeatable single-target attack without changing the target or requesting an action.
    public AttackReach ProbeAttack(FarmMob mob)
    {
        try
        {
            if (mob.Id == 0 || mob.Hp == 0 || mob.NameId == 0 ||
                Svc.Objects.LocalPlayer is not { } player || player.Address == 0 || player.CurrentHp == 0)
                return AttackReach.Unknown;
            var current = Svc.Targets.Target;
            var obj = current?.GameObjectId == mob.Id ? current : Svc.Objects.SearchById(mob.Id);
            if (obj is not IBattleChara target || target.Address == 0 ||
                target.ObjectKind != ObjectKind.BattleNpc || target.NameId != mob.NameId ||
                !target.IsTargetable || target.IsDead || target.CurrentHp == 0)
                return AttackReach.Unknown;

            var manager = ActionManager.Instance();
            if (manager == null) return AttackReach.Unknown;
            var job = player.ClassJob;
            var basic = BasicAttack(job.RowId, player.Level, manager);
            if (basic == 0) return AttackReach.Unknown;
            var actionId = manager->GetAdjustedActionId(basic);
            if (actionId == 0 || Svc.Data.GetExcelSheet<ActionRow>().GetRowOrDefault(actionId) is not { } action ||
                action.IsPvP || !action.IsPlayerAction || !action.CanTargetHostile || !action.RequiresLineOfSight ||
                action.TargetArea || action.CastType != 1 || action.ClassJobLevel > player.Level)
                return AttackReach.Unknown;

            var unlock = action.UnlockLink.RowId;
            if (unlock != 0 && (UIState.Instance() == null || !UIState.Instance()->IsUnlockLinkUnlockedOrQuestCompleted(unlock)))
                return AttackReach.Unknown;

            // Sheet range -1 means weapon range. A temporary ranged swap can't set melee pursuit distance.
            var range = ActionManager.GetActionRange(actionId);
            if (!float.IsFinite(range) || range <= 0 || job.Value.Role is 1 or 2 && range > 5)
                return AttackReach.Unknown;
            var destination = (GameObject*)target.Address;
            if (!ActionManager.CanUseActionOnTarget(actionId, destination)) return AttackReach.Unknown;

            var status = manager->GetActionStatus(ActionType.Action, actionId, mob.Id,
                checkRecastActive: false, checkCastingActive: false);
            if (status is not (0 or 562 or 566)) return AttackReach.Unknown;
            var reach = ActionManager.GetActionInRangeOrLoS(actionId, (GameObject*)player.Address, destination);
            if (status != 0 && status != reach) return AttackReach.Unknown;

            // CN LogMessage IDs. 565 can also be a facing error, so don't chase on it.
            return reach switch
            {
                0 => AttackReach.InRange,
                562 => AttackReach.Blocked,
                566 => AttackReach.OutOfRange,
                _ => AttackReach.Unknown
            };
        }
        catch (Exception ex)
        {
            if (!attackProbeErrorLogged)
            {
                attackProbeErrorLogged = true;
                Svc.Log.Warning(ex, "LuckyStarMOGAI attack check unavailable, using distance fallback");
            }
            return AttackReach.Unknown;
        }
    }

    private static uint BasicAttack(uint job, byte level, ActionManager* manager) => job switch
    {
        1 or 19 => 9,      // 先锋剑
        2 or 20 => 53,     // 连击
        3 or 21 => 31,     // 重劈
        4 or 22 => 75,     // 精准刺
        5 or 23 => 97,     // 强力射击
        6 or 24 => 119,    // 飞石
        7 or 25 => 142,    // 冰结
        26 or 27 => 163,   // 毁灭
        28 => 17869,       // 学者的毁灭
        29 or 30 => 2240,  // 双刃旋
        31 => 2866,        // 分裂弹
        32 => 3617,        // 重斩
        33 => 3596,        // 凶星
        34 => 7477,        // 刃风
        35 => level >= 2 ? 7503u : 7504u, // 摇荡、回刺
        36 => EquippedBlueAttack(manager),
        37 => 16137,       // 利刃斩
        38 => 15989,       // 瀑泻
        39 => 24373,       // 切割
        40 => 24283,       // 注药
        41 => 34606,       // 咬噬尖齿
        42 => 34650,       // 火炎之红
        43 => 44879,       // 碎击斩
        _ => 0
    };

    private static uint EquippedBlueAttack(ActionManager* manager)
    {
        for (var slot = 0; slot < 24; slot++)
        {
            var action = manager->GetActiveBlueMageActionInSlot(slot);
            // 常用单体有视线要求的青魔法：水炮、音爆、飞刃、苦闷之歌、锋利菜刀、惊奇光、鱼叉三段
            if (action is 11385 or 18308 or 11387 or 11401 or 11421 or 23267 or 18318) return action;
        }
        return 0;
    }
}
