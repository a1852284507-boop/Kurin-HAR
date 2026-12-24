using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;
using Verse.Grammar;

namespace Kurin
{
    /// <summary>
    /// Site part worker for the "Raid Invitation" target site, following the
    /// vanilla outpost pattern: the world map site shows the expected number
    /// of defenders, and the arrived letter mentions it as well.
    /// Defenders are spawned by GenStep_KurinRaidInvitation while the map is
    /// generated; this worker only forwards map removal so the quest can
    /// settle the spoils left behind before the map is torn down.
    /// </summary>
    public class SitePartWorker_RaidInvitation : SitePartWorker
    {
        public const string DefName = "Kurin_SitePart_RaidInvitation";

        public static int EstimateDefenderCount(Faction faction, PlanetTile tile, float points, int seed)
        {
            if (faction == null)
            {
                return 0;
            }
            PawnGroupMakerParms parms = new PawnGroupMakerParms
            {
                groupKind = PawnGroupKindDefOf.Trader,
                faction = faction,
                tile = tile,
                points = points
            };
            Rand.PushState(seed);
            try
            {
                if (!PawnGroupMakerUtility.TryGetRandomPawnGroupMaker(parms, out PawnGroupMaker groupMaker))
                {
                    return 0;
                }
                int count = 1; // the trader
                if (!groupMaker.guards.NullOrEmpty() && !groupMaker.traders.NullOrEmpty())
                {
                    if (groupMaker.traders.TryRandomElementByWeight(t => Mathf.Max(0.01f, t.selectionWeight), out PawnGenOption trader))
                    {
                        float remaining = points - (trader?.kind != null ? trader.kind.combatPower : 0f);
                        if (remaining > 0f)
                        {
                            count += PawnGroupMakerUtility.ChoosePawnGenOptionsByPoints(remaining, groupMaker.guards, parms).Count();
                        }
                    }
                }
                return count;
            }
            finally
            {
                Rand.PopState();
            }
        }

        private static int GetDefenderCount(Site site, SitePart sitePart)
        {
            if (sitePart != null && sitePart.expectedEnemyCount > 0)
            {
                return sitePart.expectedEnemyCount;
            }
            if (site == null || sitePart == null || site.Faction == null)
            {
                return 0;
            }
            return EstimateDefenderCount(site.Faction, site.Tile, sitePart.parms.threatPoints, sitePart.parms.randomValue);
        }

        private SitePart FindPart(Site site)
        {
            if (site == null)
            {
                return null;
            }
            for (int i = 0; i < site.parts.Count; i++)
            {
                if (site.parts[i].def != null && site.parts[i].def.defName == DefName)
                {
                    return site.parts[i];
                }
            }
            return null;
        }

        public override string GetPostProcessedThreatLabel(Site site, SitePart sitePart)
        {
            if (site == null || site.Faction == null || site.Faction.IsPlayer)
            {
                return null;
            }
            int count = GetDefenderCount(site, sitePart);
            return def.label.CapitalizeFirst() + ": " + "KnownSiteThreatEnemyCountAppend".Translate(count, "Enemies".Translate());
        }

        public override string GetArrivedLetterPart(Map map, out LetterDef preferredLetterDef, out LookTargets lookTargets)
        {
            string text = base.GetArrivedLetterPart(map, out preferredLetterDef, out lookTargets);
            Site site = map?.Parent as Site;
            if (site != null && !text.NullOrEmpty())
            {
                int count = GetDefenderCount(site, FindPart(site));
                if (count > 0)
                {
                    text += " " + "KnownSiteThreatEnemyCountAppend".Translate(count, "Enemies".Translate());
                }
            }
            return text;
        }

        public override void Notify_GeneratedByQuestGen(SitePart part, Slate slate, List<Rule> outExtraDescriptionRules, Dictionary<string, string> outExtraDescriptionConstants)
        {
            outExtraDescriptionRules.AddRange(GrammarUtility.RulesForDef("", part.def));
            outExtraDescriptionConstants.Add("sitePart", part.def.defName);
        }

        public override void Notify_SiteMapAboutToBeRemoved(SitePart sitePart)
        {
            base.Notify_SiteMapAboutToBeRemoved(sitePart);
            if (sitePart == null)
            {
                return;
            }
            Site site = sitePart.site;
            if (site == null)
            {
                return;
            }
            QuestPart_RaidInvitation part = QuestPart_RaidInvitation.FindForSite(site);
            if (part != null)
            {
                part.SettleOnLeave(site.Map);
            }
        }
    }
}
