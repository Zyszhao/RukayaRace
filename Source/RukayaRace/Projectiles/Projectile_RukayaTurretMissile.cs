using System;
using RimWorld;
using RukayaAviation;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    public class Projectile_RukayaTurretMissile : Projectile_Explosive
    {
        private const float SnapHitRadius = 0.45f;

        private int segmentTicks;
        private bool launched;
        private int flightTicks;
        private LocalTargetInfo guidedTarget = LocalTargetInfo.Invalid;
        private float lastYaw;

        protected override int MinTickIntervalRate => 1;
        public override int UpdateRateTicks => 1;

        public override Vector3 ExactPosition => !launched
            ? base.ExactPosition
            : Vector3.MoveTowards(
                origin.Yto0(),
                destination.Yto0(),
                Mathf.Max(0, segmentTicks - ticksToImpact) * def.projectile.SpeedTilesPerTick)
              + Vector3.up * def.Altitude;

        public override Quaternion ExactRotation
        {
            get
            {
                Vector3 direction = (destination - origin).Yto0();
                if (direction.sqrMagnitude > 0.000001f)
                {
                    return Quaternion.LookRotation(direction);
                }
                return lastYaw.ToQuat();
            }
        }

        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget,
            LocalTargetInfo intendedTarget, ProjectileHitFlags hitFlags, bool preventFriendlyFire = false,
            Thing equipment = null, ThingDef targetCoverDef = null)
        {
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment,
                targetCoverDef);

            guidedTarget = intendedTarget.IsValid ? intendedTarget : usedTarget;
            if (IsValidGuidedThing(guidedTarget.Thing))
            {
                destination = guidedTarget.Thing.TrueCenter().Yto0();
                this.usedTarget = guidedTarget;
                this.intendedTarget = guidedTarget;
                HitFlags = ProjectileHitFlags.IntendedTarget;
            }
            else if (guidedTarget.Cell.IsValid)
            {
                destination = guidedTarget.Cell.ToVector3Shifted().Yto0();
            }

            Vector3 direction = (destination - this.origin).Yto0();
            if (direction.sqrMagnitude > 0.000001f)
            {
                lastYaw = direction.AngleFlat();
            }

            float distance = direction.magnitude;
            ticksToImpact = segmentTicks = Mathf.Max(1, Mathf.CeilToInt(distance / def.projectile.SpeedTilesPerTick));
            lifetime = ticksToImpact;
            flightTicks = 0;
            launched = true;
        }

        protected override void TickInterval(int delta)
        {
            if (!launched || landed || Map == null)
            {
                base.TickInterval(delta);
                return;
            }

            flightTicks += delta;
            Vector3 current = ExactPosition.Yto0();

            if (guidedTarget.HasThing)
            {
                if (IsValidGuidedThing(guidedTarget.Thing))
                {
                    destination = guidedTarget.Thing.TrueCenter().Yto0();
                }
                else
                {
                    IntVec3 fallbackCell = destination.ToIntVec3();
                    if (!fallbackCell.IsValid || !fallbackCell.InBounds(Map))
                    {
                        fallbackCell = Position;
                    }
                    guidedTarget = new LocalTargetInfo(fallbackCell);
                    usedTarget = guidedTarget;
                    intendedTarget = guidedTarget;
                    HitFlags = ProjectileHitFlags.All;
                    destination = fallbackCell.ToVector3Shifted().Yto0();
                }
            }

            Vector3 direction = (destination - current).Yto0();
            if (direction.sqrMagnitude > 0.000001f)
            {
                lastYaw = direction.AngleFlat();
            }

            origin = current;
            float distance = direction.magnitude;
            ticksToImpact = segmentTicks = distance <= SnapHitRadius
                ? 1
                : Mathf.Max(1, Mathf.CeilToInt(distance / def.projectile.SpeedTilesPerTick));
            lifetime = Math.Max(lifetime, ticksToImpact);

            RukayaRocketExhaustUtility.TryEmitTrailSmoke(ExactPosition, ExactRotation, def, Map, thingIDNumber,
                flightTicks);
            base.TickInterval(delta);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!landed)
            {
                RukayaRocketExhaustUtility.DrawForDef(drawLoc, ExactRotation, def, thingIDNumber,
                    requireExtension: true);
            }
            base.DrawAt(drawLoc, flip);
        }

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            AviationWarheadExtension warhead = def.GetModExtension<AviationWarheadExtension>();
            if (!blockedByShield && warhead?.directDamage > 0f)
            {
                Thing directTarget = hitThing;
                if (directTarget == null && usedTarget.Thing != null && usedTarget.Thing.Spawned
                    && !usedTarget.Thing.Destroyed && usedTarget.Thing.Map == Map
                    && usedTarget.Thing.Position == Position)
                {
                    directTarget = usedTarget.Thing;
                }

                if (directTarget != null && !directTarget.Destroyed)
                {
                    directTarget.TakeDamage(new DamageInfo(
                        DamageDefOf.Bullet,
                        warhead.directDamage,
                        warhead.directArmorPenetration,
                        ExactRotation.eulerAngles.y,
                        launcher,
                        weapon: equipmentDef ?? def,
                        intendedTarget: intendedTarget.Thing));
                }
            }

            base.Impact(hitThing, blockedByShield);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref segmentTicks, "rukayaTurretMissileSegmentTicks", 0);
            Scribe_Values.Look(ref launched, "rukayaTurretMissileLaunched", false);
            Scribe_Values.Look(ref flightTicks, "rukayaTurretMissileFlightTicks", 0);
            Scribe_TargetInfo.Look(ref guidedTarget, "rukayaTurretMissileGuidedTarget", LocalTargetInfo.Invalid);
            Scribe_Values.Look(ref lastYaw, "rukayaTurretMissileLastYaw", 0f);
        }

        private bool IsValidGuidedThing(Thing target)
        {
            if (target == null || !target.Spawned || target.Destroyed || target.Map != Map)
            {
                return false;
            }
            if (target is Pawn pawn)
            {
                return !pawn.Dead && !pawn.Downed;
            }
            return true;
        }
    }
}
