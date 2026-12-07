using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Draws a sweeping blade-tip electric slash arc for energized Rukaya_PowerSword swings.
    /// Starts at the sword-tip arc radius around the wielder and sweeps across the front cleave
    /// fan over ~12 ticks with an additive glowing ribbon plus crackling lightning sub-arcs.
    /// </summary>
    [StaticConstructorOnStartup]
    public class MapComponent_RukayaSwordArcs : MapComponent
    {
        private const string BeamTexPath = "Rukaya/FX/LaserBeam";
        private static readonly MaterialPropertyBlock MatPropertyBlock = new MaterialPropertyBlock();
        private static Material beamMat;

        private readonly List<SwordSlashVisual> slashes = new List<SwordSlashVisual>();

        public MapComponent_RukayaSwordArcs(Map map)
            : base(map)
        {
        }

        public void ScheduleSlash(
            Vector3 attackerOrigin,
            float centerAngleDeg,
            float sweepHalfAngleDeg,
            float tipRadius,
            int durationTicks,
            Color arcColor,
            bool clockwise)
        {
            if (durationTicks <= 0)
            {
                return;
            }

            float altitude = AltitudeLayer.MoteOverhead.AltitudeFor();
            attackerOrigin.y = altitude;

            float startDeg = clockwise ? centerAngleDeg - sweepHalfAngleDeg : centerAngleDeg + sweepHalfAngleDeg;
            float endDeg = clockwise ? centerAngleDeg + sweepHalfAngleDeg : centerAngleDeg - sweepHalfAngleDeg;

            this.slashes.Add(new SwordSlashVisual
            {
                origin = attackerOrigin,
                startAngleDeg = startDeg,
                endAngleDeg = endDeg,
                tipRadius = Mathf.Max(0.6f, tipRadius),
                totalTicks = durationTicks,
                remainingTicks = durationTicks,
                color = arcColor,
                jitterSeed = Rand.Int
            });

            // Emit sparks at the starting sword-tip position immediately.
            Vector3 startTip = attackerOrigin + HorizontalDir(startDeg) * tipRadius;
            if (startTip.ShouldSpawnMotesAt(this.map))
            {
                FleckMaker.ThrowMicroSparks(startTip, this.map);
                FleckMaker.ThrowLightningGlow(startTip, this.map, 0.9f);
            }
        }

        public override void MapComponentTick()
        {
            base.MapComponentTick();
            for (int i = this.slashes.Count - 1; i >= 0; i--)
            {
                SwordSlashVisual slash = this.slashes[i];
                slash.remainingTicks--;

                // Throw occasional blade-tip sparks while the swing advances.
                if (slash.remainingTicks > 0 && slash.remainingTicks % 3 == 0)
                {
                    float progress = 1f - (float)slash.remainingTicks / slash.totalTicks;
                    float currentDeg = Mathf.Lerp(slash.startAngleDeg, slash.endAngleDeg, Mathf.Clamp01(progress * 1.45f));
                    Vector3 tipPos = slash.origin + HorizontalDir(currentDeg) * slash.tipRadius;
                    if (tipPos.ShouldSpawnMotesAt(this.map))
                    {
                        FleckCreationData spark = FleckMaker.GetDataStatic(tipPos, this.map, FleckDefOf.MicroSparksFast, 0.75f);
                        spark.instanceColor = Color.Lerp(slash.color, Color.white, 0.45f);
                        this.map.flecks.CreateFleck(spark);
                    }
                }

                if (slash.remainingTicks <= 0)
                {
                    this.slashes.RemoveAt(i);
                }
            }
        }

        public override void MapComponentDraw()
        {
            base.MapComponentDraw();
            if (this.slashes.Count == 0)
            {
                return;
            }

            Material mat = GetBeamMat();
            for (int i = 0; i < this.slashes.Count; i++)
            {
                this.DrawSlash(this.slashes[i], mat);
            }
        }

        private void DrawSlash(SwordSlashVisual slash, Material mat)
        {
            float elapsedFrac = 1f - (float)slash.remainingTicks / slash.totalTicks;
            // Leading edge sweeps rapidly in the first ~65% of the animation; tail fades smoothly.
            float headT = Mathf.Clamp01(elapsedFrac * 1.55f);
            float tailT = Mathf.Clamp01((elapsedFrac - 0.18f) * 1.25f);
            if (headT <= tailT + 0.01f)
            {
                return;
            }

            float globalFade = Mathf.Clamp01((float)slash.remainingTicks / (slash.totalTicks * 0.65f));
            const int segments = 10;

            Vector3 prevMain = Vector3.zero;
            Vector3 prevCrack = Vector3.zero;
            bool hasPrev = false;

            for (int s = 0; s <= segments; s++)
            {
                float segFrac = (float)s / segments;
                float t = Mathf.Lerp(tailT, headT, segFrac);
                float angleDeg = Mathf.Lerp(slash.startAngleDeg, slash.endAngleDeg, t);
                Vector3 dir = HorizontalDir(angleDeg);

                // Slight outward bloom along the blade tip arc.
                float radius = slash.tipRadius * Mathf.Lerp(0.92f, 1.08f, Mathf.Sin(segFrac * Mathf.PI));
                Vector3 mainPt = slash.origin + dir * radius;

                // Jittered electric arc hugging the blade tip path.
                float jitter = Mathf.Sin((slash.jitterSeed + s * 37 + slash.remainingTicks * 19) * 0.73f) * 0.14f;
                Vector3 crackPt = slash.origin + dir * (radius + jitter);

                if (hasPrev)
                {
                    // Taper width: thicker near the leading sword tip, razor-thin at tail.
                    float taper = Mathf.Lerp(0.25f, 1f, segFrac);
                    float alpha = globalFade * Mathf.Lerp(0.25f, 1f, segFrac);

                    Color outerColor = slash.color;
                    outerColor.a *= alpha * 0.58f;
                    DrawSegment(prevMain, mainPt, 0.34f * taper, outerColor, mat);

                    Color coreColor = Color.Lerp(slash.color, Color.white, 0.6f);
                    coreColor.a *= alpha;
                    DrawSegment(prevMain, mainPt, 0.13f * taper, coreColor, mat);

                    Color electricColor = Color.Lerp(slash.color, Color.white, 0.8f);
                    electricColor.a *= alpha * 0.9f;
                    DrawSegment(prevCrack, crackPt, 0.06f, electricColor, mat);
                }

                prevMain = mainPt;
                prevCrack = crackPt;
                hasPrev = true;
            }
        }

        private static void DrawSegment(Vector3 a, Vector3 b, float width, Color color, Material material)
        {
            Vector3 diff = b - a;
            float length = diff.MagnitudeHorizontal();
            if (length < 0.02f)
            {
                return;
            }

            Vector3 pos = (a + b) * 0.5f;
            pos.y = a.y;
            Quaternion rotation = Quaternion.LookRotation(diff);
            Matrix4x4 matrix = Matrix4x4.TRS(pos, rotation, new Vector3(width, 1f, length));
            MatPropertyBlock.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(MeshPool.plane10, matrix, material, 0, null, 0, MatPropertyBlock);
        }

        private static Vector3 HorizontalDir(float angleDeg)
        {
            float rad = angleDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        private static Material GetBeamMat()
        {
            if (beamMat == null)
            {
                beamMat = MaterialPool.MatFrom(BeamTexPath, ShaderDatabase.MoteGlow);
            }

            return beamMat;
        }

        private class SwordSlashVisual
        {
            public Vector3 origin;
            public float startAngleDeg;
            public float endAngleDeg;
            public float tipRadius;
            public int totalTicks;
            public int remainingTicks;
            public Color color;
            public int jitterSeed;
        }
    }
}
