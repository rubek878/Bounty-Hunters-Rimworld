using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace BountyHologram
{
	/// <summary>Hostile hideout for a contract. Behaves like a normal enemy settlement (caravans can attack it,
	/// defenders are generated, it vanishes when defeated) and holds the mission objective, if any.</summary>
	public class BountyCamp : Settlement
	{
		public Pawn boss;
		public bool solo;
		public bool released;
		public bool defeated;
		public int kind = -1;            // BountyType as int
		public int tier = 1;
		public string cargoDefName;
		public int cargoCount;
		public Thing cargo;
		public Thing target;
		public List<Thing> targets = new List<Thing>();   // Demolish
		public List<Pawn> convoy = new List<Pawn>();      // Ambush
		public Pawn vip;                                  // Escort
		public Thing beacon;                              // Escort
		public bool arrivalDone;
		public int alarmStage;                            // Sabotage / Demolish / Hack / Raze reinforcements
		public int razeInitial;
		public bool duelCrowded;                          // Duel: too many fighters came, he sprang the trap
		public bool duelAnnounced;
		public bool rescueContact;                        // Rescue / Breakout: a colonist reached the captive
		public IntVec3 captiveOrigin;
		public int escortStartTick = -1;                  // first tick a colonist was on the map with the VIP
		public int escortWaves;                           // pursuit waves already sent
		public int extractStartTick = -1;                 // VIP reached the beacon, hold-out running
		public bool extractWaveDone;
		public const int ExtractTicks = 1500;
		public int wavesSpawned;                          // Defend
		public int waveStartTick = -1;
		public bool defendDone;
		public bool ConvoyDone => convoy.Count > 0 && convoy.All(p => p == null || p.Dead || p.Destroyed);
		public bool ConvoyEscaped => convoy.Any(p => p != null && !p.Dead && !p.Destroyed && !p.Spawned);
		public Pawn hunterCaptive;                        // Breakout: a hunter from the roster
		public List<Pawn> allies = new List<Pawn>();      // Reinforce
		public Pawn captive;                              // Rescue
		public List<Pawn> herd = new List<Pawn>();        // Cull
		public bool HerdAlive => herd.Any(p => p != null && !p.Dead && !p.Destroyed);
		public bool objectivePlaced;
		private bool bossPlaced;

		private static bool FindCell(Map map, out IntVec3 cell)
		{
			return CellFinder.TryFindRandomCellNear(map.Center, map, 14, c => c.Standable(map) && c.GetEdifice(map) == null, out cell);
		}

		public override void PostMapGenerate()
		{
			base.PostMapGenerate();
			Map map = Map;
			if (map == null)
			{
				return;
			}
			if (solo || kind == (int)BountyType.Ambush || kind == (int)BountyType.Defend)
			{
				foreach (Pawn p in map.mapPawns.AllPawnsSpawned.Where(x => x.Faction == Faction && x != boss).ToList())
				{
					p.Destroy();
				}
			}
			PlaceBoss(map);
			PlaceObjective(map);
			if (!solo && kind != (int)BountyType.Ambush && kind != (int)BountyType.Defend)
			{
				PlaceExtraGuards(map);
			}
		}

		private static readonly int[] GuardPoints = { 0, 0, 300, 650, 1100, 1800 };

		/// <summary>Harder contracts come with more (and tougher) bodyguards on top of the normal base defenders.</summary>
		private void PlaceExtraGuards(Map map)
		{
			int pts = GuardPoints[System.Math.Max(0, System.Math.Min(5, tier))];
			if (pts <= 0 || Faction == null)
			{
				return;
			}
			try
			{
				PawnGroupMakerParms parms = new PawnGroupMakerParms
				{
					groupKind = PawnGroupKindDefOf.Combat,
					tile = map.Tile,
					faction = Faction,
					points = pts,
					generateFightersOnly = true
				};
				List<Pawn> guards = PawnGroupMakerUtility.GeneratePawns(parms, false).ToList();
				foreach (Pawn g in guards)
				{
					GenSpawn.Spawn(g, CellFinder.RandomClosewalkCellNear(map.Center, map, 14), map);
				}
				if (guards.Count > 0)
				{
					LordMaker.MakeNewLord(Faction, new LordJob_DefendPoint(map.Center), map, guards);
				}
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] extra guards failed: " + e.Message);
			}
		}

		private void PlaceSnipers(Map map, Pawn center)
		{
			try
			{
				ThingDef rifle = DefDatabase<ThingDef>.GetNamedSilentFail("Gun_SniperRifle") ?? DefDatabase<ThingDef>.GetNamedSilentFail("Gun_BoltActionRifle");
				int n = 2 + tier / 2;
				List<Pawn> list = new List<Pawn>();
				for (int i = 0; i < n; i++)
				{
					PawnKindDef k = Faction?.RandomPawnKind();
					if (k == null) break;
					Pawn sn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(k, Faction, PawnGenerationContext.NonPlayer, forceGenerateNewPawn: true));
					if (rifle != null && sn.equipment != null)
					{
						sn.equipment.DestroyAllEquipment();
						ThingWithComps gun = (ThingWithComps)ThingMaker.MakeThing(rifle);
						sn.equipment.AddEquipment(gun);
					}
					sn.skills?.GetSkill(SkillDefOf.Shooting).Level = System.Math.Max(sn.skills.GetSkill(SkillDefOf.Shooting).Level, 10 + tier * 2);
					GenSpawn.Spawn(sn, CellFinder.RandomClosewalkCellNear(map.Center, map, 16), map);
					list.Add(sn);
				}
				if (list.Count > 0)
				{
					LordMaker.MakeNewLord(Faction, new LordJob_DefendPoint(map.Center), map, list);
				}
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] snipers failed: " + e.Message);
			}
		}

		/// <summary>The convoy starts walking once your colonists are on the map, across the map and right past them.</summary>
		private void SetupConvoy(Map map, IntVec3 anchor)
		{
			PawnGroupMakerParms parms = new PawnGroupMakerParms
			{
				groupKind = PawnGroupKindDefOf.Combat,
				tile = map.Tile,
				faction = Faction,
				points = 200f + tier * 280f,
				generateFightersOnly = true
			};
			List<Pawn> list = PawnGroupMakerUtility.GeneratePawns(parms, false).ToList();
			if (list.Count == 0) return;
			IntVec3 start, dest;
			float far = System.Math.Max(map.Size.x, map.Size.z) * 0.55f;
			if (!CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map) && c.DistanceTo(anchor) >= far, map, 0f, out start))
			{
				if (!CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map) && c.DistanceTo(anchor) >= 40f, map, 0f, out start)) start = map.Center;
			}
			IntVec3 raw = new IntVec3(
				Mathf.Clamp(Mathf.RoundToInt(anchor.x + (anchor.x - start.x) * 1.4f), 1, map.Size.x - 2), 0,
				Mathf.Clamp(Mathf.RoundToInt(anchor.z + (anchor.z - start.z) * 1.4f), 1, map.Size.z - 2));
			if (!CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map) && c.DistanceTo(raw) < 35f, map, 0f, out dest)) dest = new IntVec3(map.Size.x - 1 - start.x, 0, map.Size.z - 1 - start.z);
			HediffDef loaded = DefDatabase<HediffDef>.GetNamedSilentFail("BH_ConvoyLoaded");
			foreach (Pawn p in list)
			{
				GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear(start, map, 6), map);
				if (loaded != null) p.health.AddHediff(loaded);
				convoy.Add(p);
			}
			LordMaker.MakeNewLord(Faction, new LordJob_Travel(dest), map, list);
			Messages.Message("The convoy is on the move and heading your way. Set up and hit it. If anyone gets through, the deal is off.", list[0], MessageTypeDefOf.NeutralEvent, false);
		}

		/// <summary>The VIP appears with your colonists; the beacon is on the far side of the map and the way is full of enemies.</summary>
		private void SetupEscort(Map map, IntVec3 anchor)
		{
			Pawn v = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Villager, Faction.OfPlayer, PawnGenerationContext.NonPlayer,
				forceGenerateNewPawn: true, canGeneratePawnRelations: false));
			v.equipment?.DestroyAllEquipment();
			GenSpawn.Spawn(v, CellFinder.RandomClosewalkCellNear(anchor, map, 4), map);
			HediffDef wd = DefDatabase<HediffDef>.GetNamedSilentFail("BH_VipExhausted");
			if (wd != null) v.health.AddHediff(wd);
			vip = v;
			ThingDef bd = DefDatabase<ThingDef>.GetNamedSilentFail("BH_ExtractionBeacon");
			if (bd == null) return;
			// beacon in the corner farthest from where you arrived
			int mx = map.Size.x, mz = map.Size.z;
			IntVec3[] corners = { new IntVec3(16, 0, 16), new IntVec3(mx - 17, 0, 16), new IntVec3(16, 0, mz - 17), new IntVec3(mx - 17, 0, mz - 17) };
			IntVec3 far = corners.OrderByDescending(c => c.DistanceTo(anchor)).First();
			IntVec3 bc = CellFinder.RandomClosewalkCellNear(far, map, 10);
			Thing b = ThingMaker.MakeThing(bd);
			GenSpawn.Spawn(b, bc, map);
			beacon = b;
			Messages.Message("Escort: bring the VIP to the extraction beacon on the far side of the map. The way is held by the enemy.", v, MessageTypeDefOf.NeutralEvent, false);
			try
			{
				SpawnGuardGroup(map, bc, 120f + tier * 200f, 16f, false);
				int n = 2 + tier / 2;
				for (int i = 0; i < n; i++)
				{
					float t = 0.25f + 0.55f * i / System.Math.Max(1, n - 1);
					IntVec3 at = Lerp(anchor, bc, t);
					at = new IntVec3(Mathf.Clamp(at.x + Rand.RangeInclusive(-8, 8), 2, mx - 3), 0, Mathf.Clamp(at.z + Rand.RangeInclusive(-8, 8), 2, mz - 3));
					SpawnGuardGroup(map, at, 100f + tier * 150f + i * 30f, 10f, i % 2 == 0);
				}
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] escort guards failed: " + e.Message);
			}
		}

		/// <summary>Runs once, when your colonists are on the map: places things relative to where you arrived.</summary>
		private void TryArrival(Map map)
		{
			if (kind == (int)BountyType.Escort && vip != null) { arrivalDone = true; return; }
			if (kind == (int)BountyType.Ambush && convoy.Count > 0) { arrivalDone = true; return; }
			List<Pawn> cols = map.mapPawns.FreeColonistsSpawned;
			if (cols.Count == 0) return;
			int ax = 0, az = 0;
			foreach (Pawn c in cols) { ax += c.Position.x; az += c.Position.z; }
			IntVec3 anchor = new IntVec3(ax / cols.Count, 0, az / cols.Count);
			arrivalDone = true;
			try
			{
				if (kind == (int)BountyType.Escort) SetupEscort(map, anchor);
				else if (kind == (int)BountyType.Ambush) SetupConvoy(map, anchor);
			}
			catch (System.Exception e)
			{
				Log.Error("[BountyHologram] arrival setup failed: " + e);
			}
		}

		private static IntVec3 Lerp(IntVec3 a, IntVec3 b, float t)
		{
			return new IntVec3(Mathf.RoundToInt(Mathf.Lerp(a.x, b.x, t)), 0, Mathf.RoundToInt(Mathf.Lerp(a.z, b.z, t)));
		}

		private void SpawnGuardGroup(Map map, IntVec3 at, float points, float radius, bool sleeping)
		{
			if (Faction == null) return;
			PawnGroupMakerParms parms = new PawnGroupMakerParms
			{
				groupKind = PawnGroupKindDefOf.Combat,
				tile = map.Tile,
				faction = Faction,
				points = points,
				generateFightersOnly = true
			};
			List<Pawn> list = PawnGroupMakerUtility.GeneratePawns(parms, false).ToList();
			if (list.Count == 0) return;
			IntVec3 spot;
			if (!CellFinder.TryFindRandomCellNear(at, map, 6, c => c.Standable(map) && c.GetEdifice(map) == null, out spot)) spot = at;
			foreach (Pawn p in list)
			{
				GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear(spot, map, 4), map);
			}
			if (sleeping)
			{
				LordMaker.MakeNewLord(Faction, new LordJob_SleepThenAssaultColony(Faction, false), map, list);
			}
			else
			{
				LordMaker.MakeNewLord(Faction, new LordJob_DefendPoint(spot, radius), map, list);
			}
		}

		/// <summary>Kill squads sent after the VIP while he is on the move.</summary>
		private void EscortTick(Map map)
		{
			if (vip == null || vip.Dead || vip.Destroyed || !vip.Spawned) return;
			if (map.mapPawns.FreeColonistsSpawnedCount == 0) return;
			int now = Find.TickManager.TicksGame;
			if (escortStartTick < 0)
			{
				escortStartTick = now;
				Messages.Message("The VIP is hurt and slow, and someone wants him dead. Get him to the beacon.", vip, MessageTypeDefOf.NeutralEvent, false);
			}
			int totalWaves = 1 + tier / 2;
			int[] at = { 3500, 11000, 19000 };
			if (escortWaves < totalWaves && now - escortStartTick >= at[escortWaves])
			{
				SpawnKillSquad(map, 160f + tier * 230f + escortWaves * 100f, "A kill squad is hunting the VIP!");
				escortWaves++;
			}
		}

		public void SpawnKillSquad(Map map, float points, string msg)
		{
			try
			{
				PawnGroupMakerParms parms = new PawnGroupMakerParms
				{
					groupKind = PawnGroupKindDefOf.Combat,
					tile = map.Tile,
					faction = Faction,
					points = points,
					generateFightersOnly = true
				};
				List<Pawn> list = PawnGroupMakerUtility.GeneratePawns(parms, false).ToList();
				if (list.Count == 0) return;
				IntVec3 edge;
				IntVec3 from = vip != null && vip.Spawned ? vip.Position : map.Center;
				if (!CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map) && c.DistanceTo(from) > 40f, map, 0f, out edge)) edge = map.Center;
				foreach (Pawn p in list)
				{
					GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear(edge, map, 6), map);
				}
				LordMaker.MakeNewLord(Faction, new LordJob_AssaultColony(Faction, canKidnap: false, canTimeoutOrFlee: false, canSteal: false), map, list);
				Messages.Message(msg, list[0], MessageTypeDefOf.ThreatBig, false);
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] kill squad failed: " + e.Message);
			}
		}

		protected override void Tick()
		{
			base.Tick();
			if ((kind == (int)BountyType.Escort || kind == (int)BountyType.Ambush) && HasMap && objectivePlaced && Find.TickManager.TicksGame % 60 == 0)
			{
				if (!arrivalDone) TryArrival(Map);
				else if (kind == (int)BountyType.Escort) EscortTick(Map);
				return;
			}
			if (kind != (int)BountyType.Defend || defendDone || !HasMap || !objectivePlaced) return;
			Map map = Map;
			if (map.mapPawns.FreeColonistsSpawnedCount == 0) return;
			int now = Find.TickManager.TicksGame;
			if (waveStartTick < 0)
			{
				waveStartTick = now;
				Messages.Message("The client's cache is here. Raiders will come in waves. Hold the site.", this, MessageTypeDefOf.NeutralEvent, false);
			}
			int[] at = { 2500, 9000, 16000 };
			if (wavesSpawned < 3 && now - waveStartTick >= at[wavesSpawned])
			{
				SpawnWave(map);
				wavesSpawned++;
			}
			else if (wavesSpawned >= 3 && now % 250 == 0 && !map.mapPawns.AllPawnsSpawned.Any(p => p.Faction == Faction && !p.Dead && p.HostileTo(Faction.OfPlayer)))
			{
				defendDone = true;
			}
		}

		private void SpawnWave(Map map)
		{
			try
			{
				PawnGroupMakerParms parms = new PawnGroupMakerParms
				{
					groupKind = PawnGroupKindDefOf.Combat,
					tile = map.Tile,
					faction = Faction,
					points = 150f + tier * 230f + wavesSpawned * 120f,
					generateFightersOnly = true
				};
				List<Pawn> list = PawnGroupMakerUtility.GeneratePawns(parms, false).ToList();
				if (list.Count == 0) return;
				if (!CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map), map, 0f, out IntVec3 edge)) edge = map.Center;
				foreach (Pawn p in list)
				{
					GenSpawn.Spawn(p, CellFinder.RandomClosewalkCellNear(edge, map, 6), map);
				}
				LordMaker.MakeNewLord(Faction, new LordJob_AssaultColony(Faction, canKidnap: false, canTimeoutOrFlee: false, canSteal: false), map, list);
				Messages.Message("Raiders incoming! (wave " + (wavesSpawned + 1) + " of 3)", list[0], MessageTypeDefOf.ThreatBig, false);
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] wave failed: " + e.Message);
			}
		}

		private void PlaceAllies(Map map)
		{
			PawnKindDef k = DefDatabase<PawnKindDef>.GetNamedSilentFail("Mercenary_Gunner") ?? PawnKindDefOf.Villager;
			int n = 3 + tier;
			if (!CellFinder.TryFindRandomEdgeCellWith(c => c.Standable(map), map, 0f, out IntVec3 edge)) edge = map.Center;
			for (int i = 0; i < n; i++)
			{
				Pawn a = PawnGenerator.GeneratePawn(new PawnGenerationRequest(k, Faction.OfPlayer, PawnGenerationContext.NonPlayer, forceGenerateNewPawn: true, canGeneratePawnRelations: false));
				GenSpawn.Spawn(a, CellFinder.RandomClosewalkCellNear(edge, map, 8), map);
				allies.Add(a);
			}
			// the battle is already going badly
			if (allies.Count > 1)
			{
				HealthUtility.DamageUntilDowned(allies[0], false);
			}
			Messages.Message("Reinforce: the client's strikers are already fighting here. Finish the hideout.", allies[0], MessageTypeDefOf.NeutralEvent, false);
		}

		private void PlaceHerd(Map map)
		{
			float points = 250f + tier * 380f;
			List<PawnKindDef> kinds = (map.Biome?.AllWildAnimals ?? Enumerable.Empty<PawnKindDef>())
				.Where(k => k.RaceProps.Animal && k.combatPower >= 15f && k.combatPower <= points / 3f).ToList();
			if (kinds.Count == 0)
			{
				kinds = DefDatabase<PawnKindDef>.AllDefsListForReading.Where(k => k.RaceProps.Animal && k.combatPower >= 30f && k.combatPower <= points / 3f).ToList();
			}
			if (kinds.Count == 0) return;
			PawnKindDef kind = kinds.RandomElement();
			int count = System.Math.Max(3, System.Math.Min(20, Mathf.RoundToInt(points / kind.combatPower)));
			for (int i = 0; i < count; i++)
			{
				Pawn a = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, null, PawnGenerationContext.NonPlayer, forceGenerateNewPawn: true));
				GenSpawn.Spawn(a, CellFinder.RandomClosewalkCellNear(map.Center, map, 18), map);
				a.mindState.mentalStateHandler.TryStartMentalState(MentalStateDefOf.ManhunterPermanent, forced: true);
				herd.Add(a);
			}
		}

		private void PlaceBoss(Map map)
		{
			if (boss == null || bossPlaced || boss.Dead || boss.Destroyed)
			{
				return;
			}
			bossPlaced = true;
			if (solo)
			{
				foreach (Pawn p in map.mapPawns.AllPawnsSpawned.Where(x => x.Faction == Faction && x != boss).ToList())
				{
					p.Destroy();
				}
			}
			if (kind == (int)BountyType.Duel)
			{
				HunterGenerator.EnsureElite(boss);
			}
			if (kind == (int)BountyType.Assassinate)
			{
				PlaceSnipers(map, boss);
			}
			if (boss.Faction == null && Faction != null)
			{
				boss.SetFaction(Faction);
			}
			if (Find.WorldPawns.Contains(boss))
			{
				Find.WorldPawns.RemovePawn(boss);
			}
			IntVec3 cell = CellFinder.RandomClosewalkCellNear(map.Center, map, 8);
			GenSpawn.Spawn(boss, cell, map);
			LordMaker.MakeNewLord(boss.Faction, new LordJob_DefendPoint(cell), map, new List<Pawn> { boss });
		}

		private void PlaceObjective(Map map)
		{
			if (objectivePlaced || kind < 0)
			{
				return;
			}
			objectivePlaced = true;
			try
			{
				BountyType t = (BountyType)kind;
				if (!FindCell(map, out IntVec3 cell))
				{
					cell = CellFinder.RandomClosewalkCellNear(map.Center, map, 10);
				}
				if (t == BountyType.Retrieve)
				{
					ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(cargoDefName ?? "Gold") ?? ThingDefOf.Gold;
					Thing c = ThingMaker.MakeThing(d);
					c.stackCount = System.Math.Max(1, System.Math.Min(cargoCount, d.stackLimit));
					GenPlace.TryPlaceThing(c, cell, map, ThingPlaceMode.Near);
					cargo = c;
				}
				else if (t == BountyType.Ambush)
				{
					// placed when your colonists arrive (TryArrival)
				}
				else if (t == BountyType.Escort)
				{
					// placed when your colonists arrive (TryArrival)
				}
				else if (t == BountyType.Defend)
				{
					ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail("BH_SabotageTarget");
					if (d != null)
					{
						Thing th = ThingMaker.MakeThing(d);
						GenSpawn.Spawn(th, map.Center, map);
						target = th;
					}
				}
				else if (t == BountyType.Reinforce)
				{
					PlaceAllies(map);
				}
				else if (t == BountyType.Breakout && hunterCaptive != null && !hunterCaptive.Dead && !hunterCaptive.Destroyed)
				{
					Pawn h = hunterCaptive;
					if (Find.WorldPawns.Contains(h)) Find.WorldPawns.RemovePawn(h);
					h.SetFaction(null);
					GenSpawn.Spawn(h, cell, map);
					HealthUtility.DamageUntilDowned(h, false);
					captive = h;
				}
				else if (t == BountyType.Rescue || t == BountyType.Exchange || t == BountyType.Breakout)
				{
					Pawn c = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Villager, null, PawnGenerationContext.NonPlayer,
						forceGenerateNewPawn: true, canGeneratePawnRelations: false));
					GenSpawn.Spawn(c, cell, map);
					HealthUtility.DamageUntilDowned(c, false);
					captive = c;
				}
				else if (t == BountyType.Cull)
				{
					PlaceHerd(map);
				}
				else if (t == BountyType.Demolish)
				{
					ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail("BH_SabotageTarget");
					if (d != null)
					{
						for (int i = 0; i < 3; i++)
						{
							Thing th = ThingMaker.MakeThing(d);
							if (Faction != null && th.def.CanHaveFaction) th.SetFaction(Faction);
							IntVec3 c2 = CellFinder.RandomClosewalkCellNear(map.Center, map, 16);
							GenSpawn.Spawn(th, c2, map);
							targets.Add(th);
						}
					}
				}
				else if (t == BountyType.Sabotage || t == BountyType.Hack)
				{
					ThingDef d = DefDatabase<ThingDef>.GetNamedSilentFail(t == BountyType.Sabotage ? "BH_SabotageTarget" : "BH_HackTerminal");
					if (d != null)
					{
						Thing th = ThingMaker.MakeThing(d);
						if (t == BountyType.Sabotage && Faction != null && th.def.CanHaveFaction)
						{
							th.SetFaction(Faction);
						}
						GenSpawn.Spawn(th, cell, map);
						target = th;
					}
				}
			}
			catch (System.Exception e)
			{
				Log.Warning("[BountyHologram] could not place mission objective: " + e.Message);
			}
		}

		public override bool ShouldRemoveMapNow(out bool alsoRemoveWorldObject)
		{
			if (!released)
			{
				bool keep = false;
				if (boss != null && !boss.Dead && !boss.Destroyed && !boss.IsPrisonerOfColony) keep = true;
				if (cargo != null && !cargo.Destroyed && cargo.Spawned && cargo.Map == Map) keep = true;
				if (target != null && !target.Destroyed && kind != (int)BountyType.Defend) keep = true;
				if (targets.Any(x => x != null && !x.Destroyed)) keep = true;
				if (HerdAlive) keep = true;
				if (kind == (int)BountyType.Defend && !defendDone && target != null && !target.Destroyed) keep = true;
				if (convoy.Any(p => p != null && !p.Dead && !p.Destroyed && p.Spawned)) keep = true;
				if (vip != null && !vip.Dead && !vip.Destroyed && vip.Spawned) keep = true;
				if (captive != null && !captive.Dead && !captive.Destroyed && captive.Spawned && captive.Map == Map && captive.Faction != Faction.OfPlayer) keep = true;
				if (keep)
				{
					alsoRemoveWorldObject = false;
					return false;
				}
			}
			return base.ShouldRemoveMapNow(out alsoRemoveWorldObject);
		}

		public override void Destroy()
		{
			if (HasMap)
			{
				defeated = true;
				foreach (Pawn a in allies.ToList())
				{
					if (a != null && !a.Dead && !a.Destroyed && a.Spawned && a.Faction == Faction.OfPlayer)
					{
						a.DeSpawn();
						a.SetFaction(null);
						Find.WorldPawns.PassToWorld(a, PawnDiscardDecideMode.Discard);
					}
				}
			}
			base.Destroy();
		}

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_References.Look(ref boss, "boss");
			Scribe_References.Look(ref cargo, "cargo");
			Scribe_References.Look(ref target, "target");
			Scribe_References.Look(ref captive, "captive");
			Scribe_References.Look(ref hunterCaptive, "hunterCaptive");
			Scribe_Collections.Look(ref allies, "allies", LookMode.Reference);
			Scribe_References.Look(ref vip, "vip");
			Scribe_References.Look(ref beacon, "beacon");
			Scribe_Collections.Look(ref convoy, "convoy", LookMode.Reference);
			Scribe_Values.Look(ref wavesSpawned, "wavesSpawned");
			Scribe_Values.Look(ref waveStartTick, "waveStartTick", -1);
			Scribe_Values.Look(ref defendDone, "defendDone");
			Scribe_Values.Look(ref arrivalDone, "arrivalDone");
			Scribe_Values.Look(ref alarmStage, "alarmStage");
			Scribe_Values.Look(ref razeInitial, "razeInitial");
			Scribe_Values.Look(ref duelCrowded, "duelCrowded");
			Scribe_Values.Look(ref duelAnnounced, "duelAnnounced");
			Scribe_Values.Look(ref rescueContact, "rescueContact");
			Scribe_Values.Look(ref captiveOrigin, "captiveOrigin");
			Scribe_Values.Look(ref escortStartTick, "escortStartTick", -1);
			Scribe_Values.Look(ref escortWaves, "escortWaves");
			Scribe_Values.Look(ref extractStartTick, "extractStartTick", -1);
			Scribe_Values.Look(ref extractWaveDone, "extractWaveDone");
			Scribe_Collections.Look(ref targets, "targets", LookMode.Reference);
			Scribe_Collections.Look(ref herd, "herd", LookMode.Reference);
			if (Scribe.mode == LoadSaveMode.PostLoadInit)
			{
				if (targets == null) targets = new List<Thing>();
				if (herd == null) herd = new List<Pawn>();
				if (convoy == null) convoy = new List<Pawn>();
				if (allies == null) allies = new List<Pawn>();
				allies.RemoveAll(x => x == null);
				convoy.RemoveAll(x => x == null);
				targets.RemoveAll(x => x == null);
				herd.RemoveAll(x => x == null);
			}
			Scribe_Values.Look(ref bossPlaced, "bossPlaced");
			Scribe_Values.Look(ref solo, "solo");
			Scribe_Values.Look(ref released, "released");
			Scribe_Values.Look(ref defeated, "defeated");
			Scribe_Values.Look(ref kind, "kind", -1);
			Scribe_Values.Look(ref tier, "tier", 1);
			Scribe_Values.Look(ref cargoDefName, "cargoDefName");
			Scribe_Values.Look(ref cargoCount, "cargoCount");
			Scribe_Values.Look(ref objectivePlaced, "objectivePlaced");
		}
	}
}
