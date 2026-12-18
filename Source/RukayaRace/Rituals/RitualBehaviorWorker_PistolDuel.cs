using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace RukayaRace.Rituals
{
    public class RitualBehaviorWorker_PistolDuel : RitualBehaviorWorker
    {
        public const int DuelistOffset = 3;

        public RitualBehaviorWorker_PistolDuel()
        {
        }

        public RitualBehaviorWorker_PistolDuel(RitualBehaviorDef def)
            : base(def)
        {
        }

        public static bool TryResolveDuelPositions(
            IntVec3 center,
            Map map,
            out IntVec3 pos0,
            out IntVec3 pos1,
            out Rot4 rot0,
            out Rot4 rot1)
        {
            pos0 = IntVec3.Invalid;
            pos1 = IntVec3.Invalid;
            rot0 = Rot4.East;
            rot1 = Rot4.West;
            if (map == null || !center.InBounds(map))
            {
                return false;
            }

            Room centerRoom = center.GetRoom(map);
            if (IsAxisValid(center, map, centerRoom, IntVec3.East * DuelistOffset, Rot4.East, Rot4.West, out pos0, out pos1, out rot0, out rot1))
            {
                return true;
            }
            if (IsAxisValid(center, map, centerRoom, IntVec3.North * DuelistOffset, Rot4.North, Rot4.South, out pos0, out pos1, out rot0, out rot1))
            {
                return true;
            }
            return false;
        }

        private static bool IsAxisValid(
            IntVec3 center,
            Map map,
            Room centerRoom,
            IntVec3 halfDelta,
            Rot4 rotA,
            Rot4 rotB,
            out IntVec3 posA,
            out IntVec3 posB,
            out Rot4 outRotA,
            out Rot4 outRotB)
        {
            posA = center - halfDelta;
            posB = center + halfDelta;
            outRotA = rotA;
            outRotB = rotB;

            if (!posA.InBounds(map) || !posB.InBounds(map))
            {
                return false;
            }
            if (!posA.Standable(map) || !posB.Standable(map))
            {
                return false;
            }
            if (posA.GetRoom(map) != centerRoom || posB.GetRoom(map) != centerRoom)
            {
                return false;
            }
            return GenSight.LineOfSight(posA, posB, map, skipFirstCell: true);
        }

        public override string CanStartRitualNow(TargetInfo target, Precept_Ritual ritual, Pawn selectedPawn = null, Dictionary<string, Pawn> forcedForRole = null)
        {
            if (ritual != null && ritual.abilityOnCooldownUntilTick > Find.TickManager.TicksGame)
            {
                int remaining = ritual.abilityOnCooldownUntilTick - Find.TickManager.TicksGame;
                return "AbilityOnCooldown".Translate(remaining.ToStringTicksToPeriod()).Resolve();
            }

            string baseReason = base.CanStartRitualNow(target, ritual, selectedPawn, forcedForRole);
            if (!baseReason.NullOrEmpty())
            {
                return baseReason;
            }

            if (target.Map == null || !TryResolveDuelPositions(target.CenterCell, target.Map, out _, out _, out _, out _))
            {
                return "Rukaya_PistolDuel_NeedSpace".Translate().Resolve();
            }

            return null;
        }

        public override void DrawPreviewOnTarget(TargetInfo targetInfo)
        {
            base.DrawPreviewOnTarget(targetInfo);
            GenDraw.DrawRadiusRing(targetInfo.CenterCell, 5.9f);
        }

        protected override LordJob CreateLordJob(TargetInfo target, Pawn organizer, Precept_Ritual ritual, RitualObligation obligation, RitualRoleAssignments assignments)
        {
            return new LordJob_Ritual_PistolDuel(target, ritual, obligation, def.stages, assignments, organizer);
        }
    }
}
