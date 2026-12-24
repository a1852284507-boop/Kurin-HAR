using System;
using System.Collections.Generic;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace Kurin
{
    [HarmonyPatch(typeof(CompShuttle), nameof(CompShuttle.IsAllowed))]
    public static class Patch_CompShuttle_IsAllowed_SpecialDuty
    {
        public static void Postfix(CompShuttle __instance, Thing t, ref bool __result)
        {
            if (!__result || __instance == null || !SpecialDutyUtility.IsSpecialDutyShuttle(__instance.parent))
            {
                return;
            }
            if (!(t is Pawn pawn) || !SpecialDutyUtility.IsEligibleColonist(pawn))
            {
                __result = false;
            }
        }
    }

    [HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.GetCustomLabelNoCount))]
    public static class Patch_ThingWithComps_GetCustomLabelNoCount_SpecialDutyShuttle
    {
        public static void Postfix(ThingWithComps __instance, ref string __result)
        {
            __result = SpecialDutyShuttleLabelUtility.ReplaceLabel(__instance, __result);
        }
    }

    internal static class SpecialDutyShuttleLabelUtility
    {
        public static string ReplaceLabel(ThingWithComps thing, string result)
        {
            if (thing == null || ThingDefOf.Shuttle == null || thing.def != ThingDefOf.Shuttle || string.IsNullOrEmpty(result))
            {
                return result;
            }
            if (!SpecialDutyUtility.IsSpecialDutyShuttle(thing))
            {
                return result;
            }
            string customLabel = "Kurin_SpecialDuty_ShuttleLabel".Translate().Resolve();
            if (!string.IsNullOrEmpty(thing.def.label)
                && result.StartsWith(thing.def.label, StringComparison.OrdinalIgnoreCase))
            {
                return customLabel + result.Substring(thing.def.label.Length);
            }
            return customLabel;
        }
    }

    [HarmonyPatch(typeof(Caravan), nameof(Caravan.GetGizmos))]
    public static class Patch_Caravan_GetGizmos_SpecialDuty
    {
        public static IEnumerable<Gizmo> Postfix(IEnumerable<Gizmo> __result, Caravan __instance)
        {
            foreach (Gizmo gizmo in __result)
            {
                yield return gizmo;
            }
            if (__instance == null || !__instance.IsPlayerControlled || __instance.pather.Moving || Find.QuestManager == null)
            {
                yield break;
            }
            List<Quest> activeQuests = Find.QuestManager.ActiveQuestsListForReading;
            for (int i = 0; i < activeQuests.Count; i++)
            {
                Quest q = activeQuests[i];
                if (q.State != QuestState.Ongoing)
                {
                    continue;
                }
                List<QuestPart> parts = q.PartsListForReading;
                for (int j = 0; j < parts.Count; j++)
                {
                    if (parts[j] is QuestPart_SpecialDutyLend lendPart)
                    {
                        Command_Action cmd = lendPart.TryBuildCaravanDeliverGizmo(__instance);
                        if (cmd != null)
                        {
                            yield return cmd;
                        }
                    }
                }
            }
        }
    }

    public static class SpecialDutyDebugActions
    {
        [DebugAction("Quests", "Kurin: Special Duty (Royalty Shuttle)", actionType = DebugActionType.Action, allowedGameStates = AllowedGameStates.Playing)]
        private static void TriggerSpecialDutyRoyalty()
        {
            TriggerSpecialDutyVariant(forceUseShuttle: true);
        }

        [DebugAction("Quests", "Kurin: Special Duty (No Royalty Caravan)", actionType = DebugActionType.Action, allowedGameStates = AllowedGameStates.Playing)]
        private static void TriggerSpecialDutyNoRoyalty()
        {
            TriggerSpecialDutyVariant(forceUseShuttle: false);
        }

        private static void TriggerSpecialDutyVariant(bool forceUseShuttle)
        {
            Faction battleFoxes = SpecialDutyUtility.FindBattleFoxesFaction();
            if (battleFoxes == null || battleFoxes.defeated)
            {
                Messages.Message("Kurin_SpecialDuty_DebugNeedBattleFoxes".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                return;
            }

            Map map = Find.CurrentMap != null && Find.CurrentMap.IsPlayerHome && Find.CurrentMap.Tile.Valid && Find.CurrentMap.Tile.LayerDef != null && !Find.CurrentMap.Tile.LayerDef.isSpace
                ? Find.CurrentMap
                : SpecialDutyUtility.ResolvePlayerSurfaceMap(null);

            if (map == null)
            {
                Messages.Message("Kurin_SpecialDuty_DebugNoDeliverySite".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                return;
            }

            if (forceUseShuttle)
            {
                if ((!ModsConfig.RoyaltyActive && !ModsConfig.IdeologyActive)
                    || ThingDefOf.Shuttle == null
                    || TransportShipDefOf.Ship_Shuttle == null)
                {
                    Messages.Message("Kurin_SpecialDuty_DebugNoShuttle".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                    return;
                }
            }
            else
            {
                if (!SpecialDutyUtility.HasAnyFriendlyDeliverySite(battleFoxes, map))
                {
                    Messages.Message("Kurin_SpecialDuty_DebugNoDeliverySite".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                    return;
                }
            }

            QuestScriptDef questDef = Kurin_DefOf.Kurin_Quest_SpecialDuty;
            if (questDef == null)
            {
                Log.Error("[Kurin] Kurin_Quest_SpecialDuty QuestScriptDef is null.");
                return;
            }

            Slate slate = new Slate();
            slate.Set("forceUseShuttle", forceUseShuttle);
            slate.Set("debugBypassConditions", true);
            if (map != null)
            {
                slate.Set("map", map);
                slate.Set("points", StorytellerUtility.DefaultThreatPointsNow(map));
            }

            Quest quest = QuestUtility.GenerateQuestAndMakeAvailable(questDef, slate);
            if (quest != null && quest.root.sendAvailableLetter)
            {
                QuestUtility.SendLetterQuestAvailable(quest);
            }
        }
    }
}
