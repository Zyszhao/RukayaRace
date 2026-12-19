using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RukayaRace.AirDefense
{
    // Intercept only storyteller mech-cluster incidents. Quest-owned sketches and boss summons
    // retain their original contents and activation conditions.
    [HarmonyPatch(typeof(IncidentWorker_MechCluster), "TryExecuteWorker")]
    public static class Patch_IncidentWorker_MechCluster_RukayaSAM
    {
        private static readonly MethodInfo SendLetter = AccessTools.Method(typeof(IncidentWorker),
            "SendStandardLetter", new[] { typeof(IncidentParms), typeof(LookTargets), typeof(NamedArgument[]) });

        [HarmonyPrefix]
        public static bool Prefix(IncidentWorker_MechCluster __instance, IncidentParms parms, ref bool __result)
        {
            if (!(parms?.target is Map map) || !ModsConfig.RoyaltyActive || Faction.OfMechanoids == null)
                return true;

            List<CompRukayaSAMLauncher> launchers = CompRukayaSAMLauncher.FindAllReady(map, RukayaSAMMode.AntiAir);
            if (launchers.Count == 0)
                return true;

            float reducedPoints = RukayaSAMSalvoUtility.SimulateSalvo(
                parms.points, RukayaSAMMode.AntiAir, launchers, out List<CompRukayaSAMLauncher> selectedLaunchers);
            if (selectedLaunchers.Count == 0)
                return true;

            MechClusterSketch sketch = MechClusterGenerator.GenerateClusterSketch(
                reducedPoints, map, startDormant: false);
            IntVec3 center = MechClusterUtility.FindClusterPosition(map, sketch, 100, 0.5f);
            if (!center.IsValid)
                return true;

            int launchedCount = 0;
            List<RukayaSAMSalvoShot> firedShots = new List<RukayaSAMSalvoShot>(selectedLaunchers.Count);
            TargetInfo firstTarget = TargetInfo.Invalid;
            for (int i = 0; i < selectedLaunchers.Count; i++)
            {
                CompRukayaSAMLauncher launcher = selectedLaunchers[i];
                launcher.GetInterceptStats(RukayaSAMMode.AntiAir, out float rate, out float cap);
                if (!launcher.TryLaunch(out int _))
                    continue;
                launchedCount++;
                firedShots.Add(new RukayaSAMSalvoShot(rate, cap));
                if (!firstTarget.IsValid)
                    firstTarget = new TargetInfo(launcher.parent.Position, launcher.parent.Map);
            }

            if (launchedCount <= 0)
                return true;

            if (launchedCount != selectedLaunchers.Count)
            {
                float actualPoints = RukayaSAMSalvoUtility.ApplySalvoReduction(parms.points, firedShots);
                sketch = MechClusterGenerator.GenerateClusterSketch(
                    actualPoints, map, startDormant: false);
            }

            RukayaSAMSalvoUtility.NotifyIntercept(RukayaSAMMode.AntiAir, firstTarget);

            var things = MechClusterUtility.SpawnCluster(center, map, sketch,
                dropInPods: true, canAssaultColony: true, questTag: parms.questTag);
            foreach (Thing thing in things)
            {
                // Awake turrets must also skip the vanilla multi-day power-up delay.
                CompInitiatable initiation = thing.TryGetComp<CompInitiatable>();
                if (initiation != null)
                    initiation.initiationDelayTicksOverride = 1;
            }
            var targets = things.Where(t => t.def != ThingDefOf.Wall && t.def != ThingDefOf.Barricade);
            SendLetter.Invoke(__instance, new object[] { parms, new LookTargets(targets), Array.Empty<NamedArgument>() });
            __result = true;
            return false;
        }
    }
}
