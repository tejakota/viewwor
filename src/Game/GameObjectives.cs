using System.Numerics;
using Raylib_cs;
using static Raylib_cs.Raylib;

namespace Viewwor;

/// <summary>Drawing what a game that is not only a fight is made of: things to pick up, the goal and the marker that
/// shows the way to it, hiding places, what the guards see.</summary>
public partial class Game
{
    void DrawObjectives(float t)
    {
        var a = Arena;
        foreach (var h in a.Hides)
        {   // a hiding place: a dark patch with reeds at its corners
            Gfx.Box(h.Pos + new Vector3(0, 0.012f, 0), new Vector3(h.HX * 2, 0.024f, h.HZ * 2), HeroHidden && h.Contains(Hero.Pos) ? U.C(34, 70, 52) : U.C(30, 46, 40));
            for (int i = 0; i < 4; i++)
            {
                float sx = (i & 1) == 0 ? -1 : 1, sz = i < 2 ? -1 : 1;
                for (int k = 0; k < 3; k++)
                    Gfx.Box(h.Pos + new Vector3(sx * (h.HX - 0.12f - k * 0.16f), 0.45f + 0.1f * k, sz * (h.HZ - 0.1f)), new Vector3(0.05f, 0.9f + 0.2f * k, 0.05f), U.C(52, 92, 58));
            }
        }
        foreach (var p in a.Pickups)
        {
            if (p.Taken) continue;
            float bob = 0.85f + 0.08f * MathF.Sin(t * 3 + p.Pos.X);
            if (p.Title != null || p.Text != null) Gfx.BoxR(p.Pos + new Vector3(0, bob, 0), new Vector3(0.26f, 0.34f, 0.03f), t * 70, U.C(240, 236, 220));   // a clue: a page
            else Gfx.BoxA(p.Pos + new Vector3(0, bob, 0), new Vector3(0.24f, 0.24f, 0.24f), Vector3.Normalize(new Vector3(1, 1, 0)), t * 120, p.Color);
            Gfx.Ring(p.Pos, 0.42f, p.Color);
        }
        if (a.Goal is { } g)
        {
            var c = GoalOpen ? g.Color : U.C(120, 120, 120);
            Gfx.Ring(g.Pos, g.Radius, c); Gfx.Ring(g.Pos, g.Radius * 0.72f, c);
            if (GoalOpen) Gfx.Ring(g.Pos, g.Radius * (0.2f + 0.5f * (t * 0.6f % 1f)), c);
            for (int i = 0; i < 4; i++) { var d = U.Dir(i * MathF.PI / 2 + MathF.PI / 4) * g.Radius; Gfx.Box(g.Pos + d + new Vector3(0, 0.6f, 0), new Vector3(0.07f, 1.2f, 0.07f), c); }
        }
        foreach (var e in Enemies)
        {   // what a guard sees: the edges of his cone on the floor, redder the surer he is
            if (!e.OnGuard || !e.Alive) continue;
            var col = U.Mix(U.C(250, 240, 180), U.C(255, 60, 40), U.Clamp01(e.Suspicion * 1.3f));
            float half = e.Post.Cone * MathF.PI / 180f; var o = e.Pos + new Vector3(0, 0.04f, 0);
            Gfx.Surf(Gfx.Unlit);
            Vector3 prev = default;
            for (int i = 0; i <= 8; i++)
            {
                var q = o + U.Dir(e.Facing - half + 2 * half * i / 8f) * e.Post.Sight;
                if (i == 0 || i == 8) Gfx.Rod(o, q, 0.012f, col);
                if (i > 0) Gfx.Rod(prev, q, 0.012f, col);
                prev = q;
            }
            Gfx.Surf(Gfx.Plain);
        }
        Scripts.Each(s => s.DrawWorld(this, t));
    }

    /// <summary>Whether the count of men left is worth showing: not in a game where they cannot be beaten.</summary>
    bool ShowGang => Rules.HeroAttacks;

    void DrawObjectivesHud(float t)
    {
        int W = GetScreenWidth(), H = GetScreenHeight();
        var a = Arena;
        // the marker that shows the way: to the goal once it is open, else to the nearest thing still to be picked up
        Vector3? mark = null; string label = null; Color mc = Color.White;
        if (a.Goal != null && GoalOpen) { mark = a.Goal.Pos; label = a.Goal.Label; mc = a.Goal.Color; }
        else
        {
            float best = float.MaxValue;
            foreach (var p in a.Pickups) if (!p.Taken && U.FlatDist(p.Pos, Hero.Pos) is var d && d < best) { best = d; mark = p.Pos; mc = p.Color; }
        }
        if (mark is { } m && Fighting && IntroT > 2.6f)
        {
            var cam = LabCam ?? Cam.Cam;
            var world = m + new Vector3(0, 1.9f, 0);
            var sp = GetWorldToScreen(world, cam);
            bool behind = Vector3.Dot(world - cam.Position, cam.Target - cam.Position) < 0;
            if (behind) { sp.X = W - sp.X; sp.Y = H - 60; }
            float x = U.Clamp(sp.X, 50, W - 50), y = U.Clamp(sp.Y, 130, H - 110);
            float dist = U.FlatDist(m, Hero.Pos);
            if (dist > 1.6f)
            {
                DrawPoly(new Vector2(x, y), 3, 10, 90, U.Alpha(mc, 0.9f));
                Txt($"{(label != null ? label + "  " : "")}{dist:0} m", (int)x, (int)y - 30, 16, mc, 1);
            }
        }
        // what there is to collect
        if (PickupsTotal > 0)
        {
            int y0 = GangTotal > 0 && ShowGang ? 112 : 18;
            Txt(Rules.T("collect.label"), W - 30, y0, 20, U.C(255, 200, 120), 2);
            Txt($"{Collected} / {PickupsTotal}", W - 30, y0 + 24, 40, Color.White, 2);
        }
        // how sure the guards are
        float sus = Suspicion;
        if (sus > 0.02f && Fighting)
        {
            int bw = 260; int by = HasClock ? 108 : 56;
            Bar(W / 2 - bw / 2, by, bw, 10, sus, U.Mix(U.C(250, 230, 120), U.C(255, 60, 40), sus), U.C(30, 30, 30, 200));
            Txt(sus > 0.6f ? Rules.T("guard.seen") : "?", W / 2, by + 14, 16, U.Mix(U.C(250, 230, 120), U.C(255, 60, 40), sus), 1);
        }
        else if (HeroHidden && Fighting && a.Guards.Count > 0) Txt(Rules.T("hidden.label"), W / 2, HasClock ? 108 : 56, 16, U.C(140, 220, 170), 1);
        if (!HasClock && !MasterPhase && (a.Objective ?? Rules.T("fight.sub." + Rules.Win.ToString().ToLowerInvariant())) is { Length: > 0 } obj && Fighting)
            Txt(obj.ToUpperInvariant(), W / 2, 18, 18, U.C(255, 220, 150), 1);
        Scripts.Each(s => s.DrawHud(this, t));
    }

    // ---------------------------------------------------------------- story slides: the game's opening, an arena's own
    List<Story.Slide> storyNow = Story.Slides; Action storyThen;
    /// <summary>Shows story slides, then goes on (to the arena select when nothing is given).</summary>
    public void PlayStory(List<Story.Slide> slides, Action then = null)
    {
        if (slides == null || slides.Count == 0) { if (then != null) then(); else Screen = Screen.Select; return; }
        storyNow = slides; storyThen = then; StoryIndex = 0; storyType = 0; storyCastFor = -1; Screen = Screen.Story;
    }
    void StoryDone() { var then = storyThen; storyThen = null; if (then != null) then(); else Screen = Screen.Select; }

    /// <summary>Goes into an arena as a player does: its opening slides first, if it has any, then its fight.</summary>
    public void EnterArena(int index)
    {
        index = Math.Clamp(index, 0, Arenas.All.Length - 1);
        var intro = Arenas.All[index]().Intro;
        if (intro is { Count: > 0 } && Auto == null) { Sfx.Music("menu"); PlayStory(intro, () => StartFight(index)); }
        else StartFight(index);
    }
}
