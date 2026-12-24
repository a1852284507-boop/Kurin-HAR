using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace Kurin
{
    /// <summary>
    /// XML-configurable parameters for the Battle Foxes raiding camp.
    /// Attached as a DefModExtension on WorldObjectDef Kurin_RaidingCamp.
    /// </summary>
    public class RaidingCampConfig : DefModExtension
    {
        public static readonly RaidingCampConfig Default = new RaidingCampConfig();

        /// <summary>Initial construction duration in days (no materials required for level 1).</summary>
        public float buildDays = 3f;

        /// <summary>Relocation duration in days (preserves current camp level).</summary>
        public float relocateDays = 1.5f;

        /// <summary>Interval between raiding tribute deliveries in days.</summary>
        public float tributeIntervalDays = 15f;

        /// <summary>Base multiplier applied to colony wealth when computing tribute value.</summary>
        public float baseWealthFactor = 0.02f;

        /// <summary>Minimum tribute silver value per delivery.</summary>
        public float minTributeValue = 300f;

        /// <summary>Maximum tribute silver value per delivery (guards against extreme late-game pod spam).</summary>
        public float maxTributeValue = 8000f;

        /// <summary>Maximum world-tile distance from a player surface colony before triggering relocation.</summary>
        public float maxDistanceFromColony = 12f;

        /// <summary>Delay range (days) before the relocation quest is offered after moving out of range.</summary>
        public FloatRange relocatePromptDelayDays = new FloatRange(0.25f, 0.95f);

        /// <summary>Cooldown (days) before re-offering the relocation quest if expired/rejected while still out of range.</summary>
        public float relocateReofferCooldownDays = 3f;

        /// <summary>Combined selection chance for vanilla Outlander, Tribal, and Empire factions when other eligible factions exist.</summary>
        public float vanillaPriorityChance = 0.5f;

        /// <summary>Interval range (days) between automatic upgrade quest offers when no upgrade quest is active/pending.</summary>
        public FloatRange upgradeOfferIntervalDays = new FloatRange(3f, 5f);

        /// <summary>Lower bound multiplier for additive tribute interval reduction.</summary>
        public float minTributeIntervalFactor = 0.25f;

        /// <summary>Goodwill cost for requesting mortar support via comms console (0 = free).</summary>
        public int mortarSupportGoodwillCost = 0;

        /// <summary>Cooldown (days) for mortar support via comms console.</summary>
        public float mortarSupportCooldownDays = 1.2f;

        /// <summary>Number of high-explosive shells fired per mortar support call.</summary>
        public int mortarSupportShellCount = 6;

        /// <summary>Impact scatter radius (tiles) for mortar support shells.</summary>
        public float mortarSupportScatterRadius = 2.5f;

        /// <summary>Silver cost per point of PawnKindDef.combatPower when hiring a Battle Fox mercenary.</summary>
        public float mercenarySilverPerCombatPower = 10f;

        /// <summary>Days between trading stock regenerations at the raiding camp.</summary>
        public int campTraderRestockDays = 30;

        /// <summary>Optional explicit TraderKindDef defNames treated as rare/exotic traders for the comms console upgrade.</summary>
        public List<string> exoticTraderDefNames;

        /// <summary>Tribute value multiplier curve indexed by camp level.</summary>
        public SimpleCurve levelMultipliers;

        /// <summary>Tribute value multiplier curve indexed by Battle Foxes goodwill.</summary>
        public SimpleCurve goodwillMultipliers;

        public float GetLevelMultiplier(int level)
        {
            int clampedLevel = Mathf.Max(1, level);
            if (levelMultipliers != null && levelMultipliers.PointsCount > 0)
            {
                return Mathf.Max(0f, levelMultipliers.Evaluate(clampedLevel));
            }
            return 1f + (clampedLevel - 1) * 0.35f;
        }

        public float GetGoodwillMultiplier(int goodwill)
        {
            if (goodwillMultipliers != null && goodwillMultipliers.PointsCount > 0)
            {
                return Mathf.Max(0f, goodwillMultipliers.Evaluate(goodwill));
            }
            return 1f;
        }

        public static RaidingCampConfig Get(WorldObjectDef def)
        {
            if (def == null)
            {
                return Default;
            }
            return def.GetModExtension<RaidingCampConfig>() ?? Default;
        }
    }
}
