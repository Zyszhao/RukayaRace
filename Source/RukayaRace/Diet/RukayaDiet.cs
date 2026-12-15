using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RukayaRace.Diet
{
    public enum RukayaDietKind
    {
        None = 0,
        Vegan = 1,
        Insect = 2,
        Blood = 3
    }

    public static class RukayaDietUtility
    {
        public const string VeganGeneDefName = "Rukaya_DietVegan";
        public const string InsectGeneDefName = "Rukaya_DietInsect";
        public const string BloodGeneDefName = "Rukaya_DietBlood";

        public const float ReducedNutritionFactor = 0.6f;
        public const float HemogenPackNutritionFactor = 3.5f;
        public const float BloodfeedExtraNutrition = 0.45f;
        public const int GraceTicks = 3 * GenDate.TicksPerDay;
        public const int SevereTicks = 6 * GenDate.TicksPerDay;

        private static ThingDef cachedFigDef;
        private static bool figDefResolved;
        private static ThingDef cachedFigDriedDef;
        private static bool figDriedDefResolved;
        private static ThingDef cachedBerriesDef;
        private static bool berriesDefResolved;

        private static ThingDef FigDef
        {
            get
            {
                if (!figDefResolved)
                {
                    figDefResolved = true;
                    cachedFigDef = DefDatabase<ThingDef>.GetNamedSilentFail("Rukaya_Fig");
                }
                return cachedFigDef;
            }
        }

        private static ThingDef FigDriedDef
        {
            get
            {
                if (!figDriedDefResolved)
                {
                    figDriedDefResolved = true;
                    cachedFigDriedDef = DefDatabase<ThingDef>.GetNamedSilentFail("Rukaya_FigDried");
                }
                return cachedFigDriedDef;
            }
        }

        private static ThingDef BerriesDef
        {
            get
            {
                if (!berriesDefResolved)
                {
                    berriesDefResolved = true;
                    cachedBerriesDef = DefDatabase<ThingDef>.GetNamedSilentFail("RawBerries");
                }
                return cachedBerriesDef;
            }
        }

        public static Gene_RukayaDiet GetDietGene(Pawn pawn)
        {
            List<Gene> genes = pawn?.genes?.GenesListForReading;
            if (genes == null) return null;
            for (int i = 0; i < genes.Count; i++)
            {
                if (genes[i] is Gene_RukayaDiet dietGene && dietGene.Active)
                    return dietGene;
            }
            return null;
        }

        public static RukayaDietKind GetDietKind(Pawn pawn)
        {
            Gene_RukayaDiet gene = GetDietGene(pawn);
            return gene?.DietKind ?? RukayaDietKind.None;
        }

        public static bool ContainsFoodDef(Thing food, ThingDef targetDef)
        {
            if (food == null || targetDef == null)
                return false;
            if (food.def == targetDef)
                return true;
            CompIngredients ingredients = food.TryGetComp<CompIngredients>();
            return ingredients?.ingredients != null && ingredients.ingredients.Contains(targetDef);
        }

        public static bool ContainsFig(Thing food) =>
            ContainsFoodDef(food, FigDef) || ContainsFoodDef(food, FigDriedDef);

        public static bool ContainsBerries(Thing food) => ContainsFoodDef(food, BerriesDef);

        public static bool IsHemogenPack(Thing food) =>
            food != null && ModsConfig.BiotechActive && food.def == ThingDefOf.HemogenPack;

        // Any includes milk/eggs. We deliberately treat only FoodKind.Meat as meat for vegan Rukaya.
        public static bool IsMeat(Thing food) => food != null && FoodUtility.GetFoodKind(food) == FoodKind.Meat;

        public static bool IsInsectJelly(Thing food) =>
            food != null && ContainsFoodDef(food, ThingDefOf.InsectJelly);

        public static bool IsInsectFood(Thing food)
        {
            if (food == null) return false;
            if (food.def == ThingDefOf.InsectJelly) return true;
            if (food is Corpse corpse)
                return corpse.InnerPawn?.RaceProps?.FleshType == FleshTypeDefOf.Insectoid;
            if (FoodUtility.GetMeatSourceCategory(food.def) == MeatSourceCategory.Insect)
                return true;
            CompIngredients ingredients = food.TryGetComp<CompIngredients>();
            if (ingredients?.ingredients != null)
            {
                for (int i = 0; i < ingredients.ingredients.Count; i++)
                {
                    ThingDef ing = ingredients.ingredients[i];
                    if (ing == ThingDefOf.InsectJelly || FoodUtility.GetMeatSourceCategory(ing) == MeatSourceCategory.Insect)
                        return true;
                }
            }
            return false;
        }

        public static bool SatisfiesVegetarianNeed(Thing food)
        {
            return food?.def?.IsNutritionGivingIngestible == true
                && !food.def.IsDrug
                && !IsHemogenPack(food)
                && !IsMeat(food);
        }

        public static bool SatisfiesInsectNeed(Thing food)
        {
            return food?.def?.IsNutritionGivingIngestible == true
                && !food.def.IsDrug
                && !IsHemogenPack(food)
                && IsInsectFood(food);
        }

        public static bool SatisfiesDietNeed(RukayaDietKind kind, Thing food) => kind switch
        {
            RukayaDietKind.Vegan => SatisfiesVegetarianNeed(food),
            RukayaDietKind.Insect => SatisfiesInsectNeed(food),
            RukayaDietKind.Blood => IsHemogenPack(food),
            _ => false
        };

        public static float GetNutritionFactor(RukayaDietKind kind, Thing food)
        {
            if (food?.def?.IsNutritionGivingIngestible != true) return 1f;
            switch (kind)
            {
                case RukayaDietKind.Vegan:
                    return IsMeat(food) ? ReducedNutritionFactor : 1f;
                case RukayaDietKind.Insect:
                    if (food.def.IsDrug || IsHemogenPack(food)) return 1f;
                    return IsInsectFood(food) ? 1f : ReducedNutritionFactor;
                case RukayaDietKind.Blood:
                    if (IsHemogenPack(food)) return HemogenPackNutritionFactor;
                    return food.def.IsDrug ? 1f : ReducedNutritionFactor;
                default:
                    return 1f;
            }
        }

        public static int LackStage(int elapsedTicks)
        {
            if (elapsedTicks >= SevereTicks)
                return 1;
            return elapsedTicks > GraceTicks ? 0 : -1;
        }
    }

    public class Gene_RukayaDiet : Gene
    {
        private int lastSatisfiedTick;

        public RukayaDietKind DietKind => def.defName switch
        {
            RukayaDietUtility.VeganGeneDefName => RukayaDietKind.Vegan,
            RukayaDietUtility.InsectGeneDefName => RukayaDietKind.Insect,
            RukayaDietUtility.BloodGeneDefName => RukayaDietKind.Blood,
            _ => RukayaDietKind.None
        };

        public int TicksSinceSatisfied => Math.Max(0, (Find.TickManager?.TicksGame ?? 0) - lastSatisfiedTick);

        public override void PostAdd()
        {
            base.PostAdd();
            lastSatisfiedTick = Find.TickManager?.TicksGame ?? 0;
        }

        public void SetElapsedTicks(int elapsedTicks)
        {
            int now = Find.TickManager?.TicksGame ?? 0;
            lastSatisfiedTick = now - Math.Max(0, elapsedTicks);
            pawn?.needs?.mood?.thoughts?.situational?.Notify_SituationalThoughtsDirty();
        }

        public void ResetSatisfiedClock() => SetElapsedTicks(0);

        public void Notify_DietSatisfied(bool ateFig, bool ateBerries, bool ateJelly, bool freshBloodfeed)
        {
            ResetSatisfiedClock();
            MemoryThoughtHandler memories = pawn?.needs?.mood?.thoughts?.memories;
            if (memories == null) return;

            switch (DietKind)
            {
                case RukayaDietKind.Vegan:
                    if (RukayaDietDefOf.Rukaya_AteVegetarian != null)
                        memories.TryGainMemory(RukayaDietDefOf.Rukaya_AteVegetarian);
                    if (ateFig && RukayaDietDefOf.Rukaya_AteFig != null)
                    {
                        if (RukayaDietDefOf.Rukaya_AteBerries != null)
                            memories.RemoveMemoriesOfDef(RukayaDietDefOf.Rukaya_AteBerries);
                        memories.TryGainMemory(RukayaDietDefOf.Rukaya_AteFig);
                    }
                    else if (ateBerries && RukayaDietDefOf.Rukaya_AteBerries != null
                        && (RukayaDietDefOf.Rukaya_AteFig == null || memories.GetFirstMemoryOfDef(RukayaDietDefOf.Rukaya_AteFig) == null))
                    {
                        memories.TryGainMemory(RukayaDietDefOf.Rukaya_AteBerries);
                    }
                    break;

                case RukayaDietKind.Insect:
                    if (RukayaDietDefOf.Rukaya_AteInsect != null)
                        memories.TryGainMemory(RukayaDietDefOf.Rukaya_AteInsect);
                    if (ateJelly && RukayaDietDefOf.Rukaya_AteInsectJelly != null)
                        memories.TryGainMemory(RukayaDietDefOf.Rukaya_AteInsectJelly);
                    break;

                case RukayaDietKind.Blood:
                    if (freshBloodfeed)
                    {
                        if (RukayaDietDefOf.Rukaya_DrankHemogenPack != null)
                            memories.RemoveMemoriesOfDef(RukayaDietDefOf.Rukaya_DrankHemogenPack);
                        if (RukayaDietDefOf.Rukaya_FreshBloodfeed != null)
                            memories.TryGainMemory(RukayaDietDefOf.Rukaya_FreshBloodfeed);
                    }
                    else if (RukayaDietDefOf.Rukaya_DrankHemogenPack != null
                        && (RukayaDietDefOf.Rukaya_FreshBloodfeed == null || memories.GetFirstMemoryOfDef(RukayaDietDefOf.Rukaya_FreshBloodfeed) == null))
                    {
                        memories.TryGainMemory(RukayaDietDefOf.Rukaya_DrankHemogenPack);
                    }
                    break;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref lastSatisfiedTick, "lastSatisfiedTick");
        }
    }

    public class CompProperties_RukayaDiet : CompProperties
    {
        public CompProperties_RukayaDiet() => compClass = typeof(CompRukayaDiet);
    }

    // 保留旧存档兼容组件与状态面板展示；实际食性逻辑统一由 Gene_RukayaDiet 承载。
    public class CompRukayaDiet : ThingComp
    {
        private int lastVegetarianMealTick;

        public int LegacyTicksSinceVegetarianMeal => Math.Max(0, (Find.TickManager?.TicksGame ?? 0) - lastVegetarianMealTick);

        public override void Initialize(CompProperties props)
        {
            base.Initialize(props);
            lastVegetarianMealTick = Find.TickManager?.TicksGame ?? 0;
        }

        public override IEnumerable<StatDrawEntry> SpecialDisplayStats()
        {
            Gene_RukayaDiet gene = RukayaDietUtility.GetDietGene(parent as Pawn);
            if (gene == null) yield break;

            string valueKey;
            string descKey;
            string lastKey;
            switch (gene.DietKind)
            {
                case RukayaDietKind.Vegan:
                    valueKey = "Rukaya_DietInfoValue";
                    descKey = "Rukaya_DietInfoDescription";
                    lastKey = "Rukaya_DietLastVegetarianMeal";
                    break;
                case RukayaDietKind.Insect:
                    valueKey = "Rukaya_DietInsectInfoValue";
                    descKey = "Rukaya_DietInsectInfoDescription";
                    lastKey = "Rukaya_DietLastInsectMeal";
                    break;
                case RukayaDietKind.Blood:
                    valueKey = "Rukaya_DietBloodInfoValue";
                    descKey = "Rukaya_DietBloodInfoDescription";
                    lastKey = "Rukaya_DietLastBloodMeal";
                    break;
                default:
                    yield break;
            }

            yield return new StatDrawEntry(StatCategoryDefOf.BasicsPawn,
                "Rukaya_DietInfoLabel".Translate(),
                valueKey.Translate(),
                descKey.Translate() + "\n\n"
                    + lastKey.Translate(GenDate.ToStringTicksToPeriod(gene.TicksSinceSatisfied)),
                2100);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref lastVegetarianMealTick, "lastVegetarianMealTick");
        }
    }

    public abstract class ThoughtWorker_RukayaDietLackBase : ThoughtWorker
    {
        protected abstract RukayaDietKind RequiredKind { get; }

        protected override ThoughtState CurrentStateInternal(Pawn p)
        {
            if (p == null || p.DevelopmentalStage.Baby())
                return ThoughtState.Inactive;
            Gene_RukayaDiet gene = RukayaDietUtility.GetDietGene(p);
            if (gene == null || gene.DietKind != RequiredKind)
                return ThoughtState.Inactive;
            int stage = RukayaDietUtility.LackStage(gene.TicksSinceSatisfied);
            return stage < 0 ? ThoughtState.Inactive : ThoughtState.ActiveAtStage(stage);
        }
    }

    public class ThoughtWorker_RukayaVegetarianLack : ThoughtWorker_RukayaDietLackBase
    {
        protected override RukayaDietKind RequiredKind => RukayaDietKind.Vegan;
    }

    public class ThoughtWorker_RukayaInsectLack : ThoughtWorker_RukayaDietLackBase
    {
        protected override RukayaDietKind RequiredKind => RukayaDietKind.Insect;
    }

    public class ThoughtWorker_RukayaBloodLack : ThoughtWorker_RukayaDietLackBase
    {
        protected override RukayaDietKind RequiredKind => RukayaDietKind.Blood;
    }

    [DefOf]
    public static class RukayaDietDefOf
    {
        public static ThoughtDef Rukaya_AteVegetarian;
        public static ThoughtDef Rukaya_AteBerries;
        public static ThoughtDef Rukaya_AteFig;
        public static ThoughtDef Rukaya_AteInsect;
        public static ThoughtDef Rukaya_AteInsectJelly;
        public static ThoughtDef Rukaya_DrankHemogenPack;
        public static ThoughtDef Rukaya_FreshBloodfeed;

        static RukayaDietDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(RukayaDietDefOf));
    }
}
