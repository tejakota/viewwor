using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>The opening story, told over posed 3D scenes.</summary>
public static class Story
{
    public class Slide
    {
        public string Text = "", Speaker = "";
        public int Arena;               // 0 warehouse, 1 school, 2 market...
        public Vector3 CamPos, CamTarget; public float Fov = 45, Drift = 0.3f;
        public Func<List<Actor>> Cast;
        public Action<Env> Mood;
    }

    static Vector3 V(float x, float y, float z) => new(x, y, z);
    static readonly Look hero = Looks.Hero(), kabir = Looks.Kabir(), vicky = Looks.Vicky(), master = Looks.Master();
    static readonly Look t1 = Looks.Gang(EKind.Thug, 41), t2 = Looks.Gang(EKind.Runner, 42), t3 = Looks.Gang(EKind.Brawler, 43);

    public static readonly List<Slide> Slides = new()
    {
        new Slide
        {
            Arena = 1, Text = "Arjun. A school student. Keeps his head down, does his work, goes home on time.",
            CamPos = V(-2.6f, 1.55f, 3.2f), CamTarget = V(-3.6f, 1.2f, 5.6f), Fov = 40,
            Cast = () => new List<Actor> { new Actor(V(-3.8f, 0, 5.8f), 2.4f, hero, t => Anim.Locomote(Anim.Relaxed(t), t * 4f, 0.45f, false)) },
        },
        new Slide
        {
            Arena = 1, Text = "After the last bell, Vicky's gang cornered his friend Kabir behind Block C. Again.",
            CamPos = V(3.2f, 1.7f, 3.0f), CamTarget = V(0.6f, 1.0f, 6.6f), Fov = 46,
            Cast = () => new List<Actor>
            {
                new Actor(V(0.2f, 0, 7.3f), MathF.PI, kabir, Anim.Scared),
                new Actor(V(0.6f, 0, 5.9f), 0, vicky, Anim.Point).Facing(V(0.2f, 0, 7.3f)),
                new Actor(V(-0.9f, 0, 6.2f), 0, t1, Anim.Taunt).Facing(V(0.2f, 0, 7.3f)),
                new Actor(V(1.8f, 0, 6.5f), 0, t2, Anim.ArmsCrossed).Facing(V(0.2f, 0, 7.3f)),
            },
        },
        new Slide
        {
            Arena = 1, Text = "Arjun stepped in. One shove - and Vicky hit the dirt in front of everyone.",
            CamPos = V(-2.4f, 1.3f, 3.6f), CamTarget = V(0.4f, 0.8f, 5.6f), Fov = 46,
            Cast = () => new List<Actor>
            {
                new Actor(V(0.9f, 0, 5.0f), -2.4f, vicky, t => Anim.Down(t, false)),
                new Actor(V(-0.2f, 0, 6.3f), 0, hero, Anim.Guard).Facing(V(0.9f, 0, 5.0f)),
                new Actor(V(-0.6f, 0, 7.4f), 0, kabir, Anim.Relaxed).Facing(V(0.9f, 0, 5.0f)),
                new Actor(V(-1.6f, 0, 4.8f), 0, t1, Anim.Relaxed).Facing(V(0.9f, 0, 5.0f)),
                new Actor(V(2.3f, 0, 6.4f), 0, t2, Anim.Relaxed).Facing(V(0.9f, 0, 5.0f)),
            },
        },
        new Slide
        {
            Arena = 1, Speaker = "VICKY", Text = "\"You've got guts, school boy. Tonight. You and me... and my boys.\"",
            CamPos = V(0.25f, 1.65f, 3.7f), CamTarget = V(0.1f, 1.55f, 5.5f), Fov = 34,
            Cast = () => new List<Actor>
            {
                new Actor(V(0.1f, 0, 5.4f), MathF.PI, vicky, Anim.Point),
                new Actor(V(-1.0f, 0, 6.4f), MathF.PI, t1, Anim.ArmsCrossed),
                new Actor(V(1.2f, 0, 6.5f), MathF.PI, t3, Anim.MasterIdle, 1.08f),
            },
            Mood = e => { e.SunPower = 0.8f; },
        },
        new Slide
        {
            Arena = 0, Text = "Everyone in this town knows who Vicky answers to. THE MASTER.",
            CamPos = V(-8.5f, 1.2f, 2.4f), CamTarget = V(-13.2f, 2.2f, 0f), Fov = 48,
            Cast = () => new List<Actor> { new Actor(V(-13.2f, 0, 0), MathF.PI / 2, master, Anim.MasterIdle, 1.3f) },
            Mood = e => { e.Lights.Add(new PLight(V(-14.2f, 2.5f, 0), 8, U.C(255, 40, 30), 2.4f)); e.AmbSky = U.C(60, 45, 50); e.SunPower = 0.15f; },
        },
        new Slide
        {
            Arena = 2, Text = "Beat the whole gang before the clock runs out. If the Master arrives first... Arjun doesn't walk home.",
            CamPos = V(1.2f, 0.7f, -4.6f), CamTarget = V(0f, 1.4f, -1.6f), Fov = 50,
            Cast = () => new List<Actor> { new Actor(V(0, 0, -1.6f), MathF.PI, hero, Anim.Guard) },
        },
    };
}
