from collections import defaultdict
from math import floor
from run import ROOT, call, save_json

def stores(service):
    rows, cursor = [], 0
    for _ in range(10):
        result = call(f"/state/growables?limit=5000&service={service}&afterId={cursor}")
        rows.extend(a for a in result["growables"] if a["active"] and not a["abandoned"] and a["accessSegment"])
        next_cursor = result["nextAfterId"]
        if next_cursor is None:
            return rows
        assert next_cursor > cursor
        cursor = next_cursor
    raise RuntimeError(f"Exceeded the native building capacity while reading {service}")

def point(row):
    p = row["position"]
    return p["x"], p["z"]

def grid(rows):
    cells = defaultdict(list)
    for row in rows:
        x,z = point(row)
        cells[floor(x/350),floor(z/350)].append(row)
    return cells

def within(index,x,z,radius):
    ix,iz = floor(x/350),floor(z/350)
    reach = 2 if radius>350 else 1
    return [row for gx in range(ix-reach,ix+reach+1) for gz in range(iz-reach,iz+reach+1)
            for row in index.get((gx,gz),()) if sum((p-q)**2 for p,q in zip(point(row),(x,z)))<=radius**2]

industrial, commercial, residential = (stores(k) for k in ("Industrial","Commercial","Residential"))
industries, shops, homes = map(grid,(industrial,commercial,residential))
radius = 330
candidates = []
for factory in industrial:
    if factory["subService"]!="IndustrialGeneric":
        continue
    x,z = point(factory)
    near_home,near_shop,near_factory = (within(g,x,z,r) for g,r in ((homes,radius),(shops,550),(industries,400)))
    if len(near_home)>=24 and len(near_shop)>=5:
        candidates.append((min(len(near_factory),12),min(len(near_shop),40), len(near_home),
                           factory["id"], x, z))
if not candidates:
    raise RuntimeError("No district with nearby active housing, factories and stores")
f,s,h,anchor,x,z = max(candidates)
result = dict(radius=radius,x=x,z=z,factory=anchor,homes=h,nearbyStoresAtLeast=s,nearbyFactoriesAtLeast=f,
              totalActive={"industrial":len(industrial),"commercial":len(commercial),"residential":len(residential)})
save_json(ROOT/"admission-area.json",result)
print(result)