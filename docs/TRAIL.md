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

## Not done

- Touch controls and a phone build for this kind of game (the engine's are the fighting game's).
- The props are boxes, cylinders and balls in the chapter's colours; there is no way yet to give a prop a model.
