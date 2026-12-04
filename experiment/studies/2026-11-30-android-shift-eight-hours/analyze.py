import argparse
from datetime import datetime
from hashlib import sha256
from itertools import pairwise
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent
PRIOR = ROOT.parent / "2026-11-29-android-policy-economy"
CASE_ORDER = ("a-day", "a-mixed", "b-mixed", "b-day")
REPORT_ORDER = ("a-day", "a-mixed", "b-day", "b-mixed")
SHIFT_FLAG = "-nagoya-android-shift-night"
HISTORICAL = ROOT.parent / "2026-11-30-android-shift-economy"
POINTS = ((30, "day30"), (60, "day60"), (90, "closing"))
METRICS = {
    "stock": "24時間のAndroid便納品量",
    "nightStock": "夜間の納品量",
    "dayStock": "夜間以外の納品量",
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


def verify(case, prior, manifest, lock, expected_admissions):
    block, schedule = case.split("-")
    mixed = schedule == "mixed"
    receipt = read(ROOT / f"launch-{case}.json")
    data = read(ROOT / f"{case}.json")
    assert receipt["case"] == data["case"] == case and data["block"] == block and data["schedule"] == schedule
    assert receipt["protocolSha256"] == data["protocolSha256"] == lock["sha256"]
    assert all(prior[k] == receipt[k] for k in ("bridge", "sha256", "save"))
    assert receipt["android"] == manifest["android"] and manifest["priorAndroid"] == prior["android"]
    assert receipt["flags"] == [flag for flag in prior["flags"] if mixed or flag != SHIFT_FLAG] + [manifest["trialFlag"]]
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

    with (ROOT / f"{case}.jsonl").open(encoding="utf-8") as log:
        beginning, admission = (json.loads(next(log)) for _ in range(2))
        final_log = None
        for line in log:
            final_log = json.loads(line)
    assert beginning["launch"] == receipt and final_log["trial"] == native
    first = admission["opening"]["life"]
    assert not first["nightVacancyPolicy"]
    expected_windows = {"equalEightHourShifts": True, "dayShiftStartHour": 7, "dayDispatchEndHour": 15,
                        "nightShiftStartHour": 22, "nightShiftEndHour": 6}
    assert data["workWindows"] == expected_windows
    assert all(first[key] == value for key, value in expected_windows.items())
    assert not first["nativeDeliveries"]["onsitePriorityWards"]
    assert data["outsideShiftDispatches"] == final_log["closing"]["life"]["nativeDeliveries"]["startedOutsideAssignedShift"] == 0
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

    return {"pid": receipt["pid"], "utc": receipt["utc"], "newIds": sorted(ids), "schedule": schedule, "block": block,
            "existingNight": sum(s == "night" for i, s in city_shifts.items() if i not in ids),
            "newNight": data["birthShifts"].get("night", 0), "days": days,
            "completedDeliveries": movements["allHoursCompleted"], "nightDeliveries": movements["nightCompleted"],
            "stock": movements["allHoursStockAdded"], "nightStock": movements["nightStockAdded"],
            "dayStock": movements["allHoursStockAdded"] - movements["nightStockAdded"],
            "humanJobs": data["closing"]["humanJobs"], "humanResidents": data["closing"]["humans"],
            "newAndroidJobs": data["addedRegistered"], "newAndroidResidents": data["addedRemaining"],
            "newAndroidNightArrivals": data["addedNightArrivalResidents"],
            "openingHumanJobs": days[90]["openingHumanJobs"], "cash": days[90]["cash"]}


def compare(records):
    output = {}
    for metric in METRICS:
        day = [records[f"{block}-day"][metric] for block in ("a", "b")]
        mixed = [records[f"{block}-mixed"][metric] for block in ("a", "b")]
        changes = [y - x for x, y in zip(day, mixed, strict=True)]
        spread = max(abs(day[1] - day[0]), abs(mixed[1] - mixed[0]))
        same_direction = changes[0] * changes[1] > 0
        detected = same_direction and min(map(abs, changes)) > spread
        output[metric] = {"day": day, "mixed": mixed, "differences": changes, "sameScheduleSpread": spread,
                          "direction": ("増加" if changes[0] > 0 else "減少") if detected else "識別できず"}
    return output


def delta_table(comparisons):
    return table(("指標", "A組の差", "B組の差", "同じ勤務帯での最大のぶれ", "判定"),
                 [(METRICS[metric], *(format_value(metric, n, True) for n in data["differences"]),
                   format_value(metric, data["sameScheduleSpread"]), data["direction"])
                  for metric, data in comparisons.items()])


def report(records, comparisons):
    detail = table(("組・勤務帯", "合計納品量（件数）", "夜間納品量（件数）", "人の職場登録",
                    "開始時住民の職場登録", "市の残高増"),
                   [(key, f'{d["stock"]:,}（{d["completedDeliveries"]}件）',
                     f'{d["nightStock"]:,}（{d["nightDeliveries"]}件）', d["humanJobs"],
                     d["openingHumanJobs"], format_value("cash", d["cash"]))
                    for key in REPORT_ORDER for d in (records[key],)])
    people = table(("組・勤務帯", "30日", "60日", "90日", "登録消失を観測", "再就職を観測"),
                   [(key, *(d["days"][i]["openingHumanJobs"] for i in (30, 60, 90)),
                     d["days"][90]["humanLostRegistration"], d["days"][90]["humanReemployment"])
                    for key in REPORT_ORDER for d in (records[key],)])
    history = read(HISTORICAL / "RESULT.json")["comparisons"]["stock"]
    earlier = "、".join(format_value("stock", n, True) for n in history["differences"])
    current = "、".join(format_value("stock", n, True) for n in comparisons["stock"]["differences"])
    direction = comparisons["stock"]["direction"]
    body = f"""# 名古屋CS1で日勤と夜勤を各8時間にそろえる

同じ名古屋のセーブと実験用MOD、受け入れ先、大学卒相当、通常採用を固定した。全員日勤と昼夜併用をゲーム内90日ずつ各2回運転。新規1,000台の夜勤は昼夜併用で496台。もともといた42台のうち{records["a-mixed"]["existingNight"]}台にも夜勤が割り当てられた。日勤は7〜15時、夜勤は22〜翌6時。通勤と配送の開始に同じ勤務窓を使った。全4試行で割り当て外の新規配送は0。出発済みの便は勤務窓の外にも到着しうる。

## 勤務時間をそろえた結果

24時間の総納品量の差は、日勤10時間・夜勤8時間だった前回は{earlier}、両方8時間の今回は{current}。今回の判定は「{direction}」。現行の8時間同士での比較が主結果で、前回は別の運転で得た参考値。前回と今回の間では日勤の帰宅や通勤の扱いもそろえ直している。勤務枠は実働時間の測定値と異なる。

## 昼夜併用から日勤のみを引いた差

{delta_table(comparisons)}

2組で方向が一致し、どちらの差も同じ勤務帯を再実行したときの最大のぶれを超えた場合だけ、方向を記した。2回ずつの記述的な比較。

## 90日目の実測値

{detail}

納品量は、Android便が店舗に届けて在庫に加えたゲーム内数量。夜の定義は22時〜翌6時。街全体の全輸送や生産は計測していない。市の残高増はゲーム内通貨で、Androidの購入費・追加充電費を含まない。

## 開始時の住民の職場登録の推移

{people}

職場登録を失った件数は解雇の件数とは異なり、引退なども含みうる。登録変化は約1ゲーム日ごとに観測した。

- [事前の試験条件と判定基準](PROTOCOL.md)
- [実行ごとの数値と判定](RESULT.json)
- [コンパイル済みMODの勤務窓チェック](shift-window-verification.txt)
- [A組の日勤のみ](a-day.json) ／ [A組の昼夜併用](a-mixed.json) ／ [B組の日勤のみ](b-day.json) ／ [B組の昼夜併用](b-mixed.json)
"""
    (ROOT / "REPORT.md").write_text(body, encoding="utf-8")
    (ROOT / "RESULT.json").write_text(json.dumps({"runs": records, "comparisons": comparisons, "historicalUnequalHoursStock": history}, ensure_ascii=False, indent=2) + "\n",
                                     encoding="utf-8")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--partial", action="store_true")
    args = parser.parse_args()
    prior = read(PRIOR / "launch-higher.json")
    manifest = read(ROOT / "build-manifest.json")
    lock = read(ROOT / "protocol-lock.json")
    assert sha256((ROOT / "PROTOCOL.md").read_bytes()).hexdigest() == lock["sha256"]
    planned = read(ROOT.parent / "2026-11-29-android-dose-response" / "dose-1000-admission.json")["people"]
    expected = [(a["home"], a["unit"]) for a in planned]
    records = {key: verify(key, prior, manifest, lock, expected) for key in CASE_ORDER if (ROOT / f"{key}.json").is_file()}
    assert len({item["pid"] for item in records.values()}) == len(records)
    assert len({tuple(item["newIds"]) for item in records.values()}) <= 1
    for a, b in pairwise(records.values()):
        assert datetime.fromisoformat(a["utc"]) < datetime.fromisoformat(b["utc"])
    if args.partial:
        print(json.dumps({k: {m: v[m] for m in METRICS} for k, v in records.items()}, ensure_ascii=False, indent=2))
        return
    assert tuple(records) == CASE_ORDER
    comparisons = compare(records)
    report(records, comparisons)
    print(delta_table(comparisons))


if __name__ == "__main__":
    main()

