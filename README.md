# OpenTee

A free, open-source golf simulator for Windows. It reads shots from home launch monitors
(Garmin R10 and Square Golf first, plus anything that speaks the GSPro Open Connect API),
flies them with validated ball physics, and plays them on a driving range and on courses
rebuilt from public survey data.

Status: early development. Ball physics, launch monitor input, the driving range and the first full 18-hole course work; four more courses are next.

## Ball physics

`src/OpenTee.Physics` is a standalone C# library (no engine dependency):

- Flight: drag and lift from Reynolds number and spin ratio, spin decay, air density from
  temperature, altitude and humidity, and a height-dependent wind profile. RK4 at 1 ms.
- Ground: Penner-style bounce (speed-dependent restitution, landing crater, spin-dependent
  friction), skid-then-roll with check and spin-back, per-surface properties, course firmness,
  and Stimpmeter-based green speed with slope break.
- A full driver shot (flight, bounces, roll) computes in about 6 ms.

The aerodynamic constants are fitted to TrackMan tour averages with `tools/calibrate`:

| Verified row | Carry vs TrackMan | Apex vs TrackMan |
|---|---|---|
| PGA driver | −1.8% | −1.0% |
| PGA 6-iron | −0.1% | +2.9% |
| PGA 7-iron | −1.9% | −2.0% |
| LPGA driver | +1.5% | +2.7% |

The other 19 tour rows are within ±3.7% on carry. A tour driver gains 5.9% carry in Denver.

```
dotnet test tests/OpenTee.Physics.Tests
dotnet run --project tools/calibrate -c Release -- --report-only   # per-club table
dotnet run --project tools/calibrate -c Release -- --ground        # bounce/roll diagnostics
```

## Launch monitor input

`src/OpenTee.Input` listens for shots and turns every source into one shot record:

| Input | Port | Covers |
|---|---|---|
| GSPro Open Connect v1 | TCP 921 (this PC; network optional) | Any connector that targets GSPro: R10 adapters, Square Golf connectors, Mevo+, MLM2PRO, SkyTrak tools, PiTrac |
| Garmin R10 through the Garmin Golf app (E6 route) | TCP 2483 | R10 with no other software. Off by default; turn it on in Settings |
| Flight Relay Protocol | ws://localhost:5880/frp | ironsight and other FRP tools |
| OpenGolfSim API | TCP 3111 | Tools that speak OpenGolfSim |

`dotnet run --project tools/shotsender -- driver` sends a test shot to a running game.

## Driving range

`game/` is a Godot 4.7 .NET project. A shot flies the moment it arrives, with a tracer, and the
auto camera cuts from the tee to a landing view. The numbers bar shows ball data, results and club
data, and says whether spin was measured or estimated. Every shot is appended to `shots.csv` in
the user data folder.

Keys: Space hit (shot simulator) · R replay (Shift+R slow) · C camera · F free camera ·
Tab simulator · 1–9 clubs · G settings · H hide HUD · F11 fullscreen · F12 screenshot.

Graphics presets (on first launch the game measures the PC and picks one):

| Preset | Renderer | Measured on a Ryzen 5 3500U with Radeon Vega 8, 1080p |
|---|---|---|
| Low | OpenGL (Compatibility), native resolution | 80.5 fps average, 95% of frames under 13.9 ms |
| Medium | Forward+, FSR at 77%, SSAO | 41 fps (aimed at GTX 1060-class cards) |
| High | Forward+, FSR 2 at 67%, SSIL, volumetric fog, blade grass, leaf-card trees | for gaming PCs |
| Ultra | Forward+, native, TAA, SSIL | for gaming PCs |

Reports and frames are in `docs/benchmarks/`. To run your own:

```
dotnet build game/OpenTee.csproj
Godot_v4.7.2-stable_mono_win64.exe --path game -- --benchmark high
```

The report is written to `%APPDATA%/Godot/app_userdata/OpenTee/benchmark/`.

## Courses

Courses are rebuilt from public survey data by `tools/coursebuilder` (Python, build time only; players
never need Python): USGS 3DEP 1 m lidar for the ground, USGS aerial photos for natural ground and the
distant backdrop, and OpenStreetMap for holes, tees, greens, fairways, bunkers, water, paths and trees.
Each course ships under an original name and is not affiliated with the real club.

| Course | Holes | Par | Yards (back / middle / forward) |
|---|---|---|---|
| Cormorant Bluffs, clifftop links over the Pacific | 18 | 72 | 7,898 / 7,296 / 6,473 |

```
pip install -r tools/coursebuilder/requirements.txt
cd tools/coursebuilder && python -m coursebuilder cormorant_bluffs   # writes game/courses/cormorant_bluffs
```

The build report and top-down renders of every hole are in `docs/courses/<id>/`.

Course play: stroke play from back, middle or forward tees, starting on any hole. The pin of the day
moves each day. Lies change the shot (rough, deep rough, bunker, trees). The rules cover holing out
(the cup captures the ball by speed and line), a gimme inside 0.9 m, water and penalty areas (one-stroke
drop), out of bounds (stroke and distance), and a pick-up at double par. Auto club selection suggests a
club for the distance. Putting works from a launch monitor or with the keyboard.

Course keys: Space hit (putt with the keyboard when the putter is selected) · ←/→ aim · ↑/↓ putt length ·
S scorecard · N next hole · T auto club · R replay · Esc menu.

On the Ryzen 5 3500U / Vega 8 at 1080p (`docs/benchmarks/2026-12-07-vega8-course/`), the course runs at
**81.7 fps on Low** (95% of frames under 14.6 ms; Low renders courses at 85%) and 32.9 fps on Medium
(Medium adds blade grass, leaf-card trees and bushes). Example Ultra renders are in `docs/renders/2026-12-07/`.
A course loads in about 1.2 s.

```
Godot_v4.7.2-stable_mono_win64.exe --path game -- --course cormorant_bluffs --benchmark low
```

## License

Code: MIT. Art in `game/assets` is CC0 (see `game/assets/SOURCES.md`). Course packages in `game/courses/` are derived from OpenStreetMap and ship under the ODbL (see `game/courses/LICENSE.md`); © OpenStreetMap contributors, elevation and imagery USGS (public domain).
Not affiliated with any golf course, launch monitor maker or simulator company.
