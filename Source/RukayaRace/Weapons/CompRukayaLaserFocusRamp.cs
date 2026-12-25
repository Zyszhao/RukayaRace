using UnityEngine;
using Verse;

namespace RukayaRace.Weapons
{
    /// <summary>
    /// Transient focus-ramp properties for sustained laser rifles (Rukaya_LaserRifle).
    /// Scales damage, armor penetration, burst interval, and cycle cooldown as continuous shots
    /// are fired, holding full charge across brief target switches before cooling down.
    /// </summary>
    public class CompProperties_RukayaLaserFocusRamp : CompProperties
    {
        public float heatPerShot = 0.10f;
        public float activeHeatPerShot = 0.125f;
        public int holdGraceTicks = 210;
        public float coolPerTick = 0.00333f;

        public float maxDamageMultiplier = 1.35f;
        public float maxArmorPenetrationBonus = 0.24f;
        public float minBurstIntervalMultiplier = 0.50f;
        public float minCooldownMultiplier = 0.72f;

        // Optional damage def override when firing in active mode at full focus ramp (e.g. shield bypass).
        public DamageDef maxRampActiveDamageDef;

        // Dynamic beam VFX scaling as focus ramps up.
        public float maxBeamWidthMultiplier = 1.65f;
        public float maxBeamGlowWidthMultiplier = 1.75f;
        public float maxImpactGlowMultiplier = 1.55f;
        public Color hotBeamColor = new Color(1f, 0.25f, 0.14f, 1f);
        public Color maxRampBeamColor = new Color(1f, 0.85f, 0.78f, 1f);

        public CompProperties_RukayaLaserFocusRamp()
        {
            this.compClass = typeof(CompRukayaLaserFocusRamp);
        }
    }

    /// <summary>
    /// Transient (non-saved) focus ramp state shared across normal and active modes.
    /// Evaluated lazily from Find.TickManager.TicksGame so there is zero per-tick polling
    /// overhead and zero save-game footprint.
    /// </summary>
    public class CompRukayaLaserFocusRamp : ThingComp
    {
        private float peakFocus;
        private int lastShotTick = -100000;

        public CompProperties_RukayaLaserFocusRamp Props => (CompProperties_RukayaLaserFocusRamp)this.props;

        public float CurrentFocus
        {
            get
            {
                if (this.peakFocus <= 0f)
                {
                    return 0f;
                }

                int now = Find.TickManager?.TicksGame ?? 0;
                int elapsed = Mathf.Max(0, now - this.lastShotTick);
                if (elapsed <= this.Props.holdGraceTicks)
                {
                    return Mathf.Clamp01(this.peakFocus);
                }

                return Mathf.Clamp01(this.peakFocus - (elapsed - this.Props.holdGraceTicks) * this.Props.coolPerTick);
            }
        }

        public bool IsAtMaxFocus => this.CurrentFocus >= 0.999f;

        public float CurrentDamageMultiplier => Mathf.Lerp(1f, this.Props.maxDamageMultiplier, this.CurrentFocus);

        public float CurrentArmorPenetrationBonus => this.Props.maxArmorPenetrationBonus * this.CurrentFocus;

        public float CurrentBurstIntervalMultiplier => Mathf.Lerp(1f, this.Props.minBurstIntervalMultiplier, this.CurrentFocus);

        public float CurrentCooldownMultiplier => Mathf.Lerp(1f, this.Props.minCooldownMultiplier, this.CurrentFocus);

        public void NotifyShotFired(bool activeMode)
        {
            CompProperties_RukayaLaserFocusRamp p = this.Props;
            float added = activeMode ? p.activeHeatPerShot : p.heatPerShot;
            this.peakFocus = Mathf.Clamp01(this.CurrentFocus + added);
            this.lastShotTick = Find.TickManager?.TicksGame ?? 0;
        }

        public override string CompInspectStringExtra()
        {
            float focus = this.CurrentFocus;
            if (focus <= 0.01f)
            {
                return null;
            }

            string pct = Mathf.RoundToInt(focus * 100f).ToString();
            string text = "Rukaya_LaserFocusRamp_Inspect".Translate(pct);
            if (focus >= 0.999f)
            {
                text += "\n" + "Rukaya_LaserFocusRamp_MaxBypass".Translate();
            }

            return text;
        }
    }
}
