using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace Kurin
{
    public class QuestNode_Root_KurinWandererJoin_WalkIn : QuestNode_Root_WandererJoin_WalkIn
    {
        private const int TimeoutTicks = 60000;

        public override Pawn GeneratePawn_NewTemp(Map map)
        {
            if (!QuestGen.slate.TryGet<PawnGenerationRequest>("overridePawnGenParams", out var request))
            {
                Ideo fixedIdeo = null;
                if (ModsConfig.IdeologyActive)
                {
                    Faction republic = Find.FactionManager.FirstFactionOfDef(Kurin_DefOf.Kurin_Faction);
                    if (republic?.ideos != null)
                    {
                        fixedIdeo = republic.ideos.GetRandomIdeoForNewPawn();
                    }
                }

                request = new PawnGenerationRequest(
                    kind: Kurin_DefOf.Kurin_Colonist,
                    faction: null,
                    context: PawnGenerationContext.NonPlayer,
                    tile: map?.Tile,
                    forceGenerateNewPawn: true,
                    canGeneratePawnRelations: true,
                    colonistRelationChanceFactor: RelationWithColonistWeight,
                    allowPregnant: true,
                    fixedIdeo: fixedIdeo,
                    developmentalStages: DevelopmentalStage.Adult,
                    forceRecruitable: true);
            }

            if (Find.Storyteller.difficulty.ChildrenAllowed)
            {
                request.AllowedDevelopmentalStages |= DevelopmentalStage.Child;
            }

            Pawn pawn = PawnGenerator.GeneratePawn(request);
            if (!pawn.IsWorldPawn())
            {
                Find.WorldPawns.PassToWorld(pawn);
            }
            return pawn;
        }

        public override void SendLetter_NewTemp(Quest quest, Pawn pawn, Map map)
        {
            TaggedString title = "Kurin_WandererJoin_LetterLabel".Translate(pawn.Named("PAWN")).AdjustedFor(pawn);
            TaggedString letterText = "Kurin_WandererJoin_LetterText".Translate(pawn.Named("PAWN")).AdjustedFor(pawn);
            AppendCharityInfoToLetter("JoinerCharityInfo".Translate(pawn), ref letterText);
            PawnRelationUtility.TryAppendRelationsWithColonistsInfo(ref letterText, ref title, pawn);
            if (pawn.DevelopmentalStage.Juvenile())
            {
                string arg = (pawn.ageTracker.AgeBiologicalYears * 3600000).ToStringTicksToPeriod();
                letterText += "\n\n" + "RefugeePodCrash_Child".Translate(pawn.Named("PAWN"), arg.Named("AGE"));
            }
            ApplyBestSkillInfoToLetter(ref letterText, pawn);

            ChoiceLetter_AcceptJoiner letter = (ChoiceLetter_AcceptJoiner)LetterMaker.MakeLetter(title, letterText, LetterDefOf.AcceptJoiner);
            letter.signalAccept = QuestGenUtility.HardcodedSignalWithQuestID("Accept");
            letter.signalReject = QuestGenUtility.HardcodedSignalWithQuestID("Reject");
            letter.quest = quest;
            letter.overrideMap = map;
            letter.StartTimeout(TimeoutTicks);
            Find.LetterStack.ReceiveLetter(letter);
        }
    }
}
