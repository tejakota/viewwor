using System.Numerics;

namespace Viewwor;

/// <summary>
/// What a real fight does to the body (Siddle and Grossman's stress heart-rate scale): resting 60-80 bpm; fine motor
/// skills deteriorate from ~115 bpm, complex motor skills from ~145 bpm; above ~175 bpm vision narrows (tunnel
/// vision), depth perception and near vision go and hearing shuts out (auditory exclusion). Under threat the rate can
/// jump far above that within seconds, and it comes down slowly. Real fights are short, violent bursts separated by
/// longer lulls.
///
/// Arjun's heart rate follows the threat around him, the blows he takes and how hard he is working; the screen,
/// the sound and his breathing follow his heart rate.
/// </summary>
public sealed class Stress
{
    public float HeartRate = 78;    // bpm
    public float Beat;              // 1 at each heartbeat, fading
    float beatT, lastHit = -99, spike, breathPhase;
    public float BreathPhase => breathPhase;

    /// <summary>0 below ~160 bpm, 1 at ~195 bpm: how far vision has narrowed (it starts to go around 175).</summary>
    public float Tunnel => U.Clamp01((HeartRate - 160) / 35);
    /// <summary>0 below ~175 bpm, 1 at ~200 bpm: how far hearing has shut out everything but the fight.</summary>
    public float Exclusion => U.Clamp01((HeartRate - 175) / 25);
    /// <summary>Breaths per minute rise with effort and fear (~15 at rest, ~45 near the limit).</summary>
    public float BreathRate => 12 + (HeartRate - 70) * 0.28f;

    public void Update(Player me, float dt, bool inFight)
    {
        float target = 78;
        if (inFight && Game.I != null)
        {
            target = 98;   // a fight about to happen: adrenaline before the first blow
            int near = 0; bool attacked = false;
            foreach (var e in Game.I.Enemies)
            {
                if (!e.Alive || e.IsDowned) continue;
                float d = U.FlatDist(e.Pos, me.Pos);
                if (d < 3.2f) near++;
                if (e.State == FState.Attack && e.LockTarget == me && d < 3) attacked = true;
            }
            if (Game.I.MasterPhase) target += 30;
            else if (Game.I.TimeLeft <= 10) target += 24;     // the clock running out
            else if (Game.I.TimeLeft <= 30) target += 12;
            target += MathF.Min(near, 3) * 8 + (attacked ? 14 : 0);
        }
        target += 38 * (1 - me.HP / me.MaxHP);                 // hurt
        target += 12 * (1 - me.Stamina / 100f);                 // working hard
        if (me.Sprinting) target += 8;
        // every blow taken: a jolt
        if (me.LastHitTime > lastHit) { if (me.LastHitTime - lastHit > 0.05f) spike = MathF.Min(28, spike + 10); lastHit = me.LastHitTime; }
        spike = MathF.Max(0, spike - dt * 5);
        target = Math.Clamp(target + spike, 60, 205);
        // up within a couple of seconds, down slowly
        float tau = target > HeartRate ? 1.6f : 7f;
        HeartRate += (target - HeartRate) * (1 - MathF.Exp(-dt / tau));

        beatT -= dt; Beat = MathF.Max(0, Beat - dt * 6);
        if (beatT <= 0) { beatT += 60f / HeartRate; Beat = 1; OnBeat?.Invoke(this); }
        float before = breathPhase;
        breathPhase += dt * BreathRate / 60f * MathF.Tau;
        // a breath in at the start of each cycle, out half-way
        int a = (int)MathF.Floor(before / MathF.PI), b = (int)MathF.Floor(breathPhase / MathF.PI);
        if (b != a) OnBreath?.Invoke(this, (b & 1) == 0);
    }

    /// <summary>Each breath: true = breathing in.</summary>
    public Action<Stress, bool> OnBreath;

    public Action<Stress> OnBeat;
}
