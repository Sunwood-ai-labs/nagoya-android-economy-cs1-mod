import argparse
from datetime import datetime
import json
from pathlib import Path
import sys
from time import monotonic, sleep

ROOT = Path(__file__).resolve().parent
REFERENCE = ROOT.parent / "2026-11-29-citywide-economy"
sys.path.insert(0,str(REFERENCE))
from economy import (COEXIST, DURATION_FRAMES, OPENING_CASH, PREPARE, START, STATUS,
                     SPEED, call, cohort, compact, digest, fresh_after, json_line,
                     life_ready, read, save_json)


def admit(target, dose):
    if target==0:
        return [],[]
    plan=read(ROOT/"dose-plan.json")
    areas=plan["areas"]
    assert 10<=len(areas)<=400 and all(1<=x["count"]<=24 for x in areas)
    receipts, people = [],[]
    for entry in areas:
        if len(people)==target: break
        request={k:entry[k] for k in ("x","z","radius","count")}
        request["count"]=min(request["count"],target-len(people))
        response=call("/commands/nagoya-coexist-admit",request)["admissions"]
        assert len(response)<=request["count"]
        homes=set(entry["homeIds"])
        assert all(r["humanHousemates"]>0 and r["home"] in homes for r in response)
        receipts.append({"ward":entry["area"],"request":request,"accepted":response})
        people.extend(response)
    ids=[row["citizen"] for row in people]
    assert len(ids)==len(set(ids))
    lookup=ROOT/"dose-{:04d}-admission.json".format(dose)
    save_json(lookup,{"requested":target,"admitted":len(ids),"receipts":receipts,"people":people,
                      "plan":digest(ROOT/"dose-plan.json")})
    return receipts,people


def run(dose):
    label="dose-{:04d}".format(dose)
    output = ROOT/(label+".json")
    trace = ROOT/(label+".jsonl")
    assert not output.exists() and not trace.exists()
    old=read(REFERENCE/"control.json")
    launch=read(ROOT/f"launch-{dose}.json")
    prior=read(REFERENCE/"launch-control.json")
    source=read(COEXIST/"save.json")
    lock=read(ROOT/"protocol-lock.json")
    assert digest(ROOT/"PROTOCOL.md")==lock["sha256"]==launch["protocolSha256"]
    assert datetime.fromisoformat(lock["lockedUtc"])<datetime.fromisoformat(launch["utc"])
    for key in ("bridge","android","flags"):
        assert launch[key]==prior[key]
    for key in ("gamePath","archived"):
        assert digest(source[key])==source["sha256"]==old["sourceSha256"]==launch["sha256"]
    terrain=call("/state/nagoya-terrain",{"x":0,"z":0})
    assert terrain["map"]==source["name"] and terrain["mode"]=="LoadGame"
    before=life_ready(launch)
    pre=call(STATUS)
    trial_ready=(pre["paused"] and not pre["funded"] and not pre["fullDemand"]
                 and pre["constructionProbe"]<2147483647)
    assert trial_ready and pre["durationFrames"]==DURATION_FRAMES
    assert pre["frame"]==old["trial"]["startFrame"] and pre["map"]==old["trial"]["map"]
    assert before["city"]["network"]==old["before"]["city"]["network"]
    assert sorted(cohort(before))==old["originalAndroids"]
    for k in ("nativeHumanResidents","humansWithWorkplace","androidWorkMembers"):
        assert before["life"][k]==old["before"]["life"][k],k

    with trace.open("x",encoding="utf-8",buffering=1) as handle:
        json_line(handle,{"source":source,"launch":launch,"before":before,"trial":pre})
        funds=call(PREPARE,{})
        assert funds["paused"] and funds["funded"] and funds["frame"]==pre["frame"]
        assert funds["currentCashRaw"]==OPENING_CASH
        receipts,people=admit(dose,dose)
        ids={r["citizen"] for r in people}
        assert not (ids & cohort(before))
        if dose:
            assert ids, "No planned Android could be admitted"
        if dose>10:
            previous=read(ROOT/("dose-{:04d}-admission.json".format(10 if dose==100 else 100)))
            homes=lambda rows:[(x["home"],x["unit"]) for x in rows]
            assert homes(people[:len(previous["people"])])==homes(previous["people"]),"Admission prefixes differ"
        run_id=before["life"]["runId"]
        opening=fresh_after(run_id,before["city"]["gameTime"],42+len(ids))
        assert cohort(opening)==cohort(before)|ids
        assert opening["life"]["nativeHumanResidents"]==before["life"]["nativeHumanResidents"]
        json_line(handle,{"admissions":receipts,"opening":opening,"funds":funds})
        announced=call(START,{})
        assert announced["running"] and announced["startFrame"]==pre["frame"]
        assert announced["opening"]==old["trial"]["opening"]
        print("OPEN",dose,"requested",len(ids),"admitted",len({r["ward"] for r in receipts if r["accepted"]}),
              "wards",pre["frame"],flush=True)
        deadline=monotonic()+180
        trial=announced
        try:
            for counter in range(85):
                if monotonic()>=deadline: break
                sleep(2)
                trial=call(STATUS)
                if trial["completed"]: break
                json_line(handle,{"frameSample":trial})
                if counter%12==0:
                    print("TICK",dose,trial["frame"]-trial["startFrame"],trial["currentCashRaw"],flush=True)
        finally:
            if not trial["completed"]: call(SPEED,{"paused":True})
        assert trial["completed"] and trial["paused"] and not trial["fullDemand"]
        assert trial["endFrame"]-trial["startFrame"]==DURATION_FRAMES
        assert trial["closing"]["frame"]==trial["endFrame"] and 0<=trial["frame"]-trial["endFrame"]<=1
        assert trial["endFrame"]==old["trial"]["endFrame"]
        game=call("/state/summary")
        assert game["simulation"]["paused"]
        closing=fresh_after(run_id,game["gameTime"])
        json_line(handle,{"closing":closing,"trial":trial})

    data={"phase":label,"sourceSha256":source["sha256"],"before":before,"opening":opening,"closing":closing,
          "openingCompact":compact(opening),"closingCompact":compact(closing),"trial":trial,
          "originalAndroids":sorted(cohort(before)),"additionalAndroids":sorted(ids),
          "admissions":receipts,"requested":dose,"protocolSha256":lock["sha256"]}
    save_json(output,data)
    remaining=[r for r in closing["life"]["androids"] if r["citizenId"] in ids]
    print("CLOSE",json.dumps({"requested":dose,"admitted":len(ids),"frame":trial["endFrame"],
        "employment":data["closingCompact"]["humanJobs"],"newJobs":sum(x["workUnitConfirmed"] for x in remaining),
        "cashRaw":trial["closing"]["cashRaw"],"industry":trial["closing"]["cityWork"]},ensure_ascii=False),flush=True)


if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("dose",type=int,choices=(0,10,100,1000))
    run(parser.parse_args().dose)