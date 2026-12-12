using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BountyHologram
{
	/// <summary>Hunter deaths, feuds, protege heirs, and the statistics/history of the player.</summary>
	public partial class BountyManager
	{
		public List<string> history = new List<string>();
		public int[] doneByType = new int[32];
		public int totalEarned;
		public int bestPayout;
		public int contractsFailed;
		public int contractsAbandoned;
		public int huntersKilledByYou;
		public int huntersLostOther;
		public int heirsCount;
		public int nextFeudTick;
		public int nextDeathTick;

		private void ExposeStats()
		{
			Scribe_Collections.Look(ref history, "history", LookMode.Value);
			Scribe_Values.Look(ref totalEarned, "totalEarned");
			Scribe_Values.Look(ref bestPayout, "bestPayout");
			Scribe_Values.Look(ref contractsFailed, "contractsFailed");
			Scribe_Values.Look(ref contractsAbandoned, "contractsAbandoned");
			Scribe_Values.Look(ref huntersKilledByYou, "huntersKilledByYou");
			Scribe_Values.Look(ref huntersLostOther, "huntersLostOther");
			Scribe_Values.Look(ref heirsCount, "heirsCount");
			Scribe_Values.Look(ref legacyVer, "legacyVer");
			Scribe_Values.Look(ref nextFeudTick, "nextFeudTick");
			Scribe_Values.Look(ref nextDeathTick, "nextDeathTick");
			List<int> done = doneByType != null ? doneByType.ToList() : new List<int>();
			Scribe_Collections.Look(ref done, "doneByType", LookMode.Value);
			if (Scribe.mode == LoadSaveMode.PostLoadInit)
			{
				if (history == null) history = new List<string>();
				doneByType = new int[32];
				if (done != null)
				{
					for (int i = 0; i < done.Count && i < 32; i++) doneByType[i] = done[i];
				}
			}
		}

		public void AddHistory(string text)
		{
			if (history == null) history = new List<string>();
			history.Insert(0, "Day " + (GenDate.DaysPassed + 1) + ": " + text);
			while (history.Count > 80) history.RemoveAt(history.Count - 1);
		}

		/// <summary>Better hunters are harder to befriend: positive relation gains are scaled down.</summary>
		private static float GainFactor(BountyHunter h)
		{
			return h.tier == HunterTier.Elite ? 0.35f : (h.tier == HunterTier.Skilled ? 0.6f : 1f);
		}

		/// <summary>Silver gifts alone only get you so far with a good hunter. Beyond this, you need to work together.</summary>
		private static int GiftCap(BountyHunter h)
		{
			return h.tier == HunterTier.Elite ? 25 : (h.tier == HunterTier.Skilled ? 40 : 60);
		}

		private void GainRelation(BountyHunter h, int amount, int cap = 100)
		{
			int gain = Mathf.Max(1, Mathf.RoundToInt(amount * GainFactor(h)));
			int target = Mathf.Min(cap, h.relation + gain);
			if (target > h.relation) h.relation = Mathf.Clamp(target, -100, 100);
		}

		public string GiftHint(BountyHunter h)
		{
			return h.relation >= GiftCap(h) ? "Gifts alone will not win him over any further. Work with him (team up, free him, finish contracts together)." : null;
		}

		/// <summary>Borrowed hunters fight better the better the hunter is (tier and reputation), not the more he likes you.
		/// Elite hunters already carry their own elite hediff, so they get no extra buff.</summary>
		private static float BuffSeverity(BountyHunter h, Pawn p)
		{
			if (p == h.pawn)
			{
				if (h.tier == HunterTier.Elite) return -1f;
				if (h.tier == HunterTier.Skilled) return h.RepLevel >= 3 ? 0.75f : 0.5f;
				return h.RepLevel >= 3 ? 0.5f : 0.2f;
			}
			if (p == h.child)
			{
				return h.tier == HunterTier.Elite ? 0.5f : 0.2f;
			}
			// gang
			return h.tier == HunterTier.Elite ? 0.75f : (h.tier == HunterTier.Skilled ? 0.5f : 0.2f);
		}

		private void ApplyAllyBuff(BountyHunter hunter, Pawn p)
		{
			try
			{
				HediffDef hd = DefDatabase<HediffDef>.GetNamedSilentFail("BH_AllyResolve");
				if (hd == null || p?.health == null) return;
				float sev = BuffSeverity(hunter, p);
				if (sev < 0f) return;
				Hediff h = p.health.hediffSet.GetFirstHediffOfDef(hd);
				if (h == null)
				{
					h = HediffMaker.MakeHediff(hd, p);
					p.health.AddHediff(h);
				}
				h.Severity = sev;
			}
			catch (Exception e)
			{
				Log.Warning("[BountyHologram] ally buff failed: " + e.Message);
			}
		}

		private void RemoveAllyBuff(Pawn p)
		{
			try
			{
				HediffDef hd = DefDatabase<HediffDef>.GetNamedSilentFail("BH_AllyResolve");
				Hediff h = hd != null && p?.health != null ? p.health.hediffSet.GetFirstHediffOfDef(hd) : null;
				if (h != null) p.health.RemoveHediff(h);
			}
			catch (Exception) { }
		}

		private static float PowerOf(BountyHunter h)
		{
			return (h.tier == HunterTier.Elite ? 4f : (h.tier == HunterTier.Skilled ? 2.5f : 1f)) + h.rep / 250f;
		}

		// ---------- heirs ----------
		private BountyHunter CreateHeir(BountyHunter h, bool byPlayer)
		{
			if (!h.hasChild || h.child == null || h.child.Dead || h.child.Destroyed || h.child.Discarded) return null;
			Pawn kid = h.child;
			string parentName = h.pawn.LabelShortCap;
			try
			{
				if (h.childBorrowed)
				{
					h.childBorrowed = false;
					if (kid.Spawned && kid.Faction == Faction.OfPlayer) { /* stays; falls back to roster hunter below */ }
				}
				if (kid.Faction == Faction.OfPlayer)
				{
					kid.SetFaction(null);
				}
				HunterGenerator.SetupPawn(kid, h.tier);
				if (!kid.Spawned && !Find.WorldPawns.Contains(kid))
				{
					Find.WorldPawns.PassToWorld(kid, PawnDiscardDecideMode.KeepForever);
				}
			}
			catch (Exception e)
			{
				Log.Warning("[BountyHologram] heir setup failed: " + e.Message);
			}
			BountyHunter heir = new BountyHunter
			{
				pawn = kid,
				tier = h.tier,
				rep = h.rep / 2,
				hasGang = h.hasGang,
				relation = byPlayer ? -60 : Mathf.Clamp(h.relation / 2, -40, 30),
				legacy = "Heir of " + parentName + (byPlayer ? " (you killed him)" : " (died in the field)"),
				hasChild = false,
				childRolled = true
			};
			heirsCount++;
			string txt = kid.LabelShortCap + " takes over from " + parentName + " as a " + heir.TierLabel.ToLower() + " bounty hunter" + (byPlayer ? ", and he wants revenge." : ".");
			AddHistory(txt);
			Say(txt, byPlayer ? MessageTypeDefOf.NegativeEvent : MessageTypeDefOf.NeutralEvent);
			return heir;
		}

		/// <summary>Called for every hunter each hunter tick: rolls a protege once, and reacts when the protege disappears.</summary>
		/// <summary>Rolls a protege for the hunter once (right away, not only on the periodic tick).</summary>
		public static void RollChild(BountyHunter h)
		{
			if (h == null || h.childRolled || h.pawn == null) return;
			h.childRolled = true;
			float chance = h.tier == HunterTier.Average ? 0.3f : 0.5f;
			if (!Rand.Chance(chance)) return;
			try
			{
				h.child = HunterGenerator.MakeChild(h.pawn, h.tier);
				h.hasChild = true;
			}
			catch (Exception e)
			{
				h.child = null;
				h.hasChild = false;
				Log.Error("[BountyHologram] protege generation failed: " + e);
			}
		}

		public int legacyVer;

		/// <summary>Rolls proteges for every hunter not rolled yet (also fixes older saves).</summary>
		public void RollLegacyNow()
		{
			if (legacyVer < 2)
			{
				legacyVer = 2;
				foreach (BountyHunter x in hunters)
				{
					if (x != null && !x.hasChild) x.childRolled = false;
				}
			}
			foreach (BountyHunter x in hunters)
			{
				if (x != null && x.pawn != null && !x.childRolled) RollChild(x);
			}
		}

		private void ChildCheck(BountyHunter h)
		{
			RollChild(h);
			if (h.hasChild && h.child != null)
			{
				Pawn c = h.child;
				if (c.Dead)
				{
					OnChildLost(h, true, c.MapHeld != null);
				}
				else if (c.Destroyed || c.Discarded)
				{
					OnChildLost(h, false, false);
				}
			}
		}

		private void OnChildLost(BountyHunter h, bool died, bool byPlayer)
		{
			string cname = "his protege";
			try { cname = h.child.LabelShortCap; } catch (Exception) { }
			h.child = null;
			h.hasChild = false;
			h.childBorrowed = false;
			h.lostNote = (died ? "Lost protege " : "Lost track of protege ") + cname;
			if (died)
			{
				if (byPlayer)
				{
					h.relation = Mathf.Clamp(h.relation - 30, -100, 100);
					Say(h.pawn.LabelShortCap + "'s protege " + cname + " died in your fight. He will not forget it.", MessageTypeDefOf.NegativeEvent);
				}
				AddHistory(h.pawn.LabelShortCap + " lost his protege " + cname + ".");
			}
		}

		private void ReleaseChild(BountyHunter h)
		{
			h.childBorrowed = false;
			Pawn c = h.child;
			if (c == null || c.Dead || c.Destroyed) return;
			try
			{
				c.jobs?.StopAll();
				c.GetCaravan()?.RemovePawn(c);
				if (c.Spawned) c.DeSpawn();
				if (c.Faction != null) c.SetFaction(null);
				if (!Find.WorldPawns.Contains(c)) Find.WorldPawns.PassToWorld(c, PawnDiscardDecideMode.KeepForever);
			}
			catch (Exception e)
			{
				Log.Warning("[BountyHologram] child release: " + e.Message);
			}
		}

		// ---------- feuds & dangerous work ----------
		/// <summary>Kills the hunter, his protege, or both. Used for feuds and for contracts that go wrong off-screen.</summary>
		private void KillHunterOrChild(BountyHunter h, string cause)
		{
			bool withChild = h.ChildAlive && !h.child.Spawned && Rand.Chance(0.6f);
			int now = Find.TickManager.TicksGame;
			nextDeathTick = now + Rand.RangeInclusive(4 * Day, 8 * Day);
			bool parentDies, childDies;
			if (!withChild)
			{
				parentDies = true;
				childDies = false;
			}
			else
			{
				float r = Rand.Value;
				parentDies = r < 0.45f || r >= 0.85f;
				childDies = r >= 0.45f;
			}
			string pn = h.pawn.LabelShortCap;
			if (childDies)
			{
				string cn = h.child.LabelShortCap;
				h.child.Kill(null);
				if (!parentDies)
				{
					OnChildLost(h, true, false);
					Say(cn + ", protege of " + pn + ", died " + cause + ". " + pn + " survived.", MessageTypeDefOf.NeutralEvent);
				}
			}
			if (parentDies)
			{
				h.pawn.Kill(null);
				Say(pn + (childDies ? " and his protege died " : " died ") + cause + ".", MessageTypeDefOf.NeutralEvent);
				RemoveHunter(h, false);
			}
		}

		/// <summary>Stronger hunters almost never die off-screen.</summary>
		private static float OffscreenDeathFactor(BountyHunter h)
		{
			float m = BHMod.Settings != null ? BHMod.Settings.hunterDeathMult : 1f;
			return m * (h.tier == HunterTier.Elite ? 0.15f : (h.tier == HunterTier.Skilled ? 0.4f : 1f));
		}

		private void FeudTick(int now)
		{
			if (!hologramBuilt || now < nextFeudTick) return;
			nextFeudTick = now + Rand.RangeInclusive(2 * Day, 4 * Day);
			List<BountyHunter> cands = hunters.Where(x => IsFree(x)).ToList();
			if (cands.Count < 2) return;
			BountyHunter a = cands.RandomElement();
			cands.Remove(a);
			BountyHunter b = cands.RandomElement();
			float pa = PowerOf(a), pb = PowerOf(b);
			bool aWins = Rand.Chance(pa / (pa + pb));
			BountyHunter win = aWins ? a : b;
			BountyHunter lose = aWins ? b : a;
			win.rep += 10;
			lose.rep = Mathf.Max(0, lose.rep - 5);
			if (now >= nextDeathTick && Rand.Chance(0.2f * OffscreenDeathFactor(lose)))
			{
				AddHistory(win.pawn.LabelShortCap + " won a feud against " + lose.pawn.LabelShortCap + ".");
				KillHunterOrChild(lose, "in a feud with " + win.pawn.LabelShortCap);
			}
			else
			{
				AddHistory(win.pawn.LabelShortCap + " beat " + lose.pawn.LabelShortCap + " in a feud. Both walked away.");
			}
		}

		/// <summary>A hunter who had reserved a contract that then expired did it himself. Hard jobs can kill him.</summary>
		private void ReservedContractResolved(BountyOffer o, int now)
		{
			BountyHunter h = HunterOf(o.reservedBy);
			if (h == null || !IsFree(h)) return;
			h.rep += 4 + o.tier * 2;
			AddHistory(h.pawn.LabelShortCap + (h.ChildAlive ? " and his protege " + h.child.LabelShortCap : "") + " finished the contract on " + o.bossName + " before you.");
			float risk = Mathf.Clamp(0.01f * o.tier + 0.02f * (o.tier - PowerOf(h)), 0f, 0.08f) * OffscreenDeathFactor(h);
			if (now >= nextDeathTick && Rand.Chance(risk))
			{
				KillHunterOrChild(h, "on the contract he took (" + o.Title + ")");
			}
		}
	}
}
