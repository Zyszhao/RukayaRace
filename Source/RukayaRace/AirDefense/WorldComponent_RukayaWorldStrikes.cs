using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    public sealed class WorldObjectBombardmentRecord : IExposable
    {
        public int worldObjectId;
        public float currentIntegrity;
        public float maxIntegrity;
        public int lastDamagedTick;
        public int lastRepairTick;

        public void ExposeData()
        {
            Scribe_Values.Look(ref worldObjectId, "worldObjectId", -1);
            Scribe_Values.Look(ref currentIntegrity, "currentIntegrity", 100f);
            Scribe_Values.Look(ref maxIntegrity, "maxIntegrity", 100f);
            Scribe_Values.Look(ref lastDamagedTick, "lastDamagedTick", 0);
            Scribe_Values.Look(ref lastRepairTick, "lastRepairTick", 0);
        }
    }

    public sealed class WorldComponent_RukayaWorldStrikes : WorldComponent
    {
        private const int RepairCheckIntervalTicks = 2500; // 1 in-game hour
        private const int RepairDelayAfterHitTicks = 15000; // 6 in-game hours
        private const float SettlementRepairPerDay = 10f;
        private const int RetaliationCooldownTicks = 4 * GenDate.TicksPerDay;

        private List<WorldObjectBombardmentRecord> records = new List<WorldObjectBombardmentRecord>();
        private Dictionary<int, int> factionRetaliationCooldowns = new Dictionary<int, int>();

        private readonly Dictionary<int, WorldObjectBombardmentRecord> recordLookup = new Dictionary<int, WorldObjectBombardmentRecord>();
        private List<int> tmpCooldownKeys;
        private List<int> tmpCooldownValues;

        public WorldComponent_RukayaWorldStrikes(World world) : base(world)
        {
        }

        public static WorldComponent_RukayaWorldStrikes Instance => Find.World?.GetComponent<WorldComponent_RukayaWorldStrikes>();

        public override void FinalizeInit(bool fromLoad)
        {
            base.FinalizeInit(fromLoad);
            if (!fromLoad || Find.WorldObjects?.DestroyedSettlements == null)
                return;

            // Save-compatibility cleanup: remove orphaned mapless DestroyedSettlement ruins left by earlier world strikes.
            List<DestroyedSettlement> ruins = Find.WorldObjects.DestroyedSettlements;
            for (int i = ruins.Count - 1; i >= 0; i--)
            {
                DestroyedSettlement ds = ruins[i];
                if (ds != null && !ds.Destroyed && !ds.HasMap && ds.questTags.NullOrEmpty())
                    ds.Destroy();
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref records, "rukayaWorldBombardmentRecords", LookMode.Deep);
            Scribe_Collections.Look(ref factionRetaliationCooldowns, "rukayaRetaliationCooldowns", LookMode.Value, LookMode.Value, ref tmpCooldownKeys, ref tmpCooldownValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                if (records == null)
                    records = new List<WorldObjectBombardmentRecord>();
                if (factionRetaliationCooldowns == null)
                    factionRetaliationCooldowns = new Dictionary<int, int>();
                RebuildLookup();
            }
        }

        private void RebuildLookup()
        {
            recordLookup.Clear();
            for (int i = 0; i < records.Count; i++)
            {
                WorldObjectBombardmentRecord rec = records[i];
                if (rec != null && rec.worldObjectId >= 0)
                    recordLookup[rec.worldObjectId] = rec;
            }
        }

        public static float GetMaxIntegrity(WorldObject worldObject)
        {
            if (worldObject is Settlement settlement)
            {
                TechLevel tech = settlement.Faction?.def?.techLevel ?? TechLevel.Industrial;
                if (tech <= TechLevel.Neolithic)
                    return 100f;
                if (tech <= TechLevel.Industrial)
                    return 200f;
                return 300f;
            }

            if (worldObject is Site site)
            {
                return IsFortifiedSite(site) ? 100f : 50f;
            }

            return 50f;
        }

        public static bool IsFortifiedSite(Site site)
        {
            if (site == null)
                return false;
            if (site.ActualThreatPoints > 0.01f)
                return true;
            if (site.parts != null)
            {
                for (int i = 0; i < site.parts.Count; i++)
                {
                    SitePart part = site.parts[i];
                    if (part?.def == null)
                        continue;
                    if (part.def.wantsThreatPoints || part.def.conditionCauserDef != null)
                        return true;
                    if (part.def.tags != null)
                    {
                        for (int j = 0; j < part.def.tags.Count; j++)
                        {
                            string tag = part.def.tags[j];
                            if (tag == "Outpost" || tag == "BanditCamp" || tag == "MechCluster" || tag == "Turrets")
                                return true;
                        }
                    }
                }
            }
            return false;
        }

        public bool TryGetRecord(WorldObject worldObject, out WorldObjectBombardmentRecord record)
        {
            if (worldObject == null)
            {
                record = null;
                return false;
            }
            return recordLookup.TryGetValue(worldObject.ID, out record);
        }

        public bool ApplyDamage(WorldObject worldObject, float damage, out float remaining, out float maxIntegrity)
        {
            maxIntegrity = GetMaxIntegrity(worldObject);
            if (worldObject == null)
            {
                remaining = 0f;
                return false;
            }

            int now = Find.TickManager.TicksGame;
            if (!recordLookup.TryGetValue(worldObject.ID, out WorldObjectBombardmentRecord record))
            {
                record = new WorldObjectBombardmentRecord
                {
                    worldObjectId = worldObject.ID,
                    maxIntegrity = maxIntegrity,
                    currentIntegrity = maxIntegrity,
                    lastDamagedTick = now,
                    lastRepairTick = now
                };
                records.Add(record);
                recordLookup[worldObject.ID] = record;
            }
            else
            {
                record.maxIntegrity = maxIntegrity;
            }

            record.currentIntegrity = Mathf.Max(0f, record.currentIntegrity - Mathf.Max(1f, damage));
            record.lastDamagedTick = now;
            record.lastRepairTick = now;
            remaining = record.currentIntegrity;

            if (record.currentIntegrity <= 0.01f)
            {
                RemoveRecord(worldObject.ID);
                remaining = 0f;
                return true;
            }

            return false;
        }

        public void RemoveRecord(int worldObjectId)
        {
            if (recordLookup.Remove(worldObjectId))
            {
                for (int i = records.Count - 1; i >= 0; i--)
                {
                    if (records[i] == null || records[i].worldObjectId == worldObjectId)
                        records.RemoveAt(i);
                }
            }
        }

        public bool TryScheduleRetaliationRaid(Faction faction, PlanetTile originTile)
        {
            if (faction == null || faction.IsPlayer || faction.defeated || faction.Hidden)
                return false;
            if (!faction.HostileTo(Faction.OfPlayer))
                return false;
            if (!CanFactionSendCombatRaid(faction))
                return false;

            int now = Find.TickManager.TicksGame;
            if (factionRetaliationCooldowns.TryGetValue(faction.loadID, out int nextAllowed) && now < nextAllowed)
                return false;

            Map targetMap = originTile.Valid ? Verse.Current.Game.FindMap(originTile) : null;
            if (targetMap == null || !targetMap.IsPlayerHome)
                targetMap = Find.AnyPlayerHomeMap;
            if (targetMap == null)
                return false;

            int delayTicks = Rand.RangeInclusive(GenDate.TicksPerDay / 2, GenDate.TicksPerDay);
            int fireTick = now + delayTicks;
            IncidentParms parms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.ThreatBig, targetMap);
            parms.faction = faction;
            parms.forced = true;

            Find.Storyteller.incidentQueue.Add(IncidentDefOf.RaidEnemy, fireTick, parms, retryDurationTicks: GenDate.TicksPerDay);
            factionRetaliationCooldowns[faction.loadID] = now + RetaliationCooldownTicks;
            return true;
        }

        private static bool CanFactionSendCombatRaid(Faction faction)
        {
            if (faction?.def?.pawnGroupMakers == null)
                return false;
            for (int i = 0; i < faction.def.pawnGroupMakers.Count; i++)
            {
                PawnGroupMaker maker = faction.def.pawnGroupMakers[i];
                if (maker != null && maker.kindDef == PawnGroupKindDefOf.Combat && maker.options != null && maker.options.Count > 0)
                    return true;
            }
            return false;
        }

        public override void WorldComponentTick()
        {
            base.WorldComponentTick();
            if (records.Count == 0)
                return;

            int now = Find.TickManager.TicksGame;
            if (now % RepairCheckIntervalTicks != 0)
                return;

            Dictionary<int, WorldObject> aliveObjects = new Dictionary<int, WorldObject>();
            List<WorldObject> allObjects = Find.WorldObjects.AllWorldObjects;
            for (int i = 0; i < allObjects.Count; i++)
            {
                WorldObject obj = allObjects[i];
                if (obj != null && !obj.Destroyed)
                    aliveObjects[obj.ID] = obj;
            }

            float repairPerHour = SettlementRepairPerDay / 24f;
            bool dirty = false;

            for (int i = records.Count - 1; i >= 0; i--)
            {
                WorldObjectBombardmentRecord rec = records[i];
                if (rec == null || !aliveObjects.TryGetValue(rec.worldObjectId, out WorldObject obj))
                {
                    records.RemoveAt(i);
                    dirty = true;
                    continue;
                }

                // Only settlements slowly repair bombardment damage over time.
                if (obj is Settlement && now - rec.lastDamagedTick >= RepairDelayAfterHitTicks)
                {
                    int elapsedTicks = Mathf.Max(0, now - rec.lastRepairTick);
                    if (elapsedTicks > 0)
                    {
                        float hours = elapsedTicks / (float)RepairCheckIntervalTicks;
                        rec.currentIntegrity = Mathf.Min(rec.maxIntegrity, rec.currentIntegrity + repairPerHour * hours);
                        rec.lastRepairTick = now;
                        if (rec.currentIntegrity >= rec.maxIntegrity - 0.01f)
                        {
                            records.RemoveAt(i);
                            dirty = true;
                        }
                    }
                }
            }

            if (dirty)
                RebuildLookup();
        }
    }
}
