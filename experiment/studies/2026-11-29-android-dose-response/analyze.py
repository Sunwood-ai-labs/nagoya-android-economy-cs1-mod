from collections import Counter
from decimal import Decimal
import json

from dose import ROOT, REFERENCE, DURATION_FRAMES, digest, read, save_json


KEYS=("totalRegistered","humanRegistered","cashChangeRaw","privateWorkers","privateCapacity","privateVacancies")


def extract(raw,dose):
    close=raw["trial"]["closing"]
    life=raw["closingCompact"]
    ids=set(raw["additionalAndroids"])
    new=[p for p in raw["closing"]["life"]["androids"] if p["citizenId"] in ids]
    jobs=close["cityWork"]
    return {
        "requested":dose,"admitted":len(ids),"humanResidents":life["humans"],
        "humanRegistered":life["humanJobs"],"androidRegistered":life["androidJobs"],
        "totalRegistered":life["humanJobs"]+life["androidJobs"],
        "privateWorkers":sum(j["registeredWorkers"] for j in jobs.values()),
        "privateCapacity":sum(j["capacity"] for j in jobs.values()),
        "privateVacancies":sum(j["vacancies"] for j in jobs.values()),
        "cashChangeRaw":close["cashRaw"]-raw["trial"]["opening"]["cashRaw"],
        "endingTaxAndTransitIncomeRaw":close["taxAndTransitIncomeRaw"],
        "endingOperatingExpensesRaw":close["operatingExpensesRaw"],
        "retained":len(new),"newWorkRegistered":sum(p["workUnitConfirmed"] for p in new),
        "newWorkArrivals":sum(p["nativeWorkArrivals"]>0 for p in new),
        "newWorkersWithPath":sum(p["commuteSamples"]>0 for p in new),
        "wardAdmissions":dict(Counter(g["ward"] for g in raw.get("admissions",[]) for _ in g.get("accepted",[]))),
        "sectors":jobs,
    }


def main():
    older=read(REFERENCE/"control.json")
    latest=[read(ROOT/f"dose-{n:04d}.json") for n in (0,10,100,1000)]
    all_runs=[older,*latest]
    locked=read(ROOT/"protocol-lock.json")
    assert digest(ROOT/"PROTOCOL.md")==locked["sha256"]
    same_start=older["trial"]["opening"]
    same_end=older["trial"]["endFrame"]
    for run in all_runs:
        t=run["trial"]
        assert t["completed"] and t["paused"] and t["opening"]==same_start and t["endFrame"]==same_end
        assert t["endFrame"]-t["startFrame"]==DURATION_FRAMES
        assert run["originalAndroids"]==older["originalAndroids"]
        assert run["sourceSha256"]==older["sourceSha256"]
    geo = read(ROOT/"dose-plan.json")
    plan_hash = digest(ROOT/"dose-plan.json")
    accepted = [read(ROOT/f"dose-{n:04d}-admission.json") for n in (10,100,1000)]
    for batch in accepted:
        assert batch["plan"] == plan_hash
        assert batch["admitted"] == len(batch["people"])
    homes=lambda batch:[(a["home"],a["unit"]) for a in batch["people"]]
    for a,b in zip(accepted,accepted[1:]):
        assert homes(a)==homes(b)[:len(a["people"])]
    rows=[extract(r,n) for r,n in zip(all_runs,(0,0,10,100,1000))]
    limits={k:[min(a[k] for a in rows[:2]),max(a[k] for a in rows[:2])] for k in KEYS}
    ten,hundred,thousand=rows[2:]
    outside=[k for k in KEYS[:3] if not limits[k][0]<=ten[k]<=limits[k][1]]
    hundred_rules={
        "workersAboveBothControls":hundred["privateWorkers"]>limits["privateWorkers"][1],
        "vacanciesBelowBothControls":hundred["privateVacancies"]<limits["privateVacancies"][0],
        "capacityAtLeastControlMinimum":hundred["privateCapacity"]>=limits["privateCapacity"][0]}
    rate=lambda row: str(Decimal(row["newWorkRegistered"])/row["admitted"])
    valid=lambda row: row["requested"]==row["admitted"]
    h1=None if not valid(ten) else not outside
    h2=None if not valid(hundred) else all(hundred_rules.values())
    h3=None if not (valid(hundred) and valid(thousand)) else (
        thousand["newWorkRegistered"]*hundred["admitted"]<hundred["newWorkRegistered"]*thousand["admitted"])
    result = dict(rows=rows,controlRange=limits,protocolSha256=locked["sha256"],housingPlanSha256=plan_hash,
                  admittedAddressPrefixesMatch=True,sourceSha256=older["sourceSha256"],
                  coveredHomeBuildings=geo["coveredHomeBuildings"],
                  h1WithinObservedControlRange=h1,h1OutsideFor=outside,h2VacancyHypothesis=h2,h2Checks=hundred_rules,
                  h3LowerWorkRegistrationShareAt1000=h3,h3Shares=[rate(hundred),rate(thousand)],
                  startFrame=same_start["frame"],endFrame=same_end)
    save_json(ROOT/"RESULT.json",result)
    print(json.dumps(result,ensure_ascii=False))


if __name__=="__main__":
    main()