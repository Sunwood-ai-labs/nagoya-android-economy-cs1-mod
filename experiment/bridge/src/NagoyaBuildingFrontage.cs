using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaBuildingFrontage
    {
        // RelocateBuilding recalculates terrain height, as it does in NativeCityFrontages.
        private const float MaximumTerrainAdjustment = .25f;
        private static readonly MethodInfo FindRoad = typeof(CommonBuildingAI).GetMethod("FindRoadAccess",
            BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Vector3), typeof(ushort).MakeByRefType() }, null);

        internal static ushort Probe(Building building, NetSegment[] roads)
        {
            if (FindRoad == null) return 0;
            object[] args = { building.CalculateSidewalkPosition(0, 4), (ushort)0 };
            ushort road = (bool)FindRoad.Invoke(building.Info.m_buildingAI, args) ? (ushort)args[1] : (ushort)0;
            return road != 0 && road < roads.Length && roads[road].Info != null
                && (roads[road].m_flags & NetSegment.Flags.Created) != 0
                && roads[road].Info.m_class.m_service == ItemClass.Service.Road ? road : (ushort)0;
        }

        internal static CommandResult Orient(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || FindRoad == null)
                return CommandResult.Fail("Frontage repair requires the native Nagoya map and road access probe.");
            List<string> requests = JsonUtil.GetObjectArray(body, "buildings");
            if (requests.Count < 1 || requests.Count > 36)
                return CommandResult.Fail("Supply one to 36 native building positions.");
            bool dryRun = JsonUtil.GetBool(body, "dryRun", true);
            var manager = BuildingManager.instance;
            Building[] buildings = manager.m_buildings.m_buffer;
            NetSegment[] roads = NetManager.instance.m_segments.m_buffer;
            var seen = new HashSet<ushort>();
            var changes = new List<KeyValuePair<ushort, float>>();
            var intendedRoads = new Dictionary<ushort, ushort>();
            var zones = new Dictionary<ushort, ItemClass.Zone>();
            var result = new StringBuilder("{\"ok\":true,\"dryRun\":").Append(JsonUtil.Bool(dryRun)).Append(",\"buildings\":[");
            ulong[] roadHits = new ulong[(roads.Length + 63) / 64];
            ulong[] buildingHits = new ulong[(buildings.Length + 63) / 64];
            foreach (string request in requests)
            {
                int index = (int)JsonUtil.GetNumber(request, "id", 0);
                if (index < 1 || index >= buildings.Length || !seen.Add((ushort)index))
                    return CommandResult.Fail("Invalid or duplicate existing building ID.");
                ushort id = (ushort)index;
                Building before = buildings[id];
                BuildingInfo info = before.Info;
                var expected = new Vector3(JsonUtil.GetNumber(request, "x", float.NaN), JsonUtil.GetNumber(request, "y", float.NaN),
                    JsonUtil.GetNumber(request, "z", float.NaN));
                float oldAngle = JsonUtil.GetNumber(request, "angleDegrees", float.NaN);
                int rotation = (int)JsonUtil.GetNumber(request, "rotationDegrees", 0);
                int road = (int)JsonUtil.GetNumber(request, "expectedRoad", 0);
                string zoneName = JsonUtil.GetString(request, "zone", "");
                ItemClass.Zone zone;
                try { zone = (ItemClass.Zone)Enum.Parse(typeof(ItemClass.Zone), zoneName); }
                catch (ArgumentException) { return CommandResult.Fail("An existing zone name is invalid."); }
                bool already = before.m_accessSegment == road && AtAngle(before, oldAngle + rotation);
                Vector3 initialShift = before.m_position - expected;
                float allowedHeight = already ? MaximumTerrainAdjustment + .001f : .031f;
                if ((before.m_flags & (Building.Flags.Created | Building.Flags.Deleted | Building.Flags.Collapsed)) != Building.Flags.Created
                    || info == null || !(info.m_buildingAI is PrivateBuildingAI) || info.name != JsonUtil.GetString(request, "prefab", "")
                    || before.m_parentBuilding != 0 || before.m_subBuilding != 0
                    || !(initialShift.x * initialShift.x + initialShift.z * initialShift.z <= .0001f && Mathf.Abs(initialShift.y) <= allowedHeight)
                    || zone == ItemClass.Zone.Unzoned || !Enum.IsDefined(typeof(ItemClass.Zone), zone)
                    || road < 1 || road >= roads.Length || (rotation != 180 && (before.Width != before.Length || (rotation != 90 && rotation != 270))))
                    return CommandResult.Fail("Existing building, footprint, zone or expected road differs from the repair request.");
                if (!already && (before.m_accessSegment != 0 || !AtAngle(before, oldAngle)))
                    return CommandResult.Fail("The surveyed entrance or road access changed before repair.");
                Building proposed = before;
                proposed.m_angle += rotation * Mathf.Deg2Rad;
                Vector3 entrance = (already ? before : proposed).CalculateSidewalkPosition(0, 4);
                float expectedHeight = already ? before.m_position.y : GroundHeight(proposed, info);
                string status;
                ushort found = already ? (ushort)road : Probe(proposed, roads);
                if (already) status = "already restored";
                else if (found != road) status = "the proposed entrance prefers a different road";
                else if (!before.CheckZoning(zone, ItemClass.Zone.Unzoned, false)) status = "the existing building does not match the recorded zone";
                else if (Mathf.Abs(expectedHeight - before.m_position.y) > MaximumTerrainAdjustment + .001f) status = "the terrain height change is too large";
                else
                {
                    Array.Clear(roadHits, 0, roadHits.Length);
                    Array.Clear(buildingHits, 0, buildingHits.Length);
                    var collision = BuildingTool.CheckSpace(info, info.m_placementMode, id, before.m_position, before.m_position.y,
                        before.m_position.y + Mathf.Max(1f, info.m_collisionHeight), proposed.m_angle, before.Width, before.Length,
                        true, roadHits, buildingHits);
                    status = collision == ToolBase.ToolErrors.None ? "eligible" : collision.ToString();
                }
                if (!dryRun && status != "eligible" && status != "already restored")
                    return CommandResult.Fail("The frontage is still obstructed at building " + id + ": " + status);
                if (status == "eligible")
                {
                    changes.Add(new KeyValuePair<ushort, float>(id, proposed.m_angle));
                    intendedRoads.Add(id, (ushort)road);
                    zones.Add(id, zone);
                }
                if (result[result.Length - 1] != '[') result.Append(',');
                result.Append("{\"id\":").Append(id).Append(",\"candidateRoad\":").Append(found)
                    .Append(",\"rotationDegrees\":").Append(rotation).Append(",\"entranceX\":").Append(JsonUtil.Number(entrance.x))
                    .Append(",\"entranceZ\":").Append(JsonUtil.Number(entrance.z)).Append(",\"expectedHeight\":").Append(JsonUtil.Number(expectedHeight))
                    .Append(',').Append(JsonUtil.StringField("status", status)).Append('}');
            }
            result.Append("],\"repaired\":[");
            var outcomes = new StringBuilder();
            if (!dryRun)
            {
                foreach (var change in changes)
                {
                    ushort id = change.Key;
                    Building before = buildings[id];
                    manager.RelocateBuilding(id, before.m_position, change.Value);
                    before.Info.m_buildingAI.CheckRoadAccess(id, ref buildings[id]);
                    Building after = buildings[id];
                    bool sameSite = SameSite(before, after, MaximumTerrainAdjustment);
                    bool angleMatches = AtAngle(after, change.Value * Mathf.Rad2Deg);
                    bool hasZone = after.CheckZoning(zones[id], ItemClass.Zone.Unzoned, false);
                    bool accessMatches = after.m_accessSegment == intendedRoads[id];
                    bool fitsGround = Mathf.Abs(after.m_position.y - GroundHeight(after, before.Info)) <= .03f;
                    bool repaired = sameSite && angleMatches && hasZone && accessMatches && fitsGround;
                    if (!repaired)
                    {
                        manager.RelocateBuilding(id, before.m_position, before.m_angle);
                        before.Info.m_buildingAI.CheckRoadAccess(id, ref buildings[id]);
                        Building restored = buildings[id];
                        if (!SameSite(before, restored, .03f) || !AtAngle(restored, before.m_angle * Mathf.Rad2Deg)
                            || restored.m_accessSegment != before.m_accessSegment || !restored.CheckZoning(zones[id], ItemClass.Zone.Unzoned, false))
                            return CommandResult.Fail("Could not verify rollback of the entrance at building " + id
                                + ". After repair: sameSite=" + sameSite + ", angle=" + angleMatches + ", zone=" + hasZone
                                + ", road=" + after.m_accessSegment + ", ground=" + fitsGround + ", heightDelta=" + (after.m_position.y - before.m_position.y)
                                + ". Do not save this session.");
                    }
                    else
                    {
                        if (result[result.Length - 1] != '[') result.Append(',');
                        result.Append(id);
                    }
                    if (outcomes.Length != 0) outcomes.Append(',');
                    outcomes.Append("{\"id\":").Append(id).Append(",\"repaired\":").Append(JsonUtil.Bool(repaired))
                        .Append(",\"sameSite\":").Append(JsonUtil.Bool(sameSite)).Append(",\"angleMatches\":").Append(JsonUtil.Bool(angleMatches))
                        .Append(",\"hasZone\":").Append(JsonUtil.Bool(hasZone)).Append(",\"fitsGround\":").Append(JsonUtil.Bool(fitsGround))
                        .Append(",\"requestedRoad\":").Append(intendedRoads[id])
                        .Append(",\"readbackRoad\":").Append(after.m_accessSegment).Append(",\"heightDelta\":")
                        .Append(JsonUtil.Number(after.m_position.y - before.m_position.y)).Append('}');
                }
            }
            return CommandResult.FromJson(result.Append("],\"outcomes\":[").Append(outcomes).Append("]}").ToString());
        }

        private static bool AtAngle(Building building, float degrees)
        {
            return Mathf.Abs(Mathf.DeltaAngle(degrees, building.m_angle * Mathf.Rad2Deg)) <= .02f;
        }

        internal static float GroundHeight(Building building, BuildingInfo info)
        {
            if ((building.m_flags & Building.Flags.FixedHeight) != 0) return building.m_position.y;
            float minimum, maximum, height, water = -1;
            Vector3 mesh = Building.CalculateMeshPosition(info, building.m_position, building.m_angle, building.Length);
            Building.SampleBuildingHeight(mesh, building.m_angle, building.Width, building.Length, info,
                out minimum, out maximum, out height, ref water);
            return height;
        }

        private static bool SameSite(Building before, Building after, float heightTolerance)
        {
            Vector3 shift = after.m_position - before.m_position;
            return shift.x * shift.x + shift.z * shift.z <= .0001f && Mathf.Abs(shift.y) <= heightTolerance + .001f
                && SameIdentity(before, after);
        }

        internal static bool SameIdentity(Building before, Building after)
        {
            return after.Info == before.Info && after.m_buildIndex == before.m_buildIndex && after.m_citizenUnits == before.m_citizenUnits
                && after.Width == before.Width && after.Length == before.Length;
        }

        internal static CommandResult Check(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || FindRoad == null)
                return CommandResult.Fail("Frontage verification requires the native Nagoya map and road access probe.");
            List<string> requests = JsonUtil.GetObjectArray(body, "buildings");
            if (requests.Count < 1 || requests.Count > 36)
                return CommandResult.Fail("Supply one to 36 native building positions.");
            bool dryRun = JsonUtil.GetBool(body, "dryRun", true);
            bool includeAlternatives = dryRun && JsonUtil.GetBool(body, "includeAlternatives", false);
            Building[] buildings = BuildingManager.instance.m_buildings.m_buffer;
            NetSegment[] roads = NetManager.instance.m_segments.m_buffer;
            var probes = new Dictionary<ushort, ushort>();
            foreach (string request in requests)
            {
                int index = (int)JsonUtil.GetNumber(request, "id", 0);
                if (index < 1 || index >= buildings.Length || probes.ContainsKey((ushort)index))
                    return CommandResult.Fail("Invalid or duplicate building ID.");
                Building building = buildings[index];
                BuildingInfo info = building.Info;
                var expected = new Vector3(JsonUtil.GetNumber(request, "x", float.NaN), building.m_position.y,
                    JsonUtil.GetNumber(request, "z", float.NaN));
                if ((building.m_flags & (Building.Flags.Created | Building.Flags.Deleted)) != Building.Flags.Created || info == null
                    || !(info.m_buildingAI is PrivateBuildingAI) || info.name != JsonUtil.GetString(request, "prefab", "")
                    || !((building.m_position - expected).sqrMagnitude < .01f))
                    return CommandResult.Fail("Native building, use or location differs from the recorded site.");
                ushort road = Probe(building, roads);
                if (!dryRun && (road == 0 || road != (int)JsonUtil.GetNumber(request, "expectedRoad", 0)
                    || (building.m_accessSegment != 0 && building.m_accessSegment != road)))
                    return CommandResult.Fail("The road at the existing entrance differs from the verified candidate.");
                probes.Add((ushort)index, road);
            }
            var result = new StringBuilder("{\"ok\":true,\"dryRun\":").Append(JsonUtil.Bool(dryRun)).Append(",\"buildings\":[");
            bool first = true;
            foreach (var entry in probes)
            {
                ushort id = entry.Key;
                Building before = buildings[id];
                if (!dryRun && before.m_accessSegment == 0)
                    before.Info.m_buildingAI.CheckRoadAccess(id, ref buildings[id]);
                Building after = buildings[id];
                bool same = after.m_position == before.m_position && after.m_angle == before.m_angle && after.Info == before.Info
                    && after.m_buildIndex == before.m_buildIndex && after.m_citizenUnits == before.m_citizenUnits;
                if (!first) result.Append(',');
                result.Append("{\"id\":").Append(id).Append(",\"candidateRoad\":").Append(entry.Value)
                    .Append(",\"beforeAccess\":").Append(before.m_accessSegment).Append(",\"afterAccess\":").Append(after.m_accessSegment)
                    .Append(",\"identityAndSitePreserved\":").Append(JsonUtil.Bool(same));
                if (includeAlternatives)
                {
                    result.Append(",\"orientationProbes\":[");
                    bool square = before.Width == before.Length;
                    int step = square ? 90 : 180;
                    for (int degrees = step; degrees < 360; degrees += step)
                    {
                        Building hypothetical = before;
                        hypothetical.m_angle += degrees * Mathf.Deg2Rad;
                        if (degrees != step) result.Append(',');
                        result.Append("{\"rotationDegrees\":").Append(degrees)
                            .Append(",\"candidateRoad\":").Append(Probe(hypothetical, roads)).Append('}');
                    }
                    result.Append(']');
                }
                result.Append('}');
                first = false;
            }
            return CommandResult.FromJson(result.Append("]}").ToString());
        }
    }
}
