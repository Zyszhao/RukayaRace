using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;
using Verse.Sound;

namespace RukayaRace.Rituals
{
    public class LordJob_Ritual_PistolDuel : LordJob_Ritual
    {
        public const int MaxRounds = 6;
        private const int AimTicks = 55;
        private const int ImpactTimeoutTicks = 90;
        private const int ReactTicks = 45;
        private const int OutroTicks = 90;
        private const int ArrivalTimeoutTicks = 3600;

        private const int PhaseAiming = 0;
        private const int PhaseWaitingImpact = 1;
        private const int PhaseReacting = 2;
        private const int PhaseOutro = 3;

        private List<Pawn> shooters = new List<Pawn>();
        private float grit0 = 100f;
        private float grit1 = 100f;
        private int roundIndex;
        private int activeShooterIdx;
        private int phase;
        private int phaseTicks;
        private int arrivalTicks;
        private int duelTick;
        private int totalShots;
        private int totalHits;
        private int winnerIdx = -1;
        private bool rewarded;

        private int lastFireTick0 = -999;
        private int lastFireTick1 = -999;
        private int lastHitTick0 = -999;
        private int lastHitTick1 = -999;

        private Dictionary<Pawn, int> spectatorAttendance = new Dictionary<Pawn, int>();
        private List<Pawn> tmpSpectatorKeys;
        private List<int> tmpSpectatorTicks;

        private static HediffDef alcoholHighDef;
        private static SoundDef shotRevolverSound;
        private static ThingDef rubberRoundDef;
        private static AnimationDef duelAnimDef;

        private static HediffDef AlcoholHighDef => alcoholHighDef ?? (alcoholHighDef = DefDatabase<HediffDef>.GetNamedSilentFail("AlcoholHigh"));
        private static SoundDef ShotRevolverSound => shotRevolverSound ?? (shotRevolverSound = DefDatabase<SoundDef>.GetNamedSilentFail("Shot_Revolver"));
        private static ThingDef RubberRoundDef => rubberRoundDef ?? (rubberRoundDef = DefDatabase<ThingDef>.GetNamedSilentFail("Bullet_Rukaya_RubberRound"));
        private static AnimationDef DuelAnimDef => duelAnimDef ?? (duelAnimDef = DefDatabase<AnimationDef>.GetNamedSilentFail("Rukaya_PistolDuelAnim"));

        public override bool NeverInRestraints => true;

        public LordJob_Ritual_PistolDuel()
        {
        }

        public LordJob_Ritual_PistolDuel(
            TargetInfo selectedTarget,
            Precept_Ritual ritual,
            RitualObligation obligation,
            List<RitualStage> allStages,
            RitualRoleAssignments assignments,
            Pawn organizer = null)
            : base(selectedTarget, ritual, obligation, allStages, assignments, organizer)
        {
            Pawn s1 = assignments?.FirstAssignedPawn("Shooter1");
            Pawn s2 = assignments?.FirstAssignedPawn("Shooter2");
            if (s1 != null)
            {
                shooters.Add(s1);
            }
            if (s2 != null)
            {
                shooters.Add(s2);
            }
        }

        public int DuelTick => duelTick;
        public bool IsOutro => phase == PhaseOutro;
        public int WinnerIndex => winnerIdx;

        public int IndexOf(Pawn p)
        {
            return shooters.IndexOf(p);
        }

        public Pawn GetOpponent(Pawn p)
        {
            int idx = shooters.IndexOf(p);
            if (idx < 0 || shooters.Count < 2)
            {
                return null;
            }
            return shooters[idx == 0 ? 1 : 0];
        }

        public int GetTicksSinceLastFire(Pawn p)
        {
            int idx = shooters.IndexOf(p);
            if (idx == 0)
            {
                return duelTick - lastFireTick0;
            }
            if (idx == 1)
            {
                return duelTick - lastFireTick1;
            }
            return 9999;
        }

        public int GetTicksSinceLastHit(Pawn p)
        {
            int idx = shooters.IndexOf(p);
            if (idx == 0)
            {
                return duelTick - lastHitTick0;
            }
            if (idx == 1)
            {
                return duelTick - lastHitTick1;
            }
            return 9999;
        }

        public override bool BlocksSocialInteraction(Pawn pawn)
        {
            return shooters.Contains(pawn);
        }

        public override void LordJobTick()
        {
            base.LordJobTick();
            if (rewarded || cancelled)
            {
                return;
            }

            if (selectedTarget.Thing == null || !selectedTarget.Thing.Spawned || shooters.Count < 2 || !AreShootersValid())
            {
                Abort("Rukaya_PistolDuel_CancelUnusable".Translate().Resolve());
                return;
            }

            if (StageIndex < 1)
            {
                arrivalTicks++;
                if (arrivalTicks > ArrivalTimeoutTicks)
                {
                    Abort("Rukaya_PistolDuel_CancelTimeout".Translate().Resolve());
                }
                return;
            }

            duelTick++;
            phaseTicks++;
            MaintainShooterState();
            TrackSpectators();
            UpdateProgressBar();

            switch (phase)
            {
                case PhaseAiming:
                    if (phaseTicks >= AimTicks)
                    {
                        FireCurrentShooter();
                    }
                    break;
                case PhaseWaitingImpact:
                    if (phaseTicks >= ImpactTimeoutTicks)
                    {
                        Pawn shooter = shooters[activeShooterIdx];
                        Pawn target = shooters[1 - activeShooterIdx];
                        Notify_RoundImpact(shooter, target, hit: false);
                    }
                    break;
                case PhaseReacting:
                    if (phaseTicks >= ReactTicks)
                    {
                        AdvanceTurn();
                    }
                    break;
                case PhaseOutro:
                    if (phaseTicks >= OutroTicks)
                    {
                        Reward();
                        ApplyOutcome(1f, showFinishedMessage: false, showFailedMessage: false, cancelled: false);
                    }
                    break;
            }
        }

        private bool AreShootersValid()
        {
            for (int i = 0; i < shooters.Count; i++)
            {
                Pawn p = shooters[i];
                if (p == null || p.Map != Map || p.Downed || p.Dead || p.Drafted || lord == null || !lord.ownedPawns.Contains(p))
                {
                    return false;
                }
            }
            return true;
        }

        private void MaintainShooterState()
        {
            AnimationDef anim = DuelAnimDef;
            for (int i = 0; i < shooters.Count; i++)
            {
                Pawn p = shooters[i];
                Pawn opp = shooters[1 - i];
                IntVec3 delta = opp.Position - p.Position;
                if (Math.Abs(delta.x) >= Math.Abs(delta.z))
                {
                    p.Rotation = delta.x >= 0 ? Rot4.East : Rot4.West;
                }
                else
                {
                    p.Rotation = delta.z >= 0 ? Rot4.North : Rot4.South;
                }

                AnimationWorker_PistolDuel.Active[p] = this;
                if (anim != null && p.Drawer?.renderer != null && p.Drawer.renderer.CurAnimation != anim)
                {
                    p.Drawer.renderer.SetAnimation(anim);
                }
            }
        }

        private void TrackSpectators()
        {
            if (assignments == null)
            {
                return;
            }
            foreach (Pawn s in assignments.SpectatorsForReading)
            {
                if (s != null && s.Map == Map && lord != null && lord.ownedPawns.Contains(s) && !s.Downed && s.Position.DistanceTo(selectedTarget.Cell) <= 14f)
                {
                    spectatorAttendance[s] = spectatorAttendance.GetValueOrDefault(s) + 1;
                }
            }
        }

        private void UpdateProgressBar()
        {
            int maxShots = MaxRounds * 2;
            float baseRatio = phase == PhaseOutro ? 1f : Mathf.Clamp01((float)totalShots / maxShots);
            progressBarOverride = Mathf.Max(0.02f, baseRatio);
        }

        private void FireCurrentShooter()
        {
            Pawn shooter = shooters[activeShooterIdx];
            Pawn target = shooters[1 - activeShooterIdx];

            int shootingSkill = shooter.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? 0;
            float alcoholSeverity = GetAlcoholSeverity(shooter);
            float hitChance = Mathf.Clamp(0.45f + shootingSkill * 0.025f - alcoholSeverity * 0.25f, 0.25f, 0.92f);
            bool willHit = Rand.Chance(hitChance);

            if (activeShooterIdx == 0)
            {
                lastFireTick0 = duelTick;
            }
            else
            {
                lastFireTick1 = duelTick;
            }

            ShotRevolverSound?.PlayOneShot(new TargetInfo(shooter.Position, Map));
            FleckMaker.Static(shooter.DrawPos, Map, FleckDefOf.ShotFlash, 4f);

            ThingDef roundDef = RubberRoundDef;
            if (roundDef != null)
            {
                IntVec3 usedCell = target.Position;
                if (!willHit)
                {
                    IntVec3 perp = Math.Abs(target.Position.x - shooter.Position.x) >= Math.Abs(target.Position.z - shooter.Position.z)
                        ? new IntVec3(0, 0, Rand.Bool ? 1 : -1)
                        : new IntVec3(Rand.Bool ? 1 : -1, 0, 0);
                    IntVec3 missCell = target.Position + perp;
                    if (missCell.InBounds(Map))
                    {
                        usedCell = missCell;
                    }
                }

                Projectile proj = (Projectile)GenSpawn.Spawn(roundDef, shooter.Position, Map);
                if (proj is Projectile_RukayaRubberRound rubberProj)
                {
                    rubberProj.intendedHit = willHit;
                }
                proj.Launch(shooter, shooter.DrawPos, new LocalTargetInfo(usedCell), new LocalTargetInfo(target), ProjectileHitFlags.IntendedTarget, preventFriendlyFire: true);
                phase = PhaseWaitingImpact;
                phaseTicks = 0;
            }
            else
            {
                Notify_RoundImpact(shooter, target, willHit);
            }
        }

        public void Notify_RoundImpact(Pawn shooter, Pawn target, bool hit)
        {
            if (phase != PhaseWaitingImpact && phase != PhaseAiming)
            {
                return;
            }
            if (shooter == null || target == null || shooters.Count < 2 || shooter != shooters[activeShooterIdx])
            {
                return;
            }

            totalShots++;
            int targetIdx = shooters.IndexOf(target);
            if (targetIdx < 0)
            {
                targetIdx = 1 - activeShooterIdx;
            }

            if (hit)
            {
                totalHits++;
                float painThreshold = target.GetStatValue(StatDefOf.PainShockThreshold);
                float thresholdFactor = Mathf.Clamp(1.1f - (painThreshold - 0.8f), 0.7f, 1.35f);
                float alcoholReduction = 1f - Mathf.Clamp01(GetAlcoholSeverity(target) * 0.45f) * 0.30f;
                float loss = Rand.Range(24f, 38f) * thresholdFactor * alcoholReduction;

                if (targetIdx == 0)
                {
                    grit0 -= loss;
                    lastHitTick0 = duelTick;
                }
                else
                {
                    grit1 -= loss;
                    lastHitTick1 = duelTick;
                }

                float remaining = targetIdx == 0 ? grit0 : grit1;
                if (remaining <= 0f)
                {
                    winnerIdx = activeShooterIdx;
                    MoteMaker.ThrowText(target.DrawPos + new Vector3(0f, 0f, 0.5f), Map, "Rukaya_PistolDuel_Surrender".Translate(), Color.yellow, 2.5f);
                    phase = PhaseOutro;
                    phaseTicks = 0;
                    return;
                }

                string key = Rand.Element("Rukaya_PistolDuel_Flinch1", "Rukaya_PistolDuel_Flinch2", "Rukaya_PistolDuel_Flinch3");
                MoteMaker.ThrowText(target.DrawPos + new Vector3(0f, 0f, 0.5f), Map, key.Translate(), Color.white, 1.8f);
            }
            else
            {
                string key = Rand.Bool ? "Rukaya_PistolDuel_Miss1" : "Rukaya_PistolDuel_Miss2";
                MoteMaker.ThrowText(target.DrawPos + new Vector3(0f, 0f, 0.5f), Map, key.Translate(), Color.gray, 1.6f);
            }

            phase = PhaseReacting;
            phaseTicks = 0;
        }

        private void AdvanceTurn()
        {
            if (activeShooterIdx == 0)
            {
                activeShooterIdx = 1;
                phase = PhaseAiming;
                phaseTicks = 0;
                return;
            }

            roundIndex++;
            if (roundIndex >= MaxRounds)
            {
                if (Mathf.Abs(grit0 - grit1) < 5f)
                {
                    winnerIdx = -1;
                }
                else
                {
                    winnerIdx = grit0 > grit1 ? 0 : 1;
                }
                phase = PhaseOutro;
                phaseTicks = 0;
                return;
            }

            activeShooterIdx = 0;
            phase = PhaseAiming;
            phaseTicks = 0;
        }

        private static float GetAlcoholSeverity(Pawn p)
        {
            HediffDef def = AlcoholHighDef;
            if (def == null || p?.health?.hediffSet == null)
            {
                return 0f;
            }
            Hediff hediff = p.health.hediffSet.GetFirstHediffOfDef(def);
            return hediff?.Severity ?? 0f;
        }

        private void Reward()
        {
            if (rewarded)
            {
                return;
            }
            rewarded = true;

            Pawn s0 = shooters[0];
            Pawn s1 = shooters[1];

            if (winnerIdx == 0 || winnerIdx == 1)
            {
                Pawn winner = shooters[winnerIdx];
                Pawn loser = shooters[1 - winnerIdx];
                GiveMemory(winner, "Rukaya_PistolDuel_Win");
                GiveMemory(loser, "Rukaya_PistolDuel_Lose");
                winner.skills?.Learn(SkillDefOf.Shooting, 1200f, direct: true);
                loser.skills?.Learn(SkillDefOf.Shooting, 800f, direct: true);

                string title = "Rukaya_PistolDuel_LetterTitleWin".Translate(winner.LabelShort).Resolve();
                string text = "Rukaya_PistolDuel_LetterDescWin".Translate(winner.LabelShort, loser.LabelShort, totalHits).Resolve();
                Find.LetterStack.ReceiveLetter(title, text, LetterDefOf.PositiveEvent, new TargetInfo(selectedTarget.Cell, Map));
            }
            else
            {
                GiveMemory(s0, "Rukaya_PistolDuel_Draw");
                GiveMemory(s1, "Rukaya_PistolDuel_Draw");
                s0.skills?.Learn(SkillDefOf.Shooting, 1000f, direct: true);
                s1.skills?.Learn(SkillDefOf.Shooting, 1000f, direct: true);

                string title = "Rukaya_PistolDuel_LetterTitleDraw".Translate().Resolve();
                string text = "Rukaya_PistolDuel_LetterDescDraw".Translate(s0.LabelShort, s1.LabelShort, totalHits).Resolve();
                Find.LetterStack.ReceiveLetter(title, text, LetterDefOf.PositiveEvent, new TargetInfo(selectedTarget.Cell, Map));
            }

            string spectatorThought = totalHits >= 5 && (winnerIdx == 0 || winnerIdx == 1)
                ? "Rukaya_PistolDuel_SpectatorGreat"
                : (totalHits >= 3 ? "Rukaya_PistolDuel_SpectatorGood" : "Rukaya_PistolDuel_SpectatorDull");

            HashSet<Pawn> spectators = new HashSet<Pawn>();
            if (assignments != null)
            {
                foreach (Pawn p in assignments.SpectatorsForReading)
                {
                    spectators.Add(p);
                }
            }
            foreach (Pawn p in spectatorAttendance.Keys)
            {
                spectators.Add(p);
            }
            if (organizer != null)
            {
                spectators.Add(organizer);
            }

            foreach (Pawn p in spectators)
            {
                if (p == null || p.Dead || shooters.Contains(p))
                {
                    continue;
                }
                GiveMemory(p, spectatorThought);
                int attended = spectatorAttendance.GetValueOrDefault(p);
                if (attended >= 180)
                {
                    p.skills?.Learn(SkillDefOf.Shooting, 200f, direct: true);
                    p.needs?.joy?.GainJoy(0.25f, JoyKindDefOf.Social);
                }
            }
        }

        private static void GiveMemory(Pawn pawn, string thoughtDefName)
        {
            if (pawn == null || pawn.Dead)
            {
                return;
            }
            ThoughtDef def = DefDatabase<ThoughtDef>.GetNamedSilentFail(thoughtDefName);
            if (def != null)
            {
                pawn.needs?.mood?.thoughts?.memories?.TryGainMemory(def);
            }
        }

        private void Abort(string reason)
        {
            Messages.Message("Rukaya_PistolDuel_CancelMessage".Translate(reason).Resolve(), MessageTypeDefOf.NegativeEvent);
            Cancel();
        }

        public override void Cleanup()
        {
            AnimationDef anim = DuelAnimDef;
            for (int i = 0; i < shooters.Count; i++)
            {
                Pawn p = shooters[i];
                if (p == null)
                {
                    continue;
                }
                if (AnimationWorker_PistolDuel.Active.TryGetValue(p, out LordJob_Ritual_PistolDuel current) && current == this)
                {
                    AnimationWorker_PistolDuel.Active.Remove(p);
                }
                if (anim != null && p.Drawer?.renderer != null && p.Drawer.renderer.CurAnimation == anim)
                {
                    p.Drawer.renderer.SetAnimation(null);
                }
            }
            base.Cleanup();
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref shooters, "shooters", LookMode.Reference);
            Scribe_Values.Look(ref grit0, "grit0", 100f);
            Scribe_Values.Look(ref grit1, "grit1", 100f);
            Scribe_Values.Look(ref roundIndex, "roundIndex", 0);
            Scribe_Values.Look(ref activeShooterIdx, "activeShooterIdx", 0);
            Scribe_Values.Look(ref phase, "phase", 0);
            Scribe_Values.Look(ref phaseTicks, "phaseTicks", 0);
            Scribe_Values.Look(ref arrivalTicks, "arrivalTicks", 0);
            Scribe_Values.Look(ref duelTick, "duelTick", 0);
            Scribe_Values.Look(ref totalShots, "totalShots", 0);
            Scribe_Values.Look(ref totalHits, "totalHits", 0);
            Scribe_Values.Look(ref winnerIdx, "winnerIdx", -1);
            Scribe_Values.Look(ref rewarded, "rewarded", defaultValue: false);
            Scribe_Values.Look(ref lastFireTick0, "lastFireTick0", -999);
            Scribe_Values.Look(ref lastFireTick1, "lastFireTick1", -999);
            Scribe_Values.Look(ref lastHitTick0, "lastHitTick0", -999);
            Scribe_Values.Look(ref lastHitTick1, "lastHitTick1", -999);
            Scribe_Collections.Look(ref spectatorAttendance, "spectatorAttendance", LookMode.Reference, LookMode.Value, ref tmpSpectatorKeys, ref tmpSpectatorTicks);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                shooters ??= new List<Pawn>();
                spectatorAttendance ??= new Dictionary<Pawn, int>();
            }
        }
    }
}
