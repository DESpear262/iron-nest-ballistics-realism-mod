# Iron Nest Realistic Ballistics

An experimental MelonLoader mod for *Iron Nest Heavy Turret Simulator*. It replaces the stock range model with selectable ballistic difficulty levels while preserving the game's firing, ammunition, map-tracer, impact, scoring, and mission workflows.

## Requirements

- Iron Nest version 1.0 build 1618
- MelonLoader 0.7.x (Il2Cpp)
- Windows x64

The mod verifies `GameAssembly.dll` before patching and fails closed to stock behavior on an unknown build.

## Installation

Copy the release archive's contents into the game directory so that:

- `Mods/IronNest.RealisticBallistics.dll` exists
- `UserLibs/IronNest.RealisticBallistics.Core.dll` exists

Press **F8** in game to choose a difficulty.

## Difficulties

- **Legacy:** untouched stock ballistics and the stock single firing solution.
- **D1 — Newtonian:** vacuum gravity, shell/charge muzzle velocities, and low/high firing solutions.
- **D2 — Field:** adds Mach-dependent drag, an atmosphere, wind, and launch dispersion. The calculator has perfect knowledge of conditions.
- **D3 — Assisted Fire Control:** adds layered weather, Coriolis, provisional right-hand spin drift, and corrected firing bearings. The calculator knows the true conditions and weapon state, eliminating systematic bias while retaining ordinary shot dispersion.
- **D4 — Maximum Realism:** uses the same physics as D3, but adds independent persistent barrel bias, requisition-lot variation, and imperfect weather estimates. Stock counterbattery mission durations and every subsequently scheduled impact interval are multiplied by 1.15 to represent enemy adjustment.
- **D5 — Maximum Difficulty:** uses the complete D4 player-side model while retaining the stock game's counterbattery timing, representing presighted or preadjusted enemy artillery.

The bundled 800 mm projectile profiles are research-informed engineering analogues tuned for playability. They are not claimed to be firing tables for a real weapon. Ballistics are calibrated to allow the 0-30 km ranges of the stock game, but balance and pleasant playability is not guaranteed.

## Configuration

Settings are saved to `UserData/IronNestRealisticBallistics.settings.json`. Normal play exposes only the difficulty selector. Diagnostic controls, including fixed scenario seeds, effect isolation, registration offsets, and the amplified validation preset, are hidden unless `"DeveloperMode": true` is set manually while the game is closed.

## Known limitations

- The charge indicator lights retain the stock game's exact 5 km cutovers. The calculator itself uses the selected shell's actual reachability.
- Registration is developer tooling; it does not yet have in-world calculator controls.
- The ballistic computer has no stock asset or control for selecting a barrel or entering observed bias corrections. D4/D5 therefore print the shared estimated solution; players must learn each barrel's persistent error by observing fall of shot and apply corrections manually.
- The tactical battlespace is currently treated as flat and at one altitude.
- Winds are a coherent shot-relative layered model for v1, not a georeferenced mission weather field.
- Right-hand spin drift uses provisional terminal-drift fit, not a full yaw-of-repose model.


## Building

Build `IronNest.RealisticBallistics.sln` in Release with the .NET 6 SDK. Project references expect the game and generated MelonLoader interop assemblies at the default Steam installation path specified by `GameDir` in the mod project.

## Licensing

This project is licensed under the [MIT License](LICENSE). The developers and publishers of *Iron Nest Heavy Turret Simulator* are expressly welcome to use, modify, sublicense, or incorporate any portion of this project into the base game, including in proprietary commercial releases, subject only to the MIT License's notice requirement. No additional permission is required.

The release package contains only this project's compiled assemblies and documentation. It does not redistribute game files, generated interop assemblies, MelonLoader, extracted assets, or reference-mod material.
