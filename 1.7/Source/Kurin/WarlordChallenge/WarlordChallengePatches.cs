using HarmonyLib;
using LudeonTK;
using RimWorld;
using UnityEngine;
using Verse;

namespace Kurin
{
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.PostApplyDamage))]
    public static class Patch_Pawn_PostApplyDamage_WarlordChallenge
    {
        private static void Postfix(Pawn __instance, DamageInfo dinfo, float totalDamageDealt)
        {
            if (dinfo.Instigator?.Faction != Faction.OfPlayer)
            {
                return;
            }
            if (dinfo.Def == null || !dinfo.Def.ExternalViolenceFor(__instance) || (totalDamageDealt <= 0f && !__instance.Dead))
            {
                return;
            }
            QuestPart_WarlordChallenge part = WarlordChallengeUtility.FindActivePartForWarlord(__instance);
            if (part != null && part.stage != WarlordChallengeStage.InDuelOffMap)
            {
                part.Notify_WarlordHarmedByPlayer();
            }
        }
    }

    [HarmonyPatch(typeof(QuestUtility), nameof(QuestUtility.TotalBorrowedColonistCount))]
    public static class Patch_QuestUtility_TotalBorrowedColonistCount_WarlordChallenge
    {
        private static void Postfix(ref int __result)
        {
            if (Find.QuestManager == null)
            {
                return;
            }
            var active = Find.QuestManager.ActiveQuestsListForReading;
            for (int i = 0; i < active.Count; i++)
            {
                var parts = active[i].PartsListForReading;
                for (int j = 0; j < parts.Count; j++)
                {
                    if (parts[j] is QuestPart_WarlordChallenge part
                        && !part.resolved
                        && part.challenger != null
                        && !part.challenger.Dead
                        && !part.challenger.Destroyed
                        && !part.challenger.Spawned
                        && (part.stage == WarlordChallengeStage.InDuelOffMap
                            || (part.stage == WarlordChallengeStage.WalkingOutToDuel && part.challengerExited)))
                    {
                        __result++;
                    }
                }
            }
        }
    }

    public static class WarlordChallengeDebugActions
    {
        [DebugAction("Quests", "Kurin: Warlord's Challenge", actionType = DebugActionType.Action, allowedGameStates = AllowedGameStates.Playing)]
        private static void TriggerWarlordChallenge()
        {
            Faction battleFoxes = WarlordChallengeUtility.FindBattleFoxesFaction();
            if (battleFoxes == null || battleFoxes.defeated)
            {
                Messages.Message("Kurin_WarlordChallenge_DebugNeedBattleFoxes".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                return;
            }
            if (battleFoxes.HostileTo(Faction.OfPlayer))
            {
                Messages.Message("Kurin_WarlordChallenge_DebugNeedNeutral".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                return;
            }

            Map map = Find.CurrentMap;
            if (map == null || !map.IsPlayerHome || !map.Tile.Valid || map.Tile.LayerDef == null || map.Tile.LayerDef.isSpace)
            {
                map = null;
                foreach (Map m in Find.Maps)
                {
                    if (m != null && m.IsPlayerHome && m.Tile.Valid && m.Tile.LayerDef != null && !m.Tile.LayerDef.isSpace)
                    {
                        map = m;
                        break;
                    }
                }
            }
            if (map == null)
            {
                Messages.Message("Kurin_WarlordChallenge_DebugNeedMap".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                return;
            }

            if (!WarlordChallengeUtility.TryStartChallenge(map, battleFoxes, debugBypass: true))
            {
                Messages.Message("Kurin_WarlordChallenge_DebugFailed".Translate(), MessageTypeDefOf.RejectInput, historical: false);
            }
        }
    }
}
