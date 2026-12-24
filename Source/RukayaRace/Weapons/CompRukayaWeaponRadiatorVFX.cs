using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Weapons
{
    /// <summary>
    /// Visual-only radiator glow and cooling steam vent properties for high-energy firearms
    /// (Rukaya_LaserSMG and Rukaya_PlasmaRailgun).
    /// </summary>
    public class CompProperties_RukayaWeaponRadiatorVFX : CompProperties
    {
        // Normalized PNG offset from center: x = (px - 256) / 512, y = (256 - py) / 512.
        public Vector2 radiatorLocalOffset = Vector2.zero;
        public float heatPerShot = 0.2f;
        public float activeHeatPerShot = 0.28f;
        public float coolPerTick = 0.006f;
        public float steamHeatThreshold = 0.22f;
        public int steamIntervalTicks = 7;
        public float steamScale = 0.42f;
        public Color idleGlowColor = new Color(0.32f, 0.88f, 1f, 0.22f);
        public Color hotGlowColor = new Color(1f, 0.48f, 0.20f, 0.90f);
        public Color steamColor = new Color(0.90f, 0.97f, 1f, 0.80f);
        public float glowLength = 0.34f;
        public float glowWidth = 0.14f;
        public float idlePulseSpeed = 0.06f;

        public CompProperties_RukayaWeaponRadiatorVFX()
        {
            this.compClass = typeof(CompRukayaWeaponRadiatorVFX);
        }
    }

    /// <summary>
    /// Transient (non-saved) heat glow and cooling steam vent VFX attached to weapons with
    /// glowing blue radiator fins. Rendered directly in the PawnRenderUtility.DrawEquipmentAiming
    /// postfix so there is zero save-game footprint and zero per-tick overhead when idle.
    /// </summary>
    [StaticConstructorOnStartup]
    public class CompRukayaWeaponRadiatorVFX : ThingComp
    {
        private const string GlowTexPath = "Things/Mote/LightningGlow";
        private static readonly MaterialPropertyBlock GlowPropertyBlock = new MaterialPropertyBlock();
        private static Material glowMat;
        private static FleckDef cachedSoftSteamDef;

        private float peakHeat;
        private int lastHeatTick = -10000;
        private int lastSteamTick = -10000;

        public CompProperties_RukayaWeaponRadiatorVFX Props => (CompProperties_RukayaWeaponRadiatorVFX)this.props;

        public float CurrentHeat
        {
            get
            {
                if (this.peakHeat <= 0f)
                {
                    return 0f;
                }

                int now = Find.TickManager?.TicksGame ?? 0;
                int elapsed = Mathf.Max(0, now - this.lastHeatTick);
                return Mathf.Clamp01(this.peakHeat - elapsed * this.Props.coolPerTick);
            }
        }

        public void NotifyShotFired(bool activeMode)
        {
            CompProperties_RukayaWeaponRadiatorVFX p = this.Props;
            float added = activeMode ? p.activeHeatPerShot : p.heatPerShot;
            this.peakHeat = Mathf.Clamp01(this.CurrentHeat + added);
            this.lastHeatTick = Find.TickManager?.TicksGame ?? 0;
        }

        public void AddBonusHeat(float amount)
        {
            if (amount <= 0f)
            {
                return;
            }

            this.peakHeat = Mathf.Clamp01(this.CurrentHeat + amount);
            this.lastHeatTick = Find.TickManager?.TicksGame ?? 0;
        }

        public void RenderAndVent(Vector3 drawLoc, float aimAngle)
        {
            if (this.parent?.Graphic == null)
            {
                return;
            }

            CompProperties_RukayaWeaponRadiatorVFX p = this.Props;
            bool flipped = aimAngle > 200f && aimAngle < 340f;
            float num = aimAngle - 90f;
            if (flipped)
            {
                num -= 180f;
                num -= this.parent.def.equippedAngleOffset;
            }
            else
            {
                num += this.parent.def.equippedAngleOffset;
            }
            num %= 360f;

            CompEquippable compEq = this.parent.TryGetComp<CompEquippable>();
            if (compEq != null)
            {
                EquipmentUtility.Recoil(this.parent.def, EquipmentUtility.GetRecoilVerb(compEq.AllVerbs), out Vector3 drawOffset, out float angleOffset, aimAngle);
                drawLoc += drawOffset;
                num += angleOffset;
            }

            Vector2 drawSize = this.parent.Graphic.drawSize;
            Vector3 localOffset = new Vector3(
                (flipped ? -p.radiatorLocalOffset.x : p.radiatorLocalOffset.x) * drawSize.x,
                0f,
                p.radiatorLocalOffset.y * drawSize.y);
            Quaternion rot = Quaternion.AngleAxis(num, Vector3.up);
            Vector3 radPos = drawLoc + rot * localOffset;

            float heat = this.CurrentHeat;
            int now = Find.TickManager?.TicksGame ?? 0;

            // Layer 1: Additive glow over the blue radiator fins (gentle idle pulse -> bright hot flare).
            float pulse = 0.85f + 0.15f * Mathf.Sin((now + this.parent.thingIDNumber * 17) * p.idlePulseSpeed);
            Color idleColor = p.idleGlowColor;
            idleColor.a *= pulse;
            Color glowColor = Color.Lerp(idleColor, p.hotGlowColor, heat);
            if (glowColor.a > 0.01f)
            {
                float sx = p.glowLength * Mathf.Lerp(0.85f, 1.18f, heat);
                float sz = p.glowWidth * Mathf.Lerp(0.85f, 1.25f, heat);
                Vector3 glowPos = radPos + Vector3.up * 0.005f;
                Matrix4x4 matrix = Matrix4x4.TRS(glowPos, rot, new Vector3(sx, 1f, sz));
                GlowPropertyBlock.SetColor(ShaderPropertyIDs.Color, glowColor);
                Graphics.DrawMesh(MeshPool.plane10, matrix, GetGlowMat(), 0, null, 0, GlowPropertyBlock);
            }

            // Layer 2: Venting steam puffs when warm/hot (never runs while paused, isolated RNG).
            if (Find.TickManager == null || Find.TickManager.Paused || heat < p.steamHeatThreshold)
            {
                return;
            }

            if (now - this.lastSteamTick < p.steamIntervalTicks)
            {
                return;
            }

            Map map = (this.parent.ParentHolder as Pawn_EquipmentTracker)?.pawn?.MapHeld ?? this.parent.MapHeld;
            if (map == null || !radPos.InBounds(map) || !radPos.ShouldSpawnMotesAt(map))
            {
                return;
            }

            this.lastSteamTick = now;
            Vector3 gunUp = rot * Vector3.forward;
            Vector3 gunForward = rot * new Vector3(flipped ? -1f : 1f, 0f, 0f);
            FleckDef airPuffDef = FleckDefOf.AirPuff;
            FleckDef softSteamDef = GetSoftSteamDef();
            float scaleFactor = p.steamScale * Mathf.Lerp(0.75f, 1.25f, heat);

            Rand.PushState(unchecked(this.parent.thingIDNumber * 733 ^ now));
            try
            {
                float side = (Rand.Value < 0.5f) ? 1f : -1f;
                Vector3 ventVel = gunUp * (side * Rand.Range(0.45f, 0.90f))
                    + gunForward * Rand.Range(-0.18f, 0.22f)
                    + new Vector3(0f, 0f, Rand.Range(0.25f, 0.55f));

                if (airPuffDef != null)
                {
                    FleckCreationData puff = FleckMaker.GetDataStatic(
                        radPos + gunUp * (side * 0.05f),
                        map,
                        airPuffDef,
                        Rand.Range(0.85f, 1.20f) * scaleFactor);
                    puff.rotationRate = Rand.Range(-120f, 120f);
                    puff.velocity = ventVel;
                    Color c = p.steamColor;
                    c.a = Mathf.Clamp01(p.steamColor.a * Mathf.Lerp(0.48f, 0.95f, heat));
                    puff.instanceColor = c;
                    map.flecks.CreateFleck(puff);
                }

                if (heat > 0.55f && softSteamDef != null)
                {
                    FleckCreationData wisp = FleckMaker.GetDataStatic(
                        radPos + gunUp * (side * 0.08f),
                        map,
                        softSteamDef,
                        Rand.Range(0.70f, 1.0f) * scaleFactor);
                    wisp.rotationRate = Rand.Range(-30f, 30f);
                    wisp.velocity = ventVel * 0.72f + new Vector3(0f, 0f, 0.25f);
                    Color wc = p.steamColor;
                    wc.a = Mathf.Clamp01(p.steamColor.a * 0.50f * heat);
                    wisp.instanceColor = wc;
                    map.flecks.CreateFleck(wisp);
                }
            }
            finally
            {
                Rand.PopState();
            }
        }

        private static Material GetGlowMat()
        {
            if (glowMat == null)
            {
                glowMat = MaterialPool.MatFrom(GlowTexPath, ShaderDatabase.MoteGlow);
            }
            return glowMat;
        }

        private static FleckDef GetSoftSteamDef()
        {
            return cachedSoftSteamDef
                ?? (cachedSoftSteamDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_MissileSmokeTrail") ?? FleckDefOf.AirPuff);
        }
    }
}
