using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RukayaRace.Radar;
using RukayaRace.Weapons;
using UnityEngine;
using Verse;

namespace RukayaRace.Genetics
{
    public static class RukayaEchoLocationUtility
    {
        public const string EchoLocationGeneDefName = "Rukaya_EchoLocation";

        private static GeneDef cachedGeneDef;
        private static bool geneDefResolved;

        public static GeneDef EchoGeneDef
        {
            get
            {
                if (!geneDefResolved)
                {
                    geneDefResolved = true;
                    cachedGeneDef = DefDatabase<GeneDef>.GetNamedSilentFail(EchoLocationGeneDefName);
                }
                return cachedGeneDef;
            }
        }

        public static bool HasEchoLocation(Pawn pawn)
        {
            GeneDef gene = EchoGeneDef;
            return gene != null && pawn?.genes?.HasActiveGene(gene) == true;
        }
    }

    public class CapacityImpactorEchoLocation : PawnCapacityUtility.CapacityImpactor
    {
        public float hearingLevel;

        public override bool IsDirect => false;

        public override string Readable(Pawn pawn) =>
            "Rukaya_EchoLocationImpactor".Translate((hearingLevel * 100f).ToString("F0"));
    }

    [HarmonyPatch(typeof(PawnCapacityWorker_Sight), nameof(PawnCapacityWorker_Sight.CalculateCapacityLevel))]
    internal static class Patch_RukayaEchoLocation_Sight
    {
        [ThreadStatic]
        private static bool inEchoCalc;

        private static void Postfix(HediffSet diffSet, List<PawnCapacityUtility.CapacityImpactor> impactors, ref float __result)
        {
            if (inEchoCalc) return;
            Pawn pawn = diffSet?.pawn;
            if (!RukayaEchoLocationUtility.HasEchoLocation(pawn)) return;

            inEchoCalc = true;
            try
            {
                float hearing = PawnCapacityUtility.CalculateCapacityLevel(diffSet, PawnCapacityDefOf.Hearing);
                if (hearing > __result)
                {
                    __result = hearing;
                    impactors?.Add(new CapacityImpactorEchoLocation { hearingLevel = hearing });
                }
            }
            finally
            {
                inEchoCalc = false;
            }
        }
    }

    public class CompProperties_AbilityRukayaEchoSweep : CompProperties_AbilityEffect
    {
        public float radius = 28f;
        public HediffDef exposedHediff;
        public int durationTicks = 720;
        public bool requireHearing = true;

        public CompProperties_AbilityRukayaEchoSweep()
        {
            compClass = typeof(CompAbilityEffect_RukayaEchoSweep);
        }
    }

    public class CompAbilityEffect_RukayaEchoSweep : CompAbilityEffect
    {
        public new CompProperties_AbilityRukayaEchoSweep Props =>
            (CompProperties_AbilityRukayaEchoSweep)props;

        private bool HasUsableHearing()
        {
            if (!Props.requireHearing) return true;
            Pawn pawn = parent?.pawn;
            return pawn?.health?.capacities != null
                && pawn.health.capacities.GetLevel(PawnCapacityDefOf.Hearing) > 0.01f;
        }

        public override bool GizmoDisabled(out string reason)
        {
            if (!HasUsableHearing())
            {
                reason = "Rukaya_EchoPulseNeedsHearing".Translate(parent.pawn.Named("PAWN"));
                return true;
            }
            return base.GizmoDisabled(out reason);
        }

        public override bool Valid(LocalTargetInfo target, bool throwMessages = false)
        {
            if (!HasUsableHearing())
            {
                if (throwMessages && parent?.pawn != null)
                {
                    Messages.Message(
                        "Rukaya_EchoPulseNeedsHearing".Translate(parent.pawn.Named("PAWN")),
                        parent.pawn,
                        MessageTypeDefOf.RejectInput,
                        false);
                }
                return false;
            }
            return true;
        }

        public override void Apply(LocalTargetInfo target, LocalTargetInfo dest)
        {
            base.Apply(target, dest);
            Pawn caster = parent?.pawn;
            Map map = caster?.MapHeld;
            if (caster == null || map == null) return;

            float radius = Mathf.Max(1f, Props.radius);
            float radiusSq = radius * radius;
            IntVec3 origin = caster.PositionHeld;

            if (FleckDefOf.PsycastAreaEffect != null)
                FleckMaker.Static(caster.DrawPos, map, FleckDefOf.PsycastAreaEffect, Mathf.Clamp(radius * 0.35f, 3f, 10f));

            int revealedCount = 0;
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn targetPawn = pawns[i];
                if (targetPawn == null || targetPawn == caster || targetPawn.Dead || targetPawn.health == null)
                    continue;
                if (origin.DistanceToSquared(targetPawn.PositionHeld) > radiusSq)
                    continue;

                bool isAlly = targetPawn.Faction != null
                    && (targetPawn.Faction == caster.Faction
                        || targetPawn.Faction.RelationKindWith(caster.Faction) == FactionRelationKind.Ally);
                if (isAlly)
                    continue;

                HediffComp_Invisibility invis = targetPawn.GetInvisibilityComp();
                bool isInvisible = targetPawn.IsPsychologicallyInvisible()
                    || (invis != null && !invis.PsychologicallyVisible);

                if (invis == null && !isInvisible)
                    continue;

                if (invis != null)
                {
                    invis.DisruptInvisibility();
                    if (!invis.PsychologicallyVisible)
                        invis.BecomeVisible(instant: true);
                }

                if (Props.exposedHediff != null && Props.durationTicks > 0)
                    CompRukayaMechRadar.ApplyOrRefresh(targetPawn, Props.exposedHediff, Props.durationTicks);

                revealedCount++;
            }

            if (caster.Faction == Faction.OfPlayer)
            {
                string msg = revealedCount > 0
                    ? "Rukaya_EchoPulseRevealed".Translate(caster.LabelShort, revealedCount)
                    : "Rukaya_EchoPulseNone".Translate(caster.LabelShort);
                Messages.Message(msg, caster, revealedCount > 0 ? MessageTypeDefOf.PositiveEvent : MessageTypeDefOf.SilentInput, false);
            }
        }
    }
}
