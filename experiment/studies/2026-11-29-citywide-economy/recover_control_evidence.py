import json
from economy import ROOT, STATUS, DURATION_FRAMES, call, cohort, compact, fresh_after, json_line, save_json

journal = ROOT/"control.jsonl"
history = [json.loads(row) for row in journal.read_text(encoding="utf-8").splitlines()]
assert len(history)>2 and "closing" not in history[-1]
before, source = history[0]["before"],history[0]["source"]
opening = history[1]["opening"]
trial = call(STATUS)
assert trial["completed"] and trial["paused"] and not trial["fullDemand"]
assert trial["startFrame"] == history[0]["trial"]["frame"]
assert trial["endFrame"]-trial["startFrame"] == DURATION_FRAMES
assert trial["closing"]["frame"] == trial["endFrame"] and trial["frame"]-trial["endFrame"]==1
city = call("/state/summary")
assert city["simulation"]["paused"]
closing = fresh_after(before["life"]["runId"],city["gameTime"])
with journal.open("a",encoding="utf-8") as log:
    json_line(log,{"closing":closing,"trial":trial,"recoveredFromFrozenNativeSnapshot":True})
data = {"phase":"control","sourceSha256":source["sha256"],"before":before,"opening":opening,"closing":closing,
        "trial":trial,"admissions":[],"originalAndroids":sorted(cohort(before)),"additionalAndroids":[],
        "openingCompact":compact(opening),"closingCompact":compact(closing)}
save_json(ROOT/"control.json",data)
print(json.dumps({"trial":trial["closing"],"life":data["closingCompact"]},ensure_ascii=False))