using System.Numerics;

namespace Viewwor.Trail;

/// <summary>Plays a chapter from the "solution" in its JSON, through the same inputs a player has. With --verify it
/// reports PASS or FAIL. A death is a failure.</summary>
public sealed class TrailSolver
{
    readonly TrailChapter ch; readonly TrailGirl g; readonly List<J> steps;
    int i, phase; float st; public float Total; bool crouch; public bool Finished; public string Line = "";

    public TrailSolver(TrailChapter chapter, List<J> solution, int fromCp)
    {
        ch = chapter; g = chapter.Girl; steps = solution;
        if (fromCp >= 0) for (int k = 0; k < steps.Count; k++) if (steps[k].S("a") == "cp" && steps[k].I("n") == fromCp) i = k + 1;
    }

    void Log(string msg) => Console.WriteLine($"SOLVER ch{ch.Idx + 1} [{i}/{steps.Count}] t={Total:0.0} {msg}");

    public void Done(bool ok, string why)
    {
        if (Finished) return;
        Finished = true;
        Line = $"VERIFY ch{ch.Idx + 1} {(ok ? "PASS" : "FAIL")} time={Total:0.0}s step={i}/{steps.Count} {why}";
        Console.WriteLine(Line);
        ch.Game.VerifyResults.Add(Line);
        if (ch.Audit != null) Console.WriteLine(ch.Audit.Report(ch.Idx + 1));
    }

    void ResetInputs() { g.InX = 0; g.InUp = false; g.InDown = false; g.InRun = false; g.InGrab = false; g.InCrouch = crouch; }
    void Next() { i++; st = 0; phase = 0; }

    public void Step(float dt)
    {
        if (Finished) return;
        Total += dt;
        if (ch.Game.Args.ContainsKey("trace") && (int)(Total * 60f) % 30 == 0)
        {
            string ns = "";
            foreach (var (k, n) in ch.Npcs) if (n.Hostile) ns += $" {k}(x={n.Pos.X:0.0} f={(int)n.Facing} {n.State} m={n.Meter:0.00})";
            Console.WriteLine($"TRACE t={Total:0.0} step={i} {steps[Math.Min(i, steps.Count - 1)].S("a")} girl x={g.Pos.X:0.00} y={g.Pos.Y:0.00} lane={g.Lane} {g.State} hid={g.Hidden} cr={g.CrouchAmt:0.0}{ns}");
        }
        if (i >= steps.Count)
        {
            ResetInputs();
            if (st > 8) Done(false, "solution ended before the exit");
            st += dt;
            return;
        }
        var s = steps[i];
        st += dt;
        if (st > s.F("max", 40))
        {
            ResetInputs(); Done(false, $"timeout on step {i} {s.El} (girl x={g.Pos.X:0.00} y={g.Pos.Y:0.00} lane={g.Lane} state={g.State})"); return;
        }
        ResetInputs();
        string a = s.S("a");
        switch (a)
        {
            case "cp": Next(); break;
            case "log": Log(s.S("msg")); Next(); break;
            case "crouch": crouch = s.B("on", true); g.InCrouch = crouch; Next(); break;
            case "wait": if (st >= s.F("t")) Next(); break;
            case "face":
                g.InX = s.F("dir") * 0.2f;
                if (g.Facing == s.F("dir") && MathF.Abs(g.Speed) < 0.05f) Next();
                break;
            case "go":
            {
                float dx = s.F("to") - g.Pos.X, tol = s.F("tol", 0.1f); bool run = s.B("run"); float stopD = run ? 0.95f : 0;
                if (g.State != "ground" || g.Shot is "run_stop" or "squat_down") return;
                if (MathF.Abs(dx) <= tol || (run && MathF.Abs(dx) < stopD))
                {
                    if (MathF.Abs(g.Speed) < 0.05f && g.Shot == "") Next();
                    return;
                }
                g.InX = MathF.Sign(dx); g.InRun = run;
                if (s.B("sneak")) g.InCrouch = true;
                break;
            }
            case "hold":
                g.InX = s.F("x"); g.InRun = s.B("run"); g.InUp = s.B("up"); g.InGrab = s.B("grab");
                if (s.B("sneak")) g.InCrouch = true;
                if (st >= s.F("t")) Next();
                break;
            case "leap": case "jump":
                // keep the current motion (running toward dir for a leap) and press jump
                if (a == "leap") { g.InX = s.F("dir", g.Facing); g.InRun = true; }
                if (phase == 0)
                {
                    if (a == "leap" && MathF.Abs(g.Speed) < 2.2f) return;
                    if (s.Has("at") && (g.Pos.X - s.F("at")) * g.Facing < 0) return;
                    g.InJump = true; phase = 1; return;
                }
                if (phase == 1 && g.Shot != "") phase = 2;
                if (phase >= 1 && g.Shot == "" && g.State == "ground" && st > 0.3f) Next();
                break;
            case "climb":
                if (phase == 0) g.InUp = true;
                if (g.State == "climb") phase = 1;
                if (phase == 1 && g.State == "ground") Next();
                break;
            case "ladder":
            {
                bool up = s.S("dir", "up") == "up";
                g.InUp = up; g.InDown = !up;
                if (g.State == "ladder") phase = 1;
                if (phase == 1 && g.State == "ground") Next();
                break;
            }
            case "door":
                if (phase == 0) g.InUp = true;
                if (g.State == "door") phase = 1;
                if (phase == 1 && g.State == "ground") Next();
                break;
            case "use":
                if (phase == 0)
                {   // (pressed when she can act on it - standing still, nothing else playing - as a player would)
                    if (g.State != "ground" || (g.Shot != "" && g.Shot != "look_around") || MathF.Abs(g.Speed) > 0.4f) return;
                    ch.PressInteract(); phase = 1; st = 0; return;
                }
                if (st > 0.4f && g.Shot == "") Next();
                break;
            case "push": case "pull":
            {
                var c = ch.Crates[s.S("crate")].Solid;
                float cx = (c.X0 + c.X1) * 0.5f, to = s.F("to"), dir = MathF.Sign(to - cx);
                if (MathF.Abs(to - cx) < s.F("tol", 0.06f) || (dir > 0 && cx > to) || (dir < 0 && cx < to))
                {
                    if (MathF.Abs(g.Speed) < 0.05f) Next();
                    return;
                }
                if (a == "pull") g.InGrab = true;
                g.InX = dir;
                break;
            }
            case "until": if (Cond(s.O("cond"))) Next(); break;
            default: Log("unknown step " + a); Next(); break;
        }
    }

    bool Cond(J c)
    {
        if (c.Has("all")) { foreach (var k in c.A("all")) if (!Cond(k)) return false; return true; }
        if (c.Has("npc"))
        {
            if (!ch.Npcs.TryGetValue(c.S("npc"), out var n)) return c.B("gone");
            if (c.Has("x_gt") && !(n.Pos.X > c.F("x_gt"))) return false;
            if (c.Has("x_lt") && !(n.Pos.X < c.F("x_lt"))) return false;
            if (c.Has("facing") && n.Facing != c.F("facing")) return false;
            if (c.Has("state") && n.State != c.S("state")) return false;
            if (c.Has("not_state") && n.State == c.S("not_state")) return false;
            if (c.Has("dist_gt") && MathF.Abs(n.Pos.X - g.Pos.X) <= c.F("dist_gt")) return false;
            return true;
        }
        if (c.Has("hazard"))
        {
            foreach (var hz in ch.Hazards)
            {
                if (hz.Id != c.S("hazard")) continue;
                var h = hz.Cfg; float period = h.F("period", 1);
                float p = hz.T + h.F("offset"); p -= MathF.Floor(p / period) * period;
                if (c.Has("phase_gt") && !(p > c.F("phase_gt"))) return false;
                if (c.Has("phase_lt") && !(p < c.F("phase_lt"))) return false;
                if (c.Has("spot_gt") || c.Has("spot_lt"))
                {
                    float mid = (h.F("x0") + h.F("x1")) * 0.5f, amp = (h.F("x1") - h.F("x0")) * 0.5f;
                    float sx = mid + amp * MathF.Sin(MathF.Tau * hz.T / h.F("period") + h.F("phase"));
                    float sv = MathF.Cos(MathF.Tau * hz.T / h.F("period") + h.F("phase"));
                    if (c.Has("spot_gt") && !(sx > c.F("spot_gt"))) return false;
                    if (c.Has("spot_lt") && !(sx < c.F("spot_lt"))) return false;
                    if (c.Has("moving") && MathF.Sign(sv) != c.F("moving")) return false;
                }
                if (c.Has("x_gt") && !((hz.Type == "fire" ? hz.X : h.F("x")) > c.F("x_gt"))) return false;
                return true;
            }
            return false;
        }
        if (c.Has("gate")) return ch.Gates[c.S("gate")].Open == c.B("open", true);
        if (c.Has("lift"))
        {
            float y = ch.Lifts[c.S("lift")].Solid.Y1;
            if (c.Has("y_gt") && !(y > c.F("y_gt"))) return false;
            if (c.Has("y_lt") && !(y < c.F("y_lt"))) return false;
            return true;
        }
        if (c.Has("girl"))
        {
            if (c.Has("x_gt") && !(g.Pos.X > c.F("x_gt"))) return false;
            if (c.Has("y_gt") && !(g.Pos.Y > c.F("y_gt"))) return false;
            return true;
        }
        if (c.Has("t_gt")) return st > c.F("t_gt");
        return true;
    }
}
