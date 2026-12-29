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
| `cli` | the command line, no window: `new`, `check`, `inspect`, `list`, `schema`, `doctor`, `build` | every game in `games/` checks clean with `--strict`; a game.json of 13 mistakes (`tests/games/broken`) has each one found and named; a sample character's skeleton is tied to the engine's bones; a game made by `new` from each template checks clean, and the C# `new --code` writes builds and loads |
| `samples` | the games in `games/` played to their end by the autopilot: the walk and the duel of `duel`, the yard of `trail` (with `--ghost`), `holdout`'s five waves, and a guard staring at the hero (`tests/games/caught`) | each ends as its rules say: clues collected and the marker reached; the one man beaten; evidence found and the gate reached with no guard down; defeat with the reason "caught"; every wave the code sent in beaten, and no exception from the game's code |

The labs and the bench are repeatable: the same build gives the same numbers every time, on this machine and on
CI's. A fight is repeatable only on the same build and the same machine (the seed fixes the random numbers, but any
change to the code, or a maths library that rounds differently, changes what happens next), so fights are held to
wide limits and compared as an average over several.

## What the numbers mean

- **Sliding.** A foot is *on the floor* in a step when its sole is within 0.5 cm of it and its leg carries weight. It
  (A foot that was in the air a step ago has just landed: that step is not counted, unless `LB_SLIDESTRICT=1`.) It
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
- **Any parts into each other.** The deepest overlap between any two men, the falling and the lying included, with every
  body part as a row of balls and a hand as a fist.
- **Feet off the floor.** The share of steps at under 2 m/s with neither sole within 1.5 cm of the floor. Kept so that
  sliding cannot be "fixed" by lifting feet.
- **Limp bodies.** How far a bone is stretched, and how far a joint is drawn from where the limp body has it, at worst.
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
| `LB_SLIDELOG=<file>` | write every slide, every leg shake and every step with no foot down to a file |
| `LB_TRACEWHO=<name>`, `LB_TRACET=<from>,<to>` | with `LB_FEETTRACE` set: one fighter's feet in a fight |
| `LB_LIMBTRACE=<name>`, `LB_LIMBT0`, `LB_LIMBT1`, `LB_LIMBALL=1` | what leads or stops his limbs, step by step |
| `LB_PLANTLOG=<name>`, `LB_OVERTRACE=1`, `LB_RAGTRACE=1`, `LB_OVPAIRS=1` | the footwork's plan; stepping over; limp bodies; which parts overlap |
| `LB_LIMBGUARD=0`, `LB_NOSLIP=0`, `LB_LEGINERTIA=0`, `LB_ONEFOOT=0`, `LB_STEPOVER=0`, `LB_RAGDOLL=0`, `LB_TURNLIMIT=0`, `LB_OFFFEET=0`, `LB_POSELAST=0`, `LB_RUNBLOWS=0`, `LB_PACELOOP=0`, `LB_LIMBLANDS=0`, `LB_DRAWSOLVED=0`, `LB_SOFTKNEE=0` | the same, for the rules of this version |
| `LB_HOLDONSKIN=0`, `LB_STRICTCONTACT=0`, `LB_STEADYPUSH=0`, `LB_ARMSHOVE=1`, `LB_NOSKINSTOP=1`, `LB_NOLIMBSTOP=1`, `LB_HOLDKICK=0` | switch one rule of the physics off, to see what it does |

## What the checks do not cover

- Anything that needs eyes: whether a move *looks* right. The audit measures feet, joints, contact and momentum; it
  does not judge a pose. Film a scene (`./run film`) and look.
- Real graphics hardware, phones, frame rate. CI draws in software.
- Sound.
- Whether a game is fair or fun. `samples` shows that each sample game *can* be finished and ends as its rules
  say; it is played by an autopilot that walks straight at what it wants. The stealth yard is walked with `--ghost`
  (guards never grow sure), so what is tested of the guards is one fixture - a guard looking straight at the hero
  catches him - not their routes, their timing or how hard the yard is to cross.
- A game's code on any machine but CI's Linux, and at all on Android.
