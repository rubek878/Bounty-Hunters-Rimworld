using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace BountyHologram
{
	/// <summary>Target of "Hack" contracts. Needs a colonist with Intellectual 4+ standing next to it for a while.</summary>
	public class Building_HackTerminal : Building
	{
		public float progress;
		public bool hacked;

		public const int MinSkill = 4;

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Values.Look(ref progress, "progress");
			Scribe_Values.Look(ref hacked, "hacked");
		}

		public override string GetInspectString()
		{
			string s = base.GetInspectString();
			string add = hacked ? "Records downloaded." : "Not hacked yet (" + (progress * 100f).ToString("F0") + "%). Needs Intellectual " + MinSkill + "+.";
			return string.IsNullOrEmpty(s) ? add : s + "\n" + add;
		}

		public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
		{
			foreach (FloatMenuOption o in base.GetFloatMenuOptions(selPawn))
			{
				yield return o;
			}
			if (hacked)
			{
				yield break;
			}
			if (selPawn.skills == null || selPawn.skills.GetSkill(SkillDefOf.Intellectual).Level < MinSkill)
			{
				yield return new FloatMenuOption("Hack terminal (needs Intellectual " + MinSkill + "+)", null);
				yield break;
			}
			if (!selPawn.CanReach(this, PathEndMode.InteractionCell, Danger.Deadly))
			{
				yield return new FloatMenuOption("Hack terminal (can't reach)", null);
				yield break;
			}
			JobDef jd = DefDatabase<JobDef>.GetNamedSilentFail("BH_HackTerminal");
			if (jd == null)
			{
				yield break;
			}
			yield return new FloatMenuOption("Hack terminal", delegate
			{
				Job job = JobMaker.MakeJob(jd, this);
				selPawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
			});
		}

		public void Hack(Pawn hacker)
		{
			if (hacked) return;
			hacked = true;
			progress = 1f;
			Messages.Message((hacker != null ? hacker.LabelShortCap : "Someone") + " finished hacking the terminal.", this, MessageTypeDefOf.PositiveEvent, false);
		}
	}

	public class JobDriver_HackTerminal : JobDriver
	{
		private Building_HackTerminal Terminal => (Building_HackTerminal)job.targetA.Thing;

		public override bool TryMakePreToilReservations(bool errorOnFailed)
		{
			return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
		}

		protected override IEnumerable<Toil> MakeNewToils()
		{
			this.FailOnDespawnedOrNull(TargetIndex.A);
			this.FailOn(() => Terminal.hacked);
			yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.InteractionCell);
			Toil hack = new Toil();
			hack.defaultCompleteMode = ToilCompleteMode.Never;
			hack.tickAction = delegate
			{
				int lvl = pawn.skills != null ? pawn.skills.GetSkill(SkillDefOf.Intellectual).Level : 0;
				Terminal.progress += (1f + lvl * 0.15f) / 4000f;
				pawn.skills?.Learn(SkillDefOf.Intellectual, 0.08f);
				pawn.rotationTracker.FaceTarget(Terminal);
				if (Terminal.progress >= 1f)
				{
					ReadyForNextToil();
				}
			};
			hack.WithProgressBar(TargetIndex.A, () => Terminal.progress);
			yield return hack;
			yield return Toils_General.Do(delegate { Terminal.Hack(pawn); });
		}
	}
}
