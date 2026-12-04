import json
from collections import Counter
from hashlib import sha256
from math import hypot
from pathlib import Path
import runpy

ROOT = Path(__file__).resolve().parent
PAIR = ROOT.parent / "2026-11-30-retail-neighborhood-housing"
shared = runpy.run_path(str(PAIR / "compare-housing.py"))
read, table, point, usable = (shared[k] for k in ("read", "table", "point", "usable"))

def check_new_city(cases, old_opening, planned):
    variant = read(ROOT / "built-day8.json")
    launch = read(ROOT / "launch-built-day8.json")
    previous = read(PAIR / "launch-housing-day8.json")
    lock = read(ROOT / "protocol-lock.json")
    assert sha256((ROOT/"PROTOCOL.md").read_bytes()).hexdigest() == lock["sha256"]
    assert launch["protocolSha256"] == variant["protocolSha256"] == lock["sha256"]
    assert all(launch[k] == previous[k] for k in ("sha256", "save", "android", "bridge", "flags"))
    assert variant["sourceSha256"] == launch["sha256"]
    assert variant["addedAndroidIds"] == cases["control-day8"]["addedAndroidIds"]
    assert variant["birthEducation"] == {"ThreeSchools":1000} and variant["birthShifts"] == {"day":1000}
    assert variant["outsideShiftDispatches"] == 0
    t = variant["trial"]
    assert t["completed"] and t["paused"] and not t["fullDemand"] and t["map"] == previous["save"]
    assert t["startFrame"] == 531303 and t["endFrame"] == 583968 and t["opening"]["cashRaw"] == 150000000
    assert read(ROOT / "built-day8-zone-apply.json")["plots"] == planned
    built = read(ROOT / "built-day8-built-homes.json")
    preflight = read(ROOT / "built-plot-preflight.json")
    accepted = preflight["accepted"]
    planned_keys = {(p["block"],p["row"]) for p in planned}
    checked_keys = {(p["block"],p["row"]) for p in accepted + [row["plot"] for row in preflight["rejected"]]}
    assert checked_keys == planned_keys and len(planned_keys) == len(planned) == 40
    assert len(accepted)+len(preflight["rejected"]) == len(planned)
    assert 0 < len(built) == len({b["buildingId"] for b in built}) == len(accepted)
    for house, plot in zip(built, accepted):
        assert house["zone"] == "ResidentialLow" and house["assignedCells"] == 4 and not house["dryRun"]
        assert house["block"] == plot["block"] and hypot(house["x"]-plot["x"], house["z"]-plot["z"]) < .5
    opening, closing = (variant["buildingCensus"][when] for when in ("opening","closing"))
    assert opening["frame"] == t["startFrame"] and closing["frame"] == t["frame"]
    assert opening["map"] == closing["map"] == t["map"]
    assert opening["total"] == old_opening["total"]+len(built)
    assert opening["residentsByHome"] == old_opening["residentsByHome"]
    opening_sites = {s["id"]: s for s in opening["sites"]}
    old_sites = {s["id"]: s for s in old_opening["sites"]}
    assert set(opening_sites) == set(old_sites) | {h["buildingId"] for h in built}
    before = {s["id"]: (s["service"], s["subService"], s["level"], point(s), s["active"], s["abandoned"]) for s in old_sites.values()}
    after = {s["id"]: (s["service"], s["subService"], s["level"], point(s), s["active"], s["abandoned"]) for s in opening_sites.values() if s["id"] in before}
    assert before == after
    assert len({s["id"] for s in closing["sites"]}) == len(closing["sites"]) == closing["total"]
    v = variant["retailVisitAudit"]
    assert v["total"] == sum(r[4] for r in v["stores"]) > 0
    with (ROOT/"built-day8.jsonl").open(encoding="utf-8") as f:
        first, admission = map(json.loads, [next(f), next(f)])
        for line in f:
            last = json.loads(line)
    assert first["launch"] == launch and last["trial"] == t
    assert last["buildingCensusOpening"] == opening and last["buildingCensusClosing"] == closing
    assert admission["opening"]["life"]["nativeDeliveries"]["retailVisitAudit"]["total"] == 0
    assert last["closing"]["life"]["nativeDeliveries"]["retailVisitAudit"] == v
    return variant, built


def main():
    cases, earlier, plots, baseline = shared["check_openings"]()
    variant, built = check_new_city(cases, baseline, plots)
    centers = {s["id"]: point(s) for s in baseline["sites"] if s["id"] in {p["store"] for p in plots}}
    labels = ("現状維持", "住宅用に指定", "住宅を建設")
    data = [shared["measure"](rec, plots, centers, baseline)
            for rec in [cases["control-day8"], cases["housing-day8"], variant]]
    end = variant["buildingCensus"]["closing"]
    finished = {s["id"]: s for s in end["sites"]}
    confirmed_houses = {
        h["buildingId"]: end["residentsByHome"].get(str(h["buildingId"]),0)
        for h in built
        if h["buildingId"] in finished
        and finished[h["buildingId"]]["service"] == "Residential"
        and usable(finished[h["buildingId"]])
        and hypot(point(finished[h["buildingId"]])[0]-h["x"], point(finished[h["buildingId"]])[1]-h["z"]) < .5
    }
    assert all(data[2]["newHomeIds"].get(home, -1) == n for home, n in confirmed_houses.items())
    metrics = (
        ("追加区画で完成・稼働した住宅", "onPlotsHomes"),
        ("追加区画で入居した住宅", "onPlotsOccupied"),
        ("追加区画の入居人数", "onPlotsResidents"),
        ("対象街区の居住者", "localResidents"),
        ("対象5店への住民来訪", "targetVisits"),
        ("対象街区の住民来訪", "localVisits"),
        ("対象街区の稼働中の店舗", "localActiveStores"),
        ("対象街区の客不足表示", "localWarnings"),
        ("対象街区の放棄店舗", "localAbandonedStores"),
        ("街全体の人の住民", "humanResidents"),
        ("街全体のAndroid住民", "androidResidents"),
        ("人の職場登録", "humanJobs"),
        ("市の残高増（ゲーム内通貨）", "cash"),
    )
    def num(x):
        return f"{x:,}" if isinstance(x,int) else f"{x:,.2f}"
    results_table = table(("指標", *labels), [(label, *(num(d[key]) for d in data)) for label,key in metrics])
    stores = table(("店のID", *labels), [(a[0],a[1],b[1],c[1]) for a,b,c in zip(*(d["targets"] for d in data))])
    conclusions = (
        f'候補40区画のうち、配置を確認した{len(built)}区画で住宅を建設した。'
        f'終了時には同一ID・座標で{len(confirmed_houses)}棟の稼働を確認し、'
        f'{sum(n > 0 for n in confirmed_houses.values())}棟に計{sum(confirmed_houses.values())}人の入居を確認した。'
    )
    report = f"""# 名古屋2050　住宅が建った場合の街区と商業

同じ名古屋CS1セーブを使い、1,000台追加、全員日勤8時間、店舗受入06〜22時で各90日。客不足を記録した5店の近くの同じ40区画について、現状維持、住宅用に指定する条件、指定に加えて住宅を建設した条件を比べた。建物は低密度レベル1の2×2住宅。入居は既存ゲーム処理で進めた。[事前の実験条件](PROTOCOL.md)

{conclusions}

{results_table}

{stores}

対象街区は5店からの直線400mの和集合。来訪はCS1で確認した住民の到着イベント。新しい住宅に入居した個人を来訪先まで紐付けていない。各条件1回のため差の再現性は未確認。市の残高は住宅建設費、土地取得費とAndroid導入・追加充電費を含まない。電力・上下水道不足を無効にする補助は全条件で共通。

- [対照・住宅の用途指定の実行記録](../2026-11-30-retail-neighborhood-housing/REPORT.md)
- [住宅の配置確認と除外した区画](built-plot-preflight.json)
- [建設した住宅の記録](built-day8-built-homes.json)
- [建設条件のゲーム実測](built-day8.json)
"""
    (ROOT/"REPORT.md").write_text(report,encoding="utf-8")
    (ROOT/"RESULT.json").write_text(json.dumps(dict(zip(labels,data)),ensure_ascii=False,indent=2)+"\n",encoding="utf-8")
    print(report)

if __name__=="__main__":
    main()
