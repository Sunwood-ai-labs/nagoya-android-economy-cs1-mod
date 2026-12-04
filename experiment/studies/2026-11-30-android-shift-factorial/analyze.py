import argparse
from datetime import datetime
from hashlib import sha256
from itertools import pairwise
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent
PRIOR = ROOT.parent / "2026-11-29-android-policy-economy"
CASE_ORDER = ("a-day8", "a-mixed8", "a-day10", "a-mixed10", "b-mixed10", "b-day10", "b-mixed8", "b-day8")
CELLS = ("day8", "mixed8", "day10", "mixed10")
REPORT_ORDER = tuple(f"{block}-{cell}" for block in ("a", "b") for cell in CELLS)
SHIFT_FLAG = "-nagoya-android-shift-night"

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
    block, cell = case.split("-")
    hours = 10 if cell.endswith("10") else 8
    schedule = "mixed" if cell.startswith("mixed") else "day"
    mixed = schedule == "mixed"
    receipt = read(ROOT / f"launch-{case}.json")
    data = read(ROOT / f"{case}.json")
    assert receipt["case"] == data["case"] == case and data["block"] == block and data["schedule"] == schedule and data["hours"] == hours
    assert receipt["protocolSha256"] == data["protocolSha256"] == lock["sha256"]
    assert all(prior[k] == receipt[k] for k in ("bridge", "sha256", "save"))
    assert receipt["android"] == manifest["android"] and manifest["priorAndroid"] == prior["android"]
    assert receipt["flags"] == [flag for flag in prior["flags"] if mixed or flag != SHIFT_FLAG] + [manifest["flagsByHours"][str(hours)]]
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
    expected_windows = {"equalEightHourShifts": hours == 8, "equalTenHourShifts": hours == 10,
                        "alignedWorkHours": True, "dayShiftStartHour": 7, "dayDispatchEndHour": 7 + hours,
                        "nightShiftStartHour": 22, "nightShiftEndHour": (22 + hours) % 24}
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

    return {"pid": receipt["pid"], "utc": receipt["utc"], "newIds": sorted(ids), "schedule": schedule, "hours": hours, "block": block,
            "existingNight": sum(s == "night" for i, s in city_shifts.items() if i not in ids),
            "newNight": data["birthShifts"].get("night", 0), "days": days,
            "completedDeliveries": movements["allHoursCompleted"], "nightDeliveries": movements["nightCompleted"],
            "stock": movements["allHoursStockAdded"], "nightStock": movements["nightStockAdded"],
            "dayStock": movements["allHoursStockAdded"] - movements["nightStockAdded"],
            "humanJobs": data["closing"]["humanJobs"], "humanResidents": data["closing"]["humans"],
            "newAndroidJobs": data["addedRegistered"], "newAndroidResidents": data["addedRemaining"],
            "newAndroidNightArrivals": data["addedNightArrivalResidents"],
            "openingHumanJobs": days[90]["openingHumanJobs"], "cash": days[90]["cash"]}


CONTRASTS = {
    "shiftAt8h": ("夜勤への移行（8時間）", {"day8": -1, "mixed8": 1}),
    "shiftAt10h": ("夜勤への移行（10時間）", {"day10": -1, "mixed10": 1}),
    "durationAllDay": ("8→10時間（全員日勤）", {"day8": -1, "day10": 1}),
    "durationMixed": ("8→10時間（昼夜併用）", {"mixed8": -1, "mixed10": 1}),
    "shiftAverage": ("夜勤への移行（両勤務時間の平均）", {"day8": -.5, "mixed8": .5, "day10": -.5, "mixed10": .5}),
    "durationAverage": ("8→10時間（両勤務帯の平均）", {"day8": -.5, "mixed8": -.5, "day10": .5, "mixed10": .5}),
    "interaction": ("勤務時間による昼夜差の変化", {"day8": 1, "mixed8": -1, "day10": -1, "mixed10": 1}),
}
LABELS = {"day8": "全員日勤・8時間", "mixed8": "約半数夜勤・8時間",
          "day10": "全員日勤・10時間", "mixed10": "約半数夜勤・10時間"}


def compare(records):
    output = {}
    for contrast, (_, weights) in CONTRASTS.items():
        metrics = {}
        for metric in METRICS:
            values = {cell: [records[f"{b}-{cell}"][metric] for b in ("a", "b")] for cell in weights}
            diffs = [sum(weight * values[cell][i] for cell, weight in weights.items()) for i in range(2)]
            within = {cell: abs(b - a) for cell, (a, b) in values.items()}
            variation = (max(within.values()) if len(weights) == 2
                         else sum(abs(weight) * within[cell] for cell, weight in weights.items()))
            detected = diffs[0] * diffs[1] > 0 and min(map(abs, diffs)) > variation
            metrics[metric] = {"differences": diffs, "repeatVariation": variation,
                               "direction": ("増加" if diffs[0] > 0 else "減少") if detected else "識別できず"}
        output[contrast] = metrics
    return output


def delta_table(metric, comparisons):
    return table(("比較", "A組の差", "B組の差", "再実行幅からの判定基準", "判定"),
                 [(CONTRASTS[key][0], *(format_value(metric, n, True) for n in data[metric]["differences"]),
                   format_value(metric, data[metric]["repeatVariation"]), data[metric]["direction"])
                  for key, data in comparisons.items()])


def report(records, comparisons):
    detail = table(("条件", "組", "合計納品量（件数）", "夜間納品量（件数）", "人の職場登録",
                    "開始時住民の職場登録", "市の残高増"),
                   [(LABELS[cell], block.upper(), f'{d["stock"]:,}（{d["completedDeliveries"]}件）',
                     f'{d["nightStock"]:,}（{d["nightDeliveries"]}件）', f'{d["humanJobs"]:,}',
                     f'{d["openingHumanJobs"]:,}', format_value("cash", d["cash"]))
                    for key in REPORT_ORDER for block, cell in (key.split("-"),) for d in (records[key],)])
    outcomes = "\n\n".join(f'## {label}\n\n{delta_table(metric, comparisons)}' for metric, label in METRICS.items())
    people = table(("条件", "組", "30日", "60日", "90日", "登録消失を観測", "再登録を観測"),
                   [(LABELS[cell], block.upper(), *(d["days"][i]["openingHumanJobs"] for i in (30, 60, 90)),
                     d["days"][90]["humanLostRegistration"], d["days"][90]["humanReemployment"])
                    for key in REPORT_ORDER for block, cell in (key.split("-"),) for d in (records[key],)])
    body = f"""# 名古屋CS1でAndroidの勤務帯と勤務時間の影響を分ける

同じ名古屋セーブと実験用MODで、同じ1,000台・住宅・通常採用・大学卒相当を固定した。全員日勤と約半数夜勤を8時間・10時間それぞれで比較した。4条件各2回、いずれもゲーム内90日。合計8試行。夜勤は新規496台と既存42台のうち21台。日勤は7時、夜勤は22時から始まり、8時間後または10時間後に終わる。10時間の昼夜併用では7〜8時が重なる。

通勤開始・新規配送開始・職場からの帰宅には、全4条件で同じ勤務枠の内外のルールを使用。8試行で枠外の新規配送は0。出発済みの通勤や配送は経路を継続する。勤務枠は実働時間の測定値と異なる。夜の納品はどの条件も22〜翌6時の到着分。

## 90日目の実測値

{detail}

納品量はAndroid便が店舗在庫へ加えた数量。全業種の生産や街の全輸送は計測外。市の残高増はゲーム内通貨で、Androidの購入費・追加充電費を含まない。

両組で差の方向が一致し、どちらの差も事前のぶれの目安より大きかったときに方向を判定した。2条件なら各条件の再実行幅のうち最大、4条件なら幅に比較の係数の絶対値を掛けた合計を目安とした。各2回の記述的比較である。

{outcomes}

## 開始時住民の職場登録の推移

{people}

職場登録の消失は約1ゲーム日ごとの観測で、引退や就学などでも起こりうる。

- [運転前の試験条件と判定基準](PROTOCOL.md)
- [実測値と比較結果](RESULT.json)
- [コンパイル済みMODの勤務時間の確認](shift-window-verification.txt)
"""
    (ROOT / "REPORT.md").write_text(body, encoding="utf-8")
    (ROOT / "RESULT.json").write_text(json.dumps({"runs": records, "comparisons": comparisons},
                                                ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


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
    for metric in METRICS:
        print(METRICS[metric] + "\n" + delta_table(metric, comparisons))


if __name__ == "__main__":
    main()


