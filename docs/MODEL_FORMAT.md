# Character model files

How the engine draws a fighter from a rigged character file (`.glb`), what the file has to contain, and what was
and was not tested. For making a game out of such files see `docs/GAMES.md`.

    ./run game games/starter                  # a game whose cast is model files
    ./run play --kit                          # the sample game with its model-file cast (assets/kit/)
    LB_KIT=1 ./run play --gallery out/gallery # line-up and close-ups

Without a game folder and without `--kit` the sample game draws its sculpted built-in body.

## How it works
- `src/Fighters/KitChar.cs` loads a binary glTF itself (System.Text.Json + the bundled StbImageSharp), builds raylib
  meshes, and draws them with its own shader pair.
- Nothing of the file's skeleton is animated. Each of its joints is tied to one of the game's 47 bones. When a
  character is bound to a `Look`, the file's T-pose is laid onto that Look's rest pose joint by joint, giving one fixed
  matrix per joint; each frame a joint's skinning matrix is that matrix times the game bone's frame. The body
  therefore makes exactly the game's moves: clips, foot planting, hit reactions, held weapons all carry over.
- Skinning runs in the vertex shader. Joint numbers ride in the vertex colour slot and weights in the tangent slot,
  so it needs nothing beyond stock raylib (the official build has GPU skinning compiled out).
- Lighting is the game's own model (sun, sky/ground ambient, 8 point lights, fog, impact flash, shadow map) plus
  colour, normal and occlusion-roughness textures, a softer wrap on skin, a strand sheen on hair, wet eyes.
- Faces: blink, brows, jaw and mouth shapes follow the fighter's state (`KitFace`).
- `Look.Kit` names the file. Gang members share three bodies and are re-coloured from their Look.
- The sculpted kit's accessories (tie, glasses, sunglasses, moustache, beard, chain, bandana, cap, watch, kada) are
  drawn over the kit body from `body.lbm`, because the kit characters have none of their own.

## What a file has to be
A binary glTF with one skin, a humanoid in a T-pose, +Y up. The loader (`KitModel` in `src/Fighters/KitChar.cs`)
reads it itself and is tolerant about the rest:

- joint names: Mixamo (`mixamorig:LeftForeArm`), Unity Humanoid / VRM / VRoid (`J_Bip_L_LowerArm`), Unreal
  mannequin (`lowerarm_l`, `spine_01`), Blender (`forearm.L`); fingers and extra joints ride on the bone they hang from
- JOINTS_0 as 8- or 16-bit, indices as 8-, 16- or 32-bit, weights as float or normalised integers, interleaved
  buffer views, more than 65,535 vertices (drawn unindexed)
- NORMAL, TEXCOORD_0 and materials may be missing
- any unit: the body is scaled so that its hips stand at the engine's height (0.98 m for an adult)
- materials named Skin, HairLocks, Hair, Eyes, Teeth, Tongue, Lashes, Brows, Top, Bottom, Shoes get the matching
  shading; ARKit-named face shapes drive the face

The engine's own sample files are leaner than that allows: 8-bit joints, 16-bit indices, about 5 MB and 39k
triangles each. `tools/kit/make_game_glb.py in.glb out.glb` (Blender) makes such a file from a heavier one.

**Tested with:** the seven sample files, and one of them rewritten to VRoid joint names, 16-bit joints, 32-bit
indices and unnamed materials (loaded and drawn correctly). **Not tested with:** a file straight out of Mixamo,
VRoid Studio, Unreal, Meshy or any other tool.

## Not done / not tested
- Shadow pass: the shader was checked on screen (LB_KITVIEW=9) but the shadow map could not be created on the
  software renderer this was built on, so kit characters casting and receiving shadows is untested.
- Android / GLES: untested.
- Real graphics cards: untested (drawn in software only).
- No forearm twist and no joint volume correction (the sculpted skin has both); hips can pinch in deep crouches.
- One level of detail; no distance switching.
- No long sleeves, collar, kurta, shawl or vest on kit bodies.
