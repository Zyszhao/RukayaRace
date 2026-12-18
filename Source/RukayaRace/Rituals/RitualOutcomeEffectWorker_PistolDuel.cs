using System.Collections.Generic;
using RimWorld;
using Verse;

namespace RukayaRace.Rituals
{
    public class RitualOutcomeEffectWorker_PistolDuel : RitualOutcomeEffectWorker
    {
        public RitualOutcomeEffectWorker_PistolDuel()
        {
            compDatas = new List<RitualOutcomeComp_Data>();
        }

        public RitualOutcomeEffectWorker_PistolDuel(RitualOutcomeEffectDef def)
            : base(def)
        {
            compDatas ??= new List<RitualOutcomeComp_Data>();
        }

        public override void Apply(float progress, Dictionary<Pawn, int> totalPresence, LordJob_Ritual jobRitual)
        {
            // All outcome rewards are handled cleanly in LordJob_Ritual_PistolDuel.Reward().
        }

        public override void ExposeData()
        {
            base.ExposeData();
            compDatas ??= new List<RitualOutcomeComp_Data>();
        }
    }
}
