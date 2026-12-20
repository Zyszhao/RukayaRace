using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    public enum RukayaInMapStrikeKind
    {
        SAMCluster = 0,
        TacticalAntigrain = 1
    }

    public class CompProperties_RukayaSAMLauncher : CompProperties
    {
        public CompProperties_RukayaSAMLauncher()
        {
            compClass = typeof(CompRukayaSAMLauncher);
        }

        public override void ResolveReferences(ThingDef parentDef)
        {
            base.ResolveReferences(parentDef);
            if (assemblyIngredientDef == null)
                assemblyIngredientDef = ThingDefOf.ComponentIndustrial;
        }

        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef))
                yield return error;
            if (missileDef == null || !typeof(Thing_RukayaSAMMissile).IsAssignableFrom(missileDef.thingClass))
                yield return $"{parentDef.defName}: missileDef must use Thing_RukayaSAMMissile or a subclass.";
            if (fuelPerMissile <= 0f)
                yield return $"{parentDef.defName}: fuelPerMissile must be positive.";
            if (assemblyIngredients != null && assemblyIngredients.Count > 0)
            {
                for (int i = 0; i < assemblyIngredients.Count; i++)
                {
                    ThingDefCountClass entry = assemblyIngredients[i];
                    if (entry?.thingDef == null || entry.count <= 0)
                        yield return $"{parentDef.defName}: assemblyIngredients contains an invalid entry at index {i}.";
                }
            }
            else if (assemblyIngredientCount <= 0)
            {
                yield return $"{parentDef.defName}: assemblyIngredientCount must be positive.";
            }
            if (assemblyWorkTicks <= 0f)
                yield return $"{parentDef.defName}: assemblyWorkTicks must be positive.";
            if (!supportsAntiAir && !supportsAntiSurface && !supportsInMapStrike && !supportsWorldStrike)
                yield return $"{parentDef.defName}: at least one mode must be supported.";

            CompProperties_Refuelable fuel = null;
            if (parentDef.comps != null)
            {
                foreach (CompProperties comp in parentDef.comps)
                {
                    if (comp is CompProperties_Refuelable refuelable)
                    {
                        fuel = refuelable;
                        break;
                    }
                }
            }
            if (fuel == null || fuel.fuelCapacity < fuelPerMissile)
                yield return $"{parentDef.defName}: refuelable fuel capacity must cover one missile.";
        }

        public bool isSilo = false;
        public ThingDef missileDef;
        public SoundDef launchSound;
        public List<ThingDefCountClass> assemblyIngredients;
        public ThingDef assemblyIngredientDef;
        public int assemblyIngredientCount = 4;
        public float assemblyWorkTicks = 240f;
        public float fuelPerMissile = 45f;

        public bool supportsAntiAir = true;
        public bool supportsAntiSurface = true;
        public bool supportsInMapStrike = true;
        public bool supportsWorldStrike = false;
        public RukayaSAMMode defaultMode = RukayaSAMMode.AntiAir;

        public float antiAirReductionPercent = 0.40f;
        public float antiAirMaxPoints = 1600f;
        public float antiSurfaceReductionPercent = 0.12f;
        public float antiSurfaceMaxPoints = 400f;

        public string antiAirIconPath = "Rukaya/UI/Rukaya_SAM_AntiAir";
        public string antiSurfaceIconPath = "Rukaya/UI/Rukaya_SAM_AntiSurface";
        public string inMapStrikeIconPath = "Rukaya/UI/Rukaya_SAM_AntiMap";
        public string worldStrikeIconPath = "Rukaya/UI/Rukaya_SAM_AntiWorldTGT";

        public int worldStrikeRange = 80;
        public bool worldStrikeCanTargetSpace = false;
        public float worldStrikeDamage = 50f;
        public int worldStrikeGoodwillPenalty = -25;
        public int worldStrikeTicksPerTile = 5;

        public RukayaInMapStrikeKind inMapStrikeKind = RukayaInMapStrikeKind.SAMCluster;
        public float inMapPreviewRadius = 8.5f;
        public int inMapDescentDelayTicks = 90;

        public Vector3 missileOffsetNorth = new Vector3(0f, 0f, 1.263f);
        public Vector3 missileOffsetWest = new Vector3(-0.398f, 0f, 1.693f);
        public Vector3 missileOffsetEast = new Vector3(0.398f, 0f, 1.693f);

        public float missileAngleWest = -75f;
        public float missileAngleEast = 75f;
    }
}
