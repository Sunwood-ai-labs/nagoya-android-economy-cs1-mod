import argparse
import json
from datetime import datetime
from pathlib import Path
from shutil import copyfile

from run import ROOT, ORIGIN, SAVE_ROOT, call, clock, compact, digest, measure, read, save_json


def journal(label):
    return [json.loads(line) for line in (ROOT / (label + ".jsonl")).read_text(encoding="utf-8").splitlines()]


def check_done(label):
    result = read(ROOT / (label + ".json"))
    history = journal(label)
    original = read(ORIGIN)
    control = journal("latest-runtime-baseline")
    initial = history[0]["baseline"]
    final = history[-1]["end"]
    assert result["sourceSha256"] == original["sha256"]
    assert dict(initial["city"]) == dict(control[0]["baseline"]["city"])
    assert {a["citizenId"] for a in initial["life"]["androids"]} == {
            a["citizenId"] for a in control[0]["baseline"]["life"]["androids"]}
    assert final["city"]["simulation"]["paused"] and clock(final)>clock(initial)
    delivery_rows = {}
    first = history[0]["opening"]
    snapshots = [first, *history[1:-1], final]
    for sample in snapshots:
        local = sample["life"]["nativeDeliveries"]
        assert local["nativeMapMode"]
        for leg in local["recent"]:
            key = tuple(leg[k] for k in ("android","from","to","departureFrame"))
            assert leg["factoryBefore"]-leg["factoryAfter"] == leg["stockAdded"]
            assert leg["shopAfter"]-leg["shopBefore"] == leg["stockAdded"]
            assert leg["arrivalEvidence"]
            delivery_rows[key] = leg
    delivered = final["life"]["nativeDeliveries"]["delivered"]
    assert delivered >= len(delivery_rows)
    before_by_id = {a["citizenId"]: a for a in first["life"]["androids"]}
    after_by_id = {a["citizenId"]: a for a in final["life"]["androids"]}
    charged = set()
    recharged = set()
    arrived = set()
    for sample in snapshots:
        for a in sample["life"]["androids"]:
            old = before_by_id.get(a["citizenId"], {})
            if a["chargeStarts"] > old.get("chargeStarts",0): charged.add(a["citizenId"])
            if a["battery"] > old.get("battery", 100): recharged.add(a["citizenId"])
            if a["nativeWorkArrivals"] > old.get("nativeWorkArrivals",0): arrived.add(a["citizenId"])
    receipt = result["saveRequest"]
    target = SAVE_ROOT / (receipt["saveName"] + ".crp")
    assert Path(receipt["path"]).resolve() == target.resolve()
    listed = next(item for item in call("/state/saves")["saves"] if item["name"] == receipt["saveName"])
    assert listed["length"] == target.stat().st_size > 0
    archive = ROOT / target.name
    assert not archive.exists()
    copyfile(target,archive)
    assert digest(target) == digest(archive)
    assert all(digest(original[k]) == original["sha256"] for k in ("gamePath","archive"))
    archive_receipt = dict(name=receipt["saveName"], gamePath=str(target), archived=str(archive), sha256=digest(archive))
    save_json(ROOT/"save.json",archive_receipt)
    proof = dict(delivered=delivered, goods=final["life"]["nativeDeliveries"]["stockAdded"],
                 stockVerifiedRows=len(delivery_rows), completedLegs=list(delivery_rows.values()),
                 charged=sorted(charged), batteryRise=sorted(recharged), arrivedAtWork=sorted(arrived),
                 savedResidentIds=sorted(after_by_id), archive=archive_receipt)
    save_json(ROOT/"proof.json",proof)
    print(json.dumps({k:v for k,v in proof.items() if k!="completedLegs"},ensure_ascii=False))


def readback(label):
    result = read(ROOT / (label + ".json"))
    archive = read(ROOT / "save.json")
    launch = read(ROOT / "launch-readback.json")
    proof = read(ROOT / "proof.json")
    assert launch["save"] == archive["name"] and launch["sha256"].lower() == archive["sha256"]
    assert digest(archive["gamePath"]) == digest(archive["archived"]) == archive["sha256"]
    terrain = call("/state/nagoya-terrain",{"x":0,"z":0})
    assert terrain["map"] == archive["name"] and terrain["mode"] == "LoadGame"
    status = call("/state/nagoya-coexistence")
    assert status["active"] and status["pilot"] and not status["error"]
    sample = measure()
    s = sample["life"]
    assert sample["city"]["simulation"]["paused"] and s["nativeMapDeliveries"]
    assert datetime.fromisoformat(s["utc"]) > datetime.fromisoformat(launch["utc"])
    before = journal(label)[-1]["end"]
    assert sample["city"]["buildIndex"] == before["city"]["buildIndex"]
    assert sample["city"]["network"] == before["city"]["network"]
    for field in ("mixedHomeBuildings", "mixedWorkplaces"):
        assert sample["relations"][field] == before["relations"][field]
    assert s["androidWorkMembers"] == before["life"]["androidWorkMembers"]
    original_time = datetime.fromisoformat(result["end"]["gameTime"])
    reloaded_time = clock(sample)
    assert reloaded_time.date() == original_time.date()
    assert sorted(a["citizenId"] for a in s["androids"]) == proof["savedResidentIds"]
    r = dict(scene=terrain, sample=sample, compact=compact(sample), archived=archive,
             clockComparison=dict(beforeSave=original_time.isoformat(), afterReload=reloaded_time.isoformat(),
                                  differenceSeconds=(reloaded_time-original_time).total_seconds()))
    save_json(ROOT/"readback.json",r)
    print(json.dumps(r["compact"]))


parser = argparse.ArgumentParser()
parser.add_argument("label")
parser.add_argument("action",choices=("save","readback"))
opts = parser.parse_args()
{"save":check_done,"readback":readback}[opts.action](opts.label)