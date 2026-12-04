import argparse
from datetime import datetime, timezone
from pathlib import Path
from shutil import copyfile
from struct import unpack
from time import sleep

from run import ROOT, MAP, call, digest, measure, save_json


def capture(label, pose, evidence):
    name = "nagoya-android-co-creation-" + label + ".png"
    path = MAP / name
    output = ROOT / "media" / name
    if path.exists() or output.exists():
        raise FileExistsError(name)
    request = call("/commands/nagoya-capture", dict(name=name, **pose))
    assert Path(request["path"]).resolve() == path.resolve(), request
    for _ in range(2):
        sleep(1.2)
        if path.is_file():
            break
    data = path.read_bytes()
    assert data.startswith(b"\x89PNG\r\n\x1a\n") and data.endswith(b"IEND\xaeB\x60\x82")
    width, height = unpack(">II", data[16:24])
    output.parent.mkdir(exist_ok=True)
    copyfile(path, output)
    save_json(output.with_suffix(".json"), dict(file=output.name, sha256=digest(output), width=width, height=height,
              utc=datetime.now(timezone.utc).isoformat(), pose=pose, evidence=evidence))
    print(output, width, height, flush=True)


def main():
    args = argparse.ArgumentParser()
    args.add_argument("label")
    args.add_argument("--delivery-subject", action="store_true")
    params = args.parse_args()
    sample = measure()
    rows = sample["relations"]["androids"]
    deliveries = sample["life"].get("nativeDeliveries")
    trips = {row["android"]: row for row in deliveries["inFlight"]} if deliveries else {}
    mobile = [row for row in rows if row.get("path") and row.get("position")]
    target = next((row for row in mobile if row["id"] in trips), None)
    if not params.delivery_subject:
        target = target or next(iter(mobile), None)
    if target:
        where = target["position"]
        pose = dict(x=where["x"], z=where["z"], zoom=92, yaw=35, pitch=63)
    elif params.delivery_subject:
        raise RuntimeError("No Android with an active native delivery route")
    else:
        pose = dict(x=-260, z=-90, zoom=1200, yaw=34, pitch=61)
    capture(params.label, pose, dict(subject=target, delivery=trips.get(target["id"]) if target else None,
            gameTime=sample["city"]["gameTime"], runId=sample["life"]["runId"],
            mixedHomes=sample["relations"]["mixedHomeBuildings"], mixedWorkplaces=sample["relations"]["mixedWorkplaces"]))


if __name__ == "__main__":
    main()