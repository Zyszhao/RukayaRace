using UnityEngine;
using Verse;

namespace RukayaRace.Shield
{
    public class ShieldLinkState : IExposable
    {
        public Pawn target;
        public float currentShield;
        public float maxShield;
        public int lastHitTick = -9999;
        public int lastKeepDisplayTick = -9999;
        public Vector3 impactAngleVect = Vector3.forward;

        public ShieldLinkState()
        {
        }

        public ShieldLinkState(Pawn target, float initialShield, float maxShield)
        {
            this.target = target;
            this.currentShield = initialShield;
            this.maxShield = maxShield;
        }

        public float FillPercent => this.maxShield > 0f ? Mathf.Clamp01(this.currentShield / this.maxShield) : 0f;

        public void ExposeData()
        {
            Scribe_References.Look(ref this.target, "target");
            Scribe_Values.Look(ref this.currentShield, "currentShield", 0f);
            Scribe_Values.Look(ref this.maxShield, "maxShield", 80f);
            Scribe_Values.Look(ref this.lastHitTick, "lastHitTick", -9999);
            Scribe_Values.Look(ref this.lastKeepDisplayTick, "lastKeepDisplayTick", -9999);
            Scribe_Values.Look(ref this.impactAngleVect, "impactAngleVect", Vector3.forward);
        }
    }
}
