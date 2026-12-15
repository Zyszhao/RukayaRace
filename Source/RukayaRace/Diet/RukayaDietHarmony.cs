using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RukayaRace.Diet
{
    [HarmonyPatch(typeof(GeneUtility), nameof(GeneUtility.SatisfyChemicalGenes))]
    public static class RukayaBorrowedDietCarePatch
    {
        public static void Postfix(Pawn pawn)
        {
            Gene_RukayaDiet diet = RukayaDietUtility.GetDietGene(pawn);
            if (diet == null
                || pawn.Dead || pawn.Destroyed || pawn.Suspended
                || pawn.DevelopmentalStage.Baby() || pawn.Spawned
                || !pawn.IsWorldPawn() || pawn.IsCaravanMember()
                || PawnUtility.IsTravelingInTransportPodWorldObject(pawn))
                return;

            if (pawn.IsBorrowedByAnyFaction())
                diet.SetElapsedTicks(0);
        }
    }

    [HarmonyPatch(typeof(Pawn_NeedsTracker), "ShouldHaveNeed")]
    public static class RukayaVegetarianNeedFilterPatch
    {
        public static void Postfix(NeedDef nd, Pawn ___pawn, ref bool __result)
        {
            if (nd.needClass == typeof(Need_RukayaVegetarian))
                __result &= RukayaDietUtility.GetDietKind(___pawn) == RukayaDietKind.Vegan && !___pawn.DevelopmentalStage.Baby();
            else if (nd.needClass == typeof(Need_RukayaInsect))
                __result &= RukayaDietUtility.GetDietKind(___pawn) == RukayaDietKind.Insect && !___pawn.DevelopmentalStage.Baby();
            else if (nd.needClass == typeof(Need_RukayaBlood))
                __result &= RukayaDietUtility.GetDietKind(___pawn) == RukayaDietKind.Blood && !___pawn.DevelopmentalStage.Baby();
        }
    }

    [HarmonyPatch(typeof(FoodUtility), nameof(FoodUtility.NutritionForEater))]
    public static class RukayaDietNutritionPatch
    {
        public static void Postfix(Pawn eater, Thing food, ref float __result)
        {
            RukayaDietKind kind = RukayaDietUtility.GetDietKind(eater);
            if (kind != RukayaDietKind.None)
                __result *= RukayaDietUtility.GetNutritionFactor(kind, food);
        }
    }

    [HarmonyPatch(typeof(Corpse), "IngestedCalculateAmounts")]
    public static class RukayaDietCorpseNutritionPatch
    {
        private static bool ShouldReduceCorpseNutrition(Corpse corpse, Pawn ingester)
        {
            RukayaDietKind kind = RukayaDietUtility.GetDietKind(ingester);
            return kind switch
            {
                RukayaDietKind.Vegan => true,
                RukayaDietKind.Blood => true,
                RukayaDietKind.Insect => corpse?.InnerPawn?.RaceProps?.FleshType != FleshTypeDefOf.Insectoid,
                _ => false
            };
        }

        public static void Prefix(Corpse __instance, Pawn ingester, ref float nutritionWanted)
        {
            if (ShouldReduceCorpseNutrition(__instance, ingester))
                nutritionWanted /= RukayaDietUtility.ReducedNutritionFactor;
        }

        public static void Postfix(Corpse __instance, Pawn ingester, ref float nutritionIngested)
        {
            if (ShouldReduceCorpseNutrition(__instance, ingester))
                nutritionIngested *= RukayaDietUtility.ReducedNutritionFactor;
        }
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.Ingested))]
    public static class RukayaDietIngestedPatch
    {
        public struct IngestState
        {
            public RukayaDietKind Kind;
            public bool Satisfies;
            public bool AteFig;
            public bool AteBerries;
            public bool AteJelly;
        }

        public static void Prefix(Thing __instance, Pawn ingester, out IngestState __state)
        {
            RukayaDietKind kind = RukayaDietUtility.GetDietKind(ingester);
            if (!__instance.Destroyed && __instance.IngestibleNow && kind != RukayaDietKind.None)
            {
                __state = new IngestState
                {
                    Kind = kind,
                    Satisfies = RukayaDietUtility.SatisfiesDietNeed(kind, __instance),
                    AteFig = kind == RukayaDietKind.Vegan && RukayaDietUtility.ContainsFig(__instance),
                    AteBerries = kind == RukayaDietKind.Vegan && RukayaDietUtility.ContainsBerries(__instance),
                    AteJelly = kind == RukayaDietKind.Insect && RukayaDietUtility.IsInsectJelly(__instance)
                };
            }
            else
            {
                __state = default;
            }
        }

        public static void Postfix(Pawn ingester, float __result, IngestState __state)
        {
            if (__result <= 0f || ingester.Dead || __state.Kind == RukayaDietKind.None)
                return;

            Gene_RukayaDiet diet = RukayaDietUtility.GetDietGene(ingester);
            if (diet == null || diet.DietKind != __state.Kind)
                return;

            if (__state.Satisfies)
                diet.Notify_DietSatisfied(__state.AteFig, __state.AteBerries, __state.AteJelly, freshBloodfeed: false);
        }
    }

    [HarmonyPatch(typeof(SanguophageUtility), nameof(SanguophageUtility.DoBite))]
    public static class RukayaBloodfeedNutritionPatch
    {
        public static void Postfix(Pawn biter, Pawn victim, float targetBloodLoss)
        {
            if (biter == null || biter.Dead || victim == null)
                return;

            Gene_RukayaDiet diet = RukayaDietUtility.GetDietGene(biter);
            if (diet == null || diet.DietKind != RukayaDietKind.Blood)
                return;

            float factor = SanguophageUtility.HemogenGainBloodlossFactor(victim, targetBloodLoss);
            if (biter.needs?.food != null && factor > 0f)
                biter.needs.food.CurLevel += RukayaDietUtility.BloodfeedExtraNutrition * factor;

            diet.Notify_DietSatisfied(ateFig: false, ateBerries: false, ateJelly: false, freshBloodfeed: true);
        }
    }
}
