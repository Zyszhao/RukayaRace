using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RukayaRace.AirDefense
{
    [HarmonyPatch(typeof(RefuelWorkGiverUtility), nameof(RefuelWorkGiverUtility.CanRefuel))]
    public static class Patch_RefuelWorkGiverUtility_CanRefuel_RukayaSAM
    {
        [HarmonyPrefix]
        public static bool Prefix(Thing t, ref bool __result)
        {
            if (t?.TryGetComp<CompRukayaSAMLauncher>() != null)
            {
                __result = false;
                return false;
            }
            return true;
        }
    }

    public class WorkGiver_RukayaAssembleSAMMissile : WorkGiver_Scanner
    {
        private static JobDef cachedAssembleJobDef;

        public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.Undefined);
        public override PathEndMode PathEndMode => PathEndMode.Touch;

        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            if (pawn?.Map == null)
                return true;
            List<ThingDef> defs = RukayaAirDefenseDefCache.SAMLauncherDefs;
            for (int i = 0; i < defs.Count; i++)
            {
                if (pawn.Map.listerThings.ThingsOfDef(defs[i]).Count > 0)
                    return false;
            }
            return true;
        }

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            if (pawn?.Map == null)
                yield break;
            List<ThingDef> defs = RukayaAirDefenseDefCache.SAMLauncherDefs;
            for (int i = 0; i < defs.Count; i++)
            {
                List<Thing> things = pawn.Map.listerThings.ThingsOfDef(defs[i]);
                for (int j = 0; j < things.Count; j++)
                    yield return things[j];
            }
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            CompRukayaSAMLauncher sam = t?.TryGetComp<CompRukayaSAMLauncher>();
            if (sam == null || t.Fogged() || sam.MissileAssembled || sam.LaunchInProgress || t.Faction != pawn.Faction)
                return false;
            if (!forced && !sam.AllowAutoReload)
                return false;
            if (t.IsForbidden(pawn))
                return false;
            if (!pawn.CanReserveAndReach(t, PathEndMode.Touch, Danger.Deadly, 1, -1, null, forced))
                return false;

            if (!sam.HasAllIngredientsDelivered)
            {
                if (FindFirstAvailableIngredient(pawn, sam, out ThingDef firstMissingDef) == null)
                {
                    if (forced && firstMissingDef != null)
                        JobFailReason.Is("Rukaya_SAM_NoComponents".Translate(firstMissingDef.label));
                    return false;
                }
            }

            return true;
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            CompRukayaSAMLauncher sam = t?.TryGetComp<CompRukayaSAMLauncher>();
            if (sam == null)
                return null;
            JobDef jobDef = cachedAssembleJobDef ??= DefDatabase<JobDef>.GetNamed("Rukaya_AssembleSAMMissile");
            if (!sam.HasAllIngredientsDelivered)
            {
                Thing source = FindFirstAvailableIngredient(pawn, sam, out _);
                if (source == null)
                    return null;
                Job job = JobMaker.MakeJob(jobDef, t, source);
                job.count = sam.GetNeededCount(source.def);
                job.playerForced = forced;
                return job;
            }
            Job workJob = JobMaker.MakeJob(jobDef, t);
            workJob.playerForced = forced;
            return workJob;
        }

        private static Thing FindFirstAvailableIngredient(Pawn pawn, CompRukayaSAMLauncher sam, out ThingDef firstMissingDef)
        {
            firstMissingDef = null;
            IReadOnlyList<ThingDefCountClass> reqs = sam.RequiredIngredients;
            for (int i = 0; i < reqs.Count; i++)
            {
                ThingDefCountClass req = reqs[i];
                if (sam.GetNeededCount(req.thingDef) <= 0)
                    continue;
                if (firstMissingDef == null)
                    firstMissingDef = req.thingDef;
                Thing source = FindComponentSource(pawn, req.thingDef);
                if (source != null)
                    return source;
            }
            return null;
        }

        internal static Thing FindComponentSource(Pawn pawn, ThingDef ingredientDef)
        {
            if (pawn == null || ingredientDef == null)
                return null;
            Thing carried = pawn.carryTracker?.CarriedThing;
            if (carried != null)
            {
                if (!carried.Destroyed && carried.def == ingredientDef && carried.stackCount > 0)
                    return carried;
                return null;
            }

            return GenClosest.ClosestThingReachable(
                pawn.Position,
                pawn.Map,
                ThingRequest.ForDef(ingredientDef),
                PathEndMode.ClosestTouch,
                TraverseParms.For(pawn),
                9999f,
                x => !x.IsForbidden(pawn) && x.def == ingredientDef && x.stackCount > 0 && pawn.CanReserve(x));
        }
    }

    public class JobDriver_RukayaAssembleSAMMissile : JobDriver
    {
        private const TargetIndex LauncherInd = TargetIndex.A;
        private const TargetIndex ComponentInd = TargetIndex.B;

        private Thing Launcher => job.GetTarget(LauncherInd).Thing;
        private CompRukayaSAMLauncher SamComp => Launcher?.TryGetComp<CompRukayaSAMLauncher>();
        private Thing ComponentStack => job.GetTarget(ComponentInd).Thing;
        private bool CarryingComponentStack => ComponentStack != null && ComponentStack == pawn.carryTracker?.CarriedThing;

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            if (!pawn.Reserve(Launcher, job, 1, -1, null, errorOnFailed))
                return false;
            if (job.GetTarget(ComponentInd).HasThing && !CarryingComponentStack)
            {
                Thing comp = ComponentStack;
                int reserveCount = Mathf.Min(Mathf.Max(1, job.count), comp.stackCount);
                if (!pawn.Reserve(comp, job, 1, reserveCount, null, errorOnFailed))
                    return false;
            }
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(LauncherInd);
            AddEndCondition(() =>
            {
                CompRukayaSAMLauncher sam = SamComp;
                return (sam == null || sam.MissileAssembled || sam.LaunchInProgress) ? JobCondition.Succeeded : JobCondition.Ongoing;
            });
            AddFailCondition(() => !job.playerForced && SamComp != null && !SamComp.AllowAutoReload);

            if (job.GetTarget(ComponentInd).HasThing)
            {
                if (!CarryingComponentStack)
                {
                    yield return Toils_General.DoAtomic(() =>
                    {
                        if (SamComp != null && ComponentStack != null)
                            job.count = SamComp.GetNeededCount(ComponentStack.def);
                    });
                    Toil reserveComp = Toils_Reserve.Reserve(ComponentInd);
                    yield return reserveComp;
                    yield return Toils_Goto.GotoThing(ComponentInd, PathEndMode.ClosestTouch)
                        .FailOnDespawnedNullOrForbidden(ComponentInd)
                        .FailOnSomeonePhysicallyInteracting(ComponentInd);
                    yield return Toils_Haul.StartCarryThing(ComponentInd, putRemainderInQueue: false, subtractNumTakenFromJobCount: true)
                        .FailOnDestroyedNullOrForbidden(ComponentInd);
                    yield return Toils_Haul.CheckForGetOpportunityDuplicate(reserveComp, ComponentInd, TargetIndex.None, takeFromValidStorage: true);
                }

                yield return Toils_Goto.GotoThing(LauncherInd, PathEndMode.Touch);
                Toil deposit = ToilMaker.MakeToil("DepositSAMComponents");
                deposit.initAction = () =>
                {
                    CompRukayaSAMLauncher sam = SamComp;
                    if (sam == null)
                        return;
                    sam.DepositIngredientFromCarried(pawn);
                    if (!sam.HasAllIngredientsDelivered)
                        EndJobWith(JobCondition.Succeeded);
                };
                deposit.defaultCompleteMode = ToilCompleteMode.Instant;
                yield return deposit;
            }
            else
            {
                yield return Toils_Goto.GotoThing(LauncherInd, PathEndMode.Touch);
            }

            Toil assemble = ToilMaker.MakeToil("AssembleSAMMissile");
            assemble.tickIntervalAction = delta =>
            {
                CompRukayaSAMLauncher sam = SamComp;
                if (sam == null || sam.MissileAssembled || sam.LaunchInProgress)
                {
                    ReadyForNextToil();
                    return;
                }
                float rate = Mathf.Clamp(pawn.GetStatValue(StatDefOf.GeneralLaborSpeed), 0.5f, 2.0f);
                if (sam.DoAssemblyWork(delta * rate))
                    ReadyForNextToil();
            };
            assemble.defaultCompleteMode = ToilCompleteMode.Never;
            assemble.WithProgressBar(LauncherInd, () => SamComp?.AssemblyWorkProgress ?? 1f);
            assemble.WithEffect(EffecterDefOf.ConstructMetal, LauncherInd);
            assemble.FailOnCannotTouch(LauncherInd, PathEndMode.Touch);
            yield return assemble;
        }
    }

    public class WorkGiver_RukayaFuelSAMPropellant : WorkGiver_Scanner
    {
        private static JobDef cachedFuelJobDef;

        public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.Undefined);
        public override PathEndMode PathEndMode => PathEndMode.Touch;

        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            if (pawn?.Map == null)
                return true;
            List<ThingDef> defs = RukayaAirDefenseDefCache.SAMLauncherDefs;
            for (int i = 0; i < defs.Count; i++)
            {
                if (pawn.Map.listerThings.ThingsOfDef(defs[i]).Count > 0)
                    return false;
            }
            return true;
        }

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            if (pawn?.Map == null)
                yield break;
            List<ThingDef> defs = RukayaAirDefenseDefCache.SAMLauncherDefs;
            for (int i = 0; i < defs.Count; i++)
            {
                List<Thing> things = pawn.Map.listerThings.ThingsOfDef(defs[i]);
                for (int j = 0; j < things.Count; j++)
                    yield return things[j];
            }
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            CompRukayaSAMLauncher sam = t?.TryGetComp<CompRukayaSAMLauncher>();
            CompRefuelable refuelable = t?.TryGetComp<CompRefuelable>();
            if (sam == null || refuelable == null || t.Fogged() || t.Faction != pawn.Faction || t.IsForbidden(pawn))
                return false;
            // Do not report a failure reason before assembly; the player should see the Assemble option instead.
            if (!sam.MissileAssembled || sam.LaunchInProgress)
                return false;
            if (refuelable.IsFull)
                return false;
            if (!forced && (!refuelable.allowAutoRefuel || !refuelable.ShouldAutoRefuelNow))
                return false;
            if (!pawn.CanReserve(t, 1, -1, null, forced))
                return false;

            if (FindBestFuel(pawn, refuelable) == null)
            {
                JobFailReason.Is("NoFuelToRefuel".Translate(refuelable.Props.fuelFilter.Summary));
                return false;
            }
            return true;
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            CompRefuelable refuelable = t?.TryGetComp<CompRefuelable>();
            if (refuelable == null)
                return null;
            Thing fuel = FindBestFuel(pawn, refuelable);
            if (fuel == null)
                return null;
            JobDef jobDef = cachedFuelJobDef ??= DefDatabase<JobDef>.GetNamed("Rukaya_FuelSAMPropellant");
            Job job = JobMaker.MakeJob(jobDef, t, fuel);
            job.playerForced = forced;
            return job;
        }

        private static Thing FindBestFuel(Pawn pawn, CompRefuelable refuelable)
        {
            ThingFilter filter = refuelable.Props.fuelFilter;
            return GenClosest.ClosestThingReachable(
                pawn.Position,
                pawn.Map,
                filter.BestThingRequest,
                PathEndMode.ClosestTouch,
                TraverseParms.For(pawn),
                9999f,
                x => !x.IsForbidden(pawn) && filter.Allows(x) && pawn.CanReserve(x));
        }
    }
}
