using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    // Pure transient visual component for S-200 booster separation animations (no save serialization needed).
    public class MapComponent_RukayaSAMBoosterVFX : MapComponent
    {
        private const int LifetimeTicks = 78;
        private const int FadeTicks = 28;
        private const int SmokeTrailTicks = 24;
        private const float DragFactor = 0.965f;
        private const float AngularDragFactor = 0.992f;

        private readonly List<DetachedBooster> boosters = new List<DetachedBooster>();
        private static FleckDef cachedSmokeDef;

        public MapComponent_RukayaSAMBoosterVFX(Map map) : base(map)
        {
        }

        public void SpawnBoosterSeparation(Vector3 missilePos, Vector3 missileDir, float missileAngle,
            float missileSpeed, Vector2 drawSize, int seed)
        {
            Vector3 forward = missileDir.Yto0();
            if (forward.sqrMagnitude < 0.0001f)
                forward = Quaternion.Euler(0f, missileAngle, 0f) * Vector3.forward;
            else
                forward.Normalize();

            Vector3 right = new Vector3(forward.z, 0f, -forward.x);
            Quaternion rot = Quaternion.Euler(0f, missileAngle, 0f);
            float centerSideSign = (seed & 1) == 0 ? 1f : -1f;

            // Exact frame-0 pivot alignment guarantees zero seam on the separation tick.
            AddBooster(RukayaSAMBoosterKind.Left, missilePos, rot, missileAngle, drawSize,
                forward * (missileSpeed * 0.58f) - right * 0.085f,
                -right * 0.0022f,
                -2.1f,
                RukayaSAMVisualUtility.SideBoosterAltitudeOffset,
                seed ^ 0x101);

            AddBooster(RukayaSAMBoosterKind.Right, missilePos, rot, missileAngle, drawSize,
                forward * (missileSpeed * 0.58f) + right * 0.085f,
                right * 0.0022f,
                2.1f,
                RukayaSAMVisualUtility.SideBoosterAltitudeOffset,
                seed ^ 0x202);

            AddBooster(RukayaSAMBoosterKind.Center, missilePos, rot, missileAngle, drawSize,
                forward * (missileSpeed * 0.48f) + right * (0.025f * centerSideSign),
                right * (0.0008f * centerSideSign),
                1.15f * centerSideSign,
                RukayaSAMVisualUtility.CenterBoosterAltitudeOffset,
                seed ^ 0x303);

            // Hidden 4th (rear) booster peels off from behind the fuselage opposite the front center booster.
            AddBooster(RukayaSAMBoosterKind.Back, missilePos, rot, missileAngle, drawSize,
                forward * (missileSpeed * 0.44f) - right * (0.032f * centerSideSign),
                -right * (0.0010f * centerSideSign),
                -1.25f * centerSideSign,
                RukayaSAMVisualUtility.BackBoosterAltitudeOffset,
                seed ^ 0x404);
        }

        public override void MapComponentTick()
        {
            base.MapComponentTick();
            for (int i = boosters.Count - 1; i >= 0; i--)
            {
                DetachedBooster b = boosters[i];
                b.ageTicks++;
                b.remainingTicks--;
                if (b.remainingTicks <= 0)
                {
                    boosters.RemoveAt(i);
                    continue;
                }

                b.velocity *= DragFactor;
                b.velocity += b.lateralDrift;
                b.pivotPos += b.velocity;
                b.angle += b.angularVelocity;
                b.angularVelocity *= AngularDragFactor;

                // Keep initial altitude during first 6 ticks so side boosters peel cleanly from under the wings.
                if (b.ageTicks > 6)
                {
                    b.altitudeOffset -= 0.00045f;
                }

                float progress = (float)b.ageTicks / LifetimeTicks;
                b.scale = b.kind == RukayaSAMBoosterKind.Back
                    ? Mathf.Lerp(0.96f, 0.66f, progress)
                    : Mathf.Lerp(1f, 0.74f, progress);

                if (b.ageTicks <= SmokeTrailTicks && b.ageTicks % 2 == 0)
                {
                    EmitResidualSmoke(b);
                }
            }
        }

        public override void MapComponentDraw()
        {
            base.MapComponentDraw();
            for (int i = 0; i < boosters.Count; i++)
            {
                DetachedBooster b = boosters[i];
                float alpha = b.remainingTicks < FadeTicks ? (float)b.remainingTicks / FadeTicks : 1f;
                Vector2 scaledSize = b.drawSize * b.scale;
                Quaternion rot = Quaternion.Euler(0f, b.angle, 0f);
                Vector3 localPivot = RukayaSAMVisualUtility.BoosterPivot(b.kind);
                Vector3 canvasOrigin = b.pivotPos - rot * new Vector3(localPivot.x * scaledSize.x, 0f, localPivot.z * scaledSize.y);
                RukayaSAMVisualUtility.DrawDetachedBooster(b.kind, canvasOrigin, b.angle, scaledSize, b.altitudeOffset, alpha);
            }
        }

        private void AddBooster(RukayaSAMBoosterKind kind, Vector3 missilePos, Quaternion rot, float angle,
            Vector2 drawSize, Vector3 velocity, Vector3 lateralDrift, float angularVelocity, float altitudeOffset, int seed)
        {
            Vector3 localPivot = RukayaSAMVisualUtility.BoosterPivot(kind);
            Vector3 pivotPos = RukayaSAMVisualUtility.LocalToWorld(missilePos, rot, drawSize, localPivot);
            boosters.Add(new DetachedBooster
            {
                kind = kind,
                pivotPos = pivotPos,
                velocity = velocity,
                lateralDrift = lateralDrift,
                angle = angle,
                angularVelocity = angularVelocity,
                drawSize = drawSize,
                altitudeOffset = altitudeOffset,
                scale = 1f,
                ageTicks = 0,
                remainingTicks = LifetimeTicks,
                seed = seed
            });
        }

        private void EmitResidualSmoke(DetachedBooster b)
        {
            Vector2 scaledSize = b.drawSize * b.scale;
            Quaternion rot = Quaternion.Euler(0f, b.angle, 0f);
            Vector3 localPivot = RukayaSAMVisualUtility.BoosterPivot(b.kind);
            Vector3 localNozzle = RukayaSAMVisualUtility.BoosterNozzle(b.kind);
            Vector3 delta = localNozzle - localPivot;
            Vector3 nozzlePos = b.pivotPos + rot * new Vector3(delta.x * scaledSize.x, 0f, delta.z * scaledSize.y);
            nozzlePos.y = b.pivotPos.y;

            if (!nozzlePos.InBounds(map) || !nozzlePos.ShouldSpawnMotesAt(map))
                return;

            FleckDef smokeDef = cachedSmokeDef
                ?? (cachedSmokeDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_MissileSmokeTrail") ?? FleckDefOf.Smoke);
            if (smokeDef == null)
                return;

            float fade = 1f - (float)b.ageTicks / (SmokeTrailTicks + 4f);
            Rand.PushState(unchecked(b.seed * 397 ^ b.ageTicks));
            try
            {
                FleckCreationData data = FleckMaker.GetDataStatic(nozzlePos, map, smokeDef, Mathf.Lerp(0.55f, 1.05f, fade));
                data.rotationRate = Rand.Range(-24f, 24f);
                data.velocity = -b.velocity * 10f + new Vector3(Rand.Range(-0.35f, 0.35f), 0f, Rand.Range(-0.35f, 0.35f));
                data.instanceColor = new Color(0.88f, 0.86f, 0.84f, 0.58f * fade);
                map.flecks.CreateFleck(data);
            }
            finally
            {
                Rand.PopState();
            }
        }

        private class DetachedBooster
        {
            public RukayaSAMBoosterKind kind;
            public Vector3 pivotPos;
            public Vector3 velocity;
            public Vector3 lateralDrift;
            public float angle;
            public float angularVelocity;
            public Vector2 drawSize;
            public float altitudeOffset;
            public float scale;
            public int ageTicks;
            public int remainingTicks;
            public int seed;
        }
    }
}
