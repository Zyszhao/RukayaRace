using System.Collections.Generic;
using RimWorld;
using RukayaRace.Projectiles;
using UnityEngine;
using Verse;

namespace RukayaRace.Weapons
{
    public class RukayaPowerSwordCleaveExtension : DefModExtension
    {
        public float cleaveRadius = 1.85f;
        public float cleaveHalfAngleDeg = 72f;
        public float cleaveDamageFraction = 0.58f;
        public float cleaveArmorPenetration = 0.95f;
        public float bladeTipRadius = 1.08f;
        public int slashDurationTicks = 12;
        public Color slashColor = new Color(0.45f, 0.88f, 1f, 1f);
    }

    internal static class RukayaPowerSwordCleaveUtility
    {
        private static bool inCleave;
        private static bool nextSwingClockwise = true;

        public static void TryTriggerCleaveAndArc(DamageDef damageDef, DamageInfo dinfo, Thing primaryVictim, DamageWorker.DamageResult primaryResult)
        {
            if (inCleave || primaryVictim == null)
            {
                return;
            }

            Pawn attacker = dinfo.Instigator as Pawn;
            Map map = attacker?.Map ?? primaryVictim.Map;
            if (attacker == null || map == null || !attacker.Spawned)
            {
                return;
            }

            RukayaPowerSwordCleaveExtension ext = damageDef.GetModExtension<RukayaPowerSwordCleaveExtension>()
                ?? new RukayaPowerSwordCleaveExtension();

            Vector3 attackerPos = attacker.DrawPos;
            Vector3 toVictim = (primaryVictim.TrueCenter() - attackerPos).Yto0();
            if (toVictim.sqrMagnitude < 0.001f)
            {
                toVictim = Vector3.forward;
            }

            float centerAngleDeg = Mathf.Atan2(toVictim.x, toVictim.z) * Mathf.Rad2Deg;
            bool clockwise = nextSwingClockwise;
            nextSwingClockwise = !nextSwingClockwise;

            // 1. Sweeping electric arc starting from the sword tip.
            map.GetComponent<MapComponent_RukayaSwordArcs>()?.ScheduleSlash(
                attackerPos,
                centerAngleDeg,
                ext.cleaveHalfAngleDeg * 0.92f,
                ext.bladeTipRadius,
                ext.slashDurationTicks,
                ext.slashColor,
                clockwise);

            // 2. Hostile-only fan AOE cleave.
            if (ext.cleaveRadius <= 0f || ext.cleaveDamageFraction <= 0f)
            {
                return;
            }

            float cleaveDmg = Mathf.Max(4f, dinfo.Amount * ext.cleaveDamageFraction);
            Vector3 forward = toVictim.normalized;
            float minCos = Mathf.Cos(ext.cleaveHalfAngleDeg * Mathf.Deg2Rad);
            List<Pawn> targets = new List<Pawn>();
            IReadOnlyList<Pawn> allPawns = map.mapPawns.AllPawnsSpawned;

            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn candidate = allPawns[i];
                if (candidate == null || candidate.Dead || candidate.Destroyed || candidate == attacker || candidate == primaryVictim)
                {
                    continue;
                }

                if (!attacker.HostileTo(candidate))
                {
                    continue;
                }

                if (!candidate.Position.InHorDistOf(attacker.Position, ext.cleaveRadius))
                {
                    continue;
                }

                Vector3 offset = (candidate.TrueCenter() - attackerPos).Yto0();
                if (offset.sqrMagnitude < 0.001f || Vector3.Dot(offset.normalized, forward) >= minCos)
                {
                    targets.Add(candidate);
                }
            }

            if (targets.Count == 0)
            {
                return;
            }

            inCleave = true;
            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    Pawn target = targets[i];
                    if (target.Dead || target.Destroyed)
                    {
                        continue;
                    }

                    DamageInfo cleaveInfo = new DamageInfo(
                        DamageDefOf.Cut,
                        cleaveDmg,
                        ext.cleaveArmorPenetration,
                        -1f,
                        attacker,
                        null,
                        dinfo.Weapon,
                        DamageInfo.SourceCategory.ThingOrUnknown,
                        target);
                    target.TakeDamage(cleaveInfo);

                    if (target.Spawned && target.Map == map)
                    {
                        FleckMaker.ThrowLightningGlow(target.TrueCenter(), map, 0.85f);
                        FleckMaker.ThrowMicroSparks(target.TrueCenter(), map);
                    }
                }
            }
            finally
            {
                inCleave = false;
            }
        }
    }

    public class DamageWorker_RukayaPowerSwordCut : DamageWorker_Cut
    {
        public override DamageResult Apply(DamageInfo dinfo, Thing victim)
        {
            DamageResult result = base.Apply(dinfo, victim);
            RukayaPowerSwordCleaveUtility.TryTriggerCleaveAndArc(this.def, dinfo, victim, result);
            return result;
        }
    }

    public class DamageWorker_RukayaPowerSwordStab : DamageWorker_Stab
    {
        public override DamageResult Apply(DamageInfo dinfo, Thing victim)
        {
            DamageResult result = base.Apply(dinfo, victim);
            RukayaPowerSwordCleaveUtility.TryTriggerCleaveAndArc(this.def, dinfo, victim, result);
            return result;
        }
    }
}
