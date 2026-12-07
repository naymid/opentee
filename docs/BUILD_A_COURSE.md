# Build a course, share it

Every course in OpenTee is built from public data: USGS lidar for the ground, OpenStreetMap for the holes, and
USGS aerial photos for everything around them. If a course is mapped well on OpenStreetMap, you can turn it into a
playable OpenTee course in an afternoon, play it the same day, and share it so everyone else can too.

Accepted courses ship with the game under **Community courses**, with your name on them in the course menu and
in the README.

<p align="center">
  <img src="courses/torrent_pines/holes.png" alt="Top-down render of all 18 holes, as the builder writes it for every course" width="80%">
</p>

## What you need

- A copy of this repo (`git clone https://github.com/naymid/opentee.git`)
- Python 3.11 or newer, and about 1 GB of free disk for downloaded map data
- No GPU, no accounts and no API keys: every data source is public

```powershell
pip install -r tools/coursebuilder/requirements.txt
cd tools/coursebuilder
```

**For now, US courses only.** The builder uses USGS 1 m lidar and USGS aerial photos, which cover the United States.
Support for other countries' open lidar is welcome as a contribution.

**For now, 18-hole courses only.** Nine-hole support is on the roadmap.

## 1. Pick a course

Open the course on [openstreetmap.org](https://www.openstreetmap.org), click its outline, and note what's in the
address bar: `relation/21909524` or `way/123456789`. That's the course's OpenStreetMap id.

A course builds well when OpenStreetMap has:

| Needed | How it's mapped on OpenStreetMap |
|---|---|
| All 18 holes | A line from tee to green tagged `golf=hole`, with `ref` (hole number) and `par` |
| Greens, tees and fairways | Areas tagged `golf=green`, `golf=tee`, `golf=fairway` |
| Bunkers and water | `golf=bunker`, `golf=water_hazard` / `golf=lateral_water_hazard` or `natural=water` |
| Nice to have | `golf=rough`, cart paths (`golf=cartpath`), trees and woods, `handicap` on each hole |

Missing pieces? Add them on OpenStreetMap first, using its built-in editor and the aerial photo as a guide
(the [golf tagging guide](https://wiki.openstreetmap.org/wiki/Tag:leisure%3Dgolf_course) shows how). Every hole
you map improves golf maps for everyone, not only OpenTee.

You can also check the lidar for the area on the [USGS Lidar Explorer](https://apps.nationalmap.gov/lidar-explorer/).
Lidar from 2015 or later (quality level QL1 or QL2) gives the best greens.

## 2. Give it its own name

Real course and tour names are trademarks, so OpenTee courses never use them. A play on the real name is the house
style: Gravel Beach, Jawgrass, Deathpage Black. Make sure it isn't the name of another real course (a quick web
search is enough). The builder refuses well-known course and tour names.

## 3. Create the config

```powershell
python -m coursebuilder new heron_point --osm relation/123456 --name "Heron Point" --subtitle "Tidal marsh links" --author your-github-handle
```

This finds the course, works out its map projection, counts the holes OpenStreetMap has, and writes
`tools/coursebuilder/courses/heron_point.json`. If holes are missing, it tells you which.

Options you can add to the config by hand:

| Key | What it does |
|---|---|
| `"ocean": {"side": "west", "below_m": 1.0}` | For coastal courses: low ground connected to that edge of the map becomes sea. Lidar often flattens the sea to about 1.2 m, so raise `below_m` if the report says 0% ocean |
| `"margin_m": 220` | How far past the course boundary the playable ground reaches |
| `"backdrop_km": 5.0` | Size of the distant scenery around the course |
| `"default_tree": "broadleaf"` | `conifer` (default), `broadleaf` or `palm`: the tree type where the map doesn't say |
| `"hole_overrides": {"7": {"par": 3, "handicap": 17}}` | Fix a hole's par or handicap when the map has it wrong |
| `"holes_where": {"key": "golf:course:name", "match": "^Black$"}` | For clubs with more than one course in the same outline, or a short course whose holes reuse the same numbers: keep only this course's holes (`match` or `exclude`, a regex on that tag; a hole without the tag counts as an empty value). `new` lists the values it finds |
| `"hole_corridor_m": 80` | With `holes_where`: how far either side of each hole line the course reaches |
| `"max_tee_behind_yd": 35` | Ignore tee boxes more than this far behind the start of the hole line (stray or practice tees) |
| `"hole_ref_regex": "^([0-9]+) - "` | When hole numbers are tagged oddly (e.g. `ref=1 - #2`): a regex whose first group is the hole number |

## 4. Build it into your game

```powershell
python -m coursebuilder heron_point --out user --zip
```

The first build downloads lidar, imagery and map data (a few minutes; later builds take seconds). The course goes
straight into your OpenTee courses folder, so open the game, press **Esc** for the menu and it's under
**Your courses**. `--zip` also writes `dist/courses/heron_point.zip` for sharing.

## 5. Check it

The build writes a report and pictures to `docs/courses/heron_point/`:

- `report.md`: holes found, par, yardage per tee, tee boxes and pins per hole, trees and buildings placed
- `holes.png`: a top-down view of every hole
- `overview.png`: the whole course

Then play it. Things worth checking on every hole: the tee markers sit on the tee box, the green has the right
shape, the pins are on the green, fairways aren't full of trees, and water is where it should be. Most problems
come from the map: fix them on OpenStreetMap, wait a few minutes, delete `tools/coursebuilder/.cache` and build again.

## 6. Share it

**Submit it to OpenTee** (it ships with the game for everyone):
open a [Submit a course](https://github.com/naymid/opentee/issues/new?template=course_submission.yml) issue and
attach `dist/courses/heron_point.zip` and `docs/courses/heron_point/holes.png`. Or, if you know git, build with
`--out community` and open a pull request with the config, `game/courses/community/heron_point/` and
`docs/courses/heron_point/`.

Once it's been played and reviewed, it goes into **Community courses** with "Built by" and your name in the game,
and it's listed in the README.

**Or share it directly:** send the zip to anyone. They install it the same way.

## Installing a course someone shared

1. Download the course's `.zip`.
2. In OpenTee, press **Esc**, then **Open courses folder**.
3. Drop the zip (or the unzipped folder) in there and press **Refresh**.

The folder is `%APPDATA%\Godot\app_userdata\OpenTee\courses`. Zips are unpacked on the next refresh.

## Licenses

Course packages are made from OpenStreetMap data, so they're released under the
[Open Database License](https://opendatacommons.org/licenses/odbl/) with the credit
"© OpenStreetMap contributors"; the builder adds it to every package. USGS elevation and imagery are public domain.
Your config file is MIT like the rest of the code. By submitting a course you agree to release it under these terms.
