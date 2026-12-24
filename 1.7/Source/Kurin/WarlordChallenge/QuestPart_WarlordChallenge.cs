using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace Kurin
{
    public enum WarlordChallengeStage
    {
        WaitingForResponse,
        WalkingOutToDuel,
        InDuelOffMap,
        PendingJoinDecision
    }

    /// <summary>
    /// Tracks an active "The Warlord's Challenge" quest:
    ///  - WaitingForResponse: warlord waits outside colony for challenger to accept or decline;
    ///  - WalkingOutToDuel: both challenger and warlord walk together to a map-edge exit cell;
    ///  - InDuelOffMap: both pawns are temporarily off-map resolving the short duel;
    ///  - PendingJoinDecision: player won and warlord offers to join via Accept/Decline ChoiceLetter.
    /// </summary>
    public class QuestPart_WarlordChallenge : QuestPartActivable
    {
        public Pawn warlord;
        public Pawn challenger;
        public Faction battleFoxes;
        public Map map;
        public WarlordChallengeStage stage = WarlordChallengeStage.WaitingForResponse;
        public int waitExpireTick;
        public int walkOutExpireTick;
        public int duelEndTick;
        public int joinOfferExpireTick;
        public IntVec3 returnCell = IntVec3.Invalid;
        public IntVec3 exitCell = IntVec3.Invalid;
        public bool challengerExited;
        public bool warlordExited;
        public string acceptJoinSignal;
        public string declineJoinSignal;
        public bool arrivalLetterSent;
        public bool resolved;

        private const int CheckInterval = 15;
        private int nextCheckTick;

        /// <summary>
        /// Critical: reserves the warlord (while active) and the challenger (while walking out / off-map)
        /// so WorldPawns.GetSituation returns ReservedByQuest instead of Free, preventing
        /// Pawn.Notify_PassedToWorld from reassigning the colonist to a random NPC faction.
        /// </summary>
        public override bool QuestPartReserves(Pawn p)
        {
            if (resolved || p == null)
            {
                return false;
            }
            if (p == warlord)
            {
                return true;
            }
            return p == challenger
                && (stage == WarlordChallengeStage.WalkingOutToDuel || stage == WarlordChallengeStage.InDuelOffMap);
        }

        public override string DescriptionPart
        {
            get
            {
                if (resolved)
                {
                    return null;
                }
                int now = Find.TickManager.TicksGame;
                switch (stage)
                {
                    case WarlordChallengeStage.WaitingForResponse:
                        int waitLeft = Mathf.Max(0, waitExpireTick - now);
                        return "Kurin_WarlordChallenge_StatusWaiting".Translate(
                            challenger != null ? challenger.LabelShort : string.Empty,
                            waitLeft.ToStringTicksToPeriod()).Resolve();
                    case WarlordChallengeStage.WalkingOutToDuel:
                        return "Kurin_WarlordChallenge_StatusWalkingOut".Translate(
                            challenger != null ? challenger.LabelShort : string.Empty,
                            warlord != null ? warlord.LabelShort : string.Empty).Resolve();
                    case WarlordChallengeStage.InDuelOffMap:
                        int duelLeft = Mathf.Max(0, duelEndTick - now);
                        return "Kurin_WarlordChallenge_StatusInDuel".Translate(
                            challenger != null ? challenger.LabelShort : string.Empty,
                            duelLeft.ToStringTicksToPeriod()).Resolve();
                    case WarlordChallengeStage.PendingJoinDecision:
                        int joinLeft = Mathf.Max(0, joinOfferExpireTick - now);
                        return "Kurin_WarlordChallenge_StatusPendingJoin".Translate(
                            warlord != null ? warlord.LabelShort : string.Empty,
                            joinLeft.ToStringTicksToPeriod()).Resolve();
                    default:
                        return null;
                }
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
                if (warlord != null && !warlord.Destroyed && warlord.Spawned)
                {
                    yield return warlord;
                }
                if (challenger != null && !challenger.Destroyed && challenger.Spawned)
                {
                    yield return challenger;
                }
            }
        }

        protected override void Enable(SignalArgs receivedArgs)
        {
            base.Enable(receivedArgs);
            if (!arrivalLetterSent && !resolved && warlord != null && challenger != null)
            {
                arrivalLetterSent = true;
                WarlordChallengeConfig cfg = WarlordChallengeConfig.Get(Kurin_DefOf.Kurin_Quest_WarlordChallenge);
                string waitPeriod = Mathf.RoundToInt(cfg.waitDays * GenDate.TicksPerDay).ToStringTicksToPeriod();
                string letterText = quest.description
                    + "\n\n"
                    + "Kurin_WarlordChallenge_ArrivalHint".Translate(challenger.LabelShort, waitPeriod);
                ChoiceLetter letter = LetterMaker.MakeLetter(
                    quest.name,
                    letterText,
                    LetterDefOf.NeutralEvent,
                    new LookTargets(warlord, challenger),
                    battleFoxes,
                    quest);
                Find.LetterStack.ReceiveLetter(letter);
            }
        }

        public override void Notify_QuestSignalReceived(Signal signal)
        {
            base.Notify_QuestSignalReceived(signal);
            if (resolved || stage != WarlordChallengeStage.PendingJoinDecision)
            {
                return;
            }
            if (!acceptJoinSignal.NullOrEmpty() && signal.tag == acceptJoinSignal)
            {
                AcceptWarlordJoin();
            }
            else if (!declineJoinSignal.NullOrEmpty() && signal.tag == declineJoinSignal)
            {
                DeclineWarlordJoin();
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

            Map targetMap = ResolveActiveMap();
            if (targetMap == null)
            {
                // Do not terminate and strand the challenger in WorldPawns while off-map.
                if (stage == WarlordChallengeStage.InDuelOffMap
                    || (stage == WarlordChallengeStage.WalkingOutToDuel && challengerExited))
                {
                    return;
                }
                FinishWithCleanup(QuestEndOutcome.Unknown, sendLetter: false);
                return;
            }

            if (stage == WarlordChallengeStage.InDuelOffMap)
            {
                if (challenger == null || challenger.Destroyed || challenger.Dead
                    || warlord == null || warlord.Destroyed || warlord.Dead)
                {
                    RescueOffMapPawnsIfNeeded(targetMap);
                    resolved = true;
                    quest.End(QuestEndOutcome.Fail, sendLetter: false);
                    return;
                }
                if (now >= duelEndTick)
                {
                    ResolveDuel(forcedWin: null, forcedJoin: null);
                }
                return;
            }

            if (stage == WarlordChallengeStage.WalkingOutToDuel)
            {
                if (battleFoxes == null || battleFoxes.defeated || battleFoxes.HostileTo(Faction.OfPlayer))
                {
                    bool hadExitedWarlord = warlordExited;
                    RescueOffMapPawnsIfNeeded(targetMap);
                    if (!hadExitedWarlord)
                    {
                        CommandWarlordLeave();
                    }
                    resolved = true;
                    quest.End(QuestEndOutcome.Fail, sendLetter: false);
                    return;
                }

                bool challengerInvalid = challenger == null || challenger.Destroyed || challenger.Dead
                    || (!challengerExited && (!challenger.Spawned || challenger.Map != targetMap || challenger.Downed || challenger.InMentalState || challenger.IsPrisonerOfColony || challenger.Faction != Faction.OfPlayer));
                bool warlordInvalid = warlord == null || warlord.Destroyed || warlord.Dead
                    || (!warlordExited && (!warlord.Spawned || warlord.Map != targetMap || warlord.Downed || warlord.InMentalState || warlord.IsPrisonerOfColony || warlord.Faction == Faction.OfPlayer));

                if (challengerInvalid || warlordInvalid || now >= walkOutExpireTick)
                {
                    bool hadExitedWarlord = warlordExited;
                    RescueOffMapPawnsIfNeeded(targetMap);
                    if (!hadExitedWarlord)
                    {
                        CommandWarlordLeave();
                    }
                    Find.LetterStack.ReceiveLetter(
                        "Kurin_WarlordChallenge_WalkoutAbortedLabel".Translate(),
                        "Kurin_WarlordChallenge_WalkoutAbortedText".Translate(
                            challenger != null ? challenger.LabelShort : string.Empty,
                            warlord != null ? warlord.LabelShort : string.Empty),
                        LetterDefOf.NeutralEvent,
                        challenger != null && challenger.Spawned ? new LookTargets(challenger) : LookTargets.Invalid,
                        battleFoxes,
                        quest);
                    resolved = true;
                    quest.End(QuestEndOutcome.Fail, sendLetter: false);
                    return;
                }

                bool needsReissueWarlord = !warlordExited && warlord.Spawned && warlord.CurJobDef != Kurin_DefOf.Kurin_Job_WarlordChallengeExit;
                bool needsReissueChallenger = !challengerExited && challenger.Spawned
                    && challenger.CurJobDef != Kurin_DefOf.Kurin_Job_WarlordChallengeExit
                    && challenger.CurJobDef != Kurin_DefOf.Kurin_Job_WarlordChallengeAccept;

                if (needsReissueWarlord || needsReissueChallenger)
                {
                    bool exitReachable = exitCell.IsValid && exitCell.InBounds(targetMap)
                        && (!needsReissueWarlord || warlord.CanReach(exitCell, PathEndMode.OnCell, Danger.Deadly))
                        && (!needsReissueChallenger || challenger.CanReach(exitCell, PathEndMode.OnCell, Danger.Deadly));
                    if (!exitReachable)
                    {
                        exitCell = FindSharedExitCell(targetMap);
                        exitReachable = exitCell.IsValid && exitCell.InBounds(targetMap)
                            && (warlordExited || !warlord.Spawned || warlord.CanReach(exitCell, PathEndMode.OnCell, Danger.Deadly))
                            && (challengerExited || !challenger.Spawned || challenger.CanReach(exitCell, PathEndMode.OnCell, Danger.Deadly));
                    }
                    if (!exitReachable)
                    {
                        bool hadExitedWarlord = warlordExited;
                        RescueOffMapPawnsIfNeeded(targetMap);
                        if (!hadExitedWarlord)
                        {
                            CommandWarlordLeave();
                        }
                        Find.LetterStack.ReceiveLetter(
                            "Kurin_WarlordChallenge_WalkoutAbortedLabel".Translate(),
                            "Kurin_WarlordChallenge_WalkoutAbortedText".Translate(
                                challenger != null ? challenger.LabelShort : string.Empty,
                                warlord != null ? warlord.LabelShort : string.Empty),
                            LetterDefOf.NeutralEvent,
                            challenger != null && challenger.Spawned ? new LookTargets(challenger) : LookTargets.Invalid,
                            battleFoxes,
                            quest);
                        resolved = true;
                        quest.End(QuestEndOutcome.Fail, sendLetter: false);
                        return;
                    }
                    if (needsReissueWarlord)
                    {
                        warlord.jobs?.StartJob(MakeExitJob(exitCell), JobCondition.InterruptForced);
                    }
                    if (needsReissueChallenger)
                    {
                        challenger.jobs?.StartJob(MakeExitJob(exitCell), JobCondition.InterruptForced);
                    }
                }
                return;
            }

            if (battleFoxes == null || battleFoxes.defeated || battleFoxes.HostileTo(Faction.OfPlayer))
            {
                CommandWarlordLeave();
                resolved = true;
                quest.End(QuestEndOutcome.Fail, sendLetter: false);
                return;
            }

            if (warlord == null || warlord.Destroyed || warlord.Dead)
            {
                SendHostileOrBetrayalLetter(
                    "Kurin_WarlordChallenge_FailedLabel".Translate(),
                    "Kurin_WarlordChallenge_FailedKilledText".Translate(WarlordChallengeUtility.ColoredFactionName(battleFoxes)),
                    LookTargets.Invalid);
                resolved = true;
                quest.End(QuestEndOutcome.Fail, sendLetter: false);
                return;
            }

            if (warlord.IsPrisonerOfColony || warlord.Faction == Faction.OfPlayer)
            {
                if (stage == WarlordChallengeStage.PendingJoinDecision && warlord.Faction == Faction.OfPlayer)
                {
                    resolved = true;
                    quest.End(QuestEndOutcome.Success, sendLetter: false);
                }
                else
                {
                    SendHostileOrBetrayalLetter(
                        "Kurin_WarlordChallenge_FailedLabel".Translate(),
                        "Kurin_WarlordChallenge_FailedAttackedText".Translate(WarlordChallengeUtility.ColoredFactionName(battleFoxes)),
                        warlord.Spawned ? new LookTargets(warlord) : LookTargets.Invalid);
                    resolved = true;
                    quest.End(QuestEndOutcome.Fail, sendLetter: false);
                }
                return;
            }

            if (warlord.Downed)
            {
                CommandWarlordLeave();
                resolved = true;
                quest.End(QuestEndOutcome.Fail, sendLetter: false);
                return;
            }

            if (!warlord.Spawned || warlord.Map != targetMap)
            {
                resolved = true;
                quest.End(QuestEndOutcome.Fail, sendLetter: false);
                return;
            }

            if (stage == WarlordChallengeStage.WaitingForResponse)
            {
                if (challenger == null || challenger.Destroyed || challenger.Dead || !challenger.IsFreeColonist)
                {
                    CommandWarlordLeave();
                    Find.LetterStack.ReceiveLetter(
                        "Kurin_WarlordChallenge_ChallengerLostLabel".Translate(),
                        "Kurin_WarlordChallenge_ChallengerLostText".Translate(WarlordChallengeUtility.ColoredFactionName(battleFoxes)),
                        LetterDefOf.NeutralEvent,
                        new LookTargets(warlord),
                        battleFoxes,
                        quest);
                    resolved = true;
                    quest.End(QuestEndOutcome.Fail, sendLetter: false);
                    return;
                }

                if (now >= waitExpireTick)
                {
                    CommandWarlordLeave();
                    Find.LetterStack.ReceiveLetter(
                        "Kurin_WarlordChallenge_TimeoutLabel".Translate(),
                        "Kurin_WarlordChallenge_TimeoutText".Translate(WarlordChallengeUtility.ColoredFactionName(battleFoxes)),
                        LetterDefOf.NeutralEvent,
                        new LookTargets(warlord),
                        battleFoxes,
                        quest);
                    resolved = true;
                    quest.End(QuestEndOutcome.Fail, sendLetter: false);
                }
            }
            else if (stage == WarlordChallengeStage.PendingJoinDecision)
            {
                if (now >= joinOfferExpireTick)
                {
                    CommandWarlordLeave();
                    Find.LetterStack.ReceiveLetter(
                        "Kurin_WarlordChallenge_JoinExpiredLabel".Translate(),
                        "Kurin_WarlordChallenge_JoinExpiredText".Translate(
                            warlord.LabelShort,
                            WarlordChallengeUtility.ColoredFactionName(battleFoxes)),
                        LetterDefOf.NeutralEvent,
                        new LookTargets(warlord),
                        battleFoxes,
                        quest);
                    resolved = true;
                    quest.End(QuestEndOutcome.Success, sendLetter: false);
                }
            }
        }

        public void BeginWalkingOutToDuel()
        {
            if (resolved || stage != WarlordChallengeStage.WaitingForResponse)
            {
                return;
            }
            if (warlord == null || warlord.Destroyed || warlord.Dead || !warlord.Spawned
                || challenger == null || challenger.Destroyed || challenger.Dead || !challenger.Spawned)
            {
                return;
            }

            map = warlord.Map;
            returnCell = warlord.Position;
            exitCell = FindSharedExitCell(map);

            if (!exitCell.IsValid)
            {
                Log.Warning("[Kurin][WarlordChallenge] Could not find a valid exit cell; starting off-map duel directly.");
                stage = WarlordChallengeStage.WalkingOutToDuel;
                challengerExited = false;
                warlordExited = false;
                Notify_PawnReachedExit(challenger);
                Notify_PawnReachedExit(warlord);
                return;
            }

            stage = WarlordChallengeStage.WalkingOutToDuel;
            challengerExited = false;
            warlordExited = false;
            walkOutExpireTick = Find.TickManager.TicksGame + Mathf.RoundToInt(0.5f * GenDate.TicksPerDay);

            DetachLord(warlord, PawnLostCondition.LeftVoluntarily);

            // Do not clear Drafted here: inside Accept toil initAction it synchronously ends the current job.
            // Drafted is cleared when despawning at map edge in Notify_PawnReachedExit.
            challenger.jobs?.jobQueue?.EnqueueFirst(MakeExitJob(exitCell));
            warlord.jobs?.StartJob(MakeExitJob(exitCell), JobCondition.InterruptForced);

            Messages.Message(
                "Kurin_WarlordChallenge_WalkingOutMessage".Translate(
                    challenger.LabelShort,
                    warlord.LabelShort),
                new LookTargets(challenger, warlord),
                MessageTypeDefOf.NeutralEvent,
                historical: true);
        }

        public void Notify_PawnReachedExit(Pawn pawn)
        {
            if (resolved || stage != WarlordChallengeStage.WalkingOutToDuel || pawn == null)
            {
                return;
            }
            if (pawn != challenger && pawn != warlord)
            {
                return;
            }

            if (pawn.Spawned)
            {
                DetachLord(pawn, PawnLostCondition.ExitedMap);
                if (pawn.carryTracker?.CarriedThing != null)
                {
                    pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
                }
                if (pawn.drafter != null)
                {
                    pawn.drafter.Drafted = false;
                }
                pawn.DeSpawn(DestroyMode.Vanish);
            }
            if (!pawn.IsWorldPawn())
            {
                Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.KeepForever);
            }

            if (pawn == challenger)
            {
                challengerExited = true;
            }
            else if (pawn == warlord)
            {
                warlordExited = true;
            }

            if (challengerExited && warlordExited)
            {
                EnterOffMapDuelStage();
            }
        }

        private void EnterOffMapDuelStage()
        {
            WarlordChallengeConfig cfg = WarlordChallengeConfig.Get(Kurin_DefOf.Kurin_Quest_WarlordChallenge);
            stage = WarlordChallengeStage.InDuelOffMap;
            int durationTicks = Mathf.Max(GenDate.TicksPerHour, Mathf.RoundToInt(cfg.duelDurationHours * GenDate.TicksPerHour));
            duelEndTick = Find.TickManager.TicksGame + durationTicks;

            Messages.Message(
                "Kurin_WarlordChallenge_DuelStartedMessage".Translate(
                    challenger.LabelShort,
                    warlord.LabelShort,
                    durationTicks.ToStringTicksToPeriod()),
                MessageTypeDefOf.NeutralEvent,
                historical: true);
        }

        public void DeclineChallenge()
        {
            if (resolved || stage != WarlordChallengeStage.WaitingForResponse)
            {
                return;
            }
            resolved = true;
            LookTargets look = warlord != null && warlord.Spawned ? new LookTargets(warlord) : LookTargets.Invalid;
            CommandWarlordLeave();
            Find.LetterStack.ReceiveLetter(
                "Kurin_WarlordChallenge_DeclinedLabel".Translate(),
                "Kurin_WarlordChallenge_DeclinedText".Translate(
                    challenger != null ? challenger.LabelShort : string.Empty,
                    WarlordChallengeUtility.ColoredFactionName(battleFoxes)),
                LetterDefOf.NeutralEvent,
                look,
                battleFoxes,
                quest);
            quest.End(QuestEndOutcome.Fail, sendLetter: false);
        }

        public void ResolveDuel(bool? forcedWin, bool? forcedJoin)
        {
            if (resolved || stage != WarlordChallengeStage.InDuelOffMap)
            {
                return;
            }

            Map targetMap = ResolveActiveMap();
            if (targetMap == null)
            {
                // Keep resolved = false so QuestPartTick retries once a valid surface home map exists.
                return;
            }

            WarlordChallengeConfig cfg = WarlordChallengeConfig.Get(Kurin_DefOf.Kurin_Quest_WarlordChallenge);
            float winChance = WarlordChallengeUtility.ComputeWinChance(challenger, warlord, cfg);
            bool playerWon = forcedWin ?? Rand.Chance(winChance);

            // Apply light non-lethal sparring bruises and grant duel XP before respawning.
            if (playerWon)
            {
                WarlordChallengeUtility.ApplySparringInjuries(challenger, cfg.winnerBruiseCount);
                WarlordChallengeUtility.ApplySparringInjuries(warlord, cfg.loserBruiseCount);
            }
            else
            {
                WarlordChallengeUtility.ApplySparringInjuries(challenger, cfg.loserBruiseCount);
                WarlordChallengeUtility.ApplySparringInjuries(warlord, cfg.winnerBruiseCount);
            }
            WarlordChallengeUtility.GrantDuelXP(challenger, 600f);
            WarlordChallengeUtility.GrantDuelXP(warlord, 600f);

            // Respawn both pawns at the map edge BEFORE setting resolved = true so QuestPartReserves stays active.
            IntVec3 edgeCell = FindEdgeReturnCell(targetMap);
            IntVec3 colonyEdgeCell = FindSafeReturnCell(targetMap);

            RespawnPawn(challenger, targetMap, edgeCell, ensurePlayerFaction: true);
            IntVec3 warlordEdgeCell = CellFinder.StandableCellNear(edgeCell, targetMap, 3f);
            if (!warlordEdgeCell.IsValid)
            {
                warlordEdgeCell = edgeCell;
            }
            RespawnPawn(warlord, targetMap, warlordEdgeCell, ensurePlayerFaction: false);

            // Walk challenger back into the colony from the map edge.
            if (challenger != null && !challenger.Dead && challenger.Spawned && colonyEdgeCell.IsValid)
            {
                Job walkBack = JobMaker.MakeJob(JobDefOf.Goto, colonyEdgeCell);
                walkBack.locomotionUrgency = LocomotionUrgency.Walk;
                challenger.jobs?.StartJob(walkBack, JobCondition.InterruptForced);
            }

            string coloredFaction = WarlordChallengeUtility.ColoredFactionName(battleFoxes);
            LookTargets look = new LookTargets(challenger, warlord);

            if (playerWon)
            {
                int actualGain = 0;
                if (cfg.winGoodwillGain > 0 && battleFoxes != null && !battleFoxes.defeated)
                {
                    int before = battleFoxes.PlayerGoodwill;
                    Faction.OfPlayer.TryAffectGoodwillWith(battleFoxes, cfg.winGoodwillGain, canSendMessage: false, canSendHostilityLetter: true);
                    actualGain = battleFoxes.PlayerGoodwill - before;
                }

                float joinChance = WarlordChallengeUtility.ComputeJoinChance(challenger, cfg);
                bool wantsToJoin = forcedJoin ?? Rand.Chance(joinChance);

                bool canOfferJoin = wantsToJoin
                    && warlord != null && !warlord.Dead && !warlord.Downed && warlord.Spawned
                    && battleFoxes != null && !battleFoxes.defeated && !battleFoxes.HostileTo(Faction.OfPlayer);

                if (canOfferJoin)
                {
                    stage = WarlordChallengeStage.PendingJoinDecision;
                    int joinOfferTicks = Mathf.RoundToInt(cfg.joinOfferDays * GenDate.TicksPerDay);
                    joinOfferExpireTick = Find.TickManager.TicksGame + joinOfferTicks;

                    DetachLord(warlord, PawnLostCondition.LeftVoluntarily);
                    LordMaker.MakeNewLord(
                        battleFoxes ?? warlord.Faction,
                        new LordJob_WarlordChallenge(colonyEdgeCell.IsValid ? colonyEdgeCell : warlord.Position),
                        targetMap,
                        new[] { warlord });

                    string text = "Kurin_WarlordChallenge_VictoryJoinText".Translate(
                        challenger.LabelShort,
                        warlord.LabelShort,
                        coloredFaction,
                        actualGain).Resolve();

                    LetterDef letterDef = Kurin_DefOf.Kurin_Letter_WarlordChallengeJoin ?? LetterDefOf.AcceptJoiner;
                    if (LetterMaker.MakeLetter(
                        "Kurin_WarlordChallenge_VictoryJoinLabel".Translate(),
                        text,
                        letterDef,
                        look,
                        battleFoxes,
                        quest) is ChoiceLetter_WarlordChallengeJoin joinLetter)
                    {
                        joinLetter.signalAccept = acceptJoinSignal;
                        joinLetter.signalReject = declineJoinSignal;
                        joinLetter.StartTimeout(joinOfferTicks);
                        Find.LetterStack.ReceiveLetter(joinLetter);
                    }
                    else
                    {
                        Find.LetterStack.ReceiveLetter(
                            "Kurin_WarlordChallenge_VictoryJoinLabel".Translate(),
                            text,
                            LetterDefOf.PositiveEvent,
                            look,
                            battleFoxes,
                            quest);
                        AcceptWarlordJoin();
                    }
                }
                else
                {
                    CommandWarlordLeaveNow(targetMap);
                    string text = "Kurin_WarlordChallenge_VictoryLeaveText".Translate(
                        challenger.LabelShort,
                        warlord.LabelShort,
                        coloredFaction,
                        actualGain).Resolve();
                    Find.LetterStack.ReceiveLetter(
                        "Kurin_WarlordChallenge_VictoryLeaveLabel".Translate(),
                        text,
                        LetterDefOf.PositiveEvent,
                        look,
                        battleFoxes,
                        quest);
                    resolved = true;
                    quest.End(QuestEndOutcome.Success, sendLetter: false);
                }
            }
            else
            {
                if (cfg.loseGoodwillGain != 0 && battleFoxes != null && !battleFoxes.defeated)
                {
                    Faction.OfPlayer.TryAffectGoodwillWith(battleFoxes, cfg.loseGoodwillGain, canSendMessage: false, canSendHostilityLetter: true);
                }
                CommandWarlordLeaveNow(targetMap);
                string text = "Kurin_WarlordChallenge_DefeatText".Translate(
                    challenger.LabelShort,
                    warlord.LabelShort).Resolve();
                Find.LetterStack.ReceiveLetter(
                    "Kurin_WarlordChallenge_DefeatLabel".Translate(),
                    text,
                    LetterDefOf.NeutralEvent,
                    look,
                    battleFoxes,
                    quest);
                resolved = true;
                quest.End(QuestEndOutcome.Fail, sendLetter: false);
            }
        }

        private void AcceptWarlordJoin()
        {
            if (resolved)
            {
                return;
            }
            resolved = true;
            if (warlord != null && !warlord.Destroyed && !warlord.Dead && warlord.Spawned)
            {
                DetachLord(warlord, PawnLostCondition.ChangedFaction);
                warlord.SetFaction(Faction.OfPlayer);
                if (warlord.guest != null)
                {
                    warlord.guest.SetGuestStatus(null);
                }
                warlord.mindState?.mentalStateHandler?.Reset();
                Find.ColonistBar?.MarkColonistsDirty();
                Messages.Message(
                    "Kurin_WarlordChallenge_JoinedMessage".Translate(warlord.LabelShort),
                    new LookTargets(warlord),
                    MessageTypeDefOf.PositiveEvent,
                    historical: true);
            }
            quest.End(QuestEndOutcome.Success, sendLetter: false);
        }

        private void DeclineWarlordJoin()
        {
            if (resolved)
            {
                return;
            }
            resolved = true;
            CommandWarlordLeave();
            Messages.Message(
                "Kurin_WarlordChallenge_JoinDeclinedMessage".Translate(
                    warlord != null ? warlord.LabelShort : string.Empty,
                    WarlordChallengeUtility.ColoredFactionName(battleFoxes)),
                warlord != null && warlord.Spawned ? new LookTargets(warlord) : LookTargets.Invalid,
                MessageTypeDefOf.NeutralEvent,
                historical: true);
            quest.End(QuestEndOutcome.Success, sendLetter: false);
        }

        public void Notify_WarlordHarmedByPlayer()
        {
            if (resolved || stage == WarlordChallengeStage.InDuelOffMap)
            {
                return;
            }
            Map targetMap = ResolveActiveMap();
            if (stage == WarlordChallengeStage.WalkingOutToDuel && targetMap != null)
            {
                RescueOffMapPawnsIfNeeded(targetMap);
            }
            resolved = true;
            LookTargets look = warlord != null && warlord.Spawned ? new LookTargets(warlord) : LookTargets.Invalid;
            CommandWarlordLeave();
            SendHostileOrBetrayalLetter(
                "Kurin_WarlordChallenge_FailedLabel".Translate(),
                "Kurin_WarlordChallenge_FailedAttackedText".Translate(WarlordChallengeUtility.ColoredFactionName(battleFoxes)),
                look);
            quest.End(QuestEndOutcome.Fail, sendLetter: false);
        }

        private void SendHostileOrBetrayalLetter(TaggedString label, TaggedString text, LookTargets look)
        {
            Find.LetterStack.ReceiveLetter(
                label,
                text,
                LetterDefOf.NegativeEvent,
                look,
                battleFoxes,
                quest);
        }

        public override string ExtraInspectString(ISelectable target)
        {
            if (resolved || target != warlord)
            {
                return null;
            }
            int now = Find.TickManager.TicksGame;
            if (stage == WarlordChallengeStage.WaitingForResponse)
            {
                int ticksLeft = Mathf.Max(0, waitExpireTick - now);
                return "Kurin_WarlordChallenge_InspectWaiting".Translate(
                    challenger != null ? challenger.LabelShort : string.Empty,
                    ticksLeft.ToStringTicksToPeriod()).Resolve();
            }
            if (stage == WarlordChallengeStage.WalkingOutToDuel)
            {
                return "Kurin_WarlordChallenge_InspectWalkingOut".Translate(
                    challenger != null ? challenger.LabelShort : string.Empty).Resolve();
            }
            if (stage == WarlordChallengeStage.PendingJoinDecision)
            {
                int ticksLeft = Mathf.Max(0, joinOfferExpireTick - now);
                return "Kurin_WarlordChallenge_InspectPendingJoin".Translate(
                    ticksLeft.ToStringTicksToPeriod()).Resolve();
            }
            return null;
        }

        public override void Cleanup()
        {
            if (!resolved)
            {
                resolved = true;
                Map targetMap = ResolveActiveMap();
                if (targetMap != null)
                {
                    RescueOffMapPawnsIfNeeded(targetMap);
                }
                else
                {
                    RescueChallengerAsFallbackCaravan();
                }
                if (warlord != null && !warlord.Destroyed && !warlord.Dead && warlord.Spawned && warlord.Faction != Faction.OfPlayer)
                {
                    CommandWarlordLeave();
                }
            }
            base.Cleanup();
        }

        private void FinishWithCleanup(QuestEndOutcome outcome, bool sendLetter)
        {
            Map fallbackMap = ResolveActiveMap();
            if (fallbackMap != null)
            {
                RescueOffMapPawnsIfNeeded(fallbackMap);
            }
            else
            {
                RescueChallengerAsFallbackCaravan();
            }
            resolved = true;
            quest.End(outcome, sendLetter: sendLetter);
        }

        private void RescueChallengerAsFallbackCaravan()
        {
            if (challenger == null || challenger.Destroyed || challenger.Dead || challenger.Spawned)
            {
                return;
            }
            if (stage != WarlordChallengeStage.InDuelOffMap && stage != WarlordChallengeStage.WalkingOutToDuel)
            {
                return;
            }
            if (TileFinder.TryFindNewSiteTile(out PlanetTile fallbackTile, PlanetTile.Invalid, 1, 20, allowCaravans: true, selectLandmarkChance: 0f, tileFinderMode: TileFinderMode.Near, canBeSpace: false)
                && fallbackTile.Valid)
            {
                DetachLord(challenger, PawnLostCondition.LeftVoluntarily);
                if (challenger.Faction != Faction.OfPlayer)
                {
                    challenger.SetFaction(Faction.OfPlayer);
                }
                CaravanMaker.MakeCaravan(new[] { challenger }, Faction.OfPlayer, fallbackTile, addToWorldPawnsIfNotAlready: true);
                Find.ColonistBar?.MarkColonistsDirty();
            }
        }

        private void RescueOffMapPawnsIfNeeded(Map targetMap)
        {
            if ((stage != WarlordChallengeStage.InDuelOffMap && stage != WarlordChallengeStage.WalkingOutToDuel) || targetMap == null)
            {
                return;
            }
            IntVec3 edgeCell = FindEdgeReturnCell(targetMap);
            if (challenger != null && !challenger.Destroyed && !challenger.Dead && !challenger.Spawned)
            {
                RespawnPawn(challenger, targetMap, edgeCell, ensurePlayerFaction: true);
            }
            if (warlord != null && !warlord.Destroyed && !warlord.Dead && !warlord.Spawned)
            {
                RespawnPawn(warlord, targetMap, edgeCell, ensurePlayerFaction: false);
                if (warlord.Faction != Faction.OfPlayer)
                {
                    CommandWarlordLeaveNow(targetMap);
                }
            }
        }

        private Job MakeExitJob(IntVec3 dest)
        {
            Job job = JobMaker.MakeJob(Kurin_DefOf.Kurin_Job_WarlordChallengeExit, dest);
            job.locomotionUrgency = LocomotionUrgency.Walk;
            job.playerForced = true;
            return job;
        }

        private IntVec3 FindSharedExitCell(Map targetMap)
        {
            if (warlord != null && warlord.Spawned
                && RCellFinder.TryFindBestExitSpot(warlord, out IntVec3 spot, TraverseMode.ByPawn)
                && (challenger == null || !challenger.Spawned || challenger.CanReach(spot, PathEndMode.OnCell, Danger.Deadly)))
            {
                return spot;
            }
            if (challenger != null && challenger.Spawned
                && RCellFinder.TryFindBestExitSpot(challenger, out spot, TraverseMode.ByPawn)
                && (warlord == null || !warlord.Spawned || warlord.CanReach(spot, PathEndMode.OnCell, Danger.Deadly)))
            {
                return spot;
            }
            if (RCellFinder.TryFindRandomPawnEntryCell(out spot, targetMap, CellFinder.EdgeRoadChance_Neutral)
                && (warlord == null || !warlord.Spawned || warlord.CanReach(spot, PathEndMode.OnCell, Danger.Deadly))
                && (challenger == null || !challenger.Spawned || challenger.CanReach(spot, PathEndMode.OnCell, Danger.Deadly)))
            {
                return spot;
            }
            return IntVec3.Invalid;
        }

        private Map ResolveActiveMap()
        {
            if (map != null && Find.Maps.Contains(map))
            {
                return map;
            }
            List<Map> maps = Find.Maps;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m != null && m.IsPlayerHome && m.Tile.Valid && m.Tile.LayerDef != null && !m.Tile.LayerDef.isSpace)
                {
                    return m;
                }
            }
            return null;
        }

        private IntVec3 FindEdgeReturnCell(Map targetMap)
        {
            if (targetMap == map && exitCell.IsValid && exitCell.InBounds(targetMap))
            {
                IntVec3 cell = CellFinder.StandableCellNear(exitCell, targetMap, 4f);
                if (cell.IsValid)
                {
                    return cell;
                }
            }
            if (RCellFinder.TryFindRandomPawnEntryCell(out IntVec3 entryCell, targetMap, CellFinder.EdgeRoadChance_Neutral))
            {
                return entryCell;
            }
            IntVec3 edge = CellFinder.RandomEdgeCell(targetMap);
            if (edge.IsValid)
            {
                IntVec3 standable = CellFinder.StandableCellNear(edge, targetMap, 6f);
                if (standable.IsValid)
                {
                    return standable;
                }
            }
            return FindSafeReturnCell(targetMap);
        }

        private IntVec3 FindSafeReturnCell(Map targetMap)
        {
            if (targetMap == map && returnCell.IsValid && returnCell.InBounds(targetMap))
            {
                IntVec3 cell = CellFinder.StandableCellNear(returnCell, targetMap, 5f);
                if (cell.IsValid)
                {
                    return cell;
                }
            }
            if (RCellFinder.TryFindRandomPawnEntryCell(out IntVec3 entryCell, targetMap, CellFinder.EdgeRoadChance_Neutral))
            {
                return entryCell;
            }
            IntVec3 tradeSpot = DropCellFinder.TradeDropSpot(targetMap);
            if (tradeSpot.IsValid)
            {
                return tradeSpot;
            }
            return DropCellFinder.RandomDropSpot(targetMap);
        }

        private static void RespawnPawn(Pawn pawn, Map targetMap, IntVec3 cell, bool ensurePlayerFaction)
        {
            if (pawn == null || pawn.Destroyed || pawn.Dead || targetMap == null || !cell.IsValid)
            {
                return;
            }
            if (!pawn.Spawned)
            {
                if (pawn.IsWorldPawn())
                {
                    Find.WorldPawns.RemovePawn(pawn);
                }
                GenSpawn.Spawn(pawn, cell, targetMap);
            }
            if (ensurePlayerFaction)
            {
                DetachLord(pawn, PawnLostCondition.ChangedFaction);
                if (pawn.Faction != Faction.OfPlayer)
                {
                    pawn.SetFaction(Faction.OfPlayer);
                }
                Find.ColonistBar?.MarkColonistsDirty();
            }
        }

        private static void DetachLord(Pawn pawn, PawnLostCondition reason)
        {
            Lord lord = pawn?.GetLord();
            if (lord != null)
            {
                lord.Notify_PawnLost(pawn, reason);
            }
        }

        private void CommandWarlordLeave()
        {
            if (warlord == null || warlord.Destroyed || warlord.Dead || !warlord.Spawned || warlord.Faction == Faction.OfPlayer)
            {
                return;
            }
            Lord lord = warlord.GetLord();
            if (lord != null && lord.LordJob is LordJob_WarlordChallenge)
            {
                lord.ReceiveMemo("WarlordChallengeLeave");
            }
            else if (warlord.Map != null)
            {
                if (lord != null)
                {
                    lord.Notify_PawnLost(warlord, PawnLostCondition.LeftVoluntarily);
                }
                LordMaker.MakeNewLord(
                    battleFoxes ?? warlord.Faction,
                    new LordJob_ExitMapBest(LocomotionUrgency.Walk, canDig: true, canDefendSelf: true),
                    warlord.Map,
                    new[] { warlord });
            }
        }

        private void CommandWarlordLeaveNow(Map targetMap)
        {
            if (warlord == null || warlord.Destroyed || warlord.Dead || !warlord.Spawned || targetMap == null)
            {
                return;
            }
            DetachLord(warlord, PawnLostCondition.LeftVoluntarily);
            LordMaker.MakeNewLord(
                battleFoxes ?? warlord.Faction,
                new LordJob_ExitMapBest(LocomotionUrgency.Walk, canDig: true, canDefendSelf: true),
                targetMap,
                new[] { warlord });
        }

        public override void DoDebugWindowContents(Rect innerRect, ref float curY)
        {
            if (resolved)
            {
                return;
            }
            if (stage == WarlordChallengeStage.WalkingOutToDuel)
            {
                if (Widgets.ButtonText(new Rect(innerRect.x, curY, 260f, 25f), "Skip Walkout -> Enter Duel"))
                {
                    if (!challengerExited)
                    {
                        Notify_PawnReachedExit(challenger);
                    }
                    if (!warlordExited)
                    {
                        Notify_PawnReachedExit(warlord);
                    }
                }
                curY += 29f;
            }
            else if (stage == WarlordChallengeStage.InDuelOffMap)
            {
                if (Widgets.ButtonText(new Rect(innerRect.x, curY, 260f, 25f), "Resolve Duel: Win (Force Join)"))
                {
                    ResolveDuel(forcedWin: true, forcedJoin: true);
                }
                curY += 29f;
                if (Widgets.ButtonText(new Rect(innerRect.x, curY, 260f, 25f), "Resolve Duel: Win (No Join)"))
                {
                    ResolveDuel(forcedWin: true, forcedJoin: false);
                }
                curY += 29f;
                if (Widgets.ButtonText(new Rect(innerRect.x, curY, 260f, 25f), "Resolve Duel: Lose"))
                {
                    ResolveDuel(forcedWin: false, forcedJoin: false);
                }
                curY += 29f;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving && map != null && !Find.Maps.Contains(map))
            {
                map = null;
            }
            Scribe_References.Look(ref warlord, "warlord");
            Scribe_References.Look(ref challenger, "challenger");
            Scribe_References.Look(ref battleFoxes, "battleFoxes");
            Scribe_References.Look(ref map, "map");
            Scribe_Values.Look(ref stage, "stage", WarlordChallengeStage.WaitingForResponse);
            Scribe_Values.Look(ref waitExpireTick, "waitExpireTick", 0);
            Scribe_Values.Look(ref walkOutExpireTick, "walkOutExpireTick", 0);
            Scribe_Values.Look(ref duelEndTick, "duelEndTick", 0);
            Scribe_Values.Look(ref joinOfferExpireTick, "joinOfferExpireTick", 0);
            Scribe_Values.Look(ref returnCell, "returnCell", IntVec3.Invalid);
            Scribe_Values.Look(ref exitCell, "exitCell", IntVec3.Invalid);
            Scribe_Values.Look(ref challengerExited, "challengerExited", false);
            Scribe_Values.Look(ref warlordExited, "warlordExited", false);
            Scribe_Values.Look(ref acceptJoinSignal, "acceptJoinSignal");
            Scribe_Values.Look(ref declineJoinSignal, "declineJoinSignal");
            Scribe_Values.Look(ref arrivalLetterSent, "arrivalLetterSent", false);
            Scribe_Values.Look(ref resolved, "resolved", false);
        }
    }
}
