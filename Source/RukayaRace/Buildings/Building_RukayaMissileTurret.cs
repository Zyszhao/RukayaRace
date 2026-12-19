using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Buildings
{
    public class Building_RukayaMissileTurret : Building_TurretGun
    {
        private RukayaMissileTurretExtension extension;
        private bool extensionResolved;
        private Material missileMaterial;
        private bool missileMaterialResolved;
        private Material pylonMaterial;
        private bool pylonMaterialResolved;

        public bool HasMissileLoaded
        {
            get
            {
                if (refuelableComp != null && refuelableComp.Fuel + 0.0001f < refuelableComp.Props.minimumFueledThreshold)
                {
                    return false;
                }
                if (burstCooldownTicksLeft > 0)
                {
                    return false;
                }
                if (AttackVerb != null && AttackVerb.state == VerbState.Bursting)
                {
                    return false;
                }
                return true;
            }
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            base.DrawAt(drawLoc, flip);
            DrawOverlayLayers(drawLoc);
        }

        private void DrawOverlayLayers(Vector3 drawLoc)
        {
            RukayaMissileTurretExtension ext = Extension;
            BuildingProperties properties = def.building;
            if (ext == null || properties == null || Top == null)
            {
                return;
            }

            float aimAngle = CurrentEffectiveVerb?.AimAngleOverride ?? Top.CurRotation;
            Vector3 topOffset = new Vector3(properties.turretTopOffset.x, 0f, properties.turretTopOffset.y);
            Quaternion rotation = (ext.overlayArtworkRotation + aimAngle).ToQuat();
            float drawSize = properties.turretTopDrawSize;
            Vector3 scale = new Vector3(drawSize, 1f, drawSize);

            if (HasMissileLoaded && MissileMaterial != null)
            {
                Vector3 missilePos = drawLoc + Altitudes.AltIncVect * ext.missileAltitudeSteps + topOffset;
                Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(missilePos, rotation, scale), MissileMaterial, 0);
            }

            if (PylonMaterial != null)
            {
                Vector3 pylonPos = drawLoc + Altitudes.AltIncVect * ext.pylonAltitudeSteps + topOffset;
                Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pylonPos, rotation, scale), PylonMaterial, 0);
            }
        }

        private RukayaMissileTurretExtension Extension
        {
            get
            {
                if (!extensionResolved)
                {
                    extension = def.GetModExtension<RukayaMissileTurretExtension>();
                    extensionResolved = true;
                }
                return extension;
            }
        }

        private Material MissileMaterial
        {
            get
            {
                if (!missileMaterialResolved)
                {
                    missileMaterialResolved = true;
                    missileMaterial = LoadMaterial(Extension?.missileTexPath, "missile", 202612201);
                }
                return missileMaterial;
            }
        }

        private Material PylonMaterial
        {
            get
            {
                if (!pylonMaterialResolved)
                {
                    pylonMaterialResolved = true;
                    pylonMaterial = LoadMaterial(Extension?.pylonTexPath, "pylon", 202612202);
                }
                return pylonMaterial;
            }
        }

        private Material LoadMaterial(string texPath, string layerName, int errorKeySalt)
        {
            if (texPath.NullOrEmpty())
            {
                return null;
            }
            Texture2D texture = ContentFinder<Texture2D>.Get(texPath, false);
            if (texture == null)
            {
                Log.ErrorOnce(
                    $"[Rukaya] {def.defName}: {layerName} texture '{texPath}' not found; skipping overlay layer.",
                    def.shortHash ^ errorKeySalt);
                return null;
            }
            return MaterialPool.MatFrom(texture);
        }
    }
}
