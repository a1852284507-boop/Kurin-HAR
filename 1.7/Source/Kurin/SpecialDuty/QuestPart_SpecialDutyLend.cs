using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Extends vanilla QuestPart_LendColonistsToFaction to support both Royalty shuttle pickup
    /// and non-Royalty caravan delivery at any friendly Battle Foxes settlement or raiding camp,
    /// and safely returns lent colonists if the quest terminates early.
    /// </summary>
    [StaticConstructorOnStartup]
    public class QuestPart_SpecialDutyLend : QuestPart_LendColonistsToFaction
    {
        public bool waitingForCaravanDelivery;
        public string deliveredSignal;
        public WorldObject nearestTarget;

        private static readonly Texture2D DeliverCommandTex = ContentFinder<Texture2D>.Get("UI/Commands/FulfillTradeRequest");

        private const int ExhaustedDurationTicks = 90000;

        private static readonly AccessTools.FieldRef<QuestPart_LendColonistsToFaction, int> ReturnColonistsOnTickRef =
            AccessTools.FieldRefAccess<QuestPart_LendColonistsToFaction, int>("returnColonistsOnTick");

        private static bool CanUseReturnShuttle()
        {
            return (ModsConfig.RoyaltyActive || ModsConfig.IdeologyActive)
                && ThingDefOf.Shuttle != null
                && TransportShipDefOf.Ship_Shuttle != null;
        }

        protected override void Complete(SignalArgs signalArgs)
        {
            if (State != QuestPartState.Enabled)
            {
                return;
            }
            Map map = returnMap?.Map ?? quest?.TryFindNewSuitableMapParentForRetarget()?.Map ?? Find.AnyPlayerHomeMap;
            if (map == null)
            {
                return;
            }
            ApplyReturnEffects();
            if (!CanUseReturnShuttle())
            {
                base.Complete(signalArgs);
                return;
            }

            Disable();
            List<Thing> lent = LentColonistsListForReading;
            SignalArgs args = new SignalArgs(
                new LookTargets(lent).Named("SUBJECT"),
                lent.Select(c => c.LabelShort).ToCommaList(useAnd: true).Named("PAWNS"));
            if (outcomeCompletedSignalArg != QuestEndOutcome.Unknown)
            {
                args.Add(outcomeCompletedSignalArg.Named("OUTCOME"));
            }
            Find.SignalManager.SendSignal(new Signal(OutSignalCompleted, args));
            if (!outSignalsCompleted.NullOrEmpty())
            {
                for (int i = 0; i < outSignalsCompleted.Count; i++)
                {
                    if (!outSignalsCompleted[i].NullOrEmpty())
                    {
                        Find.SignalManager.SendSignal(new Signal(outSignalsCompleted[i], args));
                    }
                }
            }

            Thing returnShuttle = ThingMaker.MakeThing(ThingDefOf.Shuttle);
            if (lendColonistsToFaction != null)
            {
                returnShuttle.SetFaction(lendColonistsToFaction);
            }
            QuestUtility.AddQuestTag(ref returnShuttle.questTags, SpecialDutyUtility.MaleOnlyShuttleTag);
            TransportShip transportShip = TransportShipMaker.MakeTransportShip(TransportShipDefOf.Ship_Shuttle, lent, returnShuttle);
            transportShip.ArriveAt(DropCellFinder.GetBestShuttleLandingSpot(map, lendColonistsToFaction), map.Parent);
            transportShip.AddJobs(ShipJobDefOf.Unload, ShipJobDefOf.FlyAway);
        }

        private void ApplyReturnEffects()
        {
            List<Thing> lent = LentColonistsListForReading;
            for (int i = 0; i < lent.Count; i++)
            {
                if (!(lent[i] is Pawn pawn) || pawn.Dead || !pawn.IsFreeColonist)
                {
                    continue;
                }
                if (Kurin_DefOf.Kurin_SpecialDuty_PleasurableMemory != null)
                {
                    pawn.needs?.mood?.thoughts?.memories?.TryGainMemory(Kurin_DefOf.Kurin_SpecialDuty_PleasurableMemory);
                }
                if (Kurin_DefOf.Kurin_SpecialDuty_Exhausted != null && pawn.health != null)
                {
                    Hediff existing = pawn.health.hediffSet?.GetFirstHediffOfDef(Kurin_DefOf.Kurin_SpecialDuty_Exhausted);
                    if (existing != null)
                    {
                        HediffComp_Disappears disappears = existing.TryGetComp<HediffComp_Disappears>();
                        if (disappears != null)
                        {
                            disappears.ticksToDisappear = ExhaustedDurationTicks;
                        }
                    }
                    else
                    {
                        pawn.health.AddHediff(Kurin_DefOf.Kurin_SpecialDuty_Exhausted);
                    }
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
                if (waitingForCaravanDelivery)
                {
                    if (nearestTarget != null && nearestTarget.Spawned)
                    {
                        yield return nearestTarget;
                    }
                    else
                    {
                        Map refMap = returnMap?.Map ?? Find.AnyPlayerHomeMap;
                        WorldObject fallback = SpecialDutyUtility.FindNearestFriendlySite(lendColonistsToFaction, refMap);
                        if (fallback != null)
                        {
                            yield return fallback;
                        }
                    }
                }
            }
        }

        protected override void Enable(SignalArgs receivedArgs)
        {
            base.Enable(receivedArgs);
            if (shuttle != null)
            {
                return;
            }
            if (lendColonistsToFaction == null)
            {
                return;
            }
            if (receivedArgs.TryGetArg("COLONIST", out Pawn colonist) && colonist != null)
            {
                if (!LentColonistsListForReading.Contains(colonist))
                {
                    LentColonistsListForReading.Add(colonist);
                }
                // Tend bleeding/injured colonists on caravan handover to mirror shuttle branch tending.
                if (colonist.health != null)
                {
                    int tendSafety = 0;
                    while (!colonist.Dead && colonist.health.HasHediffsNeedingTend() && tendSafety++ < 20)
                    {
                        TendUtility.DoTend(null, colonist, null);
                    }
                }
                ReturnColonistsOnTickRef(this) = GenTicks.TicksGame + returnLentColonistsInTicks;
                int days = Mathf.Max(1, Mathf.RoundToInt(returnLentColonistsInTicks / (float)GenDate.TicksPerDay));
                string factionName = lendColonistsToFaction.Name.ApplyTag(lendColonistsToFaction).Resolve();
                Messages.Message(
                    "Kurin_SpecialDuty_DeliveredMessage".Translate(colonist.LabelShortCap, factionName, days),
                    MessageTypeDefOf.PositiveEvent,
                    historical: false);
            }
        }

        public override void Cleanup()
        {
            waitingForCaravanDelivery = false;
            if (State == QuestPartState.Enabled && LentColonistsListForReading.Count > 0)
            {
                List<Thing> toReturn = new List<Thing>();
                for (int i = 0; i < LentColonistsListForReading.Count; i++)
                {
                    Thing t = LentColonistsListForReading[i];
                    if (t != null && !t.Destroyed && (!(t is Pawn p) || !p.Dead))
                    {
                        toReturn.Add(t);
                    }
                }
                if (toReturn.Count > 0)
                {
                    // Detach from any container (e.g., FlyShipLeaving during takeoff) before drop-podding.
                    for (int i = 0; i < toReturn.Count; i++)
                    {
                        Thing t = toReturn[i];
                        t.holdingOwner?.Remove(t);
                    }
                    Map map = returnMap?.Map ?? quest?.TryFindNewSuitableMapParentForRetarget()?.Map ?? Find.AnyPlayerHomeMap;
                    if (map != null)
                    {
                        DropPodUtility.DropThingsNear(
                            DropCellFinder.TradeDropSpot(map),
                            map,
                            toReturn,
                            110,
                            canInstaDropDuringInit: false,
                            leaveSlag: false,
                            canRoofPunch: false,
                            forbid: false);
                    }
                    else
                    {
                        // Never strand lent colonists in WorldPawns if the player temporarily has no home map.
                        List<Pawn> pawnsToReturn = new List<Pawn>();
                        for (int i = 0; i < toReturn.Count; i++)
                        {
                            if (toReturn[i] is Pawn p && !p.Dead && !p.Destroyed)
                            {
                                pawnsToReturn.Add(p);
                            }
                        }
                        if (pawnsToReturn.Count > 0)
                        {
                            PlanetTile fallbackTile = PlanetTile.Invalid;
                            if (nearestTarget != null && nearestTarget.Tile.Valid && nearestTarget.Tile.LayerDef != null && !nearestTarget.Tile.LayerDef.isSpace)
                            {
                                fallbackTile = nearestTarget.Tile;
                            }
                            else if (returnMap != null && returnMap.Tile.Valid && returnMap.Tile.LayerDef != null && !returnMap.Tile.LayerDef.isSpace)
                            {
                                fallbackTile = returnMap.Tile;
                            }
                            if (!fallbackTile.Valid)
                            {
                                TileFinder.TryFindNewSiteTile(out fallbackTile, PlanetTile.Invalid, 1, 20, allowCaravans: true, selectLandmarkChance: 0f, tileFinderMode: TileFinderMode.Near, canBeSpace: false);
                            }
                            if (fallbackTile.Valid)
                            {
                                CaravanMaker.MakeCaravan(pawnsToReturn, Faction.OfPlayer, fallbackTile, addToWorldPawnsIfNotAlready: true);
                            }
                        }
                    }
                }
                LentColonistsListForReading.Clear();
            }
            base.Cleanup();
        }

        public Command_Action TryBuildCaravanDeliverGizmo(Caravan caravan)
        {
            if (!waitingForCaravanDelivery
                || quest == null
                || quest.State != QuestState.Ongoing
                || caravan == null
                || caravan.pather.Moving
                || lendColonistsToFaction == null
                || lendColonistsToFaction.HostileTo(Faction.OfPlayer)
                || !SpecialDutyUtility.HasDeliverySiteAtTile(caravan.Tile, lendColonistsToFaction))
            {
                return null;
            }

            List<Pawn> eligible = new List<Pawn>();
            List<Pawn> pawns = caravan.PawnsListForReading;
            for (int i = 0; i < pawns.Count; i++)
            {
                if (SpecialDutyUtility.IsEligibleColonist(pawns[i]))
                {
                    eligible.Add(pawns[i]);
                }
            }

            int days = Mathf.Max(1, Mathf.RoundToInt(returnLentColonistsInTicks / (float)GenDate.TicksPerDay));
            Command_Action cmd = new Command_Action
            {
                defaultLabel = "Kurin_SpecialDuty_DeliverGizmoLabel".Translate(),
                defaultDesc = "Kurin_SpecialDuty_DeliverGizmoDesc".Translate(days),
                icon = DeliverCommandTex
            };

            if (eligible.Count == 0)
            {
                cmd.Disable("Kurin_SpecialDuty_NoEligibleMale".Translate());
                return cmd;
            }

            if (eligible.Count == 1)
            {
                Pawn solo = eligible[0];
                if (!CanSafelyHandOverFromCaravan(caravan, solo))
                {
                    cmd.Disable("Kurin_SpecialDuty_NeedRemainingOwner".Translate());
                    return cmd;
                }
                cmd.action = () => ShowDeliveryConfirmation(caravan, solo, days);
                return cmd;
            }

            cmd.action = () =>
            {
                List<FloatMenuOption> options = new List<FloatMenuOption>();
                for (int i = 0; i < eligible.Count; i++)
                {
                    Pawn candidate = eligible[i];
                    if (!CanSafelyHandOverFromCaravan(caravan, candidate))
                    {
                        options.Add(new FloatMenuOption(
                            candidate.LabelShortCap + " (" + "Kurin_SpecialDuty_NeedRemainingOwner".Translate() + ")",
                            null));
                    }
                    else
                    {
                        options.Add(new FloatMenuOption(
                            candidate.LabelShortCap,
                            () => ShowDeliveryConfirmation(caravan, candidate, days)));
                    }
                }
                Find.WindowStack.Add(new FloatMenu(options));
            };
            return cmd;
        }

        private void ShowDeliveryConfirmation(Caravan caravan, Pawn colonist, int days)
        {
            string factionName = lendColonistsToFaction.Name.ApplyTag(lendColonistsToFaction).Resolve();
            TaggedString text = "Kurin_SpecialDuty_DeliverConfirm".Translate(colonist.LabelShortCap, factionName, days);
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(text, () =>
            {
                DeliverFromCaravan(caravan, colonist);
            }));
        }

        private static bool HasOtherCapableOwner(Caravan caravan, Pawn colonist)
        {
            List<Pawn> pawns = caravan.PawnsListForReading;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p != colonist && caravan.IsOwner(p) && !p.Downed && !p.InMentalState && DevelopmentalStageExtensions.Adult(p.DevelopmentalStage))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool CanSafelyHandOverFromCaravan(Caravan caravan, Pawn colonist)
        {
            return HasOtherCapableOwner(caravan, colonist) || caravan.PawnsListForReading.Count <= 1;
        }

        public void DeliverFromCaravan(Caravan caravan, Pawn colonist)
        {
            if (!waitingForCaravanDelivery
                || quest == null
                || quest.State != QuestState.Ongoing
                || caravan == null
                || !caravan.Spawned
                || !caravan.PawnsListForReading.Contains(colonist)
                || !SpecialDutyUtility.IsEligibleColonist(colonist)
                || lendColonistsToFaction == null
                || lendColonistsToFaction.HostileTo(Faction.OfPlayer)
                || !SpecialDutyUtility.HasDeliverySiteAtTile(caravan.Tile, lendColonistsToFaction))
            {
                return;
            }

            if (!CanSafelyHandOverFromCaravan(caravan, colonist))
            {
                Messages.Message("Kurin_SpecialDuty_NeedRemainingOwner".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                return;
            }

            bool hasOtherOwner = HasOtherCapableOwner(caravan, colonist);
            if (hasOtherOwner)
            {
                CaravanInventoryUtility.MoveAllInventoryToSomeoneElse(colonist, caravan.PawnsListForReading);
                caravan.RemovePawn(colonist);
            }
            else
            {
                caravan.RemovePawn(colonist);
                if (!caravan.Destroyed)
                {
                    caravan.Destroy();
                }
            }

            waitingForCaravanDelivery = false;
            Find.SignalManager.SendSignal(new Signal(deliveredSignal, colonist.Named("COLONIST")));
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving && nearestTarget != null && (nearestTarget.Destroyed || !nearestTarget.Spawned))
            {
                nearestTarget = null;
            }
            Scribe_Values.Look(ref waitingForCaravanDelivery, "waitingForCaravanDelivery", defaultValue: false);
            Scribe_Values.Look(ref deliveredSignal, "deliveredSignal");
            Scribe_References.Look(ref nearestTarget, "nearestTarget");
        }
    }
}
