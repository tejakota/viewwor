# Testing the engine

    ./run test            everything CI runs (one to two minutes)
    ./run test quick      the walking and manoeuvre labs only (20 seconds)
    ./run test bench      one check by name: gait moves hits far dodges bench fights game arcade

`./run test` builds the engine and runs `tests/check_engine.py`: scripted scenes, played without a window, measured
by the engine's own audit and held to limits. It prints a table of every measured value beside its limit and exits
non-zero if any is over. The same command runs in CI on every push (`.github/workflows/ci.yml`); there the table is
also on the run's summary page and the full reports are kept as an artifact.

On a machine without a display (a server, CI) the engine draws into a virtual one: `xvfb` must be installed.

## What is run

| check | scene | what must hold |
|---|---|---|
| `gait` | one man walking and running on his own: footwork in guard forward, back and sideways; walk at 0.7 and 1.4 m/s; jog at 3; run at 5 | feet do not slide, legs do not shake |
| `moves` | 14 manoeuvres: starts and stops, speed ramps, circles, zigzags, turns on the spot, guard to free running and back | the same |
| `hits` | every blow of the enemies thrown at the hero from striking distance | the same, for both men |
| `far` | the same blows started 1.6 m further out (a step-in first) | the same |
| `dodges` | the hero's five defences against incoming blows | the same |
| `bench` | the hero's ten blows on a standing man; walking and running across and along a man on the floor; running into a standing man; being kicked back over a man on the floor | every blow lands with the fist or foot on the skin; momentum is kept through the collision; nobody walks through a body |
| `fights` | two autoplayed fights (school yard, warehouse), 40 s each, fixed random seed | wide limits: sliding, shaking, the furthest a body moves in one step |
| `game` | `games/starter` loaded from its `game.json` and **drawn** for three seconds | it loads, draws and writes its pictures |
| `arcade` | a fight with `LB_PHYS=0` | the engine as it was before the physics work still runs |

The labs and the bench are repeatable: the same build gives the same numbers every time, on this machine and on
CI's. A fight is repeatable only on the same build and the same machine (the seed fixes the random numbers, but any
change to the code, or a maths library that rounds differently, changes what happens next), so fights are held to
wide limits and compared as an average over several.

## What the numbers mean

- **Sliding.** A foot is *on the floor* in a step when its sole is within 0.5 cm of it and its leg carries weight. It
  is *sliding* in that step when the slowest point of the sole moves faster than 0.3 m/s over the ground. Reported
  as the share of on-floor steps that slide, and as centimetres slid per fighter per second.
- **Leg shake.** A knee, thigh or ankle that goes one way, back, and the first way again in three consecutive
  steps (1/60 s each) - by more than 2.5 degrees each time for a knee, about 2 degrees for a thigh, 1.5 cm for an
  ankle. Per fighter per second. This counts small wiggles too: a 3-degree flutter near a straight knee counts the
  same as a 40-degree jump.
- **Gap.** When a blow is counted, the distance between the striking fist or foot, as drawn in that frame, and the
  nearest skin of the man it is counted against. "Counted from a distance": further than the limb travels in one
  step plus 2 cm.
- **Limb speed.** The striking fist's or foot's speed as drawn, against the fastest measured for trained fighters
  (12 m/s for a fist, 18 m/s for a foot); the share of its steps above that.
- **Under the skin.** The share of frames in which some part of one man's limb is more than 3 cm inside another
  standing man's body (the bodies' collision shapes, the same ones the contact code uses).
- **Jump.** The furthest any body's position moves in a single step, and which part of the step moved it.
- **Inertia.** The share of steps in which a body's acceleration, taken over a tenth of a second and leaving out
  the steps in which it is struck, is more than its shoes' grip on the floor can give it (0.9 g).

## Measuring by hand

    ./run lab gait                 # prints the totals; the full report is out/lab_gait/log.txt
    ./run lab bench
    ./run fight 1 40 11            # arena, seconds, seed -> out/fight_1_11/log.txt   (NODRAW=1 ./run fight ... : no window, faster)
    ./run film 1 20 fight.mp4      # the same fight, recorded (needs ffmpeg)

Switches (environment variables) that the audit and the labs understand:

| | |
|---|---|
| `LB_ENGINELOG=1` | write the audit report (`log.txt` in the run's folder) |
| `LB_NODRAW=1` | simulate without drawing: the same numbers, many times faster |
| `LB_SEED=n` | fix the random sequence of a fight |
| `LB_OVERLAP=1` | also measure limbs under the skin and bodies inside each other |
| `LB_FEETDETAIL=1` | break the sliding down by state, blow and body speed |
| `LB_FEETTRACE="<scene>"` | write every step of the feet in that lab scene to `/tmp/feettrace.txt` (`"@<scene>"`: the hero's) |
| `LB_PHYS=0` or `--arcade` | the engine as it was: none of `src/Core/Phys.cs` |
| `LB_HOLDONSKIN=0`, `LB_STRICTCONTACT=0`, `LB_STEADYPUSH=0`, `LB_ARMSHOVE=1`, `LB_NOSKINSTOP=1`, `LB_NOLIMBSTOP=1`, `LB_HOLDKICK=0` | switch one rule of the physics off, to see what it does |

## What the checks do not cover

- Anything that needs eyes: whether a move *looks* right. The audit measures feet, joints, contact and momentum; it
  does not judge a pose. Film a scene (`./run film`) and look.
- Real graphics hardware, phones, frame rate. CI draws in software.
- Sound.
