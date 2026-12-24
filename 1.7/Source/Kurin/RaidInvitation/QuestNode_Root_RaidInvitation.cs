﻿﻿using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Root node of the "Raid Invitation" quest.
    ///
    /// Picks a faction that is hostile to both the player and the Battle Foxes
    /// (Kurin_Faction_Hostile) and has a usable trader pawn group configured,
    /// then generates a site owned by that faction near the colony.
    /// The site uses vanilla-style data (SitePartParams.threatPoints) and
    /// spawns its defenders through GenStep_KurinRaidInvitation when the map
    /// is generated. Availability conditions (friendly relation with Battle
    /// Foxes, only one active invitation) live in IncidentWorker_KurinRaidInvitation.
    /// </summary>
    public class QuestNode_Root_RaidInvitation : QuestNode
    {
        private const string QuestTag = "Kurin_RaidInvitation";
        private const int TimeoutTicks = 300000; // 5 days
        private const int MinSiteDistance = 4;
        private const int MaxSiteDistance = 10;
        private const float ColonyPointsFactor = 0.5f;

        protected override bool TestRunInt(Slate slate)
        {
            if (!Find.Storyteller.difficulty.allowViolentQuests)
            {
                return false;
            }
            float points = ComputeRaidPoints(slate);
            if (points <= 0f)
            {
                return false;
            }
            Faction battleFoxes = FindBattleFoxesFaction();
            if (battleFoxes == null || battleFoxes.defeated)
            {
                return false;
            }
            return TryFindTileAndTarget(battleFoxes, points, out PlanetTile _, out Faction _);
        }

        protected override void RunInt()
        {
            Slate slate = QuestGen.slate;
            Quest quest = QuestGen.quest;
            Faction battleFoxes = FindBattleFoxesFaction();
            float points = ComputeRaidPoints(slate);
            if (!TryFindTileAndTarget(battleFoxes, points, out PlanetTile tile, out Faction target))
            {
                Log.Error("[Kurin] Raid Invitation quest could not find a valid target faction or site tile.");
                return;
            }
            SitePartDef sitePartDef = DefDatabase<SitePartDef>.GetNamed(SitePartWorker_RaidInvitation.DefName);
            SitePartParams sitePartParams = new SitePartParams
            {
                threatPoints = points,
                randomValue = Rand.Int
            };
            Site site = QuestGen_Sites.GenerateSite(new SitePartDefWithParams[1]
            {
                new SitePartDefWithParams(sitePartDef, sitePartParams)
            }, tile, target);
            site.preventGravshipLanding = true;
            if (site.parts.Count > 0)
            {
                site.parts[0].expectedEnemyCount = SitePartWorker_RaidInvitation.EstimateDefenderCount(target, tile, points, sitePartParams.randomValue);
            }
            string siteTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID("site");
            QuestUtility.AddQuestTag(ref site.questTags, siteTag);
            string mapGeneratedSignal = QuestGenUtility.QuestTagSignal(siteTag, "MapGenerated");
            quest.SpawnWorldObject(site);
            QuestUtility.AddQuestTag(ref quest.tags, QuestTag);
            slate.Set("site", site);
            if (battleFoxes != null)
            {
                slate.Set("battleFoxes", battleFoxes);
            }
            if (target != null)
            {
                slate.Set("targetFaction", target);
            }
            // 原版 AddInvolvedFaction 会 First() 找已有的 QuestPart_InvolvedFactions，
            // 找不到直接抛 InvalidOperationException；这里照原版 GetFaction 节点的写法自己建一个。
            QuestPart_InvolvedFactions involved = new QuestPart_InvolvedFactions();
            if (battleFoxes != null && !battleFoxes.Hidden)
            {
                involved.factions.Add(battleFoxes);
            }
            if (target != null && !target.Hidden)
            {
                involved.factions.Add(target);
            }
            if (involved.factions.Count > 0)
            {
                quest.AddPart(involved);
            }

            QuestPart_RaidInvitation part = new QuestPart_RaidInvitation
            {
                site = site,
                battleFoxes = battleFoxes,
                inSignalEnable = slate.Get<string>("inSignal")
            };
            quest.AddPart(part);

            // Only show a single expiry countdown, and disable it once the site map is generated so
            // lingering inside the site past day 5 cannot fail the quest and lock caravan reformation.
            QuestPart_WorldObjectTimeout timeoutPart = new QuestPart_WorldObjectTimeout
            {
                inSignalEnable = slate.Get<string>("inSignal"),
                inSignalDisable = mapGeneratedSignal,
                worldObject = site,
                delayTicks = TimeoutTicks,
                isBad = true,
                expiryInfoPart = "QuestExpiresIn".Translate(),
                expiryInfoPartTip = "QuestExpiresOn".Translate()
            };
            string outSignalExpired = QuestGen.GenerateNewSignal("RaidInvitationExpired");
            timeoutPart.outSignalsCompleted.Add(outSignalExpired);
            quest.AddPart(timeoutPart);
            quest.End(QuestEndOutcome.Fail, inSignal: outSignalExpired, sendStandardLetter: true);
        }

        private static Faction FindBattleFoxesFaction()
        {
            return Find.FactionManager.FirstFactionOfDef(Kurin_DefOf.Kurin_Faction_Hostile);
        }

        /// <summary>
        /// 原版任务根节点取点数的口径：优先用事件 / 调试注入到 slate 的 points
        /// （IncidentWorker 传的 parms.points，或 DebugActionsQuests 的采样点数），
        /// 拿不到时再退回殖民地当前威胁点数。
        /// </summary>
        private static float ComputeRaidPoints(Slate slate)
        {
            float basePoints = slate.Get<float>("points", 0f);
            if (basePoints <= 0f)
            {
                Map map = slate.Get<Map>("map");
                if (map == null)
                {
                    map = Find.AnyPlayerHomeMap;
                }
                if (map != null)
                {
                    basePoints = StorytellerUtility.DefaultThreatPointsNow(map);
                }
            }
            if (basePoints <= 0f)
            {
                return 0f;
            }
            return basePoints * ColonyPointsFactor;
        }

        private static bool TryFindTileAndTarget(Faction battleFoxes, float points, out PlanetTile tile, out Faction target)
        {
            target = null;
            for (int i = 0; i < 20; i++)
            {
                if (!TileFinder.TryFindNewSiteTile(out tile, MinSiteDistance, MaxSiteDistance, allowCaravans: false))
                {
                    continue;
                }
                if (TryFindTargetFaction(tile, battleFoxes, points, out target))
                {
                    return true;
                }
            }
            tile = PlanetTile.Invalid;
            return false;
        }

        private static bool TryFindTargetFaction(PlanetTile tile, Faction battleFoxes, float points, out Faction target)
        {
            List<Faction> candidates = new List<Faction>();
            foreach (Faction f in Find.FactionManager.AllFactionsListForReading)
            {
                if (IsValidTargetFaction(f, battleFoxes, tile, points))
                {
                    candidates.Add(f);
                }
            }
            return candidates.TryRandomElement(out target);
        }

        private static bool IsValidTargetFaction(Faction f, Faction battleFoxes, PlanetTile tile, float points)
        {
            if (f == null || f.IsPlayer || f == battleFoxes)
            {
                return false;
            }
            if (f.Hidden || f.temporary || f.defeated)
            {
                return false;
            }
            if (f.def == null || !f.def.humanlikeFaction)
            {
                return false;
            }
            if (f.def.caravanTraderKinds.NullOrEmpty())
            {
                return false;
            }
            if (f.def.pawnGroupMakers.NullOrEmpty())
            {
                return false;
            }
            if (!f.HostileTo(Faction.OfPlayer))
            {
                return false;
            }
            if (battleFoxes != null && !f.HostileTo(battleFoxes))
            {
                return false;
            }
            PawnGroupMakerParms parms = new PawnGroupMakerParms
            {
                groupKind = PawnGroupKindDefOf.Trader,
                faction = f,
                tile = tile,
                points = points
            };
            return f.def.pawnGroupMakers.Any(gm => gm.kindDef == PawnGroupKindDefOf.Trader
                && gm.CanGenerateFrom(parms)
                && !gm.traders.NullOrEmpty()
                && gm.traders.All(t => t.kind != null && t.kind.trader)
                && !gm.carriers.NullOrEmpty()
                && gm.carriers.All(c => c.kind != null && c.kind.RaceProps.packAnimal));
        }
    }
}
