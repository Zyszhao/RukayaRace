using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Weapons
{
    /// <summary>
    /// Multi-pellet active-matter shoot verb for Rukaya_Shotgun.
    /// Caches the projectile def BEFORE base.TryCastShot() so that consuming the last
    /// active-matter charge on the primary pellet cannot downgrade the remaining pellets of
    /// the same pump to normal ammunition.
    /// </summary>
    public class Verb_RukayaPelletShoot : Verb_RukayaActiveMatterShoot
    {
        protected override bool TryCastShot()
        {
            // Snapshot projectile and target BEFORE base.TryCastShot() consumes active-matter charge.
            ThingDef projectileDef = this.Projectile;
            LocalTargetInfo targetSnapshot = this.currentTarget;

            bool result = base.TryCastShot();
            if (!result || projectileDef == null || this.caster?.Map == null)
            {
                return result;
            }

            ThingWithComps equip = base.EquipmentSource;
            RukayaPelletVolleyExtension ext = equip?.def?.GetModExtension<RukayaPelletVolleyExtension>();
            if (ext == null || ext.pelletCount <= 1)
            {
                return true;
            }

            if (!this.TryFindShootLineFromTo(this.caster.Position, targetSnapshot, out ShootLine baseLine))
            {
                return true;
            }

            Thing manningPawn = this.caster;
            Thing equipmentSource = equip;
            CompMannable compMannable = this.caster.TryGetComp<CompMannable>();
            if (compMannable?.ManningPawn != null)
            {
                manningPawn = compMannable.ManningPawn;
                equipmentSource = this.caster;
            }

            Map map = this.caster.Map;
            Vector3 drawPos = this.caster.DrawPos;
            Vector3 targetCenter = targetSnapshot.HasThing
                ? targetSnapshot.Thing.DrawPos
                : targetSnapshot.Cell.ToVector3Shifted();
            Vector3 toTarget = (targetCenter - drawPos).Yto0();
            float dist = Mathf.Max(1.5f, toTarget.magnitude);
            Vector3 aimDir = toTarget.sqrMagnitude > 0.0001f ? toTarget / toTarget.magnitude : Vector3.forward;

            ShotReport shotReport = ShotReport.HitReportFor(this.caster, this, targetSnapshot);
            int extraCount = ext.pelletCount - 1;
            int halfSlots = extraCount / 2;
            float maxAngle = Mathf.Max(0.5f, ext.coneHalfAngleDeg);

            CompUniqueWeapon uniqueComp = null;
            if (equipmentSource != null)
            {
                equipmentSource.TryGetComp(out uniqueComp);
            }

            for (int i = 0; i < extraCount; i++)
            {
                // Symmetric offsets excluding the center 0-degree slot used by the primary pellet.
                float slotAngle;
                if (extraCount % 2 == 0)
                {
                    int slotIndex = i < halfSlots ? (i - halfSlots) : (i - halfSlots + 1);
                    slotAngle = ((float)slotIndex / halfSlots) * maxAngle;
                }
                else
                {
                    float frac = (float)(i + 1) / (extraCount + 1);
                    slotAngle = Mathf.Lerp(-maxAngle, maxAngle, frac);
                }

                float angleDeg = slotAngle + Rand.Range(-0.8f, 0.8f);
                Vector3 spreadPos = drawPos + Quaternion.AngleAxis(angleDeg, Vector3.up) * aimDir * dist;
                IntVec3 spreadCell = spreadPos.ToIntVec3().ClampInsideMap(map);

                Projectile pellet = (Projectile)GenSpawn.Spawn(projectileDef, baseLine.Source, map);
                ApplyUniqueWeaponTraits(pellet, uniqueComp);

                bool isInnerPellet = spreadCell == targetSnapshot.Cell
                    || (spreadPos - targetCenter).MagnitudeHorizontal() <= 0.85f;

                if (isInnerPellet)
                {
                    Thing randomCoverToMissInto = shotReport.GetRandomCoverToMissInto();
                    ThingDef targetCoverDef = randomCoverToMissInto?.def;

                    if (this.verbProps.canGoWild && !Rand.Chance(shotReport.AimOnTargetChance_IgnoringPosture))
                    {
                        ShootLine missLine = baseLine;
                        bool flyOverhead = pellet?.def?.projectile != null && pellet.def.projectile.flyOverhead;
                        missLine.ChangeDestToMissWild(shotReport.AimOnTargetChance_StandardTarget, flyOverhead, map);
                        ProjectileHitFlags flags = ProjectileHitFlags.NonTargetWorld;
                        if (Rand.Chance(0.5f) && this.canHitNonTargetPawnsNow)
                        {
                            flags |= ProjectileHitFlags.NonTargetPawns;
                        }
                        pellet.Launch(manningPawn, drawPos, missLine.Dest, targetSnapshot, flags, this.preventFriendlyFire, equipmentSource, targetCoverDef);
                    }
                    else if (targetSnapshot.Thing != null && targetSnapshot.Thing.def.CanBenefitFromCover && !Rand.Chance(shotReport.PassCoverChance))
                    {
                        ProjectileHitFlags flags = ProjectileHitFlags.NonTargetWorld;
                        if (this.canHitNonTargetPawnsNow)
                        {
                            flags |= ProjectileHitFlags.NonTargetPawns;
                        }
                        pellet.Launch(manningPawn, drawPos, randomCoverToMissInto, targetSnapshot, flags, this.preventFriendlyFire, equipmentSource, targetCoverDef);
                    }
                    else
                    {
                        ProjectileHitFlags flags = ProjectileHitFlags.IntendedTarget;
                        if (this.canHitNonTargetPawnsNow)
                        {
                            flags |= ProjectileHitFlags.NonTargetPawns;
                        }
                        if (!targetSnapshot.HasThing || targetSnapshot.Thing.def.Fillage == FillCategory.Full)
                        {
                            flags |= ProjectileHitFlags.NonTargetWorld;
                        }
                        LocalTargetInfo usedTarget = targetSnapshot.Thing != null ? targetSnapshot : new LocalTargetInfo(baseLine.Dest);
                        pellet.Launch(manningPawn, drawPos, usedTarget, targetSnapshot, flags, this.preventFriendlyFire, equipmentSource, targetCoverDef);
                    }
                }
                else
                {
                    ProjectileHitFlags flags = ProjectileHitFlags.NonTargetWorld;
                    if (this.canHitNonTargetPawnsNow)
                    {
                        flags |= ProjectileHitFlags.NonTargetPawns;
                    }
                    pellet.Launch(manningPawn, drawPos, spreadCell, targetSnapshot, flags, this.preventFriendlyFire, equipmentSource, null);
                }
            }

            return true;
        }

        private static void ApplyUniqueWeaponTraits(Projectile projectile, CompUniqueWeapon uniqueComp)
        {
            if (projectile == null || uniqueComp == null)
            {
                return;
            }

            foreach (WeaponTraitDef trait in uniqueComp.TraitsListForReading)
            {
                if (trait.damageDefOverride != null)
                {
                    projectile.damageDefOverride = trait.damageDefOverride;
                }

                if (!trait.extraDamages.NullOrEmpty())
                {
                    if (projectile.extraDamages == null)
                    {
                        projectile.extraDamages = new List<ExtraDamage>();
                    }
                    projectile.extraDamages.AddRange(trait.extraDamages);
                }
            }
        }
    }
}
