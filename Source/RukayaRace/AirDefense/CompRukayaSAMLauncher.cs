using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RukayaRace.AirDefense
{
    public enum RukayaSAMMode
    {
        AntiAir = 0,
        AntiSurface = 1,
        InMapStrike = 2,
        WorldStrike = 3
    }

    internal static class RukayaSAMModeIcons
    {
        private static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>();

        public static Texture2D Get(string path)
        {
            if (string.IsNullOrEmpty(path))
                return BaseContent.BadTex;
            if (!Cache.TryGetValue(path, out Texture2D tex) || tex == null)
            {
                tex = ContentFinder<Texture2D>.Get(path, reportFailure: false) ?? BaseContent.BadTex;
                Cache[path] = tex;
            }
            return tex;
        }
    }

    internal sealed class Command_RukayaSingleLaunch : Command_Action
    {
        public override bool GroupsWith(Gizmo other) => false;
    }

    public class CompRukayaSAMLauncher : ThingComp
    {
        private const int ModeGizmoGroupKey = 847291503;

        // Silo launch sequence timeline (ticks)
        private const int SiloHatchOpenTicks = 35;
        private const int SiloEmergeEndTick = 115;
        private const int SiloPlumeFadeEndTick = 135;
        private const int SiloSmokeEndTick = 158;
        private const int SiloHatchCloseStartTick = 165;
        private const int SiloSequenceEndTick = 200;

        // Silo emergence vertical coordinates relative to baseCenter.z (in tiles)
        // At progress=0: nosecone just tucked inside shaft (topZ ≈ ClipLocalZ + 0.25f)
        // At progress=1: nozzle cleanly above pit top (PitTopLocalZ + 0.35f)
        private const float SiloStartOffsetZ = -1.07f;
        private const float SiloEndOffsetZ = 2.31f;

        private CompRefuelable cachedRefuelable;
        private List<ThingDefCountClass> cachedRequiredIngredients;
        private RukayaSAMMode mode = RukayaSAMMode.AntiAir;
        private bool missileAssembled;
        private int deliveredComponents;
        private List<ThingDef> deliveredDefs = new List<ThingDef>();
        private List<int> deliveredCounts = new List<int>();
        private float assemblyWorkRemaining = -1f;

        private bool siloLaunchActive;
        private int siloLaunchTick;
        private bool pendingInMapStrike;
        private IntVec3 pendingInMapTargetCell = IntVec3.Invalid;
        private bool pendingWorldStrike;
        private PlanetTile pendingWorldOriginTile = PlanetTile.Invalid;
        private PlanetTile pendingWorldTargetTile = PlanetTile.Invalid;
        private int pendingWorldTravelTicks;
        private int pendingWorldTargetObjectId = -1;

        private CompRefuelable Refuelable => cachedRefuelable ??= parent.GetComp<CompRefuelable>();

        public CompProperties_RukayaSAMLauncher Props => (CompProperties_RukayaSAMLauncher)props;

        public RukayaSAMMode Mode
        {
            get => mode;
            set => mode = value;
        }

        public bool LaunchInProgress => siloLaunchActive;

        public ThingDef AssemblyIngredientDef => Props.assemblyIngredientDef ?? ThingDefOf.ComponentIndustrial;

        public IReadOnlyList<ThingDefCountClass> RequiredIngredients
        {
            get
            {
                if (cachedRequiredIngredients == null)
                {
                    cachedRequiredIngredients = new List<ThingDefCountClass>();
                    if (Props.assemblyIngredients != null && Props.assemblyIngredients.Count > 0)
                    {
                        for (int i = 0; i < Props.assemblyIngredients.Count; i++)
                        {
                            ThingDefCountClass entry = Props.assemblyIngredients[i];
                            if (entry?.thingDef != null && entry.count > 0)
                                cachedRequiredIngredients.Add(new ThingDefCountClass(entry.thingDef, entry.count));
                        }
                    }
                    else if (Props.assemblyIngredientCount > 0)
                    {
                        cachedRequiredIngredients.Add(new ThingDefCountClass(AssemblyIngredientDef, Props.assemblyIngredientCount));
                    }
                }
                return cachedRequiredIngredients;
            }
        }

        public bool MissileAssembled => missileAssembled;
        public int DeliveredComponents => GetDeliveredCount(AssemblyIngredientDef);
        public int NeededComponents => missileAssembled ? 0 : TotalNeededIngredientCount;

        public bool HasAllIngredientsDelivered
        {
            get
            {
                if (missileAssembled)
                    return true;
                IReadOnlyList<ThingDefCountClass> reqs = RequiredIngredients;
                for (int i = 0; i < reqs.Count; i++)
                {
                    if (GetNeededCount(reqs[i].thingDef) > 0)
                        return false;
                }
                return true;
            }
        }

        public int TotalNeededIngredientCount
        {
            get
            {
                if (missileAssembled)
                    return 0;
                int total = 0;
                IReadOnlyList<ThingDefCountClass> reqs = RequiredIngredients;
                for (int i = 0; i < reqs.Count; i++)
                    total += GetNeededCount(reqs[i].thingDef);
                return total;
            }
        }

        public bool NeedsAssemblyWork => !missileAssembled && !siloLaunchActive && HasAllIngredientsDelivered;
        public float AssemblyWorkRemaining => assemblyWorkRemaining < 0f ? Props.assemblyWorkTicks : assemblyWorkRemaining;
        public float AssemblyWorkProgress => Props.assemblyWorkTicks <= 0f
            ? 1f
            : Mathf.Clamp01(1f - AssemblyWorkRemaining / Props.assemblyWorkTicks);
        public bool AllowAutoReload => Refuelable?.allowAutoRefuel ?? true;
        public bool HasPropellant => Refuelable != null && Refuelable.Fuel > 0.01f;
        public bool HasEnoughFuel => Refuelable != null && Refuelable.Fuel >= Props.fuelPerMissile;
        public bool CanAcceptPropellant => missileAssembled && !siloLaunchActive && Refuelable != null && !Refuelable.IsFull;

        public bool SupportsMode(RukayaSAMMode candidate)
        {
            switch (candidate)
            {
                case RukayaSAMMode.AntiAir: return Props.supportsAntiAir;
                case RukayaSAMMode.AntiSurface: return Props.supportsAntiSurface;
                case RukayaSAMMode.InMapStrike: return Props.supportsInMapStrike;
                case RukayaSAMMode.WorldStrike: return Props.supportsWorldStrike;
                default: return false;
            }
        }

        public void GetInterceptStats(RukayaSAMMode interceptMode, out float reductionPercent, out float maxPoints)
        {
            if (interceptMode == RukayaSAMMode.AntiAir)
            {
                reductionPercent = Props.antiAirReductionPercent;
                maxPoints = Props.antiAirMaxPoints;
            }
            else if (interceptMode == RukayaSAMMode.AntiSurface)
            {
                reductionPercent = Props.antiSurfaceReductionPercent;
                maxPoints = Props.antiSurfaceMaxPoints;
            }
            else
            {
                reductionPercent = 0f;
                maxPoints = 0f;
            }
        }

        public int GetDeliveredCount(ThingDef def)
        {
            if (def == null || deliveredDefs == null || deliveredCounts == null)
                return 0;
            for (int i = 0; i < deliveredDefs.Count && i < deliveredCounts.Count; i++)
            {
                if (deliveredDefs[i] == def)
                    return deliveredCounts[i];
            }
            return 0;
        }

        public int GetNeededCount(ThingDef def)
        {
            if (missileAssembled || def == null)
                return 0;
            IReadOnlyList<ThingDefCountClass> reqs = RequiredIngredients;
            for (int i = 0; i < reqs.Count; i++)
            {
                if (reqs[i].thingDef == def)
                    return Mathf.Max(0, reqs[i].count - GetDeliveredCount(def));
            }
            return 0;
        }

        private void AddDelivered(ThingDef def, int count)
        {
            if (def == null || count <= 0)
                return;
            if (deliveredDefs == null)
                deliveredDefs = new List<ThingDef>();
            if (deliveredCounts == null)
                deliveredCounts = new List<int>();
            for (int i = 0; i < deliveredDefs.Count && i < deliveredCounts.Count; i++)
            {
                if (deliveredDefs[i] == def)
                {
                    deliveredCounts[i] += count;
                    return;
                }
            }
            deliveredDefs.Add(def);
            deliveredCounts.Add(count);
        }

        private void ClearDelivered()
        {
            deliveredComponents = 0;
            deliveredDefs?.Clear();
            deliveredCounts?.Clear();
        }

        private void SyncLegacyDeliveredLists()
        {
            if (deliveredDefs == null)
                deliveredDefs = new List<ThingDef>();
            if (deliveredCounts == null)
                deliveredCounts = new List<int>();
            while (deliveredCounts.Count < deliveredDefs.Count)
                deliveredCounts.Add(0);
            while (deliveredDefs.Count > deliveredCounts.Count)
                deliveredDefs.RemoveAt(deliveredDefs.Count - 1);
            if (deliveredComponents > 0 && deliveredDefs.Count == 0)
            {
                AddDelivered(AssemblyIngredientDef, deliveredComponents);
                deliveredComponents = 0;
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            cachedRefuelable = parent.GetComp<CompRefuelable>();
            SyncLegacyDeliveredLists();
            if (assemblyWorkRemaining < 0f)
                assemblyWorkRemaining = Props.assemblyWorkTicks;
            if (!respawningAfterLoad)
            {
                if (!SupportsMode(mode))
                    mode = Props.defaultMode;
                if (!missileAssembled && HasPropellant)
                    missileAssembled = true;
            }
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref mode, "rukayaSAMMode", Props.defaultMode);
            Scribe_Values.Look(ref missileAssembled, "rukayaSAMMissileAssembled", false);
            Scribe_Values.Look(ref deliveredComponents, "rukayaSAMDeliveredComponents", 0);
            Scribe_Collections.Look(ref deliveredDefs, "rukayaSAMDeliveredDefs", LookMode.Def);
            Scribe_Collections.Look(ref deliveredCounts, "rukayaSAMDeliveredCounts", LookMode.Value);
            Scribe_Values.Look(ref assemblyWorkRemaining, "rukayaSAMAssemblyWorkRemaining", -1f);
            Scribe_Values.Look(ref siloLaunchActive, "rukayaSiloLaunchActive", false);
            Scribe_Values.Look(ref siloLaunchTick, "rukayaSiloLaunchTick", 0);
            Scribe_Values.Look(ref pendingInMapStrike, "rukayaSiloPendingInMapStrike", false);
            Scribe_Values.Look(ref pendingInMapTargetCell, "rukayaSiloPendingInMapTarget", IntVec3.Invalid);
            Scribe_Values.Look(ref pendingWorldStrike, "rukayaSiloPendingWorldStrike", false);
            Scribe_Values.Look(ref pendingWorldOriginTile, "rukayaSiloPendingWorldOrigin", PlanetTile.Invalid);
            Scribe_Values.Look(ref pendingWorldTargetTile, "rukayaSiloPendingWorldTarget", PlanetTile.Invalid);
            Scribe_Values.Look(ref pendingWorldTravelTicks, "rukayaSiloPendingWorldTravelTicks", 0);
            Scribe_Values.Look(ref pendingWorldTargetObjectId, "rukayaSiloPendingWorldTargetObjId", -1);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                SyncLegacyDeliveredLists();
                if (!SupportsMode(mode))
                    mode = Props.defaultMode;
                if (assemblyWorkRemaining < 0f)
                    assemblyWorkRemaining = Props.assemblyWorkTicks;
                // Save-compatibility migration: existing armed or partially fueled launchers stay assembled.
                if (!missileAssembled && !siloLaunchActive && Refuelable != null && Refuelable.Fuel > 0.01f)
                    missileAssembled = true;
            }
        }

        public override void CompTick()
        {
            base.CompTick();
            if (!siloLaunchActive || !Props.isSilo || !parent.Spawned || parent.Map == null)
                return;

            siloLaunchTick++;
            Vector3 baseCenter = SiloBaseCenter();

            if (siloLaunchTick == 1)
            {
                SoundDef openSound = DefDatabase<SoundDef>.GetNamedSilentFail("Door_OpenPowered");
                openSound?.PlayOneShot(new TargetInfo(parent.Position, parent.Map));
            }
            else if (siloLaunchTick >= 10 && siloLaunchTick < SiloHatchOpenTicks && siloLaunchTick % 6 == 0)
            {
                RukayaIskandarVisualUtility.EmitPitSteam(parent.Map, baseCenter, parent.thingIDNumber, siloLaunchTick);
            }

            if (siloLaunchTick == SiloHatchOpenTicks)
            {
                Props.launchSound?.PlayOneShot(new TargetInfo(parent.Position, parent.Map));
                FleckMaker.ThrowLightningGlow(baseCenter + RukayaIskandarVisualUtility.PitCenterOffset, parent.Map, 2.8f);
            }

            if (siloLaunchTick >= SiloHatchOpenTicks && siloLaunchTick <= SiloEmergeEndTick)
            {
                if (siloLaunchTick % 2 == 0)
                {
                    float intensity = SiloVentIntensity();
                    RukayaIskandarVisualUtility.EmitFlameTrenchSmoke(parent.Map, baseCenter, intensity,
                        parent.thingIDNumber, siloLaunchTick, withFire: true);
                }
            }
            else if (siloLaunchTick > SiloEmergeEndTick && siloLaunchTick <= SiloSmokeEndTick && siloLaunchTick % 3 == 0)
            {
                float fade = 1f - Mathf.Clamp01((siloLaunchTick - SiloEmergeEndTick) / (float)(SiloSmokeEndTick - SiloEmergeEndTick));
                RukayaIskandarVisualUtility.EmitFlameTrenchSmoke(parent.Map, baseCenter, fade * 0.85f,
                    parent.thingIDNumber, siloLaunchTick, withFire: false);
            }

            if (siloLaunchTick == SiloEmergeEndTick)
            {
                SpawnEmergedSiloMissile(baseCenter);
            }

            if (siloLaunchTick == SiloHatchCloseStartTick)
            {
                SoundDef closeSound = DefDatabase<SoundDef>.GetNamedSilentFail("Door_ClosePowered");
                closeSound?.PlayOneShot(new TargetInfo(parent.Position, parent.Map));
            }

            if (siloLaunchTick >= SiloSequenceEndTick)
            {
                siloLaunchActive = false;
                siloLaunchTick = 0;
                pendingInMapStrike = false;
                pendingInMapTargetCell = IntVec3.Invalid;
                pendingWorldStrike = false;
                pendingWorldOriginTile = PlanetTile.Invalid;
                pendingWorldTargetTile = PlanetTile.Invalid;
                pendingWorldTravelTicks = 0;
                pendingWorldTargetObjectId = -1;
            }
        }

        private void SpawnEmergedSiloMissile(Vector3 baseCenter)
        {
            Thing spawned = GenSpawn.Spawn(Props.missileDef, parent.Position, parent.Map);
            if (!(spawned is Thing_RukayaSAMMissile missile))
            {
                Log.Error($"[Rukaya] {parent.def.defName}: {Props.missileDef?.defName} did not spawn as Thing_RukayaSAMMissile.");
                spawned?.Destroy(DestroyMode.Vanish);
                pendingInMapStrike = false;
                pendingInMapTargetCell = IntVec3.Invalid;
                pendingWorldStrike = false;
                pendingWorldOriginTile = PlanetTile.Invalid;
                pendingWorldTargetTile = PlanetTile.Invalid;
                pendingWorldTravelTicks = 0;
                pendingWorldTargetObjectId = -1;
                return;
            }

            Vector3 emergePos = SiloEmergeMissilePos(baseCenter, 1f);
            missile.Initialize(emergePos, Vector3.forward, 0f);
            if (missile is Thing_RukayaIskandarMissile iskandarMissile)
            {
                iskandarMissile.ConfigureSiloClip(baseCenter.z + RukayaIskandarVisualUtility.ClipLocalZ);
            }
            if (pendingWorldStrike && pendingWorldTargetTile.Valid)
            {
                missile.ConfigureWorldStrike(
                    pendingWorldOriginTile,
                    pendingWorldTargetTile,
                    pendingWorldTravelTicks,
                    parent,
                    Props.inMapStrikeKind,
                    Props.worldStrikeDamage,
                    Props.worldStrikeGoodwillPenalty,
                    Props.inMapPreviewRadius,
                    pendingWorldTargetObjectId);
            }
            else if (pendingInMapStrike && pendingInMapTargetCell.IsValid)
            {
                missile.ConfigureInMapStrike(pendingInMapTargetCell, parent, Props.inMapStrikeKind, Props.inMapDescentDelayTicks);
            }
            pendingInMapStrike = false;
            pendingInMapTargetCell = IntVec3.Invalid;
            pendingWorldStrike = false;
            pendingWorldOriginTile = PlanetTile.Invalid;
            pendingWorldTargetTile = PlanetTile.Invalid;
            pendingWorldTravelTicks = 0;
            pendingWorldTargetObjectId = -1;
        }

        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            base.PostDestroy(mode, previousMap);
            if (mode == DestroyMode.Vanish || previousMap == null)
                return;
            CompExplosive explosive = parent.GetComp<CompExplosive>();
            if (explosive != null && explosive.destroyedThroughDetonation)
                return;

            SyncLegacyDeliveredLists();
            for (int i = 0; i < deliveredDefs.Count && i < deliveredCounts.Count; i++)
            {
                ThingDef ingredientDef = deliveredDefs[i];
                int remaining = deliveredCounts[i];
                if (ingredientDef == null || remaining <= 0)
                    continue;
                while (remaining > 0)
                {
                    Thing dropped = ThingMaker.MakeThing(ingredientDef);
                    dropped.stackCount = Mathf.Min(remaining, ingredientDef.stackLimit);
                    remaining -= dropped.stackCount;
                    GenPlace.TryPlaceThing(dropped, parent.Position, previousMap, ThingPlaceMode.Near);
                }
            }
            ClearDelivered();
        }

        public int DepositComponentsFromCarried(Pawn pawn)
        {
            return DepositIngredientFromCarried(pawn);
        }

        public int DepositIngredientFromCarried(Pawn pawn)
        {
            Thing carried = pawn?.carryTracker?.CarriedThing;
            if (carried == null || carried.Destroyed || carried.stackCount <= 0)
                return 0;

            int need = GetNeededCount(carried.def);
            if (need <= 0)
            {
                pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);
                return 0;
            }

            int take = Mathf.Min(need, carried.stackCount);
            ThingDef takenDef = carried.def;
            Thing consumed = carried.SplitOff(take);
            consumed.Destroy(DestroyMode.Vanish);
            AddDelivered(takenDef, take);
            if (assemblyWorkRemaining < 0f)
                assemblyWorkRemaining = Props.assemblyWorkTicks;

            if (pawn.carryTracker.CarriedThing != null)
                pawn.carryTracker.TryDropCarriedThing(pawn.Position, ThingPlaceMode.Near, out _);

            return take;
        }

        public bool DoAssemblyWork(float workAmount)
        {
            if (missileAssembled)
                return true;
            if (assemblyWorkRemaining < 0f)
                assemblyWorkRemaining = Props.assemblyWorkTicks;
            assemblyWorkRemaining -= workAmount;
            if (assemblyWorkRemaining <= 0f)
            {
                CompleteMissileAssembly();
                return true;
            }
            return false;
        }

        public void CompleteMissileAssembly()
        {
            missileAssembled = true;
            ClearDelivered();
            assemblyWorkRemaining = Props.assemblyWorkTicks;
            if (parent.Spawned && parent.Map != null)
            {
                SoundDef sound = DefDatabase<SoundDef>.GetNamedSilentFail("Building_Complete");
                sound?.PlayOneShot(new TargetInfo(parent.Position, parent.Map));
            }
        }

        public bool Ready
        {
            get
            {
                if (!parent.Spawned || parent.Faction != Faction.OfPlayer || parent.Position.Roofed(parent.Map)
                    || Props.missileDef == null || !typeof(Thing_RukayaSAMMissile).IsAssignableFrom(Props.missileDef.thingClass))
                    return false;
                if (siloLaunchActive || !missileAssembled || !HasEnoughFuel)
                    return false;
                if (parent.GetComp<CompExplosive>()?.wickStarted == true)
                    return false;
                return true;
            }
        }

        public bool IsReadyFor(RukayaSAMMode requiredMode)
        {
            return mode == requiredMode && SupportsMode(requiredMode) && Ready;
        }

        public static CompRukayaSAMLauncher FindReady(Map map)
        {
            return FindReady(map, RukayaSAMMode.AntiAir);
        }

        public static CompRukayaSAMLauncher FindReady(Map map, RukayaSAMMode requiredMode)
        {
            if (map == null)
                return null;
            List<ThingDef> defs = RukayaAirDefenseDefCache.SAMLauncherDefs;
            for (int d = 0; d < defs.Count; d++)
            {
                List<Thing> things = map.listerThings.ThingsOfDef(defs[d]);
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] is ThingWithComps building)
                    {
                        CompRukayaSAMLauncher launcher = building.GetComp<CompRukayaSAMLauncher>();
                        if (launcher?.IsReadyFor(requiredMode) == true)
                            return launcher;
                    }
                }
            }
            return null;
        }

        public static List<CompRukayaSAMLauncher> FindAllReady(Map map, RukayaSAMMode requiredMode)
        {
            List<CompRukayaSAMLauncher> results = new List<CompRukayaSAMLauncher>();
            if (map == null)
                return results;
            List<ThingDef> defs = RukayaAirDefenseDefCache.SAMLauncherDefs;
            for (int d = 0; d < defs.Count; d++)
            {
                List<Thing> things = map.listerThings.ThingsOfDef(defs[d]);
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] is ThingWithComps building)
                    {
                        CompRukayaSAMLauncher launcher = building.GetComp<CompRukayaSAMLauncher>();
                        if (launcher?.IsReadyFor(requiredMode) == true)
                            results.Add(launcher);
                    }
                }
            }
            return results;
        }

        private RukayaSAMMode NextMode()
        {
            int start = (int)mode;
            for (int step = 1; step <= 4; step++)
            {
                RukayaSAMMode candidate = (RukayaSAMMode)((start + step) % 4);
                if (SupportsMode(candidate))
                    return candidate;
            }
            return mode;
        }

        private int ModeGroupKey()
        {
            int mask = (Props.supportsAntiAir ? 1 : 0)
                | (Props.supportsAntiSurface ? 2 : 0)
                | (Props.supportsInMapStrike ? 4 : 0)
                | (Props.supportsWorldStrike ? 8 : 0);
            return ModeGizmoGroupKey + mask;
        }

        private Texture2D ModeIcon(RukayaSAMMode targetMode)
        {
            switch (targetMode)
            {
                case RukayaSAMMode.AntiAir: return RukayaSAMModeIcons.Get(Props.antiAirIconPath);
                case RukayaSAMMode.AntiSurface: return RukayaSAMModeIcons.Get(Props.antiSurfaceIconPath);
                case RukayaSAMMode.InMapStrike: return RukayaSAMModeIcons.Get(Props.inMapStrikeIconPath);
                case RukayaSAMMode.WorldStrike: return RukayaSAMModeIcons.Get(Props.worldStrikeIconPath);
                default: return BaseContent.BadTex;
            }
        }

        private string ModeLabel(RukayaSAMMode targetMode)
        {
            switch (targetMode)
            {
                case RukayaSAMMode.AntiAir: return "Rukaya_SAMMode_AntiAir_Label".Translate();
                case RukayaSAMMode.AntiSurface: return "Rukaya_SAMMode_AntiSurface_Label".Translate();
                case RukayaSAMMode.InMapStrike: return "Rukaya_SAMMode_InMapStrike_Label".Translate();
                case RukayaSAMMode.WorldStrike: return "Rukaya_SAMMode_WorldStrike_Label".Translate();
                default: return targetMode.ToString();
            }
        }

        private string ModeShortLabel(RukayaSAMMode targetMode)
        {
            switch (targetMode)
            {
                case RukayaSAMMode.AntiAir: return "Rukaya_SAMMode_AntiAir_Short".Translate();
                case RukayaSAMMode.AntiSurface: return "Rukaya_SAMMode_AntiSurface_Short".Translate();
                case RukayaSAMMode.InMapStrike: return "Rukaya_SAMMode_InMapStrike_Short".Translate();
                case RukayaSAMMode.WorldStrike: return "Rukaya_SAMMode_WorldStrike_Short".Translate();
                default: return targetMode.ToString();
            }
        }

        private string ModeDesc(RukayaSAMMode targetMode)
        {
            switch (targetMode)
            {
                case RukayaSAMMode.AntiAir:
                    return "Rukaya_SAMMode_AntiAir_Desc".Translate(
                        Mathf.RoundToInt(Props.antiAirReductionPercent * 100f),
                        Mathf.RoundToInt(Props.antiAirMaxPoints));
                case RukayaSAMMode.AntiSurface:
                    return "Rukaya_SAMMode_AntiSurface_Desc".Translate(
                        Mathf.RoundToInt(Props.antiSurfaceReductionPercent * 100f),
                        Mathf.RoundToInt(Props.antiSurfaceMaxPoints));
                case RukayaSAMMode.InMapStrike:
                    return (Props.inMapStrikeKind == RukayaInMapStrikeKind.TacticalAntigrain
                        ? "Rukaya_SAMMode_InMapStrike_Iskandar_Desc"
                        : "Rukaya_SAMMode_InMapStrike_SAM_Desc").Translate();
                case RukayaSAMMode.WorldStrike:
                    return (Props.inMapStrikeKind == RukayaInMapStrikeKind.TacticalAntigrain
                        ? "Rukaya_SAMMode_WorldStrike_Iskandar_Desc"
                        : "Rukaya_SAMMode_WorldStrike_SAM_Desc").Translate(Props.worldStrikeRange);
                default:
                    return string.Empty;
            }
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo gizmo in base.CompGetGizmosExtra())
                yield return gizmo;

            if (parent.Faction != Faction.OfPlayer)
                yield break;

            yield return new Command_Action
            {
                defaultLabel = ModeLabel(mode),
                defaultDesc = ModeDesc(mode),
                icon = ModeIcon(mode),
                groupKey = ModeGroupKey(),
                action = () =>
                {
                    mode = NextMode();
                }
            };

            if (mode == RukayaSAMMode.InMapStrike && SupportsMode(RukayaSAMMode.InMapStrike))
            {
                Command_RukayaSingleLaunch launchCmd = new Command_RukayaSingleLaunch
                {
                    defaultLabel = "Rukaya_SAMStrike_Launch_Label".Translate(),
                    defaultDesc = (Props.inMapStrikeKind == RukayaInMapStrikeKind.TacticalAntigrain
                        ? "Rukaya_SAMStrike_Launch_Desc_Iskandar"
                        : "Rukaya_SAMStrike_Launch_Desc_SAM").Translate(),
                    icon = ModeIcon(RukayaSAMMode.InMapStrike),
                    action = BeginInMapTargeting
                };
                if (siloLaunchActive)
                    launchCmd.Disable("Rukaya_SAMStrike_Disabled_Launching".Translate());
                else if (parent.Spawned && parent.Position.Roofed(parent.Map))
                    launchCmd.Disable("Rukaya_SAMStrike_Disabled_Roofed".Translate());
                else if (!Ready)
                    launchCmd.Disable("Rukaya_SAMStrike_Disabled_NotReady".Translate());
                yield return launchCmd;
            }

            if (mode == RukayaSAMMode.WorldStrike && SupportsMode(RukayaSAMMode.WorldStrike))
            {
                Command_RukayaSingleLaunch worldCmd = new Command_RukayaSingleLaunch
                {
                    defaultLabel = "Rukaya_WorldStrike_Launch_Label".Translate(),
                    defaultDesc = (Props.inMapStrikeKind == RukayaInMapStrikeKind.TacticalAntigrain
                        ? "Rukaya_WorldStrike_Launch_Desc_Iskandar"
                        : "Rukaya_WorldStrike_Launch_Desc_SAM").Translate(Props.worldStrikeRange),
                    icon = ModeIcon(RukayaSAMMode.WorldStrike),
                    action = BeginWorldTargeting
                };
                if (siloLaunchActive)
                    worldCmd.Disable("Rukaya_SAMStrike_Disabled_Launching".Translate());
                else if (parent.Spawned && parent.Position.Roofed(parent.Map))
                    worldCmd.Disable("Rukaya_SAMStrike_Disabled_Roofed".Translate());
                else if (!Ready)
                    worldCmd.Disable("Rukaya_SAMStrike_Disabled_NotReady".Translate());
                else if (parent.Map == null || !parent.Map.Tile.Valid)
                    worldCmd.Disable("Rukaya_WorldStrike_Disabled_NoWorldTile".Translate());
                else if (!Props.worldStrikeCanTargetSpace && parent.Map.Tile.LayerDef.isSpace)
                    worldCmd.Disable("Rukaya_WorldStrike_Fail_CannotTargetSpace".Translate());
                yield return worldCmd;
            }

            if (DebugSettings.ShowDevGizmos)
            {
                yield return new Command_Action
                {
                    defaultLabel = missileAssembled ? "DEV: Clear Missile" : "DEV: Assemble Missile",
                    action = () =>
                    {
                        siloLaunchActive = false;
                        siloLaunchTick = 0;
                        pendingInMapStrike = false;
                        pendingInMapTargetCell = IntVec3.Invalid;
                        pendingWorldStrike = false;
                        pendingWorldOriginTile = PlanetTile.Invalid;
                        pendingWorldTargetTile = PlanetTile.Invalid;
                        pendingWorldTravelTicks = 0;
                        pendingWorldTargetObjectId = -1;
                        if (missileAssembled)
                        {
                            missileAssembled = false;
                            ClearDelivered();
                            assemblyWorkRemaining = Props.assemblyWorkTicks;
                            if (Refuelable != null && Refuelable.Fuel > 0f)
                                Refuelable.ConsumeFuel(Refuelable.Fuel);
                            if (parent.GetComp<CompExplosive>() is CompExplosive exp && exp.wickStarted)
                                exp.StopWick();
                        }
                        else
                        {
                            CompleteMissileAssembly();
                        }
                    }
                };
            }
        }

        private void BeginInMapTargeting()
        {
            if (!Ready || parent.Map == null)
                return;

            TargetingParameters targetParams = new TargetingParameters
            {
                canTargetLocations = true,
                canTargetPawns = true,
                canTargetBuildings = true,
                canTargetSelf = false,
                validator = t => IsValidStrikeTarget(t.Cell)
            };

            Texture2D icon = ModeIcon(RukayaSAMMode.InMapStrike);
            Find.Targeter.BeginTargeting(
                targetParams,
                target =>
                {
                    if (target.IsValid && IsValidStrikeTarget(target))
                        TryLaunchInMapStrike(target.Cell);
                },
                target =>
                {
                    if (target.IsValid && IsValidStrikeTarget(target))
                    {
                        GenDraw.DrawTargetHighlight(target);
                        GenDraw.DrawRadiusRing(target.Cell, Props.inMapPreviewRadius, Color.red);
                    }
                },
                IsValidStrikeTarget,
                mouseAttachment: icon);
        }

        private bool IsValidStrikeTarget(LocalTargetInfo target)
        {
            return target.IsValid && IsValidStrikeTarget(target.Cell);
        }

        private bool IsValidStrikeTarget(IntVec3 cell)
        {
            if (!parent.Spawned || parent.Map == null || !cell.IsValid)
                return false;
            return cell.InBounds(parent.Map) && !cell.Fogged(parent.Map) && !parent.OccupiedRect().Contains(cell);
        }

        private void BeginWorldTargeting()
        {
            if (!Ready || parent.Map == null || !parent.Map.Tile.Valid)
                return;

            PlanetTile originTile = parent.Map.Tile;
            CameraJumper.TryJump(CameraJumper.GetWorldTarget(parent));
            Find.WorldSelector.ClearSelection();

            PlanetLayer cachedLayer = null;
            PlanetTile cachedRingCenter = PlanetTile.Invalid;
            Texture2D icon = ModeIcon(RukayaSAMMode.WorldStrike);

            Find.WorldTargeter.BeginTargeting(
                target =>
                {
                    if (!Ready || !parent.Spawned || parent.Map == null)
                        return true;

                    WorldStrikeValidationResult validation = RukayaWorldStrikeUtility.ValidateTarget(
                        originTile, target, Props.worldStrikeRange, Props.worldStrikeCanTargetSpace);

                    if (!validation.valid)
                    {
                        Messages.Message(validation.failReason, MessageTypeDefOf.RejectInput, historical: false);
                        return false;
                    }

                    if (RukayaWorldStrikeUtility.NeedsNonHostileConfirmation(validation, out Faction targetFaction, out string targetLabel))
                    {
                        string confirmText = "Rukaya_WorldStrike_ConfirmNonHostile".Translate(
                            targetLabel,
                            targetFaction.Name,
                            Props.worldStrikeGoodwillPenalty.ToStringWithSign());

                        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                            confirmText,
                            () =>
                            {
                                if (Ready && parent.Spawned && parent.Map != null)
                                {
                                    TryLaunchWorldStrike(originTile, target.Tile, validation);
                                    CameraJumper.TryHideWorld();
                                }
                            },
                            destructive: true));
                        return true;
                    }

                    TryLaunchWorldStrike(originTile, target.Tile, validation);
                    return true;
                },
                canTargetTiles: true,
                mouseAttachment: icon,
                closeWorldTabWhenFinished: true,
                onUpdate: () =>
                {
                    PlanetLayer selectedLayer = Find.WorldSelector.SelectedLayer;
                    if (!RukayaWorldStrikeUtility.CanTargetLayer(originTile, selectedLayer, Props.worldStrikeCanTargetSpace))
                        return;

                    if (cachedLayer != selectedLayer)
                    {
                        cachedLayer = selectedLayer;
                        cachedRingCenter = selectedLayer == originTile.Layer
                            ? originTile
                            : selectedLayer.GetClosestTile_NewTemp(originTile);
                    }

                    if (cachedRingCenter.Valid)
                        GenDraw.DrawWorldRadiusRing(cachedRingCenter, Props.worldStrikeRange);
                },
                extraLabelGetter: target =>
                {
                    if (!target.IsValid || !target.Tile.Valid)
                        return "Rukaya_WorldStrike_SelectHint".Translate(Props.worldStrikeRange);

                    WorldStrikeValidationResult validation = RukayaWorldStrikeUtility.ValidateTarget(
                        originTile, target, Props.worldStrikeRange, Props.worldStrikeCanTargetSpace);

                    if (!validation.valid)
                    {
                        GUI.color = ColorLibrary.RedReadable;
                        return validation.failReason;
                    }

                    int travelTicks = RukayaWorldStrikeUtility.EstimateTravelTicks(validation.distance, Props.worldStrikeTicksPerTile);
                    string eta = travelTicks.ToStringTicksToPeriod();

                    if (validation.generatedMap != null)
                    {
                        string mapName = validation.generatedMap.Parent?.LabelCap ?? "Rukaya_WorldStrike_UnknownMap".Translate().Resolve();
                        return "Rukaya_WorldStrike_TargetLabel_GeneratedMap".Translate(
                            mapName, validation.distance, Props.worldStrikeRange, eta);
                    }

                    string objName = validation.targetObject?.LabelCap ?? string.Empty;
                    WorldComponent_RukayaWorldStrikes tracker = WorldComponent_RukayaWorldStrikes.Instance;
                    float maxHp = WorldComponent_RukayaWorldStrikes.GetMaxIntegrity(validation.targetObject);
                    float curHp = tracker != null && tracker.TryGetRecord(validation.targetObject, out WorldObjectBombardmentRecord rec)
                        ? rec.currentIntegrity
                        : maxHp;

                    return "Rukaya_WorldStrike_TargetLabel_WorldObject".Translate(
                        objName,
                        validation.distance,
                        Props.worldStrikeRange,
                        eta,
                        Mathf.CeilToInt(curHp),
                        Mathf.CeilToInt(maxHp));
                },
                originForClosest: originTile,
                showCancelButton: true);
        }

        public bool TryLaunchWorldStrike(PlanetTile originTile, PlanetTile destTile, WorldStrikeValidationResult validation)
        {
            if (!Ready || !SupportsMode(RukayaSAMMode.WorldStrike) || !originTile.Valid || !destTile.Valid)
                return false;

            int travelTicks = RukayaWorldStrikeUtility.EstimateTravelTicks(validation.distance, Props.worldStrikeTicksPerTile);
            int targetObjId = validation.targetObject?.ID ?? -1;

            bool launched = Props.isSilo
                ? StartSiloWorldLaunch(originTile, destTile, travelTicks, targetObjId)
                : LaunchRailWorldMissile(originTile, destTile, travelTicks, targetObjId);

            if (launched)
            {
                string targetName = validation.targetObject?.LabelCap
                    ?? validation.generatedMap?.Parent?.LabelCap
                    ?? "Rukaya_WorldStrike_UnknownMap".Translate().Resolve();
                Messages.Message(
                    "Rukaya_WorldStrike_Launched_Msg".Translate(targetName, travelTicks.ToStringTicksToPeriod()),
                    parent,
                    MessageTypeDefOf.NeutralEvent,
                    historical: false);
            }

            return launched;
        }

        private bool StartSiloWorldLaunch(PlanetTile originTile, PlanetTile destTile, int travelTicks, int targetObjId)
        {
            ConsumeForLaunch();
            siloLaunchActive = true;
            siloLaunchTick = 0;
            pendingInMapStrike = false;
            pendingInMapTargetCell = IntVec3.Invalid;
            pendingWorldStrike = true;
            pendingWorldOriginTile = originTile;
            pendingWorldTargetTile = destTile;
            pendingWorldTravelTicks = travelTicks;
            pendingWorldTargetObjectId = targetObjId;
            return true;
        }

        private bool LaunchRailWorldMissile(PlanetTile originTile, PlanetTile destTile, int travelTicks, int targetObjId)
        {
            Thing spawned = GenSpawn.Spawn(Props.missileDef, parent.Position, parent.Map);
            if (!(spawned is Thing_RukayaSAMMissile missile))
            {
                Log.Error($"[Rukaya] {parent.def.defName}: {Props.missileDef?.defName} did not spawn as Thing_RukayaSAMMissile.");
                spawned?.Destroy(DestroyMode.Vanish);
                return false;
            }
            missile.Initialize(MissileOrigin(), LaunchDirection(), FlightAngle());
            missile.ConfigureWorldStrike(
                originTile,
                destTile,
                travelTicks,
                parent,
                Props.inMapStrikeKind,
                Props.worldStrikeDamage,
                Props.worldStrikeGoodwillPenalty,
                Props.inMapPreviewRadius,
                targetObjId);
            ConsumeForLaunch();
            Props.launchSound?.PlayOneShot(new TargetInfo(parent.Position, parent.Map));
            FleckMaker.ThrowLightningGlow(parent.DrawPos, parent.Map, 2f);
            return true;
        }

        public override string CompInspectStringExtra()
        {
            string text = "Rukaya_SAMMode_Inspect".Translate(ModeShortLabel(mode));

            if (siloLaunchActive)
            {
                text += "\n" + "Rukaya_SAMStage_Launching".Translate();
            }
            else if (!missileAssembled)
            {
                if (!HasAllIngredientsDelivered)
                {
                    IReadOnlyList<ThingDefCountClass> reqs = RequiredIngredients;
                    if (reqs.Count == 1)
                    {
                        ThingDefCountClass req = reqs[0];
                        text += "\n" + "Rukaya_SAMStage_NeedComponents".Translate(
                            GetDeliveredCount(req.thingDef), req.count, req.thingDef.label);
                    }
                    else
                    {
                        List<string> parts = new List<string>(reqs.Count);
                        for (int i = 0; i < reqs.Count; i++)
                        {
                            ThingDefCountClass req = reqs[i];
                            parts.Add($"{req.thingDef.label} {GetDeliveredCount(req.thingDef)}/{req.count}");
                        }
                        text += "\n" + "Rukaya_SAMStage_NeedMaterials".Translate(string.Join("，", parts));
                    }
                }
                else
                {
                    text += "\n" + "Rukaya_SAMStage_Assembling".Translate(Mathf.RoundToInt(AssemblyWorkProgress * 100f));
                }
            }
            else if (!HasEnoughFuel)
            {
                text += "\n" + "Rukaya_SAMStage_NeedPropellant".Translate();
                if (HasPropellant && parent.GetComp<CompExplosive>() != null)
                    text += "\n" + "Rukaya_SAMStage_VolatileWarning".Translate();
            }
            else
            {
                if (parent.GetComp<CompExplosive>() != null)
                    text += "\n" + "Rukaya_SAMStage_ReadyVolatile".Translate();
                else
                    text += "\n" + "Rukaya_SAMStage_Ready".Translate();
            }

            return text;
        }

        public bool TryLaunch()
        {
            return TryLaunch(out int _);
        }

        public bool TryLaunch(out Thing_RukayaSAMMissile launchedMissile)
        {
            launchedMissile = null;
            if (!Ready)
                return false;
            if (Props.isSilo)
                return StartSiloLaunch(inMapStrike: false, IntVec3.Invalid);

            return LaunchRailMissile(inMapStrike: false, IntVec3.Invalid, out launchedMissile);
        }

        public bool TryLaunch(out int remainingFlightTicks)
        {
            remainingFlightTicks = 0;
            if (!Ready)
                return false;

            if (Props.isSilo)
            {
                if (!StartSiloLaunch(inMapStrike: false, IntVec3.Invalid))
                    return false;
                remainingFlightTicks = EstimateSiloTotalFlightTicks();
                return true;
            }

            if (!LaunchRailMissile(inMapStrike: false, IntVec3.Invalid, out Thing_RukayaSAMMissile missile))
                return false;
            remainingFlightTicks = missile.RemainingFlightTicks;
            return true;
        }

        public bool TryLaunchInMapStrike(IntVec3 targetCell)
        {
            if (!Ready || !SupportsMode(RukayaSAMMode.InMapStrike) || !targetCell.InBounds(parent.Map))
                return false;

            if (Props.isSilo)
                return StartSiloLaunch(inMapStrike: true, targetCell);

            return LaunchRailMissile(inMapStrike: true, targetCell, out _);
        }

        private bool StartSiloLaunch(bool inMapStrike, IntVec3 targetCell)
        {
            ConsumeForLaunch();
            siloLaunchActive = true;
            siloLaunchTick = 0;
            pendingInMapStrike = inMapStrike;
            pendingInMapTargetCell = inMapStrike ? targetCell : IntVec3.Invalid;
            pendingWorldStrike = false;
            pendingWorldOriginTile = PlanetTile.Invalid;
            pendingWorldTargetTile = PlanetTile.Invalid;
            pendingWorldTravelTicks = 0;
            pendingWorldTargetObjectId = -1;
            return true;
        }

        private bool LaunchRailMissile(bool inMapStrike, IntVec3 targetCell, out Thing_RukayaSAMMissile launchedMissile)
        {
            launchedMissile = null;
            Thing spawned = GenSpawn.Spawn(Props.missileDef, parent.Position, parent.Map);
            if (!(spawned is Thing_RukayaSAMMissile missile))
            {
                Log.Error($"[Rukaya] {parent.def.defName}: {Props.missileDef?.defName} did not spawn as Thing_RukayaSAMMissile.");
                spawned?.Destroy(DestroyMode.Vanish);
                return false;
            }
            missile.Initialize(MissileOrigin(), LaunchDirection(), FlightAngle());
            if (inMapStrike && targetCell.IsValid)
            {
                missile.ConfigureInMapStrike(targetCell, parent, Props.inMapStrikeKind, Props.inMapDescentDelayTicks);
            }
            launchedMissile = missile;
            ConsumeForLaunch();
            Props.launchSound?.PlayOneShot(new TargetInfo(parent.Position, parent.Map));
            FleckMaker.ThrowLightningGlow(parent.DrawPos, parent.Map, 2f);
            return true;
        }

        private void ConsumeForLaunch()
        {
            Refuelable?.ConsumeFuel(Props.fuelPerMissile);
            missileAssembled = false;
            ClearDelivered();
            assemblyWorkRemaining = Props.assemblyWorkTicks;
            if (parent.GetComp<CompExplosive>() is CompExplosive exp && exp.wickStarted)
                exp.StopWick();
        }

        private int EstimateSiloTotalFlightTicks()
        {
            if (parent.Map == null)
                return SiloEmergeEndTick + 120;
            Vector3 start = SiloEmergeMissilePos(SiloBaseCenter(), 1f);
            float z = start.z;
            int flyTicks = 0;
            for (int t = 1; t <= 600; t++)
            {
                z += Mathf.Min(0.22f + t * 0.022f, 2.6f);
                flyTicks = t;
                if (z >= parent.Map.Size.z)
                    break;
            }
            return SiloEmergeEndTick + flyTicks;
        }

        public override void PostDraw()
        {
            if (Props.isSilo)
            {
                PostDrawSilo();
                return;
            }

            if (!missileAssembled)
                return;
            RukayaSAMVisualUtility.DrawMissile(MissileOrigin(), MountedMissileAngle(),
                Props.missileDef.graphicData.drawSize, drawBoosters: true);
            if (!HasEnoughFuel && Refuelable != null && Refuelable.allowAutoRefuel)
                parent.Map.overlayDrawer.DrawOverlay(parent, OverlayTypes.OutOfFuel);
        }

        private void PostDrawSilo()
        {
            Vector3 baseCenter = SiloBaseCenter();
            float baseAlt = AltitudeLayer.Building.AltitudeFor();
            float clipWorldZ = baseCenter.z + RukayaIskandarVisualUtility.ClipLocalZ;
            float hatchOpen = SiloHatchOpenFraction();

            if (siloLaunchActive && siloLaunchTick < SiloEmergeEndTick)
            {
                if (siloLaunchTick >= SiloHatchOpenTicks)
                {
                    float p = (siloLaunchTick - SiloHatchOpenTicks) / (float)(SiloEmergeEndTick - SiloHatchOpenTicks);
                    float eased = p * p;
                    Vector3 missilePos = SiloEmergeMissilePos(baseCenter, eased);
                    Vector3 nozzlePos = new Vector3(
                        missilePos.x,
                        missilePos.y,
                        missilePos.z - RukayaIskandarVisualUtility.MissileDrawSize.y * RukayaIskandarVisualUtility.MissileNozzleOffsetFraction);

                    float plumeIntensity = Mathf.Clamp01((siloLaunchTick - SiloHatchOpenTicks + 1) / 6f);
                    RukayaIskandarVisualUtility.DrawClippedVerticalPlume(
                        nozzlePos,
                        clipWorldZ,
                        0.82f,
                        3.0f,
                        plumeIntensity,
                        parent.thingIDNumber ^ 0x55,
                        baseAlt + RukayaIskandarVisualUtility.ClippedPlumeAltOffset);

                    RukayaIskandarVisualUtility.DrawClippedMissile(
                        missilePos,
                        RukayaIskandarVisualUtility.MissileDrawSize,
                        clipWorldZ,
                        baseAlt + RukayaIskandarVisualUtility.ClippedMissileAltOffset);
                }
                else if (hatchOpen > 0.1f)
                {
                    Vector3 parkedPos = SiloEmergeMissilePos(baseCenter, 0f);
                    RukayaIskandarVisualUtility.DrawClippedMissile(
                        parkedPos,
                        RukayaIskandarVisualUtility.MissileDrawSize,
                        clipWorldZ,
                        baseAlt + RukayaIskandarVisualUtility.ClippedMissileAltOffset);
                }
            }

            RukayaIskandarVisualUtility.DrawSiloCap(baseCenter, RukayaIskandarVisualUtility.SiloDrawSize);
            RukayaIskandarVisualUtility.DrawSiloClosure(baseCenter, RukayaIskandarVisualUtility.SiloDrawSize, hatchOpen);

            if (siloLaunchActive && siloLaunchTick >= SiloHatchOpenTicks && siloLaunchTick < SiloPlumeFadeEndTick)
            {
                RukayaIskandarVisualUtility.DrawFlameTrenchVents(baseCenter, SiloVentIntensity(), parent.thingIDNumber);
            }

            if (missileAssembled && !HasEnoughFuel && !siloLaunchActive && Refuelable != null && Refuelable.allowAutoRefuel)
                parent.Map.overlayDrawer.DrawOverlay(parent, OverlayTypes.OutOfFuel);
        }

        private float SiloHatchOpenFraction()
        {
            if (!siloLaunchActive)
                return 0f;
            if (siloLaunchTick < SiloHatchOpenTicks)
                return Mathf.Clamp01(siloLaunchTick / (float)SiloHatchOpenTicks);
            if (siloLaunchTick < SiloHatchCloseStartTick)
                return 1f;
            return 1f - Mathf.Clamp01((siloLaunchTick - SiloHatchCloseStartTick) / (float)(SiloSequenceEndTick - SiloHatchCloseStartTick));
        }

        private float SiloVentIntensity()
        {
            if (siloLaunchTick < SiloHatchOpenTicks)
                return 0f;
            if (siloLaunchTick < SiloHatchOpenTicks + 6)
                return Mathf.Lerp(0.4f, 1f, (siloLaunchTick - SiloHatchOpenTicks) / 6f);
            if (siloLaunchTick <= SiloEmergeEndTick)
                return 1f;
            return 1f - Mathf.Clamp01((siloLaunchTick - SiloEmergeEndTick) / (float)(SiloPlumeFadeEndTick - SiloEmergeEndTick));
        }

        private Vector3 SiloBaseCenter()
        {
            return parent.DrawPos + parent.def.graphicData.DrawOffsetForRot(parent.Rotation);
        }

        private Vector3 SiloEmergeMissilePos(Vector3 baseCenter, float easedProgress)
        {
            float zOffset = Mathf.Lerp(SiloStartOffsetZ, SiloEndOffsetZ, Mathf.Clamp01(easedProgress));
            return new Vector3(
                baseCenter.x + RukayaIskandarVisualUtility.PitCenterOffset.x,
                baseCenter.y,
                baseCenter.z + zOffset);
        }

        private Vector3 MissileOrigin()
        {
            return parent.DrawPos + parent.def.graphicData.DrawOffsetForRot(parent.Rotation)
                + MountedMissileOffset() + Altitudes.AltIncVect;
        }

        private Vector3 MountedMissileOffset()
        {
            if (parent.Rotation == Rot4.North || parent.Rotation == Rot4.South)
                return Props.missileOffsetNorth;
            if (parent.Rotation == Rot4.West)
                return Props.missileOffsetWest;
            return Props.missileOffsetEast;
        }

        private float MountedMissileAngle()
        {
            if (parent.Rotation == Rot4.West)
                return Props.missileAngleWest;
            if (parent.Rotation == Rot4.East)
                return Props.missileAngleEast;
            return 0f;
        }

        private float FlightAngle()
        {
            Vector3 direction = LaunchDirection();
            return Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
        }

        private Vector3 LaunchDirection()
        {
            if (parent.Rotation == Rot4.West)
                return new Vector3(-0.91f, 0f, 0.42f);
            if (parent.Rotation == Rot4.East)
                return new Vector3(0.91f, 0f, 0.42f);
            return Vector3.forward;
        }
    }
}
