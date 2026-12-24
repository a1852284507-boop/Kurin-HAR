using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace Kurin
{
    /// <summary>
    /// Adds right-click options on the visiting Battle Foxes warlord:
    ///  - Challenger can accept the duel (leaves map briefly) or decline;
    ///  - Other colonists see that only the challenger is invited, and can politely decline.
    /// </summary>
    public class FloatMenuOptionProvider_WarlordChallenge : FloatMenuOptionProvider
    {
        protected override bool Drafted => true;

        protected override bool Undrafted => true;

        protected override bool Multiselect => false;

        public override IEnumerable<FloatMenuOption> GetOptionsFor(Pawn clickedPawn, FloatMenuContext context)
        {
            if (clickedPawn == null || clickedPawn.Dead || clickedPawn.Downed)
            {
                yield break;
            }

            QuestPart_WarlordChallenge part = WarlordChallengeUtility.FindActivePartForWarlord(clickedPawn);
            if (part == null || part.stage != WarlordChallengeStage.WaitingForResponse)
            {
                yield break;
            }

            Pawn actor = context.FirstSelectedPawn;
            if (actor == null)
            {
                yield break;
            }

            WarlordChallengeConfig cfg = WarlordChallengeConfig.Get(Kurin_DefOf.Kurin_Quest_WarlordChallenge);
            string durationText = Mathf.RoundToInt(cfg.duelDurationHours * GenDate.TicksPerHour).ToStringTicksToPeriod();

            if (!actor.CanReach(clickedPawn, PathEndMode.Touch, Danger.Deadly))
            {
                yield return new FloatMenuOption(
                    "Kurin_WarlordChallenge_FloatAccept".Translate(clickedPawn.LabelShort, durationText) + ": " + "NoPath".Translate().CapitalizeFirst(),
                    null);
                yield break;
            }

            if (!actor.CanReserve(clickedPawn))
            {
                yield return new FloatMenuOption(
                    "Kurin_WarlordChallenge_FloatAccept".Translate(clickedPawn.LabelShort, durationText) + ": " + "Reserved".Translate(),
                    null);
                yield break;
            }

            if (actor == part.challenger)
            {
                FloatMenuOption acceptOption = new FloatMenuOption(
                    "Kurin_WarlordChallenge_FloatAccept".Translate(clickedPawn.LabelShort, durationText),
                    () =>
                    {
                        Job job = JobMaker.MakeJob(Kurin_DefOf.Kurin_Job_WarlordChallengeAccept, clickedPawn);
                        job.playerForced = true;
                        actor.jobs.TryTakeOrderedJob(job, JobTag.Misc);
                    },
                    MenuOptionPriority.InitiateSocial,
                    revalidateClickTarget: clickedPawn);
                yield return FloatMenuUtility.DecoratePrioritizedTask(acceptOption, actor, clickedPawn);
            }
            else
            {
                string challengerName = part.challenger != null ? part.challenger.LabelShort : string.Empty;
                yield return new FloatMenuOption(
                    "Kurin_WarlordChallenge_FloatOnlyChallenger".Translate(challengerName),
                    null);
            }

            SkillRecord social = actor.skills?.GetSkill(SkillDefOf.Social);
            if (social != null && !social.TotallyDisabled && !actor.IsSlave && !actor.IsQuestLodger())
            {
                FloatMenuOption declineOption = new FloatMenuOption(
                    "Kurin_WarlordChallenge_FloatDecline".Translate(clickedPawn.LabelShort),
                    () =>
                    {
                        Job job = JobMaker.MakeJob(Kurin_DefOf.Kurin_Job_WarlordChallengeDecline, clickedPawn);
                        job.playerForced = true;
                        actor.jobs.TryTakeOrderedJob(job, JobTag.Misc);
                    },
                    MenuOptionPriority.InitiateSocial,
                    revalidateClickTarget: clickedPawn);
                yield return FloatMenuUtility.DecoratePrioritizedTask(declineOption, actor, clickedPawn);
            }
        }
    }
}
