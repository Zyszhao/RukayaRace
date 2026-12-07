using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// High-stopping-power active-matter bullet for Rukaya_SubMachinegun.
    /// Each landed hit has a chance to jump short electric micro-arcs onto nearby hostile pawns.
    /// Deliberately avoids weather lightning strikes so fast 4-round CQB bursts stay crisp and safe.
    /// </summary>
    public class Projectile_RukayaArcChainBullet : Bullet
    {
        private RukayaArcChainProjectileExtension cachedExtension;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = this.Map;
            Pawn launcherPawn = this.launcher as Pawn;
            Faction launcherFaction = this.launcher?.Faction;
            IntVec3 originCell = hitThing != null ? hitThing.Position : this.Position;
            Vector3 arcOrigin = hitThing != null ? hitThing.TrueCenter() : this.ExactPosition;

            base.Impact(hitThing, blockedByShield);

            if (blockedByShield || map == null || hitThing == null)
            {
                return;
            }

            RukayaArcChainProjectileExtension ext = this.Extension;
            if (ext.chainChance <= 0f || ext.maxChainTargets <= 0 || !Rand.Chance(ext.chainChance))
            {
                return;
            }

            List<Pawn> candidates = new List<Pawn>();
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

                if (pawn.Position.InHorDistOf(originCell, ext.chainRadius))
                {
                    candidates.Add(pawn);
                }
            }

            if (candidates.Count == 0)
            {
                return;
            }

            candidates.SortBy(p => p.Position.DistanceToSquared(originCell));
            int count = Mathf.Min(ext.maxChainTargets, candidates.Count);
            Thing instigator = this.launcher;
            ThingDef weaponDef = this.equipmentDef ?? this.def;
            MapComponent_RukayaLightningArcs arcComp = map.GetComponent<MapComponent_RukayaLightningArcs>();

            for (int i = 0; i < count; i++)
            {
                Pawn target = candidates[i];
                if (target.Dead || target.Destroyed)
                {
                    continue;
                }

                if (ext.chainDamage > 0f)
                {
                    DamageInfo shockInfo = new DamageInfo(
                        ext.chainDamageDef ?? DamageDefOf.Burn,
                        ext.chainDamage,
                        ext.chainArmorPenetration,
                        -1f,
                        instigator,
                        null,
                        weaponDef,
                        DamageInfo.SourceCategory.ThingOrUnknown,
                        target);
                    target.TakeDamage(shockInfo);
                }

                if (!target.Dead && !target.Destroyed && ext.chainEmpDamage > 0f)
                {
                    DamageInfo empInfo = new DamageInfo(
                        DamageDefOf.EMP,
                        ext.chainEmpDamage,
                        0f,
                        -1f,
                        instigator,
                        null,
                        weaponDef,
                        DamageInfo.SourceCategory.ThingOrUnknown,
                        target);
                    target.TakeDamage(empInfo);
                }

                if (target.Spawned && target.Map == map)
                {
                    FleckMaker.ThrowMicroSparks(target.TrueCenter(), map);
                    arcComp?.ScheduleArc(
                        arcOrigin,
                        target.TrueCenter(),
                        Mathf.Max(1, ext.arcSegments),
                        ext.arcJitterRadius,
                        Mathf.Max(1, ext.arcDurationTicks));
                }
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

        private RukayaArcChainProjectileExtension Extension =>
            this.cachedExtension
            ?? (this.cachedExtension = this.def.GetModExtension<RukayaArcChainProjectileExtension>()
                ?? new RukayaArcChainProjectileExtension());
    }
}
