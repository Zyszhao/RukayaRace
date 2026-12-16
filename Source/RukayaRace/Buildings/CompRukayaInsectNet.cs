using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Buildings
{
    public class CompProperties_RukayaInsectNet : CompProperties_Spawner
    {
        public float minSpacing = 4.9f;

        public CompProperties_RukayaInsectNet()
        {
            compClass = typeof(CompRukayaInsectNet);
        }
    }

    public class CompRukayaInsectNet : CompSpawner
    {
        public CompProperties_RukayaInsectNet PropsNet => (CompProperties_RukayaInsectNet)props;

        public static bool IsOutdoorsAndUnroofed(IntVec3 loc, Rot4 rot, IntVec2 size, Map map)
        {
            if (map == null)
                return false;

            foreach (IntVec3 c in GenAdj.OccupiedRect(loc, rot, size))
            {
                if (!c.InBounds(map) || map.roofGrid.Roofed(c))
                    return false;

                Room room = c.GetRoom(map);
                if (room != null && !room.PsychologicallyOutdoors)
                    return false;
            }
            return true;
        }

        public static IEnumerable<Thing> EnumerateNearbyNetThings(ThingDef netDef, Map map, bool includeBlueprintsAndFrames)
        {
            if (netDef == null || map == null)
                yield break;

            foreach (Thing t in map.listerThings.ThingsOfDef(netDef))
                yield return t;

            if (!includeBlueprintsAndFrames)
                yield break;

            if (netDef.blueprintDef != null)
            {
                foreach (Thing t in map.listerThings.ThingsOfDef(netDef.blueprintDef))
                    yield return t;
            }

            if (netDef.frameDef != null)
            {
                foreach (Thing t in map.listerThings.ThingsOfDef(netDef.frameDef))
                    yield return t;
            }
        }

        public static bool HasNearbyInsectNet(ThingDef netDef, IntVec3 loc, Map map, float minSpacing,
            Thing ignoreA = null, Thing ignoreB = null, bool includeBlueprintsAndFrames = true)
        {
            if (netDef == null || map == null || minSpacing <= 0f)
                return false;

            foreach (Thing other in EnumerateNearbyNetThings(netDef, map, includeBlueprintsAndFrames))
            {
                if (other == null || other == ignoreA || other == ignoreB || !other.Spawned)
                    continue;

                if (loc.InHorDistOf(other.Position, minSpacing))
                    return true;
            }
            return false;
        }

        public bool IsOutdoorsAndUnroofed()
        {
            return parent.Spawned && IsOutdoorsAndUnroofed(parent.Position, parent.Rotation, parent.def.Size, parent.Map);
        }

        public bool IsCrowded()
        {
            if (!parent.Spawned)
                return false;

            return HasNearbyInsectNet(parent.def, parent.Position, parent.Map, PropsNet.minSpacing,
                ignoreA: parent, includeBlueprintsAndFrames: false);
        }

        public override void CompTick()
        {
            if (!parent.Spawned || !IsOutdoorsAndUnroofed() || IsCrowded())
                return;

            base.CompTick();
        }

        public override void CompTickRare()
        {
            if (!parent.Spawned || !IsOutdoorsAndUnroofed() || IsCrowded())
                return;

            base.CompTickRare();
        }

        public override string CompInspectStringExtra()
        {
            if (!IsOutdoorsAndUnroofed())
                return "RukayaInsectNetPausedIndoors".Translate();

            if (IsCrowded())
                return "RukayaInsectNetPausedCrowded".Translate(Mathf.CeilToInt(PropsNet.minSpacing));

            return base.CompInspectStringExtra();
        }

        public override void PostDrawExtraSelectionOverlays()
        {
            if (PropsNet.minSpacing > 0f)
                GenDraw.DrawRadiusRing(parent.Position, PropsNet.minSpacing);
        }
    }

    public class PlaceWorker_RukayaInsectNet : PlaceWorker
    {
        public override AcceptanceReport AllowsPlacing(BuildableDef checkingDef, IntVec3 loc, Rot4 rot, Map map,
            Thing thingToIgnore = null, Thing thing = null)
        {
            ThingDef thingDef = checkingDef as ThingDef;
            if (!CompRukayaInsectNet.IsOutdoorsAndUnroofed(loc, rot, checkingDef.Size, map))
                return new AcceptanceReport("RukayaInsectNetMustBeOutdoors".Translate());

            float minSpacing = thingDef?.GetCompProperties<CompProperties_RukayaInsectNet>()?.minSpacing ?? 4.9f;
            if (CompRukayaInsectNet.HasNearbyInsectNet(thingDef, loc, map, minSpacing, thingToIgnore, thing))
                return new AcceptanceReport("RukayaInsectNetTooClose".Translate(Mathf.CeilToInt(minSpacing)));

            return true;
        }

        public override void DrawGhost(ThingDef def, IntVec3 loc, Rot4 rot, Color ghostCol, Thing thing = null)
        {
            float minSpacing = def?.GetCompProperties<CompProperties_RukayaInsectNet>()?.minSpacing ?? 4.9f;
            if (minSpacing <= 0f)
                return;

            GenDraw.DrawRadiusRing(loc, minSpacing);

            Map map = Find.CurrentMap;
            if (map == null || def == null)
                return;

            float maxDrawDist = minSpacing * 2.5f;
            foreach (Thing other in CompRukayaInsectNet.EnumerateNearbyNetThings(def, map, includeBlueprintsAndFrames: true))
            {
                if (other == null || other == thing || !other.Spawned)
                    continue;

                if (loc.DistanceTo(other.Position) <= maxDrawDist)
                    GenDraw.DrawRadiusRing(other.Position, minSpacing);
            }
        }
    }
}
