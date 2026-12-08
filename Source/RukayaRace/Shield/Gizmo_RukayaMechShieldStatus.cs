using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Shield
{
    [StaticConstructorOnStartup]
    public class Gizmo_RukayaMechShieldStatus : Gizmo
    {
        private const float GizmoWidth = 170f;
        private const float GizmoHeight = 75f;

        private readonly CompRukayaMechShieldProjector projector;

        private static readonly Texture2D ActiveBarTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.24f, 0.56f, 0.68f));
        private static readonly Texture2D EmpBarTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.45f, 0.25f, 0.58f));
        private static readonly Texture2D EmptyBarTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.03f, 0.035f, 0.05f));

        public Gizmo_RukayaMechShieldStatus(CompRukayaMechShieldProjector projector)
        {
            this.projector = projector;
            this.Order = -100f;
        }

        public override float GetWidth(float maxWidth)
        {
            return GizmoWidth;
        }

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect rect = new Rect(topLeft.x, topLeft.y, GizmoWidth, GizmoHeight);
            Rect inner = rect.ContractedBy(6f);
            Widgets.DrawWindowBackground(rect);

            Text.Font = GameFont.Tiny;
            Rect titleRect = inner;
            titleRect.height = inner.height * 0.45f;
            Widgets.Label(titleRect, "Rukaya_ShieldProjectorGizmoTitle".Translate());

            Rect barRect = inner;
            barRect.yMin = inner.y + inner.height * 0.48f;

            bool empDown = this.projector.EmpCooldownTicksLeft > 0;
            float fillPercent;
            string barText;
            Texture2D barTex;

            if (empDown)
            {
                int total = Mathf.Max(1, this.projector.Props.hostEmpCooldownTicks);
                fillPercent = 1f - Mathf.Clamp01((float)this.projector.EmpCooldownTicksLeft / total);
                barText = "Rukaya_ShieldProjectorGizmoEmp".Translate(this.projector.EmpCooldownTicksLeft.ToStringSecondsFromTicks("0.0"));
                barTex = EmpBarTex;
            }
            else if (!this.projector.CanOperate())
            {
                fillPercent = 0f;
                barText = "Rukaya_ShieldProjectorGizmoOffline".Translate();
                barTex = EmptyBarTex;
            }
            else
            {
                int count = this.projector.ActiveLinkCount;
                int max = Mathf.Max(1, this.projector.Props.maxLinks);
                fillPercent = Mathf.Clamp01((float)count / max);
                barText = "Rukaya_ShieldProjectorGizmoLinks".Translate(count, max);
                barTex = ActiveBarTex;
            }

            Widgets.FillableBar(barRect, fillPercent, barTex, EmptyBarTex, false);

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(barRect, barText);
            Text.Anchor = TextAnchor.UpperLeft;

            if (Mouse.IsOver(rect))
            {
                Widgets.DrawHighlight(rect);
                TooltipHandler.TipRegion(rect, new TipSignal(this.GetTooltip(), Gen.HashCombineInt(this.GetHashCode(), 482917)));
            }

            return new GizmoResult(GizmoState.Clear);
        }

        private string GetTooltip()
        {
            return "Rukaya_ShieldProjectorGizmoTooltip".Translate(
                this.projector.ActiveLinkCount,
                this.projector.Props.maxLinks,
                this.projector.CurrentPerTargetRechargePerSecond.ToString("0.0"),
                this.projector.Props.totalRechargePerSecond.ToString("0"),
                this.projector.Props.baseShieldMax.ToString("0"),
                this.projector.Props.largeUnitShieldMax.ToString("0"),
                this.projector.Props.shieldRange.ToString("0.0"));
        }
    }
}
