using System.Numerics;
using System.Runtime.InteropServices;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

/// <summary>
/// Every sound and music loop is synthesised at start-up, so the game needs no asset files.
/// </summary>
public static unsafe class Sfx
{
    const int SR = 22050;
    public static bool Ready;
    public static float SfxVolume = 0.9f, MusicVolume = 0.55f;
    /// <summary>Auditory exclusion under extreme stress: every sound but the heartbeat fades back (1 = normal).</summary>
    public static float Duck = 1;
    /// <summary>Global pitch multiplier for effects (drops during slow motion).</summary>
    public static float PitchScale = 1f;
    /// <summary>No soundtrack: a fight is heard as it is - blows, feet, breath and voices. (The synthesised loops are
    /// kept and can be switched back on.)</summary>
    public static bool MusicOn = true;
    /// <summary>Optional, off: recorded sounds from assets/sounds (CC0 takes) in place of the synthesised effects.</summary>
    public static bool Recorded = false;
    /// <summary>Optional, off: fighters' voices (efforts, pain, breathing).</summary>
    public static bool Voices = false;
    /// <summary>Where the camera is (for distance and left/right of sounds placed in the world).</summary>
    public static Vector3 Listener, ListenerRight = Vector3.UnitX;

    class Snd { public Sound[] Pool; public int Next; }
    static readonly Dictionary<string, Snd> sounds = new();
    static readonly Dictionary<string, Sound> music = new();
    static string curMusic;
    static readonly Random nr = new(7);
    static float Noise() => (float)(nr.NextDouble() * 2 - 1);
    const float TAU = MathF.Tau;

    // ------------------------------------------------------------------ offline recording
    /// <summary>Recording mode: nothing goes to a sound card; every sound is logged against <see cref="Clock"/> and mixed by <see cref="WriteWav"/>.</summary>
    public static bool Offline;
    /// <summary>Game-clock seconds, advanced by the recorder once per update.</summary>
    public static double Clock;
    readonly record struct Ev(double T, string Name, float Vol, float Pitch);
    static readonly Dictionary<string, float[]> raw = new();
    static readonly List<Ev> evs = new();
    static readonly List<(double t, string name, float vol)> musLog = new();

    public static void Init()
    {
        if (Offline) Ready = true;
        else
        {
            try
            {
                InitAudioDevice();
                Ready = IsAudioDeviceReady();
            }
            catch { Ready = false; }
        }
        if (!Ready) return;

        Add("punch", Punch(), 5);
        Add("heavy", Heavy(), 4);
        Add("whoosh", Whoosh(0.18f, 0.18f), 4);
        Add("throw", Whoosh(0.28f, 0.3f), 2);
        Add("block", Block(), 3);
        Add("clang", Clang(), 3);
        Add("wood", Wood(), 3);
        Add("glass", Glass(), 2);
        Add("ding", Ding(), 3);
        Add("bell", SchoolBell(), 1);
        Add("tick", Tick(), 2);
        Add("heart", Heartbeat(), 1);
        Add("boom", Boom(), 3);
        Add("pickup", Sweep(0.14f, 600, 1300), 2);
        Add("eat", Eat(), 1);
        Add("ui", Sweep(0.06f, 900, 950), 2);
        Add("confirm", Confirm(), 1);
        Add("rage", Rage(), 1);
        Add("fall", Sweep(1.1f, 1300, 250, 0.25f), 2);
        Add("thud", Thud(), 4);
        Add("step", Step(), 8);

        foreach (var (name, data) in Voice.All()) Add(name, data, 2);
        if (Recorded) LoadRecorded();
        AddMusic("menu", MenuLoop());
        AddMusic("fight", FightLoop(112, false));
        AddMusic("tense", FightLoop(142, true));
        AddMusic("master", MasterLoop());
    }

    // ------------------------------------------------------------------ playback
    /// <summary>A sound from a point in the world: quieter with distance (1/r beyond 1.5 m), panned to its side.</summary>
    public static void PlayAt(string name, Vector3 pos, float vol = 1f, float pitch = 1f)
    {
        var d = pos - Listener; float r = d.Length();
        float pan = r > 0.01f ? Math.Clamp(Vector3.Dot(d / r, ListenerRight), -1, 1) * 0.6f : 0;
        Play(name, vol * Math.Clamp(1.5f / MathF.Max(r, 0.01f), 0.2f, 1f), pitch, pan);
    }

    public static void Play(string name, float vol = 1f, float pitch = 1f, float pan = 0f)
    {
        if (!Ready) return;
        // a recorded sound: one of its takes, never the same one twice running
        if (takes.TryGetValue(name, out var tk))
        {
            int i = U.I(0, tk.Count);
            if (tk.Count > 1 && i == lastTake.GetValueOrDefault(name)) i = (i + 1) % tk.Count;
            lastTake[name] = i; name = tk[i];
        }
        if (Offline) { if (raw.ContainsKey(name)) evs.Add(new Ev(Clock, name, vol * SfxVolume * (name == "heart" ? 1 : Duck), pitch * PitchScale)); return; }
        if (!sounds.TryGetValue(name, out var s)) return;
        var snd = s.Pool[s.Next]; s.Next = (s.Next + 1) % s.Pool.Length;
        SetSoundVolume(snd, vol * SfxVolume * (name == "heart" ? 1 : Duck));
        SetSoundPitch(snd, pitch * PitchScale);
        SetSoundPan(snd, pan);
        PlaySound(snd);
    }

    public static void PlayVar(string name, float vol = 1f) => Play(name, vol, U.F(0.88f, 1.12f));

    public static void Music(string name)
    {
        if (!MusicOn && name != null) name = null;
        if (!Ready || name == curMusic) return;
        if (Offline) { curMusic = name; musLog.Add((Clock, "#start", 0)); return; }
        if (curMusic != null && music.TryGetValue(curMusic, out var old)) StopSound(old);
        curMusic = name;
        if (name != null && music.TryGetValue(name, out var m)) { SetSoundVolume(m, MusicVolume); PlaySound(m); }
    }

    public static void Update()
    {
        if (!Ready || curMusic == null) return;
        if (Offline) { musLog.Add((Clock, curMusic, MusicVolume * Duck)); return; }
        if (music.TryGetValue(curMusic, out var m))
        {
            if (!IsSoundPlaying(m)) PlaySound(m);
            SetSoundVolume(m, MusicVolume * Duck);
        }
    }

    public static void Shutdown() { if (Ready && !Offline) CloseAudioDevice(); }

    /// <summary>Mixes the logged sounds exactly as the sound card would have (pitch = playback rate, looping music) into a 16-bit mono WAV.</summary>
    /// <summary>How many times each kind of sound was played (recording mode).</summary>
    public static string EventSummary() => string.Join(", ", evs.GroupBy(e => e.Name.StartsWith("rec:")
            ? "rec " + (e.Name.Contains("/v") ? Path.GetFileNameWithoutExtension(e.Name)[..^3] : Path.GetFileNameWithoutExtension(e.Name)[..^3])
            : e.Name.StartsWith("v") && e.Name.Contains('_') ? "synth " + e.Name.Split('_')[1] : e.Name)
        .OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"));

    public static void WriteWav(string path, double seconds)
    {
        int n = (int)(seconds * SR);
        var mix = new float[n];
        // music: a segment starts when the track changes and loops for as long as it stays current
        string cur = null; double start = 0;
        for (int i = 0; i < musLog.Count; i++)
        {
            var (t, name, vol) = musLog[i];
            if (name == "#start") { cur = null; continue; }
            if (name != cur) { cur = name; start = t; }
            double t1 = i + 1 < musLog.Count ? musLog[i + 1].t : seconds;
            if (!raw.TryGetValue("music:" + name, out var m)) continue;
            int a = (int)(t * SR), b = Math.Min(n, (int)(t1 * SR));
            for (int j = Math.Max(0, a); j < b; j++)
                mix[j] += m[(int)((j - start * SR) % m.Length + m.Length) % m.Length] * vol;
        }
        foreach (var e in evs)
        {
            var d = raw[e.Name];
            int a = (int)(e.T * SR);
            for (int j = 0; ; j++)
            {
                double src = j * (double)e.Pitch; int k = (int)src;
                if (k + 1 >= d.Length || a + j >= n) break;
                float f = (float)(src - k);
                mix[a + j] += (d[k] + (d[k + 1] - d[k]) * f) * e.Vol;
            }
        }
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(SR); w.Write(SR * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2);
        foreach (var x in mix) w.Write((short)(MathF.Tanh(x) * 32000));
    }

    // ------------------------------------------------------------------ helpers
    static void Add(string name, float[] data, int poly)
    {
        if (Offline) { Normalize(data, 0.85f); raw[name] = data; return; }
        var s = Load(data);
        var pool = new Sound[poly];
        pool[0] = s;
        for (int i = 1; i < poly; i++) pool[i] = LoadSoundAlias(s);
        sounds[name] = new Snd { Pool = pool };
    }

    // ------------------------------------------------------------------ recorded sounds
    /// <summary>Recorded takes per sound name (assets/sounds; see CREDITS.txt there): sfx/punch_00.wav... and
    /// voice/v0/Hurt_00.wav... ("v0_Hurt"), voice/breath/Breath_00.wav ("breath"). Recorded takes replace the
    /// synthesised sound of the same name.</summary>
    static readonly Dictionary<string, List<string>> takes = new();
    static readonly Dictionary<string, int> lastTake = new();
    public static bool HasRecorded(string name) => takes.ContainsKey(name);

    static void LoadRecorded()
    {
        string root = Path.Combine(GamePaths.Root, "assets", "sounds");
        if (!Directory.Exists(root)) return;
        foreach (var f in Directory.GetFiles(root, "*.wav", SearchOption.AllDirectories).OrderBy(x => x))
        {
            var data = ReadWav(f);
            if (data == null) continue;
            string rel = Path.GetRelativePath(root, f).Replace('\\', '/');
            string stem = Path.GetFileNameWithoutExtension(f);
            int us = stem.LastIndexOf('_');
            string kind = us > 0 ? stem[..us] : stem;
            string group = rel.StartsWith("voice/v") ? rel.Split('/')[1] + "_" + kind : rel.StartsWith("voice/breath") ? "breath" : kind;
            string key = "rec:" + rel;
            AddRaw(key, data, 2);
            if (!takes.TryGetValue(group, out var list)) takes[group] = list = new List<string>();
            list.Add(key);
        }
    }

    /// <summary>16-bit PCM mono WAV at the mixer's rate (as the asset pipeline writes them).</summary>
    static float[] ReadWav(string path)
    {
        try
        {
            using var r = new BinaryReader(File.OpenRead(path));
            if (new string(r.ReadChars(4)) != "RIFF") return null;
            r.ReadInt32(); if (new string(r.ReadChars(4)) != "WAVE") return null;
            short ch = 1, bits = 16; int rate = SR;
            while (r.BaseStream.Position < r.BaseStream.Length - 8)
            {
                string id = new string(r.ReadChars(4)); int len = r.ReadInt32();
                if (id == "fmt ")
                {
                    r.ReadInt16(); ch = r.ReadInt16(); rate = r.ReadInt32(); r.ReadInt32(); r.ReadInt16(); bits = r.ReadInt16();
                    if (len > 16) r.ReadBytes(len - 16);
                }
                else if (id == "data")
                {
                    if (bits != 16 || ch != 1 || rate != SR) return null;
                    int n = len / 2; var d = new float[n];
                    for (int i = 0; i < n; i++) d[i] = r.ReadInt16() / 32768f;
                    return d;
                }
                else r.ReadBytes(len + (len & 1));
            }
        }
        catch { }
        return null;
    }

    /// <summary>Registers a sound without normalising it (recorded takes are levelled already).</summary>
    static void AddRaw(string name, float[] data, int poly)
    {
        if (Offline) { raw[name] = data; return; }
        short* buf = (short*)NativeMemory.Alloc((nuint)(data.Length * 2));
        for (int i = 0; i < data.Length; i++) buf[i] = (short)(Math.Clamp(data[i], -1f, 1f) * 32000);
        var w = new Wave { FrameCount = (uint)data.Length, SampleRate = SR, SampleSize = 16, Channels = 1, Data = buf };
        var s = LoadSoundFromWave(w);
        NativeMemory.Free(buf);
        var pool = new Sound[poly];
        pool[0] = s;
        for (int i = 1; i < poly; i++) pool[i] = LoadSoundAlias(s);
        sounds[name] = new Snd { Pool = pool };
    }

    static void AddMusic(string name, float[] data)
    {
        if (Offline) { Normalize(data, 0.85f); raw["music:" + name] = data; return; }
        music[name] = Load(data);
    }

    static Sound Load(float[] data)
    {
        Normalize(data, 0.85f);
        short* buf = (short*)NativeMemory.Alloc((nuint)(data.Length * 2));
        for (int i = 0; i < data.Length; i++) buf[i] = (short)(Math.Clamp(data[i], -1f, 1f) * 32000);
        var w = new Wave { FrameCount = (uint)data.Length, SampleRate = SR, SampleSize = 16, Channels = 1, Data = buf };
        var s = LoadSoundFromWave(w);
        NativeMemory.Free(buf);
        return s;
    }

    static void Normalize(float[] d, float peak)
    {
        float m = 0.0001f;
        foreach (var x in d) m = MathF.Max(m, MathF.Abs(x));
        float k = peak / m;
        for (int i = 0; i < d.Length; i++) d[i] *= k;
    }

    static float[] Buf(float seconds) => new float[(int)(seconds * SR)];
    static void LowPass(float[] d, float a) { float y = 0; for (int i = 0; i < d.Length; i++) { y += a * (d[i] - y); d[i] = y; } }

    // ------------------------------------------------------------------ sound design
    static float[] Punch()
    {
        var d = Buf(0.2f); float ph = 0;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            float f = 55 + 140 * MathF.Exp(-t * 32);
            ph += TAU * f / SR;
            d[i] = MathF.Sin(ph) * MathF.Exp(-t * 17) + Noise() * MathF.Exp(-t * 75) * 0.7f;
        }
        LowPass(d, 0.35f);
        return d;
    }

    static float[] Heavy()
    {
        var d = Buf(0.38f); float ph = 0;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            float f = 42 + 170 * MathF.Exp(-t * 22);
            ph += TAU * f / SR;
            d[i] = MathF.Tanh((MathF.Sin(ph) * MathF.Exp(-t * 8) + Noise() * MathF.Exp(-t * 32) * 0.8f) * 1.8f);
        }
        LowPass(d, 0.3f);
        return d;
    }

    static float[] Thud()
    {
        var d = Buf(0.3f); float ph = 0;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            ph += TAU * (38 + 60 * MathF.Exp(-t * 18)) / SR;
            d[i] = MathF.Sin(ph) * MathF.Exp(-t * 11) + Noise() * MathF.Exp(-t * 25) * 0.5f;
        }
        LowPass(d, 0.18f);
        return d;
    }

    static float[] Step()
    {
        var d = Buf(0.09f); float lp = 0, ph = 0;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            lp += 0.25f * (Noise() - lp);
            ph += TAU * (70 + 50 * MathF.Exp(-t * 60)) / SR;
            d[i] = (lp * 0.9f * MathF.Exp(-t * 55) + MathF.Sin(ph) * 0.6f * MathF.Exp(-t * 40));
        }
        return d;
    }

    static float[] Whoosh(float len, float tone)
    {
        var d = Buf(len); float lp = 0, lp2 = 0;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            float n = Noise();
            lp += tone * (n - lp); lp2 += 0.03f * (lp - lp2);
            float env = MathF.Pow(MathF.Sin(MathF.PI * t / len), 2);
            d[i] = (lp - lp2) * env;
        }
        return d;
    }

    static float[] Block()
    {
        var d = Buf(0.22f);
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            d[i] = Noise() * MathF.Exp(-t * 90) * 0.6f + MathF.Sin(TAU * 420 * t) * MathF.Exp(-t * 32) * 0.5f + MathF.Sin(TAU * 980 * t) * MathF.Exp(-t * 48) * 0.3f;
        }
        return d;
    }

    static float[] Clang()
    {
        var d = Buf(0.9f);
        float[] f = { 520, 1235, 1890, 2710, 3480 };
        float[] w = { 1, 0.6f, 0.45f, 0.3f, 0.2f };
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR; float s = 0;
            for (int k = 0; k < f.Length; k++) s += MathF.Sin(TAU * f[k] * t) * w[k] * MathF.Exp(-t * (5 + k * 2.5f));
            d[i] = s + Noise() * MathF.Exp(-t * 80) * 0.5f;
        }
        return d;
    }

    static float[] Wood()
    {
        var d = Buf(0.45f);
        float[] hits = { 0, 0.03f, 0.07f, 0.12f, 0.2f };
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR; float s = 0;
            foreach (var h in hits) if (t > h) s += Noise() * MathF.Exp(-(t - h) * 55) * (h == 0 ? 1 : 0.5f);
            s += MathF.Sin(TAU * (90 + 80 * MathF.Exp(-t * 20)) * t) * MathF.Exp(-t * 14) * 0.7f;
            d[i] = s;
        }
        LowPass(d, 0.45f);
        return d;
    }

    static float[] Glass()
    {
        var d = Buf(0.6f);
        float[] f = { 2300, 3150, 3900, 4700, 5600 };
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR; float s = Noise() * MathF.Exp(-t * 28) * 0.5f;
            for (int k = 0; k < f.Length; k++) s += MathF.Sin(TAU * f[k] * t + k) * 0.2f * MathF.Exp(-t * (9 + k * 3));
            d[i] = s;
        }
        return d;
    }

    static float[] Ding()
    {
        var d = Buf(1.4f);
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            d[i] = (MathF.Sin(TAU * 880 * t) + 0.5f * MathF.Sin(TAU * 1761.3f * t) + 0.3f * MathF.Sin(TAU * 2642 * t) + 0.15f * MathF.Sin(TAU * 4170 * t)) * MathF.Exp(-t * 3.2f);
        }
        return d;
    }

    static float[] SchoolBell()
    {
        var d = Buf(2.2f);
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            float strike = MathF.Sin(TAU * 24 * t) > 0 ? 1 : 0.35f;
            float tone = MathF.Sin(TAU * 1150 * t) + 0.6f * MathF.Sin(TAU * 2310 * t) + 0.3f * MathF.Sin(TAU * 3475 * t);
            float env = MathF.Min(1, t * 40) * (t > 1.8f ? MathF.Max(0, 1 - (t - 1.8f) / 0.4f) : 1);
            d[i] = tone * strike * env;
        }
        return d;
    }

    static float[] Tick()
    {
        var d = Buf(0.05f);
        for (int i = 0; i < d.Length; i++) { float t = i / (float)SR; d[i] = MathF.Sin(TAU * 1500 * t) * MathF.Exp(-t * 130); }
        return d;
    }

    static float[] Heartbeat()
    {
        var d = Buf(0.6f);
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR; float s = 0;
            foreach (var (st, a) in new[] { (0f, 1f), (0.22f, 0.7f) })
                if (t > st) { float u = t - st; s += MathF.Sin(TAU * (45 + 30 * MathF.Exp(-u * 30)) * u) * MathF.Exp(-u * 16) * a; }
            d[i] = s;
        }
        return d;
    }

    static float[] Boom()
    {
        var d = Buf(1.5f); float ph = 0;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            ph += TAU * (30 + 70 * MathF.Exp(-t * 7)) / SR;
            d[i] = MathF.Tanh((MathF.Sin(ph) * MathF.Exp(-t * 2.4f) + Noise() * MathF.Exp(-t * 10) * 0.4f) * 1.5f);
        }
        LowPass(d, 0.2f);
        return d;
    }

    static float[] Sweep(float len, float f0, float f1, float vol = 0.6f)
    {
        var d = Buf(len); float ph = 0;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR; float k = t / len;
            ph += TAU * U.Lerp(f0, f1, k) / SR;
            float env = MathF.Min(1, t * 200) * (1 - k);
            d[i] = (MathF.Sin(ph) + 0.25f * MathF.Sign(MathF.Sin(ph))) * env * vol;
        }
        return d;
    }

    static float[] Eat()
    {
        var d = Buf(0.36f); float[] notes = { 660, 880, 1320 };
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR; int k = Math.Min(2, (int)(t / 0.12f)); float u = t - k * 0.12f;
            d[i] = MathF.Sin(TAU * notes[k] * t) * MathF.Exp(-u * 18);
        }
        return d;
    }

    static float[] Confirm()
    {
        var d = Buf(0.25f);
        for (int i = 0; i < d.Length; i++) { float t = i / (float)SR; float f = t < 0.08f ? 700 : 1050; d[i] = MathF.Sin(TAU * f * t) * MathF.Exp(-(t % 0.08f) * 10) * (t < 0.25f ? 1 : 0); }
        return d;
    }

    static float[] Rage()
    {
        var d = Buf(1.3f); float ph = 0, lp = 0;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)SR;
            float k = MathF.Min(1, t / 0.55f);
            ph += TAU * (70 + 260 * k) / SR;
            float saw = (ph / TAU) % 1f * 2 - 1;
            lp += 0.15f * (Noise() - lp);
            float riser = (saw * 0.5f + lp) * (t < 0.55f ? k : 0);
            float u = t - 0.55f;
            float boom = u > 0 ? (MathF.Sin(TAU * (35 + 90 * MathF.Exp(-u * 9)) * u) * MathF.Exp(-u * 3) + Noise() * MathF.Exp(-u * 12) * 0.6f) : 0;
            d[i] = riser * 0.6f + boom * 1.2f;
        }
        return d;
    }

    // ------------------------------------------------------------------ music
    static void Dhol(float[] d, int start, float pitch, float amp)
    {
        int n = Math.Min(d.Length - start, (int)(0.45f * SR)); float ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            ph += TAU * (pitch + pitch * 1.4f * MathF.Exp(-t * 28)) / SR;
            d[start + i] += MathF.Sin(ph) * MathF.Exp(-t * 7.5f) * amp;
        }
    }

    static void Tak(float[] d, int start, float amp)
    {
        int n = Math.Min(d.Length - start, (int)(0.16f * SR)); float lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            float nn = Noise(); lp += 0.5f * (nn - lp);
            d[start + i] += ((nn - lp) * 0.8f + MathF.Sin(TAU * 410 * t) * 0.6f) * MathF.Exp(-t * 32) * amp;
        }
    }

    static void Shaker(float[] d, int start, float amp)
    {
        int n = Math.Min(d.Length - start, (int)(0.06f * SR)); float lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR; float nn = Noise(); lp += 0.6f * (nn - lp);
            d[start + i] += (nn - lp) * MathF.Exp(-t * 70) * amp;
        }
    }

    static void Bass(float[] d, int start, float len, float f, float amp)
    {
        int n = Math.Min(d.Length - start, (int)(len * SR)); float ph = 0, lp = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            ph += f / SR;
            float saw = (ph % 1f) * 2 - 1;
            lp += 0.08f * (saw - lp);
            d[start + i] += lp * MathF.Min(1, t * 60) * MathF.Exp(-t * 3) * amp;
        }
    }

    static void Pluck(float[] d, int start, float f, float amp, float decay = 4f)
    {
        int n = Math.Min(d.Length - start, (int)(1.2f * SR));
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            d[start + i] += (MathF.Sin(TAU * f * t) + 0.4f * MathF.Sin(TAU * f * 2 * t) * MathF.Exp(-t * 8)) * MathF.Exp(-t * decay) * amp;
        }
    }

    static void Drone(float[] d, float f, float amp, float detune = 1.006f)
    {
        float p1 = 0, p2 = 0, lp = 0;
        for (int i = 0; i < d.Length; i++)
        {
            p1 += f / SR; p2 += f * detune / SR;
            float s = ((p1 % 1f) * 2 - 1) + ((p2 % 1f) * 2 - 1);
            lp += 0.03f * (s - lp);
            float swell = 0.7f + 0.3f * MathF.Sin(TAU * i / (float)d.Length * 2);
            d[i] += lp * amp * swell;
        }
    }

    static float[] FightLoop(float bpm, bool tense)
    {
        float beat = 60f / bpm; int bars = 4;
        var d = Buf(beat * 4 * bars);
        int E(float eighths) => (int)(eighths * beat * 0.5f * SR);
        float[] bassNotes = tense ? new[] { 55f, 55f, 58.27f, 51.91f } : new[] { 55f, 65.41f, 49f, 51.91f };
        for (int bar = 0; bar < bars; bar++)
        {
            float b0 = bar * 8;
            foreach (var e in new[] { 0f, 3f, 5f }) Dhol(d, E(b0 + e), 62, 1.0f);
            if (tense || bar % 2 == 1) Dhol(d, E(b0 + 7), 70, 0.6f);
            foreach (var e in new[] { 2f, 6f }) Tak(d, E(b0 + e), 0.7f);
            if (tense) { Tak(d, E(b0 + 4.5f), 0.35f); Tak(d, E(b0 + 7.5f), 0.4f); }
            for (int s = 0; s < 16; s++) Shaker(d, E(b0 + s * 0.5f), s % 2 == 0 ? 0.18f : 0.1f);
            for (int e = 0; e < 8; e++) if (e != 1 && e != 4) Bass(d, E(b0 + e), beat * 0.45f, bassNotes[bar], 0.32f);
            if (tense) for (int e = 0; e < 8; e += 2) Pluck(d, E(b0 + e), 880 * (e % 4 == 0 ? 1 : 0.94387f), 0.06f, 14);
        }
        Drone(d, tense ? 110 : 82.4f, tense ? 0.06f : 0.045f);
        return d;
    }

    static float[] MenuLoop()
    {
        float beat = 60f / 84; var d = Buf(beat * 16);
        float[] arp = { 220, 261.63f, 329.63f, 392f, 329.63f, 261.63f, 246.94f, 293.66f };
        for (int i = 0; i < 32; i++) Pluck(d, (int)(i * beat * 0.5f * SR), arp[i % 8] * (i >= 16 ? 0.8909f : 1f), 0.16f, 3.5f);
        for (int b = 0; b < 16; b += 2) Dhol(d, (int)(b * beat * SR), 55, 0.5f);
        for (int b = 1; b < 16; b += 2) Tak(d, (int)(b * beat * SR), 0.18f);
        Drone(d, 55, 0.05f);
        return d;
    }

    static float[] MasterLoop()
    {
        float beat = 60f / 66; var d = Buf(beat * 8);
        for (int b = 0; b < 8; b++) { Dhol(d, (int)(b * beat * SR), 38, 1.0f); if (b % 2 == 1) Dhol(d, (int)((b + 0.5f) * beat * SR), 41, 0.5f); }
        Drone(d, 41.2f, 0.12f, 1.012f);
        Drone(d, 61.7f, 0.05f, 1.02f);
        return d;
    }
}
