using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Selects a raided faction and caravan trader kind, samples loot directly from
    /// that trader's vanilla StockGenerator pool, and delivers it via unroofed drop pods.
    /// </summary>
    public static class RaidingCampTributeUtility
    {
        private const int MaxStacksPerDropPod = 4;

        public static bool TryDeliverTribute(WorldObject_RaidingCamp camp, Map targetMap)
        {
            if (camp == null || camp.Destroyed || targetMap == null)
            {
                return false;
            }
            Faction battleFoxes = camp.Faction;
            if (battleFoxes == null || battleFoxes.defeated || battleFoxes.HostileTo(Faction.OfPlayer))
            {
                return false;
            }

            RaidingCampConfig cfg = camp.Config;
            float wealth = targetMap.wealthWatcher != null ? targetMap.wealthWatcher.WealthTotal : 0f;
            float levelMod = cfg.GetLevelMultiplier(camp.Level);
            float goodwillMod = cfg.GetGoodwillMultiplier(battleFoxes.PlayerGoodwill);
            float upgradeYieldMod = camp.TributeValueUpgradeMultiplier;
            float targetValue = Mathf.Clamp(wealth * levelMod * goodwillMod * cfg.baseWealthFactor * upgradeYieldMod,
                cfg.minTributeValue, cfg.maxTributeValue);

            if (!TryPickRaidedFactionAndTrader(battleFoxes, cfg, camp.ExoticTraderWeightMultiplier, out Faction targetFaction, out TraderKindDef traderKind))
            {
                Log.Warning("[Kurin][RaidingCamp] Could not find any eligible faction with caravan trader kinds for tribute.");
                return false;
            }

            List<Thing> loot = GenerateLootFromTraderPool(traderKind, targetFaction, camp.Tile, targetValue, out float actualValue);
            if (loot.Count == 0)
            {
                return false;
            }

            IntVec3 dropSpot = DropCellFinder.TradeDropSpot(targetMap);
            if (!dropSpot.IsValid)
            {
                dropSpot = DropCellFinder.RandomDropSpot(targetMap);
            }
            if (!dropSpot.IsValid)
            {
                for (int i = 0; i < loot.Count; i++)
                {
                    loot[i].Destroy(DestroyMode.Vanish);
                }
                Log.Warning("[Kurin][RaidingCamp] Could not find a valid drop spot on player map for tribute delivery.");
                return false;
            }

            List<List<Thing>> groups = GroupIntoDropPods(loot, MaxStacksPerDropPod);
            // canRoofPunch: false ensures pods avoid punching player roofs.
            DropPodUtility.DropThingGroupsNear(
                dropSpot,
                targetMap,
                groups,
                openDelay: 110,
                instaDrop: false,
                leaveSlag: false,
                canRoofPunch: false,
                forbid: false,
                allowFogged: false);

            string battleFoxesColored = battleFoxes.Name.ApplyTag(battleFoxes).Resolve();
            string targetFactionColored = targetFaction.Name.ApplyTag(targetFaction).Resolve();
            string traderLabel = traderKind.label.NullOrEmpty() ? traderKind.defName : traderKind.label;

            TaggedString label = "Kurin_RaidingCamp_TributeLabel".Translate();
            TaggedString text = "Kurin_RaidingCamp_TributeText".Translate(
                battleFoxesColored,
                camp.Level,
                traderLabel,
                targetFactionColored,
                Mathf.RoundToInt(actualValue));
            Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.PositiveEvent, new LookTargets(dropSpot, targetMap));
            return true;
        }

        private static bool TryPickRaidedFactionAndTrader(Faction battleFoxes, RaidingCampConfig cfg, float exoticWeightMult, out Faction targetFaction, out TraderKindDef traderKind)
        {
            bool allowNonVanilla = KurinMod.Settings?.allowRaidNonVanillaFactions ?? true;
            bool allowPlayerFriendly = KurinMod.Settings?.allowRaidPlayerFriendlyFactions ?? false;

            List<Faction> hostileCandidates = new List<Faction>();
            List<Faction> fallbackCandidates = new List<Faction>();

            List<Faction> allFactions = Find.FactionManager.AllFactionsListForReading;
            for (int i = 0; i < allFactions.Count; i++)
            {
                Faction f = allFactions[i];
                if (f == null || f.IsPlayer || f == battleFoxes)
                {
                    continue;
                }
                if (f.Hidden || f.temporary || f.defeated)
                {
                    continue;
                }
                if (f.def == null || !f.def.humanlikeFaction || f.def.caravanTraderKinds.NullOrEmpty())
                {
                    continue;
                }
                if (!allowNonVanilla && !IsVanillaFaction(f))
                {
                    continue;
                }
                if (!allowPlayerFriendly && !f.HostileTo(Faction.OfPlayer))
                {
                    continue;
                }
                if (f.HostileTo(battleFoxes))
                {
                    hostileCandidates.Add(f);
                }
                else
                {
                    fallbackCandidates.Add(f);
                }
            }

            List<Faction> activePool = hostileCandidates.Count > 0 ? hostileCandidates : fallbackCandidates;
            if (activePool.Count == 0)
            {
                targetFaction = null;
                traderKind = null;
                return false;
            }

            List<Faction> priorityPool = new List<Faction>();
            List<Faction> otherPool = new List<Faction>();
            for (int i = 0; i < activePool.Count; i++)
            {
                Faction f = activePool[i];
                if (IsPriorityVanillaFaction(f))
                {
                    priorityPool.Add(f);
                }
                else
                {
                    otherPool.Add(f);
                }
            }

            List<Faction> chosenPool;
            if (priorityPool.Count > 0 && otherPool.Count > 0)
            {
                float chance = Mathf.Clamp01(cfg != null ? cfg.vanillaPriorityChance : 0.5f);
                chosenPool = Rand.Chance(chance) ? priorityPool : otherPool;
            }
            else
            {
                chosenPool = priorityPool.Count > 0 ? priorityPool : otherPool;
            }

            if (!chosenPool.TryRandomElement(out targetFaction))
            {
                traderKind = null;
                return false;
            }
            float exoticMult = Mathf.Max(1f, exoticWeightMult);
            return targetFaction.def.caravanTraderKinds.TryRandomElementByWeight(
                tk => IsExoticTraderKind(tk, cfg) ? exoticMult : 1f,
                out traderKind);
        }

        private static bool IsExoticTraderKind(TraderKindDef tk, RaidingCampConfig cfg)
        {
            if (tk == null)
            {
                return false;
            }
            if (cfg?.exoticTraderDefNames != null && cfg.exoticTraderDefNames.Contains(tk.defName))
            {
                return true;
            }
            if (tk.defName == "Caravan_Outlander_Exotic" || tk.defName == "Caravan_Neolithic_ShamanMerchant")
            {
                return true;
            }
            return tk.defName.IndexOf("Exotic", System.StringComparison.OrdinalIgnoreCase) >= 0
                || tk.defName.IndexOf("Rare", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsVanillaFaction(Faction f)
        {
            return f?.def != null && (f.def.modContentPack == null || f.def.modContentPack.IsOfficialMod);
        }

        private static bool IsPriorityVanillaFaction(Faction f)
        {
            if (f?.def == null)
            {
                return false;
            }
            return f.def == FactionDefOf.OutlanderCivil
                || f.def == FactionDefOf.OutlanderRough
                || f.def == FactionDefOf.TribeCivil
                || f.def == FactionDefOf.TribeRough
                || (FactionDefOf.Empire != null && f.def == FactionDefOf.Empire);
        }

        private static List<Thing> GenerateLootFromTraderPool(TraderKindDef traderKind, Faction targetFaction, PlanetTile tile, float targetValue, out float actualValue)
        {
            List<Thing> candidates = new List<Thing>();
            if (traderKind.stockGenerators != null)
            {
                for (int i = 0; i < traderKind.stockGenerators.Count; i++)
                {
                    StockGenerator generator = traderKind.stockGenerators[i];
                    if (generator == null || generator is StockGenerator_Slaves || generator is StockGenerator_Animals)
                    {
                        continue;
                    }
                    foreach (Thing thing in generator.GenerateThings(tile, targetFaction))
                    {
                        if (thing == null)
                        {
                            continue;
                        }
                        if (thing is Pawn
                            || thing.def == null
                            || !thing.def.tradeability.TraderCanSell()
                            || thing.def.category != ThingCategory.Item
                            || thing.def == ThingDefOf.Silver
                            || thing.MarketValue <= 0f
                            || !TradeUtility.EverPlayerSellable(thing.def)
                            || thing.GetRotStage() != RotStage.Fresh)
                        {
                            thing.Destroy(DestroyMode.Vanish);
                            continue;
                        }
                        thing.PostGeneratedForTrader(traderKind, tile, targetFaction);
                        candidates.Add(thing);
                    }
                }
            }

            candidates.Shuffle();

            List<Thing> chosen = new List<Thing>();
            float remaining = targetValue;

            for (int i = 0; i < candidates.Count; i++)
            {
                Thing item = candidates[i];
                if (remaining <= 0f)
                {
                    item.Destroy(DestroyMode.Vanish);
                    continue;
                }
                float unitValue = item.MarketValue;
                float stackValue = unitValue * item.stackCount;
                if (stackValue <= remaining * 1.15f)
                {
                    chosen.Add(item);
                    remaining -= stackValue;
                }
                else if (item.stackCount > 1 && unitValue <= remaining * 1.15f)
                {
                    int keepCount = Mathf.Clamp(Mathf.RoundToInt(remaining / unitValue), 1, item.stackCount);
                    item.stackCount = keepCount;
                    chosen.Add(item);
                    remaining -= unitValue * keepCount;
                }
                else if (chosen.Count == 0 && unitValue <= targetValue * 1.5f)
                {
                    item.stackCount = 1;
                    chosen.Add(item);
                    remaining -= unitValue;
                }
                else
                {
                    item.Destroy(DestroyMode.Vanish);
                }
            }

            if (remaining >= 50f || chosen.Count == 0)
            {
                int silverRemaining = Mathf.Max(1, Mathf.RoundToInt(remaining));
                int maxStack = Mathf.Max(1, ThingDefOf.Silver.stackLimit);
                while (silverRemaining > 0)
                {
                    int count = Mathf.Min(maxStack, silverRemaining);
                    Thing silver = ThingMaker.MakeThing(ThingDefOf.Silver);
                    silver.stackCount = count;
                    chosen.Add(silver);
                    silverRemaining -= count;
                }
            }

            actualValue = 0f;
            for (int i = 0; i < chosen.Count; i++)
            {
                actualValue += chosen[i].MarketValue * chosen[i].stackCount;
            }
            return chosen;
        }

        private static List<List<Thing>> GroupIntoDropPods(List<Thing> things, int maxPerPod)
        {
            List<List<Thing>> groups = new List<List<Thing>>();
            List<Thing> current = null;
            for (int i = 0; i < things.Count; i++)
            {
                if (current == null || current.Count >= maxPerPod)
                {
                    current = new List<Thing>(maxPerPod);
                    groups.Add(current);
                }
                current.Add(things[i]);
            }
            return groups;
        }
    }
}
