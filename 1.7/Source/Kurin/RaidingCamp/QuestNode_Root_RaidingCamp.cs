using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Root node of the "Assisting Raiding Camp Build" quest.
    /// Creates a WorldObject_RaidingCamp owned by the Battle Foxes near the player's
    /// surface colony and spawns it on the world map only after the player accepts.
    /// </summary>
    public class QuestNode_Root_RaidingCamp : QuestNode
    {
        private const string QuestTag = "Kurin_RaidingCamp";
        private const int PreferredMinDistance = 5;
        private const int PreferredMaxDistance = 8;
        private const int FallbackMinDistance = 4;
        private const int FallbackMaxDistance = 14;

        protected override bool TestRunInt(Slate slate)
        {
            Faction battleFoxes = FindBattleFoxesFaction();
            if (battleFoxes == null || battleFoxes.defeated)
            {
                return false;
            }
            return TryFindCampTile(slate, out PlanetTile _);
        }

        protected override void RunInt()
        {
            Slate slate = QuestGen.slate;
            Quest quest = QuestGen.quest;
            Faction battleFoxes = FindBattleFoxesFaction();
            if (battleFoxes == null || battleFoxes.defeated)
            {
                Log.Error("[Kurin] Assisting Raiding Camp Build quest could not find an active Battle Foxes faction.");
                return;
            }
            if (!TryFindCampTile(slate, out PlanetTile tile))
            {
                Log.Error("[Kurin] Assisting Raiding Camp Build quest could not find a valid surface tile near the colony.");
                return;
            }

            WorldObject_RaidingCamp camp = (WorldObject_RaidingCamp)WorldObjectMaker.MakeWorldObject(Kurin_DefOf.Kurin_RaidingCamp);
            camp.Tile = tile;
            camp.SetFaction(battleFoxes);
            string campQuestTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID("raidingCamp");
            QuestUtility.AddQuestTag(ref camp.questTags, campQuestTag);

            string factionTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID("battleFoxes");
            QuestUtility.AddQuestTag(ref battleFoxes.questTags, factionTag);

            quest.SpawnWorldObject(camp);
            QuestUtility.AddQuestTag(ref quest.tags, QuestTag);

            Map playerMap = ResolveNearPlayerSurfaceMap(slate);
            if (playerMap != null)
            {
                slate.Set("map", playerMap);
            }

            string battleFoxesColored = battleFoxes.Name.ApplyTag(battleFoxes).Resolve();
            slate.Set("raidingCamp", camp);
            // 直接存 Faction 对象，由原版 GrammarUtility.RulesForFaction 展开 [battleFoxes_name]（带派系色且不触发 ConvertHelper XML 解析报错）。
            slate.Set("battleFoxes", battleFoxes);

            if (!battleFoxes.Hidden)
            {
                QuestPart_InvolvedFactions involved = new QuestPart_InvolvedFactions();
                involved.factions.Add(battleFoxes);
                quest.AddPart(involved);
            }

            // Finish successfully once the 3-day automatic construction finishes.
            quest.End(QuestEndOutcome.Success, inSignal: campQuestTag + ".Built", sendStandardLetter: false);

            // Fail cleanly if the camp is destroyed during construction.
            quest.End(QuestEndOutcome.Fail, inSignal: campQuestTag + ".Destroyed", sendStandardLetter: true);

            // If Battle Foxes become hostile while offered (NotYetAccepted), cancel silently without spawning.
            string hostileSignal = factionTag + ".BecameHostileToPlayer";
            quest.End(QuestEndOutcome.Fail, inSignal: hostileSignal, sendStandardLetter: false, signalListenMode: QuestPart.SignalListenMode.NotYetAcceptedOnly);

            // If Battle Foxes become hostile during construction, send the cancel letter BEFORE destroying the camp
            // (because camp.Destroy() synchronously emits campQuestTag.Destroyed and ends the quest above).
            QuestPart_Letter hostileLetter = new QuestPart_Letter
            {
                inSignal = hostileSignal,
                letter = LetterMaker.MakeLetter(
                    "Kurin_RaidingCamp_HostileCancelLabel".Translate(),
                    "Kurin_RaidingCamp_HostileCancelText".Translate(battleFoxesColored),
                    LetterDefOf.NegativeEvent,
                    LookTargets.Invalid,
                    battleFoxes,
                    quest)
            };
            quest.AddPart(hostileLetter);

            QuestPart_DestroyWorldObject destroyPart = new QuestPart_DestroyWorldObject
            {
                inSignal = hostileSignal,
                worldObject = camp
            };
            quest.AddPart(destroyPart);

            quest.End(QuestEndOutcome.Fail, inSignal: hostileSignal, sendStandardLetter: false);
        }

        internal static Faction FindBattleFoxesFaction()
        {
            return Find.FactionManager.FirstFactionOfDef(Kurin_DefOf.Kurin_Faction_Hostile);
        }

        internal static bool TryFindCampTile(Slate slate, out PlanetTile tile)
        {
            PlanetTile nearTile = ResolveNearPlayerSurfaceTile(slate);
            RaidingCampConfig cfg = RaidingCampConfig.Get(Kurin_DefOf.Kurin_RaidingCamp);
            int maxAllowed = cfg != null ? Mathf.Max(FallbackMinDistance, Mathf.FloorToInt(cfg.maxDistanceFromColony)) : FallbackMaxDistance;
            int prefMax = Mathf.Min(PreferredMaxDistance, maxAllowed);
            int fallbackMax = Mathf.Min(FallbackMaxDistance, maxAllowed);
            if (TileFinder.TryFindNewSiteTile(out tile, nearTile, Mathf.Min(PreferredMinDistance, prefMax), prefMax,
                allowCaravans: false, selectLandmarkChance: 0f, tileFinderMode: TileFinderMode.Near, canBeSpace: false))
            {
                return true;
            }
            return TileFinder.TryFindNewSiteTile(out tile, nearTile, Mathf.Min(FallbackMinDistance, fallbackMax), fallbackMax,
                allowCaravans: false, selectLandmarkChance: 0f, tileFinderMode: TileFinderMode.Near, canBeSpace: false);
        }

        internal static Map ResolveNearPlayerSurfaceMap(Slate slate)
        {
            Map map = slate.Get<Map>("map") ?? Find.AnyPlayerHomeMap;
            if (map != null && map.Tile.Valid && map.Tile.LayerDef != null && !map.Tile.LayerDef.isSpace)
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

        private static PlanetTile ResolveNearPlayerSurfaceTile(Slate slate)
        {
            Map map = ResolveNearPlayerSurfaceMap(slate);
            if (map != null && map.Tile.Valid && map.Tile.LayerDef != null && !map.Tile.LayerDef.isSpace)
            {
                return map.Tile;
            }
            return PlanetTile.Invalid;
        }
    }
}
