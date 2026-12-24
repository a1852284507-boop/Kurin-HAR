using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace Kurin
{
    /// <summary>
    /// AI lord for the visiting Battle Foxes warlord: walks to a spot just outside
    /// the colony and waits there until dismissed via the "WarlordChallengeLeave" memo
    /// (or trapped/unable to reach the map edge).
    /// </summary>
    public class LordJob_WarlordChallenge : LordJob
    {
        private IntVec3 chillSpot;

        public override bool AddFleeToil => false;

        public LordJob_WarlordChallenge()
        {
        }

        public LordJob_WarlordChallenge(IntVec3 chillSpot)
        {
            this.chillSpot = chillSpot;
        }

        public override StateGraph CreateGraph()
        {
            StateGraph stateGraph = new StateGraph();
            LordToil_Travel travelToil = new LordToil_Travel(chillSpot);
            stateGraph.StartingToil = travelToil;

            LordToil_DefendPoint waitToil = new LordToil_DefendPoint(chillSpot);
            stateGraph.AddToil(waitToil);

            LordToil_ExitMap exitToil = new LordToil_ExitMap(LocomotionUrgency.Walk, canDig: true, interruptCurrentJob: false);
            stateGraph.AddToil(exitToil);

            Transition arriveTransition = new Transition(travelToil, waitToil, canMoveToSameState: false, updateDutiesIfMovedToSameState: true);
            arriveTransition.AddTrigger(new Trigger_Memo("TravelArrived"));
            stateGraph.AddTransition(arriveTransition);

            Transition leaveTransition = new Transition(travelToil, exitToil, canMoveToSameState: false, updateDutiesIfMovedToSameState: true);
            leaveTransition.AddSource(waitToil);
            leaveTransition.AddTrigger(new Trigger_Memo("WarlordChallengeLeave"));
            leaveTransition.AddPostAction(new TransitionAction_WakeAll());
            leaveTransition.AddPostAction(new TransitionAction_EndAllJobs());
            stateGraph.AddTransition(leaveTransition);

            Transition trappedTransition = new Transition(travelToil, exitToil, canMoveToSameState: false, updateDutiesIfMovedToSameState: true);
            trappedTransition.AddSource(waitToil);
            trappedTransition.AddTrigger(new Trigger_PawnCannotReachMapEdge());
            trappedTransition.AddPostAction(new TransitionAction_WakeAll());
            trappedTransition.AddPostAction(new TransitionAction_EndAllJobs());
            stateGraph.AddTransition(trappedTransition);

            return stateGraph;
        }

        public override void ExposeData()
        {
            Scribe_Values.Look(ref chillSpot, "chillSpot");
        }
    }
}
