using System;
using System.Reflection;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace BountyHologram
{
	/// <summary>Creates the lord that makes a hunter visit the colony. Tries Hospitality's own visit job first
	/// (so the hunter becomes a proper Hospitality guest), falls back to the vanilla one.</summary>
	public static class VisitUtil
	{
		public static Lord MakeVisitLord(Faction faction, IntVec3 chill, int durationTicks, Map map, Pawn pawn)
		{
			LordJob job = null;
			try
			{
				Type t = GenTypes.GetTypeInAnyAssembly("Hospitality.LordJob_VisitColony");
				if (t != null && typeof(LordJob).IsAssignableFrom(t))
				{
					foreach (ConstructorInfo c in t.GetConstructors())
					{
						ParameterInfo[] ps = c.GetParameters();
						object[] args = new object[ps.Length];
						bool ok = true;
						for (int i = 0; i < ps.Length && ok; i++)
						{
							Type pt = ps[i].ParameterType;
							if (pt == typeof(Faction)) args[i] = faction;
							else if (pt == typeof(IntVec3)) args[i] = chill;
							else if (pt == typeof(int?)) args[i] = (int?)durationTicks;
							else if (pt == typeof(int)) args[i] = durationTicks;
							else if (ps[i].HasDefaultValue) args[i] = ps[i].DefaultValue;
							else ok = false;
						}
						if (!ok) continue;
						job = (LordJob)c.Invoke(args);
						break;
					}
				}
			}
			catch (Exception e)
			{
				Log.Warning("[BountyHologram] Hospitality visit job failed, using vanilla: " + e.Message);
				job = null;
			}
			if (job == null)
			{
				job = new LordJob_VisitColony(faction, chill, durationTicks);
			}
			return LordMaker.MakeNewLord(faction, job, map, new[] { pawn });
		}
	}
}
