using System;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaWaterFacility
    {
        internal static CommandResult Place(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap)
                return CommandResult.Fail("Open the verified playable Nagoya game first.");
            string prefab = JsonUtil.GetString(body, "prefab", "");
            if (prefab != "Water Tower" && prefab != "Large Water Tower 01" && prefab != "Eco Inland Water Treatment Plant 01")
                return CommandResult.Fail("Select an approved stock water facility.");
            BuildingInfo info = PrefabCollection<BuildingInfo>.FindLoaded(prefab);
            float x = JsonUtil.GetNumber(body, "x", float.NaN);
            float z = JsonUtil.GetNumber(body, "z", float.NaN);
            float angle = JsonUtil.GetNumber(body, "angleDegrees", float.NaN);
            if (info == null || !(info.m_buildingAI is WaterFacilityAI) || float.IsNaN(x + z + angle)
                || Mathf.Abs(x) > 3000 || Mathf.Abs(z) > 3000 || Mathf.Abs(angle) > 720)
                return CommandResult.Fail("Stock water facility identity or pose differs.");
            var tool = ToolsModifierControl.GetTool<BuildingTool>();
            var method = typeof(BuildingTool).GetMethod("CreateBuilding", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(BuildingInfo).MakeByRefType(), typeof(Vector3), typeof(float), typeof(int), typeof(bool), typeof(bool) }, null);
            if (tool == null || method == null)
                return CommandResult.Fail("Native water building tool signature unavailable.");
            if (JsonUtil.GetBool(body, "dryRun", true))
                return CommandResult.FromJson("{\"ok\":true,\"dryRun\":true}");
            Vector3 pos = new Vector3(x, 0, z);
            pos.y = TerrainManager.instance.SampleRawHeightSmoothWithWater(pos, false, 0);
            ushort id = 0;
            string nativeMessage = "";
            try
            {
                id = (ushort)method.Invoke(tool, new object[] { info, pos, angle * Mathf.Deg2Rad, 0, false, false });
            }
            catch (TargetInvocationException error)
            {
                nativeMessage = error.GetBaseException().Message;
            }
            Building[] buildings = BuildingManager.instance.m_buildings.m_buffer;
            if (id == 0)
            {
                for (int i = 1; i < buildings.Length; i++)
                {
                    var candidate = buildings[i];
                    if ((candidate.m_flags & (Building.Flags.Created | Building.Flags.Deleted)) != Building.Flags.Created
                        || candidate.Info != info || Vector3.SqrMagnitude(candidate.m_position - pos) > .01f) continue;
                    if (id != 0) return CommandResult.Fail("Ambiguous water facility after native build.");
                    id = (ushort)i;
                }
            }
            if (id == 0 || buildings[id].m_netNode == 0)
                return CommandResult.Fail("Native water facility or its internal pipe node is missing. " + nativeMessage);
            ushort node = buildings[id].m_netNode;
            NetManager.instance.m_nodes.m_buffer[node].m_buildIndex = Math.Min(NetManager.instance.m_nodes.m_buffer[node].m_buildIndex, SimulationManager.instance.m_currentFrameIndex);
            var netNode = NetManager.instance.m_nodes.m_buffer[node];
            return CommandResult.FromJson("{\"ok\":true,\"id\":" + id + ",\"pipeNode\":" + node + ",\"node\":{\"x\":"
                + JsonUtil.Number(netNode.m_position.x) + ",\"y\":" + JsonUtil.Number(netNode.m_position.y)
                + ",\"z\":" + JsonUtil.Number(netNode.m_position.z) + "},\"nativeMessage\":\"" + JsonUtil.Escape(nativeMessage) + "\"}");
        }

        internal static CommandResult Link(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap) return CommandResult.Fail("Open the verified playable Nagoya game first.");
            var net = NetManager.instance;
            int start = (int)JsonUtil.GetNumber(body, "startNodeId", 0), end = (int)JsonUtil.GetNumber(body, "endNodeId", 0);
            if (start < 1 || start >= net.m_nodes.m_buffer.Length || end < 1 || end >= net.m_nodes.m_buffer.Length || start == end)
                return CommandResult.Fail("Exact distinct pipe node IDs are required.");
            ushort a = (ushort)start, b = (ushort)end;
            var na = net.m_nodes.m_buffer[a];
            var nb = net.m_nodes.m_buffer[b];
            if ((na.m_flags & NetNode.Flags.Created) == 0 || (nb.m_flags & NetNode.Flags.Created) == 0 ||
                na.Info == null || nb.Info == null || na.Info.m_class.m_service != ItemClass.Service.Water ||
                nb.Info.m_class.m_service != ItemClass.Service.Water)
                return CommandResult.Fail("Expected live water nodes.");
            Vector3 delta = nb.m_position - na.m_position;
            if (delta.magnitude < 6 || delta.magnitude > 145)
                return CommandResult.Fail("Stock utility junctions must be 6–145 m apart.");
            for (int i = 0; i < 8; ++i)
            {
                ushort existing = na.GetSegment(i);
                if (existing != 0 && (net.m_segments.m_buffer[existing].m_startNode == b || net.m_segments.m_buffer[existing].m_endNode == b))
                    return CommandResult.Fail("Pipe nodes are already connected.");
            }
            var info = PrefabCollection<NetInfo>.FindLoaded("Water Pipe");
            if (info == null) return CommandResult.Fail("Stock pipe unavailable.");
            if (JsonUtil.GetBool(body, "dryRun", true)) return CommandResult.FromJson("{\"ok\":true,\"dryRun\":true}");
            var sim = SimulationManager.instance;
            var random = sim.m_randomizer;
            ushort segment;
            delta.y = 0;
            delta.Normalize();
            bool created = net.CreateSegment(out segment, ref random, info, a, b, delta, -delta,
                sim.m_currentBuildIndex, sim.m_currentBuildIndex, false);
            sim.m_randomizer = random;
            if (!created) return CommandResult.Fail("Native pipe creation was rejected.");
            sim.m_currentBuildIndex += 2;
            return CommandResult.FromJson("{\"ok\":true,\"segmentId\":" + segment + ",\"startNodeId\":" + a + ",\"endNodeId\":" + b + "}");
        }
    }
}
