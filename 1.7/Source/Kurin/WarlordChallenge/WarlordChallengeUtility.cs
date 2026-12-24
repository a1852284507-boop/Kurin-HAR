using System.Collections.Generic;
using RimWorld;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Shared helpers for the Battle Foxes "The Warlord's Challenge" quest.
    /// </summary>
    public static class WarlordChallengeUtility
    {
        public const string QuestTag = "Kurin_WarlordChallenge";

        public static Faction FindBattleFoxesFaction()
        {
            return Find.FactionManager?.FirstFactionOfDef(Kurin_DefOf.Kurin_Faction_Hostile);
        }

        public static bool IsNeutralRelationForQuest(Faction battleFoxes)
        {
            if (battleFoxes == null || battleFoxes.defeated)
            {
                return false;
            }
            FactionRelationKind rel = battleFoxes.RelationKindWith(Faction.OfPlayer);
            return rel == FactionRelationKind.Neutral || rel == FactionRelationKind.Ally;
        }

        public static bool HasActiveQuest()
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
                    && q.tags != null
                    && q.tags.Contains(QuestTag))
                {
                    return true;
                }
            }
            return false;
        }

        public static QuestPart_WarlordChallenge FindActivePartForWarlord(Pawn pawn)
        {
            if (pawn == null || pawn.Faction?.def != Kurin_DefOf.Kurin_Faction_Hostile || Find.QuestManager == null)
            {
                return null;
            }
            List<Quest> quests = Find.QuestManager.ActiveQuestsListForReading;
            for (int i = 0; i < quests.Count; i++)
            {
                List<QuestPart> parts = quests[i].PartsListForReading;
                for (int j = 0; j < parts.Count; j++)
                {
                    if (parts[j] is QuestPart_WarlordChallenge part && !part.resolved && part.warlord == pawn)
                    {
                        return part;
                    }
                }
            }
            return null;
        }

        public static QuestPart_WarlordChallenge FindActivePartForParticipant(Pawn pawn)
        {
            if (pawn == null || Find.QuestManager == null)
            {
                return null;
            }
            List<Quest> quests = Find.QuestManager.ActiveQuestsListForReading;
            for (int i = 0; i < quests.Count; i++)
            {
                List<QuestPart> parts = quests[i].PartsListForReading;
                for (int j = 0; j < parts.Count; j++)
                {
                    if (parts[j] is QuestPart_WarlordChallenge part
                        && !part.resolved
                        && (part.warlord == pawn || part.challenger == pawn))
                    {
                        return part;
                    }
                }
            }
            return null;
        }

        public static QuestPart_WarlordChallenge FindActivePartForQuest(Quest quest)
        {
            if (quest == null || quest.State != QuestState.Ongoing)
            {
                return null;
            }
            List<QuestPart> parts = quest.PartsListForReading;
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i] is QuestPart_WarlordChallenge part && !part.resolved)
                {
                    return part;
                }
            }
            return null;
        }

        public static bool IsEligibleChallenger(Pawn p, WarlordChallengeConfig cfg)
        {
            if (cfg == null)
            {
                cfg = WarlordChallengeConfig.Default;
            }
            if (p == null || p.Dead || !p.Spawned || !p.IsFreeColonist || p.IsSlave || p.IsQuestLodger())
            {
                return false;
            }
            if (p.gender != Gender.Male)
            {
                return false;
            }
            if (!DevelopmentalStageExtensions.Adult(p.DevelopmentalStage))
            {
                return false;
            }
            if (p.Downed || p.InMentalState || p.health?.capacities == null)
            {
                return false;
            }
            if (!p.health.capacities.CanBeAwake
                || !p.health.capacities.CapableOf(PawnCapacityDefOf.Moving)
                || !p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
            {
                return false;
            }
            if (p.WorkTagIsDisabled(WorkTags.Violent))
            {
                return false;
            }

            SkillRecord melee = p.skills?.GetSkill(SkillDefOf.Melee);
            SkillRecord shooting = p.skills?.GetSkill(SkillDefOf.Shooting);
            bool meleeOk = melee != null && !melee.TotallyDisabled && melee.Level >= cfg.minCombatSkill;
            bool shootingOk = shooting != null && !shooting.TotallyDisabled && shooting.Level >= cfg.minCombatSkill;
            if (!meleeOk && !shootingOk)
            {
                return false;
            }

            float beauty = p.GetStatValue(StatDefOf.PawnBeauty);
            return beauty >= cfg.minBeauty;
        }

        public static List<Pawn> FindEligibleChallengers(Map map, WarlordChallengeConfig cfg)
        {
            List<Pawn> result = new List<Pawn>();
            if (map?.mapPawns == null)
            {
                return result;
            }
            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            for (int i = 0; i < colonists.Count; i++)
            {
                if (IsEligibleChallenger(colonists[i], cfg))
                {
                    result.Add(colonists[i]);
                }
            }
            return result;
        }

        public static Pawn PickChallenger(Map map, WarlordChallengeConfig cfg, bool debugBypass)
        {
            if (map?.mapPawns == null)
            {
                return null;
            }
            List<Pawn> eligible = FindEligibleChallengers(map, cfg);
            if (eligible.Count > 0)
            {
                return eligible.RandomElement();
            }
            if (!debugBypass)
            {
                return null;
            }

            // Debug fallback: any healthy adult male colonist, then any free spawned colonist.
            List<Pawn> maleCandidates = new List<Pawn>();
            List<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            for (int i = 0; i < colonists.Count; i++)
            {
                Pawn p = colonists[i];
                if (p != null && !p.Dead && !p.Downed && !p.IsSlave && !p.IsQuestLodger()
                    && p.gender == Gender.Male
                    && DevelopmentalStageExtensions.Adult(p.DevelopmentalStage))
                {
                    maleCandidates.Add(p);
                }
            }
            if (maleCandidates.Count > 0)
            {
                return maleCandidates.RandomElement();
            }
            return colonists.Count > 0 ? colonists.RandomElement() : null;
        }

        public static PawnKindDef PickWarlordKind(Pawn challenger, Faction battleFoxes)
        {
            int melee = challenger?.skills?.GetSkill(SkillDefOf.Melee)?.Level ?? 0;
            int shooting = challenger?.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? 0;

            PawnKindDef picked;
            if (shooting > melee)
            {
                picked = Kurin_DefOf.Kurin_Warlord1;
            }
            else if (melee > shooting)
            {
                picked = Kurin_DefOf.Kurin_Warlord2;
            }
            else
            {
                picked = Rand.Bool ? Kurin_DefOf.Kurin_Warlord1 : Kurin_DefOf.Kurin_Warlord2;
            }

            if (picked != null)
            {
                return picked;
            }
            return Kurin_DefOf.Kurin_Warlord1
                ?? Kurin_DefOf.Kurin_Warlord2
                ?? battleFoxes?.def?.basicMemberKind
                ?? PawnKindDefOf.Villager;
        }

        public static float ComputeDuelPower(Pawn p)
        {
            if (p == null)
            {
                return 0f;
            }
            int melee = p.skills?.GetSkill(SkillDefOf.Melee)?.Level ?? 0;
            int shooting = p.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? 0;
            bool hasRangedWeapon = p.equipment?.Primary != null && p.equipment.Primary.def.IsRangedWeapon;

            float effectiveSkill = hasRangedWeapon
                ? shooting * 0.85f + melee * 0.15f
                : melee * 0.85f + shooting * 0.15f;

            float weaponScore = p.equipment?.Primary != null
                ? Mathf.Clamp(p.equipment.Primary.MarketValue / 400f, 0f, 6f)
                : 0f;

            float sharpArmor = p.GetStatValue(StatDefOf.ArmorRating_Sharp);
            float bluntArmor = p.GetStatValue(StatDefOf.ArmorRating_Blunt);
            if (p.apparel?.WornApparel != null)
            {
                List<Apparel> worn = p.apparel.WornApparel;
                for (int i = 0; i < worn.Count; i++)
                {
                    Apparel app = worn[i];
                    if (app?.def?.apparel == null)
                    {
                        continue;
                    }
                    // Weight each worn piece loosely by whether it covers the torso/chest (or smaller contribution for limbs/headgear).
                    float weight = app.def.apparel.bodyPartGroups != null && app.def.apparel.bodyPartGroups.Contains(BodyPartGroupDefOf.Torso)
                        ? 0.6f
                        : 0.25f;
                    sharpArmor += app.GetStatValue(StatDefOf.ArmorRating_Sharp) * weight;
                    bluntArmor += app.GetStatValue(StatDefOf.ArmorRating_Blunt) * weight;
                }
            }
            float armorScore = Mathf.Clamp((sharpArmor + bluntArmor * 0.5f) * 3.5f, 0f, 6f);

            float healthFactor = 1f;
            if (p.health?.capacities != null)
            {
                float avgCap = (p.health.capacities.GetLevel(PawnCapacityDefOf.Consciousness)
                    + p.health.capacities.GetLevel(PawnCapacityDefOf.Moving)
                    + p.health.capacities.GetLevel(PawnCapacityDefOf.Manipulation)) / 3f;
                healthFactor = Mathf.Clamp(avgCap, 0.25f, 1.15f);
            }

            return (effectiveSkill + weaponScore + armorScore) * healthFactor;
        }

        public static float ComputeWinChance(Pawn challenger, Pawn warlord, WarlordChallengeConfig cfg)
        {
            if (cfg == null)
            {
                cfg = WarlordChallengeConfig.Default;
            }
            float colonistPower = ComputeDuelPower(challenger);
            float warlordPower = ComputeDuelPower(warlord);
            float logistic = 1f / (1f + Mathf.Exp(-(colonistPower - warlordPower) * 0.22f));
            return Mathf.Clamp(logistic + cfg.playerWinBonus, cfg.minWinChance, cfg.maxWinChance);
        }

        public static float ComputeJoinChance(Pawn challenger, WarlordChallengeConfig cfg)
        {
            if (cfg == null)
            {
                cfg = WarlordChallengeConfig.Default;
            }
            float beauty = challenger != null ? Mathf.Max(0f, challenger.GetStatValue(StatDefOf.PawnBeauty)) : 0f;
            return Mathf.Clamp01(cfg.baseJoinChance + beauty * cfg.joinChancePerBeauty);
        }

        public static void ApplySparringInjuries(Pawn pawn, int bruiseCount)
        {
            if (pawn == null || pawn.Dead || pawn.Downed || pawn.health?.hediffSet == null || bruiseCount <= 0)
            {
                return;
            }

            List<BodyPartRecord> safeParts = new List<BodyPartRecord>();
            foreach (BodyPartRecord part in pawn.health.hediffSet.GetNotMissingParts())
            {
                if (pawn.health.hediffSet.PartOrAnyAncestorHasDirectlyAddedParts(part))
                {
                    continue;
                }
                if (part.def == BodyPartDefOf.Torso
                    || part.def == BodyPartDefOf.Arm
                    || part.def == BodyPartDefOf.Shoulder
                    || part.def == BodyPartDefOf.Leg)
                {
                    if (pawn.health.hediffSet.GetPartHealth(part) > 3f)
                    {
                        safeParts.Add(part);
                    }
                }
            }
            if (safeParts.Count == 0)
            {
                return;
            }

            HediffDef bruiseDef = DamageDefOf.Blunt?.hediff;
            if (bruiseDef == null)
            {
                return;
            }

            float painThreshold = pawn.GetStatValue(StatDefOf.PainShockThreshold);
            for (int i = 0; i < bruiseCount && safeParts.Count > 0; i++)
            {
                if (pawn.Dead || pawn.Downed || pawn.health.summaryHealth.SummaryHealthPercent <= 0.7f)
                {
                    break;
                }
                if (pawn.health.hediffSet.PainTotal >= painThreshold * 0.65f)
                {
                    break;
                }
                BodyPartRecord targetPart = safeParts.RandomElement();
                float partHp = pawn.health.hediffSet.GetPartHealth(targetPart);
                if (partHp <= 3f || pawn.health.hediffSet.PartIsMissing(targetPart))
                {
                    safeParts.Remove(targetPart);
                    continue;
                }
                Hediff injury = HediffMaker.MakeHediff(bruiseDef, pawn, targetPart);
                injury.Severity = Mathf.Min(Rand.Range(2f, 5f), partHp - 2f);
                pawn.health.AddHediff(injury, targetPart);
            }
        }

        public static void GrantDuelXP(Pawn pawn, float xpAmount = 600f)
        {
            if (pawn?.skills == null)
            {
                return;
            }
            bool hasRanged = pawn.equipment?.Primary != null && pawn.equipment.Primary.def.IsRangedWeapon;
            SkillDef primarySkill = hasRanged ? SkillDefOf.Shooting : SkillDefOf.Melee;
            SkillRecord rec = pawn.skills.GetSkill(primarySkill);
            if (rec != null && !rec.TotallyDisabled)
            {
                pawn.skills.Learn(primarySkill, xpAmount, direct: true);
            }
        }

        public static string ColoredFactionName(Faction faction)
        {
            return faction == null ? string.Empty : faction.Name.ApplyTag(faction).Resolve();
        }

        public static bool TryStartChallenge(Map map, Faction battleFoxes, bool debugBypass = false)
        {
            if (map == null || battleFoxes == null || battleFoxes.defeated)
            {
                return false;
            }
            QuestScriptDef questDef = Kurin_DefOf.Kurin_Quest_WarlordChallenge;
            if (questDef == null)
            {
                Log.Error("[Kurin][WarlordChallenge] Kurin_Quest_WarlordChallenge QuestScriptDef is null.");
                return false;
            }

            Slate slate = new Slate();
            slate.Set("map", map);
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

            QuestPart_WarlordChallenge part = null;
            List<QuestPart> parts = quest.PartsListForReading;
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i] is QuestPart_WarlordChallenge p)
                {
                    part = p;
                    break;
                }
            }
            if (part == null || part.warlord == null || part.challenger == null)
            {
                quest.End(QuestEndOutcome.Unknown, sendLetter: false);
                return false;
            }
            return true;
        }
    }
}
