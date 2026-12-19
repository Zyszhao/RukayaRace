using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RukayaRace.Buildings;
using RukayaRace.Diet;
using Verse;

namespace RukayaRace.Genetics
{
    public static class RukayaGenetics
    {
        internal const string XenotypeName = "Rukaya_Xenotype";
        internal const string InsectivorousXenotypeName = "Rukaya_Xenotype_Insectivorous";
        internal const string VampireXenotypeName = "Rukaya_Xenotype_Vampire";
        internal const string LegacyPhysiology = "Rukaya_LegacyPhysiology";

        internal static bool IsRukaya(Pawn pawn) => pawn?.def?.defName == "Alien_Rukaya";

        internal static bool IsRukayaXenotype(XenotypeDef xenotype) =>
            xenotype != null && (xenotype.defName == XenotypeName
                || xenotype.defName == InsectivorousXenotypeName
                || xenotype.defName == VampireXenotypeName);

        internal static void RemoveLegacyPhysiology(Pawn pawn)
        {
            HediffDef legacy = DefDatabase<HediffDef>.GetNamed(LegacyPhysiology);
            foreach (Hediff hediff in pawn.health.hediffSet.hediffs.Where(h => h.def == legacy).ToList())
                pawn.health.RemoveHediff(hediff);
        }

        internal static bool IsUnmodifiedBaseliner(Pawn pawn)
        {
            Pawn_GeneTracker genes = pawn.genes;
            // Old vanilla generation can leave cosmetic hair/melanin genes. Treat all
            // other endogenes, named custom xenotypes and any xenogenes as player edits.
            return genes != null && genes.Xenotype == XenotypeDefOf.Baseliner
                && string.IsNullOrEmpty(genes.xenotypeName) && genes.iconDef == null && genes.Xenogenes.Count == 0
                && genes.Endogenes.All(g => g.def.biostatMet == 0
                    && (g.def.displayCategory?.defName == "HairColor"
                        || g.def.defName.StartsWith("Skin_Melanin", StringComparison.Ordinal)));
        }
    }

    // Selects the xenotype before a NEW pawn's biography and genes are generated.
    // When the target faction already defines a Rukaya xenotypeSet, defer to vanilla
    // weighted selection so faction ratios (75/25, 80/15/5, 34/33/33) apply naturally.
    [HarmonyPatch(typeof(PawnGenerator), nameof(PawnGenerator.GetXenotypeForGeneratedPawn))]
    public static class Patch_RukayaDefaultXenotype
    {
        [HarmonyPrefix]
        public static bool Prefix(PawnGenerationRequest request, ref XenotypeDef __result)
        {
            if (!ModsConfig.BiotechActive || request.KindDef?.race?.defName != "Alien_Rukaya"
                || request.ForcedXenotype != null || request.ForcedCustomXenotype != null
                || !request.AllowedXenotypes.NullOrEmpty() || request.ForceBaselinerChance > 0f)
                return true;

            if (!request.ForcedEndogenes.NullOrEmpty() || !request.ForcedXenogenes.NullOrEmpty())
            {
                __result = XenotypeDefOf.Baseliner;
                return false;
            }

            if (request.Faction?.def?.xenotypeSet != null
                && request.KindDef?.useFactionXenotypes != false
                && HasRukayaXenotype(request.Faction.def.xenotypeSet))
                return true;

            XenotypeSet fallbackSet = request.KindDef?.defaultFactionDef?.xenotypeSet;
            if (fallbackSet != null && fallbackSet.Count > 0)
            {
                if (Enumerable.Range(0, fallbackSet.Count)
                    .Select(i => fallbackSet[i])
                    .Where(x => x.xenotype != null && (!request.MustBeCapableOfViolence || x.xenotype.canGenerateAsCombatant))
                    .TryRandomElementByWeight(x => x.chance, out XenotypeChance picked))
                {
                    __result = picked.xenotype;
                    return false;
                }
            }

            __result = DefDatabase<XenotypeDef>.GetNamed(RukayaGenetics.XenotypeName);
            return false;
        }

        private static bool HasRukayaXenotype(XenotypeSet set)
        {
            for (int i = 0; i < set.Count; i++)
            {
                if (RukayaGenetics.IsRukayaXenotype(set[i].xenotype))
                    return true;
            }
            return false;
        }
    }

    // Prevents factionless or non-Rukaya-faction spawns from pulling foreign faction
    // backstoryFilters (e.g. Kiiro or vanilla human) onto adult Rukaya pawns while
    // preserving faction-specific backstory weighting across all Rukaya factions.
    [HarmonyPatch(typeof(PawnBioAndNameGenerator), "GetBackstoryCategoryFiltersFor")]
    public static class Patch_RukayaBackstoryFactionFilter
    {
        [HarmonyPrefix]
        public static void Prefix(Pawn pawn, ref FactionDef faction)
        {
            if (!RukayaGenetics.IsRukaya(pawn) || pawn.DevelopmentalStage.Juvenile())
                return;

            if (IsRukayaBackstoryFaction(faction))
                return;

            FactionDef fallback = pawn.kindDef?.defaultFactionDef;
            if (IsRukayaBackstoryFaction(fallback))
            {
                faction = fallback;
                return;
            }

            faction = DefDatabase<FactionDef>.GetNamedSilentFail("Rukaya_PlayerFaction") ?? fallback ?? faction;
        }

        private static bool IsRukayaBackstoryFaction(FactionDef faction)
        {
            if (faction == null)
                return false;

            if (faction.defName == "Rukaya_PlayerFaction"
                || faction.defName == "Rukaya_DrifterAlliance"
                || faction.defName == "Rukaya_BrokenStarCorps")
                return true;

            if (faction.backstoryFilters.NullOrEmpty())
                return false;

            foreach (BackstoryCategoryFilter filter in faction.backstoryFilters)
            {
                if (filter == null)
                    return false;

                bool hasAny = false;
                if (!AllRukayaCategories(filter.categories, ref hasAny)
                    || !AllRukayaCategories(filter.categoriesChildhood, ref hasAny)
                    || !AllRukayaCategories(filter.categoriesAdulthood, ref hasAny)
                    || !hasAny)
                    return false;
            }

            return true;
        }

        private static bool AllRukayaCategories(List<string> categories, ref bool hasAny)
        {
            if (categories.NullOrEmpty())
                return true;

            foreach (string category in categories)
            {
                hasAny = true;
                if (string.IsNullOrEmpty(category) || !category.StartsWith("Rukaya_", StringComparison.Ordinal))
                    return false;
            }

            return true;
        }
    }

    public sealed class CompProperties_RukayaGenetics : CompProperties
    {
        public CompProperties_RukayaGenetics() => compClass = typeof(CompRukayaGenetics);
    }

    public sealed class CompRukayaGenetics : ThingComp
    {
        private const int CurrentMigrationVersion = 4;

        // New pawns begin at the current version. Missing fields in old saves load as
        // zero. Per-pawn serialization also covers corpses and nested thing holders.
        private int migrationVersion = CurrentMigrationVersion;
        private bool defaultMigrationPending;

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref migrationVersion, "rukayaGeneticsVersion", 0);
            Scribe_Values.Look(ref defaultMigrationPending, "rukayaDefaultGeneticsMigrationPending", false);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && migrationVersion < CurrentMigrationVersion)
                LongEventHandler.ExecuteWhenFinished(MigrateLegacyPawn);
        }

        private void MigrateLegacyPawn()
        {
            if (migrationVersion >= CurrentMigrationVersion || parent is not Pawn pawn || !RukayaGenetics.IsRukaya(pawn))
                return;

            try
            {
                XenotypeDef xenotype = DefDatabase<XenotypeDef>.GetNamed(RukayaGenetics.XenotypeName);
                if (migrationVersion < 1)
                {
                    if (ModsConfig.BiotechActive && (defaultMigrationPending || RukayaGenetics.IsUnmodifiedBaseliner(pawn)))
                    {
                        defaultMigrationPending = true;
                        foreach (GeneDef gene in xenotype.genes)
                        {
                            if (!pawn.genes.Endogenes.Any(g => g.def == gene))
                                pawn.genes.AddGene(gene, xenogene: false);
                        }
                        pawn.genes.SetXenotypeDirect(xenotype);
                        RukayaGenetics.RemoveLegacyPhysiology(pawn);
                    }
                    else if (pawn.genes?.Xenotype != xenotype)
                    {
                        HediffDef legacy = DefDatabase<HediffDef>.GetNamed(RukayaGenetics.LegacyPhysiology);
                        if (!pawn.health.hediffSet.HasHediff(legacy)) pawn.health.AddHediff(legacy);
                    }
                    migrationVersion = 1;
                    defaultMigrationPending = false;
                }

                if (ModsConfig.BiotechActive && pawn.genes?.Xenotype == xenotype)
                {
                    if (migrationVersion < 3)
                    {
                        Gene strongImmunity = pawn.genes.Endogenes.FirstOrDefault(g => g.def.defName == "Immunity_Strong");
                        if (strongImmunity != null)
                        {
                            if (!pawn.genes.Endogenes.Any(g => g.def.defName == "Immunity_SuperStrong"))
                                pawn.genes.AddGene(DefDatabase<GeneDef>.GetNamed("Immunity_SuperStrong"), xenogene: false);
                            pawn.genes.RemoveGene(strongImmunity);
                        }
                        foreach (Gene gene in pawn.genes.Endogenes.Where(g => g.def.defName == "AptitudePoor_Construction").ToList())
                            pawn.genes.RemoveGene(gene);
                        if (!pawn.genes.Endogenes.Any(g => g.def.defName == "Rukaya_WeatherSensitive"))
                            pawn.genes.AddGene(DefDatabase<GeneDef>.GetNamed("Rukaya_WeatherSensitive"), xenogene: false);
                    }

                    if (migrationVersion < 4)
                    {
                        GeneDef hangingSleep = DefDatabase<GeneDef>.GetNamedSilentFail(RukayaHangingSleep.HangingSleepGeneDefName);
                        if (hangingSleep != null && !pawn.genes.Endogenes.Any(g => g.def == hangingSleep))
                            pawn.genes.AddGene(hangingSleep, xenogene: false);

                        if (RukayaDietUtility.GetDietGene(pawn) == null)
                        {
                            GeneDef dietVegan = DefDatabase<GeneDef>.GetNamedSilentFail(RukayaDietUtility.VeganGeneDefName);
                            if (dietVegan != null)
                            {
                                pawn.genes.AddGene(dietVegan, xenogene: false);
                                CompRukayaDiet legacyDietComp = pawn.TryGetComp<CompRukayaDiet>();
                                Gene_RukayaDiet newDietGene = RukayaDietUtility.GetDietGene(pawn);
                                if (legacyDietComp != null && newDietGene != null)
                                    newDietGene.SetElapsedTicks(legacyDietComp.LegacyTicksSinceVegetarianMeal);
                            }
                        }
                    }
                }
                migrationVersion = CurrentMigrationVersion;
            }
            catch (Exception exception)
            {
                Log.Error("[Rukaya] 卢卡娅种旧档迁移失败，将在下次读档时重试：" + pawn.ThingID + "\n" + exception);
            }
        }
    }

    // An intentional later conversion to a complete Rukaya xenotype must not keep
    // old-base compensation. Direct identity-only changes must not remove it.
    [HarmonyPatch(typeof(Pawn_GeneTracker), nameof(Pawn_GeneTracker.SetXenotype))]
    public static class Patch_RukayaXenotypeConversion
    {
        [HarmonyPostfix]
        public static void Postfix(Pawn ___pawn, XenotypeDef xenotype)
        {
            if (RukayaGenetics.IsRukaya(___pawn) && RukayaGenetics.IsRukayaXenotype(xenotype)
                && xenotype.genes.All(g => ___pawn.genes.Endogenes.Any(e => e.def == g)))
                RukayaGenetics.RemoveLegacyPhysiology(___pawn);
        }
    }
}
