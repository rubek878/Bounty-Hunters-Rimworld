using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BountyHologram
{
	public enum BountyType
	{
		Kill,
		Capture,
		Hunt,
		Retrieve,
		Sabotage,
		Hack,
		Raze,
		Rescue,
		Cull,
		Demolish,
		Duel,
		Ambush,
		Defend,
		Escort,
		Assassinate,
		Exchange,
		Reinforce,
		Breakout
	}

	public class BountyOffer : IExposable
	{
		public int id;
		public BountyType type;
		public int tier = 1;
		public int payout;
		public int tileId = -1;
		public int expireTick;      // offer disappears (when not accepted)
		public bool accepted;
		public int acceptedTick;
		public int missionDeadlineTick;
		public Faction faction;
		public Pawn boss;
		public string bossName;     // label of the target (a person, or a thing / place for other types)
		public BountyCamp camp;
		public string tipFrom;
		public string cargoDefName;
		public int cargoCount;
		public bool premium;
		public Pawn reservedBy;     // a hunter who already wants this contract
		public Pawn skirmishBy;     // the hunter whose contract you took anyway: he comes to fight you
		public bool skirmishDone;
		public float partnerShare;  // part of the reward that goes to the partner hunter
		public Pawn partner;
		public bool partnerArrived;
		public int encounterTick;
		public bool encounterDone;

		public bool UsesBoss => type == BountyType.Kill || type == BountyType.Capture || type == BountyType.Hunt || type == BountyType.Duel || type == BountyType.Assassinate;

		/// <summary>Your cut when joining a hunter's contract: 25% at Buddy/Ally, 35% at Friend, 50% at Best friend.</summary>
		public static float PlayerCut(int relation)
		{
			if (relation >= 90) return 0.5f;
			if (relation >= 75) return 0.35f;
			return 0.25f;
		}

		public int PartnerPay => partner != null ? Mathf.RoundToInt(payout * partnerShare) : 0;

		public int Share => payout - PartnerPay;

		public static readonly string[] DifficultyNames = { "", "Easy", "Medium", "Hard", "Very hard", "Extreme" };

		public string DifficultyLabel => DifficultyNames[Mathf.Clamp(tier, 1, 5)];

		public Color DifficultyColor
		{
			get
			{
				switch (Mathf.Clamp(tier, 1, 5))
				{
					case 1: return new Color(0.6f, 0.95f, 0.6f);
					case 2: return new Color(0.85f, 0.95f, 0.5f);
					case 3: return new Color(1f, 0.8f, 0.4f);
					case 4: return new Color(1f, 0.5f, 0.4f);
					default: return new Color(0.85f, 0.5f, 1f);
				}
			}
		}

		public int DeadlineDays => type == BountyType.Reinforce ? 3 : 12 + Mathf.Clamp(tier, 1, 5) * 2;

		public string TypeLabel
		{
			get
			{
				switch (type)
				{
					case BountyType.Kill: return "Eliminate";
					case BountyType.Capture: return "Capture";
					case BountyType.Hunt: return "Hunt";
					case BountyType.Retrieve: return "Retrieve";
					case BountyType.Sabotage: return "Sabotage";
					case BountyType.Hack: return "Hack";
					case BountyType.Rescue: return "Rescue";
					case BountyType.Cull: return "Cull";
					case BountyType.Demolish: return "Demolish";
					case BountyType.Duel: return "Duel";
					case BountyType.Ambush: return "Ambush";
					case BountyType.Defend: return "Defend";
					case BountyType.Escort: return "Escort";
					case BountyType.Assassinate: return "Assassinate";
					case BountyType.Exchange: return "Hostage swap";
					case BountyType.Reinforce: return "Reinforce";
					case BountyType.Breakout: return "Prison break";
					default: return "Clear out";
				}
			}
		}

		public string TypeShort
		{
			get
			{
				switch (type)
				{
					case BountyType.Kill: return "KILL";
					case BountyType.Capture: return "CAP";
					case BountyType.Hunt: return "HUNT";
					case BountyType.Retrieve: return "RET";
					case BountyType.Sabotage: return "SAB";
					case BountyType.Hack: return "HACK";
					case BountyType.Raze: return "RAZE";
					case BountyType.Rescue: return "RESC";
					case BountyType.Cull: return "CULL";
					case BountyType.Demolish: return "DEMO";
					case BountyType.Duel: return "DUEL";
					case BountyType.Ambush: return "AMB";
					case BountyType.Defend: return "DEF";
					case BountyType.Escort: return "ESC";
					case BountyType.Assassinate: return "ASSN";
					case BountyType.Exchange: return "SWAP";
					case BountyType.Reinforce: return "REIN";
					default: return "BRK";
				}
			}
		}

		public Color TypeColor
		{
			get
			{
				switch (type)
				{
					case BountyType.Kill: case BountyType.Duel: case BountyType.Assassinate: case BountyType.Hunt: return new Color(1f, 0.45f, 0.4f);
					case BountyType.Capture: case BountyType.Exchange: return new Color(1f, 0.75f, 0.35f);
					case BountyType.Retrieve: case BountyType.Escort: case BountyType.Rescue: case BountyType.Breakout: return new Color(0.5f, 0.85f, 1f);
					case BountyType.Hack: case BountyType.Sabotage: case BountyType.Demolish: return new Color(0.7f, 0.6f, 1f);
					default: return new Color(0.6f, 0.9f, 0.6f);
				}
			}
		}

		private static readonly System.Collections.Generic.Dictionary<BountyType, Texture2D> iconCache = new System.Collections.Generic.Dictionary<BountyType, Texture2D>();

		/// <summary>Mission type icon (white glyph, tinted with TypeColor). Null if the texture is missing.</summary>
		public Texture2D Icon
		{
			get
			{
				if (!iconCache.TryGetValue(type, out Texture2D t) || t == null)
				{
					t = ContentFinder<Texture2D>.Get("UI/BountyTypes/BH_Type_" + type, false);
					iconCache[type] = t;
				}
				return t;
			}
		}

		public string Title => bossName + " - " + TypeLabel;

		public string Description
		{
			get
			{
				string pre = tipFrom != null ? "Tip from " + tipFrom + ": " : "";
				string post = "";
				if (!accepted && reservedBy != null)
				{
					post = " Reserved by hunter " + reservedBy.LabelShortCap + ": ask to join him (he takes a cut) or take the contract anyway (expect a fight with him).";
				}
				if (premium)
				{
					post += " High-paying client.";
				}
				return pre + BaseDescription + post;
			}
		}

		private string BaseDescription
		{
			get
			{
				string f = faction != null ? faction.Name : "Someone";
				switch (type)
				{
					case BountyType.Hunt:
					{
						string gear = boss?.equipment?.Primary != null ? boss.equipment.Primary.LabelCap.ToString() : "a good weapon";
						return "Rival bounty hunter " + bossName + " is armed with " + gear + ". Take him down (or take him alive) and his gear is yours.";
					}
					case BountyType.Retrieve:
						return f + " raiders hit a shipment and stashed the goods in a hideout. Fight your way in, grab the cargo and bring it home. If it burns or is lost, the contract is void.";
					case BountyType.Sabotage:
						return "Destroy the " + bossName.ToLower() + " in the " + f + " hideout. Collateral damage is fine, witnesses are not. The first hit raises the alarm and reinforcements arrive.";
					case BountyType.Hack:
						return "A data terminal in the " + f + " hideout holds records the client needs. Someone with Intellectual skill (4+) has to hack it on site, and destroying it loses the data. Starting the hack sets off an alarm, and security sends a second wave when it is more than half done.";
					case BountyType.Rescue:
						return "A " + bossName.ToLower() + " is held in a " + f + " hideout, badly hurt. Reach them and they are free, but weak and slow. Get them well away from the hideout (about 45 cells) before the guards finish them. The search party will be right behind you.";
					case BountyType.Cull:
						return "A pack of maddened animals has taken over the area. The client pays to have the whole pack put down. Every last one.";
					case BountyType.Demolish:
						return "The " + f + " hideout hides three charges' worth of supplies: fuel, ammo and a weapons stash. Destroy all of them. Every blast brings more reinforcements.";
					case BountyType.Duel:
						return bossName + " has challenged anyone willing to face him alone, and he is far better than he looks. Fight him with two colonists or fewer for +50% pay. Bring a crowd and his hidden men spring a trap.";
					case BountyType.Ambush:
						return f + " is moving a heavily loaded convoy across the region. It sets off when you arrive and walks right past you. Set up and kill every single one of them. If anyone gets through, the deal is off.";
					case BountyType.Defend:
						return "The client's equipment cache sits in the open and raiders are coming for it. Hold the site through three waves. If the cache is destroyed, so is your payment.";
					case BountyType.Escort:
						return "The VIP arrives with your colonists, hurt, slow and unarmed. He has to cross the whole map to an extraction beacon on the far side. Enemies hold the route and the beacon, and a kill squad is hunting him. Get him there alive and hold the beacon until extraction.";
					case BountyType.Assassinate:
						return bossName + " never leaves cover and is guarded by snipers. The client wants him dead. Only the target counts.";
					case BountyType.Exchange:
						return f + " holds a hostage, and their leader " + bossName + " is wanted alive. Take the leader prisoner AND bring the hostage home. Only both together pay.";
					case BountyType.Reinforce:
						return "URGENT: a battle is already underway at a " + f + " hideout and the client's strikers are losing. Get there fast and finish the fight. The offer will not stay open for long.";
					case BountyType.Breakout:
						return bossName + " was captured by " + f + ". Break into their hideout and reach him. Once free he fights at your side, but the guards will hunt him, so get him well away from the hideout. He will remember who got him out.";
					case BountyType.Raze:
						return f + " has a gang hideout that needs to disappear. Kill everyone inside, no survivors, no questions. When half of them are down a relief column arrives.";
					case BountyType.Kill:
						switch (id % 3)
						{
							case 0: return f + " wants " + bossName + " gone for good. He is holed up in a fortified camp, guarded by his whole gang. Bring proof, or don't bother coming back.";
							case 1: return bossName + " has been a thorn in the side of " + f + " for too long. They are paying to have him eliminated, quietly or loudly, they don't care.";
							default: return "A gang boss with a price on his head. " + f + " wants " + bossName + " dead and his camp scattered.";
						}
					default:
						switch (id % 3)
						{
							case 0: return f + " wants " + bossName + " alive for questioning. Dead targets pay nothing, so bring him in as a prisoner.";
							case 1: return bossName + " knows too much. " + f + " pays extra for a live delivery. Break his gang, then take him prisoner.";
							default: return "Capture " + bossName + " alive. " + f + " has questions, and a generous payout for whoever brings him in.";
						}
				}
			}
		}

		public void ExposeData()
		{
			Scribe_Values.Look(ref id, "id");
			Scribe_Values.Look(ref type, "type");
			Scribe_Values.Look(ref tier, "tier", 1);
			Scribe_Values.Look(ref payout, "payout");
			Scribe_Values.Look(ref tileId, "tileId", -1);
			Scribe_Values.Look(ref expireTick, "expireTick");
			Scribe_Values.Look(ref accepted, "accepted");
			Scribe_Values.Look(ref acceptedTick, "acceptedTick");
			Scribe_Values.Look(ref missionDeadlineTick, "missionDeadlineTick");
			Scribe_Values.Look(ref bossName, "bossName");
			Scribe_Values.Look(ref tipFrom, "tipFrom");
			Scribe_Values.Look(ref cargoDefName, "cargoDefName");
			Scribe_Values.Look(ref cargoCount, "cargoCount");
			Scribe_Values.Look(ref premium, "premium");
			Scribe_Values.Look(ref skirmishDone, "skirmishDone");
			Scribe_Values.Look(ref partnerShare, "partnerShare");
			Scribe_Values.Look(ref partnerArrived, "partnerArrived");
			Scribe_Values.Look(ref encounterTick, "encounterTick");
			Scribe_Values.Look(ref encounterDone, "encounterDone");
			Scribe_References.Look(ref faction, "faction");
			Scribe_References.Look(ref boss, "boss");
			Scribe_References.Look(ref camp, "camp");
			Scribe_References.Look(ref reservedBy, "reservedBy");
			Scribe_References.Look(ref skirmishBy, "skirmishBy");
			Scribe_References.Look(ref partner, "partner");
		}
	}
}
