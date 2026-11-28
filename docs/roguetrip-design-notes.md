# Roguetrip: design notes for discussion

Ideas the owner raised "for discussion". Nothing here is built. Each note says what the idea would touch, gives options, and lists
the open questions. The built Roguetrip is in [remix-missions.md](remix-missions.md).

## 1. Turning the populace against you

The owner: "killing waaay to many civilians or buildings could possibly turn the populace against you causing a well-warned fail
condition".

**What is there today.** Civilian kills cost nothing, on the owner's earlier ruling ("civilian cars don't need a penalty unless part
of the mission"). Each job's script counts them (`rx_civk`, one count per human in co-op). Groove remarks on the first kill and on
any after it, with S04's clips. The run keeps the count as `civilians` in run.yaml, but only as a record. Buildings are not counted
anywhere. A raid's own targets and a defence's structures are objectives, so they would have to be left out of any count.

**What counts.** A civilian car destroyed by a player is already known (`isGroovesFault` on a traffic car). A building would need a
new count. Options for buildings:
- every structure node a player destroys that is not a job's target or one it defends (a sim-side count, like the kill
  counter: new state, serialized);
- only whole placements, counted when the root dies (`StaticObject.Destroyed`);
- only the map's named buildings: the clusters in the node tables, and houses near a job's places.

**The heat.** One number per run, rising with each kill and falling a little with each clean job.
- Option A, per job: warn at 3 civilians in one job, fail it at 6 (a bust: "The whole county's after you").
- Option B, per run: a heat level shown on the choice screen ("COUNTY HEAT: HIGH"). At a threshold the next offers
  change: police tails, more police in every job, or a job that is lost before it starts.
- Option C, both: a job fails only at a high per-job count, and the run's heat shapes the offers.

**Being "well warned".** The CB says it at each step ("Swinger, the folks round here are getting ugly"). That needs new spliced
lines, or the stock lines rated for it. The notepad would carry a line, and the debrief would show the count. Nothing should fail
without at least two warnings first (this matches how the leave-map routine warns at 275 m and 175 m). The fail would be a bust,
not a death.

**What it touches.** The templates' scripts (a count of buildings, a fail branch), `RemixRun.Classify` (a new bust line), and
run.yaml (heat). In co-op, whose kills count (each player's, or the crew's), and the debrief. If the count lives in the sim it
is new sim state: snapshot and protocol rules apply. A script counter is already part of the VM's state.

**Open questions.** Does killing a civilian by accident (a crash, splash damage) count, or only `isGroovesFault`? Do wrecked
buildings in a defence count when the raiders destroyed them? Should the stock trip ever get this (no: it would be a deviation
with no source)? Is it opt-in (a run setting), or always on?

## 2. Armour, ammo and gas in the salvage

The owner: "armor and ammo and gas salvage amounts could be shown in salvage mode too even if we don't totally make it the users'
probelem".

**What is there today.** The field salvage lists parts only, in the stock form. The roguetrip's own rules add three things:
- every part left in the field when DONE is pressed becomes armour plate (`RemixRun.Patch`: a tenth of full armour a part, the
  weakest side first);
- the guns are reloaded;
- in co-op, each car gets the plate of an equal share of what nobody took, or 30 % of its armour if that is more.

None of this is shown before DONE. There is no fuel.

**Options.**
- A line under the lists, in the form's hand: "Left in the field: 12 parts = 1.2 sides of armour plate. Guns reloaded." It
  changes as parts are taken. Cheap: the numbers are known.
- A column of "scrap value" beside each part (its plate share). This needs a layout on the stock form; the other lane owns the
  Roguetrip screens.
- Ammo shown per gun on the garage's weapon rows ("200/400"), before and after the reload.
- Fuel: there is no fuel model yet (see "Not yet" in remix-missions.md). A display-only "gas" figure would mean nothing until
  fuel exists. Leave it until the fuel plan is decided.

**What it touches.** FIELD SALVAGE in a roguetrip (`FieldSalvageScreen`, the co-op draft's line), and the garage's rows. Nothing
in the sim or on the wire: the numbers are on each machine already. In co-op the share depends on what the others take, so the
line would update with each pick message.

**Open questions.** Should plate still be automatic, or a choice (scrap this part for plate, or keep it in the van)? Show the
plate as "sides" or as points? Does the 1997 look get the line too (it has room under the lists)?

## 3. Flashbacks, or playing as Taurus or Jade

The owner: "jade doesn't talk to groove she's dead so it would be taurus and skeeter talking to him (we could use her for flashback
missions or playing as taurus or jade)".

(Another lane is fixing who speaks the lines. This note covers only the flashback and play-as idea.)

**Flashback jobs (Jade alive, before the trip).** A job flagged `flashback` in a run, maybe the run's opening job or an occasional
offer marked "BEFORE".
- The player drives Jade's car, or Groove's with Jade on the CB.
- Jade's lines are allowed. Skeeter is the van at the place, and Taurus is absent.
- A sepia or "remembered" look would be a Graphic Detail row, off by default.
- The run's damage would not carry into a flashback: it is a memory.

**Playing as Taurus or Jade.** The voice table already keeps each line's speaker. A run's `Driver` would choose who is on the CB:
- driving as Taurus: Groove and Skeeter talk to him;
- driving as Jade: Taurus and Skeeter talk to her, a flashback by nature.

The spoken lines would be filtered by a "listener" fact: a Jade line is said only when she is alive and not the player. The cars
would be the cast's own files where the install has them: Taurus's in T01-T03 (`t01js01`, `t03js01`), the stock vans.

**What it touches.**
- `RemixVoice.Plan`: speaker and listener facts.
- The director: who parks at the friendly place, since today Skeeter or Taurus waits there and the player is Groove.
- `RemixRun`: the driver.
- The shell's car pick: a "drive as" row.
- The words: a job's objectives say "Groove" nowhere today, but the death and failure lines would need checking.

**Open questions.** Is a flashback a whole run (a "prequel run"), or a job inside a normal run? What does winning a flashback give
the run? Do we have enough Jade lines rated good to fill a job's moments (the table has her lines, but few are rated for the start
and contact moments)? Does playing as Taurus change the car's handling or stats, or only who talks?

## 4. Which way the run goes

The owner: "roguetrip should be working your way back from fort davis i'd say, or could depend on the seed".

**Where the story runs.** The trip's missions run T01 to T17 in order. They start at Seagraves (T01) and go out along the
tables' neighbours: Tatum (T10), the Pecos bridge (T11), Roswell (T12), Carlsbad (T13), the county line (T14), the mesa (T15), Fort
Davis (T16) and Malocchio's oil field (T17). The neighbour chain from Fort Davis back is a single line: T16 → T15 → T14 → T13 → T12
→ T11 → T10 → T08/T09 → T01. Today's region map (`RemixRegion`, region.yaml) places the trip's maps from real geography. The
run's first job is on its home map, picked by the run's number. Each later job is on a neighbour of the last map, unvisited first.
So the run has no direction: it wanders.

**Options.**
- **Back from Fort Davis** (the owner's suggestion). The first job is on T16, and each later offer is on a neighbour nearer (by the
  neighbour chain) to a fixed end, Seagraves (T01). With four jobs on that chain the run gets only as far as Carlsbad (T16, T15,
  T14, T13): a journey home needs eight to ten jobs, or offers that may skip a map. The choice map would show the way home as a
  dotted line.
- **The trip's order** (forwards). Start at T01 and work toward Fort Davis, the story's way.
- **Seed-chosen ends.** The run's number picks a start and an end at least N maps apart. Offers are always among the neighbours that
  bring the run closer, so every run is a journey, but no two are the same journey.
- **A long run.** Today's four jobs barely cross the region. A journey suggests more jobs (six to eight), with the challenge
  growing more slowly.

**What it touches.**
- `RemixRun.Offers`: the neighbour choice, plus a "closer to the end" filter, with a fallback where no closer neighbour exists.
- region.yaml: the end towns.
- The choice screen: the destination ring and the line. That screen is another lane's.
- The run number's meaning changes, so the builder version must be bumped.
- Co-op follows the host's run, so nothing new.

**Open questions.** Does the run end when it reaches the end (any number of jobs), or after four jobs wherever it is? Is the end a
special job (a finale on its map)? Should a bust push the run back a map? Can the player choose the direction at the start?

## 5. Saving a car that is going over

The owner: "maybe the ability to help nudge your car from flipping over in roguetrip mode like when it's going upside down you have
five seconds to nudge it and if you wasd nudge it frantically enough you can barely save it 90% of the time?"

**What the original does.**
- A car lying on its roof is destroyed once it settles there: pitch and roll rates both under π/5 rad/s, and its up within 0.8 of
  the ground's normal ([jumps.md](jumps.md) section 5). That is a death.
- With the original's "Arcade Phys." option (single player only) it is turned back onto its wheels instead.
- The port's Modern Physics rights a car stuck on its side or roof by itself after 1.2 s, and resets it after 6 s
  ([modern-physics.md](modern-physics.md) "Rollover").

So the original already has an assist, but it is automatic and binary.

**The idea.** When the car starts to go over (past 90° of roll, or it lands inverted), a window of about 5 s opens. The player rocks
it with alternating left/right (and throttle/brake). Each change of direction adds a small torque about the car's roll axis, in
phase with its rocking. Enough well-timed input in the window rights it; too little, or none, gives the original's outcome (the
settle test destroys it).
- "90 % of the time": tune so that frantic input (say 4 or more direction changes a second for 2 s) saves the car in 9 of 10
  measured cases on flat ground, fewer on a slope.
- Pad equivalent: the stick waggled left and right (the same steering axis), or the shoulder buttons alternated. Both read through
  the car's input, not raw keys.
- Telling the player: the CB says "Rock it, Groove!" or similar (a spliced line), a lettered line at the top ("ROCK IT! ← →"), and
  in the modern look a pulsing tilt arrow. The window's time could show as a shrinking bar. All presentation, in `game/`.

**Rules it has to keep.**
- It is sim state: the window's timer, the accumulated rock, the phase. It must be deterministic (DetMath for any trig),
  serialized in the vehicle's Save/Load, and in the snapshot with a version bump.
- In co-op the inputs already travel, so remote players' rocking works without a wire change. The snapshot carries the window.
  A protocol bump is needed only if a client must show the window before the next snapshot.
- It must run per tick at every SimRate (the torque per tick scaled by the tick).

**Roguetrip only, or a setting?** Options:
- (a) Roguetrip only (the fork's mode, so no deviation in the stock game);
- (b) a Play Options row "ROLLOVER: Original / Arcade / Rock it", off (Original) by default, with a deviations row;
- (c) part of Modern Physics.

(b) keeps the original by default and lets the trip use it too.

**Open questions.** Does it work in the air (a car flipping off a jump), or only once it is down? Does it cost anything (a little
damage, the 5 s lost)? Does it apply to AI cars (no: they never rock, so they would keep the original's settle death)? In co-op,
can a teammate's ramming count as "rocking"?
