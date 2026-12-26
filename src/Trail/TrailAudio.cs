using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor.Trail;

/// <summary>Ambience beds, one-off sounds that are quieter with distance, loops and the heartbeat: the game's own
/// .wav files (assets/audio). Silent when nothing is drawn (--verify) or no sound device opens.</summary>
public sealed class TrailAudio : IDisposable
{
    readonly string dir; readonly bool silent; public Vector3 Ear;
    readonly Dictionary<string, Sound> sounds = new(); readonly Dictionary<string, Music> loops = new(); readonly List<Music> beds = new();
    Music heart; bool heartOn;

    public TrailAudio(TrailGame g)
    {
        dir = Path.Combine(g.Dir, "assets", "audio");
        silent = g.Verify || Environment.GetEnvironmentVariable("LB_NODRAW") == "1";
        if (!silent) { try { if (!IsAudioDeviceReady()) InitAudioDevice(); } catch (Exception) { } silent = !IsAudioDeviceReady(); }
    }

    static float Db(float db) => MathF.Pow(10, db / 20f);
    string PathOf(string name) => Path.Combine(dir, name + ".wav");

    public void Ambience(string[] names)
    {
        if (silent) return;
        foreach (var n in names) if (File.Exists(PathOf(n))) { var m = LoadMusicStream(PathOf(n)); m.Looping = true; SetMusicVolume(m, Db(-6)); PlayMusicStream(m); beds.Add(m); }
    }

    public void Play(string name, Vector3 at, float db = 0)
    {
        if (silent) return;
        if (!sounds.TryGetValue(name, out var s)) { if (!File.Exists(PathOf(name))) return; s = sounds[name] = LoadSound(PathOf(name)); }
        float d = Vector3.Distance(at, Ear), att = Math.Clamp(6f / MathF.Max(d, 6f), 0, 1) * (d > 60 ? 0 : 1);
        SetSoundVolume(s, Db(db) * att); SetSoundPan(s, Math.Clamp(0.5f - (at.X - Ear.X) * 0.04f, 0.1f, 0.9f));
        PlaySound(s);
    }

    public void Loop(string name, bool on)
    {
        if (silent) return;
        if (on && !loops.ContainsKey(name)) { if (!File.Exists(PathOf(name))) return; var m = LoadMusicStream(PathOf(name)); m.Looping = true; SetMusicVolume(m, Db(-8)); PlayMusicStream(m); loops[name] = m; }
        else if (!on && loops.Remove(name, out var m2)) { StopMusicStream(m2); UnloadMusicStream(m2); }
    }

    public void Heartbeat(float k)
    {
        if (silent) return;
        if (k <= 0.02f) { if (heartOn) { StopMusicStream(heart); heartOn = false; } return; }
        if (!heartOn)
        {
            if (heart.FrameCount == 0) { if (!File.Exists(PathOf("heartbeat"))) return; heart = LoadMusicStream(PathOf("heartbeat")); heart.Looping = true; }
            PlayMusicStream(heart); heartOn = true;
        }
        SetMusicVolume(heart, Db(-24 + 22 * k)); SetMusicPitch(heart, 0.85f + 0.6f * k);
    }

    public void Update()
    {
        if (silent) return;
        foreach (var m in beds) UpdateMusicStream(m);
        foreach (var m in loops.Values) UpdateMusicStream(m);
        if (heartOn) UpdateMusicStream(heart);
    }

    public void Dispose()
    {
        if (silent) return;
        foreach (var m in beds) { StopMusicStream(m); UnloadMusicStream(m); }
        foreach (var m in loops.Values) { StopMusicStream(m); UnloadMusicStream(m); }
        if (heart.FrameCount != 0) UnloadMusicStream(heart);
        foreach (var s in sounds.Values) UnloadSound(s);
    }
}
