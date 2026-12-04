from collections import Counter
import csv
from datetime import datetime
from hashlib import sha256
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent
PRIOR = ROOT.parent / "2026-11-29-android-policy-economy"
CASES = ("a-day8", "a-mixed8", "b-mixed8", "b-day8")
REFERENCE = ROOT.parent / "2026-11-30-android-shift-factorial"
SHIFT_FLAG = "-nagoya-android-shift-night"

POINTS = ((30, "day30"), (60, "day60"), (90, "closing"))
METRICS = {
    "stock": "Android便の納品量",
    "humanJobs": "街全体の人の職場登録",
    "openingHumanJobs": "開始時住民の職場登録",
    "cash": "市の残高増",
}


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def format_value(metric, number, signed=False):
    if metric == "cash":
        return f"{number / 100:+,.2f}" if signed else f"{number / 100:,.2f}"
    return f"{number:+,}" if signed else f"{number:,}"


def table(headers, rows):
    lines = ["| " + " | ".join(headers) + " |", "| " + " | ".join("---" for _ in headers) + " |"]
    lines.extend("| " + " | ".join(str(v) for v in row) + " |" for row in rows)
    return "\n".join(lines)


def verify(folder, case, prior, manifest, lock, expected_admissions):
    block, cell = case.split("-")
    hours = 10 if cell.endswith("10") else 8
    schedule = "mixed" if cell.startswith("mixed") else "day"
    mixed = schedule == "mixed"
    receipt = read(folder / f"launch-{case}.json")
    data = read(folder / f"{case}.json")
    assert receipt["case"] == data["case"] == case and data["block"] == block and data["schedule"] == schedule and data["hours"] == hours
    assert receipt["protocolSha256"] == data["protocolSha256"] == lock["sha256"]
    assert all(prior[k] == receipt[k] for k in ("bridge", "sha256", "save"))
    assert receipt["android"] == manifest["android"] and manifest["priorAndroid"] == prior["android"]
    expected_flags = [flag for flag in prior["flags"] if mixed or flag != SHIFT_FLAG]
    expected_flags.append(manifest["flagsByHours"][str(hours)])
    if "receivingFlag" in manifest:
        expected_flags.append(manifest["receivingFlag"])
    assert receipt["flags"] == expected_flags
    assert datetime.fromisoformat(lock["utc"]) < datetime.fromisoformat(receipt["utc"])
    assert data["sourceSha256"] == receipt["sha256"]

    native = data["trial"]
    assert native["map"] == prior["save"] and native["completed"] and native["paused"] and native["funded"]
    assert not native["fullDemand"] and native["durationFrames"] == 52665
    assert native["opening"]["frame"] == native["startFrame"] == 531303
    assert native["closing"]["frame"] == native["endFrame"] == 583968
    assert 0 <= native["frame"] - native["endFrame"] <= 8
    assert native["opening"]["cashRaw"] == 150000000
    assert native["opening"]["people"]["openingHumans"] == 32826
    assert data["before"]["humans"] == data["opening"]["humans"] == 32826
    assert data["before"]["androids"] == 42 and data["opening"]["androids"] == 1042
    assert data["birthEducation"] == {"ThreeSchools": 1000}
    assert data["birthShifts"] == ({"day": 504, "night": 496} if mixed else {"day": 1000})

    with (folder / f"{case}.jsonl").open(encoding="utf-8") as log:
        beginning, admission = (json.loads(next(log)) for _ in range(2))
        final_log = None
        for line in log:
            final_log = json.loads(line)
    assert beginning["launch"] == receipt and final_log["trial"] == native
    first = admission["opening"]["life"]
    assert not first["nightVacancyPolicy"]
    expected_windows = {"equalEightHourShifts": hours == 8, "equalTenHourShifts": hours == 10,
                        "alignedWorkHours": True, "dayShiftStartHour": 7, "dayDispatchEndHour": 7 + hours,
                        "nightShiftStartHour": 22, "nightShiftEndHour": (22 + hours) % 24}
    assert data["workWindows"] == expected_windows
    assert all(first[key] == value for key, value in expected_windows.items())
    assert not first["nativeDeliveries"]["onsitePriorityWards"]
    assert data["outsideShiftDispatches"] == final_log["closing"]["life"]["nativeDeliveries"]["startedOutsideAssignedShift"] == 0
    assert final_log["closing"]["life"]["nativeHumanResidents"] == data["closing"]["humans"]
    if data.get("buildingCensus"):
        census = data["buildingCensus"]
        assert census["opening"] == final_log["buildingCensusOpening"]
        assert census["closing"] == final_log["buildingCensusClosing"]
        for when, frame in (("opening", native["startFrame"]), ("closing", native["frame"])):
            snapshot = census[when]
            assert snapshot["frame"] == frame
            if "error" not in snapshot:
                assert snapshot["map"] == native["map"]
                assert snapshot["total"] == sum(group["all"] for group in snapshot["services"].values())
    assert first["educationPolicy"] == "high" and first["shiftPolicy"] == ("night" if mixed else "normal")
    assert [(a["home"], a["unit"]) for a in admission["admissions"]] == expected_admissions
    assert sorted(a["citizen"] for a in admission["admissions"]) == data["addedAndroidIds"]
    ids = set(data["addedAndroidIds"])
    assert len(ids) == 1000
    city_shifts = {}
    for row in first["androids"]:
        i = row["citizenId"]
        expected = "night" if mixed and (i * 2654435761) & 0x80000000 else "day"
        assert row["shift"] == expected
        city_shifts[i] = expected

    movements = data["stockTransfers"]
    assert movements["completeTimeBreakdown"], case
    unique_events = {(d["android"], d["from"], d["to"], d["departureFrame"], d["gameTime"])
                     for d in movements["observations"]}
    dawn = [d for d in movements["observations"] if datetime.fromisoformat(d["gameTime"]).hour not in range(6, 22)]
    assert len(unique_events) == len(movements["observations"]) == movements["allHoursCompleted"]
    assert sum(d["stockAdded"] for d in movements["observations"]) == movements["allHoursStockAdded"]
    assert len(dawn) == movements["nightCompleted"]
    assert sum(d["stockAdded"] for d in dawn) == movements["nightStockAdded"]

    days = {}
    opening_time = datetime.fromisoformat(native["opening"]["frameTime"])
    for day, key in POINTS:
        snapshot = native[key]
        assert snapshot["frame"] - native["startFrame"] == 17555 * (day // 30)
        elapsed = (datetime.fromisoformat(snapshot["frameTime"]) - opening_time).total_seconds() / 86400
        assert abs(elapsed - day) < 0.01
        people = snapshot["people"]
        days[day] = {"frame": snapshot["frame"], "time": snapshot["frameTime"],
                     "cash": snapshot["cashRaw"] - native["opening"]["cashRaw"],
                     "openingHumanJobs": people["employedAmongOpeningHumans"],
                     "humanLostRegistration": people["peopleObservedLosingJob"],
                     "humanReemployment": people["peopleReemployedAfterObservedLoss"],
                     "humanFirstHired": people["peopleFirstHiredFromOpeningWithoutWork"],
                     "humanDeparted": people["leftResidentCohortWithoutObservedDeath"]}

    return {"pid": receipt["pid"], "utc": receipt["utc"], "newIds": sorted(ids), "cityShifts": city_shifts,
            "openingDeliveries": first["nativeDeliveries"],
            "openingHumans": first["nativeHumanResidents"],
            "openingAndroids": first["androidHomeMembers"],
            "closingAndroids": final_log["closing"]["life"]["androidHomeMembers"],
            "openingSites": native["opening"]["cityWork"],
            "closingSites": native["closing"]["cityWork"],
            "buildingCensus": data.get("buildingCensus"),
            "closingDeliveries": final_log["closing"]["life"]["nativeDeliveries"],
            "schedule": schedule, "hours": hours, "block": block,
            "existingNight": sum(s == "night" for i, s in city_shifts.items() if i not in ids),
            "newNight": data["birthShifts"].get("night", 0), "days": days,
            "completedDeliveries": movements["allHoursCompleted"], "nightDeliveries": movements["nightCompleted"],
            "stock": movements["allHoursStockAdded"], "nightStock": movements["nightStockAdded"],
            "dayStock": movements["allHoursStockAdded"] - movements["nightStockAdded"],
            "humanJobs": data["closing"]["humanJobs"], "humanResidents": data["closing"]["humans"],
            "newAndroidJobs": data["addedRegistered"], "newAndroidResidents": data["addedRemaining"],
            "newAndroidNightArrivals": data["addedNightArrivalResidents"],
            "openingHumanJobs": days[90]["openingHumanJobs"], "cash": days[90]["cash"]}


def audit_events(case, record, placement):
    data = read(ROOT / f"{case}.json")
    first, last = (record[field] for field in ("openingDeliveries", "closingDeliveries"))
    for checkpoint in (first, last):
        assert checkpoint["nativeMapMode"] and checkpoint["retailReceivingHoursEnabled"]
        assert (checkpoint["receivingStartHour"], checkpoint["receivingEndHour"]) == (6, 22)
    assert last["delivered"] - first["delivered"] == record["completedDeliveries"]
    assert last["stockAdded"] - first["stockAdded"] == record["stock"]
    assert last["closedArrivals"] - first["closedArrivals"] == len(data["closedArrivals"])
    assert last["closedPotentialStock"] - first["closedPotentialStock"] == data["closedPotentialStock"]
    assert data["closedPotentialStock"] == sum(e["potentialStock"] for e in data["closedArrivals"])
    assert record["nightDeliveries"] == record["nightStock"] == 0

    observed = []
    bins = (
        ("accepted", data["stockTransfers"]["observations"], "stockAdded"),
        ("closed", data["closedArrivals"], "potentialStock"),
    )
    for outcome, events, field in bins:
        for event in events:
            citizen = event["android"]
            departure = datetime.fromisoformat(event["dispatchGameTime"])
            arrival = datetime.fromisoformat(event["gameTime"])
            night_shift = record["cityShifts"][citizen] == "night"
            assert arrival >= departure
            if night_shift:
                assert departure.hour >= 22 or departure.hour < 6
            else:
                assert 7 <= departure.hour < 15
            assert (arrival.hour in range(6, 22)) == (outcome == "accepted")
            assert 0 < event[field] <= 100
            assert event["arrivalEvidence"] in ("native arrival callback", "native visit state")
            observed.append({
                "case": case, "android": citizen, "groupIfMixed": placement[citizen],
                "assignedShift": record["cityShifts"][citizen], "factory": event["from"], "store": event["to"],
                "departureFrame": event["departureFrame"], "dispatchGameTime": event["dispatchGameTime"],
                "arrivalGameTime": event["gameTime"], "outcome": outcome,
                "stockAdded": event[field] if outcome == "accepted" else 0,
                "potentialStock": event[field] if outcome == "closed" else 0,
                "elapsedCS1Hours": round((arrival - departure).total_seconds() / 3600, 2),
            })
    keys = {(e["android"], e["factory"], e["store"], e["departureFrame"], e["arrivalGameTime"]) for e in observed}
    assert len(keys) == len(observed)
    return observed


def paired(records, metric):
    differences = [records[f"{block}-mixed8"][metric] - records[f"{block}-day8"][metric] for block in ("a", "b")]
    variation = max(abs(records[f"a-{cell}"][metric] - records[f"b-{cell}"][metric]) for cell in ("day8", "mixed8"))
    expected = differences[0] * differences[1] > 0 and min(map(abs, differences)) > variation
    direction = ("増加" if differences[0] > 0 else "減少") if expected else "方向を判定できず"
    return differences, variation, direction


def growth_section(records, labels, order):
    growth_rows = []
    sectors = ("industrial", "commercial", "office")
    for case in order:
        r = records[case]
        human_change = r["humanResidents"] - r["openingHumans"]
        android_change = r["closingAndroids"] - r["openingAndroids"]
        site_changes = [r["closingSites"][s]["sites"] - r["openingSites"][s]["sites"] for s in sectors]
        growth_rows.append((labels[case], f'{r["humanResidents"]:,}（{human_change:+,}）',
                            f'{r["closingAndroids"]:,}（{android_change:+,}）',
                            *(f"{n:+,}" for n in site_changes)))
    headers = ("試行", "人の居住者（開始からの差）", "Android居住者（差）", "稼働中の工場等", "稼働中の商業施設", "稼働中のオフィス")
    content = table(headers, growth_rows)
    census_rows = []
    problem_rows = []
    name_by_service = {"Residential": "住宅", "Commercial": "商業施設", "Industrial": "工場等", "Office": "オフィス"}
    for case in order:
        census = records[case]["buildingCensus"]
        if not census or any("error" in snap for snap in census.values()):
            continue
        opening, closing = (census[k]["services"] for k in ("opening", "closing"))
        assert opening.keys() == closing.keys() == name_by_service.keys()
        for service, label in name_by_service.items():
            columns = (f'{opening[service][k]:,} → {closing[service][k]:,}' for k in ("all", "completedActive", "abandoned"))
            census_rows.append((labels[case], label, *columns))
        def commercial_warning(snapshot, *flags):
            return sum(n for names, n in snapshot["Commercial"]["problems"].items()
                       if set(flags).intersection(names.split(", ")))
        for name, flags in (("客不足", ("NoCustomers",)), ("商品不足", ("NoGoods",)),
                            ("人員・教育不足", ("NoWorkers", "NoEducatedWorkers"))):
            problem_rows.append((labels[case], name, commercial_warning(opening, *flags), commercial_warning(closing, *flags)))
    census_detail = (
        table(("試行", "区分", "建物総数", "完成・稼働中", "放棄"), census_rows)
        if census_rows else "住宅を含む全棟の開始・終了時の集計は未確認。"
    )
    return f"""
## 人口と建物

{content}

人口は住宅登録のある住民。建物の差はCS1本体で完成・稼働中の工業、商業、オフィスの事業所を集計した。プレイヤーによる追加建設や需要の強制は試行中に行っていない。電力と上下水道の不足を無効にする開始時の補助設定は両条件で有効。

B組では住宅を含め、建物IDを重複なく全件取得した。開始時と終了時にシミュレーションを停止した状態で集計した。

{census_detail}

{table(("試行", "商業施設の警告", "開始時", "終了時"), problem_rows) if problem_rows else ""}

警告は各時点の件数。空きテナントや、90日間に営業を取りやめた理由の追跡は含まない。
"""


def build_report(records, previous, events):
    labels = {"a-day8": "A 全員日勤", "a-mixed8": "A 昼夜併用", "b-day8": "B 全員日勤", "b-mixed8": "B 昼夜併用"}
    order = ("a-day8", "a-mixed8", "b-day8", "b-mixed8")
    arrivals = Counter((e["case"], e["groupIfMixed"], e["outcome"]) for e in events)
    stock = Counter()
    for event in events:
        stock[event["case"], event["groupIfMixed"]] += event["stockAdded"]
    result_rows = []
    group_rows = []
    for case in order:
        r = records[case]
        result_rows.append((labels[case], f'{r["stock"]:,}（{r["completedDeliveries"]}便）',
                            r["closingDeliveries"]["closedArrivals"], f'{r["closingDeliveries"]["closedPotentialStock"]:,}',
                            f'{r["humanJobs"]:,}', f'{r["openingHumanJobs"]:,}', format_value("cash", r["cash"])))
        group_rows.append((labels[case], *[f'{arrivals[case,g,"accepted"]}便・{stock[case,g]:,} ／ 見送り{arrivals[case,g,"closed"]}便'
                                         for g in ("day", "night")]))
    differences = []
    for metric, label in METRICS.items():
        vals, variation, direction = paired(records, metric)
        differences.append((label, *(format_value(metric, v, signed=True) for v in vals), format_value(metric, variation), direction))
    prior_values = [(labels[case], f'{previous[case]["stock"]:,}', f'{previous[case]["dayStock"]:,}', f'{records[case]["stock"]:,}') for case in order]
    elapsed_long = sum(e["elapsedCS1Hours"] >= 24 for e in events)
    return f'''# 名古屋2050　店舗の受入時間とAndroidの夜勤

同じ名古屋のCS1セーブに大学卒相当のAndroidを1,000台加え、全員日勤と約半数夜勤を8時間・90日で2回ずつ実行した。商業施設の受入時間を06〜22時に設定した。時間外に到着した便はその場の受け渡しを見送り、在庫は工場に残る。現実の中日ビルの荷さばき時間をもとにした実験上の仮定。 [実験条件](PROTOCOL.md)

## 90日の比較

{table(("試行", "納品量と便数", "受入時間外", "時間外便の移せた可能性がある量", "人の職場登録", "開始時住民の職場登録", "市の残高増"), result_rows)}

全4回とも22〜翌6時に在庫を移した便は0。受入時間外は、時間の制限以外の在庫と空き容量の条件を満たした到着。同じ便を待機・再予約させる仕組みは入っていない。

## 昼夜併用に変更した差

{table(("指標", "A組の差", "B組の差", "同一条件の再実行幅の最大", "今回の判定"), differences)}

同じ方向の差が2回出て、その両方が同一条件の再実行幅の最大を超えた場合に方向を判定した。各条件2回の記述的比較。残高はゲーム内通貨で、導入費・追加充電費は計上していない。

## 同じAndroidをシフト別に追った結果

{table(("試行", "日勤のままの組", "昼夜併用で夜勤になる組"), group_rows)}

全員日勤の行も、昼夜併用と同じ個体群を使って集計した。出発判定と受け渡し判定の両方のゲーム内時刻を記録した。確認できた{len(events)}件中{elapsed_long}件で、両時刻の差がCS1内時計で24時間以上あった。実際の輸送所要時間の推定には使えない。

{growth_section(records, labels, order)}
## 受入時間がなかった前回との比較

{table(("試行", "前回の全時刻の納品量", "前回の06〜22時納品量", "今回の06〜22時納品量"), prior_values)}

前回分は別の実行系列。今回の受入条件内での勤務帯の比較と、実行時期の異なる受入条件間の比較では証拠の強さが異なる。

- [各便の出発・到着・納品結果](delivery-events.csv)
- [集計と試行の証拠](RESULT.json)
'''


def main():
    prior = read(PRIOR / "launch-higher.json")
    expected = read(ROOT.parent / "2026-11-29-android-dose-response" / "dose-1000-admission.json")["people"]
    homes = [(r["home"], r["unit"]) for r in expected]
    verified = []
    for folder in (ROOT, REFERENCE):
        manifest = read(folder / "build-manifest.json")
        lock = read(folder / "protocol-lock.json")
        assert sha256((folder / "PROTOCOL.md").read_bytes()).hexdigest() == lock["sha256"].lower()
        run = {case: verify(folder, case, prior, manifest, lock, homes) for case in CASES}
        assert len({r["pid"] for r in run.values()}) == 4
        assert all(r["newIds"] == run["a-day8"]["newIds"] for r in run.values())
        verified.append(run)

    records, previous = verified
    placement = records["a-mixed8"]["cityShifts"]
    assert records["b-mixed8"]["cityShifts"] == placement == previous["a-mixed8"]["cityShifts"] == previous["b-mixed8"]["cityShifts"]
    assert records["a-day8"]["newIds"] == previous["a-day8"]["newIds"]
    assert all(r["cityShifts"].keys() == placement.keys() for r in records.values())
    assert [r["utc"] for r in records.values()] == sorted(r["utc"] for r in records.values())
    events = [e for case in CASES for e in audit_events(case, records[case], placement)]
    assert sum(e["outcome"] == "closed" for e in events) > 0
    with (ROOT / "delivery-events.csv").open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(events[0]))
        writer.writeheader()
        writer.writerows(events)
    (ROOT / "REPORT.md").write_text(build_report(records, previous, events), encoding="utf-8")
    excluded = {"cityShifts", "openingDeliveries", "closingDeliveries", "newIds"}
    summary = {case: {k:v for k,v in record.items() if k not in excluded} | {
        "closedArrivals": record["closingDeliveries"]["closedArrivals"],
        "closedPotentialStock": record["closingDeliveries"]["closedPotentialStock"],
    } for case,record in records.items()}
    output = {"sourceSHA256": prior["sha256"], "protocolSHA256": read(ROOT / "protocol-lock.json")["sha256"],
              "cases": summary, "comparisons": {metric: paired(records, metric) for metric in METRICS}}
    (ROOT / "RESULT.json").write_text(json.dumps(output, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(json.dumps(output["comparisons"], ensure_ascii=False))


if __name__ == "__main__":
    main()
