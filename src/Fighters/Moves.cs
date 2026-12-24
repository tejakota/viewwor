namespace Viewwor;

public enum AtkKind
{
    Jab, Cross, Hook, Uppercut, FrontKick, SpinKick, Stomp, WeaponSwing, WeaponSmash, Throw,
    EPunch, EHeavy, EKick, EStick, EQuick, VRush, VHaymaker, Shove, MasterBody, MasterHook, MasterSmash, MasterGrab, VFlip, SideKick, JumpKick
}

public enum Zone { Head, Body, Legs }

/// <summary>Frame data for one attack. Grounded model: damage, balance damage (Power) and push, no launches.</summary>
public class AttackDef
{
    public AtkKind Kind;
    public string Name = "";
    public float Startup, Active, Recovery;
    public float Damage, Range = 1.35f, Arc = 70, Push = 1.5f, Power = 10, Stamina = 6, Lunge = 2f, Hitstop = 0.035f;
    public Zone Zone = Zone.Head;
    public int Side; // -1 left limb, +1 right limb, 0 centre (drives camera sway)
    public bool OnlyDowned, Unblockable, UsesWeapon, Grab;
    /// <summary>Distance the AI starts this attack from, when the move itself travels (0 = use Range).</summary>
    public float Approach;
    public string Sfx = "punch";
    public float Total => Startup + Active + Recovery;

    public AttackDef Clone() => (AttackDef)MemberwiseClone();

    // ---------------- Arjun ----------------
    public static readonly AttackDef Jab = new() { Kind = AtkKind.Jab, Name = "Jab", Startup = 0.08f, Active = 0.08f, Recovery = 0.17f, Damage = 6, Power = 10, Push = 1.1f, Stamina = 3, Lunge = 2.6f, Side = -1 };
    public static readonly AttackDef Cross = new() { Kind = AtkKind.Cross, Name = "Cross", Startup = 0.1f, Active = 0.08f, Recovery = 0.2f, Damage = 9, Power = 17, Push = 1.7f, Stamina = 5, Lunge = 2.6f, Side = 1 };
    public static readonly AttackDef Hook = new() { Kind = AtkKind.Hook, Name = "Hook", Startup = 0.12f, Active = 0.09f, Recovery = 0.24f, Damage = 11, Arc = 105, Power = 24, Push = 1.9f, Stamina = 7, Lunge = 2.2f, Side = 1, Hitstop = 0.05f, Zone = Zone.Body };
    public static readonly AttackDef Uppercut = new() { Kind = AtkKind.Uppercut, Name = "Uppercut", Startup = 0.14f, Active = 0.1f, Recovery = 0.32f, Damage = 14, Power = 42, Push = 2.4f, Stamina = 10, Lunge = 2.2f, Side = -1, Hitstop = 0.07f, Sfx = "heavy" };
    public static readonly AttackDef FrontKick = new() { Kind = AtkKind.FrontKick, Name = "Push kick", Startup = 0.16f, Active = 0.1f, Recovery = 0.3f, Damage = 12, Range = 1.65f, Power = 46, Push = 5.8f, Stamina = 14, Lunge = 1.6f, Zone = Zone.Body, Hitstop = 0.06f, Sfx = "heavy" };
    // (the roundhouse capture brings the foot round at head height - 38 cm above a standing man's chest: aimed at the
    // body it could never land on a man of Arjun's own size)
    public static readonly AttackDef SpinKick = new() { Kind = AtkKind.SpinKick, Name = "Roundhouse", Startup = 0.15f, Active = 0.12f, Recovery = 0.32f, Damage = 15, Range = 1.75f, Arc = 120, Power = 55, Push = 3.6f, Stamina = 18, Lunge = 1.2f, Side = 1, Zone = Zone.Head, Hitstop = 0.07f, Sfx = "heavy" };
    // the kick chain (kick, kick, kick): push kick -> lead-leg side kick -> flying jump kick. Timings come from the clips.
    public static readonly AttackDef SideKick = new() { Kind = AtkKind.SideKick, Name = "Side kick", Startup = 0.2f, Active = 0.08f, Recovery = 0.35f, Damage = 14, Range = 1.75f, Power = 52, Push = 5.2f, Stamina = 16, Lunge = 1.4f, Side = -1, Zone = Zone.Body, Hitstop = 0.07f, Sfx = "heavy" };
    /// <summary>The chain's finisher: a standing flying front kick that carries him ~2 m at the man (root motion from the
    /// capture, its run-in stretched or shortened so the foot arrives on him). The foot arrives 1.45 m up - a crouched
    /// fighter's face and throat, a foot above his chest - so it is aimed at the head.</summary>
    public static readonly AttackDef JumpKick = new() { Kind = AtkKind.JumpKick, Name = "Jump kick", Startup = 0.45f, Active = 0.08f, Recovery = 0.45f, Damage = 19, Range = 1.6f, Approach = 2.6f, Arc = 90, Power = 72, Push = 6.5f, Stamina = 24, Lunge = 0, Side = 1, Zone = Zone.Head, Hitstop = 0.1f, Sfx = "heavy" };
    public static readonly AttackDef Stomp = new() { Kind = AtkKind.Stomp, Name = "Stomp", Startup = 0.13f, Active = 0.1f, Recovery = 0.26f, Damage = 9, Range = 1.6f, Arc = 90, Power = 0, Push = 0, Stamina = 8, OnlyDowned = true, Lunge = 1.8f, Zone = Zone.Body, Hitstop = 0.05f, Sfx = "thud" };
    public static readonly AttackDef WeaponSwing = new() { Kind = AtkKind.WeaponSwing, Name = "Swing", Startup = 0.24f, Active = 0.1f, Recovery = 0.28f, Range = 1.9f, Arc = 130, Power = 30, Push = 2.4f, Stamina = 10, Lunge = 1.8f, UsesWeapon = true, Side = 1, Hitstop = 0.06f };
    public static readonly AttackDef WeaponSmash = new() { Kind = AtkKind.WeaponSmash, Name = "Overhead", Startup = 0.34f, Active = 0.1f, Recovery = 0.32f, Range = 1.9f, Arc = 80, Power = 62, Push = 3f, Stamina = 16, Lunge = 1.8f, UsesWeapon = true, Hitstop = 0.08f, Sfx = "heavy" };
    public static readonly AttackDef Throw = new() { Kind = AtkKind.Throw, Name = "Throw", Startup = 0.15f, Active = 0.05f, Recovery = 0.22f, Range = 0, Lunge = 0, Stamina = 6, Side = 1, Sfx = "throw" };

    // ---------------- gang ----------------
    public static readonly AttackDef EPunch = new() { Kind = AtkKind.EPunch, Startup = 0.36f, Active = 0.08f, Recovery = 0.42f, Damage = 8, Range = 1.3f, Power = 20, Push = 1.8f, Lunge = 2.4f, Side = 1 };
    public static readonly AttackDef EQuick = new() { Kind = AtkKind.EQuick, Startup = 0.22f, Active = 0.07f, Recovery = 0.26f, Damage = 5, Range = 1.25f, Power = 10, Push = 1.1f, Lunge = 3.2f, Side = -1 };
    public static readonly AttackDef EKick = new() { Kind = AtkKind.EKick, Startup = 0.42f, Active = 0.1f, Recovery = 0.45f, Damage = 10, Range = 1.55f, Power = 38, Push = 4.5f, Lunge = 1.8f, Zone = Zone.Body, Sfx = "heavy" };
    public static readonly AttackDef EHeavy = new() { Kind = AtkKind.EHeavy, Startup = 0.62f, Active = 0.1f, Recovery = 0.6f, Damage = 15, Range = 1.5f, Power = 60, Push = 4f, Lunge = 2.4f, Side = 1, Hitstop = 0.08f, Sfx = "heavy", Zone = Zone.Body };
    public static readonly AttackDef EStick = new() { Kind = AtkKind.EStick, Startup = 0.46f, Active = 0.1f, Recovery = 0.40f, Damage = 12, Range = 1.95f, Arc = 120, Power = 32, Push = 2.4f, Lunge = 1.8f, UsesWeapon = true, Side = 1, Sfx = "clang" };
    public static readonly AttackDef VRush = new() { Kind = AtkKind.VRush, Startup = 0.5f, Active = 0.7f, Recovery = 0.5f, Damage = 13, Range = 1.25f, Power = 75, Push = 5.5f, Lunge = 8.5f, Zone = Zone.Body, Hitstop = 0.08f, Sfx = "heavy" };
    public static readonly AttackDef VHaymaker = new() { Kind = AtkKind.VHaymaker, Startup = 0.5f, Active = 0.1f, Recovery = 0.5f, Damage = 17, Range = 1.5f, Arc = 100, Power = 62, Push = 4f, Lunge = 2.6f, Side = 1, Hitstop = 0.08f, Sfx = "heavy", Zone = Zone.Body };
    /// <summary>Vicky's flying flip kick: a long telegraph, travels ~1.6 m through the air (root motion from the capture).</summary>
    public static readonly AttackDef VFlip = new() { Kind = AtkKind.VFlip, Name = "Flip kick", Startup = 0.95f, Active = 0.09f, Recovery = 0.95f, Damage = 16, Range = 1.55f, Approach = 3.0f, Arc = 100, Power = 70, Push = 5f, Lunge = 0, Side = 1, Hitstop = 0.09f, Sfx = "heavy" };
    public static readonly AttackDef Shove = new() { Kind = AtkKind.Shove, Startup = 0.18f, Active = 0.1f, Recovery = 0.35f, Damage = 2, Range = 1.6f, Arc = 100, Power = 35, Push = 6f, Lunge = 1f, Unblockable = true, Zone = Zone.Body };

    // ---------------- the Master ----------------
    public static readonly AttackDef MasterBody = new() { Kind = AtkKind.MasterBody, Startup = 0.42f, Active = 0.1f, Recovery = 0.45f, Damage = 20, Range = 1.65f, Power = 60, Push = 3.2f, Lunge = 2.5f, Zone = Zone.Body, Side = 1, Hitstop = 0.1f, Sfx = "heavy" };
    public static readonly AttackDef MasterHook = new() { Kind = AtkKind.MasterHook, Startup = 0.38f, Active = 0.1f, Recovery = 0.42f, Damage = 18, Range = 1.65f, Arc = 110, Power = 55, Push = 3.5f, Lunge = 2.5f, Side = 1, Hitstop = 0.1f, Sfx = "heavy", Zone = Zone.Body };
    public static readonly AttackDef MasterSmash = new() { Kind = AtkKind.MasterSmash, Startup = 0.7f, Active = 0.12f, Recovery = 0.6f, Damage = 30, Range = 1.7f, Arc = 90, Power = 120, Push = 3f, Lunge = 2f, Unblockable = true, Hitstop = 0.14f, Sfx = "heavy" };
    public static readonly AttackDef MasterGrab = new() { Kind = AtkKind.MasterGrab, Startup = 0.3f, Active = 0.15f, Recovery = 0.9f, Damage = 22, Range = 1.35f, Arc = 70, Power = 200, Push = 7.5f, Lunge = 3f, Unblockable = true, Grab = true, Hitstop = 0.12f, Sfx = "heavy" };
}
