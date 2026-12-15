using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RukayaRace.Diet
{
    public abstract class Need_RukayaDietBase : Need
    {
        protected abstract RukayaDietKind RequiredKind { get; }
        protected abstract string LastMealKey { get; }
        protected abstract string AtMinimumKey { get; }

        private Gene_RukayaDiet Diet
        {
            get
            {
                Gene_RukayaDiet gene = RukayaDietUtility.GetDietGene(pawn);
                return gene != null && gene.DietKind == RequiredKind ? gene : null;
            }
        }

        protected Need_RukayaDietBase(Pawn pawn) : base(pawn)
        {
            threshPercents = new List<float> { 0.5f };
        }

        public override float CurLevel
        {
            get => Math.Clamp(1f - (float)(Diet?.TicksSinceSatisfied ?? 0) / RukayaDietUtility.SevereTicks, 0f, 1f);
            set => Diet?.SetElapsedTicks((int)Math.Round((1f - Math.Clamp(value, 0f, 1f)) * RukayaDietUtility.SevereTicks));
        }

        public override bool ShowOnNeedList => base.ShowOnNeedList
            && !pawn.DevelopmentalStage.Baby() && Diet != null;

        public override void SetInitialLevel() { }

        public override void NeedInterval() { }

        public override void ExposeData()
        {
            Scribe_Defs.Look(ref def, "def");
        }

        public override string GetTipString()
        {
            int elapsedTicks = Diet?.TicksSinceSatisfied ?? 0;
            int stage = RukayaDietUtility.LackStage(elapsedTicks);
            string state = (stage < 0 ? "Rukaya_DietNeedGrace" : stage == 0 ? "Rukaya_DietNeedLack" : "Rukaya_DietNeedSevere").Translate();
            string next;
            if (stage < 0)
                next = "Rukaya_DietNeedNextMild".Translate(GenDate.ToStringTicksToPeriod(RukayaDietUtility.GraceTicks + 1 - elapsedTicks));
            else if (stage == 0)
                next = "Rukaya_DietNeedNextSevere".Translate(GenDate.ToStringTicksToPeriod(RukayaDietUtility.SevereTicks - elapsedTicks));
            else
                next = AtMinimumKey.Translate();

            return LabelCap + ": " + CurLevelPercentage.ToStringPercent() + "\n" + def.description
                + "\n\n" + LastMealKey.Translate(GenDate.ToStringTicksToPeriod(elapsedTicks))
                + "\n" + state + "\n" + next;
        }
    }

    public class Need_RukayaVegetarian : Need_RukayaDietBase
    {
        public Need_RukayaVegetarian(Pawn pawn) : base(pawn) { }
        protected override RukayaDietKind RequiredKind => RukayaDietKind.Vegan;
        protected override string LastMealKey => "Rukaya_DietLastVegetarianMeal";
        protected override string AtMinimumKey => "Rukaya_DietNeedAtMinimum";
    }

    public class Need_RukayaInsect : Need_RukayaDietBase
    {
        public Need_RukayaInsect(Pawn pawn) : base(pawn) { }
        protected override RukayaDietKind RequiredKind => RukayaDietKind.Insect;
        protected override string LastMealKey => "Rukaya_DietLastInsectMeal";
        protected override string AtMinimumKey => "Rukaya_DietInsectNeedAtMinimum";
    }

    public class Need_RukayaBlood : Need_RukayaDietBase
    {
        public Need_RukayaBlood(Pawn pawn) : base(pawn) { }
        protected override RukayaDietKind RequiredKind => RukayaDietKind.Blood;
        protected override string LastMealKey => "Rukaya_DietLastBloodMeal";
        protected override string AtMinimumKey => "Rukaya_DietBloodNeedAtMinimum";
    }
}
