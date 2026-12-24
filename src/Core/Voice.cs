namespace Viewwor;

/// <summary>What a body says without words in a fight.</summary>
public enum VoiceKind
{
    /// <summary>Breath forced out through the teeth with a quick blow ("tss" - boxers exhale on every punch).</summary>
    Effort,
    /// <summary>A voiced effort grunt on a big swing or kick ("hah!").</summary>
    EffortHeavy,
    /// <summary>Struck on the head: a short, high, rough "uh!".</summary>
    Hurt,
    /// <summary>Struck in the body: air driven out of the lungs, "oof".</summary>
    HurtBody,
    /// <summary>Real pain (a stick, a hard kick): a loud, rough, rising-then-falling "aagh".</summary>
    HurtBig,
    /// <summary>Hitting the floor: the wind knocked out, "ugh".</summary>
    Land,
    /// <summary>Hurt and down, or getting up: a long low "unnhh".</summary>
    Groan,
    BreathIn,
    BreathOut,
    /// <summary>Breath in, then a long breathy, falling exhale.</summary>
    Sigh,
}

/// <summary>
/// Synthesises nonverbal vocalisations with a source-filter (Klatt-style) model, since the game ships no audio files.
/// Source: glottal pulses (Rosenberg shape) at a pitch contour, with cycle-to-cycle jitter and shimmer, breath
/// noise, and "roughness" (alternating-cycle subharmonics and irregular periods) for pain. Filter: a cascade of
/// four formant resonators moving between vowels (Peterson and Barney 1952 male averages: "uh" 640/1190/2390 Hz,
/// "u" 300/870/2240, "oo" (as in "foot") 440/1020/2240, "ah" 730/1090/2440, schwa ~500/1500/2500).
/// What the research says these sounds are like:
/// - pain vocalisations are louder, higher in pitch, longer, less stable and rougher (more nonlinear phenomena,
///   lower harmonics-to-noise) the more it hurts (Lautenbacher et al. 2017, Pain Reports; Anikin et al. on
///   childbirth and actors' pain vocalisations; Helmer et al. 2021); moans and groans sit on "u" and schwa;
/// - effort grunts rise in pitch as a contest goes on and with fatigue (Raine, Pisanski and Reby 2017, tennis).
/// </summary>
public static class Voice
{
    const int SR = 22050;
    const float TAU = MathF.Tau;

    /// <summary>Voices: pitch (Hz) and vocal-tract scale (formants x).</summary>
    public static readonly (float f0, float tract)[] Voices =
    {
        (128f, 1.06f),   // 0 Arjun - a teenager, lighter voice and shorter vocal tract
        (106f, 1.00f),   // 1 a gang member
        (92f, 0.93f),    // 2 a heavy man (the Pehlwan, the Master)
        (112f, 0.98f),   // 3 Vicky
    };
    public const int Variants = 3;

    static readonly (float f1, float f2, float f3, float f4) UH = (640, 1190, 2390, 3400), U_ = (300, 870, 2240, 3300),
        OO = (440, 1020, 2240, 3300), AH = (730, 1090, 2440, 3400), SCHWA = (500, 1500, 2500, 3500), NASAL = (260, 1100, 2300, 3300);

    public static IEnumerable<(string name, float[] data)> All()
    {
        for (int v = 0; v < Voices.Length; v++)
            foreach (VoiceKind k in Enum.GetValues<VoiceKind>())
                for (int i = 0; i < Variants; i++)
                {
                    var d = Make(k, v, new Random(1000 * v + 37 * (int)k + i));
                    for (int j = 0; j < d.Length; j++) if (!float.IsFinite(d[j])) d[j] = 0;
                    yield return (Name(v, k, i), d);
                }
    }

    public static string Name(int voice, VoiceKind k, int variant) => $"v{voice}_{k}_{variant}";

    // ------------------------------------------------------------------ the sounds
    static float[] Make(VoiceKind k, int voice, Random r)
    {
        var (f0, tract) = Voices[voice];
        float R(float a, float b) => a + (float)r.NextDouble() * (b - a);
        switch (k)
        {
            case VoiceKind.Effort:
            {   // forced exhale: whispered schwa plus a sibilant hiss, a sharp onset; sometimes a touch of voice
                float dur = R(0.11f, 0.16f);
                var d = Whisper(dur, SCHWA, tract, 1.6f, t => Env(t, dur, 0.008f, 0.35f));
                AddHiss(d, dur, 4200, 6800, 0.55f, t => Env(t, dur, 0.006f, 0.25f));
                if (r.NextDouble() < 0.5) Mix(d, Voiced(0.07f, t => f0 * R(1.15f, 1.3f), t => UH, tract, 0.5f, 0.05f, 0, t => Env(t, 0.07f, 0.004f, 0.5f) * 0.5f, r));
                return d;
            }
            case VoiceKind.EffortHeavy:
            {
                float dur = R(0.22f, 0.3f), p = R(1.35f, 1.6f);
                return Voiced(dur, t => f0 * p * (1 + 0.12f * MathF.Sin(MathF.PI * t / dur) - 0.18f * t / dur),
                    t => LerpV(UH, SCHWA, t / dur), tract, 0.32f, 0.12f, 0.025f, t => Env(t, dur, 0.012f, 0.55f), r);
            }
            case VoiceKind.Hurt:
            {
                float dur = R(0.16f, 0.24f), p = R(1.55f, 1.85f);
                return Voiced(dur, t => f0 * p * (1 - 0.28f * t / dur), t => LerpV(UH, OO, t / dur * 0.6f), tract,
                    0.38f, 0.22f, 0.03f, t => Env(t, dur, 0.006f, 0.45f), r);
            }
            case VoiceKind.HurtBody:
            {   // the air goes first (a burst of breath), voice catches on it
                float dur = R(0.24f, 0.34f), p = R(1.25f, 1.45f);
                var d = Whisper(dur, OO, tract, 1.2f, t => Env(t, dur, 0.004f, 0.3f) * 0.9f);
                Mix(d, Voiced(dur, t => f0 * p * (1 - 0.3f * t / dur), t => LerpV(OO, UH, t / dur), tract, 0.6f, 0.15f, 0.03f,
                    t => Env(t - 0.03f, dur - 0.03f, 0.01f, 0.5f), r));
                return d;
            }
            case VoiceKind.HurtBig:
            {
                float dur = R(0.55f, 0.8f), p = R(2.0f, 2.4f);
                return Voiced(dur, t => f0 * p * (0.85f + 0.25f * MathF.Sin(MathF.PI * MathF.Min(1, t / (dur * 0.45f))) - 0.35f * MathF.Max(0, t / dur - 0.45f)),
                    t => LerpV(AH, UH, t / dur), tract, 0.3f, 0.42f, 0.035f, t => Env(t, dur, 0.02f, 0.6f), r);
            }
            case VoiceKind.Land:
            {
                float dur = R(0.2f, 0.3f), p = R(1.1f, 1.3f);
                var d = Whisper(dur, UH, tract, 1.3f, t => Env(t, dur, 0.003f, 0.25f) * 0.8f);
                Mix(d, Voiced(dur, t => f0 * p * (1 - 0.25f * t / dur), t => UH, tract, 0.5f, 0.25f, 0.03f, t => Env(t - 0.02f, dur, 0.008f, 0.45f), r));
                return d;
            }
            case VoiceKind.Groan:
            {   // "mm-unnhh": mouth closed first (nasal), opens to "uh", falls into creak at the end; a slow tremor
                float dur = R(0.9f, 1.3f), p = R(0.95f, 1.1f);
                return Voiced(dur, t => f0 * p * (1 - 0.18f * t / dur) * (1 + 0.025f * MathF.Sin(TAU * 5.5f * t)) * (t > dur * 0.8f ? 0.75f : 1),
                    t => t < dur * 0.25f ? NASAL : LerpV(NASAL, OO, MathF.Min(1, (t - dur * 0.25f) / (dur * 0.3f))), tract,
                    0.45f, 0.12f, 0.02f, t => Env(t, dur, 0.12f, 0.35f) * 0.8f, r, creakFrom: dur * 0.78f);
            }
            case VoiceKind.BreathIn:
            {
                float dur = R(0.32f, 0.5f);
                var d = Whisper(dur, (900, 1700, 2700, 3600), tract, 2.2f, t => MathF.Pow(MathF.Max(0, MathF.Sin(MathF.PI * t / dur)), 1.4f) * 0.5f);
                AddHiss(d, dur, 2500, 5500, 0.35f, t => MathF.Sin(MathF.PI * t / dur) * 0.4f);
                return d;
            }
            case VoiceKind.BreathOut:
            {
                float dur = R(0.38f, 0.6f);
                return Whisper(dur, SCHWA, tract, 1.8f, t => MathF.Pow(MathF.Max(0, MathF.Sin(MathF.PI * MathF.Min(0.5f, t / dur * 0.8f))), 0.7f) * Env(t, dur, 0.02f, 0.55f));
            }
            case VoiceKind.Sigh:
            {
                float inT = R(0.35f, 0.45f), outT = R(0.8f, 1.0f), dur = inT + outT;
                var a = Whisper(inT, (900, 1700, 2700, 3600), tract, 2.2f, t => MathF.Sin(MathF.PI * t / inT) * 0.45f);
                var b = Whisper(outT, AH, tract, 1.5f, t => Env(t, outT, 0.05f, 0.45f) * 0.8f);
                Mix(b, Voiced(outT, t => f0 * (1.1f - 0.3f * t / outT), t => LerpV(AH, SCHWA, t / outT), tract, 0.75f, 0.05f, 0.02f, t => Env(t, outT, 0.08f, 0.4f) * 0.45f, r));
                var d = new float[(int)(dur * SR)];
                Array.Copy(a, d, Math.Min(a.Length, d.Length));
                for (int i = 0; i < b.Length && a.Length + i < d.Length; i++) d[a.Length + i] += b[i];
                return d;
            }
        }
        return new float[1];
    }

    // ------------------------------------------------------------------ building blocks
    /// <summary>Attack-decay envelope: rises over 'att' s, then decays with a fraction 'rel' of the length as tail.</summary>
    static float Env(float t, float dur, float att, float rel)
    {
        if (t < 0) return 0;
        float a = U.Clamp01(t / MathF.Max(1e-4f, att));
        float tail = dur * rel, k = t > dur - tail ? U.Clamp01((dur - t) / tail) : 1;
        return a * k * k;
    }

    static (float, float, float, float) LerpV((float a, float b, float c, float d) x, (float a, float b, float c, float d) y, float t)
    {
        t = U.Clamp01(t);
        return (x.a + (y.a - x.a) * t, x.b + (y.b - x.b) * t, x.c + (y.c - x.c) * t, x.d + (y.d - x.d) * t);
    }

    static void Mix(float[] a, float[] b) { for (int i = 0; i < Math.Min(a.Length, b.Length); i++) a[i] += b[i]; }

    /// <summary>Voiced sound: glottal pulses -> formant cascade -> lip radiation.
    /// breath: aspiration noise level, rough: subharmonic / irregular-period amount, jitter: period variation.</summary>
    static float[] Voiced(float dur, Func<float, float> f0, Func<float, (float, float, float, float)> vowel, float tract,
        float breath, float rough, float jitter, Func<float, float> env, Random r, float creakFrom = 99)
    {
        int n = (int)(dur * SR);
        var d = new float[n];
        var tr = new Tract();
        float phase = 0, per = 1, amp = 1, prev = 0, jit = 0;
        int cycle = 0;
        var noise = new Random(r.Next());
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            float f = f0(t);
            bool creak = t > creakFrom;
            if (creak) f *= 0.5f;                                           // vocal fry: slow, irregular pulses
            phase += f * (1 + jit) / SR;
            if (phase >= 1)
            {
                phase -= 1; cycle++;
                jit = ((float)r.NextDouble() * 2 - 1) * (jitter + rough * 0.06f + (creak ? 0.15f : 0));
                amp = 1 + ((float)r.NextDouble() * 2 - 1) * (0.08f + rough * 0.25f);   // shimmer
                if (rough > 0 && (cycle & 1) == 1) amp *= 1 - rough * 0.7f;        // period doubling: every other cycle weaker
            }
            // Rosenberg glottal flow: opening 40 % of the period, closing 16 %, closed after
            float g = phase < 0.4f ? 0.5f * (1 - MathF.Cos(MathF.PI * phase / 0.4f))
                : phase < 0.56f ? MathF.Cos(MathF.PI * (phase - 0.4f) / 0.32f) : 0;
            g *= amp;
            // breath noise rides on the open glottis, plus a steady leak
            float w = (float)(noise.NextDouble() * 2 - 1);
            float src = g + w * breath * (0.25f + 0.75f * g);
            var (f1, f2, f3, f4) = vowel(t);
            float y = tr.Run(src, f1 * tract, f2 * tract, f3 * tract, f4 * tract, 1f + breath * 0.5f);
            float o = y - prev; prev = y;                                // lip radiation (+6 dB/oct)
            d[i] = o * env(t);
        }
        return d;
    }

    /// <summary>Whispered / breathed sound: noise through the vocal tract (an "h" with the mouth in a vowel shape).</summary>
    static float[] Whisper(float dur, (float, float, float, float) vowel, float tract, float bwScale, Func<float, float> env)
    {
        int n = (int)(dur * SR);
        var d = new float[n];
        var tr = new Tract();
        var rn = new Random(n);
        var (f1, f2, f3, f4) = vowel;
        float prev = 0;
        for (int i = 0; i < n; i++)
        {
            float w = (float)(rn.NextDouble() * 2 - 1);
            float y = tr.Run(w, f1 * tract, f2 * tract, f3 * tract, f4 * tract, bwScale);
            float o = y - prev; prev = y;
            d[i] = o * env(i / (float)SR) * 0.6f;
        }
        return d;
    }

    /// <summary>Turbulent hiss in a band (teeth / lips), added in.</summary>
    static void AddHiss(float[] d, float dur, float lo, float hi, float level, Func<float, float> env)
    {
        var rn = new Random(d.Length + 7);
        var bp = new Reso(); bp.Set((lo + hi) / 2, hi - lo);
        for (int i = 0; i < d.Length; i++)
            d[i] += bp.Run((float)(rn.NextDouble() * 2 - 1)) * level * env(i / (float)SR);
    }

    /// <summary>Klatt digital resonator: y = A x + B y1 + C y2.</summary>
    struct Reso
    {
        float a, b, c, y1, y2;
        public void Set(float f, float bw)
        {
            f = MathF.Min(f, SR * 0.45f);
            float T = 1f / SR;
            c = -MathF.Exp(-TAU * bw * T);
            b = 2 * MathF.Exp(-MathF.PI * bw * T) * MathF.Cos(TAU * f * T);
            a = 1 - b - c;
        }
        public float Run(float x) { float y = a * x + b * y1 + c * y2; y2 = y1; y1 = y; return y; }
    }

    /// <summary>Four formants in cascade; bandwidths widen with breathiness.</summary>
    class Tract
    {
        Reso r1, r2, r3, r4;
        public float Run(float x, float f1, float f2, float f3, float f4, float bw)
        {
            r1.Set(f1, 90 * bw); r2.Set(f2, 110 * bw); r3.Set(f3, 170 * bw); r4.Set(f4, 250 * bw);
            return r4.Run(r3.Run(r2.Run(r1.Run(x))));
        }
    }
}
