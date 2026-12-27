# A second kind of game: the trail

The engine began as a fighting game's. It also runs a side-on stealth-puzzle game from a folder - the kind
The Crimson Trail is: a child who must not be seen, heard or caught, moving through chapters made of data.

```json
{ "title": "The Crimson Trail", "kind": "trail" }
```

```bash
./run --game path/to/game                       # play
./run --game path/to/game --chapter=3           # start at a chapter
./run --game path/to/game --solve --chapter=3   # watch the chapter's written solution being played
./run --game path/to/game --verify --all        # play every chapter's solution without drawing: PASS or FAIL
./run --game path/to/game --verify --all --audit      # and measure her feet (add --no-plant to compare)
```

## The folder

```
game.json                    "kind": "trail", "title", optional "chapters": [{ "title", "line" }], "door_pace"
data/chapters/ch1.json ...   one file a chapter
data/girl_anim_meta.json     her captures' measurements: speed, length, forward travel of the one-off moves
assets/models/girl_v2.glb    her model: a skinned .glb whose own animations are played
assets/models/cast/*.glb     the others (watchman, assassin, scientist, father, villager_a, villager_b, worker)
assets/audio/*.wav
```

Animations the girl's file must hold: `idle walk jog run crouch_idle sneak push pull run_stop jump run_leap pickup
squat_down look_around climb hang scared`. The others': `idle stalk run search catch chained`. Joints named as in
docs/GAMES.md; the feet need `LeftUpLeg LeftLeg LeftFoot LeftToeBase` and the same on the right.

## A chapter file

Everything is rectangles in the x-y plane on depth **lanes** (0 the street, -1 and -2 behind it, 1 in front):

| key | what |
|---|---|
| `ground`, `blocks`, `stairs`, `rooms` | what she stands on and what stops her (`rooms` are interiors on a lane behind) |
| `ladders`, `hides`, `water` | climbing, cover (crouched in it she is not seen), drowning |
| `crates`, `gates`, `lifts`, `levers`, `doors` | what she pushes, pulls and works; doors lead to another lane |
| `npcs`, `crowd` | those who see, hear and chase; and those who do not |
| `hazards` | searchlight, train, crusher, fire |
| `evidence`, `checkpoints`, `triggers`, `exit` | what she finds, where she restarts, what happens when she gets somewhere |
| `theme`, `fog`, `sun_dir`, `background`, `dressing`, `lights` | how it looks: the colours, the air, what stands about |
| `solution` | the chapter played step by step (`go`, `door`, `climb`, `push`, `until` ...): what `--verify` runs |

A chapter whose solution no longer reaches the exit fails `--verify`: change a level, run it.

## What the engine does

- `src/Trail/TrailWorld.cs` the space and its questions (ground under a point, what blocks a step, ledges, sight).
- `TrailGirl.cs` her movement from measured captures; `TrailNpc.cs` sight cones, hearing, the detection meter, the
  chase; `TrailChapter.cs` the rules; `TrailSolver.cs` the player that follows a solution.
- `ModelPose.cs` plays a model file's own animations (blends by speed, one-off moves, whole-body modes);
  `KitModel` reads the file's node tree and animations; `KitChar.DrawPose` draws a model in its own pose.
- `FootPlanter.cs` the engine's rule for feet - a foot that is down stays where it came down - applied to her:
  the standing foot is pinned, the leg solved to it, the hips let down to a leg that would have to stretch.
  `FootAudit` measures it the way the fights are measured.
- `TrailView.cs` draws the chapter with the engine's lit boxes, shadows, fog and point lights.

## On a phone, and the look

- `TrailTouch.cs`: a stick where the left thumb lands (sideways to walk, to its edge to run, up for doors and
  ladders, down to drop), JUMP, USE (held: take hold of a crate), CROUCH (a switch), PAUSE; a tap chooses in the
  menus and puts a note away. It reads raylib's touch points, so it also works on a desktop touch screen;
  `VIEWWOR_TOUCH=1` shows it on a desktop with the mouse as one finger.
- An Android package of a game kept in its own repository: `./run android <path of the game folder> <app id> "<name>"`
  (docs/DEVICES.md).
- `TrailPost.cs`: bright things glow into what is round them, each lamp lights the air round it (thicker with the
  chapter's `vfog`), the chapter's `saturation` is applied. One full-size pass and three quarter-size ones; off at
  the Low preset and with `VIEWWOR_POST=0`. With the roofs casting shadows the lamps are given more reach and she
  carries a faint light of the sky's colour so she reads against the dark.
- Doors: with `"door_pace"` in game.json she walks through at her walking speed times that number (1 = a walk), so
  her feet keep up; without it the door takes 1.25 s whatever its depth.
- A prop with a model of its own: a `dressing` entry `{ "t": "model", "file": "assets/models/cart.glb", "x", "lane",
  "w", "h", "d", "rot" }` - fitted into that box; a box of that size is drawn if the file is missing.
- `games/trail-starter` is a one-chapter example; `./run test trail` plays it by its written solution.

## Not done

- Only the sun (or moon) casts shadows. A lamp lights through a wall: there is no shadow map per lamp.
- The glow pass has no anti-aliasing of its own, so edges are rougher with it than without at the same size.
- The stock props are boxes, cylinders and balls in the chapter's colours (a prop can be given a model, above).
- None of the phone work has been run on a phone: the touch layer was driven with a pointer on a desktop build, the
  Android package is built by CI.
