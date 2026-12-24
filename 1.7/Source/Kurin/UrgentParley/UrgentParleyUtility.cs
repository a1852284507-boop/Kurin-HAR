using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Shared helpers for the Battle Foxes "Urgent Parley" quest.
    /// </summary>
    public static class UrgentParleyUtility
    {
        public const string QuestTag = "Kurin_UrgentParley";

        [ThreadStatic]
        public static bool SuppressRaidReplacement;

        public static Faction FindBattleFoxesFaction()
        {
            return Find.FactionManager?.FirstFactionOfDef(Kurin_DefOf.Kurin_Faction_Hostile);
        }

        public static Faction GetOrCreateParleyFaction(Faction battleFoxes)
        {
            if (Kurin_DefOf.Kurin_Faction_Parley == null)
            {
                Log.Error("[Kurin][UrgentParley] Kurin_Faction_Parley FactionDef is missing.");
                return null;
            }
            Faction parleyFaction = Find.FactionManager.FirstFactionOfDef(Kurin_DefOf.Kurin_Faction_Parley);
            if (parleyFaction == null)
            {
                FactionGeneratorParms parms = new FactionGeneratorParms(
                    Kurin_DefOf.Kurin_Faction_Parley,
                    default(IdeoGenerationParms),
                    hidden: true);
                parleyFaction = FactionGenerator.NewGeneratedFaction(parms);
                Find.FactionManager.Add(parleyFaction);
            }
            if (battleFoxes != null && !battleFoxes.Name.NullOrEmpty())
            {
                parleyFaction.Name = battleFoxes.Name;
            }
            if (ModsConfig.IdeologyActive && battleFoxes?.ideos?.PrimaryIdeo != null && parleyFaction.ideos != null)
            {
                parleyFaction.ideos.SetPrimary(battleFoxes.ideos.PrimaryIdeo);
            }
            EnsureParleyFactionNeutral(parleyFaction, battleFoxes);
            return parleyFaction;
        }

        public static void EnsureParleyFactionNeutral(Faction parleyFaction, Faction battleFoxes)
        {
            if (parleyFaction == null)
            {
                return;
            }
            if (Faction.OfPlayer != null && parleyFaction.RelationKindWith(Faction.OfPlayer) != FactionRelationKind.Neutral)
            {
                parleyFaction.SetRelationDirect(Faction.OfPlayer, FactionRelationKind.Neutral, canSendHostilityLetter: false);
            }
            if (battleFoxes != null && parleyFaction != battleFoxes && parleyFaction.RelationKindWith(battleFoxes) != FactionRelationKind.Ally)
            {
                parleyFaction.SetRelationDirect(battleFoxes, FactionRelationKind.Ally, canSendHostilityLetter: false);
            }
        }

        public static bool IsOnCooldown(UrgentParleyConfig cfg)
        {
            if (cfg == null || cfg.cooldownDays <= 0f)
            {
                return false;
            }
            GameComponent_UrgentParley comp = Current.Game?.GetComponent<GameComponent_UrgentParley>();
            if (comp == null || comp.lastParleyTick < 0)
            {
                return false;
            }
            int cooldownTicks = Mathf.RoundToInt(cfg.cooldownDays * GenDate.TicksPerDay);
            return Find.TickManager.TicksGame - comp.lastParleyTick < cooldownTicks;
        }

        public static void MarkTriggeredNow()
        {
            GameComponent_UrgentParley comp = Current.Game?.GetComponent<GameComponent_UrgentParley>();
            if (comp != null)
            {
                comp.lastParleyTick = Find.TickManager.TicksGame;
            }
        }

        public static bool HasActiveParleyQuest()
        {
            if (Find.QuestManager == null)
            {
                return false;
            }
            List<Quest> quests = Find.QuestManager.QuestsListForReading;
            for (int i = 0; i < quests.Count; i++)
            {
                Quest q = quests[i];
                if ((q.State == QuestState.Ongoing || q.State == QuestState.NotYetAccepted)
                    && q.tags != null && q.tags.Contains(QuestTag))
                {
                    return true;
                }
            }
            return false;
        }

        public static QuestPart_UrgentParley FindActivePartForNegotiator(Pawn pawn)
        {
            if (pawn == null || pawn.Faction?.def != Kurin_DefOf.Kurin_Faction_Parley || Find.QuestManager == null)
            {
                return null;
            }
            List<Quest> quests = Find.QuestManager.ActiveQuestsListForReading;
            for (int i = 0; i < quests.Count; i++)
            {
                List<QuestPart> parts = quests[i].PartsListForReading;
                for (int j = 0; j < parts.Count; j++)
                {
                    if (parts[j] is QuestPart_UrgentParley part && !part.resolved && part.negotiator == pawn)
                    {
                        return part;
                    }
                }
            }
            return null;
        }

        public static PawnKindDef PickRandomRaidPawnKind(Faction battleFoxes)
        {
            if (battleFoxes?.def?.pawnGroupMakers != null)
            {
                List<PawnGroupMaker> combatGroups = new List<PawnGroupMaker>();
                for (int i = 0; i < battleFoxes.def.pawnGroupMakers.Count; i++)
                {
                    PawnGroupMaker gm = battleFoxes.def.pawnGroupMakers[i];
                    if (gm != null && gm.kindDef == PawnGroupKindDefOf.Combat && !gm.options.NullOrEmpty())
                    {
                        combatGroups.Add(gm);
                    }
                }
                if (combatGroups.TryRandomElementByWeight(gm => Mathf.Max(0.01f, gm.commonality), out PawnGroupMaker pickedGroup))
                {
                    List<PawnGenOption> humanlikeOpts = new List<PawnGenOption>();
                    for (int i = 0; i < pickedGroup.options.Count; i++)
                    {
                        PawnGenOption opt = pickedGroup.options[i];
                        if (opt?.kind?.RaceProps != null && opt.kind.RaceProps.Humanlike)
                        {
                            humanlikeOpts.Add(opt);
                        }
                    }
                    if (humanlikeOpts.TryRandomElementByWeight(opt => Mathf.Max(0.01f, opt.selectionWeight), out PawnGenOption pickedOpt)
                        && pickedOpt.kind != null)
                    {
                        return pickedOpt.kind;
                    }
                }
                for (int i = 0; i < combatGroups.Count; i++)
                {
                    List<PawnGenOption> opts = combatGroups[i].options;
                    for (int j = 0; j < opts.Count; j++)
                    {
                        if (opts[j]?.kind?.RaceProps != null && opts[j].kind.RaceProps.Humanlike)
                        {
                            return opts[j].kind;
                        }
                    }
                }
            }
            return battleFoxes?.def?.basicMemberKind ?? PawnKindDefOf.Villager;
        }

        public static int ComputeRequiredSilver(float raidPoints, UrgentParleyConfig cfg)
        {
            if (cfg == null)
            {
                cfg = UrgentParleyConfig.Default;
            }
            int raw = Mathf.RoundToInt(Mathf.Max(0f, raidPoints) * cfg.silverPerRaidPoint);
            return Mathf.Clamp(raw, cfg.minRequiredSilver, cfg.maxRequiredSilver);
        }

        /// <summary>
        /// Same curve as FactionGiftUtility.PostProcessedGoodwillChange:
        /// base goodwill = sell price / 40, then scaled by the faction's
        /// current goodwill via DiplomacyTuning.GiftGoodwillFactorRelationsCurve.
        /// </summary>
        public static int CalculateGiftGoodwill(float priceWorth, Faction faction)
        {
            if (faction == null || priceWorth <= 0f)
            {
                return 0;
            }
            float goodwillChange = priceWorth / DiplomacyTuning.Goodwill_BaseGiftSilverForOneGoodwill;
            float current = faction.PlayerGoodwill;
            float result = 0f;
            SimpleCurve curve = DiplomacyTuning.GiftGoodwillFactorRelationsCurve;
            while (goodwillChange >= 0.25f)
            {
                float factor = curve.Evaluate(Mathf.Min(current + result, 100f));
                if (factor <= 0.0001f)
                {
                    break;
                }
                result += 0.25f * factor;
                goodwillChange -= 0.25f;
                if (result >= 200f)
                {
                    break;
                }
            }
            if (result < 200f)
            {
                result += goodwillChange * curve.Evaluate(Mathf.Min(current + result, 100f));
            }
            return (int)Mathf.Min(result, 200f);
        }

        public static string ColoredFactionName(Faction faction)
        {
            return faction == null ? string.Empty : faction.Name.ApplyTag(faction).Resolve();
        }

        public static bool TryStartParley(Map map, Faction battleFoxes, float raidPoints, bool debugBypass = false)
        {
            if (map == null || battleFoxes == null || battleFoxes.defeated)
            {
                return false;
            }
            QuestScriptDef questDef = Kurin_DefOf.Kurin_Quest_UrgentParley;
            if (questDef == null)
            {
                Log.Error("[Kurin][UrgentParley] Kurin_Quest_UrgentParley QuestScriptDef is null.");
                return false;
            }

            Slate slate = new Slate();
            slate.Set("map", map);
            slate.Set("points", raidPoints);
            slate.Set("battleFoxes", battleFoxes);
            slate.Set("debugBypassConditions", debugBypass);

            if (!debugBypass && !questDef.CanRun(slate, map))
            {
                return false;
            }

            Quest quest = QuestUtility.GenerateQuestAndMakeAvailable(questDef, slate);
            if (quest == null)
            {
                return false;
            }

            QuestPart_UrgentParley parleyPart = null;
            List<QuestPart> parts = quest.PartsListForReading;
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i] is QuestPart_UrgentParley p)
                {
                    parleyPart = p;
                    break;
                }
            }
            if (parleyPart == null || parleyPart.negotiator == null)
            {
                Find.QuestManager.Remove(quest);
                return false;
            }

            if (!debugBypass)
            {
                MarkTriggeredNow();
            }
            return true;
        }
    }
}
