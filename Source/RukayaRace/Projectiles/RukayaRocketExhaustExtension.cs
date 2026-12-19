using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    public class RukayaRocketExhaustExtension : DefModExtension
    {
        public float nozzleOffsetFraction = 0.4f;
        public float plumeLength = 0.95f;
        public float plumeWidth = 0.34f;
        public Color outerColor = new Color(1f, 0.38f, 0.06f, 0.90f);
        public Color coreColor = new Color(1f, 0.95f, 0.72f, 1f);
        public Color glowColor = new Color(1f, 0.50f, 0.12f, 0.48f);
        public float glowScale = 1.0f;
        public float smokeSize = 0f;
        public int smokeIntervalTicks = 2;
    }
}
