using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Instant laser pulse for the Rukaya laser rifle (both normal and active-matter modes).
    /// The beam is drawn on the firing tick as one whole line from the launch origin to the
    /// projectile destination, which already carries the standard small per-shot random scatter,
    /// so successive pulses hit slightly different spots on the target. Projectile defs that also
    /// carry <see cref="RukayaBarrageSwayExtension"/> (the mech turret lasers) get an extra
    /// visual-only muzzle offset and endpoint sway; the shot still resolves at the real
    /// destination. No flying projectile or trailing streak is ever shown.
    /// </summary>
    public class Projectile_RukayaLaserPulse : Bullet
    {
        public override Vector3 ExactPosition
        {
            get
            {
                return this.destination + Vector3.up * this.def.Altitude;
            }
        }

        public override void Launch(
            Thing launcher,
            Vector3 origin,
            LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget,
            ProjectileHitFlags hitFlags,
            bool preventFriendlyFire = false,
            Thing equipment = null,
            ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);

            this.ScheduleLaserBeam();

            // Resolve the shot immediately at the destination so the impact matches the beam end.
            IntVec3 impactCell = this.destination.ToIntVec3();
            if (this.Map != null && impactCell.InBounds(this.Map))
            {
                base.Position = impactCell;
            }
            this.ImpactSomething();
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map impactMap = this.Map;
            RukayaLaserBeamExtension extension = this.def.GetModExtension<RukayaLaserBeamExtension>();

            if (!blockedByShield && hitThing != null && extension != null)
            {
                if (extension.igniteChance > 0f && hitThing.CanEverAttachFire() && Rand.Chance(extension.igniteChance))
                {
                    hitThing.TryAttachFire(extension.fireSize, this.launcher);
                }
            }

            base.Impact(hitThing, blockedByShield);

            if (!blockedByShield && extension != null && extension.thermalHediff != null && extension.thermalSeverityPerHit > 0f
                && hitThing is Pawn targetPawn && !targetPawn.Dead && !targetPawn.Destroyed && targetPawn.health != null)
            {
                this.ApplyThermalStack(targetPawn, impactMap, extension);
            }
        }

        private void ApplyThermalStack(Pawn targetPawn, Map map, RukayaLaserBeamExtension extension)
        {
            Hediff existing = targetPawn.health.hediffSet?.GetFirstHediffOfDef(extension.thermalHediff);
            if (existing == null)
            {
                existing = HediffMaker.MakeHediff(extension.thermalHediff, targetPawn);
                existing.Severity = extension.thermalSeverityPerHit;
                targetPawn.health.AddHediff(existing);
            }
            else
            {
                float maxSev = extension.thermalHediff.maxSeverity > 0f ? extension.thermalHediff.maxSeverity : 1f;
                existing.Severity = Mathf.Min(maxSev, existing.Severity + extension.thermalSeverityPerHit);
                RukayaRace.Weapons.HediffComp_RukayaSuppression comp =
                    existing.TryGetComp<RukayaRace.Weapons.HediffComp_RukayaSuppression>();
                comp?.NotifyRefreshed();
            }

            if (existing.Severity >= extension.thermalBurstThreshold && extension.thermalBurstDamage > 0f)
            {
                existing.Severity = 0.2f;
                DamageDef burstDamageDef = extension.thermalBurstDamageDef
                    ?? this.def?.projectile?.damageDef
                    ?? DamageDefOf.Burn;
                DamageInfo burstInfo = new DamageInfo(
                    burstDamageDef,
                    extension.thermalBurstDamage,
                    extension.thermalBurstArmorPenetration,
                    this.ExactRotation.eulerAngles.y,
                    this.launcher,
                    null,
                    this.equipmentDef ?? this.def,
                    DamageInfo.SourceCategory.ThingOrUnknown,
                    targetPawn);
                targetPawn.TakeDamage(burstInfo);

                if (!targetPawn.Dead && !targetPawn.Destroyed && extension.thermalBurstFireSize > 0f && targetPawn.CanEverAttachFire())
                {
                    targetPawn.TryAttachFire(extension.thermalBurstFireSize, this.launcher);
                }

                if (map != null && targetPawn.Spawned && targetPawn.Map == map)
                {
                    Vector3 center = targetPawn.TrueCenter();
                    FleckCreationData flash = FleckMaker.GetDataStatic(center, map, FleckDefOf.ExplosionFlash, 2.2f);
                    flash.instanceColor = new Color(1f, 0.48f, 0.18f, 1f);
                    map.flecks.CreateFleck(flash);
                    FleckMaker.ThrowMicroSparks(center, map);
                }
            }
        }

        private void ScheduleLaserBeam()
        {
            Map map = this.Map ?? this.launcher?.MapHeld;
            if (map == null)
            {
                return;
            }

            RukayaLaserBeamExtension extension = this.def.GetModExtension<RukayaLaserBeamExtension>();
            if (extension == null)
            {
                return;
            }

            // 纯视觉摆动：只改画出来的光束端点（起点前移到炮口并左右摆，终点反向摆），
            // 命中仍然用 this.destination 当场结算，真实落点/伤害不受影响。
            RukayaBarrageSway.BeamSway(this.def, this.launcher, this.origin, this.destination,
                Find.TickManager.TicksGame, out Vector3 beamOrigin, out Vector3 beamDestination);

            map.GetComponent<MapComponent_RukayaLaserLines>()?.ScheduleLaserLine(
                beamOrigin,
                beamDestination,
                extension.beamDurationTicks,
                extension.beamWidth,
                extension.beamGlowWidth,
                extension.beamColor,
                extension.impactGlowSize,
                extension.beamFadeFraction);
        }
    }
}
