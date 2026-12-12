using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace BountyHologram
{
	public class Window_BountyBoard : Window
	{
		private readonly Map map;
		private int tab; // 0 = bounties, 1 = active, 2 = hunters
		private Vector2 scroll;
		private const float RowH = 100f;
		private const float HunterRowH = 114f;
		private const float Pad = 10f;
		private static readonly Color Gold = new Color(1f, 0.78f, 0.1f);
		private static readonly Color Dim = new Color(0.62f, 0.62f, 0.62f);
		private static readonly Color CardBg = new Color(0.115f, 0.125f, 0.15f);
		private static readonly Color PanelBg = new Color(0.075f, 0.082f, 0.1f);
		private static readonly Color Accent = new Color(0.35f, 0.75f, 1f);

		private static void DrawCard(Rect r, Color stripe)
		{
			Widgets.DrawBoxSolid(r, CardBg);
			if (Mouse.IsOver(r)) Widgets.DrawBoxSolid(r, new Color(1f, 1f, 1f, 0.035f));
			Widgets.DrawBoxSolid(new Rect(r.x, r.y, 4f, r.height), stripe);
			GUI.color = new Color(1f, 1f, 1f, 0.07f);
			Widgets.DrawBox(r, 1);
			GUI.color = Color.white;
		}

		private static void Chip(ref float x, float y, string label, string value, Color valueColor)
		{
			Text.Font = GameFont.Small;
			float lw = Text.CalcSize(label).x;
			float vw = Text.CalcSize(value).x;
			Rect r = new Rect(x, y, lw + vw + 22f, 24f);
			Widgets.DrawBoxSolid(r, PanelBg);
			GUI.color = new Color(1f, 1f, 1f, 0.08f);
			Widgets.DrawBox(r, 1);
			Text.Anchor = TextAnchor.MiddleLeft;
			GUI.color = Dim;
			Widgets.Label(new Rect(r.x + 8f, r.y, lw + 4f, r.height), label);
			GUI.color = valueColor;
			Widgets.Label(new Rect(r.x + 12f + lw, r.y, vw + 6f, r.height), value);
			Text.Anchor = TextAnchor.UpperLeft;
			GUI.color = Color.white;
			x += r.width + 8f;
		}

		public override Vector2 InitialSize => new Vector2(1180f, 720f);

		public Window_BountyBoard(Map map)
		{
			this.map = map;
			doCloseX = true;
			doCloseButton = false;
			forcePause = false;
			absorbInputAroundWindow = false;
			draggable = true;
			BountyManager.Instance?.EnsureStartOffers(map);
		}

		private static string TimeLeft(int ticks, out Color color)
		{
			ticks = Mathf.Max(0, ticks);
			color = ticks < BountyManager.Day ? new Color(1f, 0.4f, 0.4f) : (ticks < 3 * BountyManager.Day ? new Color(1f, 0.9f, 0.4f) : Color.white);
			return ticks.ToStringTicksToPeriod();
		}

		private float Distance(BountyOffer o)
		{
			if (map == null) return -1f;
			return Find.WorldGrid.ApproxDistanceInTiles(map.Tile, (PlanetTile)o.tileId);
		}

		private bool filtersLoaded;

		private void LoadFilters()
		{
			filtersLoaded = true;
			BHSettings st = BHMod.Settings;
			if (st == null) return;
			filterType = st.filterType;
			filterTier = st.filterTier;
			sortMode = Mathf.Clamp(st.sortMode, 0, SortNames.Length - 1);
			hideReserved = st.hideReserved;
		}

		public override void PostClose()
		{
			base.PostClose();
			BHSettings st = BHMod.Settings;
			if (st == null) return;
			st.filterType = filterType;
			st.filterTier = filterTier;
			st.sortMode = sortMode;
			st.hideReserved = hideReserved;
			BHMod.SaveNow();
		}

		public override void DoWindowContents(Rect inRect)
		{
			if (!filtersLoaded) LoadFilters();
			BountyManager mgr = BountyManager.Instance;
			if (mgr == null) return;
			int now = Find.TickManager.TicksGame;

			// ---- header: tabs ----
			string[] names = { "BOUNTIES", "ACTIVE (" + mgr.ActiveCount + ")", "HUNTERS", "HISTORY" };
			float tabW = 170f;
			for (int ti = 0; ti < 4; ti++)
			{
				DrawTabLabel(new Rect(Pad + ti * (tabW + 6f), 0f, tabW, 38f), names[ti], ti);
			}
			GUI.color = new Color(1f, 1f, 1f, 0.12f);
			Widgets.DrawLineHorizontal(0f, 39f, inRect.width);
			GUI.color = Color.white;

			// ---- info chips ----
			float chipX = Pad;
			string rankVal = mgr.RankName + (mgr.NextRankRep > 0 ? "  " + mgr.reputation + "/" + mgr.NextRankRep : "  " + mgr.reputation);
			Chip(ref chipX, 46f, "Rank", rankVal, Gold);
			Chip(ref chipX, 46f, "Active", mgr.ActiveCount + "/" + mgr.MaxActive, Color.white);
			Chip(ref chipX, 46f, "Offers", mgr.AvailableCount + "/" + mgr.MaxSlots, Color.white);
			if (tab == 0)
			{
				Text.Anchor = TextAnchor.MiddleRight;
				GUI.color = Dim;
				Widgets.Label(new Rect(inRect.width - 300f - Pad, 46f, 300f, 24f), "Refresh in " + mgr.TicksToNextOffer.ToStringTicksToPeriod());
				Text.Anchor = TextAnchor.UpperLeft;
				GUI.color = Color.white;
			}

			// ---- developer buttons ----
			if (Prefs.DevMode)
			{
				float dx = inRect.width - 330f - Pad - 310f;
				if (tab == 0)
				{
					if (Widgets.ButtonText(new Rect(dx + 150f, 44f, 150f, 24f), "DEV: +1 offer")) mgr.TryAddOffer();
				}
				else if (tab == 2)
				{
					if (Widgets.ButtonText(new Rect(dx, 44f, 150f, 24f), "DEV: reroll all")) mgr.DevRerollAll();
					if (Widgets.ButtonText(new Rect(dx + 154f, 44f, 150f, 24f), "DEV: all +10")) { foreach (BountyHunter hh in mgr.hunters) hh.relation = Mathf.Clamp(hh.relation + 10, -100, 100); }
				}
			}

			Rect body = new Rect(0f, 76f, inRect.width, inRect.height - 76f);
			if (tab == 2)
			{
				DrawHunters(body, mgr);
				return;
			}
			if (tab == 3)
			{
				DrawHistory(body, mgr);
				return;
			}

			// active first, then available
			List<BountyOffer> list = tab == 1 ? mgr.Active.ToList() : mgr.Available.ToList();
			if (tab == 0)
			{
				DrawFilters(mgr);
				body = new Rect(0f, 104f, inRect.width, inRect.height - 104f);
				if (filterType >= 0) list = list.Where(x => (int)x.type == filterType).ToList();
				if (filterTier > 0) list = list.Where(x => x.tier == filterTier).ToList();
				if (hideReserved) list = list.Where(x => x.reservedBy == null).ToList();
				switch (sortMode)
				{
					case 1: list = list.OrderByDescending(x => x.payout).ToList(); break;
					case 2: list = list.OrderBy(x => Distance(x) < 0f ? 9999f : Distance(x)).ToList(); break;
					case 3: list = list.OrderByDescending(x => x.tier).ThenByDescending(x => x.payout).ToList(); break;
					case 4: list = list.OrderBy(x => x.expireTick).ToList(); break;
				}
			}
			if (list.Count == 0)
			{
				GUI.color = Dim;
				Widgets.Label(new Rect(Pad, body.y + 10f, 700f, 30f), tab == 1 ? "No active contracts. Accept one in the BOUNTIES tab." : "No contracts right now. New ones will appear soon.");
				GUI.color = Color.white;
				return;
			}
			Rect viewRect = new Rect(0f, 0f, body.width - 18f, list.Count * RowH);
			Widgets.BeginScrollView(body, ref scroll, viewRect);
			float ry = 0f;
			for (int i = 0; i < list.Count; i++)
			{
				DrawRow(new Rect(0f, ry, viewRect.width, RowH), list[i], mgr, now, i);
				ry += RowH;
			}
			Widgets.EndScrollView();
		}

		private Vector2 histScroll;
		private int filterType = -1;   // -1 = all
		private int filterTier;        // 0 = all
		private int sortMode;          // 0 default, 1 payout, 2 distance, 3 difficulty, 4 time left
		private bool hideReserved;
		private static readonly string[] SortNames = { "Default", "Payout (high)", "Distance (near)", "Difficulty (hard)", "Time left (short)" };

		private void DrawFilters(BountyManager mgr)
		{
			float y = 72f;
			float x = Pad;
			string tl = filterType < 0 ? "All" : new BountyOffer { type = (BountyType)filterType }.TypeLabel;
			if (Widgets.ButtonText(new Rect(x, y, 190f, 26f), "Type: " + tl))
			{
				List<FloatMenuOption> opts = new List<FloatMenuOption> { new FloatMenuOption("All", () => filterType = -1) };
				foreach (BountyType t in System.Enum.GetValues(typeof(BountyType)))
				{
					BountyType tt = t;
					opts.Add(new FloatMenuOption(new BountyOffer { type = t }.TypeLabel, () => filterType = (int)tt));
				}
				Find.WindowStack.Add(new FloatMenu(opts));
			}
			x += 198f;
			string dl = filterTier == 0 ? "All" : BountyOffer.DifficultyNames[filterTier];
			if (Widgets.ButtonText(new Rect(x, y, 190f, 26f), "Difficulty: " + dl))
			{
				List<FloatMenuOption> opts = new List<FloatMenuOption> { new FloatMenuOption("All", () => filterTier = 0) };
				for (int i = 1; i <= 5; i++)
				{
					int ii = i;
					opts.Add(new FloatMenuOption(BountyOffer.DifficultyNames[i], () => filterTier = ii));
				}
				Find.WindowStack.Add(new FloatMenu(opts));
			}
			x += 198f;
			if (Widgets.ButtonText(new Rect(x, y, 220f, 26f), "Sort: " + SortNames[sortMode]))
			{
				List<FloatMenuOption> opts = new List<FloatMenuOption>();
				for (int i = 0; i < SortNames.Length; i++)
				{
					int ii = i;
					opts.Add(new FloatMenuOption(SortNames[i], () => sortMode = ii));
				}
				Find.WindowStack.Add(new FloatMenu(opts));
			}
			x += 228f;
			Widgets.CheckboxLabeled(new Rect(x, y, 200f, 26f), "Hide reserved", ref hideReserved);
		}

		private void DrawHistory(Rect body, BountyManager mgr)
		{
			float leftW = 380f;
			Rect left = new Rect(Pad, body.y + 6f, leftW, body.height - 10f);
			Widgets.DrawBoxSolid(left, CardBg);
			Widgets.DrawBoxSolid(new Rect(left.x, left.y, 4f, left.height), Accent);
			left = new Rect(left.x + 16f, left.y + 10f, left.width - 24f, left.height - 16f);
			List<string> lines = new List<string>();
			int done = 0;
			foreach (int v in mgr.doneByType) done += v;
			lines.Add("Contracts completed: " + done);
			lines.Add("Contracts failed: " + mgr.contractsFailed + "     Dropped: " + mgr.contractsAbandoned);
			lines.Add("Silver earned: " + mgr.totalEarned);
			lines.Add("Best single payout: " + mgr.bestPayout);
			lines.Add("Rank: " + mgr.RankName + "  (reputation " + mgr.reputation + ")");
			lines.Add("Hunters you killed: " + mgr.huntersKilledByYou);
			lines.Add("Hunters lost otherwise: " + mgr.huntersLostOther);
			lines.Add("Heirs who took over: " + mgr.heirsCount);
			lines.Add("");
			lines.Add("By type:");
			foreach (BountyType t in System.Enum.GetValues(typeof(BountyType)))
			{
				int n = mgr.doneByType[(int)t];
				if (n > 0) lines.Add("   " + new BountyOffer { type = t }.TypeLabel + ": " + n);
			}
			GUI.color = Color.white;
			Text.Font = GameFont.Small;
			float ly = left.y;
			foreach (string l in lines)
			{
				Widgets.Label(new Rect(left.x, ly, left.width, 22f), l);
				ly += 22f;
			}
			Rect rightPanel = new Rect(leftW + 24f, body.y + 6f, body.width - leftW - 34f, body.height - 10f);
			Widgets.DrawBoxSolid(rightPanel, CardBg);
			Widgets.DrawBoxSolid(new Rect(rightPanel.x, rightPanel.y, 4f, rightPanel.height), Gold);
			Rect right = new Rect(rightPanel.x + 16f, rightPanel.y + 10f, rightPanel.width - 24f, rightPanel.height - 16f);
			GUI.color = Dim;
			Widgets.Label(new Rect(right.x, right.y, right.width, 22f), "RECENT EVENTS");
			GUI.color = Color.white;
			Rect scrollOut = new Rect(right.x, right.y + 24f, right.width, right.height - 24f);
			float h = mgr.history.Count * 24f;
			Rect view = new Rect(0f, 0f, scrollOut.width - 18f, System.Math.Max(h, scrollOut.height));
			Widgets.BeginScrollView(scrollOut, ref histScroll, view);
			for (int i = 0; i < mgr.history.Count; i++)
			{
				Widgets.Label(new Rect(0f, i * 24f, view.width, 24f), mgr.history[i]);
			}
			if (mgr.history.Count == 0)
			{
				GUI.color = Dim;
				Widgets.Label(new Rect(0f, 0f, view.width, 24f), "Nothing yet.");
				GUI.color = Color.white;
			}
			Widgets.EndScrollView();
		}

		private void DrawHunters(Rect body, BountyManager mgr)
		{
			mgr.EnsureHunters();
			List<BountyHunter> list = mgr.hunters.Where(x => x.pawn != null).OrderByDescending(h => (int)h.tier).ThenByDescending(h => h.relation).ToList();
			Rect viewRect = new Rect(0f, 0f, body.width - 18f, list.Count * HunterRowH);
			Widgets.BeginScrollView(body, ref scroll, viewRect);
			float ry = 0f;
			for (int i = 0; i < list.Count; i++)
			{
				DrawHunterRow(new Rect(0f, ry, viewRect.width, HunterRowH), list[i], mgr, i);
				ry += HunterRowH;
			}
			Widgets.EndScrollView();
		}

		private static void Fire(string err)
		{
			if (err != null) Messages.Message(err, MessageTypeDefOf.RejectInput, false);
		}

		private bool SmallButton(Rect r, string label, string tip, bool enabled = true)
		{
			if (!enabled) GUI.color = new Color(1f, 1f, 1f, 0.45f);
			bool clicked = Widgets.ButtonText(r, label);
			GUI.color = Color.white;
			if (!string.IsNullOrEmpty(tip)) TooltipHandler.TipRegion(r, tip);
			return clicked;
		}

		private void DrawHunterRow(Rect row, BountyHunter h, BountyManager mgr, int index)
		{
			DrawCard(new Rect(row.x + 6f, row.y + 3f, row.width - 12f, row.height - 6f), h.TierColor);
			Rect portrait = new Rect(row.x + 18f, row.y + 19f, 76f, 76f);
			Widgets.DrawBoxSolid(portrait, new Color(0.08f, 0.09f, 0.1f));
			RenderTexture tex = PortraitsCache.Get(h.pawn, new Vector2(76f, 76f), Rot4.South, new Vector3(0f, 0f, 0.1f), 1.5f);
			if (tex != null) GUI.DrawTexture(portrait, tex);
			GUI.color = h.TierColor;
			Widgets.DrawBox(portrait, 2);
			GUI.color = Color.white;

			float textX = portrait.xMax + 14f;
			float colW = 420f;
			float textW = row.width - textX - colW - 10f;
			Text.Font = GameFont.Medium;
			Widgets.Label(new Rect(textX, row.y + 6f, textW - 120f, 30f), h.pawn.LabelShortCap);
			Text.Font = GameFont.Small;
			GUI.color = h.TierColor;
			Widgets.Label(new Rect(textX + textW - 110f, row.y + 12f, 110f, 24f), h.TierLabel);
			GUI.color = Dim;
			Widgets.Label(new Rect(textX, row.y + 34f, textW, 22f), "Shooting " + h.ShootingLevel + "   |   " + h.RepLabel + "   |   " + h.WeaponLabel);
			Widgets.Label(new Rect(textX, row.y + 52f, textW, 22f), "Armor: " + h.ArmorLabel);
			GUI.color = Color.white;
			string status = "Gang: " + (h.hasGang ? "yes" : "no") + (h.resentCount > 0 && h.relation < BountyHunter.RelBuddy ? "   |   RESENTS YOU" : "");
			if (h.borrowKind != 0)
			{
				int left = h.borrowUntilTick - Find.TickManager.TicksGame;
				status += "   |   " + (h.borrowKind == 1 ? "HIRED" : (h.borrowKind == 2 ? "HELPING" : "PARTNER")) + " " + Mathf.Max(0, left).ToStringTicksToPeriod();
			}
			else if (h.pawn.Spawned)
			{
				status += "   (currently on a map)";
			}
			Widgets.Label(new Rect(textX, row.y + 70f, textW, 22f), status);
			string legacyLine = h.LegacyLine;
			if (legacyLine != null)
			{
				GUI.color = new Color(0.85f, 0.75f, 1f);
				Widgets.Label(new Rect(textX, row.y + 90f, row.width - textX - 10f, 22f), legacyLine);
				GUI.color = Color.white;
			}
			TooltipHandler.TipRegion(new Rect(textX, row.y, textW, 70f), "Weapon: " + h.WeaponLabel + "\nArmor: " + h.ArmorLabel);

			float bx = row.xMax - colW - 8f;
			Rect barRect = new Rect(bx, row.y + 8f, colW - 10f, 16f);
			Widgets.FillableBar(barRect, (h.relation + 100f) / 200f, BaseContent.WhiteTex, BaseContent.BlackTex, true);
			GUI.color = h.RelationColor;
			Text.Anchor = TextAnchor.MiddleLeft;
			Widgets.Label(new Rect(bx, row.y + 26f, colW - 10f, 20f), h.RelationLabel + " (" + h.relation + ")");
			Text.Anchor = TextAnchor.UpperLeft;
			GUI.color = Color.white;

			float bw = 94f;
			float gap = 6f;
			float by = row.y + 50f;
			BountyHunter hh = h;

			if (SmallButton(new Rect(bx, by, bw, 28f), "GIFT", "Send " + h.GiftCost + " silver: +10 relation (cooldown 3 days)."))
			{
				if (!mgr.TryGift(h, out string e1)) Fire(e1);
			}

			bool hostile = h.relation < BountyHunter.RelBuddy;
			if (SmallButton(new Rect(bx + (bw + gap), by, bw, 28f), hostile ? "HUNT" : "INVITE",
				hostile ? "Hunt him: a lair appears on the world map (he defends it himself, with or without a gang). His gear is your loot." : "Invite him to your colony for 3 days (Hospitality guest). +5 relation when he leaves."))
			{
				if (hostile)
				{
					Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("Hunt down " + h.pawn.LabelShortCap + "? A lair will appear on the world map, and his relation drops to Nemesis. His gear is your loot.", delegate
					{
						if (!mgr.TryStartHunt(hh, out string e2)) Fire(e2);
					}));
				}
				else if (!mgr.TryInvite(h, out string e3))
				{
					Fire(e3);
				}
			}

			if (h.borrowKind != 0)
			{
				if (SmallButton(new Rect(bx + (bw + gap) * 2f, by, bw, 28f), "RELEASE", "Send him (and his gang) home now."))
				{
					mgr.Release(hh, hh.pawn.LabelShortCap + " was released.");
				}
			}
			else
			{
				bool canHire = h.relation >= BountyHunter.RelBuddy;
				if (SmallButton(new Rect(bx + (bw + gap) * 2f, by, bw, 28f), "HIRE", "Hire him for 10 days: " + h.HireCost + " silver. He drops in with all his gear (needs relation Buddy, 25+).", canHire))
				{
					if (!canHire)
					{
						Fire("Needs relation Buddy (25) or better.");
					}
					else
					{
						Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("Hire " + h.pawn.LabelShortCap + " for 10 days for " + h.HireCost + " silver?", delegate
						{
							if (!mgr.TryHire(hh, out string e4)) Fire(e4);
						}));
					}
				}
			}

			if (SmallButton(new Rect(bx + (bw + gap) * 3f, by, bw - 10f, 28f), "RECRUIT", "Recruiting is disabled for now.", false))
			{
				Fire("Recruiting is disabled for now. Hire hunters instead.");
			}

			if (Prefs.DevMode)
			{
				float dy = row.y + 80f;
				if (SmallButton(new Rect(bx, dy, 70f, 18f), "GEAR", "DEV: re-roll weapon and armor.")) mgr.DevRerollGear(h);
				if (SmallButton(new Rect(bx + 74f, dy, 70f, 18f), "XENO", "DEV: re-roll xenotype and refresh textures.")) Messages.Message(mgr.DevRerollXeno(h), MessageTypeDefOf.NeutralEvent, false);
				if (SmallButton(new Rect(bx + 148f, dy, 70f, 18f), "NEW", "DEV: replace with a brand new hunter of the same tier.")) mgr.DevReplace(h);
				if (SmallButton(new Rect(bx + 222f, dy, 50f, 18f), "-10", "DEV: relation -10.")) h.relation = Mathf.Clamp(h.relation - 10, -100, 100);
				if (SmallButton(new Rect(bx + 276f, dy, 50f, 18f), "+10", "DEV: relation +10.")) h.relation = Mathf.Clamp(h.relation + 10, -100, 100);
			}
		}

		private void DrawTabLabel(Rect r, string label, int index)
		{
			bool sel = tab == index;
			Rect box = new Rect(r.x, r.y + 4f, r.width, r.height - 4f);
			Widgets.DrawBoxSolid(box, sel ? CardBg : PanelBg);
			if (!sel && Mouse.IsOver(box)) Widgets.DrawBoxSolid(box, new Color(1f, 1f, 1f, 0.05f));
			if (sel) Widgets.DrawBoxSolid(new Rect(box.x, box.yMax - 3f, box.width, 3f), Accent);
			Text.Font = GameFont.Small;
			Text.Anchor = TextAnchor.MiddleCenter;
			GUI.color = sel ? Color.white : Dim;
			Widgets.Label(box, label);
			Text.Anchor = TextAnchor.UpperLeft;
			GUI.color = Color.white;
			if (Widgets.ButtonInvisible(box))
			{
				tab = index;
				scroll = Vector2.zero;
			}
		}

		private static string Clip(string s, int max)
		{
			if (s.Length <= max) return s;
			return s.Substring(0, max).TrimEnd() + " [...]";
		}

		private void DrawRow(Rect row, BountyOffer o, BountyManager mgr, int now, int index)
		{
			DrawCard(new Rect(row.x + 6f, row.y + 3f, row.width - 12f, row.height - 6f), o.DifficultyColor);

			// portrait or icon box
			Rect portrait = new Rect(row.x + 18f, row.y + 12f, 76f, 76f);
			Widgets.DrawBoxSolid(portrait, new Color(0.08f, 0.09f, 0.1f));
			if (o.boss != null)
			{
				RenderTexture tex = PortraitsCache.Get(o.boss, new Vector2(76f, 76f), Rot4.South, new Vector3(0f, 0f, 0.1f), 1.5f);
				if (tex != null) GUI.DrawTexture(portrait, tex);
			}
			else
			{
				GUI.color = o.TypeColor;
				Texture2D typeIcon = o.Icon;
				if (typeIcon != null)
				{
					GUI.DrawTexture(portrait.ContractedBy(6f), typeIcon, ScaleMode.ScaleToFit);
				}
				else
				{
					Text.Anchor = TextAnchor.MiddleCenter;
					Text.Font = GameFont.Medium;
					Widgets.Label(portrait, o.TypeShort);
					Text.Font = GameFont.Small;
					Text.Anchor = TextAnchor.UpperLeft;
				}
			}
			if (o.boss != null)
			{
				GUI.color = o.TypeColor;
				Widgets.DrawBoxSolid(new Rect(portrait.x, portrait.y, 42f, 16f), new Color(0.04f, 0.04f, 0.05f, 0.85f));
				Text.Font = GameFont.Tiny;
				Widgets.Label(new Rect(portrait.x + 3f, portrait.y - 1f, 40f, 16f), o.TypeShort);
				Text.Font = GameFont.Small;
			}
			GUI.color = o.DifficultyColor;
			Widgets.DrawBox(portrait, 2);
			GUI.color = Color.white;
			bool reserved = !o.accepted && o.reservedBy != null;
			if (reserved)
			{
				Rect ic = new Rect(portrait.xMax - 34f, portrait.yMax - 34f, 34f, 34f);
				Widgets.DrawBoxSolid(ic, new Color(0.05f, 0.05f, 0.05f));
				RenderTexture rt = PortraitsCache.Get(o.reservedBy, new Vector2(34f, 34f), Rot4.South, new Vector3(0f, 0f, 0.1f), 1.5f);
				if (rt != null) GUI.DrawTexture(ic, rt);
				GUI.color = new Color(1f, 0.6f, 0.3f);
				Widgets.DrawBox(ic, 2);
				GUI.color = Color.white;
				TooltipHandler.TipRegion(ic, "Reserved by " + o.reservedBy.LabelShortCap);
			}

			// title + description
			float textX = portrait.xMax + 16f;
			float textW = row.width - textX - 285f;
			Text.Font = GameFont.Medium;
			Widgets.Label(new Rect(textX, row.y + 6f, textW, 30f), o.Title);
			Text.Font = GameFont.Small;
			if (reserved)
			{
				GUI.color = new Color(1f, 0.6f, 0.3f);
				BountyHunter rhh = mgr.HunterOf(o.reservedBy);
				string rl = "RESERVED  (" + o.reservedBy.LabelShortCap + (rhh != null && rhh.ChildAlive ? " + protege " + rhh.child.LabelShortCap : "") + ")";
				Widgets.Label(new Rect(textX + Text.CalcSize(o.Title).x * 1.25f + 14f, row.y + 12f, 260f, 24f), rl);
			}
			GUI.color = Dim;
			Widgets.Label(new Rect(textX, row.y + 36f, textW, 38f), Clip(o.Description, 125));
			float d = Distance(o);
			Color col;
			string t = o.accepted ? TimeLeft(o.missionDeadlineTick - now, out col) : TimeLeft(o.expireTick - now, out col);
			GUI.color = Dim;
			string info = (d >= 0f ? Mathf.RoundToInt(d) + " tiles away" : "distance unknown") + "   ";
			float infoW = Text.CalcSize(info).x;
			Widgets.Label(new Rect(textX, row.y + 74f, infoW + 4f, 22f), info);
			float cx = textX + infoW;
			GUI.color = o.DifficultyColor;
			float dw = Text.CalcSize(o.DifficultyLabel).x;
			Widgets.Label(new Rect(cx, row.y + 74f, dw + 4f, 22f), o.DifficultyLabel);
			cx += dw + 14f;
			GUI.color = Dim;
			string lab = o.accepted ? "Deadline " : "Expires in ";
			float lw = Text.CalcSize(lab).x;
			Widgets.Label(new Rect(cx, row.y + 74f, lw + 4f, 22f), lab);
			GUI.color = col;
			Widgets.Label(new Rect(cx + lw, row.y + 74f, 110f, 22f), t);
			float ex = cx + lw + 110f;
			bool tags = BHMod.Settings == null || BHMod.Settings.showPremiumTags;
			if (o.premium && tags)
			{
				GUI.color = Gold;
				Widgets.Label(new Rect(ex, row.y + 74f, 120f, 22f), "HIGH PAY");
				ex += 90f;
			}
			if (o.type == BountyType.Reinforce && tags)
			{
				GUI.color = new Color(1f, 0.4f, 0.4f);
				Widgets.Label(new Rect(ex, row.y + 74f, 120f, 22f), "URGENT");
			}
			GUI.color = Color.white;
			TooltipHandler.TipRegion(new Rect(textX, row.y, textW, 72f), o.Description);

			// right column: buttons + payout
			float bx = row.xMax - 262f;
			if (!o.accepted && reserved)
			{
				string rname = o.reservedBy.LabelShortCap;
				BountyHunter rh = mgr.HunterOf(o.reservedBy);
				bool canJoin = rh != null && rh.relation >= BountyHunter.RelBuddy;
				float sh = rh != null ? BountyOffer.PlayerCut(rh.relation) : 0.25f;
				Rect r1 = new Rect(bx, row.y + 12f, 112f, 32f);
				Rect r2 = new Rect(bx + 118f, row.y + 12f, 112f, 32f);
				if (!canJoin) GUI.color = new Color(1f, 1f, 1f, 0.45f);
				if (Widgets.ButtonText(r1, "ASK TO JOIN") && canJoin)
				{
					if (mgr.TryAskToJoin(o, out string r)) SoundDefOf.Quest_Accepted.PlayOneShotOnCamera();
					else Messages.Message(r, MessageTypeDefOf.RejectInput, false);
				}
				GUI.color = Color.white;
				TooltipHandler.TipRegion(r1, canJoin ? "You join his contract and get " + Mathf.RoundToInt(sh * 100f) + "% of the reward (25% at Buddy/Ally, 35% Friend, 50% Best friend)." : "Needs relation Buddy (25+) with " + rname + ".");
				if (Widgets.ButtonText(r2, "TAKE ANYWAY"))
				{
					if (mgr.TryTakeAnyway(o, out string r)) SoundDefOf.Quest_Accepted.PlayOneShotOnCamera();
					else Messages.Message(r, MessageTypeDefOf.RejectInput, false);
				}
				TooltipHandler.TipRegion(r2, "Take it for yourself. " + rname + " will show up on site with his gang to fight you, and your relation drops.");
			}
			else if (!o.accepted)
			{
				if (Widgets.ButtonText(new Rect(bx, row.y + 12f, 112f, 32f), "ACCEPT"))
				{
					if (mgr.TryAccept(o, null, out string reason))
					{
						SoundDefOf.Quest_Accepted.PlayOneShotOnCamera();
					}
					else
					{
						Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
					}
				}
				if (Widgets.ButtonText(new Rect(bx + 118f, row.y + 12f, 112f, 32f), "TEAM UP"))
				{
					TeamUpMenu(o, mgr);
				}
				TooltipHandler.TipRegion(new Rect(bx + 118f, row.y + 12f, 112f, 32f), "Take the contract with a friendly hunter (Buddy or better). He joins the fight with his gang, he takes 25-50% of the reward depending on relation, and your relation grows.");
			}
			else
			{
				if (Widgets.ButtonText(new Rect(bx, row.y + 12f, 112f, 32f), "MAP") && o.camp != null)
				{
					CameraJumper.TryJumpAndSelect(o.camp);
				}
				if (Widgets.ButtonText(new Rect(bx + 118f, row.y + 12f, 112f, 32f), "DROP"))
				{
					mgr.Abandon(o);
				}
			}
			Text.Font = GameFont.Tiny;
			GUI.color = Dim;
			Widgets.Label(new Rect(bx, row.y + 50f, 230f, 16f), o.partner != null ? "REWARD (AFTER CUT)" : "REWARD");
			Text.Font = GameFont.Medium;
			Text.Anchor = TextAnchor.MiddleLeft;
			GUI.color = o.accepted ? Gold : new Color(0.75f, 0.95f, 0.75f);
			string pay = o.type == BountyType.Hunt ? "His gear" : (o.Share + " silver");
			Widgets.Label(new Rect(bx, row.y + 62f, 240f, 28f), pay);
			GUI.color = Color.white;
			Text.Anchor = TextAnchor.UpperLeft;
			Text.Font = GameFont.Small;
		}

		private void TeamUpMenu(BountyOffer o, BountyManager mgr)
		{
			List<FloatMenuOption> opts = new List<FloatMenuOption>();
			foreach (BountyHunter h in mgr.hunters.Where(x => x.relation >= BountyHunter.RelBuddy && mgr.IsFree(x)).OrderByDescending(x => (int)x.tier))
			{
				BountyHunter hh = h;
				string label = h.pawn.LabelShortCap + " (" + h.TierLabel.ToLower() + ", " + h.RelationLabel + ")" + (h.hasGang ? " + gang" : "") + " - he takes " + Mathf.RoundToInt(Mathf.Lerp(0.5f, 0.25f, Mathf.InverseLerp(25f, 100f, h.relation)) * 100f) + "%";
				opts.Add(new FloatMenuOption(label, delegate
				{
					if (mgr.TryAccept(o, hh, out string reason))
					{
						SoundDefOf.Quest_Accepted.PlayOneShotOnCamera();
					}
					else
					{
						Messages.Message(reason, MessageTypeDefOf.RejectInput, false);
					}
				}));
			}
			if (opts.Count == 0)
			{
				opts.Add(new FloatMenuOption("No friendly hunter available (needs relation 25+)", null));
			}
			Find.WindowStack.Add(new FloatMenu(opts));
		}
	}
}
