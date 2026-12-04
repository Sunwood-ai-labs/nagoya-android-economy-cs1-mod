from decimal import Decimal
import json

from economy import ROOT, COEXIST, DURATION_FRAMES, digest, read, save_json


def totals(data):
    trial, life = data["trial"],data["closingCompact"]
    close = trial["closing"]
    open_raw = trial["opening"]["cashRaw"]
    cash = close["cashRaw"]
    return {
        "endingCashRaw":cash, "cashChangeRaw":cash-open_raw,
        "closingTaxAndTransitIncomeRaw":close["taxAndTransitIncomeRaw"],
        "closingOperatingExpensesRaw":close["operatingExpensesRaw"],
        "humanResidents": life["humans"], "humanWorkplaceRegistrations":life["humanJobs"],
        "androidResidents":life["androids"], "androidWorkplaceRegistrations":life["androidJobs"],
        "industrialCapacity":close["cityWork"]["industrial"]["capacity"],
        "industrialWorkers":close["cityWork"]["industrial"]["registeredWorkers"],
        "industrialVacancies":close["cityWork"]["industrial"]["vacancies"],
        "commercialCapacity":close["cityWork"]["commercial"]["capacity"],
        "commercialWorkers":close["cityWork"]["commercial"]["registeredWorkers"],
        "commercialVacancies":close["cityWork"]["commercial"]["vacancies"],
        "officeVacancies":close["cityWork"]["office"]["vacancies"],
        "androidCompletedDeliveries":life["deliveries"]["delivered"],
    }


def currency(raw,sign=False):
    fmt = "+,.2f" if sign else ",.2f"
    return format(Decimal(raw)/100,fmt)


def main():
    c,t = [read(ROOT/(phase+".json")) for phase in ("control","treatment")]
    a,b = c["trial"],t["trial"]
    src = read(COEXIST/"save.json")
    assert c["sourceSha256"]==t["sourceSha256"]==src["sha256"]
    for f in ("gamePath","archived"):
        assert digest(src[f])==src["sha256"]
    assert a["startFrame"]==b["startFrame"] and a["endFrame"]==b["endFrame"]
    assert a["endFrame"]-a["startFrame"]==DURATION_FRAMES
    assert a["opening"]==b["opening"]
    for trial in (a,b):
        assert trial["completed"] and trial["paused"] and not trial["fullDemand"]
        assert trial["endFrame"]==trial["closing"]["frame"]
    assert c["originalAndroids"] == t["originalAndroids"] and not c["additionalAndroids"]
    assert c["openingCompact"]["humans"] == t["openingCompact"]["humans"]
    opening_ids = set(t["additionalAndroids"])
    assert not (opening_ids & set(t["originalAndroids"]))
    ward_plan=read(ROOT/"admission-wards.json")
    by_ward = {g["area"]["area"]:len(g["assignments"]) for g in t["admissions"]}
    assert sum(by_ward.values()) == len(opening_ids)
    assert sum(v>0 for v in by_ward.values()) >= 6
    verified_home_ids = {row["area"]:set(row["homeIds"]) for row in ward_plan["areas"]}
    for group in t["admissions"]:
        assert all(a["home"] in verified_home_ids[group["area"]["area"]] for a in group["assignments"])
    remaining = [row for row in t["closing"]["life"]["androids"] if row["citizenId"] in opening_ids]
    primary = {"noExpansion":totals(c),"expansion":totals(t)}
    change = {k:primary["expansion"][k]-primary["noExpansion"][k] for k in primary["noExpansion"]}
    result = {
        "source":src["name"],"sourceSha256":src["sha256"],
        "startFrame":a["startFrame"],"endFrame":a["endFrame"],"startTime":a["opening"]["frameTime"],
        "endTime":a["closing"]["frameTime"],"openingCashRaw":a["opening"]["cashRaw"],
        "admitted":len(opening_ids),"admittedByWard":by_ward,
        "wardAreaFractionOfOfficialCity":ward_plan["totalAreaFractionInMap"],
        "newAndroidsRemaining":len(remaining),"newAndroidsWithWorkRegistration":sum(r["workUnitConfirmed"] for r in remaining),
        "newAndroidsWithConfirmedWorkArrival":sum(r["nativeWorkArrivals"]>0 for r in remaining),
        "newAndroidsWithCharging":sum(r["chargeStarts"]>0 for r in remaining),
        **primary,"expansionMinusNoExpansion":change,
    }
    save_json(ROOT/"compare.json",result)
    print(json.dumps(result,ensure_ascii=False,indent=2))


if __name__=="__main__":
    main()