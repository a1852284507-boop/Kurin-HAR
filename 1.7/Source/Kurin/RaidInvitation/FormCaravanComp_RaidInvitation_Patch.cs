using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace Kurin
{
    /// <summary>
    /// 原版 FormCaravanComp 在非玩家主基地地图（据点）上提供「重组远行队」按钮，
    /// 只在 AnyActiveThreatNow 为 false 时显示。若原版威胁判定漏掉存活的商队守卫，
    /// 玩家就能在战斗尚未结束时重组远行队跑路。这里在「劫掠邀请」据点补一道保护：
    /// 只有在 QuestPart_RaidInvitation 判定战斗真正结束（battleWon 且无存活人形敌人）
    /// 后才允许重组远行队。
    /// </summary>
    [HarmonyPatch(typeof(FormCaravanComp), "get_CanFormOrReformCaravanNow")]
    internal static class FormCaravanComp_RaidInvitation_Patch
    {
        private static bool Prefix(FormCaravanComp __instance, ref bool __result)
        {
            MapParent mapParent = __instance != null ? __instance.parent as MapParent : null;
            if (mapParent == null || !mapParent.HasMap)
            {
                return true;
            }
            Site site = mapParent as Site;
            if (site == null)
            {
                return true;
            }
            QuestPart_RaidInvitation part = QuestPart_RaidInvitation.FindForSite(site);
            if (part == null)
            {
                return true;
            }
            Map map = mapParent.Map;
            if (map != null && (!part.battleWon || QuestPart_RaidInvitation.HasLivingEnemyFighters(map)))
            {
                __result = false;
                return false;
            }
            return true;
        }
    }
}
