"""Downloads with retries and an on-disk cache: OpenStreetMap (Overpass), USGS 3DEP elevation, USGS NAIP imagery."""
from __future__ import annotations

import hashlib
import json
import time
from pathlib import Path

import requests

CACHE = Path(__file__).resolve().parent.parent / ".cache"
UA = {"User-Agent": "OpenTee-coursebuilder/0.1 (open-source golf simulator course pipeline)"}

OVERPASS = [
    "https://overpass-api.de/api/interpreter",
    "https://maps.mail.ru/osm/tools/overpass/api/interpreter",
    "https://overpass.kumi.systems/api/interpreter",
]
DEP = "https://elevation.nationalmap.gov/arcgis/rest/services/3DEPElevation/ImageServer/exportImage"
IMAGERY = "https://basemap.nationalmap.gov/arcgis/rest/services/USGSImageryOnly/MapServer/export"


def _key(*parts) -> str:
    return hashlib.sha1(json.dumps(parts, sort_keys=True).encode()).hexdigest()[:16]


def _retry(fn, what: str, tries: int = 8):
    delay = 4.0
    last = None
    for i in range(tries):
        try:
            return fn(i)
        except Exception as ex:  # network errors, 5xx, HTML error pages
            last = ex
            print(f"  {what}: attempt {i + 1} failed ({type(ex).__name__}: {str(ex)[:120]}), retrying in {delay:.0f} s")
            time.sleep(delay)
            delay = min(delay * 1.7, 60)
    raise RuntimeError(f"{what} failed after {tries} attempts: {last}")


def overpass(query: str) -> dict:
    CACHE.mkdir(exist_ok=True)
    path = CACHE / f"osm_{_key(query)}.json"
    if path.exists():
        return json.loads(path.read_text(encoding="utf-8"))

    def attempt(i: int) -> dict:
        url = OVERPASS[i % len(OVERPASS)]
        r = requests.post(url, data={"data": query}, timeout=240, headers=UA)
        r.raise_for_status()
        if not r.text.lstrip().startswith("{"):
            raise ValueError(f"{url} returned a non-JSON page")
        return r.json()

    data = _retry(attempt, "Overpass", tries=16)  # the public servers are often overloaded for minutes at a time
    path.write_text(json.dumps(data), encoding="utf-8")
    return data


def _export_image(service: str, params: dict, suffix: str, what: str) -> Path:
    """ArcGIS ImageServer exportImage via the f=json link form, cached."""
    CACHE.mkdir(exist_ok=True)
    path = CACHE / f"{what}_{_key(service, params)}{suffix}"
    if path.exists() and path.stat().st_size > 0:
        return path

    def attempt(_: int) -> Path:
        r = requests.get(service, params={**params, "f": "json"}, timeout=180, headers=UA)
        r.raise_for_status()
        info = r.json()
        if "href" not in info:
            raise ValueError(f"no image link: {str(info)[:200]}")
        img = requests.get(info["href"], timeout=300, headers=UA)
        img.raise_for_status()
        if len(img.content) < 1000:
            raise ValueError("image too small")
        path.write_bytes(img.content)
        return path

    return _retry(attempt, what)


def elevation(bbox: tuple[float, float, float, float], epsg: int, width: int, height: int) -> Path:
    """Float32 GeoTIFF of bare-earth elevation (metres) covering bbox (xmin, ymin, xmax, ymax) in the given CRS."""
    if width > 8000 or height > 8000:
        raise ValueError("3DEP exportImage is limited to 8000 x 8000 pixels; tile the request")
    params = {
        "bbox": ",".join(f"{v:.3f}" for v in bbox),
        "bboxSR": epsg, "imageSR": epsg,
        "size": f"{width},{height}",
        "format": "tiff", "pixelType": "F32",
        "noData": -9999, "noDataInterpretation": "esriNoDataMatchAny",
        "interpolation": "RSP_BilinearInterpolation",
    }
    return _export_image(DEP, params, ".tif", "dem")


def aerial(bbox: tuple[float, float, float, float], epsg: int, width: int, height: int) -> Path:
    """JPEG of USGS National Map orthoimagery (USDA NAIP and USGS, public domain) for bbox.

    Uses the cached imagery basemap; the live NAIP ImageServer often times out. Requests over the service's
    4096-pixel limit are fetched in tiles and stitched."""
    from PIL import Image

    CACHE.mkdir(exist_ok=True)
    out = CACHE / f"aerial_{_key(bbox, epsg, width, height)}.jpg"
    if out.exists():
        return out
    tile = 2048
    xmin, ymin, xmax, ymax = bbox
    sx, sy = (xmax - xmin) / width, (ymax - ymin) / height
    canvas = Image.new("RGB", (width, height))
    for ty in range(0, height, tile):
        for tx in range(0, width, tile):
            w, h = min(tile, width - tx), min(tile, height - ty)
            sub = (xmin + tx * sx, ymax - (ty + h) * sy, xmin + (tx + w) * sx, ymax - ty * sy)
            params = {
                "bbox": ",".join(f"{v:.3f}" for v in sub),
                "bboxSR": epsg, "imageSR": epsg,
                "size": f"{w},{h}", "format": "jpg",
            }
            part = _export_image(IMAGERY, params, ".jpg", "imagery")
            canvas.paste(Image.open(part).convert("RGB").resize((w, h)), (tx, ty))
    canvas.save(out, quality=92)
    return out
