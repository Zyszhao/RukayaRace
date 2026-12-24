using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RukayaRace.AirDefense;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RukayaAviation;

public enum AirSupportLoadoutKind
{
    Auto = 0,
    Cannon = 1,
    Rocket = 2,
    IncendiaryBomb = 3,
    Bomb = 4,
    ClusterBomb = 5,
    GroundMissile = 6
}

public sealed class AirSupportAircraftPlan
{
    public bool Heavy;
    public AirSupportLoadoutKind LoadoutKind;
    public float PointsCost;
}

public sealed class AirSupportPlan
{
    public readonly List<AirSupportAircraftPlan> Aircraft = new();
    public float TotalPointsCost;
    public float RaidPoints;
    public bool HasAircraft => Aircraft.Count > 0;
}

public struct AirSupportLoadoutSpec
{
    public AirSupportLoadoutKind Kind;
    public StoreKind InnerWeapon;
    public int InnerRounds;
    public StoreKind CenterWeapon;
    public int CenterRounds;
    public StoreKind SecondaryWeapon;
    public int SecondaryRounds;
    public int OuterCannonRounds;
    public int FixedCannonRounds;
    public int RocketSalvo;
    public int MaxPasses;
    public int Duration;
    public float LoadoutPointsCost;
}

public static class AirSupportRaidPlanner
{
    public const float LightFighterBaseCost = 380f;
    public const float InterceptorBaseCost = 720f;
    public const float MaxAirBudgetFraction = 0.35f;
    public const int MaxSupportAircraft = 3;
    public const float MinGroundPointsFloor = 400f;
    public const float EarlyTierMaxPoints = 3500f;
    public const float HighTierPointsThreshold = 9000f;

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

    public static float GetOrdnanceUnitCost(StoreKind kind) => kind switch
    {
        StoreKind.Cannon => 0.8f,
        StoreKind.Rocket => 8f,
        StoreKind.IncendiaryBomb => 22f,
        StoreKind.Bomb => 24f,
        StoreKind.ClusterBomb => 48f,
        StoreKind.GroundMissile => 45f,
        _ => 0f
    };

    public static float ComputeLoadoutPointsCost(AirSupportLoadoutSpec spec)
    {
        float cost = spec.InnerRounds * 2f * GetOrdnanceUnitCost(spec.InnerWeapon)
            + spec.CenterRounds * GetOrdnanceUnitCost(spec.CenterWeapon)
            + spec.SecondaryRounds * 2f * GetOrdnanceUnitCost(spec.SecondaryWeapon)
            + spec.OuterCannonRounds * 2f * GetOrdnanceUnitCost(StoreKind.Cannon)
            + spec.FixedCannonRounds * GetOrdnanceUnitCost(StoreKind.Cannon);
        return Mathf.Round(cost);
    }

    public static AirSupportLoadoutKind RollLoadoutKind(bool heavy, float raidPoints)
    {
        float roll = Rand.Value;
        bool isLowTier = raidPoints < EarlyTierMaxPoints;
        bool isHighTier = raidPoints >= HighTierPointsThreshold;

        if (!heavy)
        {
            if (isLowTier)
            {
                if (roll < 0.50f) return AirSupportLoadoutKind.Cannon;
                if (roll < 0.88f) return AirSupportLoadoutKind.Rocket;
                if (roll < 0.95f) return AirSupportLoadoutKind.IncendiaryBomb;
                return AirSupportLoadoutKind.Bomb;
            }
            if (!isHighTier)
            {
                if (roll < 0.40f) return AirSupportLoadoutKind.Rocket;
                if (roll < 0.70f) return AirSupportLoadoutKind.Bomb;
                if (roll < 0.85f) return AirSupportLoadoutKind.IncendiaryBomb;
                return AirSupportLoadoutKind.Cannon;
            }
            if (roll < 0.30f) return AirSupportLoadoutKind.Bomb;
            if (roll < 0.50f) return AirSupportLoadoutKind.ClusterBomb;
            if (roll < 0.68f) return AirSupportLoadoutKind.IncendiaryBomb;
            if (roll < 0.92f) return AirSupportLoadoutKind.Rocket;
            return AirSupportLoadoutKind.Cannon;
        }

        if (isLowTier)
        {
            if (roll < 0.45f) return AirSupportLoadoutKind.Rocket;
            if (roll < 0.75f) return AirSupportLoadoutKind.Cannon;
            if (roll < 0.88f) return AirSupportLoadoutKind.IncendiaryBomb;
            return AirSupportLoadoutKind.Bomb;
        }
        if (!isHighTier)
        {
            if (roll < 0.40f) return AirSupportLoadoutKind.Bomb;
            if (roll < 0.70f) return AirSupportLoadoutKind.Rocket;
            if (roll < 0.90f) return AirSupportLoadoutKind.IncendiaryBomb;
            return AirSupportLoadoutKind.Cannon;
        }
        if (roll < 0.28f) return AirSupportLoadoutKind.Bomb;
        if (roll < 0.48f) return AirSupportLoadoutKind.ClusterBomb;
        if (roll < 0.64f) return AirSupportLoadoutKind.IncendiaryBomb;
        if (roll < 0.82f) return AirSupportLoadoutKind.GroundMissile;
        if (roll < 0.95f) return AirSupportLoadoutKind.Rocket;
        return AirSupportLoadoutKind.Cannon;
    }

    public static AirSupportLoadoutSpec BuildLoadoutSpec(bool heavy, float raidPoints, AirSupportLoadoutKind kind)
    {
        if (kind == AirSupportLoadoutKind.Auto)
            kind = RollLoadoutKind(heavy, raidPoints);

        bool isLowTier = raidPoints < EarlyTierMaxPoints;
        bool isHighTier = raidPoints >= HighTierPointsThreshold;

        // Normalize loadouts that are gated to high-tier raids (>= 9000) or MiG-31 only.
        if (!isHighTier && (kind == AirSupportLoadoutKind.ClusterBomb || kind == AirSupportLoadoutKind.GroundMissile))
            kind = isLowTier ? AirSupportLoadoutKind.Cannon : AirSupportLoadoutKind.Bomb;
        if (!heavy && kind == AirSupportLoadoutKind.GroundMissile)
            kind = AirSupportLoadoutKind.Bomb;

        var spec = new AirSupportLoadoutSpec
        {
            Kind = kind,
            RocketSalvo = heavy ? 6 : 4
        };

        if (!heavy)
        {
            if (isLowTier)
            {
                spec.MaxPasses = 2;
                spec.Duration = 7200;
                switch (kind)
                {
                    case AirSupportLoadoutKind.Rocket:
                        spec.InnerWeapon = StoreKind.Rocket;
                        spec.InnerRounds = 4;
                        spec.RocketSalvo = 2;
                        break;
                    case AirSupportLoadoutKind.IncendiaryBomb:
                        spec.InnerWeapon = StoreKind.IncendiaryBomb;
                        spec.InnerRounds = 1;
                        spec.MaxPasses = 1;
                        break;
                    case AirSupportLoadoutKind.Bomb:
                        spec.InnerWeapon = StoreKind.Bomb;
                        spec.InnerRounds = 1;
                        spec.MaxPasses = 1;
                        break;
                    default:
                        spec.Kind = AirSupportLoadoutKind.Cannon;
                        spec.InnerWeapon = StoreKind.Cannon;
                        spec.InnerRounds = 30;
                        break;
                }
            }
            else if (!isHighTier)
            {
                spec.MaxPasses = 4;
                spec.Duration = 12000;
                switch (kind)
                {
                    case AirSupportLoadoutKind.Rocket:
                        spec.InnerWeapon = StoreKind.Rocket;
                        spec.InnerRounds = 10;
                        spec.RocketSalvo = 4;
                        break;
                    case AirSupportLoadoutKind.Bomb:
                        spec.InnerWeapon = StoreKind.Bomb;
                        spec.InnerRounds = 4;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 4;
                        spec.RocketSalvo = 4;
                        break;
                    case AirSupportLoadoutKind.IncendiaryBomb:
                        spec.InnerWeapon = StoreKind.IncendiaryBomb;
                        spec.InnerRounds = 3;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 4;
                        spec.RocketSalvo = 4;
                        break;
                    default:
                        spec.Kind = AirSupportLoadoutKind.Cannon;
                        spec.InnerWeapon = StoreKind.Cannon;
                        spec.InnerRounds = 70;
                        spec.FixedCannonRounds = 40;
                        break;
                }
            }
            else
            {
                spec.MaxPasses = 4;
                spec.Duration = 15500;
                spec.RocketSalvo = 6;
                switch (kind)
                {
                    case AirSupportLoadoutKind.Bomb:
                        spec.InnerWeapon = StoreKind.Bomb;
                        spec.InnerRounds = 4;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 8;
                        spec.FixedCannonRounds = 60;
                        break;
                    case AirSupportLoadoutKind.ClusterBomb:
                        spec.InnerWeapon = StoreKind.ClusterBomb;
                        spec.InnerRounds = 3;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 8;
                        spec.FixedCannonRounds = 60;
                        break;
                    case AirSupportLoadoutKind.IncendiaryBomb:
                        spec.InnerWeapon = StoreKind.IncendiaryBomb;
                        spec.InnerRounds = 4;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 8;
                        spec.FixedCannonRounds = 60;
                        break;
                    case AirSupportLoadoutKind.Rocket:
                        spec.InnerWeapon = StoreKind.Rocket;
                        spec.InnerRounds = 14;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 8;
                        spec.FixedCannonRounds = 40;
                        break;
                    default:
                        spec.Kind = AirSupportLoadoutKind.Cannon;
                        spec.InnerWeapon = StoreKind.Cannon;
                        spec.InnerRounds = 100;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 6;
                        spec.FixedCannonRounds = 80;
                        break;
                }
            }
        }
        else
        {
            if (isLowTier)
            {
                spec.MaxPasses = 2;
                spec.Duration = 8400;
                switch (kind)
                {
                    case AirSupportLoadoutKind.Rocket:
                        spec.InnerWeapon = StoreKind.Rocket;
                        spec.InnerRounds = 6;
                        spec.RocketSalvo = 4;
                        break;
                    case AirSupportLoadoutKind.IncendiaryBomb:
                        spec.InnerWeapon = StoreKind.IncendiaryBomb;
                        spec.InnerRounds = 2;
                        break;
                    case AirSupportLoadoutKind.Bomb:
                        spec.InnerWeapon = StoreKind.Bomb;
                        spec.InnerRounds = 2;
                        break;
                    default:
                        spec.Kind = AirSupportLoadoutKind.Cannon;
                        spec.InnerWeapon = StoreKind.Cannon;
                        spec.InnerRounds = 45;
                        break;
                }
            }
            else if (!isHighTier)
            {
                spec.MaxPasses = 5;
                spec.Duration = 14500;
                spec.RocketSalvo = 6;
                switch (kind)
                {
                    case AirSupportLoadoutKind.Bomb:
                        spec.InnerWeapon = StoreKind.Bomb;
                        spec.InnerRounds = 4;
                        spec.CenterWeapon = StoreKind.Bomb;
                        spec.CenterRounds = 6;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 6;
                        break;
                    case AirSupportLoadoutKind.Rocket:
                        spec.InnerWeapon = StoreKind.Rocket;
                        spec.InnerRounds = 14;
                        break;
                    case AirSupportLoadoutKind.IncendiaryBomb:
                        spec.InnerWeapon = StoreKind.IncendiaryBomb;
                        spec.InnerRounds = 4;
                        spec.CenterWeapon = StoreKind.IncendiaryBomb;
                        spec.CenterRounds = 6;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 6;
                        break;
                    default:
                        spec.Kind = AirSupportLoadoutKind.Cannon;
                        spec.InnerWeapon = StoreKind.Cannon;
                        spec.InnerRounds = 90;
                        break;
                }
            }
            else
            {
                spec.MaxPasses = 5;
                spec.Duration = 18000;
                spec.RocketSalvo = 6;
                switch (kind)
                {
                    case AirSupportLoadoutKind.Bomb:
                        spec.InnerWeapon = StoreKind.Bomb;
                        spec.InnerRounds = 4;
                        spec.CenterWeapon = StoreKind.Bomb;
                        spec.CenterRounds = 8;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 10;
                        spec.OuterCannonRounds = 60;
                        break;
                    case AirSupportLoadoutKind.ClusterBomb:
                        spec.InnerWeapon = StoreKind.ClusterBomb;
                        spec.InnerRounds = 3;
                        spec.CenterWeapon = StoreKind.ClusterBomb;
                        spec.CenterRounds = 4;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 10;
                        spec.OuterCannonRounds = 60;
                        break;
                    case AirSupportLoadoutKind.IncendiaryBomb:
                        spec.InnerWeapon = StoreKind.IncendiaryBomb;
                        spec.InnerRounds = 4;
                        spec.CenterWeapon = StoreKind.IncendiaryBomb;
                        spec.CenterRounds = 8;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 10;
                        spec.OuterCannonRounds = 60;
                        break;
                    case AirSupportLoadoutKind.GroundMissile:
                        spec.InnerWeapon = StoreKind.Bomb;
                        spec.InnerRounds = 4;
                        spec.CenterWeapon = StoreKind.GroundMissile;
                        spec.CenterRounds = 2;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 10;
                        spec.OuterCannonRounds = 60;
                        break;
                    case AirSupportLoadoutKind.Rocket:
                        spec.InnerWeapon = StoreKind.Rocket;
                        spec.InnerRounds = 16;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 12;
                        spec.OuterCannonRounds = 60;
                        spec.RocketSalvo = 8;
                        break;
                    default:
                        spec.Kind = AirSupportLoadoutKind.Cannon;
                        spec.InnerWeapon = StoreKind.Cannon;
                        spec.InnerRounds = 120;
                        spec.SecondaryWeapon = StoreKind.Rocket;
                        spec.SecondaryRounds = 10;
                        break;
                }
            }
        }

        spec.LoadoutPointsCost = ComputeLoadoutPointsCost(spec);
        return spec;
    }

    public static float GetAircraftPointsCost(bool heavy, float raidPoints, AirSupportLoadoutKind kind)
    {
        float baseCost = heavy ? InterceptorBaseCost : LightFighterBaseCost;
        return baseCost + BuildLoadoutSpec(heavy, raidPoints, kind).LoadoutPointsCost;
    }

    public static float GetMinAircraftPointsCost(bool heavy, float raidPoints)
        => GetAircraftPointsCost(heavy, raidPoints, AirSupportLoadoutKind.Cannon);

    public static bool CanAffordAny(float adjustedPoints, float minGroundPoints)
    {
        return ComputeAirBudget(adjustedPoints, minGroundPoints) >= GetMinAircraftPointsCost(false, adjustedPoints);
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

    private static AirSupportLoadoutKind SelectLoadoutForBudget(bool heavy, float raidPoints, float maxCost)
    {
        AirSupportLoadoutKind rolled = RollLoadoutKind(heavy, raidPoints);
        if (GetAircraftPointsCost(heavy, raidPoints, rolled) <= maxCost)
            return rolled;

        AirSupportLoadoutKind[] candidates =
        {
            AirSupportLoadoutKind.ClusterBomb,
            AirSupportLoadoutKind.GroundMissile,
            AirSupportLoadoutKind.Bomb,
            AirSupportLoadoutKind.IncendiaryBomb,
            AirSupportLoadoutKind.Rocket,
            AirSupportLoadoutKind.Cannon
        };

        AirSupportLoadoutKind bestKind = AirSupportLoadoutKind.Cannon;
        float bestCost = -1f;
        for (int i = 0; i < candidates.Length; i++)
        {
            AirSupportLoadoutKind kind = candidates[i];
            if (raidPoints < HighTierPointsThreshold && (kind == AirSupportLoadoutKind.ClusterBomb || kind == AirSupportLoadoutKind.GroundMissile))
                continue;
            if (!heavy && kind == AirSupportLoadoutKind.GroundMissile)
                continue;

            float cost = GetAircraftPointsCost(heavy, raidPoints, kind);
            if (cost <= maxCost && cost > bestCost)
            {
                bestCost = cost;
                bestKind = kind;
            }
        }
        return bestKind;
    }

    public static AirSupportPlan PlanForRaid(float adjustedPoints, float minGroundPoints)
    {
        var plan = new AirSupportPlan { RaidPoints = adjustedPoints };
        float budget = ComputeAirBudget(adjustedPoints, minGroundPoints);
        float minLight = GetMinAircraftPointsCost(false, adjustedPoints);
        if (budget < minLight) return plan;

        float minHeavy = GetMinAircraftPointsCost(true, adjustedPoints);
        List<bool> slots = new(MaxSupportAircraft);

        // Early tier: cap to a single light fighter so lower aircraft costs do not bring MiG-31 or multi-plane wings early.
        if (adjustedPoints < EarlyTierMaxPoints || budget < minHeavy)
        {
            slots.Add(false);
        }
        else if (adjustedPoints < 5500f || budget < minHeavy + minLight)
        {
            if (Rand.Bool || budget < minLight * 2f)
            {
                slots.Add(true);
            }
            else
            {
                slots.Add(false);
                slots.Add(false);
            }
        }
        else if (adjustedPoints < 7200f || budget < minHeavy * 2f)
        {
            float roll = Rand.Value;
            if (roll < 0.55f)
            {
                slots.Add(true);
                slots.Add(false);
            }
            else if (roll < 0.80f)
            {
                slots.Add(true);
            }
            else
            {
                slots.Add(false);
                slots.Add(false);
            }
        }
        else if (adjustedPoints > HighTierPointsThreshold)
        {
            float roll = Rand.Value;
            if (budget >= minHeavy * 3f)
            {
                if (roll < 0.40f)
                {
                    slots.Add(true);
                    slots.Add(true);
                    slots.Add(true);
                }
                else if (roll < 0.75f)
                {
                    slots.Add(true);
                    slots.Add(true);
                    slots.Add(false);
                }
                else if (roll < 0.90f)
                {
                    slots.Add(true);
                    slots.Add(false);
                    slots.Add(false);
                }
                else
                {
                    slots.Add(true);
                    slots.Add(true);
                }
            }
            else if (budget >= minHeavy * 2f + minLight)
            {
                if (roll < 0.60f)
                {
                    slots.Add(true);
                    slots.Add(true);
                    slots.Add(false);
                }
                else
                {
                    slots.Add(true);
                    slots.Add(false);
                    slots.Add(false);
                }
            }
            else if (budget >= minHeavy + minLight * 2f)
            {
                if (roll < 0.55f)
                {
                    slots.Add(true);
                    slots.Add(false);
                    slots.Add(false);
                }
                else
                {
                    slots.Add(true);
                    slots.Add(true);
                }
            }
            else if (Rand.Value < 0.55f)
            {
                slots.Add(true);
                slots.Add(true);
            }
            else
            {
                slots.Add(true);
                slots.Add(false);
            }
        }
        else
        {
            if (Rand.Value < 0.55f)
            {
                slots.Add(true);
                slots.Add(true);
            }
            else
            {
                slots.Add(true);
                slots.Add(false);
            }
        }

        float remainingBudget = budget;
        for (int i = 0; i < slots.Count; i++)
        {
            bool heavy = slots[i];
            float reservedForRest = 0f;
            for (int j = i + 1; j < slots.Count; j++)
                reservedForRest += GetMinAircraftPointsCost(slots[j], adjustedPoints);

            float maxForThis = Mathf.Max(GetMinAircraftPointsCost(heavy, adjustedPoints), remainingBudget - reservedForRest);
            AirSupportLoadoutKind loadoutKind = SelectLoadoutForBudget(heavy, adjustedPoints, maxForThis);
            float aircraftCost = GetAircraftPointsCost(heavy, adjustedPoints, loadoutKind);

            plan.Aircraft.Add(new AirSupportAircraftPlan
            {
                Heavy = heavy,
                LoadoutKind = loadoutKind,
                PointsCost = aircraftCost
            });
            plan.TotalPointsCost += aircraftCost;
            remainingBudget = Mathf.Max(0f, remainingBudget - aircraftCost);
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
            Log.Message($"[Rukaya AirSupport] Allocated {plan.Aircraft.Count} aircraft ({string.Join(", ", plan.Aircraft.Select(a => $"{(a.Heavy ? "Mig31" : "Yak141")}[{a.LoadoutKind}:{a.PointsCost:F0}]"))}) for {plan.TotalPointsCost:F0} pts; ground points={adjustedPoints:F0} (from {frame.PointsBeforeAirSupport:F0}).");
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
        int count = plan.Aircraft.Count;
        for (int i = 0; i < count; i++)
        {
            AirSupportAircraftPlan entry = plan.Aircraft[i];
            int arrivalTick = now + InitialSupportDelayTicks + i * StaggerSupportDelayTicks;
            int zOffset = count == 1 ? 0 : (count == 2 ? (i == 0 ? -18 : 18) : (i == 0 ? -24 : (i == 1 ? 24 : 0)));
            int side = (firstSide + i) % 2;
            // Strategic SAM interception for raid-attached air support is handled once at raid entry.
            airport.QueueRaid(entry.Heavy, arrivalTick, faction, skipStrategicIntercept: true, entryZOffset: zOffset, preferredSide: side, raidPoints: plan.RaidPoints, loadoutKind: entry.LoadoutKind);
        }

        Messages.Message("RAV_AirSupportIncoming".Translate(plan.Aircraft.Count),
            new TargetInfo(map.Center, map), MessageTypeDefOf.ThreatBig);
    }

    public static Aircraft SpawnRaid(Map map, bool heavy)
    {
        Faction faction = HostileFaction(); if (faction == null) return null;
        float threatPoints = StorytellerUtility.DefaultThreatPointsNow(map);
        var pending = new PendingAirRaid { heavy = heavy, faction = faction, arrivalTick = Find.TickManager.TicksGame, raidPoints = threatPoints };
        if (pending.TryIntercept(map)) { map.GetComponent<AirportMap>().pendingRaids.Add(pending); return null; }
        return SpawnRaidUnchecked(map, heavy, faction, raidPoints: threatPoints);
    }

    internal static Aircraft SpawnRaidUnchecked(Map map, bool heavy, Faction faction, int entryZOffset = 0, int preferredSide = -1, float raidPoints = 0f, AirSupportLoadoutKind loadoutKind = AirSupportLoadoutKind.Auto)
    {
        if (raidPoints <= 0f)
            raidPoints = Mathf.Max(1800f, StorytellerUtility.DefaultThreatPointsNow(map));

        Aircraft plane = (Aircraft)ThingMaker.MakeThing(AV.Def(heavy ? "Mig31" : "Yak141"));
        plane.SetFaction(faction);
        bool west = preferredSide < 0 ? Rand.Bool : preferredSide == 0;
        int entryZ = Mathf.Clamp(map.Center.z + entryZOffset, 24, map.Size.z - 25);
        GenSpawn.Spawn(plane, new IntVec3(west ? 5 : map.Size.x - 6, 0, entryZ), map);
        plane.raid = true; plane.raidEntering = true; plane.State = FlightState.Flying; plane.fuel = plane.MaxFuel; plane.yaw = west ? 90 : 270;
        plane.raidPoints = raidPoints;
        plane.ResetFlightVisuals(); plane.Refuelable.SyncGroundAccess();
        plane.SetRoute(new[] { AV.Flat(new IntVec3(west ? 35 : map.Size.x - 36, 0, entryZ)) });
        ConfigureSupportLoadout(plane, heavy, raidPoints, loadoutKind);
        ConfigureRetreatThresholds(plane, heavy, raidPoints);
        return plane;
    }

    private static void ConfigureRetreatThresholds(Aircraft plane, bool heavy, float raidPoints)
    {
        float tierT = Mathf.Clamp01((raidPoints - 1800f) / 8200f);
        plane.raidRetreatHpPct = Mathf.Clamp(Mathf.Lerp(0.70f, 0.20f, tierT) - (heavy ? 0.04f : 0f), 0.16f, 0.72f);
        float basePressure = heavy ? 260f : 160f;
        plane.raidPressureLimitOverride = Mathf.Round(basePressure * Mathf.Lerp(0.55f, 1.65f, tierT));
    }

    private static void MountPair(Aircraft plane, int offsetAbs, StoreKind kind, int roundsPerPylon)
    {
        if (roundsPerPylon <= 0) return;
        for (int sign = -1; sign <= 1; sign += 2)
        {
            int index = plane.CenterHardpoint + sign * offsetAbs;
            if (!plane.CanMount(index, kind)) continue;
            plane.mounts[index].kind = kind;
            plane.mounts[index].rounds = Math.Min(roundsPerPylon, plane.StoreCapacity(index, kind));
        }
    }

    private static void MountCenter(Aircraft plane, StoreKind kind, int rounds)
    {
        if (rounds <= 0) return;
        int centerIndex = plane.CenterHardpoint;
        if (!plane.CanMount(centerIndex, kind)) return;
        plane.mounts[centerIndex].kind = kind;
        plane.mounts[centerIndex].rounds = Math.Min(rounds, plane.StoreCapacity(centerIndex, kind));
    }

    // Strict anti-EVP enemy air-support loadout:
    // Never equips ActiveMatterMissile; GroundMissile (against emplacements/buildings) and ClusterBomb are unlocked only in high-point raids (>= 9000).
    private static void ConfigureSupportLoadout(Aircraft plane, bool heavy, float raidPoints, AirSupportLoadoutKind loadoutKind = AirSupportLoadoutKind.Auto)
    {
        for (int i = 0; i < plane.mounts.Count; i++)
        {
            plane.mounts[i].kind = StoreKind.Empty;
            plane.mounts[i].rounds = 0;
        }
        plane.FixedCannon.rounds = 0;

        AirSupportLoadoutSpec spec = AirSupportRaidPlanner.BuildLoadoutSpec(heavy, raidPoints, loadoutKind);
        plane.raidMaxPasses = spec.MaxPasses;
        plane.raidDuration = spec.Duration;
        plane.rocketSalvo = spec.RocketSalvo;

        MountPair(plane, 1, spec.InnerWeapon, spec.InnerRounds);
        MountCenter(plane, spec.CenterWeapon, spec.CenterRounds);
        MountPair(plane, 2, spec.SecondaryWeapon, spec.SecondaryRounds);
        if (heavy && spec.OuterCannonRounds > 0)
            MountPair(plane, 3, StoreKind.Cannon, spec.OuterCannonRounds);
        if (!heavy && spec.FixedCannonRounds > 0)
            plane.FixedCannon.rounds = Math.Min(spec.FixedCannonRounds, Hardpoint.Capacity(StoreKind.Cannon));
    }

    private enum RaidTargetCategory
    {
        AirDefense = 0,
        Turret = 1,
        Pawn = 2,
        Building = 3
    }

    private sealed class RaidTargetCandidate
    {
        public Thing thing;
        public IntVec3 cell;
        public RaidTargetCategory category;
        public bool isMobile;
        public int enemyClusterCount;
        public int friendlyNearCount;
        public bool thickRoof;
        public float score;
    }

    private static bool HasAnyAllowedRaidWeapon(Aircraft p)
    {
        return p.Ammo(AttackKind.GroundMissile) > 0
            || p.Ammo(AttackKind.ClusterBomb) > 0
            || p.Ammo(AttackKind.Bomb) > 0
            || p.Ammo(AttackKind.IncendiaryBomb) > 0
            || p.Ammo(AttackKind.Rocket) > 0
            || p.Ammo(AttackKind.Cannon) > 0;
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
            p.raidGroundLostPendingExit = false;
            return;
        }

        if (p.raidHadGroundForce)
        {
            bool immediateExit = (p.raidPoints > 0f && p.raidPoints < 3500f) || p.attackPhase == AttackPhase.None;
            if (immediateExit)
                p.BeginRaidExit();
            else
                p.raidGroundLostPendingExit = true;
        }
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

    private static bool IsAirDefenseBuilding(Building b)
    {
        if (b is not ThingWithComps twc) return false;
        return twc.GetComp<CompRukayaSAMLauncher>() != null || twc.GetComp<CompRukayaSkyInterceptor>() != null;
    }

    private static List<RaidTargetCandidate> CollectRaidCandidates(Aircraft p, out bool anyHostileOnMap)
    {
        Map map = p.Map;
        Faction raidFaction = p.Faction;
        anyHostileOnMap = false;

        List<IntVec3> hostilePositions = new();
        List<IntVec3> friendlyPositions = new();
        List<RaidTargetCandidate> candidates = new();

        IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
        for (int i = 0; i < pawns.Count; i++)
        {
            Pawn pawn = pawns[i];
            if (pawn == null || pawn.Dead || pawn.Downed || pawn.Position.Fogged(map)) continue;
            if (pawn.Faction == raidFaction)
            {
                friendlyPositions.Add(pawn.Position);
                continue;
            }
            if (pawn.Faction == null || !pawn.Faction.HostileTo(raidFaction)) continue;

            anyHostileOnMap = true;
            hostilePositions.Add(pawn.Position);
            candidates.Add(new RaidTargetCandidate
            {
                thing = pawn,
                cell = pawn.Position,
                category = RaidTargetCategory.Pawn,
                isMobile = !pawn.Downed && pawn.pather?.MovingNow == true
            });
        }

        HashSet<Thing> seenBuildings = new();
        if (Faction.OfPlayer != null && Faction.OfPlayer.HostileTo(raidFaction))
        {
            foreach (Building b in map.listerBuildings.allBuildingsColonistCombatTargets.OfType<Building>())
            {
                if (!b.Spawned || b is Aircraft || b.Position.Fogged(map) || !seenBuildings.Add(b)) continue;
                anyHostileOnMap = true;
                bool airDef = IsAirDefenseBuilding(b);
                hostilePositions.Add(b.Position);
                candidates.Add(new RaidTargetCandidate
                {
                    thing = b,
                    cell = b.Position,
                    category = airDef ? RaidTargetCategory.AirDefense : (b is Building_Turret ? RaidTargetCategory.Turret : RaidTargetCategory.Building)
                });
            }
        }

        IReadOnlyList<Thing> allThings = map.listerThings.AllThings;
        for (int i = 0; i < allThings.Count; i++)
        {
            if (allThings[i] is not Building b || b is Aircraft || !b.Spawned) continue;
            if (b.Faction == null || !b.Faction.HostileTo(raidFaction) || b.Position.Fogged(map)) continue;
            anyHostileOnMap = true;
            if (!seenBuildings.Add(b)) continue;

            bool airDef = IsAirDefenseBuilding(b);
            bool turret = b is Building_Turret;
            if (airDef || turret)
                hostilePositions.Add(b.Position);

            candidates.Add(new RaidTargetCandidate
            {
                thing = b,
                cell = b.Position,
                category = airDef ? RaidTargetCategory.AirDefense : (turret ? RaidTargetCategory.Turret : RaidTargetCategory.Building)
            });
        }

        for (int i = 0; i < candidates.Count; i++)
        {
            RaidTargetCandidate c = candidates[i];
            int enemiesNear = 0;
            for (int h = 0; h < hostilePositions.Count; h++)
            {
                if (c.cell.InHorDistOf(hostilePositions[h], 5f))
                    enemiesNear++;
            }
            int friendliesNear = 0;
            for (int f = 0; f < friendlyPositions.Count; f++)
            {
                if (c.cell.InHorDistOf(friendlyPositions[f], 6f))
                    friendliesNear++;
            }

            c.enemyClusterCount = Math.Max(1, enemiesNear);
            c.friendlyNearCount = friendliesNear;
            c.thickRoof = c.cell.GetRoof(map)?.isThickRoof == true;

            float score = c.category switch
            {
                RaidTargetCategory.AirDefense => 45f,
                RaidTargetCategory.Turret => 32f,
                RaidTargetCategory.Pawn => 24f,
                _ => 10f
            };
            score += Mathf.Min(4, c.enemyClusterCount - 1) * 10f;
            if (c.thickRoof) score -= 40f;
            score -= c.friendlyNearCount * 16f;
            if (p.raidLastAttackCell.IsValid && c.cell.InHorDistOf(p.raidLastAttackCell, 8f))
                score -= 18f;
            if (!AV.SafeAir(c.cell, map, 26))
                score -= 12f;
            score += Rand.Range(-3f, 3f);
            c.score = score;
        }

        candidates.Sort((a, b) => b.score.CompareTo(a.score));
        return candidates;
    }

    private static List<AttackKind> BuildWeaponPriorityForCandidate(Aircraft p, RaidTargetCandidate c)
    {
        bool openCluster = c.enemyClusterCount >= 2 && c.friendlyNearCount == 0 && !c.thickRoof && AV.SafeAir(c.cell, p.Map, 34);
        AttackKind[] order = openCluster
            ? new[] { AttackKind.ClusterBomb, AttackKind.Bomb, AttackKind.IncendiaryBomb, AttackKind.Rocket, AttackKind.Cannon }
            : (c.friendlyNearCount == 0 && !c.thickRoof)
                ? new[] { AttackKind.Rocket, AttackKind.Cannon, AttackKind.ClusterBomb, AttackKind.Bomb, AttackKind.IncendiaryBomb }
                : new[] { AttackKind.Rocket, AttackKind.Cannon, AttackKind.Bomb, AttackKind.IncendiaryBomb, AttackKind.ClusterBomb };

        List<AttackKind> available = new(5);
        for (int i = 0; i < order.Length; i++)
        {
            if (p.Ammo(order[i]) > 0)
                available.Add(order[i]);
        }
        return available;
    }

    private static float EdgeClearance(Vector3 pos, Map map)
    {
        return Mathf.Min(pos.x, map.Size.x - 1 - pos.x, pos.z, map.Size.z - 1 - pos.z);
    }

    private static List<Vector3> BuildAttackDirections(Aircraft p, RaidTargetCandidate c, List<RaidTargetCandidate> allCandidates, int halfSpan)
    {
        Map map = p.Map;
        List<Vector3> rawDirs = new(10);

        // Estimate principal axis when multiple targets cluster within 8 cells.
        Vector3 sumAxis = Vector3.zero;
        int clusterCount = 0;
        for (int i = 0; i < allCandidates.Count; i++)
        {
            RaidTargetCandidate other = allCandidates[i];
            if (other == c || other.category == RaidTargetCategory.Building) continue;
            if (!c.cell.InHorDistOf(other.cell, 8f)) continue;
            Vector3 diff = AV.Flat(other.cell) - AV.Flat(c.cell);
            if (diff.sqrMagnitude < 0.25f) continue;
            if (sumAxis == Vector3.zero || Vector3.Dot(sumAxis, diff) >= 0f)
                sumAxis += diff;
            else
                sumAxis -= diff;
            clusterCount++;
        }

        if (clusterCount > 0 && sumAxis.sqrMagnitude > 0.25f)
        {
            Vector3 principal = sumAxis.normalized;
            rawDirs.Add(principal);
            rawDirs.Add(-principal);
        }

        Vector3[] eightWay =
        {
            new Vector3(1f, 0f, 0f),
            new Vector3(-1f, 0f, 0f),
            new Vector3(0f, 0f, 1f),
            new Vector3(0f, 0f, -1f),
            new Vector3(1f, 0f, 1f).normalized,
            new Vector3(-1f, 0f, -1f).normalized,
            new Vector3(1f, 0f, -1f).normalized,
            new Vector3(-1f, 0f, 1f).normalized
        };
        for (int i = 0; i < eightWay.Length; i++)
            rawDirs.Add(eightWay[i]);

        Vector3 center = AV.Flat(c.cell);
        List<(Vector3 dir, float rank)> ranked = new(rawDirs.Count);
        for (int i = 0; i < rawDirs.Count; i++)
        {
            Vector3 dir = rawDirs[i];
            Vector3 a = center - dir * halfSpan;
            Vector3 b = center + dir * halfSpan;
            Vector3 exit = b + dir * 18f;
            if (!AV.SafeAir(a.ToIntVec3(), map, 25) || !AV.SafeAir(b.ToIntVec3(), map, 25) || !AV.SafeAir(exit.ToIntVec3(), map, 25))
                continue;

            float dirYaw = dir.AngleFlat();
            float turnDiff = Mathf.Abs(Mathf.DeltaAngle(p.yaw, dirYaw));
            float exitMargin = EdgeClearance(exit, map);
            float rank = exitMargin * 1.4f + (180f - turnDiff) * 0.25f + (i < 2 && clusterCount > 0 ? 12f : 0f);
            ranked.Add((dir, rank));
        }

        ranked.Sort((x, y) => y.rank.CompareTo(x.rank));
        List<Vector3> result = new(ranked.Count);
        for (int i = 0; i < ranked.Count; i++)
            result.Add(ranked[i].dir);
        return result;
    }

    private static bool TryLaunchGroundMissileStrike(Aircraft p, List<RaidTargetCandidate> candidates)
    {
        if (p.Ammo(AttackKind.GroundMissile) <= 0) return false;

        Map map = p.Map;
        for (int i = 0; i < candidates.Count; i++)
        {
            RaidTargetCandidate c = candidates[i];
            // Ground missiles strictly target buildings (air-defense & turrets first), never pawns.
            if (c.category == RaidTargetCategory.Pawn || c.thing is not Building) continue;
            float dist = AV.Distance(p.realPos, AV.Flat(c.cell));
            if (dist < 14f || dist > 95f) continue;

            if (p.Heavy)
            {
                float desiredYaw = (AV.Flat(c.cell) - p.realPos).AngleFlat();
                float turnDiff = Mathf.Abs(Mathf.DeltaAngle(p.yaw, desiredYaw));
                Vector3 ahead = p.realPos + AV.Dir(p.yaw) * 18f;
                if (turnDiff > 105f && !AV.SafeAir(ahead.ToIntVec3(), map, 20))
                    continue;
            }

            if (p.OrderTargetAttack(AttackKind.GroundMissile, c.thing, c.cell, hover: false, silent: true))
            {
                p.raidLastAttackCell = c.cell;
                p.raidRepositionAttempts = 0;
                return true;
            }
        }
        return false;
    }

    private static bool TryVtolHoverOrReposition(Aircraft p, RaidTargetCandidate c, List<AttackKind> weapons)
    {
        if (p.Heavy || p.airPressure >= p.PressureLimit * 0.50f) return false;

        AttackKind hoverKind = AttackKind.None;
        for (int i = 0; i < weapons.Count; i++)
        {
            if (weapons[i] is AttackKind.Rocket or AttackKind.Cannon)
            {
                hoverKind = weapons[i];
                break;
            }
        }
        if (hoverKind == AttackKind.None) return false;

        float dist = AV.Distance(p.realPos, AV.Flat(c.cell));
        if (dist >= 10f && dist <= 38f)
        {
            if (p.OrderTargetAttack(hoverKind, c.thing, c.cell, hover: true, silent: true))
            {
                p.raidLastAttackCell = c.cell;
                p.raidRepositionAttempts = 0;
                return true;
            }
            return false;
        }

        if (p.raidRepositionAttempts < 1 && AV.SafeAir(p.realPos.ToIntVec3(), p.Map, 14))
        {
            Map map = p.Map;
            Vector3 targetPos = AV.Flat(c.cell);
            Vector3 inward = AV.Flat(map.Center) - targetPos;
            if (inward.sqrMagnitude < 1f) inward = AV.Flat(map.Center) - p.realPos;
            if (inward.sqrMagnitude < 1f) inward = new Vector3(1f, 0f, 0f);
            Vector3 repo = targetPos + inward.normalized * 22f;
            repo.x = Mathf.Clamp(repo.x, 24f, map.Size.x - 25f);
            repo.z = Mathf.Clamp(repo.z, 24f, map.Size.z - 25f);
            if (AV.SafeAir(repo.ToIntVec3(), map, 24))
            {
                p.raidRepositionAttempts++;
                p.raidNoTargetStartTick = 0;
                p.raidNextScanTick = 0;
                p.SetRoute(new[] { repo });
                return true;
            }
        }

        return false;
    }

    private static bool TryOrderReachableRaidPass(Aircraft p, List<RaidTargetCandidate> candidates, out bool redirectedRoute)
    {
        redirectedRoute = false;
        if (candidates.Count == 0) return false;

        if (TryLaunchGroundMissileStrike(p, candidates))
            return true;

        Map map = p.Map;
        int limit = Math.Min(10, candidates.Count);
        for (int i = 0; i < limit; i++)
        {
            RaidTargetCandidate c = candidates[i];
            List<AttackKind> weapons = BuildWeaponPriorityForCandidate(p, c);
            if (weapons.Count == 0) continue;

            // VTOLs with low air pressure prefer hover sniping on mobile pawns or edge targets.
            if (!p.Heavy && p.airPressure < p.PressureLimit * 0.50f && (c.isMobile || !AV.SafeAir(c.cell, map, 28)))
            {
                if (TryVtolHoverOrReposition(p, c, weapons))
                {
                    if (p.attackPhase == AttackPhase.None) redirectedRoute = true;
                    return true;
                }
            }

            if (AV.SafeAir(c.cell, map, 26))
            {
                int halfSpan = c.enemyClusterCount >= 2 ? Math.Min(11, Math.Max(7, 6 + c.enemyClusterCount)) : 5;
                List<Vector3> dirs = BuildAttackDirections(p, c, candidates, halfSpan);
                Vector3 centerVec = AV.Flat(c.cell);

                for (int w = 0; w < weapons.Count; w++)
                {
                    AttackKind kind = weapons[w];
                    for (int d = 0; d < dirs.Count; d++)
                    {
                        Vector3 dir = dirs[d];
                        IntVec3 start = (centerVec - dir * halfSpan).ToIntVec3();
                        IntVec3 end = (centerVec + dir * halfSpan).ToIntVec3();
                        if (p.OrderAttack(kind, start, end, silent: true))
                        {
                            p.raidLastAttackCell = c.cell;
                            p.raidRepositionAttempts = 0;
                            return true;
                        }
                    }
                }
            }

            // Fallback: if straight attack pass failed, let VTOL hover-engage if within weapon envelope.
            if (!p.Heavy && p.airPressure < p.PressureLimit * 0.50f)
            {
                if (TryVtolHoverOrReposition(p, c, weapons))
                {
                    if (p.attackPhase == AttackPhase.None) redirectedRoute = true;
                    return true;
                }
            }
        }

        return false;
    }

    public static void RaidPass(Aircraft p)
    {
        if (p.raidExiting || p.Map == null) return;
        if (p.raidGroundLostPendingExit) { p.BeginRaidExit(); return; }

        int maxPasses = p.raidMaxPasses > 0 ? p.raidMaxPasses : (p.Heavy ? 4 : 3);
        if (p.passes >= maxPasses || p.ageTicks >= p.raidDuration) { p.BeginRaidExit(); return; }

        if (!HasAnyAllowedRaidWeapon(p)) { p.BeginRaidExit(); return; }

        List<RaidTargetCandidate> candidates = CollectRaidCandidates(p, out bool anyHostileOnMap);
        if (TryOrderReachableRaidPass(p, candidates, out bool redirectedRoute))
        {
            p.raidNoTargetStartTick = 0;
            p.raidNextScanTick = 0;
            if (!redirectedRoute) p.passes++;
            return;
        }

        int now = Find.TickManager.TicksGame;
        if (anyHostileOnMap)
        {
            p.raidNoTargetStartTick = 0;
            p.raidNextScanTick = now + RaidTargetRescanIntervalTicks;
            CruiseWhileWaiting(p);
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
        CruiseWhileWaiting(p);
    }

    private static void CruiseWhileWaiting(Aircraft p)
    {
        if (p.Heavy)
        {
            if (!p.loitering) p.Loiter();
            return;
        }

        Map map = p.Map;
        if (map == null) return;
        float distFromCenter = AV.Distance(p.realPos, AV.Flat(map.Center));
        float threshold = Math.Min(map.Size.x, map.Size.z) * 0.35f;
        if (distFromCenter > threshold)
        {
            Vector3 inward = (AV.Flat(map.Center) - p.realPos).normalized;
            Vector3 patrol = AV.Flat(map.Center) - inward * Math.Max(12f, threshold * 0.45f);
            patrol.x = Mathf.Clamp(patrol.x, 24f, map.Size.x - 25f);
            patrol.z = Mathf.Clamp(patrol.z, 24f, map.Size.z - 25f);
            p.SetRoute(new[] { patrol });
        }
    }
}
