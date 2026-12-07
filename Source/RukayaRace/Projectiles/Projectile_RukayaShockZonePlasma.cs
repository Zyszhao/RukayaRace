using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Charged active-matter projectile for Rukaya_PlasmaShotgun.
    /// Explodes at impact and leaves a hostile-only persistent electric shock zone that
    /// immediately shocks and slows any hostile pawn entering or remaining inside.
    /// </summary>
    public class Projectile_RukayaShockZonePlasma : Projectile_RukayaExplosivePlasma
    {
        private RukayaShockZoneProjectileExtension cachedShockExtension;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = this.Map;
            IntVec3 impactCell = this.Position;

            if (!blockedByShield && map != null && impactCell.InBounds(map))
            {
                RukayaShockZoneProjectileExtension ext = this.ShockExtension;
                if (ext.zoneRadius > 0f && ext.zoneDurationTicks > 0)
                {
                    List<IntVec3> cells = new List<IntVec3>();
                    foreach (IntVec3 cell in GenRadial.RadialCellsAround(impactCell, ext.zoneRadius, true))
                    {
                        if (cell.InBounds(map))
                        {
                            cells.Add(cell);
                        }
                    }

                    map.GetComponent<MapComponent_RukayaHazardZones>()?.AddZone(
                        cells,
                        ext.zoneDurationTicks,
                        ext.zoneHitIntervalTicks,
                        ext.zoneDamageDef ?? DamageDefOf.Burn,
                        ext.zoneDamageAmount,
                        ext.zoneArmorPenetration,
                        ext.zoneEmpDamage,
                        ext.slowHediff,
                        ext.slowSeverityPerHit,
                        this.launcher,
                        this.equipmentDef ?? this.def,
                        ext.zoneParticleColor,
                        ext.zoneSparkColor,
                        ext.zoneParticleScale,
                        ext.zoneParticleIntervalTicks);
                }
            }

            base.Impact(hitThing, blockedByShield);
        }

        private RukayaShockZoneProjectileExtension ShockExtension =>
            this.cachedShockExtension
            ?? (this.cachedShockExtension = this.def.GetModExtension<RukayaShockZoneProjectileExtension>()
                ?? new RukayaShockZoneProjectileExtension());
    }
}
