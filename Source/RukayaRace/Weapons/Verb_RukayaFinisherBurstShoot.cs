using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RukayaRace.Weapons
{
    /// <summary>
    /// Overcharge burst verb whose final shot (burstShotsLeft == 1) automatically switches to a
    /// heavy explosive finisher beam driven by the weapon itself rather than target stacking.
    /// </summary>
    public class Verb_RukayaFinisherBurstShoot : Verb_RukayaOverchargeShoot
    {
        private bool IsFinisherShot => this.state == VerbState.Bursting && this.burstShotsLeft == 1;

        public override ThingDef Projectile
        {
            get
            {
                if (this.IsFinisherShot)
                {
                    RukayaFinisherBurstExtension ext = base.EquipmentSource?.def?.GetModExtension<RukayaFinisherBurstExtension>();
                    if (ext != null)
                    {
                        CompRukayaActiveMatterWeapon weaponComp = base.EquipmentSource?.GetComp<CompRukayaActiveMatterWeapon>();
                        bool useActive = weaponComp != null && weaponComp.ActiveMode && weaponComp.CanUseActiveModeNow();
                        ThingDef finisher = useActive
                            ? (ext.activeFinisherProjectile ?? ext.normalFinisherProjectile)
                            : ext.normalFinisherProjectile;
                        if (finisher != null)
                        {
                            return finisher;
                        }
                    }
                }

                return base.Projectile;
            }
        }

        protected override bool TryCastShot()
        {
            bool isFinisher = this.IsFinisherShot;
            bool result = base.TryCastShot();

            if (result && isFinisher && this.caster?.Map != null)
            {
                RukayaFinisherBurstExtension ext = base.EquipmentSource?.def?.GetModExtension<RukayaFinisherBurstExtension>();
                if (ext != null)
                {
                    if (ext.finisherMuzzleFlashScale > 0.01f)
                    {
                        FleckMaker.Static(this.caster.DrawPos, this.caster.Map, FleckDefOf.ShotFlash, ext.finisherMuzzleFlashScale);
                    }

                    if (ext.finisherExtraFlashSize > 0.01f)
                    {
                        FleckCreationData flash = FleckMaker.GetDataStatic(
                            this.caster.DrawPos,
                            this.caster.Map,
                            FleckDefOf.ExplosionFlash,
                            ext.finisherExtraFlashSize);
                        flash.instanceColor = ext.finisherFlashColor;
                        this.caster.Map.flecks.CreateFleck(flash);
                    }

                    ext.finisherSoundCast?.PlayOneShot(new TargetInfo(this.caster.Position, this.caster.MapHeld));

                    if (ext.finisherRadiatorHeatBonus > 0f)
                    {
                        base.EquipmentSource?.GetComp<CompRukayaWeaponRadiatorVFX>()?.AddBonusHeat(ext.finisherRadiatorHeatBonus);
                    }
                }
            }

            return result;
        }
    }
}
