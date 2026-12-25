using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RukayaRace.Weapons
{
    internal static class RukayaSmartOverdriveDefCache
    {
        private static HashSet<ThingDef> accuracyBoostDefs;
        private static HashSet<ThingDef> cooldownBoostDefs;
        private static HashSet<ThingDef> burstSpeedBoostDefs;
        private static HashSet<ThingDef> focusRampDefs;

        public static HashSet<ThingDef> AccuracyBoostDefs
        {
            get
            {
                if (accuracyBoostDefs != null)
                {
                    return accuracyBoostDefs;
                }

                Build();
                return accuracyBoostDefs;
            }
        }

        public static HashSet<ThingDef> CooldownBoostDefs
        {
            get
            {
                if (cooldownBoostDefs != null)
                {
                    return cooldownBoostDefs;
                }

                Build();
                return cooldownBoostDefs;
            }
        }

        public static HashSet<ThingDef> BurstSpeedBoostDefs
        {
            get
            {
                if (burstSpeedBoostDefs != null)
                {
                    return burstSpeedBoostDefs;
                }

                Build();
                return burstSpeedBoostDefs;
            }
        }

        public static HashSet<ThingDef> FocusRampDefs
        {
            get
            {
                if (focusRampDefs != null)
                {
                    return focusRampDefs;
                }

                Build();
                return focusRampDefs;
            }
        }

        private static void Build()
        {
            HashSet<ThingDef> acc = new HashSet<ThingDef>();
            HashSet<ThingDef> cd = new HashSet<ThingDef>();
            HashSet<ThingDef> burst = new HashSet<ThingDef>();
            HashSet<ThingDef> ramp = new HashSet<ThingDef>();
            List<ThingDef> allDefs = DefDatabase<ThingDef>.AllDefsListForReading;
            for (int i = 0; i < allDefs.Count; i++)
            {
                ThingDef def = allDefs[i];
                if (def.GetCompProperties<CompProperties_RukayaLaserFocusRamp>() != null)
                {
                    ramp.Add(def);
                }

                CompProperties_RukayaActiveMatterWeapon props = def.GetCompProperties<CompProperties_RukayaActiveMatterWeapon>();
                if (props == null)
                {
                    continue;
                }

                if (props.activeAccuracyFactor > 1f)
                {
                    acc.Add(def);
                }

                if (props.activeCooldownMultiplier > 0f && props.activeCooldownMultiplier != 1f)
                {
                    cd.Add(def);
                }

                if (props.activeTicksBetweenBurstShotsMultiplier > 0f && props.activeTicksBetweenBurstShotsMultiplier != 1f)
                {
                    burst.Add(def);
                }
            }

            accuracyBoostDefs = acc;
            cooldownBoostDefs = cd;
            burstSpeedBoostDefs = burst;
            focusRampDefs = ramp;
        }
    }

    // The two remaining Harmony patches for the Rukaya overdrive sidearms
    // (Rukaya_SmartRevolver, Rukaya_Pistol, Rukaya_SubMachinegun). Both scale values that are
    // computed deep inside VerbProperties (non-virtual methods on the shared def-level props object),
    // so the engine exposes no subclass seam for them:
    // - Head-lock lives in DamageWorker_RukayaSmartShot (native DamageWorker override, no patch).
    // - Warmup and range boosts live in Verb_RukayaOverchargeShoot (native verb overrides, no patch).
    // 1) Accuracy: while active matter mode is on with charge available, the equipment accuracy factor
    //    is boosted by activeAccuracyFactor (clamped to 1).
    // 2) Cooldown: while active matter mode is on with charge available, the cycle cooldown is scaled
    //    by activeCooldownMultiplier (values below 1 speed the firing cycle up).

    /// <summary>
    /// Postfix on VerbProperties.GetHitChanceFactor: while the equipped weapon is an active-matter weapon
    /// in active mode with charge available and an activeAccuracyFactor configured, scale the equipment
    /// accuracy factor up (clamped to 1). This is the charge-mode accuracy part of the overdrive sidearms.
    /// </summary>
    [HarmonyPatch(typeof(VerbProperties), nameof(VerbProperties.GetHitChanceFactor))]
    public static class Patch_VerbProperties_GetHitChanceFactor_ActiveAccuracy
    {
        public static void Postfix(Thing equipment, ref float __result)
        {
            if (equipment is not ThingWithComps thingWithComps
                || !RukayaSmartOverdriveDefCache.AccuracyBoostDefs.Contains(thingWithComps.def))
            {
                return;
            }

            CompRukayaActiveMatterWeapon weaponComp =
                thingWithComps.GetComp<CompRukayaActiveMatterWeapon>();
            if (weaponComp == null || !weaponComp.ActiveMode || !weaponComp.CanUseActiveModeNow())
            {
                return;
            }

            float factor = weaponComp.Props.activeAccuracyFactor;
            if (factor <= 1f)
            {
                return;
            }

            __result = Mathf.Clamp01(__result * factor);
        }
    }

    /// <summary>
    /// Postfix on VerbProperties.AdjustedCooldown (verb/pawn overload): while the equipped weapon is an
    /// active-matter weapon in active mode with charge available and an activeCooldownMultiplier configured,
    /// scale the per-cycle cooldown down. This is the charge-mode rate-of-fire part of the overdrive sidearms.
    /// </summary>
    [HarmonyPatch(typeof(VerbProperties), "AdjustedCooldown",
        new Type[] { typeof(Verb), typeof(Pawn) })]
    public static class Patch_VerbProperties_AdjustedCooldown_ActiveOvercharge
    {
        public static void Postfix(Verb ownerVerb, ref float __result)
        {
            ThingWithComps equipment = ownerVerb?.EquipmentSource;
            if (equipment == null)
            {
                return;
            }

            if (RukayaSmartOverdriveDefCache.CooldownBoostDefs.Contains(equipment.def))
            {
                CompRukayaActiveMatterWeapon weaponComp =
                    equipment.GetComp<CompRukayaActiveMatterWeapon>();
                if (weaponComp != null && weaponComp.ActiveMode && weaponComp.CanUseActiveModeNow())
                {
                    float multiplier = weaponComp.Props.activeCooldownMultiplier;
                    if (multiplier > 0f && multiplier != 1f)
                    {
                        __result *= multiplier;
                    }
                }
            }

            if (RukayaSmartOverdriveDefCache.FocusRampDefs.Contains(equipment.def))
            {
                CompRukayaLaserFocusRamp ramp = equipment.GetComp<CompRukayaLaserFocusRamp>();
                if (ramp != null)
                {
                    __result *= ramp.CurrentCooldownMultiplier;
                }
            }
        }
    }

    /// <summary>
    /// Postfix on Verb.TicksBetweenBurstShots getter: while an active-matter weapon is in active mode
    /// with charge available and activeTicksBetweenBurstShotsMultiplier configured, scale the burst
    /// shot interval down without mutating Verb's cached normal interval.
    /// </summary>
    [HarmonyPatch(typeof(Verb), nameof(Verb.TicksBetweenBurstShots), MethodType.Getter)]
    public static class Patch_Verb_TicksBetweenBurstShots_ActiveBurstSpeed
    {
        public static void Postfix(Verb __instance, ref int __result)
        {
            ThingWithComps equipment = __instance?.EquipmentSource;
            if (equipment == null)
            {
                return;
            }

            float combinedMult = 1f;
            bool changed = false;

            if (RukayaSmartOverdriveDefCache.BurstSpeedBoostDefs.Contains(equipment.def))
            {
                CompRukayaActiveMatterWeapon weaponComp =
                    equipment.GetComp<CompRukayaActiveMatterWeapon>();
                if (weaponComp != null && weaponComp.ActiveMode && weaponComp.CanUseActiveModeNow())
                {
                    float multiplier = weaponComp.Props.activeTicksBetweenBurstShotsMultiplier;
                    if (multiplier > 0f && multiplier != 1f)
                    {
                        combinedMult *= multiplier;
                        changed = true;
                    }
                }
            }

            if (RukayaSmartOverdriveDefCache.FocusRampDefs.Contains(equipment.def))
            {
                CompRukayaLaserFocusRamp ramp = equipment.GetComp<CompRukayaLaserFocusRamp>();
                if (ramp != null && ramp.CurrentFocus > 0.001f)
                {
                    combinedMult *= ramp.CurrentBurstIntervalMultiplier;
                    changed = true;
                }
            }

            if (changed)
            {
                __result = Mathf.Max(1, Mathf.RoundToInt(__result * combinedMult));
            }
        }
    }
}
