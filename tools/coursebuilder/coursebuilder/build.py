"""Builds a playable course package from a course config, USGS 3DEP elevation, NAIP imagery and OpenStreetMap.

Frames: UTM metres for all geometry work. The package uses the physics frame: X = north, Y = elevation (m above
sea level), Z = east, with the origin at the centre of the detail grid. Godot shows it as x = east, z = -north.
"""
from __future__ import annotations

import argparse
import gzip
import json
import math
import os
import re
import sys
import time
import zipfile
from pathlib import Path

import numpy as np
import pyproj
import rasterio
from PIL import Image, ImageDraw, ImageFont
from rasterio.features import rasterize
from rasterio.transform import from_origin
from scipy import ndimage
from shapely import STRtree, contains_xy
from shapely.geometry import LineString, MultiPolygon, Point, Polygon, box
from shapely.ops import polygonize, unary_union

from . import sources

ROOT = Path(__file__).resolve().parents[3]
COURSES_OUT = ROOT / "game" / "courses"
DOCS_OUT = ROOT / "docs" / "courses"
CONFIGS = Path(__file__).resolve().parent.parent / "courses"

# Look classes (low 7 bits of the surface map). 0-11 match OpenTee.Physics.Surface.
FAIRWAY, TEE, FIRSTCUT, ROUGH, DEEPROUGH, FRINGE, GREEN, BUNKER, CARTPATH, WATER, OOB, TREES = range(12)
ROAD, SCRUB, BEACH, HARDSCAPE, OCEAN, BARE = range(12, 18)
OUTSIDE = 0x80  # set when the cell is outside the course boundary (out of bounds)

LOOK_COLOURS = {
    FAIRWAY: (92, 158, 62), TEE: (104, 170, 70), FIRSTCUT: (80, 140, 55), ROUGH: (66, 118, 46),
    DEEPROUGH: (84, 104, 50), FRINGE: (98, 168, 72), GREEN: (118, 190, 82), BUNKER: (226, 210, 168),
    CARTPATH: (150, 146, 138), WATER: (50, 92, 120), OOB: (120, 120, 90), TREES: (46, 78, 38),
    ROAD: (96, 96, 98), SCRUB: (122, 120, 84), BEACH: (214, 198, 160), HARDSCAPE: (160, 156, 150),
    OCEAN: (30, 70, 104), BARE: (168, 140, 104),
}

ROAD_WIDTHS = {
    "motorway": 14, "trunk": 12, "primary": 9, "primary_link": 6, "secondary": 8, "secondary_link": 6,
    "tertiary": 7, "tertiary_link": 5, "residential": 6, "unclassified": 5, "service": 4, "living_street": 5,
    "pedestrian": 4,
}
TRAIL_WIDTHS = {"footway": 1.4, "path": 1.2, "track": 2.5, "steps": 1.5, "cycleway": 2.0, "bridleway": 1.5}

IMPORT_SETTINGS = """[remap]

importer="texture"
type="CompressedTexture2D"

[params]

compress/mode=2
mipmaps/generate=true
detect_3d/compress_to=0
"""

HEIGHT_RES = 1.0      # m, height grid spacing
SURFACE_RES = 0.5     # m, surface map spacing
STRIPE_RES = 4.0      # m, mowing-direction map spacing
BACKDROP_RES = 10.0   # m


# ---------------------------------------------------------------- geometry helpers

class Frame:
    def __init__(self, epsg: int):
        self.fwd = pyproj.Transformer.from_crs(4326, epsg, always_xy=True)
        self.inv = pyproj.Transformer.from_crs(epsg, 4326, always_xy=True)
        self.oe = self.on = 0.0

    def xy(self, pts):
        return [self.fwd.transform(p["lon"], p["lat"]) for p in pts if p]

    def local(self, e: float, n: float) -> tuple[float, float]:
        """UTM easting/northing -> physics (X = north, Z = east)."""
        return n - self.on, e - self.oe


def way_geom(e: dict, fr: Frame, area: bool):
    pts = fr.xy(e.get("geometry") or [])
    if len(pts) < 2:
        return None
    if area and len(pts) >= 4 and pts[0] == pts[-1]:
        poly = Polygon(pts).buffer(0)
        return poly if not poly.is_empty else None
    return LineString(pts)


def relation_geom(e: dict, fr: Frame):
    outers, inners = [], []
    for m in e.get("members", []):
        if m.get("type") != "way" or not m.get("geometry"):
            continue
        pts = fr.xy(m["geometry"])
        if len(pts) < 2:
            continue
        (inners if m.get("role") == "inner" else outers).append(LineString(pts))
    outer = unary_union(list(polygonize(outers))) if outers else None
    if outer is None or outer.is_empty:
        return None
    if inners:
        inner = unary_union(list(polygonize(inners)))
        if not inner.is_empty:
            outer = outer.difference(inner)
    return outer.buffer(0)


def element_geom(e: dict, fr: Frame, area: bool = True):
    if e["type"] == "way":
        return way_geom(e, fr, area)
    if e["type"] == "relation":
        return relation_geom(e, fr)
    if e["type"] == "node":
        x, y = fr.fwd.transform(e["lon"], e["lat"])
        return Point(x, y)
    return None


def polys(geoms):
    out = []
    for g in geoms:
        if g is None or g.is_empty:
            continue
        if isinstance(g, (Polygon, MultiPolygon)):
            out.append(g)
    return out


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return t * t * (3 - 2 * t)


# ---------------------------------------------------------------- the build

class Builder:
    def __init__(self, cfg: dict, out_root: Path = COURSES_OUT):
        self.cfg = cfg
        self.id = cfg["id"]
        self.fr = Frame(cfg["utm_epsg"])
        self.report: list[str] = []
        self.out = out_root / self.id
        self.docs = DOCS_OUT / self.id
        # Godot import settings only matter for packages that ship inside the game project.
        self.in_project = (ROOT / "game") in self.out.resolve().parents

    def hole_selected(self, tags: dict) -> bool:
        """holes_where picks one course's holes when several share an outline:
        {"key": "golf:course:name", "match": "^Black$"} or {"key": "...", "exclude": "Par 3"} (regular expressions)."""
        sel = self.cfg.get("holes_where")
        if not sel:
            return True
        v = str(tags.get(sel["key"], ""))
        if "match" in sel and not re.search(sel["match"], v):
            return False
        if "exclude" in sel and re.search(sel["exclude"], v):
            return False
        return True

    def log(self, msg: str):
        print(msg)
        self.report.append(msg)

    # ---- 1. outline and grid
    def outline(self):
        oc = self.cfg["osm_course"]
        data = sources.overpass(f"[out:json][timeout:180];{oc['type']}({oc['id']});out geom;")
        el = next(e for e in data["elements"] if e["type"] == oc["type"])
        self.course = element_geom(el, self.fr)
        if self.course is None or self.course.is_empty or self.course.area < 10000:
            raise SystemExit("course outline could not be assembled")
        if self.cfg.get("holes_where"):
            # Several courses share one outline (36-hole clubs, park complexes): keep the ground around this
            # course's holes. Holes of the other courses end up outside the boundary.
            hd = sources.overpass(f"[out:json][timeout:180];{oc['type']}({oc['id']});map_to_area->.a;way(area.a)[golf=hole];out geom;")
            lines = [element_geom(e, self.fr, area=False) for e in hd["elements"] if self.hole_selected(e.get("tags", {}))]
            lines = [ln for ln in lines if isinstance(ln, LineString)]
            if len(lines) < 18:
                raise SystemExit(f"holes_where matched {len(lines)} hole lines, need 18")
            corridor = self.cfg.get("hole_corridor_m", 80)
            zone = unary_union([ln.buffer(corridor) for ln in lines]).buffer(30).buffer(-30)
            before = self.course.area
            self.course = self.course.intersection(zone).buffer(0)
            self.log(f"Outline trimmed to this course's holes: {before / 10000:.0f} ha -> {self.course.area / 10000:.0f} ha")
        minx, miny, maxx, maxy = self.course.bounds
        m = self.cfg.get("margin_m", 200)
        self.xmin = math.floor((minx - m) / 2) * 2
        self.ymin = math.floor((miny - m) / 2) * 2
        self.xmax = math.ceil((maxx + m) / 2) * 2
        self.ymax = math.ceil((maxy + m) / 2) * 2
        self.fr.oe = round((self.xmin + self.xmax) / 2)
        self.fr.on = round((self.ymin + self.ymax) / 2)
        self.cols = int(round((self.xmax - self.xmin) / HEIGHT_RES)) + 1
        self.rows = int(round((self.ymax - self.ymin) / HEIGHT_RES)) + 1
        self.scols = int(round((self.xmax - self.xmin) / SURFACE_RES)) + 1
        self.srows = int(round((self.ymax - self.ymin) / SURFACE_RES)) + 1
        # Transforms whose pixel centres sit on grid nodes.
        self.h_tf = from_origin(self.xmin - HEIGHT_RES / 2, self.ymax + HEIGHT_RES / 2, HEIGHT_RES, HEIGHT_RES)
        self.s_tf = from_origin(self.xmin - SURFACE_RES / 2, self.ymax + SURFACE_RES / 2, SURFACE_RES, SURFACE_RES)
        self.log(f"Course outline: {self.course.area / 10000:.1f} ha; grid {self.xmax - self.xmin:.0f} x {self.ymax - self.ymin:.0f} m "
                 f"({self.cols} x {self.rows} heights, {self.scols} x {self.srows} surface cells)")

    # ---- 2. map features
    def features(self):
        lo_w, lo_s = self.fr.inv.transform(self.xmin, self.ymin)
        lo_e, lo_n = self.fr.inv.transform(self.xmax, self.ymax)
        bb = f"{lo_s:.6f},{lo_w:.6f},{lo_n:.6f},{lo_e:.6f}"
        q = (f"[out:json][timeout:240];("
             f'nwr["golf"]({bb});nwr["natural"]({bb});nwr["landuse"]({bb});way["highway"]({bb});'
             f'way["building"]({bb});relation["building"]({bb});nwr["leisure"]({bb});nwr["amenity"="parking"]({bb});'
             f");out geom;")
        self.elements = sources.overpass(q)["elements"]
        self.log(f"OpenStreetMap: {len(self.elements)} elements")

    # ---- 3. elevation
    def elevation(self):
        bbox = (self.xmin - HEIGHT_RES / 2, self.ymin - HEIGHT_RES / 2, self.xmax + HEIGHT_RES / 2, self.ymax + HEIGHT_RES / 2)
        path = sources.elevation(bbox, self.cfg["utm_epsg"], self.cols, self.rows)
        with rasterio.open(path) as ds:
            h = ds.read(1).astype(np.float64)
        if h.shape != (self.rows, self.cols):
            raise SystemExit(f"elevation size {h.shape} != {(self.rows, self.cols)}")
        bad = ~np.isfinite(h) | (h < -500) | (h > 9000)
        self.ocean = self._ocean_mask(h, bad, HEIGHT_RES)
        h[self.ocean] = -1.2
        bad &= ~self.ocean
        if bad.any():
            idx = ndimage.distance_transform_edt(bad, return_distances=False, return_indices=True)
            h = h[tuple(idx)]
        self.h = h
        land = ~self.ocean
        self.log(f"Elevation (USGS 3DEP 1 m): {h[land].min():.1f} to {h[land].max():.1f} m; ocean {self.ocean.mean() * 100:.0f}% of grid")

    def _ocean_mask(self, h, bad, res):
        oc = self.cfg.get("ocean")
        if not oc:
            return np.zeros(h.shape, bool)
        low = bad | (np.nan_to_num(h, nan=-10) < oc.get("below_m", 1.0))
        lab, n = ndimage.label(low)
        side = {"west": lab[:, 0], "east": lab[:, -1], "north": lab[0, :], "south": lab[-1, :]}[oc["side"]]
        keep = set(int(v) for v in np.unique(side) if v)
        # Only large connected bodies count as ocean (not a low spot near the shore).
        sizes = ndimage.sum(np.ones_like(lab), lab, index=list(keep)) if keep else []
        keep = {k for k, s in zip(keep, np.atleast_1d(sizes)) if s * res * res > 20000}
        return np.isin(lab, list(keep)) if keep else np.zeros(h.shape, bool)

    # ---- 4. classify map features
    def classify(self):
        f = {k: [] for k in ("fairway", "green", "tee", "bunker", "water", "cartpath", "rough", "wood", "scrub", "beach",
                             "bare", "grass", "road", "trail", "building", "parking", "hole", "pin", "tree", "cliff")}
        for e in self.elements:
            t = e.get("tags", {})
            golf, nat, lu = t.get("golf"), t.get("natural"), t.get("landuse")
            hw = t.get("highway")
            if golf == "hole":
                if not self.hole_selected(t):
                    continue
                g = element_geom(e, self.fr, area=False)
                if isinstance(g, LineString):
                    f["hole"].append((g, t))
                continue
            if golf == "pin" and e["type"] == "node":
                f["pin"].append(element_geom(e, self.fr))
                continue
            if nat == "tree" and e["type"] == "node":
                f["tree"].append((element_geom(e, self.fr), t))
                continue
            if golf == "cartpath" or (hw and t.get("golf") == "cartpath"):
                f["cartpath"].append(element_geom(e, self.fr, area=False))
                continue
            if golf in ("fairway", "green", "tee", "bunker", "rough"):
                f[golf].append(element_geom(e, self.fr))
            elif golf in ("water_hazard", "lateral_water_hazard") or nat == "water":
                f["water"].append(element_geom(e, self.fr))
            elif nat in ("wood",) or lu == "forest":
                f["wood"].append(element_geom(e, self.fr))
            elif nat in ("scrub", "heath", "grassland"):
                f["scrub"].append(element_geom(e, self.fr))
            elif nat in ("beach", "sand"):
                f["beach"].append(element_geom(e, self.fr))
            elif nat in ("bare_rock", "scree"):
                f["bare"].append(element_geom(e, self.fr))
            elif nat == "cliff":
                g = element_geom(e, self.fr, area=False)
                if g is not None:
                    f["cliff"].append(g.buffer(3.0))
            elif lu in ("grass", "recreation_ground", "meadow", "village_green") or t.get("leisure") in ("park", "pitch"):
                f["grass"].append(element_geom(e, self.fr))
            elif "building" in t:
                f["building"].append((element_geom(e, self.fr), t))
            elif t.get("amenity") == "parking":
                f["parking"].append(element_geom(e, self.fr))
            elif hw in ROAD_WIDTHS:
                g = element_geom(e, self.fr, area=False)
                if g is not None:
                    f["road"].append(g.buffer(ROAD_WIDTHS[hw] / 2, cap_style="flat"))
            elif hw in TRAIL_WIDTHS:
                g = element_geom(e, self.fr, area=False)
                if g is not None:
                    f["trail"].append(g.buffer(TRAIL_WIDTHS[hw] / 2))
        for k in ("fairway", "green", "tee", "bunker", "water", "rough", "wood", "scrub", "beach", "bare", "grass", "parking"):
            f[k] = polys(f[k])
        f["cartpath"] = [g.buffer(1.3) if isinstance(g, LineString) else g for g in f["cartpath"] if g is not None]
        self.f = f
        self.log("Features: " + ", ".join(f"{len(v)} {k}" for k, v in f.items() if v))
        self._extend_outline()

    def _extend_outline(self):
        """OSM course outlines often stop short of back tees and the first stretch of a hole. Grow the
        outline to cover this course's tee boxes and a corridor along each hole line, so that ground is
        mown turf in bounds rather than natural ground outside the course."""
        near = self.course.buffer(15)
        lines = [ln for ln, _ in self.f["hole"] if near.contains(ln.interpolate(0.5, normalized=True))]
        if not lines:
            return
        starts = [Point(ln.coords[0]) for ln in lines]
        tees = [tb for tb in self.f["tee"] if min(p.distance(tb.centroid) for p in starts) < 160]
        before = self.course.area
        extra = [ln.buffer(28) for ln in lines] + [tb.buffer(8) for tb in tees]
        self.course = unary_union([self.course] + extra).buffer(0)
        self.log(f"Course outline grown {(self.course.area - before) / 10000:.1f} ha to cover {len(tees)} tee boxes and hole corridors")

    # ---- 5. surface map
    def _mask(self, geoms, tf, shape):
        geoms = [g for g in geoms if g is not None and not g.is_empty]
        if not geoms:
            return np.zeros(shape, bool)
        return rasterize(((g, 1) for g in geoms), out_shape=shape, transform=tf, fill=0, dtype="uint8").astype(bool)

    def surface(self):
        shp = (self.srows, self.scols)
        s = np.full(shp, ROUGH, np.uint8)
        inside = self._mask([self.course], self.s_tf, shp)
        s[~inside] = SCRUB
        f = self.f

        def paint(geoms, value, where=None):
            m = self._mask(geoms, self.s_tf, shp)
            if where is not None:
                m &= where
            s[m] = value

        paint(f["grass"], ROUGH)
        paint(f["scrub"], SCRUB)
        paint(f["wood"], TREES)
        paint(f["bare"] + f["cliff"], BARE)
        paint(f["beach"], BEACH)
        ocean = np.kron(self.ocean, np.ones((2, 2), bool))[: shp[0], : shp[1]]
        s[ocean] = OCEAN
        paint(f["trail"], BARE)
        paint(f["parking"], HARDSCAPE)
        paint(f["road"], ROAD)
        paint([b for b, _ in f["building"]], HARDSCAPE)
        paint(f["rough"], ROUGH)
        paint([g.buffer(2.6) for g in f["fairway"]], FIRSTCUT)
        paint(f["fairway"], FAIRWAY)
        paint(f["cartpath"], CARTPATH)
        paint([g.buffer(1.3) for g in f["green"]], FRINGE)
        paint(f["tee"], TEE)
        paint(f["green"], GREEN)
        paint(f["bunker"], BUNKER)
        paint(f["water"], WATER)
        s[~inside] |= OUTSIDE
        self.s = s
        look = s & 0x7F
        counts = {name: int((look == v).sum() * SURFACE_RES ** 2) for name, v in
                  (("fairway", FAIRWAY), ("green", GREEN), ("bunker", BUNKER), ("tee", TEE), ("water", WATER))}
        self.log("Surface areas (m2): " + ", ".join(f"{k} {v:,}" for k, v in counts.items()))

    # ---- 6. shape the heights: flat tees, smooth greens, carved bunkers
    def shape_heights(self):
        h = self.h
        shp = h.shape
        greens = self._mask(self.f["green"], self.h_tf, shp)
        w = np.clip(ndimage.gaussian_filter(ndimage.binary_dilation(greens, iterations=2).astype(float), 1.5), 0, 1)
        hs = ndimage.gaussian_filter(h, 1.3)
        h = h * (1 - w) + hs * w

        for tee in self.f["tee"]:
            r0, c0, r1, c1 = self._window(tee.bounds, 6)
            sub = h[r0:r1, c0:c1]
            if sub.size == 0:
                continue
            m = self._mask([tee], self._sub_tf(r0, c0), sub.shape)
            if m.sum() < 4:
                continue
            level = float(np.median(sub[m]))
            fw = np.clip(ndimage.gaussian_filter(m.astype(float), 1.0) * 1.6, 0, 1)
            h[r0:r1, c0:c1] = sub * (1 - fw) + level * fw

        bunkers = self._mask(self.f["bunker"], self.h_tf, shp)
        din = ndimage.distance_transform_edt(bunkers) * HEIGHT_RES
        dout = ndimage.distance_transform_edt(~bunkers) * HEIGHT_RES
        depth = 0.55 * smoothstep(0.0, 2.2, din)
        lip = 0.16 * (1 - smoothstep(0.0, 1.8, dout)) * (dout > 0)
        h = h - depth + lip

        # Ponds: lidar returns the flat water surface. Keep that level for a water plane and carve a bed under it.
        self.water_data = []
        for pond in self.f["water"]:
            if pond.area < 20:
                continue
            r0, c0, r1, c1 = self._window(pond.bounds, 4)
            sub = h[r0:r1, c0:c1]
            if sub.size == 0:
                continue
            m = self._mask([pond], self._sub_tf(r0, c0), sub.shape)
            if m.sum() < 8:
                continue
            level = float(np.median(sub[m]))
            d = ndimage.distance_transform_edt(m) * HEIGHT_RES
            bed = level - 0.2 - 1.1 * smoothstep(0.0, 4.0, d)
            h[r0:r1, c0:c1] = np.where(m, np.minimum(sub, bed), sub)
            self.water_data.append({"y": round(level - 0.12, 2), "pts": self._local_ring(pond)})
        self.h = h
        self.slope = self._slope(ndimage.gaussian_filter(h, 0.8))

    def _window(self, bounds, pad):
        minx, miny, maxx, maxy = bounds
        c0 = max(0, int((minx - self.xmin) / HEIGHT_RES) - pad)
        c1 = min(self.cols, int((maxx - self.xmin) / HEIGHT_RES) + pad + 2)
        r0 = max(0, int((self.ymax - maxy) / HEIGHT_RES) - pad)
        r1 = min(self.rows, int((self.ymax - miny) / HEIGHT_RES) + pad + 2)
        return r0, c0, r1, c1

    def _sub_tf(self, r0, c0):
        return from_origin(self.xmin + c0 * HEIGHT_RES - HEIGHT_RES / 2, self.ymax - r0 * HEIGHT_RES + HEIGHT_RES / 2, HEIGHT_RES, HEIGHT_RES)

    @staticmethod
    def _slope(h):
        gy, gx = np.gradient(h, HEIGHT_RES)
        return np.hypot(gx, gy)

    def height_at(self, e, n, grid=None):
        grid = self.h if grid is None else grid
        c = (e - self.xmin) / HEIGHT_RES
        r = (self.ymax - n) / HEIGHT_RES
        c0, r0 = int(np.clip(math.floor(c), 0, self.cols - 2)), int(np.clip(math.floor(r), 0, self.rows - 2))
        fc, fr_ = c - c0, r - r0
        g = grid
        return float((g[r0, c0] * (1 - fc) + g[r0, c0 + 1] * fc) * (1 - fr_) + (g[r0 + 1, c0] * (1 - fc) + g[r0 + 1, c0 + 1] * fc) * fr_)

    def look_at(self, e, n):
        c = int(round((e - self.xmin) / SURFACE_RES))
        r = int(round((self.ymax - n) / SURFACE_RES))
        if 0 <= r < self.srows and 0 <= c < self.scols:
            return int(self.s[r, c])
        return SCRUB | OUTSIDE

    # ---- 7. holes, tees, greens, pins
    def holes(self):
        area = self.course.buffer(15)
        found: dict[int, tuple] = {}
        for line, t in self.f["hole"]:
            if not area.contains(line.interpolate(0.5, normalized=True)):
                continue
            m = re.search(self.cfg.get("hole_ref_regex", r"(\d+)\s*$"), str(t.get("ref", "")).split(";")[0])
            if not m:
                continue
            ref = int(m.group(1))
            if not 1 <= ref <= 18:
                continue
            if ref in found and found[ref][0].length >= line.length:
                continue
            found[ref] = (line, t)
        overrides = self.cfg.get("hole_overrides", {})
        missing = [n for n in range(1, 19) if n not in found]
        if missing:
            raise SystemExit(f"holes missing from OSM: {missing}")
        greens, tees = self.f["green"], self.f["tee"]
        # Assign every tee box to the hole whose line starts nearest to it.
        starts = {n: Point(found[n][0].coords[0]) for n in found}
        tee_owner: dict[int, list[Polygon]] = {n: [] for n in found}
        for tb in tees:
            c = tb.centroid
            n, d = min(((n, c.distance(p)) for n, p in starts.items()), key=lambda x: x[1])
            line = found[n][0]
            # A hole line starts at (or near) its back tee; a box far behind that start is a neighbouring hole's tee.
            if d < 160 and line.distance(c) < 45 and self._yards_from(c, line) <= line.length / 0.9144 + self.cfg.get("max_tee_behind_yd", 35):
                tee_owner[n].append(tb)

        holes = []
        for n in range(1, 19):
            line, t = found[n]
            ov = overrides.get(str(n), {})
            green = min(greens, key=lambda g: g.distance(Point(line.coords[-1]))) if greens else None
            if green is not None and green.distance(Point(line.coords[-1])) > 30:
                green = None
            gc = green.centroid if green is not None else Point(line.coords[-1])
            boxes = tee_owner[n] or [Point(line.coords[0]).buffer(4)]
            boxes.sort(key=lambda b: -self._yards_from(b.centroid, line))
            sets = {"back": boxes[0], "middle": boxes[len(boxes) // 2], "forward": boxes[-1]}
            tee_out = {}
            for name, b in sets.items():
                p = b.centroid
                x, z = self.fr.local(p.x, p.y)
                tee_out[name] = {"x": round(x, 2), "z": round(z, 2), "y": round(self.height_at(p.x, p.y), 2),
                                 "yards": round(self._yards_from(p, line))}
            path = [self.fr.local(*c) for c in line.coords[1:-1]]
            gx, gz = self.fr.local(gc.x, gc.y)
            pins = self._pins(green, n) if green is not None else [(gx, gz)]
            par = int(ov.get("par", t.get("par", 4)))
            hcp = ov.get("handicap", t.get("handicap") or t.get("handicap:men"))
            holes.append({
                "number": n, "par": par, "handicap": int(hcp) if hcp else None,
                "tees": tee_out,
                "path": [[round(x, 2), round(z, 2)] for x, z in path],
                "green": {"x": round(gx, 2), "z": round(gz, 2),
                          "outline": self._local_ring(green) if green is not None else []},
                "pins": [[round(x, 2), round(z, 2)] for x, z in pins],
            })
        self._fill_handicaps(holes)
        self.hole_data = holes
        self.hole_lines = {n: found[n][0] for n in found}
        par = sum(h["par"] for h in holes)
        yards = sum(h["tees"]["back"]["yards"] for h in holes)
        self.log(f"Holes: 18 found, par {par}, {yards:,} yd from the back tees")
        for h in holes:
            tt = h["tees"]
            self.log(f"  {h['number']:>2}  par {h['par']}  hcp {h['handicap'] or '-':>2}  "
                     f"{tt['back']['yards']:>3} / {tt['middle']['yards']:>3} / {tt['forward']['yards']:>3} yd  "
                     f"{len(tee_owner[h['number']])} tee boxes, {len(h['pins'])} pins")

    def _fill_handicaps(self, holes):
        """Stroke indexes OpenStreetMap doesn't have: the longest holes for their par are hardest, odd indexes on
        the front nine and even on the back, as on most scorecards. Indexes the map gives are kept."""
        used = {h["handicap"] for h in holes if h["handicap"]}
        missing = [h for h in holes if not h["handicap"]]
        if not missing:
            return
        base = {3: 180, 4: 420, 5: 540}
        missing.sort(key=lambda h: -(h["tees"]["back"]["yards"] - base.get(h["par"], 420 + (h["par"] - 4) * 120)))
        for h in missing:
            want = [i for i in range(1, 19) if i not in used and i % 2 == (1 if h["number"] <= 9 else 0)]
            free = want or [i for i in range(1, 19) if i not in used]
            h["handicap"] = free[0]
            used.add(free[0])
        self.log(f"Stroke indexes estimated for {len(missing)} holes (not on the map)")

    def _yards_from(self, p: Point, line: LineString) -> float:
        s = line.project(p)
        rest = line.length - s + p.distance(line.interpolate(s))
        return rest / 0.9144

    def _local_ring(self, poly):
        if isinstance(poly, MultiPolygon):
            poly = max(poly.geoms, key=lambda g: g.area)
        ring = poly.exterior.simplify(0.3).coords
        return [[round(a, 2), round(b, 2)] for a, b in (self.fr.local(x, y) for x, y in ring)]

    def _pins(self, green, number):
        inner = green.buffer(-3.5)
        if inner.is_empty or inner.area < 4:
            inner = green.buffer(-1.8)
        if inner.is_empty:
            inner = green
        minx, miny, maxx, maxy = inner.bounds
        xs = np.arange(minx, maxx, 0.5)
        ys = np.arange(miny, maxy, 0.5)
        cand = []
        for x in xs:
            for y in ys:
                p = Point(x, y)
                if inner.contains(p):
                    cand.append((x, y, self.height_at(x, y, self.slope)))
        if not cand:
            c = green.centroid
            return [self.fr.local(c.x, c.y)]
        arr = np.array(cand)
        flat = arr[arr[:, 2] < 0.03]
        if len(flat) < 6:
            flat = arr[np.argsort(arr[:, 2])[: max(6, len(arr) // 4)]]
        # Start from a mapped pin if there is one on this green, else the flattest spot near the middle.
        mapped = [p for p in self.f["pin"] if p is not None and green.buffer(1).contains(p)]
        if mapped:
            first = np.array([mapped[0].x, mapped[0].y])
        else:
            c = np.array([green.centroid.x, green.centroid.y])
            first = flat[np.argmin(np.hypot(flat[:, 0] - c[0], flat[:, 1] - c[1]) + flat[:, 2] * 200), :2]
        chosen = [first]
        d = np.hypot(flat[:, 0] - first[0], flat[:, 1] - first[1])
        while len(chosen) < 6 and len(flat) > len(chosen):
            i = int(np.argmax(d))
            if d[i] < 2.5:
                break
            chosen.append(flat[i, :2])
            d = np.minimum(d, np.hypot(flat[:, 0] - flat[i, 0], flat[:, 1] - flat[i, 1]))
        return [self.fr.local(float(x), float(y)) for x, y in chosen]

    # ---- 8. mowing directions
    def stripes(self):
        cols = int(round((self.xmax - self.xmin) / STRIPE_RES)) + 1
        rows = int(round((self.ymax - self.ymin) / STRIPE_RES)) + 1
        segs, angles = [], []
        for line in self.hole_lines.values():
            cs = list(line.coords)
            for (e0, n0), (e1, n1) in zip(cs, cs[1:]):
                segs.append(LineString([(e0, n0), (e1, n1)]))
                ang = math.atan2(e1 - e0, n1 - n0) % math.pi  # angle from local +X (north) toward +Z (east)
                angles.append(ang)
        tree = STRtree(segs)
        es = self.xmin + np.arange(cols) * STRIPE_RES
        ns = self.ymax - np.arange(rows) * STRIPE_RES
        E, N = np.meshgrid(es, ns)
        pts = [Point(e, n) for e, n in zip(E.ravel(), N.ravel())]
        idx = tree.query_nearest(pts, return_distance=False)
        out = np.zeros(len(pts), np.uint8)
        out[idx[0]] = np.round(np.array(angles)[idx[1]] / math.pi * 255).astype(np.uint8)
        self.stripe = out.reshape(rows, cols)
        self.stripe_dims = (cols, rows)

    # ---- 9. trees and buildings
    def vegetation(self):
        """Trees and shrubs read from the aerial photo: canopy is darker and greener than its surroundings.

        In mown rough, each canopy blob becomes one or a few trees. In natural ground (canyons, scrub, outside the
        course) canopy becomes shrubs, with trees where the canopy is dense and dark. Written as a compact binary."""
        img = np.asarray(Image.open(self.aerial_detail).convert("RGB").resize((self.cols, self.rows)), np.float32) / 255
        r, g, b = img[..., 0], img[..., 1], img[..., 2]
        lum = img.mean(axis=2)
        exg = 2 * g - r - b
        lum_s = ndimage.gaussian_filter(lum, 1.0)
        bg = ndimage.gaussian_filter(lum, 10.0)
        look = self.s[::2, ::2][: self.rows, : self.cols]
        lk, out = look & 0x7F, (look & OUTSIDE) > 0
        blocked = np.isin(lk, [FAIRWAY, TEE, FIRSTCUT, FRINGE, GREEN, BUNKER, CARTPATH, WATER, ROAD, BEACH, HARDSCAPE, OCEAN])
        turf = (lk == ROUGH) & ~out
        natural = ~blocked & ~turf
        # Mown rough: only crowns clearly darker than the grass around them (rough reads ~0.43, canopy ~0.28).
        turf_canopy = ndimage.binary_opening(turf & (lum_s < 0.27) & (lum_s < bg - 0.08) & (exg > -0.03), iterations=1)
        # Natural ground: absolute darkness, so a continuous forest still reads as canopy.
        nat_canopy = natural & (lum_s < 0.31) & (exg > -0.03)
        canopy = turf_canopy | nat_canopy
        rng = np.random.default_rng(7)
        mapped = [(p.x, p.y) for p, _ in self.f["tree"] if p is not None]
        mapped_tree = STRtree([Point(x, y) for x, y in mapped]) if mapped else None
        default_kind = {"broadleaf": 0, "conifer": 1, "palm": 2}[self.cfg.get("default_tree", "conifer")]
        items = []  # (row, col, height m, kind) ; kind 3 = shrub

        lab, n = ndimage.label(turf_canopy)
        for i, sl in enumerate(ndimage.find_objects(lab), start=1):
            if sl is None:
                continue
            rr, cc = np.nonzero(lab[sl] == i)
            area = len(rr)
            if area < 10:
                continue
            k = max(1, int(round(area / 45)))
            pick = rng.choice(area, size=min(k, area), replace=False)
            for j in pick:
                row, col = rr[j] + sl[0].start, cc[j] + sl[1].start
                e, nn = self.xmin + col * HEIGHT_RES, self.ymax - row * HEIGHT_RES
                if mapped_tree is not None and mapped_tree.query(Point(e, nn).buffer(6)).size:
                    continue
                items.append((row, col, float(np.clip(4.5 + math.sqrt(area / k) * 1.1 + rng.uniform(-1, 1.5), 4, 15)), default_kind))
        trees_in_rough = len(items)

        dense = ndimage.gaussian_filter(nat_canopy.astype(np.float32), 3.0)
        step = 2.6
        rows_ = np.arange(0, self.rows - 1, step)
        cols_ = np.arange(0, self.cols - 1, step)
        R, C = np.meshgrid(rows_, cols_, indexing="ij")
        R = np.clip(R + rng.uniform(-1, 1, R.shape) * step * 0.45, 0, self.rows - 1).astype(int).ravel()
        C = np.clip(C + rng.uniform(-1, 1, C.shape) * step * 0.45, 0, self.cols - 1).astype(int).ravel()
        sel = nat_canopy[R, C]
        R, C = R[sel], C[sel]
        dn = dense[R, C]
        dark = np.clip((0.31 - lum_s[R, C]) * 9, 0, 1)
        u = rng.uniform(0, 1, len(R))
        is_tree = (dn > 0.75) & (dark > 0.45) & (u < 0.16)
        size = np.where(is_tree, rng.uniform(5, 11, len(R)) * (0.7 + 0.5 * dark), 0.7 + dn * 1.7 + rng.uniform(0, 0.8, len(R)))
        for row, col, s, t in zip(R, C, size, is_tree):
            items.append((int(row), int(col), float(s), default_kind if t else 3))

        buf = bytearray()
        placed = []
        for row, col, s, kind in items:
            e = self.xmin + col * HEIGHT_RES + rng.uniform(-0.4, 0.4)
            nn = self.ymax - row * HEIGHT_RES + rng.uniform(-0.4, 0.4)
            placed.append((*self.fr.local(e, nn), s, kind))
        keep = ~contains_xy(self.tee_clearing(), np.array([p[0] for p in placed]), np.array([p[1] for p in placed])) if placed else []
        trees_in_rough = int(np.count_nonzero(keep[:trees_in_rough])) if placed else 0
        items = [it for it, k in zip(items, keep) if k]
        for (x, z, s, kind), k in zip(placed, keep):
            if not k:
                continue
            buf += np.array([round(x * 10), round(z * 10)], "<i2").tobytes() + bytes([min(255, int(s * 10)), kind])
        self.vegetation_bytes = bytes(buf)
        shrubs = sum(1 for it in items if it[3] == 3)
        self.log(f"Vegetation from the aerial photo: {trees_in_rough} trees in the rough, {len(items) - trees_in_rough - shrubs} in natural areas, {shrubs:,} shrubs")

    def tee_clearing(self):
        """Ground kept free of trees and shrubs around every tee box: the box itself, where the camera stands behind
        it and the first stretch of the shot. Local (game) coordinates."""
        if getattr(self, "_tee_zone", None) is None:
            zones = []
            for h in self.hole_data:
                for t in h["tees"].values():
                    tx, tz = t["x"], t["z"]
                    ax, az = h["path"][0] if h["path"] else (h["green"]["x"], h["green"]["z"])
                    d = math.hypot(ax - tx, az - tz) or 1.0
                    ux, uz = (ax - tx) / d, (az - tz) / d
                    zones.append(LineString([(tx - ux * 16, tz - uz * 16), (tx + ux * 35, tz + uz * 35)]).buffer(9))
            self._tee_zone = unary_union(zones)
        return self._tee_zone

    def trees(self):
        rng = np.random.default_rng(20261206)
        default_kind = {"broadleaf": 0, "conifer": 1, "palm": 2}[self.cfg.get("default_tree", "conifer")]
        out = []

        def kind_of(t):
            leaf = t.get("leaf_type", "")
            name = (t.get("genus", "") + " " + t.get("species", "") + " " + t.get("taxon", "")).lower()
            if "palm" in name or "phoenix" in name or "washingtonia" in name or "syagrus" in name:
                return 2
            if leaf == "needleleaved" or "pinus" in name or "pine" in name or "cupressus" in name:
                return 1
            if leaf == "broadleaved" or "eucalyptus" in name or "quercus" in name:
                return 0
            return default_kind

        def add(e, n, height, kind):
            if not (self.xmin < e < self.xmax and self.ymin < n < self.ymax):
                return
            look = self.look_at(e, n) & 0x7F
            if look in (FAIRWAY, GREEN, TEE, BUNKER, CARTPATH, WATER, ROAD, HARDSCAPE, OCEAN, FRINGE, BEACH):
                return
            x, z = self.fr.local(e, n)
            out.append([round(x, 2), round(z, 2), round(height, 1), kind])

        for p, t in self.f["tree"]:
            try:
                height = float(str(t.get("height", "")).replace("m", "").strip())
            except ValueError:
                height = float(rng.uniform(8, 15))
            add(p.x, p.y, height, kind_of(t))
        mapped = len(out)
        for wood in self.f["wood"]:
            minx, miny, maxx, maxy = wood.bounds
            for e in np.arange(minx, maxx, 7.0):
                for n in np.arange(miny, maxy, 7.0):
                    pe, pn = e + rng.uniform(-2.5, 2.5), n + rng.uniform(-2.5, 2.5)
                    if wood.contains(Point(pe, pn)):
                        add(pe, pn, float(rng.uniform(7, 16)), default_kind)
        if out:
            keep = ~contains_xy(self.tee_clearing(), np.array([t[0] for t in out]), np.array([t[1] for t in out]))
            cleared = int((~keep).sum())
            out = [t for t, k in zip(out, keep) if k]
        else:
            cleared = 0
        self.tree_data = out
        self.log(f"Trees: {mapped} mapped, {len(out) - mapped} placed in woods, {cleared} cleared from tees")

    def buildings(self):
        out = []
        for g, t in self.f["building"]:
            if g is None or not isinstance(g, (Polygon, MultiPolygon)):
                continue
            for p in (g.geoms if isinstance(g, MultiPolygon) else [g]):
                if p.area < 12:
                    continue
                c = p.centroid
                if not (self.xmin < c.x < self.xmax and self.ymin < c.y < self.ymax):
                    continue
                try:
                    height = float(str(t.get("height", "")).replace("m", "").strip())
                except ValueError:
                    try:
                        height = float(t.get("building:levels", "")) * 3.2 + 1.0
                    except ValueError:
                        height = 6.5 if p.area < 400 else 9.0
                ring = list(p.exterior.simplify(0.4).coords)[:-1]
                base = min(self.height_at(x, y) for x, y in ring)
                out.append({"h": round(height, 1), "base": round(base, 2),
                            "pts": [[round(a, 2), round(b, 2)] for a, b in (self.fr.local(x, y) for x, y in ring)]})
        self.building_data = out
        self.log(f"Buildings: {len(out)}")

    # ---- 10. backdrop terrain and aerial imagery
    def backdrop(self):
        half = self.cfg.get("backdrop_km", 5.0) * 500
        bx0, by0 = self.fr.oe - half, self.fr.on - half
        n = int(2 * half / BACKDROP_RES) + 1
        bbox = (bx0 - BACKDROP_RES / 2, by0 - BACKDROP_RES / 2, bx0 + 2 * half + BACKDROP_RES / 2, by0 + 2 * half + BACKDROP_RES / 2)
        with rasterio.open(sources.elevation(bbox, self.cfg["utm_epsg"], n, n)) as ds:
            bh = ds.read(1).astype(np.float64)
        bad = ~np.isfinite(bh) | (bh < -500) | (bh > 9000)
        ocean = self._ocean_mask(bh, bad, BACKDROP_RES)
        bh[ocean] = -3.0
        bad &= ~ocean
        if bad.any():
            idx = ndimage.distance_transform_edt(bad, return_distances=False, return_indices=True)
            bh = bh[tuple(idx)]
        self.bh = bh
        self.backdrop_dims = (n, n, half)
        # Aerial photos: 1 m over the detail grid, 4 m over the backdrop.
        w, hgt = self.cols, self.rows
        self.aerial_detail = sources.aerial((self.xmin, self.ymin, self.xmax, self.ymax), self.cfg["utm_epsg"], w, hgt)
        self.aerial_backdrop = sources.aerial((bx0, by0, bx0 + 2 * half, by0 + 2 * half), self.cfg["utm_epsg"], 1250, 1250)
        self.log(f"Backdrop: {2 * half / 1000:.0f} km square at {BACKDROP_RES:.0f} m; aerial imagery from USGS National Map orthoimagery")

    # ---- 11. write the package
    def write(self):
        self.out.mkdir(parents=True, exist_ok=True)
        self.docs.mkdir(parents=True, exist_ok=True)
        land = self.h
        hmin = float(np.floor(land.min()))
        q = np.clip(np.round((land - hmin) * 100), 0, 65535).astype("<u2")
        (self.out / "height.u16.gz").write_bytes(gzip.compress(q.tobytes(), 9))
        (self.out / "surface.u8.gz").write_bytes(gzip.compress(self.s.astype(np.uint8).tobytes(), 9))
        (self.out / "stripe.u8.gz").write_bytes(gzip.compress(self.stripe.tobytes(), 9))
        (self.out / "vegetation.bin.gz").write_bytes(gzip.compress(self.vegetation_bytes, 9))
        bmin = float(np.floor(self.bh.min()))
        bq = np.clip(np.round((self.bh - bmin) * 10), 0, 65535).astype("<u2")
        (self.out / "backdrop.u16.gz").write_bytes(gzip.compress(bq.tobytes(), 9))
        Image.open(self.aerial_detail).convert("RGB").save(self.out / "aerial_detail.jpg", quality=88)
        Image.open(self.aerial_backdrop).convert("RGB").save(self.out / "aerial_backdrop.jpg", quality=88)
        for name in ("aerial_detail.jpg", "aerial_backdrop.jpg"):
            imp = self.out / f"{name}.import"
            if self.in_project and not imp.exists():
                # Mipmaps and VRAM compression: uncompressed terrain textures cost integrated GPUs dearly.
                imp.write_text(IMPORT_SETTINGS, encoding="utf-8")

        x0, z0 = self.fr.local(self.xmin, self.ymax)
        land_mask = ~self.ocean
        cfg = self.cfg
        lat, lon = self.fr.inv.transform(self.fr.oe, self.fr.on)[::-1]
        course = {
            "format": 1,
            "id": self.id, "name": cfg["name"], "subtitle": cfg.get("subtitle", ""), "author": cfg.get("author", ""),
            "credits": "Elevation: USGS 3D Elevation Program (public domain). Imagery: USGS The National Map orthoimagery (USDA NAIP, public domain). "
                       "Course features © OpenStreetMap contributors, ODbL.",
            "location": {"lat": round(lat, 5), "lon": round(lon, 5)},
            "altitude_m": round(float(np.median(self.h[land_mask])), 1),
            "sea_level": bool(self.ocean.any()),
            "height": {"file": "height.u16.gz", "cols": self.cols, "rows": self.rows, "res": HEIGHT_RES,
                       "x0": x0, "z0": z0, "min": hmin, "scale": 0.01},
            "surface": {"file": "surface.u8.gz", "cols": self.scols, "rows": self.srows, "res": SURFACE_RES, "x0": x0, "z0": z0},
            "stripe": {"file": "stripe.u8.gz", "cols": self.stripe_dims[0], "rows": self.stripe_dims[1], "res": STRIPE_RES, "x0": x0, "z0": z0},
            "aerial": {"file": "aerial_detail.jpg", "x0": x0, "z0": z0,
                       "width_m": self.xmax - self.xmin, "height_m": self.ymax - self.ymin},
            "backdrop": {"file": "backdrop.u16.gz", "aerial": "aerial_backdrop.jpg", "cols": self.backdrop_dims[0],
                         "rows": self.backdrop_dims[1], "res": BACKDROP_RES, "x0": self.backdrop_dims[2], "z0": -self.backdrop_dims[2],
                         "min": bmin, "scale": 0.1},
            "par": sum(h["par"] for h in self.hole_data),
            "holes": self.hole_data,
            "trees": self.tree_data,
            "buildings": self.building_data,
            "water": self.water_data,
            "vegetation": {"file": "vegetation.bin.gz", "count": len(self.vegetation_bytes) // 6,
                           "format": "int16 x*10, int16 z*10, uint8 size*10 (height for trees, width for shrubs), uint8 kind (0 broadleaf, 1 conifer, 2 palm, 3 shrub)"},
        }
        (self.out / "course.json").write_text(json.dumps(course, separators=(",", ":")), encoding="utf-8")
        self._previews()
        sizes = sum(p.stat().st_size for p in self.out.iterdir() if p.is_file())
        self.log(f"Package: {self.out} ({sizes / 1e6:.1f} MB)")
        (self.docs / "report.md").write_text(f"# {cfg['name']}: build report\n\nBuilt {time.strftime('%Y-%m-%d')}.\n\n```\n"
                                             + "\n".join(self.report) + "\n```\n", encoding="utf-8")

    # ---- previews
    def _colour_map(self, scale: int):
        look = (self.s & 0x7F)[::scale, ::scale]
        outside = (self.s & OUTSIDE)[::scale, ::scale] > 0
        rgb = np.zeros(look.shape + (3,), np.float32)
        for k, c in LOOK_COLOURS.items():
            rgb[look == k] = c
        aerial = np.asarray(Image.open(self.aerial_detail).convert("RGB").resize((look.shape[1], look.shape[0])), np.float32)
        rgb[outside] = aerial[outside] * 0.85
        hs = self.h[:: max(1, scale // 2), :: max(1, scale // 2)]
        gy, gx = np.gradient(hs)
        shade = np.clip(0.8 + (-gx * 0.6 + gy * 0.6) * 0.9, 0.45, 1.25)
        shade = np.asarray(Image.fromarray((shade * 100).astype(np.uint8)).resize((look.shape[1], look.shape[0])), np.float32) / 100
        return np.clip(rgb * shade[..., None], 0, 255).astype(np.uint8)

    def _px(self, x, z, scale):
        """Local (X north, Z east) -> preview pixel at a given surface downscale."""
        e, n = z + self.fr.oe, x + self.fr.on
        return (e - self.xmin) / (SURFACE_RES * scale), (self.ymax - n) / (SURFACE_RES * scale)

    def _previews(self):
        scale = 4  # 2 m per pixel
        img = Image.fromarray(self._colour_map(scale))
        d = ImageDraw.Draw(img)
        try:
            font = ImageFont.truetype("segoeuib.ttf", 22)
        except OSError:
            font = ImageFont.load_default()
        for h in self.hole_data:
            pts = [(h["tees"]["back"]["x"], h["tees"]["back"]["z"])] + [tuple(p) for p in h["path"]] + [(h["green"]["x"], h["green"]["z"])]
            px = [self._px(x, z, scale) for x, z in pts]
            d.line(px, fill=(255, 255, 255), width=3)
            for p in h["pins"][:1]:
                cx, cy = self._px(p[0], p[1], scale)
                d.ellipse([cx - 4, cy - 4, cx + 4, cy + 4], fill=(230, 40, 40))
            tx, ty = px[0]
            d.ellipse([tx - 13, ty - 13, tx + 13, ty + 13], fill=(20, 20, 20))
            d.text((tx, ty), str(h["number"]), fill=(255, 255, 255), font=font, anchor="mm")
        img.thumbnail((1400, 1400))
        img.save(self.out / "preview.png", optimize=True)
        img.save(self.docs / "overview.png", optimize=True)

        # Contact sheet: every hole cropped and rotated so it plays up the page.
        full = Image.fromarray(self._colour_map(2))  # 1 m per pixel
        tiles = []
        for h in self.hole_data:
            pts = [(h["tees"]["back"]["x"], h["tees"]["back"]["z"])] + [tuple(p) for p in h["path"]] + [(h["green"]["x"], h["green"]["z"])]
            px = [self._px(x, z, 2) for x, z in pts]
            xs, ys = [p[0] for p in px], [p[1] for p in px]
            pad = 45
            box_ = (int(min(xs) - pad), int(min(ys) - pad), int(max(xs) + pad), int(max(ys) + pad))
            tile = full.crop(box_)
            td = ImageDraw.Draw(tile)
            loc = [(x - box_[0], y - box_[1]) for x, y in px]
            td.line(loc, fill=(255, 255, 255), width=2)
            for name, col in (("back", (40, 40, 40)), ("middle", (250, 250, 250)), ("forward", (220, 60, 60))):
                tx, ty = self._px(h["tees"][name]["x"], h["tees"][name]["z"], 2)
                tx, ty = tx - box_[0], ty - box_[1]
                td.rectangle([tx - 3, ty - 3, tx + 3, ty + 3], fill=col, outline=(0, 0, 0))
            for p in h["pins"]:
                cx, cy = self._px(p[0], p[1], 2)
                cx, cy = cx - box_[0], cy - box_[1]
                td.ellipse([cx - 2, cy - 2, cx + 2, cy + 2], fill=(255, 220, 40))
            # Rotate so the tee is at the bottom and the green at the top.
            (sx, sy), (gx, gy) = loc[0], loc[-1]
            ang = math.degrees(math.atan2(gx - sx, -(gy - sy)))
            tile = tile.rotate(ang, expand=True, fillcolor=(24, 28, 24))
            tile.thumbnail((300, 420))
            canvas = Image.new("RGB", (300, 450), (24, 28, 24))
            canvas.paste(tile, ((300 - tile.width) // 2, 30 + (420 - tile.height) // 2))
            cd = ImageDraw.Draw(canvas)
            cd.text((10, 6), f"{h['number']}  par {h['par']}  {h['tees']['back']['yards']} yd", fill=(255, 255, 255), font=font)
            tiles.append(canvas)
        sheet = Image.new("RGB", (300 * 6, 450 * 3), (24, 28, 24))
        for i, t in enumerate(tiles):
            sheet.paste(t, ((i % 6) * 300, (i // 6) * 450))
        sheet.save(self.docs / "holes.png", optimize=True)

    def run(self):
        t0 = time.time()
        self.outline()
        self.features()
        self.elevation()
        self.classify()
        self.surface()
        self.shape_heights()
        self.holes()
        self.stripes()
        self.trees()
        self.buildings()
        self.backdrop()
        self.vegetation()
        self.write()
        self.log(f"Done in {time.time() - t0:.0f} s")


# ---------------------------------------------------------------- sharing

def user_courses_folder() -> Path:
    """The folder OpenTee reads players' own courses from (Godot's user:// for the OpenTee project)."""
    if sys.platform == "win32":
        base = Path(os.environ.get("APPDATA", Path.home() / "AppData" / "Roaming")) / "Godot" / "app_userdata"
    elif sys.platform == "darwin":
        base = Path.home() / "Library" / "Application Support" / "Godot" / "app_userdata"
    else:
        base = Path(os.environ.get("XDG_DATA_HOME", Path.home() / ".local" / "share")) / "godot" / "app_userdata"
    return base / "OpenTee" / "courses"


def resolve_out(out: str) -> Path:
    return {"game": COURSES_OUT, "community": COURSES_OUT / "community", "user": user_courses_folder()}.get(out) or Path(out).resolve()


def zip_package(pkg: Path) -> Path:
    """dist/courses/<id>.zip with the package in one top folder, ready to attach to a submission or drop into OpenTee."""
    dest = ROOT / "dist" / "courses" / f"{pkg.name}.zip"
    dest.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(dest, "w", zipfile.ZIP_DEFLATED) as z:
        for f in sorted(pkg.iterdir()):
            if f.is_file() and f.suffix != ".import":
                z.write(f, f"{pkg.name}/{f.name}")
    print(f"Zip: {dest} ({dest.stat().st_size / 1e6:.1f} MB)")
    return dest


# Real course and tour names are trademarks; courses use a play on the real name instead (see docs/BUILD_A_COURSE.md).
BLOCKED_WORDS = [
    "pebble", "augusta", "masters", "sawgrass", "tpc", "pga", "lpga", "usga", "ryder", "bethpage", "torrey", "pinehurst",
    "oakmont", "shinnecock", "merion", "winged foot", "whistling straits", "kiawah", "bandon", "spyglass", "cypress point",
    "st andrews", "st. andrews", "carnoustie", "muirfield", "troon", "riviera", "medinah", "baltusrol", "olympic club",
    "east lake", "harbour town", "chambers bay", "erin hills", "valhalla", "hazeltine", "quail hollow", "national golf links",
    "pine valley", "bay hill", "pacific dunes", "congressional", "oak hill", "southern hills",
]


def check_name(name: str) -> list[str]:
    low = name.lower()
    return [w for w in BLOCKED_WORDS if re.search(rf"\b{re.escape(w)}\b", low)]


def new_config(argv: list[str]) -> None:
    ap = argparse.ArgumentParser(prog="python -m coursebuilder new",
                                 description="Start a course config from an OpenStreetMap golf course (relation or way).")
    ap.add_argument("id", help="short id: lowercase letters, digits and underscores, e.g. heron_point")
    ap.add_argument("--osm", required=True, help="the course outline on OpenStreetMap, e.g. relation/21909524 or way/123456")
    ap.add_argument("--name", required=True, help="your own name for it: a play on the real name works (Gravel Beach), the real name doesn't")
    ap.add_argument("--subtitle", default="", help="one line about the course, e.g. 'Parkland in the Hudson Valley'")
    ap.add_argument("--author", default="", help="your name or GitHub handle, shown in the game as 'Built by ...'")
    ap.add_argument("--force", action="store_true", help="overwrite an existing config")
    a = ap.parse_args(argv)
    if not re.fullmatch(r"[a-z0-9_]{3,40}", a.id):
        raise SystemExit("id must be 3-40 lowercase letters, digits or underscores")
    if bad := check_name(a.name):
        raise SystemExit(f"'{a.name}' uses {', '.join(bad)}: real course and tour names are trademarks. Use a play on it instead (Pebble Beach -> Gravel Beach).")
    m = re.fullmatch(r"(relation|way)/(\d+)", a.osm.strip())
    if not m:
        raise SystemExit("--osm must look like relation/12345 or way/12345 (open the course on openstreetmap.org and copy it from the URL)")
    kind, oid = m.group(1), int(m.group(2))
    path = CONFIGS / f"{a.id}.json"
    if path.exists() and not a.force:
        raise SystemExit(f"{path} already exists (use --force to overwrite)")

    data = sources.overpass(f"[out:json][timeout:120];{kind}({oid});out center tags;")
    el = next((e for e in data["elements"] if e["type"] == kind), None)
    if el is None:
        raise SystemExit(f"{kind}/{oid} was not found on OpenStreetMap")
    tags = el.get("tags", {})
    c = el.get("center") or {}
    lat, lon = c.get("lat"), c.get("lon")
    if lat is None:
        raise SystemExit("could not find where that course is")
    if tags.get("leisure") != "golf_course":
        print(f"warning: {kind}/{oid} is not tagged leisure=golf_course")
    zone = int((lon + 180) // 6) + 1
    epsg = (32600 if lat >= 0 else 32700) + zone
    in_us = (24 <= lat <= 50 and -125 <= lon <= -66) or (51 <= lat <= 72 and -170 <= lon <= -129) or (18 <= lat <= 23 and -161 <= lon <= -154) or (17.5 <= lat <= 18.6 and -67.5 <= lon <= -65)
    if not in_us:
        print("warning: this course looks to be outside the US. The builder uses USGS lidar and imagery, which cover the US only.")

    holes = sources.overpass(f"[out:json][timeout:120];{kind}({oid});map_to_area->.a;way(area.a)[golf=hole];out tags;")["elements"]
    if len(holes) > 18:
        groups = sorted({h.get("tags", {}).get("golf:course:name", "") for h in holes} - {""})
        print(f"  {len(holes)} hole lines: this outline holds more than one course. Pick this course's holes with")
        print('  "holes_where": {"key": "golf:course:name", "match": "^Name$"} (or "exclude"); see docs/BUILD_A_COURSE.md.')
        if groups:
            print(f"  golf:course:name values here: {', '.join(groups)}")
    refs = [re.search(r"(\d+)\s*$", h.get("tags", {}).get("ref", "")) for h in holes]
    nums = sorted({int(m.group(1)) for m in refs if m})
    with_par = sum(1 for h in holes if h.get("tags", {}).get("par"))
    cfg = {
        "id": a.id, "name": a.name, "subtitle": a.subtitle, "author": a.author,
        "osm_course": {"type": kind, "id": oid},
        "utm_epsg": epsg, "margin_m": 220, "backdrop_km": 5.0,
        "hole_overrides": {},
    }
    path.write_text(json.dumps(cfg, indent=2) + "\n", encoding="utf-8")
    print(f"Wrote {path.relative_to(ROOT)}")
    print(f"  OpenStreetMap: {len(holes)} hole lines (numbered: {', '.join(map(str, nums)) or 'none'}), {with_par} with a par")
    missing = [n for n in range(1, 19) if n not in nums]
    if missing:
        print(f"  Missing hole lines: {', '.join(map(str, missing))}. The builder needs all 18 holes mapped as golf=hole lines")
        print("  with ref (hole number) and par tags. Add them on openstreetmap.org first (it helps everyone), or the build")
        print("  will stop. See docs/BUILD_A_COURSE.md.")
    print(f"  Coastal course? Add  \"ocean\": {{\"side\": \"west\", \"below_m\": 1.0}}  to the config (side = which way the sea is).")
    print(f"Next: python -m coursebuilder {a.id} --out user --zip")


def main(argv: list[str]) -> None:
    if argv and argv[0] == "new":
        new_config(argv[1:])
        return
    ap = argparse.ArgumentParser(prog="python -m coursebuilder",
                                 description="Build course packages. Start a new course with: python -m coursebuilder new --help")
    ap.add_argument("ids", nargs="+", help="course ids (configs in tools/coursebuilder/courses) or paths to config .json files")
    ap.add_argument("--out", default="game",
                    help="where the package goes: game (game/courses, the default), community (game/courses/community), "
                         "user (your OpenTee courses folder, playable right away), or a folder path")
    ap.add_argument("--zip", action="store_true", help="also write dist/courses/<id>.zip to share or submit")
    a = ap.parse_args(argv)
    out_root = resolve_out(a.out)
    for cid in a.ids:
        cfg_path = Path(cid) if cid.endswith(".json") else CONFIGS / f"{cid}.json"
        if not cfg_path.exists():
            raise SystemExit(f"no config at {cfg_path} (start one with: python -m coursebuilder new {cid} --osm relation/<id> --name \"...\")")
        cfg = json.loads(cfg_path.read_text(encoding="utf-8"))
        if bad := check_name(cfg.get("name", "")):
            raise SystemExit(f"{cfg_path.name}: the name uses {', '.join(bad)}; use a play on the real name instead")
        b = Builder(cfg, out_root)
        b.run()
        if a.zip:
            zip_package(b.out)
