using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    // Delay the whole raid worker, so neither pods, letters nor lords are created early.
    // Storyteller accounting remains on the original execution; replay calls only its worker.
    public sealed class MapComponent_RukayaSAMRaids : MapComponent
    {
        public const int PostExitDelayTicks = 180;
        private List<PendingSAMRaid> pendingRaids = new List<PendingSAMRaid>();
        private List<PendingInMapStrike> pendingStrikes = new List<PendingInMapStrike>();
        private List<PendingFragBurst> pendingFragBursts = new List<PendingFragBurst>();
        [ThreadStatic] private static PendingSAMRaid replayingPending;

        private static ThingDef cachedStrikeMissileDef;
        private static DamageDef cachedFragDamageDef;
        private static SoundDef cachedBombSoundDef;

        public MapComponent_RukayaSAMRaids(Map map) : base(map) { }

        internal static bool IsReplaying(IncidentParms parms)
        {
            return replayingPending != null && ReferenceEquals(replayingPending.parms, parms);
        }

        internal static bool TryGetReplaying(IncidentParms parms, out PendingSAMRaid pending)
        {
            if (replayingPending != null && ReferenceEquals(replayingPending.parms, parms))
            {
                pending = replayingPending;
                return true;
            }
            pending = null;
            return false;
        }

        internal void Enqueue(IncidentWorker_Raid worker, IncidentParms parms, int maxRemainingFlightTicks,
            RukayaSAMMode interceptMode, int missileCount,
            List<RukayaSAMSalvoShot> salvoShots = null,
            bool airSupportCancelled = false, bool airSupportOnlyIntercept = false, float airSupportReservedPoints = 0f)
        {
            int arrivalTick = Find.TickManager.TicksGame + maxRemainingFlightTicks + PostExitDelayTicks;
            pendingRaids.Add(new PendingSAMRaid
            {
                incident = worker.def,
                parms = parms.ShallowCopy(),
                arrivalTick = arrivalTick,
                interceptMode = interceptMode,
                missileCount = missileCount,
                salvoShots = salvoShots,
                airSupportCancelled = airSupportCancelled,
                airSupportOnlyIntercept = airSupportOnlyIntercept,
                airSupportReservedPoints = airSupportReservedPoints
            });
            if (Prefs.DevMode)
                Log.Message($"[Rukaya SAM] Intercepted raid queued: mode={parms.raidArrivalMode.defName}, samMode={interceptMode}, missiles={missileCount}, airCancelled={airSupportCancelled}, airOnly={airSupportOnlyIntercept}, airPts={airSupportReservedPoints:F0}, arrivalTick={arrivalTick}, postExitDelay={PostExitDelayTicks}.");
        }

        internal void EnqueueInMapStrike(IntVec3 targetCell, Thing launcher, RukayaInMapStrikeKind strikeKind, int delayTicks)
        {
            int spawnTick = Find.TickManager.TicksGame + Mathf.Max(1, delayTicks);
            pendingStrikes.Add(new PendingInMapStrike
            {
                targetCell = targetCell,
                spawnTick = spawnTick,
                strikeKind = strikeKind,
                launcher = launcher
            });
        }

        internal void ScheduleFragCluster(IntVec3 originCell, Thing launcher, int count, float radius, int maxDelayTicks)
        {
            if (map == null || count <= 0)
                return;

            List<IntVec3> selected = new List<IntVec3>(count);
            foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
            {
                if (pawn == null || pawn.Destroyed || pawn.Dead)
                    continue;
                if (pawn.Position.InHorDistOf(originCell, radius) && pawn.Position.InBounds(map) && !selected.Contains(pawn.Position))
                    selected.Add(pawn.Position);
            }
            selected.Shuffle();
            if (selected.Count > count)
                selected.RemoveRange(count, selected.Count - count);

            if (selected.Count < count)
            {
                List<IntVec3> candidates = new List<IntVec3>();
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(originCell, radius, true))
                {
                    if (cell.InBounds(map) && !selected.Contains(cell))
                        candidates.Add(cell);
                }
                candidates.Shuffle();
                for (int i = 0; i < candidates.Count && selected.Count < count; i++)
                    selected.Add(candidates[i]);
            }

            int now = Find.TickManager.TicksGame;
            for (int i = 0; i < selected.Count; i++)
            {
                pendingFragBursts.Add(new PendingFragBurst
                {
                    originCell = originCell,
                    targetCell = selected[i],
                    detonateTick = now + Rand.RangeInclusive(4, Mathf.Max(4, maxDelayTicks)),
                    launcher = launcher
                });
            }
        }

        public override void MapComponentTick()
        {
            int now = Find.TickManager.TicksGame;

            for (int i = 0; i < pendingRaids.Count;)
            {
                PendingSAMRaid pending = pendingRaids[i];
                if (now < pending.arrivalTick)
                {
                    i++;
                    continue;
                }
                // Remove before execution: partial arrivals must never be replayed twice.
                pendingRaids.RemoveAt(i);
                if (!(pending.incident?.Worker is IncidentWorker_Raid worker) || pending.parms?.target != map)
                {
                    Log.Error("[Rukaya SAM] Delayed raid lost its worker or target map.");
                    continue;
                }
                PendingSAMRaid previous = replayingPending;
                replayingPending = pending;
                try
                {
                    bool arrived = (bool)AccessTools.Method(worker.GetType(), "TryExecuteWorker")
                        .Invoke(worker, new object[] { pending.parms });
                    if (!arrived)
                        Log.Warning("[Rukaya SAM] Delayed raid could not arrive.");
                }
                catch (Exception ex)
                {
                    Log.Error("[Rukaya SAM] Delayed raid execution failed.\n" + ex);
                }
                finally { replayingPending = previous; }
            }

            for (int i = 0; i < pendingStrikes.Count;)
            {
                PendingInMapStrike strike = pendingStrikes[i];
                if (now < strike.spawnTick)
                {
                    i++;
                    continue;
                }
                pendingStrikes.RemoveAt(i);
                SpawnStrikeMissile(strike);
            }

            for (int i = 0; i < pendingFragBursts.Count;)
            {
                PendingFragBurst burst = pendingFragBursts[i];
                if (now < burst.detonateTick)
                {
                    i++;
                    continue;
                }
                pendingFragBursts.RemoveAt(i);
                ExecuteFragBurst(burst);
            }
        }

        private void SpawnStrikeMissile(PendingInMapStrike strike)
        {
            if (map == null || !strike.targetCell.IsValid || !strike.targetCell.InBounds(map))
                return;
            ThingDef missileDef = cachedStrikeMissileDef
                ??= DefDatabase<ThingDef>.GetNamedSilentFail("Rukaya_InMapStrikeMissile");
            if (missileDef == null)
            {
                Log.Error("[Rukaya SAM] Missing ThingDef Rukaya_InMapStrikeMissile.");
                return;
            }
            Thing spawned = GenSpawn.Spawn(missileDef, strike.targetCell, map);
            if (!(spawned is Thing_RukayaStrikeMissile missile))
            {
                Log.Error("[Rukaya SAM] Rukaya_InMapStrikeMissile did not spawn as Thing_RukayaStrikeMissile.");
                spawned?.Destroy(DestroyMode.Vanish);
                return;
            }
            missile.Initialize(strike.targetCell, strike.launcher, strike.strikeKind, map);
        }

        private void ExecuteFragBurst(PendingFragBurst burst)
        {
            if (map == null || !burst.targetCell.IsValid || !burst.targetCell.InBounds(map))
                return;

            Vector3 start = burst.originCell.ToVector3Shifted();
            Vector3 end = burst.targetCell.ToVector3Shifted();
            for (int s = 1; s <= 3; s++)
            {
                float progress = s / 3f;
                Vector3 pt = Vector3.Lerp(start, end, progress);
                pt.y = AltitudeLayer.MetaOverlays.AltitudeFor() + GenMath.InverseParabola(progress) * 0.6f;
                if (pt.InBounds(map))
                    FleckMaker.ThrowMicroSparks(pt, map);
            }

            DamageDef fragDef = cachedFragDamageDef
                ??= DefDatabase<DamageDef>.GetNamedSilentFail("Rukaya_SAMFragBlast") ?? DamageDefOf.Bomb;
            SoundDef bombSound = cachedBombSoundDef
                ??= DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_Bomb");

            GenExplosion.DoExplosion(
                center: burst.targetCell,
                map: map,
                radius: 2.2f,
                damType: fragDef,
                instigator: burst.launcher,
                damAmount: 24,
                armorPenetration: 0.22f,
                explosionSound: bombSound,
                screenShakeFactor: 0.35f);
        }

        public override void MapComponentUpdate()
        {
            if (Find.CurrentMap != map || pendingStrikes.Count == 0)
                return;

            float pulse = 0.55f + 0.35f * Mathf.Sin(Time.realtimeSinceStartup * 6f);
            Color ringColor = new Color(1f, 0.28f, 0.16f, pulse);
            for (int i = 0; i < pendingStrikes.Count; i++)
            {
                PendingInMapStrike strike = pendingStrikes[i];
                if (!strike.targetCell.IsValid || !strike.targetCell.InBounds(map))
                    continue;
                float radius = strike.strikeKind == RukayaInMapStrikeKind.TacticalAntigrain ? 18f : 8.5f;
                GenDraw.DrawRadiusRing(strike.targetCell, radius, ringColor);
                GenDraw.DrawTargetHighlight(new LocalTargetInfo(strike.targetCell));
            }
        }

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref pendingRaids, "rukayaSAMRaids", LookMode.Deep);
            Scribe_Collections.Look(ref pendingStrikes, "rukayaSAMInMapStrikes", LookMode.Deep);
            Scribe_Collections.Look(ref pendingFragBursts, "rukayaSAMFragBursts", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (pendingRaids == null)
                    pendingRaids = new List<PendingSAMRaid>();
                if (pendingStrikes == null)
                    pendingStrikes = new List<PendingInMapStrike>();
                if (pendingFragBursts == null)
                    pendingFragBursts = new List<PendingFragBurst>();
            }
        }
    }

    public sealed class PendingInMapStrike : IExposable
    {
        public IntVec3 targetCell = IntVec3.Invalid;
        public int spawnTick;
        public RukayaInMapStrikeKind strikeKind;
        public Thing launcher;

        public void ExposeData()
        {
            Scribe_Values.Look(ref targetCell, "targetCell", IntVec3.Invalid);
            Scribe_Values.Look(ref spawnTick, "spawnTick");
            Scribe_Values.Look(ref strikeKind, "strikeKind", RukayaInMapStrikeKind.SAMCluster);
            Scribe_References.Look(ref launcher, "launcher");
        }
    }

    public sealed class PendingFragBurst : IExposable
    {
        public IntVec3 originCell = IntVec3.Invalid;
        public IntVec3 targetCell = IntVec3.Invalid;
        public int detonateTick;
        public Thing launcher;

        public void ExposeData()
        {
            Scribe_Values.Look(ref originCell, "originCell", IntVec3.Invalid);
            Scribe_Values.Look(ref targetCell, "targetCell", IntVec3.Invalid);
            Scribe_Values.Look(ref detonateTick, "detonateTick");
            Scribe_References.Look(ref launcher, "launcher");
        }
    }

    public sealed class PendingSAMRaid : IExposable
    {
        public IncidentDef incident;
        public IncidentParms parms;
        public int arrivalTick;
        public RukayaSAMMode interceptMode = RukayaSAMMode.AntiAir;
        public int missileCount = 1;
        public List<RukayaSAMSalvoShot> salvoShots;
        public bool airSupportCancelled;
        public bool airSupportOnlyIntercept;
        public float airSupportReservedPoints;

        public void ExposeData()
        {
            Scribe_Defs.Look(ref incident, "incident");
            Scribe_Deep.Look(ref parms, "parms");
            Scribe_Values.Look(ref arrivalTick, "arrivalTick");
            Scribe_Values.Look(ref interceptMode, "interceptMode", RukayaSAMMode.AntiAir);
            Scribe_Values.Look(ref missileCount, "missileCount", 1);
            Scribe_Collections.Look(ref salvoShots, "salvoShots", LookMode.Deep);
            Scribe_Values.Look(ref airSupportCancelled, "airSupportCancelled", false);
            Scribe_Values.Look(ref airSupportOnlyIntercept, "airSupportOnlyIntercept", false);
            Scribe_Values.Look(ref airSupportReservedPoints, "airSupportReservedPoints", 0f);
        }
    }

    // Intercept the enemy override, including its raid statistics and speed signal.
    // Deferring only the base worker would execute that wrapper twice.
    [HarmonyPatch(typeof(IncidentWorker_RaidEnemy), "TryExecuteWorker")]
    public static class Patch_IncidentWorker_Raid_TryExecuteWorker_RukayaSAMDelay
    {
        [HarmonyPrefix]
        public static bool Prefix(IncidentWorker_Raid __instance, IncidentParms parms, ref bool __result)
        {
            if (!(__instance is IncidentWorker_RaidEnemy) || !(parms?.target is Map map)
                || __instance.def == null || MapComponent_RukayaSAMRaids.IsReplaying(parms))
                return true;

            if (CompRukayaSAMLauncher.FindReady(map, RukayaSAMMode.AntiAir) == null
                && CompRukayaSAMLauncher.FindReady(map, RukayaSAMMode.AntiSurface) == null)
                return true;

            // These are vanilla's idempotent planning steps; use the original parms so
            // storyteller strategy hooks keep their current execution scope.
            AccessTools.Method(__instance.GetType(), "ResolveRaidPoints").Invoke(__instance, new object[] { parms });
            if (!(bool)AccessTools.Method(__instance.GetType(), "TryResolveRaidFaction")
                .Invoke(__instance, new object[] { parms }))
                return true;
            PawnGroupKindDef groupKind = parms.pawnGroupKind ?? PawnGroupKindDefOf.Combat;
            __instance.ResolveRaidStrategy(parms, groupKind);
            if (parms.raidArrivalMode == null && !__instance.TryResolveRaidArriveMode(parms))
                return true;
            if (parms.faction == null || !parms.faction.HostileTo(Faction.OfPlayer))
                return true;

            bool isAirSupport = RukayaAviation.AirSupportRaidRuntime.IsAirSupportStrategy(parms.raidStrategy);
            float estimatedPoints = IncidentWorker_Raid.AdjustedRaidPoints(
                parms.points, parms.raidArrivalMode, parms.raidStrategy,
                parms.faction, groupKind, map, parms.raidAgeRestriction);

            float reservedAirPoints = 0f;
            if (isAirSupport)
            {
                float minGround = RukayaAviation.AirSupportRaidPlanner.GetMinGroundPoints(parms.raidStrategy, parms.faction, groupKind);
                RukayaAviation.AirSupportPlan planned = RukayaAviation.AirSupportRaidPlanner.PlanForRaid(estimatedPoints, minGround);
                reservedAirPoints = planned.TotalPointsCost;
                if (reservedAirPoints <= 0f)
                    isAirSupport = false;
            }

            bool hasStandardMode = RukayaSAMSalvoUtility.TryGetInterceptMode(parms.raidArrivalMode, out RukayaSAMMode mode);
            List<CompRukayaSAMLauncher> selectedLaunchers = null;
            bool airSupportOnlyIntercept = false;

            // For surface raids accompanied by air support, ready AntiAir SAMs prioritize shooting down the air support wing.
            if (isAirSupport && (!hasStandardMode || mode != RukayaSAMMode.AntiAir))
            {
                List<CompRukayaSAMLauncher> antiAirLaunchers = CompRukayaSAMLauncher.FindAllReady(map, RukayaSAMMode.AntiAir);
                if (antiAirLaunchers.Count > 0)
                {
                    mode = RukayaSAMMode.AntiAir;
                    selectedLaunchers = new List<CompRukayaSAMLauncher> { antiAirLaunchers[0] };
                    airSupportOnlyIntercept = true;
                }
            }

            if (selectedLaunchers == null)
            {
                if (!hasStandardMode)
                    return true;
                List<CompRukayaSAMLauncher> readyLaunchers = CompRukayaSAMLauncher.FindAllReady(map, mode);
                if (readyLaunchers.Count == 0)
                    return true;
                RukayaSAMSalvoUtility.SimulateSalvo(estimatedPoints, mode, readyLaunchers, out selectedLaunchers);
                if (selectedLaunchers.Count == 0)
                    return true;
            }

            MapComponent_RukayaSAMRaids queue = map.GetComponent<MapComponent_RukayaSAMRaids>();
            if (queue == null)
                return true;

            int launchedCount = 0;
            bool usedSilo = false;
            int maxRemainingFlightTicks = 0;
            List<RukayaSAMSalvoShot> salvoShots = new List<RukayaSAMSalvoShot>(selectedLaunchers.Count);
            TargetInfo firstTarget = TargetInfo.Invalid;
            for (int i = 0; i < selectedLaunchers.Count; i++)
            {
                CompRukayaSAMLauncher launcher = selectedLaunchers[i];
                launcher.GetInterceptStats(mode, out float rate, out float cap);
                if (!launcher.TryLaunch(out int flightTicks))
                    continue;
                launchedCount++;
                if (launcher.Props.isSilo)
                    usedSilo = true;
                salvoShots.Add(new RukayaSAMSalvoShot(rate, cap));
                if (flightTicks > maxRemainingFlightTicks)
                    maxRemainingFlightTicks = flightTicks;
                if (!firstTarget.IsValid)
                    firstTarget = new TargetInfo(launcher.parent.Position, launcher.parent.Map);
            }

            if (launchedCount <= 0)
                return true;

            if (isAirSupport)
            {
                Messages.Message("RAV_AirSupportInterceptedBySAM_Msg".Translate(), firstTarget, MessageTypeDefOf.PositiveEvent);
                if (!airSupportOnlyIntercept)
                    RukayaSAMSalvoUtility.NotifyIntercept(mode, firstTarget, usedSilo);
            }
            else
            {
                RukayaSAMSalvoUtility.NotifyIntercept(mode, firstTarget, usedSilo);
            }

            queue.Enqueue(__instance, parms, maxRemainingFlightTicks, mode, launchedCount,
                salvoShots: salvoShots,
                airSupportCancelled: isAirSupport,
                airSupportOnlyIntercept: airSupportOnlyIntercept,
                airSupportReservedPoints: reservedAirPoints);
            __result = true;
            return false;
        }
    }
}
