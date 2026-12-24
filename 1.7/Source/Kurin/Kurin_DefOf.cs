using RimWorld;
using Verse;

namespace Kurin
{
	[DefOf]
	public static class Kurin_DefOf
	{
        public static BodyPartDef Kurin_Tail;

		public static HediffDef Kurin_NooseTrapHediff;

        public static MapGeneratorDef Kurin_Base_Faction_Republic;
        public static MapGeneratorDef Kurin_Base_Faction_BattleFoxes;

        public static FactionDef Kurin_Faction;
        public static FactionDef Kurin_Faction_Hostile;
        public static FactionDef Kurin_Faction_Parley;

        public static TraderKindDef Kurin_Trader_Parley;

        public static JobDef Kurin_Job_ParleyTribute;
        public static JobDef Kurin_Job_ParleyBargain;

        public static WorldObjectDef Kurin_RaidingCamp;

        public static QuestScriptDef Kurin_Quest_RaidingCampRelocate;
        public static QuestScriptDef Kurin_Quest_RaidingCampUpgrade;
        public static QuestScriptDef Kurin_Quest_SpecialDuty;
        public static QuestScriptDef Kurin_Quest_UrgentParley;
        public static QuestScriptDef Kurin_Quest_WarlordChallenge;

        public static PawnKindDef Kurin_Colonist;
        public static PawnKindDef Kurin_Warlord1;
        public static PawnKindDef Kurin_Warlord2;

        public static JobDef Kurin_Job_WarlordChallengeAccept;
        public static JobDef Kurin_Job_WarlordChallengeDecline;
        public static JobDef Kurin_Job_WarlordChallengeExit;

        public static LetterDef Kurin_Letter_WarlordChallengeJoin;

        public static ThoughtDef Kurin_SpecialDuty_PleasurableMemory;
        public static HediffDef Kurin_SpecialDuty_Exhausted;
    }
}
