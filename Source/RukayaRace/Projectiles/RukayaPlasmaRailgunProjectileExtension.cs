using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    public class RukayaPlasmaRailgunProjectileExtension : DefModExtension
    {
        // Impact small AoE
        public float impactAoERadius = 1.8f;
        public int impactAoEDamage = 22;
        public float impactAoEArmorPenetration = 0.55f;
        public DamageDef impactAoEDamageDef;
        public SoundDef impactAoESound;

        // Forward line piercing
        public int maxPierceTargets = 3;
        public float pierceDamageFalloff = 0.78f;
        public float pierceExtensionCells = 6f;
        public float pierceLineHalfWidth = 0.75f;
        public float safeStartOffset = 2f;

        // Persistent flame-particle damage trail
        public int trailDurationTicks = 210;
        public int trailHitIntervalTicks = 24;
        public float trailDamageAmount = 9f;
        public float trailArmorPenetration = 0.45f;
        public DamageDef trailDamageDef;
        public Color trailParticleColor = new Color(0.35f, 0.88f, 1f, 0.92f);
        public Color trailSparkColor = new Color(0.82f, 0.96f, 1f, 1f);
        public float trailParticleScale = 0.9f;
        public int trailParticleIntervalTicks = 6;
    }
}
