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
	/// <summary>Extra mission rules: alarms and reinforcements, honour duels, and rescues that have to be carried out.</summary>
	public partial class BountyManager
	{
		private const float RescueDistance = 45f;

		// ---------- Sabotage / Demolish / Hack / Raze: the enemy reacts ----------
		private void AlarmCheck(BountyOffer o, BountyCamp camp)
		{
			if (camp == null || !camp.objectivePlaced || !camp.HasMap) return;
			Map map = camp.Map;
			float pts = 150f + camp.tier * 220f;
			switch (o.type)
			{
				case BountyType.Sabotage:
					if (camp.alarmStage == 0 && camp.target != null && !camp.target.Destroyed && camp.target.HitPoints < camp.target.MaxHitPoints)
					{
						camp.alarmStage = 1;
						camp.SpawnKillSquad(map, pts, "Alarm! The sabotage was noticed. Reinforcements are on their way.");
					}
					break;
				case BountyType.Demolish:
				{
					int gone = camp.targets.Count(x => x == null || x.Destroyed);
					if (gone > camp.alarmStage && camp.alarmStage < 2 && gone < camp.targets.Count)
					{
						camp.alarmStage++;
						camp.SpawnKillSquad(map, pts * (0.8f + 0.4f * camp.alarmStage), camp.alarmStage == 1 ? "Alarm! They noticed the first blast. Reinforcements are coming." : "A second charge went up. A bigger force is coming for you!");
					}
					break;
				}
				case BountyType.Hack:
				{
					Building_HackTerminal hk = camp.target as Building_HackTerminal;
					if (hk == null || hk.hacked) break;
					if (camp.alarmStage == 0 && hk.progress > 0.02f)
					{
						camp.alarmStage = 1;
						camp.SpawnKillSquad(map, pts, "The hack tripped an alarm! Guards are converging on the terminal.");
					}
					else if (camp.alarmStage == 1 && hk.progress >= 0.6f)
					{
						camp.alarmStage = 2;
						camp.SpawnKillSquad(map, pts * 1.2f, "Security is locking the system down and sending everything they have. Hold the terminal!");
					}
					break;
				}
				case BountyType.Raze:
				{
					if (camp.Faction == null) break;
					int alive = map.mapPawns.SpawnedPawnsInFaction(camp.Faction).Count(p => !p.Dead && !p.Downed);
					if (camp.razeInitial <= 0)
					{
						camp.razeInitial = alive;
						break;
					}
					if (camp.alarmStage == 0 && camp.razeInitial >= 4 && alive <= camp.razeInitial / 2)
					{
						camp.alarmStage = 1;
						camp.SpawnKillSquad(map, pts * 1.1f, "Half the gang is down, and a relief column has arrived to finish you off!");
					}
					break;
				}
			}
		}

		// ---------- Duel: one on one, or expect a trap ----------
		private void DuelCheck(BountyOffer o)
		{
			BountyCamp camp = o.camp;
			if (camp == null || !camp.HasMap || o.boss == null || o.boss.Dead || !o.boss.Spawned) return;
			Map map = camp.Map;
			if (!ColonistsOn(map)) return;
			if (!camp.duelAnnounced)
			{
				camp.duelAnnounced = true;
				Messages.Message(o.bossName + " demands a fair duel. Face him with two fighters or fewer and the payout rises by 50%. Bring a crowd and expect a trap.", o.boss, MessageTypeDefOf.NeutralEvent, false);
			}
			if (camp.duelCrowded) return;
			HediffDef ally = DefDatabase<HediffDef>.GetNamedSilentFail("BH_AllyResolve");
			// hunters fighting for you do not count as the crowd
			int near = map.mapPawns.FreeColonistsSpawned.Count(c => !c.Downed && c.Position.DistanceTo(o.boss.Position) <= 28f && (ally == null || !c.health.hediffSet.HasHediff(ally)));
			if (near >= 3)
			{
				camp.duelCrowded = true;
				camp.SpawnKillSquad(map, 200f + camp.tier * 260f, "It was a trap! " + o.bossName + " called a duel, and his people were waiting for the crowd.");
			}
		}

		// ---------- Rescue / Breakout ----------
		private bool IsRescuee(Pawn p)
		{
			return offers.Any(x => x.accepted && x.camp != null && x.camp.rescueContact && x.camp.captive == p);
		}

		/// <summary>Returns true when the contract was completed.</summary>
		private bool RescueProgress(BountyOffer o, BountyCamp camp, Pawn cp)
		{
			if (cp.IsPrisonerOfColony || (cp.MapHeld != null && cp.MapHeld.IsPlayerHome))
			{
				ReleaseRescuee(cp, o.type == BountyType.Breakout);
				Succeed(o);
				return true;
			}
			if (!camp.HasMap) return false;
			Map map = camp.Map;
			if (!camp.rescueContact)
			{
				if (!cp.Spawned) return false;
				Pawn near = map.mapPawns.FreeColonistsSpawned.FirstOrDefault(c => !c.Downed && c.Position.DistanceTo(cp.Position) <= 4f);
				if (near == null) return false;
				camp.rescueContact = true;
				camp.captiveOrigin = cp.Position;
				FreeCaptive(o, camp, cp, map);
				return false;
			}
			if (cp.MapHeld == map && cp.PositionHeld.DistanceTo(camp.captiveOrigin) >= RescueDistance)
			{
				ReleaseRescuee(cp, o.type == BountyType.Breakout);
				Succeed(o);
				return true;
			}
			return false;
		}

		private void FreeCaptive(BountyOffer o, BountyCamp camp, Pawn cp, Map map)
		{
			try
			{
				foreach (Hediff h in cp.health.hediffSet.hediffs.ToList())
				{
					if (h is Hediff_Injury || h.def == HediffDefOf.BloodLoss)
					{
						cp.health.RemoveHediff(h);
					}
				}
				if (cp.Faction != Faction.OfPlayer) cp.SetFaction(Faction.OfPlayer);
				if (o.type == BountyType.Rescue)
				{
					HediffDef wd = DefDatabase<HediffDef>.GetNamedSilentFail("BH_VipExhausted");
					if (wd != null) cp.health.AddHediff(wd);
				}
			}
			catch (Exception e)
			{
				Log.Warning("[BountyHologram] freeing captive failed: " + e.Message);
			}
			Messages.Message(cp.LabelShortCap + " is free and joins you. Get him at least " + (int)RescueDistance + " cells away from where he was held. The guards will not let him go easily!", cp, MessageTypeDefOf.PositiveEvent, false);
			camp.SpawnKillSquad(map, 100f + camp.tier * 200f, "The prisoner escaped! A search party is coming after him.");
		}

		private void ReleaseRescuee(Pawn cp, bool keepForever)
		{
			if (cp == null || cp.Destroyed || cp.Dead) return;
			try
			{
				if (cp.Faction == Faction.OfPlayer)
				{
					Pawn carrier = cp.CarriedBy;
					if (carrier != null) carrier.carryTracker.TryDropCarriedThing(carrier.Position, ThingPlaceMode.Near, out Thing _);
					if (cp.Spawned) cp.DeSpawn();
					cp.SetFaction(null);
					if (!Find.WorldPawns.Contains(cp)) Find.WorldPawns.PassToWorld(cp, keepForever ? PawnDiscardDecideMode.KeepForever : PawnDiscardDecideMode.Discard);
				}
			}
			catch (Exception e)
			{
				Log.Warning("[BountyHologram] releasing rescuee failed: " + e.Message);
			}
		}

		// ---------- rival hunters: their own faction, hostile to everyone ----------
		/// <summary>Hidden faction that all rival hunters join while they are on a mission map. Hostile to you and to the target's faction.</summary>
		public Faction GuildFaction()
		{
			try
			{
				FactionDef def = DefDatabase<FactionDef>.GetNamedSilentFail("BH_HunterGuild");
				if (def == null) return null;
				Faction f = Find.FactionManager.FirstFactionOfDef(def);
				if (f != null) return f;
				f = FactionGenerator.NewGeneratedFaction(new FactionGeneratorParms(def));
				Find.FactionManager.Add(f);
				foreach (Faction other in Find.FactionManager.AllFactionsListForReading.ToList())
				{
					if (other == f) continue;
					f.TryMakeInitialRelationsWith(other);
					if (!f.HostileTo(other))
					{
						f.SetRelationDirect(other, FactionRelationKind.Hostile, false);
					}
				}
				return f;
			}
			catch (Exception e)
			{
				Log.Error("[BountyHologram] hunter faction failed, hunters will side with the target: " + e);
				return null;
			}
		}

		/// <summary>Contesting hunters go for the target (and fight anyone hostile on the way). A personal enemy goes straight for you.</summary>
		private void HunterLord(Faction f, Map map, List<Pawn> pawns, BountyOffer o, bool personal)
		{
			if (!personal && o != null)
			{
				IntVec3 point = map.Center;
				if (o.boss != null && o.boss.Spawned && !o.boss.Dead) point = o.boss.Position;
				LordMaker.MakeNewLord(f, new LordJob_DefendPoint(point, (float?)null, (float?)30f), map, pawns);
			}
			else
			{
				LordMaker.MakeNewLord(f, new LordJob_AssaultColony(f, canKidnap: false, canTimeoutOrFlee: false, canSteal: false), map, pawns);
			}
		}

		/// <summary>A hunter on a mission always brings his protege and his gang. Returns a short description for the letter.</summary>
		private string AddCrew(BountyHunter h, Map map, Faction f, List<Pawn> squad)
		{
			string res = "";
			Pawn lead = h.pawn;
			if (h.ChildAlive && !h.child.Spawned)
			{
				Pawn k = h.child;
				if (Find.WorldPawns.Contains(k)) Find.WorldPawns.RemovePawn(k);
				k.SetFaction(f);
				GenSpawn.Spawn(k, CellFinder.RandomClosewalkCellNear(lead.Position, map, 4), map);
				squad.Add(k);
				res += "His protege " + k.LabelShortCap + " fights at his side.";
			}
			if (h.hasGang)
			{
				List<Pawn> gang = MakeGang(h, f);
				foreach (Pawn g in gang)
				{
					GenSpawn.Spawn(g, CellFinder.RandomClosewalkCellNear(lead.Position, map, 5), map);
					squad.Add(g);
				}
				if (gang.Count > 0) res += (res.Length > 0 ? " " : "") + gang.Count + " of his gang came along.";
			}
			return res;
		}
	}
}
