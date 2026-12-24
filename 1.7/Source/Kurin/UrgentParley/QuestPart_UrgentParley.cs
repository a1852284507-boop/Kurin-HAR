using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace Kurin
{
    public enum ParleyRaidTriggerReason
    {
        NegotiatorKilled,
        NegotiatorAttacked,
        InsufficientTribute,
        Timeout
    }

    /// <summary>
    /// Tracks an active "Urgent Parley" negotiation:
    ///  - monitors negotiator death / harm / capture / timeout;
    ///  - handles the one-time social-weighted bargaining roll;
    ///  - settles tribute payments (goodwill + retreat) or triggers the replaced raid immediately.
    /// </summary>
    public class QuestPart_UrgentParley : QuestPartActivable
    {
        public Pawn negotiator;
        public Faction battleFoxes;
        public Faction parleyFaction;
        public Map map;
        public float savedRaidPoints;
        public int requiredSilver;
        public int expireTick;
        public bool bargainAttempted;
        public bool timeoutLeaving;
        public bool arrivalLetterSent;
        public bool resolved;

        private const int CheckInterval = 15;
        private int nextCheckTick;

        public override string DescriptionPart
        {
            get
            {
                if (resolved)
                {
                    return null;
                }
                if (timeoutLeaving)
                {
                    return "Kurin_UrgentParley_StatusTimeoutLeaving".Translate().Resolve();
                }
                return "Kurin_UrgentParley_QuestDemandLine".Translate(requiredSilver).Resolve();
            }
        }

        public override IEnumerable<GlobalTargetInfo> QuestLookTargets
        {
            get
            {
                foreach (GlobalTargetInfo target in base.QuestLookTargets)
                {
                    yield return target;
                }
                if (negotiator != null && !negotiator.Destroyed && negotiator.Spawned)
                {
                    yield return negotiator;
                }
            }
        }

        protected override void Enable(SignalArgs receivedArgs)
        {
            base.Enable(receivedArgs);
            if (!arrivalLetterSent && !resolved && negotiator != null)
            {
                arrivalLetterSent = true;
                string letterText = quest.description + "\n\n" + "Kurin_UrgentParley_QuestDemandLine".Translate(requiredSilver);
                ChoiceLetter letter = LetterMaker.MakeLetter(
                    quest.name,
                    letterText,
                    LetterDefOf.NegativeEvent,
                    new LookTargets(negotiator),
                    battleFoxes,
                    quest);
                Find.LetterStack.ReceiveLetter(letter);
            }
        }

        public override void QuestPartTick()
        {
            base.QuestPartTick();
            if (resolved)
            {
                return;
            }
            int now = Find.TickManager.TicksGame;
            if (now < nextCheckTick)
            {
                return;
            }
            nextCheckTick = now + CheckInterval;

            if (map == null || !Find.Maps.Contains(map))
            {
                resolved = true;
                quest.End(QuestEndOutcome.Unknown, sendLetter: false);
                return;
            }
            if (battleFoxes == null || battleFoxes.defeated || !battleFoxes.HostileTo(Faction.OfPlayer))
            {
                CommandNegotiatorLeave();
                resolved = true;
                quest.End(QuestEndOutcome.Success, sendLetter: false);
                return;
            }
            if (negotiator == null || negotiator.Destroyed || negotiator.Dead)
            {
                TriggerImmediateRaid(ParleyRaidTriggerReason.NegotiatorKilled);
                return;
            }
            if (negotiator.Downed || negotiator.IsPrisonerOfColony || negotiator.Faction == Faction.OfPlayer || negotiator.InAggroMentalState)
            {
                if (negotiator.IsPrisonerOfColony && battleFoxes != null && !battleFoxes.defeated && negotiator.Faction != battleFoxes)
                {
                    negotiator.SetFaction(battleFoxes);
                }
                ConvertNegotiatorToHostileIfFree();
                UrgentParleyUtility.EnsureParleyFactionNeutral(parleyFaction, battleFoxes);
                TriggerImmediateRaid(ParleyRaidTriggerReason.NegotiatorAttacked);
                return;
            }
            if (!negotiator.Spawned || negotiator.Map != map)
            {
                TriggerImmediateRaid(ParleyRaidTriggerReason.Timeout);
                return;
            }
            if (!timeoutLeaving && now >= expireTick)
            {
                timeoutLeaving = true;
                CommandNegotiatorLeave();
                LookTargets lookTarget = new LookTargets(negotiator);
                Find.LetterStack.ReceiveLetter(
                    "Kurin_UrgentParley_TimeoutLeavingLabel".Translate(),
                    "Kurin_UrgentParley_TimeoutLeavingText".Translate(UrgentParleyUtility.ColoredFactionName(battleFoxes)),
                    LetterDefOf.NegativeEvent,
                    lookTarget,
                    battleFoxes,
                    quest);
            }
        }

        public override string ExtraInspectString(ISelectable target)
        {
            if (resolved || target != negotiator)
            {
                return null;
            }
            if (timeoutLeaving)
            {
                return "Kurin_UrgentParley_InspectLeaving".Translate().Resolve();
            }
            int ticksLeft = Mathf.Max(0, expireTick - Find.TickManager.TicksGame);
            return "Kurin_UrgentParley_InspectLine".Translate(
                requiredSilver,
                ticksLeft.ToStringTicksToPeriod()).Resolve();
        }

        public override void Cleanup()
        {
            if (!resolved)
            {
                resolved = true;
                CommandNegotiatorLeave();
            }
            base.Cleanup();
        }

        public void Notify_NegotiatorHarmedByPlayer(bool killed = false)
        {
            if (resolved)
            {
                return;
            }
            ConvertNegotiatorToHostileIfFree();
            UrgentParleyUtility.EnsureParleyFactionNeutral(parleyFaction, battleFoxes);
            TriggerImmediateRaid(killed ? ParleyRaidTriggerReason.NegotiatorKilled : ParleyRaidTriggerReason.NegotiatorAttacked);
        }

        public void PerformBargain(Pawn colonist)
        {
            if (resolved || bargainAttempted || colonist == null)
            {
                return;
            }
            bargainAttempted = true;

            int socialLevel = colonist.skills?.GetSkill(SkillDefOf.Social)?.Level ?? 0;
            colonist.skills?.Learn(SkillDefOf.Social, 200f);

            UrgentParleyConfig cfg = UrgentParleyConfig.Get(Kurin_DefOf.Kurin_Quest_UrgentParley);
            float wBad = cfg.GetBadWeight(socialLevel);
            float wFail = cfg.GetFailWeight(socialLevel);
            float wMild = cfg.GetMildWeight(socialLevel);
            float wPersuade = cfg.GetPersuadeWeight(socialLevel);
            float total = wBad + wFail + wMild + wPersuade;
            if (total <= 0f)
            {
                wFail = 1f;
                total = 1f;
            }

            float roll = Rand.Value * total;
            LookTargets lookTarget = negotiator != null && negotiator.Spawned
                ? new LookTargets(negotiator)
                : LookTargets.Invalid;

            if (roll < wBad)
            {
                requiredSilver = Mathf.Max(requiredSilver + 1, Mathf.RoundToInt(requiredSilver * cfg.badBargainMultiplier));
                Find.LetterStack.ReceiveLetter(
                    "Kurin_UrgentParley_BargainBadLabel".Translate(),
                    "Kurin_UrgentParley_BargainBadText".Translate(requiredSilver),
                    LetterDefOf.ThreatSmall,
                    lookTarget,
                    battleFoxes,
                    quest);
            }
            else if (roll < wBad + wFail)
            {
                Find.LetterStack.ReceiveLetter(
                    "Kurin_UrgentParley_BargainFailLabel".Translate(),
                    "Kurin_UrgentParley_BargainFailText".Translate(),
                    LetterDefOf.NegativeEvent,
                    lookTarget,
                    battleFoxes,
                    quest);
            }
            else if (roll < wBad + wFail + wMild)
            {
                requiredSilver = Mathf.Max(1, Mathf.RoundToInt(requiredSilver * cfg.mildBargainMultiplier));
                Find.LetterStack.ReceiveLetter(
                    "Kurin_UrgentParley_BargainMildLabel".Translate(),
                    "Kurin_UrgentParley_BargainMildText".Translate(requiredSilver),
                    LetterDefOf.NeutralEvent,
                    lookTarget,
                    battleFoxes,
                    quest);
            }
            else if (wPersuade > 0f)
            {
                int targetGain = Mathf.Max(0, cfg.persuadeGoodwillGain);
                int actualGain = 0;
                if (targetGain > 0 && battleFoxes != null && !battleFoxes.defeated)
                {
                    int before = battleFoxes.PlayerGoodwill;
                    Faction.OfPlayer.TryAffectGoodwillWith(battleFoxes, targetGain, canSendMessage: false, canSendHostilityLetter: true);
                    actualGain = battleFoxes.PlayerGoodwill - before;
                }
                Find.LetterStack.ReceiveLetter(
                    "Kurin_UrgentParley_BargainPersuadeLabel".Translate(),
                    "Kurin_UrgentParley_BargainPersuadeText".Translate(actualGain),
                    LetterDefOf.NeutralEvent,
                    lookTarget,
                    battleFoxes,
                    quest);
                resolved = true;
                CommandNegotiatorLeave();
                quest.End(QuestEndOutcome.Success, sendLetter: false);
            }
            else
            {
                Find.LetterStack.ReceiveLetter(
                    "Kurin_UrgentParley_BargainFailLabel".Translate(),
                    "Kurin_UrgentParley_BargainFailText".Translate(),
                    LetterDefOf.NegativeEvent,
                    lookTarget,
                    battleFoxes,
                    quest);
            }
        }

        public void OnTributePaid(int excessGoodwill)
        {
            if (resolved)
            {
                return;
            }
            resolved = true;

            UrgentParleyConfig cfg = UrgentParleyConfig.Get(Kurin_DefOf.Kurin_Quest_UrgentParley);
            int totalWanted = Mathf.Max(0, cfg.baseTributeGoodwill) + Mathf.Max(0, excessGoodwill);
            int actualGain = 0;
            if (totalWanted > 0 && battleFoxes != null && !battleFoxes.defeated)
            {
                int before = battleFoxes.PlayerGoodwill;
                Faction.OfPlayer.TryAffectGoodwillWith(battleFoxes, totalWanted, canSendMessage: true, canSendHostilityLetter: true, HistoryEventDefOf.GaveGift);
                actualGain = battleFoxes.PlayerGoodwill - before;
            }

            LookTargets lookTarget = negotiator != null && negotiator.Spawned
                ? new LookTargets(negotiator)
                : LookTargets.Invalid;
            string coloredFaction = UrgentParleyUtility.ColoredFactionName(battleFoxes);
            string body = "Kurin_UrgentParley_TributeSuccessText".Translate(coloredFaction).Resolve();
            if (actualGain > 0)
            {
                body += "\n\n" + "Kurin_UrgentParley_TributeSuccessGoodwillLine".Translate(coloredFaction, actualGain).Resolve();
            }
            Find.LetterStack.ReceiveLetter(
                "Kurin_UrgentParley_TributeSuccessLabel".Translate(),
                body,
                LetterDefOf.PositiveEvent,
                lookTarget,
                battleFoxes,
                quest);

            CommandNegotiatorLeave();
            quest.End(QuestEndOutcome.Success, sendLetter: false);
        }

        public void OnTributeInsufficientConfirmed()
        {
            if (resolved)
            {
                return;
            }
            CommandNegotiatorLeave();
            TriggerImmediateRaid(ParleyRaidTriggerReason.InsufficientTribute);
        }

        public void TriggerImmediateRaid(ParleyRaidTriggerReason reason)
        {
            if (resolved)
            {
                return;
            }
            resolved = true;

            if (map != null && battleFoxes != null && !battleFoxes.defeated)
            {
                IncidentParms raidParms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.ThreatBig, map);
                raidParms.target = map;
                raidParms.faction = battleFoxes;
                raidParms.points = Mathf.Max(35f, savedRaidPoints);
                raidParms.forced = true;
                raidParms.raidStrategy = RaidStrategyDefOf.ImmediateAttack;
                raidParms.customLetterDef = LetterDefOf.ThreatBig;

                string factionName = UrgentParleyUtility.ColoredFactionName(battleFoxes);
                raidParms.customLetterLabel = "Kurin_UrgentParley_RaidLabel".Translate(battleFoxes.Name);
                switch (reason)
                {
                    case ParleyRaidTriggerReason.NegotiatorKilled:
                        raidParms.customLetterText = "Kurin_UrgentParley_RaidKilledText".Translate(factionName);
                        break;
                    case ParleyRaidTriggerReason.NegotiatorAttacked:
                        raidParms.customLetterText = "Kurin_UrgentParley_RaidAttackedText".Translate(factionName);
                        break;
                    case ParleyRaidTriggerReason.InsufficientTribute:
                        raidParms.customLetterText = "Kurin_UrgentParley_RaidInsufficientText".Translate(factionName);
                        break;
                    default:
                        raidParms.customLetterText = "Kurin_UrgentParley_RaidTimeoutText".Translate(factionName);
                        break;
                }

                bool prev = UrgentParleyUtility.SuppressRaidReplacement;
                UrgentParleyUtility.SuppressRaidReplacement = true;
                try
                {
                    IncidentDefOf.RaidEnemy.Worker.TryExecute(raidParms);
                }
                finally
                {
                    UrgentParleyUtility.SuppressRaidReplacement = prev;
                }
            }

            quest.End(QuestEndOutcome.Fail, sendLetter: false);
        }

        private void CommandNegotiatorLeave()
        {
            if (negotiator == null || negotiator.Destroyed || negotiator.Dead || !negotiator.Spawned)
            {
                return;
            }
            Lord lord = negotiator.GetLord();
            if (lord != null && lord.LordJob is LordJob_UrgentParley)
            {
                lord.ReceiveMemo("ParleyLeave");
            }
            else if (negotiator.Map != null)
            {
                if (lord != null)
                {
                    lord.Notify_PawnLost(negotiator, PawnLostCondition.LeftVoluntarily);
                }
                LordMaker.MakeNewLord(
                    negotiator.Faction,
                    new LordJob_ExitMapBest(LocomotionUrgency.Walk, canDig: true, canDefendSelf: true),
                    negotiator.Map,
                    new[] { negotiator });
            }
        }

        private void ConvertNegotiatorToHostileIfFree()
        {
            if (negotiator == null || negotiator.Destroyed || negotiator.Dead)
            {
                return;
            }
            if (negotiator.IsPrisonerOfColony || negotiator.Faction == Faction.OfPlayer)
            {
                return;
            }
            if (battleFoxes == null || battleFoxes.defeated)
            {
                return;
            }
            negotiator.SetFaction(battleFoxes);
            if (negotiator.Spawned && !negotiator.Downed && negotiator.Map != null)
            {
                LordMaker.MakeNewLord(
                    battleFoxes,
                    new LordJob_AssaultColony(
                        battleFoxes,
                        canKidnap: true,
                        canTimeoutOrFlee: true,
                        sappers: false,
                        useAvoidGridSmart: false,
                        canSteal: true),
                    negotiator.Map,
                    new[] { negotiator });
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving && map != null && !Find.Maps.Contains(map))
            {
                map = null;
            }
            Scribe_References.Look(ref negotiator, "negotiator");
            Scribe_References.Look(ref battleFoxes, "battleFoxes");
            Scribe_References.Look(ref parleyFaction, "parleyFaction");
            Scribe_References.Look(ref map, "map");
            Scribe_Values.Look(ref savedRaidPoints, "savedRaidPoints", 0f);
            Scribe_Values.Look(ref requiredSilver, "requiredSilver", 0);
            Scribe_Values.Look(ref expireTick, "expireTick", 0);
            Scribe_Values.Look(ref bargainAttempted, "bargainAttempted", false);
            Scribe_Values.Look(ref timeoutLeaving, "timeoutLeaving", false);
            Scribe_Values.Look(ref arrivalLetterSent, "arrivalLetterSent", false);
            Scribe_Values.Look(ref resolved, "resolved", false);
        }
    }
}
