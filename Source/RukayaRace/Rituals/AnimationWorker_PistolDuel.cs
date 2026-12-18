using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Rituals
{
    public class AnimationWorker_PistolDuel : BaseAnimationWorker
    {
        internal static readonly Dictionary<Pawn, LordJob_Ritual_PistolDuel> Active = new Dictionary<Pawn, LordJob_Ritual_PistolDuel>();

        private static ThingDef cachedRevolverDef;

        private static ThingDef RevolverDef => cachedRevolverDef ?? (cachedRevolverDef = DefDatabase<ThingDef>.GetNamedSilentFail("Rukaya_Revolver"));

        public override bool Enabled(AnimationDef def, PawnRenderNode node, AnimationPart part, PawnDrawParms parms)
        {
            return parms.pawn != null && Active.ContainsKey(parms.pawn);
        }

        public override Vector3 OffsetAtTick(int tick, AnimationDef def, PawnRenderNode node, AnimationPart part, PawnDrawParms parms)
        {
            if (node?.Props?.tagDef == PawnRenderNodeTagDefOf.Body)
            {
                return Vector3.zero;
            }
            if (!Active.TryGetValue(parms.pawn, out LordJob_Ritual_PistolDuel duel))
            {
                return Vector3.zero;
            }

            Vector3 offset = Vector3.zero;
            Pawn opponent = duel.GetOpponent(parms.pawn);
            Vector3 aimDir = opponent != null ? (opponent.DrawPos - parms.pawn.DrawPos).Yto0().normalized : Vector3.right;

            int sinceFire = duel.GetTicksSinceLastFire(parms.pawn);
            if (sinceFire >= 0 && sinceFire < 18)
            {
                float recoil = Mathf.Sin((1f - sinceFire / 18f) * Mathf.PI * 0.5f) * 0.08f;
                offset -= aimDir * recoil;
            }

            int sinceHit = duel.GetTicksSinceLastHit(parms.pawn);
            if (sinceHit >= 0 && sinceHit < 20)
            {
                float decay = 1f - sinceHit / 20f;
                float shiver = Mathf.Sin(sinceHit * 1.4f) * 0.07f * decay;
                Vector3 perp = new Vector3(-aimDir.z, 0f, aimDir.x);
                offset += perp * shiver - aimDir * (0.04f * decay);
            }

            if (duel.IsOutro && duel.WinnerIndex == duel.IndexOf(parms.pawn))
            {
                float hop = Mathf.Abs(Mathf.Sin(duel.DuelTick * 0.2f)) * 0.12f;
                offset.z += hop;
            }

            return offset;
        }

        public override float AngleAtTick(int tick, AnimationDef def, PawnRenderNode node, AnimationPart part, PawnDrawParms parms)
        {
            if (node?.Props?.tagDef == PawnRenderNodeTagDefOf.Body)
            {
                return 0f;
            }
            if (!Active.TryGetValue(parms.pawn, out LordJob_Ritual_PistolDuel duel))
            {
                return 0f;
            }

            float angle = 0f;
            int sinceFire = duel.GetTicksSinceLastFire(parms.pawn);
            if (sinceFire >= 0 && sinceFire < 18)
            {
                float sign = parms.facing == Rot4.West ? 1f : -1f;
                angle += sign * Mathf.Sin((1f - sinceFire / 18f) * Mathf.PI * 0.5f) * 6f;
            }

            int sinceHit = duel.GetTicksSinceLastHit(parms.pawn);
            if (sinceHit >= 0 && sinceHit < 20)
            {
                float decay = 1f - sinceHit / 20f;
                angle += Mathf.Sin(sinceHit * 1.6f) * 10f * decay;
            }

            return angle;
        }

        public override Vector3 ScaleAtTick(int tick, AnimationDef def, PawnRenderNode node, AnimationPart part, PawnDrawParms parms)
        {
            return Vector3.one;
        }

        public override GraphicStateDef GraphicStateAtTick(int tick, AnimationDef def, PawnRenderNode node, AnimationPart part, PawnDrawParms parms)
        {
            return null;
        }

        public override void PostDraw(AnimationDef def, PawnRenderNode node, AnimationPart part, PawnDrawParms parms, Matrix4x4 matrix)
        {
            if (parms.Portrait || parms.pawn == null || !parms.pawn.Spawned)
            {
                return;
            }
            if (node?.Props?.tagDef != PawnRenderNodeTagDefOf.Body)
            {
                return;
            }
            if (!Active.TryGetValue(parms.pawn, out LordJob_Ritual_PistolDuel duel))
            {
                return;
            }
            if (duel.IsOutro)
            {
                return;
            }

            ThingDef revolverDef = RevolverDef;
            if (revolverDef?.graphic == null)
            {
                return;
            }

            Pawn opponent = duel.GetOpponent(parms.pawn);
            if (opponent == null || !opponent.Spawned)
            {
                return;
            }

            Vector3 diff = (opponent.DrawPos - parms.pawn.DrawPos).Yto0();
            if (diff.sqrMagnitude < 0.0001f)
            {
                return;
            }

            Vector3 aimDir = diff.normalized;
            float baseAimAngle = aimDir.AngleFlat();
            float sway = Mathf.Sin(duel.DuelTick * 0.07f + duel.IndexOf(parms.pawn) * 2.1f) * 2.5f;

            float kickAngle = 0f;
            float kickBack = 0f;
            int sinceFire = duel.GetTicksSinceLastFire(parms.pawn);
            if (sinceFire >= 0 && sinceFire < 16)
            {
                float t = 1f - sinceFire / 16f;
                kickAngle = (baseAimAngle > 200f && baseAimAngle < 340f ? 14f : -14f) * t;
                kickBack = 0.06f * t;
            }

            float aimAngle = (baseAimAngle + sway + kickAngle + 360f) % 360f;
            float drawAngle = aimAngle - 90f;
            Mesh mesh;
            if (aimAngle > 200f && aimAngle < 340f)
            {
                mesh = MeshPool.plane10Flip;
                drawAngle -= 180f;
                drawAngle -= revolverDef.equippedAngleOffset;
            }
            else
            {
                mesh = MeshPool.plane10;
                drawAngle += revolverDef.equippedAngleOffset;
            }
            drawAngle %= 360f;

            Vector3 drawLoc = parms.pawn.DrawPos + aimDir * (0.34f - kickBack);
            drawLoc.y = parms.pawn.Rotation == Rot4.North
                ? Altitudes.AltitudeFor(AltitudeLayer.Pawn) - 0.02f
                : Altitudes.AltitudeFor(AltitudeLayer.ItemImportant);

            Material material = revolverDef.graphic.MatSingle;
            if (material == null)
            {
                return;
            }

            Vector2 drawSize = revolverDef.graphic.drawSize;
            Matrix4x4 gunMatrix = Matrix4x4.TRS(drawLoc, Quaternion.AngleAxis(drawAngle, Vector3.up), new Vector3(drawSize.x, 1f, drawSize.y));
            Graphics.DrawMesh(mesh, gunMatrix, material, 0);
        }
    }
}
