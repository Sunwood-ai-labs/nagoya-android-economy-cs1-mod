import argparse
from collections import Counter
from datetime import datetime, timedelta
import json
from pathlib import Path
import sys
from time import monotonic, sleep
from urllib.error import URLError

ROOT = Path(__file__).resolve().parent
DOSE = ROOT.parent / "2026-11-29-android-dose-response"
ECONOMY = ROOT.parent / "2026-11-29-citywide-economy"
sys.path.insert(0, str(ECONOMY))
from economy import (COEXIST, OPENING_CASH, PREPARE, SPEED, START, STATUS, call,
                     cohort, compact, digest, fresh_after, json_line, life_ready, read, save_json)

from run import TELEMETRY

FRAMES_PER_CHECKPOINT = 17555

CASES = ("a-day8", "a-mixed8", "b-mixed8", "b-day8")


def starting_state(launch, source, reference):
    for delay in (45, 23, 24):
        sleep(delay)
        try:
            status = call(STATUS)
            if status["map"] == source["name"] and status["paused"]:
                observed = life_ready(launch)
                break
        except (URLError, TimeoutError, OSError, RuntimeError, AssertionError):
            continue
    else:
        raise RuntimeError("The sidecar and exact paused city were not ready by the third check")
    assert status["frame"] == reference["trial"]["startFrame"] and not status["funded"]
    assert not status["fullDemand"] and status["constructionProbe"] < 2147483647
    assert status["durationFrames"] == 3 * FRAMES_PER_CHECKPOINT, status["durationFrames"]
    assert observed["city"]["network"] == reference["before"]["city"]["network"]
    assert cohort(observed) == set(reference["originalAndroids"])
    for field in ("nativeHumanResidents", "humansWithWorkplace", "androidWorkMembers"):
        assert observed["life"][field] == reference["before"]["life"][field], field
    return status, observed


def admit(target):
    receipts = read(DOSE / f"dose-{target:04d}-admission.json")["receipts"]
    people = []
    for zone in receipts:
        found = call("/commands/nagoya-coexist-admit", zone["request"])["admissions"]
        address = lambda rows: [(row["home"], row["unit"]) for row in rows]
        assert address(found) == address(zone["accepted"]), zone["ward"]
        assert all(row["humanHousemates"] > 0 for row in found)
        people.extend(found)
    assert len(people) == len({row["citizen"] for row in people}) == target
    return people


def new_members(observed, ids):
    return [r for r in observed["life"]["androids"] if r["citizenId"] in ids]


def counts(rows, name):
    return dict(sorted(Counter(r[name] for r in rows).items()))


def track_transfers(snapshot, known, seen, field="recent"):
    data = snapshot["nativeDeliveries"]
    for movement in data[field]:
        key = tuple(movement[field] for field in ("android", "from", "to", "departureFrame", "gameTime"))
        if key not in known:
            seen[key] = movement


def verified_transfers(opening, closing, seen):
    initial = opening["nativeDeliveries"]
    final = closing["nativeDeliveries"]
    moved = list(seen.values())
    night = [m for m in moved if datetime.fromisoformat(m["gameTime"]).hour not in range(6, 22)]
    moved_total = final["delivered"] - initial["delivered"]
    stock_total = final["stockAdded"] - initial["stockAdded"]
    complete = moved_total == len(moved) and stock_total == sum(m["stockAdded"] for m in moved)
    return {"allHoursCompleted": moved_total, "allHoursStockAdded": stock_total,
            "nightCompleted": len(night) if complete else None,
            "nightStockAdded": sum(m["stockAdded"] for m in night) if complete else None,
            "completeTimeBreakdown": complete, "observations": moved}


def building_census(expected_frame):
    try:
        start = call(STATUS)
        assert start["paused"] and start["frame"] == expected_frame
        after = 0
        ids = set()
        services = {}
        for _ in range(16):
            page = call(f"/state/growables?limit=1500&afterId={after}")
            rows = page["growables"]
            assert len(rows) == page["returned"]
            for row in rows:
                assert row["id"] > after and row["id"] not in ids
                ids.add(row["id"])
                flags = set(row["flags"].split(", "))
                group = services.setdefault(row["service"], {
                    "all": 0, "completedActive": 0, "abandoned": 0, "levels": {}, "problems": {},
                })
                group["all"] += 1
                group["completedActive"] += int(row["active"] and not row["abandoned"] and "Completed" in flags)
                group["abandoned"] += int(row["abandoned"])
                levels = group["levels"]
                levels[row["level"]] = levels.get(row["level"], 0) + 1
                problems = group["problems"]
                if row["problems"]:
                    problems[row["problems"]] = problems.get(row["problems"], 0) + 1
            after = page["nextAfterId"]
            if after is None:
                break
            assert rows and after == rows[-1]["id"]
        else:
            raise ValueError("Native growable pagination exceeded 16 pages")
        assert len(ids) == page["total"]
        assert {key: value["all"] for key, value in services.items()} == page["countsByService"]
        end = call(STATUS)
        assert end["paused"] and end["frame"] == expected_frame and end["map"] == start["map"]
        return {"frame": expected_frame, "map": end["map"], "total": len(ids), "services": services}
    except (OSError, URLError, RuntimeError, ValueError, AssertionError) as error:
        return {"frame": expected_frame, "error": f"{type(error).__name__}: {error}"}


def run(case):
    target = 1000
    mixed = "-mixed" in case
    hours = 10 if case.endswith("10") else 8
    launch = read(ROOT / f"launch-{case}.json")
    reference = read(ECONOMY / "control.json")
    source = read(COEXIST / "save.json")
    lock = read(ROOT / "protocol-lock.json")
    original = read(ROOT.parent / "2026-11-29-android-policy-economy" / "launch-higher.json")
    manifest = read(ROOT / "build-manifest.json")
    assert launch["android"] == manifest["android"] and launch["bridge"] == original["bridge"]
    assert launch["sha256"] == original["sha256"]
    assert launch["flags"] == [flag for flag in original["flags"] if mixed or flag != "-nagoya-android-shift-night"] + [manifest["flagsByHours"][str(hours)], manifest["receivingFlag"]]
    assert lock["sha256"] == digest(ROOT / "PROTOCOL.md") == launch["protocolSha256"]
    assert datetime.fromisoformat(lock["utc"]) < datetime.fromisoformat(launch["utc"])
    for name in ("gamePath", "archived"):
        assert digest(source[name]) == reference["sourceSha256"] == launch["sha256"]
    pre, before = starting_state(launch, source, reference)

    with (ROOT / f"{case}.jsonl").open("x", encoding="utf-8", buffering=1) as log:
        json_line(log, {"pre": pre, "before": before, "launch": launch})
        funds = call(PREPARE, {})
        assert funds["frame"] == pre["frame"] and funds["paused"]
        assert funds["currentCashRaw"] == OPENING_CASH
        arrivals = admit(target) if target else []
        ids = {row["citizen"] for row in arrivals}
        run_id = before["life"]["runId"]
        opening = fresh_after(run_id, before["city"]["gameTime"], 42 + len(ids))
        assert not (ids & cohort(before)) and cohort(opening) == cohort(before) | ids
        assert opening["life"]["nativeHumanResidents"] == before["life"]["nativeHumanResidents"]
        born = new_members(opening, ids)
        assert not opening["life"]["nightVacancyPolicy"]
        expected_windows = {"equalEightHourShifts": hours == 8, "equalTenHourShifts": hours == 10,
                            "alignedWorkHours": True, "dayShiftStartHour": 7, "dayDispatchEndHour": 7 + hours,
                            "nightShiftStartHour": 22, "nightShiftEndHour": (22 + hours) % 24}
        schedule = {key: opening["life"][key] for key in expected_windows}
        assert schedule == expected_windows, schedule
        opening_deliveries = opening["life"]["nativeDeliveries"]
        assert not opening_deliveries["onsitePriorityWards"]
        assert opening_deliveries["nativeMapMode"] and opening_deliveries["retailReceivingHoursEnabled"]
        assert (opening_deliveries["receivingStartHour"], opening_deliveries["receivingEndHour"]) == (6, 22)
        assert opening_deliveries["closedArrivals"] == opening_deliveries["closedPotentialStock"] == 0
        education = counts(born, "education")
        shifts = counts(born, "shift")
        birth_shift_ids = {str(row["citizenId"]): row["shift"] for row in born}
        assert len(born) == len(ids)
        assert sum(p["workUnitConfirmed"] for p in born) == 0
        assert education == ({"ThreeSchools": target} if target else {}), education
        assert opening["life"]["educationPolicy"] == "high"
        assert opening["life"]["shiftPolicy"] == ("night" if mixed else "normal")
        assert shifts == ({"day": 504, "night": 496} if mixed else {"day": 1000})
        for row in opening["life"]["androids"]:
            expected_shift = "night" if mixed and (row["citizenId"] * 2654435761) & 0x80000000 else "day"
            assert row["shift"] == expected_shift
        json_line(log, {"opening": opening, "admissions": arrivals, "birthEducation": education, "birthShifts": shifts})
        print("BIRTH", case, len(ids), education, shifts, flush=True)
        opening_census = building_census(pre["frame"])
        json_line(log, {"buildingCensusOpening": opening_census})
        print("CENSUS OPEN", case, opening_census.get("total", opening_census.get("error")), flush=True)
        existing_transfers = {}
        track_transfers(opening["life"], set(), existing_transfers)
        transfers = {}
        closed_arrivals = {}
        status = call(START, {})
        assert status["running"] and status["startFrame"] == pre["frame"]
        assert status["opening"]["cashRaw"] == OPENING_CASH
        deadline = monotonic() + 610
        last_checkpoint = 0
        try:
            for poll in range(154):
                if monotonic() >= deadline:
                    break
                sleep(4)
                status = call(STATUS)
                try:
                    telemetry = read(TELEMETRY)
                    if telemetry["runId"] == run_id:
                        track_transfers(telemetry, existing_transfers, transfers)
                        track_transfers(telemetry, set(), closed_arrivals, "recentClosedArrivals")
                except (OSError, json.JSONDecodeError):
                    pass
                frame = status["frame"] - status["startFrame"]
                checkpoint = min(3, frame // FRAMES_PER_CHECKPOINT)
                if checkpoint > last_checkpoint:
                    json_line(log, {"reachedCheckpoint": checkpoint, "state": status})
                    print("CHECKPOINT", case, checkpoint * 30, frame, status["currentCashRaw"], flush=True)
                    last_checkpoint = checkpoint
                elif poll % 7 == 0:
                    print("TICK", case, frame, status["currentCashRaw"], flush=True)
                if status["completed"]:
                    break
        finally:
            if not status["completed"]:
                call(SPEED, {"paused": True})
        assert status["completed"] and status["paused"] and not status["fullDemand"], status["frame"]
        assert status["endFrame"] - status["startFrame"] == 3 * FRAMES_PER_CHECKPOINT
        assert status["closing"]["frame"] == status["endFrame"] and 0 <= status["frame"] - status["endFrame"] <= 8

        town = call("/state/summary")
        assert town["simulation"]["paused"]
        closing = fresh_after(run_id, town["gameTime"])
        assert closing["life"]["nativeDeliveries"]["startedOutsideAssignedShift"] == 0
        track_transfers(closing["life"], existing_transfers, transfers)
        track_transfers(closing["life"], set(), closed_arrivals, "recentClosedArrivals")
        closing_deliveries = closing["life"]["nativeDeliveries"]
        assert closing_deliveries["retailReceivingHoursEnabled"]
        assert len(closed_arrivals) == closing_deliveries["closedArrivals"]
        assert sum(row["potentialStock"] for row in closed_arrivals.values()) == closing_deliveries["closedPotentialStock"]
        assert all(datetime.fromisoformat(row["gameTime"]).hour not in range(6, 22) for row in closed_arrivals.values())
        movements = verified_transfers(opening["life"], closing["life"], transfers)
        assert movements["completeTimeBreakdown"] and movements["nightCompleted"] == movements["nightStockAdded"] == 0
        closing_census = building_census(status["frame"])
        json_line(log, {"closing": closing, "trial": status,
                        "buildingCensusOpening": opening_census, "buildingCensusClosing": closing_census})
        print("CENSUS CLOSE", case, closing_census.get("total", closing_census.get("error")), flush=True)

    end = new_members(closing, ids)
    data = {"case": case, "sourceSha256": source["sha256"], "protocolSha256": lock["sha256"],
            "dose": target, "block": case.split("-")[0], "schedule": "mixed" if mixed else "day", "hours": hours, "addedAndroidIds": sorted(ids), "birthEducation": education, "birthShifts": shifts,
            "birthShiftIds": birth_shift_ids,
            "before": compact(before), "opening": compact(opening), "closing": compact(closing),
            "gameDays": (datetime.fromisoformat(status["closing"]["frameTime"]) - datetime.fromisoformat(status["opening"]["frameTime"])).total_seconds() / timedelta(days=1).total_seconds(),
            "telemetryFrameAfterNativeClosing": status["frame"] - status["endFrame"],
            "addedRemaining": len(end), "addedRegistered": sum(row["workUnitConfirmed"] for row in end),
            "addedNightArrivalResidents": sum(row["nativeNightWorkArrivals"] > 0 for row in end),
            "addedNightArrivalsOfRemaining": sum(row["nativeNightWorkArrivals"] for row in end),
            "workWindows": schedule,
            "outsideShiftDispatches": closing["life"]["nativeDeliveries"]["startedOutsideAssignedShift"],
            "stockTransfers": movements,
            "closedArrivals": list(closed_arrivals.values()),
            "closedPotentialStock": closing_deliveries["closedPotentialStock"],
            "buildingCensus": {"opening": opening_census, "closing": closing_census},
            "nightHiring": {k: closing["life"][k] for k in ("nightVacancyPolicy", "nightHireCandidates", "rejectedNightHires")},
            "trial": status}
    save_json(ROOT / f"{case}.json", data)
    print("CLOSE", case, round(data["gameDays"], 3), data["closing"]["humanJobs"],
          data["addedRegistered"], data["addedNightArrivalResidents"], status["closing"]["cashRaw"], flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("case", choices=CASES)
    run(parser.parse_args().case)








