using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Active-matter ballistic marking round for Rukaya_MarksmanRifle.
    /// First landed hit paints the target with a short ballistic calibration mark (increasing
    /// squad hit chance via RukayaRadarTargetingExtension); follow-up hits against an already
    /// marked target trigger an extra high-penetration precision strike.
    /// </summary>
    public class Projectile_RukayaMarkingBullet : Bullet
    {
        private RukayaMarkingProjectileExtension cachedExtension;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = this.Map;
            RukayaMarkingProjectileExtension ext = this.Extension;
            Pawn targetPawn = hitThing as Pawn;
            bool alreadyMarked = !blockedByShield
                && targetPawn != null
                && !targetPawn.Dead
                && ext.markingHediff != null
                && targetPawn.health?.hediffSet?.HasHediff(ext.markingHediff) == true;

            base.Impact(hitThing, blockedByShield);

            if (blockedByShield || targetPawn == null || targetPawn.Dead || targetPawn.Destroyed || targetPawn.health == null)
            {
                return;
            }

            if (alreadyMarked && ext.markedBonusDamage > 0f)
            {
                DamageInfo bonusInfo = new DamageInfo(
                    ext.markedBonusDamageDef ?? DamageDefOf.Bullet,
                    ext.markedBonusDamage,
                    ext.markedBonusArmorPenetration,
                    this.ExactRotation.eulerAngles.y,
                    this.launcher,
                    null,
                    this.equipmentDef ?? this.def,
                    DamageInfo.SourceCategory.ThingOrUnknown,
                    targetPawn);
                targetPawn.TakeDamage(bonusInfo);

                if (map != null && targetPawn.Spawned && targetPawn.Map == map)
                {
                    FleckCreationData flash = FleckMaker.GetDataStatic(targetPawn.TrueCenter(), map, FleckDefOf.MicroSparksFast, 1.15f);
                    flash.instanceColor = new Color(1f, 0.82f, 0.25f, 1f);
                    map.flecks.CreateFleck(flash);
                }
            }

            if (!targetPawn.Dead && !targetPawn.Destroyed && ext.markingHediff != null)
            {
                Hediff existing = targetPawn.health.hediffSet?.GetFirstHediffOfDef(ext.markingHediff);
                if (existing == null)
                {
                    existing = HediffMaker.MakeHediff(ext.markingHediff, targetPawn);
                    targetPawn.health.AddHediff(existing);
                }

                HediffComp_Disappears disappears = existing.TryGetComp<HediffComp_Disappears>();
                if (disappears != null && ext.markDurationTicks > 0)
                {
                    disappears.ticksToDisappear = Mathf.Max(disappears.ticksToDisappear, ext.markDurationTicks);
                }
            }
        }

        private RukayaMarkingProjectileExtension Extension =>
            this.cachedExtension
            ?? (this.cachedExtension = this.def.GetModExtension<RukayaMarkingProjectileExtension>()
                ?? new RukayaMarkingProjectileExtension());
    }
}
