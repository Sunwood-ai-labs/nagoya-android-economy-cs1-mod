using System.Collections.Generic;

namespace SkylinesAgentBridge
{
    internal static class NagoyaRoadDirections
    {
        private const string SourceMap = "Nagoya-Real-Citywide-CityBatch-20261121-14";

        internal static CommandResult AlignSurveyedOneWays(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || NagoyaMapJob.RequestedMap != SourceMap
                || SimulationManager.instance.m_metaData.m_updateMode != SimulationManager.UpdateMode.LoadMap)
                return CommandResult.Fail("Open the verified Chita checkpoint in the editor to align its surveyed road directions.");

            var requests = JsonUtil.GetObjectArray(body, "segments");
            if (requests.Count == 0 || requests.Count > 512)
                return CommandResult.Fail("Supply between 1 and 512 surveyed road sections.");

            NetManager net = NetManager.instance;
            var requestedIds = new HashSet<ushort>();
            var changes = new List<ushort>();
            foreach (string request in requests)
            {
                float rawId = JsonUtil.GetNumber(request, "id", 0f);
                if (!(rawId >= 1 && rawId < net.m_segments.m_buffer.Length) || rawId != (ushort)rawId
                    || !requestedIds.Add((ushort)rawId))
                    return CommandResult.Fail("Invalid or duplicate road section ID.");
                ushort id = (ushort)rawId;
                NetSegment road = net.m_segments.m_buffer[id];
                NetInfo info = road.Info;
                if ((road.m_flags & (NetSegment.Flags.Created | NetSegment.Flags.Deleted)) != NetSegment.Flags.Created
                    || info == null || info.m_class == null || info.m_class.m_service != ItemClass.Service.Road
                    || info.name != JsonUtil.GetString(request, "prefab", "")
                    || road.m_startNode != JsonUtil.GetNumber(request, "startNode", 0f)
                    || road.m_endNode != JsonUtil.GetNumber(request, "endNode", 0f))
                    return CommandResult.Fail("The surveyed road, prefab or endpoints have changed: " + id);
                bool forward, backward;
                GameState.ReadCarDirections(info, road.m_flags, out forward, out backward);
                if (forward == backward)
                    return CommandResult.Fail("The surveyed section does not have a single car direction: " + id);
                string desired = JsonUtil.GetString(request, "direction", "");
                if (desired != "start-to-end" && desired != "end-to-start")
                    return CommandResult.Fail("State the surveyed physical direction of each road.");
                if (forward != (desired == "start-to-end")) changes.Add(id);
            }

            bool dryRun = JsonUtil.GetBool(body, "dryRun", true);
            if (!dryRun)
            {
                foreach (ushort id in changes)
                    net.m_segments.m_buffer[id].m_flags ^= NetSegment.Flags.Invert;
                var nodes = new HashSet<ushort>();
                foreach (ushort id in changes)
                {
                    net.m_segments.m_buffer[id].UpdateLanes(id, false);
                    net.UpdateSegment(id);
                    nodes.Add(net.m_segments.m_buffer[id].m_startNode);
                    nodes.Add(net.m_segments.m_buffer[id].m_endNode);
                }
                foreach (ushort node in nodes) net.UpdateNode(node);
            }
            return CommandResult.FromJson("{\"ok\":true,\"dryRun\":" + JsonUtil.Bool(dryRun)
                + ",\"reviewed\":" + requestedIds.Count + ",\"directionChanges\":" + changes.Count + "}");
        }
    }
}
