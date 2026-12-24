using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Injects unlocked raiding camp comms console options (Mortar Support and Mercenary Hiring)
    /// into the vanilla FactionDialogMaker dialog for the owning faction.
    /// </summary>
    [HarmonyPatch(typeof(FactionDialogMaker), nameof(FactionDialogMaker.FactionDialogFor))]
    public static class RaidingCampCommsUtility
    {
        private static readonly AccessTools.FieldRef<DiaOption, string> OptionTextRef =
            AccessTools.FieldRefAccess<DiaOption, string>("text");

        [HarmonyPostfix]
        public static void Postfix(Pawn negotiator, Faction faction, ref DiaNode __result)
        {
            if (__result == null || negotiator == null || faction == null)
            {
                return;
            }
            Map map = negotiator.Map;
            if (map == null || !map.IsPlayerHome || faction.HostileTo(Faction.OfPlayer))
            {
                return;
            }
            WorldObject_RaidingCamp camp = WorldObject_RaidingCamp.FindActiveCampFor(faction, map);
            if (camp == null)
            {
                return;
            }
            bool socialDisabled = negotiator.skills?.GetSkill(SkillDefOf.Social)?.TotallyDisabled ?? false;

            List<DiaOption> extraOptions = new List<DiaOption>();
            if (camp.HasMortarSupport)
            {
                extraOptions.Add(BuildMortarSupportOption(map, faction, negotiator, camp, socialDisabled));
            }
            if (camp.HasCommsMercenary)
            {
                extraOptions.Add(BuildHireMercenaryOption(map, faction, negotiator, camp, socialDisabled));
            }
            if (extraOptions.Count == 0)
            {
                return;
            }

            // Insert right before "(Disconnect)" (and before DevMode debug options when possible).
            int insertIndex = __result.options.Count;
            string disconnectLabel = "(" + "Disconnect".Translate() + ")";
            for (int i = 0; i < __result.options.Count; i++)
            {
                string optText = OptionTextRef(__result.options[i]);
                if (optText == disconnectLabel || (Prefs.DevMode && optText != null && optText.StartsWith("(Debug)")))
                {
                    insertIndex = i;
                    break;
                }
            }
            for (int i = 0; i < extraOptions.Count; i++)
            {
                __result.options.Insert(insertIndex + i, extraOptions[i]);
            }
        }

        private static DiaOption BuildMortarSupportOption(Map map, Faction faction, Pawn negotiator, WorldObject_RaidingCamp camp, bool socialDisabled)
        {
            RaidingCampConfig cfg = camp.Config;
            int goodwillCost = Mathf.Max(0, cfg.mortarSupportGoodwillCost);
            int shells = Mathf.Max(1, cfg.mortarSupportShellCount);

            string label = goodwillCost > 0
                ? "Kurin_RaidingCamp_CommsMortarCost".Translate(goodwillCost).Resolve()
                : "Kurin_RaidingCamp_CommsMortar".Translate().Resolve();

            DiaOption opt = new DiaOption(label);
            int now = Find.TickManager.TicksGame;
            if (socialDisabled)
            {
                opt.Disable("WorkTypeDisablesOption".Translate(SkillDefOf.Social.label));
            }
            else if (!GenHostility.AnyHostileActiveThreatToPlayer(map))
            {
                opt.Disable("Kurin_RaidingCamp_CommsMortarNoThreat".Translate());
            }
            else if (camp.NextMortarSupportTick > now)
            {
                opt.Disable("WaitTime".Translate((camp.NextMortarSupportTick - now).ToStringTicksToPeriod()));
            }
            else if (goodwillCost > 0 && faction.PlayerGoodwill < goodwillCost)
            {
                opt.Disable("Kurin_RaidingCamp_CommsMortarLowGoodwill".Translate(goodwillCost));
            }
            else
            {
                opt.resolveTree = true;
                opt.action = () =>
                {
                    if (goodwillCost > 0)
                    {
                        Faction.OfPlayer.TryAffectGoodwillWith(faction, -goodwillCost, canSendMessage: true, canSendHostilityLetter: false, HistoryEventDefOf.RequestedMilitaryAid);
                    }
                    camp.Notify_MortarSupportUsed();
                    MapComponent_KurinMortarSupport comp = map.GetComponent<MapComponent_KurinMortarSupport>();
                    comp?.StartAutoTargetVolley(shells, Mathf.Max(1f, cfg.mortarSupportScatterRadius), negotiator);
                    Messages.Message(
                        "Kurin_RaidingCamp_MortarIncoming".Translate(faction.Name.ApplyTag(faction)),
                        MessageTypeDefOf.PositiveEvent);
                };
            }
            return opt;
        }

        private static DiaOption BuildHireMercenaryOption(Map map, Faction faction, Pawn negotiator, WorldObject_RaidingCamp camp, bool socialDisabled)
        {
            DiaOption opt = new DiaOption("Kurin_RaidingCamp_CommsHireMercenary".Translate());
            if (socialDisabled)
            {
                opt.Disable("WorkTypeDisablesOption".Translate(SkillDefOf.Social.label));
                return opt;
            }

            string factionColored = faction.Name.ApplyTag(faction).Resolve();
            DiaNode menu = new DiaNode("Kurin_RaidingCamp_CommsHireDesc".Translate(factionColored));

            List<PawnKindDef> kinds = GetHireablePawnKinds(faction);

            RaidingCampConfig cfg = camp.Config;
            float silverPerPower = Mathf.Max(0.1f, cfg.mercenarySilverPerCombatPower);

            for (int i = 0; i < kinds.Count; i++)
            {
                PawnKindDef kind = kinds[i];
                int cost = Mathf.Max(1, Mathf.RoundToInt(kind.combatPower * silverPerPower));
                string lbl = kind.LabelCap.Resolve();

                DiaOption hireOpt = new DiaOption("Kurin_RaidingCamp_CommsHireEntry".Translate(lbl, cost));
                if (!TradeUtility.ColonyHasEnoughSilver(map, cost))
                {
                    hireOpt.Disable("NeedSilverLaunchable".Translate(cost));
                }
                else
                {
                    PawnKindDef capturedKind = kind;
                    string capturedLabel = lbl;
                    int capturedCost = cost;
                    hireOpt.action = () => ExecuteHireMercenary(map, faction, capturedKind, capturedLabel, capturedCost);
                    hireOpt.link = new DiaNode("Kurin_RaidingCamp_CommsHireConfirm".Translate(factionColored, lbl, capturedCost))
                    {
                        options =
                        {
                            new DiaOption("OK".Translate())
                            {
                                linkLateBind = () => FactionDialogMaker.FactionDialogFor(negotiator, faction)
                            }
                        }
                    };
                }
                menu.options.Add(hireOpt);
            }

            menu.options.Add(new DiaOption("GoBack".Translate())
            {
                linkLateBind = () => FactionDialogMaker.FactionDialogFor(negotiator, faction)
            });
            opt.link = menu;
            return opt;
        }

        private static List<PawnKindDef> GetHireablePawnKinds(Faction faction)
        {
            HashSet<PawnKindDef> set = new HashSet<PawnKindDef>();
            if (faction?.def?.pawnGroupMakers != null)
            {
                for (int i = 0; i < faction.def.pawnGroupMakers.Count; i++)
                {
                    PawnGroupMaker gm = faction.def.pawnGroupMakers[i];
                    if (gm == null || gm.kindDef != PawnGroupKindDefOf.Combat || gm.options == null)
                    {
                        continue;
                    }
                    for (int j = 0; j < gm.options.Count; j++)
                    {
                        PawnKindDef pk = gm.options[j]?.kind;
                        if (pk != null && !pk.factionLeader && pk.combatPower > 0f)
                        {
                            set.Add(pk);
                        }
                    }
                }
            }
            return set.OrderBy(k => k.combatPower).ThenBy(k => k.defName).ToList();
        }

        private static void ExecuteHireMercenary(Map map, Faction faction, PawnKindDef kind, string displayLabel, int cost)
        {
            if (!TradeUtility.ColonyHasEnoughSilver(map, cost))
            {
                return;
            }
            TradeUtility.LaunchSilver(map, cost);

            Pawn merc = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, faction, PawnGenerationContext.NonPlayer, map.Tile));
            merc.SetFaction(Faction.OfPlayer);

            IntVec3 dropSpot = DropCellFinder.TradeDropSpot(map);
            if (!dropSpot.IsValid)
            {
                dropSpot = DropCellFinder.RandomDropSpot(map);
            }
            if (!dropSpot.IsValid)
            {
                dropSpot = map.Center;
            }

            DropPodUtility.DropThingsNear(
                dropSpot,
                map,
                new List<Thing> { merc },
                openDelay: 10,
                canInstaDropDuringInit: false,
                leaveSlag: false,
                canRoofPunch: false,
                forbid: false);

            string factionColored = faction.Name.ApplyTag(faction).Resolve();
            Find.LetterStack.ReceiveLetter(
                "Kurin_RaidingCamp_MercenaryHiredLabel".Translate(),
                "Kurin_RaidingCamp_MercenaryHiredText".Translate(factionColored, displayLabel, cost),
                LetterDefOf.PositiveEvent,
                new LookTargets(dropSpot, map));
        }
    }
}
