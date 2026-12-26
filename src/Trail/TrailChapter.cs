using System.Numerics;
using System.Text.Json;

namespace Viewwor.Trail;

public sealed class Crate { public string Id; public Solid Solid; public float Vy, D; public string Look; }
public sealed class Gate { public string Id; public Solid Solid; public bool Open; public float CloseT = -1, Lift, K; public string Look; }
public sealed class Lift { public string Id; public Solid Solid; public float Lo, Hi, Target, Speed, Cycle, Wait; }
public sealed class WaterBody { public string Id; public Water D; public float Target, Base, RestoreT = -1; public bool HasRestore; }
public sealed class Lever { public J Cfg; public string Id; public float X, Y; public int Lane; public bool On, Once; public float TOn = -1; public bool HasTOn; }
public sealed class Door { public string Id = "", Look = "door", Verb = "enter"; public float X, Y, ToX, ToY; public int Lane, ToLane; public bool Locked, HasToY, Draw; }
public sealed class Evidence { public J Cfg; public string Id; public float X, Y; public int Lane; public bool Taken; public float HideT = -1; }
public sealed class Trigger { public J Cfg; public string Id; public bool Fired; }
public sealed class Hazard
{
    public J Cfg; public string Id, Type; public bool On; public float T, K, X, Y; public int Lane; public Solid Solid;
    public bool Warned, Hissed; public float SpotX, SpotY, CarsZ = 80;
}

/// <summary>One chapter: built from data/chapters/chN.json, then played.</summary>
public sealed partial class TrailChapter
{
    public int Idx; public J Data;
    public readonly TrailWorld World = new();
    public TrailGirl Girl;
    public float Lz(int l) => l switch { 0 => 0, -1 => -3.6f, -2 => -7.2f, 1 => 3.2f, _ => l * 3.6f };

    public readonly Dictionary<string, Crate> Crates = new();
    public readonly Dictionary<string, Gate> Gates = new();
    public readonly Dictionary<string, Lift> Lifts = new();
    public readonly Dictionary<string, WaterBody> Waters = new();
    public readonly List<Lever> Levers = new();
    public readonly List<Door> Doors = new();
    public readonly List<Evidence> Evid = new();
    public readonly List<J> Checkpoints = new();
    public readonly List<Trigger> Triggers = new();
    public readonly List<Hazard> Hazards = new();
    public readonly Dictionary<string, TrailNpc> Npcs = new();
    public readonly List<TrailNpc> NpcOrder = new();
    public float T, DeadT = -1, Heart, Shake; public bool Finished;
    public TrailSolver Solver; public int CpIndex = -1; J exit; bool hasExit;
    public string InteractHint = "";
    public TrailHud Hud; public TrailAudio Audio; public TrailGame Game;
    List<J> npcDefs = new();

    public TrailChapter(TrailGame game, int idx)
    {
        Game = game; Idx = idx;
        Data = new J(JsonDocument.Parse(File.ReadAllText(Path.Combine(game.Dir, "data", "chapters", $"ch{idx + 1}.json"))).RootElement);
        Hud = new TrailHud(game); Audio = new TrailAudio(game);
        rng = new Random(idx * 7919 + 13);
        BuildTerrain(); BuildRooms();
        Girl = new TrailGirl(); Girl.Setup(World, Lz, game.GirlMeta);
        Girl.DoorPace = game.DoorPace;
        Girl.Died += OnDied;
        Girl.Landed += h => { if (h > 0.6f) Audio.Play("land", Girl.Pos, -6 + h * 4); };
        BuildInteractables(); BuildNpcs(); BuildHazards(); Spawn();
        Hud.SetChapter(idx, TrailGame.Chapters[idx].title, Data.S("objective"));
        Audio.Ambience(Data.Has("ambience") ? Data.SA("ambience") : new[] { "rain" });
        if (game.Args.ContainsKey("solve") || game.Args.ContainsKey("verify"))
            Solver = new TrailSolver(this, Data.A("solution"), game.Save.Checkpoint);
        else if (game.Save.Checkpoint < 0) Hud.Card(TrailGame.Chapters[idx].title.ToUpperInvariant(), TrailGame.Chapters[idx].line, 4);
        BuildView();
    }

    // ---- terrain -------------------------------------------------------------------------------------------
    void BuildTerrain()
    {
        World.KillY = Data.F("kill_y", -6);
        foreach (var g in Data.A("ground"))
        {   // [x0, x1, top, lane?, look?, depth?]
            var a = g.Items();
            int lane = a.Count > 3 ? (int)a[3].AsF() : 0;
            var s = World.AddSolid(a[0].AsF(), a[1].AsF(), a[2].AsF() - 4, a[2].AsF(), lane);
            SolidVis(s, a.Count > 4 ? a[4].AsS("dirt") : "dirt", a.Count > 5 ? a[5].AsF(3.4f) : 3.4f, 0.2f);
        }
        foreach (var b in Data.A("blocks"))
        {
            var s = World.AddSolid(b.F("x0"), b.F("x1"), b.F("y0"), b.F("y1"), b.I("lane"), b.S("kind", "solid"), b.S("id"));
            s.OneWay = b.B("one_way");
            SolidVis(s, b.S("look", "stone"), b.F("depth", 2.2f), b.F("dz"));
        }
        foreach (var st in Data.A("stairs"))
        {   // rising toward x1 when y1 > y0
            int n = st.I("steps", 8), lane = st.I("lane");
            float x0 = st.F("x0"), x1 = st.F("x1"), y0 = st.F("y0"), y1 = st.F("y1");
            for (int i = 0; i < n; i++)
            {
                float xa = x0 + (x1 - x0) * ((float)i / n), xb = x0 + (x1 - x0) * ((float)(i + 1) / n), y = y0 + (y1 - y0) * ((float)(i + 1) / n);
                var s = World.AddSolid(xa, xb, MathF.Min(y0, y1) - 0.2f, y, lane);
                SolidVis(s, st.S("look", "wood"), 1.1f, -0.6f);
            }
        }
        foreach (var l in Data.A("ladders"))
        {
            var ld = new Ladder { X = l.F("x"), Y0 = l.F("y0"), Y1 = l.F("y1"), Lane = l.I("lane") };
            World.Ladders.Add(ld); LadderVis(ld);
        }
        foreach (var h in Data.A("hides"))
        {
            float y = h.F("y");
            var hd = new Hide { X0 = h.F("x0"), X1 = h.F("x1"), Y0 = y, Y1 = y + 1.2f, Lane = h.I("lane") };
            World.Hides.Add(hd); HideVis(hd, h.S("look", "grass"));
        }
        foreach (var w in Data.A("water"))
        {
            var wd = new Water { X0 = w.F("x0"), X1 = w.F("x1"), Y = w.F("y"), Lane = w.I("lane") };
            World.Waters.Add(wd);
            var wb = new WaterBody { Id = w.S("id"), D = wd, Target = wd.Y, Base = wd.Y };
            if (w.Has("id")) Waters[wb.Id] = wb;
            WaterVis(wb);
        }
    }

    static List<(float, float)> SplitSpan(float a, float b, List<J> holes)
    {
        var hs = new List<(float, float)>();
        foreach (var h in holes) { var it = h.Items(); hs.Add((it[0].AsF(), it[1].AsF())); }
        hs.Sort((p, q) => p.Item1.CompareTo(q.Item1));
        var o = new List<(float, float)>(); float cur = a;
        foreach (var h in hs)
        {
            if (h.Item1 > cur) o.Add((cur, MathF.Min(h.Item1, b)));
            cur = MathF.Max(cur, h.Item2);
        }
        if (cur < b) o.Add((cur, b));
        return o;
    }

    void BuildRooms()
    {
        foreach (var r in Data.A("rooms"))
        {
            int lane = r.I("lane", -1);
            float x0 = r.F("x0"), x1 = r.F("x1"), y0 = r.F("y0"), y1 = r.F("y1", y0 + 2.8f);
            var floors = SplitSpan(x0, x1, r.A("floor_holes"));
            foreach (var sg in floors) World.AddSolid(sg.Item1, sg.Item2, y0 - 0.25f, y0, lane);
            var ceil = r.B("open_top") ? new List<(float, float)>() : SplitSpan(x0, x1, r.A("ceiling_holes"));
            foreach (var sg in ceil) World.AddSolid(sg.Item1, sg.Item2, y1 - 0.22f, y1, lane);
            var walls = new List<(float, float, float)>();
            foreach (var (name, a, b) in new[] { ("left", x0 - 0.2f, x0), ("right", x1, x1 + 0.2f) })
            {
                if (r.B("open_" + name)) continue;
                float gapH = r.B("pass_" + name) ? 2.1f : 0;
                World.AddSolid(a, b, y0 + gapH, y1, lane);
                walls.Add((a, b, y0 + gapH));
            }
            RoomVis(r, lane, x0, x1, y0, y1, floors, ceil, walls);
        }
    }

    // ---- interactables -------------------------------------------------------------------------------------
    float GroundOr(J c, int lane) => c.Has("y") ? c.F("y") : World.Ground(c.F("x"), c.F("y_hint"), lane, 0.05f, 0.35f);

    void BuildInteractables()
    {
        foreach (var c in Data.A("crates"))
        {
            int lane = c.I("lane"); float w = c.F("w", 0.62f), h = c.F("h", 0.6f), y = GroundOr(c, lane);
            var s = World.AddSolid(c.F("x") - w * 0.5f, c.F("x") + w * 0.5f, y, y + h, lane, "crate", c.S("id"));
            Crates[c.S("id")] = new Crate { Id = c.S("id"), Solid = s, D = c.F("d", 0.7f), Look = c.S("look", "crate") };
        }
        foreach (var g in Data.A("gates"))
        {
            var s = World.AddSolid(g.F("x0"), g.F("x1"), g.F("y0"), g.F("y1"), g.I("lane"), "gate", g.S("id"));
            Gates[g.S("id")] = new Gate { Id = g.S("id"), Solid = s, Lift = g.F("lift", g.F("y1") - g.F("y0") + 0.1f), Look = g.S("look", "metal") };
            if (g.B("open")) SetGate(g.S("id"), true, -1);
        }
        foreach (var l in Data.A("lifts"))
        {
            var s = World.AddSolid(l.F("x0"), l.F("x1"), l.F("y_low") - 0.2f, l.F("y_low"), l.I("lane"), "lift", l.S("id"));
            var lf = new Lift { Id = l.S("id"), Solid = s, Lo = l.F("y_low"), Hi = l.F("y_high"), Target = l.F("y_low"), Speed = l.F("speed", 0.8f), Cycle = l.F("cycle") };
            Lifts[lf.Id] = lf;
            if (l.S("start", "low") == "high") { lf.Target = lf.Hi; SetLiftY(lf, lf.Hi); }
        }
        foreach (var lv in Data.A("levers"))
        {
            int lane = lv.I("lane");
            Levers.Add(new Lever { Cfg = lv, Id = lv.S("id"), X = lv.F("x"), Y = GroundOr(lv, lane), Lane = lane, Once = lv.B("once") });
        }
        foreach (var d in Data.A("doors"))
        {
            int lane = d.I("lane"); float y = GroundOr(d, lane);
            var e = new Door { Id = d.S("id"), Look = d.S("look", "door"), Verb = d.S("verb", "enter"), X = d.F("x"), Y = y, Lane = lane, ToLane = d.I("to_lane"),
                               ToX = d.F("to_x", d.F("x")), HasToY = d.Has("to_y"), ToY = d.F("to_y"), Locked = d.B("locked"), Draw = d.S("look", "door") == "door" && d.B("draw", true) };
            Doors.Add(e);
            if (d.B("two_way", true))
            {
                float toY = d.Has("to_y") ? d.F("to_y") : World.Ground(e.ToX, y, e.ToLane, 0.05f, 0.35f);
                Doors.Add(new Door { X = e.ToX, Lane = e.ToLane, Y = toY, ToLane = lane, ToX = d.F("x"), ToY = y, HasToY = true, Locked = d.B("locked_back"), Id = d.S("id") + "_back", Look = d.S("look", "door") });
            }
        }
        foreach (var e in Data.A("evidence"))
        {
            int lane = e.I("lane");
            Evid.Add(new Evidence { Cfg = e, Id = e.S("id"), X = e.F("x"), Y = GroundOr(e, lane), Lane = lane, Taken = Game.HasEvidence(e.S("id")) });
        }
        foreach (var c in Data.A("checkpoints")) Checkpoints.Add(c);
        foreach (var tr in Data.A("triggers")) Triggers.Add(new Trigger { Cfg = tr, Id = tr.S("id") });
        exit = Data.O("exit"); hasExit = Data.Has("exit") && exit.Keys().Any();
    }

    // ---- people --------------------------------------------------------------------------------------------
    void BuildNpcs()
    {
        npcDefs = Data.A("npcs");
        foreach (var c in npcDefs)
        {
            if (c.B("spawn_on_trigger") && !Game.Save.CpState.ContainsKey("spawned_" + c.S("id"))) continue;
            SpawnNpc(c, false);
        }
        foreach (var c in Data.A("crowd")) SpawnNpc(c, true);
    }

    TrailNpc SpawnNpc(J c, bool crowd)
    {
        var n = new TrailNpc(); n.Setup(this, c);
        if (crowd) n.Hostile = false;
        string id = c.Has("id") ? c.S("id") : $"npc{Npcs.Count}";
        Npcs[id] = n; NpcOrder.Add(n);
        NpcVis(n);
        return n;
    }

    void RemoveNpc(string id) { if (Npcs.TryGetValue(id, out var n)) { n.Removed = true; Npcs.Remove(id); NpcOrder.Remove(n); } }

    public void OnAlarm(float x, int lane)
    {
        Audio.Play("sting", Girl.Pos, -4);
        float r = Data.F("alarm_radius", 30);
        foreach (var n in NpcOrder)
            if (n.Hostile && n.Kind is "guard" or "watchman" or "assassin" && MathF.Abs(n.Pos.X - x) < r) n.Hunt(x);
    }

    // ---- hazards -------------------------------------------------------------------------------------------
    void BuildHazards()
    {
        foreach (var h in Data.A("hazards"))
        {
            var hz = new Hazard { Cfg = h, Id = h.S("id"), Type = h.S("type"), On = h.B("on", true), Lane = h.I("lane") };
            switch (hz.Type)
            {
                case "crusher":
                    hz.Solid = World.AddSolid(h.F("x0"), h.F("x1"), h.F("y_top"), h.F("y_top") + 1.4f, hz.Lane, "crusher", h.S("id"));
                    break;
                case "fire":
                    hz.X = h.F("start_x"); hz.On = h.B("on", false);
                    break;
            }
            Hazards.Add(hz);
        }
    }

    // ---- spawning and checkpoint state ---------------------------------------------------------------------
    void Spawn()
    {
        var sp = Data.O("spawn");
        CpIndex = Game.Save.Checkpoint;
        if (CpIndex >= 0 && CpIndex < Checkpoints.Count)
        {
            sp = Checkpoints[CpIndex];
            foreach (var (k, v) in Game.Save.CpState)
            {
                var parts = k.Split(':');
                if (parts.Length < 2) continue;
                switch (parts[0])
                {
                    case "crate":
                        if (Crates.TryGetValue(parts[1], out var cr) && v.Length >= 2)
                        { var c = cr.Solid; float w = c.X1 - c.X0, h = c.Y1 - c.Y0; c.X0 = v[0] - w * 0.5f; c.X1 = c.X0 + w; c.Y0 = v[1]; c.Y1 = c.Y0 + h; }
                        break;
                    case "gate": if (Gates.ContainsKey(parts[1]) && v[0] != 0) SetGate(parts[1], true, -1); break;
                    case "lift": if (Lifts.TryGetValue(parts[1], out var lf)) { lf.Target = v[0]; SetLiftY(lf, v[0]); } break;
                    case "water": if (Waters.TryGetValue(parts[1], out var wb)) { wb.Target = v[0]; wb.D.Y = v[0]; } break;
                    case "trigger": foreach (var tr in Triggers) if (tr.Id == parts[1]) tr.Fired = true; break;
                    case "npc": RemoveNpc(parts[1]); break;
                    case "hazard": foreach (var hz in Hazards) if (hz.Id == parts[1]) hz.On = v[0] != 0; break;
                    case "lever": foreach (var lv in Levers) if (lv.Id == parts[1]) lv.On = v[0] != 0; break;
                }
            }
        }
        Girl.Lane = sp.I("lane");
        Girl.Pos = new Vector3(sp.F("x"), sp.Has("y") ? sp.F("y") : World.Ground(sp.F("x"), 0, Girl.Lane, 0.1f, 0.35f), Lz(Girl.Lane));
        Girl.Facing = sp.F("facing", 1); Girl.Yaw = Girl.Facing > 0 ? 0 : MathF.PI;
    }

    Dictionary<string, float[]> CpState()
    {
        var st = new Dictionary<string, float[]>();
        foreach (var (id, c) in Crates) st["crate:" + id] = new[] { (c.Solid.X0 + c.Solid.X1) * 0.5f, c.Solid.Y0 };
        foreach (var (id, g) in Gates) if (g.Open && g.CloseT < 0) st["gate:" + id] = new[] { 1f };
        foreach (var (id, l) in Lifts) st["lift:" + id] = new[] { l.Target };
        foreach (var (id, w) in Waters) st["water:" + id] = new[] { w.HasRestore ? w.Base : w.Target };
        foreach (var tr in Triggers) if (tr.Fired && tr.Cfg.Has("id")) st["trigger:" + tr.Id] = new[] { 1f };
        foreach (var hz in Hazards) if (hz.Cfg.Has("id")) st["hazard:" + hz.Id] = new[] { hz.On ? 1f : 0f };
        foreach (var lv in Levers) if (lv.Cfg.Has("id") && lv.On) st["lever:" + lv.Id] = new[] { 1f };
        foreach (var c in npcDefs) if (c.B("spawn_on_trigger") && Npcs.ContainsKey(c.S("id"))) st["spawned_" + c.S("id")] = new[] { 1f };
        foreach (var (id, v) in Game.Save.CpState) if (id.StartsWith("npc:")) st[id] = v;
        return st;
    }

    // ---- the loop ------------------------------------------------------------------------------------------
    /// <summary>One step of play (60 a second): the chapter, then the girl, then the others, then the solver - the
    /// order the solutions were written against.</summary>
    public void Step(float dt)
    {
        T += dt;
        if (Solver == null) PlayerInput();
        Interactions();
        UpdateCrates(dt); UpdateGates(dt); UpdateLifts(dt); UpdateWaters(dt); UpdateHazards(dt);
        UpdateTriggers(); UpdateCheckpoints(); UpdateExit();
        foreach (var e in Evid) if (e.HideT >= 0) e.HideT += dt;
        if (DeadT >= 0) { DeadT += dt; if (DeadT > 1.8f) Respawn(); }
        if (Restart) return;
        Girl.Update(dt);
        if (Audit != null) PoseStep(dt);
        foreach (var n in NpcOrder.ToArray()) n.Update(dt);
        Solver?.Step(dt);
    }

    public bool Restart, ToTitle; public int NextChapter = -1;

    bool wantInteract;
    public void PressInteract() => wantInteract = true;

    static bool Near<TItem>(IEnumerable<TItem> list, Func<TItem, (float x, float y, int lane, float? minY)> at, TrailGirl girl, float r, out TItem best)
    {
        best = default; bool found = false; float bd = r;
        foreach (var e in list)
        {
            var (x, y, lane, minY) = at(e);
            if (lane != girl.Lane) continue;
            float d = MathF.Abs(x - girl.Pos.X), dy = MathF.Abs(y - girl.Pos.Y);
            if (minY is { } my && girl.Pos.Y < my - 0.02f) continue;
            if (d < bd && dy < 0.9f) { best = e; bd = d; found = true; }
        }
        return found;
    }

    void Interactions()
    {
        InteractHint = "";
        if (Girl.State != "ground" || (Girl.Shot != "" && Girl.Shot != "look_around")) { wantInteract = false; return; }
        bool hasEv = Near(Evid.Where(e => !e.Taken), e => (e.X, e.Y, e.Lane, e.Cfg.Has("min_y") ? e.Cfg.F("min_y") : null), Girl, 0.55f, out var ev);
        bool hasLv = Near(Levers, l => (l.X, l.Y, l.Lane, l.Cfg.Has("min_y") ? l.Cfg.F("min_y") : null), Girl, 0.65f, out var lv);
        bool hasDr = Near(Doors, d => (d.X, d.Y, d.Lane, null), Girl, 0.5f, out var dr);
        if (hasEv) InteractHint = "E  pick up";
        else if (hasLv) InteractHint = "E  " + lv.Cfg.S("verb", "pull");
        else if (hasDr) InteractHint = !dr.Locked ? "W  " + dr.Verb : "locked";
        Hud.Prompt(Game.Save.Prompts ? InteractHint : "");
        // doors open on W (up) as well as E
        if (hasDr && !dr.Locked && (Girl.InUp || wantInteract) && !hasEv && !hasLv)
        {
            wantInteract = false;
            Audio.Play("door", Girl.Pos);
            Girl.EnterDoor(dr.ToLane, dr.ToX, dr.HasToY ? dr.ToY : World.Ground(dr.ToX, Girl.Pos.Y, dr.ToLane, 0.05f, 0.35f));
            return;
        }
        if (!wantInteract) return;
        wantInteract = false;
        if (MathF.Abs(Girl.Speed) > 0.4f) return;
        if (hasEv)
        {
            Girl.Fire("pickup"); Audio.Play("pickup", Girl.Pos);
            ev.Taken = true; ev.HideT = 0;
            Game.AddEvidence(ev.Id);
            Hud.Note(ev.Cfg.S("title", "Evidence"), ev.Cfg.S("text"), Solver == null);
            Audio.Play("motif", Girl.Pos);
            return;
        }
        if (hasLv) UseLever(lv);
    }

    void UseLever(Lever lv)
    {
        if (lv.Once && lv.On) return;
        lv.On = lv.Cfg.B("toggle", true) ? !lv.On : true;
        lv.TOn = T; lv.HasTOn = true;
        Audio.Play("lever", Girl.Pos);
        // a lever that only works while another was pulled recently (a two-person lock)
        if (lv.Cfg.Has("requires"))
        {
            bool ok = false;
            foreach (var o in Levers) if (o.Id == lv.Cfg.S("requires") && o.HasTOn && T - o.TOn <= lv.Cfg.F("within", 20)) ok = true;
            if (!ok)
            {
                lv.On = false;
                Audio.Play("hiss", Girl.Pos); Hud.Toast(lv.Cfg.S("fail", "Nothing. The lock has reset."));
                if (Solver != null) Console.WriteLine($"LEVER {lv.Id} failed");
                return;
            }
            lv.Once = true;
        }
        foreach (var tg in lv.Cfg.A("targets")) Apply(tg, lv.On);
    }

    void Apply(J tg, bool on = true)
    {
        if (tg.Has("gate"))
        {
            string op = tg.S("op", "toggle"); var g = Gates[tg.S("gate")];
            SetGate(tg.S("gate"), op == "toggle" ? !g.Open : op == "open", tg.F("time", -1));
        }
        if (tg.Has("lift"))
        {
            var l = Lifts[tg.S("lift")];
            l.Target = l.Target == l.Lo ? l.Hi : l.Lo;
            if (tg.Has("to")) l.Target = tg.S("to") == "high" ? l.Hi : l.Lo;
            Audio.Play("machine", Girl.Pos);
        }
        if (tg.Has("water"))
        {
            var wt = Waters[tg.S("water")];
            wt.Target = tg.F("y");
            if (tg.Has("time")) { wt.RestoreT = tg.F("time"); wt.HasRestore = true; }
            if (Solver != null) Console.WriteLine($"LEVER water {tg.S("water")} -> {tg.F("y")}");
            Audio.Play("hiss", Girl.Pos);
        }
        if (tg.Has("hazard")) foreach (var hz in Hazards) if (hz.Id == tg.S("hazard")) hz.On = tg.Has("on") ? tg.B("on") : !hz.On;
        if (tg.Has("hunt") && Npcs.TryGetValue(tg.S("hunt"), out var hn)) hn.Hunt(Girl.Pos.X);
        if (tg.Has("spawn")) foreach (var c in npcDefs) if (c.S("id") == tg.S("spawn") && !Npcs.ContainsKey(c.S("id"))) SpawnNpc(c, false);
        if (tg.Has("despawn")) RemoveNpc(tg.S("despawn"));
        if (tg.Has("npc_state") && Npcs.TryGetValue(tg.S("npc"), out var ns))
        {
            ns.State = tg.S("npc_state");
            if (tg.Has("x")) ns.Pos.X = tg.F("x");
        }
        if (tg.Has("card")) Hud.Card(tg.S("card"), tg.S("line"), tg.F("time", 3.5f));
        if (tg.Has("objective")) Hud.Objective(tg.S("objective"));
        if (tg.Has("unlock_door")) foreach (var d in Doors) if (d.Id == tg.S("unlock_door")) d.Locked = false;
        if (tg.Has("sfx")) Audio.Play(tg.S("sfx"), Girl.Pos);
        if (tg.Has("father_follow") && Npcs.TryGetValue("father", out var fa)) fa.State = "follow";
    }

    void SetGate(string id, bool open, float closeAfter)
    {
        var g = Gates[id];
        g.Open = open; g.Solid.Active = !open; g.CloseT = open ? closeAfter : -1;
        Audio?.Play("gate", new Vector3((g.Solid.X0 + g.Solid.X1) * 0.5f, g.Solid.Y0, 0));
    }

    static float MoveToward(float a, float b, float d) => MathF.Abs(b - a) <= d ? b : a + MathF.Sign(b - a) * d;

    void UpdateGates(float dt)
    {
        foreach (var (id, g) in Gates)
        {
            if (g.Open && g.CloseT > 0)
            {
                g.CloseT -= dt;
                if (g.CloseT <= 0)
                {   // never close on her: wait until she is clear
                    var s = g.Solid;
                    if (!(Girl.Lane == s.Lane && Girl.Pos.X + 0.2f > s.X0 && Girl.Pos.X - 0.2f < s.X1)) SetGate(id, false, -1);
                    else g.CloseT = 0.05f;
                }
            }
            g.K = MoveToward(g.K, g.Open ? 1 : 0, dt / 0.7f);
        }
    }

    void SetLiftY(Lift l, float y) { l.Solid.Y1 = y; l.Solid.Y0 = y - 0.2f; }

    void UpdateLifts(float dt)
    {
        foreach (var l in Lifts.Values)
        {
            if (l.Cycle > 0 && MathF.Abs(l.Solid.Y1 - l.Target) < 0.01f)
            {
                l.Wait += dt;
                if (l.Wait > l.Cycle) { l.Wait = 0; l.Target = l.Target == l.Lo ? l.Hi : l.Lo; }
            }
            float y0 = l.Solid.Y1, y = MoveToward(y0, l.Target, l.Speed * dt);
            bool onIt = Girl.Lane == l.Solid.Lane && Girl.State == "ground" && MathF.Abs(Girl.Pos.Y - y0) < 0.05f && Girl.Pos.X > l.Solid.X0 - 0.1f && Girl.Pos.X < l.Solid.X1 + 0.1f;
            SetLiftY(l, y);
            if (onIt) Girl.Pos.Y = y;
            foreach (var c in Crates.Values)
            {
                var cs = c.Solid;
                if (cs.Lane == l.Solid.Lane && MathF.Abs(cs.Y0 - y0) < 0.05f && cs.X0 < l.Solid.X1 && cs.X1 > l.Solid.X0) { float hh = cs.Y1 - cs.Y0; cs.Y0 = y; cs.Y1 = y + hh; }
            }
        }
    }

    void UpdateWaters(float dt)
    {
        foreach (var w in Waters.Values)
        {
            if (w.HasRestore)
            {
                w.RestoreT -= dt;
                if (w.RestoreT <= 0) { w.HasRestore = false; w.Target = w.Base; Audio.Play("water", Girl.Pos); }
            }
            w.D.Y = MoveToward(w.D.Y, w.Target, dt * 0.6f);
        }
    }

    void UpdateCrates(float dt)
    {
        foreach (var c in Crates.Values)
        {
            var s = c.Solid; float cx = (s.X0 + s.X1) * 0.5f;
            float g = World.Ground(cx, s.Y0 + 0.01f, s.Lane, (s.X1 - s.X0) * 0.25f, 0.01f, s);
            if (g < s.Y0 - 0.005f)
            {
                c.Vy -= 9.81f * dt;
                float ny = MathF.Max(s.Y0 + c.Vy * dt, g), h = s.Y1 - s.Y0; s.Y0 = ny; s.Y1 = ny + h;
                if (ny <= g + 0.001f)
                {
                    if (c.Vy < -2) Audio.Play("crate_land", new Vector3(cx, ny, 0));
                    c.Vy = 0;
                }
            }
            else c.Vy = 0;
        }
        Audio.Loop("scrape", Girl.PushAmt > 0.5f || Girl.PullAmt > 0.5f);
    }

    static float PosMod(float a, float b) => a - MathF.Floor(a / b) * b;

    void UpdateHazards(float dt)
    {
        foreach (var hz in Hazards)
        {
            hz.T += dt; var h = hz.Cfg;
            switch (hz.Type)
            {
                case "searchlight":
                {
                    if (!hz.On) break;
                    float mid = (h.F("x0") + h.F("x1")) * 0.5f, amp = (h.F("x1") - h.F("x0")) * 0.5f;
                    float sx = mid + amp * MathF.Sin(MathF.Tau * hz.T / h.F("period") + h.F("phase"));
                    float gy = World.Ground(sx, 20, hz.Lane, 0.1f, 0);
                    if (float.IsNegativeInfinity(gy)) gy = 0;
                    hz.SpotX = sx; hz.SpotY = gy;
                    float w = h.F("width", 1.4f);
                    bool inBeam = Girl.Lane == hz.Lane && MathF.Abs(Girl.Pos.X - sx) < w * 0.5f && Girl.State != "dead" && !Girl.Hidden && Girl.Pos.Y < gy + 1.5f;
                    if (inBeam) { hz.K += dt; if (hz.K > h.F("grace", 0.3f)) { Audio.Play("shot", Girl.Pos); Girl.Kill("shot"); } }
                    else hz.K = 0;
                    break;
                }
                case "train":
                {
                    float period = h.F("period"), dur = h.F("dur", 2.5f), off = h.F("offset");
                    float ph = PosMod(hz.T + off, period);
                    bool active = hz.On && ph < dur;
                    if (hz.On) hz.CarsZ = ph < dur + 1 ? 55 + (-60 - 55) * (ph / dur) : 80;
                    if (h.B("stopped")) hz.CarsZ = Lz(hz.Lane) + 1;
                    bool warn = hz.On && ph > period - 1.5f;
                    if (warn && !hz.Warned) { hz.Warned = true; Audio.Play("horn", new Vector3((h.F("x0") + h.F("x1")) * 0.5f, 1, -10)); }
                    if (!warn) hz.Warned = false;
                    if (active && Girl.Lane == hz.Lane && Girl.State != "dead" && Girl.Pos.X > h.F("x0") && Girl.Pos.X < h.F("x1") && Girl.Pos.Y < h.F("y") + 2)
                    { Audio.Play("train_hit", Girl.Pos); Girl.Kill("train"); }
                    if (active && ph < 0.05f) Audio.Play("train", new Vector3((h.F("x0") + h.F("x1")) * 0.5f, 1, 0));
                    break;
                }
                case "crusher":
                {
                    float period = h.F("period"), off = h.F("offset");
                    float ph = PosMod(hz.T + off, period) / period, top = h.F("y_top"), bot = h.F("y_bot"), y;
                    // hold up 55 %, slam 5 %, hold down 15 %, rise 25 %
                    if (!hz.On) y = top;
                    else if (ph < 0.55f) y = top;
                    else if (ph < 0.60f) y = top + (bot - top) * ((ph - 0.55f) / 0.05f);
                    else if (ph < 0.75f) y = bot;
                    else y = bot + (top - bot) * ((ph - 0.75f) / 0.25f);
                    var s = hz.Solid; float was = s.Y0;
                    s.Y0 = y; s.Y1 = y + 1.4f;
                    if (was > bot + 0.01f && y <= bot + 0.01f) { Audio.Play("slam", new Vector3((s.X0 + s.X1) * 0.5f, y, 0)); Shake = 0.25f; }
                    if (hz.On && ph > 0.50f && ph < 0.55f && !hz.Hissed) { hz.Hissed = true; Audio.Play("hiss", new Vector3((s.X0 + s.X1) * 0.5f, y, 0)); }
                    if (ph < 0.5f) hz.Hissed = false;
                    if (Girl.Lane == s.Lane && Girl.State != "dead" && Girl.Pos.X + 0.15f > s.X0 && Girl.Pos.X - 0.15f < s.X1 && Girl.Pos.Y < y && Girl.Pos.Y + Girl.Height > y) Girl.Kill("crushed");
                    break;
                }
                case "fire":
                {
                    if (!hz.On) break;
                    hz.X += h.F("speed") * dt;
                    if (Girl.State != "dead") hz.Y = Girl.Pos.Y;
                    Audio.Loop("fire", true);
                    if (Girl.State != "dead" && Girl.Pos.X < hz.X + 0.3f) Girl.Kill("fire");
                    break;
                }
            }
        }
    }

    void UpdateTriggers()
    {
        foreach (var tr in Triggers)
        {
            if (tr.Fired) continue;
            var c = tr.Cfg;
            if (c.I("lane", Girl.Lane) != Girl.Lane) continue;
            if (Girl.Pos.X < c.F("x")) continue;
            if (c.Has("y_min") && Girl.Pos.Y < c.F("y_min")) continue;
            if (c.Has("needs") && !Game.HasEvidence(c.S("needs"))) continue;
            tr.Fired = true;
            foreach (var a in c.A("do")) Apply(a);
        }
    }

    void UpdateCheckpoints()
    {
        for (int i = 0; i < Checkpoints.Count; i++)
        {
            if (i <= CpIndex) continue;
            var c = Checkpoints[i];
            if (Girl.Lane == c.I("lane") && Girl.Pos.X >= c.F("x") && Girl.State == "ground" && DeadT < 0)
            {
                if (c.Has("y_min") && Girl.Pos.Y < c.F("y_min")) continue;
                CpIndex = i;
                Game.ReachCheckpoint(i, CpState());
                Hud.Toast("Checkpoint");
            }
        }
    }

    void UpdateExit()
    {
        if (Finished || !hasExit) return;
        if (Girl.Lane != exit.I("lane") || Girl.Pos.X < exit.F("x")) return;
        foreach (var need in exit.SA("needs"))
            if (!Game.HasEvidence(need)) { Hud.Objective(exit.S("missing", "Something here matters. Look again.")); return; }
        Finished = true;
        foreach (var a in Data.A("exit_do")) Apply(a);
        if (Data.B("exit_freeze")) { Girl.InX = 0; Girl.Speed = 0; Girl.CrouchAmt = 1; Girl.State = "frozen"; }
        Game.ChapterDone(Idx);
        if (Solver != null) { Solver.Done(true, "exit"); return; }
        var outro = new List<(string, string)>();
        foreach (var o in Data.A("outro")) { var it = o.Items(); outro.Add(it.Count > 1 ? (it[0].AsS(), it[1].AsS()) : it.Count == 1 ? (it[0].AsS(), "") : (o.S("title", o.S("card")), o.S("line", o.S("text")))); }
        Hud.Sequence(outro, () => { if (Idx + 1 < TrailGame.Chapters.Length) NextChapter = Idx + 1; else ToTitle = true; });
    }

    void OnDied(string cause)
    {
        DeadT = 0; Game.Deaths++;
        Audio.Play("death_" + (cause is "caught" or "shot" ? "caught" : "fall"), Girl.Pos);
        Hud.FadeOut(1.4f);
        Solver?.Done(false, "died: " + cause);
    }

    void Respawn() { DeadT = -1; if (Solver != null) return; Restart = true; }

    public void Sfx(string name, Vector3 at) => Audio.Play(name, at);

    /// <summary>Tension: how near the nearest hunter is (heartbeat, vignette).</summary>
    public void Tension(float dt)
    {
        float near = float.PositiveInfinity;
        foreach (var n in NpcOrder) if (n.Hostile && n.State is "chase" or "notice" or "search" && n.Lane == Girl.Lane) near = MathF.Min(near, MathF.Abs(n.Pos.X - Girl.Pos.X));
        float want = near < 14 ? Math.Clamp(1 - near / 14, 0.15f, 1) : 0;
        Heart = MoveToward(Heart, want, dt * 0.8f);
        Audio.Heartbeat(Heart); Hud.Vignette(Heart);
    }
}
