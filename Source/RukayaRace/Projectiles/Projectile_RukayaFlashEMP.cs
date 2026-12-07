using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Projectiles
{
    /// <summary>
    /// Active-matter flashbang + EMP canister for Rukaya_GrenadePistol.
    /// Detonates immediately in an EMP burst (disrupting shields &amp; mechanoids) while
    /// blinding, slowing, and briefly staggering hostile pawns in the flash radius without starting fires.
    /// </summary>
    public class Projectile_RukayaFlashEMP : Projectile_Explosive
    {
        private RukayaFlashEMPProjectileExtension cachedFlashExtension;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = this.Map;
            IntVec3 impactCell = this.Position;
            Vector3 impactPos = this.ExactPosition;
            Pawn launcherPawn = this.launcher as Pawn;
            Faction launcherFaction = this.launcher?.Faction;

            base.Impact(hitThing, blockedByShield);

            if (blockedByShield || map == null || !impactCell.InBounds(map))
            {
                return;
            }

            RukayaFlashEMPProjectileExtension ext = this.FlashExtension;
            FleckMaker.Static(impactPos, map, FleckDefOf.ExplosionFlash, ext.flashVisualSize);
            FleckMaker.ThrowLightningGlow(impactPos, map, ext.flashVisualSize * 0.7f);
            FleckMaker.ThrowMicroSparks(impactPos, map);

            if (ext.flashRadius <= 0f)
            {
                return;
            }

            IReadOnlyList<Pawn> allPawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn pawn = allPawns[i];
                if (pawn == null || pawn.Dead || pawn.Destroyed || pawn == this.launcher)
                {
                    continue;
                }

                if (!IsHostileTarget(pawn, launcherPawn, launcherFaction))
                {
                    continue;
                }

                if (!pawn.Position.InHorDistOf(impactCell, ext.flashRadius))
                {
                    continue;
                }

                if (ext.flashHediff != null && pawn.health != null)
                {
                    Hediff existing = pawn.health.hediffSet?.GetFirstHediffOfDef(ext.flashHediff);
                    if (existing == null)
                    {
                        existing = HediffMaker.MakeHediff(ext.flashHediff, pawn);
                        pawn.health.AddHediff(existing);
                    }

                    HediffComp_Disappears disappears = existing.TryGetComp<HediffComp_Disappears>();
                    if (disappears != null && ext.flashDurationTicks > 0)
                    {
                        disappears.ticksToDisappear = Mathf.Max(disappears.ticksToDisappear, ext.flashDurationTicks);
                    }
                }

                if (ext.fleshStunTicks > 0 && pawn.RaceProps.IsFlesh && pawn.stances?.stunner != null)
                {
                    pawn.stances.stunner.StunFor(ext.fleshStunTicks, this.launcher, addBattleLog: false);
                }
            }
        }

        private static bool IsHostileTarget(Pawn target, Pawn launcherPawn, Faction launcherFaction)
        {
            if (launcherPawn != null)
            {
                return launcherPawn.HostileTo(target);
            }

            return launcherFaction != null && target.Faction != null && launcherFaction.HostileTo(target.Faction);
        }

        private RukayaFlashEMPProjectileExtension FlashExtension =>
            this.cachedFlashExtension
            ?? (this.cachedFlashExtension = this.def.GetModExtension<RukayaFlashEMPProjectileExtension>()
                ?? new RukayaFlashEMPProjectileExtension());
    }
}
