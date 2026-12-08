using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RukayaRace.Shield
{
    /// <summary>
    /// 投射护盾的 O(1) 伤害拦截补丁：
    /// 在 Pawn.PreApplyDamage 入口拦截远程/爆炸伤害（位于服装护盾与基因/血量扣减之前），
    /// 作为外层投射护盾优先承伤，天然支持人类与所有机械体，且不干扰向外射击。
    /// 当目标单独吃 EMP 时仅断开该目标护盾并进入冷却，EMP 伤害继续正常结算。
    /// </summary>
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.PreApplyDamage))]
    public static class Patch_Pawn_PreApplyDamage_RukayaShield
    {
        public static bool Prefix(Pawn __instance, ref DamageInfo dinfo, out bool absorbed)
        {
            absorbed = false;
            if (__instance == null || !__instance.Spawned || __instance.Dead)
            {
                return true;
            }

            Map map = __instance.MapHeld;
            if (map == null)
            {
                return true;
            }

            MapComponent_RukayaShieldNetwork network = map.GetComponent<MapComponent_RukayaShieldNetwork>();
            if (network == null || !network.HasActiveLinks)
            {
                return true;
            }

            if (!network.TryGetActiveLink(__instance, out CompRukayaMechShieldProjector host, out ShieldLinkState slot))
            {
                return true;
            }

            host.TryAbsorbDamageForLinkedPawn(__instance, slot, ref dinfo, out absorbed);
            if (!absorbed)
            {
                return true;
            }

            // 保持受击唤醒与编队受击通知，与原版护盾吸收体验一致
            if (!__instance.Position.Fogged(map))
            {
                __instance.mindState.Active = true;
            }

            __instance.GetLord()?.Notify_PawnDamaged(__instance, dinfo);
            if (dinfo.CheckForJobOverride && __instance.jobs != null)
            {
                __instance.jobs.Notify_DamageTaken(dinfo);
            }

            return false;
        }
    }

    /// <summary>
    /// 无武装护盾机械体的战斗走位 AI：
    /// 护盾机械体因无武装且禁近战，原版 JobGiver_AIFightEnemy 会返回 null。
    /// 本补丁让非征召的 AI 护盾机械体（例如袭击队伍中的护盾车）自动跟随并停留在友军编队后方掩护位置，
    /// 既不会傻站在地图边缘，也不会无脑冲向近战送死。
    /// </summary>
    [HarmonyPatch(typeof(JobGiver_AIFightEnemy), "TryGiveJob")]
    public static class Patch_JobGiver_AIFightEnemy_RukayaShield
    {
        public static void Postfix(Pawn pawn, ref Job __result)
        {
            if (__result != null || pawn == null || !pawn.Spawned || pawn.Drafted || pawn.Downed || pawn.Dead)
            {
                return;
            }

            if (!CompRukayaMechShieldProjector.IsShieldProjectorPawn(pawn))
            {
                return;
            }

            CompRukayaMechShieldProjector projector = pawn.TryGetComp<CompRukayaMechShieldProjector>();
            if (projector == null || pawn.Faction == null || pawn.Map == null)
            {
                return;
            }

            Thing enemy = pawn.mindState?.enemyTarget;
            if (enemy == null || !enemy.Spawned || enemy.Map != pawn.Map)
            {
                return;
            }

            if (!TryComputeEscortCell(pawn, enemy, projector.Props.shieldRange, out IntVec3 escortCell))
            {
                return;
            }

            if (pawn.Position.DistanceToSquared(escortCell) <= 16)
            {
                pawn.pather?.StopDead();
                __result = JobMaker.MakeJob(JobDefOf.Wait_Combat, 60, checkOverrideOnExpiry: true);
                return;
            }

            Job moveJob = JobMaker.MakeJob(JobDefOf.Goto, escortCell);
            moveJob.expiryInterval = 90;
            moveJob.checkOverrideOnExpire = true;
            moveJob.locomotionUrgency = LocomotionUrgency.Jog;
            __result = moveJob;
        }

        private static bool TryComputeEscortCell(Pawn shieldMech, Thing enemy, float shieldRange, out IntVec3 cell)
        {
            cell = IntVec3.Invalid;
            Map map = shieldMech.Map;

            Vector3 sum = Vector3.zero;
            int count = 0;

            Lord lord = shieldMech.GetLord();
            IReadOnlyList<Pawn> pool = lord != null && lord.ownedPawns != null && lord.ownedPawns.Count > 1
                ? (IReadOnlyList<Pawn>)lord.ownedPawns
                : map.mapPawns.AllPawnsSpawned;

            for (int i = 0; i < pool.Count; i++)
            {
                Pawn ally = pool[i];
                if (ally == null || ally == shieldMech || !ally.Spawned || ally.Dead || ally.Downed || ally.Map != map)
                {
                    continue;
                }

                if (ally.Faction != shieldMech.Faction || CompRukayaMechShieldProjector.IsShieldProjectorPawn(ally))
                {
                    continue;
                }

                if (lord == null && shieldMech.Position.DistanceToSquared(ally.Position) > 45 * 45)
                {
                    continue;
                }

                sum += ally.Position.ToVector3();
                count++;
            }

            if (count == 0)
            {
                return false;
            }

            Vector3 centroid = sum / count;
            Vector3 awayFromEnemy = centroid - enemy.Position.ToVector3();
            awayFromEnemy.y = 0f;
            float dist = awayFromEnemy.magnitude;
            float backOffset = Mathf.Min(4.5f, shieldRange * 0.45f);
            Vector3 desired = dist > 0.1f ? centroid + (awayFromEnemy / dist) * backOffset : centroid;
            IntVec3 rawCell = desired.ToIntVec3();
            rawCell.ClampInsideMap(map);

            if (rawCell.WalkableBy(map, shieldMech) && shieldMech.CanReach(rawCell, PathEndMode.OnCell, Danger.Deadly))
            {
                cell = rawCell;
                return true;
            }

            return CellFinder.TryFindRandomCellNear(
                rawCell,
                map,
                4,
                c => c.InBounds(map) && c.WalkableBy(map, shieldMech) && shieldMech.CanReach(c, PathEndMode.OnCell, Danger.Deadly),
                out cell);
        }
    }
}
