using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace RukayaAviation;

public static class RukayaAirportCheckUtility
{
    public const int TransportMinRunwayWidth = 13;
    public const int TransportMinRunwayLength = 54;
    public const int TransportPadClearance = 7;
    public const int TransportTaxiClearance = 6;

    public static string CheckRunwayForTransport(RunwayZone z, Aircraft plane, out IntVec3 blockedCell)
    {
        blockedCell = IntVec3.Invalid;
        if (z == null || z.Map == null) return "Rukaya_EmergencyTransport_Req_NoRunway".Translate(TransportMinRunwayWidth, TransportMinRunwayLength);
        if (z.reserved != null && (!z.reserved.Spawned || z.reserved.Destroyed || z.reserved.State == FlightState.Parked))
            z.reserved = null;
        if (z.reserved != null && z.reserved != plane)
            return "Rukaya_EmergencyTransport_Req_RunwayReserved".Translate();

        CellRect r = z.Rect;
        if (z.CellCount != r.Area)
            return "Rukaya_EmergencyTransport_Req_RunwayNotRect".Translate(TransportMinRunwayWidth, TransportMinRunwayLength);
        if (Math.Min(r.Width, r.Height) < TransportMinRunwayWidth || Math.Max(r.Width, r.Height) < TransportMinRunwayLength)
            return "Rukaya_EmergencyTransport_Req_RunwayTooSmall".Translate(TransportMinRunwayWidth, TransportMinRunwayLength);

        IntVec3 start = z.Start;
        IntVec3 end = z.End;
        if (!AV.SafeAir(start, z.Map, 16) || !AV.SafeAir(end, z.Map, 16))
            return "Rukaya_EmergencyTransport_Req_RunwayMargin".Translate();

        CellRect expanded = r.ExpandedBy(1);
        for (int zz = expanded.minZ; zz <= expanded.maxZ; zz++)
        {
            for (int xx = expanded.minX; xx <= expanded.maxX; xx++)
            {
                IntVec3 c = new IntVec3(xx, 0, zz);
                if (c.InBounds(z.Map) && !AV.Clear(c, z.Map, 0, plane))
                {
                    blockedCell = c;
                    return "Rukaya_EmergencyTransport_Req_RunwayBlocked".Translate(AV.BlockDescription(z.Map, c, plane));
                }
            }
        }

        bool alongZ = r.Height >= r.Width;
        IntVec3 direction = alongZ ? IntVec3.North : IntVec3.East;
        IntVec3 begin = alongZ ? (start.z < end.z ? start : end) : (start.x < end.x ? start : end);
        int length = Mathf.Abs(end.x - start.x) + Mathf.Abs(end.z - start.z);
        int minX = Math.Min(begin.x, begin.x + direction.x * length) - TransportTaxiClearance;
        int maxX = Math.Max(begin.x, begin.x + direction.x * length) + TransportTaxiClearance;
        int minZ = Math.Min(begin.z, begin.z + direction.z * length) - TransportTaxiClearance;
        int maxZ = Math.Max(begin.z, begin.z + direction.z * length) + TransportTaxiClearance;
        for (int zz = minZ; zz <= maxZ; zz++)
        {
            for (int xx = minX; xx <= maxX; xx++)
            {
                IntVec3 c = new IntVec3(xx, 0, zz);
                if (!AV.Clear(c, z.Map, 0, plane))
                {
                    blockedCell = c;
                    return "Rukaya_EmergencyTransport_Req_RunwayShoulder".Translate(AV.BlockDescription(z.Map, c, plane));
                }
            }
        }

        return null;
    }

    public static bool FindTransportAirport(
        Map map,
        Aircraft plane,
        bool requireBidirectionalTaxi,
        out RunwayZone runway,
        out ParkingPad pad,
        out bool reverseLanding,
        out string failReason,
        out IntVec3 blockedCell)
    {
        runway = null;
        pad = null;
        reverseLanding = false;
        blockedCell = IntVec3.Invalid;
        failReason = null;

        if (map == null)
        {
            failReason = "Rukaya_EmergencyTransport_Req_NoMap".Translate();
            return false;
        }

        List<ParkingPad> largePads = AV.Pads(map)
            .Where(p => p.Faction == Faction.OfPlayer && p.PadSize >= PadSize.Large)
            .ToList();
        if (largePads.Count == 0)
        {
            failReason = "Rukaya_EmergencyTransport_Req_NoLargePad".Translate();
            return false;
        }

        List<ParkingPad> freePads = largePads.Where(p => p.Available(plane)).ToList();
        if (freePads.Count == 0)
        {
            failReason = "Rukaya_EmergencyTransport_Req_NoFreeLargePad".Translate();
            return false;
        }

        List<RunwayZone> runways = map.zoneManager.AllZones.OfType<RunwayZone>().Where(z => z.CellCount > 0).ToList();
        if (runways.Count == 0)
        {
            failReason = "Rukaya_EmergencyTransport_Req_NoRunway".Translate(TransportMinRunwayWidth, TransportMinRunwayLength);
            return false;
        }

        string bestFail = null;
        IntVec3 bestBlocked = IntVec3.Invalid;

        foreach (ParkingPad candidatePad in freePads)
        {
            IntVec3 padBlock = AV.FindFirstBlockedCell(candidatePad.Position, map, TransportPadClearance, plane);
            if (padBlock.IsValid)
            {
                bestFail ??= "Rukaya_EmergencyTransport_Req_PadBlocked".Translate(AV.BlockDescription(map, padBlock, plane));
                if (!bestBlocked.IsValid) bestBlocked = padBlock;
                continue;
            }

            foreach (RunwayZone z in runways.OrderBy(r => r == candidatePad.runway ? 0 : 1))
            {
                string runwayErr = CheckRunwayForTransport(z, plane, out IntVec3 runwayBlock);
                if (runwayErr != null)
                {
                    bestFail = runwayErr;
                    if (runwayBlock.IsValid) bestBlocked = runwayBlock;
                    continue;
                }

                bool landForward = AV.TaxiPath(map, z.LandingEnd, candidatePad.Position, plane, TransportTaxiClearance) != null;
                bool landReverse = !landForward && z.LandingStart != z.LandingEnd
                    && AV.TaxiPath(map, z.LandingStart, candidatePad.Position, plane, TransportTaxiClearance) != null;
                if (!landForward && !landReverse)
                {
                    IntVec3 taxiBlock = AV.FindTaxiBlocker(map, z.LandingEnd, candidatePad.Position, plane, TransportTaxiClearance);
                    bestFail = taxiBlock.IsValid
                        ? "Rukaya_EmergencyTransport_Req_TaxiInBlocked".Translate(AV.BlockDescription(map, taxiBlock, plane))
                        : "Rukaya_EmergencyTransport_Req_TaxiInNoPath".Translate();
                    if (taxiBlock.IsValid) bestBlocked = taxiBlock;
                    continue;
                }

                if (requireBidirectionalTaxi)
                {
                    if (AV.TaxiPath(map, candidatePad.Position, z.Start, plane, TransportTaxiClearance) == null)
                    {
                        IntVec3 outBlock = AV.FindTaxiBlocker(map, candidatePad.Position, z.Start, plane, TransportTaxiClearance);
                        bestFail = outBlock.IsValid
                            ? "Rukaya_EmergencyTransport_Req_TaxiOutBlocked".Translate(AV.BlockDescription(map, outBlock, plane))
                            : "Rukaya_EmergencyTransport_Req_TaxiOutNoPath".Translate();
                        if (outBlock.IsValid) bestBlocked = outBlock;
                        continue;
                    }
                }

                runway = z;
                pad = candidatePad;
                reverseLanding = landReverse;
                failReason = null;
                blockedCell = IntVec3.Invalid;
                return true;
            }
        }

        failReason = bestFail ?? "Rukaya_EmergencyTransport_Req_Generic".Translate();
        blockedCell = bestBlocked;
        return false;
    }

    public static bool HasActiveGuestTransportOnMap(Map map)
    {
        if (map == null) return false;
        foreach (Aircraft plane in AV.Planes(map))
        {
            if (plane != null && !plane.Destroyed && plane.guestMission)
                return true;
        }
        return false;
    }
}

public partial class Aircraft
{
    public bool guestMission;
    public string guestSignalTag;
    public bool guestHasAmbush;
    public float guestTargetFuel = 100f;
    public int guestRepairPartsNeeded = 4;
    public int guestRepairPartsDone;
    public int guestInitialHitPoints;
    public bool guestLanded;
    public bool guestSupplyDropArrived;
    public bool guestBoardingStarted;
    public bool guestDeparting;
    public bool guestDepartedCleanly;
    public bool guestAborted;
    public int guestLandedTick = -1;
    public int guestBoardingStartTick = -1;
    public int guestNextDepartRetryTick = -1;
    public int guestDepartWarnTick = -1;
    public int guestMissingPackSinceTick = -1;
    public ParkingPad guestReservedPad;
    public List<Pawn> guestCrew = new();
    public List<Pawn> guestMechanics = new();

    public static ThingDef RepairPackDef => DefDatabase<ThingDef>.GetNamedSilentFail("Rukaya_AircraftRepairPack");

    public bool GuestNeedsRepair => guestMission && guestLanded && !guestDeparting && !guestAborted
        && (guestRepairPartsDone < guestRepairPartsNeeded || HitPoints < MaxHitPoints);

    public bool GuestNeedsFuel => guestMission && guestLanded && !guestDeparting && !guestAborted
        && fuel < guestTargetFuel - 0.5f;

    public bool GuestReadyToBoard => guestMission && guestLanded && !guestDeparting && !guestAborted
        && !GuestNeedsRepair && !GuestNeedsFuel;

    public float GuestFuelMissing => Math.Max(0f, guestTargetFuel - fuel);

    public bool IsGuestMissionServiceable => guestMission && Spawned && !Destroyed && State == FlightState.Parked && guestLanded && !guestDeparting && !guestAborted;

    public static Aircraft SpawnGuestEmergencyTransport(
        Map map,
        Faction faction,
        string signalTag,
        bool hasAmbush,
        List<Pawn> mechanics,
        List<Pawn> guards,
        float targetFuel = 100f,
        int repairPartsNeeded = 4)
    {
        if (map == null || faction == null) return null;
        ThingDef an72Def = AV.Def("An72");
        if (an72Def == null) return null;

        Aircraft plane = (Aircraft)ThingMaker.MakeThing(an72Def);
        plane.SetFaction(faction);
        plane.guestMission = true;
        plane.guestSignalTag = signalTag;
        plane.guestHasAmbush = hasAmbush;
        plane.guestTargetFuel = Mathf.Clamp(targetFuel, 50f, plane.BaseFuel);
        plane.guestRepairPartsNeeded = Math.Max(1, repairPartsNeeded);
        plane.guestRepairPartsDone = 0;
        plane.guestLanded = false;
        plane.guestSupplyDropArrived = false;
        plane.guestBoardingStarted = false;
        plane.guestDeparting = false;
        plane.guestDepartedCleanly = false;
        plane.guestAborted = false;
        plane.autoReturn = false;
        plane.guestCrew = new List<Pawn>();
        plane.guestMechanics = new List<Pawn>();

        for (int i = 0; i < plane.mounts.Count; i++)
        {
            plane.mounts[i].kind = StoreKind.Empty;
            plane.mounts[i].rounds = 0;
        }

        if (mechanics != null)
        {
            foreach (Pawn p in mechanics)
            {
                if (p == null || p.Dead || p.Destroyed) continue;
                plane.guestMechanics.Add(p);
                plane.guestCrew.Add(p);
                if (p.Spawned) p.DeSpawn();
                if (Find.WorldPawns.Contains(p)) Find.WorldPawns.RemovePawn(p);
                plane.Cargo.innerContainer.TryAddOrTransfer(p, false);
            }
        }
        if (guards != null)
        {
            foreach (Pawn p in guards)
            {
                if (p == null || p.Dead || p.Destroyed) continue;
                plane.guestCrew.Add(p);
                if (p.Spawned) p.DeSpawn();
                if (Find.WorldPawns.Contains(p)) Find.WorldPawns.RemovePawn(p);
                plane.Cargo.innerContainer.TryAddOrTransfer(p, false);
            }
        }

        float dmgFactor = hasAmbush ? Rand.Range(0.42f, 0.54f) : Rand.Range(0.50f, 0.62f);
        plane.HitPoints = Mathf.Clamp(Mathf.RoundToInt(plane.MaxHitPoints * dmgFactor), 300, plane.MaxHitPoints - 200);
        plane.guestInitialHitPoints = plane.HitPoints;
        plane.fuel = Rand.Range(25f, 35f);

        bool foundAirport = RukayaAirportCheckUtility.FindTransportAirport(
            map, plane, requireBidirectionalTaxi: false,
            out RunwayZone runway, out ParkingPad pad, out bool reverseLanding,
            out string failReason, out IntVec3 blockedCell);

        if (foundAirport && runway != null && pad != null)
        {
            IntVec3 landStart = reverseLanding ? runway.LandingEnd : runway.LandingStart;
            IntVec3 landEnd = reverseLanding ? runway.LandingStart : runway.LandingEnd;
            Vector3 landDir = (AV.Flat(landEnd) - AV.Flat(landStart)).normalized;
            float landYaw = landDir.AngleFlat();

            // Spawn along the extended approach centerline near the map edge for a natural fly-in.
            Vector3 edgePos = ComputeApproachEdgeEntry(map, AV.Flat(landStart), -landDir);
            IntVec3 spawnCell = edgePos.ToIntVec3().ClampInsideMap(map);
            GenSpawn.Spawn(plane, spawnCell, map, Rot4.North);
            plane.realPos = edgePos;
            plane.yaw = landYaw;
            plane.State = FlightState.Flying;
            plane.activeRunway = runway;
            runway.reserved = plane;
            plane.landingPad = pad;
            pad.reserved = plane;
            plane.guestReservedPad = pad;
            plane.landingReversedOverride = reverseLanding;
            plane.landingRequested = true;
            plane.pendingLanding = false;
            plane.SetRoute(new[] { AV.Flat(landStart) });
            plane.ResetFlightVisuals();
            plane.Refuelable.SyncGroundAccess();
            return plane;
        }

        // Airport was temporarily blocked right after accepting: enter airspace and wait to land.
        WorldFlight.FindEdgeAirEntry(map, RimWorld.Planet.PlanetTile.Invalid, map.Tile, out IntVec3 entryCell, out float entryYaw);
        GenSpawn.Spawn(plane, entryCell, map, Rot4.North);
        plane.State = FlightState.Flying;
        plane.yaw = entryYaw;
        plane.Loiter();
        plane.pendingLanding = true;
        plane.ResetFlightVisuals();
        plane.Refuelable.SyncGroundAccess();
        AV.SayAt("Rukaya_EmergencyTransport_ArrivalHolding".Translate(plane.LabelCap, failReason ?? ""), map, blockedCell, MessageTypeDefOf.CautionInput);
        return plane;
    }

    private static Vector3 ComputeApproachEdgeEntry(Map map, Vector3 threshold, Vector3 backwardDir)
    {
        float maxDist = 10000f;
        const float margin = 9f;
        if (backwardDir.x > 0.001f) maxDist = Math.Min(maxDist, (map.Size.x - margin - threshold.x) / backwardDir.x);
        if (backwardDir.x < -0.001f) maxDist = Math.Min(maxDist, (margin - threshold.x) / backwardDir.x);
        if (backwardDir.z > 0.001f) maxDist = Math.Min(maxDist, (map.Size.z - margin - threshold.z) / backwardDir.z);
        if (backwardDir.z < -0.001f) maxDist = Math.Min(maxDist, (margin - threshold.z) / backwardDir.z);
        float dist = Mathf.Clamp(maxDist, 10f, 90f);
        Vector3 pos = threshold + backwardDir * dist;
        pos.x = Mathf.Clamp(pos.x, margin, map.Size.x - margin);
        pos.z = Mathf.Clamp(pos.z, margin, map.Size.z - margin);
        pos.y = 0f;
        return pos;
    }

    public void SendGuestMissionSignal(string suffix)
    {
        if (!guestMission || string.IsNullOrEmpty(guestSignalTag)) return;
        Find.SignalManager.SendSignal(new Signal(QuestGenUtility.QuestTagSignal(guestSignalTag, suffix), this.Named("SUBJECT")));
    }

    internal void OnGuestTransportParked()
    {
        if (!guestMission || guestLanded) return;
        guestLanded = true;
        guestLandedTick = Find.TickManager.TicksGame;
        if (landingPad != null && landingPad.Spawned)
        {
            guestReservedPad = landingPad;
            guestReservedPad.reserved = this;
        }
        ReleaseRunway();
        landingPad = null;
        landingRequested = false;
        pendingLanding = false;

        DisembarkGuestCrew();
        SendGuestMissionSignal("Landed");
    }

    private void DisembarkGuestCrew()
    {
        if (!Spawned || Map == null || guestCrew == null || guestCrew.Count == 0) return;
        List<Pawn> spawnedCrew = new();
        IntVec3 baseDrop = Position + IntVec3.South * 4;
        if (!baseDrop.InBounds(Map) || !baseDrop.Standable(Map)) baseDrop = Position;

        for (int i = 0; i < guestCrew.Count; i++)
        {
            Pawn pawn = guestCrew[i];
            if (pawn == null || pawn.Dead || pawn.Destroyed) continue;
            if (Cargo.innerContainer.Contains(pawn))
                Cargo.innerContainer.Remove(pawn);
            if (!pawn.Spawned)
            {
                IntVec3 cell = CellFinder.RandomClosewalkCellNear(baseDrop, Map, 5, c => c.Standable(Map) && !c.Fogged(Map));
                if (!cell.IsValid) cell = Position;
                GenSpawn.Spawn(pawn, cell, Map);
            }
            if (pawn.Spawned) spawnedCrew.Add(pawn);
        }

        if (spawnedCrew.Count > 0 && Faction != null)
        {
            Lord existing = spawnedCrew[0].GetLord();
            if (existing != null) existing.Map.lordManager.RemoveLord(existing);
            LordMaker.MakeNewLord(Faction, new LordJob_RukayaGuestAircraftCrew(this), Map, spawnedCrew);
        }
    }

    public void NotifyGuestSupplyDropArrived()
    {
        guestSupplyDropArrived = true;
        guestMissingPackSinceTick = -1;
    }

    public void ApplyGuestRepairPack()
    {
        if (!guestMission || Destroyed) return;
        guestRepairPartsDone = Math.Min(guestRepairPartsNeeded, guestRepairPartsDone + 1);
        if (guestRepairPartsDone >= guestRepairPartsNeeded)
        {
            HitPoints = MaxHitPoints;
        }
        else
        {
            int startHp = guestInitialHitPoints > 0 ? guestInitialHitPoints : Mathf.RoundToInt(MaxHitPoints * 0.5f);
            float pct = (float)guestRepairPartsDone / Math.Max(1, guestRepairPartsNeeded);
            int targetHp = Mathf.RoundToInt(Mathf.Lerp(startHp, MaxHitPoints, pct));
            HitPoints = Mathf.Clamp(Math.Max(HitPoints, targetHp), 1, MaxHitPoints);
        }
        if (Spawned && Map != null)
            FleckMaker.ThrowMicroSparks(DrawPos, Map);

        if (!GuestNeedsRepair)
        {
            Messages.Message("Rukaya_EmergencyTransport_RepairDone".Translate(LabelCap), this, MessageTypeDefOf.PositiveEvent);
            SendGuestMissionSignal("Repaired");
        }
    }

    public void ApplyGuestRepairFallbackWork(int hpGain)
    {
        if (!guestMission || Destroyed) return;
        HitPoints = Math.Min(MaxHitPoints, HitPoints + Math.Max(1, hpGain));
        if (HitPoints >= MaxHitPoints)
        {
            guestRepairPartsDone = guestRepairPartsNeeded;
            Messages.Message("Rukaya_EmergencyTransport_RepairDone".Translate(LabelCap), this, MessageTypeDefOf.PositiveEvent);
            SendGuestMissionSignal("Repaired");
        }
    }

    public void ApplyGuestFuel(float amount)
    {
        if (!guestMission || Destroyed || amount <= 0f) return;
        bool wasNeeding = GuestNeedsFuel;
        fuel = Mathf.Min(MaxFuel, fuel + amount);
        if (wasNeeding && !GuestNeedsFuel)
        {
            Messages.Message("Rukaya_EmergencyTransport_RefuelDone".Translate(LabelCap), this, MessageTypeDefOf.PositiveEvent);
        }
    }

    public bool TryBoardGuestCrewPawn(Pawn pawn)
    {
        if (!guestMission || pawn == null || pawn.Dead || pawn.Destroyed || !Spawned) return false;
        if (!guestCrew.Contains(pawn)) return false;
        Lord lord = pawn.GetLord();
        lord?.Notify_PawnLost(pawn, PawnLostCondition.ExitedMap);
        if (pawn.Spawned) pawn.DeSpawn();
        Cargo.innerContainer.TryAddOrTransfer(pawn, false);
        return true;
    }

    public void TickGuestMissionGround()
    {
        if (!guestMission || !Spawned || Map == null || State != FlightState.Parked) return;

        // Keep pad reservation alive without binding over player's pad ownership.
        if (guestReservedPad != null && guestReservedPad.Spawned && !guestReservedPad.Destroyed)
        {
            guestReservedPad.reserved = this;
            if (Position == guestReservedPad.Position)
                yaw = Mathf.MoveTowardsAngle(yaw, guestReservedPad.Heading, 3f);
        }

        // Damaged smoke visual until fully repaired.
        if (GuestNeedsRepair && this.IsHashIntervalTick(24))
        {
            Vector3 leftEngine = ExhaustPosition(-1f);
            Vector3 rightEngine = ExhaustPosition(1f);
            Vector3 smokePos = Rand.Bool ? leftEngine : rightEngine;
            if (smokePos.InBounds(Map))
                FleckMaker.ThrowSmoke(smokePos, Map, Rand.Range(1.2f, 2.0f));
        }

        if (guestAborted || guestDeparting) return;

        // Soft-lock guard: if supply drop already arrived but packs were destroyed/lost, resend missing packs.
        if (guestSupplyDropArrived && GuestNeedsRepair && this.IsHashIntervalTick(250))
        {
            int remainingNeeded = Math.Max(0, guestRepairPartsNeeded - guestRepairPartsDone);
            if (remainingNeeded > 0)
            {
                int availableOnMap = CountAvailableRepairPacks(Map);
                if (availableOnMap < remainingNeeded)
                {
                    if (guestMissingPackSinceTick < 0)
                        guestMissingPackSinceTick = Find.TickManager.TicksGame;
                    else if (Find.TickManager.TicksGame - guestMissingPackSinceTick >= 12000)
                    {
                        guestMissingPackSinceTick = -1;
                        int toSend = remainingNeeded - availableOnMap;
                        DropGuestRepairPacks(toSend, isResupply: true);
                    }
                }
                else
                {
                    guestMissingPackSinceTick = -1;
                }
            }
        }

        // Check if repair & fueling are complete -> start boarding & departure.
        if (!guestBoardingStarted && GuestReadyToBoard)
        {
            guestBoardingStarted = true;
            guestBoardingStartTick = Find.TickManager.TicksGame;
            Messages.Message("Rukaya_EmergencyTransport_Boarding".Translate(LabelCap), this, MessageTypeDefOf.PositiveEvent);
        }

        if (guestBoardingStarted)
        {
            int now = Find.TickManager.TicksGame;
            bool allBoarded = AllAbleGuestCrewBoarded();
            bool timedOut = guestBoardingStartTick > 0 && now - guestBoardingStartTick >= 3600;
            if (allBoarded || timedOut)
            {
                if (timedOut) ForceBoardNearbyAbleCrew();
                if (now >= guestNextDepartRetryTick)
                {
                    guestNextDepartRetryTick = now + 180;
                    TryBeginGuestTakeoff();
                }
            }
        }
    }

    public void DropGuestRepairPacks(int count, bool isResupply = false)
    {
        if (!Spawned || Map == null || count <= 0) return;
        ThingDef packDef = RepairPackDef;
        if (packDef == null) return;

        List<Thing> things = new();
        for (int i = 0; i < count; i++)
        {
            Thing pack = ThingMaker.MakeThing(packDef);
            pack.stackCount = 1;
            things.Add(pack);
        }

        IntVec3 dropSpot = FindGuestSupplyDropCell(Map, Position);
        DropPodUtility.DropThingsNear(dropSpot, Map, things, openDelay: 110, canInstaDropDuringInit: false, leaveSlag: false, canRoofPunch: false, forbid: false);
        NotifyGuestSupplyDropArrived();

        string label = isResupply
            ? "Rukaya_EmergencyTransport_ResupplyLabel".Translate()
            : "Rukaya_EmergencyTransport_SupplyDropLabel".Translate();
        string text = isResupply
            ? "Rukaya_EmergencyTransport_ResupplyText".Translate(Faction?.Name ?? "", count)
            : "Rukaya_EmergencyTransport_SupplyDropText".Translate(Faction?.Name ?? "", count);
        Find.LetterStack.ReceiveLetter(label, text, LetterDefOf.NeutralEvent, new TargetInfo(dropSpot, Map), Faction);
    }

    private static IntVec3 FindGuestSupplyDropCell(Map map, IntVec3 planePos)
    {
        if (DropCellFinder.TryFindDropSpotNear(planePos, map, out IntVec3 spot, allowFogged: false, canRoofPunch: false, allowIndoors: false, maxRadius: 24))
            return spot;
        return DropCellFinder.TradeDropSpot(map);
    }

    public static int CountAvailableRepairPacks(Map map)
    {
        if (map == null) return 0;
        ThingDef packDef = RepairPackDef;
        if (packDef == null) return 0;
        int total = 0;
        List<Thing> onGround = map.listerThings.ThingsOfDef(packDef);
        for (int i = 0; i < onGround.Count; i++)
        {
            Thing t = onGround[i];
            if (t != null && t.Spawned && !t.Destroyed) total += t.stackCount;
        }
        IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
        for (int i = 0; i < pawns.Count; i++)
        {
            Thing carried = pawns[i]?.carryTracker?.CarriedThing;
            if (carried != null && carried.def == packDef) total += carried.stackCount;
        }
        // Also count packs still falling inside incoming drop pods.
        List<Thing> skyfallers = map.listerThings.ThingsInGroup(ThingRequestGroup.ActiveTransporter);
        for (int i = 0; i < skyfallers.Count; i++)
        {
            if (skyfallers[i] is ActiveTransporter at && at.Contents?.innerContainer != null)
            {
                for (int j = 0; j < at.Contents.innerContainer.Count; j++)
                    if (at.Contents.innerContainer[j].def == packDef) total += at.Contents.innerContainer[j].stackCount;
            }
        }
        return total;
    }

    public bool HasAnyLivingAbleMechanic()
    {
        if (guestMechanics == null) return false;
        for (int i = 0; i < guestMechanics.Count; i++)
        {
            Pawn p = guestMechanics[i];
            if (p != null && !p.Dead && !p.Destroyed && !p.Downed && p.Spawned && p.Map == Map && !p.InMentalState)
                return true;
        }
        return false;
    }

    private bool AllAbleGuestCrewBoarded()
    {
        if (guestCrew == null) return true;
        for (int i = 0; i < guestCrew.Count; i++)
        {
            Pawn p = guestCrew[i];
            if (p == null || p.Dead || p.Destroyed || p.Downed) continue;
            if (p.Spawned && p.Map == Map) return false;
        }
        return true;
    }

    private void ForceBoardNearbyAbleCrew()
    {
        if (guestCrew == null) return;
        for (int i = 0; i < guestCrew.Count; i++)
        {
            Pawn p = guestCrew[i];
            if (p == null || p.Dead || p.Destroyed || p.Downed) continue;
            if (p.Spawned && p.Map == Map) TryBoardGuestCrewPawn(p);
        }
    }

    public bool TryBeginGuestTakeoff()
    {
        if (!guestMission || !Spawned || Map == null || State != FlightState.Parked) return false;
        if (fuel < TakeoffFuelCost + 3f) fuel = TakeoffFuelCost + 5f;

        List<RunwayZone> zones = Map.zoneManager.AllZones.OfType<RunwayZone>()
            .OrderBy(z => z == guestReservedPad?.runway ? 0 : 1)
            .ThenBy(z => z.Start.DistanceToSquared(Position))
            .ToList();

        string lastError = "Rukaya_EmergencyTransport_Req_NoRunway".Translate(
            RukayaAirportCheckUtility.TransportMinRunwayWidth,
            RukayaAirportCheckUtility.TransportMinRunwayLength);
        IntVec3 lastBlocked = IntVec3.Invalid;

        foreach (RunwayZone z in zones)
        {
            string runwayErr = RukayaAirportCheckUtility.CheckRunwayForTransport(z, this, out IntVec3 rBlock);
            if (runwayErr != null)
            {
                lastError = runwayErr;
                if (rBlock.IsValid) lastBlocked = rBlock;
                continue;
            }
            List<IntVec3> path = AV.TaxiPath(Map, Position, z.Start, this);
            if (path == null)
            {
                lastBlocked = AV.FindTaxiBlocker(Map, Position, z.Start, this);
                lastError = lastBlocked.IsValid
                    ? "Rukaya_EmergencyTransport_Req_TaxiOutBlocked".Translate(AV.BlockDescription(Map, lastBlocked, this))
                    : "Rukaya_EmergencyTransport_Req_TaxiOutNoPath".Translate();
                continue;
            }

            ReleaseGuestPadReservation();
            activeRunway = z;
            z.reserved = this;
            taxi = path;
            taxiIndex = 0;
            lastBlockedTaxiCell = IntVec3.Invalid;
            guestDeparting = true;
            State = FlightState.TaxiOut;
            Refuelable.SyncGroundAccess();
            Messages.Message("Rukaya_EmergencyTransport_TaxiingOut".Translate(LabelCap), this, MessageTypeDefOf.PositiveEvent);
            return true;
        }

        lastBlockedTaxiCell = lastBlocked;
        int now = Find.TickManager.TicksGame;
        if (now >= guestDepartWarnTick)
        {
            guestDepartWarnTick = now + 900;
            AV.SayAt("Rukaya_EmergencyTransport_TakeoffBlocked".Translate(LabelCap, lastError), Map, lastBlocked, MessageTypeDefOf.CautionInput);
        }
        return false;
    }

    internal void BeginGuestAirExit()
    {
        if (!Spawned || Map == null) return;
        CancelAttack();
        ReleaseReservations();
        ReleaseGuestPadReservation();
        landingRequested = false;
        pendingLanding = false;
        loitering = false;
        guestDeparting = true;
        flybyExitPath = ComputeFlybyExitPath(Map, realPos, yaw);
        flybyExitIndex = 0;
        BoostEngines();
    }

    internal bool TickGuestAirExit()
    {
        if (!guestMission || !guestDeparting || State != FlightState.Flying) return false;
        if (flybyExitPath == null || flybyExitPath.Count == 0)
        {
            flybyExitPath = ComputeFlybyExitPath(Map, realPos, yaw);
            flybyExitIndex = 0;
        }
        float remaining = (Speed * 1.15f) / 60f;
        while (flybyExitIndex < flybyExitPath.Count && remaining > 0.0001f)
        {
            Vector3 target = flybyExitPath[flybyExitIndex];
            float dist = AV.Distance(realPos, target);
            if (dist > 0.001f) yaw = (target - realPos).AngleFlat();
            float move = Math.Min(dist, remaining);
            realPos = Vector3.MoveTowards(realPos, target, move);
            remaining -= move;
            if (dist <= move + 0.001f) flybyExitIndex++;
            else break;
        }
        SetPositionSafely();
        if (flybyExitIndex >= flybyExitPath.Count
            || realPos.x <= -3f || realPos.z <= -3f
            || realPos.x >= Map.Size.x + 3f || realPos.z >= Map.Size.z + 3f)
        {
            CompleteGuestDeparture();
        }
        return true;
    }

    private void CompleteGuestDeparture()
    {
        guestDepartedCleanly = true;
        bool aborted = guestAborted;
        ReleaseReservations();
        ReleaseGuestPadReservation();

        // Cleanly pass onboard NPC crew back to world pawns so nothing drops at the map edge.
        if (Cargo?.innerContainer != null)
        {
            List<Thing> items = Cargo.innerContainer.ToList();
            for (int i = 0; i < items.Count; i++)
            {
                Thing t = items[i];
                Cargo.innerContainer.Remove(t);
                if (t is Pawn p && !p.Dead && !p.Destroyed)
                {
                    if (!Find.WorldPawns.Contains(p))
                        Find.WorldPawns.PassToWorld(p);
                }
                else if (t != null && !t.Destroyed)
                {
                    t.Destroy(DestroyMode.Vanish);
                }
            }
        }

        // Remove any lingering repair packs left unused on ground if mission finished cleanly.
        transferInProgress = true;
        if (Spawned && !Destroyed) Destroy(DestroyMode.Vanish);
        transferInProgress = false;

        if (!aborted)
            SendGuestMissionSignal("Departed");
    }

    public void AbortGuestMission(bool makeCrewLeave)
    {
        if (!guestMission || guestAborted) return;
        guestAborted = true;
        ReleaseGuestPadReservation();

        if (makeCrewLeave && guestCrew != null && Spawned && Map != null)
        {
            List<Pawn> leaving = new();
            for (int i = 0; i < guestCrew.Count; i++)
            {
                Pawn p = guestCrew[i];
                if (p == null || p.Dead || p.Destroyed || !p.Spawned || p.Map != Map) continue;
                Lord lord = p.GetLord();
                lord?.RemovePawn(p);
                leaving.Add(p);
            }
            if (leaving.Count > 0 && Faction != null)
            {
                LordMaker.MakeNewLord(Faction, new LordJob_ExitMapBest(Verse.AI.LocomotionUrgency.Jog, canDig: false, canDefendSelf: true), Map, leaving);
            }
        }

        if (Spawned && State == FlightState.Flying)
        {
            BeginGuestAirExit();
        }
        else if (Spawned && State == FlightState.Parked)
        {
            // Release player's large pad cleanly; if airborne isn't possible, vanish damaged hulk only when quest fails by timeout/hostility?
            // Keep realistic behavior: if runway is clear, try emergency takeoff; otherwise crew abandons aircraft and we release pad reservation.
            if (!GuestNeedsRepair && TryBeginGuestTakeoff()) return;
            ReleaseReservations();
            if (!Destroyed)
            {
                transferInProgress = true;
                Cargo?.innerContainer?.ClearAndDestroyContents();
                Destroy(DestroyMode.Vanish);
                transferInProgress = false;
            }
        }
    }

    internal void ReleaseGuestPadReservation()
    {
        if (guestReservedPad != null && guestReservedPad.reserved == this)
            guestReservedPad.reserved = null;
        guestReservedPad = null;
    }

    public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
    {
        foreach (FloatMenuOption opt in base.GetFloatMenuOptions(selPawn))
            yield return opt;

        if (!IsGuestMissionServiceable || selPawn == null || !selPawn.IsColonistPlayerControlled || selPawn.Downed)
            yield break;
        if (Faction != null && Faction.HostileTo(selPawn.Faction))
            yield break;

        if (GuestNeedsFuel)
        {
            if (!selPawn.CanReach(this, Verse.AI.PathEndMode.Touch, Danger.Deadly))
            {
                yield return new FloatMenuOption("Rukaya_EmergencyTransport_FloatRefuelCantReach".Translate(LabelCap), null);
            }
            else
            {
                Thing chemfuel = WorkGiver_RukayaRefuelGuestAircraft.FindBestChemfuel(selPawn);
                if (chemfuel == null)
                {
                    yield return new FloatMenuOption("Rukaya_EmergencyTransport_FloatRefuelNoFuel".Translate(LabelCap), null);
                }
                else
                {
                    yield return new FloatMenuOption("Rukaya_EmergencyTransport_FloatRefuel".Translate(LabelCap), () =>
                    {
                        JobDef def = DefDatabase<JobDef>.GetNamedSilentFail("Rukaya_RefuelGuestAircraft");
                        if (def == null) return;
                        Verse.AI.Job job = JobMaker.MakeJob(def, this, chemfuel);
                        job.count = Math.Max(1, Mathf.CeilToInt(GuestFuelMissing));
                        selPawn.jobs.TryTakeOrderedJob(job, Verse.AI.JobTag.Misc);
                    });
                }
            }
        }

        // Emergency fallback: if all guest mechanics are downed/dead, allow colonists to install repair packs so the quest never soft-locks.
        if (GuestNeedsRepair && !HasAnyLivingAbleMechanic())
        {
            ThingDef packDef = RepairPackDef;
            Thing pack = packDef != null ? LordToil_RukayaGuestAircraftCrew.FindReachableRepairPack(selPawn, packDef) : null;
            if (pack != null && selPawn.CanReach(this, Verse.AI.PathEndMode.Touch, Danger.Deadly))
            {
                yield return new FloatMenuOption("Rukaya_EmergencyTransport_FloatAssistRepair".Translate(LabelCap), () =>
                {
                    JobDef def = DefDatabase<JobDef>.GetNamedSilentFail("Rukaya_GuestRepairAircraft");
                    if (def == null) return;
                    Verse.AI.Job job = JobMaker.MakeJob(def, this, pack);
                    job.count = 1;
                    selPawn.jobs.TryTakeOrderedJob(job, Verse.AI.JobTag.Misc);
                });
            }
        }
    }

    internal string GuestMissionInspectSummary()
    {
        if (!guestMission) return null;
        if (guestDeparting)
            return "Rukaya_EmergencyTransport_Inspect_Departing".Translate();
        if (!guestLanded)
            return "Rukaya_EmergencyTransport_Inspect_Approaching".Translate();
        if (guestBoardingStarted)
            return "Rukaya_EmergencyTransport_Inspect_Boarding".Translate();

        string repairText = GuestNeedsRepair
            ? (guestSupplyDropArrived
                ? "Rukaya_EmergencyTransport_Inspect_Repairing".Translate(guestRepairPartsDone, guestRepairPartsNeeded)
                : "Rukaya_EmergencyTransport_Inspect_WaitingSupply".Translate(guestRepairPartsDone, guestRepairPartsNeeded))
            : "Rukaya_EmergencyTransport_Inspect_Repaired".Translate();
        string fuelText = GuestNeedsFuel
            ? "Rukaya_EmergencyTransport_Inspect_FuelNeeded".Translate(Mathf.FloorToInt(fuel), Mathf.CeilToInt(guestTargetFuel))
            : "Rukaya_EmergencyTransport_Inspect_FuelReady".Translate(Mathf.FloorToInt(fuel), Mathf.CeilToInt(guestTargetFuel));
        return repairText + "\n" + fuelText;
    }

    private void ExposeGuestMission()
    {
        Scribe_Values.Look(ref guestMission, "ravGuestMission");
        Scribe_Values.Look(ref guestSignalTag, "ravGuestSignalTag");
        Scribe_Values.Look(ref guestHasAmbush, "ravGuestHasAmbush");
        Scribe_Values.Look(ref guestTargetFuel, "ravGuestTargetFuel", 100f);
        Scribe_Values.Look(ref guestRepairPartsNeeded, "ravGuestRepairPartsNeeded", 4);
        Scribe_Values.Look(ref guestRepairPartsDone, "ravGuestRepairPartsDone");
        Scribe_Values.Look(ref guestInitialHitPoints, "ravGuestInitialHitPoints");
        Scribe_Values.Look(ref guestLanded, "ravGuestLanded");
        Scribe_Values.Look(ref guestSupplyDropArrived, "ravGuestSupplyDropArrived");
        Scribe_Values.Look(ref guestBoardingStarted, "ravGuestBoardingStarted");
        Scribe_Values.Look(ref guestDeparting, "ravGuestDeparting");
        Scribe_Values.Look(ref guestDepartedCleanly, "ravGuestDepartedCleanly");
        Scribe_Values.Look(ref guestAborted, "ravGuestAborted");
        Scribe_Values.Look(ref guestLandedTick, "ravGuestLandedTick", -1);
        Scribe_Values.Look(ref guestBoardingStartTick, "ravGuestBoardingStartTick", -1);
        Scribe_Values.Look(ref guestNextDepartRetryTick, "ravGuestNextDepartRetryTick", -1);
        Scribe_Values.Look(ref guestDepartWarnTick, "ravGuestDepartWarnTick", -1);
        Scribe_Values.Look(ref guestMissingPackSinceTick, "ravGuestMissingPackSinceTick", -1);
        Scribe_References.Look(ref guestReservedPad, "ravGuestReservedPad");
        Scribe_Collections.Look(ref guestCrew, "ravGuestCrew", LookMode.Reference);
        Scribe_Collections.Look(ref guestMechanics, "ravGuestMechanics", LookMode.Reference);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            guestCrew ??= new List<Pawn>();
            guestMechanics ??= new List<Pawn>();
            guestCrew.RemoveAll(p => p == null);
            guestMechanics.RemoveAll(p => p == null);
        }
    }
}
