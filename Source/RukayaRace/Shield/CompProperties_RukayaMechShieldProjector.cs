using UnityEngine;
using Verse;

namespace RukayaRace.Shield
{
    public class CompProperties_RukayaMechShieldProjector : CompProperties
    {
        public bool requireAwake = true;
        public bool requireEnergy = true;
        public float minEnergyPercent = 0f;

        public float shieldRange = 10.9f;
        public int maxLinks = 10;
        public int scanIntervalTicks = 20;

        public float baseShieldMax = 80f;
        public float largeUnitBodySizeThreshold = 1.8f;
        public float largeUnitShieldMax = 120f;
        public float initialShieldFraction = 0.35f;

        // 总回盾功率由当前总链接人数平分，单目标回盾速度受最大上限约束。
        public float totalRechargePerSecond = 40f;
        public float maxSingleRechargePerSecond = 12f;

        // 冷却（tick）：本体受 EMP 瘫痪、单体受 EMP 失稳、单体破盾重组、宿主失联短暂缓冲。
        public int hostEmpCooldownTicks = 1500;
        public int targetEmpCooldownTicks = 900;
        public int targetBreakCooldownTicks = 900;
        public int hostCollapseGraceCooldownTicks = 180;

        public Color shieldColor = new Color(0.45f, 0.92f, 1f, 1f);

        public HediffDef projectedHediff;
        public HediffDef brokenCooldownHediff;
        public HediffDef empDisruptedHediff;

        public CompProperties_RukayaMechShieldProjector()
        {
            this.compClass = typeof(CompRukayaMechShieldProjector);
        }
    }
}
