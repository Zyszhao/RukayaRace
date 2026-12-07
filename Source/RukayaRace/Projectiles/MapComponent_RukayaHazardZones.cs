using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Lightweight manager for persistent hostile-only ground hazard zones (e.g. plasma railgun
    /// burning trail and plasma shotgun shock field). Contact deals damage immediately on entry
    /// and repeats at a configured interval while a hostile pawn remains inside.
    /// Visuals emit rising flame-like glow particles and sparks without spawning real fire.
    /// </summary>
    public class MapComponent_RukayaHazardZones : MapComponent
    {
        private const int MaxParticlesPerTick = 24;
        private static FleckDef cachedHazardFlameDef;

        private List<HazardZone> zones = new List<HazardZone>();

        public MapComponent_RukayaHazardZones(Map map)
            : base(map)
        {
        }

        public void AddZone(
            List<IntVec3> cells,
            int durationTicks,
            int hitIntervalTicks,
            DamageDef damageDef,
            float damageAmount,
            float armorPenetration,
            float empDamage,
            HediffDef hediffDef,
            float hediffSeverity,
            Thing launcher,
            ThingDef weaponDef,
            Color particleColor,
            Color sparkColor,
            float particleScale,
            int particleIntervalTicks)
        {
            if (cells == null || cells.Count == 0 || durationTicks <= 0)
            {
                return;
            }

            List<IntVec3> validCells = new List<IntVec3>(cells.Count);
            HashSet<IntVec3> seen = new HashSet<IntVec3>();
            for (int i = 0; i < cells.Count; i++)
            {
                IntVec3 cell = cells[i];
                if (cell.InBounds(this.map) && seen.Add(cell))
                {
                    validCells.Add(cell);
                }
            }

            if (validCells.Count == 0)
            {
                return;
            }

            HazardZone zone = new HazardZone
            {
                cells = validCells,
                remainingTicks = durationTicks,
                totalTicks = durationTicks,
                hitIntervalTicks = Mathf.Max(1, hitIntervalTicks),
                damageDef = damageDef ?? DamageDefOf.Burn,
                damageAmount = damageAmount,
                armorPenetration = armorPenetration,
                empDamage = empDamage,
                hediffDef = hediffDef,
                hediffSeverity = hediffSeverity,
                launcher = launcher,
                launcherFaction = launcher?.Faction,
                weaponDef = weaponDef,
                particleColor = particleColor,
                sparkColor = sparkColor,
                particleScale = Mathf.Max(0.2f, particleScale),
                particleIntervalTicks = Mathf.Max(1, particleIntervalTicks)
            };

            this.zones.Add(zone);
            // Emit initial burst so the hazard reads immediately on impact.
            this.EmitZoneParticles(zone, Mathf.Min(validCells.Count, 12));
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref this.zones, "rukayaHazardZones", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit && this.zones == null)
            {
                this.zones = new List<HazardZone>();
            }
        }

        public override void MapComponentTick()
        {
            base.MapComponentTick();
            if (this.zones.Count == 0)
            {
                return;
            }

            int currentTick = Find.TickManager.TicksGame;
            int particleBudget = MaxParticlesPerTick;

            for (int i = this.zones.Count - 1; i >= 0; i--)
            {
                HazardZone zone = this.zones[i];
                if (zone == null || zone.cells == null || zone.cells.Count == 0 || zone.remainingTicks <= 0)
                {
                    this.zones.RemoveAt(i);
                    continue;
                }

                this.TickZoneDamage(zone, currentTick);

                if (particleBudget > 0 && currentTick % zone.particleIntervalTicks == 0)
                {
                    int emitted = this.EmitZoneParticles(zone, Mathf.Min(particleBudget, Mathf.Max(2, zone.cells.Count / 2 + 1)));
                    particleBudget -= emitted;
                }

                zone.remainingTicks--;
                if (zone.remainingTicks <= 0)
                {
                    this.zones.RemoveAt(i);
                }
            }
        }

        private void TickZoneDamage(HazardZone zone, int currentTick)
        {
            ThingGrid thingGrid = this.map.thingGrid;
            for (int c = 0; c < zone.cells.Count; c++)
            {
                IntVec3 cell = zone.cells[c];
                if (!cell.InBounds(this.map))
                {
                    continue;
                }

                List<Thing> things = thingGrid.ThingsListAtFast(cell);
                for (int t = things.Count - 1; t >= 0; t--)
                {
                    if (!(things[t] is Pawn pawn) || pawn.Dead || pawn.Destroyed)
                    {
                        continue;
                    }

                    if (!IsHostileToZone(zone, pawn))
                    {
                        continue;
                    }

                    if (zone.pawnLastHitTick.TryGetValue(pawn.thingIDNumber, out int lastTick)
                        && currentTick - lastTick < zone.hitIntervalTicks)
                    {
                        continue;
                    }

                    zone.pawnLastHitTick[pawn.thingIDNumber] = currentTick;
                    this.ApplyZoneHit(zone, pawn);
                }
            }
        }

        private void ApplyZoneHit(HazardZone zone, Pawn target)
        {
            Thing instigator = zone.launcher != null && !zone.launcher.Destroyed ? zone.launcher : null;
            if (zone.damageAmount > 0f && zone.damageDef != null)
            {
                DamageInfo dinfo = new DamageInfo(
                    zone.damageDef,
                    zone.damageAmount,
                    zone.armorPenetration,
                    -1f,
                    instigator,
                    null,
                    zone.weaponDef,
                    DamageInfo.SourceCategory.ThingOrUnknown,
                    target);
                target.TakeDamage(dinfo);
            }

            if (!target.Dead && !target.Destroyed && zone.empDamage > 0f)
            {
                DamageInfo empInfo = new DamageInfo(
                    DamageDefOf.EMP,
                    zone.empDamage,
                    0f,
                    -1f,
                    instigator,
                    null,
                    zone.weaponDef,
                    DamageInfo.SourceCategory.ThingOrUnknown,
                    target);
                target.TakeDamage(empInfo);
            }

            if (!target.Dead && !target.Destroyed && zone.hediffDef != null && zone.hediffSeverity > 0f && target.health != null)
            {
                Hediff existing = target.health.hediffSet?.GetFirstHediffOfDef(zone.hediffDef);
                if (existing == null)
                {
                    existing = HediffMaker.MakeHediff(zone.hediffDef, target);
                    existing.Severity = zone.hediffSeverity;
                    target.health.AddHediff(existing);
                }
                else
                {
                    existing.Severity = Mathf.Min(zone.hediffDef.maxSeverity > 0f ? zone.hediffDef.maxSeverity : 1f, existing.Severity + zone.hediffSeverity);
                    HediffComp_Disappears disappears = existing.TryGetComp<HediffComp_Disappears>();
                    if (disappears != null)
                    {
                        disappears.ticksToDisappear = Mathf.Max(disappears.ticksToDisappear, disappears.Props.disappearsAfterTicks.max);
                    }

                    RukayaRace.Weapons.HediffComp_RukayaSuppression suppression = existing.TryGetComp<RukayaRace.Weapons.HediffComp_RukayaSuppression>();
                    suppression?.NotifyRefreshed();
                }
            }

            if (target.Spawned && target.Map == this.map)
            {
                FleckCreationData hitSpark = FleckMaker.GetDataStatic(target.TrueCenter(), this.map, FleckDefOf.MicroSparksFast, 0.85f);
                hitSpark.instanceColor = zone.sparkColor;
                this.map.flecks.CreateFleck(hitSpark);
            }
        }

        private int EmitZoneParticles(HazardZone zone, int maxCount)
        {
            if (maxCount <= 0 || zone.cells == null || zone.cells.Count == 0)
            {
                return 0;
            }

            FleckDef flameDef = GetHazardFlameDef();
            float fade = Mathf.Clamp01((float)zone.remainingTicks / Mathf.Max(1, Mathf.Min(zone.totalTicks, 45)));
            int count = Mathf.Min(maxCount, zone.cells.Count);
            int emitted = 0;

            for (int i = 0; i < count; i++)
            {
                IntVec3 cell = zone.cells[Rand.Range(0, zone.cells.Count)];
                Vector3 pos = cell.ToVector3Shifted() + new Vector3(Rand.Range(-0.36f, 0.36f), 0f, Rand.Range(-0.36f, 0.36f));
                if (!pos.ShouldSpawnMotesAt(this.map))
                {
                    continue;
                }

                Color flameCol = zone.particleColor;
                flameCol.a *= Mathf.Lerp(0.35f, 1f, fade);

                FleckCreationData flame = FleckMaker.GetDataStatic(pos, this.map, flameDef, zone.particleScale * Rand.Range(0.75f, 1.25f));
                flame.instanceColor = flameCol;
                flame.velocityAngle = Rand.Range(-22f, 22f);
                flame.velocitySpeed = Rand.Range(0.45f, 0.95f);
                flame.rotationRate = Rand.Range(-35f, 35f);
                this.map.flecks.CreateFleck(flame);
                emitted++;

                if (Rand.Chance(0.55f))
                {
                    FleckCreationData spark = FleckMaker.GetDataStatic(pos, this.map, FleckDefOf.MicroSparksFast, zone.particleScale * Rand.Range(0.55f, 0.9f));
                    Color spCol = zone.sparkColor;
                    spCol.a *= Mathf.Lerp(0.35f, 1f, fade);
                    spark.instanceColor = spCol;
                    spark.velocityAngle = Rand.Range(-35f, 35f);
                    spark.velocitySpeed = Rand.Range(0.75f, 1.45f);
                    this.map.flecks.CreateFleck(spark);
                }
            }

            return emitted;
        }

        private static bool IsHostileToZone(HazardZone zone, Pawn target)
        {
            if (zone.launcher != null && !zone.launcher.Destroyed)
            {
                if (target == zone.launcher)
                {
                    return false;
                }

                if (zone.launcher is Pawn launcherPawn)
                {
                    return launcherPawn.HostileTo(target);
                }
            }

            if (zone.launcherFaction != null)
            {
                return target.Faction != null && zone.launcherFaction.HostileTo(target.Faction);
            }

            return false;
        }

        private static FleckDef GetHazardFlameDef()
        {
            return cachedHazardFlameDef
                ?? (cachedHazardFlameDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_HazardFlameFleck"))
                ?? FleckDefOf.FireGlow;
        }

        private class HazardZone : IExposable
        {
            public List<IntVec3> cells = new List<IntVec3>();
            public int remainingTicks;
            public int totalTicks;
            public int hitIntervalTicks = 24;
            public DamageDef damageDef;
            public float damageAmount;
            public float armorPenetration;
            public float empDamage;
            public HediffDef hediffDef;
            public float hediffSeverity;
            public Thing launcher;
            public Faction launcherFaction;
            public ThingDef weaponDef;
            public Color particleColor = new Color(0.4f, 0.9f, 1f, 0.9f);
            public Color sparkColor = new Color(0.8f, 0.95f, 1f, 1f);
            public float particleScale = 0.9f;
            public int particleIntervalTicks = 6;

            // Runtime-only hit throttle map; intentionally not scribed so loaded saves resume cleanly.
            public readonly Dictionary<int, int> pawnLastHitTick = new Dictionary<int, int>();

            public void ExposeData()
            {
                Scribe_Collections.Look(ref this.cells, "cells", LookMode.Value);
                Scribe_Values.Look(ref this.remainingTicks, "remainingTicks", 0);
                Scribe_Values.Look(ref this.totalTicks, "totalTicks", 1);
                Scribe_Values.Look(ref this.hitIntervalTicks, "hitIntervalTicks", 24);
                Scribe_Defs.Look(ref this.damageDef, "damageDef");
                Scribe_Values.Look(ref this.damageAmount, "damageAmount", 0f);
                Scribe_Values.Look(ref this.armorPenetration, "armorPenetration", 0f);
                Scribe_Values.Look(ref this.empDamage, "empDamage", 0f);
                Scribe_Defs.Look(ref this.hediffDef, "hediffDef");
                Scribe_Values.Look(ref this.hediffSeverity, "hediffSeverity", 0f);
                Scribe_References.Look(ref this.launcher, "launcher");
                Scribe_References.Look(ref this.launcherFaction, "launcherFaction");
                Scribe_Defs.Look(ref this.weaponDef, "weaponDef");
                Scribe_Values.Look(ref this.particleColor, "particleColor", new Color(0.4f, 0.9f, 1f, 0.9f));
                Scribe_Values.Look(ref this.sparkColor, "sparkColor", new Color(0.8f, 0.95f, 1f, 1f));
                Scribe_Values.Look(ref this.particleScale, "particleScale", 0.9f);
                Scribe_Values.Look(ref this.particleIntervalTicks, "particleIntervalTicks", 6);
                if (Scribe.mode == LoadSaveMode.PostLoadInit && this.cells == null)
                {
                    this.cells = new List<IntVec3>();
                }
            }
        }
    }
}
