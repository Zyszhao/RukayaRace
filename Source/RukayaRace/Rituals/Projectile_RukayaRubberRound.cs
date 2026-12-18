using RimWorld;
using Verse;
using Verse.AI.Group;
using Verse.Sound;

namespace RukayaRace.Rituals
{
    public class Projectile_RukayaRubberRound : Projectile
    {
        public bool intendedHit = true;

        protected override void Impact(Thing hitThing, bool blockedByShield = false)
        {
            Map map = Map;
            GenClamor.DoClamor(this, 6f, ClamorDefOf.Impact);

            if (map != null)
            {
                if (intendedHit)
                {
                    FleckMaker.ThrowMicroSparks(ExactPosition, map);
                    SoundDef impactSound = DefDatabase<SoundDef>.GetNamedSilentFail("BulletImpact_Flesh") ?? SoundDefOf.BulletImpact_Ground;
                    impactSound?.PlayOneShot(new TargetInfo(ExactPosition.ToIntVec3(), map));
                }
                else
                {
                    FleckMaker.ThrowDustPuff(ExactPosition, map, 0.7f);
                    SoundDefOf.BulletImpact_Ground?.PlayOneShot(new TargetInfo(ExactPosition.ToIntVec3(), map));
                }
            }

            if (launcher is Pawn shooter && shooter.GetLord()?.LordJob is LordJob_Ritual_PistolDuel duel)
            {
                duel.Notify_RoundImpact(shooter, intendedTarget.Thing as Pawn, intendedHit);
            }

            Destroy();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref intendedHit, "intendedHit", defaultValue: true);
        }
    }
}
