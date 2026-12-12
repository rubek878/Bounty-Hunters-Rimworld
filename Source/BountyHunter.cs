using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BountyHologram
{
	public enum HunterTier
	{
		Average,
		Skilled,
		Elite
	}

	/// <summary>A rival bounty hunter. Strength comes from personal shooting skill and gear, not from a gang.</summary>
	public class BountyHunter : IExposable
	{
		public const int RelNemesis = -80;
		public const int RelEnemy = -25;
		public const int RelHostile = -1;
		public const int RelBuddy = 25;
		public const int RelAlly = 50;
		public const int RelFriend = 75;
		public const int RelBest = 90;

		public Pawn pawn;
		public HunterTier tier;
		public int relation;       // -100 .. 100
		public int rep;            // hunter reputation, grows over time; every 100 = +1 skill level
		public Pawn child;         // protege (adult apprentice) who sometimes works with the hunter
		public bool hasChild;
		public bool childRolled;
		public bool childBorrowed;
		public string legacy;      // e.g. "Heir of X (you killed him)"
		public string lostNote;    // e.g. "Lost protege Y"
		public bool ChildAlive => hasChild && child != null && !child.Dead && !child.Destroyed && !child.Discarded;
		public string LegacyLine
		{
			get
			{
				List<string> parts = new List<string>();
				if (ChildAlive) parts.Add("Protege: " + child.LabelShortCap + " (shooting " + (child.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? 0) + ")");
				if (!string.IsNullOrEmpty(legacy)) parts.Add(legacy);
				if (!string.IsNullOrEmpty(lostNote)) parts.Add(lostNote);
				return parts.Count == 0 ? null : string.Join("   |   ", parts);
			}
		}
		public int envy;           // 0 unknown, 1 resents the player's success (unless Buddy+), 2 doesn't
		public int resentCount;
		public int repApplied;     // skill levels already granted from reputation
		public int RepLevel => System.Math.Min(10, rep / 100);
		public string RepLabel => "Rep " + rep + " (+" + RepLevel + ")";
		public bool hasGang;
		public int lastGiftTick = -999999;
		public int nextActionTick;
		public int visitUntilTick;
		public int lastInviteTick = -999999;
		public int borrowKind;     // 0 none, 1 hired, 2 helping with a raid, 3 contract partner
		public int borrowUntilTick;
		public List<Pawn> gang = new List<Pawn>();

		public string TierLabel => tier == HunterTier.Elite ? "ELITE" : (tier == HunterTier.Skilled ? "SKILLED" : "AVERAGE");

		public Color TierColor => tier == HunterTier.Elite ? new Color(1f, 0.78f, 0.1f) : (tier == HunterTier.Skilled ? new Color(0.6f, 0.8f, 1f) : new Color(0.75f, 0.75f, 0.75f));

		public int GiftCost => tier == HunterTier.Elite ? 600 : (tier == HunterTier.Skilled ? 300 : 150);

		public int HireCost => tier == HunterTier.Elite ? 1500 : (tier == HunterTier.Skilled ? 700 : 300);

		public int RecruitCost => tier == HunterTier.Elite ? 6000 : (tier == HunterTier.Skilled ? 2500 : 1000);

		public string RelationLabel
		{
			get
			{
				if (relation <= RelNemesis) return "Nemesis";
				if (relation <= RelEnemy) return "Enemy";
				if (relation <= RelHostile) return "Hostile";
				if (relation < RelBuddy) return "Neutral";
				if (relation < RelAlly) return "Buddy";
				if (relation < RelFriend) return "Ally";
				if (relation < RelBest) return "Friend";
				return "Best friend";
			}
		}

		public Color RelationColor
		{
			get
			{
				if (relation <= RelNemesis) return new Color(1f, 0.25f, 0.25f);
				if (relation <= RelEnemy) return new Color(1f, 0.5f, 0.3f);
				if (relation <= RelHostile) return new Color(1f, 0.8f, 0.4f);
				if (relation < RelBuddy) return Color.white;
				if (relation < RelAlly) return new Color(0.75f, 0.95f, 0.75f);
				if (relation < RelFriend) return new Color(0.55f, 0.95f, 0.65f);
				if (relation < RelBest) return new Color(0.4f, 1f, 0.75f);
				return new Color(0.4f, 0.9f, 1f);
			}
		}

		public int ShootingLevel => pawn?.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? 0;

		public string WeaponLabel => pawn?.equipment?.Primary != null ? pawn.equipment.Primary.LabelCap : "unarmed";

		public string ArmorLabel
		{
			get
			{
				if (pawn?.apparel == null) return "none";
				List<string> labels = pawn.apparel.WornApparel.Select(a => a.LabelCap.ToString()).ToList();
				return labels.Count == 0 ? "none" : string.Join(", ", labels);
			}
		}

		public void ExposeData()
		{
			Scribe_References.Look(ref pawn, "pawn");
			Scribe_Values.Look(ref tier, "tier");
			Scribe_Values.Look(ref relation, "relation");
			Scribe_Values.Look(ref rep, "rep");
			Scribe_Values.Look(ref repApplied, "repApplied");
			Scribe_Values.Look(ref envy, "envy");
			Scribe_References.Look(ref child, "child");
			Scribe_Values.Look(ref hasChild, "hasChild");
			Scribe_Values.Look(ref childRolled, "childRolled");
			Scribe_Values.Look(ref childBorrowed, "childBorrowed");
			Scribe_Values.Look(ref legacy, "legacy");
			Scribe_Values.Look(ref lostNote, "lostNote");
			Scribe_Values.Look(ref resentCount, "resentCount");
			Scribe_Values.Look(ref hasGang, "hasGang");
			Scribe_Values.Look(ref lastGiftTick, "lastGiftTick", -999999);
			Scribe_Values.Look(ref nextActionTick, "nextActionTick");
			Scribe_Values.Look(ref visitUntilTick, "visitUntilTick");
			Scribe_Values.Look(ref lastInviteTick, "lastInviteTick", -999999);
			Scribe_Values.Look(ref borrowKind, "borrowKind");
			Scribe_Values.Look(ref borrowUntilTick, "borrowUntilTick");
			Scribe_Collections.Look(ref gang, "gang", LookMode.Reference);
			if (Scribe.mode == LoadSaveMode.PostLoadInit)
			{
				if (gang == null) gang = new List<Pawn>();
				gang.RemoveAll(g => g == null);
			}
		}
	}

	/// <summary>Builds weapon and armor pools from every loaded mod, sorted by quality, and picks by hunter tier.
	/// Everything is defensive: a broken def is skipped, and vanilla gear is the fallback.</summary>
	public static class GearPools
	{
		private static bool built;
		private static List<ThingDef> weapons = new List<ThingDef>();
		private static List<ThingDef> bodies = new List<ThingDef>();
		private static List<ThingDef> helmets = new List<ThingDef>();

		private static float Armor(ThingDef d)
		{
			try
			{
				return d.GetStatValueAbstract(StatDefOf.ArmorRating_Sharp, GenStuff.DefaultStuffFor(d));
			}
			catch
			{
				return 0f;
			}
		}

		private static bool BadWeaponTag(ThingDef d)
		{
			if (d.weaponTags == null) return false;
			foreach (string t in d.weaponTags)
			{
				if (t == null) continue;
				if (t.IndexOf("Grenade", System.StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Mech", System.StringComparison.OrdinalIgnoreCase) >= 0
					|| t.IndexOf("Rocket", System.StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Launcher", System.StringComparison.OrdinalIgnoreCase) >= 0
					|| t.IndexOf("Turret", System.StringComparison.OrdinalIgnoreCase) >= 0)
				{
					return true;
				}
			}
			return false;
		}

		private static bool OkWeapon(ThingDef d)
		{
			try
			{
				if (!d.IsWeapon || !d.IsRangedWeapon || d.equipmentType != EquipmentType.Primary) return false;
				if (d.destroyOnDrop || d.techLevel < TechLevel.Industrial) return false;
				if (d.Verbs == null || d.Verbs.Count == 0) return false;
				VerbProperties v = d.Verbs[0];
				if (v == null || v.verbClass == null || v.range < 12f) return false;
				if (v.defaultProjectile?.projectile != null && v.defaultProjectile.projectile.explosionRadius > 0f) return false;
				if (BadWeaponTag(d)) return false;
				if (d.defName.IndexOf("Turret", System.StringComparison.OrdinalIgnoreCase) >= 0) return false;
				return d.BaseMarketValue > 0f;
			}
			catch
			{
				return false;
			}
		}

		private static bool OkBody(ThingDef d)
		{
			try
			{
				if (!d.IsApparel || d.apparel == null || d.destroyOnDrop) return false;
				if (!d.apparel.bodyPartGroups.Contains(BodyPartGroupDefOf.Torso)) return false;
				if (!d.apparel.layers.Contains(ApparelLayerDefOf.Middle) && !d.apparel.layers.Contains(ApparelLayerDefOf.Shell)) return false;
				return Armor(d) >= 0.3f;
			}
			catch
			{
				return false;
			}
		}

		private static bool OkHelmet(ThingDef d)
		{
			try
			{
				if (!d.IsApparel || d.apparel == null || d.destroyOnDrop) return false;
				if (!d.apparel.layers.Contains(ApparelLayerDefOf.Overhead)) return false;
				if (!d.apparel.bodyPartGroups.Contains(BodyPartGroupDefOf.FullHead) && !d.apparel.bodyPartGroups.Contains(BodyPartGroupDefOf.UpperHead)) return false;
				return Armor(d) >= 0.2f;
			}
			catch
			{
				return false;
			}
		}

		private static void Build()
		{
			if (built) return;
			built = true;
			try
			{
				weapons = DefDatabase<ThingDef>.AllDefsListForReading.Where(OkWeapon).OrderBy(d => d.BaseMarketValue).ToList();
				bodies = DefDatabase<ThingDef>.AllDefsListForReading.Where(OkBody).OrderBy(Armor).ToList();
				helmets = DefDatabase<ThingDef>.AllDefsListForReading.Where(OkHelmet).OrderBy(Armor).ToList();
				Log.Message("[BountyHologram] hunter gear pools: " + weapons.Count + " weapons, " + bodies.Count + " body armors, " + helmets.Count + " helmets (all loaded mods).");
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] could not build gear pools, using vanilla gear: " + e.Message);
			}
		}

		private static ThingDef Pick(List<ThingDef> sorted, HunterTier tier)
		{
			if (sorted.Count == 0) return null;
			float lo, hi;
			switch (tier)
			{
				case HunterTier.Elite: lo = 0.85f; hi = 1f; break;
				case HunterTier.Skilled: lo = 0.5f; hi = 0.85f; break;
				default: lo = 0.25f; hi = 0.5f; break;
			}
			int a = Mathf.Clamp(Mathf.FloorToInt(sorted.Count * lo), 0, sorted.Count - 1);
			int b = Mathf.Clamp(Mathf.CeilToInt(sorted.Count * hi) - 1, a, sorted.Count - 1);
			return sorted[Rand.RangeInclusive(a, b)];
		}

		public static ThingDef PickWeapon(HunterTier tier) { Build(); return Pick(weapons, tier); }
		public static ThingDef PickBody(HunterTier tier) { Build(); return Pick(bodies, tier); }
		public static ThingDef PickHelmet(HunterTier tier) { Build(); return Pick(helmets, tier); }
	}


	public static class HunterGenerator
	{
		private static ThingDef Def(string name) => DefDatabase<ThingDef>.GetNamedSilentFail(name);

		private static void TryEquip(Pawn pawn, ThingDef def, QualityCategory q)
		{
			if (def == null) return;
			try
			{
				ThingWithComps w = ThingMaker.MakeThing(def, GenStuff.DefaultStuffFor(def)) as ThingWithComps;
				if (w == null) return;
				w.TryGetComp<CompQuality>()?.SetQuality(q, ArtGenerationContext.Outsider);
				pawn.equipment.AddEquipment(w);
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] could not equip " + def.defName + ": " + e.Message);
			}
		}

		private static void TryWear(Pawn pawn, ThingDef def, QualityCategory q)
		{
			if (def == null) return;
			try
			{
				if (!ApparelUtility.HasPartsToWear(pawn, def)) return;
				if (!pawn.apparel.CanWearWithoutDroppingAnything(def)) return;
				Apparel a = ThingMaker.MakeThing(def, GenStuff.DefaultStuffFor(def)) as Apparel;
				if (a == null) return;
				a.TryGetComp<CompQuality>()?.SetQuality(q, ArtGenerationContext.Outsider);
				pawn.apparel.Wear(a, false, false);
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] could not wear " + def.defName + ": " + e.Message);
			}
		}

		/// <summary>Elite hunters: shooting 20, melee 12+, plus the BH_EliteHunter hediff (about four clone commandos in one body).</summary>
		public static void EnsureElite(Pawn pawn)
		{
			try
			{
				if (pawn?.skills == null || pawn.health == null) return;
				SkillRecord sh = pawn.skills.GetSkill(SkillDefOf.Shooting);
				if (sh.Level < 20) sh.Level = 20;
				sh.passion = Passion.Major;
				SkillRecord me = pawn.skills.GetSkill(SkillDefOf.Melee);
				if (me.Level < 12) me.Level = Rand.RangeInclusive(12, 14);
				if (me.passion == Passion.None) me.passion = Passion.Minor;
				HediffDef hd = DefDatabase<HediffDef>.GetNamedSilentFail("BH_EliteHunter");
				if (hd != null && !pawn.health.hediffSet.HasHediff(hd))
				{
					pawn.health.AddHediff(HediffMaker.MakeHediff(hd, pawn));
				}
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] EnsureElite failed: " + e.Message);
			}
		}

		/// <summary>Skilled hunters got a slight boost: shooting 15+, melee 6+.</summary>
		/// <summary>Famous hunters get better: +1 shooting and melee per 100 reputation (max +10, skills capped at 20).</summary>
		public static void ApplyRep(BountyHunter h)
		{
			try
			{
				int delta = h.RepLevel - h.repApplied;
				if (delta <= 0 || h.pawn?.skills == null) return;
				foreach (SkillDef sd in new[] { SkillDefOf.Shooting, SkillDefOf.Melee })
				{
					SkillRecord r = h.pawn.skills.GetSkill(sd);
					r.Level = System.Math.Min(20, r.Level + delta);
				}
				h.repApplied = h.RepLevel;
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] ApplyRep failed: " + e.Message);
			}
		}

		public static void EnsureSkilled(Pawn pawn)
		{
			try
			{
				if (pawn?.skills == null) return;
				SkillRecord sh = pawn.skills.GetSkill(SkillDefOf.Shooting);
				if (sh.Level < 15) sh.Level = Rand.RangeInclusive(15, 18);
				SkillRecord me = pawn.skills.GetSkill(SkillDefOf.Melee);
				if (me.Level < 6) me.Level = Rand.RangeInclusive(6, 9);
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] EnsureSkilled failed: " + e.Message);
			}
		}

		public static void Outfit(Pawn pawn, HunterTier tier)
		{
			pawn.apparel?.DestroyAll();
			pawn.equipment?.DestroyAllEquipment();
			string[] weapons;
			string[] armor;
			QualityCategory wq, aq;
			switch (tier)
			{
				case HunterTier.Elite:
					weapons = new[] { "Gun_ChargeRifle", "Gun_SniperRifle", "Gun_AssaultRifle" };
					armor = new[] { "Apparel_PowerArmor", "Apparel_PowerArmorHelmet" };
					wq = Rand.Chance(0.5f) ? QualityCategory.Legendary : QualityCategory.Masterwork;
					aq = Rand.Chance(0.5f) ? QualityCategory.Legendary : QualityCategory.Masterwork;
					break;
				case HunterTier.Skilled:
					weapons = new[] { "Gun_AssaultRifle", "Gun_BoltActionRifle", "Gun_PumpShotgun", "Gun_LMG" };
					armor = new[] { "Apparel_ArmorRecon", "Apparel_ArmorReconHelmet" };
					wq = Rand.Chance(0.5f) ? QualityCategory.Masterwork : QualityCategory.Excellent;
					aq = Rand.Chance(0.5f) ? QualityCategory.Masterwork : QualityCategory.Excellent;
					break;
				default:
					weapons = new[] { "Gun_Revolver", "Gun_BoltActionRifle", "Gun_PumpShotgun", "Gun_Autopistol" };
					armor = new[] { "Apparel_FlakVest", "Apparel_AdvancedHelmet" };
					wq = Rand.Chance(0.5f) ? QualityCategory.Excellent : QualityCategory.Good;
					aq = QualityCategory.Good;
					break;
			}
			ThingDef weaponDef = GearPools.PickWeapon(tier) ?? Def(weapons.RandomElement());
			TryEquip(pawn, weaponDef, wq);
			ThingDef bodyDef = GearPools.PickBody(tier);
			ThingDef helmDef = GearPools.PickHelmet(tier);
			if (bodyDef == null && helmDef == null)
			{
				foreach (string name in armor)
				{
					TryWear(pawn, Def(name), aq);
				}
			}
			else
			{
				TryWear(pawn, bodyDef, aq);
				TryWear(pawn, helmDef, aq);
			}
			RefreshGraphics(pawn);
		}

		public static void RefreshGraphics(Pawn pawn)
		{
			try
			{
				pawn.Drawer?.renderer?.SetAllGraphicsDirty();
				PortraitsCache.SetDirty(pawn);
			}
			catch
			{
			}
		}

		/// <summary>Dev helper: picks a random xenotype (Biotech) and rebuilds the pawn graphics.</summary>
		public static string RerollXenotype(Pawn pawn)
		{
			try
			{
				if (!ModsConfig.BiotechActive || pawn?.genes == null) return "Biotech is not active.";
				List<XenotypeDef> all = DefDatabase<XenotypeDef>.AllDefsListForReading.Where(x => x != null && x.genes != null).ToList();
				if (all.Count == 0) return "No xenotypes found.";
				XenotypeDef x = all.RandomElement();
				pawn.genes.SetXenotype(x);
				RefreshGraphics(pawn);
				return "Xenotype: " + x.LabelCap;
			}
			catch (System.Exception e)
			{
				return "Xenotype change failed: " + e.Message;
			}
		}

		/// <summary>Sets skills, traits and gear of a pawn for the given hunter tier. Returns the gang chance for that tier.</summary>
		/// <summary>Makes sure the pawn can fight: removes traits, genes and backstories that disable violence.</summary>
		public static void EnsureViolent(Pawn pawn)
		{
			if (pawn == null || pawn.story == null) return;
			try
			{
				if (!pawn.WorkTagIsDisabled(WorkTags.Violent)) return;
				foreach (Trait t in pawn.story.traits.allTraits.ToList())
				{
					if ((t.def.disabledWorkTags & WorkTags.Violent) != WorkTags.None)
					{
						pawn.story.traits.RemoveTrait(t);
					}
				}
				if (pawn.genes != null)
				{
					foreach (Gene g in pawn.genes.GenesListForReading.ToList())
					{
						if ((g.def.disabledWorkTags & WorkTags.Violent) != WorkTags.None)
						{
							pawn.genes.RemoveGene(g);
						}
					}
				}
				pawn.Notify_DisabledWorkTypesChanged();
				if (pawn.WorkTagIsDisabled(WorkTags.Violent))
				{
					BackstoryDef ch = pawn.story.Childhood;
					if (ch != null && (ch.workDisables & WorkTags.Violent) != WorkTags.None)
					{
						BackstoryDef nb = DefDatabase<BackstoryDef>.AllDefs.Where(b => b.slot == BackstorySlot.Childhood && (b.workDisables & WorkTags.Violent) == WorkTags.None && b.shuffleable).RandomElementWithFallback(null);
						if (nb != null) pawn.story.Childhood = nb;
					}
					BackstoryDef ad = pawn.story.Adulthood;
					if (ad != null && (ad.workDisables & WorkTags.Violent) != WorkTags.None)
					{
						BackstoryDef nb = DefDatabase<BackstoryDef>.AllDefs.Where(b => b.slot == BackstorySlot.Adulthood && (b.workDisables & WorkTags.Violent) == WorkTags.None && b.shuffleable).RandomElementWithFallback(null);
						if (nb != null) pawn.story.Adulthood = nb;
					}
					pawn.Notify_DisabledWorkTypesChanged();
				}
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] EnsureViolent: " + e.Message);
			}
		}

		public static float SetupPawn(Pawn pawn, HunterTier tier)
		{
			EnsureViolent(pawn);
			int level;
			float gangChance;
			switch (tier)
			{
				case HunterTier.Elite:
					level = 20;
					gangChance = 0.2f;
					break;
				case HunterTier.Skilled:
					level = Rand.RangeInclusive(15, 18);
					gangChance = 0.4f;
					break;
				default:
					level = Rand.RangeInclusive(8, 11);
					gangChance = 0.6f;
					break;
			}
			SkillRecord shooting = pawn.skills.GetSkill(SkillDefOf.Shooting);
			shooting.Level = level;
			shooting.passion = Passion.Major;
			if (tier == HunterTier.Elite)
			{
				TraitDef td = DefDatabase<TraitDef>.GetNamedSilentFail("ShootingAccuracy");
				if (td != null && pawn.story != null && !pawn.story.traits.HasTrait(td))
				{
					pawn.story.traits.GainTrait(new Trait(td, 1));
				}
			}
			if (tier == HunterTier.Skilled)
			{
				EnsureSkilled(pawn);
			}
			Outfit(pawn, tier);
			if (tier == HunterTier.Elite)
			{
				EnsureElite(pawn);
			}
			return gangChance;
		}

		/// <summary>An adult protege (19-24) of the hunter, one tier weaker. Shares his surname.</summary>
		public static Pawn MakeChild(Pawn parent, HunterTier parentTier)
		{
			Pawn kid = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Drifter, null, PawnGenerationContext.NonPlayer,
				forceGenerateNewPawn: true, canGeneratePawnRelations: false));
			long ticks = (long)(Rand.Range(19f, 24f) * 3600000f);
			kid.ageTracker.AgeBiologicalTicks = ticks;
			kid.ageTracker.AgeChronologicalTicks = ticks;
			if (parent.Name is NameTriple pn && kid.Name is NameTriple kn)
			{
				kid.Name = new NameTriple(kn.First, kn.Nick, pn.Last);
			}
			SetupPawn(kid, parentTier == HunterTier.Elite ? HunterTier.Skilled : HunterTier.Average);
			Find.WorldPawns.PassToWorld(kid, PawnDiscardDecideMode.KeepForever);
			return kid;
		}

		public static BountyHunter Make(HunterTier tier)
		{
			Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Drifter, null, PawnGenerationContext.NonPlayer,
				forceGenerateNewPawn: true, canGeneratePawnRelations: false));
			float gangChance = SetupPawn(pawn, tier);
			Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.KeepForever);
			BountyHunter made = new BountyHunter
			{
				pawn = pawn,
				tier = tier,
				// most hunters start with a grudge
				relation = Rand.Chance(0.7f) ? -10 : Rand.RangeInclusive(-4, 12),
				hasGang = Rand.Chance(gangChance)
			};
			BountyManager.RollChild(made);
			return made;
		}
	}
}
