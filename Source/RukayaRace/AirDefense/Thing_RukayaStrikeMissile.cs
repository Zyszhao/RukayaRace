using RimWorld;
using RukayaRace.Projectiles;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    public class Thing_RukayaStrikeMissile : Thing
    {
        private const int MaxTicks = 600;
        private const float SAMClusterSpeed = 2.0f;
        private const float TacticalAntigrainSpeed = 2.5f;

        private static readonly Vector2 SAMClusterDrawSize = new Vector2(5.8f, 5.8f);
        private static readonly Vector2 TacticalDrawSize = new Vector2(2.7f, 2.7f);

        private static readonly Color SustainerOuterColor = new Color(1f, 0.48f, 0.08f, 0.96f);
        private static readonly Color SustainerCoreColor = new Color(1f, 0.94f, 0.80f, 1f);
        private static readonly Color SustainerGlowColor = new Color(1f, 0.50f, 0.10f, 0.60f);

        private static FleckDef cachedTrailSmokeDef;

        private Vector3 position;
        private IntVec3 targetCell = IntVec3.Invalid;
        private Vector3 direction = Vector3.back;
        private float angle = 180f;
        private RukayaInMapStrikeKind strikeKind;
        private Thing launcher;
        private int flightTicks;

        public override Vector3 DrawPos => position;
        public IntVec3 TargetCell => targetCell;
        public RukayaInMapStrikeKind StrikeKind => strikeKind;

        public void Initialize(IntVec3 destCell, Thing sourceLauncher, RukayaInMapStrikeKind kind, Map map)
        {
            targetCell = destCell;
            launcher = sourceLauncher;
            strikeKind = kind;
            flightTicks = 0;

            float sideOffset = Rand.RangeInclusive(12, 24) * (Rand.Bool ? 1f : -1f);
            float spawnX = Mathf.Clamp(destCell.x + sideOffset, 1.5f, map.Size.x - 1.5f);
            float spawnZ = map.Size.z - 1.5f;
            position = new Vector3(spawnX, AltitudeLayer.Skyfaller.AltitudeFor(), spawnZ);

            Vector3 destPos = destCell.ToVector3Shifted().WithY(position.y);
            Vector3 delta = destPos - position;
            delta.y = 0f;
            direction = delta.sqrMagnitude > 0.001f ? delta.normalized : Vector3.back;
            angle = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref position, "rukayaStrikePosition");
            Scribe_Values.Look(ref targetCell, "rukayaStrikeTargetCell", IntVec3.Invalid);
            Scribe_Values.Look(ref direction, "rukayaStrikeDirection", Vector3.back);
            Scribe_Values.Look(ref angle, "rukayaStrikeAngle", 180f);
            Scribe_Values.Look(ref strikeKind, "rukayaStrikeKind", RukayaInMapStrikeKind.SAMCluster);
            Scribe_References.Look(ref launcher, "rukayaStrikeLauncher");
            Scribe_Values.Look(ref flightTicks, "rukayaStrikeFlightTicks", 0);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
                position.y = AltitudeLayer.Skyfaller.AltitudeFor();
        }

        protected override void Tick()
        {
            base.Tick();
            flightTicks++;
            float speed = strikeKind == RukayaInMapStrikeKind.TacticalAntigrain ? TacticalAntigrainSpeed : SAMClusterSpeed;
            Vector3 targetPos = targetCell.ToVector3Shifted().WithY(position.y);
            Vector3 toTarget = targetPos - position;
            toTarget.y = 0f;
            float dist = toTarget.magnitude;

            if (!targetCell.IsValid || dist <= speed || flightTicks >= MaxTicks)
            {
                Detonate();
                Destroy(DestroyMode.Vanish);
                return;
            }

            position += direction * speed;
            if (position.InBounds(Map))
                Position = position.ToIntVec3();

            if (flightTicks % 2 == 0)
                EmitTrail();
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            if (strikeKind == RukayaInMapStrikeKind.TacticalAntigrain)
            {
                Vector3 nozzle = position - (rot * Vector3.forward) * (TacticalDrawSize.y * RukayaIskandarVisualUtility.MissileNozzleOffsetFraction);
                nozzle.y = position.y - 0.002f;
                RukayaRocketExhaustUtility.DrawPlume(
                    nozzle,
                    rot,
                    0.92f,
                    3.6f,
                    RukayaIskandarVisualUtility.IskandarOuterColor,
                    RukayaIskandarVisualUtility.IskandarCoreColor,
                    RukayaIskandarVisualUtility.IskandarGlowColor,
                    1.2f,
                    thingIDNumber ^ 0x88,
                    1f);
                RukayaIskandarVisualUtility.DrawMissile(position, angle, TacticalDrawSize, position.y);
            }
            else
            {
                Vector3 mainNozzle = RukayaSAMVisualUtility.LocalToWorld(position, rot, SAMClusterDrawSize,
                    RukayaSAMVisualUtility.MainSustainerNozzle);
                mainNozzle.y = position.y - 0.002f;
                RukayaRocketExhaustUtility.DrawPlume(
                    mainNozzle,
                    rot,
                    0.72f,
                    3.0f,
                    SustainerOuterColor,
                    SustainerCoreColor,
                    SustainerGlowColor,
                    1.1f,
                    thingIDNumber ^ 0x99,
                    1f);
                RukayaSAMVisualUtility.DrawMissile(position, angle, SAMClusterDrawSize, drawBoosters: false);
            }
        }

        private void Detonate()
        {
            Map map = Map;
            if (map == null || !targetCell.IsValid || !targetCell.InBounds(map))
                return;

            if (strikeKind == RukayaInMapStrikeKind.TacticalAntigrain)
            {
                DamageDef superBombDef = DefDatabase<DamageDef>.GetNamedSilentFail("BombSuper") ?? DamageDefOf.Bomb;
                SoundDef explodeSound = DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_GiantBomb");
                ThingDef craterDef = DefDatabase<ThingDef>.GetNamedSilentFail("CraterMedium");
                GenExplosion.DoExplosion(
                    center: targetCell,
                    map: map,
                    radius: 18f,
                    damType: superBombDef,
                    instigator: launcher,
                    damAmount: 800,
                    armorPenetration: 2.0f,
                    explosionSound: explodeSound,
                    chanceToStartFire: 0.35f,
                    damageFalloff: true,
                    screenShakeFactor: 3.5f,
                    preExplosionSpawnSingleThingDef: craterDef);

                EffecterDef giantFx = DefDatabase<EffecterDef>.GetNamedSilentFail("GiantExplosion");
                if (giantFx != null)
                {
                    Effecter effecter = giantFx.Spawn(targetCell, map);
                    effecter.Trigger(new TargetInfo(targetCell, map), new TargetInfo(targetCell, map));
                    effecter.Cleanup();
                }
            }
            else
            {
                DamageDef fragDef = DefDatabase<DamageDef>.GetNamedSilentFail("Rukaya_SAMFragBlast") ?? DamageDefOf.Bomb;
                SoundDef bombSound = DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_Bomb");
                GenExplosion.DoExplosion(
                    center: targetCell,
                    map: map,
                    radius: 2.8f,
                    damType: fragDef,
                    instigator: launcher,
                    damAmount: 28,
                    armorPenetration: 0.22f,
                    explosionSound: bombSound,
                    screenShakeFactor: 1.0f);

                map.GetComponent<MapComponent_RukayaSAMRaids>()?.ScheduleFragCluster(
                    targetCell, launcher, count: 14, radius: 8.5f, maxDelayTicks: 42);
            }
        }

        private void EmitTrail()
        {
            if (!position.InBounds(Map) || !position.ShouldSpawnMotesAt(Map))
                return;
            FleckDef smokeDef = cachedTrailSmokeDef
                ?? (cachedTrailSmokeDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_MissileSmokeTrail") ?? FleckDefOf.Smoke);
            if (smokeDef == null)
                return;

            Rand.PushState(unchecked(thingIDNumber * 643 ^ flightTicks));
            try
            {
                FleckCreationData smoke = FleckMaker.GetDataStatic(position, Map, smokeDef, Rand.Range(1.2f, 1.8f));
                smoke.rotationRate = Rand.Range(-20f, 20f);
                smoke.velocity = -direction * Rand.Range(0.9f, 1.5f);
                smoke.instanceColor = new Color(0.93f, 0.91f, 0.88f, 0.72f);
                Map.flecks.CreateFleck(smoke);
            }
            finally
            {
                Rand.PopState();
            }
        }
    }
}
