# OpenTee

A free, open-source golf simulator for Windows. It reads shots from home launch monitors
(Garmin R10 and Square Golf first, plus anything that speaks the GSPro Open Connect API),
flies them with validated ball physics, and plays them on a driving range and on courses
rebuilt from public survey data.

Status: early development. Ball physics, launch monitor input and the driving range work; courses are next.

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
| High | Forward+, FSR 2 at 67%, SDFGI, volumetric fog | for gaming PCs |
| Ultra | Forward+, native, TAA, SSIL | for gaming PCs |

Reports and frames are in `docs/benchmarks/`. To run your own:

```
dotnet build game/OpenTee.csproj
Godot_v4.7.2-stable_mono_win64.exe --path game -- --benchmark high
```

The report is written to `%APPDATA%/Godot/app_userdata/OpenTee/benchmark/`.

## License

Code: MIT. Art in `game/assets` is CC0 (see `game/assets/SOURCES.md`). Course data derived from OpenStreetMap will ship under ODbL in `courses/`.
Not affiliated with any golf course, launch monitor maker or simulator company.
