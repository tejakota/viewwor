using System.Numerics;

namespace Viewwor;

/// <summary>
/// The ways a fighter gets out of the way of a blow, each the answer to a particular kind of attack, and the counter
/// that naturally follows from where it leaves him (boxing and self-defence coaching):
///
/// | Defence            | Answers                                   | Leaves him                         | Natural counter |
/// |--------------------|-------------------------------------------|------------------------------------|-----------------|
/// | Slip left          | a straight punch from the right hand      | weight on the left side            | lead uppercut   |
/// | Slip right         | a straight punch from the left hand (jab) | weight on the right side           | right hook      |
/// | Duck (bob)         | hooks and swings                          | knees bent, under the arm          | uppercut        |
/// | Pull back          | a straight punch, moving back             | weight on the back foot            | cross           |
/// | Step back          | kicks (they fall short)                   | just out of range                  | front kick      |
/// | Side-step (pivot)  | front kicks, charges, an overhand stick   | off the line, at the attacker's side | hook          |
///
/// A slip moves the head just off the line of a straight punch and the counter follows at once; a duck bends the knees
/// (not the waist) and drops the head under a swing; a pull back shifts the weight to the back foot so the punch
/// falls short, and a cross is the easiest counter after it; stepping back lets a kick whiff and leaves the kicker's
/// side open; stepping off the line makes a front kick miss.
/// </summary>
public enum DodgeKind { SlipLeft, SlipRight, Duck, PullBack, StepBack, SideStepLeft, SideStepRight }

public static class Defence
{
    public static float Duration(DodgeKind k) => k switch
    {
        DodgeKind.SlipLeft or DodgeKind.SlipRight => 0.36f,
        DodgeKind.Duck => 0.46f,
        DodgeKind.PullBack => 0.40f,
        DodgeKind.StepBack => 0.44f,
        _ => 0.44f
    };

    /// <summary>Where the feet take him (his own frame: x = to his right, y = forward) and how far (m).</summary>
    public static (Vector2 dir, float dist) Footwork(DodgeKind k) => k switch
    {
        DodgeKind.SlipLeft => (new Vector2(-1, 0.1f), 0.22f),
        DodgeKind.SlipRight => (new Vector2(1, 0.1f), 0.22f),
        DodgeKind.Duck => (new Vector2(0, 0), 0f),
        DodgeKind.PullBack => (new Vector2(0, -1), 0.28f),
        DodgeKind.StepBack => (new Vector2(0, -1), 0.85f),
        DodgeKind.SideStepLeft => (Vector2.Normalize(new Vector2(-1, 0.35f)), 0.8f),
        _ => (Vector2.Normalize(new Vector2(1, 0.35f)), 0.8f),
    };

    /// <summary>The counter off a defence, punched or kicked (whichever he pressed). Punches: the slip loads the
    /// uppercut or the hook, the duck the uppercut, a pull back or step back the straight right as he comes back in.
    /// Kicks: off a slip, a duck or a side-step he is beside the man with the ribs open - the roundhouse to the body;
    /// off a pull back or a step back (and a parry) there is room - the push kick drives him off.
    /// (It used to be punches only, whatever was pressed, except a push kick after a step back even for a punch.)</summary>
    public static AttackDef Counter(DodgeKind k, bool kick = false) => kick
        ? k switch
        {
            DodgeKind.PullBack or DodgeKind.StepBack => AttackDef.FrontKick,
            _ => AttackDef.SpinKick
        }
        : k switch
        {
            DodgeKind.SlipLeft => AttackDef.Uppercut,
            DodgeKind.SlipRight => AttackDef.Hook,
            DodgeKind.Duck => AttackDef.Uppercut,
            DodgeKind.PullBack or DodgeKind.StepBack => AttackDef.Cross,
            _ => AttackDef.Hook
        };

    public static string Name(DodgeKind k) => k switch
    {
        DodgeKind.SlipLeft => "SLIP", DodgeKind.SlipRight => "SLIP", DodgeKind.Duck => "DUCK",
        DodgeKind.PullBack => "PULL BACK", DodgeKind.StepBack => "STEP BACK", _ => "SIDE-STEP"
    };

    /// <summary>Picks the defence for the attack coming at him. side / back come from the stick (x = right, y =
    /// forward); with no stick input the defence goes to the safe side of the blow.</summary>
    public static DodgeKind Choose(AttackDef incoming, Vector2 stick)
    {
        bool back = stick.Y < -0.5f && MathF.Abs(stick.X) < 0.6f;
        int side = stick.X > 0.35f ? 1 : stick.X < -0.35f ? -1 : 0;
        if (incoming == null)
            return back ? DodgeKind.PullBack : side > 0 ? DodgeKind.SlipRight : side < 0 ? DodgeKind.SlipLeft : DodgeKind.PullBack;
        switch (incoming.Kind)
        {
            // straight punches (and the elbow): slip to the outside of the punching hand, or pull back
            case AtkKind.Jab: case AtkKind.EQuick:
                return back ? DodgeKind.PullBack : side < 0 ? DodgeKind.SlipLeft : DodgeKind.SlipRight;      // outside a left jab: to his right
            case AtkKind.Cross: case AtkKind.EPunch: case AtkKind.MasterBody: case AtkKind.Uppercut:
                return back ? DodgeKind.PullBack : side > 0 ? DodgeKind.SlipRight : DodgeKind.SlipLeft;      // outside a right cross: to his left
            // swings: under them
            case AtkKind.Hook: case AtkKind.EHeavy: case AtkKind.VHaymaker: case AtkKind.MasterHook: case AtkKind.WeaponSwing:
                return back ? DodgeKind.PullBack : DodgeKind.Duck;
            // kicks: out of range, or off the line
            case AtkKind.EKick: case AtkKind.FrontKick: case AtkKind.SpinKick: case AtkKind.SideKick: case AtkKind.JumpKick:
                return side > 0 ? DodgeKind.SideStepRight : side < 0 ? DodgeKind.SideStepLeft : DodgeKind.StepBack;
            // anything that commits the whole body along a line: get off the line
            default:
                return side < 0 ? DodgeKind.SideStepLeft : DodgeKind.SideStepRight;
        }
    }
}
