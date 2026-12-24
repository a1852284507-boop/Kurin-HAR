using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace Kurin
{
    public static class SpecialDutyUtility
    {
        public const string QuestTag = "Kurin_SpecialDuty";
        public const string MaleOnlyShuttleTag = "Kurin_SpecialDuty_MaleOnly";
        public const int MinGoodwillRequired = 75;
        public const int DeliveryTimeoutTicks = 8 * GenDate.TicksPerDay;
        public const int ShuttleWaitTicks = 3 * GenDate.TicksPerDay;

        public static Faction FindBattleFoxesFaction()
        {
            return Find.FactionManager?.FirstFactionOfDef(Kurin_DefOf.Kurin_Faction_Hostile);
        }

        public static bool IsFriendlyRelationForQuest(Faction battleFoxes)
        {
            return battleFoxes != null
                && !battleFoxes.defeated
                && battleFoxes.RelationKindWith(Faction.OfPlayer) == FactionRelationKind.Ally
                && battleFoxes.PlayerGoodwill >= MinGoodwillRequired;
        }

        public static bool IsEligibleColonist(Pawn p)
        {
            if (p == null || p.Dead || !p.IsFreeColonist || p.IsSlave || p.IsQuestLodger())
            {
                return false;
            }
            if (p.gender != Gender.Male)
            {
                return false;
            }
            if (!DevelopmentalStageExtensions.Adult(p.DevelopmentalStage))
            {
                return false;
            }
            if (p.Downed || p.InMentalState || p.health == null || p.health.capacities == null)
            {
                return false;
            }
            if (!p.health.capacities.CanBeAwake
                || !p.health.capacities.CapableOf(PawnCapacityDefOf.Moving)
                || !p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
            {
                return false;
            }
            return true;
        }

        public static bool IsSpecialDutyShuttle(Thing thing)
        {
            return thing != null
                && thing.def == ThingDefOf.Shuttle
                && thing.questTags != null
                && thing.questTags.Contains(MaleOnlyShuttleTag);
        }

        public static Map ResolvePlayerSurfaceMap(Slate slate)
        {
            Map map = slate?.Get<Map>("map") ?? Find.AnyPlayerHomeMap;
            if (map != null && map.IsPlayerHome && map.Tile.Valid && map.Tile.LayerDef != null && !map.Tile.LayerDef.isSpace)
            {
                return map;
            }
            List<Map> maps = Find.Maps;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m != null && m.IsPlayerHome && m.Tile.Valid && m.Tile.LayerDef != null && !m.Tile.LayerDef.isSpace)
                {
                    return m;
                }
            }
            return null;
        }

        public static bool HasEligibleColonistAndPopulation(Map map)
        {
            if (map == null || map.mapPawns == null)
            {
                return false;
            }
            List<Pawn> colonists = map.mapPawns.FreeColonists;
            if (colonists.Count < 2)
            {
                return false;
            }
            for (int i = 0; i < colonists.Count; i++)
            {
                if (IsEligibleColonist(colonists[i]))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool HasActiveOrPendingQuest()
        {
            if (Find.QuestManager == null)
            {
                return false;
            }
            List<Quest> quests = Find.QuestManager.QuestsListForReading;
            for (int i = 0; i < quests.Count; i++)
            {
                Quest q = quests[i];
                if ((q.State == QuestState.Ongoing || q.State == QuestState.NotYetAccepted)
                    && q.tags != null
                    && q.tags.Contains(QuestTag))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsFriendlyBattleFoxesDeliverySite(WorldObject obj, Faction battleFoxes)
        {
            if (obj == null || !obj.Spawned || battleFoxes == null || battleFoxes.defeated)
            {
                return false;
            }
            if (obj.Faction != battleFoxes || battleFoxes.HostileTo(Faction.OfPlayer))
            {
                return false;
            }
            if (obj is Settlement settlement)
            {
                return settlement.Visitable;
            }
            if (obj is WorldObject_RaidingCamp camp)
            {
                return camp.Visitable;
            }
            return false;
        }

        public static WorldObject FindNearestFriendlySite(Faction battleFoxes, Map map)
        {
            if (battleFoxes == null || Find.WorldObjects == null)
            {
                return null;
            }
            List<WorldObject> all = Find.WorldObjects.AllWorldObjects;
            WorldObject best = null;
            float bestDist = float.MaxValue;
            PlanetTile refTile = map != null ? map.Tile : PlanetTile.Invalid;

            for (int i = 0; i < all.Count; i++)
            {
                WorldObject obj = all[i];
                if (!IsFriendlyBattleFoxesDeliverySite(obj, battleFoxes))
                {
                    continue;
                }
                if (refTile.Valid)
                {
                    if (!obj.Tile.Valid || obj.Tile.Layer != refTile.Layer)
                    {
                        continue;
                    }
                    if (Find.WorldReachability != null && !Find.WorldReachability.CanReach(refTile, obj.Tile))
                    {
                        continue;
                    }
                    float dist = Find.WorldGrid.ApproxDistanceInTiles(refTile, obj.Tile);
                    if (dist > 32f)
                    {
                        continue;
                    }
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = obj;
                    }
                }
                else
                {
                    return obj;
                }
            }
            return best;
        }

        public static bool HasAnyFriendlyDeliverySite(Faction battleFoxes, Map map)
        {
            return FindNearestFriendlySite(battleFoxes, map) != null;
        }

        public static bool HasDeliverySiteAtTile(PlanetTile tile, Faction battleFoxes)
        {
            if (Find.WorldObjects == null || battleFoxes == null || !tile.Valid)
            {
                return false;
            }
            foreach (WorldObject obj in Find.WorldObjects.ObjectsAt(tile))
            {
                if (IsFriendlyBattleFoxesDeliverySite(obj, battleFoxes))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
