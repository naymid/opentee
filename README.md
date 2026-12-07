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
  <img src="docs/media/hero.gif" alt="A drive on hole 4 of Torrent Pines: the tracer climbs over the 477-yard pin marker while carry and total count up" width="100%">
</p>

<p align="center">
  <a href="https://naymid.github.io/opentee/clip.html"><b>▶ Full quality, 60 fps</b></a> · a drive on hole 4, Ultra preset
</p>

<p align="center">
  <b>Your home course could be next.</b> Every OpenTee course is built from public map and lidar data, and the builder is in this repo.<br>
  <a href="docs/BUILD_A_COURSE.md"><b>Build a course and share it →</b></a>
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
      <h3>Build your own courses</h3>
      Ground from USGS 1 m lidar, holes, bunkers, water and trees from OpenStreetMap, natural ground from USGS
      aerial photos. Three commands turn a mapped course into a playable one, and a zip shares it with anyone.
    </td>
    <td width="50%" valign="top">
      <h3>Course play</h3>
      Twenty 18-hole courses from three tee sets, 18 holes or either nine. Up to four players take turns on one
      launch monitor: stroke play, match play, Stableford, skins, scramble or best ball, with handicaps, mulligans
      and gimmes. A map of the hole tracks every shot. Lies change the shot, and drops follow the rules.
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <h3>Driving range</h3>
      Target greens, a session shot list with replay, per-club averages and spread, and every shot logged to CSV.
      Closest-to-the-pin and long-drive games. A built-in shot simulator lets you play with no device at all.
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
    <td width="50%"><img src="docs/media/tee3.jpg" alt="The par-3 third hole of Torrent Pines above the Pacific"></td>
    <td width="50%"><img src="docs/media/range.jpg" alt="Driving range with the shot simulator and session list open"></td>
  </tr>
  <tr>
    <td align="center"><sub>Hole 3, Torrent Pines</sub></td>
    <td align="center"><sub>Driving range with the shot simulator and session list</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/media/players.jpg" alt="Four players on the first tee of Kiwi Island: Cy is up, two balls already down the fairway marked in their players' colours"></td>
    <td width="50%"><img src="docs/media/matchcard.jpg" alt="Match play scorecard on Oakmound with stroke indexes, handicaps and the match row"></td>
  </tr>
  <tr>
    <td align="center"><sub>Four players, one launch monitor: each ball carries its player's colour</sub></td>
    <td align="center"><sub>Match play with handicaps: Ann gets a stroke on holes 1–3 and goes 3 up</sub></td>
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

## Courses: build them, share them

OpenTee's course library is meant to be built by its players. If a course is mapped on OpenStreetMap, the builder
turns it into a playable course from USGS lidar, OpenStreetMap and USGS aerial photos, with no art skills and no
paid data. You play it the same day, and if you submit it, it ships with the game for everyone with your name on it.

<p align="center">
  <img src="docs/courses/torrent_pines/holes.png" alt="Top-down views of all 18 holes of Torrent Pines, as the builder renders every course" width="88%">
</p>

| Course | Built by | Holes | Par | Yards (back / middle / forward) |
|---|---|---|---|---|
| **Torrent Pines**, clifftop links over the Pacific | OpenTee | 18 | 72 | 7,836 / 7,255 / 6,473 |
| **Gravel Beach**, cliffside holes along a Pacific bay | OpenTee | 18 | 72 | 7,046 / 6,389 / 5,882 |
| **Augustine National**, rolling pinewoods and a creek-crossed back nine | OpenTee | 18 | 72 | 7,515 / 7,028 / 6,960 |
| **Jawgrass**, lagoons, waste bunkers and an island green | OpenTee | 18 | 72 | 7,127 / 6,170 / 5,419 |
| **Deathpage Black**, big bunkers and hard climbs through oak woods | OpenTee | 18 | 71 | 7,443 / 6,910 / 6,605 |
| **Placid Dunes**, links on towering Pacific bluffs and sand dunes | OpenTee | 18 | 71 | 6,460 / 5,868 / 5,618 |
| **Bandit Dunes**, wind-scoured links over Pacific dunes and gorse | OpenTee | 18 | 72 | 7,035 / 6,492 / 5,980 |
| **Spyhole Hill**, sandy holes by the sea, then deep pine forest | OpenTee | 18 | 72 | 6,884 / 6,088 / 5,483 |
| **Crisis Point**, cliffside Pacific links through windblown cypress | OpenTee | 18 | 72 | 6,512 / 6,124 / 5,969 |
| **Rivetta Canyon**, a canyon course of kikuyu rough and barranca | OpenTee | 18 | 71 | 7,300 / 6,615 / 6,292 |
| **Oakmound**, fast greens and church-pew bunkers on rolling ground | OpenTee | 18 | 70 | 7,194 / 6,624 / 6,170 |
| **Shinnerock Hills**, windswept links-style hills, firm and fast | OpenTee | 18 | 70 | 7,227 / 6,931 / 6,692 |
| **Winged Boot West**, narrow fairways and small sloping greens in old parkland | OpenTee | 18 | 70 | 7,309 / 6,508 / 5,972 |
| **Ballstroll Lower**, long, heavy-rough parkland with two par-5s to finish | OpenTee | 18 | 70 | 7,335 / 6,645 / 6,203 |
| **Pine Alley**, carries over sand and scrub in the pine barrens | OpenTee | 18 | 70 | 7,116 / 6,795 / 6,604 |
| **Pinehurl**, crowned greens, pine straw and wiregrass sand | OpenTee | 18 | 72 | 7,306 (one tee set mapped) |
| **Kiwi Island**, windswept dunes links along the open Atlantic | OpenTee | 18 | 72 | 7,466 / 6,591 / 6,184 |
| **Harbor Frown**, tight oak-lined shotmaking beside a lighthouse sound | OpenTee | 18 | 71 | 6,628 / 5,658 / 5,472 |
| **Bay Chill**, lake-lined Florida test with a watery finish | OpenTee | 18 | 72 | 7,229 / 6,433 / 5,726 |
| **Mudfield Village**, rolling parkland with creeks and a famous par 3 | OpenTee | 18 | 72 | 7,549 / 6,727 / 5,987 |
| **Yours?** [Build one →](docs/BUILD_A_COURSE.md) | | | | |

<table>
  <tr>
    <td width="50%"><img src="docs/media/gravel7.jpg" alt="Gravel Beach hole 7, a short par 3 to a green on the edge of the bay"></td>
    <td width="50%"><img src="docs/media/jawgrass17.jpg" alt="Jawgrass hole 17, a par 3 to an island green across a lagoon"></td>
  </tr>
  <tr>
    <td align="center"><sub>Gravel Beach, hole 7: 108 yd downhill to the edge of the bay</sub></td>
    <td align="center"><sub>Jawgrass, hole 17: 135 yd to the island green</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/media/augustine12.jpg" alt="Augustine National hole 12, a par 3 over a creek to a shallow green under pines"></td>
    <td width="50%"><img src="docs/media/deathpage4.jpg" alt="Deathpage Black hole 4, a par 5 climbing through oak woods to a wall of bunkers"></td>
  </tr>
  <tr>
    <td align="center"><sub>Augustine National, hole 12: over the creek to a shallow green</sub></td>
    <td align="center"><sub>Deathpage Black, hole 4: 518 yd, uphill to a wall of bunkers</sub></td>
  </tr>
</table>

### Make one in an afternoon

```powershell
pip install -r tools/coursebuilder/requirements.txt
cd tools/coursebuilder
python -m coursebuilder new heron_point --osm relation/123456 --name "Heron Point" --author your-github-handle
python -m coursebuilder heron_point --out user --zip
```

`new` finds the course on OpenStreetMap and checks that all 18 holes are mapped. The build drops the course straight
into your game (under **Your courses** in the menu), writes a top-down render of every hole so you can check it, and
zips it for sharing. Then [submit it](https://github.com/naymid/opentee/issues/new?template=course_submission.yml)
and it joins **Community courses**. The full walkthrough, including how to fix a course's map, is in
[docs/BUILD_A_COURSE.md](docs/BUILD_A_COURSE.md).

### Play a course someone shared

Press **Esc**, click **Open courses folder**, drop in the course's `.zip` and press **Refresh**.

Courses go by a play on the real name (never the real one) and aren't affiliated with any real club. The builder covers US courses for now
(that's where the open 1 m lidar is); support for other countries' open lidar is a great first contribution.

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
Godot_v4.7.2-stable_mono_win64.exe --path game -- --course torrent_pines --benchmark high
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
| **C** / **F** | Camera (broadcast, follow ball, tee, landing) / free camera | Same |
| **Tab** | Shot simulator | Shot simulator |
| **1–9** | Clubs | |
| **S** / **M** / **N** / **T** | | Scorecard / hole map / next hole / auto club |
| **U** / **P** / **Enter** | **P** cycles the range games, **Enter** starts a new one | Mulligan / pick the scramble shot / confirm |
| **G** · **H** · **F11** · **F12** | Settings · hide HUD · fullscreen · screenshot | Same |
| **Esc** | Menu | Menu |

## Project layout

```
src/OpenTee.Physics/     flight, bounce, roll and atmosphere (pure C#)
src/OpenTee.Input/       shot model and the 921 / 2483 / FRP / 3111 listeners
game/                    Godot project: range, courses, HUD, cameras, replay, presets
game/courses/community/  courses built and shared by players
tools/coursebuilder/     lidar + OpenStreetMap → course package (new, build, --out user, --zip)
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
- [x] Build your own course and install shared ones from a zip
- [x] Twenty courses, from Torrent Pines and Gravel Beach to Pine Alley and Kiwi Island
- [x] Up to four players: stroke, match play, Stableford, skins, scramble and best ball
- [x] Range games: closest to the pin and long drive
- [ ] Everything the community builds
- [ ] Nine-hole courses, and courses outside the US from other countries' open lidar
- [ ] Online play
- [ ] Hole flyovers and putting polish
- [ ] Native Bluetooth drivers for the Garmin R10 and Square Golf
- [ ] Windows installer and portable zip

## Contributing

Issues and pull requests are welcome. What helps most right now:

1. **Courses.** Build one from your local course and [submit it](https://github.com/naymid/opentee/issues/new?template=course_submission.yml).
   Mapping a course's holes on OpenStreetMap counts too: it's the first step for anyone who builds it.
2. **Shot logs from real launch monitors:** the device's numbers next to OpenTee's carry, from `shots.csv`.
3. **Benchmark reports** from gaming PCs on High and Ultra.

## Credits and license

Code is [MIT](LICENSE). Art in `game/assets` is CC0; sources are listed in [`game/assets/SOURCES.md`](game/assets/SOURCES.md).
Course packages in `game/courses/` are derived from OpenStreetMap and ship under the ODbL
([`game/courses/LICENSE.md`](game/courses/LICENSE.md)): © OpenStreetMap contributors. Elevation and imagery: USGS (public domain).

OpenTee is not affiliated with any golf course, launch monitor maker or simulator company.
Product names are used only to say what OpenTee works with.
