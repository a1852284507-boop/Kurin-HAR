using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Give-quest incident worker used by Raid Invitation.
    /// Accepts the vanilla World incident target used by RandomQuest
    /// storyteller comps, passes a player home map in the slate, and applies
    /// the availability conditions: Battle Foxes relation must be Ally
    /// (friendly), and only one Raid Invitation may be active at a time.
    /// </summary>
    public class IncidentWorker_KurinRaidInvitation : IncidentWorker_GiveQuest
    {
        private const string QuestTag = "Kurin_RaidInvitation";

        protected override bool CanFireNowSub(IncidentParms parms)
        {
            Faction battleFoxes = Find.FactionManager.FirstFactionOfDef(Kurin_DefOf.Kurin_Faction_Hostile);
            if (battleFoxes == null || battleFoxes.defeated)
            {
                return false;
            }
            if (battleFoxes.RelationKindWith(Faction.OfPlayer) != FactionRelationKind.Ally)
            {
                return false;
            }
            foreach (Quest q in Find.QuestManager.QuestsListForReading)
            {
                if ((q.State == QuestState.Ongoing || q.State == QuestState.NotYetAccepted) && q.tags != null && q.tags.Contains(QuestTag))
                {
                    return false;
                }
            }
            return base.CanFireNowSub(parms);
        }

        protected override void GiveQuest(IncidentParms parms, QuestScriptDef questDef)
        {
            Slate slate = new Slate();
            slate.Set("points", parms.points);
            Map map = parms.target as Map;
            if (map == null)
            {
                map = Find.AnyPlayerHomeMap;
            }
            if (map != null)
            {
                slate.Set("map", map);
            }
            Quest quest = QuestUtility.GenerateQuestAndMakeAvailable(questDef, slate);
            if (quest != null)
            {
                bool hasPart = false;
                for (int i = 0; i < quest.PartsListForReading.Count; i++)
                {
                    if (quest.PartsListForReading[i] is QuestPart_RaidInvitation)
                    {
                        hasPart = true;
                        break;
                    }
                }
                if (!hasPart)
                {
                    Find.QuestManager.Remove(quest);
                    return;
                }
                if (quest.root.sendAvailableLetter)
                {
                    QuestUtility.SendLetterQuestAvailable(quest);
                }
            }
        }
    }
}
