using RimWorld;
using RukayaRace.Projectiles;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    [StaticConstructorOnStartup]
    internal static class RukayaIskandarVisualUtility
    {
        private const string BasePath = "Rukaya/Building/Rukaya_Iskandar/";
        private const int SliceSteps = 128;

        // Measured on 512x512 silo canvases with drawSize = (6.56, 6.56).
        // SiloCap is the lower-half pit overlay mask; SiloClosure is the sliding armored hatch.
        internal static readonly Vector2 SiloDrawSize = new Vector2(6.56f, 6.56f);
        internal static readonly Vector2 MissileDrawSize = new Vector2(2.70f, 2.70f);
        internal const float MissileNozzleOffsetFraction = 0.46f;

        internal static readonly Vector3 PitCenterOffset = new Vector3(-0.0064f, 0f, 0.3972f);
        internal const float ClipLocalZ = -0.0256f;
        internal const float PitTopLocalZ = 0.7175f;
        internal const float HatchSlideMaxX = 1.384f;

        internal static readonly Vector3 WestVentOffset = new Vector3(-1.409f, 0f, -0.051f);
        internal static readonly Vector3 EastVentOffset = new Vector3(1.409f, 0f, -0.051f);
        internal static readonly Vector3 SouthVentOffset = new Vector3(0f, 0f, -1.256f);
        // Symmetrical hidden north trench mouth behind the top bunker wall (canvas px = 256, 136).
        internal static readonly Vector3 NorthVentOffset = new Vector3(0f, 0f, 1.538f);

        // Altitude offsets above AltitudeLayer.Building.AltitudeFor()
        // Keep all silo/vent plumes strictly below SiloCap (0.028) and SiloClosure (0.040)
        // so Cutout depth writes occlude them cleanly behind the bunker mask and sliding hatch.
        // North vent plume sits below the base silo (0.000) so the bunker occludes its hidden mouth.
        internal const float NorthVentPlumeAltOffset = -0.004f;
        internal const float PitGlowAltOffset = 0.008f;
        internal const float ClippedPlumeAltOffset = 0.012f;
        internal const float ClippedMissileAltOffset = 0.016f;
        internal const float VentPlumeAltOffset = 0.020f;
        internal const float SiloCapAltOffset = 0.028f;
        internal const float SiloClosureAltOffset = 0.040f;

        internal static readonly Color IskandarOuterColor = new Color(1f, 0.46f, 0.06f, 0.95f);
        internal static readonly Color IskandarCoreColor = new Color(1f, 0.96f, 0.78f, 1f);
        internal static readonly Color IskandarGlowColor = new Color(1f, 0.54f, 0.12f, 0.62f);

        private static readonly Color PitGlowColor = new Color(1f, 0.58f, 0.16f, 0.78f);
        private static readonly Color VentSmokeWarmColor = new Color(0.95f, 0.92f, 0.87f, 0.82f);
        private static readonly Color VentFireOrangePrimary = new Color(0.98f, 0.45f, 0.10f, 0.85f);
        private static readonly Color VentFireOrangeDeep = new Color(0.88f, 0.30f, 0.06f, 0.78f);

        private static readonly Material SiloCapMat = MaterialPool.MatFrom(BasePath + "Rukaya_Iskandar_SiloCap", ShaderDatabase.Cutout);
        private static readonly Material SiloClosureMat = MaterialPool.MatFrom(BasePath + "Rukaya_Iskandar_SiloClosure", ShaderDatabase.Cutout);
        private static readonly Material MissileMat = MaterialPool.MatFrom(BasePath + "Rukaya_Iskandar_Missile", ShaderDatabase.Cutout);
        private static readonly Material PitGlowMat = MaterialPool.MatFrom("Things/Mote/FireGlow", ShaderDatabase.MoteGlow);

        private static readonly Mesh[] SliceMeshes = BuildSliceMeshes();
        private static readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();

        private static FleckDef cachedTrailSmokeDef;
        private static FleckDef cachedOrangeSmokeDef;

        private static Mesh[] BuildSliceMeshes()
        {
            Mesh[] meshes = new Mesh[SliceSteps + 1];
            for (int i = 1; i <= SliceSteps; i++)
            {
                float f = i / (float)SliceSteps;
                float vMin = 1f - f;
                float zMin = 0.5f - f;

                Vector3[] vertices =
                {
                    new Vector3(-0.5f, 0f, zMin),
                    new Vector3(-0.5f, 0f, 0.5f),
                    new Vector3(0.5f, 0f, 0.5f),
                    new Vector3(0.5f, 0f, zMin)
                };
                Vector2[] uvs =
                {
                    new Vector2(0f, vMin),
                    new Vector2(0f, 1f),
                    new Vector2(1f, 1f),
                    new Vector2(1f, vMin)
                };
                int[] triangles = { 0, 1, 2, 0, 2, 3 };

                Mesh mesh = new Mesh();
                mesh.name = $"RukayaIskandarSlice_{i}";
                mesh.vertices = vertices;
                mesh.uv = uvs;
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                meshes[i] = mesh;
            }
            return meshes;
        }

        internal static void DrawSiloCap(Vector3 baseCenter, Vector2 siloDrawSize)
        {
            float y = AltitudeLayer.Building.AltitudeFor() + SiloCapAltOffset;
            Vector3 pos = new Vector3(baseCenter.x, y, baseCenter.z);
            Vector3 scale = new Vector3(siloDrawSize.x, 1f, siloDrawSize.y);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos, Quaternion.identity, scale), SiloCapMat, 0);
        }

        internal static void DrawSiloClosure(Vector3 baseCenter, Vector2 siloDrawSize, float openFraction)
        {
            float y = AltitudeLayer.Building.AltitudeFor() + SiloClosureAltOffset;
            float slideX = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(openFraction)) * HatchSlideMaxX;
            Vector3 pos = new Vector3(baseCenter.x + slideX, y, baseCenter.z);
            Vector3 scale = new Vector3(siloDrawSize.x, 1f, siloDrawSize.y);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos, Quaternion.identity, scale), SiloClosureMat, 0);
        }

        internal static void DrawMissile(Vector3 missileCenter, float angle, Vector2 missileDrawSize, float yAltitude)
        {
            Vector3 pos = new Vector3(missileCenter.x, yAltitude, missileCenter.z);
            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            Vector3 scale = new Vector3(missileDrawSize.x, 1f, missileDrawSize.y);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos, rot, scale), MissileMat, 0);
        }

        internal static void DrawClippedMissile(Vector3 missileCenter, Vector2 missileDrawSize, float clipWorldZ, float yAltitude)
        {
            float topZ = missileCenter.z + missileDrawSize.y * 0.5f;
            if (topZ <= clipWorldZ)
                return;
            float visibleFrac = Mathf.Clamp01((topZ - clipWorldZ) / missileDrawSize.y);
            int idx = Mathf.Clamp(Mathf.RoundToInt(visibleFrac * SliceSteps), 1, SliceSteps);
            Mesh slice = SliceMeshes[idx];
            if (slice == null)
                return;

            Vector3 pos = new Vector3(missileCenter.x, yAltitude, missileCenter.z);
            Vector3 scale = new Vector3(missileDrawSize.x, 1f, missileDrawSize.y);
            Graphics.DrawMesh(slice, Matrix4x4.TRS(pos, Quaternion.identity, scale), MissileMat, 0);
        }

        internal static void DrawClippedVerticalPlume(Vector3 nozzleWorld, float clipWorldZ, float width, float fullLength,
            float intensity, int seed, float yAltitude)
        {
            if (intensity <= 0.01f)
                return;
            float availableLen = Mathf.Min(fullLength, nozzleWorld.z - clipWorldZ);
            if (availableLen <= 0.05f)
                return;

            Vector3 drawNozzle = new Vector3(nozzleWorld.x, yAltitude, nozzleWorld.z);
            RukayaRocketExhaustUtility.DrawPlume(
                drawNozzle,
                Quaternion.identity,
                width,
                availableLen,
                IskandarOuterColor,
                IskandarCoreColor,
                IskandarGlowColor,
                1.0f,
                seed,
                intensity);
        }

        internal static void DrawFlameTrenchVents(Vector3 baseCenter, float intensity, int seed)
        {
            if (intensity <= 0.01f)
                return;

            float baseAlt = AltitudeLayer.Building.AltitudeFor();

            // Pit internal ignition glow
            float flicker = 0.90f + 0.10f * Mathf.Sin((Find.TickManager.TicksGame + (seed & 0xFF)) * 2.4f);
            Color glow = PitGlowColor;
            glow.a *= intensity * flicker;
            Vector3 pitPos = new Vector3(
                baseCenter.x + PitCenterOffset.x,
                baseAlt + PitGlowAltOffset,
                baseCenter.z + PitCenterOffset.z);
            Properties.SetColor(ShaderPropertyIDs.Color, glow);
            Matrix4x4 pitMatrix = Matrix4x4.TRS(pitPos, Quaternion.identity, new Vector3(2.2f * intensity, 1f, 2.2f * intensity));
            Graphics.DrawMesh(MeshPool.plane10, pitMatrix, PitGlowMat, 0, null, 0, Properties);

            // DrawPlume emits along -(rot * Vector3.forward):
            //   West (-X)  => Euler(0,  90, 0)
            //   East (+X)  => Euler(0, -90, 0)
            //   South (-Z) => Euler(0,   0, 0)
            float ventY = baseAlt + VentPlumeAltOffset;

            Vector3 westPos = new Vector3(baseCenter.x + WestVentOffset.x, ventY, baseCenter.z + WestVentOffset.z);
            RukayaRocketExhaustUtility.DrawPlume(
                westPos,
                Quaternion.Euler(0f, 90f, 0f),
                0.72f,
                2.45f * intensity,
                IskandarOuterColor,
                IskandarCoreColor,
                IskandarGlowColor,
                1.05f,
                seed ^ 0x101,
                intensity);

            Vector3 eastPos = new Vector3(baseCenter.x + EastVentOffset.x, ventY, baseCenter.z + EastVentOffset.z);
            RukayaRocketExhaustUtility.DrawPlume(
                eastPos,
                Quaternion.Euler(0f, -90f, 0f),
                0.72f,
                2.45f * intensity,
                IskandarOuterColor,
                IskandarCoreColor,
                IskandarGlowColor,
                1.05f,
                seed ^ 0x202,
                intensity);

            Vector3 southPos = new Vector3(baseCenter.x + SouthVentOffset.x, ventY, baseCenter.z + SouthVentOffset.z);
            RukayaRocketExhaustUtility.DrawPlume(
                southPos,
                Quaternion.identity,
                1.10f,
                2.45f * intensity,
                IskandarOuterColor,
                IskandarCoreColor,
                IskandarGlowColor,
                1.1f,
                seed ^ 0x303,
                intensity);

            // Hidden 4th (North) trench: shoots along +Z from behind the north bunker wall.
            Vector3 northPos = new Vector3(
                baseCenter.x + NorthVentOffset.x,
                baseAlt + NorthVentPlumeAltOffset,
                baseCenter.z + NorthVentOffset.z);
            RukayaRocketExhaustUtility.DrawPlume(
                northPos,
                Quaternion.Euler(0f, 180f, 0f),
                1.05f,
                2.45f * intensity,
                IskandarOuterColor,
                IskandarCoreColor,
                IskandarGlowColor,
                1.1f,
                seed ^ 0x404,
                intensity);
        }

        internal static void EmitPitSteam(Map map, Vector3 baseCenter, int seed, int tick)
        {
            if (map == null)
                return;
            Vector3 pitPos = baseCenter + PitCenterOffset;
            if (!pitPos.InBounds(map) || !pitPos.ShouldSpawnMotesAt(map))
                return;
            FleckDef smokeDef = GetTrailSmokeDef();
            if (smokeDef == null)
                return;

            Rand.PushState(unchecked(seed * 431 ^ tick));
            try
            {
                FleckCreationData steam = FleckMaker.GetDataStatic(
                    pitPos + new Vector3(Rand.Range(-0.22f, 0.22f), 0f, Rand.Range(-0.18f, 0.18f)),
                    map,
                    smokeDef,
                    Rand.Range(0.95f, 1.45f));
                steam.rotationRate = Rand.Range(-18f, 18f);
                steam.velocity = new Vector3(Rand.Range(-0.35f, 0.35f), 0f, Rand.Range(0.2f, 0.65f));
                steam.instanceColor = new Color(0.94f, 0.94f, 0.92f, 0.55f);
                map.flecks.CreateFleck(steam);
            }
            finally
            {
                Rand.PopState();
            }
        }

        internal static void EmitFlameTrenchSmoke(Map map, Vector3 baseCenter, float intensity, int seed, int tick, bool withFire)
        {
            if (map == null || intensity <= 0.05f)
                return;
            FleckDef smokeDef = GetTrailSmokeDef();
            FleckDef orangeDef = GetOrangeSmokeDef();

            Rand.PushState(unchecked(seed * 719 ^ tick));
            try
            {
                EmitVentCloud(map, baseCenter + WestVentOffset, new Vector3(-1f, 0f, 0f), intensity, smokeDef, orangeDef, withFire, 1.0f);
                EmitVentCloud(map, baseCenter + EastVentOffset, new Vector3(1f, 0f, 0f), intensity, smokeDef, orangeDef, withFire, 1.0f);
                EmitVentCloud(map, baseCenter + SouthVentOffset, new Vector3(0f, 0f, -1f), intensity, smokeDef, orangeDef, withFire, 1.28f);
                EmitVentCloud(map, baseCenter + NorthVentOffset, new Vector3(0f, 0f, 1f), intensity, smokeDef, orangeDef, withFire, 1.22f);

                if (withFire && smokeDef != null)
                {
                    Vector3 pitPos = baseCenter + PitCenterOffset;
                    if (pitPos.InBounds(map) && pitPos.ShouldSpawnMotesAt(map))
                    {
                        FleckCreationData pitSteam = FleckMaker.GetDataStatic(
                            pitPos + new Vector3(Rand.Range(-0.25f, 0.25f), 0f, Rand.Range(-0.2f, 0.2f)),
                            map,
                            smokeDef,
                            Rand.Range(1.2f, 1.9f) * intensity);
                        pitSteam.rotationRate = Rand.Range(-22f, 22f);
                        pitSteam.velocity = new Vector3(Rand.Range(-0.55f, 0.55f), 0f, Rand.Range(-0.35f, 0.7f));
                        pitSteam.instanceColor = new Color(0.95f, 0.92f, 0.86f, 0.65f * intensity);
                        map.flecks.CreateFleck(pitSteam);
                    }
                }
            }
            finally
            {
                Rand.PopState();
            }
        }

        private static void EmitVentCloud(Map map, Vector3 ventPos, Vector3 dir, float intensity,
            FleckDef smokeDef, FleckDef orangeDef, bool withFire, float scaleMult)
        {
            if (!ventPos.InBounds(map) || !ventPos.ShouldSpawnMotesAt(map))
                return;

            Vector3 perp = new Vector3(-dir.z, 0f, dir.x);
            if (smokeDef != null)
            {
                Vector3 spawnPos = ventPos + dir * Rand.Range(0.25f, 0.75f) + perp * Rand.Range(-0.35f, 0.35f);
                if (spawnPos.InBounds(map))
                {
                    FleckCreationData smoke = FleckMaker.GetDataStatic(
                        spawnPos,
                        map,
                        smokeDef,
                        Rand.Range(1.5f, 2.3f) * scaleMult * Mathf.Lerp(0.7f, 1.1f, intensity));
                    smoke.rotationRate = Rand.Range(-28f, 28f);
                    smoke.velocity = dir * Rand.Range(2.0f, 3.6f) * Mathf.Lerp(0.55f, 1.1f, intensity)
                        + perp * Rand.Range(-0.65f, 0.65f);
                    Color tint = VentSmokeWarmColor;
                    tint.a *= Mathf.Clamp01(intensity);
                    smoke.instanceColor = tint;
                    map.flecks.CreateFleck(smoke);
                }
            }

            if (withFire && orangeDef != null)
            {
                Vector3 firePos = ventPos + dir * Rand.Range(0.2f, 0.55f) + perp * Rand.Range(-0.25f, 0.25f);
                if (firePos.InBounds(map))
                {
                    FleckCreationData fire = FleckMaker.GetDataStatic(
                        firePos,
                        map,
                        orangeDef,
                        Rand.Range(1.25f, 1.9f) * scaleMult * intensity);
                    fire.rotationRate = Rand.Range(-30f, 30f);
                    fire.velocity = dir * Rand.Range(2.2f, 3.5f) * intensity + perp * Rand.Range(-0.4f, 0.4f);
                    Color fTint = Rand.Bool ? VentFireOrangePrimary : VentFireOrangeDeep;
                    fTint.a *= Mathf.Clamp01(intensity);
                    fire.instanceColor = fTint;
                    map.flecks.CreateFleck(fire);
                }
            }
        }

        private static FleckDef GetTrailSmokeDef()
        {
            return cachedTrailSmokeDef
                ?? (cachedTrailSmokeDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_MissileSmokeTrail") ?? FleckDefOf.Smoke);
        }

        private static FleckDef GetOrangeSmokeDef()
        {
            return cachedOrangeSmokeDef
                ?? (cachedOrangeSmokeDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_UDMHOrangeSmoke") ?? FleckDefOf.Smoke);
        }
    }
}
