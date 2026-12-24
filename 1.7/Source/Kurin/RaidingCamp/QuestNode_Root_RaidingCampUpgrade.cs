using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Root node for a raiding camp facility upgrade quest.
    /// Offered every 3~5 days while the camp is active and no other upgrade quest is pending/ongoing.
    /// Once accepted, the player has infinite time to deliver the requested materials to the camp.
    /// </summary>
    public class QuestNode_Root_RaidingCampUpgrade : QuestNode
    {
        public const string QuestTag = "Kurin_RaidingCampUpgrade";

        protected override bool TestRunInt(Slate slate)
        {
            WorldObject_RaidingCamp camp = ResolveCamp(slate);
            if (camp == null || camp.Destroyed || !camp.Spawned || !camp.Visitable)
            {
                return false;
            }
            if (camp.ActiveUpgradeDef != null)
            {
                return false;
            }
            RaidingCampUpgradeDef upgrade = slate.Get<RaidingCampUpgradeDef>("upgradeDef");
            if (upgrade != null)
            {
                return camp.IsUpgradeEligible(upgrade);
            }
            return camp.TryPickRandomEligibleUpgrade(out _);
        }

        protected override void RunInt()
        {
            Slate slate = QuestGen.slate;
            Quest quest = QuestGen.quest;

            WorldObject_RaidingCamp camp = ResolveCamp(slate);
            if (camp == null || camp.Destroyed || !camp.Spawned)
            {
                Log.Error("[Kurin] Raiding Camp Upgrade quest could not find an active raiding camp.");
                return;
            }
            Faction battleFoxes = camp.Faction;
            if (battleFoxes == null || battleFoxes.defeated)
            {
                Log.Error("[Kurin] Raiding Camp Upgrade quest has no valid owning faction.");
                return;
            }

            RaidingCampUpgradeDef upgrade = slate.Get<RaidingCampUpgradeDef>("upgradeDef");
            if (upgrade == null && !camp.TryPickRandomEligibleUpgrade(out upgrade))
            {
                Log.Error("[Kurin] Raiding Camp Upgrade quest could not find an eligible upgrade def.");
                return;
            }

            string campQuestTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID("raidingCamp");
            QuestUtility.AddQuestTag(ref camp.questTags, campQuestTag);

            string factionTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID("battleFoxes");
            QuestUtility.AddQuestTag(ref battleFoxes.questTags, factionTag);

            QuestPart_RaidingCampUpgrade part = new QuestPart_RaidingCampUpgrade
            {
                inSignal = slate.Get<string>("inSignal"),
                camp = camp,
                upgradeDef = upgrade
            };
            quest.AddPart(part);

            QuestUtility.AddQuestTag(ref quest.tags, QuestTag);

            // IMPORTANT (Rule 7): Never place rich text (<color=...>, '=', etc.) into QuestGen slate strings.
            // Pass the Faction object directly and use [battleFoxes_name] in rulesStrings.
            slate.Set("battleFoxes", battleFoxes);
            slate.Set("campLabel", SanitizeForSlate(camp.Label));
            slate.Set("upgradeLabel", SanitizeForSlate(upgrade.label));
            slate.Set("upgradeEffect", SanitizeForSlate(upgrade.effectDescription));
            slate.Set("materialList", SanitizeForSlate(upgrade.FormatRequirementsList()));

            if (!battleFoxes.Hidden)
            {
                QuestPart_InvolvedFactions involved = new QuestPart_InvolvedFactions();
                involved.factions.Add(battleFoxes);
                quest.AddPart(involved);
            }

            // No post-accept timeout: player has infinite time to deliver the materials.
            quest.End(QuestEndOutcome.Success, inSignal: campQuestTag + ".UpgradeFulfilled_" + upgrade.defName, sendStandardLetter: false);
            quest.End(QuestEndOutcome.Fail, inSignal: campQuestTag + ".Destroyed", sendStandardLetter: true, signalListenMode: QuestPart.SignalListenMode.OngoingOrNotYetAccepted);
            quest.End(QuestEndOutcome.Fail, inSignal: factionTag + ".BecameHostileToPlayer", sendStandardLetter: true, signalListenMode: QuestPart.SignalListenMode.OngoingOrNotYetAccepted);
        }

        private static string SanitizeForSlate(string text)
        {
            if (text.NullOrEmpty())
            {
                return string.Empty;
            }
            return text.Replace("<", "").Replace(">", "").Replace("&", "");
        }

        private static WorldObject_RaidingCamp ResolveCamp(Slate slate)
        {
            WorldObject_RaidingCamp camp = slate.Get<WorldObject_RaidingCamp>("raidingCamp");
            if (camp != null)
            {
                return camp;
            }
            if (Find.WorldObjects == null)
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
    /// Activates the upgrade delivery request on the raiding camp when the quest is accepted,
    /// and clears it if the quest fails/dismisses before completion.
    /// </summary>
    public class QuestPart_RaidingCampUpgrade : QuestPart
    {
        public string inSignal;
        public WorldObject_RaidingCamp camp;
        public RaidingCampUpgradeDef upgradeDef;
        private bool activated;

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
            if (!activated && signal.tag == inSignal)
            {
                activated = true;
                if (camp != null && !camp.Destroyed && camp.Spawned && upgradeDef != null)
                {
                    camp.ActivateUpgradeRequest(upgradeDef);
                }
            }
        }

        public override void Cleanup()
        {
            base.Cleanup();
            if (camp != null && !camp.Destroyed && upgradeDef != null && camp.ActiveUpgradeDef == upgradeDef)
            {
                camp.ClearUpgradeRequest(upgradeDef);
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
            Scribe_Defs.Look(ref upgradeDef, "upgradeDef");
            Scribe_Values.Look(ref activated, "activated", false);
        }
    }
}
