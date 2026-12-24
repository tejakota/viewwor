# The physics: what the engine holds itself to, and how close it gets

The engine animates bodies with captured motion and procedural poses, then makes the result obey a small set of
physical rules. `src/Core/Phys.cs` holds the constants and the switches; `LB_PHYS=0` (or `--arcade`) turns all of
it off and gives the engine as it was before this work, which is what the "before" columns below are measured on.

Every number on this page comes from the engine's own audit (`docs/TESTING.md` says what each one means) on
scripted scenes anyone can rerun: `./run lab <name>`, `./run fight <arena> <seconds> <seed>`.

## The rules

**Bodies**

- A body has mass (68 kg for an adult) and is moved by its feet: it speeds up, slows down and turns no faster
  than its shoes grip the floor (0.9 g). A lunge and a dodge are pushed off the floor the same way.
- A body that is knocked slides to rest under friction: 0.6 g braced on both feet, 0.4 g stumbling, 0.45 g lying.
- Two standing bodies that meet share their momentum by their masses, without bounce. A man carried faster than
  0.6 m/s by it stumbles; faster than 1.6 m/s with his balance gone, he falls.
- A man who runs into a standing man is stopped by him after that collision, instead of pushing him along.
- A fall is a pendulum about the feet (the body as a rod, its knees giving way); the blow's momentum sets how fast
  it starts. A falling man who is pushed carries on from where he is.
- Bodies do not pass through each other, through crates or through walls. One that ends up inside something is
  moved out at walking pace (3.5 m/s from a body, 5 m/s from a crate), not jumped out.
- A man on the floor is in the way like a low wall: the player slides along him, the others go round, and at a
  run the feet are caught - a stumble.

**Feet**

- A foot that is on the floor stays on its spot, in the world, while the body moves over it. It leaves when the
  animation lifts it, or when the leg can no longer hold it - then it steps: lifted, carried, put down on a spot
  that is fixed before it lands.
- The body's height is decided once per step. When a leg cannot reach its foot the hips come down for it; in a run
  there is a flight phase with no foot down.
- A foot is put down at the height it was drawn at and finishes coming down only as fast as its leg can follow.
- No part of a sole goes under the floor; an ankle bends only as far as an ankle does.

**Blows**

- Each blow is played at the speed measured for it (jab and uppercut 6.1 m/s at contact, cross and hook 7.7 m/s,
  kicks 7 to 9.5 m/s), and the target gains the momentum that fist or foot delivers; the attacker gives up what
  his planted feet do not take.
- A body too far away to be hit is stepped up to first - at the grip's rate - while the blow waits cocked.
- From 40 % of the wind-up the fist or foot is steered to where the skin will be. In the blow's active window it
  goes to that skin and stays on it: the body stops it. It is never drawn inside a body.
- A blow is counted when the fist or foot, as drawn, is on the skin (within 3.5 cm), or arriving there within the
  step. One that ends short has missed.
- Arms give way when another body is in them; arms do not push whole bodies about.

## Measured

"Before" is the engine with `LB_PHYS=0`; "now" is the default. Both on the same build and the same scenes.

### Walking, on his own (`./run lab gait`, `./run lab moves`)

| | before | now |
|---|---|---|
| Footwork, walk, jog, run (10 gaits): feet sliding, of the steps a foot is on the floor | 7.1 % | 0.2 % |
| ... slid per second | 18.8 cm | 0.3 cm |
| ... leg shakes per second | 0.02 | 0.01 |
| 14 manoeuvres (starts, stops, ramps, circles, zigzag, turns on the spot): feet sliding | 8.5 % | 0.5 % |
| ... slid per second | 30.2 cm | 1.1 cm |
| ... leg shakes per second | 0.06 | 0.07 |

### Blows on a standing man (`./run lab bench`, `hits`, `far`, `dodges`)

| | before | now |
|---|---|---|
| The hero's ten blows: landed | 9 | 10 |
| ... gap between fist or foot and skin when counted, mean / worst | 12.0 / 24.8 cm | 1.0 / 3.1 cm |
| ... fastest the striking limb is drawn: cross (limit: 12 m/s for a fist) | 29.0 m/s | 12.8 m/s |
| ... roundhouse (limit: 18 m/s for a foot) | 85.7 m/s | 13.0 m/s |
| ... uppercut | 31.2 m/s | 23.8 m/s |
| Enemies' blows on the hero: feet sliding (both men) | 8.9 % | 0.3 % |
| The same, stepping in from 1.6 m further out | 4.9 % | 0.2 % |
| The hero's five defences: feet sliding | 22.0 % | 0.9 % |

### Bodies (`./run lab bench`)

| | before | now |
|---|---|---|
| Running at 6.3 m/s into a standing man of the same mass | runner 6.3 m/s, he 0.0: nothing happens | both at 2.9 m/s 0.05 s later, he stumbles back; momentum 428 kg m/s before, 396 after (the runner brakes) |
| Walking across, running across, walking along a man on the floor | walked through him, 3 of 3 | stayed off him, 3 of 3 |

### Six autoplayed fights (school yard and warehouse, seeds 11-13, 40 s each)

A fight cannot be repeated across builds, so these are sums over six fights; from one set of six to another the
sliding figure moves by a point or two for the same engine.

| | before | now |
|---|---|---|
| Feet sliding, of the steps a foot is on the floor | 49.1 % | 6.9 % |
| Slid per fighter per second | 138.4 cm | 29.3 cm |
| Leg shakes per fighter per second | 3.56 | 1.29 |
| Blows counted | 247 | 214 |
| ... of them with the limb still short of the skin | 44 | 1 |
| ... gap to the skin when counted, mean / worst | 8.0 / 32.0 cm | 1.8 / 10.1 cm |
| Blows that missed a man still in front | 45 | 35 |
| Knock-outs | 38 | 27 |
| Striking limb faster than the limit, of its steps: hero / others | 21.3 % / 11.4 % | 4.8 % / 3.7 % |
| Body accelerating harder than its grip allows, of steps | 13.0 % | 6.3 % |
| Furthest a body is moved in one step | 71.1 cm | 13.6 cm |
| A limb more than 3 cm under another man's skin, of frames | 0.1 % | 5.1 % |

The last row is worse than before, and the reason is the row above the blows: before, blows were counted from
8 cm away on average and limbs were moved in single frames, so limbs seldom reached a body at all. Now they reach
it, and what stops them is not yet complete (below).

## What is still not right

Listed so that nobody finds them out the hard way.

- **Feet still slide in fights: about 7 to 9 % of the steps a foot is on the floor** (6.9 % in the six
  fights above, up to 9.5 % in other sets of six; 49 % before; 0.2 % for a man walking on his own). It happens in blows thrown with the body travelling, in the step-in before a blow, in
  dodges, when a man is hit while moving, and when a standing man is pushed by another. The feet are right when one
  body moves by itself; they are not yet right when something else moves it.
- **Legs still shake in fights: about 1.3 times per fighter per second** (3.6 before; 0.01 walking alone),
  mostly in blows, dodges and hit reactions. The count includes 3-degree flutters as well as visible jerks.
- **Limbs go into bodies: a limb is more than 3 cm under another man's skin in about 5.1 % of frames**, more
  than 6 cm in 3.0 %, at worst 25.8 cm. The striking fist or foot is kept out; the rest of the arm, the
  other arm and the legs in a clinch are not always.
- **Striking limbs are still too fast in some steps**: 4.8 % of the hero's and 3.7 % of the others'
  striking-limb steps are above the limit, with single steps far above it when a blow is let go of after a miss.
  The uppercut, the cross and the jump kick each have steps over the limit on the bench too.
- **A blow that ends a few centimetres short is a miss** where it used to be counted: 35 misses in six
  fights (45 before, when blows were also aimed worse). Knock-outs come slower than before (27 against 38 in
  six fights); the game's balance was not retuned.
- **Bodies can still be moved 10 to 20 cm in a single step** when several things push them at once (13.6 cm
  at worst in these fights; 71 cm before).
- **Nobody steps over a man on the floor.** They are stopped by him and go round.
- **No ragdoll.** A fall is one pendulum followed by a captured landing; a man does not fold over a crate or pile
  onto another.
- **One body type.** Mass, reach and limits are an adult man's, scaled; a child-sized or very heavy character is
  that body scaled, not a different one.
- **Game rules are not physics.** Health, balance, stun times and damage are numbers chosen for play.
