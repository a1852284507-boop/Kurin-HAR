using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using LudeonTK;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace Kurin
{
    /// <summary>
    /// Intercepts regular Battle Foxes RaidEnemy incidents and replaces them
    /// with the Urgent Parley quest when Battle Foxes are hostile.
    /// </summary>
    [HarmonyPatch(typeof(IncidentWorker_RaidEnemy), "TryExecuteWorker")]
    public static class Patch_IncidentWorker_RaidEnemy_UrgentParley
    {
        private static readonly MethodInfo TryResolveRaidFactionMethod =
            AccessTools.Method(typeof(IncidentWorker_RaidEnemy), "TryResolveRaidFaction");

        private static bool Prefix(IncidentWorker_RaidEnemy __instance, IncidentParms parms, ref bool __result)
        {
            if (UrgentParleyUtility.SuppressRaidReplacement)
            {
                return true;
            }
            if (parms == null || !(parms.target is Map map) || !map.IsPlayerHome || !map.Tile.Valid || map.Tile.LayerDef == null || map.Tile.LayerDef.isSpace)
            {
                return true;
            }
            if (parms.forced || parms.raidStrategy != null || parms.raidArrivalMode != null || parms.quest != null || parms.controllerPawn != null || parms.silent || !parms.customLetterText.NullOrEmpty())
            {
                return true;
            }

            UrgentParleyConfig cfg = UrgentParleyConfig.Get(Kurin_DefOf.Kurin_Quest_UrgentParley);
            if (UrgentParleyUtility.HasActiveParleyQuest() || UrgentParleyUtility.IsOnCooldown(cfg))
            {
                return true;
            }

            if (parms.points <= 0f)
            {
                parms.points = StorytellerUtility.DefaultThreatPointsNow(map);
            }

            if (parms.faction == null)
            {
                if (TryResolveRaidFactionMethod == null)
                {
                    return true;
                }
                object resolved = TryResolveRaidFactionMethod.Invoke(__instance, new object[] { parms });
                if (!(resolved is bool ok) || !ok)
                {
                    return true;
                }
            }

            Faction battleFoxes = parms.faction;
            if (battleFoxes == null || battleFoxes.def != Kurin_DefOf.Kurin_Faction_Hostile || battleFoxes.defeated)
            {
                return true;
            }
            if (battleFoxes.RelationKindWith(Faction.OfPlayer) != FactionRelationKind.Hostile)
            {
                return true;
            }

            if (!Rand.Chance(Mathf.Clamp01(cfg.replaceRaidChance)))
            {
                return true;
            }

            if (UrgentParleyUtility.TryStartParley(map, battleFoxes, parms.points, debugBypass: false))
            {
                parms.target.StoryState.lastRaidFaction = battleFoxes;
                __result = true;
                return false;
            }

            return true;
        }
    }

    [HarmonyPatch(typeof(Pawn), nameof(Pawn.PostApplyDamage))]
    public static class Patch_Pawn_PostApplyDamage_UrgentParley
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
            QuestPart_UrgentParley part = UrgentParleyUtility.FindActivePartForNegotiator(__instance);
            if (part != null)
            {
                part.Notify_NegotiatorHarmedByPlayer(__instance.Dead);
            }
        }
    }

    [HarmonyPatch(typeof(TradeDeal), nameof(TradeDeal.TryExecute))]
    public static class Patch_TradeDeal_TryExecute_UrgentParley
    {
        private static bool Prefix(TradeDeal __instance, ref bool actuallyTraded, ref bool __result)
        {
            if (!(TradeSession.trader is UrgentParleyTrader parleyTrader))
            {
                return true;
            }
            QuestPart_UrgentParley questPart = parleyTrader.questPart;
            if (questPart == null || questPart.resolved)
            {
                actuallyTraded = false;
                __result = true;
                return false;
            }

            List<Tradeable> all = __instance.AllTradeables;
            float offeredValue = 0f;
            for (int i = 0; i < all.Count; i++)
            {
                Tradeable tr = all[i];
                if (tr != null && tr.ActionToDo == TradeAction.PlayerSells)
                {
                    offeredValue += tr.CurTotalCurrencyCostForDestination;
                }
            }
            int offeredInt = Mathf.RoundToInt(offeredValue);
            int required = questPart.requiredSilver;

            if (offeredInt < required)
            {
                int deficit = required - offeredInt;
                TaggedString text = "Kurin_UrgentParley_ConfirmInsufficient".Translate(offeredInt, deficit);
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    text,
                    () =>
                    {
                        if (questPart.resolved)
                        {
                            return;
                        }
                        Find.WindowStack.WindowOfType<Dialog_Trade>()?.Close(true);
                        questPart.OnTributeInsufficientConfirmed();
                    },
                    destructive: true,
                    title: "Kurin_UrgentParley_ConfirmTitle".Translate()));
            }
            else
            {
                int excessGoodwill = UrgentParleyUtility.CalculateGiftGoodwill(
                    Mathf.Max(0f, offeredValue - required),
                    parleyTrader.battleFoxes);
                TaggedString text = "Kurin_UrgentParley_ConfirmSufficient".Translate(excessGoodwill);
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    text,
                    () =>
                    {
                        if (questPart.resolved || !TradeSession.Active || TradeSession.trader != parleyTrader || !parleyTrader.CanTradeNow)
                        {
                            return;
                        }
                        for (int i = 0; i < all.Count; i++)
                        {
                            if (all[i] != null && all[i].ActionToDo == TradeAction.PlayerSells)
                            {
                                all[i].ResolveTrade();
                            }
                        }
                        SoundDefOf.ExecuteTrade.PlayOneShotOnCamera();
                        Find.WindowStack.WindowOfType<Dialog_Trade>()?.Close(false);
                        questPart.OnTributePaid(excessGoodwill);
                    },
                    title: "Kurin_UrgentParley_ConfirmTitle".Translate()));
            }

            actuallyTraded = false;
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(FactionGiftUtility), nameof(FactionGiftUtility.GetGoodwillChange), new[] { typeof(List<Tradeable>), typeof(Faction) })]
    public static class Patch_FactionGiftUtility_GetGoodwillChange_UrgentParley
    {
        private static void Postfix(List<Tradeable> tradeables, ref int __result)
        {
            if (!TradeSession.Active || !(TradeSession.trader is UrgentParleyTrader parleyTrader) || parleyTrader.questPart == null)
            {
                return;
            }
            float offeredValue = 0f;
            if (tradeables != null)
            {
                for (int i = 0; i < tradeables.Count; i++)
                {
                    Tradeable tr = tradeables[i];
                    if (tr != null && tr.ActionToDo == TradeAction.PlayerSells)
                    {
                        offeredValue += tr.CurTotalCurrencyCostForDestination;
                    }
                }
            }
            int offeredInt = Mathf.RoundToInt(offeredValue);
            int required = parleyTrader.questPart.requiredSilver;
            if (offeredInt < required)
            {
                __result = 0;
                return;
            }
            UrgentParleyConfig cfg = UrgentParleyConfig.Get(Kurin_DefOf.Kurin_Quest_UrgentParley);
            int excessGoodwill = UrgentParleyUtility.CalculateGiftGoodwill(
                Mathf.Max(0f, offeredValue - required),
                parleyTrader.battleFoxes);
            __result = Mathf.Max(0, cfg.baseTributeGoodwill) + excessGoodwill;
        }
    }

    [HarmonyPatch(typeof(Window), nameof(Window.PostClose))]
    public static class Patch_Window_PostClose_UrgentParley
    {
        private static void Postfix(Window __instance)
        {
            if (__instance is Dialog_Trade && TradeSession.trader is UrgentParleyTrader)
            {
                TradeSession.Close();
            }
        }
    }

    public static class UrgentParleyDebugActions
    {
        [DebugAction("Quests", "Kurin: Urgent Parley", actionType = DebugActionType.Action, allowedGameStates = AllowedGameStates.Playing)]
        private static void TriggerUrgentParley()
        {
            Faction battleFoxes = UrgentParleyUtility.FindBattleFoxesFaction();
            if (battleFoxes == null || battleFoxes.defeated)
            {
                Messages.Message("Kurin_UrgentParley_DebugNeedBattleFoxes".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                return;
            }
            if (!battleFoxes.HostileTo(Faction.OfPlayer))
            {
                Messages.Message("Kurin_UrgentParley_DebugFailed".Translate(), MessageTypeDefOf.RejectInput, historical: false);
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
                Messages.Message("Kurin_UrgentParley_DebugNeedMap".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                return;
            }

            float points = StorytellerUtility.DefaultThreatPointsNow(map);
            if (!UrgentParleyUtility.TryStartParley(map, battleFoxes, points, debugBypass: true))
            {
                Messages.Message("Kurin_UrgentParley_DebugFailed".Translate(), MessageTypeDefOf.RejectInput, historical: false);
            }
        }
    }
}
