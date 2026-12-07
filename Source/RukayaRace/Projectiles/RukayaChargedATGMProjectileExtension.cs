using Verse;

namespace RukayaRace.Projectiles
{
    public class RukayaChargedATGMProjectileExtension : DefModExtension
    {
        // Stage 1: precursor EMP pulse to break shields before the shaped-charge core hits.
        public float empPulseRadius = 2.4f;
        public int empPulseDamage = 28;

        // Stage 2: tandem shaped-charge penetrator direct hit.
        public float tandemDirectDamage = 72f;
        public float tandemArmorPenetration = 1.45f;
        public float tandemRadarLockArmorPenetration = 1.75f;
        public DamageDef tandemDamageDef;

        // When intercepted by a low-shield, reach up to this distance to deliver the tandem jet onto the intended target.
        public float shieldPierceSearchRadius = 6f;
    }
}
