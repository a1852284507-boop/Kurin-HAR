using RimWorld;
using Verse;

namespace Kurin
{
    public class WarlordChallengeConfig : DefModExtension
    {
        public int minCombatSkill = 16;
        public float minBeauty = 0f;
        public float waitDays = 2f;
        public float duelDurationHours = 4f;
        public float joinOfferDays = 2f;
        public int winGoodwillGain = 20;
        public int loseGoodwillGain = 0;
        public float baseJoinChance = 0.30f;
        public float joinChancePerBeauty = 0.20f;
        public float playerWinBonus = 0.08f;
        public float minWinChance = 0.15f;
        public float maxWinChance = 0.90f;
        public int winnerBruiseCount = 2;
        public int loserBruiseCount = 4;

        public static WarlordChallengeConfig Default { get; } = new WarlordChallengeConfig();

        public static WarlordChallengeConfig Get(QuestScriptDef def)
        {
            return def?.GetModExtension<WarlordChallengeConfig>() ?? Default;
        }
    }
}
