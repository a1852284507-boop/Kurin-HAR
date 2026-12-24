using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Root node for the Battle Foxes "A Special Duty" (特别工作借调) quest.
    /// Reuses vanilla QuestPart_LendColonistsToFaction and QuestGen_Rewards.
    /// Uses a vanilla shuttle when Royalty is active (or forced via debug slate),
    /// otherwise requires caravan delivery to any friendly Battle Foxes settlement or raiding camp within 8 days.
    /// </summary>
    public class QuestNode_Root_SpecialDuty : QuestNode
    {
        protected override bool TestRunInt(Slate slate)
        {
            bool debugBypass = slate.Get("debugBypassConditions", false);
            Faction battleFoxes = SpecialDutyUtility.FindBattleFoxesFaction();
            if (battleFoxes == null || battleFoxes.defeated)
            {
                return false;
            }
            if (!debugBypass)
            {
                if (!SpecialDutyUtility.IsFriendlyRelationForQuest(battleFoxes))
                {
                    return false;
                }
                if (SpecialDutyUtility.HasActiveOrPendingQuest())
                {
                    return false;
                }
            }

            Map map = SpecialDutyUtility.ResolvePlayerSurfaceMap(slate);
            if (map == null)
            {
                return false;
            }
            if (!debugBypass && !SpecialDutyUtility.HasEligibleColonistAndPopulation(map))
            {
                return false;
            }

            bool useShuttle = ResolveUseShuttle(slate);
            if (useShuttle)
            {
                return (ModsConfig.RoyaltyActive || ModsConfig.IdeologyActive)
                    && ThingDefOf.Shuttle != null
                    && TransportShipDefOf.Ship_Shuttle != null;
            }
            return SpecialDutyUtility.HasAnyFriendlyDeliverySite(battleFoxes, map);
        }

        protected override void RunInt()
        {
            Slate slate = QuestGen.slate;
            Quest quest = QuestGen.quest;

            Faction battleFoxes = SpecialDutyUtility.FindBattleFoxesFaction();
            if (battleFoxes == null || battleFoxes.defeated)
            {
                Log.Error("[Kurin] Special Duty quest could not find an active Battle Foxes faction.");
                return;
            }

            Map map = SpecialDutyUtility.ResolvePlayerSurfaceMap(slate);
            if (map == null)
            {
                Log.Error("[Kurin] Special Duty quest could not find a player surface home map.");
                return;
            }

            bool useShuttle = ResolveUseShuttle(slate);
            if (useShuttle && (ThingDefOf.Shuttle == null || TransportShipDefOf.Ship_Shuttle == null))
            {
                Log.Error("[Kurin] Special Duty quest shuttle branch requested, but Shuttle defs are unavailable.");
                return;
            }

            WorldObject nearestSite = null;
            if (!useShuttle)
            {
                nearestSite = SpecialDutyUtility.FindNearestFriendlySite(battleFoxes, map);
                if (nearestSite == null)
                {
                    Log.Error("[Kurin] Special Duty quest non-Royalty branch could not find any friendly Battle Foxes settlement or raiding camp.");
                    return;
                }
            }

            int rating = quest.challengeRating;
            if (rating < 1 || rating > 3)
            {
                rating = Rand.RangeInclusive(1, 3);
                quest.challengeRating = rating;
            }

            int lendForDays = rating switch
            {
                1 => Rand.RangeInclusive(3, 5),
                2 => Rand.RangeInclusive(6, 7),
                _ => Rand.RangeInclusive(8, 10)
            };
            int lendTicks = lendForDays * GenDate.TicksPerDay;

            float points = slate.Get("points", 0f);
            if (points <= 0f)
            {
                points = StorytellerUtility.DefaultThreatPointsNow(map);
            }
            float rewardValue = Mathf.Max(350f, QuestTuning.PointsToRewardMarketValueCurve.Evaluate(points) * (0.65f + 0.05f * lendForDays));

            QuestUtility.AddQuestTag(ref quest.tags, SpecialDutyUtility.QuestTag);

            string factionTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID("battleFoxes");
            QuestUtility.AddQuestTag(ref battleFoxes.questTags, factionTag);
            string hostileSignal = QuestGenUtility.QuestTagSignal(factionTag, "BecameHostileToPlayer");

            // Rule 7: pass Faction object directly (not colored string) so [battleFoxes_name] renders safely.
            slate.Set("battleFoxes", battleFoxes);
            slate.Set("map", map);
            slate.Set("lendForTicks", lendTicks);
            slate.Set("useShuttle", useShuttle);

            Pawn asker = ResolveQuestAsker(quest, battleFoxes);

            if (!battleFoxes.Hidden)
            {
                QuestPart_InvolvedFactions involved = new QuestPart_InvolvedFactions();
                involved.factions.Add(battleFoxes);
                quest.AddPart(involved);
            }

            string acceptSignal = slate.Get<string>("inSignal");
            string outSignalComplete = QuestGen.GenerateNewSignal("SpecialDutyCompleted");
            string outSignalDied = QuestGen.GenerateNewSignal("SpecialDutyColonistDied");

            if (useShuttle)
            {
                // Keep owningFaction null so CompShuttle.ShowLoadingGizmos remains enabled for player loading.
                Thing shuttle = QuestGen_Shuttle.GenerateShuttle(
                    owningFaction: null,
                    requiredPawns: null,
                    requiredItems: null,
                    acceptColonists: true,
                    onlyAcceptColonists: true,
                    onlyAcceptHealthy: true,
                    requireColonistCount: 1,
                    maxColonistCount: 1,
                    allowSlaves: false);
                if (shuttle == null)
                {
                    Log.Error("[Kurin] Special Duty quest failed to generate shuttle.");
                    return;
                }

                string shuttleTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID("shuttle");
                QuestUtility.AddQuestTag(ref shuttle.questTags, shuttleTag);
                QuestUtility.AddQuestTag(ref shuttle.questTags, SpecialDutyUtility.MaleOnlyShuttleTag);

                string mapTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID("map");
                if (map.Parent != null)
                {
                    QuestUtility.AddQuestTag(ref map.Parent.questTags, mapTag);
                }

                string signalSentSatisfied = QuestGenUtility.QuestTagSignal(shuttleTag, "SentSatisfied");
                string signalSentUnsatisfied = QuestGenUtility.QuestTagSignal(shuttleTag, "SentUnsatisfied");
                string signalShuttleKilled = QuestGenUtility.QuestTagSignal(shuttleTag, "Killed");
                string signalShuttleDestroyed = QuestGenUtility.QuestTagSignal(shuttleTag, "Destroyed");
                string signalShuttleLeftBehind = QuestGenUtility.QuestTagSignal(shuttleTag, "LeftBehind");
                string signalMapRemoved = QuestGenUtility.QuestTagSignal(mapTag, "MapRemoved");

                TransportShip transportShip = quest.GenerateTransportShip(TransportShipDefOf.Ship_Shuttle, null, shuttle, acceptSignal).transportShip;
                quest.SendTransportShipAwayOnCleanup(transportShip, unloadContents: true, TransportShipDropMode.None);
                quest.AddShipJob_Arrive(transportShip, map.Parent, null, null, ShipJobStartMode.Instant, battleFoxes, acceptSignal);
                quest.AddShipJob_WaitTime(transportShip, SpecialDutyUtility.ShuttleWaitTicks, leaveImmediatelyWhenSatisfied: false, null, acceptSignal);
                quest.AddShipJob_FlyAway(transportShip, null, null, TransportShipDropMode.NonRequired, acceptSignal);

                quest.ShuttleLeaveDelay(
                    shuttle,
                    SpecialDutyUtility.ShuttleWaitTicks,
                    inSignalEnable: acceptSignal,
                    inSignalsDisable: Gen.YieldSingle(signalSentSatisfied));

                QuestPart_SpecialDutyLend lendPart = new QuestPart_SpecialDutyLend
                {
                    inSignalEnable = signalSentSatisfied,
                    shuttle = shuttle,
                    lendColonistsToFaction = battleFoxes,
                    returnLentColonistsInTicks = lendTicks,
                    returnMap = map.Parent,
                    outSignalColonistsDied = outSignalDied
                };
                lendPart.outSignalsCompleted.Add(outSignalComplete);
                quest.AddPart(lendPart);

                quest.TendPawnsWithMedicine(ThingDefOf.MedicineIndustrial, allowSelfTend: true, null, shuttle, signalSentSatisfied);

                // Register rewards before QuestEnd so choice parts still see Ongoing state when outSignalComplete fires.
                AddRewards(quest, battleFoxes, asker, rewardValue, outSignalComplete);

                quest.End(QuestEndOutcome.Success, inSignal: outSignalComplete, sendStandardLetter: true);
                quest.End(QuestEndOutcome.Fail, inSignal: signalSentUnsatisfied, sendStandardLetter: true);
                quest.End(QuestEndOutcome.Fail, inSignal: signalShuttleDestroyed, sendStandardLetter: true);
                quest.End(QuestEndOutcome.Fail, inSignal: signalShuttleLeftBehind, sendStandardLetter: true);
                quest.End(QuestEndOutcome.Fail, inSignal: signalMapRemoved, sendStandardLetter: true, signalListenMode: QuestPart.SignalListenMode.NotYetAcceptedOnly);
                quest.FactionGoodwillChange(battleFoxes, 0, signalShuttleKilled, canSendMessage: true, canSendHostilityLetter: true, getLookTargetFromSignal: true, HistoryEventDefOf.ShuttleDestroyed, QuestPart.SignalListenMode.OngoingOnly, ensureMakesHostile: true);
                quest.End(QuestEndOutcome.Fail, inSignal: signalShuttleKilled, sendStandardLetter: true);
                quest.End(QuestEndOutcome.Fail, inSignal: outSignalDied, sendStandardLetter: true);
                quest.SendShuttleAway(shuttle, dropEverything: true, inSignal: hostileSignal);
                quest.End(QuestEndOutcome.Fail, inSignal: hostileSignal, sendStandardLetter: true, signalListenMode: QuestPart.SignalListenMode.OngoingOrNotYetAccepted);
            }
            else
            {
                string deliveredSignal = QuestGen.GenerateNewSignal("SpecialDutyDelivered");
                string deliveryTimeoutSignal = QuestGen.GenerateNewSignal("SpecialDutyDeliveryTimeout");

                QuestPart_Delay deliveryDelay = new QuestPart_Delay
                {
                    inSignalEnable = acceptSignal,
                    inSignalDisable = deliveredSignal,
                    delayTicks = SpecialDutyUtility.DeliveryTimeoutTicks,
                    isBad = true,
                    expiryInfoPart = "Kurin_SpecialDuty_DeliverBy".Translate(),
                    expiryInfoPartTip = "Kurin_SpecialDuty_DeliverByTip".Translate()
                };
                deliveryDelay.outSignalsCompleted.Add(deliveryTimeoutSignal);
                quest.AddPart(deliveryDelay);

                QuestPart_SpecialDutyLend lendPart = new QuestPart_SpecialDutyLend
                {
                    inSignalEnable = deliveredSignal,
                    shuttle = null,
                    waitingForCaravanDelivery = true,
                    deliveredSignal = deliveredSignal,
                    nearestTarget = nearestSite,
                    lendColonistsToFaction = battleFoxes,
                    returnLentColonistsInTicks = lendTicks,
                    returnMap = map.Parent,
                    outSignalColonistsDied = outSignalDied
                };
                lendPart.outSignalsCompleted.Add(outSignalComplete);
                quest.AddPart(lendPart);

                // Register rewards before QuestEnd so choice parts still see Ongoing state when outSignalComplete fires.
                AddRewards(quest, battleFoxes, asker, rewardValue, outSignalComplete);

                quest.End(QuestEndOutcome.Success, inSignal: outSignalComplete, sendStandardLetter: true);
                quest.End(QuestEndOutcome.Fail, inSignal: deliveryTimeoutSignal, sendStandardLetter: true);
                quest.End(QuestEndOutcome.Fail, inSignal: outSignalDied, sendStandardLetter: true);
                quest.End(QuestEndOutcome.Fail, inSignal: hostileSignal, sendStandardLetter: true, signalListenMode: QuestPart.SignalListenMode.OngoingOrNotYetAccepted);
            }
        }

        private static bool ResolveUseShuttle(Slate slate)
        {
            if (slate != null && slate.TryGet("forceUseShuttle", out bool forced))
            {
                return forced;
            }
            return ModsConfig.RoyaltyActive;
        }

        private static Pawn ResolveQuestAsker(Quest quest, Faction battleFoxes)
        {
            if (battleFoxes == null)
            {
                return null;
            }
            if (battleFoxes.leader != null && !battleFoxes.leader.Dead)
            {
                return battleFoxes.leader;
            }
            List<Pawn> worldPawns = Find.WorldPawns?.AllPawnsAlive;
            if (worldPawns != null)
            {
                for (int i = 0; i < worldPawns.Count; i++)
                {
                    Pawn p = worldPawns[i];
                    if (p != null && !p.Dead && p.Faction == battleFoxes)
                    {
                        return p;
                    }
                }
            }
            PawnKindDef fallbackKind = Kurin_DefOf.Kurin_Warlord1 ?? battleFoxes.def?.basicMemberKind;
            return fallbackKind != null
                ? quest.GeneratePawn(fallbackKind, battleFoxes)
                : null;
        }

        private static void AddRewards(Quest quest, Faction battleFoxes, Pawn asker, float rewardValue, string inSignalComplete)
        {
            // RimWorld 1.7 QuestGen_Rewards.GiveRewards accesses asker.royalty without a null check
            // whenever giverFaction != null; guard against null asker to avoid aborting RunInt().
            quest.GiveRewards(
                new RewardsGeneratorParams
                {
                    allowGoodwill = asker != null,
                    allowRoyalFavor = false,
                    allowDevelopmentPoints = true,
                    giverFaction = asker != null ? battleFoxes : null,
                    rewardValue = rewardValue
                },
                inSignal: inSignalComplete,
                asker: asker);
        }
    }
}
