using UnityEngine;
using Verse;

namespace Kurin
{
    public class KurinModSettings : ModSettings
    {
        public bool allowRaidNonVanillaFactions = true;
        public bool allowRaidPlayerFriendlyFactions = false;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref allowRaidNonVanillaFactions, "allowRaidNonVanillaFactions", true);
            Scribe_Values.Look(ref allowRaidPlayerFriendlyFactions, "allowRaidPlayerFriendlyFactions", false);
        }
    }

    public class KurinMod : Mod
    {
        public static KurinModSettings Settings { get; private set; }

        public KurinMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<KurinModSettings>();
        }

        public override string SettingsCategory()
        {
            return "Kurin_ModSettings_Category".Translate();
        }

        public override void DoSettingsWindowContents(Rect inRect)
        {
            Listing_Standard listing = new Listing_Standard();
            listing.Begin(inRect);
            listing.Label("Kurin_ModSettings_RaidingCampHeader".Translate());
            listing.GapLine();
            listing.CheckboxLabeled(
                "Kurin_ModSettings_AllowNonVanilla".Translate(),
                ref Settings.allowRaidNonVanillaFactions,
                "Kurin_ModSettings_AllowNonVanillaDesc".Translate());
            listing.CheckboxLabeled(
                "Kurin_ModSettings_AllowPlayerFriendly".Translate(),
                ref Settings.allowRaidPlayerFriendlyFactions,
                "Kurin_ModSettings_AllowPlayerFriendlyDesc".Translate());
            listing.End();
        }
    }
}
