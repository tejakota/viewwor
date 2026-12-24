# Character Kit: rigged, morphable people for any game or animation

The kit has six ready characters: a man (30), a woman (30), a boy (14), a girl (12), and two 6-year-olds, a boy and a girl. Each one is:

- **Rigged** on a standard humanoid skeleton. Bones have Mixamo names (`mixamorig:Hips`, `mixamorig:LeftForeArm`, ... `mixamorig:LeftHandIndex3`), plus `Jaw` and the two eyes. The bind pose is a T-pose, with the collarbones raised about 12° as a real shoulder girdle is when the arms are out level. Of the first 90° of raising an arm sideways, about 60° happens at the shoulder joint and about 30° at the shoulder blade, roughly half of that from the collarbone lifting. So when an animation lowers the arms, the shoulders return to their natural shape instead of sagging.
- **Skinned** with MakeHuman's own skin weights. The mesh is one piece with recolourable materials.
- **Morphable**, with about 466 blendshapes:
  - 395 face and body feature shapes;
  - 59 facial expression units;
  - 12 ready-made expressions and visemes.

All the blendshapes are on one mesh, so they mix freely. Body and clothes always move together.

| File | What it is | For |
|---|---|---|
| `<name>/<name>.glb` | mesh, skeleton, skin weights, every blendshape, texture | Godot, three.js / Babylon, Unity (glTFast), Unreal (glTF importer), Blender |
| `<name>/<name>.fbx` | the same as FBX, texture embedded | Unity, Unreal, Maya, 3ds Max, Cinema 4D |
| `<name>/<name>.blend` | the same, ready to animate in Blender; elbows and knees limited to their real range | Blender 4.x |
| `<name>/<name>_albedo.png` | skin and eye texture: brows, lips, hairline, iris | |
| `<name>/<name>_joints.json` | rest joints, and how each body shape moves them | re-fitting the bones (below) |
| `features.json` | every blendshape: key, label, group, which characters have it | building sliders / UI |
| `previews/` | line-up, expressions, face and body features, Mixamo clips on the kit | |
| `tools/` | the generator, presets, retarget and refit scripts, MakeHuman data | making new characters |

![line-up](previews/lineup_front.png)

## The characters

| Name | Sex | Age | Height | Source of the height |
|---|---|---|---|---|
| man | male | 30 | 164.9 cm | NCD-RisC: mean adult height, Indian men born 1996 |
| woman | female | 30 | 152.6 cm | NCD-RisC: Indian women born 1996 |
| boy | male | 14 | 160.6 cm | IAP-2015-based Indian growth reference |
| girl | female | 12 | 148.7 cm | IAP-2015-based Indian growth reference |
| kid_boy | male | 6 | 114.6 cm | IAP-2015-based Indian growth reference |
| kid_girl | female | 6 | 113.3 cm | IAP-2015-based Indian growth reference |

How the bodies were set:

- **Morphing.** Sex and age use MakeHuman's measured macro targets, combined exactly as MakeHuman combines them. Height is reached with MakeHuman's own height morph.
- **Shoulders and hips.** The women's shoulder-to-hip breadth ratio is brought to about 0.90 of the men's, which matches published anthropometry. The 12-year-old gets half of that correction, and the 6-year-olds get none.
- **The woman's bust.** It is set by the bra-sizing measure. EN 13402 defines cup = bust girth − underbust girth, and a B cup is 14–16 cm. 34B is the size most often cited as the most common in India, so the bust is solved to 15 cm (bust 82.5 cm, underbust 67.4 cm).
- **Children.** They have their age's MakeHuman proportions, and nothing more.

Each character has hair (short, bun or ponytail), a top, trousers or a knee-length skirt, and shoes. Skin that clothes always cover is removed, so it can never poke through.

## Blendshapes

| Prefix | What | How many |
|---|---|---|
| `FACE_` | head shape and size, forehead, brows, eyes, nose (size, shape, details), mouth and lips, chin, cheeks, ears, neck | ~250 |
| `BODY_` | torso, chest, waist, stomach, hips, pelvis, buttocks, shoulders, arms, hands, legs, feet, girths, body types (apple, hourglass, V-shape...), weight ±, muscle ±, breast size ± (female) | ~150 |
| `EXPR_` units | `LeftBrowDown`, `RightInnerBrowUp`, `NoseWrinkler`, `LeftUpperLidClosed`, `LeftEyeturnLeft`, `LeftCheekUp`, `JawDrop`, `LipsKiss`, `MouthLeftPullUp`, `TongueOut`... (MakeHuman's 59 face pose units, close to FACS) | 59 |
| `EXPR_` ready-made | `Smile`, `Frown`, `Angry`, `Surprised`, `Sad`, `Pain`, `Blink`, `Viseme_AA`, `Viseme_EE`, `Viseme_OO`, `Viseme_FV`, `Viseme_MBP` | 12 |

How the shapes work:

- **Features.** These are MakeHuman's own modelling targets. Left/right pairs are merged into one symmetric shape. Most come as `-decr` / `-incr` pairs, so use one or the other.
- **Expressions.** These are MakeHuman's face pose units, skinned with its 60 face bones, so the lids close over the eyeballs, the jaw opens with the teeth and tongue, and the eyes turn in their sockets.
- **Values.** Every shape is a 0..1 slider.

![expressions](previews/expressions.png)
![face features](previews/face_features.png)
![body features](previews/body_features.png)

## Animating

The rig is a plain humanoid in a T-pose with standard names, so animation tools map it automatically:

- **Unity:** import the FBX, then Rig → Animation Type **Humanoid**. Every humanoid clip (Mixamo, Asset Store, mocap) plays on it. Blendshapes appear on the SkinnedMeshRenderer.
- **Unreal:** import the FBX as a Skeletal Mesh. Use an **IK Retargeter** from the Mannequin or a Mixamo skeleton. Blendshapes become Morph Targets.
- **Godot 4:** import the `.glb`. In the import dock, use the Skeleton3D's **BoneMap** with `SkeletonProfileHumanoid`; the names auto-map. Blendshapes become blend shapes on the MeshInstance3D.
- **three.js / Babylon:** load the `.glb`. `mesh.morphTargetDictionary` holds the shape names, and the skeleton drives `SkinnedMesh`.
- **Blender:** open the `.blend`. The forearms and shins carry Limit Rotation constraints, so an elbow or knee can only bend the way a real one does. To put a Mixamo clip on any character:

  ```
  blender -b --python tools/retarget_mixamo.py -- woman/woman.glb Walking.fbx woman_walk.glb [--in-place]
  ```

  It works across sizes; the previews show a man's walk on the 6-year-old. The hips' travel is scaled by hip height.

  **Arms.** Mixamo's skeletons rest with the elbows bent about 40 degrees, while the kit's arms are straight. A plain copy of each bone's turn away from its own rest pose would leave the kit's elbows about 40 degrees less bent than the source's, so a walking arm would bend backwards. So the upper arm, forearm and hand are first swung onto the source's rest direction: they point exactly where the source's point (the script reports the largest difference, 0.00 degrees on the clips tested).

  **Everything else** (pelvis, spine, neck, collarbones, legs, feet) copies the turn away from its own rest pose. The two skeletons place these bones differently: Mixamo's collarbone bone rests 20° below horizontal and the kit's about level; its pelvis bone is 15° off and its foot bone 16° off. Copying their directions outright dropped the shoulders about 25° into a steep slope, tilted the pelvis, pushed the neck forward and tipped the feet.

  **Contacts.** The source actor has other proportions, so a hand resting on the actor's knee would end up inside a thicker or higher knee. Each frame, the script tests the forearms, hands and fingers against the rest of the body and clothes, and against the floor. The body is measured once at rest, per bone, as an outer radius round the bone's axis at each height and angle, which makes a closed solid that moves with its bone. Where an arm is inside, the upper arm turns about the shoulder just enough to bring it out, with a 4 mm gap. The way out is chosen as the one needing the least movement, keeping to the previous frame's way so it stays smooth; the elbow keeps its animated bend. Corrections ease in and out over a few frames. The script reports the depth before and after: on the clips tested, up to 122 mm before (a crouch with the forearm on the knee) and 0 mm after. Add `--no-contacts` for a plain copy.

  Fingers are handled differently. The script measures each joint's curl in the animation and curls the kit's finger toward its own palm by that much, within real ranges: knuckle 90°, middle joint 105°, end joint 80°. In a closed hand the thumb folds over the fingers. How far each finger may close is found on each character's own hand: the script curls the finger until its tip reaches the palm's skin. A finger can rest on the palm but never sink into it. With the full angles the tips went inside the hand, and the fingers looked cut off. Mixamo can rig a hand with only three fingers, as in the clips here; then the middle and little fingers copy their neighbours. Without this the hands came out as claws.

![walk](previews/mixamo_walk_on_kid_boy.png)
![crouch: the forearm rests on the knee, never in it](previews/crouch_contacts_man.png)

## Body shapes and the skeleton

Face shapes and expressions never move joints. Some body shapes do: a longer neck, wider hips, a taller torso. A game engine cannot move bones from a blendshape, so for a character you will animate with such shapes:

```
blender -b --python tools/refit_skeleton.py -- man/man.blend man/man_joints.json tall_neck_man.fbx FACE_neck-scale-vert-incr=1 BODY_weight-incr=0.5
```

This bakes the shapes into the mesh and moves the bones to the new joint positions; the expressions stay live. Engine programmers can do the same at runtime from `<name>_joints.json`, which lists, for each shape, how far it moves each bone's head and tail.

## Making new characters

`tools/build_kit.py` builds any character from a preset: sex, age in years, height, weight, muscle, bust, hair, bottom, colours, and any feature shapes baked in.

```
blender -b --disable-autoexec --python tools/build_kit.py -- tools/makehuman tools/presets.json out/ [name ...]
```

Add your own entry to `presets.json`, for example:

```json
{"name": "old_man", "gender": 1, "years": 68, "height": 1.62, "weight": 0.6, "hair": "short", "bottom": "trousers",
 "skin": [0.5,0.33,0.24], "top": [0.9,0.9,0.85], "pants": [0.3,0.25,0.2], "shoes": [0.1,0.08,0.06],
 "features": {"FACE_nose-scale-horiz-incr": 0.4, "BODY_stomach-pregnant-incr": 0.3}}
```

Bones are re-fitted to whatever is baked in.

## Licences

| Part | Licence |
|---|---|
| The MakeHuman data used | CC0 (`tools/makehuman/LICENSE_makehuman.txt`). MakeHuman claims nothing over output made with it. |
| The generated characters | Yours to use in any project, commercial or not |

The data used is the MakeHuman hm08 base mesh, the targets, the default skeleton and skin weights, and the face pose units. Mixamo clips are not included; download them from Mixamo under Adobe's terms.

## Known limits

- **Hair:** the hair is a simple sculpted cap, not strands or cards.
- **Clothes:** the clothes are one fitted layer, not simulated cloth.
  - **How the top is cut:** it is cut from the fitted suit along smooth lines: a level hem, sleeves square to the arm, and a crew neck. The neckline runs at the back just below the C7 vertebra, at the sides over the point where neck meets shoulder, and in front 1.5 cm above the notch at the top of the breastbone. Worn with a skirt, the top is tucked in.
  - **Men's and boys' tops:** these hang from the front of the chest and span the groove down the middle, instead of shrink-wrapping the chest muscles (shrink-wrapped, the chest read as a bust).
  - **Cloth weights:** the cloth's skin weights are smoothed across each garment, so a hem does not scallop when the legs swing.
  - **Hidden skin:** skin hidden under clothes or shoes is removed, except a margin at every opening.
  - **What remains:** in a deep crouch or a high kick the raised thigh still pushes the trousers through the top's hem by up to about 3 cm, where real cloth would ride up over the thigh.
- **Body shapes on a moving skeleton:** proportion-changing body shapes need the refit step above.
- **Texture:** only skin and eyes are textured. The skin has no detail texture, but the body keeps MakeHuman-compatible geometry, so MakeHuman's CC0 skins can be adapted.
