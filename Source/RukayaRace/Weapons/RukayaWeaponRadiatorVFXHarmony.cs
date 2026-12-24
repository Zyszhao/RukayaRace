using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RukayaRace.Weapons
{
    internal static class RukayaWeaponRadiatorDefCache
    {
        private static HashSet<ThingDef> radiatorDefs;

        public static HashSet<ThingDef> RadiatorDefs
        {
            get
            {
                if (radiatorDefs != null)
                {
                    return radiatorDefs;
                }

                HashSet<ThingDef> set = new HashSet<ThingDef>();
                List<ThingDef> allDefs = DefDatabase<ThingDef>.AllDefsListForReading;
                for (int i = 0; i < allDefs.Count; i++)
                {
                    ThingDef def = allDefs[i];
                    if (def.GetCompProperties<CompProperties_RukayaWeaponRadiatorVFX>() != null)
                    {
                        set.Add(def);
                    }
                }

                radiatorDefs = set;
                return radiatorDefs;
            }
        }
    }

    /// <summary>
    /// Renders radiator glow and venting steam after PawnRenderUtility.DrawEquipmentAiming
    /// (which also covers lowered weapon carry via DrawCarriedWeapon).
    /// </summary>
    [HarmonyPatch(typeof(PawnRenderUtility), nameof(PawnRenderUtility.DrawEquipmentAiming))]
    public static class Patch_PawnRenderUtility_DrawEquipmentAiming_RadiatorVFX
    {
        public static void Postfix(Thing eq, Vector3 drawLoc, float aimAngle)
        {
            if (eq is not ThingWithComps twc || !RukayaWeaponRadiatorDefCache.RadiatorDefs.Contains(twc.def))
            {
                return;
            }

            twc.GetComp<CompRukayaWeaponRadiatorVFX>()?.RenderAndVent(drawLoc, aimAngle);
        }
    }
}
