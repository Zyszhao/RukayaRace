using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    [StaticConstructorOnStartup]
    public class WorldObject_RukayaStrikeMissile : WorldObject
    {
        private const string IskandarBodyTexPath = "Rukaya/Building/Rukaya_Iskandar/Rukaya_Iskandar_Missile";
        private const string SAMBodyTexPath = "Rukaya/Building/Rukaya_SAMLauncher/Rukaya_SAM";
        private const string IskandarExpandingTexPath = "Rukaya/UI/Rukaya_Iskandar_AntiWorldTGT";
        private const string SAMExpandingTexPath = "Rukaya/UI/Rukaya_SAM_AntiWorldTGT";

        private static readonly MaterialPropertyBlock SharedPropBlock = new MaterialPropertyBlock();

        public PlanetTile originTile = PlanetTile.Invalid;
        public PlanetTile destinationTile = PlanetTile.Invalid;
        public int totalTicks = 60;
        public int ticksLeft = 60;
        public RukayaInMapStrikeKind strikeKind = RukayaInMapStrikeKind.TacticalAntigrain;
        public float worldDamage = 100f;
        public int goodwillPenalty = -60;
        public float previewRadius = 18f;
        public int targetWorldObjectId = -1;
        public Thing launcher;
        public bool awaitingTerminalTarget;

        private string cachedBodyPath;
        private Material cachedBodyMat;
        private Texture2D cachedExpandingTex;
        private Material cachedExpandingMat;

        protected override int UpdateRateTicks => 1;

        public bool AwaitingTerminalTarget => awaitingTerminalTarget;

        private float TravelProgress
        {
            get
            {
                if (awaitingTerminalTarget || totalTicks <= 0)
                    return 1f;
                return Mathf.Clamp01(1f - ticksLeft / (float)totalTicks);
            }
        }

        private Vector3 StartPos => originTile.Valid
            ? originTile.Layer.Origin + Find.WorldGrid.GetTileCenter(originTile)
            : Tile.Layer.Origin + Find.WorldGrid.GetTileCenter(Tile);

        private Vector3 EndPos => destinationTile.Valid
            ? destinationTile.Layer.Origin + Find.WorldGrid.GetTileCenter(destinationTile)
            : Tile.Layer.Origin + Find.WorldGrid.GetTileCenter(Tile);

        public override bool VisibleInBackground =>
            base.VisibleInBackground
            || (originTile.Valid && destinationTile.Valid && originTile.Layer != destinationTile.Layer);

        public override string Label
        {
            get
            {
                string baseLabel = strikeKind == RukayaInMapStrikeKind.TacticalAntigrain
                    ? "Rukaya_WorldStrike_MissileLabel_Iskandar".Translate().Resolve()
                    : "Rukaya_WorldStrike_MissileLabel_SAM".Translate().Resolve();
                if (awaitingTerminalTarget)
                    return "Rukaya_WorldStrike_MissileLabel_AwaitingTerminal".Translate(baseLabel).Resolve();
                return baseLabel;
            }
        }

        public override Vector3 DrawPos
        {
            get
            {
                if (awaitingTerminalTarget || !originTile.Valid || !destinationTile.Valid || originTile == destinationTile)
                    return EndPos;
                return EvaluateTrajectoryPos(TravelProgress);
            }
        }

        private Vector3 EvaluateTrajectoryPos(float pct)
        {
            Vector3 start = StartPos;
            Vector3 end = EndPos;
            Vector3 pos = Vector3.Slerp(start, end, pct);
            if (originTile.Layer == destinationTile.Layer)
            {
                float arcHeight = Mathf.Sin(pct * Mathf.PI) * Mathf.Clamp(start.magnitude * 0.04f, 1.2f, 4.5f);
                pos += pos.normalized * arcHeight;
            }
            return pos;
        }

        private void EnsureVisualCache()
        {
            string bodyPath = strikeKind == RukayaInMapStrikeKind.TacticalAntigrain ? IskandarBodyTexPath : SAMBodyTexPath;
            if (cachedBodyPath == bodyPath && cachedBodyMat != null && cachedExpandingTex != null)
                return;

            cachedBodyPath = bodyPath;
            string expandPath = strikeKind == RukayaInMapStrikeKind.TacticalAntigrain ? IskandarExpandingTexPath : SAMExpandingTexPath;
            cachedBodyMat = MaterialPool.MatFrom(bodyPath, def.shader?.Shader ?? ShaderDatabase.WorldOverlayTransparentLit, 3550);
            cachedExpandingTex = ContentFinder<Texture2D>.Get(expandPath, reportFailure: false) ?? BaseContent.BadTex;
            cachedExpandingMat = def.expandingShader == null
                ? null
                : MaterialPool.MatFrom(new MaterialRequest
                {
                    mainTex = cachedExpandingTex,
                    shader = def.expandingShader.Shader,
                    color = Color.white,
                    maskTex = def.ExpandingIconTextureMask
                });
        }

        public override Material Material
        {
            get
            {
                EnsureVisualCache();
                return cachedBodyMat ?? base.Material;
            }
        }

        public override Texture2D ExpandingIcon
        {
            get
            {
                EnsureVisualCache();
                return cachedExpandingTex ?? base.ExpandingIcon;
            }
        }

        public override Material ExpandingMaterial
        {
            get
            {
                EnsureVisualCache();
                return cachedExpandingMat ?? base.ExpandingMaterial;
            }
        }

        public override bool ExpandingIconFlipHorizontal => false;

        public override float ExpandingIconRotation => 0f;

        public void Initialize(
            PlanetTile origin,
            PlanetTile destination,
            int travelTicks,
            RukayaInMapStrikeKind kind,
            float damage,
            int goodwill,
            float strikePreviewRadius,
            int worldObjectId,
            Thing sourceLauncher)
        {
            originTile = origin;
            destinationTile = destination;
            totalTicks = Mathf.Max(15, travelTicks);
            ticksLeft = totalTicks;
            strikeKind = kind;
            worldDamage = damage;
            goodwillPenalty = goodwill;
            previewRadius = strikePreviewRadius;
            targetWorldObjectId = worldObjectId;
            launcher = sourceLauncher;
            awaitingTerminalTarget = false;
            Tile = origin;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref originTile, "originTile", PlanetTile.Invalid);
            Scribe_Values.Look(ref destinationTile, "destinationTile", PlanetTile.Invalid);
            Scribe_Values.Look(ref totalTicks, "totalTicks", 60);
            Scribe_Values.Look(ref ticksLeft, "ticksLeft", 60);
            Scribe_Values.Look(ref strikeKind, "strikeKind", RukayaInMapStrikeKind.TacticalAntigrain);
            Scribe_Values.Look(ref worldDamage, "worldDamage", 100f);
            Scribe_Values.Look(ref goodwillPenalty, "goodwillPenalty", -60);
            Scribe_Values.Look(ref previewRadius, "previewRadius", 18f);
            Scribe_Values.Look(ref targetWorldObjectId, "targetWorldObjectId", -1);
            Scribe_References.Look(ref launcher, "launcher");
            Scribe_Values.Look(ref awaitingTerminalTarget, "awaitingTerminalTarget", false);
        }

        protected override void TickInterval(int delta)
        {
            base.TickInterval(delta);

            if (awaitingTerminalTarget)
            {
                if (Current.Game.FindMap(destinationTile) == null)
                {
                    awaitingTerminalTarget = false;
                    RukayaWorldStrikeUtility.ResolveUngeneratedStrike(this);
                    Destroy();
                }
                return;
            }

            ticksLeft -= delta;
            if (ticksLeft <= 0)
            {
                ticksLeft = 0;
                Tile = destinationTile;
                OnArrivedAtDestination();
                return;
            }

            if (originTile.Valid && destinationTile.Valid
                && originTile.Layer != destinationTile.Layer
                && TravelProgress >= 0.5f
                && Tile != destinationTile)
            {
                Tile = destinationTile;
            }
        }

        private void OnArrivedAtDestination()
        {
            Map targetMap = Current.Game.FindMap(destinationTile);
            if (targetMap != null)
            {
                awaitingTerminalTarget = true;
                RukayaWorldStrikeUtility.EnterTerminalGuidance(this, targetMap);
                return;
            }

            RukayaWorldStrikeUtility.ResolveUngeneratedStrike(this);
            Destroy();
        }

        public void ExecuteTerminalStrikeOnCell(Map targetMap, IntVec3 targetCell)
        {
            if (Destroyed || targetMap == null || !targetCell.IsValid || !targetCell.InBounds(targetMap))
                return;

            awaitingTerminalTarget = false;
            RukayaWorldStrikeUtility.RemoveTerminalGuidanceLettersFor(this);
            targetMap.GetComponent<MapComponent_RukayaSAMRaids>()?.EnqueueInMapStrike(
                targetCell, launcher, strikeKind, delayTicks: 10);

            Messages.Message(
                "Rukaya_WorldStrike_TerminalLocked_Msg".Translate(Label),
                new TargetInfo(targetCell, targetMap),
                MessageTypeDefOf.NeutralEvent,
                historical: false);

            Destroy();
        }

        public void AbortTerminalGuidance()
        {
            if (Destroyed)
                return;

            awaitingTerminalTarget = false;
            RukayaWorldStrikeUtility.RemoveTerminalGuidanceLettersFor(this);
            Messages.Message(
                "Rukaya_WorldStrike_Aborted_Msg".Translate(Label),
                new GlobalTargetInfo(destinationTile),
                MessageTypeDefOf.NeutralEvent,
                historical: false);
            Destroy();
        }

        public override void PostRemove()
        {
            RukayaWorldStrikeUtility.RemoveTerminalGuidanceLettersFor(this);
            base.PostRemove();
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in base.GetGizmos())
                yield return gizmo;

            if (!awaitingTerminalTarget)
                yield break;

            yield return new Command_Action
            {
                defaultLabel = "Rukaya_WorldStrike_TerminalGizmo_Label".Translate(),
                defaultDesc = "Rukaya_WorldStrike_TerminalGizmo_Desc".Translate(),
                icon = ExpandingIcon,
                action = () =>
                {
                    Map map = Current.Game.FindMap(destinationTile);
                    if (map != null)
                        RukayaWorldStrikeUtility.BeginTerminalMapTargeting(this, map);
                }
            };

            yield return new Command_Action
            {
                defaultLabel = "Rukaya_WorldStrike_AbortGizmo_Label".Translate(),
                defaultDesc = "Rukaya_WorldStrike_AbortGizmo_Desc".Translate(),
                icon = TexCommand.CannotShoot,
                action = AbortTerminalGuidance
            };
        }

        public override string GetInspectString()
        {
            string baseStr = base.GetInspectString();
            string status = awaitingTerminalTarget
                ? "Rukaya_WorldStrike_Inspect_AwaitingTerminal".Translate().Resolve()
                : "Rukaya_WorldStrike_Inspect_ETA".Translate(ticksLeft.ToStringTicksToPeriod()).Resolve();
            if (string.IsNullOrEmpty(baseStr))
                return status;
            return baseStr + "\n" + status;
        }

        public override void Draw()
        {
            Material mat = Material;
            if (mat == null || !Tile.Valid)
                return;

            float averageTileSize = destinationTile.Valid ? destinationTile.Layer.AverageTileSize : Tile.Layer.AverageTileSize;
            float rawTransitionPct = ExpandableWorldObjectsUtility.RawTransitionPct;
            float altOffset = DrawAltitude + Rand.RangeSeeded(0f, 0.01f, ID) + def.drawAltitudeOffset;
            Vector3 pos = DrawPos;
            Vector3 normal = pos.normalized;

            Vector3 tangent;
            if (!awaitingTerminalTarget && originTile.Valid && destinationTile.Valid && originTile != destinationTile)
            {
                float pct = TravelProgress;
                Vector3 ahead = pct < 0.98f ? EvaluateTrajectoryPos(Mathf.Min(1f, pct + 0.02f)) : EndPos;
                tangent = Vector3.ProjectOnPlane(ahead - pos, normal);
            }
            else
            {
                tangent = Vector3.ProjectOnPlane(Vector3.up, normal);
            }
            if (tangent.sqrMagnitude < 1e-6f)
                tangent = Vector3.ProjectOnPlane(Vector3.forward, normal);

            Quaternion q = Quaternion.LookRotation(tangent.normalized, normal);
            float scaleFactor = strikeKind == RukayaInMapStrikeKind.TacticalAntigrain ? 1.45f : 1.7f;
            float size = scaleFactor * averageTileSize;
            Matrix4x4 matrix = Matrix4x4.TRS(pos + normal * altOffset, q, new Vector3(size, 1f, size));

            if (def.expandingIcon && rawTransitionPct > 0f && !ExpandableWorldObjectsUtility.HiddenByRules(this))
            {
                Color color = mat.color;
                float alpha = 1f - rawTransitionPct;
                if (alpha <= 0.001f)
                    return;
                SharedPropBlock.SetColor(ShaderPropertyIDs.Color, new Color(color.r, color.g, color.b, color.a * alpha));
                Graphics.DrawMesh(MeshPool.plane10, matrix, mat, WorldCameraManager.WorldLayer, null, 0, SharedPropBlock);
            }
            else
            {
                Graphics.DrawMesh(MeshPool.plane10, matrix, mat, WorldCameraManager.WorldLayer);
            }
        }

        public override void DrawExtraSelectionOverlays()
        {
            base.DrawExtraSelectionOverlays();
            if (!originTile.Valid || !destinationTile.Valid)
                return;

            Vector3 end = EndPos;
            if (!awaitingTerminalTarget)
            {
                const int segments = 24;
                float startPct = TravelProgress;
                Vector3 prev = EvaluateTrajectoryPos(startPct);
                prev += prev.normalized * 0.06f;
                for (int i = 1; i <= segments; i++)
                {
                    float t = Mathf.Lerp(startPct, 1f, i / (float)segments);
                    Vector3 p = EvaluateTrajectoryPos(t);
                    Vector3 lifted = p + p.normalized * 0.06f;
                    GenDraw.DrawWorldLineBetween(prev, lifted, 1.35f);
                    prev = lifted;
                }
            }

            WorldRendererUtility.DrawQuadTangentialToPlanet(
                end,
                0.85f * destinationTile.Layer.AverageTileSize,
                0.06f,
                WorldMaterials.CurTargetingMat);
        }
    }
}
