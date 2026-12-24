using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;

namespace Kurin
{
    public enum RaidingCampStage
    {
        Constructing = 0,
        Active = 1,
        Relocating = 2
    }

    /// <summary>
    /// Special world object representing the Battle Foxes' raiding outpost near the player's colony.
    /// Uses vanilla Camp campfire textures tinted by the owning faction's color.
    /// Handles 3-day auto construction (level 1), periodic trader-pool tribute delivery via unroofed
    /// drop pods, out-of-range relocation preserving level/upgrades, facility upgrade quests
    /// (levels 1->2->3), caravan/pod trading, and comms console support hooks.
    /// </summary>
    [StaticConstructorOnStartup]
    public class WorldObject_RaidingCamp : WorldObject, ITrader, IThingHolder, IThingHolderTickable
    {
        private const int CheckIntervalTicks = 2500; // 1 in-game hour
        private const string RelocateQuestTag = "Kurin_RaidingCampRelocate";

        private static readonly Texture2D TradeCommandTex = ContentFinder<Texture2D>.Get("UI/Commands/Trade");
        private static readonly Texture2D FulfillCommandTex = ContentFinder<Texture2D>.Get("UI/Commands/FulfillTradeRequest");

        private Material cachedMat;
        private Color cachedColor;

        private bool initialized;
        private RaidingCampStage stage = RaidingCampStage.Constructing;
        private int level;
        private int stageCompleteTick = -1;
        private int nextTributeTick = -1;
        private int outOfRangeSinceTick = -1;
        private int relocateQuestTriggerTick = -1;

        // Upgrade & comms state
        private HashSet<string> completedUpgrades = new HashSet<string>();
        private RaidingCampUpgradeDef activeUpgradeDef;
        private int nextUpgradeOfferTick = -1;
        private int nextMortarSupportTick = -1;

        // Trader state (mirrors Settlement_TraderTracker)
        private ThingOwner<Thing> traderStock;
        private int lastStockGenerationTick = -1;
        private List<Pawn> tmpSavedStockPawns = new List<Pawn>();

        private int nextCheckTick = -1;

        // Non-serialized cache for GetCaravanGizmos PlanConsumption
        private int cachedGizmoTick = -1;
        private Caravan cachedGizmoCaravan;
        private RaidingCampUpgradeDef cachedGizmoUpgrade;
        private bool cachedGizmoCanFulfill;
        private string cachedGizmoFailReason;

        public bool ShouldTickContents => false;

        public RaidingCampStage Stage => stage;
        public int Level => level;
        public RaidingCampConfig Config => RaidingCampConfig.Get(def);
        public RaidingCampUpgradeDef ActiveUpgradeDef => activeUpgradeDef;
        public int NextMortarSupportTick => nextMortarSupportTick;

        public bool Visitable =>
            stage == RaidingCampStage.Active
            && Faction != null
            && !Faction.defeated
            && !Faction.HostileTo(Faction.OfPlayer);

        public override Material Material
        {
            get
            {
                Color color = Faction != null ? Faction.Color : Color.white;
                if (cachedMat == null || cachedColor != color)
                {
                    cachedColor = color;
                    cachedMat = MaterialPool.MatFrom(def.texture, ShaderDatabase.WorldOverlayTransparentLit, color, 3550);
                }
                return cachedMat;
            }
        }

        // ---- Upgrade query helpers ----

        public bool HasUpgrade(string defName)
        {
            return !defName.NullOrEmpty() && completedUpgrades != null && completedUpgrades.Contains(defName);
        }

        public bool HasUpgrade(RaidingCampUpgradeDef upgradeDef)
        {
            return upgradeDef != null && HasUpgrade(upgradeDef.defName);
        }

        public IEnumerable<RaidingCampUpgradeDef> CompletedUpgradeDefs
        {
            get
            {
                if (completedUpgrades == null || completedUpgrades.Count == 0)
                {
                    yield break;
                }
                List<RaidingCampUpgradeDef> all = DefDatabase<RaidingCampUpgradeDef>.AllDefsListForReading;
                for (int i = 0; i < all.Count; i++)
                {
                    if (completedUpgrades.Contains(all[i].defName))
                    {
                        yield return all[i];
                    }
                }
            }
        }

        public float TributeValueUpgradeMultiplier
        {
            get
            {
                float bonus = 0f;
                foreach (RaidingCampUpgradeDef u in CompletedUpgradeDefs)
                {
                    bonus += u.tributeValueBonus;
                }
                return Mathf.Max(0f, 1f + bonus);
            }
        }

        public float TributeIntervalMultiplier
        {
            get
            {
                float reduction = 0f;
                foreach (RaidingCampUpgradeDef u in CompletedUpgradeDefs)
                {
                    reduction += u.tributeIntervalReduction;
                }
                return Mathf.Clamp(1f - reduction, Mathf.Max(0.1f, Config.minTributeIntervalFactor), 1f);
            }
        }

        public float EffectiveTributeIntervalDays => Config.tributeIntervalDays * TributeIntervalMultiplier;

        public float TraderStockMultiplier
        {
            get
            {
                float bonus = 0f;
                foreach (RaidingCampUpgradeDef u in CompletedUpgradeDefs)
                {
                    bonus += u.traderStockBonus;
                }
                return Mathf.Max(1f, 1f + bonus);
            }
        }

        public float ExoticTraderWeightMultiplier
        {
            get
            {
                float bonus = 0f;
                foreach (RaidingCampUpgradeDef u in CompletedUpgradeDefs)
                {
                    bonus += u.exoticTraderWeightBonus;
                }
                return Mathf.Max(1f, 1f + bonus);
            }
        }

        public float DefensePersonnelMultiplier
        {
            get
            {
                float bonus = 0f;
                foreach (RaidingCampUpgradeDef u in CompletedUpgradeDefs)
                {
                    bonus += u.defensePersonnelBonus;
                }
                return Mathf.Max(1f, 1f + bonus);
            }
        }

        public float DefenseWeaponBonus
        {
            get
            {
                float bonus = 0f;
                foreach (RaidingCampUpgradeDef u in CompletedUpgradeDefs)
                {
                    bonus += u.defenseWeaponBonus;
                }
                return Mathf.Max(0f, bonus);
            }
        }

        public bool HasMiniTurrets => CompletedUpgradeDefs.Any(u => u.unlockMiniTurrets);
        public bool HasSandbags => CompletedUpgradeDefs.Any(u => u.unlockSandbags);
        public bool HasMortar => CompletedUpgradeDefs.Any(u => u.unlockMortar);
        public bool HasMortarSupport => CompletedUpgradeDefs.Any(u => u.unlockMortarSupport);
        public bool HasCommsMercenary => CompletedUpgradeDefs.Any(u => u.unlockCommsMercenary);

        public static WorldObject_RaidingCamp FindActiveCampFor(Faction faction, Map map)
        {
            if (faction == null || map == null || Find.WorldObjects == null)
            {
                return null;
            }
            List<WorldObject> all = Find.WorldObjects.AllWorldObjects;
            if (!map.Tile.Valid || map.Tile.LayerDef == null || map.Tile.LayerDef.isSpace)
            {
                return null;
            }
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is WorldObject_RaidingCamp camp
                    && camp.Faction == faction
                    && camp.Visitable
                    && camp.Tile.Valid
                    && camp.Tile.Layer == map.Tile.Layer
                    && Find.WorldGrid.ApproxDistanceInTiles(camp.Tile, map.Tile) <= camp.Config.maxDistanceFromColony)
                {
                    return camp;
                }
            }
            return null;
        }

        public bool IsUpgradeEligible(RaidingCampUpgradeDef def)
        {
            return def != null && def.requiredLevel == level && !HasUpgrade(def);
        }

        public bool TryPickRandomEligibleUpgrade(out RaidingCampUpgradeDef upgrade)
        {
            List<RaidingCampUpgradeDef> eligible = new List<RaidingCampUpgradeDef>();
            List<RaidingCampUpgradeDef> all = DefDatabase<RaidingCampUpgradeDef>.AllDefsListForReading;
            for (int i = 0; i < all.Count; i++)
            {
                if (IsUpgradeEligible(all[i]))
                {
                    eligible.Add(all[i]);
                }
            }
            return eligible.TryRandomElement(out upgrade);
        }

        private bool TryGetFirstEligibleUpgrade(out RaidingCampUpgradeDef upgrade)
        {
            List<RaidingCampUpgradeDef> all = DefDatabase<RaidingCampUpgradeDef>.AllDefsListForReading;
            for (int i = 0; i < all.Count; i++)
            {
                if (IsUpgradeEligible(all[i]))
                {
                    upgrade = all[i];
                    return true;
                }
            }
            upgrade = null;
            return false;
        }

        private void InvalidateGizmoCache()
        {
            cachedGizmoTick = -1;
            cachedGizmoCaravan = null;
            cachedGizmoUpgrade = null;
            cachedGizmoCanFulfill = false;
            cachedGizmoFailReason = null;
        }

        public void ActivateUpgradeRequest(RaidingCampUpgradeDef upgrade)
        {
            if (upgrade != null && !HasUpgrade(upgrade))
            {
                activeUpgradeDef = upgrade;
                InvalidateGizmoCache();
            }
        }

        public void ClearUpgradeRequest(RaidingCampUpgradeDef upgrade)
        {
            if (upgrade == null || activeUpgradeDef == upgrade)
            {
                activeUpgradeDef = null;
                InvalidateGizmoCache();
            }
        }

        public void Notify_MortarSupportUsed()
        {
            int cooldownTicks = Mathf.Max(1, Mathf.RoundToInt(Config.mortarSupportCooldownDays * GenDate.TicksPerDay));
            nextMortarSupportTick = Find.TickManager.TicksGame + cooldownTicks;
        }

        // ---- IThingHolder & ITrader ----

        public void GetChildHolders(List<IThingHolder> outChildren)
        {
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, GetDirectlyHeldThings());
        }

        public ThingOwner GetDirectlyHeldThings()
        {
            return traderStock;
        }

        public TraderKindDef TraderKind
        {
            get
            {
                List<TraderKindDef> baseKinds = Faction?.def?.baseTraderKinds;
                if (baseKinds.NullOrEmpty())
                {
                    return null;
                }
                int index = Mathf.Abs(ID) % baseKinds.Count;
                return baseKinds[index];
            }
        }

        public IEnumerable<Thing> Goods
        {
            get
            {
                if (traderStock == null || traderStock.InnerListForReading.Empty())
                {
                    RegenerateTraderStock();
                }
                return traderStock.InnerListForReading;
            }
        }

        public int RandomPriceFactorSeed => Gen.HashCombineInt(ID, 1933327354);

        public string TraderName => Faction == null
            ? LabelCap
            : "SettlementTrader".Translate(LabelCap, Faction.Name).Resolve();

        public bool CanTradeNow
        {
            get
            {
                if (!Visitable || TraderKind == null)
                {
                    return false;
                }
                if (traderStock != null && !traderStock.InnerListForReading.Empty())
                {
                    return traderStock.InnerListForReading.Any(x => TraderKind.WillTrade(x.def));
                }
                return true;
            }
        }

        public float TradePriceImprovementOffsetForPlayer => 0.02f;

        public TradeCurrency TradeCurrency => TradeCurrency.Silver;

        public IEnumerable<Thing> ColonyThingsWillingToBuy(Pawn playerNegotiator)
        {
            Caravan caravan = playerNegotiator.GetCaravan();
            foreach (Thing item in CaravanInventoryUtility.AllInventoryItems(caravan))
            {
                yield return item;
            }
            List<Pawn> pawns = caravan.PawnsListForReading;
            for (int i = 0; i < pawns.Count; i++)
            {
                if (!caravan.IsOwner(pawns[i]))
                {
                    yield return pawns[i];
                }
            }
        }

        public void GiveSoldThingToTrader(Thing toGive, int countToGive, Pawn playerNegotiator)
        {
            if (traderStock == null)
            {
                RegenerateTraderStock();
            }
            Caravan caravan = playerNegotiator.GetCaravan();
            Thing thing = toGive.SplitOff(countToGive);
            thing.PreTraded(TradeAction.PlayerSells, playerNegotiator, this);
            if (toGive is Pawn pawn)
            {
                CaravanInventoryUtility.MoveAllInventoryToSomeoneElse(pawn, caravan.PawnsListForReading);
                if (!pawn.RaceProps.Humanlike && !traderStock.TryAdd(pawn, canMergeWithExistingStacks: false))
                {
                    pawn.Destroy();
                }
            }
            else if (!traderStock.TryAdd(thing, canMergeWithExistingStacks: false))
            {
                thing.Destroy();
            }
        }

        public void GiveSoldThingToPlayer(Thing toGive, int countToGive, Pawn playerNegotiator)
        {
            Caravan caravan = playerNegotiator.GetCaravan();
            Thing thing = toGive.SplitOff(countToGive);
            thing.PreTraded(TradeAction.PlayerBuys, playerNegotiator, this);
            if (thing is Pawn p)
            {
                caravan.AddPawn(p, addCarriedPawnToWorldPawnsIfAny: true);
                return;
            }
            Pawn pawn = CaravanInventoryUtility.FindPawnToMoveInventoryTo(thing, caravan.PawnsListForReading, null);
            if (pawn == null)
            {
                Log.Error("[Kurin][RaidingCamp] Could not find any pawn to give sold thing to.");
                thing.Destroy();
            }
            else if (!pawn.inventory.innerContainer.TryAdd(thing))
            {
                Log.Error("[Kurin][RaidingCamp] Could not add sold thing to inventory.");
                thing.Destroy();
            }
        }

        private void RegenerateTraderStock()
        {
            TryDestroyTraderStock();
            traderStock = new ThingOwner<Thing>(this)
            {
                dontTickContents = true
            };
            if (Faction != null && !Faction.IsPlayer && TraderKind != null)
            {
                ThingSetMakerParams parms = new ThingSetMakerParams
                {
                    traderDef = TraderKind,
                    tile = Tile,
                    makingFaction = Faction
                };
                List<Thing> generated = ThingSetMakerDefOf.TraderStock.root.Generate(parms);
                float stockMult = TraderStockMultiplier;
                if (stockMult > 1.001f)
                {
                    float bonusChance = stockMult - 1f;
                    List<Thing> extras = new List<Thing>();
                    for (int i = 0; i < generated.Count; i++)
                    {
                        Thing t = generated[i];
                        if (t == null || t is Pawn || t is MinifiedThing || t is IThingHolder)
                        {
                            continue;
                        }
                        if (t.def.stackLimit > 1)
                        {
                            int extraCount = Mathf.RoundToInt(t.stackCount * bonusChance);
                            while (extraCount > 0)
                            {
                                int add = Mathf.Min(t.def.stackLimit, extraCount);
                                if (t.stackCount + add <= t.def.stackLimit)
                                {
                                    t.stackCount += add;
                                }
                                else
                                {
                                    Thing copy = ThingMaker.MakeThing(t.def, t.Stuff);
                                    copy.stackCount = add;
                                    copy.PostGeneratedForTrader(TraderKind, Tile, Faction);
                                    extras.Add(copy);
                                }
                                extraCount -= add;
                            }
                        }
                    }

                    // Safely add extra non-stackable items via a secondary StockGenerator pass
                    // rather than cloning raw defs (avoids empty MinifiedThings / IThingHolders).
                    if (TraderKind.stockGenerators != null)
                    {
                        for (int i = 0; i < TraderKind.stockGenerators.Count; i++)
                        {
                            StockGenerator gen = TraderKind.stockGenerators[i];
                            if (gen == null || gen is StockGenerator_Slaves || gen is StockGenerator_Animals)
                            {
                                continue;
                            }
                            foreach (Thing candidate in gen.GenerateThings(Tile, Faction))
                            {
                                if (candidate == null)
                                {
                                    continue;
                                }
                                if (!(candidate is Pawn) && candidate.def != null && candidate.def.stackLimit == 1 && Rand.Chance(bonusChance))
                                {
                                    candidate.PostGeneratedForTrader(TraderKind, Tile, Faction);
                                    extras.Add(candidate);
                                }
                                else
                                {
                                    candidate.Destroy(DestroyMode.Vanish);
                                }
                            }
                        }
                    }
                    generated.AddRange(extras);
                }
                traderStock.TryAddRangeOrTransfer(generated);
            }
            for (int i = 0; i < traderStock.Count; i++)
            {
                if (traderStock[i] is Pawn p && !p.IsWorldPawn())
                {
                    Find.WorldPawns.PassToWorld(p, PawnDiscardDecideMode.KeepForever);
                }
            }
            lastStockGenerationTick = Find.TickManager.TicksGame;
        }

        private void TryDestroyTraderStock()
        {
            if (traderStock == null)
            {
                return;
            }
            for (int i = traderStock.Count - 1; i >= 0; i--)
            {
                Thing t = traderStock[i];
                if (t is Pawn p)
                {
                    if (!p.Destroyed)
                    {
                        if (Find.WorldPawns != null && Find.WorldPawns.Contains(p))
                        {
                            Find.WorldPawns.RemovePawn(p);
                        }
                        p.Destroy();
                    }
                }
                else
                {
                    t.Destroy();
                }
            }
            traderStock.Clear();
            traderStock = null;
        }

        // ---- Lifecycle ----

        public override void PostAdd()
        {
            base.PostAdd();
            if (!initialized)
            {
                initialized = true;
                stage = RaidingCampStage.Constructing;
                level = 0;
                stageCompleteTick = Find.TickManager.TicksGame + Mathf.Max(1, Mathf.RoundToInt(Config.buildDays * GenDate.TicksPerDay));
            }
        }

        public override void PostRemove()
        {
            base.PostRemove();
            TryDestroyTraderStock();
        }

        protected override void TickInterval(int delta)
        {
            base.TickInterval(delta);
            int now = Find.TickManager.TicksGame;
            if (now < nextCheckTick)
            {
                return;
            }
            nextCheckTick = now + CheckIntervalTicks;

            if (traderStock != null)
            {
                if (lastStockGenerationTick >= 0
                    && now - lastStockGenerationTick > Mathf.Max(1, Config.campTraderRestockDays) * GenDate.TicksPerDay)
                {
                    TryDestroyTraderStock();
                }
                else
                {
                    for (int i = traderStock.Count - 1; i >= 0; i--)
                    {
                        if (traderStock[i] is Pawn p && (p.Destroyed || !p.IsWorldPawn()))
                        {
                            traderStock.Remove(p);
                        }
                    }
                }
            }

            if (stage == RaidingCampStage.Constructing)
            {
                if (Faction == null || Faction.defeated || Faction.HostileTo(Faction.OfPlayer))
                {
                    return;
                }
                if (stageCompleteTick >= 0 && now >= stageCompleteTick)
                {
                    CompleteConstruction(now);
                }
                return;
            }

            if (stage == RaidingCampStage.Relocating)
            {
                if (Faction == null || Faction.defeated || Faction.HostileTo(Faction.OfPlayer))
                {
                    return;
                }
                if (stageCompleteTick >= 0 && now >= stageCompleteTick)
                {
                    CompleteRelocation(now);
                }
                return;
            }

            if (stage == RaidingCampStage.Active)
            {
                if (Faction == null || Faction.defeated || Faction.HostileTo(Faction.OfPlayer))
                {
                    return;
                }

                if (!TryFindNearestPlayerSurfaceHomeMap(out Map nearestMap, out float dist))
                {
                    // Player has no surface home map (e.g. currently only in orbit); do not prompt relocation.
                    outOfRangeSinceTick = -1;
                    relocateQuestTriggerTick = -1;
                    return;
                }

                RaidingCampConfig cfg = Config;
                if (dist <= cfg.maxDistanceFromColony)
                {
                    outOfRangeSinceTick = -1;
                    relocateQuestTriggerTick = -1;

                    int intervalTicks = Mathf.Max(1, Mathf.RoundToInt(EffectiveTributeIntervalDays * GenDate.TicksPerDay));
                    if (nextTributeTick <= 0)
                    {
                        nextTributeTick = now + intervalTicks;
                    }
                    else if (now >= nextTributeTick)
                    {
                        RaidingCampTributeUtility.TryDeliverTribute(this, nearestMap);
                        nextTributeTick = now + intervalTicks;
                    }

                    // Upgrade quest scheduling (at most 1 facility quest at a time)
                    if (activeUpgradeDef == null && !HasActiveOrPendingUpgradeQuest() && TryGetFirstEligibleUpgrade(out _))
                    {
                        if (nextUpgradeOfferTick < 0)
                        {
                            nextUpgradeOfferTick = now + RollUpgradeOfferDelayTicks(cfg);
                        }
                        else if (now >= nextUpgradeOfferTick)
                        {
                            TryOfferUpgradeQuest();
                            nextUpgradeOfferTick = now + RollUpgradeOfferDelayTicks(cfg);
                        }
                    }
                }
                else
                {
                    if (HasActiveOrPendingRelocateQuest())
                    {
                        return;
                    }
                    if (outOfRangeSinceTick < 0)
                    {
                        outOfRangeSinceTick = now;
                        int minTicks = Mathf.Max(CheckIntervalTicks, Mathf.RoundToInt(cfg.relocatePromptDelayDays.min * GenDate.TicksPerDay));
                        int maxTicks = Mathf.Max(minTicks, Mathf.RoundToInt(cfg.relocatePromptDelayDays.max * GenDate.TicksPerDay));
                        relocateQuestTriggerTick = now + Rand.RangeInclusive(minTicks, maxTicks);
                    }
                    else if (now >= relocateQuestTriggerTick)
                    {
                        TryOfferRelocationQuest(nearestMap);
                        relocateQuestTriggerTick = now + Mathf.Max(GenDate.TicksPerDay, Mathf.RoundToInt(cfg.relocateReofferCooldownDays * GenDate.TicksPerDay));
                    }
                }
            }
        }

        private int RollUpgradeOfferDelayTicks(RaidingCampConfig cfg)
        {
            int minTicks = Mathf.Max(CheckIntervalTicks, Mathf.RoundToInt(cfg.upgradeOfferIntervalDays.min * GenDate.TicksPerDay));
            int maxTicks = Mathf.Max(minTicks, Mathf.RoundToInt(cfg.upgradeOfferIntervalDays.max * GenDate.TicksPerDay));
            return Rand.RangeInclusive(minTicks, maxTicks);
        }

        private void CompleteConstruction(int now)
        {
            stage = RaidingCampStage.Active;
            level = Mathf.Max(1, level);
            stageCompleteTick = -1;
            int intervalTicks = Mathf.Max(1, Mathf.RoundToInt(EffectiveTributeIntervalDays * GenDate.TicksPerDay));
            nextTributeTick = now + intervalTicks;
            nextUpgradeOfferTick = now + RollUpgradeOfferDelayTicks(Config);

            string factionName = ColoredFactionName(Faction);
            TaggedString label = "Kurin_RaidingCamp_BuiltLabel".Translate();
            TaggedString text = "Kurin_RaidingCamp_BuiltText".Translate(factionName, level, EffectiveTributeIntervalDays.ToString("0.#"));
            Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.PositiveEvent, this);
            QuestUtility.SendQuestTargetSignals(questTags, "Built", this.Named("SUBJECT"));
        }

        public void StartRelocation(PlanetTile newTile)
        {
            PlanetTile targetTile = newTile;
            if (!targetTile.Valid || Find.WorldObjects.AnyWorldObjectAt(targetTile))
            {
                PlanetTile searchRoot = targetTile.Valid ? targetTile : Tile;
                if (TileFinder.TryFindPassableTileWithTraversalDistance(searchRoot, 1, 50, out PlanetTile fallbackTile,
                    x => !Find.WorldObjects.AnyWorldObjectAt(x), false, TileFinderMode.Near, false, false))
                {
                    targetTile = fallbackTile;
                }
            }
            if (targetTile.Valid && targetTile.Layer == Tile.Layer && !Find.WorldObjects.AnyWorldObjectAt(targetTile))
            {
                Tile = targetTile;
            }

            stage = RaidingCampStage.Relocating;
            // Level and completed upgrades are intentionally preserved during relocation.
            stageCompleteTick = Find.TickManager.TicksGame + Mathf.Max(1, Mathf.RoundToInt(Config.relocateDays * GenDate.TicksPerDay));
            outOfRangeSinceTick = -1;
            relocateQuestTriggerTick = -1;

            string factionName = ColoredFactionName(Faction);
            TaggedString label = "Kurin_RaidingCamp_RelocateStartedLabel".Translate();
            TaggedString text = "Kurin_RaidingCamp_RelocateStartedText".Translate(factionName, level, Config.relocateDays.ToString("0.#"));
            Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.NeutralEvent, this);
        }

        private void CompleteRelocation(int now)
        {
            stage = RaidingCampStage.Active;
            stageCompleteTick = -1;
            int intervalTicks = Mathf.Max(1, Mathf.RoundToInt(EffectiveTributeIntervalDays * GenDate.TicksPerDay));
            nextTributeTick = now + intervalTicks;

            string factionName = ColoredFactionName(Faction);
            TaggedString label = "Kurin_RaidingCamp_RelocateDoneLabel".Translate();
            TaggedString text = "Kurin_RaidingCamp_RelocateDoneText".Translate(factionName, level, EffectiveTributeIntervalDays.ToString("0.#"));
            Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.PositiveEvent, this);
            QuestUtility.SendQuestTargetSignals(questTags, "Relocated", this.Named("SUBJECT"));
        }

        public void CompleteUpgrade(RaidingCampUpgradeDef upgrade, Caravan caravan = null)
        {
            if (upgrade == null || HasUpgrade(upgrade))
            {
                return;
            }
            if (activeUpgradeDef != null && activeUpgradeDef != upgrade)
            {
                return;
            }
            if (completedUpgrades == null)
            {
                completedUpgrades = new HashSet<string>();
            }
            completedUpgrades.Add(upgrade.defName);
            if (activeUpgradeDef == upgrade)
            {
                activeUpgradeDef = null;
            }
            InvalidateGizmoCache();
            nextUpgradeOfferTick = Find.TickManager.TicksGame + RollUpgradeOfferDelayTicks(Config);

            if (upgrade.traderStockBonus > 0f)
            {
                TryDestroyTraderStock();
                lastStockGenerationTick = -1;
            }
            if (upgrade.tributeIntervalReduction > 0f && nextTributeTick > 0)
            {
                int now = Find.TickManager.TicksGame;
                int newIntervalTicks = Mathf.Max(1, Mathf.RoundToInt(EffectiveTributeIntervalDays * GenDate.TicksPerDay));
                if (nextTributeTick - now > newIntervalTicks)
                {
                    nextTributeTick = now + newIntervalTicks;
                }
            }

            // Check automatic level promotion when all upgrades for current level are complete.
            bool leveledUp = false;
            int prevLevel = level;
            List<RaidingCampUpgradeDef> currentTierDefs = DefDatabase<RaidingCampUpgradeDef>.AllDefsListForReading
                .Where(d => d.requiredLevel == level)
                .ToList();
            if (currentTierDefs.Count > 0 && currentTierDefs.All(d => completedUpgrades.Contains(d.defName)))
            {
                level++;
                leveledUp = true;
            }

            string factionName = ColoredFactionName(Faction);
            if (leveledUp)
            {
                Find.LetterStack.ReceiveLetter(
                    "Kurin_RaidingCamp_LevelUpLabel".Translate(level),
                    "Kurin_RaidingCamp_LevelUpText".Translate(factionName, upgrade.label, upgrade.effectDescription, prevLevel, level),
                    LetterDefOf.PositiveEvent,
                    this);
            }
            else
            {
                Find.LetterStack.ReceiveLetter(
                    "Kurin_RaidingCamp_UpgradeDoneLabel".Translate(upgrade.label),
                    "Kurin_RaidingCamp_UpgradeDoneText".Translate(factionName, upgrade.label, upgrade.effectDescription),
                    LetterDefOf.PositiveEvent,
                    this);
            }

            if (caravan != null)
            {
                QuestUtility.SendQuestTargetSignals(questTags, "UpgradeFulfilled_" + upgrade.defName, this.Named("SUBJECT"), caravan.Named("CARAVAN"));
            }
            else
            {
                QuestUtility.SendQuestTargetSignals(questTags, "UpgradeFulfilled_" + upgrade.defName, this.Named("SUBJECT"));
            }
        }

        private bool TryFindNearestPlayerSurfaceHomeMap(out Map nearestMap, out float nearestDist)
        {
            nearestMap = null;
            nearestDist = float.MaxValue;
            if (!Tile.Valid)
            {
                return false;
            }
            List<Map> maps = Find.Maps;
            for (int i = 0; i < maps.Count; i++)
            {
                Map m = maps[i];
                if (m == null || !m.IsPlayerHome || !m.Tile.Valid || m.Tile.LayerDef == null || m.Tile.LayerDef.isSpace || m.Tile.Layer != Tile.Layer)
                {
                    continue;
                }
                float d = Find.WorldGrid.ApproxDistanceInTiles(Tile, m.Tile);
                if (d < nearestDist)
                {
                    nearestDist = d;
                    nearestMap = m;
                }
            }
            return nearestMap != null;
        }

        private static bool HasActiveOrPendingRelocateQuest()
        {
            return HasActiveOrPendingQuestWithTag(RelocateQuestTag);
        }

        private static bool HasActiveOrPendingUpgradeQuest()
        {
            return HasActiveOrPendingQuestWithTag(QuestNode_Root_RaidingCampUpgrade.QuestTag);
        }

        private static bool HasActiveOrPendingQuestWithTag(string tag)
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
                    && q.tags != null && q.tags.Contains(tag))
                {
                    return true;
                }
            }
            return false;
        }

        private void TryOfferRelocationQuest(Map targetMap)
        {
            QuestScriptDef questDef = Kurin_DefOf.Kurin_Quest_RaidingCampRelocate;
            if (questDef == null)
            {
                return;
            }
            Slate slate = new Slate();
            slate.Set("raidingCamp", this);
            slate.Set("map", targetMap);
            if (!questDef.CanRun(slate, targetMap))
            {
                return;
            }
            Quest quest = QuestUtility.GenerateQuestAndMakeAvailable(questDef, slate);
            if (quest != null && quest.root.sendAvailableLetter)
            {
                QuestUtility.SendLetterQuestAvailable(quest);
            }
        }

        private bool TryOfferUpgradeQuest()
        {
            QuestScriptDef questDef = Kurin_DefOf.Kurin_Quest_RaidingCampUpgrade;
            if (questDef == null || activeUpgradeDef != null || HasActiveOrPendingUpgradeQuest())
            {
                return false;
            }
            if (!TryPickRandomEligibleUpgrade(out RaidingCampUpgradeDef upgrade))
            {
                return false;
            }
            Slate slate = new Slate();
            slate.Set("raidingCamp", this);
            slate.Set("upgradeDef", upgrade);
            if (!questDef.CanRun(slate, Find.World))
            {
                return false;
            }
            Quest quest = QuestUtility.GenerateQuestAndMakeAvailable(questDef, slate);
            if (quest != null && quest.root.sendAvailableLetter)
            {
                QuestUtility.SendLetterQuestAvailable(quest);
            }
            return quest != null;
        }

        private static string ColoredFactionName(Faction faction)
        {
            return faction == null ? string.Empty : faction.Name.ApplyTag(faction).Resolve();
        }

        // ---- Caravan / Transporter / Shuttle hooks ----

        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Caravan caravan)
        {
            foreach (FloatMenuOption opt in base.GetFloatMenuOptions(caravan))
            {
                yield return opt;
            }
            if (caravan.Tile != Tile || caravan.pather.Moving)
            {
                foreach (FloatMenuOption opt in CaravanArrivalAction_VisitRaidingCamp.GetFloatMenuOptions(caravan, this))
                {
                    yield return opt;
                }
            }
        }

        public override IEnumerable<FloatMenuOption> GetTransportersFloatMenuOptions(IEnumerable<IThingHolder> pods, Action<PlanetTile, TransportersArrivalAction> launchAction)
        {
            foreach (FloatMenuOption opt in base.GetTransportersFloatMenuOptions(pods, launchAction))
            {
                yield return opt;
            }
            foreach (FloatMenuOption opt in TransportersArrivalAction_VisitRaidingCamp.GetFloatMenuOptions(launchAction, pods, this, isShuttle: false))
            {
                yield return opt;
            }
        }

        public override IEnumerable<FloatMenuOption> GetShuttleFloatMenuOptions(IEnumerable<IThingHolder> pods, Action<PlanetTile, TransportersArrivalAction> launchAction)
        {
            foreach (FloatMenuOption opt in base.GetShuttleFloatMenuOptions(pods, launchAction))
            {
                yield return opt;
            }
            foreach (FloatMenuOption opt in TransportersArrivalAction_VisitRaidingCamp.GetFloatMenuOptions(launchAction, pods, this, isShuttle: true))
            {
                yield return opt;
            }
        }

        public override IEnumerable<Gizmo> GetCaravanGizmos(Caravan caravan)
        {
            foreach (Gizmo gizmo in base.GetCaravanGizmos(caravan))
            {
                yield return gizmo;
            }
            if (caravan == null || caravan.pather.Moving || caravan.Tile != Tile || !Visitable)
            {
                yield break;
            }

            // Camp trading command
            if (CanTradeNow)
            {
                Pawn bestNegotiator = BestCaravanPawnUtility.FindBestNegotiator(caravan, Faction, TraderKind);
                Command_Action tradeCmd = new Command_Action
                {
                    defaultLabel = "CommandTrade".Translate(),
                    defaultDesc = "CommandTradeDesc".Translate(),
                    icon = TradeCommandTex,
                    action = () =>
                    {
                        if (CanTradeNow && bestNegotiator != null)
                        {
                            Find.WindowStack.Add(new Dialog_Trade(bestNegotiator, this));
                        }
                    }
                };
                if (bestNegotiator == null)
                {
                    tradeCmd.Disable("CommandTradeFailNoNegotiator".Translate());
                }
                else if (bestNegotiator.skills.GetSkill(SkillDefOf.Social).TotallyDisabled)
                {
                    tradeCmd.Disable("CommandTradeFailSocialDisabled".Translate());
                }
                yield return tradeCmd;
            }

            // Upgrade material delivery command
            if (activeUpgradeDef != null)
            {
                RaidingCampUpgradeDef upgrade = activeUpgradeDef;
                int now = Find.TickManager.TicksGame;
                if (cachedGizmoCaravan != caravan || cachedGizmoUpgrade != upgrade || cachedGizmoTick < 0 || now - cachedGizmoTick >= 30)
                {
                    List<Pair<Thing, int>> plan = upgrade.PlanConsumption(caravan, out string failReason);
                    cachedGizmoCaravan = caravan;
                    cachedGizmoUpgrade = upgrade;
                    cachedGizmoTick = now;
                    cachedGizmoCanFulfill = plan != null;
                    cachedGizmoFailReason = failReason;
                }
                Command_Action deliverCmd = new Command_Action
                {
                    defaultLabel = "Kurin_RaidingCamp_DeliverUpgrade".Translate(upgrade.label),
                    defaultDesc = "Kurin_RaidingCamp_DeliverUpgradeDesc".Translate(upgrade.label, upgrade.FormatRequirementsList()),
                    icon = FulfillCommandTex,
                    action = () =>
                    {
                        if (HasUpgrade(upgrade) || activeUpgradeDef != upgrade)
                        {
                            return;
                        }
                        List<Pair<Thing, int>> currentPlan = upgrade.PlanConsumption(caravan, out string curFail);
                        if (currentPlan == null)
                        {
                            Messages.Message(curFail, MessageTypeDefOf.RejectInput, historical: false);
                            return;
                        }
                        string breakdown = RaidingCampUpgradeDef.FormatConsumptionPlan(currentPlan);
                        TaggedString confirmText = "Kurin_RaidingCamp_DeliverUpgradeConfirm".Translate(upgrade.label, breakdown);
                        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(confirmText, () =>
                        {
                            if (HasUpgrade(upgrade) || activeUpgradeDef != upgrade)
                            {
                                return;
                            }
                            if (upgrade.Fulfill(caravan, out string execFail))
                            {
                                CompleteUpgrade(upgrade, caravan);
                            }
                            else
                            {
                                Messages.Message(execFail, MessageTypeDefOf.RejectInput, historical: false);
                            }
                        }));
                    }
                };
                if (!cachedGizmoCanFulfill)
                {
                    deliverCmd.Disable(cachedGizmoFailReason);
                }
                yield return deliverCmd;
            }
        }

        public override string GetInspectString()
        {
            StringBuilder sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!baseStr.NullOrEmpty())
            {
                sb.AppendLine(baseStr);
            }

            int now = Find.TickManager.TicksGame;
            if (stage == RaidingCampStage.Constructing)
            {
                int rem = Mathf.Max(0, stageCompleteTick - now);
                sb.Append("Kurin_RaidingCamp_InspectConstructing".Translate(rem.ToStringTicksToPeriod()));
            }
            else if (stage == RaidingCampStage.Relocating)
            {
                int rem = Mathf.Max(0, stageCompleteTick - now);
                sb.Append("Kurin_RaidingCamp_InspectRelocating".Translate(level, rem.ToStringTicksToPeriod()));
            }
            else
            {
                sb.Append("Kurin_RaidingCamp_InspectLevel".Translate(level));
                List<string> doneNames = CompletedUpgradeDefs.Select(d => d.label).ToList();
                if (doneNames.Count > 0)
                {
                    sb.AppendLine();
                    sb.Append("Kurin_RaidingCamp_InspectUpgradesDone".Translate(GenText.ToCommaList(doneNames, useAnd: false)));
                }
                if (activeUpgradeDef != null)
                {
                    sb.AppendLine();
                    sb.Append("Kurin_RaidingCamp_InspectActiveUpgrade".Translate(activeUpgradeDef.label, activeUpgradeDef.FormatRequirementsList()));
                }
                bool hasSurfaceMap = TryFindNearestPlayerSurfaceHomeMap(out Map _, out float dist);
                if (Faction == null || Faction.defeated || Faction.HostileTo(Faction.OfPlayer))
                {
                    sb.AppendLine();
                    sb.Append("Kurin_RaidingCamp_InspectPausedHostile".Translate());
                }
                else if (hasSurfaceMap && dist > Config.maxDistanceFromColony)
                {
                    sb.AppendLine();
                    sb.Append("Kurin_RaidingCamp_InspectOutOfRange".Translate(Mathf.RoundToInt(dist), Mathf.RoundToInt(Config.maxDistanceFromColony)));
                }
                else if (hasSurfaceMap && nextTributeTick > 0)
                {
                    int rem = Mathf.Max(0, nextTributeTick - now);
                    sb.AppendLine();
                    sb.Append("Kurin_RaidingCamp_InspectNextTribute".Translate(rem.ToStringTicksToPeriod()));
                }
            }
            return sb.ToString().TrimEndNewlines();
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in base.GetGizmos())
            {
                yield return gizmo;
            }
            if (stage == RaidingCampStage.Active || level > 0)
            {
                yield return new Command_Action
                {
                    defaultLabel = "Kurin_RaidingCamp_ViewUpgrades".Translate(),
                    defaultDesc = "Kurin_RaidingCamp_ViewUpgradesDesc".Translate(),
                    icon = TexCommand.OpenLinkedQuestTex,
                    action = OpenCompletedUpgradesDialog
                };
            }
            if (Prefs.DevMode)
            {
                if (stage == RaidingCampStage.Constructing)
                {
                    yield return new Command_Action
                    {
                        defaultLabel = "DEV: Finish construction",
                        action = () => CompleteConstruction(Find.TickManager.TicksGame)
                    };
                }
                else if (stage == RaidingCampStage.Relocating)
                {
                    yield return new Command_Action
                    {
                        defaultLabel = "DEV: Finish relocation",
                        action = () => CompleteRelocation(Find.TickManager.TicksGame)
                    };
                }
                else if (stage == RaidingCampStage.Active)
                {
                    yield return new Command_Action
                    {
                        defaultLabel = "DEV: Trigger tribute now",
                        action = () =>
                        {
                            if (!TryFindNearestPlayerSurfaceHomeMap(out Map nearestMap, out float _))
                            {
                                nearestMap = Find.AnyPlayerHomeMap;
                            }
                            if (nearestMap != null)
                            {
                                RaidingCampTributeUtility.TryDeliverTribute(this, nearestMap);
                                nextTributeTick = Find.TickManager.TicksGame + Mathf.Max(1, Mathf.RoundToInt(EffectiveTributeIntervalDays * GenDate.TicksPerDay));
                            }
                        }
                    };
                    yield return new Command_Action
                    {
                        defaultLabel = "DEV: Zero tribute timer",
                        action = () =>
                        {
                            int now = Find.TickManager.TicksGame;
                            nextTributeTick = now;
                            nextCheckTick = now;
                        }
                    };
                    if (activeUpgradeDef == null && !HasActiveOrPendingUpgradeQuest() && TryGetFirstEligibleUpgrade(out _))
                    {
                        yield return new Command_Action
                        {
                            defaultLabel = "DEV: Offer upgrade quest",
                            action = () => TryOfferUpgradeQuest()
                        };
                    }
                    if (activeUpgradeDef != null)
                    {
                        yield return new Command_Action
                        {
                            defaultLabel = "DEV: Complete active upgrade",
                            action = () => CompleteUpgrade(activeUpgradeDef)
                        };
                    }
                    else if (!HasActiveOrPendingUpgradeQuest() && TryGetFirstEligibleUpgrade(out RaidingCampUpgradeDef nextUp))
                    {
                        yield return new Command_Action
                        {
                            defaultLabel = "DEV: Unlock next upgrade (" + nextUp.label + ")",
                            action = () => CompleteUpgrade(nextUp)
                        };
                    }
                }
            }
        }

        private void OpenCompletedUpgradesDialog()
        {
            List<RaidingCampUpgradeDef> done = CompletedUpgradeDefs.ToList();
            StringBuilder sb = new StringBuilder();
            if (done.Count == 0)
            {
                sb.Append("Kurin_RaidingCamp_ViewUpgradesEmpty".Translate());
            }
            else
            {
                sb.AppendLine("Kurin_RaidingCamp_ViewUpgradesHeader".Translate(done.Count));
                for (int i = 0; i < done.Count; i++)
                {
                    RaidingCampUpgradeDef u = done[i];
                    sb.AppendLine();
                    sb.Append("Kurin_RaidingCamp_ViewUpgradesEntry".Translate(u.label, u.effectDescription));
                }
            }
            Find.WindowStack.Add(new Dialog_MessageBox(
                sb.ToString(),
                buttonAText: "OK".Translate(),
                title: "Kurin_RaidingCamp_ViewUpgradesTitle".Translate(LabelCap, level)));
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref initialized, "initialized", false);
            Scribe_Values.Look(ref stage, "stage", RaidingCampStage.Constructing);
            Scribe_Values.Look(ref level, "level", 0);
            Scribe_Values.Look(ref stageCompleteTick, "stageCompleteTick", -1);
            Scribe_Values.Look(ref nextTributeTick, "nextTributeTick", -1);
            Scribe_Values.Look(ref outOfRangeSinceTick, "outOfRangeSinceTick", -1);
            Scribe_Values.Look(ref relocateQuestTriggerTick, "relocateQuestTriggerTick", -1);

            Scribe_Collections.Look(ref completedUpgrades, "completedUpgrades", LookMode.Value);
            Scribe_Defs.Look(ref activeUpgradeDef, "activeUpgradeDef");
            Scribe_Values.Look(ref nextUpgradeOfferTick, "nextUpgradeOfferTick", -1);
            Scribe_Values.Look(ref nextMortarSupportTick, "nextMortarSupportTick", -1);

            // Trader stock save/load (mirrors Settlement_TraderTracker)
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                tmpSavedStockPawns.Clear();
                if (traderStock != null)
                {
                    for (int i = traderStock.Count - 1; i >= 0; i--)
                    {
                        if (traderStock[i] is Pawn p)
                        {
                            traderStock.Remove(p);
                            tmpSavedStockPawns.Add(p);
                        }
                    }
                }
            }
            Scribe_Collections.Look(ref tmpSavedStockPawns, "tmpSavedStockPawns", LookMode.Reference);
            Scribe_Deep.Look(ref traderStock, "traderStock", this);
            Scribe_Values.Look(ref lastStockGenerationTick, "lastStockGenerationTick", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit || Scribe.mode == LoadSaveMode.Saving)
            {
                if (tmpSavedStockPawns == null)
                {
                    tmpSavedStockPawns = new List<Pawn>();
                }
                for (int i = 0; i < tmpSavedStockPawns.Count; i++)
                {
                    Pawn savedPawn = tmpSavedStockPawns[i];
                    if (savedPawn != null && !savedPawn.Destroyed)
                    {
                        traderStock?.TryAdd(savedPawn, canMergeWithExistingStacks: false);
                    }
                }
                tmpSavedStockPawns.Clear();
            }
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (completedUpgrades == null)
                {
                    completedUpgrades = new HashSet<string>();
                }
            }
        }
    }
}
