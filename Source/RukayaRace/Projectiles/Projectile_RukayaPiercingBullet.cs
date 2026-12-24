using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Direct-fire bullet that can pierce through its primary target to hit hostile pawns along
    /// the line behind it (blocked by impassable full walls), with optional Dragon's Breath burn
    /// and ignition. Used by Rukaya_Shotgun and Rukaya_AntiMaterialRifle (APDS mode).
    /// </summary>
    public class Projectile_RukayaPiercingBullet : Bullet
    {
        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = this.Map;
            Vector3 shotOrigin = this.origin;
            Vector3 impactPos = this.ExactPosition;
            IntVec3 impactCell = this.Position;
            float angle = this.ExactRotation.eulerAngles.y;

            base.Impact(hitThing, blockedByShield);

            if (blockedByShield || map == null)
            {
                return;
            }

            RukayaPiercingProjectileExtension ext = this.def.GetModExtension<RukayaPiercingProjectileExtension>();
            if (ext == null)
            {
                return;
            }

            // Optional Dragon's Breath burn/ignite on primary hit.
            if (hitThing != null && !hitThing.Destroyed)
            {
                if (ext.extraBurnDamage > 0f)
                {
                    DamageInfo burnInfo = new DamageInfo(
                        DamageDefOf.Burn,
                        ext.extraBurnDamage,
                        ext.extraBurnArmorPenetration,
                        angle,
                        this.launcher,
                        null,
                        this.equipmentDef ?? this.def,
                        DamageInfo.SourceCategory.ThingOrUnknown,
                        this.intendedTarget.Thing);
                    burnInfo.SetWeaponQuality(this.equipmentQuality);
                    hitThing.TakeDamage(burnInfo);
                }

                if (ext.igniteChance > 0f && !hitThing.Destroyed && hitThing.CanEverAttachFire() && Rand.Chance(ext.igniteChance))
                {
                    hitThing.TryAttachFire(ext.fireSize, this.launcher);
                }

                if (ext.igniteChance > 0f && impactPos.InBounds(map))
                {
                    FleckMaker.ThrowMicroSparks(impactPos, map);
                }
            }
            else if (ext.igniteChance > 0f && impactPos.InBounds(map) && Rand.Chance(0.35f))
            {
                FleckMaker.ThrowMicroSparks(impactPos, map);
            }

            if (ext.maxPierceTargets <= 0 || hitThing == null)
            {
                return;
            }

            // Stop piercing when hitting a full cover wall / edifice rather than a pawn.
            if (ext.stopOnFullWall && !(hitThing is Pawn) && hitThing.def != null && hitThing.def.Fillage == FillCategory.Full)
            {
                return;
            }

            Vector3 flatOrigin = shotOrigin.Yto0();
            Vector3 flatImpact = impactPos.Yto0();
            Vector3 delta = flatImpact - flatOrigin;
            float distToImpact = delta.magnitude;
            if (distToImpact <= 0.05f)
            {
                return;
            }

            Vector3 dir = delta / distToImpact;
            float minProj = distToImpact + 0.35f;
            float maxProj = distToImpact + Mathf.Max(0f, ext.pierceExtensionCells);
            float halfWidthSq = ext.pierceLineHalfWidth * ext.pierceLineHalfWidth;
            Pawn launcherPawn = this.launcher as Pawn;
            Faction launcherFaction = this.launcher?.Faction;

            List<KeyValuePair<float, Pawn>> candidates = new List<KeyValuePair<float, Pawn>>();
            IReadOnlyList<Pawn> allPawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn pawn = allPawns[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed || pawn == this.launcher || pawn == hitThing)
                {
                    continue;
                }

                if (!IsHostileTarget(pawn, launcherPawn, launcherFaction))
                {
                    continue;
                }

                Vector3 toPawn = pawn.TrueCenter().Yto0() - flatOrigin;
                float proj = Vector3.Dot(toPawn, dir);
                if (proj < minProj || proj > maxProj)
                {
                    continue;
                }

                Vector3 closest = dir * proj;
                if ((toPawn - closest).sqrMagnitude <= halfWidthSq)
                {
                    candidates.Add(new KeyValuePair<float, Pawn>(proj, pawn));
                }
            }

            if (candidates.Count == 0)
            {
                return;
            }

            candidates.Sort((a, b) => a.Key.CompareTo(b.Key));

            Vector3 lastPos = impactPos;
            int pierced = 0;
            float dmgFactor = ext.pierceDamageFalloff;
            float apFactor = ext.pierceArmorPenetrationFalloff;
            MapComponent_RukayaLaserLines laserLines = ext.drawPierceStreak
                ? map.GetComponent<MapComponent_RukayaLaserLines>()
                : null;

            for (int i = 0; i < candidates.Count && pierced < ext.maxPierceTargets; i++)
            {
                Pawn target = candidates[i].Value;
                if (target.Dead || target.Destroyed)
                {
                    continue;
                }

                if (ext.stopOnFullWall && HasFullWallBetween(map, impactCell, target.Position))
                {
                    break;
                }

                float dmg = this.DamageAmount * dmgFactor;
                if (dmg < 1f)
                {
                    break;
                }

                float ap = this.ArmorPenetration * apFactor;
                DamageInfo pierceInfo = new DamageInfo(
                    this.DamageDef,
                    dmg,
                    ap,
                    angle,
                    this.launcher,
                    null,
                    this.equipmentDef ?? this.def,
                    DamageInfo.SourceCategory.ThingOrUnknown,
                    target);
                pierceInfo.SetWeaponQuality(this.equipmentQuality);
                target.TakeDamage(pierceInfo);

                if (!target.Dead && !target.Destroyed)
                {
                    if (ext.extraBurnDamage > 0f)
                    {
                        float burnDmg = ext.extraBurnDamage * dmgFactor;
                        if (burnDmg >= 0.5f)
                        {
                            DamageInfo burnInfo = new DamageInfo(
                                DamageDefOf.Burn,
                                burnDmg,
                                ext.extraBurnArmorPenetration * apFactor,
                                angle,
                                this.launcher,
                                null,
                                this.equipmentDef ?? this.def,
                                DamageInfo.SourceCategory.ThingOrUnknown,
                                target);
                            burnInfo.SetWeaponQuality(this.equipmentQuality);
                            target.TakeDamage(burnInfo);
                        }
                    }

                    if (ext.igniteChance > 0f && !target.Dead && !target.Destroyed && target.CanEverAttachFire() && Rand.Chance(ext.igniteChance))
                    {
                        target.TryAttachFire(ext.fireSize, this.launcher);
                    }
                }

                Vector3 targetCenter = target.TrueCenter();
                if (target.Spawned && target.Map == map)
                {
                    FleckMaker.ThrowMicroSparks(targetCenter, map);
                }

                if (laserLines != null)
                {
                    laserLines.ScheduleLaserLine(
                        lastPos,
                        targetCenter,
                        ext.streakDurationTicks,
                        ext.streakWidth,
                        ext.streakGlowWidth,
                        ext.streakColor,
                        0.35f,
                        0.5f);
                }

                lastPos = targetCenter;
                pierced++;
                dmgFactor *= ext.pierceDamageFalloff;
                apFactor *= ext.pierceArmorPenetrationFalloff;
            }
        }

        private static bool HasFullWallBetween(Map map, IntVec3 from, IntVec3 to)
        {
            if (map == null || !from.InBounds(map) || !to.InBounds(map))
            {
                return false;
            }

            List<IntVec3> cells = GenSight.BresenhamCellsBetween(from, to);
            if (cells == null)
            {
                return false;
            }

            for (int i = 1; i < cells.Count - 1; i++)
            {
                IntVec3 cell = cells[i];
                if (!cell.InBounds(map))
                {
                    continue;
                }

                Building edifice = cell.GetEdifice(map);
                if (edifice != null && edifice.def != null && edifice.def.Fillage == FillCategory.Full)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsHostileTarget(Pawn target, Pawn launcherPawn, Faction launcherFaction)
        {
            if (launcherPawn != null)
            {
                return launcherPawn.HostileTo(target);
            }

            return launcherFaction != null && target.Faction != null && launcherFaction.HostileTo(target.Faction);
        }
    }
}
