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
        private float focusFraction;
        private float focusDamageMult = 1f;
        private float focusApBonus;
        private bool focusMaxActiveBypass;
        private RukayaRace.Weapons.CompProperties_RukayaLaserFocusRamp focusRampProps;

        public override int DamageAmount =>
            Mathf.Max(1, Mathf.RoundToInt(base.DamageAmount * this.focusDamageMult));

        public override float ArmorPenetration =>
            Mathf.Max(0f, base.ArmorPenetration + this.focusApBonus);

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

            if (equipment is ThingWithComps eqWithComps)
            {
                RukayaRace.Weapons.CompRukayaLaserFocusRamp ramp =
                    eqWithComps.GetComp<RukayaRace.Weapons.CompRukayaLaserFocusRamp>();
                if (ramp != null)
                {
                    this.focusFraction = ramp.CurrentFocus;
                    this.focusDamageMult = ramp.CurrentDamageMultiplier;
                    this.focusApBonus = ramp.CurrentArmorPenetrationBonus;
                    this.focusRampProps = ramp.Props;

                    RukayaRace.Weapons.CompRukayaActiveMatterWeapon weaponComp =
                        eqWithComps.GetComp<RukayaRace.Weapons.CompRukayaActiveMatterWeapon>();
                    if (ramp.IsAtMaxFocus
                        && weaponComp != null
                        && weaponComp.ActiveMode
                        && ramp.Props.maxRampActiveDamageDef != null)
                    {
                        this.damageDefOverride = ramp.Props.maxRampActiveDamageDef;
                        this.focusMaxActiveBypass = true;
                    }
                }
            }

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
            IntVec3 impactCell = (hitThing != null && hitThing.Position.IsValid) ? hitThing.Position : this.Position;
            RukayaLaserBeamExtension extension = this.def.GetModExtension<RukayaLaserBeamExtension>();

            if (!blockedByShield && hitThing != null && extension != null)
            {
                if (extension.igniteChance > 0f && hitThing.CanEverAttachFire() && Rand.Chance(extension.igniteChance))
                {
                    hitThing.TryAttachFire(extension.fireSize, this.launcher);
                }
            }

            base.Impact(hitThing, blockedByShield);

            if (!blockedByShield && extension != null && extension.impactExplosionRadius > 0f && extension.impactExplosionDamage > 0f
                && impactMap != null && impactCell.InBounds(impactMap))
            {
                DamageDef expDef = extension.impactExplosionDamageDef
                    ?? this.def?.projectile?.damageDef
                    ?? DamageDefOf.Bomb;
                GenExplosion.DoExplosion(
                    impactCell,
                    impactMap,
                    extension.impactExplosionRadius,
                    expDef,
                    this.launcher,
                    Mathf.RoundToInt(extension.impactExplosionDamage),
                    extension.impactExplosionArmorPenetration,
                    expDef.soundExplosion,
                    this.equipmentDef ?? this.def,
                    this.def,
                    hitThing,
                    chanceToStartFire: 0f);

                Vector3 flashPos = this.destination;
                if (flashPos.InBounds(impactMap))
                {
                    FleckCreationData flash = FleckMaker.GetDataStatic(
                        flashPos,
                        impactMap,
                        FleckDefOf.ExplosionFlash,
                        extension.impactExplosionRadius * 1.4f);
                    flash.instanceColor = extension.beamColor;
                    impactMap.flecks.CreateFleck(flash);
                    FleckMaker.ThrowMicroSparks(flashPos, impactMap);
                }
            }

            if (!blockedByShield && extension != null && extension.thermalHediff != null && extension.thermalSeverityPerHit > 0f
                && hitThing is Pawn targetPawn && targetPawn.health?.hediffSet != null)
            {
                if (!targetPawn.Dead && !targetPawn.Destroyed)
                {
                    this.ApplyThermalStack(targetPawn, impactMap, impactCell, extension);
                }
                else if (extension.thermalBurstDamage > 0f && extension.thermalBurstExplosionRadius > 0f)
                {
                    // Ensure a finishing pulse that crosses the threshold on the killing hit still detonates.
                    Hediff existing = targetPawn.health.hediffSet.GetFirstHediffOfDef(extension.thermalHediff);
                    if (existing != null && existing.Severity + extension.thermalSeverityPerHit >= extension.thermalBurstThreshold)
                    {
                        targetPawn.health.RemoveHediff(existing);
                        this.TriggerThermalBurst(targetPawn, impactMap, impactCell, extension);
                    }
                }
            }
        }

        private void ApplyThermalStack(Pawn targetPawn, Map map, IntVec3 detonationCell, RukayaLaserBeamExtension extension)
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
                if (extension.thermalBurstResetSeverity <= 0f)
                {
                    targetPawn.health.RemoveHediff(existing);
                }
                else
                {
                    existing.Severity = extension.thermalBurstResetSeverity;
                }

                this.TriggerThermalBurst(targetPawn, map, detonationCell, extension);
            }
        }

        private void TriggerThermalBurst(Pawn targetPawn, Map map, IntVec3 detonationCell, RukayaLaserBeamExtension extension)
        {
            DamageDef burstDamageDef = (this.focusMaxActiveBypass && this.focusRampProps?.maxRampActiveDamageDef != null)
                ? this.focusRampProps.maxRampActiveDamageDef
                : (extension.thermalBurstDamageDef
                    ?? this.def?.projectile?.damageDef
                    ?? DamageDefOf.Burn);

            if (extension.thermalBurstExplosionRadius > 0f)
            {
                if (map != null && detonationCell.InBounds(map))
                {
                    GenExplosion.DoExplosion(
                        detonationCell,
                        map,
                        extension.thermalBurstExplosionRadius,
                        burstDamageDef,
                        this.launcher,
                        Mathf.RoundToInt(extension.thermalBurstDamage),
                        extension.thermalBurstArmorPenetration,
                        burstDamageDef.soundExplosion,
                        this.equipmentDef ?? this.def,
                        this.def,
                        targetPawn,
                        chanceToStartFire: 0f);

                    Vector3 expPos = detonationCell.ToVector3Shifted();
                    if (expPos.InBounds(map))
                    {
                        FleckCreationData flash = FleckMaker.GetDataStatic(
                            expPos,
                            map,
                            FleckDefOf.ExplosionFlash,
                            Mathf.Max(1.8f, extension.thermalBurstExplosionRadius * 2.1f));
                        flash.instanceColor = this.focusMaxActiveBypass
                            ? new Color(1f, 0.85f, 0.78f, 1f)
                            : new Color(1f, 0.48f, 0.18f, 1f);
                        map.flecks.CreateFleck(flash);
                        FleckMaker.ThrowMicroSparks(expPos, map);
                    }
                }

                return;
            }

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

            float beamWidth = extension.beamWidth;
            float beamGlowWidth = extension.beamGlowWidth;
            float impactGlowSize = extension.impactGlowSize;
            Color beamColor = extension.beamColor;
            if (this.focusFraction > 0.001f && this.focusRampProps != null)
            {
                beamWidth *= Mathf.Lerp(1f, this.focusRampProps.maxBeamWidthMultiplier, this.focusFraction);
                beamGlowWidth *= Mathf.Lerp(1f, this.focusRampProps.maxBeamGlowWidthMultiplier, this.focusFraction);
                impactGlowSize *= Mathf.Lerp(1f, this.focusRampProps.maxImpactGlowMultiplier, this.focusFraction);
                beamColor = this.focusFraction >= 0.999f
                    ? this.focusRampProps.maxRampBeamColor
                    : Color.Lerp(extension.beamColor, this.focusRampProps.hotBeamColor, this.focusFraction);
            }

            map.GetComponent<MapComponent_RukayaLaserLines>()?.ScheduleLaserLine(
                beamOrigin,
                beamDestination,
                extension.beamDurationTicks,
                beamWidth,
                beamGlowWidth,
                beamColor,
                impactGlowSize,
                extension.beamFadeFraction);
        }
    }
}
