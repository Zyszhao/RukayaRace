using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Per-shot tuning of the laser pulse visuals and ignite behavior.
    /// The beam is drawn from the projectile origin to its destination. A projectile def that
    /// also carries <see cref="RukayaBarrageSwayExtension"/> may additionally shift the drawn
    /// origin toward the muzzle and sway both endpoints (visual only; the hit still resolves at
    /// the real destination).
    /// </summary>
    public class RukayaLaserBeamExtension : DefModExtension
    {
        public float igniteChance = 0f;
        public float fireSize = 0.8f;

        // Optional thermal focus stacking for active-matter laser rifle bursts.
        public HediffDef thermalHediff;
        public float thermalSeverityPerHit = 0f;
        public float thermalBurstThreshold = 0.99f;
        public float thermalBurstDamage = 24f;
        public float thermalBurstArmorPenetration = 0.95f;
        public DamageDef thermalBurstDamageDef;
        public float thermalBurstFireSize = 0.75f;
        // Reset severity after bursting (0 removes the hediff; 0.2 preserves rifle/pistol behavior).
        public float thermalBurstResetSeverity = 0.2f;
        // When > 0, triggers a real high-penetration explosion instead of single-target TakeDamage.
        public float thermalBurstExplosionRadius = 0f;

        // Guaranteed on-impact explosion (independent of thermalHediff stacking), used by gun-driven finisher beams.
        public float impactExplosionRadius = 0f;
        public float impactExplosionDamage = 0f;
        public float impactExplosionArmorPenetration = 0.95f;
        public DamageDef impactExplosionDamageDef;

        public Color beamColor = new Color(1f, 0.45f, 0.24f, 1f);
        public float beamWidth = 0.16f;
        public float beamGlowWidth = 0.55f;
        public int beamDurationTicks = 10;
        public float beamFadeFraction = 0.4f;
        public float impactGlowSize = 1f;
    }
}
