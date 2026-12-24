using RimWorld;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace Kurin
{
    /// <summary>
    /// Root node for the Battle Foxes "The Warlord's Challenge" quest.
    /// Auto-accepts and spawns a single Battle Foxes warlord outside the colony
    /// to challenge an eligible handsome male combatant to a short off-map duel.
    /// </summary>
    public class QuestNode_Root_WarlordChallenge : QuestNode
    {
        protected override bool TestRunInt(Slate slate)
        {
            bool debugBypass = slate.Get("debugBypassConditions", false);
            Faction battleFoxes = slate.Get<Faction>("battleFoxes") ?? WarlordChallengeUtility.FindBattleFoxesFaction();
            if (battleFoxes == null || battleFoxes.defeated)
            {
                return false;
            }
            if (!debugBypass)
            {
                if (!WarlordChallengeUtility.IsNeutralRelationForQuest(battleFoxes))
                {
                    return false;
                }
                if (WarlordChallengeUtility.HasActiveQuest())
                {
                    return false;
                }
            }

            WarlordChallengeConfig cfg = WarlordChallengeConfig.Get(Kurin_DefOf.Kurin_Quest_WarlordChallenge);
            Map map = ResolveTargetMap(slate, cfg, debugBypass);
            if (map == null)
            {
                return false;
            }
            return RCellFinder.TryFindRandomPawnEntryCell(out _, map, CellFinder.EdgeRoadChance_Neutral);
        }

        protected override void RunInt()
        {
            Slate slate = QuestGen.slate;
            Quest quest = QuestGen.quest;

            bool debugBypass = slate.Get("debugBypassConditions", false);
            WarlordChallengeConfig cfg = WarlordChallengeConfig.Get(Kurin_DefOf.Kurin_Quest_WarlordChallenge);
            Map map = ResolveTargetMap(slate, cfg, debugBypass);
            Faction battleFoxes = slate.Get<Faction>("battleFoxes") ?? WarlordChallengeUtility.FindBattleFoxesFaction();
            if (map == null || battleFoxes == null || battleFoxes.defeated)
            {
                Log.Error("[Kurin][WarlordChallenge] Missing target map or Battle Foxes faction.");
                return;
            }

            Pawn challenger = WarlordChallengeUtility.PickChallenger(map, cfg, debugBypass);
            if (challenger == null)
            {
                Log.Error("[Kurin][WarlordChallenge] No eligible challenger found.");
                return;
            }

            PawnKindDef warlordKind = WarlordChallengeUtility.PickWarlordKind(challenger, battleFoxes);
            PawnGenerationRequest request = new PawnGenerationRequest(
                warlordKind,
                battleFoxes,
                PawnGenerationContext.NonPlayer,
                tile: map.Tile,
                forceGenerateNewPawn: true,
                mustBeCapableOfViolence: true,
                fixedGender: Gender.Female);
            Pawn warlord = PawnGenerator.GeneratePawn(request);
            if (warlord == null)
            {
                Log.Error("[Kurin][WarlordChallenge] Failed to generate warlord pawn.");
                return;
            }

            if (warlord.needs?.food != null)
            {
                warlord.needs.food.CurLevel = warlord.needs.food.MaxLevel;
            }
            if (warlord.needs?.rest != null)
            {
                warlord.needs.rest.CurLevel = warlord.needs.rest.MaxLevel;
            }
            // Give enough survival meals so the warlord does not starve during waitDays + joinOfferDays.
            if (warlord.inventory?.innerContainer != null && ThingDefOf.MealSurvivalPack != null)
            {
                Thing meals = ThingMaker.MakeThing(ThingDefOf.MealSurvivalPack);
                meals.stackCount = 6;
                if (!warlord.inventory.innerContainer.TryAdd(meals, canMergeWithExistingStacks: true))
                {
                    meals.Destroy(DestroyMode.Vanish);
                }
            }

            if (!RCellFinder.TryFindRandomPawnEntryCell(out IntVec3 entryCell, map, CellFinder.EdgeRoadChance_Neutral))
            {
                Log.Error("[Kurin][WarlordChallenge] Could not find a valid pawn entry cell on map.");
                warlord.Destroy(DestroyMode.Vanish);
                return;
            }

            GenSpawn.Spawn(warlord, entryCell, map);

            if (!RCellFinder.TryFindRandomSpotJustOutsideColony(
                entryCell,
                map,
                warlord,
                out IntVec3 chillSpot,
                c => warlord.CanReach(c, PathEndMode.OnCell, Danger.Deadly)))
            {
                chillSpot = entryCell;
            }

            LordMaker.MakeNewLord(
                battleFoxes,
                new LordJob_WarlordChallenge(chillSpot),
                map,
                new[] { warlord });

            // Pass plain string (not colored/tagged) so [challengerName] resolves cleanly in questDescriptionRules.
            slate.Set("challengerName", challenger.LabelShort);
            slate.Set("battleFoxes", battleFoxes);
            slate.Set("map", map);

            int now = Find.TickManager.TicksGame;
            int waitExpireTick = now + Mathf.RoundToInt(cfg.waitDays * GenDate.TicksPerDay);

            string acceptJoinSignal = QuestGen.GenerateNewSignal("WarlordChallengeAcceptJoin");
            string declineJoinSignal = QuestGen.GenerateNewSignal("WarlordChallengeDeclineJoin");

            QuestUtility.AddQuestTag(ref quest.tags, WarlordChallengeUtility.QuestTag);

            if (!battleFoxes.Hidden)
            {
                QuestPart_InvolvedFactions involved = new QuestPart_InvolvedFactions();
                involved.factions.Add(battleFoxes);
                quest.AddPart(involved);
            }

            QuestPart_WarlordChallenge part = new QuestPart_WarlordChallenge
            {
                warlord = warlord,
                challenger = challenger,
                battleFoxes = battleFoxes,
                map = map,
                stage = WarlordChallengeStage.WaitingForResponse,
                waitExpireTick = waitExpireTick,
                returnCell = chillSpot,
                acceptJoinSignal = acceptJoinSignal,
                declineJoinSignal = declineJoinSignal,
                inSignalEnable = slate.Get<string>("inSignal")
            };
            quest.AddPart(part);
        }

        private static Map ResolveTargetMap(Slate slate, WarlordChallengeConfig cfg, bool debugBypass)
        {
            Map map = slate.Get<Map>("map");
            if (IsValidSurfaceHomeMap(map) && WarlordChallengeUtility.PickChallenger(map, cfg, debugBypass) != null)
            {
                return map;
            }
            if (IsValidSurfaceHomeMap(Find.CurrentMap) && WarlordChallengeUtility.PickChallenger(Find.CurrentMap, cfg, debugBypass) != null)
            {
                return Find.CurrentMap;
            }
            foreach (Map m in Find.Maps)
            {
                if (IsValidSurfaceHomeMap(m) && WarlordChallengeUtility.PickChallenger(m, cfg, debugBypass) != null)
                {
                    return m;
                }
            }
            return null;
        }

        private static bool IsValidSurfaceHomeMap(Map m)
        {
            return m != null && m.IsPlayerHome && m.Tile.Valid && m.Tile.LayerDef != null && !m.Tile.LayerDef.isSpace;
        }
    }
}
