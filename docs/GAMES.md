# Making a game

A game is a folder: a `game.json`, the model files it names and, if it wants rules of its own, C# code.

    ./run new games/mygame                    # a game to start from (templates: brawl, duel, trail, holdout)
    ./run check games/mygame                  # what is wrong with it - no window opened
    ./run game games/mygame                   # play it

Four games ship in `games/`, one of each kind the engine can make; `./run new` starts from any of them:

| folder | template | what it is |
|---|---|---|
| `games/starter` | `brawl` | one against a gang, with a boss at the end and a clock |
| `games/duel` | `duel` | chapters: a walk down a street following clues to a marker, then a fight with one man built as a kind of enemy of the game's own |
| `games/trail` | `trail` | no blows: guards walk their rounds, there are places to hide, evidence to find and a gate to reach unseen |
| `games/holdout` | `holdout` | rules written in C#: waves sent in by code, a score, an enemy with a mind of its own |

What `game.json` decides: **who is in the game and what they look like, what their blows do, what wins and
loses, where it happens and what is there, what is told before it, and the words on the screens.** What it does
not: the motion, the physics of blows and bodies, the camera. Those are the engine's. Anything the file cannot say,
the game's code can (`docs/CODE.md`).

`./run check` reads the file as the engine does and reports every key it does not know (with the nearest one it
does), every file that is missing, every character it cannot rig, everything placed outside the arena or inside a
crate, and rules that cannot be won. `./run schema game.schema.json` writes a JSON Schema: point your editor at it
(`"$schema": "game.schema.json"`) and it completes the keys and words as you type. `./run list` prints every word
the file can use (`./run list props`, `moves`, `enemies`, `rules`, `texts`, `poses`, `looks` ...). `docs/CLI.md`.

## game.json

Comments and trailing commas are allowed. Every part is optional: what is left out is the built-in game's.

```jsonc
{
  "title": "NIGHT SHIFT",

  // the named parts
  "hero":   { "name": "KABIR", "model": "models/kabir.glb", "hp": 120 },
  "friend": { "name": "MEERA", "model": "models/meera.glb" },
  "master": { "name": "USTAD" },
  "boss":   { "name": "THE BOSS", "model": "models/boss.glb", "hp": 400 },     // takes every key a kind of enemy does

  // kinds of enemy: the built-in ones changed (Thug, Runner, Brawler, Stick), and kinds of your own
  "enemies": {
    "Thug": { "name": "Lookout", "models": ["models/a.glb", "models/b.glb"] },
    "Bear": { "base": "Brawler", "name": "THE BEAR", "model": "models/bear.glb",
              "hp": 320, "speed": 2.9, "scale": 1.1, "balance": 260, "block": 0.25,
              "cooldown": [0.9, 1.7], "attacks": { "EHeavy": 3, "MasterHook": 2, "Shove": 2 },
              "weapons": ["Pipe"], "taunts": ["Is that all?"] }
  },

  // the numbers of the engine's blows (./run list moves)
  "moves": { "Jab": { "damage": 7 }, "EHeavy": { "startup": 0.7 } },

  // what wins, what loses, how hard (./run list rules)
  "rules": { "win": "boss", "clock": [240, 180, 140], "timeUp": "master" },

  // the words on the screens (./run list texts)
  "texts": { "victory.title": "STILL STANDING" },

  // the game's opening
  "story": [ { "text": "The call came at ten to midnight.",
               "cast": [ { "who": "hero", "at": [0, 0], "pose": "relaxed" } ] } ],

  // where it happens
  "arenas": [ { "base": "market", "name": "BACK STREET", "roster": ["Thug", "Runner", "Thug", "Bear"] } ]
}
```

### Characters: `hero`, `friend`, `boss`, `master`

| key | meaning |
|---|---|
| `name` | shown on screen |
| `model` | a rigged humanoid `.glb` (below: what it has to be). Without one the built-in body is drawn |
| `look` | the built-in body's colours and clothes: `{ "shirt": [200, 30, 40], "hairStyle": 2, "beardy": true }` (`./run list looks`) |
| `hp` | (`hero`) his health; 100 if not given |

`boss` also takes everything under **Enemies** below: his health, speed, moves.

### Enemies

`"enemies"` is an object; each key is a kind. A built-in kind's name (`Thug`, `Runner`, `Brawler`, `Stick`)
changes that kind. Any other name is **a kind of your own** and must say which built-in kind it fights as:
`"base": "Brawler"`. It keeps that kind's way of moving and standing and takes its numbers as a start.

| key | meaning | |
|---|---|---|
| `base` | the built-in kind a new kind fights as | `Thug`, `Runner`, `Brawler`, `Stick`, `Vicky` (the boss's way of fighting) |
| `name` | shown over him | |
| `model` / `models` | character files, shared out among the men of the kind | |
| `look` | the built-in body's colours and clothes | |
| `hp`, `speed`, `scale` | health, metres a second, size against the hero | Thug: 70, 3.2, 1 |
| `balance`, `resist`, `armor` | what it takes to knock him down; the share he shrugs off; blows weaker than this do not stagger him | Brawler: 190, 0.35, 18 |
| `block` | chance he blocks a blow he sees coming (0-1) | |
| `cooldown` | seconds between his attacks: `[least, most]` | |
| `ring`, `nerve` | how far off he circles (m), and how readily he closes in (0-1): `[least, most]` | |
| `attacks` | the moves he throws and how often: `{ "EPunch": 3, "EKick": 1 }` | `./run list moves` |
| `weapons` | what he may come in holding | `./run list items` |
| `taunts`, `downLines` | what he shouts; what he says over the hero when he is down | |

### Moves

`"moves": { "<move>": { ... } }` changes the numbers of a blow the engine has: `damage`, `range`, `arc`, `push`,
`power` (balance damage), `stamina`, `lunge`, `startup`, `active`, `recovery`, `hitstop`, `zone` (`head`, `body`,
`legs`), `unblockable`, `name`. The motion itself (which captured clip, how the limb travels) stays the engine's; a
new move with motion of its own is `tools/blender/convert_clips.py` and C#.

### Rules

`"rules"` at the top is the game's; an arena can have `"rules"` of its own, which hold in that arena only.
Where a value can differ by difficulty, give one number or `[easy, normal, hard]`.

| key | takes | meaning |
|---|---|---|
| `win` | `boss` | beat the gang, then the boss who steps in (the default) |
| | `gang` | beat everyone in the roster (and every guard); no boss |
| | `survive` | still be standing when the clock runs out; the roster comes round again |
| | `collect` | pick up everything in `pickups` |
| | `reach` | get to the `goal` (after picking everything up, if there is anything) |
| | `script` | only the game's code decides (`Game.Win`, `Game.Lose`) |
| `boss` | true / false | whether a boss stands watching and steps in. On with `win: boss`, off otherwise |
| `clock` | seconds; 0 = none | 240 / 180 / 140. No clock with `collect`, `reach`, `script` unless given |
| `timeUp` | `master`, `defeat`, `victory` | what the clock running out does: the Master arrives (he cannot be beaten); lost; won |
| `enemyDamage`, `heroDamage`, `enemyHP` | number | scale the enemies' blows, the hero's blows, the enemies' health |
| `attackers`, `active` | number | how many may come at the hero at once; how many of the roster are in the arena at once |
| `aggression` | number | how readily they attack |
| `reinforcements` | kinds | who comes when the boss calls for help at half health; `[]` for nobody |
| `endless` | true / false | the roster starts again when its last man is in |
| `heroAttacks` | true / false | whether the hero can strike at all |
| `caught` | `lose`, `fight` | what happens when a guard is sure he has seen the hero |

The hero being knocked out always loses. `./run check` refuses rules that cannot be won (`win: reach` with no
goal, `win: survive` with no clock, `heroAttacks: false` in a game won by beating men ...).

### Arenas

Each entry of `"arenas"` is one place; they are played in order (NEXT ARENA after a win), so a list of arenas with
different rules and a `story` each is a campaign of chapters.

`"base"` is where it starts from: a built-in arena (`0`-`4` or `"warehouse"`, `"school"`, `"market"`,
`"construction"`, `"rooftop"`) with its floor, walls, light and props, or **`"empty"`**: nothing but what the
file says.

| key | meaning |
|---|---|
| `id`, `name`, `place`, `blurb`, `features`, `accent` | its short name (records are kept under it), and the texts and colour of its banner |
| `objective` | what the player is told to do there |
| `size` | `[width, depth]` in metres, 6 to 120 (an empty arena: 24 x 18 if not given) |
| `floor` | `{ "surface": "asphalt", "color": [70, 72, 78] }` - `./run list surfaces` |
| `walls` | (empty arenas) `{ "style": "brick", "height": 3, "color": [...] }` - `metal`, `brick`, `fence`, `parapet`, `none` |
| `light` | `{ "preset": "night" }` (`day`, `dusk`, `night`, `indoor`), and/or `skyTop`, `skyBottom`, `sun: { dir, color, power }`, `ambient: { sky, ground }`, `fog: { color, density }`, `lamps: [ { "at": [x, y, z], "range": 10, "color": [...], "power": 1.2 } ]` |
| `clear` | true: take out the base arena's own props and items |
| `heroStart`, `bossSpot` | `[x, z]` |
| `boss` | the kind of enemy who is the boss here |
| `roster` | who is fought, in the order they come in |
| `entrances` | `[ { "from": [x, z], "to": [x, z] } ]`: where they come in - from outside the edge to a spot inside |
| `props` | built-in props by name, or models of your own (below) |
| `items` | `[ { "kind": "Pipe", "at": [x, z] } ]` - things lying about to pick up and use (`./run list items`) |
| `pickups`, `goal`, `hides`, `guards`, `triggers` | what makes it more than a fight (below) |
| `rules` | rules for this arena only |
| `story` | slides shown before this arena |

Spots are `[x, z]` in metres from the arena's centre: x to the right, z away from where the hero starts by
default. Colours are `[r, g, b]` (0-255) or `"#rrggbb"`.

**Props.** `{ "kind": "crate", "at": [1, -1.2] }` places a built-in prop: `./run list props` prints the 36 of them
with their sizes and what each is in a fight - *solid* (stops bodies, can be slammed into), *breakable* (`"hp"`,
and `"drop": "Plank"`, `"dropChance": 0.7` for what falls out), a *barrel* (kicked, it rolls and bowls men over),
*decor*. `"yaw"` turns it (degrees; solid props stop bodies as a box square to the arena, so use multiples of
90), `"size": [w, h, d]` resizes it, `"tint"` recolours it, `"solid": false` makes it decoration.
`{ "model": "props/cart.glb", "at": [3.5, -2], "size": [1.6, 1.2, 0.9], "solid": true }` places a model of your
own, fitted to `size`.

### More than a fight: pickups, a goal, guards, hiding places, triggers

```jsonc
"pickups": [ { "at": [-12, -1.5] },                                             // something to collect
             { "at": [5, -9.5], "title": "A RECEIPT", "text": "Paid in advance." } ],   // a clue: shown when found
"goal":    { "at": [16, 9.8], "radius": 1.5, "label": "GATE" },
"hides":   [ { "at": [-8, 2.5], "size": [3, 2.4] } ],
"guards":  [ { "kind": "Watchman", "route": [[-6, 9.5], [-6, -6], [-12, -6]], "speed": 1.2, "pause": 2,
               "sight": 7, "cone": 38, "notice": 1.3 },
             { "at": [13.5, 9], "facing": 250 } ],                              // one who stands
"triggers": [ { "at": [-6, 0], "radius": 3, "do": [ { "say": "Too quiet." }, { "spawn": ["Thug", "Thug"] } ] } ]
```

- **Pickups** are taken by walking over them; the HUD counts them and a marker points to the nearest. `heal` gives
  health back. With a `title` or `text` it is a clue, shown as a banner when found.
- **The goal** is a marked place; a marker with the distance shows the way to it. While there is still something
  to pick up it stays shut.
- **Guards** walk their `route` (or stand `at` a spot, `facing` a way), waiting `pause` seconds at each point. A
  guard sees the hero inside his cone (`cone` degrees either side, `sight` metres, drawn on the floor) when nothing
  solid stands between them. What he sees fills his suspicion over `notice` seconds - faster close up, faster if the
  hero runs - and it drains when he loses sight. When it is full the hero is caught: `rules.caught` `lose` ends the
  game, `fight` makes him and every guard within 14 m give up their rounds and fight. A guard who is struck knows.
- **Hiding places**: a guard does not see a hero who is in one and not running.
- **Triggers** fire when the hero walks in (`once`: false to fire every time; `needsAll`: only once everything is
  picked up). `do` is a list of: `{ "banner": ["TITLE", "line"] }`, `{ "say": "..." }` (the hero says it),
  `{ "text": "..." }`, `{ "spawn": [kinds] }`, `{ "win": true }` or `{ "win": ["TITLE", "line"] }`,
  `{ "lose": "why" }`, `{ "sound": "bell" }`. The game's code is told of every trigger too (`GameScript.Trigger`).

### Story

`"story"` at the top is the game's opening (shown from PLAY on the title screen); an arena's `"story"` is shown
before that arena. A slide:

```jsonc
{ "speaker": "THE BEAR", "text": "\"I came a long way to see it.\"",
  "arena": 1,                                                    // which arena it is set in (an arena's own: that one)
  "cast": [ { "who": "Bear", "at": [0, 4], "yaw": 180, "pose": "looming" },
            { "who": "hero", "at": [0, -4.5], "facing": [0, 4], "pose": "guard" } ],
  "camera": { "from": [0.5, 1.6, 1.4], "at": [0, 1.75, 4], "fov": 34 } }
```

`who` is a part (`hero`, `friend`, `boss`, `master`) or a kind of enemy; `pose` is one of `./run list poses`.
Without a `camera` the slide is framed on its cast.

### Texts

`"texts": { "<key>": "..." }` replaces the engine's words: the opening banner, the boss's lines, the clock's
label, the victory and defeat screens. `./run list texts` prints every key with the engine's own text. `{boss}`,
`{master}`, `{hero}` in a text stand for the cast's names. An empty text silences a line (`"boss.intro": ""`).

## What a character model has to be

A binary glTF (`.glb`) of a humanoid, skinned to one skeleton, standing in a T-pose (or close to it), +Y up.
The engine does not play the file's own animations: it ties each of the file's joints to one of its own 47 bones
and moves the body with its own motion (clips, foot planting, blows, falls). So any character that loads makes every
move the engine has.

Accepted as they come:

- **Joint names** of Mixamo (`mixamorig:LeftArm`), Unity Humanoid / VRM / VRoid (`J_Bip_L_UpperArm`), the Unreal
  mannequin (`upperarm_l`, `spine_01`), and Blender's `.L` / `.R` or `_l` / `_r` endings (`upper_arm.L`).
  Twist, roll and helper joints are folded into their parents.
- 8- or 16-bit joint indices, 8/16/32-bit vertex indices, normalised integer weights, interleaved buffers, meshes
  over 65,535 vertices (drawn unindexed).
- Missing normals (computed), missing UVs, missing or unnamed materials (drawn with the base colour).
- Any size and unit: the body is scaled so its hips stand where the engine's do.
- Materials named `Skin`, `Hair`, `Eyes`, `Teeth`, `Top`, `Bottom`, `Shoes` get the engine's skin, hair, eye and
  cloth shading; other names are drawn as plain surfaces. ARKit-named face shapes are used for blinking and speech.

`docs/MODEL_FORMAT.md` has the details and what the loader was tested with. `tools/kit/make_game_glb.py` (Blender)
turns a heavier character file into a lean one (about 5 MB, 39k triangles).

Not accepted: `.fbx`, `.obj`, `.vrm` and text `.gltf` with separate files for characters (convert to `.glb` in
Blender first: File > Export > glTF 2.0, format "glTF Binary"); non-humanoid skeletons; more than one skin per file.

### Models from a generator (Meshy and the like)

A text- or image-to-3D service gives you a mesh; the engine needs a **rigged** humanoid. With Meshy that means
generating the model, then its auto-rigging step, then exporting GLB. The loader takes other tools' joint names
(above), so such a file should load as it comes - **this has not been tested with a real Meshy export**, only with
files rewritten to those naming conventions. Check a new character with:

    ./run game games/yourgame --autotest 0 6 out/look --god      # pictures in out/look/

If arms or legs come out twisted, the rest pose is too far from a T-pose: re-export in T-pose.

## Props

A prop is any `.glb` (or `.gltf` with its files beside it): it is drawn standing on the floor, turned by `yaw`,
scaled to fit `size`. `solid` props stop bodies and are part of the collision world as boxes of that size.

## Shipping a game

- **Desktop:** `./run publish win-x64` (or `linux-x64`, `osx-arm64`, `osx-x64`), then copy your game's folder
  into the package as `game` (so that `out/win-x64/game/game.json` exists). The engine starts that game.
- **Android:** `./run android yourgame com.yourname.yourgame "Your Game"` - see `docs/DEVICES.md`.
- **From GitHub:** Actions > "Build packages" > Run workflow, and give the game folder's name.

## Beyond game.json: C#

A game folder can carry code: `./run new games/mygame --code` writes a project with a `GameScript` to fill in,
and `./run game` builds and loads it. From there a game can decide what wins, send enemies in, give a kind of enemy
a mind of its own, build arenas, draw in the world and over the HUD, and use anything public in the engine.
**`docs/CODE.md`** is the guide; `games/holdout` is a whole game written that way.

What stays in the engine's own source:

| to change | where |
|---|---|
| new motion for a move (a captured clip) | `tools/blender/convert_clips.py` builds `assets/clips.lbc`; `src/Fighters/Moves.cs`, `Clips.cs` |
| the physics (grip, friction, contact, falls) | `src/Core/Phys.cs` and `docs/PHYSICS.md` |
| the camera, the HUD's layout, the menus | `src/Game/CameraRig.cs`, `src/Game/GameUI.cs` |
| a new built-in prop or wall | `src/World/PropArt.cs`, and its entry in `GameDef.PropTypes` |

What the engine is: third-person, on foot, in an enclosed place a few tens of metres across - fights, duels,
chases, stealth, collecting, getting somewhere, and whatever a game's code makes of those pieces. It is not a
shooter, a racer, a platformer (nobody jumps or climbs) or an open world.
