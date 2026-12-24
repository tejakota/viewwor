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
}
