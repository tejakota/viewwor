namespace Viewwor;

/// <summary>
/// The physical limits every body in the game is held to (SI units). One switch: LB_PHYS=0 (or --arcade) runs the
/// engine as it was before these limits, for comparison.
///
///  - A man moves himself only by pushing on the floor: his horizontal acceleration cannot exceed the grip of his
///    shoes, a = mu g (mu ~ 0.9, rubber on dry concrete).
///  - A fist or a foot cannot move faster than a human limb does. Published peak speeds: punches 6-10 m/s, kicks
///    7-18 m/s (the game's own sources: Adamec 2021, Corcoran 2024). A blow that has a measured contact speed peaks at
///    contact / 0.78 (the fist meets the face at ~78 % of its peak speed).
///  - A blow is a collision: it is counted when the striking surface reaches the skin, its momentum is m_eff times the
///    speed the limb is drawn with, relative to the body it lands on; the attacker gets the same momentum back
///    (Newton's third law).
///  - Two bodies meeting exchange momentum (an inelastic collision): nobody is moved aside without a force.
///  - Bodies are solid lying down as well: a standing man's legs do not pass through a man on the floor.
///  - Contact solvers move a body out of another at a limited speed, never in one jump.
/// </summary>
public static class Phys
{
    public static bool On = Environment.GetEnvironmentVariable("LB_PHYS") != "0";
    public const float G = 9.81f;
    public const float Grip = 0.9f * G;
    /// <summary>A blow is counted only with the limb on the skin, or arriving there within the step (LB_STRICTCONTACT=0:
    /// as before - at the end of its window it also counted from up to 12 cm away, moving or not).</summary>
    public static readonly bool StrictContact = Environment.GetEnvironmentVariable("LB_STRICTCONTACT") != "0";
    /// <summary>Arms pressing on another body push the two men apart as trunks and legs do (LB_ARMSHOVE=1: as before).
    /// Off, an arm gives way itself and the bodies stay where they stand.</summary>
    public static readonly bool ArmsShove = Environment.GetEnvironmentVariable("LB_ARMSHOVE") == "1";
    /// <summary>In a blow's active window the striking fist or foot goes to the skin it was aimed at and stays there
    /// (LB_HOLDONSKIN=0: as before - it keeps the animation's sweep, shifted).</summary>
    public static readonly bool HoldOnSkin = Environment.GetEnvironmentVariable("LB_HOLDONSKIN") != "0";
    /// <summary>The pose of a step is solved after everything that moves the body in that step (LB_POSELAST=0: as
    /// before - solved first, then carried along by the pushes that followed).</summary>
    public static readonly bool PoseLast = Environment.GetEnvironmentVariable("LB_POSELAST") != "0";
    /// <summary>A blow thrown at a run, or a hit taken at one, keeps the legs of the run (LB_RUNBLOWS=0: as before -
    /// the blow's own standing legs, dragged along).</summary>
    public static readonly bool RunningBlows = Environment.GetEnvironmentVariable("LB_RUNBLOWS") != "0";
    /// <summary>Hands are led from where they were to where the movement wants them, at a limb's speed and round what
    /// is in the way (LimbGuard.cs). LB_LIMBGUARD=0: as before - a search over joint angles each step, without memory.</summary>
    public static readonly bool LimbGuard = Environment.GetEnvironmentVariable("LB_LIMBGUARD") != "0";
    /// <summary>The picture is the step's pose exactly: limbs are not solved again, and legs not smoothed, while
    /// drawing. LB_DRAWSOLVED=0: as before (a second limb search and a leg filter in the drawing pass).</summary>
    public static readonly bool DrawSolved = Environment.GetEnvironmentVariable("LB_DRAWSOLVED") != "0";
    /// <summary>A blow's clock waits for its limb when the limb, as drawn, is at a limb's speed (the body's own
    /// movement and the aim count too). LB_PACELOOP=0: only the movement's own speed is paced.</summary>
    public static readonly bool PaceLoop = Environment.GetEnvironmentVariable("LB_PACELOOP") != "0";
    /// <summary>A blow lands with whichever part of the forearm and fist, or shin and foot, meets him first.
    /// LB_LIMBLANDS=0: only the fist's middle or the ball of the foot counts.</summary>
    public static readonly bool LimbLands = Environment.GetEnvironmentVariable("LB_LIMBLANDS") != "0";
    /// <summary>The player's body, run into a standing man, is stopped by him after the collision instead of shoving
    /// him along at a run (LB_STEADYPUSH=0: as before - he kept his speed and bulldozed the other).</summary>
    public static readonly bool SteadyPush = Environment.GetEnvironmentVariable("LB_STEADYPUSH") != "0";
    /// <summary>Peak speeds (m/s, scale 1) of a hand or a foot that is not delivering a measured blow.</summary>
    public const float HandMax = 10f, FootMax = 15f;
    public const float ContactOfPeak = 0.78f;
    /// <summary>How fast a limb is bent onto the point it is aimed at, on top of its own motion (m/s).</summary>
    public const float ReachRate = 6f;
    /// <summary>How fast overlapping bodies are moved apart (m/s).</summary>
    public static readonly float PushRate = float.TryParse(Environment.GetEnvironmentVariable("LB_PUSH"), out var pr0) ? pr0 : 3.5f;
    /// <summary>How fast an arm or leg gives way to a body it has met, and comes back (degrees / s at each joint).</summary>
    /// <summary>How fast a limb gives way when it is in another body (degrees / s): in effect at once.</summary>
    public static readonly float LimbGiveFast = float.TryParse(Environment.GetEnvironmentVariable("LB_GIVEFAST"), out var gf0) ? gf0 : 3600f;
    public static readonly float LegGiveRate = float.TryParse(Environment.GetEnvironmentVariable("LB_GIVELEG"), out var gl0) ? gl0 : 600f;
    public static readonly bool HoldKickLeg = Environment.GetEnvironmentVariable("LB_HOLDKICK") != "0";
    public static readonly float LimbGiveRate = float.TryParse(Environment.GetEnvironmentVariable("LB_GIVE"), out var gr0) ? gr0 : 240f;
    /// <summary>The longest a blow waits, cocked, while its thrower steps into range (s).</summary>
    public const float StepInMax = 0.55f;
    /// <summary>The fastest a body turns on its feet (rad/s): two full turns a second - a spinning kick's pivot. Whatever
    /// asks for a new facing (a lock on a new target, a dodge that squares up to a threat), the body turns to it at no
    /// more than this; it used to be there in one step, with its planted feet a quarter of a metre from where they
    /// stood. LB_TURNLIMIT=0: off.</summary>
    public const float TurnMax = 4 * MathF.PI;
    public static readonly bool TurnLimit = Environment.GetEnvironmentVariable("LB_TURNLIMIT") != "0";
    /// <summary>No foot travels over the floor while it is on it: a foot the movement carries along the floor is held
    /// where it stood if its leg can hold it, lifted clear if not; a planted foot its leg can no longer hold comes off
    /// the floor and steps at once instead of being dragged. LB_NOSLIP=0: off.</summary>
    public static readonly bool NoSlip = Environment.GetEnvironmentVariable("LB_NOSLIP") != "0";
    /// <summary>The length (of a straight leg) a swinging leg stops at: about 18 degrees of knee. LB_SOFTKNEE=0: off.</summary>
    public static readonly float SoftKnee = float.TryParse(Environment.GetEnvironmentVariable("LB_SOFTKNEE"), out var sk) ? sk : 0.988f;
    /// <summary>...and the length a standing leg is held to before its heel comes up (LB_STANDREACH).</summary>
    public static readonly float StandReach = float.TryParse(Environment.GetEnvironmentVariable("LB_STANDREACH"), out var sr) ? sr : 0.982f;
    /// <summary>A standing foot does not start a step while the other foot is in the air (LB_ONEFOOT=0: off).</summary>
    public static readonly bool OneFootDown = Environment.GetEnvironmentVariable("LB_ONEFOOT") != "0";
    /// <summary>A man lying across the way is stepped over (StepOver.cs). LB_STEPOVER=0: gone round, as before.</summary>
    public static readonly bool StepOver = Environment.GetEnvironmentVariable("LB_STEPOVER") != "0";
    /// <summary>A man knocked out falls limp (Ragdoll.cs). LB_RAGDOLL=0: the toppling fall, as before.</summary>
    public static readonly bool Ragdoll = Environment.GetEnvironmentVariable("LB_RAGDOLL") != "0";
    /// <summary>The fight's pace. With blows that take the time a limb needs and land only where they touch, the player
    /// lands about a quarter fewer in the same time, and the gang about a quarter more, than when a blow counted from
    /// a third of a metre away: what each is worth makes up for it (as many knock-outs a minute, as much taken).</summary>
    public const float HeroBlow = 1.60f, GangBlow = 0.95f;
    /// <summary>A foot is not set down on another man's foot (LB_OFFFEET=0: off).</summary>
    public static readonly bool OffFeet = Environment.GetEnvironmentVariable("LB_OFFFEET") != "0";
    /// <summary>A foot in the air has inertia: no more acceleration than a leg produces (LegInertia.cs).
    /// LB_LEGINERTIA=0: off.</summary>
    public static readonly bool LegInertia = Environment.GetEnvironmentVariable("LB_LEGINERTIA") != "0";
}
