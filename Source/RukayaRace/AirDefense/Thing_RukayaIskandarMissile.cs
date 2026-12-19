using RimWorld;
using RukayaRace.Projectiles;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    public class Thing_RukayaIskandarMissile : Thing_RukayaSAMMissile
    {
        private const float PlumeLength = 3.4f;

        private bool hasSiloClip;
        private float siloClipWorldZ;

        public void ConfigureSiloClip(float clipWorldZ)
        {
            hasSiloClip = true;
            siloClipWorldZ = clipWorldZ;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref hasSiloClip, "rukayaIskandarHasSiloClip", false);
            Scribe_Values.Look(ref siloClipWorldZ, "rukayaIskandarSiloClipWorldZ", 0f);
        }

        protected override float SpeedAt(int tick) => Mathf.Min(0.22f + tick * 0.022f, 2.6f);

        protected override void Tick()
        {
            flightTicks++;
            position += direction * SpeedAt(flightTicks);
            if (!position.InBounds(Map) || flightTicks >= MaximumFlightTicks)
            {
                HandOffInMapStrikeIfNeeded();
                Destroy(DestroyMode.Vanish);
                return;
            }
            Position = position.ToIntVec3();

            if (flightTicks % 2 == 0)
                EmitContrail();
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            Vector2 size = def.graphicData.drawSize;
            Vector3 forward = rot * Vector3.forward;
            Vector3 nozzle = position - forward * (size.y * RukayaIskandarVisualUtility.MissileNozzleOffsetFraction);

            if (hasSiloClip && nozzle.z - PlumeLength < siloClipWorldZ)
            {
                float clippedPlumeY = AltitudeLayer.Building.AltitudeFor() + RukayaIskandarVisualUtility.ClippedPlumeAltOffset;
                RukayaIskandarVisualUtility.DrawClippedVerticalPlume(
                    nozzle,
                    siloClipWorldZ,
                    0.85f,
                    PlumeLength,
                    1f,
                    thingIDNumber ^ 0x77,
                    clippedPlumeY);
            }
            else
            {
                hasSiloClip = false;
                nozzle.y = position.y - 0.002f;
                RukayaRocketExhaustUtility.DrawPlume(
                    nozzle,
                    rot,
                    0.85f,
                    PlumeLength,
                    RukayaIskandarVisualUtility.IskandarOuterColor,
                    RukayaIskandarVisualUtility.IskandarCoreColor,
                    RukayaIskandarVisualUtility.IskandarGlowColor,
                    1.15f,
                    thingIDNumber ^ 0x77,
                    1f);
            }

            RukayaIskandarVisualUtility.DrawMissile(position, angle, size, position.y);
        }

        private void EmitContrail()
        {
            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            Vector2 size = def.graphicData.drawSize;
            Vector3 nozzle = position - (rot * Vector3.forward) * (size.y * RukayaIskandarVisualUtility.MissileNozzleOffsetFraction);
            if (!nozzle.InBounds(Map) || !nozzle.ShouldSpawnMotesAt(Map))
                return;

            FleckDef smokeDef = GetTrailSmokeDef();
            FleckDef orangeDef = GetUDMHSmokeDef();

            Rand.PushState(unchecked(thingIDNumber * 521 ^ flightTicks));
            try
            {
                if (smokeDef != null)
                {
                    FleckCreationData smoke = FleckMaker.GetDataStatic(nozzle, Map, smokeDef, Rand.Range(1.45f, 2.05f));
                    smoke.rotationRate = Rand.Range(-22f, 22f);
                    smoke.velocity = -direction * Rand.Range(1.3f, 2.0f)
                        + new Vector3(Rand.Range(-0.4f, 0.4f), 0f, Rand.Range(-0.4f, 0.4f));
                    smoke.instanceColor = new Color(0.95f, 0.92f, 0.87f, 0.82f);
                    Map.flecks.CreateFleck(smoke);
                }

                if (orangeDef != null && flightTicks <= 48 && flightTicks % 4 == 0)
                {
                    FleckCreationData wisp = FleckMaker.GetDataStatic(nozzle, Map, orangeDef, Rand.Range(1.2f, 1.75f));
                    wisp.rotationRate = Rand.Range(-24f, 24f);
                    wisp.velocity = -direction * Rand.Range(1.4f, 2.2f)
                        + new Vector3(Rand.Range(-0.5f, 0.5f), 0f, Rand.Range(-0.5f, 0.5f));
                    wisp.instanceColor = new Color(0.96f, 0.44f, 0.10f, 0.65f);
                    Map.flecks.CreateFleck(wisp);
                }
            }
            finally
            {
                Rand.PopState();
            }
        }
    }
}
