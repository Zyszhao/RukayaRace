using UnityEngine;
using Verse;

namespace RukayaRace.Shield
{
    /// <summary>
    /// 挂在受护盾机械体保护的友军身上的轻量状态标记，用于在健康面板展示当前投射护盾值。
    /// 真实数值与生命周期由宿主 CompRukayaMechShieldProjector 与 MapComponent_RukayaShieldNetwork 维护。
    /// </summary>
    public class Hediff_RukayaProjectedShield : HediffWithComps
    {
        public override bool ShouldRemove
        {
            get
            {
                if (this.pawn == null || this.pawn.Dead || !this.pawn.Spawned || this.pawn.MapHeld == null)
                {
                    return true;
                }

                MapComponent_RukayaShieldNetwork network = this.pawn.MapHeld.GetComponent<MapComponent_RukayaShieldNetwork>();
                return network == null || !network.TryGetActiveLink(this.pawn, out _, out _);
            }
        }

        public override string LabelInBrackets
        {
            get
            {
                if (this.pawn != null && this.pawn.Spawned && this.pawn.MapHeld != null)
                {
                    MapComponent_RukayaShieldNetwork network = this.pawn.MapHeld.GetComponent<MapComponent_RukayaShieldNetwork>();
                    if (network != null && network.TryGetActiveLink(this.pawn, out _, out ShieldLinkState slot) && slot != null)
                    {
                        return Mathf.RoundToInt(slot.currentShield) + "/" + Mathf.RoundToInt(slot.maxShield);
                    }
                }

                return base.LabelInBrackets;
            }
        }

        public override string TipStringExtra
        {
            get
            {
                if (this.pawn != null && this.pawn.Spawned && this.pawn.MapHeld != null)
                {
                    MapComponent_RukayaShieldNetwork network = this.pawn.MapHeld.GetComponent<MapComponent_RukayaShieldNetwork>();
                    if (network != null && network.TryGetActiveLink(this.pawn, out CompRukayaMechShieldProjector host, out ShieldLinkState slot)
                        && host?.parent != null && slot != null)
                    {
                        return "Rukaya_ShieldProjectedHediffTip".Translate(
                            host.parent.LabelShortCap,
                            Mathf.RoundToInt(slot.currentShield),
                            Mathf.RoundToInt(slot.maxShield),
                            host.CurrentPerTargetRechargePerSecond.ToString("0.0"));
                    }
                }

                return base.TipStringExtra;
            }
        }
    }
}
