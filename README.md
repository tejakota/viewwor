# viewwor

A small game engine in C# (.NET 8 and raylib) for third-person, hand-to-hand fighting games, built so that
**a game is a folder of 3D models and one JSON file**. You bring rigged characters and props; the engine brings the
motion, the physics, the opponents, the camera and the screens.

    ./run                         # build, then play the sample game
    ./run game games/starter      # a game made from a folder: games/starter/game.json
    ./run test                    # the engine's checks (what CI runs)
    ./run help                    # everything else: labs, films, packages, Android

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download). `./run` is a bash script (Linux, macOS, Git Bash or
WSL on Windows); without bash: `dotnet run -c Release -- --game games/starter`.

Two kinds of game run on it: fights (the default; docs/GAMES.md) and side-on stealth-puzzle games made of chapter
files, with a model file's own animations played as they are (`"kind": "trail"`; **docs/TRAIL.md**).

## A game from models

```jsonc
// games/mygame/game.json
{
  "title": "BACK STREET",
  "hero":  { "name": "KABIR",    "model": "models/kabir.glb" },
  "boss":  { "name": "THE BOSS", "model": "models/boss.glb" },
  "enemies": {
    "Thug":   { "name": "Lookout", "models": ["models/a.glb", "models/b.glb"] },
    "Runner": { "name": "Runner",  "models": ["models/c.glb"] }
  },
  "arenas": [
    { "base": 2, "name": "BACK STREET", "place": "behind the market",
      "roster": ["Thug", "Runner", "Thug"],
      "props": [ { "model": "props/cart.glb", "at": [3.5, -2], "size": [1.6, 1.2, 0.9], "solid": true } ] }
  ]
}
```

A character is a rigged humanoid `.glb` in a T-pose. Joint names from Mixamo, Unity Humanoid / VRM / VRoid, the
Unreal mannequin and Blender are recognised; the engine ties the file's joints to its own skeleton and moves the
body with its own motion, so any character that loads makes every move the engine has.
**`docs/GAMES.md`** has the whole format, what a model must be, and what needs C# instead.

What this is and is not: one kind of game - a hero against groups, on foot, with fists, feet and what lies about,
in an enclosed place. `game.json` changes who is in it, how they look, where it happens and who is fought. It does
not make a shooter, a racer or an open world.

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

## Layout

    src/            the engine (C#): Core (rendering, input, sound, physics constants), Fighters (skeleton, motion,
                    feet, blows, character files), Game (rules, contact, audit, labs), World (arenas, props)
    assets/         the sample game's models, captured motion, sounds, environment
    games/starter/  a game made from a folder
    android/        the Android project
    tests/          check_engine.py - what `./run test` runs
    tools/          Blender scripts that build characters, clips and environment assets
    docs/           GAMES, PHYSICS, TESTING, DEVICES, MODEL_FORMAT
    run             one command for everything

## Licence

The code is under the Apache License 2.0 (`LICENSE`). The assets are not all covered by it - captured motion,
sample characters, sounds and textures each have their own origin and terms: read **`NOTICE.md`** before you ship
anything. The sample game is "Last Bell" (https://github.com/tejakota/thelastbell), whose engine this is.
