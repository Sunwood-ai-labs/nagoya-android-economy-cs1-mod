import argparse
from datetime import datetime, timezone
from hashlib import sha256
import json
from pathlib import Path
import sys
from time import monotonic, sleep

ROOT = Path(__file__).resolve().parent
COEXIST = ROOT.parent / "2026-11-29-android-co-creation"
sys.path.insert(0, str(COEXIST))
from run import call, read, save_json, measure, fresh_after, compact, digest

STATUS = "/state/nagoya-economy-trial"
PREPARE = "/commands/nagoya-economy-prepare"
START = "/commands/nagoya-economy-start"
SPEED = "/commands/set-simulation-speed"
DURATION_FRAMES = 17555
OPENING_CASH = 150000000


def json_line(handle, data):
    handle.write(json.dumps(data, ensure_ascii=False) + "\n")


def cohort(sample):
    return {a["citizenId"] for a in sample["life"]["androids"]}


def life_ready(launch):
    sample = measure()
    life = sample["life"]
    assert datetime.fromisoformat(life["utc"]) >= datetime.fromisoformat(launch["utc"])
    assert life["nativeMapDeliveries"] and life["nativeDeliveries"]["nativeMapMode"]
    assert life["androidHomeMembers"] == len(cohort(sample)) == 42
    return sample


def admit():
    raw = read(ROOT / "admission-wards.json")
    areas = raw["areas"] if isinstance(raw,dict) else raw
    assert 6 <= len(areas) <= 16
    accepted = []
    for area in areas:
        request = {k:area[k] for k in ("x","z","radius","count")}
        receipt = call("/commands/nagoya-coexist-admit", request)
        rows = receipt["admissions"]
        assert len(rows) <= request["count"] and all(row["humanHousemates"]>0 for row in rows)
        assert all(row["home"] in area["homeIds"] for row in rows)
        accepted.append(dict(area={k:v for k,v in area.items() if k!="homeIds"}, assignments=rows))
    ids = [row["citizen"] for group in accepted for row in group["assignments"]]
    assert len(ids) == len(set(ids)) and len(ids)>=24
    assert len([a for a in accepted if a["assignments"]]) >= 6
    return accepted, set(ids)


def run(phase):
    result_path = ROOT / (phase+".json")
    journal_path = ROOT / (phase+".jsonl")
    assert not result_path.exists() and not journal_path.exists()
    launch = read(ROOT / ("launch-"+phase+".json"))
    source = read(COEXIST / "save.json")
    for key in ("gamePath","archived"):
        assert digest(source[key]) == source["sha256"] == launch["sha256"]
    terrain = call("/state/nagoya-terrain",{"x":0,"z":0})
    assert terrain["map"] == source["name"] and terrain["mode"] == "LoadGame"
    before = life_ready(launch)
    pre = call(STATUS)
    assert pre["paused"] and not pre["funded"] and not pre["fullDemand"]
    assert pre["constructionProbe"] < 2147483647 and pre["durationFrames"] == DURATION_FRAMES
    bridge = call("/state/nagoya-coexistence")
    assert bridge["pilot"] and not bridge["active"] and not bridge["error"]
    if phase == "treatment":
        control = read(ROOT/"control.json")
        assert pre["frame"] == control["trial"]["startFrame"]
        assert before["city"]["network"] == control["before"]["city"]["network"]
        assert cohort(before) == set(control["originalAndroids"])
        for name in ("nativeHumanResidents","humansWithWorkplace","androidWorkMembers"):
            assert before["life"][name] == control["before"]["life"][name], name

    with journal_path.open("x",encoding="utf-8",buffering=1) as log:
        json_line(log,{"before":before,"trial":pre,"source":source,"launch":launch})
        funds = call(PREPARE,{})
        assert funds["funded"] and funds["currentCashRaw"] == OPENING_CASH
        assert funds["paused"] and funds["frame"] == pre["frame"]
        groups, additions = admit() if phase == "treatment" else ([],set())
        opening = fresh_after(before["life"]["runId"], before["city"]["gameTime"], 42+len(additions))
        assert cohort(opening) == cohort(before)|additions
        assert opening["life"]["nativeHumanResidents"] == before["life"]["nativeHumanResidents"]
        json_line(log,{"opening":opening,"funds":funds,"admissions":groups})
        announced = call(START,{})
        assert announced["running"] and announced["startFrame"] == pre["frame"]
        assert announced["opening"]["cashRaw"] == OPENING_CASH
        print("OPEN",json.dumps({"phase":phase,"frame":pre["frame"],"admitted":len(additions),
            "sectorsWithAdmitted":sum(bool(a["assignments"]) for a in groups),"opening":announced["opening"]}),flush=True)

        deadline = monotonic()+180
        trial = announced
        for counter in range(85):
            if monotonic()>=deadline:
                break
            sleep(2)
            trial=call(STATUS)
            if trial["completed"]:
                break
            json_line(log,{"frameSample":trial})
            if counter%12 == 0:
                print("TICK",trial["frame"]-trial["startFrame"],trial["currentCashRaw"],flush=True)
        if not trial["completed"]:
            call(SPEED,{"paused":True})
            raise RuntimeError("Native timer did not reach the agreed stop frame")
        assert trial["paused"] and not trial["fullDemand"]
        assert trial["endFrame"]-trial["startFrame"] == DURATION_FRAMES
        assert trial["closing"]["frame"] == trial["endFrame"] and 0 <= trial["frame"]-trial["endFrame"] <= 1
        closing_city = call("/state/summary")
        assert closing_city["simulation"]["paused"]
        closing = fresh_after(before["life"]["runId"],closing_city["gameTime"])
        json_line(log,{"closing":closing,"trial":trial})

    data = {"phase":phase,"sourceSha256":source["sha256"],"before":before,"opening":opening,"closing":closing,
            "trial":trial,"admissions":groups,"originalAndroids":sorted(cohort(before)),"additionalAndroids":sorted(additions),
            "openingCompact":compact(opening),"closingCompact":compact(closing)}
    save_json(result_path,data)
    print("CLOSE",json.dumps({"phase":phase,"trial":trial,"life":data["closingCompact"]}),flush=True)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("phase",choices=("control","treatment"))
    run(parser.parse_args().phase)