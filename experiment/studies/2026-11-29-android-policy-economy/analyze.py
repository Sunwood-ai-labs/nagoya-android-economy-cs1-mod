import argparse
from datetime import datetime
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent
SECTORS = ("industrial", "commercial", "office")
CASES = ("control", "legacy", "higher", "night")


def summarize(case):
    data = json.loads((ROOT / f"{case}.json").read_text(encoding="utf-8-sig"))
    trial = data["trial"]
    assert data["case"] == case and trial["completed"] and trial["paused"]
    origin = trial["opening"]
    baseline = datetime.fromisoformat(origin["frameTime"])
    points = {}
    for day, field in ((30, "day30"), (60, "day60"), (90, "closing")):
        point = trial[field]
        assert point["frame"] - origin["frame"] == (day // 30) * 17555
        elapsed = (datetime.fromisoformat(point["frameTime"]) - baseline).total_seconds() / 86400
        assert abs(elapsed - day) < 0.01
        people = point["people"]
        assert people["openingHumans"] == origin["people"]["openingHumans"]
        points[day] = {"gameDays": elapsed, "cashGain": (point["cashRaw"] - origin["cashRaw"]) / 100,
                       "taxAndTransitSnapshot": point["taxAndTransitIncomeRaw"] / 100, "people": people,
                       "workerWarnings": sum(point["cityWork"][s]["workerWarnings"] for s in SECTORS),
                       "educatedWarnings": sum(point["cityWork"][s]["educatedWorkerWarnings"] for s in SECTORS),
                       "jobs": sum(point["cityWork"][s]["registeredWorkers"] for s in SECTORS),
                       "vacancies": sum(point["cityWork"][s]["vacancies"] for s in SECTORS),
                       "sectors": point["cityWork"]}
    assert abs(data["gameDays"] - 90.0) < .01
    return {"case": case, "source": data["sourceSha256"], "protocol": data["protocolSha256"],
            "birthEducation": data["birthEducation"], "birthShifts": data["birthShifts"],
            "humanResidents": data["closing"]["humans"], "humanJobs": data["closing"]["humanJobs"],
            "androidNewJobs": data["addedRegistered"], "androidNightWorkers": data["addedNightArrivalResidents"],
            "nightArrivalsAmongRemaining": data["addedNightArrivalsOfRemaining"],
            "transfers": {k: v for k, v in data["stockTransfers"].items() if k != "observations"},
            "nightHiring": data["nightHiring"], "days": points,
            "androidWorkplaceSectors": json.loads((ROOT / f"{case}-workplaces.json").read_text(encoding="utf-8"))["sectors"]
                if case != "control" else {},
            "androidSnapshotFrameOffset": data["telemetryFrameAfterNativeClosing"]}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("cases", nargs="*")
    args = parser.parse_args()
    cases = args.cases or CASES
    if any(case not in CASES for case in cases):
        parser.error("case must be one of " + ", ".join(CASES))
    info = [summarize(case) for case in cases]
    assert len({(x["source"], x["protocol"]) for x in info}) == 1
    assert len({x["days"][90]["people"]["openingHumans"] for x in info}) == 1
    print(json.dumps(info, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()


