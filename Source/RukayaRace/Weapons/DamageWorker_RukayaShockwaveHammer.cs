using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Weapons
{
    public class RukayaShockwaveDamageExtension : DefModExtension
    {
        public float shockwaveRadius = 1.9f;
        public float shockwaveDamage = 12f;
        public float shockwaveArmorPenetration = 0.30f;
        public int staggerTicks = 120;
        public HediffDef dazeHediff;
        public int dazeDurationTicks = 240;
        public float buildingShockRadius = 1.5f;
        public float buildingShockDamage = 24f;
    }

    /// <summary>
    /// Active-matter melee damage worker for Rukaya_SledgeHammer.
    /// On a landed hammer blow, emits a hostile-only kinetic shockwave around the impact cell
    /// that batters, staggers, and briefly dazes nearby hostile pawns while rattling adjacent
    /// enemy cover/structures.
    /// </summary>
    public class DamageWorker_RukayaShockwaveHammer : DamageWorker_Blunt
    {
        private static bool inShockwave;

        public override DamageResult Apply(DamageInfo dinfo, Thing victim)
        {
            Map map = victim?.Map;
            IntVec3 impactCell = victim != null ? victim.Position : IntVec3.Invalid;
            Vector3 impactPos = victim != null ? victim.TrueCenter() : Vector3.zero;

            DamageResult result = base.Apply(dinfo, victim);

            if (inShockwave || map == null || !impactCell.IsValid || !impactCell.InBounds(map))
            {
                return result;
            }

            if (result.totalDamageDealt <= 0f && !result.deflected)
            {
                return result;
            }

            inShockwave = true;
            try
            {
                this.TriggerShockwave(dinfo, victim, map, impactCell, impactPos);
            }
            finally
            {
                inShockwave = false;
            }

            return result;
        }

        private void TriggerShockwave(DamageInfo dinfo, Thing primaryVictim, Map map, IntVec3 impactCell, Vector3 impactPos)
        {
            RukayaShockwaveDamageExtension ext = this.def.GetModExtension<RukayaShockwaveDamageExtension>()
                ?? new RukayaShockwaveDamageExtension();

            // Shockwave visuals
            FleckMaker.Static(impactPos, map, FleckDefOf.ExplosionFlash, 1.9f);
            FleckMaker.ThrowMicroSparks(impactPos, map);
            for (int i = 0; i < 6; i++)
            {
                Vector3 offset = Vector3Utility.HorizontalVectorFromAngle(i * 60f + Rand.Range(-15f, 15f)) * 0.85f;
                Vector3 puffPos = impactPos + offset;
                if (puffPos.InBounds(map))
                {
                    FleckMaker.ThrowDustPuffThick(puffPos, map, 1.15f, new Color(0.82f, 0.82f, 0.85f, 0.65f));
                }
            }

            Pawn attackerPawn = dinfo.Instigator as Pawn;
            Faction attackerFaction = dinfo.Instigator?.Faction;

            if (ext.shockwaveRadius > 0f)
            {
                List<Pawn> targets = new List<Pawn>();
                IReadOnlyList<Pawn> allPawns = map.mapPawns.AllPawnsSpawned;
                for (int i = 0; i < allPawns.Count; i++)
                {
                    Pawn pawn = allPawns[i];
                    if (pawn == null || pawn.Dead || pawn.Destroyed || pawn == attackerPawn || pawn == primaryVictim)
                    {
                        continue;
                    }

                    if (!IsHostile(pawn, attackerPawn, attackerFaction))
                    {
                        continue;
                    }

                    if (pawn.Position.InHorDistOf(impactCell, ext.shockwaveRadius))
                    {
                        targets.Add(pawn);
                    }
                }

                for (int i = 0; i < targets.Count; i++)
                {
                    Pawn target = targets[i];
                    if (target.Dead || target.Destroyed)
                    {
                        continue;
                    }

                    if (ext.shockwaveDamage > 0f)
                    {
                        DamageInfo waveInfo = new DamageInfo(
                            DamageDefOf.Blunt,
                            ext.shockwaveDamage,
                            ext.shockwaveArmorPenetration,
                            -1f,
                            dinfo.Instigator,
                            null,
                            dinfo.Weapon,
                            DamageInfo.SourceCategory.ThingOrUnknown,
                            target);
                        target.TakeDamage(waveInfo);
                    }

                    if (target.Dead || target.Destroyed)
                    {
                        continue;
                    }

                    if (ext.staggerTicks > 0 && target.stances?.stagger != null)
                    {
                        target.stances.stagger.StaggerFor(ext.staggerTicks);
                    }

                    if (ext.dazeHediff != null && target.health != null)
                    {
                        Hediff existing = target.health.hediffSet?.GetFirstHediffOfDef(ext.dazeHediff);
                        if (existing == null)
                        {
                            existing = HediffMaker.MakeHediff(ext.dazeHediff, target);
                            target.health.AddHediff(existing);
                        }

                        HediffComp_Disappears disappears = existing.TryGetComp<HediffComp_Disappears>();
                        if (disappears != null && ext.dazeDurationTicks > 0)
                        {
                            disappears.ticksToDisappear = Mathf.Max(disappears.ticksToDisappear, ext.dazeDurationTicks);
                        }
                    }
                }
            }

            // Light structural shock to adjacent enemy cover/walls without breaking friendly colony buildings.
            if (ext.buildingShockRadius > 0f && ext.buildingShockDamage > 0f)
            {
                foreach (IntVec3 cell in GenRadial.RadialCellsAround(impactCell, ext.buildingShockRadius, true))
                {
                    if (!cell.InBounds(map))
                    {
                        continue;
                    }

                    Building edifice = cell.GetEdifice(map);
                    if (edifice == null || edifice == primaryVictim || edifice.Destroyed || !edifice.def.useHitPoints)
                    {
                        continue;
                    }

                    if (attackerFaction != null && edifice.Faction == attackerFaction)
                    {
                        continue;
                    }

                    if (attackerPawn != null && edifice.Faction != null && !attackerPawn.HostileTo(edifice.Faction))
                    {
                        continue;
                    }

                    DamageInfo structInfo = new DamageInfo(
                        DamageDefOf.Blunt,
                        ext.buildingShockDamage,
                        0.4f,
                        -1f,
                        dinfo.Instigator,
                        null,
                        dinfo.Weapon,
                        DamageInfo.SourceCategory.ThingOrUnknown,
                        edifice);
                    edifice.TakeDamage(structInfo);
                }
            }
        }

        private static bool IsHostile(Pawn target, Pawn attackerPawn, Faction attackerFaction)
        {
            if (attackerPawn != null)
            {
                return attackerPawn.HostileTo(target);
            }

            return attackerFaction != null && target.Faction != null && attackerFaction.HostileTo(target.Faction);
        }
    }
}
