using Verse;

namespace Kurin
{
    /// <summary>
    /// 「劫掠邀请」的战利品分成规则，挂在 SitePartDef Kurin_SitePart_RaidInvitation 的
    /// &lt;modExtensions&gt; 里，方便在 XML 中调整比例与惩罚。
    /// </summary>
    public class RaidInvitationLootRule : DefModExtension
    {
        /// <summary>
        /// 战斗胜利时，玩家至少需要留下的战利品价值占当时场上物品总价值（不含双方 pawn
        /// 携带物）的比例，0~1。默认 0.5 = 50%。
        /// </summary>
        public float minLootPercent = 0.5f;

        /// <summary>
        /// 离开时留下价值低于要求时，好感度最多下降多少（按缺口比例折算，最少扣 1）。
        /// </summary>
        public int goodwillPenalty = 15;
    }
}
