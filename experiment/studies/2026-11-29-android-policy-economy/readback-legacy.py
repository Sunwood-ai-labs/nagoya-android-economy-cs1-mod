from datetime import datetime
import json
from pathlib import Path
import runpy

root = Path(__file__).resolve().parent
helper = runpy.run_path(str(root / "run-case.py"))
call, read, fresh_after = (helper[k] for k in ("call", "read", "fresh_after"))
journal = root / "legacy.jsonl"
rows = [json.loads(line) for line in journal.read_text(encoding="utf-8").splitlines()]
first = rows[0]
birth = rows[1]
before, opening = first["before"], birth["opening"]
ids = {r["citizen"] for r in birth["admissions"]}
trial = call(helper["STATUS"])
last_observed = next(row["state"] for row in reversed(rows) if row.get("reachedCheckpoint") == 3)
assert trial["completed"] and trial["paused"] and trial["closing"] == last_observed["closing"]
assert trial["endFrame"] == trial["closing"]["frame"] == trial["startFrame"] + 3 * helper["FRAMES_PER_CHECKPOINT"]
assert 0 <= trial["frame"] - trial["endFrame"] <= 8
town = call("/state/summary")
assert town["simulation"]["paused"]
closing = fresh_after(before["life"]["runId"], town["gameTime"])
known, transfers = {}, {}
helper["track_transfers"](opening["life"], set(), known)
helper["track_transfers"](closing["life"], known, transfers)
end = helper["new_members"](closing, ids)
born = helper["new_members"](opening, ids)
compact = helper["compact"]
result = {"case": "legacy", "sourceSha256": first["launch"]["sha256"], "protocolSha256": first["launch"]["protocolSha256"],
          "addedAndroidIds": sorted(ids), "birthEducation": birth["birthEducation"], "birthShifts": birth["birthShifts"],
          "birthShiftIds": {str(row["citizenId"]): row["shift"] for row in born},
          "before": compact(before), "opening": compact(opening), "closing": compact(closing),
          "gameDays": (datetime.fromisoformat(trial["closing"]["frameTime"]) - datetime.fromisoformat(trial["opening"]["frameTime"])).total_seconds() / 86400,
          "telemetryFrameAfterNativeClosing": trial["frame"] - trial["endFrame"],
          "addedRemaining": len(end), "addedRegistered": sum(r["workUnitConfirmed"] for r in end),
          "addedNightArrivalResidents": sum(r["nativeNightWorkArrivals"] > 0 for r in end),
          "addedNightArrivalsOfRemaining": sum(r["nativeNightWorkArrivals"] for r in end),
          "stockTransfers": helper["verified_transfers"](opening["life"], closing["life"], transfers),
          "nightHiring": {k: closing["life"][k] for k in ("nightVacancyPolicy", "nightHireCandidates", "rejectedNightHires")},
          "trial": trial}
with journal.open("a", encoding="utf-8") as out:
    helper["json_line"](out, {"closing": closing, "trial": trial, "readBackAfterExactClosing": True})
helper["save_json"](root / "legacy.json", result)
print("CLOSE legacy", result["gameDays"], result["closing"]["humanJobs"], result["addedRegistered"],
      result["addedNightArrivalResidents"], trial["closing"]["cashRaw"])
