using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace Kurin
{
    public class JobDriver_ParleyTribute : JobDriver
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
                return target == null || target.Dead || target.Downed || part == null || part.timeoutLeaving;
            });

            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);

            Toil openDialog = ToilMaker.MakeToil("OpenParleyTributeDialog");
            openDialog.initAction = () =>
            {
                Pawn actor = openDialog.actor;
                QuestPart_UrgentParley part = UrgentParleyUtility.FindActivePartForNegotiator(Negotiator);
                if (part != null && !part.resolved && !part.timeoutLeaving)
                {
                    Find.WindowStack.Add(new Dialog_Trade(actor, new UrgentParleyTrader(part), giftsOnly: true));
                }
            };
            yield return openDialog;
        }
    }
}
