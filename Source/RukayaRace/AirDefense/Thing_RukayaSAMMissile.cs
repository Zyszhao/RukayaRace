using RimWorld;
using RimWorld.Planet;
using RukayaRace.Projectiles;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    public class Thing_RukayaSAMMissile : Thing
    {
        protected const int MaximumFlightTicks = 600;
        private const int BoosterBurnoutStartTick = 64;
        private const int MainIgnitionStartTick = 67;
        private const int BoosterSeparationTick = 72;
        private const int UDMHPeakEndTick = 84;
        private const int MainIgnitionBurstEndTick = 96;

        private static readonly Color BoosterOuterColor = new Color(1f, 0.44f, 0.06f, 0.94f);
        private static readonly Color BoosterCoreColor = new Color(1f, 0.97f, 0.78f, 1f);
        private static readonly Color BoosterGlowColor = new Color(1f, 0.56f, 0.14f, 0.56f);

        private static readonly Color SustainerOuterColor = new Color(1f, 0.48f, 0.08f, 0.96f);
        private static readonly Color SustainerCoreColor = new Color(1f, 0.94f, 0.80f, 1f);
        private static readonly Color SustainerGlowColor = new Color(1f, 0.50f, 0.10f, 0.60f);

        private static readonly Color UDMHOrangePrimary = new Color(0.95f, 0.36f, 0.06f, 0.92f);
        private static readonly Color UDMHOrangeDeep = new Color(0.84f, 0.25f, 0.04f, 0.88f);

        private static FleckDef cachedUDMHSmokeDef;
        private static FleckDef cachedTrailSmokeDef;
        private static FleckDef cachedIgnitionFlashDef;

        protected Vector3 position;
        protected Vector3 direction;
        protected float angle;
        protected int flightTicks;
        private bool boostersSeparated;

        protected bool hasInMapTarget;
        protected IntVec3 inMapTargetCell = IntVec3.Invalid;
        protected Thing inMapLauncher;
        protected RukayaInMapStrikeKind inMapStrikeKind;
        protected int inMapDescentDelayTicks;

        protected bool hasWorldTarget;
        protected PlanetTile worldOriginTile = PlanetTile.Invalid;
        protected PlanetTile worldTargetTile = PlanetTile.Invalid;
        protected int worldTravelTicks = 60;
        protected float worldStrikeDamage = 100f;
        protected int worldGoodwillPenalty = -60;
        protected float worldPreviewRadius = 18f;
        protected int worldTargetObjectId = -1;

        public override Vector3 DrawPos => position;

        // The arrival scheduler uses the same steps as Tick, independent of camera position.
        public int RemainingFlightTicks
        {
            get
            {
                Vector3 projected = position;
                for (int ticks = 1; ticks <= MaximumFlightTicks - flightTicks; ticks++)
                {
                    projected += direction * SpeedAt(flightTicks + ticks);
                    if (!projected.InBounds(Map))
                        return ticks;
                }
                return Mathf.Max(1, MaximumFlightTicks - flightTicks);
            }
        }

        public void Initialize(Vector3 origin, Vector3 flightDirection, float drawAngle)
        {
            position = origin.WithY(AltitudeLayer.Skyfaller.AltitudeFor());
            direction = flightDirection.normalized;
            angle = drawAngle;
            boostersSeparated = false;
        }

        public void ConfigureInMapStrike(IntVec3 targetCell, Thing launcher, RukayaInMapStrikeKind strikeKind, int descentDelayTicks)
        {
            hasInMapTarget = true;
            hasWorldTarget = false;
            inMapTargetCell = targetCell;
            inMapLauncher = launcher;
            inMapStrikeKind = strikeKind;
            inMapDescentDelayTicks = Mathf.Max(1, descentDelayTicks);
        }

        public void ConfigureWorldStrike(
            PlanetTile originTile,
            PlanetTile destTile,
            int travelTicks,
            Thing launcher,
            RukayaInMapStrikeKind strikeKind,
            float damage,
            int goodwillPenalty,
            float previewRadius,
            int targetWorldObjectId)
        {
            hasWorldTarget = true;
            hasInMapTarget = false;
            worldOriginTile = originTile;
            worldTargetTile = destTile;
            worldTravelTicks = Mathf.Max(15, travelTicks);
            inMapLauncher = launcher;
            inMapStrikeKind = strikeKind;
            worldStrikeDamage = damage;
            worldGoodwillPenalty = goodwillPenalty;
            worldPreviewRadius = previewRadius;
            worldTargetObjectId = targetWorldObjectId;
        }

        protected void HandOffInMapStrikeIfNeeded()
        {
            if (hasWorldTarget && worldTargetTile.Valid)
            {
                PlanetTile origin = worldOriginTile.Valid ? worldOriginTile : (Map != null ? Map.Tile : PlanetTile.Invalid);
                RukayaWorldStrikeUtility.SpawnWorldMissile(
                    origin,
                    worldTargetTile,
                    worldTravelTicks,
                    inMapStrikeKind,
                    worldStrikeDamage,
                    worldGoodwillPenalty,
                    worldPreviewRadius,
                    worldTargetObjectId,
                    inMapLauncher);
                hasWorldTarget = false;
                return;
            }

            if (hasInMapTarget && inMapTargetCell.IsValid && Map != null)
            {
                Map.GetComponent<MapComponent_RukayaSAMRaids>()?.EnqueueInMapStrike(
                    inMapTargetCell, inMapLauncher, inMapStrikeKind, inMapDescentDelayTicks);
                hasInMapTarget = false;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref position, "rukayaSAMMissilePosition");
            Scribe_Values.Look(ref direction, "rukayaSAMMissileDirection");
            Scribe_Values.Look(ref angle, "rukayaSAMMissileAngle");
            Scribe_Values.Look(ref flightTicks, "rukayaSAMMissileFlightTicks");
            Scribe_Values.Look(ref boostersSeparated, "rukayaSAMBoostersSeparated", false);
            Scribe_Values.Look(ref hasInMapTarget, "rukayaSAMHasInMapTarget", false);
            Scribe_Values.Look(ref inMapTargetCell, "rukayaSAMInMapTargetCell", IntVec3.Invalid);
            Scribe_References.Look(ref inMapLauncher, "rukayaSAMInMapLauncher");
            Scribe_Values.Look(ref inMapStrikeKind, "rukayaSAMInMapStrikeKind", RukayaInMapStrikeKind.SAMCluster);
            Scribe_Values.Look(ref inMapDescentDelayTicks, "rukayaSAMInMapDescentDelay", 90);
            Scribe_Values.Look(ref hasWorldTarget, "rukayaSAMHasWorldTarget", false);
            Scribe_Values.Look(ref worldOriginTile, "rukayaSAMWorldOriginTile", PlanetTile.Invalid);
            Scribe_Values.Look(ref worldTargetTile, "rukayaSAMWorldTargetTile", PlanetTile.Invalid);
            Scribe_Values.Look(ref worldTravelTicks, "rukayaSAMWorldTravelTicks", 60);
            Scribe_Values.Look(ref worldStrikeDamage, "rukayaSAMWorldStrikeDamage", 100f);
            Scribe_Values.Look(ref worldGoodwillPenalty, "rukayaSAMWorldGoodwillPenalty", -60);
            Scribe_Values.Look(ref worldPreviewRadius, "rukayaSAMWorldPreviewRadius", 18f);
            Scribe_Values.Look(ref worldTargetObjectId, "rukayaSAMWorldTargetObjectId", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                position.y = AltitudeLayer.Skyfaller.AltitudeFor();
                if (flightTicks >= BoosterSeparationTick)
                    boostersSeparated = true;
            }
        }

        protected override void Tick()
        {
            base.Tick();
            flightTicks++;
            position += direction * SpeedAt(flightTicks);
            if (!position.InBounds(Map) || flightTicks >= MaximumFlightTicks)
            {
                HandOffInMapStrikeIfNeeded();
                Destroy(DestroyMode.Vanish);
                return;
            }
            Position = position.ToIntVec3();

            if (!boostersSeparated && flightTicks >= BoosterSeparationTick)
            {
                boostersSeparated = true;
                Map.GetComponent<MapComponent_RukayaSAMBoosterVFX>()?.SpawnBoosterSeparation(
                    position, direction, angle, SpeedAt(flightTicks), def.graphicData.drawSize, thingIDNumber);
                EmitSeparationBurst();
            }

            if (flightTicks < BoosterSeparationTick)
            {
                if (flightTicks % 2 == 0)
                    EmitBoosterSmoke();
            }

            if (flightTicks >= MainIgnitionStartTick && flightTicks <= MainIgnitionBurstEndTick)
            {
                EmitUDMHIgnitionSmoke();
            }
            else if (flightTicks > MainIgnitionBurstEndTick && flightTicks % 2 == 0)
            {
                EmitUDMHCruiseSmoke();
            }
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            Vector2 size = def.graphicData.drawSize;

            // Solid booster plumes (drawn before missile body so nozzles cap them cleanly)
            if (!boostersSeparated)
            {
                float boosterIntensity = flightTicks < BoosterBurnoutStartTick
                    ? 1f
                    : Mathf.Lerp(1f, 0.35f, (float)(flightTicks - BoosterBurnoutStartTick) / (BoosterSeparationTick - BoosterBurnoutStartTick));

                DrawBoosterPlume(rot, size, RukayaSAMVisualUtility.LeftBoosterNozzle,
                    -RukayaSAMVisualUtility.SideBoosterNozzleCantDeg, RukayaSAMVisualUtility.SideBoosterAltitudeOffset - 0.001f,
                    boosterIntensity, thingIDNumber ^ 0x11);
                DrawBoosterPlume(rot, size, RukayaSAMVisualUtility.RightBoosterNozzle,
                    RukayaSAMVisualUtility.SideBoosterNozzleCantDeg, RukayaSAMVisualUtility.SideBoosterAltitudeOffset - 0.001f,
                    boosterIntensity, thingIDNumber ^ 0x22);
                DrawBoosterPlume(rot, size, RukayaSAMVisualUtility.CenterBoosterNozzle,
                    0f, RukayaSAMVisualUtility.CenterBoosterAltitudeOffset - 0.001f,
                    boosterIntensity, thingIDNumber ^ 0x33);
            }

            // Main liquid-fuel sustainer plume (ramps up smoothly during hypergolic ignition)
            if (flightTicks >= MainIgnitionStartTick)
            {
                float sustainerIntensity = Mathf.Clamp01((flightTicks - MainIgnitionStartTick + 1) / 6f);
                Vector3 mainNozzle = RukayaSAMVisualUtility.LocalToWorld(position, rot, size,
                    RukayaSAMVisualUtility.MainSustainerNozzle);
                mainNozzle.y = position.y - 0.002f;
                RukayaRocketExhaustUtility.DrawPlume(
                    mainNozzle,
                    rot,
                    0.86f,
                    3.8f * sustainerIntensity,
                    SustainerOuterColor,
                    SustainerCoreColor,
                    SustainerGlowColor,
                    1.15f,
                    thingIDNumber ^ 0x44,
                    sustainerIntensity);
            }

            RukayaSAMVisualUtility.DrawMissile(position, angle, size, drawBoosters: !boostersSeparated);
        }

        private void DrawBoosterPlume(Quaternion missileRot, Vector2 size, Vector3 localNozzle, float cantDeg,
            float yOffset, float intensity, int seed)
        {
            Vector3 nozzle = RukayaSAMVisualUtility.LocalToWorld(position, missileRot, size, localNozzle);
            nozzle.y = position.y + yOffset;
            Quaternion plumeRot = cantDeg != 0f ? missileRot * Quaternion.Euler(0f, cantDeg, 0f) : missileRot;
            RukayaRocketExhaustUtility.DrawPlume(
                nozzle,
                plumeRot,
                0.72f,
                2.6f * intensity,
                BoosterOuterColor,
                BoosterCoreColor,
                BoosterGlowColor,
                1.0f,
                seed,
                intensity);
        }

        protected virtual float SpeedAt(int tick) => Mathf.Min(0.2f + tick * 0.012f, 2.4f);

        private void EmitBoosterSmoke()
        {
            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            Vector2 size = def.graphicData.drawSize;
            FleckDef smokeDef = GetTrailSmokeDef();
            if (smokeDef == null)
                return;

            // Isolate RNG completely so visual flecks never disturb game simulation state.
            Rand.PushState(unchecked(thingIDNumber * 397 ^ flightTicks));
            try
            {
                Vector3[] nozzles =
                {
                    RukayaSAMVisualUtility.LocalToWorld(position, rot, size, RukayaSAMVisualUtility.LeftBoosterNozzle),
                    RukayaSAMVisualUtility.LocalToWorld(position, rot, size, RukayaSAMVisualUtility.RightBoosterNozzle),
                    RukayaSAMVisualUtility.LocalToWorld(position, rot, size, RukayaSAMVisualUtility.CenterBoosterNozzle)
                };
                for (int i = 0; i < nozzles.Length; i++)
                {
                    Vector3 p = nozzles[i];
                    if (!p.InBounds(Map) || !p.ShouldSpawnMotesAt(Map))
                        continue;
                    FleckCreationData smoke = FleckMaker.GetDataStatic(p, Map, smokeDef, Rand.Range(1.3f, 1.85f));
                    smoke.rotationRate = Rand.Range(-22f, 22f);
                    smoke.velocity = -direction * Rand.Range(1.1f, 1.7f)
                        + new Vector3(Rand.Range(-0.35f, 0.35f), 0f, Rand.Range(-0.35f, 0.35f));
                    smoke.instanceColor = new Color(0.92f, 0.91f, 0.89f, 0.78f);
                    Map.flecks.CreateFleck(smoke);
                }
            }
            finally
            {
                Rand.PopState();
            }
        }

        private void EmitSeparationBurst()
        {
            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            Vector2 size = def.graphicData.drawSize;
            FleckDef smokeDef = GetTrailSmokeDef();
            FleckDef flashDef = GetIgnitionFlashDef();

            Rand.PushState(unchecked(thingIDNumber * 613 ^ flightTicks));
            try
            {
                Vector3[] pivots =
                {
                    RukayaSAMVisualUtility.LocalToWorld(position, rot, size, RukayaSAMVisualUtility.LeftBoosterPivot),
                    RukayaSAMVisualUtility.LocalToWorld(position, rot, size, RukayaSAMVisualUtility.RightBoosterPivot),
                    RukayaSAMVisualUtility.LocalToWorld(position, rot, size, RukayaSAMVisualUtility.CenterBoosterPivot)
                };
                for (int i = 0; i < pivots.Length; i++)
                {
                    Vector3 p = pivots[i];
                    if (!p.InBounds(Map) || !p.ShouldSpawnMotesAt(Map))
                        continue;
                    if (smokeDef != null)
                    {
                        FleckCreationData puff = FleckMaker.GetDataStatic(p, Map, smokeDef, Rand.Range(1.5f, 2.2f));
                        puff.rotationRate = Rand.Range(-30f, 30f);
                        puff.velocity = new Vector3(Rand.Range(-1.2f, 1.2f), 0f, Rand.Range(-1.2f, 1.2f));
                        puff.instanceColor = new Color(0.95f, 0.92f, 0.88f, 0.85f);
                        Map.flecks.CreateFleck(puff);
                    }
                    if (flashDef != null)
                    {
                        FleckCreationData flash = FleckMaker.GetDataStatic(p, Map, flashDef, 1.4f);
                        flash.instanceColor = new Color(1f, 0.72f, 0.28f, 0.9f);
                        Map.flecks.CreateFleck(flash);
                    }
                }
            }
            finally
            {
                Rand.PopState();
            }
        }

        private void EmitUDMHIgnitionSmoke()
        {
            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            Vector2 size = def.graphicData.drawSize;
            Vector3 mainNozzle = RukayaSAMVisualUtility.LocalToWorld(position, rot, size,
                RukayaSAMVisualUtility.MainSustainerNozzle);
            if (!mainNozzle.InBounds(Map) || !mainNozzle.ShouldSpawnMotesAt(Map))
                return;

            FleckDef orangeSmokeDef = GetUDMHSmokeDef();
            FleckDef flashDef = GetIgnitionFlashDef();
            bool peakPhase = flightTicks <= UDMHPeakEndTick;

            Rand.PushState(unchecked(thingIDNumber * 821 ^ flightTicks));
            try
            {
                if (orangeSmokeDef != null)
                {
                    int cloudCount = peakPhase ? 2 : 1;
                    for (int i = 0; i < cloudCount; i++)
                    {
                        Vector3 offset = new Vector3(Rand.Range(-0.45f, 0.45f), 0f, Rand.Range(-0.45f, 0.45f));
                        float scale = peakPhase ? Rand.Range(2.1f, 3.3f) : Rand.Range(1.6f, 2.4f);
                        FleckCreationData smoke = FleckMaker.GetDataStatic(mainNozzle + offset, Map, orangeSmokeDef, scale);
                        smoke.rotationRate = Rand.Range(-28f, 28f);
                        smoke.velocity = -direction * Rand.Range(1.5f, 2.3f)
                            + new Vector3(Rand.Range(-0.9f, 0.9f), 0f, Rand.Range(-0.9f, 0.9f));
                        Color baseTint = (i == 0) ? UDMHOrangePrimary : UDMHOrangeDeep;
                        if (!peakPhase)
                            baseTint.a = Rand.Range(0.78f, 0.85f);
                        smoke.instanceColor = baseTint;
                        Map.flecks.CreateFleck(smoke);
                    }
                }

                if (flashDef != null && flightTicks >= MainIgnitionStartTick + 1 && flightTicks <= MainIgnitionStartTick + 8)
                {
                    FleckCreationData flash = FleckMaker.GetDataStatic(mainNozzle, Map, flashDef, Rand.Range(1.8f, 2.6f));
                    flash.instanceColor = new Color(1f, 0.56f, 0.14f, 0.88f);
                    Map.flecks.CreateFleck(flash);
                }
            }
            finally
            {
                Rand.PopState();
            }
        }

        private void EmitUDMHCruiseSmoke()
        {
            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            Vector2 size = def.graphicData.drawSize;
            Vector3 mainNozzle = RukayaSAMVisualUtility.LocalToWorld(position, rot, size,
                RukayaSAMVisualUtility.MainSustainerNozzle);
            if (!mainNozzle.InBounds(Map) || !mainNozzle.ShouldSpawnMotesAt(Map))
                return;

            FleckDef orangeSmokeDef = GetUDMHSmokeDef();
            if (orangeSmokeDef == null)
                return;

            Rand.PushState(unchecked(thingIDNumber * 977 ^ flightTicks));
            try
            {
                FleckCreationData smoke = FleckMaker.GetDataStatic(mainNozzle, Map, orangeSmokeDef, Rand.Range(1.2f, 1.6f));
                smoke.rotationRate = Rand.Range(-18f, 18f);
                smoke.velocity = -direction * Rand.Range(1.2f, 1.6f)
                    + new Vector3(Rand.Range(-0.35f, 0.35f), 0f, Rand.Range(-0.35f, 0.35f));
                smoke.instanceColor = new Color(0.92f, 0.42f, 0.12f, Rand.Range(0.45f, 0.58f));
                Map.flecks.CreateFleck(smoke);
            }
            finally
            {
                Rand.PopState();
            }
        }

        protected static FleckDef GetUDMHSmokeDef()
        {
            return cachedUDMHSmokeDef
                ?? (cachedUDMHSmokeDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_UDMHOrangeSmoke") ?? FleckDefOf.Smoke);
        }

        protected static FleckDef GetTrailSmokeDef()
        {
            return cachedTrailSmokeDef
                ?? (cachedTrailSmokeDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_MissileSmokeTrail") ?? FleckDefOf.Smoke);
        }

        protected static FleckDef GetIgnitionFlashDef()
        {
            return cachedIgnitionFlashDef
                ?? (cachedIgnitionFlashDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_MissileIgnitionFlash") ?? FleckDefOf.FireGlow);
        }
    }
}
