using RimWorld;
using UnityEngine;
using Verse;

namespace Kurin
{
    /// <summary>
    /// XML-configurable parameters for the Battle Foxes "Urgent Parley" quest.
    /// Attached as a DefModExtension on QuestScriptDef Kurin_Quest_UrgentParley.
    /// </summary>
    public class UrgentParleyConfig : DefModExtension
    {
        public static readonly UrgentParleyConfig Default = new UrgentParleyConfig();

        /// <summary>Chance to replace a regular Battle Foxes RaidEnemy incident with Urgent Parley.</summary>
        public float replaceRaidChance = 0.35f;

        /// <summary>Cooldown in days before another Urgent Parley can replace a raid.</summary>
        public float cooldownDays = 15f;

        /// <summary>How many days the negotiator waits on the map before leaving and starting the raid.</summary>
        public float stayDays = 0.75f;

        /// <summary>Required tribute silver per point of the replaced raid.</summary>
        public float silverPerRaidPoint = 1.5f;

        /// <summary>Minimum required tribute silver.</summary>
        public int minRequiredSilver = 300;

        /// <summary>Maximum required tribute silver.</summary>
        public int maxRequiredSilver = 5000;

        /// <summary>Multiplier applied to requiredSilver on a bad bargaining outcome.</summary>
        public float badBargainMultiplier = 1.30f;

        /// <summary>Multiplier applied to requiredSilver on a mildly impressive bargaining outcome.</summary>
        public float mildBargainMultiplier = 0.70f;

        /// <summary>Base goodwill gained with Battle Foxes when paying at least the required tribute.</summary>
        public int baseTributeGoodwill = 5;

        /// <summary>Goodwill gained with Battle Foxes on an effective persuasion bargain outcome.</summary>
        public int persuadeGoodwillGain = 5;

        /// <summary>Weight curve indexed by colonist Social skill level (0..20) for "Bad negotiation".</summary>
        public SimpleCurve badWeightCurve;

        /// <summary>Weight curve indexed by colonist Social skill level (0..20) for "Failed".</summary>
        public SimpleCurve failWeightCurve;

        /// <summary>Weight curve indexed by colonist Social skill level (0..20) for "Mildly impressed".</summary>
        public SimpleCurve mildWeightCurve;

        /// <summary>Weight curve indexed by colonist Social skill level (0..20) for "Effectively persuaded".</summary>
        public SimpleCurve persuadeWeightCurve;

        private static readonly SimpleCurve FallbackBadCurve = new SimpleCurve
        {
            new CurvePoint(0f, 45f),
            new CurvePoint(5f, 30f),
            new CurvePoint(10f, 15f),
            new CurvePoint(15f, 5f),
            new CurvePoint(20f, 0f)
        };

        private static readonly SimpleCurve FallbackFailCurve = new SimpleCurve
        {
            new CurvePoint(0f, 45f),
            new CurvePoint(5f, 45f),
            new CurvePoint(10f, 40f),
            new CurvePoint(15f, 25f),
            new CurvePoint(20f, 15f)
        };

        private static readonly SimpleCurve FallbackMildCurve = new SimpleCurve
        {
            new CurvePoint(0f, 9f),
            new CurvePoint(5f, 20f),
            new CurvePoint(10f, 35f),
            new CurvePoint(15f, 45f),
            new CurvePoint(20f, 45f)
        };

        private static readonly SimpleCurve FallbackPersuadeCurve = new SimpleCurve
        {
            new CurvePoint(0f, 1f),
            new CurvePoint(5f, 5f),
            new CurvePoint(10f, 10f),
            new CurvePoint(15f, 25f),
            new CurvePoint(20f, 40f)
        };

        public float GetBadWeight(int socialLevel)
        {
            return EvaluateWeight(badWeightCurve, FallbackBadCurve, socialLevel);
        }

        public float GetFailWeight(int socialLevel)
        {
            return EvaluateWeight(failWeightCurve, FallbackFailCurve, socialLevel);
        }

        public float GetMildWeight(int socialLevel)
        {
            return EvaluateWeight(mildWeightCurve, FallbackMildCurve, socialLevel);
        }

        public float GetPersuadeWeight(int socialLevel)
        {
            return EvaluateWeight(persuadeWeightCurve, FallbackPersuadeCurve, socialLevel);
        }

        private static float EvaluateWeight(SimpleCurve curve, SimpleCurve fallback, int socialLevel)
        {
            float clamped = Mathf.Clamp(socialLevel, 0, 20);
            SimpleCurve active = (curve != null && curve.PointsCount > 0) ? curve : fallback;
            return Mathf.Max(0f, active.Evaluate(clamped));
        }

        public static UrgentParleyConfig Get(QuestScriptDef def)
        {
            if (def == null)
            {
                return Default;
            }
            return def.GetModExtension<UrgentParleyConfig>() ?? Default;
        }
    }
}
