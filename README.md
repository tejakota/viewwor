# viewwor

A game engine in C# (.NET 8 and raylib) that is driven from files and the command line: **a game is a folder - a
JSON file, 3D models and, when it wants rules of its own, C# code** - and everything about it short of playing it
is a command that needs no window. You bring rigged characters and props; the engine brings the motion, the
physics, the opponents, the camera and the screens.

    ./run                             # build, then play the built-in game
    ./run new games/mygame            # a game to start from   (--template brawl | duel | trail | holdout, --code)
    ./run check games/mygame          # what is wrong with it: no window, exit code for CI, --json
    ./run game games/mygame           # play it (builds its code first, if it has any)
    ./run inspect models/hero.glb     # what is in a model, and whether the engine can rig it
    ./run list props                  # the words game.json knows: props, moves, enemies, rules, texts ...
    ./run test                        # the engine's checks (what CI runs)
    ./run help                        # everything else: schema, doctor, labs, films, packages, Android

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download). `./run` is a bash script (Linux, macOS, Git Bash or
WSL on Windows); without bash: `dotnet run -c Release -- --game games/starter`, `dotnet run -c Release -- check games/starter`.

## The kinds of game it makes

Third-person, on foot, in an enclosed place a few tens of metres across. Four games ship in `games/`, one of each
kind; three need no code at all.

| | made from | what it is |
|---|---|---|
| `games/starter` | `game.json` | **a brawl**: one against a gang, a boss who steps in, a clock |
| `games/duel` | `game.json` | **a campaign of chapters**: a walk down a night street following clues to a marker, then a fight with one man - a kind of enemy of the game's own, with his own numbers and blows |
| `games/trail` | `game.json` | **stealth, no blows**: guards walk their rounds and see in a cone; hiding places; evidence to find; a gate to reach unseen |
| `games/holdout` | `game.json` + 90 lines of C# | **rules written in code**: waves sent in by a script, a score kept and drawn, an enemy with a mind of its own |

```jsonc
// games/mygame/game.json - a yard to cross without being seen
{
  "title": "THE MILL YARD",
  "hero":  { "name": "MEERA", "model": "models/meera.glb" },
  "enemies": { "Watchman": { "base": "Thug", "name": "Watchman", "weapons": ["Lathi"] } },
  "rules": { "win": "reach", "heroAttacks": false, "caught": "lose" },
  "arenas": [ {
    "base": "empty", "size": [36, 24],
    "floor": { "surface": "dirt" }, "walls": { "style": "brick" }, "light": { "preset": "night" },
    "props":   [ { "kind": "pallets", "at": [-10, -4] }, { "kind": "cabin", "at": [10, 6], "yaw": 90 } ],
    "hides":   [ { "at": [-8, 2.5], "size": [3, 2.4] } ],
    "pickups": [ { "at": [5, -9.5], "title": "A RECEIPT", "text": "Paid in advance." } ],
    "guards":  [ { "kind": "Watchman", "route": [[-6, 9.5], [-6, -6], [-12, -6]], "sight": 7 } ],
    "goal":    { "at": [16, 9.8], "label": "GATE" }
  } ]
}
```

`game.json` says who is in the game and what they look like (`hero`, `boss`, `enemies` - the built-in kinds
changed, and kinds of your own), what their blows do (`moves`), what wins and loses (`rules`: beat the boss, beat
everyone, survive the clock, collect, reach a place, or leave it to code), where it happens (`arenas`: a built-in
one changed, or built from nothing - floor, walls, light, props, pickups, a goal, guards, hiding places, triggers),
what is told before it (`story`) and the words on the screens (`texts`). **`docs/GAMES.md`** is the reference.

A character is a rigged humanoid `.glb` in a T-pose. Joint names from Mixamo, Unity Humanoid / VRM / VRoid, the
Unreal mannequin and Blender are recognised; the engine ties the file's joints to its own skeleton and moves the
body with its own motion, so any character that loads makes every move the engine has.

## Checked from the command line

    $ ./run check games/mygame
      error   $.enemies.Thug.attacks.EPunsh
              no move called EPunsh - did you mean "EPunch"? (`viewwor list moves` prints them)
      error   $.arenas[0]
              pickups[0] at [0, 0] is inside a solid prop at [0, 0]: nobody can get to it
      error   $.arenas[0]
              "win": "reach" with nowhere to get to: give the arena a "goal"
      warning $.titel
              not something the engine reads here - did you mean "title"?

`check` reads the game with the same code the engine does, then builds every arena and looks at what the engine
would not complain about until someone played it: things placed outside the arena or inside a crate, characters it
cannot rig, rules that cannot be won. `inspect` shows which of a model's joints the engine ties to which of its
bones. `list` prints the engine's own tables; `schema` turns them into a JSON Schema so an editor completes
`game.json` as you type. Every command takes `--json` and exits 0, 1 or 2. **`docs/CLI.md`**.

## Rules in C#

```csharp
public class Holdout : GameScript
{
    public override void Load()
    {
        var jackal = EnemyDef.Register("Jackal", basedOn: "Runner");
        jackal.HP = 40; jackal.Speed = 4.8f;
        jackal.Brain = (e, dt) => ...;                 // his own mind; false hands the step back to the engine's AI
    }
    public override void Tick(Game g, float dt)
    {
        if (g.GangRemaining == 0) { if (wave == 5) g.Win("HELD", $"{score} points"); else NextWave(g); }
    }
    public override void KO(Game g, Enemy e) => score += 100;
    public override void DrawHud(Game g, float time) => Raylib.DrawText($"{score}", 600, 46, 40, Color.Gold);
}
```

`./run new games/mygame --code` writes the project; `./run game` builds and loads it. A script hears of every
fight starting, every step, blow, knockout, pickup, trigger and guard's alarm, can spawn and queue enemies, win or
lose the game, draw in the world and over the HUD, and use anything public in the engine. **`docs/CODE.md`**.

## What the engine does

- **Motion.** A 47-bone skeleton driven by captured clips (strikes, reactions, falls, getting up, walking, running)
  layered with procedural poses; every character file is drawn on that skeleton.
- **Feet.** A foot on the floor stays on its spot while the body moves over it, and steps when the leg can no longer
  hold it.
- **Blows.** Played at measured speeds; the fist or foot is steered to the skin, stops on it, and is counted there.
  The body that is hit gains the momentum; the one that hits gives some up.
- **Bodies.** Mass, grip, friction; collisions that keep momentum; falls as a pendulum; nobody walks through a body,
  a crate or a wall.
- **The rest of a game.** Opponents of several kinds, weapons picked up and thrown, five arenas with props, a
  follow camera, HUD, menus, touch controls, gamepads, synthesised and recorded sound.
- **Devices.** Four quality presets, tuning on first run, adaptive resolution during fights; packages for Windows,
  Linux, macOS and an Android APK (`docs/DEVICES.md`).

## How right is it? Measured

The engine audits itself: on scripted scenes it measures feet sliding, legs shaking, where the fist is when a blow
is counted, momentum through collisions. "Before" is the same engine with its physics switched off (`LB_PHYS=0`),
which is how the engine was when this work started. `docs/PHYSICS.md` has all of it; `docs/TESTING.md` says how
each number is taken.

| | before | now |
|---|---|---|
| A man walking and running on his own: feet sliding, of the steps a foot is on the floor | 7.1 % | under 0.1 % |
| 14 manoeuvres (starts, stops, turns, circles): feet sliding | 8.4 % | 0.1 % |
| Ten blows on a standing man: gap between fist or foot and skin when the blow is counted, mean / worst | 12.0 / 24.8 cm | 1.2 / 4.3 cm |
| Running into a standing man at 6.3 m/s | nothing happens: runner 6.3 m/s, he 0 | both at 2.9 m/s, he stumbles |
| Walking across a man on the floor | walks through him | steps over him where he can, goes round where he cannot |
| 24 autoplayed fights: feet sliding | 48.5 % | 0.5 % |
| ... leg shakes per fighter per second | 3.85 | 0.51 |
| ... blows counted with the limb still short of the skin | 163 of 984 | 5 of 749 |
| ... furthest a standing man is moved in a single step | 229 cm | 11.9 cm |
| ... a limb more than 3 cm under another man's skin, of frames | 0.1 % | 2.0 % |

### What it does not do, and what is untested

- Zero is not reached in a crowded fight: feet slide in 0.5 % of steps, a leg flutters about once in two seconds per
  fighter, and in 5.5 % of frames some two parts of two men are more than 6 cm into each other for a step or
  two (`docs/PHYSICS.md` has the numbers and how they are counted).
- Limp bodies are for men knocked out. A man knocked down who will get up falls as a conscious man does.
- **Nothing was run on a phone or on a real graphics card during this work** - only in software. The Android
  package is built by CI; how it plays on a given phone is untested (`docs/DEVICES.md`).
- Character files straight out of Mixamo, VRoid, Unreal or a generator such as Meshy were not tested; the loader was
  tested with the sample files and with one rewritten to another tool's conventions.

- **It is one kind of place:** an enclosed, flat arena a few tens of metres across, seen from behind a hero on
  foot. Nobody jumps or climbs; there is no second floor, no vehicle, no gun. Brawls, duels, chases, stealth and
  collecting fit; a platformer, a shooter, a racer or an open world do not.
- **The sample games were finished by an autopilot, not tuned by a player.** `./run test samples` shows that each
  can be won and ends as its rules say. Whether the stealth yard is too easy or the duel too hard has not been
  judged by anyone playing it.
- **Guards are simple.** They see in a cone and through nothing solid, grow sure over a second or so, and then the
  game is lost or they fight. They do not hear, search, or go and look at where they last saw something.
- **A game's code was run on Linux only,** and not at all on Android.

## Layout

    src/            the engine (C#): Core (rendering, input, sound, physics constants), Fighters (skeleton, motion,
                    feet, blows, character files), Game (rules, game.json, contact, audit, labs), World (arenas, props,
                    pickups, guards)
    assets/         the sample game's models, captured motion, sounds, environment
    src/Cli/        the command line: new, check, inspect, list, schema, build, doctor
    src/Api/        GameScript: what a game's own code derives from
    games/          four games made from folders - starter, duel, trail, holdout (with code) - and the templates of `new`
    android/        the Android project
    tests/          check_engine.py - what `./run test` runs; tests/games: a broken game and a guard who sees
    tools/          Blender scripts that build characters, clips and environment assets
    docs/           GAMES, CLI, CODE, PHYSICS, TESTING, DEVICES, MODEL_FORMAT
    run             one command for everything

## Licence

The code is under the Apache License 2.0 (`LICENSE`). The assets are not all covered by it - captured motion,
sample characters, sounds and textures each have their own origin and terms: read **`NOTICE.md`** before you ship
anything. The sample game is "Last Bell" (https://github.com/tejakota/thelastbell), whose engine this is.
