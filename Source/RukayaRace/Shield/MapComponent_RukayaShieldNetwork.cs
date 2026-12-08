using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RukayaRace.Shield
{
    /// <summary>
    /// 地图级护盾投射网络索引与统一渲染器。
    /// - 维护 Pawn -> (宿主, 单盾槽位) 的 O(1) 映射，供 PreApplyDamage 快速判定。
    /// - 统一在 MapComponentUpdate 中绘制能量连线与单兵护盾气泡，避免宿主移出视野边缘时友军护盾被剔除。
    /// - 本体吃 EMP 崩解时仅播放纯视觉断链残影，不对连线友军施加任何 EMP 效果。
    /// </summary>
    [StaticConstructorOnStartup]
    public class MapComponent_RukayaShieldNetwork : MapComponent
    {
        private struct LinkHandle
        {
            public CompRukayaMechShieldProjector host;
            public ShieldLinkState slot;
        }

        private struct CollapseFlash
        {
            public Vector3 start;
            public Vector3 end;
            public Color color;
            public int startTick;
            public int durationTicks;
        }

        private const string BeamTexPath = "Rukaya/FX/LaserBeam";
        private const string BubbleTexPath = "Other/ShieldBubble";

        private static readonly MaterialPropertyBlock MatPropertyBlock = new MaterialPropertyBlock();
        private static Material beamMat;
        private static Material bubbleMat;

        private readonly List<CompRukayaMechShieldProjector> projectors = new List<CompRukayaMechShieldProjector>();
        private readonly Dictionary<Pawn, LinkHandle> activeLinks = new Dictionary<Pawn, LinkHandle>();
        private readonly List<CollapseFlash> collapseFlashes = new List<CollapseFlash>();

        public MapComponent_RukayaShieldNetwork(Map map)
            : base(map)
        {
        }

        public bool HasActiveLinks => this.activeLinks.Count > 0;

        public void RegisterProjector(CompRukayaMechShieldProjector projector)
        {
            if (projector != null && !this.projectors.Contains(projector))
            {
                this.projectors.Add(projector);
            }
        }

        public void UnregisterProjector(CompRukayaMechShieldProjector projector)
        {
            if (projector == null)
            {
                return;
            }

            this.projectors.Remove(projector);
            if (this.activeLinks.Count == 0)
            {
                return;
            }

            List<Pawn> toRemove = null;
            foreach (KeyValuePair<Pawn, LinkHandle> kv in this.activeLinks)
            {
                if (kv.Value.host == projector)
                {
                    if (toRemove == null)
                    {
                        toRemove = new List<Pawn>();
                    }

                    toRemove.Add(kv.Key);
                }
            }

            if (toRemove != null)
            {
                for (int i = 0; i < toRemove.Count; i++)
                {
                    this.activeLinks.Remove(toRemove[i]);
                }
            }
        }

        public bool IsLinked(Pawn pawn)
        {
            return pawn != null && this.activeLinks.ContainsKey(pawn);
        }

        public bool TryGetActiveLink(Pawn pawn, out CompRukayaMechShieldProjector host, out ShieldLinkState slot)
        {
            if (pawn != null && this.activeLinks.TryGetValue(pawn, out LinkHandle handle)
                && handle.host != null && handle.slot != null)
            {
                host = handle.host;
                slot = handle.slot;
                return true;
            }

            host = null;
            slot = null;
            return false;
        }

        public void RegisterLink(Pawn target, CompRukayaMechShieldProjector host, ShieldLinkState slot)
        {
            if (target == null || host == null || slot == null)
            {
                return;
            }

            this.activeLinks[target] = new LinkHandle
            {
                host = host,
                slot = slot
            };
        }

        public void UnregisterLink(Pawn target, CompRukayaMechShieldProjector host)
        {
            if (target == null)
            {
                return;
            }

            if (this.activeLinks.TryGetValue(target, out LinkHandle existing) && existing.host == host)
            {
                this.activeLinks.Remove(target);
            }
        }

        public void AddCollapseFlash(Vector3 start, Vector3 end, Color color, int durationTicks = 22)
        {
            this.collapseFlashes.Add(new CollapseFlash
            {
                start = start,
                end = end,
                color = color,
                startTick = Find.TickManager.TicksGame,
                durationTicks = Mathf.Max(1, durationTicks)
            });
        }

        public override void MapComponentUpdate()
        {
            base.MapComponentUpdate();
            if (this.map != Find.CurrentMap)
            {
                return;
            }

            if (this.projectors.Count == 0 && this.collapseFlashes.Count == 0)
            {
                return;
            }

            int now = Find.TickManager.TicksGame;
            CellRect viewRect = Find.CameraDriver.CurrentViewRect.ExpandedBy(3);

            this.DrawCollapseFlashes(now, viewRect);
            this.DrawActiveProjectors(now, viewRect);
        }

        private void DrawActiveProjectors(int now, CellRect viewRect)
        {
            float beamY = AltitudeLayer.MoteOverhead.AltitudeFor() - 0.04f;
            float bubbleY = AltitudeLayer.MoteOverhead.AltitudeFor();

            for (int i = this.projectors.Count - 1; i >= 0; i--)
            {
                CompRukayaMechShieldProjector projector = this.projectors[i];
                Pawn host = projector?.parent as Pawn;
                if (host == null || !host.Spawned || host.Dead || host.Destroyed || host.MapHeld != this.map)
                {
                    this.projectors.RemoveAt(i);
                    continue;
                }

                List<ShieldLinkState> links = projector.Links;
                if (links == null || links.Count == 0)
                {
                    continue;
                }

                bool hostSelected = Find.Selector.IsSelected(host);
                bool hostCombat = host.Drafted || (host.Faction != null && host.Faction.HostileTo(Faction.OfPlayer));
                Vector3 hostAnchor = projector.GetEmitterWorldPos();
                hostAnchor.y = beamY;
                bool hostInView = viewRect.Contains(host.Position);
                Color baseColor = projector.Props.shieldColor;

                for (int j = 0; j < links.Count; j++)
                {
                    ShieldLinkState slot = links[j];
                    Pawn target = slot?.target;
                    if (target == null || !target.Spawned || target.Dead || target.Destroyed || target.MapHeld != this.map)
                    {
                        continue;
                    }

                    int ticksSinceHit = now - slot.lastHitTick;
                    bool hitPulse = ticksSinceHit >= 0 && ticksSinceHit < 22;
                    bool recentlyActive = now < slot.lastKeepDisplayTick + 600;
                    bool targetSelected = Find.Selector.IsSelected(target);
                    bool combatVisible = hostSelected
                        || targetSelected
                        || hostCombat
                        || target.Drafted
                        || target.InAggroMentalState
                        || (target.Faction != null && target.Faction.HostileTo(Faction.OfPlayer) && !target.IsPrisoner)
                        || recentlyActive;

                    if (!combatVisible)
                    {
                        continue;
                    }

                    bool targetInView = viewRect.Contains(target.Position);
                    if (!hostInView && !targetInView)
                    {
                        continue;
                    }

                    Vector3 targetPos = target.Drawer.DrawPos;
                    Vector3 targetBeamEnd = targetPos;
                    targetBeamEnd.y = beamY;

                    // 1. 宿主到友军的视觉能量连接线（脱战隐藏，交战柔光细线，受击高亮脉冲）
                    float beamAlpha;
                    float beamWidth;
                    if (hitPulse)
                    {
                        float pulse = 1f - ticksSinceHit / 22f;
                        beamAlpha = Mathf.Lerp(0.35f, 0.9f, pulse);
                        beamWidth = Mathf.Lerp(0.14f, 0.30f, pulse);
                    }
                    else if (hostSelected || targetSelected)
                    {
                        beamAlpha = 0.36f + 0.06f * Mathf.Sin(Time.realtimeSinceStartup * 4f + j);
                        beamWidth = 0.14f;
                    }
                    else
                    {
                        beamAlpha = 0.18f + 0.04f * Mathf.Sin(Time.realtimeSinceStartup * 3f + j);
                        beamWidth = 0.10f;
                    }

                    Color beamColor = new Color(baseColor.r, baseColor.g, baseColor.b, beamAlpha);
                    DrawBeam(hostAnchor, targetBeamEnd, beamWidth, beamColor);

                    if (hitPulse)
                    {
                        float coreAlpha = (1f - ticksSinceHit / 22f) * 0.85f;
                        DrawBeam(hostAnchor, targetBeamEnd, beamWidth * 0.4f, new Color(0.9f, 0.98f, 1f, coreAlpha));
                    }

                    // 2. 友军个人护盾气泡
                    if (targetInView)
                    {
                        DrawTargetBubble(target, slot, targetPos, bubbleY, baseColor, ticksSinceHit, hitPulse, hostSelected || targetSelected);
                    }
                }
            }
        }

        private void DrawCollapseFlashes(int now, CellRect viewRect)
        {
            if (this.collapseFlashes.Count == 0)
            {
                return;
            }

            float beamY = AltitudeLayer.MoteOverhead.AltitudeFor() - 0.02f;
            for (int i = this.collapseFlashes.Count - 1; i >= 0; i--)
            {
                CollapseFlash flash = this.collapseFlashes[i];
                int age = now - flash.startTick;
                if (age < 0 || age >= flash.durationTicks)
                {
                    this.collapseFlashes.RemoveAt(i);
                    continue;
                }

                IntVec3 startCell = flash.start.ToIntVec3();
                IntVec3 endCell = flash.end.ToIntVec3();
                if (!viewRect.Contains(startCell) && !viewRect.Contains(endCell))
                {
                    continue;
                }

                float t = 1f - (float)age / flash.durationTicks;
                Vector3 a = flash.start;
                Vector3 b = flash.end;
                a.y = beamY;
                b.y = beamY;

                // 轻度抖动表现出场域失稳崩解（纯视觉，不施加任何 EMP 效果）
                float jitter = (1f - t) * 0.14f;
                Vector3 mid = (a + b) * 0.5f + new Vector3(Rand.Range(-jitter, jitter), 0f, Rand.Range(-jitter, jitter));
                Color c = new Color(flash.color.r, flash.color.g, flash.color.b, t * 0.85f);
                float width = Mathf.Lerp(0.06f, 0.24f, t);
                DrawBeam(a, mid, width, c);
                DrawBeam(mid, b, width, c);
            }
        }

        private static void DrawTargetBubble(
            Pawn target,
            ShieldLinkState slot,
            Vector3 drawPos,
            float bubbleY,
            Color baseColor,
            int ticksSinceHit,
            bool hitPulse,
            bool selected)
        {
            float baseScale = Mathf.Clamp(1.22f + (target.BodySize - 1f) * 0.65f, 1.15f, 3.1f);
            float size = Mathf.Lerp(baseScale * 0.88f, baseScale * 1.08f, slot.FillPercent);
            Vector3 pos = drawPos;
            pos.y = bubbleY;

            if (ticksSinceHit >= 0 && ticksSinceHit < 8)
            {
                float recoil = (8 - ticksSinceHit) / 8f * 0.06f;
                pos += slot.impactAngleVect * recoil;
                size -= recoil;
            }

            float alpha = hitPulse
                ? Mathf.Lerp(0.55f, 0.95f, 1f - ticksSinceHit / 22f)
                : (selected ? 0.62f : 0.42f);

            Color bubbleColor = new Color(baseColor.r, baseColor.g, baseColor.b, alpha);
            float angle = ((target.thingIDNumber * 37) % 360) + Time.realtimeSinceStartup * 18f;
            Matrix4x4 matrix = Matrix4x4.TRS(pos, Quaternion.AngleAxis(angle, Vector3.up), new Vector3(size, 1f, size));

            MatPropertyBlock.SetColor(ShaderPropertyIDs.Color, bubbleColor);
            Graphics.DrawMesh(MeshPool.plane10, matrix, GetBubbleMat(), 0, null, 0, MatPropertyBlock);
        }

        private static void DrawBeam(Vector3 start, Vector3 end, float width, Color color)
        {
            Vector3 delta = end - start;
            delta.y = 0f;
            float length = delta.magnitude;
            if (length < 0.05f || width <= 0.001f || color.a <= 0.005f)
            {
                return;
            }

            Vector3 mid = (start + end) * 0.5f;
            Quaternion rotation = Quaternion.LookRotation(delta / length, Vector3.up);
            Matrix4x4 matrix = Matrix4x4.TRS(mid, rotation, new Vector3(width, 1f, length));

            MatPropertyBlock.SetColor(ShaderPropertyIDs.Color, color);
            Graphics.DrawMesh(MeshPool.plane10, matrix, GetBeamMat(), 0, null, 0, MatPropertyBlock);
        }

        private static Material GetBeamMat()
        {
            if (beamMat == null)
            {
                beamMat = MaterialPool.MatFrom(BeamTexPath, ShaderDatabase.MoteGlow);
            }

            return beamMat;
        }

        private static Material GetBubbleMat()
        {
            if (bubbleMat == null)
            {
                bubbleMat = MaterialPool.MatFrom(BubbleTexPath, ShaderDatabase.Transparent);
            }

            return bubbleMat;
        }
    }
}
