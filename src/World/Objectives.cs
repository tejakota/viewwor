using System.Numerics;
using Raylib_cs;

namespace Viewwor;

/// <summary>Something lying in an arena to be picked up by walking over it: a coin, a clue, a parcel.</summary>
public class Pickup
{
    public Vector3 Pos;
    public float Radius = 0.7f;
    public Color Color = U.C(255, 205, 70);
    /// <summary>Shown over it when it is taken (null: the count, "3 / 8").</summary>
    public string Label;
    /// <summary>A clue: a title and a line of text shown as a banner when it is found.</summary>
    public string Title, Text;
    /// <summary>Health given back to the hero.</summary>
    public float Heal;
    public string Id = "";
    public bool Taken;
}

/// <summary>The place a "reach" game is won by walking into (and the marker that shows the way to it).</summary>
public class GoalZone
{
    public Vector3 Pos;
    public float Radius = 1.4f;
    public Color Color = U.C(110, 230, 150);
    public string Label = "WAY OUT";
}

/// <summary>A place the hero cannot be seen in by guards, as long as he is not running.</summary>
public class HideSpot
{
    public Vector3 Pos; public float HX = 1.2f, HZ = 1.2f;
    public bool Contains(Vector3 p) => MathF.Abs(p.X - Pos.X) < HX && MathF.Abs(p.Z - Pos.Z) < HZ;
}

/// <summary>
/// A guard: a man who walks a route and watches. He sees the hero inside his cone of sight when nothing solid is
/// between them and the hero is not in a hiding place; what he sees fills his suspicion over <see cref="Notice"/>
/// seconds, and when it is full the hero is caught (Rules.Caught: the game is lost, or the guards fight).
/// </summary>
public class GuardPost
{
    public EnemyDef Kind = EnemyDef.All[EKind.Thug];
    /// <summary>The spots he walks between, in order, then back to the first (one spot: he stands there).</summary>
    public Vector3[] Route = Array.Empty<Vector3>();
    /// <summary>Walking speed (m/s), seconds he waits at each spot, how far he sees (m), half the width of his cone
    /// of sight (degrees), seconds of seeing the hero before he is sure, and the way he faces when standing (degrees).</summary>
    public float Speed = 1.3f, Pause = 1.5f, Sight = 7f, Cone = 38f, Notice = 1.2f, Facing = float.NaN;
}

/// <summary>A spot that does something when the hero walks into it.</summary>
public class Trigger
{
    public string Id = "";
    public Vector3 Pos; public float Radius = 1.5f;
    public bool Once = true, Fired;
    /// <summary>Only fires once everything has been picked up.</summary>
    public bool NeedsAll;
    public Action<Game> Do;
}

/// <summary>What happens when a guard is sure he has seen the hero.</summary>
public enum Caught { Lose, Fight }
