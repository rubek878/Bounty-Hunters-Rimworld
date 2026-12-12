using RimWorld;
using UnityEngine;
using Verse;

namespace BountyHologram
{
	public class BHSettings : ModSettings
	{
		public int maxOffers = 15;
		public float refreshSpeed = 1f;      // 1 = default (new offers every ~1-1.5 days), 2 = twice as often
		public float hunterDeathMult = 1f;   // 0 = hunters never die outside your fights
		public float payoutMult = 1f;
		public float premiumMult = 1.5f;     // extra multiplier for HIGH PAY contracts
		public string payoutBufPublic;
		public bool showPremiumTags = true;
		public int filterType = -1;
		public int filterTier;
		public int sortMode;
		public bool hideReserved;

		public override void ExposeData()
		{
			Scribe_Values.Look(ref maxOffers, "maxOffers", 15);
			Scribe_Values.Look(ref refreshSpeed, "refreshSpeed", 1f);
			Scribe_Values.Look(ref hunterDeathMult, "hunterDeathMult", 1f);
			Scribe_Values.Look(ref payoutMult, "payoutMult", 1f);
			Scribe_Values.Look(ref premiumMult, "premiumMult", 1.5f);
			Scribe_Values.Look(ref showPremiumTags, "showPremiumTags", true);
			Scribe_Values.Look(ref filterType, "filterType", -1);
			Scribe_Values.Look(ref filterTier, "filterTier");
			Scribe_Values.Look(ref sortMode, "sortMode");
			Scribe_Values.Look(ref hideReserved, "hideReserved");
		}
	}

	public class BHMod : Mod
	{
		public static BHSettings Settings;

		public BHMod(ModContentPack content) : base(content)
		{
			Settings = GetSettings<BHSettings>();
		}

		public static void SaveNow()
		{
			Verse.LoadedModManager.GetMod<BHMod>()?.WriteSettings();
		}

		public override string SettingsCategory() => "Bounty Hologram";

		public override void DoSettingsWindowContents(Rect inRect)
		{
			Listing_Standard l = new Listing_Standard();
			l.Begin(inRect);
			l.Label("Max offers on the board: " + Settings.maxOffers);
			Settings.maxOffers = Mathf.RoundToInt(l.Slider(Settings.maxOffers, 5, 30));
			l.Label("New offer speed: x" + Settings.refreshSpeed.ToString("F2") + "  (1 = new offers about every 1-1.5 days)");
			Settings.refreshSpeed = Mathf.Round(l.Slider(Settings.refreshSpeed, 0.25f, 4f) * 20f) / 20f;
			l.Label("Hunter deaths outside your fights: x" + Settings.hunterDeathMult.ToString("F2") + (Settings.hunterDeathMult <= 0f ? "  (hunters only die when you kill them)" : ""));
			Settings.hunterDeathMult = Mathf.Round(l.Slider(Settings.hunterDeathMult, 0f, 3f) * 20f) / 20f;
			l.Label("Contract payout (silver per contract): " + Mathf.RoundToInt(Settings.payoutMult * 100f) + "% of the default");
			float pv = Settings.payoutMult * 100f;
			Rect pr = l.GetRect(28f);
			Widgets.TextFieldNumericLabeled(new Rect(pr.x, pr.y, 220f, 28f), "Exact %: ", ref pv, ref Settings.payoutBufPublic, 5f, 1000f);
			Settings.payoutMult = pv / 100f;
			float before = Settings.payoutMult;
			Settings.payoutMult = Mathf.Round(l.Slider(Settings.payoutMult, 0.05f, 5f) * 100f) / 100f;
			if (!Mathf.Approximately(before, Settings.payoutMult)) Settings.payoutBufPublic = null;
			l.Label("HIGH PAY contracts: x" + Settings.premiumMult.ToString("F2") + " on top  (default 1.50)");
			Settings.premiumMult = Mathf.Round(l.Slider(Settings.premiumMult, 1f, 4f) * 20f) / 20f;
			l.CheckboxLabeled("Show HIGH PAY / URGENT tags", ref Settings.showPremiumTags);
			l.Gap();
			if (l.ButtonText("Reset to defaults"))
			{
				Settings.maxOffers = 15;
				Settings.refreshSpeed = 1f;
				Settings.hunterDeathMult = 1f;
				Settings.payoutMult = 1f;
				Settings.premiumMult = 1.5f;
				Settings.payoutBufPublic = null;
				Settings.showPremiumTags = true;
			}
			l.End();
		}
	}
}
