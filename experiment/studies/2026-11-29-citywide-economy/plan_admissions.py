"""Read-only planner for a geographically spread Android admission treatment.

Only GETs /state/growables.  It never changes simulation state.  The output is
an array of {area, x, z, radius, count}; area names are spatial labels, not
claims derived from an administrative ward polygon.  A caller can rerun this
script against the same save and get a fresh, evidence-backed plan.
"""
from __future__ import annotations

import argparse
import json
import math
import sys
from collections import defaultdict
from pathlib import Path
from urllib.request import Request, urlopen

HERE = Path(__file__).resolve().parent
SOURCE = HERE.parent / "2026-11-29-android-co-creation"
DEFAULT_OUTPUT = HERE / "admission-plan.json"
API = "http://127.0.0.1:32123"


def get(path: str) -> dict:
    """GET a state endpoint; deliberately no POST-capable helper is exposed."""
    with urlopen(Request(API + path), timeout=5) as response:
        result = json.load(response)
    if not result.get("ok", False):
        raise RuntimeError((path, result))
    return result


def growables(service: str) -> list[dict]:
    rows: list[dict] = []
    after = 0
    for _ in range(10):
        page = get(f"/state/growables?limit=5000&service={service}&afterId={after}")
        rows.extend(
            row for row in page["growables"]
            if row.get("active") and not row.get("abandoned") and row.get("accessSegment")
        )
        nxt = page.get("nextAfterId")
        if nxt is None:
            return rows
        if nxt <= after:
            raise RuntimeError(f"non-advancing {service} cursor: {after}->{nxt}")
        after = nxt
    raise RuntimeError(f"pagination exceeded for {service}")


def xy(row: dict) -> tuple[float, float]:
    p = row["position"]
    return float(p["x"]), float(p["z"])


def buckets(rows: list[dict], size: float = 900.0) -> dict[tuple[int, int], list[dict]]:
    out: dict[tuple[int, int], list[dict]] = defaultdict(list)
    for row in rows:
        x, z = xy(row)
        out[(math.floor(x / size), math.floor(z / size))].append(row)
    return out


def nearby(index: dict[tuple[int, int], list[dict]], x: float, z: float,
           radius: float, size: float = 900.0) -> list[dict]:
    ix, iz = math.floor(x / size), math.floor(z / size)
    reach = math.ceil(radius / size) + 1
    r2 = radius * radius
    return [
        row for gx in range(ix - reach, ix + reach + 1)
        for gz in range(iz - reach, iz + reach + 1)
        for row in index.get((gx, gz), ())
        if (xy(row)[0] - x) ** 2 + (xy(row)[1] - z) ** 2 <= r2
    ]


# These labels keep the plan legible to a human operator.  The local archive
# contains no ward-boundary/engine-transform pairing, so the labels are not
# used as inferred ward membership.  Coordinates remain the source of truth.
SPATIAL_LABELS = (
    "northwest-pocket", "west-pocket", "west-central-pocket", "central-pocket",
    "northeast-pocket", "east-pocket", "southeast-pocket", "south-pocket",
    "southwest-pocket", "far-east-pocket", "far-west-pocket", "north-pocket",
)


def make_plan(residential: list[dict], commercial: list[dict], industrial: list[dict],
              count: int = 80, radius: float = 420.0, pockets: int = 10) -> list[dict]:
    homes = buckets(residential)
    shops = buckets(commercial)
    jobs = buckets(industrial)
    candidates = []
    for (gx, gz), rows in homes.items():
        if len(rows) < 8:
            continue
        x = sum(xy(row)[0] for row in rows) / len(rows)
        z = sum(xy(row)[1] for row in rows) / len(rows)
        near_shops = nearby(shops, x, z, 700)
        near_jobs = nearby(jobs, x, z, 900)
        score = len(rows) + 2 * min(len(near_shops), 20) + 2 * min(len(near_jobs), 20)
        candidates.append((score, len(rows), len(near_shops), len(near_jobs), x, z, gx, gz))
    candidates.sort(reverse=True)
    def sector(x, z):
        return (0 if x < -2880 else 2 if x > 2880 else 1,
                0 if z < -2880 else 2 if z > 2880 else 1)

    chosen, used_sectors = [], set()
    for spread_first in (True, False):
        for candidate in candidates:
            if len(chosen) >= pockets:
                break
            x, z = candidate[4:6]
            cell = sector(x, z)
            if spread_first and cell in used_sectors:
                continue
            if len(nearby(homes, x, z, radius)) < 12:
                continue
            if any(math.hypot(x - old[4], z - old[5]) < 2*radius for old in chosen):
                continue
            chosen.append(candidate)
            used_sectors.add(cell)
    if len(chosen) < 8:
        raise RuntimeError(f"only {len(chosen)} separated residential pockets found")
    chosen.sort(key=lambda item: (item[5], item[4]))
    base, extra = divmod(count, len(chosen))
    return [
        {
            "area": f"pocket-{i+1:02d}", "sector": list(sector(item[4], item[5])),
            "x": round(item[4], 3),
            "z": round(item[5], 3),
            "radius": radius,
            "count": base + (1 if i < extra else 0),
        }
        for i, item in enumerate(chosen)
    ]


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT)
    parser.add_argument("--count", type=int, default=80)
    parser.add_argument("--pockets", type=int, default=10)
    parser.add_argument("--radius", type=float, default=420.0)
    args = parser.parse_args()
    if not 8 <= args.pockets <= 12:
        raise SystemExit("--pockets must be 8..12")
    residential, commercial, industrial = (growables(service) for service in ("Residential", "Commercial", "Industrial"))
    plan = make_plan(residential, commercial, industrial, args.count, args.radius, args.pockets)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(plan, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"plan": plan, "active": {"Residential": len(residential), "Commercial": len(commercial), "Industrial": len(industrial)}, "output": str(args.output)}, ensure_ascii=False))


if __name__ == "__main__":
    main()
