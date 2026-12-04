import argparse
from collections import Counter
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT.parent / "2026-11-29-citywide-economy"))
from economy import STATUS, call, read, save_json

SECTORS = ("Industrial", "Commercial", "Office")


def catalog():
    buildings = {}
    for sector in SECTORS:
        cursor = 0
        for _ in range(8):
            page = call(f"/state/growables?service={sector}&limit=1500&afterId={cursor}")
            for row in page["growables"]:
                assert row["service"] == sector
                buildings[row["id"]] = row
            following = page["nextAfterId"]
            if following is None:
                break
            assert following > cursor
            cursor = following
        else:
            raise RuntimeError("Growable catalog did not fit the bounded query")
    return buildings


def main(case):
    final = read(ROOT / f"{case}.json")
    status = call(STATUS)
    assert status["completed"] and status["paused"] and status["closing"] == final["trial"]["closing"]
    ids = set(final["addedAndroidIds"])
    if not ids:
        return
    towns = catalog()
    current = call("/state/nagoya-coexist-relations")["androids"]
    rows = []
    for item in current:
        if item["id"] not in ids or not item["work"]:
            continue
        row = towns.get(item["work"])
        rows.append({"android": item["id"], "work": item["work"],
                     "mappedSector": row["service"] if row else "Other or unavailable",
                     "level": row["level"] if row else None,
                     "active": row["active"] if row else None})
    grouped = dict(Counter(r["mappedSector"] for r in rows))
    save_json(ROOT / f"{case}-workplaces.json", {"nativeWorkplacePointers": len(rows),
        "verifiedWorkUnitMembership": final["addedRegistered"], "sectors": grouped, "workplaces": rows})
    print("WORKPLACES", case, grouped, flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("case", choices=("legacy", "higher", "night", "control"))
    main(parser.parse_args().case)
