using Verse;

namespace RukayaRace.Projectiles
{
    public class RukayaSpallingProjectileExtension : DefModExtension
    {
        public float directDamage = 55f;
        public float directArmorPenetration = 0.85f;
        public DamageDef directDamageDef;
        public ThingDef spallFragmentProjectile;
        public int spallCount = 6;
        public float spallMinRange = 1.5f;
        public float spallMaxRange = 4.5f;
        public float spallConeHalfAngleDeg = 32f;
        public int spallVisualSegments = 3;
    }
}
