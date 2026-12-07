<p align="center">
  <img src="docs/media/banner.jpg" alt="OpenTee: free, open-source golf simulator for Windows" width="100%">
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-f5c42e?style=flat-square&labelColor=111111" alt="MIT license"></a>
  <img src="https://img.shields.io/badge/Godot-4.7%20.NET-f5c42e?style=flat-square&labelColor=111111&logo=godotengine&logoColor=white" alt="Godot 4.7 .NET">
  <img src="https://img.shields.io/badge/.NET-8-f5c42e?style=flat-square&labelColor=111111&logo=dotnet&logoColor=white" alt=".NET 8">
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-f5c42e?style=flat-square&labelColor=111111" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/status-early%20development-f5c42e?style=flat-square&labelColor=111111" alt="Early development">
</p>

<p align="center">
  <b>Hit a real ball into a launch monitor and play it out on real terrain.</b><br>
  OpenTee reads the Garmin R10, Square Golf and anything that speaks the GSPro Open Connect API,<br>
  flies each shot with physics calibrated to TrackMan tour data, and plays it on courses rebuilt from USGS lidar.
</p>

<p align="center">
  <img src="docs/media/hero.webp" alt="A drive on hole 4 of Cormorant Bluffs: the tracer climbs over the 477-yard pin marker while carry and total count up" width="100%">
</p>

<p align="center">
  <a href="https://naymid.github.io/opentee/clip.html"><b>▶ Watch the full clip</b></a> · Ultra preset, 60 fps, a drive on hole 4
</p>

---

## Why it exists

Home launch monitors got affordable. Good simulator software mostly didn't, and most of it is closed.
OpenTee is the free, open alternative: MIT-licensed code, CC0 art, and courses built from public survey data,
so anyone can read how a shot is calculated, fix it, or add a course.

## What's in it

<table>
  <tr>
    <td width="50%" valign="top">
      <h3>Launch monitor input</h3>
      Garmin R10 straight from the Garmin Golf app, Square Golf and any other device through its GSPro connector,
      plus the Flight Relay and OpenGolfSim protocols. A shot flies the moment it arrives.
    </td>
    <td width="50%" valign="top">
      <h3>Ball physics you can check</h3>
      Drag and lift from Reynolds number and spin, spin decay, air density, wind, then bounce, check and roll
      per surface. Fitted to TrackMan tour averages: verified rows land within 2% on carry.
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <h3>Courses from lidar</h3>
      Ground from USGS 1 m lidar, holes, bunkers, water and trees from OpenStreetMap, natural ground from USGS
      aerial photos. The first full 18 holes are in, and the builder is in this repo.
    </td>
    <td width="50%" valign="top">
      <h3>Course play</h3>
      Stroke play from three tee sets, starting on any hole. Lies change the shot. Water drops, out of bounds,
      gimmes and pick-ups follow the rules. Putt with a launch monitor or the keyboard.
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <h3>Driving range</h3>
      Target greens, a session shot list with replay, per-club averages and spread, and every shot logged to CSV.
      A built-in shot simulator lets you play with no device at all.
    </td>
    <td width="50%" valign="top">
      <h3>Runs on a laptop</h3>
      Four graphics presets. Low holds 60+ fps at 1080p on integrated Radeon Vega 8 graphics.
      Ultra adds blade grass, leaf-card trees and screen-space lighting for gaming PCs.
    </td>
  </tr>
</table>

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/media/flight.jpg" alt="Tee shot in flight with the tracer passing in front of the pin marker"></td>
    <td width="50%"><img src="docs/media/result.jpg" alt="The ball at rest on the fairway with final carry, total, offline, apex and descent"></td>
  </tr>
  <tr>
    <td align="center"><sub>Mid-flight: launch numbers on the left, carry and total counting up live</sub></td>
    <td align="center"><sub>At rest: 265 yd carry, 298 yd total</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/media/tee3.jpg" alt="The par-3 third hole of Cormorant Bluffs above the Pacific"></td>
    <td width="50%"><img src="docs/media/range.jpg" alt="Driving range with the shot simulator and session list open"></td>
  </tr>
  <tr>
    <td align="center"><sub>Hole 3, Cormorant Bluffs</sub></td>
    <td align="center"><sub>Driving range with the shot simulator and session list</sub></td>
  </tr>
</table>

## Launch monitors

Every input becomes the same shot record: ball speed, launch, direction, spin, spin axis and, when the device
sends it, club speed, path, face and attack angle. The HUD marks spin as estimated when the device didn't measure it.

| Input | Where it listens | Use it for |
|---|---|---|
| GSPro Open Connect v1 | TCP 921 (this PC, network optional) | Any connector built for GSPro: R10 adapters, Square Golf connectors, Mevo+, MLM2PRO, SkyTrak tools, PiTrac |
| Garmin R10 via the Garmin Golf app | TCP 2483 | An R10 with nothing else installed. Off by default; turn it on in Settings |
| Flight Relay Protocol | `ws://localhost:5880/frp` | ironsight and other FRP tools |
| OpenGolfSim API | TCP 3111 | Tools that speak OpenGolfSim |

No device yet? Press **Space** to hit from the shot simulator, or send a test shot to a running game with
`dotnet run --project tools/shotsender -- driver`. Native Bluetooth drivers for the R10 and Square Golf are on the roadmap.

## Ball physics

`src/OpenTee.Physics` is a standalone C# library with no engine dependency, so it runs and tests headless.
Flight is integrated with RK4 at 1 ms steps, and a full driver shot (flight, bounces and roll) computes in about 6 ms.

| Verified row | Carry vs TrackMan | Apex vs TrackMan |
|---|---|---|
| PGA driver | −1.8% | −1.0% |
| PGA 6-iron | −0.1% | +2.9% |
| PGA 7-iron | −1.9% | −2.0% |
| LPGA driver | +1.5% | +2.7% |

The other 19 tour rows are within ±3.7% on carry. A tour driver gains 5.9% carry in Denver.

```powershell
dotnet test tests/OpenTee.Physics.Tests
dotnet run --project tools/calibrate -c Release -- --report-only   # per-club table
```

## Courses

<p align="center">
  <img src="docs/courses/cormorant_bluffs/holes.png" alt="Top-down views of all 18 holes of Cormorant Bluffs" width="88%">
</p>

| Course | Holes | Par | Yards (back / middle / forward) |
|---|---|---|---|
| **Cormorant Bluffs**, a clifftop links over the Pacific | 18 | 72 | 7,898 / 7,296 / 6,473 |

`tools/coursebuilder` (Python, build time only) turns a bounding box into a playable course: it pulls USGS 3DEP lidar
for the ground, OpenStreetMap for holes, tees, greens, fairways, bunkers, water, paths and trees, and USGS aerial
photos for natural ground and the distant backdrop. Each build writes a report and a top-down render of every hole
to `docs/courses/<id>/`. Courses ship under original names and are not affiliated with any real club.

```powershell
pip install -r tools/coursebuilder/requirements.txt
cd tools/coursebuilder; python -m coursebuilder cormorant_bluffs
```

## Graphics presets

On first launch the game measures your PC and picks a preset. You can change it any time in Settings (**G**).

| Preset | Renderer | Measured on a Ryzen 5 3500U laptop (Radeon Vega 8), 1080p |
|---|---|---|
| Low | OpenGL (Compatibility) | Course **81.7 fps** average, range 80.5 fps |
| Medium | Forward+, FSR at 77%, SSAO, blade grass and leaf-card trees near the camera | Course 32.9 fps, range 41 fps |
| High | Forward+, FSR 2 at 67%, SSIL, volumetric fog | Gaming PCs |
| Ultra | Forward+, native resolution, TAA, SSIL, longest draw distances | Gaming PCs |

Run the benchmark on your own machine and the report lands in `%APPDATA%\Godot\app_userdata\OpenTee\benchmark\`:

```powershell
Godot_v4.7.2-stable_mono_win64.exe --path game -- --course cormorant_bluffs --benchmark high
```

## Getting started

There's no installer yet, so for now you build from source. You need Windows 10 or 11, the
[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and
[Godot 4.7.2 .NET](https://godotengine.org/download/windows/) (the .NET build, not the standard one).

```powershell
git clone https://github.com/naymid/opentee.git
cd opentee
dotnet build game/OpenTee.csproj
Godot_v4.7.2-stable_mono_win64.exe --path game --headless --import   # first run only
Godot_v4.7.2-stable_mono_win64.exe --path game
```

Or open `game/project.godot` in the Godot editor and press **F5**.

### Controls

| | Range | Course |
|---|---|---|
| **Space** | Hit from the shot simulator | Hit (putt with the keyboard when the putter is selected) |
| **← / →** | | Aim |
| **↑ / ↓** | | Putt length |
| **R** / **Shift+R** | Replay / slow replay | Replay |
| **C** / **F** | Camera / free camera | Camera / free camera |
| **Tab** | Shot simulator | Shot simulator |
| **1–9** | Clubs | |
| **S** / **N** / **T** | | Scorecard / next hole / auto club |
| **G** · **H** · **F11** · **F12** | Settings · hide HUD · fullscreen · screenshot | Same |
| **Esc** | Menu | Menu |

## Project layout

```
src/OpenTee.Physics/     flight, bounce, roll and atmosphere (pure C#)
src/OpenTee.Input/       shot model and the 921 / 2483 / FRP / 3111 listeners
game/                    Godot project: range, courses, HUD, cameras, replay, presets
tools/coursebuilder/     lidar + OpenStreetMap → course package
tools/calibrate/         fits the aerodynamic constants to TrackMan data
tools/shotsender/        sends test shots to a running game
tests/                   physics and protocol tests
docs/                    benchmarks, course reports, media
```

## Roadmap

- [x] Ball physics and validation suite
- [x] Launch monitor input: Open Connect, Garmin E6 route, Flight Relay, OpenGolfSim
- [x] Driving range, replay and graphics presets
- [x] First full course, end to end
- [ ] Four more courses
- [ ] Match play, Stableford, skins, scramble and best ball for up to four players
- [ ] Hole flyovers and putting polish
- [ ] Native Bluetooth drivers for the Garmin R10 and Square Golf
- [ ] Windows installer and portable zip

## Contributing

Issues and pull requests are welcome. Two things help a lot right now: shot logs from real launch monitors
(the device's numbers next to OpenTee's carry, from `shots.csv`), and benchmark reports from gaming PCs on High and Ultra.

## Credits and license

Code is [MIT](LICENSE). Art in `game/assets` is CC0; sources are listed in [`game/assets/SOURCES.md`](game/assets/SOURCES.md).
Course packages in `game/courses/` are derived from OpenStreetMap and ship under the ODbL
([`game/courses/LICENSE.md`](game/courses/LICENSE.md)): © OpenStreetMap contributors. Elevation and imagery: USGS (public domain).

OpenTee is not affiliated with any golf course, launch monitor maker or simulator company.
Product names are used only to say what OpenTee works with.
