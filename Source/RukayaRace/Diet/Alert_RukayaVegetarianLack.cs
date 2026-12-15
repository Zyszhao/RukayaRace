using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RukayaRace.Diet
{
    public abstract class Alert_RukayaDietBase : Alert
    {
        private readonly List<GlobalTargetInfo> targets = new List<GlobalTargetInfo>();
        private readonly List<string> targetDescriptions = new List<string>();
        private bool anySevere;

        protected abstract RukayaDietKind RequiredKind { get; }
        protected abstract string AlertLabelKey { get; }
        protected abstract string AlertPawnKey { get; }
        protected abstract string AlertDescriptionKey { get; }

        protected Alert_RukayaDietBase()
        {
            defaultPriority = AlertPriority.Medium;
        }

        public override string GetLabel() => AlertLabelKey.Translate();

        public override AlertPriority Priority => anySevere ? AlertPriority.High : AlertPriority.Medium;

        private bool IsEligiblePawn(Pawn pawn)
        {
            return RukayaDietUtility.GetDietKind(pawn) == RequiredKind
                && !pawn.Dead && !pawn.Suspended && !pawn.DevelopmentalStage.Baby()
                && pawn.needs?.mood != null
                && (pawn.Faction?.IsPlayer == true || pawn.IsPrisonerOfColony);
        }

        private void CalculateTargets(bool buildDescriptions)
        {
            targets.Clear();
            if (buildDescriptions)
                targetDescriptions.Clear();
            anySevere = false;

            List<Pawn> allPawns = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive;
            for (int i = 0; i < allPawns.Count; i++)
            {
                Pawn pawn = allPawns[i];
                if (!IsEligiblePawn(pawn))
                    continue;
                Gene_RukayaDiet gene = RukayaDietUtility.GetDietGene(pawn);
                if (gene == null)
                    continue;
                int elapsedTicks = gene.TicksSinceSatisfied;
                int stage = RukayaDietUtility.LackStage(elapsedTicks);
                if (stage < 0)
                    continue;

                anySevere |= stage == 1;
                targets.Add(pawn);
                if (buildDescriptions)
                {
                    targetDescriptions.Add(AlertPawnKey.Translate(
                        pawn.NameShortColored.Resolve(),
                        GenDate.ToStringTicksToPeriod(elapsedTicks),
                        stage == 1 ? "-10" : "-3").Resolve());
                }
            }
        }

        public override AlertReport GetReport()
        {
            CalculateTargets(false);
            return AlertReport.CulpritsAre(targets);
        }

        public override TaggedString GetExplanation()
        {
            CalculateTargets(true);
            return AlertDescriptionKey.Translate(targetDescriptions.ToLineList("  - "));
        }
    }

    public class Alert_RukayaVegetarianLack : Alert_RukayaDietBase
    {
        protected override RukayaDietKind RequiredKind => RukayaDietKind.Vegan;
        protected override string AlertLabelKey => "Rukaya_DietAlertLabel";
        protected override string AlertPawnKey => "Rukaya_DietAlertPawn";
        protected override string AlertDescriptionKey => "Rukaya_DietAlertDescription";
    }

    public class Alert_RukayaInsectLack : Alert_RukayaDietBase
    {
        protected override RukayaDietKind RequiredKind => RukayaDietKind.Insect;
        protected override string AlertLabelKey => "Rukaya_DietInsectAlertLabel";
        protected override string AlertPawnKey => "Rukaya_DietInsectAlertPawn";
        protected override string AlertDescriptionKey => "Rukaya_DietInsectAlertDescription";
    }

    public class Alert_RukayaBloodLack : Alert_RukayaDietBase
    {
        protected override RukayaDietKind RequiredKind => RukayaDietKind.Blood;
        protected override string AlertLabelKey => "Rukaya_DietBloodAlertLabel";
        protected override string AlertPawnKey => "Rukaya_DietBloodAlertPawn";
        protected override string AlertDescriptionKey => "Rukaya_DietBloodAlertDescription";
    }
}
