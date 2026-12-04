using System;
using ColossalFramework.Math;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaZonedBuilding
    {
        internal static CommandResult Place(string body)
        {
            string name = JsonUtil.GetString(body, "buildingPrefab", "");
            string zoneName = JsonUtil.GetString(body, "zone", "");
            ItemClass.Zone zone;
            try { zone = (ItemClass.Zone)Enum.Parse(typeof(ItemClass.Zone), zoneName); }
            catch (ArgumentException) { return CommandResult.Fail("Invalid zone name."); }
            if (zone == ItemClass.Zone.Unzoned || !Enum.IsDefined(typeof(ItemClass.Zone), zone))
                return CommandResult.Fail("A growable requires a valid assigned zone.");
            BuildingInfo prefab = PrefabCollection<BuildingInfo>.FindLoaded(name);
            if (prefab == null || AssetPolicy.IsBlockedBuildingPrefab(prefab))
                return CommandResult.Fail("The requested building prefab is unavailable.");
            int width = prefab.GetWidth(), depth = prefab.GetLength();
            if (width < 1 || width > 4 || depth < 1 || depth > 4)
                return CommandResult.Fail("The prefab footprint is outside the 1–4 cell zone size.");

            var requested = new Vector3(JsonUtil.GetNumber(body, "x", float.NaN), 0,
                JsonUtil.GetNumber(body, "z", float.NaN));
            if (float.IsNaN(requested.x) || float.IsNaN(requested.z)
                || Mathf.Abs(requested.x) > 8640 || Mathf.Abs(requested.z) > 8640)
                return CommandResult.Fail("Requested lot is outside the map.");

            var zoning = ZoneManager.instance;
            int selectedBlock = (int)JsonUtil.GetNumber(body, "zoneBlockId", 0);
            if (selectedBlock < 0 || selectedBlock >= zoning.m_blocks.m_buffer.Length)
                return CommandResult.Fail("Zone block is outside the native block buffer.");
            int firstBlock = selectedBlock == 0 ? 1 : selectedBlock;
            int endBlock = selectedBlock == 0 ? zoning.m_blocks.m_buffer.Length : selectedBlock + 1;
            var best = new Vector3();
            float bestAngle = 0;
            float distance = 42 * 42;
            ushort chosenBlock = 0;
            int chosenRow = 0;
            for (int id = firstBlock; id < endBlock; id++)
            {
                ZoneBlock block = zoning.m_blocks.m_buffer[id];
                var offset = block.m_position - requested;
                offset.y = 0;
                if ((block.m_flags & ZoneBlock.FLAG_CREATED) == 0 || offset.sqrMagnitude > 80 * 80)
                    continue;
                var across = new Vector3(Mathf.Cos(block.m_angle), 0, Mathf.Sin(block.m_angle)) * 8;
                var along = new Vector3(across.z, 0, -across.x);
                for (int row = 0; row + width <= block.RowCount; row++)
                {
                    if (!Available(block, row, width, depth, zone))
                        continue;
                    Vector3 center = block.m_position + across * ((depth - 1) * .5f - 3.5f)
                        + along * (row + (width - 1) * .5f - 3.5f);
                    offset = center - requested;
                    offset.y = 0;
                    if (offset.sqrMagnitude >= distance)
                        continue;
                    float angle = block.m_angle + Mathf.PI * .5f;
                    for (int direction = 0; direction < 4; direction++, angle += Mathf.PI * .5f)
                    {
                        int blocked;
                        if (!zoning.CheckSpace(center, angle, width, depth, out blocked))
                            continue;
                        distance = offset.sqrMagnitude;
                        chosenBlock = (ushort)id;
                        chosenRow = row;
                        best = center;
                        bestAngle = angle;
                        break;
                    }
                }
            }
            if (chosenBlock == 0)
                return CommandResult.Fail("No free road-facing zone cells for this prefab within 42 m.");
            bool dryRun = JsonUtil.GetBool(body, "dryRun", false);
            ushort building = 0;
            if (!dryRun)
            {
                var sim = SimulationManager.instance;
                Randomizer randomizer = sim.m_randomizer;
                if (!BuildingManager.instance.CreateBuilding(out building, ref randomizer, prefab,
                    best, bestAngle, depth, sim.m_currentBuildIndex))
                    return CommandResult.Fail("Native building allocation failed.");
                sim.m_randomizer = randomizer;
                sim.m_currentBuildIndex++;
                for (int row = chosenRow; row < chosenRow + width; row++)
                    for (int col = 0; col < depth; col++)
                        zoning.m_blocks.m_buffer[chosenBlock].SetZone(col, row, zone);
                zoning.m_blocks.m_buffer[chosenBlock].RefreshZoning(chosenBlock);
                zoning.UpdateBlock(chosenBlock);
            }
            return CommandResult.FromJson("{\"ok\":true,\"dryRun\":" + JsonUtil.Bool(dryRun)
                + ",\"buildingId\":" + building + ",\"buildingPrefab\":\"" + JsonUtil.Escape(name)
                + "\",\"zone\":\"" + zone + "\",\"block\":" + chosenBlock
                + ",\"assignedCells\":" + (width * depth) + ",\"x\":" + JsonUtil.Number(best.x)
                + ",\"y\":" + JsonUtil.Number(best.y) + ",\"z\":" + JsonUtil.Number(best.z) + "}");
        }

        private static bool Available(ZoneBlock block, int startRow, int width, int depth, ItemClass.Zone zone)
        {
            for (int row = startRow; row < startRow + width; row++)
            {
                for (int col = 0; col < depth; col++)
                {
                    ulong bit = 1UL << (row * 8 + col);
                    ItemClass.Zone current = block.GetZone(col, row);
                    if ((block.m_valid & bit) == 0 || ((block.m_shared | block.m_occupied1 | block.m_occupied2) & bit) != 0
                        || (current != ItemClass.Zone.Unzoned && current != zone))
                        return false;
                }
            }
            return true;
        }

        internal static CommandResult RelocateFrontageLot(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap)
                return CommandResult.Fail("Frontage relocation needs the verified Nagoya map.");
            BuildingManager manager = BuildingManager.instance;
            NetSegment[] roads = NetManager.instance.m_segments.m_buffer;
            Building[] buildings = manager.m_buildings.m_buffer;
            int id = (int)JsonUtil.GetNumber(body, "id", 0f);
            int road = (int)JsonUtil.GetNumber(body, "expectedRoad", 0f);
            if (id < 1 || id >= buildings.Length || road < 1 || road >= roads.Length)
                return CommandResult.Fail("Building or road ID is outside the buffer.");
            Building before = buildings[id];
            BuildingInfo info = before.Info;
            NetSegment frontage = roads[road];
            Vector3 expected = ReadLotPoint(body, "from");
            Vector3 request = ReadLotPoint(body, "site");
            request.y = before.m_position.y;
            string zoneName = JsonUtil.GetString(body, "zone", "");
            ItemClass.Zone zone;
            try { zone = (ItemClass.Zone)Enum.Parse(typeof(ItemClass.Zone), zoneName); }
            catch (ArgumentException) { return CommandResult.Fail("Invalid source zone name."); }
            if ((before.m_flags & (Building.Flags.Created | Building.Flags.Deleted | Building.Flags.Collapsed)) != Building.Flags.Created
                || info == null || !(info.m_buildingAI is PrivateBuildingAI) || info.name != JsonUtil.GetString(body, "prefab", "")
                || before.m_parentBuilding != 0 || before.m_subBuilding != 0 || before.Width != 1 || before.Length != 1
                || !(Vector3.Distance(before.m_position, expected) <= .031f && Vector3.Distance(before.m_position, request) <= 12f)
                || (before.m_accessSegment != 0 && before.m_accessSegment != road)
                || zone == ItemClass.Zone.Unzoned || !Enum.IsDefined(typeof(ItemClass.Zone), zone))
                return CommandResult.Fail("Expected a surveyed one-cell building and a nearby replacement site.");
            if (Mathf.Abs(Mathf.DeltaAngle(JsonUtil.GetNumber(body, "fromAngle", float.NaN), before.m_angle * Mathf.Rad2Deg)) > .02f
                || float.IsNaN(JsonUtil.GetNumber(body, "fromAngle", float.NaN)))
                return CommandResult.Fail("The building orientation changed after survey.");
            if ((frontage.m_flags & NetSegment.Flags.Created) == 0 || frontage.Info == null
                || !NagoyaCustomArterial.IsSurveyedGroundStreet(frontage.Info.name))
                return CommandResult.Fail("Expected the surveyed ground street.");

            var zoning = ZoneManager.instance;
            ZoneBlock[] blocks = zoning.m_blocks.m_buffer;
            ushort[] frontageBlocks = {frontage.m_blockStartLeft, frontage.m_blockEndLeft,
                frontage.m_blockStartRight, frontage.m_blockEndRight};
            float distance = 16f;
            ushort selected = 0;
            int selectedRow = 0;
            Building site = before;
            var roadHits = new ulong[(roads.Length + 63) / 64];
            var buildingHits = new ulong[(buildings.Length + 63) / 64];
            foreach (ushort blockId in frontageBlocks)
            {
                if (blockId == 0 || (blocks[blockId].m_flags & ZoneBlock.FLAG_CREATED) == 0) continue;
                ZoneBlock block = blocks[blockId];
                var across = new Vector3(Mathf.Cos(block.m_angle), 0, Mathf.Sin(block.m_angle)) * 8;
                var along = new Vector3(across.z, 0, -across.x);
                for (int row = 0; row < block.RowCount; row++)
                {
                    if (!Available(block, row, 1, 1, zone)) continue;
                    var center = block.m_position - across * 3.5f + along * (row - 3.5f);
                    Vector3 offset = center - request;
                    offset.y = 0f;
                    if (offset.sqrMagnitude >= distance) continue;
                    for (int side = 0; side < 4; ++side)
                    {
                        Building candidate = before;
                        candidate.m_position = center;
                        candidate.m_angle = block.m_angle + side * Mathf.PI * .5f;
                        candidate.m_position.y = NagoyaBuildingFrontage.GroundHeight(candidate, info);
                        if (NagoyaBuildingFrontage.Probe(candidate, roads) != road) continue;
                        Array.Clear(roadHits, 0, roadHits.Length);
                        Array.Clear(buildingHits, 0, buildingHits.Length);
                        if (BuildingTool.CheckSpace(info, info.m_placementMode, (ushort)id, candidate.m_position,
                            candidate.m_position.y, candidate.m_position.y + Mathf.Max(1f, info.m_collisionHeight),
                            candidate.m_angle, 1, 1, true, roadHits, buildingHits) != ToolBase.ToolErrors.None) continue;
                        selected = blockId;
                        selectedRow = row;
                        distance = offset.sqrMagnitude;
                        site = candidate;
                        break;
                    }
                }
            }
            if (selected == 0)
                return CommandResult.Fail("No collision-free front cell on the expected street within four game metres of the surveyed site.");

            bool dryRun = JsonUtil.GetBool(body, "dryRun", true);
            if (!dryRun)
            {
                Vector3 verified = ReadLotPoint(body, "verifiedCell");
                if (selected != JsonUtil.GetNumber(body, "verifiedBlock", 0f) || selectedRow != JsonUtil.GetNumber(body, "verifiedRow", -1f)
                    || !(Vector3.Distance(site.m_position, verified) <= .031f))
                    return CommandResult.Fail("The front cell differs from the dry-run receipt.");
                ItemClass.Zone originalZone = blocks[selected].GetZone(0, selectedRow);
                blocks[selected].SetZone(0, selectedRow, zone);
                blocks[selected].RefreshZoning(selected);
                manager.RelocateBuilding((ushort)id, site.m_position, site.m_angle);
                info.m_buildingAI.CheckRoadAccess((ushort)id, ref buildings[id]);
                Building after = buildings[id];
                if (!NagoyaBuildingFrontage.SameIdentity(before, after) || after.m_accessSegment != road
                    || !after.CheckZoning(zone, ItemClass.Zone.Unzoned, false)
                    || Vector3.Distance(after.m_position, site.m_position) > .031f)
                {
                    blocks[selected].SetZone(0, selectedRow, originalZone);
                    blocks[selected].RefreshZoning(selected);
                    manager.RelocateBuilding((ushort)id, before.m_position, before.m_angle);
                    info.m_buildingAI.CheckRoadAccess((ushort)id, ref buildings[id]);
                    zoning.UpdateBlock(selected);
                    return CommandResult.Fail("Native lot verification failed. Reopen the source map before further edits.");
                }
                zoning.UpdateBlock(selected);
                site = after;
            }
            Vector3 entrance = site.CalculateSidewalkPosition(0, 4);
            return CommandResult.FromJson("{\"ok\":true,\"id\":" + id + ",\"dryRun\":" + JsonUtil.Bool(dryRun)
                + ",\"block\":" + selected + ",\"row\":" + selectedRow + ",\"road\":" + road
                + ",\"angleDegrees\":" + JsonUtil.Number(site.m_angle * Mathf.Rad2Deg)
                + ",\"position\":" + LotPointJson(site.m_position) + ",\"entrance\":" + LotPointJson(entrance) + "}");
        }

        private static Vector3 ReadLotPoint(string body, string key)
        {
            return new Vector3(JsonUtil.GetPointNumber(body, key, "x", float.NaN),
                JsonUtil.GetPointNumber(body, key, "y", float.NaN), JsonUtil.GetPointNumber(body, key, "z", float.NaN));
        }

        private static string LotPointJson(Vector3 point)
        {
            return "{\"x\":" + JsonUtil.Number(point.x) + ",\"y\":" + JsonUtil.Number(point.y)
                + ",\"z\":" + JsonUtil.Number(point.z) + "}";
        }
    }
}
