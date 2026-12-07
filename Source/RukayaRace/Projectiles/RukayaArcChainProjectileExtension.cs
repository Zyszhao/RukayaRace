using Verse;

namespace RukayaRace.Projectiles
{
    public class RukayaArcChainProjectileExtension : DefModExtension
    {
        public float chainChance = 0.35f;
        public float chainRadius = 3.5f;
        public int maxChainTargets = 2;
        public float chainDamage = 8f;
        public float chainArmorPenetration = 0.25f;
        public float chainEmpDamage = 6f;
        public DamageDef chainDamageDef;
        public int arcSegments = 4;
        public float arcJitterRadius = 0.35f;
        public int arcDurationTicks = 9;
    }
}
