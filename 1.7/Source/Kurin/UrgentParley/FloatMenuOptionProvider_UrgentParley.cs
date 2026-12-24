using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace Kurin
{
    /// <summary>
    /// Adds right-click options on the Urgent Parley negotiator:
    ///  - Offer tribute (opens the custom gift-only tribute dialog);
    ///  - Bargain (one-time social-weighted negotiation roll).
    /// </summary>
    public class FloatMenuOptionProvider_UrgentParley : FloatMenuOptionProvider
    {
        protected override bool Drafted => true;

        protected override bool Undrafted => true;

        protected override bool Multiselect => false;

        public override IEnumerable<FloatMenuOption> GetOptionsFor(Pawn clickedPawn, FloatMenuContext context)
        {
            if (clickedPawn == null || clickedPawn.Dead || clickedPawn.Downed || clickedPawn.InMentalState)
            {
                yield break;
            }
            QuestPart_UrgentParley part = UrgentParleyUtility.FindActivePartForNegotiator(clickedPawn);
            if (part == null || part.timeoutLeaving)
            {
                yield break;
            }

            Pawn actor = context.FirstSelectedPawn;
            if (actor == null || !actor.IsColonistPlayerControlled)
            {
                yield break;
            }

            if (!actor.CanReach(clickedPawn, PathEndMode.Touch, Danger.Deadly))
            {
                yield return new FloatMenuOption(
                    "Kurin_UrgentParley_FloatOfferTribute".Translate(clickedPawn.LabelShort) + ": " + "NoPath".Translate().CapitalizeFirst(),
                    null);
                yield break;
            }

            if (!actor.CanReserve(clickedPawn))
            {
                yield return new FloatMenuOption(
                    "Kurin_UrgentParley_FloatOfferTribute".Translate(clickedPawn.LabelShort) + ": " + "Reserved".Translate(),
                    null);
                yield break;
            }

            SkillRecord social = actor.skills?.GetSkill(SkillDefOf.Social);
            if (social == null || social.TotallyDisabled)
            {
                yield return new FloatMenuOption(
                    "CannotPrioritizeWorkTypeDisabled".Translate(SkillDefOf.Social.LabelCap),
                    null);
                yield break;
            }

            FloatMenuOption offerOption = new FloatMenuOption(
                "Kurin_UrgentParley_FloatOfferTribute".Translate(clickedPawn.LabelShort),
                () =>
                {
                    Job job = JobMaker.MakeJob(Kurin_DefOf.Kurin_Job_ParleyTribute, clickedPawn);
                    job.playerForced = true;
                    actor.jobs.TryTakeOrderedJob(job, JobTag.Misc);
                },
                MenuOptionPriority.InitiateSocial,
                revalidateClickTarget: clickedPawn);
            yield return FloatMenuUtility.DecoratePrioritizedTask(offerOption, actor, clickedPawn);

            if (part.bargainAttempted)
            {
                yield return new FloatMenuOption(
                    "Kurin_UrgentParley_FloatBargainUsed".Translate(clickedPawn.LabelShort),
                    null);
            }
            else
            {
                FloatMenuOption bargainOption = new FloatMenuOption(
                    "Kurin_UrgentParley_FloatBargain".Translate(clickedPawn.LabelShort),
                    () =>
                    {
                        Job job = JobMaker.MakeJob(Kurin_DefOf.Kurin_Job_ParleyBargain, clickedPawn);
                        job.playerForced = true;
                        actor.jobs.TryTakeOrderedJob(job, JobTag.Misc);
                    },
                    MenuOptionPriority.InitiateSocial,
                    revalidateClickTarget: clickedPawn);
                yield return FloatMenuUtility.DecoratePrioritizedTask(bargainOption, actor, clickedPawn);
            }
        }
    }
}
