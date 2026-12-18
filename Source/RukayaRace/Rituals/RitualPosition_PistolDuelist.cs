using RimWorld;
using Verse;

namespace RukayaRace.Rituals
{
    public class RitualPosition_PistolDuelist : RitualPosition
    {
        public int slot;

        public override PawnStagePosition GetCell(IntVec3 spot, Pawn p, LordJob_Ritual ritual)
        {
            Map map = ritual?.Map ?? p?.Map;
            if (map != null && RitualBehaviorWorker_PistolDuel.TryResolveDuelPositions(spot, map, out IntVec3 pos0, out IntVec3 pos1, out Rot4 rot0, out Rot4 rot1))
            {
                if (slot == 0)
                {
                    return new PawnStagePosition(pos0, null, rot0, highlight);
                }
                return new PawnStagePosition(pos1, null, rot1, highlight);
            }
            return new PawnStagePosition(spot, null, slot == 0 ? Rot4.East : Rot4.West, highlight);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref slot, "slot", 0);
        }
    }
}
