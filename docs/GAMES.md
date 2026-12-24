# Making a game from 3D models

A game is a folder with a `game.json` and the model files it names. No code.

    ./run game games/starter

`games/starter` is a working example (it borrows the engine's sample models). Copy it, put your own `.glb` files
beside its `game.json`, and change the paths.

What a `game.json` changes: **who is in the game, what they look like, what they are called, where it happens and
who is fought there.** What it does not change: the moves, the physics, the AI, the camera, the HUD and the story
screens' logic. Those are the engine's, the same for every game; changing them is C# (see the end of this page).

## game.json

Comments and trailing commas are allowed. Every part is optional: what is left out is the built-in sample game's.

```jsonc
{
  "title": "BACK STREET",

  // the named parts - one rigged humanoid .glb each
  "hero":   { "name": "KABIR",    "model": "models/kabir.glb" },
  "friend": { "name": "MEERA",    "model": "models/meera.glb" },
  "boss":   { "name": "THE BOSS", "model": "models/boss.glb" },
  "master": { "name": "USTAD",    "model": "models/ustad.glb" },

  // the kinds of enemy the engine knows: Thug, Runner, Brawler, Stick
  // (how each fights is the engine's; you give its name and the models its men are drawn with)
  "enemies": {
    "Thug":    { "name": "Lookout", "models": ["models/a.glb", "models/b.glb"] },
    "Runner":  { "name": "Runner",  "model":  "models/c.glb" },
    "Brawler": { "name": "Heavy",   "models": ["models/d.glb"] }
  },

  // where it happens. Each arena starts from a built-in one:
  //   base 0 warehouse, 1 school yard, 2 market, 3 construction site, 4 roof
  "arenas": [
    { "base": 2, "name": "BACK STREET", "place": "behind the market",
      "roster": ["Thug", "Runner", "Thug", "Brawler"],
      "props": [
        { "model": "props/cart.glb", "at": [3.5, -2.0], "yaw": 30, "size": [1.6, 1.2, 0.9], "solid": true }
      ] }
  ]
}
```

| field | meaning |
|---|---|
| `title` | the window's and the title screen's name |
| `hero`, `friend`, `boss`, `master` | `name` shown on screen; `model` a path to a rigged `.glb` |
| `enemies.<Kind>` | `name`, and `models` (or one `model`): the men of that kind are shared out among them |
| `arenas[].base` | which built-in arena supplies the floor, walls, light and props (0-4) |
| `arenas[].name`, `place`, `blurb` | the texts of the arena's banner |
| `arenas[].roster` | who is fought there, in the order they come in (kinds of enemy) |
| `arenas[].props[]` | `model` a `.glb`, `at` [x, z] in metres from the arena's centre, `yaw` degrees, `size` [width, height, depth] the model is fitted to, `solid` true if bodies cannot pass through it |

Paths are relative to the game's folder. A model that cannot be found is reported on the console
(`game.json: model not found: ...`) and the engine's built-in body is drawn in its place; the game still runs.
A part that is given no model, in a game that has models, is drawn with the built-in body.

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

| to change | where |
|---|---|
| a move's timing, reach, damage, which captured clip it uses | `src/Fighters/Moves.cs`, `src/Fighters/Clips.cs` |
| a new kind of enemy, how one fights | `src/Fighters/Looks.cs` (`EKind`), `src/Fighters/Enemy.cs` |
| the rules of a fight, scoring, waves | `src/Game/Game.cs` |
| a new arena from scratch (floor, walls, light) | `src/World/Arenas.cs` |
| story screens, HUD, menus | `src/Game/GameUI.cs`, `src/Game/Story*.cs` |
| the physics (grip, friction, contact, falls) | `src/Core/Phys.cs` and `docs/PHYSICS.md` |
| new motion | `tools/blender/convert_clips.py` builds `assets/clips.lbc` from your own captures |

The engine is one kind of game - third-person, hand-to-hand, one hero against groups, in an enclosed arena. A
shooter, a racer or an open world is not a `game.json` away; it is a different engine built on the same pieces.
