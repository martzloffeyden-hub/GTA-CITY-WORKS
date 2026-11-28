# City Works LS - architecture

City Works LS is a ScriptHookVDotNet 3 script (assembly `CityWorks.dll`, entry type `CityWorks.CityScript`) that
makes the Los Santos street grid change over game time. It models Los Angeles practice: road works with detours,
modular container buildings that go up on vacant lots over a few game weeks, and traffic signals that die in
thunderstorms. French name of the mod: Travaux Publics LS.

## Problem it solves

Vanilla GTA V streets never change: no roadworks, no construction, no outages. Three systems fill that gap,
each following real LA agencies and rules so the result feels plausible rather than random:

- Road works (`Works.cs`): StreetsLA pavement repairs and resurfacing, LADWP water mains and breaks,
  LA Sanitation sewers, Caltrans night lane closures on freeways.
- Buildings (`Buildings.cs`): shipping-container modular housing (the "Hope on Alvarado" model) built phase by
  phase on real vacant lots.
- Dead signals (`Signals.cs`): thunderstorm outages, NPC drivers treating the intersection as an all-way stop
  (some do, some do not), a police officer directing traffic, LADOT temporary STOP signs, then a repair crew.

`CityRules.cs` holds all the rules as pure C# with no GTA reference; the other files are the game-facing half.

## File map

| File | Role |
|------|------|
| `src/CityScript.cs` | `CityScript` (partial): config, clock, main loop, save/load, spawn helpers, logging |
| `src/Works.cs` | planning, closure state machine, detours, prop and crew placement for road works |
| `src/Buildings.cs` | vacant-lot search, construction phases, module placement, night lighting |
| `src/Signals.cs` | outage selection, per-car behaviour at a dead signal, officer, STOP signs, crew, publish |
| `src/CityRules.cs` | `Rules`, `Work`, `Plot` and the enums: time maths, schedules, serialisation |
| `tests/CityTests.cs` | console test bench for `Rules` (69 checks) |

## Main loop

`OnTick` runs every frame but does heavy work once per second (`nextSlow = now + 1000`).

1. If a mission or cutscene is active (`Game.IsMissionActive`, `IS_CUTSCENE_ACTIVE`) the script calls `Suspend`:
   every spawned prop, ped and truck is deleted, closed roads are reopened, junction overrides are cleared.
   Missions are scripted around the streets as Rockstar built them, so the mod gets out of the way entirely.
2. Every frame: `SignalsFrame` (cars at dead signals, throttled to 5 Hz) and `PlotsFrame` (night window lights).
3. Once a second: read the in-game clock, compute `elapsed` game minutes since the last pass, then run
   `WorksTick`, `PlotsTick`, `SignalsTick`. `elapsed` is zeroed when it is negative or longer than a week, so
   loading a save or changing the clock never makes the whole city jump ahead.
4. State is written at most every 5 s and only when `dirty`.
5. Exceptions are caught per tick, logged as `TICK_ERROR`, and the slow path is paused for 3 s.

## Time model

All schedules are in absolute game minutes built from the in-game date (`Rules.GameMinute`, clamped so a bad
date cannot throw). Progress therefore follows the savegame clock, not wall-clock time. Random events use
`Rules.Roll(perDay, intervalMinutes, u)`, a Poisson draw per elapsed interval; inputs come from the INI as
per-day or per-week rates.

## Road works

- Planning (`PlanWork`): pick a random point 300-1000 m away, snap to the nearest vehicle node, reject
  junctions (node flag 128 at the point and 25 m either side), reject sites within 150 m of another work or
  60 m of a plot. The street name decides the road kind via `Rules.Classify`, which then drives
  `Rules.PickWork`. Water main breaks are planned by their own rate and never on freeways.
- Durations come from `Rules.DurationDays`: repair 1-2 d, resurfacing 3-5 d, water main 14-28 d, sewer 10-20 d,
  freeway 1-3 nights, water break 1-2 d. Resurfacing starts 3 days out so the no-parking signs (state `P`)
  can appear 72 hours ahead, as StreetsLA does.
- Crew hours (`Rules.WorkingNow`): weekdays 9:00-15:30 for city works (outside peaks), Sun-Thu nights
  22:00-05:00 for Caltrans, always for an emergency break. Trenches (`AroundTheClock`) stay closed 24/7 with
  plates and cones; the crew and trucks only appear during working hours.
- Full closures (resurfacing, water break) call `SET_ROADS_IN_AREA` with a 32 m box, which removes the nodes
  from the path-finding graph, so NPC traffic really re-routes. The box is restored with
  `SET_ROADS_BACK_TO_ORIGINAL` when the closure ends, on suspend, and on script abort.
- Lane closures place a cone taper and a work-zone speed zone (`ADD_ROAD_NODE_SPEED_ZONE`) instead.
- Props stream in within 230 m and are dropped beyond 320 m (hysteresis against flicker). Everything spawned
  is tracked in per-site lists and deleted by `Drop`.

## Buildings

- Lots are found by 9 raycasts on a 3x3 grid (`Vacant`): every ray must hit bare ground, no entity, no road,
  height spread within 0.9 m, no water, and the centre within 3 m of street height. `Rules.LotOk` and
  `Rules.VacantGround` decide on the probe data; the material name must contain dirt, soil, gravel, sand, clay,
  mud or grass. Only zones in `Rules.BuildZone` (downtown, Strawberry, Davis, East Vinewood, ...) get permits.
- A plot is persisted as `Plot` with `Worked` (construction minutes done). `Rules.WorkMinutesBetween` counts
  only hours inside LAMC 41.40 limits (Mon-Fri 7-16, Sat 8-17, never Sunday), so a building takes about 19 work
  days, roughly 4 game weeks. `DurationScale` stretches or shrinks each phase.
- Phases (`PhaseDays` = 3, 3, 4, 5, 4 work days): permit and fence, grading, foundation, modules, finishing.
  The number of containers placed follows `Rules.ModulesPlaced`; container size is read with
  `GET_MODEL_DIMENSIONS`, not hard-coded. Props stream in within 250 m and drop beyond 330 m.
- Finished buildings keep their containers, add stair towers and railings, and draw warm window lights at
  night in about 70 percent of the modules (chosen from plot id and module index, so lights do not flicker).

## Dead signals

- Failure chance per game minute comes from `Rules.FailPerMinute`: 0.02 in a thunderstorm, 0.004 in rain, 0.05
  during an Extreme Weather hurricane (read from the `LS_WEATHER_OVERRIDE` AppDomain key). At most 3 junctions
  fail by weather at once; the demo key allows up to 6.
- Intersections are not in any table. `FindJunctions` takes nearby traffic-light props (7 model names),
  clusters poles within 32 m, and needs at least 2 poles. A dead junction forces every pole to steady red with
  `SET_ENTITY_TRAFFICLIGHT_OVERRIDE` (1) and restores it with 3.
- Each car heading into the box gets a `Crossing` mode from `Rules.CrossingOf`: stop first, roll, or blow
  through. Without STOP signs the split is 50 / 32 / 18 percent; with LADOT's signs 85 / 12 / 3. Cars are driven
  with `TASK_VEHICLE_TEMP_ACTION` (brake) and `TASK_VEHICLE_DRIVE_TO_COORD` (go straight across). Sirening
  emergency vehicles, persistent (our own) vehicles and the player are skipped.
- A collision inside 30 m flags `Crash` and pulls the police arrival forward (`PoliceEtaMinutes`: 6-13 min
  instead of 20-44). Wreck handling, 911 calls and ambulances are left to other mods.
- The officer drives a muted-siren police car in from 140 m, parks, walks to the centre and starts a scenario.
  While `ManagedSince` is set, `Rules.AxisGo` alternates the two axes every 25 s.
- STOP signs go up 40-70 min after failure, the bucket-truck crew arrives 60-150 min after, and the repair
  takes 45-180 min. Junctions farther than 500 m from the player are released at once.

## Design decisions

- Pure rules separate from game calls: everything with a schedule or a probability is testable without the game.
- The script applies no rule to the player. Closures change NPC routing; the player is never tasked, ticketed
  or blocked by script logic (work trucks are the only locked vehicles). Props are ordinary frozen world objects.
- Everything created is tracked and removed. `Aborted` calls `Shutdown`, which suspends and saves.
- Saved state is a plain pipe-separated text file (`W|...` and `P|...` lines) written through a temporary file
  and `File.Replace`; unparseable lines are skipped, and a failed load makes a `.bak_<timestamp>` copy first.
- No hard references to other mods; interop is through AppDomain data only.

## Interop

| Key | Direction | Type | Meaning |
|-----|-----------|------|---------|
| `CityWorks.DeadSignals` | published | `float[]` | x,y pairs of dead intersections, republished every second |
| `LS_WEATHER_OVERRIDE` | read | `bool` | an Extreme Weather storm is running (raises the failure rate) |

Road Law LS reads `CityWorks.DeadSignals` to skip red-light tickets at a dead signal. The array is empty when no
junction is dead and when the script suspends or stops.

## Game-engine facts it relies on

- `GET_CLOSEST_VEHICLE_NODE_WITH_HEADING` returns a node with road heading; `GET_VEHICLE_NODE_PROPERTIES`
  flag bit 128 marks junction nodes.
- `SET_ROADS_IN_AREA` / `SET_ROADS_BACK_TO_ORIGINAL` change the node graph for new routes; cars already routed
  through the box may still enter it.
- Heading 0 is north, increasing counter-clockwise; `Fwd(h)` = (-sin h, cos h) and `Right(h)` = (cos h, sin h).
- Traffic-light props are world props found by model hash; the override native works per pole.
- Months from `GET_CLOCK_MONTH` are 0-11.

## Test bench

`tests/CityTests.cs` compiles with `src/CityRules.cs` only and runs 69 checks: date maths and clamping,
road-kind to work-kind mapping, durations, closure windows (resurfacing, trench, freeway nights, emergency),
construction hours and `WorkMinutesBetween`, phase boundaries and `DurationScale`, module layout and placement,
lot acceptance and rejection, vacant-ground materials, failure-rate ordering (hurricane over thunderstorm over
rain), crossing-mode distributions over 10 000 draws, police and LADOT delay bounds, axis alternation, and the
save format round trip including damaged lines.

It proves the rules and the serialiser. It does not touch the game, spawning, or the driving tasks.

## Limitations

- Gameplay evidence is thin: the log shows a road work planned and suspend/resume around missions, but no
  signal outage or building permit events.
- Lot detection depends on ground material names; some lots a player would call vacant are rejected.
- Dead-signal behaviour is a steering heuristic layered on the traffic AI; cars already past the stop line can
  still collide, and nothing shields the player's own vehicle from them.
- Closing nodes can strand a car already routed through the box; the 32 m box size is fixed.
- Compiles against SHVDN3 nightly but not against the Enhanced probe (`Ped.Create`, `Prop.Create`,
  `Vehicle.Create` are absent there); Enhanced runtime is untested.
