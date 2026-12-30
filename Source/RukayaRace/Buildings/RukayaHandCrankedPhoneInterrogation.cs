using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RukayaRace.Buildings
{
    [DefOf]
    public static class RukayaHandCrankedPhoneDefOf
    {
        public static ThingDef Rukaya_HandCrankedPhone;
        public static RecipeDef Rukaya_HandCrankedPhone_ReduceResistance;
        [MayRequireIdeology]
        public static RecipeDef Rukaya_HandCrankedPhone_ReduceWill;
        public static RecipeDef Rukaya_HandCrankedPhone_BreakLoyalty;
        public static PrisonerInteractionModeDef Rukaya_HandCrankedPhone_AutoInterrogate;
        public static HediffDef Rukaya_HandCrankedPhone_ElectricShock;
        public static HediffDef Rukaya_HandCrankedPhone_OverloadComa;
        public static HediffDef Rukaya_HandCrankedPhone_NeuralTrauma;
        public static ThoughtDef Rukaya_HandCrankedPhone_InterrogatedMood;
        public static ThoughtDef Rukaya_HandCrankedPhone_InterrogatedOpinion;

        static RukayaHandCrankedPhoneDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(RukayaHandCrankedPhoneDefOf));
        }
    }

    [StaticConstructorOnStartup]
    public static class RukayaHandCrankedPhoneRecipeRegistration
    {
        private static readonly FieldInfo AllRecipesCachedField =
            AccessTools.Field(typeof(ThingDef), "allRecipesCached");

        static RukayaHandCrankedPhoneRecipeRegistration()
        {
            RecipeDef resRecipe = RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ReduceResistance;
            RecipeDef willRecipe = ModsConfig.IdeologyActive ? RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ReduceWill : null;
            RecipeDef breakRecipe = RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_BreakLoyalty;
            ThingDef phoneDef = RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone;
            CompProperties_Facility phoneFacility = phoneDef?.GetCompProperties<CompProperties_Facility>();
            if (phoneFacility != null && phoneFacility.linkableBuildings == null)
                phoneFacility.linkableBuildings = new List<ThingDef>();

            foreach (ThingDef def in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                if (def.race != null && def.race.Humanlike && (resRecipe != null || willRecipe != null || breakRecipe != null))
                {
                    if (def.recipes == null)
                        def.recipes = new List<RecipeDef>();

                    bool changed = false;
                    if (resRecipe != null && !def.recipes.Contains(resRecipe))
                    {
                        def.recipes.Add(resRecipe);
                        changed = true;
                    }
                    if (willRecipe != null && !def.recipes.Contains(willRecipe))
                    {
                        def.recipes.Add(willRecipe);
                        changed = true;
                    }
                    if (breakRecipe != null && !def.recipes.Contains(breakRecipe))
                    {
                        def.recipes.Add(breakRecipe);
                        changed = true;
                    }

                    if (changed)
                        AllRecipesCachedField?.SetValue(def, null);
                }

                // Fallback bidirectional facility registration for all beds (including modded beds without EndTable).
                if (phoneDef != null && phoneFacility != null && def.IsBed)
                {
                    CompProperties_AffectedByFacilities affected = def.GetCompProperties<CompProperties_AffectedByFacilities>();
                    if (affected != null)
                    {
                        if (affected.linkableFacilities == null)
                            affected.linkableFacilities = new List<ThingDef>();
                        if (!affected.linkableFacilities.Contains(phoneDef))
                            affected.linkableFacilities.Add(phoneDef);
                        if (!phoneFacility.linkableBuildings.Contains(def))
                            phoneFacility.linkableBuildings.Add(def);
                    }
                }
            }
        }
    }

    public static class RukayaHandCrankedPhoneUtility
    {
        public const float MaxOutdoorDistance = 8f;
        private const float MinConsciousnessForAutoQueue = 0.45f;
        private const float MaxBloodLossForAutoQueue = 0.45f;

        public static bool ColonyHasAnyHandCrankedPhone(Map map)
        {
            if (map == null || RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone == null)
                return false;

            List<Building> list = map.listerBuildings.AllBuildingsColonistOfDef(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone);
            for (int i = 0; i < list.Count; i++)
            {
                Building b = list[i];
                if (b != null && b.Spawned && !b.Destroyed && b.Faction == Faction.OfPlayer)
                    return true;
            }
            return false;
        }

        public static Building FindUsableHandCrankedPhoneFor(Pawn prisoner)
        {
            if (prisoner == null || !prisoner.Spawned || prisoner.Map == null || RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone == null)
                return null;

            Map map = prisoner.Map;
            Building_Bed bed = prisoner.CurrentBed() ?? prisoner.ownership?.OwnedBed;
            if (bed != null && bed.Spawned && bed.Map == map)
            {
                CompAffectedByFacilities affected = bed.GetComp<CompAffectedByFacilities>();
                if (affected != null)
                {
                    List<Thing> linked = affected.LinkedFacilitiesListForReading;
                    for (int i = 0; i < linked.Count; i++)
                    {
                        if (linked[i] is Building b && b.def == RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone && b.Spawned && !b.Destroyed && b.Faction == Faction.OfPlayer)
                            return b;
                    }
                }
            }

            IntVec3 refPos = bed != null && bed.Spawned && bed.Map == map ? bed.Position : prisoner.Position;
            Room room = refPos.GetRoom(map);
            List<Building> phones = map.listerBuildings.AllBuildingsColonistOfDef(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone);
            if (phones.Count == 0)
                return null;

            if (room != null && !room.PsychologicallyOutdoors)
            {
                for (int i = 0; i < phones.Count; i++)
                {
                    Building b = phones[i];
                    if (b != null && b.Spawned && !b.Destroyed && b.Faction == Faction.OfPlayer && b.GetRoom() == room)
                        return b;
                }
                return null;
            }

            Building best = null;
            float bestDistSq = MaxOutdoorDistance * MaxOutdoorDistance;
            for (int i = 0; i < phones.Count; i++)
            {
                Building b = phones[i];
                if (b == null || !b.Spawned || b.Destroyed || b.Faction != Faction.OfPlayer)
                    continue;
                float dSq = b.Position.DistanceToSquared(refPos);
                if (dSq <= bestDistSq)
                {
                    bestDistSq = dSq;
                    best = b;
                }
            }
            return best;
        }

        public static bool HasUsableHandCrankedPhoneFor(Pawn prisoner) => FindUsableHandCrankedPhoneFor(prisoner) != null;

        public static bool IsInShockCooldown(Pawn prisoner)
        {
            if (prisoner?.health?.hediffSet == null)
                return false;
            if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ElectricShock != null
                && prisoner.health.hediffSet.HasHediff(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ElectricShock))
                return true;
            if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_OverloadComa != null
                && prisoner.health.hediffSet.HasHediff(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_OverloadComa))
                return true;
            return false;
        }

        public static bool HasSevereBloodLoss(Pawn prisoner)
        {
            if (prisoner?.health?.hediffSet == null)
                return false;
            Hediff bl = prisoner.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.BloodLoss);
            return bl != null && bl.Severity >= MaxBloodLossForAutoQueue;
        }

        public static bool IsHandCrankedPhoneRecipe(RecipeDef recipe)
        {
            if (recipe == null)
                return false;
            return recipe == RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ReduceResistance
                || (ModsConfig.IdeologyActive && recipe == RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ReduceWill);
        }

        public static Bill FindExistingHandCrankedPhoneBill(Pawn prisoner)
        {
            if (prisoner?.BillStack?.Bills == null)
                return null;
            return prisoner.BillStack.Bills.FirstOrDefault(b => IsHandCrankedPhoneRecipe(b.recipe));
        }

        public static void RemoveAllHandCrankedPhoneBills(Pawn prisoner)
        {
            if (prisoner?.BillStack?.Bills == null)
                return;
            for (int i = prisoner.BillStack.Bills.Count - 1; i >= 0; i--)
            {
                if (IsHandCrankedPhoneRecipe(prisoner.BillStack.Bills[i].recipe))
                    prisoner.BillStack.Bills.RemoveAt(i);
            }
        }

        public static RecipeDef ResolveAutoRecipe(Pawn prisoner)
        {
            if (prisoner?.guest == null || !prisoner.IsPrisonerOfColony)
                return null;

            if (ModsConfig.IdeologyActive && RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ReduceWill != null)
            {
                bool wantsWill = prisoner.guest.IsInteractionEnabled(PrisonerInteractionModeDefOf.Enslave)
                    || prisoner.guest.IsInteractionEnabled(PrisonerInteractionModeDefOf.ReduceWill);
                if (wantsWill)
                    return prisoner.guest.will > 0f ? RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ReduceWill : null;
            }

            if (prisoner.guest.Recruitable && prisoner.guest.resistance > 0f)
                return RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ReduceResistance;

            // Unwaveringly loyal prisoners fall back to reducing will when Ideology is active.
            if (!prisoner.guest.Recruitable && ModsConfig.IdeologyActive
                && RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ReduceWill != null
                && prisoner.guest.will > 0f)
                return RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ReduceWill;

            return null;
        }

        public static bool CanSafelyAutoQueue(Pawn prisoner, RecipeDef recipe)
        {
            if (prisoner == null || recipe == null || !prisoner.Spawned || prisoner.BillStack == null)
                return false;
            if (!prisoner.IsPrisonerOfColony || prisoner.DevelopmentalStage.Baby())
                return false;
            if (FindExistingHandCrankedPhoneBill(prisoner) != null)
                return false;
            if (prisoner.health?.capacities == null || prisoner.health.capacities.GetLevel(PawnCapacityDefOf.Consciousness) <= MinConsciousnessForAutoQueue)
                return false;
            if (IsInShockCooldown(prisoner) || HasSevereBloodLoss(prisoner))
                return false;
            if (!HasUsableHandCrankedPhoneFor(prisoner))
                return false;
            return recipe.Worker.AvailableOnNow(prisoner);
        }

        public static void TryQueueAutoInterrogation(Pawn prisoner, bool fromUserToggle)
        {
            if (prisoner?.guest == null || !prisoner.IsPrisonerOfColony)
                return;

            RecipeDef recipe = ResolveAutoRecipe(prisoner);
            if (recipe == null)
            {
                RemoveAllHandCrankedPhoneBills(prisoner);
                if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate != null
                    && prisoner.guest.IsInteractionEnabled(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate))
                {
                    prisoner.guest.ToggleNonExclusiveInteraction(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate, false);
                    Messages.Message(
                        "Rukaya_HandCrankedPhone_AutoComplete".Translate(prisoner.LabelShort, prisoner.Named("PRISONER")),
                        prisoner,
                        MessageTypeDefOf.PositiveEvent);
                }
                return;
            }

            Bill existing = FindExistingHandCrankedPhoneBill(prisoner);
            if (existing != null && existing.recipe != recipe)
            {
                RemoveAllHandCrankedPhoneBills(prisoner);
            }

            if (CanSafelyAutoQueue(prisoner, recipe))
            {
                HealthCardUtility.CreateSurgeryBill(prisoner, recipe, null, null, sendMessages: false);
                return;
            }

            if (fromUserToggle)
            {
                if (!HasUsableHandCrankedPhoneFor(prisoner))
                {
                    Messages.Message(
                        "Rukaya_HandCrankedPhone_NoPhoneNearby".Translate(prisoner.LabelShort, prisoner.Named("PRISONER")),
                        prisoner,
                        MessageTypeDefOf.NeutralEvent,
                        historical: false);
                }
                else if (IsInShockCooldown(prisoner))
                {
                    Messages.Message(
                        "Rukaya_HandCrankedPhone_WaitingCooldown".Translate(prisoner.LabelShort, prisoner.Named("PRISONER")),
                        prisoner,
                        MessageTypeDefOf.NeutralEvent,
                        historical: false);
                }
            }
        }

        public static float OperatorFactor(Pawn billDoer)
        {
            if (billDoer?.skills == null)
                return 1f;
            int social = billDoer.skills.GetSkill(SkillDefOf.Social)?.Level ?? 0;
            int medicine = billDoer.skills.GetSkill(SkillDefOf.Medicine)?.Level ?? 0;
            int best = Math.Max(social, medicine);
            return Mathf.Clamp(0.75f + 0.05f * best, 0.75f, 1.50f);
        }

        public static void ApplyInterrogationAftereffects(Pawn prisoner, Pawn billDoer)
        {
            if (prisoner == null)
                return;

            // Visual sparks and brief electrical glow.
            if (prisoner.Spawned && prisoner.Map != null)
            {
                Vector3 pos = prisoner.DrawPos;
                FleckMaker.ThrowMicroSparks(pos, prisoner.Map);
                FleckMaker.ThrowLightningGlow(pos, prisoner.Map, 0.85f);
            }

            // Cooldown & shock hediff (0.75 days).
            if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ElectricShock != null)
            {
                Hediff existing = prisoner.health.hediffSet.GetFirstHediffOfDef(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ElectricShock);
                if (existing != null)
                {
                    HediffComp_Disappears comp = existing.TryGetComp<HediffComp_Disappears>();
                    if (comp != null)
                        comp.ticksToDisappear = comp.Props.disappearsAfterTicks.RandomInRange;
                }
                else
                {
                    prisoner.health.AddHediff(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_ElectricShock);
                }
            }

            // 1-2 minor electrical burns on safe external non-vital parts.
            ApplyExternalElectricBurns(prisoner, billDoer, minCount: 1, maxCount: 2, minDmg: 2, maxDmg: 4);

            // Negative mood and social memories.
            if (!prisoner.Dead && prisoner.needs?.mood?.thoughts?.memories != null)
            {
                if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_InterrogatedMood != null)
                    prisoner.needs.mood.thoughts.memories.TryGainMemory(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_InterrogatedMood);
                if (billDoer != null && RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_InterrogatedOpinion != null)
                    prisoner.needs.mood.thoughts.memories.TryGainMemory(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_InterrogatedOpinion, billDoer);
            }
        }

        public static void ApplyExternalElectricBurns(Pawn prisoner, Pawn billDoer, int minCount, int maxCount, int minDmg, int maxDmg)
        {
            if (prisoner == null)
                return;

            DamageDef burnDef = DamageDefOf.ElectricalBurn ?? DamageDefOf.Burn;
            List<BodyPartRecord> safeParts = prisoner.health.hediffSet
                .GetNotMissingParts(BodyPartHeight.Undefined, BodyPartDepth.Outside)
                .Where(p => IsSafeBurnPart(p, prisoner))
                .ToList();

            if (safeParts.Count == 0)
                return;

            int burnCount = Math.Min(Rand.RangeInclusive(minCount, maxCount), safeParts.Count);
            for (int i = 0; i < burnCount; i++)
            {
                BodyPartRecord part = safeParts.RandomElement();
                safeParts.Remove(part);
                DamageInfo dinfo = new DamageInfo(
                    burnDef,
                    Rand.RangeInclusive(minDmg, maxDmg),
                    armorPenetration: 1f,
                    instigator: billDoer,
                    hitPart: part,
                    spawnFilth: false);
                prisoner.TakeDamage(dinfo);
                if (prisoner.Dead)
                    break;
            }
        }

        private static bool IsSafeBurnPart(BodyPartRecord part, Pawn pawn)
        {
            if (part?.def == null)
                return false;
            if (pawn.health.hediffSet.GetPartHealth(part) <= 8f)
                return false;

            string name = part.def.defName;
            if (name == "Brain" || name == "Heart" || name == "Head" || name == "Neck" || name == "Eye" || name == "Jaw")
                return false;
            if (part.def.tags != null && (part.def.tags.Contains(BodyPartTagDefOf.ConsciousnessSource) || part.def.tags.Contains(BodyPartTagDefOf.BloodPumpingSource)))
                return false;
            return true;
        }
    }

    public abstract class Recipe_RukayaHandCrankedPhoneInterrogationBase : Recipe_Surgery
    {
        protected abstract bool HasRemainingTargetValue(Pawn pawn);
        protected abstract void ApplyReduction(Pawn pawn, Pawn billDoer);

        public override bool AvailableOnNow(Thing thing, BodyPartRecord part = null)
        {
            if (!(thing is Pawn pawn))
                return false;
            if (!pawn.IsPrisonerOfColony || pawn.DevelopmentalStage.Baby() || pawn.guest == null)
                return false;
            if (!HasRemainingTargetValue(pawn))
                return false;
            if (pawn.MapHeld == null || !RukayaHandCrankedPhoneUtility.ColonyHasAnyHandCrankedPhone(pawn.MapHeld))
                return false;
            return base.AvailableOnNow(thing, part);
        }

        public override AcceptanceReport AvailableReport(Thing thing, BodyPartRecord part = null)
        {
            if (!AvailableOnNow(thing, part))
                return false;

            Pawn pawn = (Pawn)thing;
            if (!RukayaHandCrankedPhoneUtility.HasUsableHandCrankedPhoneFor(pawn))
                return "Rukaya_HandCrankedPhone_NoPhoneNearbyReport".Translate();
            if (RukayaHandCrankedPhoneUtility.IsInShockCooldown(pawn))
                return "Rukaya_HandCrankedPhone_InCooldownReport".Translate();
            return true;
        }

        public override bool CompletableEver(Pawn surgeryTarget)
        {
            if (!base.CompletableEver(surgeryTarget))
                return false;
            if (surgeryTarget == null || !surgeryTarget.IsPrisonerOfColony || surgeryTarget.guest == null)
                return false;
            if (!HasRemainingTargetValue(surgeryTarget))
                return false;
            return RukayaHandCrankedPhoneUtility.HasUsableHandCrankedPhoneFor(surgeryTarget);
        }

        public override void CheckForWarnings(Pawn medPawn)
        {
            base.CheckForWarnings(medPawn);
            if (!RukayaHandCrankedPhoneUtility.HasUsableHandCrankedPhoneFor(medPawn))
            {
                Messages.Message(
                    "Rukaya_HandCrankedPhone_NoPhoneNearby".Translate(medPawn.LabelShort, medPawn.Named("PRISONER")),
                    medPawn,
                    MessageTypeDefOf.NeutralEvent,
                    historical: false);
            }
            else if (RukayaHandCrankedPhoneUtility.IsInShockCooldown(medPawn))
            {
                Messages.Message(
                    "Rukaya_HandCrankedPhone_WaitingCooldown".Translate(medPawn.LabelShort, medPawn.Named("PRISONER")),
                    medPawn,
                    MessageTypeDefOf.NeutralEvent,
                    historical: false);
            }
        }

        public override void ApplyOnPawn(Pawn pawn, BodyPartRecord part, Pawn billDoer, List<Thing> ingredients, Bill bill)
        {
            if (pawn == null || !pawn.IsPrisonerOfColony || pawn.guest == null)
                return;
            if (!RukayaHandCrankedPhoneUtility.HasUsableHandCrankedPhoneFor(pawn))
            {
                Messages.Message(
                    "Rukaya_HandCrankedPhone_NoPhoneNearby".Translate(pawn.LabelShort, pawn.Named("PRISONER")),
                    pawn,
                    MessageTypeDefOf.NeutralEvent,
                    historical: false);
                return;
            }

            ApplyReduction(pawn, billDoer);
            RukayaHandCrankedPhoneUtility.ApplyInterrogationAftereffects(pawn, billDoer);

            if (IsViolationOnPawn(pawn, part, Faction.OfPlayer))
                ReportViolation(pawn, billDoer, pawn.HomeFaction, -10, HistoryEventDefOf.PerformedHarmfulSurgery);

            OnSurgerySuccess(pawn, part, billDoer, ingredients, bill);
        }
    }

    public class Recipe_RukayaHandCrankedPhoneReduceResistance : Recipe_RukayaHandCrankedPhoneInterrogationBase
    {
        private const float BaseResistanceReduction = 3.5f;

        protected override bool HasRemainingTargetValue(Pawn pawn)
        {
            return pawn.guest.Recruitable && pawn.guest.resistance > 0f;
        }

        protected override void ApplyReduction(Pawn pawn, Pawn billDoer)
        {
            float before = pawn.guest.resistance;
            float reduction = BaseResistanceReduction * RukayaHandCrankedPhoneUtility.OperatorFactor(billDoer);
            float actual = Mathf.Min(before, reduction);
            pawn.guest.resistance = Mathf.Max(0f, before - actual);

            if (pawn.Spawned && pawn.Map != null)
            {
                Vector3 motePos = billDoer != null && billDoer.Spawned ? (billDoer.DrawPos + pawn.DrawPos) * 0.5f : pawn.DrawPos;
                string beforeStr = (before > 0f ? Mathf.Max(0.1f, before) : 0f).ToString("F1");
                string afterStr = (pawn.guest.resistance > 0f ? Mathf.Max(0.1f, pawn.guest.resistance) : 0f).ToString("F1");
                MoteMaker.ThrowText(motePos, pawn.Map, "TextMote_ResistanceReduced".Translate(beforeStr, afterStr), 8f);
            }

            if (pawn.guest.resistance <= 0f)
            {
                string wardenName = billDoer != null ? billDoer.LabelShort : "—";
                TaggedString msg = "MessagePrisonerResistanceBroken".Translate(
                    pawn.LabelShort,
                    wardenName,
                    (billDoer ?? pawn).Named("WARDEN"),
                    pawn.Named("PRISONER"));
                if (pawn.guest.IsInteractionEnabled(PrisonerInteractionModeDefOf.AttemptRecruit))
                    msg += " " + "MessagePrisonerResistanceBroken_RecruitAttempsWillBegin".Translate();
                Messages.Message(msg, pawn, MessageTypeDefOf.PositiveEvent);

                if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate != null
                    && pawn.guest.IsInteractionEnabled(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate)
                    && RukayaHandCrankedPhoneUtility.ResolveAutoRecipe(pawn) == null)
                {
                    pawn.guest.ToggleNonExclusiveInteraction(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate, false);
                }
            }
        }
    }

    public class Recipe_RukayaHandCrankedPhoneReduceWill : Recipe_RukayaHandCrankedPhoneInterrogationBase
    {
        private const float BaseWillReduction = 3.0f;

        protected override bool HasRemainingTargetValue(Pawn pawn)
        {
            return ModsConfig.IdeologyActive && pawn.guest.will > 0f;
        }

        protected override void ApplyReduction(Pawn pawn, Pawn billDoer)
        {
            float before = pawn.guest.will;
            float reduction = BaseWillReduction * RukayaHandCrankedPhoneUtility.OperatorFactor(billDoer);
            float actual = Mathf.Min(before, reduction);
            pawn.guest.will = Mathf.Max(0f, before - actual);

            if (pawn.Spawned && pawn.Map != null)
            {
                Vector3 motePos = billDoer != null && billDoer.Spawned ? (billDoer.DrawPos + pawn.DrawPos) * 0.5f : pawn.DrawPos;
                MoteMaker.ThrowText(
                    motePos,
                    pawn.Map,
                    "TextMote_WillReduced".Translate(before.ToString("F1"), pawn.guest.will.ToString("F1")),
                    8f);
            }

            if (pawn.guest.will <= 0f)
            {
                TaggedString msg = "MessagePrisonerWillBroken".Translate(billDoer ?? pawn, pawn);
                Messages.Message(msg, pawn, MessageTypeDefOf.PositiveEvent);

                if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate != null
                    && pawn.guest.IsInteractionEnabled(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate)
                    && RukayaHandCrankedPhoneUtility.ResolveAutoRecipe(pawn) == null)
                {
                    pawn.guest.ToggleNonExclusiveInteraction(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate, false);
                }
            }
        }
    }

    public class Recipe_RukayaHandCrankedPhoneBreakLoyalty : Recipe_RukayaHandCrankedPhoneInterrogationBase
    {
        protected override bool HasRemainingTargetValue(Pawn pawn)
        {
            return !pawn.guest.Recruitable;
        }

        public override TaggedString GetConfirmation(Pawn pawn)
        {
            return "Rukaya_HandCrankedPhone_BreakLoyaltyConfirm".Translate(pawn.LabelShort, pawn.Named("PRISONER"));
        }

        protected override void ApplyReduction(Pawn pawn, Pawn billDoer)
        {
            // Unused because ApplyOnPawn performs the complete overload settlement.
        }

        public override void ApplyOnPawn(Pawn pawn, BodyPartRecord part, Pawn billDoer, List<Thing> ingredients, Bill bill)
        {
            if (pawn == null || !pawn.IsPrisonerOfColony || pawn.guest == null)
                return;
            if (!RukayaHandCrankedPhoneUtility.HasUsableHandCrankedPhoneFor(pawn))
            {
                Messages.Message(
                    "Rukaya_HandCrankedPhone_NoPhoneNearby".Translate(pawn.LabelShort, pawn.Named("PRISONER")),
                    pawn,
                    MessageTypeDefOf.NeutralEvent,
                    historical: false);
                return;
            }
            if (pawn.guest.Recruitable)
                return;

            // 1. Break unwavering loyalty & wipe resistance/will.
            pawn.guest.Recruitable = true;
            pawn.guest.resistance = 0f;
            if (ModsConfig.IdeologyActive)
            {
                pawn.guest.will = 0f;
                if (pawn.ideo != null)
                    pawn.ideo.OffsetCertainty(-0.5f * pawn.ideo.Certainty);
            }

            // 2. Wipe temporary mood memories and social memories (aligned with Anomaly Brainwipe).
            MemoryThoughtHandler memories = pawn.needs?.mood?.thoughts?.memories;
            if (memories != null)
            {
                List<Thought_Memory> toRemove = new List<Thought_Memory>();
                foreach (Thought_Memory memory in memories.Memories)
                {
                    if ((memory.MoodOffset() != 0f && memory.DurationTicks > 0) || memory is ISocialThought)
                        toRemove.Add(memory);
                }
                for (int i = 0; i < toRemove.Count; i++)
                    memories.RemoveMemory(toRemove[i]);
            }

            // 3. Turn off auto-interrogate and clear pending regular bills.
            if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate != null
                && pawn.guest.IsInteractionEnabled(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate))
            {
                pawn.guest.ToggleNonExclusiveInteraction(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate, false);
            }
            RukayaHandCrankedPhoneUtility.RemoveAllHandCrankedPhoneBills(pawn);

            // 4. Severe multi-day coma scaled by operator's best of Social/Medicine (7.0 -> 4.5 days).
            int social = billDoer?.skills?.GetSkill(SkillDefOf.Social)?.Level ?? 0;
            int medicine = billDoer?.skills?.GetSkill(SkillDefOf.Medicine)?.Level ?? 0;
            int bestSkill = Math.Max(social, medicine);
            float comaDays = Mathf.Lerp(7.0f, 4.5f, Mathf.Clamp01(bestSkill / 15f));
            int comaTicks = Mathf.RoundToInt(comaDays * 60000f);

            if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_OverloadComa != null)
            {
                Hediff coma = pawn.health.hediffSet.GetFirstHediffOfDef(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_OverloadComa);
                if (coma != null)
                {
                    coma.TryGetComp<HediffComp_Disappears>()?.SetDuration(comaTicks);
                }
                else
                {
                    coma = HediffMaker.MakeHediff(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_OverloadComa, pawn);
                    coma.TryGetComp<HediffComp_Disappears>()?.SetDuration(comaTicks);
                    pawn.health.AddHediff(coma);
                }
            }

            // 5. Long neural trauma (~15 days recovery).
            if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_NeuralTrauma != null)
            {
                Hediff trauma = pawn.health.hediffSet.GetFirstHediffOfDef(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_NeuralTrauma);
                if (trauma != null)
                    trauma.Severity = 1.0f;
                else
                    pawn.health.AddHediff(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_NeuralTrauma);
            }

            // 6. Risk of permanent brain electrical burn scar (35% -> min 15% based on Medicine).
            bool causedBrainScar = false;
            float scarChance = Mathf.Max(0.15f, 0.35f - 0.012f * medicine);
            BodyPartRecord brain = pawn.health.hediffSet.GetBrain();
            if (brain != null
                && !pawn.health.hediffSet.PartIsMissing(brain)
                && pawn.health.hediffSet.GetPartHealth(brain) > 6f
                && Rand.Chance(scarChance))
            {
                DamageDef burnDef = DamageDefOf.ElectricalBurn ?? DamageDefOf.Burn;
                HediffDef injuryDef = burnDef.hediff ?? DamageDefOf.Burn.hediff;
                Hediff scar = HediffMaker.MakeHediff(injuryDef, pawn, brain);
                scar.Severity = Rand.RangeInclusive(2, 3);
                HediffComp_GetsPermanent perm = scar.TryGetComp<HediffComp_GetsPermanent>();
                if (perm != null)
                    perm.IsPermanent = true;
                pawn.health.AddHediff(scar, brain);
                causedBrainScar = true;
            }

            // 7. Multiple external electrical burns on non-vital parts.
            RukayaHandCrankedPhoneUtility.ApplyExternalElectricBurns(pawn, billDoer, minCount: 3, maxCount: 4, minDmg: 3, maxDmg: 5);

            // 8. Heavy electrical burst VFX & sound.
            if (pawn.Spawned && pawn.Map != null)
            {
                Vector3 pos = pawn.DrawPos;
                FleckMaker.ThrowMicroSparks(pos, pawn.Map);
                FleckMaker.ThrowMicroSparks(pos, pawn.Map);
                FleckMaker.ThrowLightningGlow(pos, pawn.Map, 1.8f);
                SoundDef empSound = DefDatabase<SoundDef>.GetNamedSilentFail("Explosion_EMP");
                empSound?.PlayOneShot(new TargetInfo(pawn.Position, pawn.Map));
            }

            // 9. Stronger diplomatic violation penalty.
            if (IsViolationOnPawn(pawn, part, Faction.OfPlayer))
                ReportViolation(pawn, billDoer, pawn.HomeFaction, -25, HistoryEventDefOf.PerformedHarmfulSurgery);

            OnSurgerySuccess(pawn, part, billDoer, ingredients, bill);

            // 10. Summary letter.
            TaggedString letterText = "Rukaya_HandCrankedPhone_BreakLoyaltyLetterText".Translate(
                pawn.LabelShort,
                (billDoer != null ? billDoer.LabelShort : "—"),
                comaDays.ToString("F1"),
                pawn.Named("PRISONER"));
            if (causedBrainScar)
                letterText += "\n\n" + "Rukaya_HandCrankedPhone_BreakLoyaltyBrainScar".Translate(pawn.LabelShort, pawn.Named("PRISONER"));

            Find.LetterStack.ReceiveLetter(
                "Rukaya_HandCrankedPhone_BreakLoyaltyLetterLabel".Translate(pawn.LabelShort, pawn.Named("PRISONER")),
                letterText,
                causedBrainScar ? LetterDefOf.NegativeEvent : LetterDefOf.NeutralEvent,
                new LookTargets(pawn));
        }
    }

    public static class RukayaHandCrankedPhoneHarmonyPatches
    {
        private static readonly MethodInfo SelPawnGetter = AccessTools.PropertyGetter(typeof(ITab), "SelPawn");
        private static readonly AccessTools.FieldRef<Pawn_GuestTracker, Pawn> GuestPawnRef =
            AccessTools.FieldRefAccess<Pawn_GuestTracker, Pawn>("pawn");

        [HarmonyPatch(typeof(ITab_Pawn_Visitor), nameof(ITab_Pawn_Visitor.NonExclusiveInteractionToggled))]
        internal static class NonExclusiveInteractionToggledPatch
        {
            private static void Postfix(ITab_Pawn_Visitor __instance, PrisonerInteractionModeDef mode, bool enabled)
            {
                if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate == null || mode != RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate)
                    return;

                Pawn selPawn = SelPawnGetter?.Invoke(__instance, null) as Pawn;
                if (selPawn == null)
                    return;

                if (enabled)
                    RukayaHandCrankedPhoneUtility.TryQueueAutoInterrogation(selPawn, fromUserToggle: true);
                else
                    RukayaHandCrankedPhoneUtility.RemoveAllHandCrankedPhoneBills(selPawn);
            }
        }

        [HarmonyPatch(typeof(ITab_Pawn_Visitor), "InteractionModeChanged")]
        internal static class InteractionModeChangedPatch
        {
            private static void Postfix(ITab_Pawn_Visitor __instance)
            {
                if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate == null)
                    return;

                Pawn selPawn = SelPawnGetter?.Invoke(__instance, null) as Pawn;
                if (selPawn?.guest == null || !selPawn.IsPrisonerOfColony)
                    return;
                if (!selPawn.guest.IsInteractionEnabled(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate))
                    return;

                RukayaHandCrankedPhoneUtility.TryQueueAutoInterrogation(selPawn, fromUserToggle: false);
            }
        }

        [HarmonyPatch(typeof(Pawn_GuestTracker), nameof(Pawn_GuestTracker.GuestTrackerTickInterval))]
        internal static class GuestTrackerTickIntervalPatch
        {
            private static void Postfix(Pawn_GuestTracker __instance, int delta)
            {
                if (RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate == null)
                    return;

                Pawn pawn = GuestPawnRef(__instance);
                if (pawn == null || !pawn.IsHashIntervalTick(2500, delta))
                    return;
                if (!pawn.IsPrisonerOfColony)
                    return;
                if (!__instance.IsInteractionEnabled(RukayaHandCrankedPhoneDefOf.Rukaya_HandCrankedPhone_AutoInterrogate))
                    return;

                RukayaHandCrankedPhoneUtility.TryQueueAutoInterrogation(pawn, fromUserToggle: false);
            }
        }
    }
}
