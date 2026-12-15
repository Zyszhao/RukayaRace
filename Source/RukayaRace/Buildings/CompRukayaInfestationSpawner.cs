using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Buildings
{
    public class CompProperties_RukayaInfestationSpawner : CompProperties
    {
        public int chargeTicks = 150000;
        public float idlePowerConsumption = 50f;
        public float range = 30f;
        public int smallHives = 1;
        public int mediumHives = 2;
        public int largeHives = 3;
        public int meatPerHiveNoInsectFaction = 120;

        public CompProperties_RukayaInfestationSpawner()
        {
            compClass = typeof(CompRukayaInfestationSpawner);
        }
    }

    public class CompRukayaInfestationSpawner : ThingComp
    {
        private int chargeTicks;
        private int tierIndex = 1;
        private CompPowerTrader powerComp;

        public CompProperties_RukayaInfestationSpawner Props =>
            (CompProperties_RukayaInfestationSpawner)props;

        public bool IsCharged => chargeTicks >= Props.chargeTicks;

        public float ChargeProgress =>
            Props.chargeTicks <= 0 ? 1f : Mathf.Clamp01((float)chargeTicks / Props.chargeTicks);

        public int CurrentHiveCount => tierIndex switch
        {
            0 => Mathf.Max(1, Props.smallHives),
            2 => Mathf.Max(1, Props.largeHives),
            _ => Mathf.Max(1, Props.mediumHives)
        };

        private string CurrentTierLabel => tierIndex switch
        {
            0 => "Rukaya_InfestationSpawnerTierSmall".Translate(),
            2 => "Rukaya_InfestationSpawnerTierLarge".Translate(),
            _ => "Rukaya_InfestationSpawnerTierMedium".Translate()
        };

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            powerComp = parent.GetComp<CompPowerTrader>();
            UpdatePowerDraw();
        }

        public override void CompTick()
        {
            base.CompTick();
            if (powerComp == null)
                powerComp = parent.GetComp<CompPowerTrader>();

            if (powerComp != null && powerComp.PowerOn && chargeTicks < Props.chargeTicks)
                chargeTicks = Mathf.Min(Props.chargeTicks, chargeTicks + 1);

            if (parent.IsHashIntervalTick(30))
                UpdatePowerDraw();
        }

        private void UpdatePowerDraw()
        {
            if (powerComp == null) return;
            float desired = IsCharged ? Props.idlePowerConsumption : powerComp.Props.PowerConsumption;
            powerComp.PowerOutput = -desired;
        }

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            if (parent.Spawned)
                GenDraw.DrawRadiusRing(parent.Position, Props.range);
        }

        public override string CompInspectStringExtra()
        {
            StringBuilder sb = new StringBuilder();
            if (IsCharged)
            {
                sb.AppendLine("Rukaya_InfestationSpawnerReady".Translate());
            }
            else
            {
                int remaining = Mathf.Max(0, Props.chargeTicks - chargeTicks);
                sb.AppendLine("Rukaya_InfestationSpawnerCharging".Translate(
                    ChargeProgress.ToStringPercent(),
                    remaining.ToStringTicksToPeriod()));
            }

            int hives = CurrentHiveCount;
            sb.Append("Rukaya_InfestationSpawnerScaleInspect".Translate(CurrentTierLabel, hives));
            if (Faction.OfInsects == null)
            {
                sb.AppendLine();
                sb.Append("Rukaya_InfestationSpawnerNoInsectFaction".Translate(
                    hives * Props.meatPerHiveNoInsectFaction));
            }
            return sb.ToString().TrimEnd();
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetGizmosExtra())
                yield return g;

            int hives = CurrentHiveCount;
            Command_Action cycleTier = new Command_Action
            {
                defaultLabel = "Rukaya_InfestationSpawnerScaleLabel".Translate(CurrentTierLabel, hives),
                defaultDesc = "Rukaya_InfestationSpawnerScaleDesc".Translate(
                    Props.smallHives, Props.mediumHives, Props.largeHives),
                icon = parent.def.uiIcon,
                action = () => tierIndex = (tierIndex + 1) % 3
            };
            yield return cycleTier;

            Command_Action trigger = new Command_Action
            {
                defaultLabel = "Rukaya_InfestationSpawnerTriggerLabel".Translate(),
                defaultDesc = Faction.OfInsects != null
                    ? "Rukaya_InfestationSpawnerTriggerDesc".Translate(hives, Props.range.ToString("F0"))
                    : "Rukaya_InfestationSpawnerTriggerMeatDesc".Translate(
                        hives * Props.meatPerHiveNoInsectFaction, Props.range.ToString("F0")),
                icon = TexCommand.Attack,
                action = BeginTargetSelection
            };

            if (!IsCharged)
                trigger.Disable("Rukaya_InfestationSpawnerNotCharged".Translate(ChargeProgress.ToStringPercent()));
            else if (powerComp != null && !powerComp.PowerOn)
                trigger.Disable("Rukaya_InfestationSpawnerNeedsPower".Translate());

            yield return trigger;

            if (DebugSettings.ShowDevGizmos && !IsCharged)
            {
                yield return new Command_Action
                {
                    defaultLabel = "DEV: Fill Charge",
                    action = () =>
                    {
                        chargeTicks = Props.chargeTicks;
                        UpdatePowerDraw();
                    }
                };
            }
        }

        private bool IsValidTargetCell(LocalTargetInfo target)
        {
            Map map = parent.Map;
            if (map == null || !target.IsValid) return false;
            IntVec3 cell = target.Cell;
            if (!cell.InBounds(map) || cell.Fogged(map)) return false;
            if (!cell.Standable(map) || cell.GetEdifice(map) != null) return false;
            TerrainDef terrain = cell.GetTerrain(map);
            if (terrain == null || terrain.IsWater) return false;
            return parent.Position.DistanceTo(cell) <= Props.range;
        }

        private void BeginTargetSelection()
        {
            if (!IsCharged || (powerComp != null && !powerComp.PowerOn) || !parent.Spawned)
                return;

            TargetingParameters targetingParams = new TargetingParameters
            {
                canTargetLocations = true,
                canTargetPawns = false,
                canTargetBuildings = false,
                canTargetItems = false
            };

            Find.Targeter.BeginTargeting(
                targetingParams,
                ExecuteAtTarget,
                target =>
                {
                    if (parent.Spawned)
                        GenDraw.DrawRadiusRing(parent.Position, Props.range);
                    if (target.IsValid && target.Cell.InBounds(parent.Map))
                        GenDraw.DrawTargetHighlight(target);
                },
                IsValidTargetCell);
        }

        private void ExecuteAtTarget(LocalTargetInfo target)
        {
            Map map = parent.Map;
            if (map == null || !IsCharged || (powerComp != null && !powerComp.PowerOn))
                return;

            if (!IsValidTargetCell(target))
            {
                Messages.Message("Rukaya_InfestationSpawnerInvalidCell".Translate(),
                    parent, MessageTypeDefOf.RejectInput, false);
                return;
            }

            IntVec3 cell = target.Cell;
            int hives = CurrentHiveCount;
            chargeTicks = 0;
            UpdatePowerDraw();

            if (Faction.OfInsects != null)
            {
                Thing spawned = InfestationUtility.SpawnTunnels(
                    hives,
                    map,
                    spawnAnywhereIfNoGoodCell: false,
                    ignoreRoofedRequirement: true,
                    questTag: null,
                    overrideLoc: cell,
                    insectsPoints: null);

                if (spawned != null)
                {
                    Find.LetterStack.ReceiveLetter(
                        "Rukaya_InfestationSpawnerLetterLabel".Translate(),
                        "Rukaya_InfestationSpawnerLetterText".Translate(hives),
                        LetterDefOf.ThreatBig,
                        spawned);
                }
            }
            else
            {
                int totalMeat = hives * Props.meatPerHiveNoInsectFaction;
                SpawnFallbackInsectMeat(map, cell, totalMeat);
                FleckMaker.ThrowDustPuffThick(cell.ToVector3Shifted(), map, 2.5f, new Color(0.8f, 0.78f, 0.7f));
                Messages.Message(
                    "Rukaya_InfestationSpawnerMeatSpawned".Translate(totalMeat),
                    new TargetInfo(cell, map),
                    MessageTypeDefOf.PositiveEvent,
                    true);
            }
        }

        private static void SpawnFallbackInsectMeat(Map map, IntVec3 cell, int totalCount)
        {
            ThingDef meatDef = DefDatabase<ThingDef>.GetNamedSilentFail("Meat_Megaspider")
                ?? DefDatabase<ThingDef>.GetNamedSilentFail("Megaspider")?.race?.meatDef;
            if (meatDef == null || totalCount <= 0)
            {
                Log.Warning("[Rukaya] Unable to resolve insect meat ThingDef for infestation lure fallback.");
                return;
            }

            int remaining = totalCount;
            while (remaining > 0)
            {
                int stack = Mathf.Min(remaining, meatDef.stackLimit);
                Thing meat = ThingMaker.MakeThing(meatDef);
                meat.stackCount = stack;
                GenPlace.TryPlaceThing(meat, cell, map, ThingPlaceMode.Near);
                remaining -= stack;
            }
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref chargeTicks, "chargeTicks", 0);
            Scribe_Values.Look(ref tierIndex, "tierIndex", 1);
        }
    }
}
