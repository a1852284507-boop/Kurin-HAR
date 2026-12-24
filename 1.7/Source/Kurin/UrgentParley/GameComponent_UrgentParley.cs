using Verse;

namespace Kurin
{
    /// <summary>
    /// Tracks cooldown state for the Battle Foxes "Urgent Parley" raid replacement.
    /// </summary>
    public class GameComponent_UrgentParley : GameComponent
    {
        public int lastParleyTick = -999999;

        public GameComponent_UrgentParley(Game game)
        {
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref lastParleyTick, "kurinLastUrgentParleyTick", -999999);
        }
    }
}
