﻿﻿﻿﻿﻿﻿﻿using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace Kurin
{
    /// <summary>
    /// Tracks the "Raid Invitation" quest once it has been accepted:
    ///  - the site's defenders/allies are spawned by GenStep_KurinRaidInvitation
    ///    during map generation (vanilla site GenStep pattern);
    ///  - watches for the battle to end and shows the loot reminder window;
    ///  - when the player leaves the site map, settles the spoils left on the
    ///    map as a gift to the Battle Foxes and ends the quest.
    /// </summary>
    public class QuestPart_RaidInvitation : QuestPartActivable
    {
        public Site site;
        public Faction battleFoxes;

        public bool playerSeen;
        public bool battleWon;
        public bool popupShown;
        public bool settled;
        // 首次进入据点地图时按「当时场上物品总价值 × XML 配置比例」快照下来的最低留下价值（银）。
        public int requiredLootValue;
        public bool lootRequirementComputed;

        private const int CheckInterval = 30;

        private int nextCheckTick;
        private bool threatMismatchLogged;

        public override void QuestPartTick()
        {
            base.QuestPartTick();
            if (settled || site == null)
            {
                return;
            }
            int now = Find.TickManager.TicksGame;
            if (now < nextCheckTick)
            {
                return;
            }
            nextCheckTick = now + CheckInterval;

            if (!site.HasMap)
            {
                return;
            }
            Map map = site.Map;
            if (map == null)
            {
                return;
            }
            // 一进图（商队与货物都还完整）就把「最低留下价值」快照定死，
            // 防止玩家先击杀驮兽把货搬进背包、再打赢导致门槛被算小。
            if (!lootRequirementComputed)
            {
                ComputeRequiredLootValue(map);
            }
            if (!playerSeen)
            {
                if (map.mapPawns.FreeColonistsSpawnedCount <= 0)
                {
                    return;
                }
                playerSeen = true;
            }
            TryWinBattle(map, showPopup: true);
        }

        private static int GetDefenderEstimate(Site site)
        {
            if (site == null)
            {
                return 0;
            }
            for (int i = 0; i < site.parts.Count; i++)
            {
                if (site.parts[i].def != null && site.parts[i].def.defName == SitePartWorker_RaidInvitation.DefName)
                {
                    return site.parts[i].expectedEnemyCount;
                }
            }
            return 0;
        }

        private bool TryWinBattle(Map map, bool showPopup)
        {
            if (battleWon)
            {
                return true;
            }
            if (map == null)
            {
                return false;
            }
            if (GenHostility.AnyHostileActiveThreatToPlayer(map, countDormantPawnsAsHostile: true, canBeFogged: true))
            {
                return false;
            }
            // 兜底：攻击目标缓存 / ThreatDisabled 可能漏掉活着的敌人（例如商队守卫）。
            // 只要被袭击方还有站着的人形 pawn（商贩 / 守卫），就不算打完。
            if (HasLivingEnemyFighters(map))
            {
                if (!threatMismatchLogged)
                {
                    threatMismatchLogged = true;
                    if (Prefs.DevMode)
                    {
                        Log.Message(LogPrefix + "检测到无活跃敌对威胁，但被袭击方仍有可战斗 pawn，暂不结算。");
                        LogVictoryContext(map);
                    }
                }
                return false;
            }
            if (Prefs.DevMode)
            {
                LogVictoryContext(map);
            }
            battleWon = true;
            if (!lootRequirementComputed)
            {
                ComputeRequiredLootValue(map);
            }
            List<Pawn> raiders = map.mapPawns.FreeColonistsSpawned;
            if (raiders.Count == 0)
            {
                raiders = map.mapPawns.FreeColonists;
            }
            IdeoUtility.Notify_PlayerRaidedSomeone(raiders);
            if (showPopup && !popupShown)
            {
                popupShown = true;
                TaggedString text = "Kurin_RaidInvitation_LootMessage".Translate(
                    ColoredFactionName(battleFoxes), requiredLootValue);
                string title = "Kurin_RaidInvitation_LootTitle".Translate().Resolve();
                Find.WindowStack.Add(new Dialog_MessageBox(text, title: title));
            }
            return true;
        }

        /// <summary>
        /// 被袭击方是否还有未死亡、未倒地的人形 pawn（商贩 / 守卫）。
        /// 只要还有就不算战斗胜利，防止一进图就被原版威胁判定漏掉直接跳结算。
        /// </summary>
        public static bool HasLivingEnemyFighters(Map map)
        {
            Faction attacked = GetAttackedFaction(map);
            if (map == null || attacked == null)
            {
                return false;
            }
            List<Pawn> pawns = map.mapPawns.SpawnedPawnsInFaction(attacked);
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null || p.Dead || !p.Spawned || p.Downed || p.IsPrisonerOfColony)
                {
                    continue;
                }
                if (p.GetTraderCaravanRole() == TraderCaravanRole.Chattel)
                {
                    continue;
                }
                if (p.RaceProps != null && p.RaceProps.Humanlike)
                {
                    return true;
                }
            }
            return false;
        }

        private void LogVictoryContext(Map map)
        {
            Faction attacked = GetAttackedFaction(map);
            int hostileCached = map.attackTargetsCache.TargetsHostileToFaction(Faction.OfPlayer).Count;
            Log.Message(LogPrefix + "胜负判定上下文: 据点派系=" + (attacked != null ? attacked.Name + "(" + attacked.def.defName + ")" : "null")
                + " 关系=" + (attacked != null ? attacked.RelationKindWith(Faction.OfPlayer).ToString() : "-")
                + " 好感=" + (attacked != null ? attacked.PlayerGoodwill.ToString() : "-")
                + " 敌对玩家=" + (attacked != null && attacked.HostileTo(Faction.OfPlayer))
                + " 玩家派系=" + Faction.OfPlayer.Name + "(" + Faction.OfPlayer.def.defName + ")"
                + " 玩家敌对目标缓存数=" + hostileCached
                + " 被袭击方pawn数=" + (attacked != null ? map.mapPawns.SpawnedPawnsInFaction(attacked).Count : 0));
            if (attacked == null)
            {
                return;
            }
            List<Pawn> pawns = map.mapPawns.SpawnedPawnsInFaction(attacked);
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                if (p == null)
                {
                    continue;
                }
                Log.Message(LogPrefix + "  pawn " + p.LabelShortCap
                    + "(" + (p.kindDef != null ? p.kindDef.defName : "?") + "/" + (p.def != null ? p.def.defName : "?") + ")"
                    + " faction=" + (p.Faction != null ? p.Faction.def.defName : "null")
                    + " hostileToPlayer=" + p.HostileTo(Faction.OfPlayer)
                    + " downed=" + p.Downed
                    + " spawned=" + p.Spawned
                    + " mindActive=" + (p.mindState != null && p.mindState.Active)
                    + " mental=" + (p.MentalStateDef != null ? p.MentalStateDef.defName : "-")
                    + " duty=" + (p.mindState != null && p.mindState.duty != null && p.mindState.duty.def != null ? p.mindState.duty.def.defName : "-")
                    + " lord=" + (p.GetLord() != null && p.GetLord().LordJob != null ? p.GetLord().LordJob.GetType().Name : "-")
                    + " threatDisabled=" + p.ThreatDisabled(null)
                    + " potentialThreat=" + GenHostility.IsPotentialThreat(p)
                    + " activeThreat=" + GenHostility.IsActiveThreatToPlayer(p, canBeFogged: true));
            }
        }

        private RaidInvitationLootRule GetLootRule()
        {
            if (site == null)
            {
                return null;
            }
            for (int i = 0; i < site.parts.Count; i++)
            {
                SitePart sitePart = site.parts[i];
                if (sitePart?.def != null && sitePart.def.defName == SitePartWorker_RaidInvitation.DefName)
                {
                    return sitePart.def.GetModExtension<RaidInvitationLootRule>();
                }
            }
            return null;
        }

        /// <summary>
        /// 首次看到据点地图时（玩家刚进图、商队货物完整）按「场上物品总价值
        /// （散落物品 + 被袭击方 pawn 携带物；不含玩家/友军携带物）× XML 配置比例」
        /// 快照最低留下价值。之后玩家击杀驮兽/拾取都不会降低这个门槛。
        /// </summary>
        private void ComputeRequiredLootValue(Map map)
        {
            lootRequirementComputed = true;
            float fieldTotal = CalculateLeftoverValue(map);
            RaidInvitationLootRule rule = GetLootRule();
            float percent = Mathf.Clamp01(rule != null ? rule.minLootPercent : 0.5f);
            requiredLootValue = Mathf.Max(0, Mathf.RoundToInt(fieldTotal * percent));
            if (Prefs.DevMode)
            {
                Log.Message(LogPrefix + "进场快照战场物品总价值=" + fieldTotal.ToString("F2")
                    + " 最低留下比例=" + (percent * 100f).ToString("0.#") + "% 要求至少留下=" + requiredLootValue + " 银");
            }
        }

        /// <summary>
        /// 低于最低要求时按缺口比例折算的好感惩罚（最多 rule.goodwillPenalty，最少 1）。
        /// </summary>
        private int CalculateShortfallPenalty(int worthInt)
        {
            RaidInvitationLootRule rule = GetLootRule();
            int maxPenalty = rule != null ? Mathf.Max(0, rule.goodwillPenalty) : 15;
            if (requiredLootValue <= 0 || maxPenalty <= 0 || worthInt >= requiredLootValue)
            {
                return 0;
            }
            float missingFraction = Mathf.Clamp01((requiredLootValue - worthInt) / (float)requiredLootValue);
            return Mathf.Max(1, Mathf.RoundToInt(maxPenalty * missingFraction));
        }

        /// <summary>
        /// Called by SitePartWorker_RaidInvitation right before the site map
        /// is removed (the player has left the map, or the site is gone).
        /// </summary>
        public void SettleOnLeave(Map map)
        {
            if (settled)
            {
                return;
            }
            settled = true;
            if (quest == null || quest.Historical)
            {
                return;
            }
            if (!battleWon && map != null)
            {
                TryWinBattle(map, showPopup: false);
            }
            if (!battleWon || (battleFoxes != null && battleFoxes.HostileTo(Faction.OfPlayer)))
            {
                quest.End(QuestEndOutcome.Fail, sendLetter: true);
                return;
            }

            float worth = CalculateLeftoverValue(map);
            int worthInt = Mathf.RoundToInt(worth);
            if (Prefs.DevMode)
            {
                Log.Message(LogPrefix + "离开地图结算: 胜利=" + battleWon + " 原始价值=" + worth.ToString("F2")
                    + " 四舍五入=" + worthInt + " 要求至少留下=" + requiredLootValue);
            }
            if (worthInt <= 0)
            {
                worth = 0f;
                worthInt = 0;
            }
            bool belowMinimum = requiredLootValue > 0 && worthInt < requiredLootValue;
            int actualChange = 0;
            if (battleFoxes != null)
            {
                if (belowMinimum)
                {
                    // 玩家在确认框里坚持带走太多战利品：按缺口比例扣好感，不再给送礼加成。
                    int penalty = CalculateShortfallPenalty(worthInt);
                    if (penalty > 0 && !battleFoxes.defeated)
                    {
                        int before = battleFoxes.PlayerGoodwill;
                        Faction.OfPlayer.TryAffectGoodwillWith(battleFoxes, -penalty, canSendMessage: true, canSendHostilityLetter: true);
                        actualChange = battleFoxes.PlayerGoodwill - before;
                    }
                    Log.Message(LogPrefix + "留下战利品不足: 留下=" + worthInt + " 要求=" + requiredLootValue
                        + " 名义惩罚=-" + penalty + " 实际好感变化=" + actualChange);
                    TaggedString label = "Kurin_RaidInvitation_TooLittleLootLabel".Translate();
                    TaggedString text = "Kurin_RaidInvitation_TooLittleLootText".Translate(
                        ColoredFactionName(battleFoxes), worthInt, requiredLootValue, actualChange.ToStringWithSign());
                    Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.NegativeEvent);
                }
                else
                {
                    if (worth > 0f && !battleFoxes.defeated)
                    {
                        int goodwillChange = CalculateGiftGoodwill(worth, battleFoxes);
                        if (goodwillChange > 0)
                        {
                            int before = battleFoxes.PlayerGoodwill;
                            Faction.OfPlayer.TryAffectGoodwillWith(battleFoxes, goodwillChange, canSendMessage: true, canSendHostilityLetter: true, HistoryEventDefOf.GaveGift);
                            actualChange = battleFoxes.PlayerGoodwill - before;
                        }
                    }
                    TaggedString label = "Kurin_RaidInvitation_SettleLabel".Translate();
                    if (worth > 0f)
                    {
                        TaggedString text = "Kurin_RaidInvitation_SettleText".Translate(ColoredFactionName(battleFoxes), worthInt, actualChange.ToStringWithSign());
                        Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.PositiveEvent);
                    }
                    else
                    {
                        TaggedString text = "Kurin_RaidInvitation_NoLootText".Translate(ColoredFactionName(battleFoxes));
                        Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.PositiveEvent);
                    }
                }
            }
            quest.End(QuestEndOutcome.Success, sendLetter: false);
        }

        private const string LogPrefix = "[Kurin][RaidInvitation] ";

        /// <summary>
        /// 派系名带派系颜色：照原版 RulesForFaction 用 ApplyTag(...).Resolve() 生成
        /// &lt;color=...&gt; 富文本。注意不能 (string)NameColored —— TaggedString 的隐式
        /// string 转换会 StripTags()，把颜色剥掉。
        /// </summary>
        public static string ColoredFactionName(Faction faction)
        {
            return faction == null ? string.Empty : faction.Name.ApplyTag(faction).Resolve();
        }

        public static float CalculateLeftoverValue(Map map)
        {
            return SumLeftoverValue(map, logDetail: false);
        }

        private static float SumLeftoverValue(Map map, bool logDetail)
        {
            if (map == null)
            {
                return 0f;
            }
            float total = 0f;
            int countedStacks = 0;
            List<Thing> things = map.listerThings.AllThings;
            for (int i = 0; i < things.Count; i++)
            {
                Thing thing = things[i];
                if (!IsCountedLoot(thing))
                {
                    continue;
                }
                // 与原版礼物口径一致：白银按面值；其它物品按玩家出售价（无谈判加成）。
                float singlePrice = GetLootUnitPrice(thing);
                float subtotal = singlePrice * thing.stackCount;
                total += subtotal;
                countedStacks++;
            }
            // 被袭击方 pawn 背包里的物资（商贩货物、尤其是驮运动物背的货）不在 listerThings 里，
            // 必须单独统计；否则这部分既不算进总价值，也不会算作留下/带走。
            float carriedTotal = 0f;
            int carriedPawns = 0;
            Faction attacked = GetAttackedFaction(map);
            if (attacked != null)
            {
                List<Pawn> attackedPawns = map.mapPawns.SpawnedPawnsInFaction(attacked);
                for (int k = 0; k < attackedPawns.Count; k++)
                {
                    float carried = CalculateCarriedGoodsValue(attackedPawns[k], logDetail);
                    if (carried > 0f)
                    {
                        carriedTotal += carried;
                        carriedPawns++;
                    }
                }
            }
            float grandTotal = total + carriedTotal;
            if (logDetail || Prefs.DevMode)
            {
                Log.Message(LogPrefix + "清点完成: 散落计入堆数=" + countedStacks + " 散落价值=" + total.ToString("F2")
                    + " 被袭击方携带价值=" + carriedTotal.ToString("F2") + "(" + carriedPawns + " 名pawn)"
                    + " 合计=" + grandTotal.ToString("F2") + " 银");
            }
            return grandTotal;
        }

        /// <summary>
        /// 远行队组建确认时用：场上仍在场物品总值 - transferables 里选中要带走的物品价值。
        /// </summary>
        public static float CalculateLeftoverValueAfterTransfer(Map map, List<TransferableOneWay> transferables)
        {
            if (map == null)
            {
                return 0f;
            }
            float remaining = SumLeftoverValue(map, logDetail: false);
            float taken = 0f;
            Faction attacked = GetAttackedFaction(map);
            if (transferables != null)
            {
                for (int i = 0; i < transferables.Count; i++)
                {
                    TransferableOneWay transferable = transferables[i];
                    if (transferable == null || transferable.CountToTransfer <= 0 || transferable.things == null || transferable.things.Count == 0)
                    {
                        continue;
                    }
                    Thing any = transferable.AnyThing;
                    if (any == null)
                    {
                        continue;
                    }
                    if (any is Pawn)
                    {
                        int pawnCount = Mathf.Min(transferable.CountToTransfer, transferable.things.Count);
                        for (int k = 0; k < pawnCount; k++)
                        {
                            if (transferable.things[k] is Pawn pawn
                                && pawn.Spawned && pawn.Map == map && pawn.Faction == attacked)
                            {
                                taken += CalculateCarriedGoodsValue(pawn);
                            }
                        }
                        continue;
                    }
                    // Reform mode merges non-spawned player backpack items with spawned ground loot
                    // into the same TransferableOneWay. Walk individual stacks so only spawned map items
                    // are deducted from the ground total.
                    int toTake = transferable.CountToTransfer;
                    for (int k = 0; k < transferable.things.Count && toTake > 0; k++)
                    {
                        Thing t = transferable.things[k];
                        if (t == null || t.Destroyed)
                        {
                            continue;
                        }
                        int takeFromStack = Mathf.Min(toTake, t.stackCount);
                        toTake -= takeFromStack;
                        if (t.Spawned && t.Map == map && IsCountedLoot(t))
                        {
                            taken += GetLootUnitPrice(t) * takeFromStack;
                        }
                    }
                }
            }
            float left = Mathf.Max(0f, remaining - taken);
            if (Prefs.DevMode)
            {
                Log.Message(LogPrefix + "远行队确认检查: 场上物品总值=" + remaining.ToString("F2")
                    + " 选中带走=" + taken.ToString("F2") + " 实际留下=" + left.ToString("F2") + " 银");
            }
            return left;
        }

        private static bool IsCountedLoot(Thing thing)
        {
            if (thing == null || thing.Destroyed || thing.def == null)
            {
                return false;
            }
            if (thing.def.category != ThingCategory.Item)
            {
                return false;
            }
            if (thing.stackCount <= 0 || thing.MarketValue <= 0f)
            {
                return false;
            }
            if (!TradeUtility.EverPlayerSellable(thing.def))
            {
                return false;
            }
            return TradeUtility.PlayerSellableNow(thing, null);
        }

        private static float GetLootUnitPrice(Thing thing)
        {
            // 与原版礼物口径一致：白银按面值；其它物品按玩家出售价（无谈判加成）。
            return thing.def == ThingDefOf.Silver
                ? thing.MarketValue
                : TradeUtility.GetPricePlayerSell(thing, 1f, 1f, 0f, 0f, 0f, 0f);
        }

        /// <summary>
        /// 被袭击方 = 据点所属派系（目标派系）。
        /// </summary>
        private static Faction GetAttackedFaction(Map map)
        {
            return (map?.Parent as Site)?.Faction;
        }

        /// <summary>
        /// 统计被袭击方 pawn 背包里的物资价值（商贩、守卫、尤其是驮运动物背的货）。
        /// 这些物品在 pawn 的 innerContainer 里、不在地图 listerThings 中。
        /// </summary>
        public static float CalculateCarriedGoodsValue(Pawn pawn, bool logDetail = false)
        {
            if (pawn == null || pawn.inventory == null || pawn.inventory.innerContainer == null)
            {
                return 0f;
            }
            float total = 0f;
            int stacks = 0;
            var inner = pawn.inventory.innerContainer;
            for (int i = 0; i < inner.Count; i++)
            {
                Thing thing = inner[i];
                if (!IsCountedLoot(thing))
                {
                    continue;
                }
                float unitPrice = GetLootUnitPrice(thing);
                float value = unitPrice * thing.stackCount;
                total += value;
                stacks++;
                if (logDetail)
                {
                    Log.Message(LogPrefix + "被袭击方携带: " + pawn.LabelShortCap + "(" + pawn.def.defName + ") 里的 " + DescribeThing(thing)
                        + " 单价=" + unitPrice.ToString("F2") + " 小计=" + value.ToString("F2"));
                }
            }
            if (logDetail && total > 0f)
            {
                Log.Message(LogPrefix + "被袭击方携带汇总: " + pawn.LabelShortCap + "(" + pawn.def.defName + ") 堆数=" + stacks
                    + " 价值=" + total.ToString("F2"));
            }
            return total;
        }

        private static string DescribeThing(Thing thing)
        {
            return thing.def.defName + "「" + thing.LabelCap + "」x" + thing.stackCount
                + " 市值=" + thing.MarketValue.ToString("F2") + " 质量=" + thing.GetStatValue(StatDefOf.Mass).ToString("F2");
        }

        /// <summary>
        /// Same curve as FactionGiftUtility.PostProcessedGoodwillChange:
        /// base goodwill = sell price / 40, then scaled by the faction's
        /// current goodwill via DiplomacyTuning.GiftGoodwillFactorRelationsCurve.
        /// </summary>
        private static int CalculateGiftGoodwill(float priceWorth, Faction faction)
        {
            float goodwillChange = priceWorth / DiplomacyTuning.Goodwill_BaseGiftSilverForOneGoodwill;
            float current = faction.PlayerGoodwill;
            float result = 0f;
            SimpleCurve curve = DiplomacyTuning.GiftGoodwillFactorRelationsCurve;
            while (goodwillChange >= 0.25f)
            {
                result += 0.25f * curve.Evaluate(Mathf.Min(current + result, 100f));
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

        public static QuestPart_RaidInvitation FindForSite(Site site)
        {
            if (site == null || Find.QuestManager == null)
            {
                return null;
            }
            List<Quest> quests = Find.QuestManager.ActiveQuestsListForReading;
            for (int i = 0; i < quests.Count; i++)
            {
                List<QuestPart> parts = quests[i].PartsListForReading;
                for (int j = 0; j < parts.Count; j++)
                {
                    if (parts[j] is QuestPart_RaidInvitation part && !part.settled && part.site == site)
                    {
                        return part;
                    }
                }
            }
            return null;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving && site != null && (site.Destroyed || !site.Spawned))
            {
                site = null;
            }
            Scribe_References.Look(ref site, "site");
            Scribe_References.Look(ref battleFoxes, "battleFoxes");
            Scribe_Values.Look(ref playerSeen, "playerSeen", defaultValue: false);
            Scribe_Values.Look(ref battleWon, "battleWon", defaultValue: false);
            Scribe_Values.Look(ref popupShown, "popupShown", defaultValue: false);
            Scribe_Values.Look(ref settled, "settled", defaultValue: false);
            Scribe_Values.Look(ref requiredLootValue, "requiredLootValue", 0);
            Scribe_Values.Look(ref lootRequirementComputed, "lootRequirementComputed", defaultValue: false);
        }
    }
}
