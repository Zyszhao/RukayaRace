using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    public class CompRukayaSAMExplosive : CompExplosive
    {
        private static readonly Color DetonationOrangePrimary = new Color(0.95f, 0.36f, 0.06f, 0.92f);
        private static readonly Color DetonationOrangeDeep = new Color(0.84f, 0.25f, 0.04f, 0.88f);
        private static readonly Color DetonationFlashColor = new Color(1f, 0.56f, 0.14f, 0.92f);

        private static FleckDef cachedOrangeSmokeDef;
        private static FleckDef cachedFlashDef;

        private bool HasVolatilePropellant
        {
            get
            {
                CompRukayaSAMLauncher sam = parent.GetComp<CompRukayaSAMLauncher>();
                if (sam != null)
                    return sam.HasPropellant;
                CompRefuelable refuelable = parent.GetComp<CompRefuelable>();
                return refuelable != null && refuelable.Fuel > 0.01f;
            }
        }

        protected override bool CanEverExplodeFromDamage => HasVolatilePropellant && base.CanEverExplodeFromDamage;

        public override void CompTick()
        {
            if (wickStarted && !HasVolatilePropellant)
                StopWick();
            base.CompTick();
        }

        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            bool willDetonateOnKill = !destroyedThroughDetonation
                && ((mode == DestroyMode.KillFinalize && Props.explodeOnKilled) || Props.explodeOnDestroyed)
                && HasVolatilePropellant
                && ExplosiveRadius() > 0f;

            Vector3 pos = parent.DrawPos;
            int seed = parent.thingIDNumber;

            base.PostDestroy(mode, previousMap);

            if ((destroyedThroughDetonation || willDetonateOnKill) && previousMap != null)
                EmitHypergolicDetonationCloud(pos, previousMap, seed);
        }

        private static void EmitHypergolicDetonationCloud(Vector3 origin, Map map, int seed)
        {
            FleckDef smokeDef = cachedOrangeSmokeDef
                ?? (cachedOrangeSmokeDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_UDMHOrangeSmoke") ?? FleckDefOf.Smoke);
            FleckDef flashDef = cachedFlashDef
                ?? (cachedFlashDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_MissileIgnitionFlash") ?? FleckDefOf.FireGlow);

            Rand.PushState(unchecked(seed * 733 ^ Find.TickManager.TicksGame));
            try
            {
                if (smokeDef != null)
                {
                    for (int i = 0; i < 14; i++)
                    {
                        float angle = (i / 14f) * Mathf.PI * 2f + Rand.Range(-0.22f, 0.22f);
                        float dist = Rand.Range(0.2f, 2.4f);
                        Vector3 offset = new Vector3(Mathf.Cos(angle) * dist, 0f, Mathf.Sin(angle) * dist);
                        Vector3 spawnPos = origin + offset;
                        if (!spawnPos.InBounds(map))
                            continue;

                        FleckCreationData smoke = FleckMaker.GetDataStatic(spawnPos, map, smokeDef, Rand.Range(2.4f, 4.2f));
                        smoke.rotationRate = Rand.Range(-32f, 32f);
                        smoke.velocity = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * Rand.Range(0.8f, 2.2f);
                        smoke.instanceColor = (i % 2 == 0) ? DetonationOrangePrimary : DetonationOrangeDeep;
                        map.flecks.CreateFleck(smoke);
                    }
                }

                if (flashDef != null)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        Vector3 offset = new Vector3(Rand.Range(-1.1f, 1.1f), 0f, Rand.Range(-1.1f, 1.1f));
                        Vector3 spawnPos = origin + offset;
                        if (!spawnPos.InBounds(map))
                            continue;

                        FleckCreationData flash = FleckMaker.GetDataStatic(spawnPos, map, flashDef, Rand.Range(2.6f, 4.0f));
                        flash.instanceColor = DetonationFlashColor;
                        map.flecks.CreateFleck(flash);
                    }
                }
            }
            finally
            {
                Rand.PopState();
            }
        }
    }
}
