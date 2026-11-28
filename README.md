<p align="center"><img src="docs/media/banner.png" alt="City Works LS - Road works, modular buildings and storm-killed traffic signals that change Los Santos over time" width="100%"></p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-CITY-WORKS/releases/latest"><img alt="download" src="https://img.shields.io/badge/download-v1.0.0-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <a href="#status"><img alt="status" src="https://img.shields.io/badge/status-loaded%20in%20game-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <img alt="tests" src="https://img.shields.io/badge/tests-69%20checks-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="warnings" src="https://img.shields.io/badge/warnings-0-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="GTA V" src="https://img.shields.io/badge/GTA%20V-Legacy-E8F1FF?style=for-the-badge&labelColor=0B1220">
  <a href="#compatibility"><img alt="Enhanced" src="https://img.shields.io/badge/Enhanced-not%20yet-5A6478?style=for-the-badge&labelColor=0B1220"></a>
  <a href="LICENSE"><img alt="license" src="https://img.shields.io/badge/license-MIT-E8F1FF?style=for-the-badge&labelColor=0B1220"></a>
</p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-CITY-WORKS/releases/latest"><b>Download</b></a> &nbsp;·&nbsp; <a href="#install">Install</a> &nbsp;·&nbsp; <a href="#controls">Controls</a> &nbsp;·&nbsp; <a href="#configuration">Configuration</a> &nbsp;·&nbsp; <a href="docs/ARCHITECTURE.md">Architecture</a> &nbsp;·&nbsp; <a href="https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER">City life mods in Los Santos Atelier</a>
</p>

---

**City Works LS** · Streets of Los Santos stop being frozen: StreetsLA, LADWP and Caltrans crews open and close work sites at real-world hours, container-module apartment blocks rise on vacant lots over a few game weeks, and thunderstorms knock out traffic signals until a police officer and a repair crew arrive. Nothing restricts the player; closures only re-route NPC traffic.

## Highlights

- Six road-work kinds (repair, resurfacing, water main, sewer, freeway night closure, water main break) with LA agency schedules
- Full closures remove road nodes in a 32 m box so NPC traffic takes a real detour; lane closures get cone tapers and a speed zone
- Modular container buildings on vacant lots found by raycast: permit, grading, foundation, crane-set modules, finishing, lit windows at night
- Construction progress counts only legal work hours (LAMC 41.40) on the in-game calendar and survives save and reload
- Storm outages put signals on steady red; drivers stop, roll or blow through, a crash brings police sooner, an officer directs traffic, LADOT adds STOP signs and repairs
- Publishes CityWorks.DeadSignals so Road Law LS skips red-light tickets at dead signals

## Status

> [!NOTE]
> **Loaded in game, lightly played.** scripts\CityWorks.log has 18 lines: 5 INIT lines (5 sessions, 15-16 Nov), one WORK_PLANNED line, and repeated SUSPEND mission lines. No errors. No SIGNAL_* or PLOT_* events were logged, so outages and buildings have no gameplay evidence. The state file holds one saved work site. Bug reports from longer sessions are very welcome.

## Install

**1. Script-mod basics** (GTA V Legacy, story mode):

|  | Version |  |
|---|---|---|
| ScriptHookV | current build for your GTA V version | [link](http://www.dev-c.com/gtav/scripthookv/) |
| ScriptHookVDotNet 3 | 3.7.0 nightly (built against nightly.188) | [link](https://github.com/scripthookvdotnet/scripthookvdotnet-nightly/releases) |
| Road Law LS *(optional)* | any build that reads CityWorks.DeadSignals |  |
| Extreme Weather *(optional)* | any build that sets LS_WEATHER_OVERRIDE |  |

**2. [Download City Works LS](https://github.com/martzloffeyden-hub/GTA-CITY-WORKS/releases/latest)** (`GTA-CITY-WORKS-v1.0.0.zip`), right-click the zip → *Properties* → *Unblock*, then copy its `scripts` folder into your GTA V folder. It adds:

```
scripts/CityWorks.dll
scripts/CityWorks.ini
```

**3. Play.** Load story mode and press <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>G</kbd> to demo: open a road work site on the street in front of you.

Uninstall: delete those files (or run `scripts\uninstall.ps1 -GameDir "<GTA V>"` from a clone, which moves them aside). Your existing `.ini` is never overwritten by `scripts\install.ps1`.

> [!WARNING]
> Single-player only. Never load script mods in GTA Online.

## Controls

| Keys | Action |
|---|---|
| <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>G</kbd> | Demo: open a road work site on the street in front of you |
| <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>Z</kbd> | Demo: kill the signals at the nearest signalized intersection within 160 m |
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>G</kbd> | Demo: find a vacant lot and post a permit; press again near the site to advance one construction phase |

## How it works

A single GTA.Script (CityWorks.CityScript, split over five partial-class files) does cheap per-frame work for dead-signal drivers and night lights, and a once-per-second pass that converts the in-game date to absolute game minutes (Rules.GameMinute), rolls Poisson events for new work sites, water main breaks, building permits and signal failures, and advances each saved Work and Plot. Props, crews and trucks are streamed in around the player (230 m for works, 250 m for plots) and deleted when far away, during missions and cutscenes, and on script abort. State is saved to scripts\CityWorks.state as pipe-separated W and P lines. All schedules and probabilities live in the engine-free Rules class, which the test bench exercises directly.

The full design (main loop, engine facts it relies on, decisions and their reasons) is in **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

## Works with the rest of the Atelier

Mods in [Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER) never reference each other: they share values through `AppDomain.CurrentDomain.SetData/GetData`. Each one runs fine alone; together they react to each other.

|  | Key | Type / source | Meaning |
|---|---|---|---|
| publishes | `CityWorks.DeadSignals` | float[] | x,y world coordinate pairs of intersections whose signals are currently dead; empty when none |
| reads | `LS_WEATHER_OVERRIDE` | from Extreme Weather | true while a hurricane-class storm is running; raises the signal failure rate |

**Player safety.** The script never tasks, blocks, tickets or damages the player: closures only re-route NPC traffic and driver tasks skip the player. Work trucks are locked. Frozen props are ordinary world objects, and NPC cars running a dead signal could still hit the player's vehicle.

## Configuration

Everything lives in `scripts/CityWorks.ini` (created by the zip, commented in English, never overwritten by the installer).

<details><summary>All 15 settings</summary>

| Key | Default | Meaning |
|---|---|---|
| `[General]` `Enabled` | `true` | Master switch for the whole mod |
| `[General]` `Notifications` | `true` | Show ticker notifications (new works, permits, outages, repairs) |
| `[RoadWorks]` `Enabled` | `true` | Enable road work sites |
| `[RoadWorks]` `NewSitesPerDay` | `4` | New work sites scheduled per game day around you (0-40) |
| `[RoadWorks]` `WaterMainBreaksPerDay` | `0.4` | Water main break emergencies per game day (0-10) |
| `[RoadWorks]` `MaxSites` | `8` | Maximum simultaneous work sites (0-30) |
| `[Buildings]` `Enabled` | `true` | Enable modular building construction |
| `[Buildings]` `NewPlotsPerWeek` | `2` | New building permits per game week in neighborhoods that are building (0-50) |
| `[Buildings]` `MaxPlots` | `4` | Maximum buildings under construction at once (0-20) |
| `[Buildings]` `DurationScale` | `1.0` | 1.0 is about 19 work days (4 calendar weeks); 0.25 is four times faster (0.05-10) |
| `[Signals]` `StormOutages` | `true` | Let storms knock out traffic signals |
| `[Signals]` `PoliceTrafficControl` | `true` | An officer comes to direct traffic at a dead intersection |
| `[Keys]` `DemoRoadWork` | `Control+Shift+G` | Key for the road work demo |
| `[Keys]` `DemoSignalFailure` | `Control+Shift+Z` | Key for the dead-signal demo |
| `[Keys]` `DemoBuilding` | `Control+Alt+G` | Key for the building demo and phase advance |

</details>

INI key names are kept from the original release so existing configurations keep working.

## Compatibility

|  |  |
|---|---|
| GTA V Legacy | supported (built and checked against game build 1.0.3889) |
| ScriptHookVDotNet | 3.7.0 nightly (built against nightly.188) |
| GTA V Enhanced | not yet: GTA.Ped.Create, GTA.Prop.Create, GTA.Vehicle.Create (compile probe against ScriptHookVDotNet Enhanced 3.9.0) |

Every PC owner of GTA V Enhanced also owns GTA V Legacy (Steam, Epic and Rockstar Launcher list both), which is where the script-mod ecosystem lives.

## Build from source

```powershell
.\scripts\build.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
.\scripts\install.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
```

The build uses the .NET Framework 4 compiler that ships with Windows, treats every warning as an error, runs the test benches, checks the script entry points by reflection and writes `build\BUILD_REPORT.txt` with SHA-256 hashes. The game folder is only read, for compile-time references. Add `-ShvdnEnhancedDir <folder>` to probe the API against ScriptHookVDotNet Enhanced.

**Test bench:** 69 automated checks in `tests/CityTests.cs` - Pure rules: date maths, road and work kinds, durations, closure windows, crew and construction hours, building phases, module layout, lot acceptance, failure rates, crossing-mode distributions, LADOT and police delays, officer axis alternation, and save-file round trip with damaged lines.

## Limitations

- Only road works have field evidence; dead-signal outages and building construction were not seen in the logs
- Vacant-lot detection relies on ground material names and rejects some lots that look empty
- Dead-signal driving is a steering heuristic on top of traffic AI; cars already past the line can still collide
- Closed road boxes are a fixed 32 m and can strand a car that was routed through before the closure
- Does not compile against the Enhanced probe; Enhanced runtime is untested

## Roadmap

- Port entity creation to the Enhanced API (World.Create* style calls) and test on Enhanced
- Play-test dead signals and building construction over several sessions and tune the rates
- More building types and lots beyond the build-zone whitelist
- Optional on-screen map markers for active work sites

## Credits

Concept, game design, rules and in-game testing by **[martzloffeyden-hub](https://github.com/martzloffeyden-hub)**. Code, test benches and documentation written with **[Claude](https://www.anthropic.com/claude)** (Anthropic) in Claude Code, as an AI pair-programmer. Decisions that shaped this mod:

- Set the 'nothing blocks the player' rule: closures only re-route NPC traffic (stated in CityScript.cs and the INI header)
- Chose Los Angeles as the model: real agencies, real work hours, 72-hour no-parking notice, LAMC 41.40 construction hours
- Chose the 'Hope on Alvarado' container-module housing as the building concept and required real vacant lots at street level
- Specified the dead-signal story: all-way stop, half of drivers ignore it, officer directs traffic, LADOT signs then repair
- Required that Road Law LS never fines the player at a dead signal, which led to the CityWorks.DeadSignals key
- Required that everything is put back during missions and cutscenes

Part of **[Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER)**, an ecosystem of GTA V mods built by one player and Claude.

## Legal

City Works LS is an independent, non-commercial fan project. It is not affiliated with or endorsed by Rockstar Games or Take-Two Interactive. *Grand Theft Auto* and *GTA V* are trademarks of Take-Two Interactive. This repository contains no game files; the mod uses the game you own at runtime. Code is released under the [MIT License](LICENSE).
