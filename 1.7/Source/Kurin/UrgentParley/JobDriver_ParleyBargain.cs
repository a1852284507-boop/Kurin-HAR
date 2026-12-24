using System.Collections.Generic;
using Verse;
using Verse.AI;

namespace Kurin
{
    public class JobDriver_ParleyBargain : JobDriver
    {
        private Pawn Negotiator => (Pawn)TargetThingA;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(Negotiator, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() =>
            {
                Pawn target = Negotiator;
                QuestPart_UrgentParley part = UrgentParleyUtility.FindActivePartForNegotiator(target);
                return target == null || target.Dead || target.Downed || part == null || part.bargainAttempted || part.timeoutLeaving;
            });

            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);

            Toil bargainToil = ToilMaker.MakeToil("PerformParleyBargain");
            bargainToil.initAction = () =>
            {
                Pawn actor = bargainToil.actor;
                QuestPart_UrgentParley part = UrgentParleyUtility.FindActivePartForNegotiator(Negotiator);
                if (part != null && !part.resolved && !part.bargainAttempted && !part.timeoutLeaving)
                {
                    part.PerformBargain(actor);
                }
            };
            yield return bargainToil;
        }
    }
}
