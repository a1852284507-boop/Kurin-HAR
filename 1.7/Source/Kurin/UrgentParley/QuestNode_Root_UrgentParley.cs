using RimWorld;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace Kurin
{
    /// <summary>
    /// Root node for the Battle Foxes "Urgent Parley" quest.
    /// Spawns a single negotiator from a random Battle Foxes Combat pawn kind
    /// belonging to the neutral same-named hidden faction Kurin_Faction_Parley.
    /// </summary>
    public class QuestNode_Root_UrgentParley : QuestNode
    {
        protected override bool TestRunInt(Slate slate)
        {
            bool debugBypass = slate.Get("debugBypassConditions", false);
            Faction battleFoxes = slate.Get<Faction>("battleFoxes") ?? UrgentParleyUtility.FindBattleFoxesFaction();
            if (battleFoxes == null || battleFoxes.defeated)
            {
                return false;
            }
            if (!debugBypass)
            {
                if (battleFoxes.RelationKindWith(Faction.OfPlayer) != FactionRelationKind.Hostile)
                {
                    return false;
                }
                if (UrgentParleyUtility.HasActiveParleyQuest())
                {
                    return false;
                }
            }
            Map map = ResolveTargetMap(slate);
            return map != null;
        }

        protected override void RunInt()
        {
            Slate slate = QuestGen.slate;
            Quest quest = QuestGen.quest;

            Map map = ResolveTargetMap(slate);
            Faction battleFoxes = slate.Get<Faction>("battleFoxes") ?? UrgentParleyUtility.FindBattleFoxesFaction();
            if (map == null || battleFoxes == null || battleFoxes.defeated)
            {
                Log.Error("[Kurin][UrgentParley] Missing target map or Battle Foxes faction.");
                return;
            }

            float raidPoints = slate.Get("points", 0f);
            if (raidPoints <= 0f)
            {
                raidPoints = StorytellerUtility.DefaultThreatPointsNow(map);
            }

            UrgentParleyConfig cfg = UrgentParleyConfig.Get(Kurin_DefOf.Kurin_Quest_UrgentParley);
            Faction parleyFaction = UrgentParleyUtility.GetOrCreateParleyFaction(battleFoxes);
            if (parleyFaction == null)
            {
                return;
            }

            PawnKindDef kind = UrgentParleyUtility.PickRandomRaidPawnKind(battleFoxes);
            PawnGenerationRequest request = new PawnGenerationRequest(
                kind,
                parleyFaction,
                PawnGenerationContext.NonPlayer,
                tile: map.Tile,
                forceGenerateNewPawn: true,
                mustBeCapableOfViolence: true,
                fixedIdeo: ModsConfig.IdeologyActive ? battleFoxes.ideos?.PrimaryIdeo : null);
            Pawn negotiator = PawnGenerator.GeneratePawn(request);
            if (negotiator == null)
            {
                Log.Error("[Kurin][UrgentParley] Failed to generate negotiator pawn.");
                return;
            }

            if (negotiator.needs?.food != null)
            {
                negotiator.needs.food.CurLevel = negotiator.needs.food.MaxLevel;
            }
            if (negotiator.needs?.rest != null)
            {
                negotiator.needs.rest.CurLevel = negotiator.needs.rest.MaxLevel;
            }

            if (!RCellFinder.TryFindRandomPawnEntryCell(out IntVec3 entryCell, map, CellFinder.EdgeRoadChance_Neutral))
            {
                Log.Error("[Kurin][UrgentParley] Could not find a valid pawn entry cell on map.");
                negotiator.Destroy(DestroyMode.Vanish);
                return;
            }

            GenSpawn.Spawn(negotiator, entryCell, map);

            if (!RCellFinder.TryFindRandomSpotJustOutsideColony(
                entryCell,
                map,
                negotiator,
                out IntVec3 chillSpot,
                c => negotiator.CanReach(c, PathEndMode.OnCell, Danger.Deadly)))
            {
                chillSpot = entryCell;
            }

            LordMaker.MakeNewLord(
                parleyFaction,
                new LordJob_UrgentParley(chillSpot),
                map,
                new[] { negotiator });

            int requiredSilver = UrgentParleyUtility.ComputeRequiredSilver(raidPoints, cfg);
            int expireTick = Find.TickManager.TicksGame + Mathf.RoundToInt(cfg.stayDays * GenDate.TicksPerDay);

            QuestUtility.AddQuestTag(ref quest.tags, UrgentParleyUtility.QuestTag);

            QuestPart_InvolvedFactions involved = new QuestPart_InvolvedFactions();
            involved.factions.Add(battleFoxes);
            quest.AddPart(involved);

            QuestPart_UrgentParley part = new QuestPart_UrgentParley
            {
                negotiator = negotiator,
                battleFoxes = battleFoxes,
                parleyFaction = parleyFaction,
                map = map,
                savedRaidPoints = raidPoints,
                requiredSilver = requiredSilver,
                expireTick = expireTick,
                inSignalEnable = slate.Get<string>("inSignal")
            };
            quest.AddPart(part);
        }

        private static Map ResolveTargetMap(Slate slate)
        {
            Map map = slate.Get<Map>("map");
            if (map != null && map.IsPlayerHome && map.Tile.Valid && map.Tile.LayerDef != null && !map.Tile.LayerDef.isSpace)
            {
                return map;
            }
            if (Find.CurrentMap != null && Find.CurrentMap.IsPlayerHome && Find.CurrentMap.Tile.Valid && Find.CurrentMap.Tile.LayerDef != null && !Find.CurrentMap.Tile.LayerDef.isSpace)
            {
                return Find.CurrentMap;
            }
            foreach (Map m in Find.Maps)
            {
                if (m != null && m.IsPlayerHome && m.Tile.Valid && m.Tile.LayerDef != null && !m.Tile.LayerDef.isSpace)
                {
                    return m;
                }
            }
            return null;
        }
    }
}
