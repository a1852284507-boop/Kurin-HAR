using System.Collections.Generic;
using RimWorld;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Choice letter offering to let the defeated Battle Foxes warlord join the colony.
    /// Stores only quest signals so save/load serialization remains safe.
    /// </summary>
    public class ChoiceLetter_WarlordChallengeJoin : ChoiceLetter
    {
        public string signalAccept;
        public string signalReject;

        public override bool CanDismissWithRightClick => false;

        public override bool CanShowInLetterStack
        {
            get
            {
                if (!base.CanShowInLetterStack || quest == null || quest.State != QuestState.Ongoing)
                {
                    return false;
                }
                QuestPart_WarlordChallenge part = WarlordChallengeUtility.FindActivePartForQuest(quest);
                return part != null && part.stage == WarlordChallengeStage.PendingJoinDecision;
            }
        }

        public override IEnumerable<DiaOption> Choices
        {
            get
            {
                if (ArchivedOnly)
                {
                    yield return Option_Close;
                    yield break;
                }

                DiaOption acceptOption = new DiaOption("Kurin_WarlordChallenge_JoinAcceptButton".Translate())
                {
                    action = () =>
                    {
                        if (!signalAccept.NullOrEmpty())
                        {
                            Find.SignalManager.SendSignal(new Signal(signalAccept, false));
                        }
                        Find.LetterStack.RemoveLetter(this);
                    },
                    resolveTree = true
                };

                DiaOption rejectOption = new DiaOption("Kurin_WarlordChallenge_JoinDeclineButton".Translate())
                {
                    action = () =>
                    {
                        if (!signalReject.NullOrEmpty())
                        {
                            Find.SignalManager.SendSignal(new Signal(signalReject, false));
                        }
                        Find.LetterStack.RemoveLetter(this);
                    },
                    resolveTree = true
                };

                yield return acceptOption;
                yield return rejectOption;
                if (lookTargets.IsValid())
                {
                    yield return Option_JumpToLocationAndPostpone;
                }
                yield return Option_Postpone;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref signalAccept, "signalAccept");
            Scribe_Values.Look(ref signalReject, "signalReject");
        }
    }
}
