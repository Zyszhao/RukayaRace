using UnityEngine;
using Verse;

namespace RukayaRace.Weapons
{
    /// <summary>
    /// Configures a gun-driven burst finisher shot: after rapid continuous pulses, the final
    /// shot of each burst automatically fires a thicker, brighter beam with an enlarged muzzle
    /// flash, punchier cast sound, and guaranteed explosion at impact.
    /// </summary>
    public class RukayaFinisherBurstExtension : DefModExtension
    {
        public ThingDef normalFinisherProjectile;
        public ThingDef activeFinisherProjectile;
        public float finisherMuzzleFlashScale = 18f;
        public float finisherExtraFlashSize = 1.8f;
        public Color finisherFlashColor = new Color(1f, 0.56f, 0.24f, 1f);
        public SoundDef finisherSoundCast;
        public float finisherRadiatorHeatBonus = 0.35f;
    }
}
