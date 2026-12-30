using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RukayaRace.AirDefense
{
    public readonly struct WorldStrikeValidationResult
    {
        public readonly bool valid;
        public readonly string failReason;
        public readonly int distance;
        public readonly Map generatedMap;
        public readonly WorldObject targetObject;

        public WorldStrikeValidationResult(bool valid, string failReason, int distance, Map generatedMap, WorldObject targetObject)
        {
            this.valid = valid;
            this.failReason = failReason;
            this.distance = distance;
            this.generatedMap = generatedMap;
            this.targetObject = targetObject;
        }
    }

    public class ChoiceLetter_RukayaTerminalGuidance : ChoiceLetter
    {
        public WorldObject_RukayaStrikeMissile missile;

        public override bool CanShowInLetterStack =>
            base.CanShowInLetterStack
            && missile != null
            && !missile.Destroyed
            && missile.AwaitingTerminalTarget
            && Current.Game.FindMap(missile.destinationTile) != null;

        public override IEnumerable<DiaOption> Choices
        {
            get
            {
                DiaOption designate = new DiaOption("Rukaya_WorldStrike_TerminalLetter_Designate".Translate())
                {
                    action = () =>
                    {
                        if (missile != null && !missile.Destroyed && missile.AwaitingTerminalTarget)
                        {
                            Map map = Current.Game.FindMap(missile.destinationTile);
                            if (map != null)
                                RukayaWorldStrikeUtility.BeginTerminalMapTargeting(missile, map);
                        }
                    },
                    resolveTree = true
                };
                yield return designate;

                yield return Option_Postpone;

                DiaOption abort = new DiaOption("Rukaya_WorldStrike_TerminalLetter_Abort".Translate())
                {
                    action = () =>
                    {
                        missile?.AbortTerminalGuidance();
                        Find.LetterStack.RemoveLetter(this);
                    },
                    resolveTree = true
                };
                yield return abort;
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref missile, "rukayaStrikeMissile");
        }
    }

    [HarmonyPatch(typeof(WorldObject), nameof(WorldObject.GetInspectString))]
    public static class Patch_WorldObject_GetInspectString_RukayaBombardment
    {
        [HarmonyPostfix]
        public static void Postfix(WorldObject __instance, ref string __result)
        {
            if (__instance == null)
                return;
            WorldComponent_RukayaWorldStrikes comp = WorldComponent_RukayaWorldStrikes.Instance;
            if (comp == null || !comp.TryGetRecord(__instance, out WorldObjectBombardmentRecord rec))
                return;

            int cur = Mathf.CeilToInt(rec.currentIntegrity);
            int max = Mathf.Max(1, Mathf.CeilToInt(rec.maxIntegrity));
            int pct = Mathf.Clamp(Mathf.RoundToInt(rec.currentIntegrity / rec.maxIntegrity * 100f), 0, 100);
            string line = "Rukaya_WorldStrike_InspectIntegrity".Translate(cur, max, pct).Resolve();
            if (string.IsNullOrEmpty(__result))
                __result = line;
            else
                __result = __result + "\n" + line;
        }
    }

    public static class RukayaWorldStrikeUtility
    {
        private static WorldObjectDef cachedMissileWorldObjectDef;
        private static LetterDef cachedTerminalLetterDef;

        private const int OutOfRangeBfsMargin = 40;
        private static PlanetTile cachedRangeCenter = PlanetTile.Invalid;
        private static int cachedRangeLimit = -1;
        private static int cachedRangeWorldSeed = int.MinValue;
        private static readonly Dictionary<int, int> cachedRangeDistances = new Dictionary<int, int>();

        private static PlanetTile cachedOutOrigin = PlanetTile.Invalid;
        private static PlanetTile cachedOutDest = PlanetTile.Invalid;
        private static int cachedOutWorldSeed = int.MinValue;
        private static int cachedOutDist = int.MaxValue;

        public static bool CanTargetLayer(PlanetTile originTile, PlanetLayer targetLayer, bool canTargetSpace)
        {
            if (!originTile.Valid || targetLayer == null)
                return false;

            if (!canTargetSpace)
                return targetLayer == originTile.Layer && !targetLayer.Def.isSpace;

            if (targetLayer == originTile.Layer)
                return true;

            if (originTile.Layer.HasConnectionPathTo(targetLayer))
                return true;

            return originTile.LayerDef.isSpace != targetLayer.Def.isSpace;
        }

        public static int ComputeWorldDistance(PlanetTile originTile, PlanetTile destTile, bool canTargetSpace)
        {
            return ComputeWorldDistance(originTile, destTile, canTargetSpace, maxRange: -1);
        }

        public static int ComputeWorldDistance(PlanetTile originTile, PlanetTile destTile, bool canTargetSpace, int maxRange)
        {
            if (!originTile.Valid || !destTile.Valid)
                return int.MaxValue;

            PlanetTile effectiveOrigin = originTile;
            if (originTile.Layer != destTile.Layer)
            {
                if (!canTargetSpace)
                    return int.MaxValue;

                effectiveOrigin = destTile.Layer.GetClosestTile_NewTemp(originTile);
                if (!effectiveOrigin.Valid)
                    return int.MaxValue;
            }

            if (effectiveOrigin == destTile)
                return 0;

            if (maxRange >= 0)
            {
                int worldSeed = Find.World?.info?.Seed ?? 0;
                if (cachedRangeCenter != effectiveOrigin || cachedRangeLimit != maxRange || cachedRangeWorldSeed != worldSeed)
                {
                    cachedRangeCenter = effectiveOrigin;
                    cachedRangeLimit = maxRange;
                    cachedRangeWorldSeed = worldSeed;
                    cachedRangeDistances.Clear();
                    effectiveOrigin.Layer.Filler.FloodFill(effectiveOrigin, _ => true, (PlanetTile tile, int dist) =>
                    {
                        if (dist > maxRange)
                            return true;
                        cachedRangeDistances[tile.tileId] = dist;
                        return false;
                    });
                }

                if (cachedRangeDistances.TryGetValue(destTile.tileId, out int inRangeDist))
                    return inRangeDist;

                if (cachedOutOrigin == effectiveOrigin && cachedOutDest == destTile && cachedOutWorldSeed == worldSeed)
                    return cachedOutDist;

                int probeLimit = maxRange + OutOfRangeBfsMargin;
                int exactOut = Find.WorldGrid.TraversalDistanceBetween(effectiveOrigin, destTile, passImpassable: true, maxDist: probeLimit);
                if (exactOut == int.MaxValue)
                {
                    int approx = Mathf.CeilToInt(Find.WorldGrid.ApproxDistanceInTiles(effectiveOrigin, destTile));
                    exactOut = Mathf.Max(probeLimit + 1, approx);
                }

                cachedOutOrigin = effectiveOrigin;
                cachedOutDest = destTile;
                cachedOutWorldSeed = worldSeed;
                cachedOutDist = exactOut;
                return exactOut;
            }

            return Find.WorldGrid.TraversalDistanceBetween(effectiveOrigin, destTile, passImpassable: true);
        }

        public static int EstimateTravelTicks(int distanceTiles, int ticksPerTile)
        {
            int perTile = Mathf.Max(1, ticksPerTile);
            return Mathf.Max(30, distanceTiles * perTile);
        }

        public static bool IsStrikeableWorldObject(WorldObject obj)
        {
            if (obj == null || obj.Destroyed)
                return false;
            if (obj is DestroyedSettlement)
                return false;
            if (obj is WorldObject_RukayaStrikeMissile)
                return false;
            if (obj is Caravan || obj is TravellingTransporters)
                return false;
            if (obj.Faction == Faction.OfPlayer)
                return false;
            if (obj is Settlement || obj is Site)
                return true;
            // Non-enterable world event objects (e.g. PeaceTalks, etc.)
            if (!(obj is MapParent))
                return true;
            return false;
        }

        public static WorldObject FindPrimaryStrikeableObjectAt(PlanetTile tile, WorldObject preferred = null)
        {
            if (IsStrikeableWorldObject(preferred) && preferred.Tile == tile)
                return preferred;

            if (!tile.Valid)
                return null;

            WorldObject fallback = null;
            foreach (WorldObject obj in Find.WorldObjects.ObjectsAt(tile))
            {
                if (!IsStrikeableWorldObject(obj))
                    continue;
                if (obj is Settlement)
                    return obj;
                if (obj is Site && !(fallback is Site))
                    fallback = obj;
                else if (fallback == null)
                    fallback = obj;
            }
            return fallback;
        }

        public static WorldStrikeValidationResult ValidateTarget(
            PlanetTile originTile,
            GlobalTargetInfo target,
            int maxRange,
            bool canTargetSpace)
        {
            if (!originTile.Valid || !target.IsValid || !target.Tile.Valid)
                return new WorldStrikeValidationResult(false, "Rukaya_WorldStrike_Fail_Invalid".Translate(), int.MaxValue, null, null);

            PlanetTile destTile = target.Tile;
            if (destTile == originTile)
                return new WorldStrikeValidationResult(false, "Rukaya_WorldStrike_Fail_SameTile".Translate(), 0, null, null);

            if (!CanTargetLayer(originTile, destTile.Layer, canTargetSpace))
                return new WorldStrikeValidationResult(false, "Rukaya_WorldStrike_Fail_CannotTargetSpace".Translate(), int.MaxValue, null, null);

            int dist = ComputeWorldDistance(originTile, destTile, canTargetSpace, maxRange);
            if (dist > maxRange)
                return new WorldStrikeValidationResult(false, "Rukaya_WorldStrike_Fail_OutOfRange".Translate(dist, maxRange), dist, null, null);

            Map generatedMap = Current.Game.FindMap(destTile);
            if (generatedMap != null)
            {
                WorldObject mapObj = generatedMap.Parent ?? target.WorldObject;
                return new WorldStrikeValidationResult(true, null, dist, generatedMap, mapObj);
            }

            WorldObject strikeable = FindPrimaryStrikeableObjectAt(destTile, target.WorldObject);
            if (strikeable != null)
                return new WorldStrikeValidationResult(true, null, dist, null, strikeable);

            bool sawDestroyed = false;
            bool sawPlayerObj = false;
            foreach (WorldObject obj in Find.WorldObjects.ObjectsAt(destTile))
            {
                if (obj is DestroyedSettlement)
                    sawDestroyed = true;
                else if (obj != null && obj.Faction == Faction.OfPlayer)
                    sawPlayerObj = true;
            }

            if (sawDestroyed)
                return new WorldStrikeValidationResult(false, "Rukaya_WorldStrike_Fail_AlreadyDestroyed".Translate(), dist, null, null);
            if (sawPlayerObj)
                return new WorldStrikeValidationResult(false, "Rukaya_WorldStrike_Fail_PlayerObject".Translate(), dist, null, null);

            return new WorldStrikeValidationResult(false, "Rukaya_WorldStrike_Fail_EmptyTile".Translate(), dist, null, null);
        }

        public static Faction GetTargetFaction(WorldStrikeValidationResult validation)
        {
            if (validation.targetObject?.Faction != null)
                return validation.targetObject.Faction;
            if (validation.generatedMap?.Parent?.Faction != null)
                return validation.generatedMap.Parent.Faction;
            return null;
        }

        public static bool NeedsNonHostileConfirmation(WorldStrikeValidationResult validation, out Faction targetFaction, out string targetLabel)
        {
            targetFaction = GetTargetFaction(validation);
            targetLabel = validation.targetObject?.LabelCap
                ?? validation.generatedMap?.Parent?.LabelCap
                ?? string.Empty;

            if (targetFaction == null || targetFaction.IsPlayer || targetFaction.HostileTo(Faction.OfPlayer))
                return false;
            return true;
        }

        public static WorldObject_RukayaStrikeMissile SpawnWorldMissile(
            PlanetTile originTile,
            PlanetTile destTile,
            int travelTicks,
            RukayaInMapStrikeKind strikeKind,
            float worldDamage,
            int goodwillPenalty,
            float previewRadius,
            int targetWorldObjectId,
            Thing launcher)
        {
            WorldObjectDef def = cachedMissileWorldObjectDef
                ??= DefDatabase<WorldObjectDef>.GetNamedSilentFail("Rukaya_WorldStrikeMissile");
            if (def == null)
            {
                Log.Error("[Rukaya] Missing WorldObjectDef Rukaya_WorldStrikeMissile.");
                return null;
            }

            WorldObject_RukayaStrikeMissile missile = (WorldObject_RukayaStrikeMissile)WorldObjectMaker.MakeWorldObject(def);
            missile.SetFaction(Faction.OfPlayer);
            missile.Initialize(originTile, destTile, travelTicks, strikeKind, worldDamage, goodwillPenalty, previewRadius, targetWorldObjectId, launcher);
            Find.WorldObjects.Add(missile);
            return missile;
        }

        public static void EnterTerminalGuidance(WorldObject_RukayaStrikeMissile missile, Map targetMap)
        {
            if (missile == null || missile.Destroyed || targetMap == null)
                return;

            LetterDef letterDef = cachedTerminalLetterDef
                ??= DefDatabase<LetterDef>.GetNamedSilentFail("Rukaya_TerminalGuidanceLetter");

            if (letterDef != null)
            {
                string title = "Rukaya_WorldStrike_TerminalLetter_Title".Translate(missile.Label).Resolve();
                string targetName = targetMap.Parent?.LabelCap ?? targetMap.info?.parent?.LabelCap ?? "Rukaya_WorldStrike_UnknownMap".Translate().Resolve();
                string text = "Rukaya_WorldStrike_TerminalLetter_Text".Translate(missile.Label, targetName).Resolve();

                ChoiceLetter_RukayaTerminalGuidance letter = (ChoiceLetter_RukayaTerminalGuidance)LetterMaker.MakeLetter(
                    title, text, letterDef, new GlobalTargetInfo(missile));
                letter.missile = missile;
                letter.relatedFaction = targetMap.Parent?.Faction;
                Find.LetterStack.ReceiveLetter(letter);
            }

            bool viewingTargetMap = Find.World.renderer.wantedMode != WorldRenderMode.Planet && Find.CurrentMap == targetMap;
            if (viewingTargetMap)
            {
                BeginTerminalMapTargeting(missile, targetMap);
            }
            else
            {
                Messages.Message(
                    "Rukaya_WorldStrike_ArrivedAwaiting_Msg".Translate(missile.Label),
                    new GlobalTargetInfo(missile),
                    MessageTypeDefOf.NeutralEvent,
                    historical: false);
            }
        }

        public static void BeginTerminalMapTargeting(WorldObject_RukayaStrikeMissile missile, Map targetMap)
        {
            if (missile == null || missile.Destroyed || !missile.AwaitingTerminalTarget || targetMap == null)
                return;

            if (Find.World.renderer.wantedMode == WorldRenderMode.Planet)
                CameraJumper.TryHideWorld();

            if (Find.CurrentMap != targetMap)
                Current.Game.CurrentMap = targetMap;

            TargetingParameters targetParams = new TargetingParameters
            {
                canTargetLocations = true,
                canTargetPawns = true,
                canTargetBuildings = true,
                canTargetSelf = false,
                validator = t => IsValidTerminalCell(targetMap, t.Cell)
            };

            Find.Targeter.BeginTargeting(
                targetParams,
                target =>
                {
                    if (missile == null || missile.Destroyed || !missile.AwaitingTerminalTarget)
                        return;
                    Map liveMap = Current.Game.FindMap(missile.destinationTile);
                    if (liveMap == null)
                        return;
                    if (target.IsValid && IsValidTerminalCell(liveMap, target.Cell))
                        missile.ExecuteTerminalStrikeOnCell(liveMap, target.Cell);
                },
                target =>
                {
                    if (target.IsValid && IsValidTerminalCell(targetMap, target.Cell))
                    {
                        GenDraw.DrawTargetHighlight(target);
                        GenDraw.DrawRadiusRing(target.Cell, missile.previewRadius, Color.red);
                    }
                },
                target => target.IsValid && IsValidTerminalCell(targetMap, target.Cell),
                mouseAttachment: missile.ExpandingIcon);
        }

        private static bool IsValidTerminalCell(Map map, IntVec3 cell)
        {
            return map != null && cell.IsValid && cell.InBounds(map) && !cell.Fogged(map);
        }

        public static void RemoveTerminalGuidanceLettersFor(WorldObject_RukayaStrikeMissile missile)
        {
            if (missile == null || Find.LetterStack == null)
                return;

            List<Letter> letters = Find.LetterStack.LettersListForReading;
            for (int i = letters.Count - 1; i >= 0; i--)
            {
                if (letters[i] is ChoiceLetter_RukayaTerminalGuidance term && term.missile == missile)
                    Find.LetterStack.RemoveLetter(term);
            }
        }

        public static void ResolveUngeneratedStrike(WorldObject_RukayaStrikeMissile missile)
        {
            if (missile == null || !missile.destinationTile.Valid)
                return;

            WorldObject targetObj = null;
            if (missile.targetWorldObjectId >= 0)
            {
                foreach (WorldObject obj in Find.WorldObjects.ObjectsAt(missile.destinationTile))
                {
                    if (obj != null && obj.ID == missile.targetWorldObjectId && IsStrikeableWorldObject(obj))
                    {
                        targetObj = obj;
                        break;
                    }
                }
            }
            if (targetObj == null)
                targetObj = FindPrimaryStrikeableObjectAt(missile.destinationTile);

            if (targetObj == null)
            {
                Messages.Message(
                    "Rukaya_WorldStrike_TargetGone_Msg".Translate(missile.Label),
                    new GlobalTargetInfo(missile.destinationTile),
                    MessageTypeDefOf.NeutralEvent,
                    historical: true);
                return;
            }

            if (targetObj is Settlement settlement)
            {
                ResolveSettlementStrike(missile, settlement);
                return;
            }

            if (targetObj is Site site)
            {
                ResolveSiteStrike(missile, site);
                return;
            }

            ResolveGenericWorldEventStrike(missile, targetObj);
        }

        private static void ResolveSettlementStrike(WorldObject_RukayaStrikeMissile missile, Settlement settlement)
        {
            WorldComponent_RukayaWorldStrikes tracker = WorldComponent_RukayaWorldStrikes.Instance;
            Faction faction = settlement.Faction;
            string settlementLabel = settlement.LabelCap;
            PlanetTile tile = settlement.Tile;

            StringBuilder letterBody = new StringBuilder();
            bool goodwillChanged = false;
            FactionRelationKind prevKind = faction?.PlayerRelationKind ?? FactionRelationKind.Hostile;

            if (faction != null && !faction.IsPlayer && !faction.def.permanentEnemy && missile.goodwillPenalty != 0)
            {
                faction.TryAffectGoodwillWith(
                    Faction.OfPlayer,
                    missile.goodwillPenalty,
                    canSendMessage: false,
                    canSendHostilityLetter: true,
                    HistoryEventDefOf.AttackedSettlement);
                goodwillChanged = true;
            }

            bool destroyed = tracker != null
                ? tracker.ApplyDamage(settlement, missile.worldDamage, out float remaining, out float maxIntegrity)
                : ApplyFallbackDamage(out remaining, out maxIntegrity);

            if (destroyed)
            {
                bool hasOtherBases = HasAnyOtherBase(settlement);
                letterBody.Append("Rukaya_WorldStrike_SettlementDestroyed_Body".Translate(missile.Label, settlementLabel));

                if (faction != null && !hasOtherBases)
                {
                    faction.defeated = true;
                    letterBody.AppendLine();
                    letterBody.AppendLine();
                    letterBody.Append("LetterFactionBaseDefeated_FactionDestroyed".Translate(faction.Name));
                }

                if (goodwillChanged && faction != null)
                {
                    letterBody.AppendLine();
                    letterBody.AppendLine();
                    letterBody.Append("RelationsWith".Translate(faction.Name) + ": " + missile.goodwillPenalty.ToStringWithSign());
                    faction.TryAppendRelationKindChangedInfo(letterBody, prevKind, faction.PlayerRelationKind);
                }

                if (faction != null)
                {
                    foreach (Faction other in Find.FactionManager.AllFactions)
                    {
                        if (!other.Hidden && !other.IsPlayer && other != faction && other.HostileTo(faction) && !other.def.permanentEnemy)
                        {
                            FactionRelationKind otherPrev = other.PlayerRelationKind;
                            Faction.OfPlayer.TryAffectGoodwillWith(other, 20, canSendMessage: false, canSendHostilityLetter: false, HistoryEventDefOf.DestroyedEnemyBase);
                            letterBody.AppendLine();
                            letterBody.AppendLine();
                            letterBody.Append("RelationsWith".Translate(other.Name) + ": " + 20.ToStringWithSign());
                            other.TryAppendRelationKindChangedInfo(letterBody, otherPrev, other.PlayerRelationKind);
                        }
                    }
                }

                if (settlement.questTags != null && settlement.questTags.Count > 0)
                    QuestUtility.SendQuestTargetSignals(settlement.questTags, "Destroyed", settlement.Named("SUBJECT"));

                settlement.Destroy();

                if (tracker != null && faction != null && !faction.defeated && tracker.TryScheduleRetaliationRaid(faction, missile.originTile))
                {
                    letterBody.AppendLine();
                    letterBody.AppendLine();
                    letterBody.Append("Rukaya_WorldStrike_RetaliationWarning".Translate(faction.Name));
                }

                Find.LetterStack.ReceiveLetter(
                    "Rukaya_WorldStrike_SettlementDestroyed_Title".Translate(settlementLabel),
                    letterBody.ToString(),
                    LetterDefOf.PositiveEvent,
                    new GlobalTargetInfo(tile),
                    faction);
            }
            else
            {
                int pct = Mathf.Clamp(Mathf.RoundToInt(remaining / Mathf.Max(1f, maxIntegrity) * 100f), 1, 99);
                letterBody.Append("Rukaya_WorldStrike_SettlementDamaged_Body".Translate(
                    missile.Label, settlementLabel, Mathf.CeilToInt(remaining), Mathf.CeilToInt(maxIntegrity), pct));

                if (goodwillChanged && faction != null)
                {
                    letterBody.AppendLine();
                    letterBody.AppendLine();
                    letterBody.Append("RelationsWith".Translate(faction.Name) + ": " + missile.goodwillPenalty.ToStringWithSign());
                    faction.TryAppendRelationKindChangedInfo(letterBody, prevKind, faction.PlayerRelationKind);
                }

                if (tracker != null && faction != null && tracker.TryScheduleRetaliationRaid(faction, missile.originTile))
                {
                    letterBody.AppendLine();
                    letterBody.AppendLine();
                    letterBody.Append("Rukaya_WorldStrike_RetaliationWarning".Translate(faction.Name));
                }

                Find.LetterStack.ReceiveLetter(
                    "Rukaya_WorldStrike_SettlementDamaged_Title".Translate(settlementLabel),
                    letterBody.ToString(),
                    LetterDefOf.NeutralEvent,
                    new GlobalTargetInfo(settlement),
                    faction);
            }
        }

        private static void ResolveSiteStrike(WorldObject_RukayaStrikeMissile missile, Site site)
        {
            WorldComponent_RukayaWorldStrikes tracker = WorldComponent_RukayaWorldStrikes.Instance;
            Faction faction = site.Faction;
            string siteLabel = site.LabelCap;
            PlanetTile tile = site.Tile;

            StringBuilder letterBody = new StringBuilder();
            bool goodwillChanged = false;
            FactionRelationKind prevKind = faction?.PlayerRelationKind ?? FactionRelationKind.Hostile;

            if (faction != null && !faction.IsPlayer && !faction.def.permanentEnemy && missile.goodwillPenalty != 0)
            {
                faction.TryAffectGoodwillWith(
                    Faction.OfPlayer,
                    missile.goodwillPenalty,
                    canSendMessage: false,
                    canSendHostilityLetter: true,
                    HistoryEventDefOf.AttackedSettlement);
                goodwillChanged = true;
            }

            bool destroyed = tracker != null
                ? tracker.ApplyDamage(site, missile.worldDamage, out float remaining, out float maxIntegrity)
                : ApplyFallbackDamage(out remaining, out maxIntegrity);

            if (destroyed)
            {
                letterBody.Append("Rukaya_WorldStrike_SiteDestroyed_Body".Translate(missile.Label, siteLabel));

                if (goodwillChanged && faction != null)
                {
                    letterBody.AppendLine();
                    letterBody.AppendLine();
                    letterBody.Append("RelationsWith".Translate(faction.Name) + ": " + missile.goodwillPenalty.ToStringWithSign());
                    faction.TryAppendRelationKindChangedInfo(letterBody, prevKind, faction.PlayerRelationKind);
                }

                if (site.questTags != null && site.questTags.Count > 0)
                {
                    QuestUtility.SendQuestTargetSignals(site.questTags, "AllEnemiesDefeated", site.Named("SUBJECT"));
                    QuestUtility.SendQuestTargetSignals(site.questTags, "NoActiveThreats", site.Named("SUBJECT"));
                    QuestUtility.SendQuestTargetSignals(site.questTags, "Destroyed", site.Named("SUBJECT"));
                }

                site.Destroy();

                if (tracker != null && faction != null && !faction.defeated && tracker.TryScheduleRetaliationRaid(faction, missile.originTile))
                {
                    letterBody.AppendLine();
                    letterBody.AppendLine();
                    letterBody.Append("Rukaya_WorldStrike_RetaliationWarning".Translate(faction.Name));
                }

                Find.LetterStack.ReceiveLetter(
                    "Rukaya_WorldStrike_SiteDestroyed_Title".Translate(siteLabel),
                    letterBody.ToString(),
                    LetterDefOf.PositiveEvent,
                    new GlobalTargetInfo(tile),
                    faction);
            }
            else
            {
                int pct = Mathf.Clamp(Mathf.RoundToInt(remaining / Mathf.Max(1f, maxIntegrity) * 100f), 1, 99);
                letterBody.Append("Rukaya_WorldStrike_SiteDamaged_Body".Translate(
                    missile.Label, siteLabel, Mathf.CeilToInt(remaining), Mathf.CeilToInt(maxIntegrity), pct));

                if (goodwillChanged && faction != null)
                {
                    letterBody.AppendLine();
                    letterBody.AppendLine();
                    letterBody.Append("RelationsWith".Translate(faction.Name) + ": " + missile.goodwillPenalty.ToStringWithSign());
                    faction.TryAppendRelationKindChangedInfo(letterBody, prevKind, faction.PlayerRelationKind);
                }

                Find.LetterStack.ReceiveLetter(
                    "Rukaya_WorldStrike_SiteDamaged_Title".Translate(siteLabel),
                    letterBody.ToString(),
                    LetterDefOf.NeutralEvent,
                    new GlobalTargetInfo(site),
                    faction);
            }
        }

        private static void ResolveGenericWorldEventStrike(WorldObject_RukayaStrikeMissile missile, WorldObject worldObj)
        {
            Faction faction = worldObj.Faction;
            string objLabel = worldObj.LabelCap;
            PlanetTile tile = worldObj.Tile;

            StringBuilder letterBody = new StringBuilder();
            letterBody.Append("Rukaya_WorldStrike_EventDestroyed_Body".Translate(missile.Label, objLabel));

            if (faction != null && !faction.IsPlayer && !faction.def.permanentEnemy && missile.goodwillPenalty != 0)
            {
                FactionRelationKind prevKind = faction.PlayerRelationKind;
                faction.TryAffectGoodwillWith(
                    Faction.OfPlayer,
                    missile.goodwillPenalty,
                    canSendMessage: false,
                    canSendHostilityLetter: true,
                    HistoryEventDefOf.AttackedSettlement);
                letterBody.AppendLine();
                letterBody.AppendLine();
                letterBody.Append("RelationsWith".Translate(faction.Name) + ": " + missile.goodwillPenalty.ToStringWithSign());
                faction.TryAppendRelationKindChangedInfo(letterBody, prevKind, faction.PlayerRelationKind);
            }

            if (worldObj.questTags != null && worldObj.questTags.Count > 0)
                QuestUtility.SendQuestTargetSignals(worldObj.questTags, "Destroyed", worldObj.Named("SUBJECT"));

            WorldComponent_RukayaWorldStrikes.Instance?.RemoveRecord(worldObj.ID);
            worldObj.Destroy();

            Find.LetterStack.ReceiveLetter(
                "Rukaya_WorldStrike_EventDestroyed_Title".Translate(objLabel),
                letterBody.ToString(),
                LetterDefOf.NeutralEvent,
                new GlobalTargetInfo(tile),
                faction);
        }

        private static bool ApplyFallbackDamage(out float remaining, out float maxIntegrity)
        {
            remaining = 0f;
            maxIntegrity = 100f;
            return true;
        }

        private static bool HasAnyOtherBase(Settlement defeatedBase)
        {
            if (defeatedBase?.Faction == null)
                return false;
            List<Settlement> settlements = Find.WorldObjects.Settlements;
            for (int i = 0; i < settlements.Count; i++)
            {
                Settlement s = settlements[i];
                if (s != null && s != defeatedBase && !s.Destroyed && s.Faction == defeatedBase.Faction)
                    return true;
            }
            return false;
        }
    }
}
