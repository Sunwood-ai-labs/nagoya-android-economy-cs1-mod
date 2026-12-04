from pathlib import Path
import json
import sys

from analyze import CASES, summarize

ROOT = Path(__file__).resolve().parent


def table(headers, rows):
    lines = ["| " + " | ".join(headers) + " |", "| " + " | ".join("---" for _ in headers) + " |"]
    return "\n".join(lines + ["| " + " | ".join(str(cell) for cell in row) + " |" for row in rows])


def format_number(value):
    return f"{value:,.2f}" if isinstance(value, float) else f"{value:,}"


def signed(value):
    return f"{value:+,}"


def detail(data):
    finish = data["days"][90]
    people = finish["people"]
    return [data["humanJobs"], people["employedAmongOpeningHumans"], people["peopleObservedLosingJob"],
            people["peopleReemployedAfterObservedLoss"], people["leftResidentCohortWithoutObservedDeath"],
            data["androidNewJobs"], data["androidWorkplaceSectors"].get("Office", 0),
            finish["sectors"]["office"]["vacancies"], finish["cashGain"],
            data["androidNightWorkers"], data["transfers"]["nightCompleted"], data["transfers"]["nightStockAdded"]]


def main():
    cases = {key: summarize(key) for key in CASES}
    raw = {key: json.loads((ROOT / f"{key}.json").read_text(encoding="utf-8-sig")) for key in CASES}
    launch = {key: json.loads((ROOT / f"launch-{key}.json").read_text(encoding="utf-8-sig")) for key in CASES}
    assert len({(data["sha256"], data["android"], data["bridge"], data["protocolSha256"]) for data in launch.values()}) == 1
    assert raw["legacy"]["birthShiftIds"] == raw["higher"]["birthShiftIds"]
    assert raw["night"]["birthShifts"] == {"night": 1000} and cases["night"]["nightHiring"]["rejectedNightHires"] > 0
    assert raw["legacy"]["birthEducation"] == {"Uneducated": 1000}
    for key in ("higher", "night"):
        assert raw[key]["birthEducation"] == {"ThreeSchools": 1000}
    assert raw["legacy"]["addedAndroidIds"] == raw["higher"]["addedAndroidIds"] == raw["night"]["addedAndroidIds"]
    assert not raw["control"]["addedAndroidIds"]
    assert all(row["transfers"]["completeTimeBreakdown"] for row in cases.values())
    assert len({row["days"][90]["people"]["openingHumans"] for row in cases.values()}) == 1
    labels = {"control": "追加0台", "legacy": "従来学歴・通常採用", "higher": "大学卒相当・通常採用",
              "night": "大学卒相当・夜勤と空き枠を限定"}
    full = {key: detail(value) for key, value in cases.items()}
    results = table(["条件", "人の職場登録", "開始住民のうち職場登録あり", "開始住民で登録消失を観測", "再登録を観測",
                     "開始住民から離脱（死亡の観測なし）", "新規Androidの職場登録", "うちオフィス", "オフィス空き枠",
                     "市の残高増", "深夜に職場へ到着した新規Android", "夜間店舗納品", "夜間の店舗への補充量"],
                    [[labels[key]] + [format_number(v) for v in full[key]] for key in CASES])
    progression = table(["条件", "30日　オフィス空き枠", "60日　オフィス空き枠", "90日　オフィス空き枠",
                         "30日　開始住民で職場登録あり", "60日　開始住民で職場登録あり", "90日　開始住民で職場登録あり"],
                        [[labels[key]] + [d[day]["sectors"]["office"]["vacancies"] for day in (30,60,90)] +
                         [d[day]["people"]["employedAmongOpeningHumans"] for day in (30,60,90)]
                         for key in CASES for d in (cases[key]["days"],)])
    control, legacy, high, night = (cases[key] for key in CASES)
    def difference(change, comparator, field):
        return change["days"][90][field] - comparator["days"][90][field]
    report = f"""# 名古屋CS1でAndroidの学歴と夜勤配置を比較した90日間

同じ名古屋のセーブを4回起動。追加した3条件は15区・同じ住宅の1,000台で、開始時の人の住民32,826人と既存Android42台、残高150万は共通。学歴を変える2条件で、個体ごとの勤務帯をそろえた。追加0台を対照に置き、ゲーム内30・60・90日の固定フレームで比較した。範囲はゲームのマップ全域で、名古屋市の行政面積の約62.2%が地図内。

## 結果の読み方

- **学歴の影響。** 従来学歴から大学卒相当にすると、オフィスに登録した新規Androidは{full["legacy"][6]}台から{full["higher"][6]}台。市内のオフィス空き枠は{full["legacy"][7]}から{full["higher"][7]}に減った。人の職場登録は{signed(high["humanJobs"]-legacy["humanJobs"])}人、開始住民の職場登録は{signed(full["higher"][1]-full["legacy"][1])}人、市の残高増は{difference(high, legacy, "cashGain"):+,.2f}（ゲーム内通貨）。
- **夜勤を空き枠に限定した影響。** 大学卒相当の通常採用と比べ、深夜に職場へ到着した新規Androidは{full["higher"][9]}台から{full["night"][9]}台。店舗に実際に到着した夜間納品は{full["higher"][10]}件から{full["night"][10]}件、補充量は{full["higher"][11]:,}から{full["night"][11]:,}。人の職場登録は{signed(night["humanJobs"]-high["humanJobs"])}人、市の残高増は{difference(night, high, "cashGain"):+,.2f}。採用先の制限と全員の夜勤化を同時に適用した条件。
- **追加導入ゼロとの比較。** 大学卒相当の通常採用で、人の職場登録は{signed(high["humanJobs"]-control["humanJobs"])}人、開始住民の職場登録は{signed(full["higher"][1]-full["control"][1])}人、市の残高増は{difference(high, control, "cashGain"):+,.2f}。

## 90日目

{results}

## 30日・60日・90日

{progression}

人の職場登録は、市内に居住する人全体と開始時点の住民をそれぞれ集計した。開始住民の就職・登録消失は約1ゲーム日ごとの状態遷移を観測した数で、登録を失った理由には失職、引退などが含まれうる。再登録も観測間隔内に完結した変化は取りこぼす可能性がある。夜勤条件は22:00〜翌06:00勤務とし、約6ゲーム時間ごとに空きが続く工業・商業・オフィスを調べ、24時間以上空いている状態を観測した職場だけで採用を通した。夜勤の出勤台数は、90日目まで残った新規Androidのうち深夜の職場到着を記録した台数。夜間供給は全Android便による店舗納品と補充量。全産業の生産やサービスの総量は未計測。各条件1回で、Androidの購入費と追加充電費は含めていない。

- [運転前の比較条件](PROTOCOL.md)
- [追加0台](control.json) ／ [従来学歴](legacy.json) ／ [大学卒相当](higher.json) ／ [夜勤と空き枠を限定](night.json)
- [従来学歴の就職先](legacy-workplaces.json) ／ [大学卒相当の就職先](higher-workplaces.json) ／ [夜勤と空き枠を限定した就職先](night-workplaces.json)
"""
    (ROOT / "REPORT.md").write_text(report, encoding="utf-8")
    (ROOT / "RESULT.json").write_text(json.dumps(cases, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(results)


if __name__ == "__main__":
    main()


