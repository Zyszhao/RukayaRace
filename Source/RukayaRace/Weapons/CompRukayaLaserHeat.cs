using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Weapons
{
    // Shared heat pool for a laser mech's ground beam and its anti-air beam.
    // Both weapons report their real shots here; the pool is the only thing that
    // gates firing, so the two mounts can never overheat independently.
    public class CompProperties_RukayaLaserHeat : CompProperties
    {
        public float heatPerGroundShot = 10f;
        public float heatPerAirShot = 20f;
        public float maxHeat = 100f;
        public float coolingPerTick = 0.2f;
        public float resumeHeat = 25f;
        public bool enableCoolingSteam = true;
        // High-heat threshold for venting steam after ceasefire (before full overheat).
        public float highHeatSteamThreshold = 50f;
        public int ceaseFireSteamDelayTicks = 24;
        public int overheatedSteamIntervalTicks = 6;
        public int highHeatSteamIntervalTicks = 12;

        public CompProperties_RukayaLaserHeat()
        {
            compClass = typeof(CompRukayaLaserHeat);
        }

        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef))
                yield return error;

            if (!float.IsFinite(heatPerGroundShot) || heatPerGroundShot < 0f)
                yield return "heatPerGroundShot must be a non-negative number.";
            if (!float.IsFinite(heatPerAirShot) || heatPerAirShot < 0f)
                yield return "heatPerAirShot must be a non-negative number.";
            if (!float.IsFinite(maxHeat) || maxHeat <= 0f)
                yield return "maxHeat must be greater than zero.";
            if (!float.IsFinite(coolingPerTick) || coolingPerTick < 0f)
                yield return "coolingPerTick must be a non-negative number.";
            if (!float.IsFinite(resumeHeat) || resumeHeat < 0f)
                yield return "resumeHeat must be a non-negative number.";
            else if (maxHeat > 0f && resumeHeat >= maxHeat)
                yield return "resumeHeat must be lower than maxHeat.";
            if (heatPerGroundShot <= 0f && heatPerAirShot <= 0f)
                yield return "At least one of heatPerGroundShot and heatPerAirShot must be greater than zero, otherwise the laser can never overheat.";
            if (coolingPerTick <= 0f && (heatPerGroundShot > 0f || heatPerAirShot > 0f))
                yield return "coolingPerTick must be greater than zero, otherwise an overheated laser can never cool down.";
            if (!float.IsFinite(highHeatSteamThreshold) || highHeatSteamThreshold < 0f)
                yield return "highHeatSteamThreshold must be a non-negative number.";
            if (ceaseFireSteamDelayTicks < 0)
                yield return "ceaseFireSteamDelayTicks must be non-negative.";
            if (overheatedSteamIntervalTicks < 1 || highHeatSteamIntervalTicks < 1)
                yield return "Steam vent intervals must be at least 1 tick.";
        }
    }

    public class CompRukayaLaserHeat : ThingComp
    {
        private const float HeatEpsilon = 0.001f;
        private static readonly Color WhiteSteamColor = new Color(0.96f, 0.98f, 1f, 1f);
        private static FleckDef cachedSoftSteamDef;

        private float heat;
        private bool overheated;
        private int lastHeatAddedTick = -10000;
        private bool ventingHighHeat;
        private bool turretCached;
        private CompTurretGun cachedTurret;

        public CompProperties_RukayaLaserHeat Props => (CompProperties_RukayaLaserHeat)props;

        public float Heat => heat;

        public float MaxHeat => Props.maxHeat;

        public float ResumeHeat => Props.resumeHeat;

        public bool Overheated => overheated;

        // The single gate both mounts and the ground turret AI must respect.
        public bool CanFire => Props.maxHeat > 0f && !overheated && heat < Props.maxHeat - HeatEpsilon;

        private CompTurretGun CachedTurret
        {
            get
            {
                if (!turretCached && parent != null)
                {
                    turretCached = true;
                    cachedTurret = parent.GetComp<CompTurretGun>();
                }
                return cachedTurret;
            }
        }

        public void NotifyGroundShot()
        {
            AddHeat(Props.heatPerGroundShot);
        }

        public void NotifyAirShot()
        {
            AddHeat(Props.heatPerAirShot);
        }

        private void AddHeat(float amount)
        {
            if (amount <= 0f || Props.maxHeat <= 0f)
                return;

            bool wasOverheated = overheated;
            if (Find.TickManager != null)
                lastHeatAddedTick = Find.TickManager.TicksGame;
            ventingHighHeat = false;

            heat += amount;
            if (heat >= Props.maxHeat - HeatEpsilon)
            {
                heat = Props.maxHeat;
                overheated = true;
                if (!wasOverheated)
                    EmitOverheatBurst();
            }
        }

        public override void CompTick()
        {
            // Runs every tick for a spawned pawn, including while downed, sleeping
            // or otherwise unable to act, so the shared pool always keeps cooling.
            if (heat > 0f)
            {
                float cooling = Props.coolingPerTick;
                if (cooling > 0f)
                    heat -= cooling;

                if (heat < 0f)
                    heat = 0f;
                else if (Props.maxHeat > 0f && heat > Props.maxHeat)
                    heat = Props.maxHeat;
            }

            if (overheated && heat <= Props.resumeHeat + HeatEpsilon)
                overheated = false;

            TickCoolingSteam();
        }

        private void TickCoolingSteam()
        {
            if (!Props.enableCoolingSteam || parent == null || !parent.Spawned || parent.Map == null)
                return;
            if (parent is Pawn pawn && pawn.Dead)
                return;

            int now = Find.TickManager?.TicksGame ?? 0;

            if (overheated)
            {
                ventingHighHeat = false;
                if (parent.IsHashIntervalTick(Props.overheatedSteamIntervalTicks))
                {
                    float frac = Mathf.InverseLerp(Props.resumeHeat, Props.maxHeat, heat);
                    float intensity = Mathf.Lerp(0.55f, 1f, frac);
                    EmitCoolingSteamPuffs(intensity, overheatMode: true, tick: now);
                }
                return;
            }

            if (heat <= Props.resumeHeat + HeatEpsilon)
            {
                ventingHighHeat = false;
                return;
            }

            int ticksSinceLastShot = now - lastHeatAddedTick;
            if (!ventingHighHeat
                && heat >= Props.highHeatSteamThreshold - HeatEpsilon
                && ticksSinceLastShot >= Props.ceaseFireSteamDelayTicks)
            {
                ventingHighHeat = true;
                float frac = Mathf.InverseLerp(Props.resumeHeat, Props.maxHeat, heat);
                EmitCoolingSteamPuffs(Mathf.Lerp(0.45f, 0.80f, frac), overheatMode: false, tick: now ^ 0x5A5);
                return;
            }

            if (ventingHighHeat && parent.IsHashIntervalTick(Props.highHeatSteamIntervalTicks))
            {
                float frac = Mathf.InverseLerp(Props.resumeHeat, Props.maxHeat, heat);
                float intensity = Mathf.Lerp(0.32f, 0.72f, frac);
                EmitCoolingSteamPuffs(intensity, overheatMode: false, tick: now);
            }
        }

        private void EmitOverheatBurst()
        {
            if (!Props.enableCoolingSteam || parent == null || !parent.Spawned || parent.Map == null)
                return;
            if (parent is Pawn pawn && pawn.Dead)
                return;

            int tick = Find.TickManager?.TicksGame ?? 0;
            EmitCoolingSteamPuffs(1.0f, overheatMode: true, tick: tick ^ 0x1337, burstPuffsPerSide: 2);
        }

        private void EmitCoolingSteamPuffs(float intensity, bool overheatMode, int tick, int burstPuffsPerSide = 1)
        {
            Map map = parent.Map;
            Vector3 center = parent.DrawPos;
            if (!center.InBounds(map) || !center.ShouldSpawnMotesAt(map))
                return;

            CompTurretGun turret = CachedTurret;
            float worldAngle = turret != null
                ? turret.curRotation - turret.Props.angleOffset
                : parent.Rotation.AsAngle;
            float rad = worldAngle * Mathf.Deg2Rad;
            Vector3 forward = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
            Vector3 right = new Vector3(forward.z, 0f, -forward.x);

            FleckDef airPuffDef = FleckDefOf.AirPuff;
            FleckDef softSteamDef = GetSoftSteamDef();

            // Isolate RNG so visual venting never perturbs gameplay random sequences.
            Rand.PushState(unchecked(parent.thingIDNumber * 977 ^ tick));
            try
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    // Gentle mode alternates sides each pulse for a lighter visual cadence.
                    if (!overheatMode && burstPuffsPerSide == 1 && (((tick / Props.highHeatSteamIntervalTicks) & 1) == 0 ? side < 0 : side > 0))
                        continue;

                    Vector3 lateral = right * side;
                    Vector3 ventBase = center - forward * 0.22f + lateral * 0.48f;

                    for (int i = 0; i < burstPuffsPerSide; i++)
                    {
                        Vector3 jetOrigin = ventBase
                            + lateral * Rand.Range(-0.08f, 0.14f)
                            + forward * Rand.Range(-0.14f, 0.10f);
                        if (!jetOrigin.InBounds(map) || !jetOrigin.ShouldSpawnMotesAt(map))
                            continue;

                        if (airPuffDef != null)
                        {
                            FleckCreationData puff = FleckMaker.GetDataStatic(
                                jetOrigin,
                                map,
                                airPuffDef,
                                Rand.Range(0.75f, 1.25f) * Mathf.Lerp(0.75f, 1.2f, intensity));
                            puff.rotationRate = Rand.Range(-140f, 140f);
                            puff.velocity = lateral * Rand.Range(0.95f, 1.85f) * Mathf.Lerp(0.65f, 1.15f, intensity)
                                - forward * Rand.Range(0.15f, 0.45f)
                                + new Vector3(0f, 0f, Rand.Range(0.35f, 0.75f));
                            Color puffColor = WhiteSteamColor;
                            puffColor.a = Mathf.Clamp01((overheatMode ? 0.85f : 0.62f) * intensity);
                            puff.instanceColor = puffColor;
                            map.flecks.CreateFleck(puff);
                        }

                        if (softSteamDef != null && (overheatMode || Rand.Value < 0.55f))
                        {
                            FleckCreationData plume = FleckMaker.GetDataStatic(
                                jetOrigin + lateral * 0.10f,
                                map,
                                softSteamDef,
                                Rand.Range(0.60f, 0.95f) * Mathf.Lerp(0.70f, 1.15f, intensity));
                            plume.rotationRate = Rand.Range(-30f, 30f);
                            plume.velocity = lateral * Rand.Range(0.55f, 1.15f) * intensity
                                + new Vector3(Rand.Range(-0.12f, 0.12f), 0f, Rand.Range(0.45f, 0.90f));
                            Color plumeColor = WhiteSteamColor;
                            plumeColor.a = Mathf.Clamp01((overheatMode ? 0.52f : 0.34f) * intensity);
                            plume.instanceColor = plumeColor;
                            map.flecks.CreateFleck(plume);
                        }
                    }
                }
            }
            finally
            {
                Rand.PopState();
            }
        }

        private static FleckDef GetSoftSteamDef()
        {
            return cachedSoftSteamDef
                ?? (cachedSoftSteamDef = DefDatabase<FleckDef>.GetNamedSilentFail("Rukaya_MissileSmokeTrail") ?? FleckDefOf.AirPuff);
        }

        public override string CompInspectStringExtra()
        {
            string text = "Rukaya_LaserHeat_Inspect".Translate(heat.ToString("F0"), Props.maxHeat.ToString("F0"));
            if (overheated)
                text += "\n" + "Rukaya_LaserHeat_Overheated".Translate(Props.resumeHeat.ToString("F0"));
            return text;
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref heat, "rukayaLaserHeat", 0f);
            Scribe_Values.Look(ref overheated, "rukayaLaserHeatOverheated", false);
            Scribe_Values.Look(ref lastHeatAddedTick, "rukayaLaserHeatLastShotTick", -10000);

            if (Scribe.mode != LoadSaveMode.PostLoadInit)
                return;

            if (Props.maxHeat > 0f)
            {
                heat = Mathf.Clamp(heat, 0f, Props.maxHeat);
                if (heat >= Props.maxHeat - HeatEpsilon)
                    overheated = true;
                else if (heat <= Props.resumeHeat + HeatEpsilon)
                    overheated = false;
                ventingHighHeat = !overheated && heat >= Props.highHeatSteamThreshold - HeatEpsilon
                    && heat > Props.resumeHeat + HeatEpsilon;
            }
            else
            {
                heat = 0f;
                overheated = false;
                ventingHighHeat = false;
            }
        }
    }
}
