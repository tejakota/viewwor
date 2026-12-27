using System.Numerics;

namespace Viewwor;

/// <summary>A body the game has put somewhere itself - a man kept out of sight until he comes in, a scripted leap,
/// a scene restarting. Nothing carried him there, so nothing the physics remembers about where his
/// feet stood and his limbs were drawn is true any more: held to it, his limbs were led back across the gap at the
/// speed a limb can move (a man appearing 70 cm from where he had been hidden trailed his arms and legs behind
/// him for a quarter of a second). The step notices on its own - a body is not where the last step left it - and
/// carries all of it along with him.</summary>
public abstract partial class Fighter
{
    Vector3 stepEnd; bool hasStepEnd;
    /// <summary>Steps on which a body was found moved by the game (test output).</summary>
    public static int PlacedSteps;
    /// <summary>The game placed this body in the step being taken (the audits do not count it as his own motion).</summary>
    public bool WasPlaced;

    /// <summary>End of a step: where the step leaves this body.</summary>
    void RecordStepEnd() { stepEnd = Pos; hasStepEnd = true; }

    /// <summary>Start of a step: was he moved since the last one ended?</summary>
    void NoticePlaced()
    {
        WasPlaced = false;
        if (!Phys.On || !hasStepEnd) return;
        var d = Pos - stepEnd;
        if (d.LengthSquared() < 1e-6f) return;
        Placed(d);
    }

    /// <summary>The game moved this body by d: everything the physics remembers of him in the world - the skeleton,
    /// where his feet stand and were drawn, where his limbs were - goes with him, as if the world had been moved
    /// instead (what he was doing carries on: a leap's legs still come down onto the floor as a landing).</summary>
    public void Placed(Vector3 d)
    {
        PlacedSteps++; WasPlaced = true;
        if (hasBones) ShiftBones(d);
        foreach (var pl in plants) { pl.Anchor += d; pl.Shown += d; pl.S0 += d; pl.PrevFk += d; pl.Land += d; pl.R0 += d; pl.BallW += d; }
        for (int s = 0; s < 2; s++) for (int i = 0; i < 3; i++) drawnSole[s, i] += d;
        for (int i = 0; i < 4; i++) { guardLast[i] += d; guardMid[i] += d; guardWant[i] += d; }
        feetPos += d;
        inT = -9; lastWantT = -9; hasLastWant = false;   // (the swinging leg's inertia and the aim of a blow start again)
        stepEnd = Pos; posedAt = Pos;
    }

    Vector3 posedAt; bool hasPosedAt;
    /// <summary>Before his pose is solved: a man another has hold of (a throw) is carried - he goes where he is taken,
    /// limbs and all. Led there at a limb's speed, his arms and legs trailed behind the throw.</summary>
    void CarryHeld()
    {
        if (Phys.On && State == FState.Grabbed && hasPosedAt)
        {
            var d = Pos - posedAt;
            if (d.LengthSquared() > 1e-8f) Placed(d);
        }
        posedAt = Pos; hasPosedAt = true;
    }
}
