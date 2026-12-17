# Prop Hunt

## Table of contents

- [Overview](#overview)
- [Demo](#demo)
  - [Gameplay](#gameplay)
  - [AI](#ai)
- [How to play](#how-to-play)
  - [Starting a round](#starting-a-round)
  - [Round rules](#round-rules)
  - [Playing as a hunter](#playing-as-a-hunter)
  - [Playing as a prop](#playing-as-a-prop)
  - [Grenades](#grenades)
  - [Controls](#controls)
- [The AI](#the-ai)
  - [Watching the AI play: Run Demo](#watching-the-ai-play-run-demo)
  - [The hunters (2 bots: Tracker and Sweeper)](#the-hunters-2-bots-tracker-and-sweeper)
    - [Perception](#perception)
    - [State machine](#state-machine)
    - [Memory and cooperation](#memory-and-cooperation)
    - [Anomaly detection](#anomaly-detection)
    - [Roles](#roles)
    - [Imperfect shooting](#imperfect-shooting)
  - [The props (hidden bots)](#the-props-hidden-bots)

## Overview

Prop Hunt is a 3D hide-and-seek game built in Unity 6 (URP). Two teams face off in each round. Props disguise themselves as ordinary scenery objects and hide in the map. Hunters search the area and shoot anything they suspect. Hunters lose HP when they shoot real scenery, so they can't just fire at everything.

The game has two modes:

- **Solo (offline):** you play one role and bots play the others. There are 2 hunter bots (the Tracker and the Sweeper) and a team of hider bots (the props).
- **Multiplayer (online):** players host or join a game over Relay, and the bots are disabled. The AI described below only runs offline.

The bots are designed to play by the same rules as the player, not to cheat. They don't know where the props are. A hunter only has what it can perceive: sight (a limited cone), hearing (footsteps, doors, shots and taunts) and what it remembers. A hider chooses its disguise and hiding spot from the same scene. This makes the AI readable and fair: you can often work out why a bot did something.

A round has two phases. Props get a short head start to pick an object and hide, then the hunters are released. The round ends when every prop has been eliminated or when time runs out. Bot behavior scales with a difficulty level (Easy, Normal, Hard), which changes about sixteen parameters such as vision range, reaction time and shooting accuracy.

## Demo

### Gameplay

Playing as a prop against the AI hunters: pick an object, hide, and survive the hunt.

[![Gameplay demo: click to watch the video](docs/media/demo-gameplay.jpg)](docs/media/demo-gameplay.mp4)

[Watch the gameplay video](docs/media/demo-gameplay.mp4) (34 s)

### AI

The Run Demo mode seen from above, with the AI debug overlay: the state of every bot, and the minimap showing the area the hunters have searched in green.

[![AI demo: click to watch the video](docs/media/demo-ai.jpg)](docs/media/demo-ai.mp4)

[Watch the AI video](docs/media/demo-ai.mp4) (1 min). See [Watching the AI play: Run Demo](#watching-the-ai-play-run-demo) to run it yourself.

## How to play

### Starting a round

1. Launch the game from the Boot scene. The main menu leads to the game map.
2. **Solo:** pick your role on the role screen, with **1** (or the gamepad X button) for **Hunter** and **2** (or Y) for **Hider**. Choose the AI difficulty (Easy, Normal or Hard) on the same screen.
3. **Online:** one player hosts and shares the join code, the others join with it. The host starts the round with **Enter**, and the hunter is picked at random.
4. After a round, press **E** to play again (the host does this online). In solo, **R** takes you back to the role screen to change role.

If the cursor is hidden and you can't click a button, press **Tab** to toggle mouse look.

### Round rules

- **Hiding phase (20 s):** the props pick an object and hide. The hunter can't shoot yet.
- **Hunting phase (180 s):** the hunters go after the props.
- **The hunters win** when every prop has been eliminated.
- **The props win** when the timer runs out, or when the hunters run out of health by shooting scenery.

### Playing as a hunter

- Aim at a suspect object and shoot with the **left mouse button**. The range is 40 m and the gun fires every 0.35 s.
- A hit on a hider deals 50 damage, and a hider has 100 HP, so it takes two hits to eliminate one.
- Shooting a real object of the scenery costs you **10 HP** (you have 100). Be sure before you fire.
- Every shot makes noise, and props nearby will hear it.
- Zoom with the **right mouse button** to look closely at a suspect. Doors and loose objects can be used with **E**.
- Look for objects that look out of place: a prop that moved, an identical copy standing next to another one, or a type of object that doesn't belong in the area.

### Playing as a prop

- Aim at an object (up to 12 m away, not too big or too small) and press **F** to turn into it. Pick something common around you: a lone object of a rare type stands out.
- Press **Ctrl** to lock your prop in place (the camera can still orbit). Press it again to unlock.
- Press **T** to taunt. It makes noise (up to 40 m) and attracts the hunters, with a 4 s cooldown. Use it from far away to draw them to a decoy.
- Don't move when a hunter is close: a moving prop gives itself away.
- **U** and **O** let you watch the hiding spots of the other props, and **I** brings the camera back to you.

### Grenades

Every player starts each round with 2 of each grenade. Press **X** to select the next type, hold **G** to aim (the throw trajectory is shown) and release to throw. **B** opens the inventory.

| Grenade | Effect |
| --- | --- |
| Decoy | Turns into a fake object where it lands and taunts regularly to attract the hunters. Shooting it costs the hunter health. |
| Flash | Blinds a hunter that looks at it. |
| Smoke | Creates a cloud the AI hunters can't see through. |

### Controls

| Action | Keyboard and mouse | Gamepad |
| --- | --- | --- |
| Move | W A S D or arrow keys | Left stick |
| Look | Mouse | Right stick |
| Jump | Space | A / South |
| Sprint | Left Shift | Left stick press |
| Crouch / lock prop | Left Ctrl | B / East |
| Dash | Q | Right bumper |
| Walk toggle | Caps Lock | Left bumper |
| Interact (doors, objects) | E | X / West |
| Shoot (hunter) / throw held object | Left mouse button | Right trigger |
| Zoom | Right mouse button | Left trigger |
| Morph into the aimed object (prop) | F | Y / North |
| Taunt (prop) | T | D-pad down |
| Change camera view | V | Right stick press |
| Throw grenade (hold to aim) | G | D-pad up |
| Next grenade | X | D-pad right |
| Inventory | B | D-pad left |
| Controls menu and cursor | Tab | Start |
| Pause | Esc | Select |
| Watch other props (props only) | U / O, I to go back | Not assigned |
| AI debug overlay (solo) | F3 | Not available |

Keys can be rebound from the controls menu (**Tab**).

## The AI

The rest of this document describes how the two types of bot work: the hunters first, then the props.

### Watching the AI play: Run Demo

The AI can be watched without playing. In the Unity Editor, open **PropHunt > AI > Run Demo** (exit Play Mode first). Unity offers to save the open scene, then opens an empty scene and builds a 60 × 60 m walled test arena with three inner walls and 32 decoy objects (crates, barrels, tables, lamps and chairs). It spawns 2 hunter bots and 4 hider bots and plays **one round on Normal difficulty**: 10 s for the props to hide, then 90 s of hunting, at twice the normal speed.

The AI debug overlay is shown during the demo (toggle it with **F3**). It displays the state of every bot, the search grid, and a minimap with the shots and taunts. When the round ends, Play Mode stays on so you can keep looking at the result. Stop Play Mode when you are done, and Unity reopens the scene you had before. A summary of the round (hiders found, search coverage, inspections, pokes, shots, taunts, bots stuck, errors) is written to `Logs/AISimReport.txt` in the project folder. **PropHunt > AI > Open Last Simulation Report** opens it.

**Run Simulation**, in the same menu, uses the same arena as an automated test: 3 rounds, one per difficulty, at 8× speed, and it exits Play Mode on its own. The report starts with PASS or FAIL.

### The hunters (2 bots: Tracker and Sweeper)

#### Perception

- They see within an 18 m, 140° cone, with a line-of-sight check every 0.3 s.
- A motionless prop isn't recognized as a prop. What gives it away is a clue:
  - it moved in the last few seconds;
  - it changed appearance;
  - it was poked or exposed.
- They hear footsteps, doors, shots and taunts. Walls muffle the noise.
- A taunt within 4.5 m of a visible prop triggers a direct chase. Otherwise the hunter investigates an approximate point, offset by 3 to 14 m.

#### State machine

Patrol → Investigate → Inspect → Chase → Search → back to Patrol. An alertness gauge drives the transitions.

The chase has several styles: Rush, Standoff, Strafe, Flank, and CutOff for the Sweeper.

#### Memory and cooperation

- At the start of the round, they memorize every scenery object (shape, material, size, position).
- They share a search grid made of 4 m cells. A cell that was looked at recently is "fresh" and is forgotten after 70 s. Each hunter reserves its own cells so the two don't go to the same place.
- They pass observations to each other. An object that has already been checked isn't rechecked for 30 s.

#### Anomaly detection

Each object gets a suspicion score from 0 to 1:

| Clue | Weight |
| --- | --- |
| Object missing from the memorized map | +0.45, in proportion to the time spent looking at it |
| An identical copy right next to it | +0.12 |
| This type of object doesn't exist in the area | +0.18 |
| Moved recently | +0.45 |
| Exposed | +0.8 |
| Recent taunt nearby | +0.3 |

Inspection: approach, then a 1.5 s orbit around the object, then a decision.

- **Score below 0.2:** 15% chance of shooting at random, otherwise it moves on.
- **Score from 0.2 to 0.6:** poke test. It touches the object, which reveals a real prop (exposed for 5 s) and starts the chase. On scenery, nothing happens and there's no penalty.
- **Score of 0.6 and above:** it shoots 85% of the time, otherwise it does a poke test.
- Shooting scenery costs the hunter 10 HP.

#### Roles

- The **Tracker** reacts to noises, runs faster (+8% in a chase, +15% in Rush) and catches the prop in a pincer with its partner.
- The **Sweeper** prioritizes the least-searched cells. It ignores small noises and sees slightly farther (×1.1). When its partner is chasing, it cuts off the prop's escape route.

#### Imperfect shooting

- It has a reaction time (0.35 s), then its aim ramps up over 0.7 s.
- Accuracy drops with distance, when the hunter or the target is moving, and with recoil.
- Missed bullets fly off into the scenery, and every shot makes noise (28 m).

### The props (hidden bots)

- **Choosing the object:** they blend into the scenery by taking the most common object type around them. They avoid sitting right next to a twin (closer than 2.4 m) or being the only one of their type.
- **Choosing the hiding spot:** it combines distance from the hunters, being under cover, proximity to scenery objects, distance from the other props, and path length.
- **Personalities**, which rotate every round:
  - **Timid:** flees early, almost always reacts to shots, rarely taunts.
  - **Stoic:** panics late, ignores most shots.
  - **Wanderer:** changes corner every 25 to 45 s if no hunter is within 24 m, taunts often.
  - **Sneaky:** prefers areas that have already been searched, and the hunters' backs.
- **States:** Relocating → Hidden → Fleeing → Sneaking.
- **Fleeing:** it jinks (changes direction) about every 1.1 s while it's being seen, at ×1.4 speed. Once it has been out of sight for 1.8 s, it switches to sneak mode: it walks slowly, freezes when a hunter looks at it, then disguises itself as a prop again.
- **Decoy:** a prop that sees a hunter very close to another prop can taunt from 16 to 40 m away, out of the hunter's sight, then relocate.
- **Hearing shots:** a shot within 10 m makes it relocate, with a probability that depends on its personality. Within 5 m, it always relocates.
