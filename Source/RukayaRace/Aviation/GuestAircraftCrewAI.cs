using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RukayaAviation;

public class LordJob_RukayaGuestAircraftCrew : LordJob
{
    private Aircraft aircraft;

    public LordJob_RukayaGuestAircraftCrew() { }
    public LordJob_RukayaGuestAircraftCrew(Aircraft aircraft)
    {
        this.aircraft = aircraft;
    }

    public override bool AddFleeToil => false;
    public override bool IsCaravanSendable => false;

    public override StateGraph CreateGraph()
    {
        StateGraph graph = new StateGraph();
        LordToil_RukayaGuestAircraftCrew serviceToil = new LordToil_RukayaGuestAircraftCrew(aircraft);
        graph.AddToil(serviceToil);

        LordToil_ExitMap exitToil = new LordToil_ExitMap(LocomotionUrgency.Jog, canDig: false, interruptCurrentJob: true);
        graph.AddToil(exitToil);

        Transition toExit = new Transition(serviceToil, exitToil);
        toExit.AddTrigger(new Trigger_Custom(_ => aircraft == null || aircraft.Destroyed || !aircraft.Spawned || aircraft.guestAborted || aircraft.guestDepartedCleanly));
        graph.AddTransition(toExit);

        return graph;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_References.Look(ref aircraft, "aircraft");
    }
}

public class LordToil_RukayaGuestAircraftCrew : LordToil
{
    private Aircraft aircraft;

    public LordToil_RukayaGuestAircraftCrew(Aircraft aircraft)
    {
        this.aircraft = aircraft;
    }

    public override IntVec3 FlagLoc => aircraft != null && aircraft.Spawned ? aircraft.Position : IntVec3.Invalid;
    public override bool AllowSatisfyLongNeeds => true;

    public override void UpdateAllDuties()
    {
        IntVec3 center = aircraft != null && aircraft.Spawned ? aircraft.Position : IntVec3.Invalid;
        for (int i = 0; i < lord.ownedPawns.Count; i++)
        {
            Pawn p = lord.ownedPawns[i];
            if (p?.mindState == null) continue;
            if (!center.IsValid) center = p.Position;
            p.mindState.duty = new PawnDuty(DutyDefOf.Defend, center)
            {
                focusSecond = center,
                radius = 16f,
                wanderRadius = 11f
            };
        }
    }

    public override void LordToilTick()
    {
        base.LordToilTick();
        if (aircraft == null || aircraft.Destroyed || !aircraft.Spawned || aircraft.Map != Map) return;
        if (Find.TickManager.TicksGame % 60 != 0) return;

        JobDef repairJobDef = DefDatabase<JobDef>.GetNamedSilentFail("Rukaya_GuestRepairAircraft");
        JobDef boardJobDef = DefDatabase<JobDef>.GetNamedSilentFail("Rukaya_GuestBoardAircraft");

        if (aircraft.guestBoardingStarted && boardJobDef != null)
        {
            for (int i = 0; i < lord.ownedPawns.Count; i++)
            {
                Pawn p = lord.ownedPawns[i];
                if (!CanAssignServiceJob(p)) continue;
                if (p.CurJobDef == boardJobDef) continue;
                if (!p.CanReach(aircraft, PathEndMode.Touch, Danger.Deadly)) continue;
                Job job = JobMaker.MakeJob(boardJobDef, aircraft);
                p.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            }
            return;
        }

        if (!aircraft.IsGuestMissionServiceable || !aircraft.GuestNeedsRepair || repairJobDef == null) return;

        ThingDef packDef = Aircraft.RepairPackDef;
        if (packDef == null) return;

        // Avoid assigning repair while hostiles are immediately engaging around the aircraft.
        if (HasImmediateCombatThreatNearAircraft()) return;

        for (int i = 0; i < lord.ownedPawns.Count; i++)
        {
            Pawn p = lord.ownedPawns[i];
            if (!CanAssignServiceJob(p)) continue;
            if (aircraft.guestMechanics != null && aircraft.guestMechanics.Count > 0 && !aircraft.guestMechanics.Contains(p))
                continue;
            if (p.CurJobDef == repairJobDef) continue;

            Thing pack = FindReachableRepairPack(p, packDef);
            if (pack == null) continue;

            Job job = JobMaker.MakeJob(repairJobDef, aircraft, pack);
            job.count = 1;
            p.jobs.TryTakeOrderedJob(job, JobTag.Misc);
        }
    }

    private bool HasImmediateCombatThreatNearAircraft()
    {
        if (aircraft == null || !aircraft.Spawned || aircraft.Faction == null) return false;
        IReadOnlyList<Pawn> pawns = Map.mapPawns.AllPawnsSpawned;
        for (int i = 0; i < pawns.Count; i++)
        {
            Pawn other = pawns[i];
            if (other == null || other.Dead || other.Downed) continue;
            if (other.Faction != null && other.Faction.HostileTo(aircraft.Faction) && other.Position.InHorDistOf(aircraft.Position, 26f))
                return true;
        }
        return false;
    }

    private static bool CanAssignServiceJob(Pawn p)
    {
        return p != null && p.Spawned && !p.Dead && !p.Downed && !p.InMentalState && !p.Drafted
            && p.CurJobDef != JobDefOf.AttackMelee && p.CurJobDef != JobDefOf.AttackStatic;
    }

    public static Thing FindReachableRepairPack(Pawn pawn, ThingDef packDef)
    {
        if (pawn == null || pawn.Map == null || packDef == null) return null;
        return GenClosest.ClosestThingReachable(
            pawn.Position,
            pawn.Map,
            ThingRequest.ForDef(packDef),
            PathEndMode.ClosestTouch,
            TraverseParms.For(pawn, Danger.Some),
            9999f,
            t => t.Spawned && !t.Destroyed && !t.Fogged() && pawn.CanReserve(t)
                 && (pawn.Faction != Faction.OfPlayer || !t.IsForbidden(pawn)));
    }
}

public class JobDriver_RukayaGuestRepairAircraft : JobDriver
{
    private const TargetIndex AircraftInd = TargetIndex.A;
    private const TargetIndex PackInd = TargetIndex.B;
    private const int RepairWorkTicks = 420;

    private Aircraft TargetAircraft => job.GetTarget(AircraftInd).Thing as Aircraft;
    private Thing RepairPack => job.GetTarget(PackInd).Thing;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        return RepairPack != null && pawn.Reserve(RepairPack, job, 1, 1, null, errorOnFailed);
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOn(() => TargetAircraft == null || !TargetAircraft.IsGuestMissionServiceable || !TargetAircraft.GuestNeedsRepair);

        yield return Toils_Goto.GotoThing(PackInd, PathEndMode.ClosestTouch)
            .FailOnDespawnedOrNull(PackInd);

        yield return Toils_Haul.StartCarryThing(PackInd, putRemainderInQueue: false, subtractNumTakenFromJobCount: false)
            .FailOnDestroyedOrNull(PackInd);

        yield return Toils_Goto.GotoThing(AircraftInd, PathEndMode.Touch)
            .FailOnDespawnedOrNull(AircraftInd);

        Toil repair = Toils_General.Wait(RepairWorkTicks, AircraftInd);
        repair.WithProgressBarToilDelay(AircraftInd);
        repair.FailOnCannotTouch(AircraftInd, PathEndMode.Touch);
        repair.WithEffect(EffecterDefOf.ConstructMetal, AircraftInd);
        repair.tickAction = () =>
        {
            if (TargetAircraft != null && pawn.IsHashIntervalTick(35))
                FleckMaker.ThrowMicroSparks(TargetAircraft.DrawPos, Map);
        };
        yield return repair;

        yield return Toils_General.DoAtomic(() =>
        {
            Thing carried = pawn.carryTracker?.CarriedThing;
            if (carried == null || carried.def != Aircraft.RepairPackDef) return;
            Thing consumed = carried.SplitOff(1);
            consumed.Destroy(DestroyMode.Vanish);
            TargetAircraft?.ApplyGuestRepairPack();
        });
    }
}

public class JobDriver_RukayaGuestBoardAircraft : JobDriver
{
    private const TargetIndex AircraftInd = TargetIndex.A;
    private Aircraft TargetAircraft => job.GetTarget(AircraftInd).Thing as Aircraft;

    public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOn(() => TargetAircraft == null || !TargetAircraft.Spawned || TargetAircraft.Destroyed || TargetAircraft.State != FlightState.Parked);

        yield return Toils_Goto.GotoThing(AircraftInd, PathEndMode.Touch);
        yield return Toils_General.Wait(20, AircraftInd).FailOnCannotTouch(AircraftInd, PathEndMode.Touch);
        yield return Toils_General.DoAtomic(() =>
        {
            TargetAircraft?.TryBoardGuestCrewPawn(pawn);
        });
    }
}

public class WorkGiver_RukayaRefuelGuestAircraft : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode => PathEndMode.Touch;

    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
    {
        if (pawn?.Map == null) yield break;
        foreach (Aircraft plane in AV.Planes(pawn.Map))
        {
            if (plane != null && plane.IsGuestMissionServiceable && plane.GuestNeedsFuel)
                yield return plane;
        }
    }

    public override bool ShouldSkip(Pawn pawn, bool forced = false)
    {
        if (pawn?.Map == null) return true;
        foreach (Aircraft plane in AV.Planes(pawn.Map))
        {
            if (plane != null && plane.IsGuestMissionServiceable && plane.GuestNeedsFuel)
                return false;
        }
        return true;
    }

    public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (pawn == null || t is not Aircraft plane) return false;
        if (!plane.IsGuestMissionServiceable || !plane.GuestNeedsFuel) return false;
        if (plane.Faction != null && plane.Faction.HostileTo(pawn.Faction)) return false;
        if (!pawn.CanReach(plane, PathEndMode.Touch, Danger.Some)) return false;
        if (!pawn.CanReserve(plane, 1, -1, null, forced)) return false;
        Thing fuel = FindBestChemfuel(pawn);
        if (fuel == null)
        {
            JobFailReason.Is("NoFuelToRefuel".Translate(ThingDefOf.Chemfuel.label));
            return false;
        }
        return true;
    }

    public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
    {
        if (t is not Aircraft plane) return null;
        Thing fuel = FindBestChemfuel(pawn);
        if (fuel == null) return null;
        JobDef def = DefDatabase<JobDef>.GetNamed("Rukaya_RefuelGuestAircraft");
        Job job = JobMaker.MakeJob(def, plane, fuel);
        job.count = Math.Max(1, Mathf.CeilToInt(plane.GuestFuelMissing));
        return job;
    }

    public static Thing FindBestChemfuel(Pawn pawn)
    {
        if (pawn?.Map == null) return null;
        return GenClosest.ClosestThingReachable(
            pawn.Position,
            pawn.Map,
            ThingRequest.ForDef(ThingDefOf.Chemfuel),
            PathEndMode.ClosestTouch,
            TraverseParms.For(pawn),
            9999f,
            x => x.Spawned && !x.Destroyed && !x.IsForbidden(pawn) && pawn.CanReserve(x));
    }
}

public class JobDriver_RukayaRefuelGuestAircraft : JobDriver
{
    private const TargetIndex AircraftInd = TargetIndex.A;
    private const TargetIndex FuelInd = TargetIndex.B;
    private const int RefuelDuration = 180;

    private Aircraft TargetAircraft => job.GetTarget(AircraftInd).Thing as Aircraft;
    private Thing FuelThing => job.GetTarget(FuelInd).Thing;

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        if (TargetAircraft == null || FuelThing == null) return false;
        return pawn.Reserve(TargetAircraft, job, 1, -1, null, errorOnFailed)
            && pawn.Reserve(FuelThing, job, 1, -1, null, errorOnFailed);
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOn(() => TargetAircraft == null || !TargetAircraft.IsGuestMissionServiceable || !TargetAircraft.GuestNeedsFuel);

        yield return Toils_General.DoAtomic(() =>
        {
            if (TargetAircraft != null)
                job.count = Math.Max(1, Mathf.CeilToInt(TargetAircraft.GuestFuelMissing));
        });

        Toil reserveFuel = Toils_Reserve.Reserve(FuelInd);
        yield return reserveFuel;

        yield return Toils_Goto.GotoThing(FuelInd, PathEndMode.ClosestTouch)
            .FailOnDespawnedNullOrForbidden(FuelInd)
            .FailOnSomeonePhysicallyInteracting(FuelInd);

        yield return Toils_Haul.StartCarryThing(FuelInd, putRemainderInQueue: false, subtractNumTakenFromJobCount: true)
            .FailOnDestroyedNullOrForbidden(FuelInd);

        yield return Toils_Haul.CheckForGetOpportunityDuplicate(reserveFuel, FuelInd, TargetIndex.None, takeFromValidStorage: true);

        yield return Toils_Goto.GotoThing(AircraftInd, PathEndMode.Touch)
            .FailOnDespawnedOrNull(AircraftInd);

        yield return Toils_General.Wait(RefuelDuration, AircraftInd)
            .FailOnDestroyedNullOrForbidden(FuelInd)
            .FailOnDespawnedOrNull(AircraftInd)
            .FailOnCannotTouch(AircraftInd, PathEndMode.Touch)
            .WithProgressBarToilDelay(AircraftInd);

        yield return Toils_General.DoAtomic(() =>
        {
            Thing carried = pawn.carryTracker?.CarriedThing;
            if (carried == null || carried.def != ThingDefOf.Chemfuel || TargetAircraft == null) return;
            int need = Math.Max(1, Mathf.CeilToInt(TargetAircraft.GuestFuelMissing));
            int toConsume = Math.Min(carried.stackCount, need);
            if (toConsume <= 0) return;
            Thing consumed = carried.SplitOff(toConsume);
            consumed.Destroy(DestroyMode.Vanish);
            TargetAircraft.ApplyGuestFuel(toConsume);
        });
    }
}
