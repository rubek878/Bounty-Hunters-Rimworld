using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace BountyHologram
{
	public class Building_BountyHologram : Building
	{
		private static Texture2D icon;
		private static Graphic[] glowGfx;

		protected override void DrawAt(Vector3 drawLoc, bool flip = false)
		{
			base.DrawAt(drawLoc, flip);
			CompPowerTrader power = GetComp<CompPowerTrader>();
			if (power != null && !power.PowerOn) return;
			if (glowGfx == null)
			{
				glowGfx = new Graphic[12];
				for (int i = 0; i < glowGfx.Length; i++)
				{
					float a = 0.12f + 0.5f * i / (glowGfx.Length - 1);
					glowGfx[i] = GraphicDatabase.Get<Graphic_Single>("Things/Building/BH_HologramGlow", ShaderDatabase.MoteGlow, new Vector2(1.15f, 1.15f), new Color(1f, 1f, 1f, a));
				}
			}
			float t = Time.realtimeSinceStartup;
			float pulse = 0.5f + 0.5f * Mathf.Sin(t * 2.2f + thingIDNumber);
			int idx = Mathf.Clamp(Mathf.RoundToInt(pulse * (glowGfx.Length - 1)), 0, glowGfx.Length - 1);
			Vector3 pos = drawLoc;
			pos.y = AltitudeLayer.MoteOverhead.AltitudeFor();
			pos.z += 0.02f + Mathf.Sin(t * 1.3f + thingIDNumber) * 0.012f;
			glowGfx[idx].Draw(pos, Rot4.North, this);
		}

		public override IEnumerable<Gizmo> GetGizmos()
		{
			foreach (Gizmo g in base.GetGizmos())
			{
				yield return g;
			}
			if (icon == null)
			{
				icon = ContentFinder<Texture2D>.Get("Things/Building/BountyHologram", false) ?? BaseContent.BadTex;
			}
			CompPowerTrader power = GetComp<CompPowerTrader>();
			Command_Action cmd = new Command_Action
			{
				defaultLabel = "Bounty board",
				defaultDesc = "Open the hologram with bounty targets, payouts and distances.",
				icon = icon,
				action = Open
			};
			if (power != null && !power.PowerOn)
			{
				cmd.Disable("No power.");
			}
			yield return cmd;
		}

		public void Open()
		{
			Find.WindowStack.Add(new Window_BountyBoard(Map));
		}

		public override void SpawnSetup(Map map, bool respawningAfterLoad)
		{
			base.SpawnSetup(map, respawningAfterLoad);
			BountyManager.Instance?.Notify_HologramExists();
		}
	}
}
