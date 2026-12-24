using System.Collections.Generic;
using Verse;
using Verse.AI;

namespace Kurin
{
    public class JobDriver_WarlordChallengeDecline : JobDriver
    {
        private Pawn Warlord => (Pawn)TargetThingA;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(Warlord, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() =>
            {
                Pawn target = Warlord;
                QuestPart_WarlordChallenge part = WarlordChallengeUtility.FindActivePartForWarlord(target);
                return target == null || target.Dead || target.Downed
                    || part == null || part.resolved
                    || part.stage != WarlordChallengeStage.WaitingForResponse;
            });

            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);

            Toil declineToil = ToilMaker.MakeToil("DeclineWarlordChallenge");
            declineToil.initAction = () =>
            {
                QuestPart_WarlordChallenge part = WarlordChallengeUtility.FindActivePartForWarlord(Warlord);
                if (part != null && !part.resolved && part.stage == WarlordChallengeStage.WaitingForResponse)
                {
                    part.DeclineChallenge();
                }
            };
            yield return declineToil;
        }
    }
}
