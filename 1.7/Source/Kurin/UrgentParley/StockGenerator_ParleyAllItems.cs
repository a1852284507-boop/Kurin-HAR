using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Kurin
{
    /// <summary>
    /// StockGenerator placeholder allowing the player to offer any sellable item
    /// in the Urgent Parley tribute window without generating trader inventory.
    /// </summary>
    public class StockGenerator_ParleyAllItems : StockGenerator
    {
        public override IEnumerable<Thing> GenerateThings(PlanetTile forTile, Faction faction = null)
        {
            yield break;
        }

        public override bool HandlesThingDef(ThingDef thingDef)
        {
            return thingDef != null && TradeUtility.EverPlayerSellable(thingDef);
        }
    }
}
