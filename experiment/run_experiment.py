"""名古屋の街で「アンドロイドを入れる」条件を1ケース実行する（標準ライブラリのみ）。

例: python run_experiment.py --robots 1000 --education high --label higher \
        --game "<Cities.exe>" --data-root "<地図データ>" --build ../.build

ゲームは閉じた状態で始める。実験用DLLを一時的にMODフォルダへ入れ、終了時に元へ戻す。
"""
import argparse
import json
import os
import shutil
import subprocess
from pathlib import Path
from time import monotonic, sleep
from urllib.request import Request, urlopen

ROOT = Path(__file__).resolve().parent
API = "http://127.0.0.1:32123"
SAVE = "Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-38-CoCreation"
TELEMETRY = ("road-plan-width9m-v1/full-map-real-scale-20261126/"
             "2026-11-27-coexist-operations/data/runtime/android-life-state.json")
BASE_FLAGS = [
    "-nagoya-real-terrain", "-nagoya-custom-arterial", "-nagoya-real-scale-trial", "-noWorkshop",
    "-screen-width", "1600", "-screen-height", "900", "-screen-fullscreen", "0",
    "-nagoya-full-extent", "-nagoya-playable", "-nagoya-plateau-landmarks", "-nagoya-jr-station",
    "-nagoya-unlimited-utilities", "-nagoya-coexistence", f"-nagoya-play-save={SAVE}",
    "-nagoya-co-creation", "-nagoya-citywide-economy",
]


def call(path, payload=None):
    data = json.dumps(payload).encode() if payload is not None else None
    request = Request(API + path, data=data, headers={"Content-Type": "application/json"} if data else {})
    with urlopen(request, timeout=10) as response:
        result = json.load(response)
    if not result.get("ok"):
        raise RuntimeError(f"{path}: {result}")
    return result


def flags_for(options):
    flags = list(BASE_FLAGS)
    if options.night:
        flags.append("-nagoya-android-shift-night")
    if options.education == "high":
        flags.append("-nagoya-android-education-high")
    if options.hours:
        word = {8: "eight", 10: "ten"}[options.hours]
        flags.append(f"-nagoya-android-{word}-hour-shifts")
    if options.receiving:
        flags.append("-nagoya-android-retail-intake-hours")
    return flags


def retry(action, seconds, what):
    deadline = monotonic() + seconds
    last = None
    while monotonic() < deadline:
        try:
            value = action()
            if value:
                return value
        except (OSError, RuntimeError, ValueError, KeyError) as error:
            last = error
        sleep(5)
    raise RuntimeError(f"timeout: {what} ({last})")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--robots", type=int, choices=(0, 10, 100, 1000), default=1000)
    parser.add_argument("--education", choices=("legacy", "high"), default="high")
    parser.add_argument("--night", action="store_true", help="約半数を夜勤にする")
    parser.add_argument("--hours", type=int, choices=(8, 10))
    parser.add_argument("--receiving", action="store_true", help="店の受け取りを6〜22時にする")
    parser.add_argument("--label", required=True)
    parser.add_argument("--game", required=True, type=Path, help="Cities.exe")
    parser.add_argument("--data-root", required=True, type=Path)
    parser.add_argument("--android-assets", type=Path)
    parser.add_argument("--build", required=True, type=Path, help="android/ と bridge/ にDLLがあるフォルダ")
    parser.add_argument("--out", type=Path, default=Path("runs"))
    parser.add_argument("--dry-run", action="store_true", help="起動せず条件だけ表示する")
    options = parser.parse_args()

    flags = flags_for(options)
    if options.dry_run:
        print(json.dumps({"robots": options.robots, "flags": flags}, ensure_ascii=False, indent=2))
        return

    options.out.mkdir(parents=True, exist_ok=True)
    result_path = options.out / f"{options.label}.json"
    if result_path.exists():
        raise SystemExit(f"{result_path} は既にあります。別の --label にしてください")
    local = Path(os.environ["LOCALAPPDATA"]) / "Colossal Order/Cities_Skylines"
    if not (local / f"Saves/{SAVE}.crp").is_file():
        raise SystemExit(f"実験の開始セーブがありません: {SAVE}.crp")
    running = subprocess.run(["tasklist", "/FI", "IMAGENAME eq Cities.exe"], capture_output=True).stdout
    if b"Cities.exe" in running:
        raise SystemExit("先に Cities: Skylines を閉じてください")

    admissions = []
    if options.robots:
        plan = ROOT / f"studies/2026-11-29-android-dose-response/dose-{options.robots:04d}-admission.json"
        admissions = json.loads(plan.read_text(encoding="utf-8-sig"))["receipts"]

    parts = [(options.build / "android/NagoyaAndroidDemo.dll", local / "Addons/Mods/NagoyaAndroidDemo"),
             (options.build / "bridge/SkylinesAgentBridge.dll", local / "Addons/Mods/SkylinesAgentBridge")]
    backups = []
    game = None
    try:
        for source, folder in parts:
            folder.mkdir(parents=True, exist_ok=True)
            live = folder / source.name
            backup = options.out / (source.name + ".original")
            if live.exists():
                shutil.copy2(live, backup)
                backups.append((backup, live))
            else:
                backups.append((None, live))
            shutil.copy2(source, live)

        env = dict(os.environ, SteamAppId="255710", SteamGameId="255710",
                   NAGOYA_DATA_ROOT=str(options.data_root))
        if options.android_assets:
            env["NAGOYA_ANDROID_DEMO_ROOT"] = str(options.android_assets)
        game = subprocess.Popen([str(options.game), *flags], cwd=options.game.parent, env=env)

        def ready():
            state = call("/state/nagoya-economy-trial")
            return state if state["paused"] and not state["running"] else None

        state = retry(ready, 420, "セーブの読み込み")
        sleep(45)  # 住民MODの初期化待ち
        retry(lambda: call("/commands/nagoya-economy-prepare", {}), 60, "開始残高の設定")

        arrivals = []
        for zone in admissions:
            found = retry(lambda: call("/commands/nagoya-coexist-admit", zone["request"]), 60, "ロボット追加")
            arrivals.extend(found["admissions"])
        if len(arrivals) != options.robots:
            raise RuntimeError(f"追加できた台数が違います: {len(arrivals)} / {options.robots}")
        print(f"追加 {len(arrivals)} 台。90日の実行を始めます", flush=True)

        sleep(10)
        call("/commands/nagoya-economy-start", {})
        deadline = monotonic() + 1500
        while True:
            sleep(15)
            state = call("/state/nagoya-economy-trial")
            done = (state["frame"] - state["startFrame"]) / state["durationFrames"] * 90
            print(f"  {min(done, 90):5.1f} 日", flush=True)
            if state["completed"]:
                break
            if monotonic() > deadline:
                raise RuntimeError("90日の実行が時間内に終わりませんでした")
        sleep(10)
        telemetry_path = options.data_root / TELEMETRY
        telemetry = json.loads(telemetry_path.read_text(encoding="utf-8-sig")) if telemetry_path.exists() else {}
        result = {"label": options.label, "robots": options.robots, "flags": flags, "trial": state,
                  "humansWithWorkplace": telemetry.get("humansWithWorkplace"),
                  "nativeDeliveries": telemetry.get("nativeDeliveries")}
        result_path.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"保存しました: {result_path}")
        print("人の職場登録:", result["humansWithWorkplace"])
        print("職場:", json.dumps(state["closing"]["cityWork"], ensure_ascii=False))
    finally:
        if game and game.poll() is None:
            subprocess.run(["taskkill", "/PID", str(game.pid)], capture_output=True)
            try:
                game.wait(60)
            except subprocess.TimeoutExpired:
                subprocess.run(["taskkill", "/F", "/PID", str(game.pid)], capture_output=True)
        sleep(3)
        for backup, live in backups:
            if backup:
                shutil.copy2(backup, live)
            elif live.exists():
                live.unlink()
        print("MODフォルダを元に戻しました")


if __name__ == "__main__":
    main()
