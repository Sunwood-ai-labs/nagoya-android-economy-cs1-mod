"""Find non-overlapping admission circles fully within the official ward polygons."""
from collections import defaultdict
from hashlib import sha256
import json
from pathlib import Path
import sys

from shapely import points, union_all
from shapely.geometry import box
from plan_admissions import growables, xy, buckets, nearby

ROOT = Path(__file__).resolve().parent
NAGOYA = ROOT.parents[2]
BOUNDARY = NAGOYA / "citywide-zoning-v2/N03-20220101_23_GML.zip"
ORIGIN = NAGOYA / "source/district-source-manifest.json"
sys.path.insert(0,"D:/Prj/nagoya-android-economy-cs1-mod/tools")
from assign_nagoya_wards import ward_tree


def plan():
    anchor = json.loads(ORIGIN.read_bytes())["anchor_projected_epsg6675"]
    tree, names = ward_tree(BOUNDARY,anchor["east_m"],anchor["north_m"])
    areas = {name:union_all([tree.geometries[i] for i, n in enumerate(names) if n==name])
             for name in set(names)}
    home, commercial, industrial = (growables(service) for service in ("Residential","Commercial","Industrial"))
    xz = [xy(row) for row in home]
    locations = points(xz)
    home_grid = buckets(home)
    shop_grid = buckets(commercial)
    industry_grid = buckets(industrial)
    homes_by_ward = defaultdict(list)
    for building, polygon in tree.query(locations,predicate="within").T:
        homes_by_ward[names[polygon]].append(int(building))
    orders = []
    domain = box(-8640,-8640,8640,8640)
    fractions = {}
    for name, area in sorted(areas.items()):
        inside = area.intersection(domain)
        fractions[name] = round(inside.area/area.area,6)
        edge = inside.boundary
        best = None
        for index in set(homes_by_ward[name]):
            x,z = xz[index]
            radius = min(420,int(locations[index].distance(edge))-3)
            if radius<85: continue
            housing = nearby(home_grid,x,z,radius)
            if len(housing)<5: continue
            industry = len(nearby(industry_grid,x,z,700))
            shops = len(nearby(shop_grid,x,z,550))
            score = min(len(housing),45)*3+min(industry,24)*2+min(shops,25)
            candidate = (score,len(housing),radius,-home[index]["id"],x,z,housing)
            if best is None or candidate[:4]>best[:4]:
                best=candidate
        if best is None: continue
        _,count,radius,_,x,z,housing=best
        orders.append(dict(area=name,x=round(x,3),z=round(z,3),radius=radius,count=5,
                           eligibleBuildings=count,homeIds=sorted(row["id"] for row in housing)))
    result = dict(areas=orders,boundaryFile=str(BOUNDARY),boundarySha256=sha256(BOUNDARY.read_bytes()).hexdigest(),
                  origin=anchor,wardAreaFractionInMap=fractions,
                  totalAreaFractionInMap=sum(a.intersection(domain).area for a in areas.values())/sum(a.area for a in areas.values()),
                  activeResidentialInWard={name:len(set(homes_by_ward[name])) for name in areas})
    with (ROOT/"admission-wards.json").open("x",encoding="utf-8") as f:
        json.dump(result,f,ensure_ascii=False,indent=2)
        f.write("\n")
    print(json.dumps({"wards":[p["area"] for p in orders],"count":len(orders),"areaFraction":result["totalAreaFractionInMap"]},
                     ensure_ascii=False))


if __name__=="__main__":
    plan()