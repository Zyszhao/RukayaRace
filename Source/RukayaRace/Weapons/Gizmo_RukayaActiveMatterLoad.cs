using System;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RukayaRace.Weapons
{
    [StaticConstructorOnStartup]
    public class Gizmo_RukayaActiveMatterLoad : Gizmo
    {
        private const float GizmoWidth = 235f;
        private const float GizmoHeight = 75f;
        private const float HorizontalPadding = 6f;
        private const float VerticalPadding = 4f;
        private const float HeaderHeight = 22f;
        private const float BodyTopGap = 1f;
        private const float ButtonSize = 44f;
        private const float ButtonHorizontalGap = 4f;
        private const float ButtonSectionGap = 6f;
        private const float BarHeight = 36f;
        private readonly CompRukayaActiveMatterWeapon weaponComp;
        private static bool draggingBar;
        private static readonly Texture2D BarTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.34f, 0.42f, 0.43f));
        private static readonly Texture2D BarHighlightTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.43f, 0.54f, 0.55f));
        private static readonly Texture2D EmptyBarTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.03f, 0.035f, 0.05f));
        private static readonly Texture2D TargetTex = SolidColorMaterials.NewSolidColorTexture(new Color(0.74f, 0.97f, 0.8f));
        private static readonly Texture2D ThresholdTex = SolidColorMaterials.NewSolidColorTexture(new Color(1f, 1f, 1f, 0.95f));

        public Gizmo_RukayaActiveMatterLoad(CompRukayaActiveMatterWeapon weaponComp)
        {
            this.weaponComp = weaponComp;
            this.Order = -100f;
        }

        private int StableTipSeed => this.weaponComp.parent?.thingIDNumber ?? this.weaponComp.GetHashCode();

        public override float GetWidth(float maxWidth)
        {
            return GizmoWidth;
        }

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect rect = new Rect(topLeft.x, topLeft.y, GizmoWidth, GizmoHeight);
            Rect contentRect = new Rect(
                rect.x + HorizontalPadding,
                rect.y + VerticalPadding,
                rect.width - HorizontalPadding * 2f,
                rect.height - VerticalPadding * 2f);
            Widgets.DrawWindowBackground(rect);

            bool mouseOverElement = false;
            Text.Font = GameFont.Small;

            Rect headerRect = new Rect(contentRect.x, contentRect.y, contentRect.width, HeaderHeight);
            this.DrawHeader(headerRect, ref mouseOverElement);

            Rect bodyRect = new Rect(
                contentRect.x,
                headerRect.yMax + BodyTopGap,
                contentRect.width,
                contentRect.yMax - (headerRect.yMax + BodyTopGap));

            int buttonCount = this.weaponComp.Props.allowAutoReload ? 2 : 1;
            float buttonsWidth = buttonCount * ButtonSize + (buttonCount - 1) * ButtonHorizontalGap;
            float barWidth = bodyRect.width - buttonsWidth - ButtonSectionGap;
            float barY = bodyRect.y + (bodyRect.height - BarHeight) * 0.5f;
            Rect barRect = new Rect(bodyRect.x, barY, barWidth, BarHeight);
            Rect buttonsRect = new Rect(bodyRect.xMax - buttonsWidth, bodyRect.y, buttonsWidth, bodyRect.height);

            float currentPercent = this.weaponComp.CurrentLoadPercent;
            float targetPercent = this.weaponComp.TargetLoadPercent;
            this.DrawBar(barRect, currentPercent, ref targetPercent);
            if (!Mathf.Approximately(targetPercent, this.weaponComp.TargetLoadPercent))
            {
                this.weaponComp.TargetLoadPercent = targetPercent;
            }

            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(barRect, "Rukaya_ActiveMatterTargetBar".Translate(this.weaponComp.TargetUnits));
            Text.Anchor = TextAnchor.UpperLeft;

            if (Mouse.IsOver(barRect))
            {
                mouseOverElement = true;
                TooltipHandler.TipRegion(
                    barRect,
                    new TipSignal(this.GetBarTooltip(), Gen.HashCombineInt(this.StableTipSeed, 8573612)));
            }

            this.DrawToggleButtons(buttonsRect, ref mouseOverElement);

            if (Mouse.IsOver(rect) && !mouseOverElement)
            {
                Widgets.DrawHighlight(rect);
                TooltipHandler.TipRegion(rect, new TipSignal(this.GetTooltip(), Gen.HashCombineInt(this.StableTipSeed, 8573615)));
            }

            return new GizmoResult(GizmoState.Clear);
        }

        private void DrawBar(Rect barRect, float currentPercent, ref float targetPercent)
        {
            bool mouseOver = Mouse.IsOver(barRect);
            Widgets.FillableBar(
                barRect,
                Mathf.Min(currentPercent, 1f),
                mouseOver ? BarHighlightTex : BarTex,
                EmptyBarTex,
                true);

            float draggedPercent = this.GetMouseTargetPercent(barRect);
            Event currentEvent = Event.current;
            if (currentEvent.type == EventType.MouseDown && currentEvent.button == 0 && mouseOver)
            {
                targetPercent = draggedPercent;
                draggingBar = true;
                currentEvent.Use();
            }

            if ((UnityGUIBugsFixer.MouseDrag(0) & draggingBar) && mouseOver)
            {
                if (Mathf.Abs(draggedPercent - targetPercent) > 1E-45f)
                {
                    SoundDefOf.DragSlider.PlayOneShotOnCamera(null);
                }

                targetPercent = draggedPercent;
                if (currentEvent.type == EventType.MouseDrag)
                {
                    currentEvent.Use();
                }
            }

            if ((currentEvent.type == EventType.MouseUp && currentEvent.button == 0) & draggingBar)
            {
                draggingBar = false;
                currentEvent.Use();
            }

            this.DrawThresholds(barRect);
            this.DrawTarget(barRect, draggingBar ? draggedPercent : targetPercent);
            GUI.color = Color.white;
        }

        private float GetMouseTargetPercent(Rect barRect)
        {
            int increments = Mathf.Max(1, this.weaponComp.MaxCapacity);
            float percent = (Event.current.mousePosition.x - barRect.x) / barRect.width;
            return Mathf.Clamp(Mathf.Round(percent * increments) / increments, 0f, 1f);
        }

        private void DrawThresholds(Rect barRect)
        {
            if (this.weaponComp.MaxCapacity <= 0)
            {
                return;
            }

            int stepUnits = Mathf.Max(1, this.weaponComp.UnitsPerContainer);
            for (int units = stepUnits; units < this.weaponComp.MaxCapacity; units += stepUnits)
            {
                float percent = (float)units / this.weaponComp.MaxCapacity;
                Rect position = new Rect
                {
                    x = barRect.x + 3f + (barRect.width - 8f) * percent,
                    y = barRect.y + barRect.height - 9f,
                    width = 2f,
                    height = 6f
                };
                GUI.DrawTexture(position, ThresholdTex);
            }
        }

        private void DrawTarget(Rect barRect, float percent)
        {
            float offset = Mathf.Round((barRect.width - 8f) * percent);
            GUI.DrawTexture(new Rect(barRect.x + 3f + offset, barRect.y, 2f, barRect.height), TargetTex);

            float xMin = Mathf.Floor(barRect.x + 2f + offset);
            float xMax = Mathf.Ceil(xMin + 4f);
            Rect capRect = new Rect
            {
                y = barRect.y - 3f,
                height = 5f,
                xMin = xMin,
                xMax = xMax
            };
            GUI.DrawTexture(capRect, TargetTex);

            Rect bottomCapRect = capRect;
            bottomCapRect.y = barRect.yMax - 2f;
            GUI.DrawTexture(bottomCapRect, TargetTex);
        }

        private string GetTooltip()
        {
            return "Rukaya_ActiveMatterLoadTooltip".Translate(
                this.weaponComp.CurrentUnits,
                this.weaponComp.MaxCapacity,
                this.weaponComp.TargetUnits,
                this.weaponComp.ActiveCostPerUse);
        }

        private string GetHeaderTooltip()
        {
            string modeLine = (this.weaponComp.ActiveMode
                ? "Rukaya_ActiveMatterModeOnShort"
                : "Rukaya_ActiveMatterModeOffShort").Translate();
            string text = "Rukaya_ActiveMatterLoadTitle".Translate() + "\n\n" + this.GetTooltip() + "\n" + modeLine;
            if (this.weaponComp.Props.allowAutoReload)
            {
                string reloadLine = (this.weaponComp.AutoReloadEnabled
                    ? "Rukaya_ActiveMatterAutoReloadOnShort"
                    : "Rukaya_ActiveMatterAutoReloadOffShort").Translate();
                text += "\n" + reloadLine;
            }

            return text;
        }

        private string GetBarTooltip()
        {
            return "Rukaya_ActiveMatterTargetBar".Translate(this.weaponComp.TargetUnits) + "\n\n" + this.GetTooltip();
        }

        private void DrawToggleButtons(Rect buttonsRect, ref bool mouseOverElement)
        {
            float buttonY = buttonsRect.y + (buttonsRect.height - ButtonSize) * 0.5f;

            Rect modeButtonRect = new Rect(buttonsRect.x, buttonY, ButtonSize, ButtonSize);
            Texture2D modeIcon = this.weaponComp.ActiveMode
                ? RukayaActiveMatterUtility.ModeOnIcon
                : RukayaActiveMatterUtility.ModeOffIcon;
            string modeDesc = "Rukaya_ActiveMatterModeCommandDesc".Translate(
                this.weaponComp.ActiveCostPerUse,
                this.weaponComp.CurrentUnits,
                this.weaponComp.MaxCapacity);
            this.DrawToggleButton(
                modeButtonRect,
                modeIcon,
                this.weaponComp.ActiveMode,
                "Rukaya_ActiveMatterModeCommandOn",
                "Rukaya_ActiveMatterModeCommandOff",
                modeDesc,
                8573613,
                () => this.weaponComp.ToggleActiveMode(),
                () => this.weaponComp.ActiveMode,
                ref mouseOverElement);

            if (this.weaponComp.Props.allowAutoReload)
            {
                Rect reloadButtonRect = new Rect(modeButtonRect.xMax + ButtonHorizontalGap, buttonY, ButtonSize, ButtonSize);
                Texture2D reloadIcon = this.weaponComp.AutoReloadEnabled
                    ? RukayaActiveMatterUtility.AutoReloadOnIcon
                    : RukayaActiveMatterUtility.AutoReloadOffIcon;
                this.DrawToggleButton(
                    reloadButtonRect,
                    reloadIcon,
                    this.weaponComp.AutoReloadEnabled,
                    "Rukaya_ActiveMatterAutoReloadCommandOn",
                    "Rukaya_ActiveMatterAutoReloadCommandOff",
                    "Rukaya_ActiveMatterAutoReloadCommandDesc".Translate(),
                    8573614,
                    () => this.weaponComp.ToggleAutoReload(),
                    () => this.weaponComp.AutoReloadEnabled,
                    ref mouseOverElement);
            }
        }

        private void DrawToggleButton(
            Rect buttonRect,
            Texture2D icon,
            bool currentState,
            string onTitleKey,
            string offTitleKey,
            string description,
            int tipSalt,
            Action toggleAction,
            Func<bool> getUpdatedState,
            ref bool mouseOverElement)
        {
            if (Mouse.IsOver(buttonRect))
            {
                mouseOverElement = true;
                Widgets.DrawHighlight(buttonRect);
                string title = (currentState ? onTitleKey : offTitleKey).Translate();
                TooltipHandler.TipRegion(
                    buttonRect,
                    new TipSignal(title + "\n\n" + description, Gen.HashCombineInt(this.StableTipSeed, tipSalt)));
            }

            if (Widgets.ButtonImage(buttonRect, icon))
            {
                toggleAction();
                (getUpdatedState() ? SoundDefOf.Tick_High : SoundDefOf.Tick_Low).PlayOneShotOnCamera();
            }
        }

        private void DrawHeader(Rect headerRect, ref bool mouseOverElement)
        {
            Rect left = headerRect;
            left.xMax -= 68f;
            Rect right = headerRect;
            right.xMin = left.xMax + 4f;
            Text.Anchor = TextAnchor.UpperLeft;
            Widgets.Label(left, "Rukaya_ActiveMatterLoadTitle".Translate());
            Text.Anchor = TextAnchor.UpperRight;
            Widgets.Label(right, this.weaponComp.CurrentUnits + " / " + this.weaponComp.MaxCapacity);
            Text.Anchor = TextAnchor.UpperLeft;

            if (Mouse.IsOver(headerRect))
            {
                mouseOverElement = true;
                Widgets.DrawHighlight(headerRect);
                TooltipHandler.TipRegion(
                    headerRect,
                    new TipSignal(this.GetHeaderTooltip(), Gen.HashCombineInt(this.StableTipSeed, 8573611)));
            }
        }
    }
}
