using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RukayaAviation;

public sealed class AirSupportPlan
{
    public readonly List<bool> AircraftHeavy = new();
    public float TotalPointsCost;
    public bool HasAircraft => AircraftHeavy.Count > 0;
}

public static class AirSupportRaidPlanner
{
    public const float LightFighterCost = 600f;
    public const float InterceptorCost = 1200f;
    public const float MaxAirBudgetFraction = 0.35f;
    public const int MaxSupportAircraft = 2;
    public const float MinGroundPointsFloor = 400f;

    public static float GetMinGroundPoints(RaidStrategyDef strategy, Faction faction, PawnGroupKindDef groupKind)
    {
        float stratMin = 0f;
        if (strategy?.Worker != null && faction != null)
            stratMin = strategy.Worker.MinimumPoints(faction, groupKind ?? PawnGroupKindDefOf.Combat) * 1.05f;
        return Mathf.Max(MinGroundPointsFloor, stratMin);
    }

    public static float ComputeAirBudget(float adjustedPoints, float minGroundPoints)
    {
        if (adjustedPoints <= 0f) return 0f;
        return Mathf.Max(0f, Mathf.Min(adjustedPoints * MaxAirBudgetFraction, adjustedPoints - minGroundPoints));
    }

    public static bool CanAffordAny(float adjustedPoints, float minGroundPoints)
    {
        return ComputeAirBudget(adjustedPoints, minGroundPoints) >= LightFighterCost;
    }

    public static float EstimateAdjustedPoints(IncidentParms parms, PawnsArrivalModeDef mode, RaidStrategyDef strategy)
    {
        if (parms == null) return 0f;
        float points = parms.points;
        if (mode?.pointsFactorCurve != null)
            points *= mode.pointsFactorCurve.Evaluate(points);
        if (strategy?.pointsFactorCurve != null)
            points *= strategy.pointsFactorCurve.Evaluate(points);
        if (parms.raidAgeRestriction != null)
            points *= parms.raidAgeRestriction.threatPointsFactor;
        if (parms.target != null && parms.target.Tile.Valid)
            points *= parms.target.Tile.LayerDef.raidPointsFactor;
        return points;
    }

    public static AirSupportPlan PlanForRaid(float adjustedPoints, float minGroundPoints)
    {
        var plan = new AirSupportPlan();
        float budget = ComputeAirBudget(adjustedPoints, minGroundPoints);
        if (budget < LightFighterCost) return plan;

        if (budget < InterceptorCost)
        {
            plan.AircraftHeavy.Add(false);
            plan.TotalPointsCost = LightFighterCost;
            return plan;
        }

        if (budget < InterceptorCost + LightFighterCost)
        {
            if (Rand.Bool)
            {
                plan.AircraftHeavy.Add(true);
                plan.TotalPointsCost = InterceptorCost;
            }
            else
            {
                plan.AircraftHeavy.Add(false);
                plan.AircraftHeavy.Add(false);
                plan.TotalPointsCost = LightFighterCost * 2f;
            }
            return plan;
        }

        if (budget < InterceptorCost * 2f)
        {
            float roll = Rand.Value;
            if (roll < 0.55f)
            {
                plan.AircraftHeavy.Add(true);
                plan.AircraftHeavy.Add(false);
                plan.TotalPointsCost = InterceptorCost + LightFighterCost;
            }
            else if (roll < 0.80f)
            {
                plan.AircraftHeavy.Add(true);
                plan.TotalPointsCost = InterceptorCost;
            }
            else
            {
                plan.AircraftHeavy.Add(false);
                plan.AircraftHeavy.Add(false);
                plan.TotalPointsCost = LightFighterCost * 2f;
            }
            return plan;
        }

        if (Rand.Value < 0.55f)
        {
            plan.AircraftHeavy.Add(true);
            plan.AircraftHeavy.Add(true);
            plan.TotalPointsCost = InterceptorCost * 2f;
        }
        else
        {
            plan.AircraftHeavy.Add(true);
            plan.AircraftHeavy.Add(false);
            plan.TotalPointsCost = InterceptorCost + LightFighterCost;
        }
        return plan;
    }
}

public static class AirSupportRaidRuntime
{
    private sealed class RaidContext
    {
        public AirSupportPlan Plan;
        public bool CancelledBySAM;
        public bool Dispatched;
    }

    private struct ActiveRaidFrame
    {
        public IncidentParms Parms;
        public float PointsBeforeAirSupport;
        public bool Deducted;
    }

    private static readonly ConditionalWeakTable<IncidentParms, RaidContext> Contexts = new();
    [ThreadStatic] private static Stack<ActiveRaidFrame> activeFrames;

    public static bool IsAirSupportStrategy(RaidStrategyDef strategy)
        => strategy?.Worker is RaidStrategyWorker_AirSupport;

    private static RaidContext GetOrCreate(IncidentParms parms)
    {
        if (parms == null) return null;
        if (!Contexts.TryGetValue(parms, out RaidContext ctx))
        {
            ctx = new RaidContext();
            Contexts.Add(parms, ctx);
        }
        return ctx;
    }

    public static void MarkCancelledBySAM(IncidentParms parms)
    {
        RaidContext ctx = GetOrCreate(parms);
        if (ctx != null)
        {
            ctx.CancelledBySAM = true;
            ctx.Plan = null;
        }
    }

    public static bool WasCancelledBySAM(IncidentParms parms)
    {
        return parms != null && Contexts.TryGetValue(parms, out RaidContext ctx) && ctx.CancelledBySAM;
    }

    internal static int BeginRaidGeneration(IncidentWorker_Raid worker, IncidentParms parms, bool debugTest)
    {
        if (debugTest || !(worker is IncidentWorker_RaidEnemy) || parms == null || !(parms.target is Map))
            return 0;
        activeFrames ??= new Stack<ActiveRaidFrame>();
        activeFrames.Push(new ActiveRaidFrame { Parms = parms });
        return activeFrames.Count;
    }

    internal static bool HasActiveDepth(int depth)
        => activeFrames != null && activeFrames.Count >= depth;

    internal static void ApplyAirSupportPointsBudget(RaidStrategyDef raidStrategy, Faction faction, PawnGroupKindDef groupKind,
        IIncidentTarget target, ref float adjustedPoints)
    {
        if (activeFrames == null || activeFrames.Count == 0) return;
        if (!IsAirSupportStrategy(raidStrategy) || !(target is Map map)) return;
        if (!RukayaAirborneUtility.IsRukayaFaction(faction) || faction == null || !faction.HostileTo(Faction.OfPlayer)) return;
        if (map.Size.x < 140 || map.Size.z < 140 || (map.Tile.Valid && map.Tile.LayerDef.isSpace)) return;

        ActiveRaidFrame frame = activeFrames.Peek();
        if (frame.Deducted || frame.Parms.target != target) return;

        RaidContext ctx = GetOrCreate(frame.Parms);
        if (ctx == null || ctx.CancelledBySAM) return;

        float minGround = AirSupportRaidPlanner.GetMinGroundPoints(raidStrategy, faction, groupKind);
        AirSupportPlan plan = AirSupportRaidPlanner.PlanForRaid(adjustedPoints, minGround);
        if (!plan.HasAircraft) return;

        frame.PointsBeforeAirSupport = adjustedPoints;
        frame.Deducted = true;
        activeFrames.Pop();
        activeFrames.Push(frame);

        ctx.Plan = plan;
        adjustedPoints = Mathf.Max(minGround, adjustedPoints - plan.TotalPointsCost);
        if (Prefs.DevMode)
        {
            Log.Message($"[Rukaya AirSupport] Allocated {plan.AircraftHeavy.Count} aircraft ({string.Join(", ", plan.AircraftHeavy.Select(h => h ? "Mig31" : "Yak141"))}) for {plan.TotalPointsCost:F0} pts; ground points={adjustedPoints:F0} (from {frame.PointsBeforeAirSupport:F0}).");
        }
    }

    internal static void CompleteRaidGeneration(IncidentParms parms, bool generated, int depth)
    {
        if (depth == 0 || activeFrames == null || activeFrames.Count != depth) return;
        ActiveRaidFrame frame = activeFrames.Pop();
        if (frame.Parms != parms) return;

        if (!generated)
        {
            if (frame.Deducted) parms.points = frame.PointsBeforeAirSupport;
            return;
        }

        if (!Contexts.TryGetValue(parms, out RaidContext ctx) || ctx.CancelledBySAM || ctx.Dispatched) return;
        if (ctx.Plan == null || !ctx.Plan.HasAircraft) return;
        if (!(parms.target is Map map) || parms.faction == null || !parms.faction.HostileTo(Faction.OfPlayer)) return;

        ctx.Dispatched = true;
        AirRaids.ScheduleSupportSquadron(map, parms.faction, ctx.Plan);
    }
}

public class RaidStrategyWorker_AirSupport : RaidStrategyWorker_ImmediateAttack
{
    public override bool CanUseWith(IncidentParms parms, PawnGroupKindDef groupKind)
    {
        if (!base.CanUseWith(parms, groupKind)) return false;
        if (parms?.faction == null || !RukayaAirborneUtility.IsRukayaFaction(parms.faction)) return false;
        if (!parms.faction.HostileTo(Faction.OfPlayer)) return false;
        if (!(parms.target is Map map) || map.Size.x < 140 || map.Size.z < 140) return false;
        if (map.Tile.Valid && map.Tile.LayerDef.isSpace) return false;

        float minGround = AirSupportRaidPlanner.GetMinGroundPoints(def, parms.faction, groupKind);
        if (parms.raidArrivalMode != null)
        {
            float est = AirSupportRaidPlanner.EstimateAdjustedPoints(parms, parms.raidArrivalMode, def);
            return AirSupportRaidPlanner.CanAffordAny(est, minGround);
        }

        if (def.arriveModes == null || def.arriveModes.Count == 0) return false;
        for (int i = 0; i < def.arriveModes.Count; i++)
        {
            PawnsArrivalModeDef mode = def.arriveModes[i];
            if (mode == null || !mode.Worker.CanUseWith(parms)) continue;
            float est = AirSupportRaidPlanner.EstimateAdjustedPoints(parms, mode, def);
            if (AirSupportRaidPlanner.CanAffordAny(est, minGround)) return true;
        }
        return false;
    }
}

[HarmonyPatch(typeof(PawnsArrivalModeWorker), nameof(PawnsArrivalModeWorker.CanUseWith))]
public static class Patch_PawnsArrivalModeWorker_CanUseWith_RukayaAirSupport
{
    [HarmonyPostfix]
    public static void Postfix(PawnsArrivalModeWorker __instance, IncidentParms parms, ref bool __result)
    {
        if (!__result || parms == null || __instance?.def == null) return;
        if (!AirSupportRaidRuntime.IsAirSupportStrategy(parms.raidStrategy)) return;

        float minGround = AirSupportRaidPlanner.GetMinGroundPoints(parms.raidStrategy, parms.faction, parms.pawnGroupKind);
        float est = AirSupportRaidPlanner.EstimateAdjustedPoints(parms, __instance.def, parms.raidStrategy);
        if (!AirSupportRaidPlanner.CanAffordAny(est, minGround))
            __result = false;
    }
}

[HarmonyPatch(typeof(IncidentWorker_Raid), nameof(IncidentWorker_Raid.TryGenerateRaidInfo))]
public static class Patch_IncidentWorker_Raid_TryGenerateRaidInfo_RukayaAirSupport
{
    [HarmonyPrefix]
    public static void Prefix(IncidentWorker_Raid __instance, IncidentParms parms, bool debugTest, out int __state)
    {
        __state = AirSupportRaidRuntime.BeginRaidGeneration(__instance, parms, debugTest);
    }

    [HarmonyPostfix]
    public static void Postfix(IncidentParms parms, bool __result, int __state)
    {
        AirSupportRaidRuntime.CompleteRaidGeneration(parms, __result, __state);
    }

    [HarmonyFinalizer]
    public static Exception Finalizer(Exception __exception, IncidentParms parms, int __state)
    {
        if (__exception != null && __state > 0 && AirSupportRaidRuntime.HasActiveDepth(__state))
            AirSupportRaidRuntime.CompleteRaidGeneration(parms, false, __state);
        return __exception;
    }
}

[HarmonyPatch(typeof(IncidentWorker_Raid), nameof(IncidentWorker_Raid.AdjustedRaidPoints))]
public static class Patch_IncidentWorker_Raid_AdjustedRaidPoints_RukayaAirSupport
{
    // Run after RukayaSAMRaidHarmony so SAM interception cancels air support first.
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Low)]
    public static void Postfix(RaidStrategyDef raidStrategy, Faction faction, PawnGroupKindDef groupKind,
        IIncidentTarget target, ref float __result)
    {
        AirSupportRaidRuntime.ApplyAirSupportPointsBudget(raidStrategy, faction, groupKind, target, ref __result);
    }
}

[HarmonyPatch(typeof(IncidentWorker_RaidEnemy), "GetLetterText")]
public static class Patch_IncidentWorker_RaidEnemy_GetLetterText_RukayaAirSupport
{
    [HarmonyPostfix]
    public static void Postfix(IncidentParms parms, ref string __result)
    {
        if (parms == null || !AirSupportRaidRuntime.IsAirSupportStrategy(parms.raidStrategy)) return;
        if (!AirSupportRaidRuntime.WasCancelledBySAM(parms)) return;
        __result = __result + "\n\n" + "RAV_AirSupportInterceptedBySAM_LetterNote".Translate();
    }
}

public static class AirRaids
{
    private const int InitialSupportDelayTicks = 420;
    private const int StaggerSupportDelayTicks = 240;
    private const int RaidTargetRescanIntervalTicks = 120;
    private const int RaidNoTargetExitDelayTicks = 900;

    public static Faction HostileFaction()
    {
        return Find.FactionManager.AllFactionsVisible.Where(f => !f.IsPlayer && f.HostileTo(Faction.OfPlayer)
            && RukayaAirborneUtility.IsRukayaFaction(f)).RandomElementWithFallback();
    }

    public static void ScheduleSupportSquadron(Map map, Faction faction, AirSupportPlan plan)
    {
        if (map == null || faction == null || plan == null || !plan.HasAircraft) return;
        AirportMap airport = map.GetComponent<AirportMap>();
        if (airport == null) return;

        int now = Find.TickManager.TicksGame;
        int firstSide = Rand.Bool ? 0 : 1;
        for (int i = 0; i < plan.AircraftHeavy.Count; i++)
        {
            bool heavy = plan.AircraftHeavy[i];
            int arrivalTick = now + InitialSupportDelayTicks + i * StaggerSupportDelayTicks;
            int zOffset = plan.AircraftHeavy.Count == 1 ? 0 : (i == 0 ? -18 : 18);
            int side = i == 0 ? firstSide : 1 - firstSide;
            // Strategic SAM interception for raid-attached air support is handled once at raid entry.
            airport.QueueRaid(heavy, arrivalTick, faction, skipStrategicIntercept: true, entryZOffset: zOffset, preferredSide: side);
        }

        Messages.Message("RAV_AirSupportIncoming".Translate(plan.AircraftHeavy.Count),
            new TargetInfo(map.Center, map), MessageTypeDefOf.ThreatBig);
    }

    public static Aircraft SpawnRaid(Map map, bool heavy)
    {
        Faction faction = HostileFaction(); if (faction == null) return null;
        var pending = new PendingAirRaid { heavy = heavy, faction = faction, arrivalTick = Find.TickManager.TicksGame };
        if (pending.TryIntercept(map)) { map.GetComponent<AirportMap>().pendingRaids.Add(pending); return null; }
        return SpawnRaidUnchecked(map, heavy, faction);
    }

    internal static Aircraft SpawnRaidUnchecked(Map map, bool heavy, Faction faction, int entryZOffset = 0, int preferredSide = -1)
    {
        Aircraft plane = (Aircraft)ThingMaker.MakeThing(AV.Def(heavy ? "Mig31" : "Yak141"));
        plane.SetFaction(faction);
        bool west = preferredSide < 0 ? Rand.Bool : preferredSide == 0;
        int entryZ = Mathf.Clamp(map.Center.z + entryZOffset, 24, map.Size.z - 25);
        GenSpawn.Spawn(plane, new IntVec3(west ? 5 : map.Size.x - 6, 0, entryZ), map);
        plane.raid = true; plane.raidEntering = true; plane.State = FlightState.Flying; plane.fuel = plane.MaxFuel; plane.yaw = west ? 90 : 270;
        plane.ResetFlightVisuals(); plane.Refuelable.SyncGroundAccess();
        plane.SetRoute(new[] { AV.Flat(new IntVec3(west ? 35 : map.Size.x - 36, 0, entryZ)) });
        ConfigureSupportLoadout(plane, heavy);
        return plane;
    }

    // Strict anti-EVP enemy air-support loadout:
    // Wing/center pylons only; prioritizes Bombs > Rockets > Cannon.
    // Never equips ActiveMatterMissile, ClusterBomb, or GroundMissile.
    private static void ConfigureSupportLoadout(Aircraft plane, bool heavy)
    {
        for (int i = 0; i < plane.mounts.Count; i++)
        {
            plane.mounts[i].kind = StoreKind.Empty;
            plane.mounts[i].rounds = 0;
        }
        plane.FixedCannon.rounds = 0;

        StoreKind weapon;
        int roundsPerPylon;
        int secondaryRocketPerPylon = 0;
        int maxPasses;
        int duration;
        int rocketSalvo = 4;
        bool useCenterPylon = false;

        float roll = Rand.Value;
        if (!heavy)
        {
            if (roll < 0.40f)
            {
                weapon = StoreKind.Bomb;
                roundsPerPylon = 4; // 8 HE bombs on inner pair (2 passes)
                secondaryRocketPerPylon = 4; // 8 rockets on outer pair (2 passes)
                rocketSalvo = 4;
                maxPasses = 4;
                duration = 12000;
            }
            else if (roll < 0.55f)
            {
                weapon = StoreKind.IncendiaryBomb;
                roundsPerPylon = 4; // 8 incendiary bombs on inner pair (2 passes)
                secondaryRocketPerPylon = 4; // 8 rockets on outer pair (2 passes)
                rocketSalvo = 4;
                maxPasses = 4;
                duration = 12000;
            }
            else if (roll < 0.90f)
            {
                weapon = StoreKind.Rocket;
                roundsPerPylon = 8; // 16 rockets total across 2 pylons
                rocketSalvo = 4;
                maxPasses = 4;
                duration = 12000;
            }
            else
            {
                weapon = StoreKind.Cannon;
                roundsPerPylon = 60; // 120 rounds total across 2 pylons
                maxPasses = 3;
                duration = 12000;
            }
        }
        else
        {
            if (roll < 0.45f)
            {
                weapon = StoreKind.Bomb;
                roundsPerPylon = 8; // 4+4 wing + 8 center = 16 HE bombs total
                secondaryRocketPerPylon = 6; // 12 rockets on mid pair
                rocketSalvo = 6;
                maxPasses = 5;
                duration = 15000;
                useCenterPylon = true;
            }
            else if (roll < 0.60f)
            {
                weapon = StoreKind.IncendiaryBomb;
                roundsPerPylon = 8; // 4+4 wing + 8 center = 16 incendiary bombs total
                secondaryRocketPerPylon = 6; // 12 rockets on mid pair
                rocketSalvo = 6;
                maxPasses = 5;
                duration = 15000;
                useCenterPylon = true;
            }
            else if (roll < 0.90f)
            {
                weapon = StoreKind.Rocket;
                roundsPerPylon = 15; // 30 rockets total across 2 pylons
                rocketSalvo = 6;
                maxPasses = 5;
                duration = 15000;
            }
            else
            {
                weapon = StoreKind.Cannon;
                roundsPerPylon = 80; // 160 rounds total across 2 pylons
                maxPasses = 4;
                duration = 15000;
            }
        }

        plane.raidMaxPasses = maxPasses;
        plane.raidDuration = duration;
        plane.rocketSalvo = rocketSalvo;

        for (int offset = -1; offset <= 1; offset += 2)
        {
            int index = plane.CenterHardpoint + offset;
            if (!plane.CanMount(index, weapon)) continue;
            plane.mounts[index].kind = weapon;
            plane.mounts[index].rounds = Math.Min(roundsPerPylon, plane.StoreCapacity(index, weapon));
        }

        if (useCenterPylon && plane.CanMount(plane.CenterHardpoint, weapon))
        {
            int centerIndex = plane.CenterHardpoint;
            plane.mounts[centerIndex].kind = weapon;
            plane.mounts[centerIndex].rounds = Math.Min(roundsPerPylon, plane.StoreCapacity(centerIndex, weapon));
        }

        if (secondaryRocketPerPylon > 0)
        {
            for (int offset = -2; offset <= 2; offset += 4)
            {
                int index = plane.CenterHardpoint + offset;
                if (!plane.CanMount(index, StoreKind.Rocket)) continue;
                plane.mounts[index].kind = StoreKind.Rocket;
                plane.mounts[index].rounds = Math.Min(secondaryRocketPerPylon, plane.StoreCapacity(index, StoreKind.Rocket));
            }
        }
    }

    private static AttackKind SelectAllowedRaidWeapon(Aircraft p)
    {
        if (p.Ammo(AttackKind.Bomb) > 0) return AttackKind.Bomb;
        if (p.Ammo(AttackKind.IncendiaryBomb) > 0) return AttackKind.IncendiaryBomb;
        if (p.Ammo(AttackKind.Rocket) > 0) return AttackKind.Rocket;
        if (p.Ammo(AttackKind.Cannon) > 0) return AttackKind.Cannon;
        return AttackKind.None;
    }

    public static void CheckGroundForceSync(Aircraft p)
    {
        if (p == null || !p.raid || p.raidExiting || p.Map == null || p.Faction == null) return;

        int activeFighters = 0;
        List<Pawn> factionPawns = p.Map.mapPawns.SpawnedPawnsInFaction(p.Faction);
        for (int i = 0; i < factionPawns.Count; i++)
        {
            Pawn pawn = factionPawns[i];
            if (pawn == null || pawn.Dead || pawn.Downed) continue;
            if (!IsGroundPawnRetreating(pawn))
                activeFighters++;
        }

        if (activeFighters > 0)
        {
            p.raidHadGroundForce = true;
            return;
        }

        if (p.raidHadGroundForce)
            p.BeginRaidExit();
    }

    private static bool IsGroundPawnRetreating(Pawn pawn)
    {
        if (pawn.MentalStateDef == MentalStateDefOf.PanicFlee)
            return true;

        DutyDef dutyDef = pawn.mindState?.duty?.def;
        if (dutyDef != null && (dutyDef == DutyDefOf.ExitMapBest
            || dutyDef == DutyDefOf.ExitMapBestAndDefendSelf
            || dutyDef == DutyDefOf.ExitMapRandom
            || dutyDef == DutyDefOf.ExitMapNearDutyTarget))
        {
            return true;
        }

        LordToil toil = pawn.GetLord()?.CurLordToil;
        return toil is LordToil_PanicFlee or LordToil_ExitMap or LordToil_ExitMapTraderFighting;
    }

    private static bool TryOrderReachableRaidPass(Aircraft p, AttackKind kind, int margin, int halfSpan, out bool anyHostileOnMap)
    {
        Map map = p.Map;
        Faction raidFaction = p.Faction;
        anyHostileOnMap = false;

        bool InSafeArea(IntVec3 pos)
            => pos.x >= margin && pos.x <= map.Size.x - 1 - margin
            && pos.z >= margin && pos.z <= map.Size.z - 1 - margin;

        List<IntVec3> safeHostilePawns = new();
        IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
        for (int i = 0; i < pawns.Count; i++)
        {
            Pawn pawn = pawns[i];
            if (pawn == null || pawn.Dead || pawn.Downed || pawn.Position.Fogged(map)) continue;
            if (pawn.Faction == null || !pawn.Faction.HostileTo(raidFaction)) continue;
            anyHostileOnMap = true;
            if (InSafeArea(pawn.Position))
                safeHostilePawns.Add(pawn.Position);
        }

        List<IntVec3> safeHostileTurrets = new();
        if (Faction.OfPlayer != null && Faction.OfPlayer.HostileTo(raidFaction))
        {
            foreach (Building b in map.listerBuildings.allBuildingsColonistCombatTargets.OfType<Building>())
            {
                if (b.Spawned && !(b is Aircraft) && !b.Position.Fogged(map))
                {
                    anyHostileOnMap = true;
                    if (InSafeArea(b.Position))
                        safeHostileTurrets.Add(b.Position);
                }
            }
        }

        List<IntVec3> safeHostileBuildings = new();
        IReadOnlyList<Thing> allThings = map.listerThings.AllThings;
        for (int i = 0; i < allThings.Count; i++)
        {
            if (allThings[i] is not Building b || b is Aircraft || !b.Spawned) continue;
            if (b.Faction == null || !b.Faction.HostileTo(raidFaction) || b.Position.Fogged(map)) continue;
            anyHostileOnMap = true;
            if (!InSafeArea(b.Position)) continue;
            if (b is Building_Turret)
            {
                if (!safeHostileTurrets.Contains(b.Position))
                    safeHostileTurrets.Add(b.Position);
            }
            else
            {
                safeHostileBuildings.Add(b.Position);
            }
        }

        List<IntVec3> candidates = new();
        safeHostilePawns.Shuffle();
        for (int i = 0; i < Math.Min(8, safeHostilePawns.Count); i++)
            candidates.Add(safeHostilePawns[i]);

        safeHostileTurrets.Shuffle();
        for (int i = 0; i < Math.Min(4, safeHostileTurrets.Count); i++)
        {
            if (!candidates.Contains(safeHostileTurrets[i]))
                candidates.Add(safeHostileTurrets[i]);
        }

        safeHostileBuildings.Shuffle();
        for (int i = 0; i < Math.Min(4, safeHostileBuildings.Count); i++)
        {
            if (!candidates.Contains(safeHostileBuildings[i]))
                candidates.Add(safeHostileBuildings[i]);
        }

        if (candidates.Count == 0)
            return false;

        IntVec3[] dirs = p.passes % 2 == 0
            ? new[] { IntVec3.East, IntVec3.West, IntVec3.North, IntVec3.South }
            : new[] { IntVec3.West, IntVec3.East, IntVec3.South, IntVec3.North };

        for (int c = 0; c < candidates.Count; c++)
        {
            IntVec3 center = candidates[c];
            for (int i = 0; i < dirs.Length; i++)
            {
                IntVec3 dir = dirs[i];
                if (p.OrderAttack(kind, center - dir * halfSpan, center + dir * halfSpan, silent: true))
                    return true;
            }
        }

        return false;
    }

    public static void RaidPass(Aircraft p)
    {
        if (p.raidExiting || p.Map == null) return;
        int maxPasses = p.raidMaxPasses > 0 ? p.raidMaxPasses : (p.Heavy ? 4 : 3);
        if (p.passes >= maxPasses || p.ageTicks >= p.raidDuration) { p.BeginRaidExit(); return; }

        AttackKind kind = SelectAllowedRaidWeapon(p);
        if (kind == AttackKind.None) { p.BeginRaidExit(); return; }

        int margin = Math.Min(56, Math.Max(46, Math.Min(p.Map.Size.x, p.Map.Size.z) / 2 - 4));
        int halfSpan = Math.Min(12, Math.Max(4, margin - 44));
        if (TryOrderReachableRaidPass(p, kind, margin, halfSpan, out bool anyHostileOnMap))
        {
            p.raidNoTargetStartTick = 0;
            p.raidNextScanTick = 0;
            p.passes++;
            return;
        }

        int now = Find.TickManager.TicksGame;
        if (anyHostileOnMap)
        {
            p.raidNoTargetStartTick = 0;
            p.raidNextScanTick = now + RaidTargetRescanIntervalTicks;
            if (p.Heavy && !p.loitering) p.Loiter();
            return;
        }

        if (p.raidNoTargetStartTick <= 0)
            p.raidNoTargetStartTick = now;

        if (now - p.raidNoTargetStartTick >= RaidNoTargetExitDelayTicks)
        {
            p.BeginRaidExit();
            return;
        }

        p.raidNextScanTick = now + RaidTargetRescanIntervalTicks;
        if (p.Heavy && !p.loitering) p.Loiter();
    }
}
