using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;
using Verse.AI.Group;

namespace RukayaAviation;

public class QuestPart_RequirementsToAcceptRukayaAirport : QuestPart_RequirementsToAccept
{
    public MapParent mapParent;

    private int cachedTick = -99999;
    private AcceptanceReport cachedReport;
    private GlobalTargetInfo cachedCulprit = GlobalTargetInfo.Invalid;

    public override IEnumerable<GlobalTargetInfo> Culprits
    {
        get
        {
            RefreshCacheIfNeeded();
            if (cachedCulprit.IsValid)
                yield return cachedCulprit;
        }
    }

    public override AcceptanceReport CanAccept()
    {
        RefreshCacheIfNeeded();
        return cachedReport;
    }

    private void RefreshCacheIfNeeded()
    {
        int now = Find.TickManager?.TicksGame ?? 0;
        if (now - cachedTick < 45 && now >= cachedTick) return;
        cachedTick = now;
        cachedCulprit = GlobalTargetInfo.Invalid;

        Map map = mapParent?.Map;
        if (map == null)
        {
            cachedReport = new AcceptanceReport("Rukaya_EmergencyTransport_Req_NoMap".Translate());
            return;
        }

        if (RukayaAirportCheckUtility.HasActiveGuestTransportOnMap(map))
        {
            cachedReport = new AcceptanceReport("Rukaya_EmergencyTransport_Req_AlreadyActive".Translate());
            cachedCulprit = new GlobalTargetInfo(map.Center, map);
            return;
        }

        bool ok = RukayaAirportCheckUtility.FindTransportAirport(
            map, null, requireBidirectionalTaxi: true,
            out _, out _, out _,
            out string failReason, out IntVec3 blockedCell);

        if (ok)
        {
            cachedReport = AcceptanceReport.WasAccepted;
            return;
        }

        cachedReport = new AcceptanceReport(failReason ?? "Rukaya_EmergencyTransport_Req_Generic".Translate());
        cachedCulprit = blockedCell.IsValid && blockedCell.InBounds(map)
            ? new GlobalTargetInfo(blockedCell, map)
            : new GlobalTargetInfo(map.Center, map);
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_References.Look(ref mapParent, "mapParent");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            cachedTick = -99999;
    }
}

public class QuestPart_RequirementsToAcceptRukayaNonHostile : QuestPart_RequirementsToAccept
{
    public Faction faction;

    public override AcceptanceReport CanAccept()
    {
        if (faction == null || faction.defeated)
            return new AcceptanceReport("Rukaya_EmergencyTransport_Req_FactionGone".Translate());
        if (faction.HostileTo(Faction.OfPlayer))
            return new AcceptanceReport("Rukaya_EmergencyTransport_Req_FactionHostile".Translate(faction.Name));
        return AcceptanceReport.WasAccepted;
    }

    public override void Notify_FactionRemoved(Faction removed)
    {
        base.Notify_FactionRemoved(removed);
        if (faction == removed) faction = null;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_References.Look(ref faction, "faction");
    }
}

public class QuestPart_RukayaEmergencyTransport : QuestPartActivable
{
    public MapParent mapParent;
    public Faction askerFaction;
    public Faction enemyFaction;
    public bool withAmbushRaid;
    public float raidPoints;
    public string aircraftSignalTag;
    public int arrivalDelayTicks = 180;
    public int supplyDropDelayTicks = 30000;
    public int raidDelayTicks = 15000;
    public int maxStayTicks = 300000;
    public float targetFuel = 100f;
    public int repairPartsNeeded = 4;

    public List<Pawn> mechanics = new();
    public List<Pawn> guards = new();
    public Aircraft spawnedAircraft;

    public string outSignalSuccess;
    public string outSignalDestroyed;
    public string outSignalTimeout;

    private bool aircraftSpawned;
    private bool aircraftLanded;
    private bool supplyDropped;
    private bool raidSpawned;
    private int landedTick = -1;

    public override IEnumerable<GlobalTargetInfo> QuestLookTargets
    {
        get
        {
            foreach (GlobalTargetInfo target in base.QuestLookTargets)
                yield return target;
            if (spawnedAircraft != null && spawnedAircraft.Spawned)
                yield return spawnedAircraft;
            else if (mapParent != null)
                yield return mapParent;
        }
    }

    public override string ExpiryInfoPart
    {
        get
        {
            if (State != QuestPartState.Enabled) return null;
            int now = Find.TickManager.TicksGame;
            if (!aircraftSpawned)
            {
                int left = Math.Max(0, enableTick + arrivalDelayTicks - now);
                return "Rukaya_EmergencyTransport_Info_Approaching".Translate(left.ToStringTicksToPeriod());
            }
            if (spawnedAircraft != null && spawnedAircraft.guestDeparting)
                return "Rukaya_EmergencyTransport_Info_Departing".Translate();
            if (!aircraftLanded)
                return "Rukaya_EmergencyTransport_Info_Landing".Translate();

            int stayLeft = Math.Max(0, landedTick + maxStayTicks - now);
            if (!supplyDropped)
            {
                int dropLeft = Math.Max(0, landedTick + supplyDropDelayTicks - now);
                return "Rukaya_EmergencyTransport_Info_WaitSupply".Translate(dropLeft.ToStringTicksToPeriod(), stayLeft.ToStringTicksToPeriod());
            }
            if (spawnedAircraft != null)
            {
                return "Rukaya_EmergencyTransport_Info_Servicing".Translate(
                    spawnedAircraft.guestRepairPartsDone,
                    spawnedAircraft.guestRepairPartsNeeded,
                    Mathf.FloorToInt(spawnedAircraft.fuel),
                    Mathf.CeilToInt(spawnedAircraft.guestTargetFuel),
                    stayLeft.ToStringTicksToPeriod());
            }
            return null;
        }
    }

    public override string ExpiryInfoPartTip => "Rukaya_EmergencyTransport_Info_Tip".Translate();

    protected override void Enable(SignalArgs receivedArgs)
    {
        base.Enable(receivedArgs);
    }

    public override void QuestPartTick()
    {
        base.QuestPartTick();
        if (State != QuestPartState.Enabled) return;
        Map map = mapParent?.Map;
        if (map == null) return;

        int now = Find.TickManager.TicksGame;

        if (!aircraftSpawned)
        {
            if (now >= enableTick + arrivalDelayTicks)
            {
                aircraftSpawned = true;
                spawnedAircraft = Aircraft.SpawnGuestEmergencyTransport(
                    map, askerFaction, aircraftSignalTag, withAmbushRaid,
                    mechanics, guards, targetFuel, repairPartsNeeded);
                if (spawnedAircraft == null)
                {
                    FailAndSend(outSignalTimeout);
                    return;
                }
                Find.LetterStack.ReceiveLetter(
                    "Rukaya_EmergencyTransport_ArrivingLabel".Translate(),
                    "Rukaya_EmergencyTransport_ArrivingText".Translate(askerFaction?.Name ?? "", map.Parent.Label),
                    LetterDefOf.NeutralEvent,
                    spawnedAircraft,
                    askerFaction);
            }
            return;
        }

        if (spawnedAircraft == null || spawnedAircraft.Destroyed)
        {
            if (spawnedAircraft != null && spawnedAircraft.guestDepartedCleanly)
            {
                FinishSuccess();
                return;
            }
            FailAndSend(outSignalDestroyed);
            return;
        }

        if (!aircraftLanded)
        {
            // Safety guard if player keeps runway blocked indefinitely during approach.
            if (now - enableTick >= maxStayTicks + 60000)
            {
                spawnedAircraft.AbortGuestMission(makeCrewLeave: true);
                FailAndSend(outSignalTimeout);
            }
            return;
        }

        if (withAmbushRaid && !raidSpawned && now >= landedTick + raidDelayTicks)
        {
            raidSpawned = true;
            SpawnPursuitRaid(map);
        }

        if (!supplyDropped && now >= landedTick + supplyDropDelayTicks)
        {
            supplyDropped = true;
            spawnedAircraft.DropGuestRepairPacks(repairPartsNeeded, isResupply: false);
        }

        if (!spawnedAircraft.guestDeparting && now >= landedTick + maxStayTicks)
        {
            spawnedAircraft.AbortGuestMission(makeCrewLeave: true);
            FailAndSend(outSignalTimeout);
        }
    }

    protected override void ProcessQuestSignal(Signal signal)
    {
        base.ProcessQuestSignal(signal);
        if (string.IsNullOrEmpty(aircraftSignalTag)) return;

        if (signal.tag == QuestGenUtility.QuestTagSignal(aircraftSignalTag, "Landed"))
        {
            if (!aircraftLanded)
            {
                aircraftLanded = true;
                landedTick = Find.TickManager.TicksGame;
                Map map = mapParent?.Map;
                if (map != null && spawnedAircraft != null)
                {
                    string extraAmbush = withAmbushRaid && enemyFaction != null
                        ? "\n\n" + "Rukaya_EmergencyTransport_LandedAmbushNote".Translate(enemyFaction.Name, raidDelayTicks.ToStringTicksToPeriod())
                        : "";
                    Find.LetterStack.ReceiveLetter(
                        "Rukaya_EmergencyTransport_LandedLabel".Translate(),
                        "Rukaya_EmergencyTransport_LandedText".Translate(
                            askerFaction?.Name ?? "",
                            supplyDropDelayTicks.ToStringTicksToPeriod(),
                            Mathf.CeilToInt(targetFuel)) + extraAmbush,
                        LetterDefOf.NeutralEvent,
                        spawnedAircraft,
                        askerFaction);
                }
            }
        }
        else if (signal.tag == QuestGenUtility.QuestTagSignal(aircraftSignalTag, "Departed"))
        {
            FinishSuccess();
        }
        else if (signal.tag == QuestGenUtility.QuestTagSignal(aircraftSignalTag, "Destroyed"))
        {
            FailAndSend(outSignalDestroyed);
        }
    }

    private void SpawnPursuitRaid(Map map)
    {
        if (enemyFaction == null || enemyFaction.defeated || !enemyFaction.HostileTo(Faction.OfPlayer))
            return;
        if (spawnedAircraft == null || !spawnedAircraft.Spawned)
            return;

        PawnGroupMakerParms parms = new PawnGroupMakerParms
        {
            faction = enemyFaction,
            groupKind = PawnGroupKindDefOf.Combat,
            tile = map.Tile,
            points = Mathf.Max(raidPoints, enemyFaction.def.MinPointsToGeneratePawnGroup(PawnGroupKindDefOf.Combat))
        };
        List<Pawn> raiders = PawnGroupMakerUtility.GeneratePawns(parms).ToList();
        if (raiders.Count == 0) return;

        if (!RCellFinder.TryFindRandomPawnEntryCell(out IntVec3 spawnSpot, map, CellFinder.EdgeRoadChance_Hostile, allowFogged: false,
            cell => cell.Walkable(map) && map.reachability.CanReach(cell, spawnedAircraft.Position, Verse.AI.PathEndMode.Touch, TraverseMode.PassDoors, Danger.Deadly)))
        {
            if (!CellFinder.TryFindRandomEdgeCellWith(c => c.Walkable(map), map, CellFinder.EdgeRoadChance_Hostile, out spawnSpot))
                return;
        }

        for (int i = 0; i < raiders.Count; i++)
        {
            IntVec3 loc = CellFinder.RandomClosewalkCellNear(spawnSpot, map, 6);
            GenSpawn.Spawn(raiders[i], loc.IsValid ? loc : spawnSpot, map);
        }

        List<Thing> targets = new() { spawnedAircraft };
        LordMaker.MakeNewLord(enemyFaction, new LordJob_AssaultThings(enemyFaction, targets), map, raiders);

        Find.LetterStack.ReceiveLetter(
            "Rukaya_EmergencyTransport_RaidLabel".Translate(enemyFaction.Name),
            "Rukaya_EmergencyTransport_RaidText".Translate(enemyFaction.def.pawnsPlural, enemyFaction.Name, askerFaction?.Name ?? ""),
            LetterDefOf.ThreatBig,
            new LookTargets(raiders),
            enemyFaction);
    }

    private void FinishSuccess()
    {
        if (State != QuestPartState.Enabled) return;
        string sig = outSignalSuccess;
        Complete();
        if (!string.IsNullOrEmpty(sig))
            Find.SignalManager.SendSignal(new Signal(sig));
    }

    private void FailAndSend(string outSig)
    {
        if (State != QuestPartState.Enabled) return;
        Disable();
        if (!string.IsNullOrEmpty(outSig))
            Find.SignalManager.SendSignal(new Signal(outSig));
    }

    public override void Cleanup()
    {
        base.Cleanup();
        if (spawnedAircraft != null && !spawnedAircraft.Destroyed && !spawnedAircraft.guestDepartedCleanly)
            spawnedAircraft.AbortGuestMission(makeCrewLeave: true);
    }

    public override void Notify_FactionRemoved(Faction faction)
    {
        base.Notify_FactionRemoved(faction);
        if (askerFaction == faction) askerFaction = null;
        if (enemyFaction == faction) enemyFaction = null;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_References.Look(ref mapParent, "mapParent");
        Scribe_References.Look(ref askerFaction, "askerFaction");
        Scribe_References.Look(ref enemyFaction, "enemyFaction");
        Scribe_Values.Look(ref withAmbushRaid, "withAmbushRaid");
        Scribe_Values.Look(ref raidPoints, "raidPoints");
        Scribe_Values.Look(ref aircraftSignalTag, "aircraftSignalTag");
        Scribe_Values.Look(ref arrivalDelayTicks, "arrivalDelayTicks", 180);
        Scribe_Values.Look(ref supplyDropDelayTicks, "supplyDropDelayTicks", 30000);
        Scribe_Values.Look(ref raidDelayTicks, "raidDelayTicks", 15000);
        Scribe_Values.Look(ref maxStayTicks, "maxStayTicks", 300000);
        Scribe_Values.Look(ref targetFuel, "targetFuel", 100f);
        Scribe_Values.Look(ref repairPartsNeeded, "repairPartsNeeded", 4);
        Scribe_Collections.Look(ref mechanics, "mechanics", LookMode.Reference);
        Scribe_Collections.Look(ref guards, "guards", LookMode.Reference);
        Scribe_References.Look(ref spawnedAircraft, "spawnedAircraft");
        Scribe_Values.Look(ref outSignalSuccess, "outSignalSuccess");
        Scribe_Values.Look(ref outSignalDestroyed, "outSignalDestroyed");
        Scribe_Values.Look(ref outSignalTimeout, "outSignalTimeout");
        Scribe_Values.Look(ref aircraftSpawned, "aircraftSpawned");
        Scribe_Values.Look(ref aircraftLanded, "aircraftLanded");
        Scribe_Values.Look(ref supplyDropped, "supplyDropped");
        Scribe_Values.Look(ref raidSpawned, "raidSpawned");
        Scribe_Values.Look(ref landedTick, "landedTick", -1);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            mechanics ??= new List<Pawn>();
            guards ??= new List<Pawn>();
            mechanics.RemoveAll(p => p == null);
            guards.RemoveAll(p => p == null);
        }
    }
}

public class QuestNode_Root_RukayaEmergencyTransport : QuestNode
{
    public bool withAmbushRaid;

    private const int MinMapDimension = 100;
    private const int DefaultRepairParts = 4;
    private const float DefaultTargetFuel = 100f;
    private const int DefaultMaxStayTicks = 300000; // 5 days

    private static bool TryFindRukayaFaction(out Faction faction)
    {
        return Find.FactionManager.AllFactionsVisible
            .Where(f => !f.IsPlayer && !f.defeated && !f.HostileTo(Faction.OfPlayer)
                        && RukayaAirborneUtility.IsRukayaFaction(f))
            .TryRandomElement(out faction);
    }

    private static bool TryFindEnemyFaction(Faction askerFaction, out Faction enemyFaction)
    {
        return Find.FactionManager.AllFactionsVisible
            .Where(f => !f.IsPlayer && !f.defeated && !f.Hidden
                        && f.HostileTo(Faction.OfPlayer)
                        && (askerFaction == null || f.HostileTo(askerFaction))
                        && f.def.pawnGroupMakers != null
                        && f.def.pawnGroupMakers.Any(g => g.kindDef == PawnGroupKindDefOf.Combat))
            .TryRandomElement(out enemyFaction);
    }

    private static bool IsValidTargetMap(Map map)
    {
        if (map == null || !map.IsPlayerHome) return false;
        if (map.Tile.Valid && map.Tile.LayerDef.isSpace) return false;
        if (map.Size.x < MinMapDimension || map.Size.z < MinMapDimension) return false;
        if (RukayaAirportCheckUtility.HasActiveGuestTransportOnMap(map)) return false;
        return true;
    }

    protected override bool TestRunInt(Slate slate)
    {
        if (withAmbushRaid && !Find.Storyteller.difficulty.allowViolentQuests)
            return false;

        Map map = QuestGen_Get.GetMap(mustBeInfestable: false, preferMapWithMinFreeColonists: null, canBeSpace: false);
        if (!IsValidTargetMap(map))
            return false;

        if (!TryFindRukayaFaction(out Faction askerFaction))
            return false;

        if (withAmbushRaid && !TryFindEnemyFaction(askerFaction, out _))
            return false;

        return true;
    }

    protected override void RunInt()
    {
        Quest quest = QuestGen.quest;
        Slate slate = QuestGen.slate;
        Map map = QuestGen_Get.GetMap(mustBeInfestable: false, preferMapWithMinFreeColonists: null, canBeSpace: false);
        if (!IsValidTargetMap(map)) return;
        if (!TryFindRukayaFaction(out Faction askerFaction)) return;

        Faction enemyFaction = null;
        if (withAmbushRaid && !TryFindEnemyFaction(askerFaction, out enemyFaction))
            return;

        float questPoints = Math.Max(slate.Get("points", 0f), withAmbushRaid ? 250f : 150f);
        int supplyDropDelay = Rand.RangeInclusive(24000, 36000); // 0.4 ~ 0.6 days
        int raidDelay = withAmbushRaid ? Rand.RangeInclusive(12000, 18000) : 0; // 0.2 ~ 0.3 days

        Pawn asker = askerFaction.leader;
        if (asker == null || asker.Dead)
        {
            asker = quest.GetPawn(new QuestGen_Pawns.GetPawnParms
            {
                tile = map.Tile,
                mustBeOfFaction = askerFaction,
                canGeneratePawn = true,
                mustBeWorldPawn = true
            });
        }

        PawnKindDef mechanicKind = DefDatabase<PawnKindDef>.GetNamedSilentFail("Rukaya_Militia")
            ?? DefDatabase<PawnKindDef>.GetNamedSilentFail("Rukaya_Colonist")
            ?? askerFaction.RandomPawnKind();
        PawnKindDef guardKind = DefDatabase<PawnKindDef>.GetNamedSilentFail("Rukaya_RegularRifleman")
            ?? mechanicKind;

        List<Pawn> mechanics = new();
        for (int i = 0; i < 2; i++)
        {
            Pawn p = quest.GeneratePawn(new PawnGenerationRequest(
                mechanicKind, askerFaction, PawnGenerationContext.NonPlayer, map.Tile,
                forceGenerateNewPawn: true, allowDead: false, allowDowned: false,
                canGeneratePawnRelations: false, mustBeCapableOfViolence: true));
            mechanics.Add(p);
        }

        List<Pawn> guards = new();
        if (withAmbushRaid)
        {
            for (int i = 0; i < 2; i++)
            {
                Pawn p = quest.GeneratePawn(new PawnGenerationRequest(
                    guardKind, askerFaction, PawnGenerationContext.NonPlayer, map.Tile,
                    forceGenerateNewPawn: true, allowDead: false, allowDowned: false,
                    canGeneratePawnRelations: false, mustBeCapableOfViolence: true));
                guards.Add(p);
            }
        }

        slate.Set("map", map);
        slate.Set("asker", asker);
        slate.Set("askerFaction", askerFaction);
        if (enemyFaction != null)
            slate.Set("enemyFaction", enemyFaction);
        slate.Set("supplyDropDelay", supplyDropDelay);
        slate.Set("raidDelay", raidDelay);
        slate.Set("maxStayTicks", DefaultMaxStayTicks);
        slate.Set("targetFuel", Mathf.CeilToInt(DefaultTargetFuel));
        slate.Set("repairPartsNeeded", DefaultRepairParts);
        slate.Set("mechanicCount", mechanics.Count);
        slate.Set("guardCount", guards.Count);

        quest.AddPart(new QuestPart_RequirementsToAcceptRukayaAirport { mapParent = map.Parent });
        quest.AddPart(new QuestPart_RequirementsToAcceptRukayaNonHostile { faction = askerFaction });

        string aircraftTag = QuestGenUtility.HardcodedTargetQuestTagWithQuestID("guestTransport");
        string successSignal = QuestGen.GenerateNewSignal("GuestTransportSuccess");
        string destroyedSignal = QuestGen.GenerateNewSignal("GuestTransportDestroyed");
        string timeoutSignal = QuestGen.GenerateNewSignal("GuestTransportTimeout");

        QuestPart_RukayaEmergencyTransport part = new QuestPart_RukayaEmergencyTransport
        {
            inSignalEnable = QuestGen.slate.Get<string>("inSignal"),
            mapParent = map.Parent,
            askerFaction = askerFaction,
            enemyFaction = enemyFaction,
            withAmbushRaid = withAmbushRaid,
            raidPoints = Mathf.Max(questPoints * 0.65f, 220f),
            aircraftSignalTag = aircraftTag,
            arrivalDelayTicks = 180,
            supplyDropDelayTicks = supplyDropDelay,
            raidDelayTicks = raidDelay,
            maxStayTicks = DefaultMaxStayTicks,
            targetFuel = DefaultTargetFuel,
            repairPartsNeeded = DefaultRepairParts,
            mechanics = mechanics,
            guards = guards,
            outSignalSuccess = successSignal,
            outSignalDestroyed = destroyedSignal,
            outSignalTimeout = timeoutSignal
        };
        quest.AddPart(part);

        // Standard vanilla 3-choice reward on departure.
        float rewardValue = withAmbushRaid
            ? Mathf.Max(questPoints * 1.35f, 550f)
            : Mathf.Max(questPoints * 0.90f, 350f);

        quest.SignalPass(() =>
        {
            quest.Letter(
                LetterDefOf.PositiveEvent,
                null,
                null,
                askerFaction,
                null,
                useColonistsFromCaravanArg: false,
                QuestPart.SignalListenMode.OngoingOnly,
                null,
                filterDeadPawnsFromLookTargets: false,
                text: "[questSuccessLetterText]",
                label: "[questSuccessLetterLabel]");

            RewardsGeneratorParams rewardParms = new RewardsGeneratorParams
            {
                rewardValue = rewardValue,
                giverFaction = askerFaction,
                allowGoodwill = true,
                allowRoyalFavor = false,
                allowDevelopmentPoints = true
            };
            quest.GiveRewards(rewardParms, asker: asker);
            QuestGen_End.End(quest, QuestEndOutcome.Success);
        }, successSignal);

        // Destroyed failure
        quest.SignalPass(() =>
        {
            quest.FactionGoodwillChange(askerFaction, -15, null, canSendMessage: true, canSendHostilityLetter: true, getLookTargetFromSignal: false, HistoryEventDefOf.ShuttleDestroyed);
            quest.Letter(
                LetterDefOf.NegativeEvent,
                null,
                null,
                askerFaction,
                null,
                useColonistsFromCaravanArg: false,
                QuestPart.SignalListenMode.OngoingOnly,
                null,
                filterDeadPawnsFromLookTargets: false,
                text: "[questDestroyedLetterText]",
                label: "[questDestroyedLetterLabel]");
            QuestGen_End.End(quest, QuestEndOutcome.Fail);
        }, destroyedSignal);

        // Timeout failure
        quest.SignalPass(() =>
        {
            quest.Letter(
                LetterDefOf.NegativeEvent,
                null,
                null,
                askerFaction,
                null,
                useColonistsFromCaravanArg: false,
                QuestPart.SignalListenMode.OngoingOnly,
                null,
                filterDeadPawnsFromLookTargets: false,
                text: "[questTimeoutLetterText]",
                label: "[questTimeoutLetterLabel]");
            QuestGen_End.End(quest, QuestEndOutcome.Fail);
        }, timeoutSignal);

        // Faction became hostile (ongoing -> fail; not yet accepted -> invalid)
        string hostileSignal = QuestGenUtility.HardcodedSignalWithQuestID("askerFaction.BecameHostileToPlayer");
        quest.End(QuestEndOutcome.Fail, 0, null, hostileSignal, QuestPart.SignalListenMode.OngoingOnly, sendStandardLetter: true);
        quest.End(QuestEndOutcome.InvalidPreAcceptance, 0, null, hostileSignal, QuestPart.SignalListenMode.NotYetAcceptedOnly);

        // Map removed
        string mapRemovedSignal = QuestGenUtility.HardcodedSignalWithQuestID("map.MapRemoved");
        quest.End(QuestEndOutcome.Fail, 0, null, mapRemovedSignal, QuestPart.SignalListenMode.OngoingOnly, sendStandardLetter: true);
        quest.End(QuestEndOutcome.InvalidPreAcceptance, 0, null, mapRemovedSignal, QuestPart.SignalListenMode.NotYetAcceptedOnly);

        quest.challengeRating = withAmbushRaid ? 2 : 1;
    }
}
