using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Root node of the "Raiding Camp Relocation" quest.
    /// Automatically offered within 1 day if the player moves outside the camp's
    /// configured range. Accepting relocates the existing camp near the player
    /// while preserving its level (takes relocateDays, default 1.5 days).
    /// </summary>
    public class QuestNode_Root_RaidingCampRelocate : QuestNode
    {
        private const string QuestTag = "Kurin_RaidingCampRelocate";

        protected override bool TestRunInt(Slate slate)
        {
            WorldObject_RaidingCamp camp = ResolveCamp(slate);
            if (camp == null || camp.Destroyed || !camp.Spawned)
            {
                return false;
            }
            if (camp.Stage != RaidingCampStage.Active)
            {
                return false;
            }
            if (camp.Faction == null || camp.Faction.defeated || camp.Faction.HostileTo(Faction.OfPlayer))
            {
                return false;
            }
            return QuestNode_Root_RaidingCamp.TryFindCampTile(slate, out PlanetTile _);
        }

        protected override void RunInt()
        {
            Slate slate = QuestGen.slate;
            Quest quest = QuestGen.quest;

            WorldObject_RaidingCamp camp = ResolveCamp(slate);
            if (camp == null || camp.Destroyed || !camp.Spawned)
            {
                Log.Error("[Kurin] Raiding Camp Relocation quest could not find an active raiding camp.");
                return;
            }
            Faction battleFoxes = camp.Faction;
            if (battleFoxes == null || battleFoxes.defeated)
            {
                Log.Error("[Kurin] Raiding Camp Relocation quest has no valid owning faction.");
                return;
            }
            if (!QuestNode_Root_RaidingCamp.TryFindCampTile(slate, out PlanetTile tile))
            {
                Log.Error("[Kurin] Raiding Camp Relocation quest could not find a valid surface tile near the colony.");
                return;
            }

            string campQuestTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID("raidingCamp");
            QuestUtility.AddQuestTag(ref camp.questTags, campQuestTag);

            string factionTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID("battleFoxes");
            QuestUtility.AddQuestTag(ref battleFoxes.questTags, factionTag);

            QuestPart_RelocateRaidingCamp relocatePart = new QuestPart_RelocateRaidingCamp
            {
                inSignal = slate.Get<string>("inSignal"),
                camp = camp,
                targetTile = tile
            };
            quest.AddPart(relocatePart);

            QuestUtility.AddQuestTag(ref quest.tags, QuestTag);

            Map playerMap = QuestNode_Root_RaidingCamp.ResolveNearPlayerSurfaceMap(slate);
            if (playerMap != null)
            {
                slate.Set("map", playerMap);
            }

            slate.Set("raidingCamp", camp);
            slate.Set("battleFoxes", battleFoxes);
            slate.Set("campLevel", camp.Level);
            slate.Set("relocateDays", camp.Config.relocateDays.ToString("0.#"));

            if (!battleFoxes.Hidden)
            {
                QuestPart_InvolvedFactions involved = new QuestPart_InvolvedFactions();
                involved.factions.Add(battleFoxes);
                quest.AddPart(involved);
            }

            quest.End(QuestEndOutcome.Success, inSignal: campQuestTag + ".Relocated", sendStandardLetter: false);
            quest.End(QuestEndOutcome.Fail, inSignal: campQuestTag + ".Destroyed", sendStandardLetter: true, signalListenMode: QuestPart.SignalListenMode.OngoingOrNotYetAccepted);
            quest.End(QuestEndOutcome.Fail, inSignal: factionTag + ".BecameHostileToPlayer", sendStandardLetter: true, signalListenMode: QuestPart.SignalListenMode.OngoingOrNotYetAccepted);
        }

        private static WorldObject_RaidingCamp ResolveCamp(Slate slate)
        {
            WorldObject_RaidingCamp camp = slate.Get<WorldObject_RaidingCamp>("raidingCamp");
            if (camp != null)
            {
                return camp;
            }
            if (Find.WorldObjects == null || Kurin_DefOf.Kurin_RaidingCamp == null)
            {
                return null;
            }
            List<WorldObject> all = Find.WorldObjects.AllWorldObjects;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is WorldObject_RaidingCamp rc)
                {
                    return rc;
                }
            }
            return null;
        }
    }

    /// <summary>
    /// QuestPart that starts relocating an existing raiding camp when the player accepts.
    /// </summary>
    public class QuestPart_RelocateRaidingCamp : QuestPart
    {
        public string inSignal;
        public WorldObject_RaidingCamp camp;
        public PlanetTile targetTile;
        private bool triggered;

        public override IEnumerable<GlobalTargetInfo> QuestLookTargets
        {
            get
            {
                foreach (GlobalTargetInfo target in base.QuestLookTargets)
                {
                    yield return target;
                }
                if (camp != null && !camp.Destroyed)
                {
                    yield return camp;
                }
            }
        }

        public override void Notify_QuestSignalReceived(Signal signal)
        {
            base.Notify_QuestSignalReceived(signal);
            if (!triggered && signal.tag == inSignal)
            {
                triggered = true;
                if (camp != null && !camp.Destroyed && camp.Spawned)
                {
                    camp.StartRelocation(targetTile);
                }
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving && camp != null && (camp.Destroyed || !camp.Spawned))
            {
                camp = null;
            }
            Scribe_Values.Look(ref inSignal, "inSignal");
            Scribe_References.Look(ref camp, "camp");
            Scribe_Values.Look(ref targetTile, "targetTile");
            Scribe_Values.Look(ref triggered, "triggered", false);
        }
    }
}
