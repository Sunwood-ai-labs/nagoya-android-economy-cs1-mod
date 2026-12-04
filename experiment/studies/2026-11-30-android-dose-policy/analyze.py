import argparse
from datetime import datetime
from hashlib import sha256
from itertools import pairwise
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent
POLICY = ROOT.parent / "2026-11-29-android-policy-economy"
DOSE_PLAN = ROOT.parent / "2026-11-29-android-dose-response"
CASES = ("a-0", "a-100", "a-10", "b-10", "b-100", "b-0")
TIMES = ((30, "day30"), (60, "day60"), (90, "closing"))
METRICS = {"officeVacancies": "オフィス空き枠", "originalJobs": "開始時住民の職場登録",
           "cashChangeRaw": "市の残高増"}
COMPARISONS = ((10, 0), (100, 0), (100, 10))


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def cash(raw, signed=False):
    return f"{raw / 100:+,.2f}" if signed else f"{raw / 100:,.2f}"


def positions(rows):
    return [(entry["home"], entry["unit"]) for entry in rows]


def snapshot_stats(trial, frame):
    office = frame["cityWork"]["office"]
    population = frame["people"]
    return {"frame": frame["frame"], "time": frame["frameTime"],
            "officeVacancies": office["vacancies"], "officeCapacity": office["capacity"],
            "officeRegistered": office["registeredWorkers"],
            "originalJobs": population["employedAmongOpeningHumans"],
            "originalJobLossObserved": population["peopleObservedLosingJob"],
            "originalReemployedObserved": population["peopleReemployedAfterObservedLoss"],
            "originalHiredFromOutsideWork": population["peopleFirstHiredFromOpeningWithoutWork"],
            "originalDepartedWithoutObservedDeath": population["leftResidentCohortWithoutObservedDeath"],
            "cashChangeRaw": frame["cashRaw"] - trial["opening"]["cashRaw"]}


def verify_case(tag, reference, lock):
    block, dose_text = tag.split("-")
    dose = int(dose_text)
    rec = read(ROOT / f"launch-{tag}.json")
    data = read(ROOT / f"{tag}.json")
    assert data["case"] == rec["case"] == tag and data["block"] == block and data["dose"] == dose, tag
    assert data["protocolSha256"] == rec["protocolSha256"] == lock["sha256"], tag
    assert datetime.fromisoformat(lock["utc"]) < datetime.fromisoformat(rec["utc"]), tag
    assert all(rec[key] == reference[key] for key in ("flags", "sha256", "android", "bridge", "save")), tag
    assert data["sourceSha256"] == rec["sha256"], tag

    trial = data["trial"]
    assert trial["map"] == rec["save"] and trial["completed"] and trial["paused"] and not trial["fullDemand"]
    assert trial["funded"] and trial["durationFrames"] == 52665
    start = trial["opening"]
    assert start["frame"] == trial["startFrame"] == 531303 and start["cashRaw"] == 150000000
    assert start["people"]["openingHumans"] == 32826 and start["people"]["openingEmployed"] == 18286
    assert data["before"]["androids"] == 42 and data["opening"]["androids"] == dose + 42
    assert data["before"]["humans"] == data["opening"]["humans"] == 32826
    assert trial["closing"]["frame"] == trial["endFrame"] == 583968
    assert 0 <= trial["frame"] - trial["endFrame"] <= 8
    assert abs(data["gameDays"] - 90) < 0.01
    assert data["birthEducation"] == ({"ThreeSchools": dose} if dose else {})
    assert not data["nightHiring"]["nightVacancyPolicy"]
    assert len(set(data["addedAndroidIds"])) == len(data["addedAndroidIds"]) == dose

    log = (ROOT / f"{tag}.jsonl").open(encoding="utf-8")
    with log:
        proof = json.loads(next(log))
        birth = json.loads(next(log))
    assert proof["launch"] == rec and proof["pre"]["frame"] == start["frame"]
    assert proof["pre"]["paused"] and not proof["pre"]["fullDemand"]
    assert birth["opening"]["life"]["educationPolicy"] == "high"
    assert birth["opening"]["life"]["shiftPolicy"] == "night"
    arrived = birth["admissions"]
    assert sorted(r["citizen"] for r in arrived) == data["addedAndroidIds"]
    if dose:
        old = read(DOSE_PLAN / f"dose-{dose:04d}-admission.json")
        assert positions(arrived) == positions(old["people"])

    checkpoints = {}
    for day, name in TIMES:
        frame = trial[name]
        assert frame["frame"] - start["frame"] == 17555 * (day // 30)
        elapsed = (datetime.fromisoformat(frame["frameTime"]) - datetime.fromisoformat(start["frameTime"])).total_seconds() / 86400
        assert abs(elapsed - day) < 0.01
        checkpoints[day] = snapshot_stats(trial, frame)
    return {"dose": dose, "block": block, "launchUtc": rec["utc"], "pId": rec["pid"],
            "admissions": positions(arrived), "ids": data["addedAndroidIds"],
            "birthShifts": data["birthShiftIds"], "days": checkpoints,
            "humanJobsAt90": data["closing"]["humanJobs"],
            "combinedJobsAt90": data["closing"]["humanJobs"] + data["closing"]["androidJobs"],
            "newAndroidResidentsAt90": data["addedRemaining"],
            "newAndroidJobsAt90": data["addedRegistered"]}


def compare(runs, dose, reference, metric):
    outcomes = {n: [runs[f"{b}-{n}"]["days"][90][metric] for b in ("a", "b")] for n in (dose, reference)}
    differences = [x - y for x, y in zip(outcomes[dose], outcomes[reference], strict=True)]
    variation = max(abs(a - b) for a, b in outcomes.values())
    same_direction = differences[0] * differences[1] > 0
    crossed = same_direction and min(map(abs, differences)) > variation
    return {"a": differences[0], "b": differences[1], "variation": variation,
            "status": ("増加" if differences[0] > 0 else "減少") if crossed else "識別できず"}


def markdown_table(headers, rows):
    return "\n".join(["| " + " | ".join(headers) + " |", "| " + " | ".join("---" for _ in headers) + " |"] +
                     ["| " + " | ".join(str(value) for value in row) + " |" for row in rows])


def format_comparisons(comparisons):
    rows = []
    for name, entries in comparisons.items():
        for metric, item in entries.items():
            if metric == "cashChangeRaw":
                display = (cash(item["a"], True), cash(item["b"], True), cash(item["variation"]))
            else:
                display = (f'{item["a"]:+,}', f'{item["b"]:+,}', f'{item["variation"]:,}')
            rows.append((name, METRICS[metric], *display, item["status"]))
    return markdown_table(("比較（追加台数）", "指標", "Aの差", "Bの差", "同一条件の最大のぶれ", "判定"), rows)


def write_report(runs, comparisons):
    old = read(POLICY / "higher.json")
    old_receipt = read(POLICY / "launch-higher.json")
    original_control = read(POLICY / "control.json")
    old_stats = snapshot_stats(old["trial"], old["trial"]["closing"])
    assert old["birthEducation"] == {"ThreeSchools": 1000} and old["sourceSha256"] == old_receipt["sha256"]
    cases = {run: runs[run]["days"][90] for run in CASES}
    run_table = markdown_table(("追加台数", "反復", "オフィス空き枠", "定員", "開始時住民の職場登録",
                                "人の職場登録（街全体）", "新規Androidの在籍", "新規Androidの職場登録", "市の残高増"),
                               [(n, b.upper(), cases[f"{b}-{n}"]["officeVacancies"], cases[f"{b}-{n}"]["officeCapacity"],
                                 cases[f"{b}-{n}"]["originalJobs"], runs[f"{b}-{n}"]["humanJobsAt90"],
                                 runs[f"{b}-{n}"]["newAndroidResidentsAt90"], runs[f"{b}-{n}"]["newAndroidJobsAt90"], cash(cases[f"{b}-{n}"]["cashChangeRaw"]))
                                for n in (0, 10, 100) for b in ("a", "b")])
    path_table = markdown_table(("追加台数", "反復", "空き枠30日", "空き枠60日", "空き枠90日",
                                 "仕事登録消失を観測", "その後再登録を観測"),
                                [(n, b.upper(), *(runs[f"{b}-{n}"]["days"][d]["officeVacancies"] for d in (30,60,90)),
                                  cases[f"{b}-{n}"]["originalJobLossObserved"], cases[f"{b}-{n}"]["originalReemployedObserved"])
                                 for n in (0, 10, 100) for b in ("a", "b")])
    report = f"""# 名古屋CS1でAndroidを10台・100台追加した場合の90日実験

大学卒相当のAndroidを通常採用で追加し、オフィスの空き枠が減るか、開始時住民の仕事と市の収支はどう変わるかを調べた。0・10・100台とも2回実行。開始時のセーブとMOD、学歴・勤務帯のルール、観測時点を固定した。実行順を反転したA・Bで同じ用量差を求めた。10台の住宅は100台の住宅の部分集合で、同じ台数の2回は受け入れ先も同じ。既存の42台はすべての条件に含む。開始時の人間の住民は32,826人。ゲーム内の地図全域が集計範囲で、名古屋市の行政面積の62.2%が地図に含まれる。

## 90日目の差と判定

{format_comparisons(comparisons)}

両方の差の方向が一致し、差の小さい方も同一条件を再実行したときの最大差を超えた場合に限って方向を記した。これは2回ずつの記述的な判定で、乱数シードを制御した独立反復や統計的有意差の判定ではない。

## 90日目の実測値

{run_table}

## 30・60・90日と開始時住民の仕事の移り変わり

{path_table}

新規Androidの在籍数は、90日目に住民として読み戻せた追加個体数。消えた個体の理由は未追跡。人の職場登録の消失と再登録は約1ゲーム日ごとに追跡した。登録消失には引退なども含まれうる。残高はゲーム内通貨で、購入費・追加充電費を含まない。全産業の総生産は計測していない。

## 前回の1,000台は参考値

同一ビルドの前回の単発試行では、1,000台のオフィス空き枠は{old_stats["officeVacancies"]}枠、市の残高増は{cash(old_stats["cashChangeRaw"])}、開始時住民の職場登録は{old_stats["originalJobs"]:,}人。前回の0台からの差だけを使い、今回の反復判定には含めない。前回の0台のオフィス空き枠は{original_control["trial"]["closing"]["cityWork"]["office"]["vacancies"]}枠。

## 方法と記録

Lawの有限期間シミュレーションの出力分析を参考に、30・60・90日の値を反復の代わりに使わず、90日を完走した各実行を比較単位にした。 [Law (2020)](https://www.informs-sim.org/wsc20papers/134.pdf)

Fofanahの労働市場シミュレーションを参考に、新規採用と職場登録の消失・再登録を区別した。 [Fofanah (2026、プレプリント)](https://arxiv.org/html/2610.14850v1)

- [運転前に固定した実験条件と判定基準](PROTOCOL.md)
- [全試行と各観測時点](RESULT.json)
"""
    (ROOT / "REPORT.md").write_text(report, encoding="utf-8")
    (ROOT / "RESULT.json").write_text(json.dumps({"runs": runs, "comparisons": comparisons,
                                                "historicalSingleRun1000": old_stats}, ensure_ascii=False, indent=2) + "\n",
                                     encoding="utf-8")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--partial", action="store_true")
    args = parser.parse_args()
    reference = read(POLICY / "launch-higher.json")
    lock = read(ROOT / "protocol-lock.json")
    assert sha256((ROOT / "PROTOCOL.md").read_bytes()).hexdigest() == lock["sha256"]
    present = [tag for tag in CASES if (ROOT / f"{tag}.json").is_file()]
    runs = {tag: verify_case(tag, reference, lock) for tag in present}
    for first, second in pairwise(runs):
        assert datetime.fromisoformat(runs[first]["launchUtc"]) < datetime.fromisoformat(runs[second]["launchUtc"])
    assert len({r["pId"] for r in runs.values()}) == len(runs)
    for block in ("a", "b"):
        subset = runs.get(f"{block}-10")
        larger = runs.get(f"{block}-100")
        if subset is not None and larger is not None:
            assert set(subset["ids"]) <= set(larger["ids"])
            assert subset["admissions"] == larger["admissions"][:10]
    for dose in (0, 10, 100):
        first, second = (runs.get(f"{b}-{dose}") for b in ("a", "b"))
        if first is not None and second is not None:
            for key in ("ids", "admissions", "birthShifts"):
                assert first[key] == second[key]
    if not args.partial:
        assert len(runs) == 6, "Six full runs are required"
        comparisons = {f"{n}対{baseline}": {metric: compare(runs, n, baseline, metric) for metric in METRICS}
                       for n, baseline in COMPARISONS}
        write_report(runs, comparisons)
        print(format_comparisons(comparisons))
    else:
        print(json.dumps({tag: data["days"][90] for tag, data in runs.items()}, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()

