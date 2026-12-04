import argparse
import json
import os
from datetime import datetime, timedelta, timezone
from hashlib import sha256
from pathlib import Path
from time import monotonic, sleep
from urllib.request import Request, urlopen

ROOT = Path(__file__).resolve().parent
MAP = ROOT.parent
TELEMETRY = MAP / "2026-11-27-coexist-operations/data/runtime/android-life-state.json"
ORIGIN = MAP / "2026-11-28-zoned-asphalt/continuous/save-38.json"
SAVE_ROOT = Path(os.environ["LOCALAPPDATA"]) / "Colossal Order/Cities_Skylines/Saves"
API = "http://127.0.0.1:32123"
SPEED = "/commands/set-simulation-speed"
FIELDS = ("commutesStarted", "nativeWorkArrivals", "nativeCommutePathFailures", "chargeStarts",
          "returnsStarted", "shopReturnsArrived")


def call(path, payload=None):
    data = json.dumps(payload).encode() if payload is not None else None
    req = Request(API + path, data=data, headers={"Content-Type": "application/json"} if data else {})
    with urlopen(req, timeout=6) as response:
        result = json.load(response)
    if not result.get("ok"):
        raise RuntimeError((path, result))
    return result


def read(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def save_json(path, data):
    with path.open("x", encoding="utf-8") as handle:
        json.dump(data, handle, ensure_ascii=False, indent=2)
        handle.write("\n")


def digest(path):
    with Path(path).open("rb") as stream:
        return sha256(stream.read()).hexdigest()


def measure(expected_run=None):
    city = call("/state/summary")
    city["roadTraffic"] = {key: city["roadTraffic"][key] for key in ("vehicleInstances", "spawnedRoadVehicles")}
    life = read(TELEMETRY)
    relations = call("/state/nagoya-coexist-relations")
    if life["error"] or (expected_run is not None and life["runId"] != expected_run):
        raise RuntimeError("Android telemetry failed or came from a different launch")
    return {"city": city, "life": life, "relations": relations}


def compact(sample):
    p = sample["life"]
    d = p.get("nativeDeliveries")
    r = sample["relations"]
    counts = {key: sum(a.get(key, 0) for a in p["androids"]) for key in FIELDS}
    return dict(gameTime=sample["city"]["gameTime"], telemetryTime=p["gameTime"],
                humans=p["nativeHumanResidents"], humanJobs=p["humansWithWorkplace"],
                androids=p["androidHomeMembers"], androidJobs=p["androidWorkMembers"],
                mixedHomes=r["mixedHomeBuildings"], mixedWorkplaces=r["mixedWorkplaces"],
                transit=p["androidInTransit"], charging=sum(a["charging"] for a in p["androids"]),
                events=counts, deliveries=None if d is None else {
                    k: d[k] for k in ("started","delivered","stockAdded","failedLegs","active",
                                      "stockedFactories","shopsWithSpace","observedGoodsOffers")})


def clock(sample):
    return datetime.fromisoformat(sample["city"]["gameTime"])


def fresh_after(run_id, game_time, expected_android_count=None):
    target = datetime.fromisoformat(game_time)
    for _ in range(3):
        sample = measure(run_id)
        life_time = datetime.fromisoformat(sample["life"]["gameTime"])
        count_matches = expected_android_count in (None, sample["life"]["androidHomeMembers"])
        if abs((life_time - target).total_seconds()) <= 95 and count_matches:
            return sample
        sleep(2)
    raise RuntimeError("No fresh Android sample at the paused game time")


def run(options):
    result_path = ROOT / (options.label + ".json")
    partial_path = ROOT / (options.label + ".jsonl")
    assert not result_path.exists() and not partial_path.exists(), options.label
    source = read(ORIGIN)
    assert all(digest(source[key]) == source["sha256"] for key in ("gamePath", "archive"))
    status = call("/state/nagoya-coexistence")
    demand = call("/state/nagoya-max-demand")
    assert status["active"] and status["pilot"] and not status["error"]
    assert demand["fullDemand"] and all(demand[k] == 100 for k in ("residential", "commercial", "workplace"))
    terrain = call("/state/nagoya-terrain", {"x": 0, "z": 0})
    assert terrain["map"] == source["name"] and terrain["mode"] == "LoadGame", terrain
    baseline = measure()
    if options.require_delivery:
        delivery = baseline["life"]["nativeDeliveries"]
        assert baseline["life"].get("nativeMapDeliveries") and delivery["nativeMapMode"], "Native city delivery subsystem did not activate"
    city = baseline["city"]
    assert city["simulation"]["paused"] and city["buildIndex"] == 89943
    assert city["network"]["segments"] == 27345 and city["gameTime"] == "0003-06-13T15:41:07"
    assert baseline["life"]["androidHomeMembers"] == len(baseline["relations"]["androids"]) > 0
    assert abs((datetime.now(timezone.utc) - datetime.fromisoformat(baseline["life"]["utc"])).total_seconds()) < 25
    run_id = baseline["life"]["runId"]
    admission = None
    opening = baseline
    if options.admit:
        request = {"count": options.admit, "x": options.x, "z": options.z, "radius": options.radius}
        admission = call("/commands/nagoya-coexist-admit", request)
        admission["request"] = request
        additions = admission["admissions"]
        assert additions and all(row["humanHousemates"] > 0 for row in additions)
        opening = fresh_after(run_id, city["gameTime"], baseline["life"]["androidHomeMembers"] + len(additions))
    target = clock(opening) + timedelta(days=options.days)
    readings = []
    stop_reason = "wall clock limit"
    print("OPEN", json.dumps(compact(opening)), flush=True)
    with partial_path.open("x", encoding="utf-8", buffering=1) as journal:
        def log(sample):
            journal.write(json.dumps(sample, ensure_ascii=False) + "\n")
        log({"opening": opening, "baseline": baseline, "admission": admission,
             "source": source, "status": status, "demand": demand})
        try:
            call(SPEED, {"paused": False, "speed": 3})
            deadline = monotonic() + options.wall
            for index in range(65):
                if monotonic() >= deadline:
                    break
                sleep(1.6)
                sample = measure(run_id)
                readings.append(sample)
                log(sample)
                if index % 5 == 0:
                    print("TICK", json.dumps(compact(sample)), flush=True)
                if clock(sample) >= target:
                    stop_reason = "requested game time reached"
                    break
        finally:
            call(SPEED, {"paused": True})
        stopped = call("/state/summary")
        assert stopped["simulation"]["paused"]
        end = fresh_after(run_id, stopped["gameTime"])
        log({"end": end, "stopReason": stop_reason})
    assert clock(end) > clock(opening)
    result = {"opening": compact(opening), "end": compact(end), "sourceSave": source["name"],
              "sourceSha256": source["sha256"], "demand": demand, "unlimitedMoney": status["active"],
              "admission": admission, "requestedGameDays": options.days, "journal": partial_path.name,
              "stopReason": stop_reason, "gameHours": (clock(end) - clock(opening)).total_seconds()/3600,
              "samples": len(readings)}
    if options.save:
        save_path = SAVE_ROOT / (options.save + ".crp")
        assert not save_path.exists(), save_path
        result["saveRequest"] = call("/commands/save", {"name": options.save})
    save_json(result_path, result)
    print("END", json.dumps(result, ensure_ascii=False), flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("label")
    parser.add_argument("--days", type=int, default=14, choices=range(1, 31))
    parser.add_argument("--wall", type=int, default=85, choices=range(15, 101))
    parser.add_argument("--admit", type=int, default=0, choices=range(25))
    parser.add_argument("--x", type=float, default=-570)
    parser.add_argument("--z", type=float, default=-230)
    parser.add_argument("--radius", type=float, default=1500)
    parser.add_argument("--save")
    parser.add_argument("--require-delivery", action="store_true")
    run(parser.parse_args())


if __name__ == "__main__":
    main()