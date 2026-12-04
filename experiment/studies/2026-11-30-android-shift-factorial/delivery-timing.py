from collections import Counter
import csv
from datetime import datetime
import json
from pathlib import Path

from analyze import PRIOR, read, table, verify

ROOT = Path(__file__).resolve().parent
CASES = ("a-day8", "a-mixed8", "b-day8", "b-mixed8")
GROUPS = ("day", "night")
ARRIVALS = ("other", "night")
POINTS = ("opening", "day30", "day60", "closing")


def riders_at_open(case):
    with (ROOT / f"{case}.jsonl").open(encoding="utf-8") as stream:
        next(stream)
        life = json.loads(next(stream))["opening"]["life"]
    return {person["citizenId"]: person["shift"] for person in life["androids"]}


def build_clock(trial):
    samples = [(trial[key]["frame"], datetime.fromisoformat(trial[key]["frameTime"])) for key in POINTS]
    assert all(abs((tb - ta).total_seconds() / (fb - fa) - 147.65625) < .001
               for (fa, ta), (fb, tb) in zip(samples, samples[1:]))
    return samples


def frame_time(frame, samples):
    for (fa, ta), (fb, tb) in zip(samples, samples[1:]):
        if fa <= frame <= fb:
            return ta + (tb - ta) * ((frame - fa) / (fb - fa))
    raise ValueError(f"Departure frame {frame} was outside the observed trial")


def get_events(case, mixed_riders):
    riders = riders_at_open(case)
    assert riders.keys() == mixed_riders.keys()
    assert riders == (mixed_riders if "-mixed" in case else dict.fromkeys(riders, "day"))
    data = read(ROOT / f"{case}.json")
    movement = data["stockTransfers"]
    assert movement["completeTimeBreakdown"] and data["outsideShiftDispatches"] == 0
    samples = build_clock(data["trial"])
    events = []
    for item in movement["observations"]:
        assert not item["restoredAfterLoad"] and not item["onsitePriority"]
        uid = item["android"]
        departure = frame_time(item["departureFrame"], samples)
        arrival = datetime.fromisoformat(item["gameTime"])
        assert departure < arrival
        events.append({"case": case, "android_id": uid, "group_if_mixed": mixed_riders[uid],
                       "assigned_shift": riders[uid], "factory_id": item["from"], "store_id": item["to"],
                       "departure_frame": item["departureFrame"], "departure_frame_time_estimate": departure.isoformat(timespec="seconds"),
                       "arrival_game_time": arrival.isoformat(timespec="seconds"),
                       "arrival_period": "other" if 6 <= arrival.hour < 22 else "night",
                       "stock_added": item["stockAdded"], "arrival_evidence": item["arrivalEvidence"]})
    assert len(events) == movement["allHoursCompleted"]
    assert sum(e["stock_added"] for e in events) == movement["allHoursStockAdded"]
    night = [e for e in events if e["arrival_period"] == "night"]
    assert len(night) == movement["nightCompleted"]
    assert sum(e["stock_added"] for e in night) == movement["nightStockAdded"]
    return sorted(events, key=lambda e: (e["departure_frame"], e["android_id"]))


def totals(events, group, time):
    records = [e for e in events if e["group_if_mixed"] == group and e["arrival_period"] == time]
    return {"count": len(records), "stock": sum(e["stock_added"] for e in records)}


def compare(totals_by_case):
    return {
        block: {
            group: {
                period: {k: totals_by_case[f"{block}-mixed8"][group][period][k] - totals_by_case[f"{block}-day8"][group][period][k]
                         for k in ("count", "stock")}
                for period in ARRIVALS}
            for group in GROUPS}
        for block in ("a", "b")
    }


def route_changes(by_case):
    rows = []
    for block in ("a", "b"):
        counts = {}
        amounts = {}
        for condition in ("day", "mixed"):
            keys = ("group_if_mixed", "android_id", "factory_id", "store_id", "arrival_period")
            events = by_case[f"{block}-{condition}8"]
            counts[condition] = Counter(tuple(e[k] for k in keys) for e in events)
            amounts[condition] = Counter()
            for event in events:
                amounts[condition][tuple(event[k] for k in keys)] += event["stock_added"]
        for route in counts["day"].keys() | counts["mixed"].keys():
            before, after = counts["day"][route], counts["mixed"][route]
            stock_before, stock_after = amounts["day"][route], amounts["mixed"][route]
            if (before, stock_before) != (after, stock_after):
                rows.append({"block": block, **dict(zip(keys, route, strict=True)),
                             "all_day_deliveries": before, "mixed_deliveries": after,
                             "change_deliveries": after - before, "all_day_stock": stock_before,
                             "mixed_stock": stock_after, "change_stock": stock_after - stock_before})
    return sorted(rows, key=lambda e: (e["block"], e["arrival_period"], -e["change_stock"], e["android_id"],
                                       e["factory_id"], e["store_id"]))


def write_csv(path, records):
    with path.open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(records[0]))
        writer.writeheader()
        writer.writerows(records)


def render(by_case, statistics, deltas):
    names = {"day": "日勤のまま", "night": "昼夜併用時に夜勤"}
    detail = []
    for case in CASES:
        for group in GROUPS:
            rows = [e for e in by_case[case] if e["group_if_mixed"] == group]
            depart_hours = sorted({datetime.fromisoformat(e["departure_frame_time_estimate"]).hour for e in rows})
            arrivals = statistics[case][group]
            detail.append((case, names[group], "／".join(f"{h:02d}時台" for h in depart_hours),
                           f'{arrivals["other"]["count"]}便・{arrivals["other"]["stock"]:,}',
                           f'{arrivals["night"]["count"]}便・{arrivals["night"]["stock"]:,}'))
    diff = [(block.upper(), names[group],
             f'{deltas[block][group]["other"]["count"]:+d}便／{deltas[block][group]["other"]["stock"]:+,}',
             f'{deltas[block][group]["night"]["count"]:+d}便／{deltas[block][group]["night"]["stock"]:+,}')
            for block in ("a", "b") for group in GROUPS]
    pairs = []
    for tag, uid, store, frame in (("a-mixed8", 791930, 21938, 538374), ("b-mixed8", 65469, 36346, 533311)):
        example = [e for e in by_case[tag] if e["android_id"] == uid and e["store_id"] == store and e["departure_frame"] == frame]
        assert len(example) == 1
        event = example[0]
        baseline = f"{tag[0]}-day8"
        assert not any(e["android_id"] == uid and e["factory_id"] == event["factory_id"] and e["store_id"] == store
                       for e in by_case[baseline])
        departure = datetime.fromisoformat(event["departure_frame_time_estimate"])
        arrival = datetime.fromisoformat(event["arrival_game_time"])
        pairs.append((tag, uid, event["factory_id"], store, departure.strftime("%m/%d %H:%M"),
                      arrival.strftime("%m/%d %H:%M"), event["stock_added"]))
    return f"""# 8時間条件のAndroid便を出発・到着時刻と個体で照合

全員日勤と約半数夜勤の8時間試行を2組、計4回。納品記録169便の件数と在庫増を累積カウンタに照合した。昼夜併用時の配置を基準に、全員日勤側でも同じ個体群を追跡した。夜勤割当には既存42台中21台と追加1,000台中496台を含む。

## 全員日勤から昼夜併用へ変更した差

{table(("組", "同じ個体群", "06〜22時に着いた便／量", "22〜翌06時に着いた便／量"), diff)}

A組で夜間以外の納品量が増えた主な内訳は、夜勤へ移した組の+900。B組は日勤のままの組が+1,600で、夜勤へ移した組の−800を上回った。夜勤の便が日中に到着する経路は両組で確認した。増加を担った個体群はA組とB組で異なる。

## 出発と到着の内訳

{table(("試行", "同じ個体群", "出発フレームから換算した時刻帯", "06〜22時の到着", "22〜翌06時の到着"), detail)}

## 対応する全員日勤試行に同じ便の記録がなかった例

{table(("試行", "Android ID", "工場ID", "店舗ID", "出発換算", "到着記録", "納品量"), pairs)}

出発欄は保存済みの出発フレームを30日ごとのフレーム時刻から換算した値。経路開始時にコードが参照した時計を直接保存していないため、分単位は目安。時刻帯の境界付近にずれがありうる。出発時の勤務枠判定は、割り当て外に開始した便を記録するカウンタで照合し、全4試行で0件。出発した便は勤務終了をまたいで到着できる。到着の分類は実際に在庫へ入ったときの記録時刻。増えた便の担当群と到着時刻は追える。B組の日勤便が増えた理由は、今回の記録からは判定できない。

- [169便の時刻・個体ID・工場と店舗の記録](delivery-timing-by-trip.csv)
- [個体・経路・到着時間帯ごとの便数と納品量の差](delivery-route-differences.csv)
- [4条件の90日実測レポート](REPORT.md)
"""


def main():
    prior = read(PRIOR / "launch-higher.json")
    manifest = read(ROOT / "build-manifest.json")
    lock = read(ROOT / "protocol-lock.json")
    residents = read(ROOT.parent / "2026-11-29-android-dose-response" / "dose-1000-admission.json")["people"]
    homes = [(r["home"], r["unit"]) for r in residents]
    assert riders_at_open("a-mixed8") == riders_at_open("b-mixed8")
    for key in CASES:
        verify(key, prior, manifest, lock, homes)
    mixed_riders = riders_at_open("a-mixed8")
    by_case = {key: get_events(key, mixed_riders) for key in CASES}
    all_trips = [event for case in CASES for event in by_case[case]]
    assert len(all_trips) == 169
    stats = {case: {group: {period: totals(rows, group, period) for period in ARRIVALS} for group in GROUPS}
             for case, rows in by_case.items()}
    delta = compare(stats)
    report = render(by_case, stats, delta)
    routes = route_changes(by_case)
    for block in ("a", "b"):
        for group in GROUPS:
            for period in ARRIVALS:
                matching = [e for e in routes if e["block"] == block and e["group_if_mixed"] == group
                            and e["arrival_period"] == period]
                assert sum(e["change_stock"] for e in matching) == delta[block][group][period]["stock"]
                assert sum(e["change_deliveries"] for e in matching) == delta[block][group][period]["count"]
    write_csv(ROOT / "delivery-timing-by-trip.csv", all_trips)
    write_csv(ROOT / "delivery-route-differences.csv", routes)
    (ROOT / "delivery-timing-report.md").write_text(report, encoding="utf-8")
    print(json.dumps(delta, ensure_ascii=False))


if __name__ == "__main__":
    main()


