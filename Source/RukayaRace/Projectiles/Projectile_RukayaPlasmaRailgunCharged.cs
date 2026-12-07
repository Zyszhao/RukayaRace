using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Charged active-matter projectile for Rukaya_PlasmaRailgun.
    /// Fires an instant blue-white rail pulse, pierces up to N hostile targets along the line
    /// (extending past the main impact), triggers a compact plasma AoE at impact, and leaves a
    /// persistent hostile-only plasma-flame damage trail starting safely in front of the shooter.
    /// </summary>
    public class Projectile_RukayaPlasmaRailgunCharged : Projectile_RukayaMechPlasmaPulse
    {
        private RukayaPlasmaRailgunProjectileExtension cachedRailExtension;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = this.Map;
            IntVec3 impactCell = this.Position;
            Vector3 impactPos = this.ExactPosition;
            Vector3 shotOrigin = this.origin;

            if (!blockedByShield && map != null && impactCell.InBounds(map))
            {
                RukayaPlasmaRailgunProjectileExtension ext = this.RailExtension;
                Vector3 flatOrigin = shotOrigin.Yto0();
                Vector3 flatImpact = impactPos.Yto0();
                Vector3 delta = flatImpact - flatOrigin;
                float distToImpact = delta.magnitude;

                if (distToImpact > 0.05f)
                {
                    Vector3 dir = delta / distToImpact;
                    Vector3 extendedEnd = flatImpact + dir * Mathf.Max(0f, ext.pierceExtensionCells);

                    // 1. Line piercing (hostile pawns only, safely in front of shooter).
                    this.ApplyLinePiercing(map, flatOrigin, dir, distToImpact + Mathf.Max(0f, ext.pierceExtensionCells), hitThing, ext);

                    // 2. Persistent hostile-only flame-particle trail starting safely in front of shooter.
                    this.SpawnDamageTrail(map, flatOrigin, dir, extendedEnd, ext);
                }

                // 3. Compact plasma AoE at the impact cell.
                if (ext.impactAoERadius > 0f && ext.impactAoEDamage > 0)
                {
                    RukayaPlasmaProjectileUtility.ThrowImpactFlash(impactPos, map, ext.impactAoERadius + 0.6f);
                    GenExplosion.DoExplosion(
                        impactCell,
                        map,
                        ext.impactAoERadius,
                        ext.impactAoEDamageDef ?? DamageDefOf.Burn,
                        this.launcher,
                        ext.impactAoEDamage,
                        ext.impactAoEArmorPenetration,
                        ext.impactAoESound,
                        this.equipmentDef,
                        this.def,
                        this.intendedTarget.Thing,
                        doVisualEffects: false);
                }
            }

            base.Impact(hitThing, blockedByShield);
        }

        private void ApplyLinePiercing(
            Map map,
            Vector3 flatOrigin,
            Vector3 dir,
            float maxDist,
            Thing primaryHitThing,
            RukayaPlasmaRailgunProjectileExtension ext)
        {
            if (ext.maxPierceTargets <= 0)
            {
                return;
            }

            Pawn launcherPawn = this.launcher as Pawn;
            Faction launcherFaction = this.launcher?.Faction;
            float halfWidthSq = ext.pierceLineHalfWidth * ext.pierceLineHalfWidth;
            List<KeyValuePair<float, Pawn>> hits = new List<KeyValuePair<float, Pawn>>();

            IReadOnlyList<Pawn> allPawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn pawn = allPawns[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed || pawn == this.launcher || pawn == primaryHitThing)
                {
                    continue;
                }

                if (!IsHostileTarget(pawn, launcherPawn, launcherFaction))
                {
                    continue;
                }

                Vector3 toPawn = pawn.TrueCenter().Yto0() - flatOrigin;
                float proj = Vector3.Dot(toPawn, dir);
                if (proj < ext.safeStartOffset || proj > maxDist)
                {
                    continue;
                }

                Vector3 closest = dir * proj;
                float perpSq = (toPawn - closest).sqrMagnitude;
                if (perpSq <= halfWidthSq)
                {
                    hits.Add(new KeyValuePair<float, Pawn>(proj, pawn));
                }
            }

            if (hits.Count == 0)
            {
                return;
            }

            hits.Sort((a, b) => a.Key.CompareTo(b.Key));
            int limit = Mathf.Min(ext.maxPierceTargets, hits.Count);
            float factor = ext.pierceDamageFalloff;
            float angle = this.ExactRotation.eulerAngles.y;

            for (int i = 0; i < limit; i++)
            {
                Pawn target = hits[i].Value;
                if (target.Dead || target.Destroyed)
                {
                    continue;
                }

                float dmg = this.DamageAmount * factor;
                if (dmg < 1f)
                {
                    break;
                }

                DamageInfo dinfo = new DamageInfo(
                    this.DamageDef,
                    dmg,
                    this.ArmorPenetration,
                    angle,
                    this.launcher,
                    null,
                    this.equipmentDef ?? this.def,
                    DamageInfo.SourceCategory.ThingOrUnknown,
                    target);
                target.TakeDamage(dinfo);

                if (target.Spawned && target.Map == map)
                {
                    RukayaPlasmaProjectileUtility.ThrowImpactFlash(target.TrueCenter(), map, 1.35f);
                    FleckMaker.ThrowMicroSparks(target.TrueCenter(), map);
                }

                factor *= ext.pierceDamageFalloff;
            }
        }

        private void SpawnDamageTrail(
            Map map,
            Vector3 flatOrigin,
            Vector3 dir,
            Vector3 extendedEnd,
            RukayaPlasmaRailgunProjectileExtension ext)
        {
            if (ext.trailDurationTicks <= 0 || ext.trailDamageAmount <= 0f)
            {
                return;
            }

            Vector3 startPos = flatOrigin + dir * ext.safeStartOffset;
            IntVec3 startCell = startPos.ToIntVec3();
            IntVec3 endCell = extendedEnd.ToIntVec3();

            // Clamp endpoints inside map bounds by stepping along the line.
            List<IntVec3> lineCells = GenSight.BresenhamCellsBetween(startCell, endCell);
            if (lineCells == null || lineCells.Count == 0)
            {
                return;
            }

            IntVec3 launcherCell = this.launcher != null ? this.launcher.Position : IntVec3.Invalid;
            List<IntVec3> validCells = new List<IntVec3>(lineCells.Count);
            for (int i = 0; i < lineCells.Count; i++)
            {
                IntVec3 cell = lineCells[i];
                if (!cell.InBounds(map))
                {
                    continue;
                }

                if (launcherCell.IsValid && cell.DistanceToSquared(launcherCell) <= 2)
                {
                    continue;
                }

                validCells.Add(cell);
            }

            if (validCells.Count == 0)
            {
                return;
            }

            // Also extend the drawn beam visually to the last valid pierced cell so the player sees the full rail corridor.
            RukayaLaserBeamExtension beamExt = this.def.GetModExtension<RukayaLaserBeamExtension>();
            if (beamExt != null)
            {
                Vector3 lastWorld = validCells[validCells.Count - 1].ToVector3Shifted();
                if ((lastWorld - this.destination).MagnitudeHorizontalSquared() > 0.5f)
                {
                    map.GetComponent<MapComponent_RukayaLaserLines>()?.ScheduleLaserLine(
                        this.destination,
                        lastWorld,
                        beamExt.beamDurationTicks,
                        beamExt.beamWidth * 0.78f,
                        beamExt.beamGlowWidth * 0.78f,
                        beamExt.beamColor,
                        beamExt.impactGlowSize * 0.7f,
                        beamExt.beamFadeFraction);
                }
            }

            map.GetComponent<MapComponent_RukayaHazardZones>()?.AddZone(
                validCells,
                ext.trailDurationTicks,
                ext.trailHitIntervalTicks,
                ext.trailDamageDef ?? DamageDefOf.Burn,
                ext.trailDamageAmount,
                ext.trailArmorPenetration,
                0f,
                null,
                0f,
                this.launcher,
                this.equipmentDef ?? this.def,
                ext.trailParticleColor,
                ext.trailSparkColor,
                ext.trailParticleScale,
                ext.trailParticleIntervalTicks);
        }

        private static bool IsHostileTarget(Pawn target, Pawn launcherPawn, Faction launcherFaction)
        {
            if (launcherPawn != null)
            {
                return launcherPawn.HostileTo(target);
            }

            return launcherFaction != null && target.Faction != null && launcherFaction.HostileTo(target.Faction);
        }

        private RukayaPlasmaRailgunProjectileExtension RailExtension =>
            this.cachedRailExtension
            ?? (this.cachedRailExtension = this.def.GetModExtension<RukayaPlasmaRailgunProjectileExtension>()
                ?? new RukayaPlasmaRailgunProjectileExtension());
    }
}
