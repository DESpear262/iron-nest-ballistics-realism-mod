# Changelog

## 0.7.0

- Added independent, deterministic left/right barrel bias and robust per-shot visual handoff for simultaneous fire.
- Added mission-local powder lots: initial stores form one batch, each powder requisition appends a fresh 20-charge FIFO batch, and arbitrarily mixed trays are averaged independently when each barrel is rammed.
- Added exact-shell-type requisition lots. Same-type shells requisitioned within ten seconds share a lot even when another shell type is requisitioned between them.
- Renamed the full-bias experience to D4 Maximum Realism and extended every mission-provided counterbattery duration and each stock-computed impact interval by 15 percent.
- Added D5 Maximum Difficulty with the same player-side bias and unmodified stock counterbattery timing.
- Migrated existing full-bias D4 settings to D5 so updates preserve prior gameplay timing.
- Removed temporary reconnaissance logging from the player build.

## 0.6.0

- Added D3 Assisted Fire Control between Field and Full Fire Control.
- D3 retains layered wind, drag, Coriolis, spin drift, shell modeling, corrected bearings, and ordinary dispersion, but gives the calculator perfect knowledge so systematic bias is zero.
- Renamed the previous D3 behavior to D4 Full Fire Control.
- Added settings-schema migration so existing D3 users remain on the full-bias experience after updating.

## 0.5.1

- Always print the valid low-arc firing solution.
- Print the solver's actual high-arc solution only when it is above 45 degrees and within the Iron Nest's inclusive 60-degree elevation limit.
- Suppress coincident maximum-range cards and physically unattainable high-arc cards.

## 0.5.0 — Playtest candidate

- Replaced proof-of-concept projectile data with research-informed 800 mm playability profiles.
- Calibrated HE charge velocities toward 5 km maximum-range increments and differentiated AP, carrier/cargo, and light/special families.
- Adopted the fitted Mach drag curve, research-scale launch dispersion, persistent gun/lot variation, propellant-temperature sensitivity, and wind-report uncertainty.
- Replaced the speed-squared spin placeholder with the provisional `D = 0.0083 t²` right-drift fit.
- Made D3 production magnitudes the default and removed Coriolis amplification.
- Randomized scenario truth per mission by default; fixed seeds and amplified validation now require developer mode.
- Added player-facing difficulty explanations to the F8 panel.
- Retained fail-closed compatibility for Iron Nest 1.0 build 1618.

## Known issue

The stock powder-charge lamps continue to change in exact 5 km increments; successful calculation and firing use the mod's shell-specific solver.
