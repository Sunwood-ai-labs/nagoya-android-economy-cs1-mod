using ColossalFramework.Math;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaOdakaDeparture
    {
        private const string SourceMap = "Nagoya-Real-Citywide-CityBatch-20261121-18";
        private const ushort ForkRoad = 25852, ForkStart = 7842, ForkEnd = 5102;
        private const ushort BridgeStart = 10191, BridgeEnd = 24073, Merge = 21148, Outlet = 6261;
        private static readonly ushort[] Bridges = { 21540, 5803, 5050 };
        private static readonly ushort[] Merges = { 2493, 3639, 10121, 22210 };

        private sealed class Leg
        {
            internal ushort Node;
            internal Vector3 End, StartTangent, EndTangent;
            internal NetInfo Profile;
            internal bool Invert;
        }

        internal static CommandResult Build(string body)
        {
            var sim = SimulationManager.instance;
            if (!NagoyaMapJob.CanEditNativeMap || NagoyaMapJob.RequestedMap != SourceMap
                || sim.m_metaData.m_updateMode != SimulationManager.UpdateMode.LoadMap || !sim.SimulationPaused)
                return CommandResult.Fail("Open and pause the surveyed -18 map editor.");
            NetManager net = NetManager.instance;
            if (!Matches(net, ForkRoad, ForkStart, ForkEnd, "Medium Road")
                || !Matches(net, 5803, BridgeStart, BridgeEnd, "Basic Road") || !Matches(net, 21540, 27871, BridgeStart, "Highway")
                || !Matches(net, 5050, BridgeEnd, 13064, "Highway") || !Matches(net, 2493, 11537, Merge, "Highway")
                || !Matches(net, 3639, Merge, 27983, "Highway") || !Matches(net, 10121, 11986, Outlet, "Highway")
                || !Matches(net, 22210, Outlet, 10455, "Highway"))
                return CommandResult.Fail("The surveyed stock road junctions changed.");
            NetNode[] nodes = net.m_nodes.m_buffer;
            if (nodes[BridgeStart].CountSegments() != 2 || nodes[BridgeEnd].CountSegments() != 2
                || nodes[Merge].CountSegments() != 2 || nodes[Outlet].CountSegments() != 2)
                return CommandResult.Fail("An unexpected road already joins the surveyed nodes.");
            var changed = new HashSet<ushort>(Bridges);
            changed.UnionWith(Merges);
            changed.Add(ForkRoad);
            foreach (Building lot in BuildingManager.instance.m_buildings.m_buffer)
                if ((lot.m_flags & Building.Flags.Created) != 0 && changed.Contains(lot.m_accessSegment))
                    return CommandResult.Fail("A native building uses one of the roads being refitted.");

            Vector3 fork = NagoyaOdakaArrival.Point(body, "fork");
            float bridgeY = JsonUtil.GetNumber(body, "bridgeY", float.NaN);
            if (!((fork - new Vector3(717.008f, 147.846f, -3879.667f)).sqrMagnitude < .04f)
                || !(bridgeY >= 151.9f && bridgeY <= 153.1f) || NagoyaOdakaArrival.NearUnboundNode(net, fork))
                return CommandResult.Fail("The measured split or deck position differs.");
            var legs = ReadLegs(body, net, fork);
            if (legs == null || net.m_segmentCount + legs.Count + 2 >= net.m_segments.m_buffer.Length
                || net.m_nodeCount + legs.Count + 1 >= nodes.Length)
                return CommandResult.Fail("The surveyed paths or network capacity differ.");
            NetInfo street = PrefabCollection<NetInfo>.FindLoaded(NagoyaCustomArterial.MainStreetName);
            NetInfo bridge = PrefabCollection<NetInfo>.FindLoaded(NagoyaCustomArterial.OdakaTrunkElevatedName);
            NetInfo trunk = PrefabCollection<NetInfo>.FindLoaded(NagoyaCustomArterial.OdakaTrunkName);
            bool bridgeInvert, trunkInvert, streetInvert;
            if (street == null || bridge == null || trunk == null
                || !NagoyaOdakaArrival.LaneFlags(street, false, out streetInvert)
                || !NagoyaOdakaArrival.LaneFlags(bridge, true, out bridgeInvert)
                || !NagoyaOdakaArrival.LaneFlags(trunk, true, out trunkInvert))
                return CommandResult.Fail("The three surveyed refit profiles are unavailable.");
            if (JsonUtil.GetBool(body, "dryRun", true))
                return CommandResult.FromJson("{\"ok\":true,\"dryRun\":true,\"plannedSegments\":" + legs.Count + "}");

            var built = new List<ushort>();
            try
            {
                ushort junction;
                List<ushort> halves = SplitFork(net, sim, fork, street, out junction);
                foreach (ushort id in Bridges) Refit(net, id, bridge, bridgeInvert, ref sim.m_randomizer);
                foreach (ushort id in Merges) Refit(net, id, trunk, trunkInvert, ref sim.m_randomizer);
                foreach (ushort id in new[] { BridgeStart, BridgeEnd })
                {
                    Vector3 raised = nodes[id].m_position;
                    raised.y = bridgeY;
                    net.MoveNode(id, raised);
                }
                foreach (Leg leg in legs)
                    if (leg.Node != 0) net.MoveNode(leg.Node, leg.End);
                ushort from = junction;
                foreach (Leg leg in legs)
                {
                    ushort to = leg.Node;
                    if (to == 0 && !net.CreateNode(out to, ref sim.m_randomizer, leg.Profile, leg.End, sim.m_currentBuildIndex++))
                        throw new InvalidOperationException("Native road-node allocation failed.");
                    if ((nodes[from].m_position - nodes[to].m_position).sqrMagnitude < 6.25f)
                        throw new InvalidOperationException("The split leaves an unbuildably short road.");
                    ushort newId;
                    if (!net.CreateSegment(out newId, ref sim.m_randomizer, leg.Profile, from, to,
                        leg.StartTangent, leg.EndTangent, sim.m_currentBuildIndex, sim.m_currentBuildIndex, leg.Invert))
                        throw new InvalidOperationException("Native road allocation failed.");
                    built.Add(newId);
                    sim.m_currentBuildIndex += 2u;
                    from = to;
                }
                return CommandResult.FromJson("{\"ok\":true,\"dryRun\":false,\"fork\":" + junction
                    + ",\"forkRoads\":[" + NagoyaOdakaArrival.Ids(halves) + "],\"segmentIds\":["
                    + NagoyaOdakaArrival.Ids(built) + "]}");
            }
            catch (Exception error)
            {
                return CommandResult.Fail("The unsaved construction trial was interrupted. Reload -18: " + error.GetBaseException().Message);
            }
        }

        private static List<Leg> ReadLegs(string body, NetManager net, Vector3 start)
        {
            var requests = JsonUtil.GetObjectArray(body, "legs");
            if (requests.Count != 10) return null;
            var legs = new List<Leg>();
            for (int i = 0; i < requests.Count; i++)
            {
                string request = requests[i];
                string profile = JsonUtil.GetString(request, "profile", "");
                if (profile != (i == requests.Count - 1 ? NagoyaCustomArterial.OdakaRampName : NagoyaCustomArterial.ChitaHighwayName))
                    return null;
                NetInfo asset = PrefabCollection<NetInfo>.FindLoaded(profile);
                bool invert;
                if (asset == null || !NagoyaOdakaArrival.LaneFlags(asset, true, out invert)) return null;
                Vector3 end = NagoyaOdakaArrival.Point(request, "end");
                ushort node = (ushort)JsonUtil.GetNumber(request, "node", 0);
                int expected = i == requests.Count - 1 ? Outlet : i == requests.Count - 2 ? Merge : 0;
                if (node != expected || !(end.x >= 624 && end.x <= 718 && end.y >= 146 && end.y <= 152
                    && end.z >= -3912 && end.z <= -3875)) return null;
                if (node == 0 ? NagoyaOdakaArrival.NearUnboundNode(net, end)
                    : (end - (net.m_nodes.m_buffer[node].m_position - new Vector3(0, node == Merge ? 1.25f : .65f, 0))).sqrMagnitude > .0004f)
                    return null;
                Vector3 chord = end - start;
                chord.y = 0;
                if (!(chord.magnitude >= 2.5f && chord.magnitude <= 14f
                    && Math.Abs(end.y - start.y) / chord.magnitude <= .14f)) return null;
                Vector3 outgoing = NagoyaOdakaArrival.Tangent(request, "startTangent", chord);
                Vector3 incoming = NagoyaOdakaArrival.Tangent(request, "endTangent", -chord);
                if (outgoing == Vector3.zero || incoming == Vector3.zero) return null;
                legs.Add(new Leg { Node = node, End = end, StartTangent = outgoing, EndTangent = incoming, Profile = asset, Invert = invert });
                start = end;
            }
            return legs;
        }

        private static bool Matches(NetManager net, ushort id, ushort from, ushort to, string profile)
        {
            NetSegment segment = net.m_segments.m_buffer[id];
            return (segment.m_flags & NetSegment.Flags.Created) != 0 && segment.Info != null && segment.Info.name == profile
                && segment.m_startNode == from && segment.m_endNode == to;
        }

        private static List<ushort> SplitFork(NetManager net, SimulationManager sim, Vector3 fork, NetInfo street, out ushort node)
        {
            NetSegment source = net.m_segments.m_buffer[ForkRoad];
            Vector3 axis = net.m_nodes.m_buffer[ForkEnd].m_position - net.m_nodes.m_buffer[ForkStart].m_position;
            axis.y = 0;
            axis.Normalize();
            if (!net.CreateNode(out node, ref sim.m_randomizer, street, fork, sim.m_currentBuildIndex++))
                throw new InvalidOperationException("Native fork node allocation failed.");
            ushort first = 0, second = 0;
            try
            {
                if (!net.CreateSegment(out first, ref sim.m_randomizer, street, ForkStart, node,
                    source.m_startDirection, -axis, sim.m_currentBuildIndex, sim.m_currentBuildIndex, false))
                    throw new InvalidOperationException("The west half of the fork could not be allocated.");
                sim.m_currentBuildIndex += 2u;
                if (!net.CreateSegment(out second, ref sim.m_randomizer, street, node, ForkEnd,
                    axis, source.m_endDirection, sim.m_currentBuildIndex, sim.m_currentBuildIndex, false))
                    throw new InvalidOperationException("The east half of the fork could not be allocated.");
                sim.m_currentBuildIndex += 2u;
            }
            catch
            {
                if (second != 0) net.ReleaseSegment(second, false);
                if (first != 0) net.ReleaseSegment(first, false);
                net.ReleaseNode(node);
                throw;
            }
            net.ReleaseSegment(ForkRoad, false);
            return new List<ushort> { first, second };
        }

        private static void Refit(NetManager net, ushort id, NetInfo asset, bool invert, ref Randomizer random)
        {
            NetSegment[] segments = net.m_segments.m_buffer;
            NetSegment s = segments[id];
            if (s.Info.m_lanes.Length != asset.m_lanes.Length)
            {
                uint newLanes;
                if (!net.CreateLanes(out newLanes, ref random, id, asset.m_lanes.Length))
                {
                    if (newLanes != 0) net.ReleaseLanes(newLanes);
                    throw new InvalidOperationException("Native lanes could not be allocated.");
                }
                net.ReleaseLanes(s.m_lanes);
                s.m_lanes = newLanes;
            }
            s.m_infoIndex = (ushort)asset.m_prefabDataIndex;
            if (invert) s.m_flags |= NetSegment.Flags.Invert;
            else s.m_flags &= ~NetSegment.Flags.Invert;
            segments[id] = s;
            segments[id].UpdateLanes(id, false);
            net.UpdateSegment(id);
            net.UpdateNode(s.m_startNode);
            net.UpdateNode(s.m_endNode);
        }
    }
}
