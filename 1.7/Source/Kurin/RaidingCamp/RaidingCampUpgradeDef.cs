using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Kurin
{
    public class RaidingCampThingCount
    {
        public ThingDef thingDef;
        public int count;
    }

    public class RaidingCampStuffCount
    {
        public StuffCategoryDef stuffCategory;
        public int count;
    }

    /// <summary>
    /// XML-configurable upgrade project for the Battle Foxes' raiding camp.
    /// Supports fixed ThingDef counts, stuff category counts (Fabric / Leathery),
    /// food nutrition totals, and weapon silver market value totals.
    /// </summary>
    public class RaidingCampUpgradeDef : Def
    {
        public int requiredLevel = 1;
        public string effectDescription;

        public List<RaidingCampThingCount> thingRequirements = new List<RaidingCampThingCount>();
        public List<RaidingCampStuffCount> stuffCategoryRequirements = new List<RaidingCampStuffCount>();
        public float nutritionRequired = 0f;
        public float weaponMarketValueRequired = 0f;

        // Tribute & trading effects
        public float tributeValueBonus = 0f;
        public float tributeIntervalReduction = 0f;
        public float traderStockBonus = 0f;
        public float exoticTraderWeightBonus = 0f;

        // Defense-quest hooks (reserved for upcoming camp defense events)
        public float defensePersonnelBonus = 0f;
        public float defenseWeaponBonus = 0f;
        public bool unlockMiniTurrets = false;
        public bool unlockSandbags = false;
        public bool unlockMortar = false;

        // Comms console hooks
        public bool unlockMortarSupport = false;
        public bool unlockCommsMercenary = false;

        public string FormatRequirementsList()
        {
            List<string> parts = new List<string>();
            if (thingRequirements != null)
            {
                for (int i = 0; i < thingRequirements.Count; i++)
                {
                    RaidingCampThingCount req = thingRequirements[i];
                    if (req?.thingDef != null && req.count > 0)
                    {
                        parts.Add(TradeRequestUtility.RequestedThingLabel(req.thingDef, req.count));
                    }
                }
            }
            if (stuffCategoryRequirements != null)
            {
                for (int i = 0; i < stuffCategoryRequirements.Count; i++)
                {
                    RaidingCampStuffCount req = stuffCategoryRequirements[i];
                    if (req?.stuffCategory != null && req.count > 0)
                    {
                        parts.Add("Kurin_RaidingCamp_ReqStuffCount".Translate(req.count, req.stuffCategory.label).Resolve());
                    }
                }
            }
            if (nutritionRequired > 0f)
            {
                parts.Add("Kurin_RaidingCamp_ReqFoodNutrition".Translate(nutritionRequired.ToString("0.#")).Resolve());
            }
            if (weaponMarketValueRequired > 0f)
            {
                parts.Add("Kurin_RaidingCamp_ReqWeaponValue".Translate(Mathf.RoundToInt(weaponMarketValueRequired)).Resolve());
            }
            return GenText.ToCommaList(parts, useAnd: false);
        }

        /// <summary>
        /// Builds a deduction plan from caravan inventory items ONLY (never touches equipped gear).
        /// For category, food, and weapon requirements, sorts eligible stacks by ascending unit
        /// market value so the player's most valuable items are spared first.
        /// Returns null with failReason if any requirement cannot be met.
        /// </summary>
        public List<Pair<Thing, int>> PlanConsumption(Caravan caravan, out string failReason)
        {
            failReason = null;
            if (caravan == null)
            {
                failReason = "Kurin_RaidingCamp_DeliverInsufficient".Translate(FormatRequirementsList()).Resolve();
                return null;
            }

            List<Thing> inventory = CaravanInventoryUtility.AllInventoryItems(caravan);
            Dictionary<Thing, int> available = new Dictionary<Thing, int>(inventory.Count);
            for (int i = 0; i < inventory.Count; i++)
            {
                Thing t = inventory[i];
                if (t != null && t.stackCount > 0 && !available.ContainsKey(t))
                {
                    available.Add(t, t.stackCount);
                }
            }

            Dictionary<Thing, int> planned = new Dictionary<Thing, int>();
            List<string> missing = new List<string>();

            // 1. Fixed ThingDef requirements
            if (thingRequirements != null)
            {
                for (int r = 0; r < thingRequirements.Count; r++)
                {
                    RaidingCampThingCount req = thingRequirements[r];
                    if (req?.thingDef == null || req.count <= 0)
                    {
                        continue;
                    }
                    int remaining = req.count;
                    List<Thing> candidates = inventory
                        .Where(t => t != null && t.def == req.thingDef && CanGiveExactThing(t) && available.TryGetValue(t, out int avail) && avail > 0)
                        .OrderBy(t => t.MarketValue)
                        .ToList();

                    for (int i = 0; i < candidates.Count && remaining > 0; i++)
                    {
                        Thing t = candidates[i];
                        int take = Mathf.Min(remaining, available[t]);
                        if (take > 0)
                        {
                            AddPlanned(planned, available, t, take);
                            remaining -= take;
                        }
                    }
                    if (remaining > 0)
                    {
                        missing.Add(TradeRequestUtility.RequestedThingLabel(req.thingDef, req.count));
                    }
                }
            }

            // 2. StuffCategoryDef requirements (Fabric / Leathery)
            if (stuffCategoryRequirements != null)
            {
                for (int r = 0; r < stuffCategoryRequirements.Count; r++)
                {
                    RaidingCampStuffCount req = stuffCategoryRequirements[r];
                    if (req?.stuffCategory == null || req.count <= 0)
                    {
                        continue;
                    }
                    int remaining = req.count;
                    List<Thing> candidates = inventory
                        .Where(t => t != null && CanGiveStuffCategory(t, req.stuffCategory) && available.TryGetValue(t, out int avail) && avail > 0)
                        .OrderBy(t => t.MarketValue)
                        .ToList();

                    for (int i = 0; i < candidates.Count && remaining > 0; i++)
                    {
                        Thing t = candidates[i];
                        int take = Mathf.Min(remaining, available[t]);
                        if (take > 0)
                        {
                            AddPlanned(planned, available, t, take);
                            remaining -= take;
                        }
                    }
                    if (remaining > 0)
                    {
                        missing.Add("Kurin_RaidingCamp_ReqStuffCount".Translate(req.count, req.stuffCategory.label).Resolve());
                    }
                }
            }

            // 3. Food nutrition requirement
            if (nutritionRequired > 0f)
            {
                float remainingNut = nutritionRequired;
                List<Thing> candidates = inventory
                    .Where(t => t != null && CanGiveFood(t) && available.TryGetValue(t, out int avail) && avail > 0)
                    .OrderBy(t =>
                    {
                        float nut = t.GetStatValue(StatDefOf.Nutrition);
                        return nut > 0f ? t.MarketValue / nut : float.MaxValue;
                    })
                    .ToList();

                for (int i = 0; i < candidates.Count && remainingNut > 0.001f; i++)
                {
                    Thing t = candidates[i];
                    float unitNut = t.GetStatValue(StatDefOf.Nutrition);
                    if (unitNut <= 0f)
                    {
                        continue;
                    }
                    int needCount = Mathf.CeilToInt((remainingNut - 0.001f) / unitNut);
                    int take = Mathf.Min(needCount, available[t]);
                    if (take > 0)
                    {
                        AddPlanned(planned, available, t, take);
                        remainingNut -= take * unitNut;
                    }
                }
                if (remainingNut > 0.001f)
                {
                    missing.Add("Kurin_RaidingCamp_ReqFoodNutrition".Translate(nutritionRequired.ToString("0.#")).Resolve());
                }
            }

            // 4. Weapon total market value requirement
            if (weaponMarketValueRequired > 0f)
            {
                float remainingVal = weaponMarketValueRequired;
                List<Thing> candidates = inventory
                    .Where(t => t != null && CanGiveWeapon(t) && available.TryGetValue(t, out int avail) && avail > 0)
                    .OrderBy(t => t.MarketValue)
                    .ToList();

                for (int i = 0; i < candidates.Count && remainingVal > 0.01f; i++)
                {
                    Thing t = candidates[i];
                    float unitVal = t.MarketValue;
                    if (unitVal <= 0f)
                    {
                        continue;
                    }
                    int needCount = Mathf.CeilToInt((remainingVal - 0.01f) / unitVal);
                    int take = Mathf.Min(needCount, available[t]);
                    if (take > 0)
                    {
                        AddPlanned(planned, available, t, take);
                        remainingVal -= take * unitVal;
                    }
                }
                if (remainingVal > 0.01f)
                {
                    missing.Add("Kurin_RaidingCamp_ReqWeaponValue".Translate(Mathf.RoundToInt(weaponMarketValueRequired)).Resolve());
                }
            }

            if (missing.Count > 0)
            {
                failReason = "Kurin_RaidingCamp_DeliverInsufficient".Translate(GenText.ToCommaList(missing, useAnd: false)).Resolve();
                return null;
            }

            List<Pair<Thing, int>> result = new List<Pair<Thing, int>>(planned.Count);
            foreach (KeyValuePair<Thing, int> kv in planned)
            {
                result.Add(new Pair<Thing, int>(kv.Key, kv.Value));
            }
            return result;
        }

        public static string FormatConsumptionPlan(List<Pair<Thing, int>> plan)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < plan.Count; i++)
            {
                Pair<Thing, int> entry = plan[i];
                Thing t = entry.First;
                int count = entry.Second;
                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }
                sb.Append("- ");
                sb.Append(GenLabel.ThingLabel(t, count));
            }
            return sb.ToString();
        }

        public bool Fulfill(Caravan caravan, out string failReason)
        {
            List<Pair<Thing, int>> plan = PlanConsumption(caravan, out failReason);
            if (plan == null)
            {
                return false;
            }
            Dictionary<Thing, int> takeMap = new Dictionary<Thing, int>(plan.Count);
            for (int i = 0; i < plan.Count; i++)
            {
                takeMap[plan[i].First] = plan[i].Second;
            }
            List<Thing> taken = CaravanInventoryUtility.TakeThings(caravan, t =>
                takeMap.TryGetValue(t, out int take) ? take : 0);
            for (int i = 0; i < taken.Count; i++)
            {
                taken[i].Destroy(DestroyMode.Vanish);
            }
            return true;
        }

        private static void AddPlanned(Dictionary<Thing, int> planned, Dictionary<Thing, int> available, Thing t, int take)
        {
            available[t] -= take;
            if (planned.TryGetValue(t, out int prev))
            {
                planned[t] = prev + take;
            }
            else
            {
                planned[t] = take;
            }
        }

        private static bool CanGiveExactThing(Thing thing)
        {
            if (thing.GetRotStage() != RotStage.Fresh)
            {
                return false;
            }
            if (thing is Apparel apparel && apparel.WornByCorpse)
            {
                return false;
            }
            CompQuality compQuality = thing.TryGetComp<CompQuality>();
            if (compQuality != null && (int)compQuality.Quality < (int)QualityCategory.Normal)
            {
                return false;
            }
            return true;
        }

        private static bool CanGiveStuffCategory(Thing thing, StuffCategoryDef cat)
        {
            if (thing.def == null || !thing.def.IsStuff || thing.def.stuffProps?.categories == null)
            {
                return false;
            }
            if (thing.GetRotStage() != RotStage.Fresh)
            {
                return false;
            }
            return thing.def.stuffProps.categories.Contains(cat);
        }

        private static bool CanGiveFood(Thing thing)
        {
            if (thing.def == null || !thing.def.IsNutritionGivingIngestible || thing is Corpse || thing.def.IsDrug)
            {
                return false;
            }
            if (thing.GetRotStage() != RotStage.Fresh)
            {
                return false;
            }
            return thing.GetStatValue(StatDefOf.Nutrition) > 0f;
        }

        private static bool CanGiveWeapon(Thing thing)
        {
            if (thing.def == null || !thing.def.IsWeapon || !thing.def.IsWithinCategory(ThingCategoryDefOf.Weapons) || thing.MarketValue <= 0f)
            {
                return false;
            }
            if (CompBiocodable.IsBiocoded(thing))
            {
                return false;
            }
            return true;
        }
    }
}
