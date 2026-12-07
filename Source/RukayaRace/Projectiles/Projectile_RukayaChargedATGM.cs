using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Active-matter tandem HEAT anti-armor warhead for Rukaya_ATGMLauncher.
    /// - High-speed guided flight; against radar-locked targets it becomes fire-and-forget.
    /// - Stage 1: Precursor EMP pulse disrupts personal shields and low-shields before the main jet.
    /// - Stage 2: High-penetration tandem shaped-charge strike punches straight through heavy armor
    ///   and fortifications, followed by the main focused blast.
    /// </summary>
    public class Projectile_RukayaChargedATGM : Projectile_RukayaGuidedATGM
    {
        private RukayaChargedATGMProjectileExtension cachedChargedExtension;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            IntVec3 impactCell = this.Position;
            Map map = this.Map;
            Vector3 impactPos = this.ExactPosition;
            RukayaChargedATGMProjectileExtension ext = this.ChargedExtension;

            if (map != null && impactCell.InBounds(map))
            {
                // Stage 1: precursor EMP pulse (always fires, even when a shield intercepted the missile,
                // ensuring shield belts and low-shields collapse right before the tandem core resolves).
                if (ext.empPulseRadius > 0f && ext.empPulseDamage > 0)
                {
                    FleckMaker.ThrowLightningGlow(impactPos, map, 2.2f);
                    FleckMaker.ThrowMicroSparks(impactPos, map);
                    GenExplosion.DoExplosion(
                        impactCell,
                        map,
                        ext.empPulseRadius,
                        DamageDefOf.EMP,
                        this.launcher,
                        ext.empPulseDamage,
                        0f,
                        null,
                        this.equipmentDef,
                        this.def,
                        this.intendedTarget.Thing);
                }

                // Stage 2: tandem shaped-charge penetrator strike.
                Thing coreTarget = this.ResolveTandemTarget(hitThing, blockedByShield, map, impactCell, ext);
                if (coreTarget != null && !coreTarget.Destroyed)
                {
                    float ap = this.RadarLockActive
                        ? Mathf.Max(ext.tandemArmorPenetration, ext.tandemRadarLockArmorPenetration)
                        : ext.tandemArmorPenetration;
                    DamageInfo tandemInfo = new DamageInfo(
                        ext.tandemDamageDef ?? DamageDefOf.Bullet,
                        ext.tandemDirectDamage,
                        ap,
                        this.ExactRotation.eulerAngles.y,
                        this.launcher,
                        null,
                        this.equipmentDef ?? this.def,
                        DamageInfo.SourceCategory.ThingOrUnknown,
                        coreTarget);
                    coreTarget.TakeDamage(tandemInfo);

                    if (coreTarget.Spawned && coreTarget.Map == map)
                    {
                        FleckMaker.Static(coreTarget.TrueCenter(), map, FleckDefOf.ExplosionFlash, 2.6f);
                        FleckMaker.ThrowMicroSparks(coreTarget.TrueCenter(), map);
                    }
                }
            }

            base.Impact(hitThing, blockedByShield);
        }

        private Thing ResolveTandemTarget(
            Thing hitThing,
            bool blockedByShield,
            Map map,
            IntVec3 impactCell,
            RukayaChargedATGMProjectileExtension ext)
        {
            if (hitThing != null && !hitThing.Destroyed)
            {
                return hitThing;
            }

            Thing intended = this.GuidanceTarget.Thing ?? this.intendedTarget.Thing;
            if (intended != null && !intended.Destroyed && intended.Spawned && intended.Map == map)
            {
                float maxDist = blockedByShield ? Mathf.Max(2f, ext.shieldPierceSearchRadius) : 2.5f;
                if (intended.Position.InHorDistOf(impactCell, maxDist))
                {
                    return intended;
                }
            }

            return null;
        }

        private RukayaChargedATGMProjectileExtension ChargedExtension =>
            this.cachedChargedExtension
            ?? (this.cachedChargedExtension = this.def.GetModExtension<RukayaChargedATGMProjectileExtension>()
                ?? new RukayaChargedATGMProjectileExtension());
    }
}
