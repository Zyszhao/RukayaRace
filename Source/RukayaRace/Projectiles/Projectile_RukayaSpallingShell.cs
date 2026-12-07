using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Active-matter HESH / breaching shell for Rukaya_RecoillessGun.
    /// Delivers heavy structural breaching damage on direct hit and blast, then projects a
    /// forward cone of high-velocity spalling fragments behind the impact cell to shred enemies
    /// taking cover behind walls, sandbags, or barricades.
    /// </summary>
    public class Projectile_RukayaSpallingShell : Projectile_Explosive
    {
        private RukayaSpallingProjectileExtension cachedExtension;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = this.Map;
            IntVec3 impactCell = this.Position;
            Vector3 shotOrigin = this.origin;
            Vector3 impactPos = this.ExactPosition;
            RukayaSpallingProjectileExtension ext = this.Extension;

            if (!blockedByShield && map != null && impactCell.InBounds(map))
            {
                if (hitThing != null && ext.directDamage > 0f)
                {
                    DamageInfo directInfo = new DamageInfo(
                        ext.directDamageDef ?? this.DamageDef,
                        ext.directDamage,
                        ext.directArmorPenetration,
                        this.ExactRotation.eulerAngles.y,
                        this.launcher,
                        null,
                        this.equipmentDef ?? this.def,
                        DamageInfo.SourceCategory.ThingOrUnknown,
                        this.intendedTarget.Thing);
                    hitThing.TakeDamage(directInfo);
                }

                this.LaunchForwardSpalling(map, impactCell, shotOrigin, impactPos, ext);
            }

            base.Impact(hitThing, blockedByShield);
        }

        private void LaunchForwardSpalling(
            Map map,
            IntVec3 impactCell,
            Vector3 shotOrigin,
            Vector3 impactPos,
            RukayaSpallingProjectileExtension ext)
        {
            if (ext.spallFragmentProjectile == null || ext.spallCount <= 0)
            {
                return;
            }

            Vector3 forward = (impactPos - shotOrigin).Yto0();
            if (forward.sqrMagnitude < 0.001f)
            {
                return;
            }

            forward.Normalize();
            float minCos = Mathf.Cos(ext.spallConeHalfAngleDeg * Mathf.Deg2Rad);
            float minDistSq = ext.spallMinRange * ext.spallMinRange;
            float maxDistSq = ext.spallMaxRange * ext.spallMaxRange;
            Pawn launcherPawn = this.launcher as Pawn;
            Faction launcherFaction = this.launcher?.Faction;

            List<LocalTargetInfo> targets = new List<LocalTargetInfo>();
            HashSet<IntVec3> usedCells = new HashSet<IntVec3>();

            // Prefer hostile pawns positioned inside the forward spalling cone behind cover.
            IReadOnlyList<Pawn> allPawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn pawn = allPawns[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed || pawn == this.launcher)
                {
                    continue;
                }

                if (!IsHostileTarget(pawn, launcherPawn, launcherFaction))
                {
                    continue;
                }

                Vector3 offset = (pawn.Position - impactCell).ToVector3();
                float distSq = offset.sqrMagnitude;
                if (distSq < 0.5f || distSq > maxDistSq)
                {
                    continue;
                }

                if (Vector3.Dot(offset.normalized, forward) >= minCos)
                {
                    targets.Add(pawn);
                    usedCells.Add(pawn.Position);
                }
            }

            targets.Shuffle();
            if (targets.Count > ext.spallCount)
            {
                targets.RemoveRange(ext.spallCount, targets.Count - ext.spallCount);
            }

            // Fill remaining spall count with cells inside the forward cone.
            List<IntVec3> coneCells = new List<IntVec3>();
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(impactCell, ext.spallMaxRange, false))
            {
                if (!cell.InBounds(map) || usedCells.Contains(cell))
                {
                    continue;
                }

                Vector3 offset = (cell - impactCell).ToVector3();
                float distSq = offset.sqrMagnitude;
                if (distSq < minDistSq || distSq > maxDistSq)
                {
                    continue;
                }

                if (Vector3.Dot(offset.normalized, forward) >= minCos)
                {
                    coneCells.Add(cell);
                }
            }

            coneCells.Shuffle();
            for (int i = 0; i < coneCells.Count && targets.Count < ext.spallCount; i++)
            {
                targets.Add(coneCells[i]);
            }

            Vector3 originWorld = impactCell.ToVector3Shifted();
            for (int i = 0; i < targets.Count; i++)
            {
                LocalTargetInfo target = targets[i];
                Vector3 destWorld = target.Thing != null ? target.Thing.TrueCenter() : target.Cell.ToVector3Shifted();
                Projectile_RukayaAirburstRocket.ThrowFragmentVisuals(
                    originWorld,
                    destWorld,
                    map,
                    ext.spallVisualSegments,
                    0.12f);
                Projectile_RukayaAirburstRocket.LaunchFragmentProjectile(
                    impactCell,
                    target,
                    map,
                    ext.spallFragmentProjectile,
                    this.launcher,
                    this.preventFriendlyFire,
                    this.equipment);
            }
        }

        private static bool IsHostileTarget(Pawn target, Pawn launcherPawn, Faction launcherFaction)
        {
            if (launcherPawn != null)
            {
                return launcherPawn.HostileTo(target);
            }

            return launcherFaction != null && target.Faction != null && launcherFaction.HostileTo(target.Faction);
        }

        private RukayaSpallingProjectileExtension Extension =>
            this.cachedExtension
            ?? (this.cachedExtension = this.def.GetModExtension<RukayaSpallingProjectileExtension>()
                ?? new RukayaSpallingProjectileExtension());
    }
}
