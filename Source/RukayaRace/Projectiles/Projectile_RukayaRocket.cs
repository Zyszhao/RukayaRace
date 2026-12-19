using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    public class Projectile_RukayaRocket : Projectile_Explosive
    {
        private int flightTicks;

        protected override void TickInterval(int delta)
        {
            if (Spawned && !landed && Map != null)
            {
                flightTicks += delta;
                Vector3 visualPos = ComputeArcedVisualPosition(DrawPos, origin, destination, def, DistanceCoveredFractionArc);
                RukayaRocketExhaustUtility.TryEmitTrailSmoke(visualPos, ExactRotation, def, Map, thingIDNumber, flightTicks);
            }
            base.TickInterval(delta);
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!landed)
            {
                Vector3 visualPos = ComputeArcedVisualPosition(drawLoc, origin, destination, def, DistanceCoveredFractionArc);
                RukayaRocketExhaustUtility.DrawForDef(visualPos, ExactRotation, def, thingIDNumber);
            }
            base.DrawAt(drawLoc, flip);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref flightTicks, "rukayaRocketFlightTicks", 0);
        }

        internal static Vector3 ComputeArcedVisualPosition(Vector3 drawLoc, Vector3 origin, Vector3 destination,
            ThingDef projectileDef, float arcFraction)
        {
            float arc = projectileDef?.projectile?.arcHeightFactor ?? 0f;
            if (arc == 0f)
                return drawLoc;
            float distSq = (destination - origin).MagnitudeHorizontalSquared();
            if (arc * arc > distSq * 0.04f)
                arc = Mathf.Sqrt(distSq) * 0.2f;
            return drawLoc + Vector3.forward * (arc * GenMath.InverseParabola(arcFraction));
        }
    }

    [StaticConstructorOnStartup]
    internal static class RukayaRocketExhaustUtility
    {
        private static readonly Material PlumeMaterial =
            MaterialPool.MatFrom("Rukaya/FX/Rukaya_ExhaustPlume", ShaderDatabase.MoteGlow);
        private static readonly Material CoreMaterial =
            MaterialPool.MatFrom("Rukaya/FX/Rukaya_ExhaustCore", ShaderDatabase.MoteGlow);
        private static readonly Material GlowMaterial =
            MaterialPool.MatFrom("Things/Mote/LightningGlow", ShaderDatabase.MoteGlow);
        private static readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
        private static readonly RukayaRocketExhaustExtension DefaultProfile = new RukayaRocketExhaustExtension();
        private static FleckDef cachedTrailSmokeDef;

        internal static Vector3 NozzlePosition(Vector3 position, Quaternion rotation, float canvasSize,
            float nozzleOffsetFraction = 0.4f)
        {
            return position - rotation * Vector3.forward * (canvasSize * nozzleOffsetFraction);
        }

        internal static void Draw(Vector3 position, Quaternion rotation, float canvasSize, float exhaustScale = 1f)
        {
            Vector3 nozzle = NozzlePosition(position, rotation, canvasSize, 0.4f);
            nozzle.y -= 0.002f;
            DrawPlume(
                nozzle,
                rotation,
                0.38f * exhaustScale,
                0.95f * exhaustScale,
                DefaultProfile.outerColor,
                DefaultProfile.coreColor,
                DefaultProfile.glowColor,
                DefaultProfile.glowScale,
                0,
                1f);
        }

        internal static void DrawForDef(Vector3 visualPosition, Quaternion rotation, ThingDef projectileDef,
            int seed = 0, float altitudeOffset = -0.002f, bool requireExtension = false)
        {
            if (projectileDef?.graphicData == null)
                return;
            RukayaRocketExhaustExtension ext = projectileDef.GetModExtension<RukayaRocketExhaustExtension>();
            if (ext == null)
            {
                if (requireExtension)
                    return;
                ext = DefaultProfile;
            }

            Vector3 nozzle = NozzlePosition(visualPosition, rotation, projectileDef.graphicData.drawSize.y,
                ext.nozzleOffsetFraction);
            nozzle.y += altitudeOffset;
            DrawPlume(
                nozzle,
                rotation,
                ext.plumeWidth,
                ext.plumeLength,
                ext.outerColor,
                ext.coreColor,
                ext.glowColor,
                ext.glowScale,
                seed,
                1f);
        }

        internal static void DrawPlume(Vector3 nozzle, Quaternion rotation, float width, float length,
            Color outerColor, Color coreColor, Color glowColor, float glowScale = 1f, int seed = 0, float intensity = 1f)
        {
            if (intensity <= 0.01f || width <= 0.001f || length <= 0.001f)
                return;

            float t = Find.TickManager.TicksGame + (seed & 0x3FF) * 0.37f;
            float flicker = 0.90f + 0.08f * Mathf.Sin(t * 2.1f) + 0.05f * Mathf.Sin(t * 4.7f + 1.3f);
            float widthFlicker = 0.94f + 0.06f * Mathf.Sin(t * 3.3f + 0.7f);

            float effLength = length * flicker;
            float effWidth = width * widthFlicker;
            Vector3 forward = rotation * Vector3.forward;

            // Pass 1: Soft nozzle glow halo
            Color gColor = glowColor;
            gColor.a *= intensity;
            Vector3 glowPos = nozzle - forward * (length * 0.22f);
            glowPos.y = nozzle.y - 0.0005f;
            DrawLayer(glowPos, rotation, width * 1.45f * glowScale, length * 0.78f * glowScale, gColor, GlowMaterial);

            // Pass 2: Outer tapered supersonic plume with shock diamonds
            Color oColor = outerColor;
            oColor.a *= intensity;
            Vector3 outerPos = nozzle - forward * (effLength * 0.5f);
            outerPos.y = nozzle.y + 0.0002f;
            DrawLayer(outerPos, rotation, effWidth, effLength, oColor, PlumeMaterial);

            // Pass 3: Incandescent inner core lance
            Color cColor = coreColor;
            cColor.a *= intensity;
            Vector3 corePos = nozzle - forward * (effLength * 0.46f);
            corePos.y = nozzle.y + 0.0004f;
            DrawLayer(corePos, rotation, effWidth * 0.78f, effLength * 0.92f, cColor, CoreMaterial);
        }

        internal static void TryEmitTrailSmoke(Vector3 visualPosition, Quaternion rotation, ThingDef projectileDef,
            Map map, int seed, int tickCounter)
        {
            if (map == null || projectileDef?.graphicData == null)
                return;
            RukayaRocketExhaustExtension ext = projectileDef.GetModExtension<RukayaRocketExhaustExtension>();
            if (ext == null || ext.smokeSize <= 0f)
                return;
            int interval = Mathf.Max(1, ext.smokeIntervalTicks);
            if (tickCounter % interval != 0)
                return;

            Vector3 nozzle = NozzlePosition(visualPosition, rotation, projectileDef.graphicData.drawSize.y,
                ext.nozzleOffsetFraction);
            if (!nozzle.InBounds(map) || !nozzle.ShouldSpawnMotesAt(map))
                return;

            FleckDef smokeDef = cachedTrailSmokeDef
                ?? (cachedTrailSmokeDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_MissileSmokeTrail") ?? FleckDefOf.Smoke);
            if (smokeDef == null)
                return;

            float pulse = Mathf.Sin(tickCounter * 1.9f + seed);
            Vector3 backward = -(rotation * Vector3.forward);
            Rand.PushState(unchecked(seed * 397 ^ tickCounter));
            try
            {
                FleckCreationData data = FleckMaker.GetDataStatic(nozzle, map, smokeDef, ext.smokeSize + pulse * 0.08f);
                data.rotationRate = pulse * 22f;
                data.velocity = backward * 0.8f + new Vector3(Rand.Range(-0.18f, 0.18f), 0f, Rand.Range(-0.18f, 0.18f));
                data.instanceColor = new Color(0.92f, 0.90f, 0.88f, 0.65f);
                map.flecks.CreateFleck(data);
            }
            finally
            {
                Rand.PopState();
            }
        }

        private static void DrawLayer(Vector3 position, Quaternion rotation, float width, float length, Color color,
            Material material)
        {
            Properties.SetColor(ShaderPropertyIDs.Color, color);
            Matrix4x4 matrix = Matrix4x4.TRS(position, rotation, new Vector3(width, 1f, length));
            Graphics.DrawMesh(MeshPool.plane10, matrix, material, 0, null, 0, Properties);
        }
    }
}
