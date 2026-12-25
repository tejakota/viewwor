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
- A man lying across the way is stepped over, by the player and by the others: a foot is set close to him, the other
  goes over with the sole clear of him and comes down on the far side, the hips coming down as far as the long step
  needs. Where he is too wide (spread arms) the walker bears to the nearest place he can be stepped over; where there
  is none, or no room to land, he goes round. A runner checks his speed to do it.
- A body turns at two full turns a second at most.
- A man knocked out goes limp: seventeen points of mass joined by his bones, each joint with its range, moved only
  by gravity, the speed he had and the blow; they meet the floor, crates and other men. He never gains energy from
  his own joints. (`src/Fighters/Ragdoll.cs`)

**Feet**

- A foot that is on the floor stays on its spot, in the world, while the body moves over it. It leaves when the
  animation lifts it, or when the leg can no longer hold it - then it steps: lifted, carried, put down on a spot
  that is fixed before it lands.
- A foot does not travel over the floor while it is on it, whatever moves the body: it is held where it stands, its
  heel comes up when the leg is at full stretch, and past that it is lifted and steps.
- One foot carries him: a standing foot does not start a step while the other is in the air (below 2.5 m/s).
- A foot in the air has inertia: it changes speed no faster than a leg can, and the last degrees of a straightening
  knee come slowly.
- A foot is not put down on another man's foot, or in a man on the floor.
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
- A blow lands with whichever part of the fist and forearm, or foot and shin, meets him first, on whatever of him is in
  its way - a raised guard too.
- The end of every arm and free leg is led from where it was drawn a step ago toward where the movement wants it, no
  faster than a limb moves, and stops at or slides along what is in its way. The blow's clock waits for a limb that
  is at its speed. (`src/Fighters/LimbGuard.cs`)
- Arms do not push whole bodies about.
- What is drawn is the step's result exactly: nothing is solved again while drawing.

## Measured

"Before" is the engine with `LB_PHYS=0`; "now" is the default. Both on the same build and the same scenes.

### Walking, on his own (`./run lab gait`, `./run lab moves`)

| | before | now |
|---|---|---|
| Footwork, walk, jog, run (10 gaits): feet sliding, of the steps a foot is on the floor | 7.1 % | under 0.1 % |
| ... slid per second | 15.6 cm | under 0.1 cm |
| ... leg shakes per second | 0.02 | 0.06 |
| 14 manoeuvres (starts, stops, ramps, circles, zigzag, turns on the spot): feet sliding | 8.4 % | 0.1 % |
| ... slid per second | 24.8 cm | 0.5 cm |
| ... leg shakes per second | 0.07 | 0.05 |

### Blows on a standing man (`./run lab bench`, `hits`, `far`, `dodges`)

| | before | now |
|---|---|---|
| The hero's ten blows: landed | 9 | 10 |
| ... gap between limb and skin when counted, mean / worst | 12.0 / 24.8 cm | 1.2 / 4.3 cm |
| ... fastest the striking limb is drawn: cross (limit: 12 m/s for a fist) | 29.0 m/s | 11.1 m/s |
| ... roundhouse (limit: 18 m/s for a foot) | 85.7 m/s | 13.0 m/s |
| ... uppercut | 31.2 m/s | 11.2 m/s |
| Enemies' blows on the hero: feet sliding (both men) | 8.6 % | 0.1 % |
| The same, stepping in from 1.6 m further out | 4.7 % | 0.1 % |
| The hero's five defences: feet sliding | 21.7 % | 0.2 % |

### Bodies (`./run lab bench`)

| | before | now |
|---|---|---|
| Running at 6.3 m/s into a standing man of the same mass | runner 6.3 m/s, he 0.0: nothing happens | both at 2.9 m/s 0.05 s later, he stumbles back; momentum 428 kg m/s before, 396 after (the runner brakes) |
| Walking across, running across, walking along a man on the floor | walked through him, 3 of 3 | stepped over him twice, went round him once; through him never |

### 24 autoplayed fights (school yard and warehouse, seeds 11-22, 40 s each)

Both columns are the same 24 seeds on the same build. A fight does not repeat across builds, and one fight differs from the
next, so a single fight can be a good deal better or worse than these averages.

| | before | now |
|---|---|---|
| Feet sliding, of the steps a foot is on the floor | 48.5 % | 0.5 % |
| Slid per fighter per second | 115 cm | 2.0 cm |
| Leg shakes per fighter per second, average / worst fight | 3.85 | 0.51 / 0.72 |
| Neither foot near the floor at under 2 m/s, of steps | 2.9 % | 5.0 % |
| Blows counted | 984 | 749 |
| ... of them with the limb still short of the skin | 163 | 5 |
| ... gap to the skin when counted, mean / worst | 8.4 / 67.6 cm | 1.2 / 19.9 cm |
| Blows that missed a man still in front | 127 | 130 |
| Knock-outs | 154 | 148 |
| Damage the player takes, per fight | 35 | 38 |
| Striking limb faster than the limit, of its steps: hero / others | 22.4 % / 12.5 % | 0 % / under 0.1 % |
| Body accelerating harder than its grip allows, of steps | 13.6 % | 6.3 % |
| Furthest a standing man is moved in one step | 229 cm | 11.9 cm |
| ... a falling man | not taken | 22 cm |
| A limb more than 3 cm under another standing man's skin, of frames | 0.1 % | 2.0 % |
| Any two parts of two men (standing, falling or lying) more than 6 cm into each other, of frames | 0.4 % | 5.5 % |

How a slide is counted changed with this version: a foot that was in the air a step ago and is on the floor now has
landed, and that step is no longer a slide. The same rule is used for both columns. Counted the old way
(`LB_SLIDESTRICT=1`) two fights give 1.3 % now against 49.6 % before.

Blows take the time a limb needs and land only where they touch, so there are fewer of them; what each does was
retuned to match (`Phys.HeroBlow`, `Phys.GangBlow`) and the fight's pace is what it was.

The last two rows are higher than before because men now fight at touching distance: before, one blow in six
landed without touching and bodies were jumped apart. What is left are grazes of a step or two - a foot
passing a foot, a forearm across a chest, a man falling against the one who hit him - and now and then a limp hand
lying on a chest, which counts for as long as it lies there (one of the 24 fights has 22 % for that reason).

## What it does not model

- **One body type.** Mass, reach and limits are an adult man's, scaled; a child-sized or very heavy character is
  that body scaled, not a different one.
- **A man who will get up does not go limp.** He falls as a conscious man does, and gets up from a captured pose.
- **Game rules are not physics.** Health, balance, stun times and damage are numbers chosen for play.
