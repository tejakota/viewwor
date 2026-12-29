# The command line

Everything about a game that can be done without playing it is a command. None of them opens a window or needs a
graphics card: they run on a server, over ssh and in CI.

    ./run <command> ...          builds the engine if it has changed, then runs the command
    Viewwor <command> ...        the built engine itself (bin/Release/net8.0/Viewwor, or a published package)

| command | what it does |
|---|---|
| `new <folder> [--template T] [--title "NAME"] [--code]` | a new game to start from |
| `check <folder> [--strict] [--json]` | what is wrong with a game |
| `inspect <file.glb> ... [--json]` | what is in a model, and whether the engine can rig it |
| `list [what] [--json]` | the words `game.json` can use |
| `schema [file]` | a JSON Schema of `game.json` |
| `build <folder>` | compiles a game's C# code |
| `doctor [--json]` | whether this machine can build and run the engine |
| `version`, `help` | |

Exit codes: **0** fine, **1** the thing looked at has errors, **2** the command was not understood.
`--json` prints one JSON document on standard output and nothing else, for scripts and CI.

Playing is the engine itself: `./run game <folder>` (or `Viewwor --game <folder>`), and its measured, windowless
runs are `./run test`, `./run lab`, `./run fight` (`docs/TESTING.md`).

## new

    ./run new games/mygame                       # one against a gang (the "brawl" template)
    ./run new games/mygame --template duel       # chapters: a walk following clues, then a fight with one man
    ./run new games/mygame --template trail      # stealth: guards, hiding places, evidence, a way out
    ./run new games/mygame --template holdout    # rules written in C#
    ./run new games/mygame --code                # the brawl, with an empty C# script to fill in

Writes `game.json`, a `models/` folder, and with code a `code/` project. The templates are the games in `games/`;
their sample characters are named through `assets/...`, which the engine finds in its own assets wherever the new
folder is. A folder that already has a `game.json` is left alone (exit 1).

## check

    $ ./run check games/mygame
    games/mygame: "NIGHT SHIFT"
      arena  HARBOUR ROAD           44x12 m   win: reach, pickups 3, triggers 1, props 9, goal
      arena  LINE 4 UNDERPASS       18x14 m   win: boss, boss Bear, props 3
      model  models/kabir.glb       character, 56 joints, 38,681 triangles, 5.1 MB

      error   $.enemies.Thug.attacks.EPunsh
              no move called EPunsh - did you mean "EPunch"? (`viewwor list moves` prints them)
      error   $.arenas[0]
              pickups[0] at [0, 0] is inside a solid prop at [0, 0]: nobody can get to it
      warning $.titel
              not something the engine reads here - did you mean "title"? (known: arenas, boss, code, ...)

    2 errors, 1 warning

It reads the game exactly as the engine will - the same code - and then goes further than the engine does when it
starts a game:

- **the file**: JSON that does not parse (with line and column); keys the engine does not read, with the nearest it
  does; values of the wrong kind or out of range; names of moves, kinds, props, items, surfaces, poses and texts
  that do not exist, with the nearest that does.
- **the models**: files that are missing; characters the engine cannot rig (no skeleton, a body part with no joint,
  more than 64 joints, a rest pose far from a T-pose) and what it will find heavy.
- **each arena, built**: anything placed outside it; a start, a pickup, a goal or a guard's route inside a solid
  prop; entrances that lead nowhere; a guard who sees the hero before the player can move.
- **the rules, per arena**: games that cannot be won (`win: reach` with no goal, `win: collect` with nothing to
  collect, `win: survive` with no clock, `win: script` with no code, no blows in a game won by beating men).
- **the code**: whether it is built, loads, and has a `GameScript` in it.

An *error* is something the game will not do as written (the engine carries on without it: a missing character is
drawn with the built-in body). A *warning* runs but is probably not what was meant. `--strict` makes warnings fail
too - right for CI. `./run check` builds the game's code first; `Viewwor check` does not (run `Viewwor build`).

In CI:

```yaml
- run: ./run check games/mygame --strict
```

`--json` gives `{ game, title, ok, errors, warnings, issues: [{ level, where, message }], arenas: [...], models: [...], code: [...] }`.

## inspect

    $ ./run inspect models/hero.glb
    models/hero.glb   5.1 MB
      a character: 2 meshes, 38,681 triangles, 30,483 vertices, 17 textures
      materials: Hair, Skin, Eyes, Top, Bottom, Shoes, Teeth
      skeleton: 56 joints, 10 fingers, 20 face shapes; arms 0 degrees below level at rest
      the engine's body      this file's joint
        Hips                 mixamorig:Hips
        LeftArm              mixamorig:LeftArm
        ...
      ok: the engine can draw and move this character

The table is the thing to read when a character comes out wrong: it shows which of the file's joints the engine
tied to each part of its own body. `-- MISSING --` against a part means the file's joint names were not recognised
(Mixamo, Unity Humanoid / VRM, Unreal and Blender names are). It reads the file's header only - no window - so it
says whether the engine *can rig* the character, not how it looks: for that,
`./run game games/yourgame --autotest 0 6 out/look --god` writes pictures to `out/look/`.

## list

    ./run list                 # what there is to list
    ./run list props           # the 36 built-in props, their sizes, what each is in a fight
    ./run list moves           # every blow and its numbers
    ./run list enemies         # the kinds, their numbers and the moves they throw
    ./run list rules           # every rule, what it takes, its default
    ./run list texts           # every text a game can replace, with the engine's own words
    ./run list items | surfaces | walls | lights | poses | looks | arenas

These are the lists `check` checks against, printed from the engine's own tables: they cannot be out of date.

## schema

    ./run schema games/mygame/game.schema.json

then in `game.json`: `"$schema": "game.schema.json"`. An editor that understands JSON Schema (VS Code does)
completes keys and words and underlines mistakes as you type. The schema is generated from the same tables as
`list`, so run it again after updating the engine.

## build

    ./run build games/mygame          # (./run game and ./run check do this for you)

Compiles `code/*.csproj` against this engine into `code/bin/<name>.dll`, which is what the engine loads. Needs the
.NET 8 SDK. A game that is only a `game.json` needs no building.

## doctor

    $ ./run doctor
      ok       engine                                 viewwor 0.2.0, .NET 8.0.11, linux-x64
      ok       captured motion                        assets/clips.lbc
      ok       raylib (drawing, sound, input)         libraylib.so
      ok       a display                              none - ./run uses a virtual one (xvfb-run) ...
      absent   ffmpeg (./run film)                    not found - only needed to record films

    ready: the engine can run here

`MISSING` is something the engine cannot run without; `absent` is something only one command needs.

## The engine's own switches

| | |
|---|---|
| `--game <folder>` | play the game in a folder |
| `--no-code` | do not load the game's code (to tell a fault in the code from one in the engine) |
| `--autotest <arena> <seconds> <out folder>` | play by autopilot, measure, write a report (`log.txt`) and pictures; with `LB_NODRAW=1`, no drawing |
| `--god` | the autopilot's hero cannot be hurt |
| `--ghost` | guards never grow sure of what they see: for walking a stealth level through from end to end |
| `--easy`, `--hard` | the difficulty of an autotest |
| `--record <file.mp4>` | film the autotest (needs ffmpeg) |
| `--arcade` | the engine without its physical limits (`docs/PHYSICS.md`) |

In a game with things to pick up or a goal, the autopilot walks to them; its report ends with a line such as
`ENGINE result: victory at 30.9 s; collected 3 of 3; gang down 0 of 3; game code errors 0` - which is how
`./run test samples` holds each sample game to its rules, and how a game of your own can be tested in CI:

```bash
LB_NODRAW=1 ./run game games/mygame --autotest 0 120 out/run --god
grep "ENGINE result: victory" out/run/log.txt
```
