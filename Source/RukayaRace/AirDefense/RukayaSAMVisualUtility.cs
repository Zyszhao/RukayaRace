using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    internal enum RukayaSAMBoosterKind
    {
        Left,
        Right,
        Center,
        Back
    }

    [StaticConstructorOnStartup]
    internal static class RukayaSAMVisualUtility
    {
        private const string BasePath = "Rukaya/Building/Rukaya_SAMLauncher/";

        // Strict bottom-to-top stacking order:
        // back booster (hidden behind fuselage) -> border -> body -> side boosters (left/right) -> wing -> center booster
        internal const float BackBoosterAltitudeOffset = -0.004f;
        internal const float BorderAltitudeOffset = 0.000f;
        internal const float BodyAltitudeOffset = 0.002f;
        internal const float SideBoosterAltitudeOffset = 0.004f;
        internal const float WingAltitudeOffset = 0.006f;
        internal const float CenterBoosterAltitudeOffset = 0.008f;

        // Normalized local coordinates measured on the 1024x1024 source canvases
        // (u = (x - 512) / 1024, v = (512 - y) / 1024).
        internal static readonly Vector3 LeftBoosterPivot = new Vector3(-0.0664f, 0f, -0.2241f);
        internal static readonly Vector3 RightBoosterPivot = new Vector3(0.0654f, 0f, -0.2241f);
        internal static readonly Vector3 CenterBoosterPivot = new Vector3(-0.0005f, 0f, -0.2261f);

        internal static readonly Vector3 LeftBoosterNozzle = new Vector3(-0.0654f, 0f, -0.4424f);
        internal static readonly Vector3 RightBoosterNozzle = new Vector3(0.0654f, 0f, -0.4424f);
        internal static readonly Vector3 CenterBoosterNozzle = new Vector3(0f, 0f, -0.4473f);
        internal static readonly Vector3 MainSustainerNozzle = new Vector3(0f, 0f, -0.4268f);

        internal const float SideBoosterNozzleCantDeg = 4f;

        private static readonly Material BorderMat = MaterialPool.MatFrom(BasePath + "Rukaya_SAM_border", ShaderDatabase.Cutout);
        private static readonly Material BodyMat = MaterialPool.MatFrom(BasePath + "Rukaya_SAM_body", ShaderDatabase.Cutout);
        private static readonly Material WingMat = MaterialPool.MatFrom(BasePath + "Rukaya_SAM_wing", ShaderDatabase.Cutout);

        private static readonly Material LeftBoosterMat = MaterialPool.MatFrom(BasePath + "Rukaya_SAMBooster_left", ShaderDatabase.Cutout);
        private static readonly Material RightBoosterMat = MaterialPool.MatFrom(BasePath + "Rukaya_SAMBooster_right", ShaderDatabase.Cutout);
        private static readonly Material CenterBoosterMat = MaterialPool.MatFrom(BasePath + "Rukaya_SAMBooster_center", ShaderDatabase.Cutout);

        private static readonly Material LeftBoosterFadeMat = MaterialPool.MatFrom(BasePath + "Rukaya_SAMBooster_left", ShaderDatabase.Transparent);
        private static readonly Material RightBoosterFadeMat = MaterialPool.MatFrom(BasePath + "Rukaya_SAMBooster_right", ShaderDatabase.Transparent);
        private static readonly Material CenterBoosterFadeMat = MaterialPool.MatFrom(BasePath + "Rukaya_SAMBooster_center", ShaderDatabase.Transparent);

        private static readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();

        internal static Vector3 BoosterPivot(RukayaSAMBoosterKind kind)
        {
            switch (kind)
            {
                case RukayaSAMBoosterKind.Left: return LeftBoosterPivot;
                case RukayaSAMBoosterKind.Right: return RightBoosterPivot;
                default: return CenterBoosterPivot;
            }
        }

        internal static Vector3 BoosterNozzle(RukayaSAMBoosterKind kind)
        {
            switch (kind)
            {
                case RukayaSAMBoosterKind.Left: return LeftBoosterNozzle;
                case RukayaSAMBoosterKind.Right: return RightBoosterNozzle;
                default: return CenterBoosterNozzle;
            }
        }

        internal static float BoosterAltitudeOffset(RukayaSAMBoosterKind kind)
        {
            if (kind == RukayaSAMBoosterKind.Center)
                return CenterBoosterAltitudeOffset;
            if (kind == RukayaSAMBoosterKind.Back)
                return BackBoosterAltitudeOffset;
            return SideBoosterAltitudeOffset;
        }

        internal static Vector3 LocalToWorld(Vector3 origin, Quaternion rotation, Vector2 drawSize, Vector3 normalizedLocal)
        {
            return origin + rotation * new Vector3(normalizedLocal.x * drawSize.x, 0f, normalizedLocal.z * drawSize.y);
        }

        internal static void DrawMissile(Vector3 position, float angle, Vector2 drawSize, bool drawBoosters)
        {
            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            Vector3 scale = new Vector3(drawSize.x, 1f, drawSize.y);

            // 1. Separate border at the very bottom
            DrawLayer(position, BorderAltitudeOffset, rot, scale, BorderMat);
            // 2. Main missile body
            DrawLayer(position, BodyAltitudeOffset, rot, scale, BodyMat);
            // 3. Side boosters (left & right)
            if (drawBoosters)
            {
                DrawLayer(position, SideBoosterAltitudeOffset, rot, scale, LeftBoosterMat);
                DrawLayer(position, SideBoosterAltitudeOffset, rot, scale, RightBoosterMat);
            }
            // 4. Wings
            DrawLayer(position, WingAltitudeOffset, rot, scale, WingMat);
            // 5. Center booster on top
            if (drawBoosters)
            {
                DrawLayer(position, CenterBoosterAltitudeOffset, rot, scale, CenterBoosterMat);
            }
        }

        internal static void DrawDetachedBooster(RukayaSAMBoosterKind kind, Vector3 canvasOrigin, float angle,
            Vector2 drawSize, float altitudeOffset, float alpha)
        {
            if (alpha <= 0.01f)
                return;

            Quaternion rot = Quaternion.Euler(0f, angle, 0f);
            Vector3 pos = new Vector3(canvasOrigin.x, canvasOrigin.y + altitudeOffset, canvasOrigin.z);
            Vector3 scale = new Vector3(drawSize.x, 1f, drawSize.y);
            Matrix4x4 matrix = Matrix4x4.TRS(pos, rot, scale);

            Material mat;
            switch (kind)
            {
                case RukayaSAMBoosterKind.Left: mat = LeftBoosterFadeMat; break;
                case RukayaSAMBoosterKind.Right: mat = RightBoosterFadeMat; break;
                default: mat = CenterBoosterFadeMat; break;
            }

            Color tint = kind == RukayaSAMBoosterKind.Back
                ? new Color(0.84f, 0.84f, 0.86f, Mathf.Clamp01(alpha))
                : new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
            Properties.SetColor(ShaderPropertyIDs.Color, tint);
            Graphics.DrawMesh(MeshPool.plane10, matrix, mat, 0, null, 0, Properties);
        }

        private static void DrawLayer(Vector3 position, float yOffset, Quaternion rotation, Vector3 scale, Material material)
        {
            Vector3 layerPos = new Vector3(position.x, position.y + yOffset, position.z);
            Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(layerPos, rotation, scale), material, 0);
        }
    }
}
