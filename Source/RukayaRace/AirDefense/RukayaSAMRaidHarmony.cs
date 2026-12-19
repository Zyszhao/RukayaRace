using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    public sealed class RukayaSAMSalvoShot : IExposable
    {
        public float reductionPercent;
        public float maxPoints;

        public RukayaSAMSalvoShot() { }

        public RukayaSAMSalvoShot(float reductionPercent, float maxPoints)
        {
            this.reductionPercent = reductionPercent;
            this.maxPoints = maxPoints;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref reductionPercent, "reductionPercent", 0f);
            Scribe_Values.Look(ref maxPoints, "maxPoints", 0f);
        }
    }

    internal static class RukayaSAMSalvoUtility
    {
        public const float AntiAirReductionPercent = 0.40f;
        public const float AntiAirMaxPointsPerMissile = 1600f;
        public const float AntiSurfaceReductionPercent = 0.12f;
        public const float AntiSurfaceMaxPointsPerMissile = 400f;
        public const float MinRemainingPointsFloor = 200f;

        public static bool TryGetInterceptMode(PawnsArrivalModeDef arrivalMode, out RukayaSAMMode mode)
        {
            if (IsDropArrival(arrivalMode))
            {
                mode = RukayaSAMMode.AntiAir;
                return true;
            }
            if (IsSurfaceArrival(arrivalMode))
            {
                mode = RukayaSAMMode.AntiSurface;
                return true;
            }
            mode = RukayaSAMMode.AntiAir;
            return false;
        }

        public static bool IsDropArrival(PawnsArrivalModeDef mode)
        {
            return mode == PawnsArrivalModeDefOf.CenterDrop
                || mode == PawnsArrivalModeDefOf.EdgeDrop
                || mode == PawnsArrivalModeDefOf.RandomDrop
                || mode == PawnsArrivalModeDefOf.SpecificDropDebug
                || mode?.defName == "EdgeDropGroups"
                || mode?.defName == "Rukaya_Airborne"
                || mode?.defName == "Rukaya_AirborneCenter";
        }

        public static bool IsSurfaceArrival(PawnsArrivalModeDef mode)
        {
            if (mode == null)
                return false;
            return mode == PawnsArrivalModeDefOf.EdgeWalkIn
                || mode == PawnsArrivalModeDefOf.EdgeWalkInGroups
                || mode == PawnsArrivalModeDefOf.EdgeWalkInDistributed
                || mode.defName == "EdgeWalkInDistributedGroups"
                || mode.defName == "EdgeWalkInHateChanters";
        }

        public static float SimulateSalvo(float initialPoints, RukayaSAMMode mode,
            List<CompRukayaSAMLauncher> readyLaunchers, out List<CompRukayaSAMLauncher> selectedLaunchers)
        {
            selectedLaunchers = new List<CompRukayaSAMLauncher>();
            if (readyLaunchers == null || readyLaunchers.Count == 0 || initialPoints <= MinRemainingPointsFloor)
                return initialPoints;

            // Fire highest-impact launchers first (e.g., Iskandar tactical silo before nerfed S-200 on ground raids).
            List<CompRukayaSAMLauncher> sorted = new List<CompRukayaSAMLauncher>(readyLaunchers);
            sorted.Sort((a, b) =>
            {
                a.GetInterceptStats(mode, out float aRate, out float aCap);
                b.GetInterceptStats(mode, out float bRate, out float bCap);
                int capCmp = bCap.CompareTo(aCap);
                if (capCmp != 0)
                    return capCmp;
                return bRate.CompareTo(aRate);
            });

            float remaining = initialPoints;
            for (int i = 0; i < sorted.Count; i++)
            {
                if (remaining <= MinRemainingPointsFloor)
                    break;
                CompRukayaSAMLauncher launcher = sorted[i];
                launcher.GetInterceptStats(mode, out float rate, out float cap);
                if (rate <= 0f || cap <= 0f)
                    continue;
                float reduction = Mathf.Min(remaining * rate, cap);
                float next = Mathf.Max(MinRemainingPointsFloor, remaining - reduction);
                if (next >= remaining - 0.01f)
                    break;
                remaining = next;
                selectedLaunchers.Add(launcher);
            }
            return remaining;
        }

        public static float SimulateSalvo(float initialPoints, RukayaSAMMode mode, int availableMissiles, out int missilesUsed)
        {
            missilesUsed = 0;
            if (availableMissiles <= 0 || initialPoints <= MinRemainingPointsFloor)
                return initialPoints;

            float rate = mode == RukayaSAMMode.AntiAir ? AntiAirReductionPercent : AntiSurfaceReductionPercent;
            float cap = mode == RukayaSAMMode.AntiAir ? AntiAirMaxPointsPerMissile : AntiSurfaceMaxPointsPerMissile;

            float remaining = initialPoints;
            for (int i = 0; i < availableMissiles; i++)
            {
                if (remaining <= MinRemainingPointsFloor)
                    break;
                float reduction = Mathf.Min(remaining * rate, cap);
                float next = Mathf.Max(MinRemainingPointsFloor, remaining - reduction);
                if (next >= remaining - 0.01f)
                    break;
                remaining = next;
                missilesUsed++;
            }
            return remaining;
        }

        public static float ApplySalvoReduction(float initialPoints, List<RukayaSAMSalvoShot> shots)
        {
            if (shots == null || shots.Count == 0 || initialPoints <= MinRemainingPointsFloor)
                return initialPoints;
            float remaining = initialPoints;
            for (int i = 0; i < shots.Count; i++)
            {
                if (remaining <= MinRemainingPointsFloor)
                    break;
                RukayaSAMSalvoShot shot = shots[i];
                if (shot == null || shot.reductionPercent <= 0f || shot.maxPoints <= 0f)
                    continue;
                float reduction = Mathf.Min(remaining * shot.reductionPercent, shot.maxPoints);
                float next = Mathf.Max(MinRemainingPointsFloor, remaining - reduction);
                if (next >= remaining - 0.01f)
                    break;
                remaining = next;
            }
            return remaining;
        }

        public static float ApplySalvoReduction(float initialPoints, RukayaSAMMode mode, int missileCount)
        {
            return SimulateSalvo(initialPoints, mode, missileCount, out _);
        }

        public static void NotifyIntercept(RukayaSAMMode mode, LookTargets lookTargets, bool usedSilo = false)
        {
            string key;
            if (mode == RukayaSAMMode.AntiAir)
                key = "Rukaya_SAMIntercept_AntiAir_Msg";
            else if (usedSilo)
                key = "Rukaya_IskandarIntercept_AntiSurface_Msg";
            else
                key = "Rukaya_SAMIntercept_AntiSurface_Msg";
            Messages.Message(key.Translate(), lookTargets, MessageTypeDefOf.PositiveEvent);
        }
    }

    [HarmonyPatch(typeof(IncidentWorker_Raid), nameof(IncidentWorker_Raid.TryGenerateRaidInfo))]
    public static class Patch_IncidentWorker_Raid_TryGenerateRaidInfo_RukayaSAM
    {
        [HarmonyPrefix]
        public static void Prefix(IncidentWorker_Raid __instance, IncidentParms parms, bool debugTest, out int __state)
        {
            __state = Patch_IncidentWorker_Raid_AdjustedRaidPoints_RukayaSAM.Begin(__instance, parms, debugTest);
        }

        [HarmonyPostfix]
        public static void Postfix(IncidentParms parms, bool __result, int __state)
        {
            Patch_IncidentWorker_Raid_AdjustedRaidPoints_RukayaSAM.Complete(parms, __result, __state);
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, IncidentParms parms, int __state)
        {
            if (__exception != null && __state > 0
                && Patch_IncidentWorker_Raid_AdjustedRaidPoints_RukayaSAM.HasActiveDepth(__state))
                Patch_IncidentWorker_Raid_AdjustedRaidPoints_RukayaSAM.Complete(parms, false, __state);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(IncidentWorker_Raid), nameof(IncidentWorker_Raid.AdjustedRaidPoints))]
    public static class Patch_IncidentWorker_Raid_AdjustedRaidPoints_RukayaSAM
    {
        [HarmonyPostfix]
        public static void Postfix(PawnsArrivalModeDef raidArrivalMode, RaidStrategyDef raidStrategy, Faction faction,
            PawnGroupKindDef groupKind, IIncidentTarget target, ref float __result)
        {
            if (activeRaids == null || activeRaids.Count == 0)
                return;
            RaidState state = activeRaids.Peek();
            if (state.Applied || state.Parms.target != target
                || faction == null || !faction.HostileTo(Faction.OfPlayer))
                return;

            if (state.Prepaid)
            {
                bool hasShots = state.PrepaidShots != null && state.PrepaidShots.Count > 0;
                if (!hasShots && state.PrepaidMissileCount <= 0)
                    return;
                state.OriginalAdjustedPoints = __result;
                state.Applied = true;
                activeRaids.Pop();
                activeRaids.Push(state);

                if (state.AirSupportCancelled)
                {
                    RukayaAviation.AirSupportRaidRuntime.MarkCancelledBySAM(state.Parms);
                    float minGround = RukayaAviation.AirSupportRaidPlanner.GetMinGroundPoints(raidStrategy, faction, groupKind);
                    float withoutAir = Mathf.Max(minGround, __result - state.AirSupportReservedPoints);
                    if (state.AirSupportOnlyIntercept)
                    {
                        __result = withoutAir;
                    }
                    else
                    {
                        float afterSalvo = hasShots
                            ? RukayaSAMSalvoUtility.ApplySalvoReduction(__result, state.PrepaidShots)
                            : RukayaSAMSalvoUtility.ApplySalvoReduction(__result, state.Mode, state.PrepaidMissileCount);
                        __result = Mathf.Min(afterSalvo, withoutAir);
                    }
                    return;
                }

                __result = hasShots
                    ? RukayaSAMSalvoUtility.ApplySalvoReduction(__result, state.PrepaidShots)
                    : RukayaSAMSalvoUtility.ApplySalvoReduction(__result, state.Mode, state.PrepaidMissileCount);
                return;
            }

            bool isAirSupport = RukayaAviation.AirSupportRaidRuntime.IsAirSupportStrategy(raidStrategy);
            float minGroundDirect = isAirSupport
                ? RukayaAviation.AirSupportRaidPlanner.GetMinGroundPoints(raidStrategy, faction, groupKind)
                : RukayaSAMSalvoUtility.MinRemainingPointsFloor;
            float reservedAirPoints = 0f;
            if (isAirSupport)
            {
                reservedAirPoints = RukayaAviation.AirSupportRaidPlanner.PlanForRaid(__result, minGroundDirect).TotalPointsCost;
                if (reservedAirPoints <= 0f)
                    isAirSupport = false;
            }

            bool hasStandardMode = RukayaSAMSalvoUtility.TryGetInterceptMode(raidArrivalMode, out RukayaSAMMode mode);
            List<CompRukayaSAMLauncher> selectedLaunchers = null;
            bool airSupportOnly = false;
            float reduced = __result;

            if (isAirSupport && (!hasStandardMode || mode != RukayaSAMMode.AntiAir))
            {
                List<CompRukayaSAMLauncher> antiAirLaunchers = CompRukayaSAMLauncher.FindAllReady(state.Map, RukayaSAMMode.AntiAir);
                if (antiAirLaunchers.Count > 0)
                {
                    mode = RukayaSAMMode.AntiAir;
                    selectedLaunchers = new List<CompRukayaSAMLauncher> { antiAirLaunchers[0] };
                    airSupportOnly = true;
                    reduced = Mathf.Max(minGroundDirect, __result - reservedAirPoints);
                }
            }

            if (selectedLaunchers == null)
            {
                if (!hasStandardMode)
                    return;
                List<CompRukayaSAMLauncher> readyLaunchers = CompRukayaSAMLauncher.FindAllReady(state.Map, mode);
                if (readyLaunchers.Count == 0)
                    return;
                reduced = RukayaSAMSalvoUtility.SimulateSalvo(__result, mode, readyLaunchers, out selectedLaunchers);
                if (selectedLaunchers.Count == 0)
                    return;
                if (isAirSupport)
                {
                    float withoutAir = Mathf.Max(minGroundDirect, __result - reservedAirPoints);
                    reduced = Mathf.Min(reduced, withoutAir);
                }
            }

            if (isAirSupport)
                RukayaAviation.AirSupportRaidRuntime.MarkCancelledBySAM(state.Parms);

            state.Mode = mode;
            state.Launchers = selectedLaunchers;
            state.OriginalAdjustedPoints = __result;
            state.AirSupportCancelled = isAirSupport;
            state.AirSupportOnlyIntercept = airSupportOnly;
            state.AirSupportReservedPoints = reservedAirPoints;
            state.Applied = true;
            activeRaids.Pop();
            activeRaids.Push(state);
            __result = reduced;
        }

        public static int Begin(IncidentWorker_Raid worker, IncidentParms parms, bool debugTest)
        {
            if (debugTest || !(worker is IncidentWorker_RaidEnemy) || !(parms?.target is Map map))
                return 0;

            if (MapComponent_RukayaSAMRaids.TryGetReplaying(parms, out PendingSAMRaid pending))
            {
                if (pending.airSupportCancelled)
                    RukayaAviation.AirSupportRaidRuntime.MarkCancelledBySAM(parms);
                if (activeRaids == null)
                    activeRaids = new Stack<RaidState>();
                activeRaids.Push(new RaidState
                {
                    Parms = parms,
                    Map = map,
                    Prepaid = true,
                    Mode = pending.interceptMode,
                    PrepaidMissileCount = pending.missileCount,
                    PrepaidShots = pending.salvoShots,
                    AirSupportCancelled = pending.airSupportCancelled,
                    AirSupportOnlyIntercept = pending.airSupportOnlyIntercept,
                    AirSupportReservedPoints = pending.airSupportReservedPoints
                });
                return activeRaids.Count;
            }

            if (CompRukayaSAMLauncher.FindReady(map, RukayaSAMMode.AntiAir) == null
                && CompRukayaSAMLauncher.FindReady(map, RukayaSAMMode.AntiSurface) == null)
                return 0;

            if (activeRaids == null)
                activeRaids = new Stack<RaidState>();
            activeRaids.Push(new RaidState { Parms = parms, Map = map, Prepaid = false });
            return activeRaids.Count;
        }

        public static bool HasActiveDepth(int depth)
        {
            return activeRaids != null && activeRaids.Count >= depth;
        }

        public static void Complete(IncidentParms parms, bool generated, int depth)
        {
            if (depth == 0)
                return;
            if (activeRaids == null || activeRaids.Count != depth || activeRaids.Peek().Parms != parms)
            {
                Log.Error("[Rukaya] SAM raid patch state did not match the completed raid.");
                return;
            }
            RaidState state = activeRaids.Pop();
            if (!state.Applied)
                return;
            if (!generated)
            {
                parms.points = state.OriginalAdjustedPoints;
                return;
            }
            if (state.Prepaid || state.Launchers == null || state.Launchers.Count == 0)
                return;

            int launched = 0;
            bool usedSilo = false;
            TargetInfo firstTarget = TargetInfo.Invalid;
            try
            {
                for (int i = 0; i < state.Launchers.Count; i++)
                {
                    CompRukayaSAMLauncher launcher = state.Launchers[i];
                    if (launcher.TryLaunch(out int _))
                    {
                        if (launcher.Props.isSilo)
                            usedSilo = true;
                        if (!firstTarget.IsValid)
                            firstTarget = new TargetInfo(launcher.parent.Position, launcher.parent.Map);
                        launched++;
                    }
                    else
                    {
                        Log.Error($"[Rukaya] SAM launcher became unavailable after reducing raid points on {launcher.parent.def.defName}.");
                    }
                }
                if (launched > 0)
                {
                    if (state.AirSupportCancelled)
                    {
                        Messages.Message("RAV_AirSupportInterceptedBySAM_Msg".Translate(), firstTarget, MessageTypeDefOf.PositiveEvent);
                        if (!state.AirSupportOnlyIntercept)
                            RukayaSAMSalvoUtility.NotifyIntercept(state.Mode, firstTarget, usedSilo);
                    }
                    else
                    {
                        RukayaSAMSalvoUtility.NotifyIntercept(state.Mode, firstTarget, usedSilo);
                    }
                }
            }
            catch
            {
                parms.points = state.OriginalAdjustedPoints;
                throw;
            }
        }

        internal static bool IsDropArrival(PawnsArrivalModeDef mode)
        {
            return RukayaSAMSalvoUtility.IsDropArrival(mode);
        }

        private struct RaidState
        {
            public IncidentParms Parms;
            public Map Map;
            public RukayaSAMMode Mode;
            public List<CompRukayaSAMLauncher> Launchers;
            public bool Applied;
            public bool Prepaid;
            public int PrepaidMissileCount;
            public List<RukayaSAMSalvoShot> PrepaidShots;
            public bool AirSupportCancelled;
            public bool AirSupportOnlyIntercept;
            public float AirSupportReservedPoints;
            public float OriginalAdjustedPoints;
        }

        [ThreadStatic]
        private static Stack<RaidState> activeRaids;
    }
}
