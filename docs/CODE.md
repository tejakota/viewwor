# A game's own code

`game.json` says who is in a game, where it happens and which of the engine's rules it is played by. When a game
needs rules the engine does not have, it brings code: C# compiled against the engine and loaded when the game
starts.

    ./run new games/mygame --code       # game.json + code/Mygame.csproj + code/Game.cs
    ./run game games/mygame             # builds the code, then plays
    ./run check games/mygame            # builds the code, says whether it loads

`games/holdout` is a whole game written this way (`games/holdout/code/Game.cs`, about 80 lines): five waves sent in by
code, a score kept and drawn, and a kind of enemy with a mind of its own.

## The script

Any public class deriving from `GameScript` is made once when the game is loaded, and its methods are called as
the game goes on. Override the ones you need:

```csharp
using System.Numerics;
using Viewwor;

public class MyGame : GameScript
{
    public override void Load() { }                          // once, after game.json, before the window opens
    public override void FightStart(Game g) { }              // an arena's fight has been set up
    public override void Tick(Game g, float dt) { }          // every step of a fight still being fought
    public override void Hit(Game g, Fighter attacker, Fighter target, AttackDef move, HitResult result) { }
    public override void KO(Game g, Enemy e) { }             // an enemy knocked out
    public override void Pickup(Game g, Pickup p) { }        // the hero picked something up
    public override void Goal(Game g) { }                    // the hero is standing in the (open) goal
    public override void Trigger(Game g, Trigger t) { }      // the hero walked into a trigger (t.Id)
    public override void Caught(Game g, Enemy guard) { }     // a guard is sure he has seen the hero
    public override void FightEnd(Game g, bool won) { }      // the results screen is up
    public override void DrawWorld(Game g, float time) { }   // inside the 3D scene
    public override void DrawHud(Game g, float time) { }     // over the HUD, in pixels
}
```

`dt` is game time: it is already slowed in slow motion and is not called at all during the freeze on a heavy blow.
An exception thrown from a script is caught, printed with its stack and counted (`Scripts.Errors`); the game goes
on.

## What a script can use

Everything public in the engine. The parts made for it:

**`Game`** - the fight (`g`, or `Game.I` anywhere)

| | |
|---|---|
| `Hero` | the `Player`: `Pos`, `HP`, `MaxHP`, `Stamina`, `State`, `Fwd`, `Combo`, `KOs`, `Held` |
| `Enemies` | every `Enemy` in the arena (the knocked-out stay in the list: check `e.Alive`) |
| `Arena` | the place: `MinX..MaxZ`, `Props`, `Pickups`, `Goal`, `Guards`, `Hides`, `Triggers` |
| `FightTime`, `TimeLeft` | seconds fought; seconds on the clock |
| `GangRemaining`, `GangActive`, `GangDown`, `GangTotal` | still to beat (in and waiting); in the arena now; beaten; all |
| `Collected`, `PickupsTotal`, `GoalOpen`, `Suspicion`, `HeroHidden` | the state of a game of finding and hiding |
| `SpawnEnemy(kind)` / `SpawnEnemy(kind, at)` | one more enemy, through an entrance or standing at a spot |
| `QueueEnemies(kinds...)` | add men to those waiting to come in |
| `Win(title, sub)`, `Lose(reason)` | end the fight. A `reason` of your own is shown as the defeat screen's text |
| `Fighting` | false once the fight is won or lost |
| `Banner(title, sub, colour, seconds)` | the big text across the screen |
| `Difficulty` | `Diff.Easy`, `Normal`, `Hard` |

**`Rules`** - what `game.json`'s `"rules"` sets, as fields: `Rules.Win = WinBy.Script`, `Rules.Clock`,
`Rules.OnTimeUp`, `Rules.Boss`, `Rules.HeroAttacks`, `Rules.Endless` ... and `Rules.Texts["victory.title"] = "..."`.
Set them in `Load()` for the whole game. (Set in `FightStart` they hold for that fight; the game's own are put back
when the next fight starts.)

**`EnemyDef`** - kinds of enemy

```csharp
var ninja = EnemyDef.Register("Ninja", basedOn: "Runner");     // a copy of Runner to change
ninja.HP = 90; ninja.Speed = 5;
ninja.Attacks = new[] { (AttackDef.EQuick, 3), (AttackDef.EKick, 1) };
ninja.Dress = look => { look.Shirt = new Color(20, 20, 24, 255); look.Bandana = true; };
ninja.Brain = (e, dt) => { ...; return true; };                // below
```

A kind registered in `Load()` can be named in `game.json` rosters only if it is also declared there (`check` reads
the file before it runs code); a kind used only from code (`g.SpawnEnemy("Ninja")`, `g.QueueEnemies(...)`) needs
nothing in the file.

**A mind of his own: `EnemyDef.Brain`.** Called every step that one of the kind is in the arena and free to act
(not while he is being hit, falling, getting up or mid-blow). Return `true` when you have decided what he does:

```csharp
static bool Coward(Enemy e, float dt)
{
    var hero = Game.I.Hero;
    var away = e.Pos - hero.Pos; away.Y = 0;
    if (away.Length() > 5) return false;                       // far enough: the engine's fighting AI takes over
    e.MoveVel = Vector3.Normalize(away) * e.Def.Speed;         // where he goes (metres a second)
    e.Facing = MathF.Atan2(away.X, away.Z);                    // the way he faces (radians; 0 = +z)
    e.State = FState.Move;
    return true;
}
```

To strike: `e.LockTarget = hero; e.StartAttack(AttackDef.EPunch);`. Returning `false` lets the engine's AI think
for that step, so a brain can be a few lines that step in only when it matters.

**`AttackDef`** - the blows: `AttackDef.Jab.Damage = 8;` changes one for the whole game.

**`Arenas` / `Arena`** - `Arenas.All` is the list of arenas, each a function that builds one. A script can add one
built in code: `Arenas.All = Arenas.All.Append(MyArena).ToArray();` with the helpers the built-in ones use
(`arena.Solid`, `Breakable`, `Barrel`, `Wall`; `arena.Pickups.Add(new Pickup { Pos = ... })`;
`arena.Guards.Add(new GuardPost { Route = ... })`). `src/World/Arenas.cs` has five to copy from.

**Drawing** - in `DrawWorld`: `Gfx.Box`, `Gfx.Ball`, `Gfx.Cylinder`, `Gfx.Rod`, `Gfx.Ring` (lit with the
arena's light). In `DrawHud`: raylib's 2D calls (`Raylib.DrawText`, `DrawRectangle` ...; `using Raylib_cs;`).
**Effects and sound** - `Fx.Text(pos, "words", colour)`, `Fx.Say(fighter, "words")`, `Fx.Spark`, `Fx.Slow(scale,
seconds)`, `Fx.Shake`; `Sfx.Play("bell")`.

## How it is built and loaded

- `code/*.csproj` references the engine's `Viewwor.dll` and `Raylib-cs.dll` and nothing else; `./run game`,
  `./run check` and `Viewwor build <folder>` build it into `code/bin/<name>.dll`.
- When the game is loaded, every `.dll` in `code/bin` (or the one file `"code": "..."` in `game.json` names) is
  loaded and every `GameScript` in it is made. `Viewwor --game <folder> --no-code` plays without it.
- Code built against one version of the engine has to be built again for another; the engine says so if it is not.
- To ship: publish the engine (`./run publish <rid>`), copy the game's folder in as `game` **with** its
  `code/bin` (the `code/*.cs` and `code/obj` are not needed).

A game's code runs with the same rights as the engine itself: it is a program. Run games whose code you trust.

**Not tested:** a game with code on Android. The engine is tested there only as far as CI building the package
(`docs/DEVICES.md`); loading a game's `.dll` from the unpacked assets has not been tried.
