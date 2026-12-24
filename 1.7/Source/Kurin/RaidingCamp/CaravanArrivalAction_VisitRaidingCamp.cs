using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Kurin
{
    /// <summary>
    /// Allows player caravans to visit the Battle Foxes' raiding camp just like a vanilla settlement.
    /// </summary>
    public class CaravanArrivalAction_VisitRaidingCamp : CaravanArrivalAction
    {
        private WorldObject_RaidingCamp camp;

        public override string Label => "VisitSettlement".Translate(camp != null ? camp.Label : string.Empty);
        public override string ReportString => "CaravanVisiting".Translate(camp != null ? camp.Label : string.Empty);

        public CaravanArrivalAction_VisitRaidingCamp()
        {
        }

        public CaravanArrivalAction_VisitRaidingCamp(WorldObject_RaidingCamp camp)
        {
            this.camp = camp;
        }

        public override FloatMenuAcceptanceReport StillValid(Caravan caravan, PlanetTile destinationTile)
        {
            FloatMenuAcceptanceReport report = base.StillValid(caravan, destinationTile);
            if (!report)
            {
                return report;
            }
            if (camp != null && camp.Tile != destinationTile)
            {
                return false;
            }
            return CanVisit(caravan, camp);
        }

        public override void Arrived(Caravan caravan)
        {
            if (caravan.IsPlayerControlled)
            {
                Find.LetterStack.ReceiveLetter(
                    "LetterLabelCaravanEnteredMap".Translate(camp),
                    "LetterCaravanEnteredMap".Translate(caravan.Label, camp).CapitalizeFirst(),
                    LetterDefOf.NeutralEvent,
                    caravan);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref camp, "camp");
        }

        public static FloatMenuAcceptanceReport CanVisit(Caravan caravan, WorldObject_RaidingCamp camp)
        {
            return camp != null && camp.Spawned && camp.Visitable;
        }

        public static IEnumerable<FloatMenuOption> GetFloatMenuOptions(Caravan caravan, WorldObject_RaidingCamp camp)
        {
            return CaravanArrivalActionUtility.GetFloatMenuOptions(
                () => CanVisit(caravan, camp),
                () => new CaravanArrivalAction_VisitRaidingCamp(camp),
                "VisitSettlement".Translate(camp.Label),
                caravan,
                camp.Tile,
                camp);
        }
    }

    /// <summary>
    /// Allows transport pods and shuttles to land at the raiding camp and form a caravan,
    /// mirroring vanilla TransportersArrivalAction_VisitSettlement.
    /// </summary>
    public class TransportersArrivalAction_VisitRaidingCamp : TransportersArrivalAction_FormCaravan
    {
        protected WorldObject_RaidingCamp camp;

        public TransportersArrivalAction_VisitRaidingCamp()
        {
        }

        public TransportersArrivalAction_VisitRaidingCamp(WorldObject_RaidingCamp camp, string arrivalMessageKey)
            : base(arrivalMessageKey)
        {
            this.camp = camp;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref camp, "camp");
        }

        public override FloatMenuAcceptanceReport StillValid(IEnumerable<IThingHolder> pods, PlanetTile destinationTile)
        {
            FloatMenuAcceptanceReport report = base.StillValid(pods, destinationTile);
            if (!report)
            {
                return report;
            }
            if (camp != null && camp.Tile != destinationTile)
            {
                return false;
            }
            return CanVisit(pods, camp);
        }

        public static FloatMenuAcceptanceReport CanVisit(IEnumerable<IThingHolder> pods, WorldObject_RaidingCamp camp)
        {
            if (camp == null || !camp.Spawned || !camp.Visitable)
            {
                return false;
            }
            if (!TransportersArrivalActionUtility.AnyPotentialCaravanOwner(pods, Faction.OfPlayer))
            {
                return false;
            }
            return true;
        }

        public static IEnumerable<FloatMenuOption> GetFloatMenuOptions(
            Action<PlanetTile, TransportersArrivalAction> launchAction,
            IEnumerable<IThingHolder> pods,
            WorldObject_RaidingCamp camp,
            bool isShuttle)
        {
            return TransportersArrivalActionUtility.GetFloatMenuOptions(
                () => CanVisit(pods, camp),
                () => new TransportersArrivalAction_VisitRaidingCamp(camp, isShuttle ? "MessageShuttleArrived" : "MessageTransportPodsArrived"),
                "VisitSettlement".Translate(camp.Label),
                launchAction,
                camp.Tile);
        }
    }
}
