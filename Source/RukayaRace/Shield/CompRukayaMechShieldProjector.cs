using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RukayaRace.Shield
{
    /// <summary>
    /// 卢卡娅护盾型机械体核心组件：
    /// - 最多同时向周围 maxLinks（默认 10）名友军（人类与机械体均可，不含护盾车自身）投射独立可向外射击的护盾；
    /// - 总回盾功率由当前总链接人数平分；
    /// - 个体护盾被常规火力打爆或单独吃 EMP 时仅断开该目标并进入独立冷却；
    /// - 本体吃 EMP 时进入瘫痪冷却并立即断开全部连线友军护盾，但不对连线友军施加 EMP 伤害或眩晕。
    /// </summary>
    public class CompRukayaMechShieldProjector : ThingComp
    {
        private static readonly List<Pawn> TmpCandidates = new List<Pawn>();
        private static readonly HashSet<ThingDef> CachedShieldProjectorDefs = new HashSet<ThingDef>();
        private static bool shieldProjectorDefsInitialized;

        private List<ShieldLinkState> links = new List<ShieldLinkState>();
        private int empCooldownTicks;
        private bool dormancyCached;
        private CompCanBeDormant cachedDormancy;

        public CompProperties_RukayaMechShieldProjector Props => (CompProperties_RukayaMechShieldProjector)this.props;

        public List<ShieldLinkState> Links => this.links;

        public int ActiveLinkCount => this.links.Count;

        public int EmpCooldownTicksLeft => this.empCooldownTicks;

        public float CurrentPerTargetRechargePerSecond
        {
            get
            {
                if (!this.CanOperate())
                {
                    return 0f;
                }

                int divisor = Mathf.Max(1, this.links.Count);
                return Mathf.Min(this.Props.maxSingleRechargePerSecond, this.Props.totalRechargePerSecond / divisor);
            }
        }

        public static bool IsShieldProjectorDef(ThingDef def)
        {
            if (def == null)
            {
                return false;
            }

            if (!shieldProjectorDefsInitialized)
            {
                shieldProjectorDefsInitialized = true;
                List<ThingDef> allDefs = DefDatabase<ThingDef>.AllDefsListForReading;
                for (int i = 0; i < allDefs.Count; i++)
                {
                    if (allDefs[i].HasComp(typeof(CompRukayaMechShieldProjector)))
                    {
                        CachedShieldProjectorDefs.Add(allDefs[i]);
                    }
                }
            }

            return CachedShieldProjectorDefs.Contains(def);
        }

        public static bool IsShieldProjectorPawn(Pawn pawn)
        {
            return pawn != null && IsShieldProjectorDef(pawn.def);
        }

        public bool CanOperate()
        {
            Pawn host = this.parent as Pawn;
            if (host == null || !host.Spawned || host.Dead || host.Destroyed || host.Downed || host.Faction == null)
            {
                return false;
            }

            if (this.empCooldownTicks > 0)
            {
                return false;
            }

            if (this.Props.requireAwake && !host.Awake())
            {
                return false;
            }

            if (host.InMentalState || host.MentalStateDef != null)
            {
                return false;
            }

            if (host.IsCharging() || host.IsSelfShutdown())
            {
                return false;
            }

            if (!this.dormancyCached)
            {
                this.dormancyCached = true;
                this.cachedDormancy = host.TryGetComp<CompCanBeDormant>();
            }

            if (this.cachedDormancy != null && !this.cachedDormancy.Awake)
            {
                return false;
            }

            if (host.stances?.stunner?.Stunned == true)
            {
                return false;
            }

            if (this.Props.requireEnergy && host.needs?.energy != null
                && host.needs.energy.CurLevelPercentage <= this.Props.minEnergyPercent)
            {
                return false;
            }

            return true;
        }

        public Vector3 GetEmitterWorldPos()
        {
            Pawn host = this.parent as Pawn;
            if (host == null)
            {
                return Vector3.zero;
            }

            Vector3 pos = host.Drawer.DrawPos;
            Rot4 rot = host.Rotation;
            if (rot == Rot4.South)
            {
                pos += new Vector3(0f, 0f, 0.88f);
            }
            else if (rot == Rot4.North)
            {
                pos += new Vector3(0f, 0f, 0.01f);
            }
            else if (rot == Rot4.East)
            {
                pos += new Vector3(-0.46f, 0f, 0.38f);
            }
            else
            {
                pos += new Vector3(0.46f, 0f, 0.38f);
            }

            return pos;
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            Map map = this.parent?.MapHeld;
            if (map == null)
            {
                return;
            }

            MapComponent_RukayaShieldNetwork network = map.GetComponent<MapComponent_RukayaShieldNetwork>();
            if (network == null)
            {
                return;
            }

            network.RegisterProjector(this);
            this.RebuildNetworkRegistrations(network);
        }

        public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
        {
            base.PostDeSpawn(map, mode);
            this.CollapseAllLinks(map, isEmpCollapse: false, spawnBreakVfx: false, applyGraceCooldown: false);
            map?.GetComponent<MapComponent_RukayaShieldNetwork>()?.UnregisterProjector(this);
        }

        public override void Notify_Killed(Map prevMap, DamageInfo? dinfo = null)
        {
            base.Notify_Killed(prevMap, dinfo);
            this.CollapseAllLinks(prevMap, isEmpCollapse: false, spawnBreakVfx: true, applyGraceCooldown: true);
            prevMap?.GetComponent<MapComponent_RukayaShieldNetwork>()?.UnregisterProjector(this);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref this.empCooldownTicks, "empCooldownTicks", 0);
            Scribe_Collections.Look(ref this.links, "links", LookMode.Deep);
            if (this.links == null)
            {
                this.links = new List<ShieldLinkState>();
            }
        }

        public override void CompTickInterval(int delta)
        {
            base.CompTickInterval(delta);
            Pawn host = this.parent as Pawn;
            if (host == null || !host.Spawned)
            {
                return;
            }

            Map map = host.MapHeld;
            if (map == null)
            {
                return;
            }

            if (this.empCooldownTicks > 0)
            {
                this.empCooldownTicks = Mathf.Max(0, this.empCooldownTicks - delta);
            }

            if (!this.CanOperate())
            {
                if (this.links.Count > 0)
                {
                    this.CollapseAllLinks(map, isEmpCollapse: false, spawnBreakVfx: true, applyGraceCooldown: true);
                }

                return;
            }

            MapComponent_RukayaShieldNetwork network = map.GetComponent<MapComponent_RukayaShieldNetwork>();
            if (network == null)
            {
                return;
            }

            network.RegisterProjector(this);

            // 1. 按当前总链接人数分摊回盾速度
            if (this.links.Count > 0)
            {
                float gain = this.CurrentPerTargetRechargePerSecond * (delta / 60f);
                for (int i = 0; i < this.links.Count; i++)
                {
                    ShieldLinkState slot = this.links[i];
                    if (slot != null && slot.currentShield < slot.maxShield)
                    {
                        slot.currentShield = Mathf.Min(slot.maxShield, slot.currentShield + gain);
                    }
                }
            }

            // 2. 周期扫描维护连线与优先级
            int interval = Mathf.Max(1, this.Props.scanIntervalTicks);
            if (host.IsHashIntervalTick(interval, delta))
            {
                this.PruneInvalidLinks(host, map, network);
                this.AcquireNewLinks(host, map, network);
            }
        }

        public override void PostPreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
        {
            base.PostPreApplyDamage(ref dinfo, out absorbed);
            if (dinfo.Def == DamageDefOf.EMP)
            {
                this.OnHostEmpHit();
            }
        }

        private void OnHostEmpHit()
        {
            Pawn host = this.parent as Pawn;
            Map map = host?.MapHeld;
            this.empCooldownTicks = Mathf.Max(this.empCooldownTicks, this.Props.hostEmpCooldownTicks);

            if (host != null && host.Spawned && map != null)
            {
                EffecterDefOf.Shield_Break.SpawnAttached(host, map, 2.6f);
                FleckMaker.Static(host.TrueCenter(), map, FleckDefOf.ExplosionFlash, 10f);
            }

            // 本体吃 EMP：全体连线友军立即掉盾，但绝不给友军施加任何 EMP 伤害或眩晕！
            this.CollapseAllLinks(map, isEmpCollapse: true, spawnBreakVfx: true, applyGraceCooldown: true);
        }

        /// <summary>
        /// 处理被本护盾机械体链接的友军受击逻辑。
        /// - 单体吃 EMP：仅单体掉盾并进入独立失稳冷却（absorbed = false，EMP 正常结算）。
        /// - 远程 / 爆炸伤害：整发吸收（破盾那击同样吸收不溢出），破盾后仅单体进入破盾重组冷却。
        /// </summary>
        public void TryAbsorbDamageForLinkedPawn(Pawn target, ShieldLinkState slot, ref DamageInfo dinfo, out bool absorbed)
        {
            absorbed = false;
            if (target == null || slot == null || dinfo.Def == null || !this.CanOperate())
            {
                return;
            }

            if (dinfo.Def == DamageDefOf.EMP)
            {
                this.BreakSingleTargetShield(target, slot, isEmp: true);
                return;
            }

            if (dinfo.Def.ignoreShields || (!dinfo.Def.isRanged && !dinfo.Def.isExplosive))
            {
                return;
            }

            if (dinfo.Amount <= 0f)
            {
                return;
            }

            slot.currentShield -= dinfo.Amount;
            slot.lastHitTick = Find.TickManager.TicksGame;
            slot.lastKeepDisplayTick = slot.lastHitTick;
            slot.impactAngleVect = Vector3Utility.HorizontalVectorFromAngle(dinfo.Angle);
            absorbed = true;

            if (slot.currentShield <= 0f)
            {
                this.BreakSingleTargetShield(target, slot, isEmp: false);
            }
            else
            {
                this.SpawnAbsorbVfx(target, dinfo);
            }
        }

        private void SpawnAbsorbVfx(Pawn target, DamageInfo dinfo)
        {
            if (target == null || !target.Spawned || target.Map == null)
            {
                return;
            }

            SoundDefOf.EnergyShield_AbsorbDamage.PlayOneShot(new TargetInfo(target.Position, target.Map));
            Vector3 angleVec = Vector3Utility.HorizontalVectorFromAngle(dinfo.Angle);
            Vector3 loc = target.TrueCenter() + angleVec.RotatedBy(180f) * 0.5f;
            float size = Mathf.Min(10f, 2f + dinfo.Amount / 10f);
            FleckMaker.Static(loc, target.Map, FleckDefOf.ExplosionFlash, size);
            int puffs = Mathf.Min(6, (int)size);
            for (int i = 0; i < puffs; i++)
            {
                FleckMaker.ThrowDustPuff(loc, target.Map, Rand.Range(0.8f, 1.2f));
            }
        }

        private void BreakSingleTargetShield(Pawn target, ShieldLinkState slot, bool isEmp)
        {
            Map map = target?.MapHeld ?? this.parent?.MapHeld;
            MapComponent_RukayaShieldNetwork network = map?.GetComponent<MapComponent_RukayaShieldNetwork>();

            if (target != null && target.Spawned && target.Map != null)
            {
                float scale = Mathf.Clamp(1.22f + (target.BodySize - 1f) * 0.65f, 1.15f, 3.1f);
                EffecterDefOf.Shield_Break.SpawnAttached(target, target.Map, scale);
                FleckMaker.Static(target.TrueCenter(), target.Map, FleckDefOf.ExplosionFlash, 10f);
                if (network != null && this.parent is Pawn host && host.Spawned && host.MapHeld == target.Map)
                {
                    Color flashColor = isEmp ? new Color(0.68f, 0.55f, 1f, 1f) : this.Props.shieldColor;
                    network.AddCollapseFlash(this.GetEmitterWorldPos(), target.Drawer.DrawPos, flashColor, 18);
                }
            }

            this.RemoveLinkInternal(target, slot, network);

            if (target != null && !target.Dead && target.health != null)
            {
                if (isEmp)
                {
                    ApplyTimedHediff(target, this.Props.empDisruptedHediff, this.Props.targetEmpCooldownTicks);
                }
                else
                {
                    ApplyTimedHediff(target, this.Props.brokenCooldownHediff, this.Props.targetBreakCooldownTicks);
                }
            }
        }

        private void CollapseAllLinks(Map map, bool isEmpCollapse, bool spawnBreakVfx, bool applyGraceCooldown)
        {
            if (this.links == null || this.links.Count == 0)
            {
                return;
            }

            MapComponent_RukayaShieldNetwork network = map?.GetComponent<MapComponent_RukayaShieldNetwork>();
            Vector3 hostOrigin = (this.parent is Pawn host && host.Spawned) ? this.GetEmitterWorldPos() : Vector3.zero;
            bool hasHostOrigin = this.parent is Pawn h && h.Spawned && h.MapHeld == map;
            Color flashColor = isEmpCollapse ? new Color(0.62f, 0.72f, 1f, 1f) : this.Props.shieldColor;

            for (int i = this.links.Count - 1; i >= 0; i--)
            {
                ShieldLinkState slot = this.links[i];
                Pawn target = slot?.target;
                if (target != null)
                {
                    if (spawnBreakVfx && target.Spawned && target.Map != null)
                    {
                        float scale = Mathf.Clamp(1.22f + (target.BodySize - 1f) * 0.65f, 1.15f, 3.1f);
                        EffecterDefOf.Shield_Break.SpawnAttached(target, target.Map, scale);
                        if (hasHostOrigin && network != null && target.Map == map)
                        {
                            network.AddCollapseFlash(hostOrigin, target.Drawer.DrawPos, flashColor, 22);
                        }
                    }

                    network?.UnregisterLink(target, this);
                    this.RemoveProjectedHediff(target);

                    if (applyGraceCooldown && !target.Dead && target.health != null && this.Props.hostCollapseGraceCooldownTicks > 0)
                    {
                        ApplyTimedHediff(target, this.Props.brokenCooldownHediff, this.Props.hostCollapseGraceCooldownTicks);
                    }
                }
            }

            this.links.Clear();
        }

        private void PruneInvalidLinks(Pawn host, Map map, MapComponent_RukayaShieldNetwork network)
        {
            float rangeSq = this.Props.shieldRange * this.Props.shieldRange;
            IntVec3 hostPos = host.PositionHeld;

            for (int i = this.links.Count - 1; i >= 0; i--)
            {
                ShieldLinkState slot = this.links[i];
                Pawn target = slot?.target;
                if (!this.IsStillValidLinkedTarget(host, target, map, hostPos, rangeSq))
                {
                    this.RemoveLinkInternal(target, slot, network);
                }
                else
                {
                    this.EnsureProjectedHediff(target);
                }
            }
        }

        private void AcquireNewLinks(Pawn host, Map map, MapComponent_RukayaShieldNetwork network)
        {
            int maxLinks = Mathf.Max(0, this.Props.maxLinks);
            if (this.links.Count >= maxLinks)
            {
                return;
            }

            float rangeSq = this.Props.shieldRange * this.Props.shieldRange;
            IntVec3 hostPos = host.PositionHeld;
            IReadOnlyList<Pawn> allPawns = map.mapPawns.AllPawnsSpawned;

            TmpCandidates.Clear();
            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn candidate = allPawns[i];
                if (this.IsEligibleNewTarget(host, candidate, hostPos, rangeSq, network))
                {
                    TmpCandidates.Add(candidate);
                }
            }

            if (TmpCandidates.Count == 0)
            {
                return;
            }

            int slotsNeeded = maxLinks - this.links.Count;
            if (TmpCandidates.Count > slotsNeeded)
            {
                TmpCandidates.Sort((a, b) => CompareCandidatePriority(hostPos, a, b));
            }

            int count = Mathf.Min(slotsNeeded, TmpCandidates.Count);
            for (int i = 0; i < count; i++)
            {
                Pawn target = TmpCandidates[i];
                float maxShield = this.GetShieldMaxFor(target);
                float initialShield = Mathf.Clamp(maxShield * this.Props.initialShieldFraction, 1f, maxShield);
                ShieldLinkState slot = new ShieldLinkState(target, initialShield, maxShield);
                this.links.Add(slot);
                network.RegisterLink(target, this, slot);
                this.EnsureProjectedHediff(target);
            }

            TmpCandidates.Clear();
        }

        private static int CompareCandidatePriority(IntVec3 hostPos, Pawn a, Pawn b)
        {
            int tierA = GetPriorityTier(a);
            int tierB = GetPriorityTier(b);
            if (tierA != tierB)
            {
                return tierB.CompareTo(tierA);
            }

            float distA = hostPos.DistanceToSquared(a.PositionHeld);
            float distB = hostPos.DistanceToSquared(b.PositionHeld);
            return distA.CompareTo(distB);
        }

        private static int GetPriorityTier(Pawn pawn)
        {
            if (pawn.Drafted)
            {
                return 3;
            }

            if (pawn.RaceProps.Humanlike || pawn.RaceProps.IsMechanoid)
            {
                return 2;
            }

            return 1;
        }

        private bool IsStillValidLinkedTarget(Pawn host, Pawn target, Map map, IntVec3 hostPos, float rangeSq)
        {
            if (target == null || target == host || !target.Spawned || target.Dead || target.Destroyed || target.Downed
                || target.MapHeld != map || target.health == null)
            {
                return false;
            }

            if (IsShieldProjectorPawn(target))
            {
                return false;
            }

            if (!IsFriendlyUnit(host, target))
            {
                return false;
            }

            if (target.InMentalState || target.MentalStateDef != null)
            {
                return false;
            }

            if (this.HasShieldCooldown(target))
            {
                return false;
            }

            return hostPos.DistanceToSquared(target.PositionHeld) <= rangeSq;
        }

        private bool IsEligibleNewTarget(
            Pawn host,
            Pawn candidate,
            IntVec3 hostPos,
            float rangeSq,
            MapComponent_RukayaShieldNetwork network)
        {
            if (candidate == null || candidate == host || !candidate.Spawned || candidate.Dead || candidate.Destroyed
                || candidate.Downed || candidate.health == null)
            {
                return false;
            }

            if (hostPos.DistanceToSquared(candidate.PositionHeld) > rangeSq)
            {
                return false;
            }

            // 护盾车本体不可给自己或其他护盾车套盾
            if (IsShieldProjectorPawn(candidate))
            {
                return false;
            }

            if (!IsFriendlyUnit(host, candidate))
            {
                return false;
            }

            if (candidate.InMentalState || candidate.MentalStateDef != null)
            {
                return false;
            }

            if (network.IsLinked(candidate))
            {
                return false;
            }

            if (this.HasShieldCooldown(candidate))
            {
                return false;
            }

            return true;
        }

        private static bool IsFriendlyUnit(Pawn host, Pawn other)
        {
            if (other.Faction == null || host.Faction == null)
            {
                return false;
            }

            return other.Faction == host.Faction
                || other.Faction.RelationKindWith(host.Faction) == FactionRelationKind.Ally;
        }

        private bool HasShieldCooldown(Pawn pawn)
        {
            if (pawn?.health?.hediffSet == null)
            {
                return false;
            }

            if (this.Props.empDisruptedHediff != null && pawn.health.hediffSet.HasHediff(this.Props.empDisruptedHediff))
            {
                return true;
            }

            if (this.Props.brokenCooldownHediff != null && pawn.health.hediffSet.HasHediff(this.Props.brokenCooldownHediff))
            {
                return true;
            }

            return false;
        }

        private float GetShieldMaxFor(Pawn target)
        {
            if (target != null && target.BodySize >= this.Props.largeUnitBodySizeThreshold)
            {
                return this.Props.largeUnitShieldMax;
            }

            return this.Props.baseShieldMax;
        }

        private void RemoveLinkInternal(Pawn target, ShieldLinkState slot, MapComponent_RukayaShieldNetwork network)
        {
            if (slot != null)
            {
                this.links.Remove(slot);
            }

            if (target != null)
            {
                network?.UnregisterLink(target, this);
                this.RemoveProjectedHediff(target);
            }
        }

        private void RebuildNetworkRegistrations(MapComponent_RukayaShieldNetwork network)
        {
            Pawn host = this.parent as Pawn;
            Map map = host?.MapHeld;
            if (host == null || map == null || network == null)
            {
                return;
            }

            float rangeSq = this.Props.shieldRange * this.Props.shieldRange;
            IntVec3 hostPos = host.PositionHeld;

            for (int i = this.links.Count - 1; i >= 0; i--)
            {
                ShieldLinkState slot = this.links[i];
                Pawn target = slot?.target;
                if (!this.CanOperate()
                    || !this.IsStillValidLinkedTarget(host, target, map, hostPos, rangeSq)
                    || network.IsLinked(target))
                {
                    this.links.RemoveAt(i);
                    if (target != null)
                    {
                        this.RemoveProjectedHediff(target);
                    }

                    continue;
                }

                network.RegisterLink(target, this, slot);
                this.EnsureProjectedHediff(target);
            }
        }

        private void EnsureProjectedHediff(Pawn target)
        {
            HediffDef def = this.Props.projectedHediff;
            if (def == null || target?.health?.hediffSet == null || target.Dead)
            {
                return;
            }

            if (target.health.hediffSet.GetFirstHediffOfDef(def) == null)
            {
                Hediff hediff = HediffMaker.MakeHediff(def, target);
                target.health.AddHediff(hediff);
            }
        }

        private void RemoveProjectedHediff(Pawn target)
        {
            HediffDef def = this.Props.projectedHediff;
            if (def == null || target?.health?.hediffSet == null)
            {
                return;
            }

            Hediff hediff = target.health.hediffSet.GetFirstHediffOfDef(def);
            if (hediff != null)
            {
                target.health.RemoveHediff(hediff);
            }
        }

        private static void ApplyTimedHediff(Pawn target, HediffDef def, int durationTicks)
        {
            if (target == null || def == null || target.health == null || durationTicks <= 0)
            {
                return;
            }

            Hediff hediff = target.health.hediffSet.GetFirstHediffOfDef(def);
            if (hediff == null)
            {
                hediff = HediffMaker.MakeHediff(def, target);
                target.health.AddHediff(hediff);
            }

            HediffComp_Disappears disappears = hediff.TryGetComp<HediffComp_Disappears>();
            if (disappears != null && disappears.ticksToDisappear < durationTicks)
            {
                disappears.ticksToDisappear = durationTicks;
            }
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            foreach (Gizmo gizmo in base.CompGetGizmosExtra())
            {
                yield return gizmo;
            }

            Pawn host = this.parent as Pawn;
            if (host != null && Find.Selector.SingleSelectedThing == host
                && (host.Faction == Faction.OfPlayer || host.RaceProps.IsMechanoid))
            {
                yield return new Gizmo_RukayaMechShieldStatus(this);
            }
        }

        public override string CompInspectStringExtra()
        {
            if (this.empCooldownTicks > 0)
            {
                return "Rukaya_ShieldProjectorInspectEmp".Translate(this.empCooldownTicks.ToStringSecondsFromTicks("0.0"));
            }

            if (!this.CanOperate())
            {
                return "Rukaya_ShieldProjectorInspectOffline".Translate();
            }

            return "Rukaya_ShieldProjectorInspectActive".Translate(
                this.links.Count,
                this.Props.maxLinks,
                this.CurrentPerTargetRechargePerSecond.ToString("0.0"));
        }

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            Pawn host = this.parent as Pawn;
            if (host == null || !host.Spawned)
            {
                return;
            }

            Color ringColor = this.CanOperate()
                ? new Color(this.Props.shieldColor.r, this.Props.shieldColor.g, this.Props.shieldColor.b, 0.85f)
                : new Color(0.55f, 0.45f, 0.65f, 0.55f);
            GenDraw.DrawRadiusRing(host.Position, this.Props.shieldRange, ringColor);
        }
    }
}
