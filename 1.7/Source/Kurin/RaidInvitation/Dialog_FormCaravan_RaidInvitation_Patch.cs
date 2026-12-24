﻿﻿﻿using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Kurin
{
    /// <summary>
    /// 在远行队组建对话框点确认（Dialog_FormCaravan.TrySend）时检查「劫掠邀请」据点
    /// 留下的战利品是否达到要求；不够就先弹警告框，玩家坚持才继续原版离图流程。
    /// </summary>
    [HarmonyPatch(typeof(Dialog_FormCaravan), "TrySend")]
    internal static class Dialog_FormCaravan_RaidInvitation_Patch
    {
        private static readonly FieldInfo MapField =
            AccessTools.Field(typeof(Dialog_FormCaravan), "map");

        private static readonly MethodInfo TrySendMethod =
            AccessTools.Method(typeof(Dialog_FormCaravan), "TrySend");

        [ThreadStatic]
        private static bool bypassCheck;

        private static bool Prefix(Dialog_FormCaravan __instance)
        {
            if (bypassCheck)
            {
                return true;
            }
            Map map = MapField?.GetValue(__instance) as Map;
            if (map == null || !(map.Parent is Site site))
            {
                return true;
            }
            QuestPart_RaidInvitation part = QuestPart_RaidInvitation.FindForSite(site);
            if (part == null)
            {
                return true;
            }
            // 保护：战斗尚未真正结束（被袭击方还有站着的人形 pawn）时，不许重组/组建远行队离开，
            // 防止玩家只杀驮兽、拿货就跑（结算函数里 battleWon=false 只会让任务失败而不是正常结算）。
            if (!part.battleWon || QuestPart_RaidInvitation.HasLivingEnemyFighters(map))
            {
                Messages.Message("Kurin_RaidInvitation_BattleNotOver".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                return false;
            }
            if (part.requiredLootValue <= 0)
            {
                return true;
            }
            float leftWorth = QuestPart_RaidInvitation.CalculateLeftoverValueAfterTransfer(map, __instance.transferables);
            int leftInt = UnityEngine.Mathf.RoundToInt(leftWorth);
            if (leftInt >= part.requiredLootValue)
            {
                return true;
            }
            Faction battleFoxes = part.battleFoxes;
            string factionName = QuestPart_RaidInvitation.ColoredFactionName(battleFoxes);
            TaggedString text = "Kurin_RaidInvitation_LowLootWarning".Translate(leftInt, part.requiredLootValue, factionName);
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text, () =>
            {
                bypassCheck = true;
                try
                {
                    if (TrySendMethod != null)
                    {
                        TrySendMethod.Invoke(__instance, null);
                    }
                }
                finally
                {
                    bypassCheck = false;
                }
            }, title: "Kurin_RaidInvitation_LootTitle".Translate()));
            return false;
        }
    }
}
