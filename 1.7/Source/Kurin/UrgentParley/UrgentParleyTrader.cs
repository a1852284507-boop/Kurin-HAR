using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace Kurin
{
    /// <summary>
    /// Virtual ITrader wrapper used with vanilla Dialog_Trade (giftsOnly: true).
    /// Points Faction to the real Battle Foxes faction (Kurin_Faction_Hostile)
    /// while using the neutral hidden-faction negotiator pawn for reachability and naming.
    /// </summary>
    public class UrgentParleyTrader : ITrader
    {
        public readonly QuestPart_UrgentParley questPart;
        public readonly Pawn negotiatorPawn;
        public readonly Faction battleFoxes;

        public UrgentParleyTrader(QuestPart_UrgentParley questPart)
        {
            this.questPart = questPart;
            this.negotiatorPawn = questPart?.negotiator;
            this.battleFoxes = questPart?.battleFoxes;
        }

        public TraderKindDef TraderKind => Kurin_DefOf.Kurin_Trader_Parley;

        public IEnumerable<Thing> Goods => Enumerable.Empty<Thing>();

        public int RandomPriceFactorSeed => negotiatorPawn != null
            ? Gen.HashCombineInt(negotiatorPawn.thingIDNumber, 1149275593)
            : 1149275593;

        public string TraderName => negotiatorPawn != null ? negotiatorPawn.LabelShort : string.Empty;

        public bool CanTradeNow => negotiatorPawn != null
            && negotiatorPawn.Spawned
            && !negotiatorPawn.Dead
            && !negotiatorPawn.Downed
            && questPart != null
            && !questPart.resolved
            && !questPart.timeoutLeaving;

        public float TradePriceImprovementOffsetForPlayer => 0f;

        public Faction Faction => battleFoxes;

        public TradeCurrency TradeCurrency => TradeCurrency.Silver;

        public IEnumerable<Thing> ColonyThingsWillingToBuy(Pawn playerNegotiator)
        {
            Map map = playerNegotiator?.Map ?? negotiatorPawn?.Map;
            if (map == null)
            {
                yield break;
            }

            HashSet<Thing> yielded = new HashSet<Thing>();

            List<Thing> allThings = map.listerThings.AllThings;
            for (int i = 0; i < allThings.Count; i++)
            {
                Thing thing = allThings[i];
                if (thing == null
                    || thing.def == null
                    || thing.def.category != ThingCategory.Item
                    || thing.Position.Fogged(map)
                    || !TradeUtility.PlayerSellableNow(thing, this)
                    || ((!map.areaManager.Home[thing.Position] && !thing.IsInAnyStorage()) || thing.IsForbidden(Faction.OfPlayer))
                    || !ReachableForTrade(map, playerNegotiator, thing)
                    || !yielded.Add(thing))
                {
                    continue;
                }
                yield return thing;
            }

            if (ModsConfig.BiotechActive)
            {
                List<Building> geneBanks = map.listerBuildings.AllBuildingsColonistOfDef(ThingDefOf.GeneBank);
                for (int i = 0; i < geneBanks.Count; i++)
                {
                    Building bank = geneBanks[i];
                    if (!ReachableForTrade(map, playerNegotiator, bank))
                    {
                        continue;
                    }
                    CompGenepackContainer container = bank.TryGetComp<CompGenepackContainer>();
                    if (container == null)
                    {
                        continue;
                    }
                    List<Genepack> genepacks = container.ContainedGenepacks;
                    for (int j = 0; j < genepacks.Count; j++)
                    {
                        Genepack pack = genepacks[j];
                        if (pack != null && TradeUtility.PlayerSellableNow(pack, this) && yielded.Add(pack))
                        {
                            yield return pack;
                        }
                    }
                }
            }

            foreach (IHaulSource haulSource in map.listerBuildings.AllColonistBuildingsOfType<IHaulSource>())
            {
                Building building = haulSource as Building;
                if (building == null || !ReachableForTrade(map, playerNegotiator, building))
                {
                    continue;
                }
                ThingOwner heldThings = haulSource.GetDirectlyHeldThings();
                if (heldThings == null)
                {
                    continue;
                }
                foreach (Thing held in heldThings)
                {
                    if (held != null
                        && held.def != null
                        && held.def.category == ThingCategory.Item
                        && TradeUtility.PlayerSellableNow(held, this)
                        && yielded.Add(held))
                    {
                        yield return held;
                    }
                }
            }
        }

        public void GiveSoldThingToTrader(Thing toGive, int countToGive, Pawn playerNegotiator)
        {
            if (toGive == null || countToGive <= 0)
            {
                return;
            }
            Thing split = toGive.SplitOff(countToGive);
            split.PreTraded(TradeAction.PlayerSells, playerNegotiator, this);
            split.Destroy(DestroyMode.Vanish);
        }

        public void GiveSoldThingToPlayer(Thing toGive, int countToGive, Pawn playerNegotiator)
        {
            // Gift-only window: players cannot buy items from the negotiator.
        }

        private bool ReachableForTrade(Map map, Pawn playerNegotiator, Thing thing)
        {
            if (thing == null)
            {
                return false;
            }
            Thing target = thing;
            if (map != target.MapHeld)
            {
                return false;
            }
            if (playerNegotiator != null
                && playerNegotiator.Spawned
                && playerNegotiator.Map == map
                && map.reachability.CanReach(playerNegotiator.Position, target, PathEndMode.Touch, TraverseMode.PassDoors, Danger.Deadly))
            {
                return true;
            }
            if (negotiatorPawn != null
                && negotiatorPawn.Spawned
                && negotiatorPawn.Map == map
                && map.reachability.CanReach(negotiatorPawn.Position, target, PathEndMode.Touch, TraverseMode.PassDoors, Danger.Deadly))
            {
                return true;
            }
            return false;
        }
    }
}
