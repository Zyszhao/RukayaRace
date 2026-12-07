using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Weapons
{
    public class RukayaDivingKnifeDamageExtension : DefModExtension
    {
        // Base blood loss severity added per landed hit on a bodySize = 1.0 flesh target.
        // Scaled inversely by pawn.BodySize so large creatures resist proportionally.
        public float fixedBloodLossBase = 0.11f;
    }

    /// <summary>
    /// Active-matter damage worker for Rukaya_DivingKnife.
    /// Inherits DamageWorker_Stab so high stabChanceOfForcedInternal drives wounds into
    /// internal organs, and adds body-size-scaled fixed BloodLoss on flesh pawns that can bleed
    /// (never affecting mechanoids or bloodless entities).
    /// </summary>
    public class DamageWorker_RukayaDivingKnife : DamageWorker_Stab
    {
        public override DamageResult Apply(DamageInfo dinfo, Thing victim)
        {
            DamageResult result = base.Apply(dinfo, victim);

            if (result.totalDamageDealt > 0f
                && victim is Pawn pawn
                && !pawn.Dead
                && !pawn.Destroyed
                && pawn.RaceProps.IsFlesh
                && pawn.health != null
                && pawn.health.CanBleed)
            {
                RukayaDivingKnifeDamageExtension ext = this.def.GetModExtension<RukayaDivingKnifeDamageExtension>();
                float baseBloodLoss = ext != null ? ext.fixedBloodLossBase : 0.11f;
                if (baseBloodLoss > 0f)
                {
                    float scaledBloodLoss = baseBloodLoss / Mathf.Max(0.25f, pawn.BodySize);
                    HealthUtility.AdjustSeverity(pawn, HediffDefOf.BloodLoss, scaledBloodLoss);
                }
            }

            return result;
        }
    }
}
