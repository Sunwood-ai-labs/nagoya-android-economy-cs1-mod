using ColossalFramework.Math;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaChitaConnection
    {
        private const string SourceMap = "Nagoya-Real-Citywide-CityBatch-20261121-12";
        private const float SouthEdge = -8640f;
        private static readonly HashSet<int> ApproachSegments = new HashSet<int> {
            16388, 34626, 35755, 11330, 22136, 35249, 18792, 22999, 13275
        };

        private sealed class Route
        {
            public ushort Anchor;
            public bool Outward;
            public bool Invert;
            public Vector3[] Points;
            public NetInfo[] Profiles;
            public ushort EdgeNode;
        }

        internal static CommandResult Build(string body)
        {
            var simulation = SimulationManager.instance;
            if (!NagoyaMapJob.CanEditNativeMap || NagoyaMapJob.RequestedMap != SourceMap
                || simulation.m_metaData.m_updateMode != SimulationManager.UpdateMode.LoadMap)
                return CommandResult.Fail("Open the verified original Nagoya map in the map editor.");
            var net = NetManager.instance;
            var ground = PrefabCollection<NetInfo>.FindLoaded(NagoyaCustomArterial.ChitaHighwayName);
            var elevated = PrefabCollection<NetInfo>.FindLoaded(NagoyaCustomArterial.ChitaElevatedName);
            var boundary = PrefabCollection<NetInfo>.FindLoaded(NagoyaCustomArterial.ChitaOutsideName);
            if (ground == null || elevated == null || boundary == null)
                return CommandResult.Fail("The three surveyed Chita profiles must be registered.");
            if (!NagoyaCustomArterial.AttachOutsideBuilding(PrefabCollection<BuildingInfo>.FindLoaded("Road Connection")))
                return CommandResult.Fail("The native Road Connection transfer building is unavailable.");

            var rawRoutes = JsonUtil.GetObjectArray(body, "routes");
            if (rawRoutes.Count != 2)
                return CommandResult.Fail("Supply both surveyed Chita carriageways together.");
            var routes = new List<Route>();
            var anchors = new HashSet<ushort>();
            var points = new HashSet<Vector2>();
            int total = 0;
            foreach (string raw in rawRoutes)
            {
                Route route = ParseRoute(raw, net, ground, elevated, boundary, points);
                if (route == null || !anchors.Add(route.Anchor))
                    return CommandResult.Fail("Invalid surveyed Chita route, anchor, profile, grade or boundary position.");
                routes.Add(route);
                total += route.Profiles.Length;
            }
            var refits = new List<string>();
            var refitIds = new HashSet<int>();
            foreach (string raw in JsonUtil.GetObjectArray(body, "refits"))
            {
                int id = (int)JsonUtil.GetNumber(raw, "id", 0f);
                if (!ApproachSegments.Contains(id) || !refitIds.Add(id)
                    || JsonUtil.GetNumber(raw, "profile", -1f) != 0f)
                    return CommandResult.Fail("Refits must match the surveyed stock Chita ground-highway segments.");
                refits.Add(raw);
            }
            if (!refitIds.SetEquals(ApproachSegments))
                return CommandResult.Fail("Include both original anchors and the eight surveyed overlaps.");

            string refitPayload = "{\"prefab\":\"" + NagoyaCustomArterial.ChitaHighwayName + "\",\"segments\":["
                + string.Join(",", refits.ToArray()) + "],\"dryRun\":";
            CommandResult check = NagoyaCustomArterial.Refit(refitPayload + "true}", true);
            if (!check.Ok) return check;
            if (net.m_segmentCount + total >= net.m_segments.m_buffer.Length
                || net.m_nodeCount + total >= net.m_nodes.m_buffer.Length)
                return CommandResult.Fail("Native road pool has no capacity for both corridor routes.");
            if (JsonUtil.GetBool(body, "dryRun", true))
                return CommandResult.FromJson("{\"ok\":true,\"dryRun\":true,\"plannedSegments\":" + total
                    + ",\"refitSegments\":" + refits.Count + "}");

            var createdSegments = new List<ushort>();
            var createdNodes = new List<ushort>();
            Randomizer random = simulation.m_randomizer;
            uint buildIndex = simulation.m_currentBuildIndex;
            foreach (Route route in routes)
            {
                if (!Place(route, net, ref random, ref buildIndex, createdSegments, createdNodes))
                {
                    Rollback(net, createdSegments, createdNodes);
                    return CommandResult.Fail("The native network could not allocate the full Chita corridor. New sections were rolled back.");
                }
            }
            simulation.m_randomizer = random;
            simulation.m_currentBuildIndex = buildIndex;
            CommandResult refit = NagoyaCustomArterial.Refit(refitPayload + "false}", true);
            if (!refit.Ok)
            {
                Rollback(net, createdSegments, createdNodes);
                return refit;
            }
            foreach (Route route in routes)
            {
                net.m_nodes.m_buffer[route.EdgeNode].m_flags |= NetNode.Flags.Outside;
                net.UpdateNode(route.EdgeNode);
            }
            return CommandResult.FromJson("{\"ok\":true,\"dryRun\":false,\"refitSegments\":" + refits.Count
                + ",\"placedSegments\":" + createdSegments.Count + ",\"segmentIds\":[" + JoinIds(createdSegments)
                + "],\"nodeIds\":[" + JoinIds(createdNodes) + "],\"outsideNodes\":[" + routes[0].EdgeNode + "," + routes[1].EdgeNode + "]}");
        }

        internal static CommandResult CompletePair(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || NagoyaMapJob.RequestedMap != "Nagoya-Real-Citywide-CityBatch-20261121-13"
                || SimulationManager.instance.m_metaData.m_updateMode != SimulationManager.UpdateMode.LoadMap)
                return CommandResult.Fail("Open the saved Chita construction checkpoint in the map editor.");
            var net = NetManager.instance;
            var buildings = BuildingManager.instance;
            const ushort inbound = 16676;
            const ushort outbound = 29708;
            var road = PrefabCollection<NetInfo>.FindLoaded(NagoyaCustomArterial.ChitaOutsideName);
            var transfer = PrefabCollection<BuildingInfo>.FindLoaded("Road Connection");
            var ai = road == null ? null : road.m_netAI as RoadBaseAI;
            if (ai == null || transfer == null || !NagoyaCustomArterial.AttachOutsideBuilding(transfer))
                return CommandResult.Fail("The native road transfer prefab could not be loaded.");
            NetNode incoming = net.m_nodes.m_buffer[inbound];
            NetNode outgoing = net.m_nodes.m_buffer[outbound];
            if (!MatchesEdge(incoming, road, NetNode.Flags.OneWayIn, -813f)
                || !MatchesEdge(outgoing, road, NetNode.Flags.OneWayOut, -809.351f)
                || incoming.m_building == 0 || buildings.m_buildings.m_buffer[incoming.m_building].Info != transfer)
                return CommandResult.Fail("The two original Chita edge nodes and the inbound facility must still match.");
            bool requestDryRun = JsonUtil.GetBool(body, "dryRun", true);
            bool alreadyPresent = outgoing.m_building != 0;
            if (alreadyPresent && buildings.m_buildings.m_buffer[outgoing.m_building].Info != transfer)
                return CommandResult.Fail("The outbound node has a different building attached.");
            if (!requestDryRun && !alreadyPresent)
            {
                BuildingInfo expected;
                float offset;
                ai.GetNodeBuilding(outbound, ref outgoing, out expected, out offset);
                if (expected != transfer) return CommandResult.Fail("The road AI selected a different transfer facility.");
                float angle = ai.GetNodeBuildingAngle(outbound, ref outgoing) * Mathf.PI * 2f;
                Vector3 at = outgoing.m_position;
                at.y += offset;
                var random = new Randomizer(outbound);
                ushort facility;
                // Stock node allocation checks an 8 m building cell against the adjacent twin terminal.
                // Both surveyed road centerlines are narrower and stay where they intersect the map edge.
                if (!buildings.CreateBuilding(out facility, ref random, transfer, at, angle, 0, outgoing.m_buildIndex + 1))
                    return CommandResult.Fail("The native BuildingManager could not allocate the outbound facility.");
                buildings.m_buildings.m_buffer[facility].m_flags |= Building.Flags.Untouchable | Building.Flags.FixedHeight;
                net.m_nodes.m_buffer[outbound].m_building = facility;
                net.UpdateNode(outbound);
                outgoing.m_building = facility;
            }
            return CommandResult.FromJson("{\"ok\":true,\"dryRun\":" + JsonUtil.Bool(requestDryRun)
                + ",\"alreadyPresent\":" + JsonUtil.Bool(alreadyPresent) + ",\"inboundBuilding\":" + incoming.m_building
                + ",\"outboundBuilding\":" + outgoing.m_building + "}");
        }

        private static bool MatchesEdge(NetNode node, NetInfo info, NetNode.Flags direction, float x)
        {
            var flags = NetNode.Flags.Created | NetNode.Flags.Outside | direction;
            return (node.m_flags & flags) == flags && node.Info == info && node.CountSegments() == 1
                && node.m_position.z == SouthEdge && Math.Abs(node.m_position.x - x) <= .02f;
        }

        private static Route ParseRoute(string raw, NetManager net, NetInfo ground, NetInfo elevated, NetInfo boundary,
            HashSet<Vector2> occupied)
        {
            float id = JsonUtil.GetNumber(raw, "anchorNode", 0f);
            if (!(id == 30350f || id == 5900f)) return null;
            ushort anchor = (ushort)id;
            bool outward = anchor == 30350;
            ushort originId = outward ? (ushort)16388 : (ushort)34626;
            if (JsonUtil.GetBool(raw, "outward", !outward) != outward
                || JsonUtil.GetNumber(raw, "anchorSegment", 0f) != originId) return null;
            NetNode origin = net.m_nodes.m_buffer[anchor];
            NetSegment adjacent = net.m_segments.m_buffer[originId];
            if ((origin.m_flags & NetNode.Flags.Created) == 0 || origin.CountSegments() != 1
                || (adjacent.m_flags & NetSegment.Flags.Created) == 0 || adjacent.Info == null || adjacent.Info.name != "Highway"
                || (outward ? adjacent.m_endNode : adjacent.m_startNode) != anchor) return null;
            var nodes = JsonUtil.GetObjectArray(raw, "nodes");
            if (nodes.Count < 70 || nodes.Count > 320) return null;
            var route = new Route { Anchor = anchor, Outward = outward, Invert = (adjacent.m_flags & NetSegment.Flags.Invert) != 0,
                Points = new Vector3[nodes.Count + 1], Profiles = new NetInfo[nodes.Count] };
            route.Points[0] = origin.m_position;
            for (int i = 0; i < nodes.Count; i++)
            {
                string entry = nodes[i];
                var point = new Vector3(JsonUtil.GetNumber(entry, "x", float.NaN), JsonUtil.GetNumber(entry, "y", float.NaN),
                    JsonUtil.GetNumber(entry, "z", float.NaN));
                float profile = JsonUtil.GetNumber(entry, "profile", -1f);
                bool last = i == nodes.Count - 1;
                if (!(point.x > -1400f && point.x < 550f && point.y > 130f && point.y < 220f
                    && point.z >= SouthEdge && point.z < -3650f) || (profile != 0f && profile != 1f)
                    || (last ? point.z != SouthEdge || profile != 0f : point.z <= SouthEdge + 1f)
                    || !occupied.Add(new Vector2(point.x, point.z))) return null;
                Vector3 delta = point - route.Points[i];
                float length = new Vector2(delta.x, delta.z).magnitude;
                if (!(length >= 3f && length <= 110f && Math.Abs(delta.y) / length <= .19f)) return null;
                route.Points[i + 1] = point;
                route.Profiles[i] = last ? boundary : profile == 0f ? ground : elevated;
            }
            Vector3 edge = route.Points[route.Points.Length - 1];
            if (!(edge.x > -815f && edge.x < -807f)) return null;
            return route;
        }

        private static bool Place(Route route, NetManager net, ref Randomizer random, ref uint buildIndex,
            List<ushort> createdSegments, List<ushort> createdNodes)
        {
            ushort start = route.Anchor;
            for (int i = 0; i < route.Profiles.Length; i++)
            {
                NetInfo info = route.Profiles[i];
                ushort end;
                if (!net.CreateNode(out end, ref random, info, route.Points[i + 1], buildIndex++)) return false;
                createdNodes.Add(end);
                Vector3 directionStart = Tangent(route.Points, i);
                Vector3 directionEnd = -Tangent(route.Points, i + 1);
                ushort segment;
                if (!net.CreateSegment(out segment, ref random, info, route.Outward ? start : end, route.Outward ? end : start,
                    route.Outward ? directionStart : directionEnd, route.Outward ? directionEnd : directionStart,
                    buildIndex, buildIndex, route.Invert)) return false;
                buildIndex += 2u;
                createdSegments.Add(segment);
                start = end;
            }
            route.EdgeNode = start;
            return true;
        }

        private static Vector3 Tangent(Vector3[] points, int i)
        {
            Vector3 direction = points[Math.Min(i + 1, points.Length - 1)] - points[Math.Max(i - 1, 0)];
            direction.y = 0f;
            return direction.normalized;
        }

        private static void Rollback(NetManager net, List<ushort> segments, List<ushort> nodes)
        {
            for (int i = segments.Count - 1; i >= 0; i--) net.ReleaseSegment(segments[i], false);
            for (int i = nodes.Count - 1; i >= 0; i--)
                if ((net.m_nodes.m_buffer[nodes[i]].m_flags & NetNode.Flags.Created) != 0) net.ReleaseNode(nodes[i]);
        }

        private static string JoinIds(List<ushort> ids)
        {
            var output = new StringBuilder();
            foreach (ushort id in ids)
            {
                if (output.Length > 0) output.Append(',');
                output.Append(id);
            }
            return output.ToString();
        }
    }
}
