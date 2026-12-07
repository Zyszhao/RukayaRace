using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    public class RukayaShockZoneProjectileExtension : RukayaPlasmaProjectileExtension
    {
        public float zoneRadius = 2.2f;
        public int zoneDurationTicks = 270;
        public int zoneHitIntervalTicks = 24;
        public float zoneDamageAmount = 7f;
        public float zoneArmorPenetration = 0.30f;
        public float zoneEmpDamage = 8f;
        public DamageDef zoneDamageDef;
        public HediffDef slowHediff;
        public float slowSeverityPerHit = 0.45f;
        public Color zoneParticleColor = new Color(0.42f, 0.72f, 1f, 0.92f);
        public Color zoneSparkColor = new Color(0.75f, 0.92f, 1f, 1f);
        public float zoneParticleScale = 0.95f;
        public int zoneParticleIntervalTicks = 6;
    }
}
