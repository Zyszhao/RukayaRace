using Verse;

namespace RukayaRace.Projectiles
{
    public class RukayaMarkingProjectileExtension : DefModExtension
    {
        public HediffDef markingHediff;
        public int markDurationTicks = 360;
        public float markedBonusDamage = 10f;
        public float markedBonusArmorPenetration = 0.85f;
        public DamageDef markedBonusDamageDef;
    }
}
