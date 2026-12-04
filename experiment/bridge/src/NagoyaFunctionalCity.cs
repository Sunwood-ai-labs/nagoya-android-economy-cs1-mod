using System;
using System.Collections.Generic;
using System.Text;
using ColossalFramework;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaFunctionalCity
    {
        internal static CommandResult Presentation(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap) return CommandResult.Fail("Open the verified playable Nagoya map first.");
            bool overlay = JsonUtil.GetBool(body, "transport", false);
            AgentBridgeNotifier.SetVisible(JsonUtil.GetBool(body, "showConsole", false));
            InfoManager.instance.SetCurrentMode(overlay ? InfoManager.InfoMode.Transport : InfoManager.InfoMode.None, InfoManager.SubInfoMode.Default);
            return CommandResult.FromJson("{\"ok\":true,\"transport\":" + JsonUtil.Bool(overlay) + "}");
        }
        internal static CommandResult RenameMetro(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap) return CommandResult.Fail("Open the verified playable Nagoya map first.");
            string name = JsonUtil.GetString(body, "name", "");
            int index = (int)JsonUtil.GetNumber(body, "lineId", 0);
            var manager = TransportManager.instance;
            if (name.Length == 0 || name.Length > 64 || index < 1 || index >= manager.m_lines.m_buffer.Length)
                return CommandResult.Fail("Specify an existing metro line and its name.");
            ushort id = (ushort)index;
            var line = manager.m_lines.m_buffer[id];
            if ((line.m_flags & TransportLine.Flags.Created) == 0 || line.Info.m_transportType != TransportInfo.TransportType.Metro)
                return CommandResult.Fail("The line identity differs.");
            var task = manager.SetLineName(id, name);
            for (int step = 0; step < 8 && task.MoveNext(); step++) { }
            string actual = manager.GetLineName(id);
            return actual == name ? CommandResult.FromJson("{\"ok\":true,\"name\":\"" + JsonUtil.Escape(actual) + "\"}")
                : CommandResult.Fail("The name did not persist.");
        }

        internal static CommandResult UtilityNodeTimestamps(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap) return CommandResult.Fail("Open the verified playable Nagoya map first.");
            var sim = SimulationManager.instance;
            uint frame = sim.m_currentFrameIndex;
            uint completedWindow = frame & ~255u;
            uint timestamp = completedWindow > 0 ? completedWindow - 1 : 0;
            bool repair = JsonUtil.GetBool(body, "repair", false);
            var nodes = NetManager.instance.m_nodes.m_buffer;
            int water = 0, power = 0, fixedWater = 0, fixedPower = 0;
            uint max = 0;
            for (int id = 1; id < nodes.Length; id++)
            {
                NetNode node = nodes[id];
                if ((node.m_flags & (NetNode.Flags.Created | NetNode.Flags.Deleted | NetNode.Flags.Original)) != NetNode.Flags.Created)
                    continue;
                NetInfo info = node.Info;
                if (info == null || (info.name != "Water Pipe" && info.name != "Power Line"))
                    continue;
                if (Mathf.Abs(node.m_position.x) > 2200 || Mathf.Abs(node.m_position.z) > 1550)
                    continue;
                bool isWater = info.name == "Water Pipe";
                if (isWater) water++; else power++;
                max = Math.Max(max, node.m_buildIndex);
                if (node.m_buildIndex <= frame) continue;
                if (isWater) fixedWater++; else fixedPower++;
                if (repair) nodes[id].m_buildIndex = timestamp;
            }
            return CommandResult.FromJson("{\"ok\":true,\"simulationFrame\":" + frame +
                ",\"buildCounter\":" + sim.m_currentBuildIndex + ",\"latestUtilityNode\":" + max +
                ",\"waterNodes\":" + water + ",\"powerNodes\":" + power +
                ",\"futureWaterNodes\":" + fixedWater + ",\"futurePowerNodes\":" + fixedPower +
                ",\"repaired\":" + JsonUtil.Bool(repair) + ",\"timestamp\":" + timestamp + "}");
        }
        internal static CommandResult NativeServiceGrid(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap) return CommandResult.Fail("Open the verified playable Nagoya map first.");
            if (JsonUtil.GetBool(body, "refresh", false))
            {
                // Rebuild derived grid indexes from the stock facilities and pipe/power geometry.
                WaterManager.instance.UpdateGrid(-2200, -1550, 1800, 850);
                ElectricityManager.instance.UpdateGrid(-2200, -1550, 1800, 850);
            }
            object data = DistrictManager.instance.m_districts.m_buffer[0].m_productionData;
            var result = new StringBuilder("{\"ok\":true");
            foreach (var field in data.GetType().GetFields(System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance))
            {
                if (field.Name.IndexOf("water", StringComparison.OrdinalIgnoreCase) < 0 &&
                    field.Name.IndexOf("sewage", StringComparison.OrdinalIgnoreCase) < 0 &&
                    field.Name.IndexOf("electricity", StringComparison.OrdinalIgnoreCase) < 0) continue;
                object value = field.GetValue(data);
                if (!(value is int || value is uint || value is long || value is ulong)) continue;
                result.Append(",\"").Append(field.Name).Append("\":").Append(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
            }
            return CommandResult.FromJson(result.Append("}").ToString());
        }
        internal static CommandResult CityBudget(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap) return CommandResult.Fail("Open the verified playable Nagoya map first.");
            var economy = EconomyManager.instance;
            long before = economy.InternalCashAmount;
            int target = (int)JsonUtil.GetNumber(body, "openingCash", 0);
            long credit = 0;
            if (target != 0)
            {
                if (target < 0 || target > 1000000 || before > 0)
                    return CommandResult.Fail("Opening credit is only for a city with depleted funds, capped at 1,000,000.");
                credit = target * 100L - before;
                if (credit > Int32.MaxValue)
                    return CommandResult.Fail("Opening credit is outside the supported range.");
                economy.AddResource(EconomyManager.Resource.RewardAmount, (int)credit,
                    ItemClass.Service.None, ItemClass.SubService.None, ItemClass.Level.None);
            }
            return CommandResult.FromJson("{\"ok\":true,\"beforeCents\":" + before +
                ",\"creditedCents\":" + credit + ",\"cashCents\":" + economy.InternalCashAmount + "}");
        }
        internal static CommandResult Inspect(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap)
                return CommandResult.Fail("Open the verified playable Nagoya map first.");
            var requests = JsonUtil.GetObjectArray(body, "buildings");
            if (requests.Count == 0 || requests.Count > 32)
                return CommandResult.Fail("Supply 1 to 32 exact building IDs.");
            bool apply = JsonUtil.GetBool(body, "apply", false);
            var buildings = BuildingManager.instance;
            var buffer = buildings.m_buildings.m_buffer;
            var roads = NetManager.instance.m_segments.m_buffer;
            var result = new StringBuilder("{\"ok\":true,\"buildings\":[");
            bool first = true;
            foreach (string row in requests)
            {
                int index = (int)JsonUtil.GetNumber(row, "id", 0);
                if (index < 1 || index >= buffer.Length)
                    return CommandResult.Fail("Building ID does not exist.");
                ushort id = (ushort)index;
                Building building = buffer[id];
                BuildingInfo info = building.Info;
                if ((building.m_flags & (Building.Flags.Created | Building.Flags.Deleted)) != Building.Flags.Created ||
                    info == null || info.name != JsonUtil.GetString(row, "prefab", "") ||
                    !(info.m_buildingAI is CommonBuildingAI))
                    return CommandResult.Fail("Building identity differs.");
                Vector3 original = building.m_position;
                Vector3 candidate = new Vector3(JsonUtil.GetNumber(row, "x", original.x), original.y,
                    JsonUtil.GetNumber(row, "z", original.z));
                float angle = JsonUtil.GetNumber(row, "angleDegrees", building.m_angle * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                bool moving = Vector3.Distance(original, candidate) > .02f || Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, building.m_angle * Mathf.Rad2Deg)) > .02f;
                if (moving && (info.m_buildingAI is TransportStationAI || Vector3.Distance(original, candidate) > 600))
                    return CommandResult.Fail("Use a local civic relocation. Station networks require a separate survey.");
                var proposed = building;
                proposed.m_position = candidate;
                proposed.m_angle = angle;
                if (moving) proposed.m_position.y = TerrainManager.instance.SampleRawHeightSmoothWithWater(candidate, false, 0);
                ushort road = NagoyaBuildingFrontage.Probe(proposed, roads);
                int expectedRoad = (int)JsonUtil.GetNumber(row, "expectedRoad", 0);
                if (apply)
                {
                    if (moving && (road == 0 || road != expectedRoad))
                        return CommandResult.Fail("The game found a different frontage road.");
                    if (moving) buildings.RelocateBuilding(id, proposed.m_position, proposed.m_angle);
                    string name = JsonUtil.GetString(row, "name", "");
                    if (name.Length > 0 && name.Length <= 64)
                    {
                        var setter = typeof(BuildingManager).GetMethod("SetBuildingName", new[] { typeof(ushort), typeof(string) });
                        var task = setter.Invoke(buildings, new object[] { id, name }) as IEnumerator<bool>;
                        if (task != null)
                            for (int step = 0; step < 8 && task.MoveNext(); step++) { }
                    }
                    buffer[id].Info.m_buildingAI.CheckRoadAccess(id, ref buffer[id]);
                    building = buffer[id];
                }
                bool electricity, water, sewage;
                byte pollution;
                ElectricityManager.instance.CheckElectricity(building.m_position, out electricity);
                WaterManager.instance.CheckWater(building.m_position, out water, out sewage, out pollution);
                if (!first) result.Append(',');
                first = false;
                result.Append("{\"id\":").Append(id).Append(",\"prefab\":\"").Append(JsonUtil.Escape(info.name)).Append("\"");
                result.Append(",\"aiType\":\"").Append(JsonUtil.Escape(info.m_buildingAI.GetType().Name)).Append("\"");
                result.Append(",\"roadProbe\":").Append(road).Append(",\"roadAccess\":").Append(building.m_accessSegment);
                result.Append(",\"sidewalkX\":").Append(JsonUtil.Number(proposed.CalculateSidewalkPosition(0, 4).x));
                result.Append(",\"sidewalkZ\":").Append(JsonUtil.Number(proposed.CalculateSidewalkPosition(0, 4).z));
                result.Append(",\"electricity\":").Append(JsonUtil.Bool(electricity)).Append(",\"water\":").Append(JsonUtil.Bool(water));
                result.Append(",\"sewage\":").Append(JsonUtil.Bool(sewage)).Append(",\"waterPollution\":").Append(pollution);
                result.Append(",\"netNode\":").Append(building.m_netNode);
                result.Append(",\"productionRate\":").Append(building.m_productionRate);
                result.Append(",\"electricityBuffer\":").Append(building.m_electricityBuffer);
                result.Append(",\"waterBuffer\":").Append(building.m_waterBuffer);
                result.Append(",\"sewageBuffer\":").Append(building.m_sewageBuffer);
                result.Append(",\"facilityBufferOne\":").Append(building.m_customBuffer1);
                result.Append(",\"facilityBufferTwo\":").Append(building.m_customBuffer2);
                result.Append(",\"active\":").Append(JsonUtil.Bool((building.m_flags & Building.Flags.Active) != 0));
                result.Append(",\"problems\":\"").Append(JsonUtil.Escape(building.m_problems.IsNone ? "" : building.m_problems.ToString())).Append("\"}");
            }
            uint population = DistrictManager.instance.m_districts.m_buffer[0].m_populationData.m_finalCount;
            result.Append("],\"population\":").Append(population).Append("}");
            return CommandResult.FromJson(result.ToString());
        }
    }
}
