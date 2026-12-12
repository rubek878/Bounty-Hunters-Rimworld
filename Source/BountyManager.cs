using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace BountyHologram
{
	public partial class BountyManager : GameComponent
	{
		public const int Day = 60000;

		public List<BountyOffer> offers = new List<BountyOffer>();
		public int reputation;
		public int contractsDone;
		public int nextOfferTick = -1;
		public int nextId = 1;
		public bool hologramBuilt;
		public List<BountyHunter> hunters = new List<BountyHunter>();
		public bool huntersInit;
		public List<int> refillTiers = new List<int>();
		public List<int> refillTicks = new List<int>();
		public List<Faction> revengeFactions = new List<Faction>();
		public List<int> revengeTicks = new List<int>();
		public int lastHelpTick = -999999;

		private readonly HashSet<int> raidMaps = new HashSet<int>();

		public BountyManager(Game game)
		{
		}

		public static BountyManager Instance => Current.Game?.GetComponent<BountyManager>();

		public static bool RecruitEnabled => false;

		// ---------- reputation ----------
		public static readonly int[] RepThresholds = { 0, 100, 300, 700 };
		public static readonly string[] RankNames = { "Novice", "Hunter", "Veteran", "Legend" };
		public static readonly int[] SlotsByRank = { 6, 8, 10, 12 };
		public static readonly int[] ActiveByRank = { 2, 3, 3, 4 };

		public int RankIndex
		{
			get
			{
				int r = 0;
				for (int i = 0; i < RepThresholds.Length; i++)
				{
					if (reputation >= RepThresholds[i]) r = i;
				}
				return r;
			}
		}

		public string RankName => RankNames[RankIndex];
		public int MaxSlots => BHMod.Settings != null ? BHMod.Settings.maxOffers : 15;
		public int MaxActive => ActiveByRank[RankIndex];
		public int MaxTier => 5;
		public int NextRankRep => RankIndex + 1 < RepThresholds.Length ? RepThresholds[RankIndex + 1] : -1;

		public IEnumerable<BountyOffer> Available => offers.Where(o => !o.accepted);
		public IEnumerable<BountyOffer> Active => offers.Where(o => o.accepted);
		public int ActiveCount => offers.Count(o => o.accepted);
		public int AvailableCount => offers.Count(o => !o.accepted);

		public void Notify_HologramExists()
		{
			hologramBuilt = true;
			if (nextOfferTick < 0)
			{
				nextOfferTick = Find.TickManager.TicksGame + 2000;
			}
		}

		public int TicksToNextOffer => Mathf.Max(0, nextOfferTick - Find.TickManager.TicksGame);

		// ---------- tick ----------
		public override void GameComponentTick()
		{
			int now = Find.TickManager.TicksGame;
			if (now % 250 != 0)
			{
				return;
			}
			for (int i = offers.Count - 1; i >= 0; i--)
			{
				BountyOffer o = offers[i];
				if (!o.accepted)
				{
					if (o.reservedBy != null)
					{
						BountyHunter rh = HunterOf(o.reservedBy);
						if (rh == null || !IsFree(rh))
						{
							o.reservedBy = null;
						}
					}
					if (now >= o.expireTick)
					{
						if (o.reservedBy != null)
						{
							Say(o.reservedBy.LabelShortCap + " took the reserved contract on " + o.bossName + ".", MessageTypeDefOf.NeutralEvent);
							ReservedContractResolved(o, now);
						}
						RemoveOffer(o, discardBoss: true);
					}
				}
				else
				{
					CheckMission(o, now);
					if (offers.Contains(o))
					{
						EncounterCheck(o, now);
					}
				}
			}
			if (hologramBuilt && !huntersInit)
			{
				EnsureHunters();
			}
			if (huntersInit)
			{
				BorrowTick(now);
				RaidHelpCheck(now);
				if (legacyVer < 2 || now % 2500 == 0)
				{
					RollLegacyNow();
				}
				if (now % 2500 == 0)
				{
					HunterTick(now);
				}
			}
			RevengeTick(now);
			if (hologramBuilt && nextOfferTick >= 0 && now >= nextOfferTick)
			{
				int add = AvailableCount < 8 ? 3 : 2;
				for (int k = 0; k < add && AvailableCount < MaxSlots; k++)
				{
					TryAddOffer();
				}
				nextOfferTick = now + Mathf.RoundToInt(Rand.RangeInclusive(Day * 3 / 4, Day * 3 / 2) / Mathf.Max(0.1f, BHMod.Settings != null ? BHMod.Settings.refreshSpeed : 1f));
			}
		}

		// ---------- helpers ----------
		private static void Say(string text, MessageTypeDef def)
		{
			Messages.Message(text, def, false);
		}

		private static Faction PickFaction()
		{
			List<Faction> list = Find.FactionManager.AllFactionsListForReading
				.Where(f => !f.IsPlayer && !f.Hidden && !f.defeated && f.def.humanlikeFaction && f.HostileTo(Faction.OfPlayer))
				.ToList();
			return list.Count == 0 ? null : list.RandomElement();
		}

		public BountyHunter HunterOf(Pawn p)
		{
			return p == null ? null : hunters.FirstOrDefault(h => h.pawn == p);
		}

		private bool IsHunted(BountyHunter h)
		{
			return offers.Any(o => o.type == BountyType.Hunt && o.boss == h.pawn);
		}

		/// <summary>A hunter that is free to be sent somewhere: in the world, not hired, not visiting, not a target or a partner.</summary>
		/// <summary>Like IsFree, but ignores the given offer (the partner of an offer is of course "busy" with that very offer).</summary>
		public bool IsFreeExcept(BountyHunter h, BountyOffer except)
		{
			if (h == null || h.pawn == null || h.pawn.Dead || h.pawn.Destroyed || h.pawn.Spawned) return false;
			if (h.borrowKind != 0 || h.visitUntilTick > 0) return false;
			if (IsHunted(h)) return false;
			return !offers.Any(o => o != except && (o.partner == h.pawn || o.skirmishBy == h.pawn || (o.type == BountyType.Breakout && o.boss == h.pawn)));
		}

		public bool IsFree(BountyHunter h)
		{
			if (h == null || h.pawn == null || h.pawn.Dead || h.pawn.Destroyed || h.pawn.Spawned) return false;
			if (h.borrowKind != 0 || h.visitUntilTick > 0) return false;
			if (IsHunted(h)) return false;
			return !offers.Any(o => o.partner == h.pawn || o.skirmishBy == h.pawn || (o.type == BountyType.Breakout && o.boss == h.pawn));
		}

		private static bool ColonistsOn(Map map)
		{
			return map != null && map.mapPawns.AnyColonistSpawned;
		}

		private bool SpawnAtEdge(Pawn p, Map map, Faction f, List<IntVec3> avoid = null)
		{
			IntVec3 cell = IntVec3.Invalid;
			bool found = false;
			if (avoid != null && avoid.Count > 0)
			{
				float md = Mathf.Max(map.Size.x, map.Size.z);
				foreach (float frac in new[] { 0.6f, 0.45f, 0.3f, 0.15f })
				{
					float d = md * frac;
					if (CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map) && !c.Fogged(map) && avoid.All(a => c.DistanceTo(a) >= d), map, CellFinder.EdgeRoadChance_Neutral, out cell))
					{
						found = true;
						break;
					}
				}
			}
			if (!found && !CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map) && !c.Fogged(map), map, CellFinder.EdgeRoadChance_Neutral, out cell))
			{
				return false;
			}
			if (Find.WorldPawns.Contains(p))
			{
				Find.WorldPawns.RemovePawn(p);
			}
			if (p.Faction != f)
			{
				p.SetFaction(f);
			}
			GenSpawn.Spawn(p, cell, map);
			return true;
		}

		private static IntVec3 FarCell(Map map)
		{
			List<Pawn> cols = map.mapPawns.FreeColonistsSpawned;
			IntVec3 best = map.Center;
			float bestD = -1f;
			for (int i = 0; i < 12; i++)
			{
				if (!CellFinder.TryFindRandomCellNear(map.Center, map, 40, c => c.Standable(map) && c.GetEdifice(map) == null, out IntVec3 c0))
				{
					continue;
				}
				float d = 999f;
				foreach (Pawn p in cols)
				{
					d = Mathf.Min(d, p.Position.DistanceTo(c0));
				}
				if (d > bestD)
				{
					bestD = d;
					best = c0;
				}
			}
			return best;
		}

		// ---------- hunters: setup ----------
		public void EnsureHunters()
		{
			if (huntersInit)
			{
				return;
			}
			huntersInit = true;
			hunters.RemoveAll(h => h == null || h.pawn == null);
			int[] want = { 3, 4, 3 }; // elite, skilled, average
			for (int t = 0; t < 3; t++)
			{
				int tierIdx = 2 - t;
				int needed = want[t] - hunters.Count(h => (int)h.tier == tierIdx);
				for (int i = 0; i < needed; i++)
				{
					hunters.Add(HunterGenerator.Make((HunterTier)tierIdx));
				}
			}
		}

		private void QueueRefill(HunterTier tier)
		{
			refillTiers.Add((int)tier);
			refillTicks.Add(Find.TickManager.TicksGame + Rand.RangeInclusive(8 * Day, 14 * Day));
		}

		private void RemoveHunter(BountyHunter h, bool byPlayer = false)
		{
			hunters.Remove(h);
			bool dead = h.pawn != null && h.pawn.Dead;
			if (dead)
			{
				if (byPlayer) huntersKilledByYou++; else huntersLostOther++;
				AddHistory("Hunter " + h.pawn.LabelShortCap + " (" + h.TierLabel.ToLower() + ") died" + (byPlayer ? ", killed by you." : "."));
			}
			BountyHunter heir = dead ? CreateHeir(h, byPlayer) : null;
			if (heir != null)
			{
				hunters.Add(heir);
				return;
			}
			QueueRefill(h.tier);
		}

		// dev helpers
		public void DevRerollGear(BountyHunter h)
		{
			if (h?.pawn == null) return;
			HunterGenerator.Outfit(h.pawn, h.tier);
			if (h.tier == HunterTier.Elite) HunterGenerator.EnsureElite(h.pawn);
		}

		public string DevRerollXeno(BountyHunter h)
		{
			if (h?.pawn == null) return "";
			string r = HunterGenerator.RerollXenotype(h.pawn);
			HunterGenerator.Outfit(h.pawn, h.tier);
			if (h.tier == HunterTier.Elite) HunterGenerator.EnsureElite(h.pawn);
			return r;
		}

		public void DevReplace(BountyHunter h)
		{
			if (h == null) return;
			int idx = hunters.IndexOf(h);
			if (idx < 0) return;
			if (h.borrowKind != 0)
			{
				Release(h, null);
			}
			Pawn old = h.pawn;
			hunters[idx] = HunterGenerator.Make(h.tier);
			if (old != null && !old.Spawned && Find.WorldPawns.Contains(old))
			{
				Find.WorldPawns.RemoveAndDiscardPawnViaGC(old);
			}
		}

		public void DevRerollAll()
		{
			foreach (BountyHunter h in hunters.ToList())
			{
				DevReplace(h);
			}
		}

		// ---------- hunters: periodic behaviour ----------
		private void HunterTick(int now)
		{
			FeudTick(now);
			for (int i = refillTicks.Count - 1; i >= 0; i--)
			{
				if (now >= refillTicks[i])
				{
					HunterTier t = (HunterTier)refillTiers[i];
					refillTiers.RemoveAt(i);
					refillTicks.RemoveAt(i);
					BountyHunter nh = HunterGenerator.Make(t);
					hunters.Add(nh);
					Say("A new " + nh.TierLabel.ToLower() + " bounty hunter, " + nh.pawn.LabelShortCap + ", has arrived in the sector.", MessageTypeDefOf.NeutralEvent);
				}
			}
			foreach (BountyHunter h in hunters.ToList())
			{
				Pawn p = h.pawn;
				if (p == null || p.Dead || p.Destroyed || p.Discarded || (p.Faction == Faction.OfPlayer && h.borrowKind == 0 && !IsRescuee(p)))
				{
					RemoveHunter(h, p != null && p.Dead && p.MapHeld != null);
					continue;
				}
				ChildCheck(h);
				if (Rand.Chance(1f / 6f)) h.rep++;
				HunterGenerator.ApplyRep(h);
				if (h.tier == HunterTier.Elite) HunterGenerator.EnsureElite(p);
				else if (h.tier == HunterTier.Skilled) HunterGenerator.EnsureSkilled(p);

				if (h.visitUntilTick > 0 && now > h.visitUntilTick + 15000 && (!p.Spawned || now > h.visitUntilTick + 2 * Day))
				{
					h.visitUntilTick = 0;
					GainRelation(h, 5);
					if (!p.Spawned && p.Faction != null)
					{
						p.SetFaction(null);
					}
					Say(p.LabelShortCap + " left your colony. Your relation improved (" + h.RelationLabel + ").", MessageTypeDefOf.PositiveEvent);
				}
				bool hunted = IsHunted(h);
				if (!hunted && h.visitUntilTick == 0 && h.borrowKind == 0 && p.Faction != null && !p.Spawned && !p.IsPrisoner)
				{
					p.SetFaction(null);
				}
				if (hunted || h.visitUntilTick > 0 || h.borrowKind != 0)
				{
					continue;
				}
				if (h.nextActionTick <= 0)
				{
					h.nextActionTick = now + NextActionDelay(h);
					continue;
				}
				if (now < h.nextActionTick)
				{
					continue;
				}
				h.nextActionTick = now + NextActionDelay(h);
				HunterAct(h);
			}
		}

		private static int NextActionDelay(BountyHunter h)
		{
			// the more hostile, the more often they get in your way
			float t = Mathf.Clamp01((BountyHunter.RelEnemy - h.relation) / 55f);
			if (h.relation > BountyHunter.RelEnemy) t = 0f;
			float days = Mathf.Lerp(Rand.Range(2.5f, 4.5f), Rand.Range(1f, 2f), t);
			return Mathf.RoundToInt(days * Day);
		}

		private static float SabotageChance(int rel)
		{
			if (rel > BountyHunter.RelEnemy) return 0f;
			return Mathf.Lerp(0.3f, 1f, Mathf.Clamp01((BountyHunter.RelEnemy - rel) / 55f));
		}

		private void HunterAct(BountyHunter h)
		{
			string name = h.pawn.LabelShortCap;
			int r = h.relation;
			if (r <= BountyHunter.RelEnemy)
			{
				// sabotage starts at Enemy (-25), more often and harder the lower it goes
				if (!Rand.Chance(SabotageChance(r))) return;
				bool nemesis = r <= BountyHunter.RelNemesis;
				List<BountyOffer> act = offers.Where(o => o.accepted && o.type != BountyType.Hunt).ToList();
				if (act.Count > 0 && Rand.Chance(nemesis ? 0.4f : 0.15f))
				{
					BountyOffer o = act.RandomElement();
					Find.LetterStack.ReceiveLetter("Contract stolen", name + " got to " + o.bossName + " first. The contract is gone.", LetterDefOf.NegativeEvent);
					RemoveOffer(o, true);
					return;
				}
				List<BountyOffer> avail = Available.ToList();
				if (avail.Count > 0)
				{
					BountyOffer o = avail.RandomElement();
					RemoveOffer(o, true);
					Say((nemesis ? "Your nemesis " : "Enemy hunter ") + name + " snatched the contract on " + o.bossName + ".", MessageTypeDefOf.NegativeEvent);
				}
				return;
			}
			if (r < BountyHunter.RelBuddy)
			{
				return; // Hostile / Neutral: no sabotage, no help
			}
			float tipChance = r >= BountyHunter.RelBest ? 0.8f : (r >= BountyHunter.RelFriend ? 0.7f : (r >= BountyHunter.RelAlly ? 0.6f : 0.45f));
			float tipMult = r >= BountyHunter.RelBest ? 1.6f : (r >= BountyHunter.RelFriend ? 1.5f : (r >= BountyHunter.RelAlly ? 1.35f : 1.2f));
			string who = r >= BountyHunter.RelBest ? "Your best friend " : (r >= BountyHunter.RelFriend ? "Your friend " : (r >= BountyHunter.RelAlly ? "Your ally " : "Your buddy "));
			if (Rand.Chance(tipChance) && AvailableCount < MaxSlots + 2 && TryAddOffer(tipMult, name))
			{
				Say(who + name + " passed you a lucrative tip.", MessageTypeDefOf.PositiveEvent);
			}
			if (r >= BountyHunter.RelAlly && Rand.Chance(r >= BountyHunter.RelBest ? 0.7f : 0.4f))
			{
				int silver = Mathf.Max(100, h.GiftCost / 2);
				Pay(silver);
				Say(who + name + " sent you " + silver + " silver as a share of the spoils.", MessageTypeDefOf.PositiveEvent);
			}
		}

		// ---------- hunters: borrowed (hired / helping / partner) ----------
		private List<Pawn> MakeGang(BountyHunter h, Faction f, int fixedCount = 0)
		{
			List<Pawn> gang = new List<Pawn>();
			if (!h.hasGang) return gang;
			PawnKindDef kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("Mercenary_Gunner") ?? PawnKindDefOf.Drifter;
			int n = fixedCount > 0 ? fixedCount : Rand.RangeInclusive(2, 4);
			for (int i = 0; i < n; i++)
			{
				try
				{
					Pawn g = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, f, PawnGenerationContext.NonPlayer,
						forceGenerateNewPawn: true, canGeneratePawnRelations: false));
					gang.Add(g);
				}
				catch (Exception e)
				{
					Log.Warning("[BountyHologram] gang member failed: " + e.Message);
				}
			}
			return gang;
		}

		/// <summary>Puts a hunter (and his gang, if he has one) under the player's control for a while.</summary>
		public bool Borrow(BountyHunter h, int kind, int durationTicks, Map map, bool viaPod)
		{
			if (h?.pawn == null || map == null) return false;
			Pawn p = h.pawn;
			if (Find.WorldPawns.Contains(p))
			{
				Find.WorldPawns.RemovePawn(p);
			}
			HunterGenerator.EnsureViolent(p);
			p.SetFaction(Faction.OfPlayer);
			p.workSettings?.EnableAndInitialize();
			List<Pawn> gang = kind == 1 ? new List<Pawn>() : MakeGang(h, Faction.OfPlayer, kind == 3 ? 3 : 0);
			Pawn kid = null;
			if (kind != 1 && h.ChildAlive && !h.child.Spawned && true)
			{
				kid = h.child;
				HunterGenerator.EnsureViolent(kid);
				if (Find.WorldPawns.Contains(kid)) Find.WorldPawns.RemovePawn(kid);
				kid.SetFaction(Faction.OfPlayer);
				kid.workSettings?.EnableAndInitialize();
				gang.Add(kid);
				h.childBorrowed = true;
			}
			foreach (Pawn g in gang)
			{
				g.workSettings?.EnableAndInitialize();
			}
			if (viaPod)
			{
				IntVec3 spot = DropCellFinder.TradeDropSpot(map);
				List<Thing> things = new List<Thing> { p };
				things.AddRange(gang.Cast<Thing>());
				DropPodUtility.DropThingsNear(spot, map, things, 110, false, false, true, false);
			}
			else
			{
				if (!SpawnAtEdge(p, map, Faction.OfPlayer))
				{
					return false;
				}
				foreach (Pawn g in gang)
				{
					GenSpawn.Spawn(g, CellFinder.RandomClosewalkCellNear(p.Position, map, 4), map);
				}
			}
			h.borrowKind = kind;
			h.borrowUntilTick = Find.TickManager.TicksGame + durationTicks;
			h.gang = gang;
			ApplyAllyBuff(h, p);
			foreach (Pawn g in gang) ApplyAllyBuff(h, g);
			return true;
		}

		/// <summary>Sends a borrowed hunter back to the world (and removes his temporary gang).</summary>
		public void Release(BountyHunter h, string why)
		{
			if (h == null) return;
			foreach (Pawn g in h.gang.ToList())
			{
				try
				{
					if (g == h.child)
					{
						ReleaseChild(h);
						continue;
					}
					if (g != null && !g.Destroyed)
					{
						g.GetCaravan()?.RemovePawn(g);
						g.Destroy();
					}
				}
				catch (Exception e)
				{
					Log.Warning("[BountyHologram] gang release: " + e.Message);
				}
			}
			h.gang.Clear();
			RemoveAllyBuff(h.pawn);
			if (h.child != null) RemoveAllyBuff(h.child);
			if (h.childBorrowed) ReleaseChild(h);
			Pawn p = h.pawn;
			h.borrowKind = 0;
			h.borrowUntilTick = 0;
			if (p == null || p.Dead || p.Destroyed) return;
			try
			{
				p.jobs?.StopAll();
				p.GetCaravan()?.RemovePawn(p);
				if (p.Spawned)
				{
					p.DeSpawn();
				}
				if (p.Faction != null)
				{
					p.SetFaction(null);
				}
				if (!Find.WorldPawns.Contains(p))
				{
					Find.WorldPawns.PassToWorld(p, PawnDiscardDecideMode.KeepForever);
				}
			}
			catch (Exception e)
			{
				Log.Warning("[BountyHologram] release failed: " + e.Message);
			}
			if (why != null)
			{
				Say(why, MessageTypeDefOf.NeutralEvent);
			}
		}

		private void BorrowTick(int now)
		{
			foreach (BountyHunter h in hunters.ToList())
			{
				if (h.borrowKind == 0 || h.pawn == null) continue;
				if (h.pawn.Dead)
				{
					Release(h, null);
					continue;
				}
				if (now >= h.borrowUntilTick)
				{
					string verb = h.borrowKind == 1 ? "Your hire period with " : "The help period of ";
					Release(h, verb + h.pawn.LabelShortCap + " has ended. He left with his gear" + (h.hasGang ? " and his gang." : "."));
				}
			}
		}

		// ---------- hunters: actions from the UI ----------
		public bool TryGift(BountyHunter h, out string reason)
		{
			reason = null;
			int now = Find.TickManager.TicksGame;
			if (now < h.lastGiftTick + 3 * Day)
			{
				reason = h.pawn.LabelShortCap + " was gifted recently. Wait " + (h.lastGiftTick + 3 * Day - now).ToStringTicksToPeriod() + ".";
				return false;
			}
			if (GiftHint(h) != null)
			{
				reason = GiftHint(h);
				return false;
			}
			Map map = Find.AnyPlayerHomeMap;
			if (map == null || !TradeUtility.ColonyHasEnoughSilver(map, h.GiftCost))
			{
				reason = "Not enough silver (" + h.GiftCost + " needed).";
				return false;
			}
			TradeUtility.LaunchSilver(map, h.GiftCost);
			GainRelation(h, 10, GiftCap(h));
			h.lastGiftTick = now;
			Messages.Message("You sent " + h.GiftCost + " silver to " + h.pawn.LabelShortCap + ". Relation: " + h.RelationLabel + ".", MessageTypeDefOf.PositiveEvent, false);
			return true;
		}

		public bool TryStartHunt(BountyHunter h, out string reason)
		{
			reason = null;
			if (h.relation >= BountyHunter.RelBuddy)
			{
				reason = "You cannot hunt someone you are on good terms with.";
				return false;
			}
			if (IsHunted(h))
			{
				reason = "You are already hunting " + h.pawn.LabelShortCap + ".";
				return false;
			}
			if (!IsFree(h))
			{
				reason = h.pawn.LabelShortCap + " is not reachable right now.";
				return false;
			}
			Map home = Find.AnyPlayerHomeMap;
			Faction faction = PickFaction();
			if (home == null || faction == null)
			{
				reason = "No hostile faction available to host the lair.";
				return false;
			}
			if (!TileFinder.TryFindNewSiteTile(out PlanetTile tile, home.Tile, 6 + ((int)h.tier) * 3, 20 + ((int)h.tier) * 8))
			{
				reason = "Could not find a location for the lair.";
				return false;
			}
			BountyOffer o = new BountyOffer
			{
				id = nextId++,
				type = BountyType.Hunt,
				tier = (int)h.tier + 1,
				payout = 0,
				tileId = tile,
				faction = faction,
				boss = h.pawn,
				bossName = h.pawn.LabelShortCap
			};
			offers.Add(o);
			if (!TryAccept(o, null, out reason))
			{
				offers.Remove(o);
				return false;
			}
			if (o.camp != null)
			{
				o.camp.solo = !h.hasGang;
			}
			h.relation = Mathf.Min(h.relation, BountyHunter.RelNemesis);
			return true;
		}

		public bool TryInvite(BountyHunter h, out string reason)
		{
			reason = null;
			int now = Find.TickManager.TicksGame;
			Map map = Find.AnyPlayerHomeMap;
			if (h.relation < BountyHunter.RelBuddy)
			{
				reason = "Needs relation Buddy (25) or better.";
				return false;
			}
			if (map == null || !IsFree(h))
			{
				reason = h.pawn.LabelShortCap + " is not available.";
				return false;
			}
			if (now < h.lastInviteTick + 10 * Day)
			{
				reason = "Wait " + (h.lastInviteTick + 10 * Day - now).ToStringTicksToPeriod() + " before inviting again.";
				return false;
			}
			Faction vf = Find.FactionManager.AllFactionsListForReading.Where(f => !f.IsPlayer && !f.Hidden && !f.defeated && f.def.humanlikeFaction && !f.HostileTo(Faction.OfPlayer)).FirstOrDefault();
			if (vf == null)
			{
				reason = "No friendly faction available to carry the visit.";
				return false;
			}
			Pawn p = h.pawn;
			if (!SpawnAtEdge(p, map, vf))
			{
				reason = "Could not find an entry point.";
				return false;
			}
			IntVec3 chill = DropCellFinder.TradeDropSpot(map);
			int duration = 3 * Day;
			VisitUtil.MakeVisitLord(vf, chill, duration, map, p);
			h.visitUntilTick = now + duration;
			h.lastInviteTick = now;
			Messages.Message(p.LabelShortCap + " arrives for a visit (" + h.TierLabel.ToLower() + " bounty hunter).", p, MessageTypeDefOf.PositiveEvent, false);
			return true;
		}

		public bool TryHire(BountyHunter h, out string reason)
		{
			reason = null;
			Map map = Find.AnyPlayerHomeMap;
			if (h.relation < BountyHunter.RelBuddy)
			{
				reason = "Needs relation Buddy (25) or better.";
				return false;
			}
			if (map == null || !IsFree(h))
			{
				reason = h.pawn.LabelShortCap + " is not available.";
				return false;
			}
			if (!TradeUtility.ColonyHasEnoughSilver(map, h.HireCost))
			{
				reason = "Not enough silver (" + h.HireCost + " needed).";
				return false;
			}
			TradeUtility.LaunchSilver(map, h.HireCost);
			if (!Borrow(h, 1, 10 * Day, map, true))
			{
				reason = "Could not bring him in.";
				return false;
			}
			Find.LetterStack.ReceiveLetter("Hunter hired", h.pawn.LabelShortCap + " is yours for 10 days. He arrives by drop pod with all his gear.", LetterDefOf.PositiveEvent, h.pawn);
			return true;
		}

		public bool TryRecruit(BountyHunter h, out string reason)
		{
			reason = null;
			if (!RecruitEnabled)
			{
				reason = "Recruiting is disabled for now. Hire hunters instead.";
				return false;
			}
			Map map = Find.AnyPlayerHomeMap;
			if (h.relation < BountyHunter.RelAlly)
			{
				reason = "Needs relation Ally.";
				return false;
			}
			if (map == null || !IsFree(h))
			{
				reason = h.pawn.LabelShortCap + " is not available.";
				return false;
			}
			if (!TradeUtility.ColonyHasEnoughSilver(map, h.RecruitCost))
			{
				reason = "Not enough silver (" + h.RecruitCost + " needed).";
				return false;
			}
			TradeUtility.LaunchSilver(map, h.RecruitCost);
			Pawn p = h.pawn;
			if (Find.WorldPawns.Contains(p))
			{
				Find.WorldPawns.RemovePawn(p);
			}
			p.SetFaction(Faction.OfPlayer);
			p.workSettings?.EnableAndInitialize();
			IntVec3 spot = DropCellFinder.TradeDropSpot(map);
			DropPodUtility.DropThingsNear(spot, map, new List<Thing> { p }, 110, false, false, true, false);
			RemoveHunter(h);
			Find.LetterStack.ReceiveLetter("Hunter recruited", p.LabelShortCap + " has joined your colony. Their gear came with them.", LetterDefOf.PositiveEvent, p);
			return true;
		}

		// ---------- raids: friendly hunters come to help ----------
		private static float HelpChance(int rel)
		{
			if (rel >= BountyHunter.RelBest) return 1f;
			if (rel >= BountyHunter.RelFriend) return 0.7f;
			if (rel >= BountyHunter.RelAlly) return 0.4f;
			if (rel >= BountyHunter.RelBuddy) return 0.15f;
			return 0f;
		}

		private void RaidHelpCheck(int now)
		{
			foreach (Map map in Find.Maps.Where(m => m.IsPlayerHome).ToList())
			{
				int hostile = map.mapPawns.AllPawnsSpawned.Count(p => p.Faction != null && p.Faction.HostileTo(Faction.OfPlayer) && !p.Downed && !p.Dead
					&& (p.RaceProps.Humanlike || p.RaceProps.IsMechanoid));
				if (hostile >= 4)
				{
					if (raidMaps.Add(map.uniqueID) && now >= lastHelpTick + Day)
					{
						SendHelp(map, now);
					}
				}
				else if (hostile == 0)
				{
					raidMaps.Remove(map.uniqueID);
				}
			}
		}

		private void SendHelp(Map map, int now)
		{
			int sent = 0;
			foreach (BountyHunter h in hunters.Where(x => x.relation >= BountyHunter.RelBuddy && IsFree(x)).InRandomOrder().ToList())
			{
				if (sent >= 3) break;
				if (!Rand.Chance(HelpChance(h.relation))) continue;
				if (Borrow(h, 2, 2 * Day, map, true))
				{
					sent++;
					string gangText = h.gang.Count > 0 ? " with " + h.gang.Count + " of his gang" : "";
					Find.LetterStack.ReceiveLetter("A friend is dropping in", h.pawn.LabelShortCap + " (" + h.RelationLabel + ") heard about the attack and drops in" + gangText + ". You control them for 2 days. Release them anytime in the Hunters tab.", LetterDefOf.PositiveEvent, h.pawn);
				}
			}
			if (sent > 0)
			{
				lastHelpTick = now;
			}
		}

		// ---------- offers ----------
		public void EnsureStartOffers(Map map)
		{
			if (map == null || AvailableCount >= 10)
			{
				return;
			}
			int guard = 0;
			while (AvailableCount < 10 && guard++ < 20)
			{
				TryAddOffer();
			}
			if (nextOfferTick < 0)
			{
				nextOfferTick = Find.TickManager.TicksGame + Rand.RangeInclusive(Day * 3 / 4, Day * 3 / 2);
			}
		}

		/// <summary>Easy contracts are the most common, very hard ones are rare. What you can see is limited by your rank.</summary>
		private int RollTier()
		{
			int max = MaxTier;
			float total = 0f;
			for (int t = 1; t <= max; t++) total += (max - t + 2);
			float roll = Rand.Range(0f, total);
			for (int t = 1; t <= max; t++)
			{
				roll -= (max - t + 2);
				if (roll <= 0f) return t;
			}
			return 1;
		}

		private static readonly float[] ReserveChanceByTier = { 0f, 0.25f, 0.38f, 0.52f, 0.66f, 0.8f };

		/// <summary>Better contracts are more often already reserved by a hunter; harder ones by stronger hunters.</summary>
		private Pawn PickReserver(BountyOffer o)
		{
			float chance = ReserveChanceByTier[Mathf.Clamp(o.tier, 1, 5)];
			if (o.premium) chance = Mathf.Min(0.97f, chance + 0.3f);
			if (!Rand.Chance(chance)) return null;
			HunterTier want = o.tier <= 2 ? HunterTier.Average : (o.tier == 3 ? HunterTier.Skilled : HunterTier.Elite);
			List<BountyHunter> cands = hunters.Where(h => IsFree(h) && h.pawn != o.boss && offers.Count(x => x.reservedBy == h.pawn) < 2).ToList();
			if (cands.Count == 0) return null;
			// prefer hunters of a fitting tier, but anyone can end up reserving
			List<BountyHunter> fitting = cands.Where(h => Mathf.Abs((int)h.tier - (int)want) <= (o.premium ? 0 : 1)).ToList();
			if (fitting.Count == 0) fitting = cands;
			return fitting.RandomElement().pawn;
		}

		private BountyType RollType(int tier)
		{
			bool hack = DefDatabase<ThingDef>.GetNamedSilentFail("BH_HackTerminal") != null;
			bool sab = DefDatabase<ThingDef>.GetNamedSilentFail("BH_SabotageTarget") != null;
			List<KeyValuePair<BountyType, float>> w = new List<KeyValuePair<BountyType, float>>
			{
				new KeyValuePair<BountyType, float>(BountyType.Kill, 26f),
				new KeyValuePair<BountyType, float>(BountyType.Capture, 14f),
				new KeyValuePair<BountyType, float>(BountyType.Retrieve, 16f),
				new KeyValuePair<BountyType, float>(BountyType.Raze, 12f)
			};
			if (sab) w.Add(new KeyValuePair<BountyType, float>(BountyType.Sabotage, 14f));
			if (hack) w.Add(new KeyValuePair<BountyType, float>(BountyType.Hack, 12f));
			w.Add(new KeyValuePair<BountyType, float>(BountyType.Rescue, 12f));
			w.Add(new KeyValuePair<BountyType, float>(BountyType.Cull, 11f));
			if (sab) w.Add(new KeyValuePair<BountyType, float>(BountyType.Demolish, 10f));
			if (tier >= 3) w.Add(new KeyValuePair<BountyType, float>(BountyType.Duel, 9f));
			w.Add(new KeyValuePair<BountyType, float>(BountyType.Ambush, 10f));
			w.Add(new KeyValuePair<BountyType, float>(BountyType.Reinforce, 8f));
			if (hunters.Any(h => IsFree(h) && !offers.Any(x => x.reservedBy == h.pawn))) w.Add(new KeyValuePair<BountyType, float>(BountyType.Breakout, 8f));
			if (sab) w.Add(new KeyValuePair<BountyType, float>(BountyType.Defend, 9f));
			if (DefDatabase<ThingDef>.GetNamedSilentFail("BH_ExtractionBeacon") != null) w.Add(new KeyValuePair<BountyType, float>(BountyType.Escort, 9f));
			if (tier >= 2) w.Add(new KeyValuePair<BountyType, float>(BountyType.Assassinate, 10f));
			if (tier >= 3) w.Add(new KeyValuePair<BountyType, float>(BountyType.Exchange, 7f));
			float total = w.Sum(x => x.Value);
			float roll = Rand.Range(0f, total);
			foreach (KeyValuePair<BountyType, float> kv in w)
			{
				roll -= kv.Value;
				if (roll <= 0f) return kv.Key;
			}
			return BountyType.Kill;
		}

		public bool TryAddOffer(float payoutMult = 1f, string tipFrom = null)
		{
			Map home = Find.AnyPlayerHomeMap;
			if (home == null)
			{
				return false;
			}
			Faction faction = PickFaction();
			if (faction == null)
			{
				return false;
			}
			int tier = RollTier();
			int minDist = 4 + tier * 2;
			int maxDist = 10 + tier * 7;
			if (!TileFinder.TryFindNewSiteTile(out PlanetTile tile, home.Tile, minDist, maxDist))
			{
				return false;
			}
			BountyType type = RollType(tier);
			BountyOffer o = new BountyOffer
			{
				id = nextId++,
				type = type,
				tier = tier,
				tileId = tile,
				faction = faction,
				expireTick = Find.TickManager.TicksGame + Rand.RangeInclusive(6 * Day, 10 * Day),
				tipFrom = tipFrom
			};
			float typeMult = 1f;
			switch (type)
			{
				case BountyType.Kill:
				case BountyType.Capture:
				case BountyType.Duel:
				case BountyType.Assassinate:
				case BountyType.Exchange:
				{
					PawnKindDef kind = faction.RandomPawnKind();
					if (kind == null)
					{
						return false;
					}
					Pawn boss = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, faction, PawnGenerationContext.NonPlayer,
						forceGenerateNewPawn: true, canGeneratePawnRelations: false));
					Find.WorldPawns.PassToWorld(boss, PawnDiscardDecideMode.KeepForever);
					o.boss = boss;
					o.bossName = boss.LabelShortCap;
					typeMult = type == BountyType.Capture ? 1.5f : (type == BountyType.Duel ? 1.6f : (type == BountyType.Exchange ? 1.7f : (type == BountyType.Assassinate ? 1.3f : 1f)));
					break;
				}
				case BountyType.Retrieve:
				{
					string[] defs = tier == 1 ? new[] { "Gold" } : (tier == 2 ? new[] { "Plasteel", "Gold" } : (tier == 3 ? new[] { "ComponentSpacer", "Plasteel" } : new[] { "MedicineUltratech", "ComponentSpacer" }));
					ThingDef d = null;
					foreach (string dn in defs.InRandomOrder())
					{
						d = DefDatabase<ThingDef>.GetNamedSilentFail(dn);
						if (d != null) break;
					}
					if (d == null) d = ThingDefOf.Gold;
					o.cargoDefName = d.defName;
					o.cargoCount = d == ThingDefOf.Gold ? 40 + tier * 30 : (d.defName == "Plasteel" ? 100 + tier * 50 : 5 + tier * 3);
					o.bossName = "Stolen " + d.label;
					typeMult = 1f;
					break;
				}
				case BountyType.Sabotage:
					o.bossName = new[] { "Weapons cache", "Fuel depot", "Comms relay", "Ammo dump" }.RandomElement();
					typeMult = 1.1f;
					break;
				case BountyType.Rescue:
					o.bossName = new[] { "Kidnapped courier", "Captive engineer", "Hostage trader", "Captive medic" }.RandomElement();
					typeMult = 1.15f;
					break;
				case BountyType.Cull:
					o.bossName = new[] { "Maddened pack", "Manhunter herd", "Rampaging beasts" }.RandomElement();
					typeMult = 0.9f;
					break;
				case BountyType.Demolish:
					o.bossName = "Supply depots";
					typeMult = 1.25f;
					break;
				case BountyType.Reinforce:
					o.bossName = new[] { "Strikers under fire", "Besieged strike team", "Pinned-down squad" }.RandomElement();
					o.expireTick = Find.TickManager.TicksGame + Rand.RangeInclusive(Day, 2 * Day);
					typeMult = 1.4f;
					break;
				case BountyType.Breakout:
				{
					BountyHunter ch = hunters.Where(x => IsFree(x) && !offers.Any(y => y.reservedBy == x.pawn)).RandomElementWithFallback();
					if (ch == null)
					{
						return false;
					}
					o.boss = ch.pawn;
					o.bossName = "Captured hunter " + ch.pawn.LabelShortCap;
					typeMult = 1.3f;
					break;
				}
				case BountyType.Ambush:
					o.bossName = new[] { "Supply convoy", "Armed caravan", "Courier column" }.RandomElement();
					typeMult = 1.2f;
					break;
				case BountyType.Defend:
					o.bossName = new[] { "Client's cache", "Supply drop", "Mining outpost" }.RandomElement();
					typeMult = 1.3f;
					break;
				case BountyType.Escort:
					o.bossName = new[] { "VIP envoy", "Defecting engineer", "Witness" }.RandomElement();
					typeMult = 1.3f;
					break;
				case BountyType.Hack:
					o.bossName = "Data terminal";
					typeMult = 1.2f;
					break;
				default:
					o.bossName = faction.Name + " hideout";
					typeMult = 1.3f;
					break;
			}
			o.premium = Rand.Chance(0.15f);
			o.payout = RollPayout(tier);
			float mult = typeMult * payoutMult * (o.premium ? (BHMod.Settings != null ? BHMod.Settings.premiumMult : 1.5f) : 1f) * (BHMod.Settings != null ? BHMod.Settings.payoutMult : 1f);
			if (mult != 1f)
			{
				o.payout = Mathf.RoundToInt(o.payout * mult / 10f) * 10;
			}
			if (tipFrom == null)
			{
				o.reservedBy = PickReserver(o);
			}
			offers.Add(o);
			return true;
		}

		private static int RollPayout(int tier)
		{
			int min, max;
			switch (tier)
			{
				case 1: min = 300; max = 600; break;
				case 2: min = 700; max = 1200; break;
				case 3: min = 1300; max = 2000; break;
				case 4: min = 2000; max = 3000; break;
				default: min = 3200; max = 4800; break;
			}
			return Mathf.RoundToInt(Rand.Range(min, max) / 10f) * 10;
		}

		private void RemoveOffer(BountyOffer o, bool discardBoss)
		{
			offers.Remove(o);
			if (o.camp != null && o.camp.rescueContact && o.camp.captive != null && o.camp.captive.Faction == Faction.OfPlayer)
			{
				ReleaseRescuee(o.camp.captive, o.type == BountyType.Breakout);
			}
			if (o.type == BountyType.Hunt || o.type == BountyType.Breakout)
			{
				discardBoss = false;
			}
			if (o.camp != null && !o.camp.Destroyed)
			{
				o.camp.released = true;
				o.camp.boss = null;
				if (!o.camp.HasMap)
				{
					o.camp.Destroy();
				}
			}
			if (discardBoss && o.boss != null && !o.boss.Dead && Find.WorldPawns.Contains(o.boss))
			{
				Find.WorldPawns.RemoveAndDiscardPawnViaGC(o.boss);
			}
		}

		// ---------- accepting ----------
		public bool TryAccept(BountyOffer o, BountyHunter partner, out string reason)
		{
			reason = null;
			if (ActiveCount >= MaxActive)
			{
				reason = "You already have the maximum number of active contracts (" + MaxActive + ").";
				return false;
			}
			int tile = o.tileId;
			if (Find.WorldObjects.AnyWorldObjectAt(tile))
			{
				Map home = Find.AnyPlayerHomeMap;
				if (home == null || !TileFinder.TryFindNewSiteTile(out PlanetTile t, home.Tile, 5, 30))
				{
					reason = "Could not find a location for the camp.";
					return false;
				}
				tile = t;
				o.tileId = tile;
			}
			BountyCamp camp = (BountyCamp)WorldObjectMaker.MakeWorldObject(DefDatabase<WorldObjectDef>.GetNamed("BH_BountyCamp"));
			camp.SetFaction(o.faction);
			camp.Tile = tile;
			camp.boss = (o.UsesBoss || o.type == BountyType.Exchange) ? o.boss : null;
			camp.kind = (int)o.type;
			camp.tier = o.tier;
			if (o.type == BountyType.Breakout) camp.hunterCaptive = o.boss;
			camp.solo = o.type == BountyType.Duel || o.type == BountyType.Cull;
			camp.cargoDefName = o.cargoDefName;
			camp.cargoCount = o.cargoCount;
			camp.Name = "Hideout: " + o.bossName;
			Find.WorldObjects.Add(camp);
			o.camp = camp;
			o.accepted = true;
			int now = Find.TickManager.TicksGame;
			o.acceptedTick = now;
			o.missionDeadlineTick = now + o.DeadlineDays * Day;
			if (partner != null)
			{
				o.partner = partner.pawn;
				o.partnerShare = Mathf.Lerp(0.5f, 0.25f, Mathf.InverseLerp(25f, 100f, partner.relation));
			}
			foreach (BountyHunter hx in hunters)
			{
				hx.rep += 2 + o.tier;
				// you are eating into their market
				if (o.tier >= 3 && hx.relation < BountyHunter.RelBuddy && hx.relation > BountyHunter.RelEnemy && hx.borrowKind == 0 && Rand.Chance(0.5f))
				{
					hx.relation -= 1;
				}
			}
			Messages.Message("Contract accepted: " + o.bossName + ". The hideout is marked on the world map." + (o.partner != null ? " " + o.partner.LabelShortCap + " joins you and takes " + Mathf.RoundToInt(o.partnerShare * 100f) + "% of the reward." : ""), camp, MessageTypeDefOf.PositiveEvent, false);
			return true;
		}

		public bool TryAskToJoin(BountyOffer o, out string reason)
		{
			reason = null;
			BountyHunter h = HunterOf(o.reservedBy);
			if (h == null || !IsFree(h))
			{
				o.reservedBy = null;
				reason = "The hunter is no longer available.";
				return false;
			}
			if (h.relation < BountyHunter.RelBuddy)
			{
				reason = h.pawn.LabelShortCap + " won't share with you (needs relation Buddy, 25+).";
				return false;
			}
			if (!TryAccept(o, h, out reason))
			{
				return false;
			}
			o.reservedBy = null;
			o.partnerShare = 1f - BountyOffer.PlayerCut(h.relation);
			Say("You join " + h.pawn.LabelShortCap + "'s contract and get " + Mathf.RoundToInt(BountyOffer.PlayerCut(h.relation) * 100f) + "% of the reward.", MessageTypeDefOf.PositiveEvent);
			h.rep += 5;
			return true;
		}

		public bool TryTakeAnyway(BountyOffer o, out string reason)
		{
			reason = null;
			Pawn rp = o.reservedBy;
			BountyHunter h = HunterOf(rp);
			if (!TryAccept(o, null, out reason))
			{
				return false;
			}
			o.reservedBy = null;
			if (h != null)
			{
				o.skirmishBy = rp;
				h.relation = Mathf.Clamp(h.relation - (h.relation >= BountyHunter.RelBuddy ? 25 : 12), -100, 100);
				Messages.Message(h.pawn.LabelShortCap + " will not be happy. Expect him on site. Relation: " + h.RelationLabel + ".", MessageTypeDefOf.NegativeEvent, false);
			}
			return true;
		}

		/// <summary>Dropping a contract right after accepting it is free. Dropping it later costs reputation.</summary>
		public void Abandon(BountyOffer o)
		{
			int now = Find.TickManager.TicksGame;
			contractsAbandoned++;
			AddHistory("Dropped: " + o.Title + ".");
			if (now - o.acceptedTick > 2 * Day)
			{
				AddRep(-10);
				Say("Contract dropped. Reputation -10.", MessageTypeDefOf.NegativeEvent);
			}
			else
			{
				Say("Contract dropped (no penalty within 2 days of accepting).", MessageTypeDefOf.NeutralEvent);
			}
			RemoveOffer(o, discardBoss: true);
		}

		// ---------- mission progress ----------
		private void CheckMission(BountyOffer o, int now)
		{
			BountyCamp camp = o.camp;
			Pawn boss = o.boss;

			if (o.type == BountyType.Duel) DuelCheck(o);
			AlarmCheck(o, camp);

			if (o.UsesBoss)
			{
				if (boss == null || (boss.Destroyed && !boss.Dead))
				{
					Fail(o, "The target vanished without a trace.", 0);
					return;
				}
				if (o.type == BountyType.Hunt)
				{
					if (boss.Dead || boss.IsPrisonerOfColony)
					{
						Succeed(o);
						return;
					}
				}
				else if (o.type == BountyType.Kill || o.type == BountyType.Duel || o.type == BountyType.Assassinate)
				{
					if (boss.Dead)
					{
						Succeed(o);
						return;
					}
				}
				else
				{
					if (boss.Dead)
					{
						Fail(o, "The target died, but the contract required a live capture.");
						return;
					}
					if (boss.IsPrisonerOfColony)
					{
						Succeed(o);
						return;
					}
				}
			}
			else if (camp != null)
			{
				switch (o.type)
				{
					case BountyType.Retrieve:
						if (camp.objectivePlaced)
						{
							Thing c = camp.cargo;
							if (c == null || c.Destroyed)
							{
								Fail(o, "The cargo was destroyed.");
								return;
							}
							Map held = c.MapHeld;
							if (held != null && held.IsPlayerHome)
							{
								Succeed(o);
								return;
							}
						}
						break;
					case BountyType.Sabotage:
						if (camp.objectivePlaced && camp.target != null && camp.target.Destroyed)
						{
							Succeed(o);
							return;
						}
						break;
					case BountyType.Hack:
						if (camp.objectivePlaced && camp.target != null)
						{
							if (camp.target.Destroyed)
							{
								Fail(o, "The terminal was destroyed and the data is lost.");
								return;
							}
							Building_HackTerminal hk = camp.target as Building_HackTerminal;
							if (hk != null && hk.hacked)
							{
								Succeed(o);
								return;
							}
						}
						break;
					case BountyType.Ambush:
						if (camp.objectivePlaced && camp.ConvoyEscaped)
						{
							Fail(o, "Part of the convoy got away.");
							return;
						}
						if (camp.objectivePlaced && camp.ConvoyDone)
						{
							Succeed(o);
							return;
						}
						break;
					case BountyType.Defend:
						if (camp.objectivePlaced)
						{
							if (camp.target == null || camp.target.Destroyed)
							{
								Fail(o, "The cache was destroyed.");
								return;
							}
							if (camp.defendDone)
							{
								Succeed(o);
								return;
							}
						}
						break;
					case BountyType.Escort:
						if (camp.objectivePlaced && camp.vip != null)
						{
							if (camp.vip.Dead || camp.vip.Destroyed)
							{
								Fail(o, "The VIP died.");
								return;
							}
							bool atBeacon = camp.beacon != null && camp.vip.Spawned && camp.vip.Position.DistanceTo(camp.beacon.Position) < 7f;
							if (atBeacon)
							{
								int tnow = Find.TickManager.TicksGame;
								if (camp.extractStartTick < 0)
								{
									camp.extractStartTick = tnow;
									Messages.Message("The VIP reached the beacon. Extraction signal sent: hold the position until the ship arrives!", camp.vip, MessageTypeDefOf.NeutralEvent, false);
								}
								if (!camp.extractWaveDone && tnow - camp.extractStartTick >= 250 && camp.HasMap)
								{
									camp.extractWaveDone = true;
									camp.SpawnKillSquad(camp.Map, 200f + camp.tier * 260f, "The extraction signal drew attackers! Protect the VIP!");
								}
								if (tnow - camp.extractStartTick >= BountyCamp.ExtractTicks)
								{
									Pawn v = camp.vip;
									v.DeSpawn();
									v.SetFaction(null);
									Find.WorldPawns.PassToWorld(v, PawnDiscardDecideMode.Discard);
									Succeed(o);
									return;
								}
							}
							else if (camp.extractStartTick >= 0)
							{
								camp.extractStartTick = -1;
								Messages.Message("The VIP left the beacon. Extraction cancelled, bring him back.", camp.vip, MessageTypeDefOf.NegativeEvent, false);
							}
						}
						break;
					case BountyType.Exchange:
						if (camp.objectivePlaced)
						{
							Pawn xb = camp.boss ?? o.boss;
							Pawn xc = camp.captive;
							if (xc == null || xc.Dead || xc.Destroyed)
							{
								Fail(o, "The hostage did not survive.");
								return;
							}
							if (o.boss != null && o.boss.Dead)
							{
								Fail(o, "The leader died, but the client needed him alive.");
								return;
							}
							bool hostageHome = xc.Faction == Faction.OfPlayer || xc.IsPrisonerOfColony || (xc.MapHeld != null && xc.MapHeld.IsPlayerHome);
							if (hostageHome && o.boss != null && o.boss.IsPrisonerOfColony)
							{
								Succeed(o);
								return;
							}
						}
						break;
					case BountyType.Reinforce:
						if (camp.defeated)
						{
							Succeed(o);
							return;
						}
						break;
					case BountyType.Breakout:
					case BountyType.Rescue:
						if (camp.objectivePlaced)
						{
							Pawn cp = camp.captive;
							if (cp == null || cp.Destroyed || cp.Dead)
							{
								Fail(o, "The captive did not survive.");
								return;
							}
							if (RescueProgress(o, camp, cp)) return;
						}
						break;
					case BountyType.Cull:
						if (camp.objectivePlaced && camp.herd.Count > 0 && !camp.HerdAlive)
						{
							Succeed(o);
							return;
						}
						break;
					case BountyType.Demolish:
						if (camp.objectivePlaced && camp.targets.Count > 0 && camp.targets.All(x => x == null || x.Destroyed))
						{
							Succeed(o);
							return;
						}
						break;
					case BountyType.Raze:
						if (camp.defeated)
						{
							Succeed(o);
							return;
						}
						break;
				}
			}
			if (now >= o.missionDeadlineTick)
			{
				Fail(o, "The contract deadline has passed.");
			}
		}

		// ---------- hunters turning up on the mission map ----------
		private static float EncounterChance(int rel)
		{
			if (rel <= BountyHunter.RelNemesis) return 0.8f;
			if (rel <= BountyHunter.RelEnemy) return Mathf.Lerp(0.3f, 0.8f, (BountyHunter.RelEnemy - rel) / 55f);
			if (rel <= BountyHunter.RelHostile) return 0.12f;
			return 0f;
		}

		private void SpawnHostileHunter(BountyHunter h, Map map, Faction camp, string label, string text, BountyOffer o = null, bool personal = false)
		{
			Pawn p = h.pawn;
			// rival hunters fight for themselves: hostile to you AND to the target's people
			Faction f = GuildFaction() ?? camp;
			// a rival comes in from the other side, away from you and from the target
			List<IntVec3> avoid = null;
			if (!personal)
			{
				avoid = new List<IntVec3>();
				List<Pawn> cols = map.mapPawns.FreeColonistsSpawned;
				if (cols.Count > 0) avoid.Add(new IntVec3(cols.Sum(c => c.Position.x) / cols.Count, 0, cols.Sum(c => c.Position.z) / cols.Count));
				avoid.Add(o != null && o.boss != null && o.boss.Spawned ? o.boss.Position : map.Center);
			}
			if (f == null || !SpawnAtEdge(p, map, f, avoid))
			{
				return;
			}
			List<Pawn> squad = new List<Pawn> { p };
			string crew = AddCrew(h, map, f, squad);
			if (crew.Length > 0) text += "\n" + crew;
			HunterLord(f, map, squad, o, personal);
			if (!personal && f != camp) text += "\nHe is after the target too, and hostile to the target's people as well. Expect a three-way fight.";
			Find.LetterStack.ReceiveLetter(label, text + "\nShooting " + h.ShootingLevel + ", " + h.WeaponLabel + ".", LetterDefOf.ThreatBig, p);
		}

		private void SpawnLurker(BountyHunter h, Map map, Faction f)
		{
			Pawn p = h.pawn;
			if (f == null)
			{
				return;
			}
			IntVec3 cell = FarCell(map);
			if (Find.WorldPawns.Contains(p))
			{
				Find.WorldPawns.RemovePawn(p);
			}
			if (p.Faction != f)
			{
				p.SetFaction(f);
			}
			GenSpawn.Spawn(p, cell, map);
			List<Pawn> lurkers = new List<Pawn> { p };
			string lcrew = AddCrew(h, map, f, lurkers);
			LordMaker.MakeNewLord(f, new LordJob_DefendPoint(cell, (float?)4f, (float?)14f), map, lurkers);
			Find.LetterStack.ReceiveLetter("A hostile hunter lurks nearby", p.LabelShortCap + " (" + h.RelationLabel + ") is standing watch nearby" + (lcrew.Length > 0 ? " with his people" : "") + ". He will not attack unless you get close. Keep your distance." + (lcrew.Length > 0 ? "\n" + lcrew : ""), LetterDefOf.NeutralEvent, p);
		}

		/// <summary>The partner you took the contract with arrives right after your colonists do.</summary>
		private void PartnerArrival(BountyOffer o)
		{
			if (o.partner == null || o.partnerArrived || o.camp == null || !o.camp.HasMap) return;
			Map map = o.camp.Map;
			if (!ColonistsOn(map)) return;
			o.partnerArrived = true;
			BountyHunter ph = HunterOf(o.partner);
			if (ph == null)
			{
				Say("Your partner could not be found and will not join.", MessageTypeDefOf.NegativeEvent);
				return;
			}
			try
			{
				if (!IsFreeExcept(ph, o))
				{
					Say(ph.pawn.LabelShortCap + " is busy and cannot join you right now.", MessageTypeDefOf.NegativeEvent);
					return;
				}
				if (Borrow(ph, 3, 2 * Day, map, false))
				{
					int extra = ph.gang.Count - (ph.childBorrowed ? 1 : 0);
					Find.LetterStack.ReceiveLetter("Your partner arrives", ph.pawn.LabelShortCap + " joins the assault" + (ph.childBorrowed ? " with his protege" : "") + (extra > 0 ? " and " + extra + " of his gang" : "") + ". You control them for 2 days. Release them anytime in the Hunters tab.", LetterDefOf.PositiveEvent, ph.pawn);
				}
				else
				{
					Say(ph.pawn.LabelShortCap + " could not reach the site.", MessageTypeDefOf.NegativeEvent);
				}
			}
			catch (Exception e)
			{
				Log.Error("[BountyHologram] partner arrival failed: " + e);
				try { Release(ph, null); } catch (Exception) { }
			}
		}

		private void EncounterCheck(BountyOffer o, int now)
		{
			if (o.camp == null || !o.camp.HasMap)
			{
				return;
			}
			Map map = o.camp.Map;
			if (!ColonistsOn(map))
			{
				o.encounterTick = 0;
				return;
			}
			PartnerArrival(o);
			if (o.encounterTick == 0)
			{
				o.encounterTick = now + Rand.RangeInclusive(2500, 6000);
				return;
			}
			if (now < o.encounterTick)
			{
				return;
			}
			if (!o.encounterDone)
			{
				o.encounterDone = true;
				Faction f = o.camp.Faction ?? PickFaction();
				int count = 0;
				foreach (BountyHunter h in hunters.Where(x => x.relation <= BountyHunter.RelHostile && IsFree(x) && x.pawn != o.boss).InRandomOrder().ToList())
				{
					if (count >= 2) break;
					if (!Rand.Chance(EncounterChance(h.relation))) continue;
					count++;
					if (h.relation <= BountyHunter.RelEnemy)
					{
						string who = h.relation <= BountyHunter.RelNemesis ? "Your nemesis " : "Enemy hunter ";
						SpawnHostileHunter(h, map, f, h.relation <= BountyHunter.RelNemesis ? "Your nemesis found you" : "An enemy hunter shows up", who + h.pawn.LabelShortCap + " heard about your contract on " + o.bossName + (h.relation <= BountyHunter.RelNemesis ? " and is coming for you." : " and wants the bounty for himself."), o, h.relation <= BountyHunter.RelNemesis);
					}
					else
					{
						SpawnLurker(h, map, f);
					}
				}
			}
			// you took a contract another hunter had reserved: he (and his gang) are here to fight you for it
			if (o.skirmishBy != null && !o.skirmishDone)
			{
				o.skirmishDone = true;
				BountyHunter sh = HunterOf(o.skirmishBy);
				Faction sf = o.camp.Faction ?? PickFaction();
				if (sh != null && IsFree(sh) && sf != null)
				{
					SpawnHostileHunter(sh, map, sf, "The hunter you cut off", sh.pawn.LabelShortCap + " had reserved the contract on " + o.bossName + ", and you took it anyway. He has come to take it from you.", o, false);
				}
			}
		}

		// ---------- results ----------
		private void Succeed(BountyOffer o)
		{
			if (o.type == BountyType.Hunt)
			{
				int hrep = 20 + o.tier * 15;
				AddRep(hrep);
				BountyHunter hh = hunters.FirstOrDefault(x => x.pawn == o.boss);
				if (hh != null)
				{
					RemoveHunter(hh, true);
				}
				string how = o.boss.Dead ? "Hunter " + o.bossName + " is dead. Loot his corpse for his gear." : "Hunter " + o.bossName + " is your prisoner. Recruit or ransom him.";
				Find.LetterStack.ReceiveLetter("Hunter taken down", how + "\nReputation +" + hrep + ".", LetterDefOf.PositiveEvent);
				RemoveOffer(o, discardBoss: false);
				return;
			}
			int rep = 15 + o.tier * 10 + (o.type == BountyType.Capture ? 10 : 0);
			AddRep(rep);
			int pay = o.Share;
			bool honour = o.type == BountyType.Duel && o.camp != null && !o.camp.duelCrowded;
			if (honour) pay = Mathf.RoundToInt(pay * 1.5f);
			Pay(pay);
			totalEarned += pay;
			bestPayout = Mathf.Max(bestPayout, pay);
			doneByType[(int)o.type]++;
			AddHistory("Completed: " + o.Title + " (" + o.DifficultyLabel + ", +" + pay + " silver).");
			string text = "Contract completed: " + o.bossName + " (" + o.TypeLabel + ").\nReward: " + pay + " silver (delivered by drop pod)" + (o.partner != null ? ", split with " + o.partner.LabelShortCap : "") + ".\nReputation +" + rep + "." + (honour ? "\nHonourable duel: +50% reward." : "");
			if (o.partner != null)
			{
				BountyHunter ph = HunterOf(o.partner);
				if (ph != null)
				{
					GainRelation(ph, 15);
					text += "\n" + ph.pawn.LabelShortCap + ": relation +15 (" + ph.RelationLabel + ").";
				}
			}
			contractsDone++;
			if (o.type == BountyType.Breakout)
			{
				BountyHunter bh = HunterOf(o.boss);
				if (bh != null)
				{
					GainRelation(bh, 25);
					bh.rep += 10;
					text += "\n" + bh.pawn.LabelShortCap + " owes you: relation +25 (" + bh.RelationLabel + ").";
				}
			}
			text += HuntersReact(o);
			Faction revenge = o.faction;
			if (revenge != null && o.type != BountyType.Hack && o.type != BountyType.Cull && Rand.Chance(0.2f))
			{
				revengeFactions.Add(revenge);
				revengeTicks.Add(Find.TickManager.TicksGame + Rand.RangeInclusive(Day, 2 * Day));
				text += "\nWord is out. " + revenge.Name + " may come for revenge.";
			}
			Find.LetterStack.ReceiveLetter("Contract completed", text, LetterDefOf.PositiveEvent);
			RemoveOffer(o, discardBoss: false);
		}

		/// <summary>Hunters gain reputation as contracts get done. Some of them stop tolerating you as you get stronger (unless you are already their buddy).</summary>
		private string HuntersReact(BountyOffer o)
		{
			List<string> resent = new List<string>();
			foreach (BountyHunter h in hunters)
			{
				h.rep += 3 + o.tier;
				if (h.envy == 0) h.envy = Rand.Chance(0.55f) ? 1 : 2;
				if (h.envy != 1 || h.relation >= BountyHunter.RelBuddy || h.borrowKind != 0) continue;
				int drop = 3 + (o.tier >= 3 ? 1 : 0) + (o.tier >= 5 ? 2 : 0) + contractsDone / 8;
				h.relation = Mathf.Clamp(h.relation - drop, -100, 100);
				h.resentCount++;
				resent.Add(h.pawn.LabelShortCap);
			}
			if (resent.Count == 0) return "";
			return "\nYour growing name is not welcome everywhere: " + string.Join(", ", resent) + (resent.Count == 1 ? " likes" : " like") + " you less.";
		}

		private void Fail(BountyOffer o, string why, int rep = -15)
		{
			contractsFailed++;
			AddHistory("Failed: " + o.Title + " (" + why + ")");
			AddRep(rep);
			if (o.partner != null)
			{
				BountyHunter ph = HunterOf(o.partner);
				if (ph != null) ph.relation = Mathf.Clamp(ph.relation - 5, -100, 100);
			}
			Find.LetterStack.ReceiveLetter("Contract failed", o.bossName + ": " + why + "\nReputation " + rep + ".", LetterDefOf.NegativeEvent);
			RemoveOffer(o, discardBoss: true);
		}

		private void RevengeTick(int now)
		{
			for (int i = revengeTicks.Count - 1; i >= 0; i--)
			{
				if (now < revengeTicks[i]) continue;
				Faction f = revengeFactions[i];
				revengeTicks.RemoveAt(i);
				revengeFactions.RemoveAt(i);
				Map map = Find.AnyPlayerHomeMap;
				if (map == null || f == null || f.defeated || !f.HostileTo(Faction.OfPlayer)) continue;
				try
				{
					IncidentParms parms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.ThreatBig, map);
					parms.faction = f;
					parms.points *= 0.8f;
					IncidentDefOf.RaidEnemy.Worker.TryExecute(parms);
				}
				catch (Exception e)
				{
					Log.Warning("[BountyHologram] revenge raid failed: " + e.Message);
				}
			}
		}

		public void AddRep(int delta)
		{
			reputation = Math.Max(0, reputation + delta);
		}

		private static void Pay(int silver)
		{
			Map map = Find.AnyPlayerHomeMap;
			if (map == null)
			{
				return;
			}
			List<Thing> things = new List<Thing>();
			int left = silver;
			while (left > 0)
			{
				Thing t = ThingMaker.MakeThing(ThingDefOf.Silver);
				t.stackCount = Math.Min(left, ThingDefOf.Silver.stackLimit);
				left -= t.stackCount;
				things.Add(t);
			}
			IntVec3 spot = DropCellFinder.TradeDropSpot(map);
			DropPodUtility.DropThingsNear(spot, map, things, 110, false, false, true, false);
		}

		public override void ExposeData()
		{
			Scribe_Collections.Look(ref offers, "offers", LookMode.Deep);
			Scribe_Values.Look(ref reputation, "reputation");
			Scribe_Values.Look(ref contractsDone, "contractsDone");
			ExposeStats();
			Scribe_Values.Look(ref nextOfferTick, "nextOfferTick", -1);
			Scribe_Values.Look(ref nextId, "nextId", 1);
			Scribe_Values.Look(ref hologramBuilt, "hologramBuilt");
			Scribe_Values.Look(ref lastHelpTick, "lastHelpTick", -999999);
			Scribe_Collections.Look(ref hunters, "hunters", LookMode.Deep);
			Scribe_Values.Look(ref huntersInit, "huntersInit");
			Scribe_Collections.Look(ref refillTiers, "refillTiers", LookMode.Value);
			Scribe_Collections.Look(ref refillTicks, "refillTicks", LookMode.Value);
			Scribe_Collections.Look(ref revengeFactions, "revengeFactions", LookMode.Reference);
			Scribe_Collections.Look(ref revengeTicks, "revengeTicks", LookMode.Value);
			if (Scribe.mode == LoadSaveMode.PostLoadInit)
			{
				if (offers == null) offers = new List<BountyOffer>();
				offers.RemoveAll(o => o == null);
				if (hunters == null) hunters = new List<BountyHunter>();
				hunters.RemoveAll(h => h == null);
				if (refillTiers == null) refillTiers = new List<int>();
				if (refillTicks == null) refillTicks = new List<int>();
				if (revengeFactions == null) revengeFactions = new List<Faction>();
				if (revengeTicks == null) revengeTicks = new List<int>();
				if (hunters.Count > 0) huntersInit = true;
			}
		}
	}
}
