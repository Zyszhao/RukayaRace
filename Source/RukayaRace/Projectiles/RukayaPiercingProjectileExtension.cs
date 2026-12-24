using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Tuning for bullets that can pierce through a primary target to strike hostile pawns behind
    /// it, with optional Dragon's Breath burn/ignite effects and a thin piercing tracer streak.
    /// Shared by Rukaya_Shotgun (flechette / dragon's breath) and Rukaya_AntiMaterialRifle (APDS).
    /// </summary>
    public class RukayaPiercingProjectileExtension : DefModExtension
    {
        public int maxPierceTargets = 1;
        public float pierceDamageFalloff = 0.65f;
        public float pierceArmorPenetrationFalloff = 0.85f;
        public float pierceExtensionCells = 5.0f;
        public float pierceLineHalfWidth = 0.65f;
        public bool stopOnFullWall = true;

        // Optional Dragon's Breath burn and ignite parameters (0 disables for regular flechette / APDS).
        public float igniteChance = 0f;
        public float fireSize = 0.65f;
        public float extraBurnDamage = 0f;
        public float extraBurnArmorPenetration = 0.25f;

        // Visual tracer streak between the primary impact and any pierced secondary target.
        public bool drawPierceStreak = true;
        public Color streakColor = new Color(0.86f, 0.92f, 1f, 0.85f);
        public float streakWidth = 0.05f;
        public float streakGlowWidth = 0.14f;
        public int streakDurationTicks = 6;
    }
}
