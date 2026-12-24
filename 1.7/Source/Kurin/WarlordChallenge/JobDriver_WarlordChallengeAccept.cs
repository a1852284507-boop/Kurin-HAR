using System.Collections.Generic;
using Verse;
using Verse.AI;

namespace Kurin
{
    public class JobDriver_WarlordChallengeAccept : JobDriver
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
                    || part.stage != WarlordChallengeStage.WaitingForResponse
                    || pawn != part.challenger;
            });

            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);

            Toil acceptToil = ToilMaker.MakeToil("StartWarlordChallengeDuel");
            acceptToil.initAction = () =>
            {
                QuestPart_WarlordChallenge part = WarlordChallengeUtility.FindActivePartForWarlord(Warlord);
                if (part != null && !part.resolved && part.stage == WarlordChallengeStage.WaitingForResponse && pawn == part.challenger)
                {
                    part.BeginWalkingOutToDuel();
                }
            };
            yield return acceptToil;
        }
    }
}
