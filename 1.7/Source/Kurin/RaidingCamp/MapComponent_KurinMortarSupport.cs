using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace Kurin
{
    /// <summary>
    /// Fires staggered vanilla high-explosive mortar shells requested through the comms console
    /// from an upgraded Battle Foxes raiding camp. Automatically selects hostile targets spread
    /// across the map to cover a wider area. Zero per-tick overhead when no volley is active.
    /// </summary>
    public class MapComponent_KurinMortarSupport : MapComponent
    {
        private class MortarVolley : IExposable
        {
            public IntVec3 launchOriginCell;
            public int shellsRemaining;
            public int nextShellTick;
            public int intervalTicks = 25;
            public float scatterRadius = 2.5f;
            public Pawn instigator;
            public List<IntVec3> previousTargetCells = new List<IntVec3>();

            public void ExposeData()
            {
                Scribe_Values.Look(ref launchOriginCell, "launchOriginCell");
                Scribe_Values.Look(ref shellsRemaining, "shellsRemaining", 0);
                Scribe_Values.Look(ref nextShellTick, "nextShellTick", 0);
                Scribe_Values.Look(ref intervalTicks, "intervalTicks", 25);
                Scribe_Values.Look(ref scatterRadius, "scatterRadius", 2.5f);
                Scribe_References.Look(ref instigator, "instigator");
                Scribe_Collections.Look(ref previousTargetCells, "previousTargetCells", LookMode.Value);
                if (Scribe.mode == LoadSaveMode.PostLoadInit && previousTargetCells == null)
                {
                    previousTargetCells = new List<IntVec3>();
                }
            }
        }

        private List<MortarVolley> activeVolleys = new List<MortarVolley>();

        public MapComponent_KurinMortarSupport(Map map)
            : base(map)
        {
        }

        public void StartAutoTargetVolley(int shellCount, float scatterRadius, Pawn instigator)
        {
            if (shellCount <= 0)
            {
                return;
            }
            if (!CellFinder.TryFindRandomEdgeCellWith(c => c.InBounds(map) && !c.Roofed(map), map, 0f, out IntVec3 origin)
                && !CellFinder.TryFindRandomEdgeCellWith(c => c.InBounds(map), map, 0f, out origin))
            {
                origin = map.Center;
            }
            activeVolleys.Add(new MortarVolley
            {
                launchOriginCell = origin,
                shellsRemaining = shellCount,
                nextShellTick = Find.TickManager.TicksGame + 30,
                intervalTicks = 25,
                scatterRadius = Mathf.Max(0.5f, scatterRadius),
                instigator = instigator,
                previousTargetCells = new List<IntVec3>()
            });
        }

        public override void MapComponentTick()
        {
            if (activeVolleys.Count == 0)
            {
                return;
            }
            int now = Find.TickManager.TicksGame;
            ThingDef shellDef = null;
            SoundDef launchSound = null;

            for (int i = activeVolleys.Count - 1; i >= 0; i--)
            {
                MortarVolley volley = activeVolleys[i];
                if (now < volley.nextShellTick)
                {
                    continue;
                }
                if (shellDef == null)
                {
                    shellDef = DefDatabase<ThingDef>.GetNamed("Bullet_Shell_HighExplosive", false);
                    if (shellDef == null)
                    {
                        Log.Error("[Kurin][RaidingCamp] Missing Bullet_Shell_HighExplosive def for mortar support.");
                        activeVolleys.Clear();
                        return;
                    }
                    launchSound = DefDatabase<SoundDef>.GetNamed("Mortar_LaunchA", false);
                }

                if (!TryPickSpreadHostileTarget(volley.previousTargetCells, out IntVec3 chosenCenter, out bool alreadyStruck))
                {
                    // No active hostile threats remain; cancel remaining shells to avoid friendly fire.
                    activeVolleys.RemoveAt(i);
                    continue;
                }

                float localScatter = alreadyStruck ? volley.scatterRadius * 1.4f : volley.scatterRadius;
                IntVec3 impactCell = PickImpactCell(chosenCenter, localScatter);
                if (volley.previousTargetCells == null)
                {
                    volley.previousTargetCells = new List<IntVec3>();
                }
                volley.previousTargetCells.Add(chosenCenter);

                IntVec3 originCell = volley.launchOriginCell.InBounds(map) ? volley.launchOriginCell : impactCell;
                Thing spawned = GenSpawn.Spawn(shellDef, originCell, map);
                Projectile proj = spawned as Projectile;
                if (proj == null)
                {
                    if (spawned != null && !spawned.Destroyed)
                    {
                        spawned.Destroy(DestroyMode.Vanish);
                    }
                    activeVolleys.RemoveAt(i);
                    continue;
                }
                volley.shellsRemaining--;
                volley.nextShellTick = now + volley.intervalTicks;
                if (volley.shellsRemaining <= 0)
                {
                    activeVolleys.RemoveAt(i);
                }
                proj.Launch(
                    volley.instigator,
                    originCell.ToVector3Shifted(),
                    new LocalTargetInfo(impactCell),
                    new LocalTargetInfo(chosenCenter),
                    ProjectileHitFlags.All);
                launchSound?.PlayOneShot(new TargetInfo(originCell, map));
            }
        }

        private bool TryPickSpreadHostileTarget(List<IntVec3> previousCells, out IntVec3 targetCell, out bool alreadyStruck)
        {
            targetCell = IntVec3.Invalid;
            alreadyStruck = false;

            List<IntVec3> openSkyTargets = new List<IntVec3>();
            List<IntVec3> allTargets = new List<IntVec3>();

            HashSet<IAttackTarget> hostiles = map.attackTargetsCache.TargetsHostileToColony;
            foreach (IAttackTarget target in hostiles)
            {
                if (target == null || !GenHostility.IsActiveThreatToPlayer(target))
                {
                    continue;
                }
                Thing th = target.Thing;
                if (th != null && th.Spawned && th.Position.InBounds(map) && !th.Position.Fogged(map))
                {
                    allTargets.Add(th.Position);
                    RoofDef roof = th.Position.GetRoof(map);
                    if (roof == null || !roof.isThickRoof)
                    {
                        openSkyTargets.Add(th.Position);
                    }
                }
            }

            List<IntVec3> candidates = openSkyTargets.Count > 0 ? openSkyTargets : allTargets;
            if (candidates.Count == 0)
            {
                return false;
            }

            if (previousCells == null || previousCells.Count == 0)
            {
                targetCell = candidates.RandomElement();
                return true;
            }

            float bestScore = float.MinValue;
            IntVec3 bestCell = candidates[0];
            float bestMinDistSq = 0f;

            for (int i = 0; i < candidates.Count; i++)
            {
                IntVec3 cand = candidates[i];
                float minDistSq = float.MaxValue;
                for (int j = 0; j < previousCells.Count; j++)
                {
                    float dSq = (cand - previousCells[j]).LengthHorizontalSquared;
                    if (dSq < minDistSq)
                    {
                        minDistSq = dSq;
                    }
                }
                float minDist = Mathf.Sqrt(minDistSq);
                float score = minDist + Rand.Range(0f, 1.5f);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestCell = cand;
                    bestMinDistSq = minDistSq;
                }
            }

            targetCell = bestCell;
            alreadyStruck = bestMinDistSq < 4f; // within 2 cells of a previously targeted spot
            return true;
        }

        private IntVec3 PickImpactCell(IntVec3 center, float radius)
        {
            int maxIdx = Mathf.Clamp(GenRadial.NumCellsInRadius(radius) - 1, 0, GenRadial.RadialPattern.Length - 1);
            for (int attempt = 0; attempt < 20; attempt++)
            {
                IntVec3 candidate = center + GenRadial.RadialPattern[Rand.RangeInclusive(0, maxIdx)];
                if (candidate.InBounds(map))
                {
                    RoofDef roof = candidate.GetRoof(map);
                    if (roof == null || !roof.isThickRoof)
                    {
                        return candidate;
                    }
                }
            }
            return center;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref activeVolleys, "activeVolleys", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && activeVolleys == null)
            {
                activeVolleys = new List<MortarVolley>();
            }
        }
    }
}
