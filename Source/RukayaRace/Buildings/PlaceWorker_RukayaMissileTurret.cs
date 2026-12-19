using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Buildings
{
    public class PlaceWorker_RukayaMissileTurret : PlaceWorker
    {
        public override void DrawGhost(ThingDef def, IntVec3 loc, Rot4 rot, Color ghostCol, Thing thing = null)
        {
            RukayaMissileTurretExtension extension = def?.GetModExtension<RukayaMissileTurretExtension>();
            if (extension == null || def.building == null)
            {
                return;
            }

            Vector2 drawSize = new Vector2(def.building.turretTopDrawSize, def.building.turretTopDrawSize);
            Vector3 baseCenter = GenThing.TrueCenter(loc, rot, def.Size, AltitudeLayer.MetaOverlays.AltitudeFor());

            DrawOverlayGhost(extension.missileTexPath, baseCenter + Altitudes.AltIncVect * 0.35f, drawSize, def, rot,
                ghostCol, extension.overlayArtworkRotation);
            DrawOverlayGhost(extension.pylonTexPath, baseCenter + Altitudes.AltIncVect * 0.70f, drawSize, def, rot,
                ghostCol, extension.overlayArtworkRotation);
        }

        private static void DrawOverlayGhost(string texPath, Vector3 center, Vector2 drawSize, ThingDef def, Rot4 rot,
            Color ghostCol, float extraRotation)
        {
            if (texPath.NullOrEmpty() || ContentFinder<Texture2D>.Get(texPath, false) == null)
            {
                return;
            }
            Graphic ghost = GhostUtility.GhostGraphicFor(
                GraphicDatabase.Get<Graphic_Single>(texPath, ShaderDatabase.Cutout, drawSize, Color.white),
                def, ghostCol, null);
            ghost.DrawFromDef(center, rot, def, extraRotation);
        }
    }
}
