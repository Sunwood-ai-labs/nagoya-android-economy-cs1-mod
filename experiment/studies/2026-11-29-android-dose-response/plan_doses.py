"""Select fixed, ward-verified admission circles from the paused starting save."""
from collections import defaultdict
from hashlib import sha256
import json
from math import dist
from pathlib import Path
import sys

from shapely import STRtree, points, union_all
from shapely.geometry import box

ROOT=Path(__file__).resolve().parent
BASE=ROOT.parent/"2026-11-29-citywide-economy"
sys.path.insert(0,str(BASE))
from plan_wards import BOUNDARY, ORIGIN, ward_tree
from plan_admissions import growables, xy
from economy import STATUS, call, save_json


def greedy_choices(candidates, size=22):
    choices, covered = [],set()
    for _ in range(size):
        best=max(candidates,key=lambda c:(len(c["ids"]-covered),len(c["ids"]),-c["anchor"]),default=None)
        if best is None or len(best["ids"]-covered)<3:
            break
        choices.append(best)
        covered.update(best["ids"])
    return choices


def request(area,count):
    return dict(area=area["ward"],x=round(area["x"],3),z=round(area["z"],3),
                radius=area["radius"],count=count,homeIds=sorted(area["ids"]))


def main():
    start=call(STATUS)
    assert start["paused"] and start["frame"]==531303 and not start["funded"]
    home=growables("Residential")
    coordinates=[xy(b) for b in home]
    positions=points(coordinates)
    house_index=STRtree(positions)
    origin=json.loads(ORIGIN.read_bytes())["anchor_projected_epsg6675"]
    geography,names=ward_tree(BOUNDARY,origin["east_m"],origin["north_m"])
    footprint=box(-8640,-8640,8640,8640)
    wards={name:union_all([poly for poly,n in zip(geography.geometries,names) if n==name]).intersection(footprint)
           for name in sorted(set(names))}
    houses_by_ward=defaultdict(set)
    for b, idx in geography.query(positions,predicate="within").T:
        houses_by_ward[names[idx]].add(int(b))

    choices={}
    for name, area in wards.items():
        if area.is_empty: continue
        edge=area.boundary
        candidates=[]
        for index in sorted(houses_by_ward[name]):
            x,z=coordinates[index]
            radius=min(760,int(positions[index].distance(edge))-3)
            if radius<55: continue
            hits=house_index.query(positions[index],predicate="dwithin",distance=radius)
            ids={home[i]["id"] for i in hits if int(i) in houses_by_ward[name]}
            if len(ids)>=4:
                candidates.append({"ward":name,"x":x,"z":z,"radius":radius,"ids":ids,"anchor":home[index]["id"]})
        picked=greedy_choices(candidates)
        if picked: choices[name]=picked
    assert len(choices)==15,sorted(choices)
    initials=[v[0] for v in choices.values()]
    selected=[max(initials,key=lambda x:len(x["ids"]))]
    remaining=[a for a in initials if a is not selected[0]]
    for _ in range(len(remaining)):
        far=max(remaining,key=lambda a:min(dist((a["x"],a["z"]),(b["x"],b["z"])) for b in selected))
        selected.append(far)
        remaining.remove(far)
    ward_order=[a["ward"] for a in selected]

    areas=[request(a,1) for a in selected]
    for layer in range(max(map(len,choices.values()))):
        for ward in ward_order:
            if layer<len(choices[ward]):
                areas.append(request(choices[ward][layer],24))
    for _ in range(3):
        for ward in ward_order:
            areas.append(request(choices[ward][0],24))
    covered=set().union(*(a["homeIds"] for a in areas))
    assert len(areas)<=400 and len(covered)>=2800,(len(areas),len(covered))
    ready=call(STATUS)
    assert ready["frame"]==start["frame"] and ready["paused"] and not ready["funded"]
    result=dict(areas=areas,activeResidential=len(home),coveredHomeBuildings=len(covered),
                wards=ward_order,sourceFrame=ready["frame"],boundarySha256=sha256(BOUNDARY.read_bytes()).hexdigest(),
                circlesByWard={ward:len(entries) for ward,entries in choices.items()})
    save_json(ROOT/"dose-plan.json",result)
    print(json.dumps({k:v for k,v in result.items() if k!="areas"},ensure_ascii=False))


if __name__=="__main__":
    main()