using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Give-quest incident worker for "Assisting Raiding Camp Build".
    /// Fires only when Battle Foxes are allied with the player, no active/pending
    /// raiding camp quest exists, and no raiding camp world object already exists.
    /// </summary>
    public class IncidentWorker_KurinRaidingCamp : IncidentWorker_GiveQuest
    {
        private const string QuestTag = "Kurin_RaidingCamp";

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
            if (Kurin_DefOf.Kurin_RaidingCamp != null)
            {
                var worldObjects = Find.WorldObjects.AllWorldObjects;
                for (int i = 0; i < worldObjects.Count; i++)
                {
                    if (worldObjects[i].def == Kurin_DefOf.Kurin_RaidingCamp)
                    {
                        return false;
                    }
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
            if (quest != null && quest.root.sendAvailableLetter)
            {
                QuestUtility.SendLetterQuestAvailable(quest);
            }
        }
    }
}
