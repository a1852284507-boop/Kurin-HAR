using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace Kurin
{
    public class JobDriver_WarlordChallengeExit : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOn(() =>
            {
                if (pawn == null || pawn.Dead || pawn.Downed)
                {
                    return true;
                }
                QuestPart_WarlordChallenge part = WarlordChallengeUtility.FindActivePartForParticipant(pawn);
                return part == null || part.resolved || part.stage != WarlordChallengeStage.WalkingOutToDuel;
            });

            Toil gotoExit = Toils_Goto.GotoCell(TargetIndex.A, PathEndMode.OnCell);
            gotoExit.AddPreTickAction(() =>
            {
                if (pawn?.Map != null
                    && (pawn.Position.OnEdge(pawn.Map) || pawn.Map.exitMapGrid.IsExitCell(pawn.Position))
                    && pawn.Position.DistanceToSquared(TargetLocA) <= 9)
                {
                    ReadyForNextToil();
                }
            });
            yield return gotoExit;

            Toil leaveToil = ToilMaker.MakeToil("WarlordChallengeLeaveMap");
            leaveToil.defaultCompleteMode = ToilCompleteMode.Instant;
            leaveToil.initAction = () =>
            {
                QuestPart_WarlordChallenge part = WarlordChallengeUtility.FindActivePartForParticipant(pawn);
                if (part != null && !part.resolved && part.stage == WarlordChallengeStage.WalkingOutToDuel)
                {
                    part.Notify_PawnReachedExit(pawn);
                }
            };
            yield return leaveToil;
        }
    }
}
