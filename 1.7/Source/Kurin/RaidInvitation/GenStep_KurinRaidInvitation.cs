﻿using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace Kurin
{
    /// <summary>
    /// Vanilla-style site map GenStep (linked through GenStepDef.linkWithSite).
    /// Runs while the target site map is being generated and spawns:
    ///  - the target faction's trader caravan (same group kind and lord job as
    ///    vanilla "attack caravan" encounter) worth sitePart.parms.threatPoints;
    ///  - Battle Foxes allies using the same points.
    /// </summary>
    public class GenStep_KurinRaidInvitation : GenStep
    {
        /// <summary>
        /// 战狐友军点数倍率。战狐 Combat 组的兵种战斗力普遍偏高（50~200），
        /// 原版选兵还会偏向昂贵兵种，同样点数下人数只有商队守卫的一半左右，
        /// 所以按 2 倍点数补足人数；想严格同点数就把这里改成 1f。
        /// </summary>
        private const float AllyPointsFactor = 2f;

        public override int SeedPart => 1938475612;

        public override void Generate(Map map, GenStepParams parms)
        {
            SitePart sitePart = parms.sitePart;
            Site site = sitePart?.site;
            if (map == null || sitePart == null || site == null)
            {
                return;
            }
            Faction enemyFaction = site.Faction;
            if (enemyFaction == null)
            {
                return;
            }
            float points = sitePart.parms.threatPoints;
            IntVec3 center = map.Center;
            if (MapGenerator.TryGetVar<CellRect>("RectOfInterest", out CellRect rect))
            {
                center = rect.CenterCell;
            }
            IntVec3 enemySpot = FindStandableSpotNear(map, center, 10);
            MapGenerator.rootsToUnfog.Add(enemySpot);

            List<Pawn> enemies = PawnGroupMakerUtility.GeneratePawns(new PawnGroupMakerParms
            {
                groupKind = PawnGroupKindDefOf.Trader,
                faction = enemyFaction,
                tile = map.Tile,
                points = points,
                dontUseSingleUseRocketLaunchers = true
            }, warnOnZeroResults: false).ToList();
            for (int i = 0; i < enemies.Count; i++)
            {
                IntVec3 cell = CellFinder.RandomClosewalkCellNear(enemySpot, map, 8);
                GenSpawn.Spawn(enemies[i], cell, map, Rot4.Random);
            }
            if (enemies.Count > 0)
            {
                LordMaker.MakeNewLord(enemyFaction, new LordJob_DefendAttackedTraderCaravan(enemySpot), map, enemies);
            }

            Faction battleFoxes = Find.FactionManager.FirstFactionOfDef(Kurin_DefOf.Kurin_Faction_Hostile);
            if (battleFoxes != null && !battleFoxes.defeated && !battleFoxes.HostileTo(Faction.OfPlayer) && battleFoxes.HostileTo(enemyFaction))
            {
                SpawnFriendlyRaid(map, battleFoxes, points * AllyPointsFactor, enemySpot);
            }
        }

        /// <summary>
        /// 友军支援走原版 IncidentWorker_RaidFriendly 的流程：
        /// ImmediateAttackFriendly 策略 + EdgeWalkIn 进场（从地图边缘走入），
        /// 领主任务为 LordJob_AssistColony（主动索敌）。
        /// </summary>
        private static void SpawnFriendlyRaid(Map map, Faction faction, float points, IntVec3 targetSpot)
        {
            IncidentParms parms = new IncidentParms
            {
                target = map,
                faction = faction,
                points = Mathf.Max(points, 75f),
                raidStrategy = RaidStrategyDefOf.ImmediateAttackFriendly,
                raidArrivalMode = PawnsArrivalModeDefOf.EdgeWalkIn
            };
            PawnGroupMakerParms groupParms = IncidentParmsUtility.GetDefaultPawnGroupMakerParms(PawnGroupKindDefOf.Combat, parms, ensureCanGenerateAtLeastOnePawn: true);
            List<Pawn> pawns = PawnGroupMakerUtility.GeneratePawns(
                groupParms,
                warnOnZeroResults: false).ToList();
            if (pawns.Count == 0)
            {
                return;
            }
            // 原版 EdgeWalkIn.TryResolveRaidSpawnCenter 会走 RCellFinder.TryFindRandomPawnEntryCell
            // → Reachability.CanReachColony → MapGenerator.PlayerStartSpot，而 GenStep 阶段该值还没设置，
            // 会刷成百上千条 "Accessing player start spot before setting it."。
            // 这里只自己选边缘刷入格，Arrive / MakeLords 仍走原版 EdgeWalkIn + AssistColony。
            IntVec3 entryCell = TryFindAllyEntryCell(map, targetSpot, out IntVec3 found)
                ? found
                : CellFinder.RandomEdgeCell(map);
            parms.spawnCenter = entryCell;
            parms.spawnRotation = Rot4.FromAngleFlat((targetSpot - entryCell).AngleFlat);
            parms.raidArrivalMode.Worker.Arrive(pawns, parms);
            parms.raidStrategy.Worker.MakeLords(parms, pawns);
        }

        private static bool TryFindAllyEntryCell(Map map, IntVec3 target, out IntVec3 cell)
        {
            if (CellFinder.TryFindRandomEdgeCellWith((IntVec3 c) => c.Standable(map)
                && map.reachability.CanReach(c, target, PathEndMode.OnCell, TraverseMode.PassDoors, Danger.Deadly),
                map, 0f, out cell))
            {
                return true;
            }
            return CellFinder.TryFindRandomEdgeCellWith((IntVec3 c) => c.Standable(map), map, 0f, out cell);
        }

        private static IntVec3 FindStandableSpotNear(Map map, IntVec3 near, int radius)
        {
            TraverseParms traverseParms = TraverseParms.For(TraverseMode.PassDoors);
            if (CellFinder.TryFindRandomCellNear(near, map, radius,
                (IntVec3 c) => c.Standable(map) && map.reachability.CanReachMapEdge(c, traverseParms),
                out IntVec3 result))
            {
                return result;
            }
            if (CellFinder.TryFindRandomCellNear(near, map, radius, (IntVec3 c) => c.Standable(map), out result))
            {
                return result;
            }
            return CellFinder.RandomClosewalkCellNear(near, map, radius + 6);
        }
    }
}
