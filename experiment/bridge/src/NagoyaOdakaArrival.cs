using ColossalFramework.Math;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaOdakaArrival
    {
        private const string SourceMap = "Nagoya-Real-Citywide-CityBatch-20261121-17";
        private const ushort Approach = 1468, Tail = 21720, Rise = 20709, North = 23072, Local = 10862;
        private const float DeckY = 150.60f;

        private sealed class Leg
        {
            internal Vector3 End, StartTangent, EndTangent;
            internal NetInfo Profile;
            internal bool Invert;
        }

        internal static CommandResult Build(string body)
        {
            var sim = SimulationManager.instance;
            if (!NagoyaMapJob.CanEditNativeMap || NagoyaMapJob.RequestedMap != SourceMap
                || sim.m_metaData.m_updateMode != SimulationManager.UpdateMode.LoadMap || !sim.SimulationPaused)
                return CommandResult.Fail("Open and pause the verified -17 map editor.");

            NetManager net = NetManager.instance;
            NetNode rise = net.m_nodes.m_buffer[Rise];
            NetNode north = net.m_nodes.m_buffer[North];
            NetNode local = net.m_nodes.m_buffer[Local];
            NetSegment approach = net.m_segments.m_buffer[Approach];
            NetSegment tail = net.m_segments.m_buffer[Tail];
            NetInfo elevated = PrefabCollection<NetInfo>.FindLoaded(NagoyaCustomArterial.OdakaRampElevatedName);
            if (!MatchingNode(rise, body, "rise", 2) || !MatchingNode(north, body, "north", 1)
                || !MatchingNode(local, body, "local", 2)
                || !MatchesRamp(approach, 11101, Rise) || !MatchesRamp(tail, Rise, North)
                || elevated == null || elevated.m_lanes.Length != tail.Info.m_lanes.Length)
                return CommandResult.Fail("A surveyed anchor or existing ramp changed.");

            bool expectedTailInvert;
            if (!LaneFlags(elevated, true, out expectedTailInvert))
                return CommandResult.Fail("The elevated template does not carry one-way car traffic.");
            var requests = JsonUtil.GetObjectArray(body, "legs");
            if (requests.Count < 15 || requests.Count > 100)
                return CommandResult.Fail("Invalid number of segments for the surveyed arrival.");
            if (net.m_segmentCount + requests.Count >= net.m_segments.m_buffer.Length
                || net.m_nodeCount + requests.Count - 1 >= net.m_nodes.m_buffer.Length)
                return CommandResult.Fail("The game cannot allocate the arrival route.");

            Vector3 newNorth = new Vector3(north.m_position.x, DeckY, north.m_position.z);
            var legs = new List<Leg>();
            Vector3 previous = newNorth;
            for (int i = 0; i < requests.Count; i++)
            {
                Leg leg = ParseLeg(requests[i], previous);
                if (leg == null) return CommandResult.Fail("The surveyed shape, road type or grade is invalid at leg " + i);
                if (i + 1 == requests.Count)
                {
                    if ((leg.End - local.m_position).sqrMagnitude > .0004f)
                        return CommandResult.Fail("The last section does not end at the original local road junction.");
                    leg.End = local.m_position;
                }
                else if (NearUnboundNode(net, leg.End))
                    return CommandResult.Fail("A new waypoint overlaps an existing node at leg " + i);
                legs.Add(leg);
                previous = leg.End;
            }
            if (legs[0].Profile != elevated)
                return CommandResult.Fail("The first section must cross Route 23 with the surveyed elevated ramp.");
            if (JsonUtil.GetBool(body, "dryRun", true))
                return CommandResult.FromJson("{\"ok\":true,\"dryRun\":true,\"plannedSegments\":" + legs.Count
                    + ",\"riseNode\":" + Rise + ",\"northNode\":" + North + ",\"localNode\":" + Local + "}");

            var built = new List<ushort>();
            var nodes = new List<ushort>();
            uint buildIndex = sim.m_currentBuildIndex;
            Randomizer random = sim.m_randomizer;
            try
            {
                SetTailProfile(net, elevated, expectedTailInvert);
                net.MoveNode(Rise, new Vector3(rise.m_position.x, DeckY, rise.m_position.z));
                net.MoveNode(North, newNorth);
                ushort from = North;
                for (int i = 0; i < legs.Count; i++)
                {
                    Leg leg = legs[i];
                    ushort to = Local;
                    if (i + 1 != legs.Count)
                    {
                        if (!net.CreateNode(out to, ref random, leg.Profile, leg.End, buildIndex++))
                            throw new InvalidOperationException("Native node allocation failed.");
                        nodes.Add(to);
                    }
                    ushort id;
                    if (!net.CreateSegment(out id, ref random, leg.Profile, from, to,
                        leg.StartTangent, leg.EndTangent, buildIndex, buildIndex, leg.Invert))
                        throw new InvalidOperationException("Native road allocation failed.");
                    built.Add(id);
                    buildIndex += 2u;
                    from = to;
                }
                net.UpdateSegment(Approach);
                net.UpdateSegment(Tail);
                net.UpdateNode(Rise);
                net.UpdateNode(North);
                net.UpdateNode(Local);
                sim.m_currentBuildIndex = buildIndex;
                sim.m_randomizer = random;
            }
            catch (Exception error)
            {
                for (int i = built.Count - 1; i >= 0; i--) net.ReleaseSegment(built[i], false);
                for (int i = nodes.Count - 1; i >= 0; i--)
                    if ((net.m_nodes.m_buffer[nodes[i]].m_flags & NetNode.Flags.Created) != 0)
                        net.ReleaseNode(nodes[i]);
                net.MoveNode(Rise, rise.m_position);
                net.MoveNode(North, north.m_position);
                SetTailProfile(net, tail.Info, (tail.m_flags & NetSegment.Flags.Invert) != 0);
                return CommandResult.Fail("The arrival build was reverted: " + error.GetBaseException().Message);
            }
            return CommandResult.FromJson("{\"ok\":true,\"dryRun\":false,\"segmentIds\":[" + Ids(built)
                + "],\"nodeIds\":[" + Ids(nodes) + "],\"localNode\":" + Local + "}");
        }

        private static Leg ParseLeg(string text, Vector3 previous)
        {
            string name = JsonUtil.GetString(text, "profile", "");
            if (name != NagoyaCustomArterial.OdakaRampName && name != NagoyaCustomArterial.OdakaRampElevatedName
                && name != NagoyaCustomArterial.OdakaTrunkName && name != NagoyaCustomArterial.MainStreetName
                && name != NagoyaCustomArterial.NarrowStreetName && name != NagoyaCustomArterial.SharedLaneName) return null;
            NetInfo profile = PrefabCollection<NetInfo>.FindLoaded(name);
            if (profile == null) return null;
            Vector3 end = Point(text, "end");
            if (!(end.x >= 175 && end.x <= 480 && end.z >= -3770 && end.z <= -3470 && end.y >= 138 && end.y <= 154))
                return null;
            Vector3 chord = end - previous;
            chord.y = 0;
            if (!(chord.magnitude >= 2.5f && chord.magnitude <= 40f
                && Math.Abs(end.y - previous.y) / chord.magnitude <= .17f)) return null;
            bool oneWay = name != NagoyaCustomArterial.MainStreetName && name != NagoyaCustomArterial.NarrowStreetName
                && name != NagoyaCustomArterial.SharedLaneName;
            bool invert;
            if (!LaneFlags(profile, oneWay, out invert)) return null;
            var outgoing = Tangent(text, "startTangent", chord);
            var incoming = Tangent(text, "endTangent", -chord);
            if (outgoing == Vector3.zero || incoming == Vector3.zero) return null;
            return new Leg { End = end, StartTangent = outgoing, EndTangent = incoming, Profile = profile, Invert = invert };
        }

        internal static bool LaneFlags(NetInfo asset, bool oneWay, out bool invert)
        {
            bool forward, backward;
            GameState.ReadCarDirections(asset, 0, out forward, out backward);
            invert = oneWay && backward;
            return oneWay ? forward != backward : forward && backward;
        }

        private static void SetTailProfile(NetManager net, NetInfo profile, bool invert)
        {
            NetSegment[] roads = net.m_segments.m_buffer;
            roads[Tail].m_infoIndex = (ushort)profile.m_prefabDataIndex;
            if (invert) roads[Tail].m_flags |= NetSegment.Flags.Invert;
            else roads[Tail].m_flags &= ~NetSegment.Flags.Invert;
            roads[Tail].UpdateLanes(Tail, false);
            net.UpdateSegment(Tail);
        }

        private static bool MatchingNode(NetNode node, string body, string key, int connections)
        {
            return (node.m_flags & NetNode.Flags.Created) != 0 && node.CountSegments() == connections
                && (node.m_position - Point(body, key)).sqrMagnitude <= .0004f;
        }

        private static bool MatchesRamp(NetSegment road, ushort from, ushort to)
        {
            return (road.m_flags & NetSegment.Flags.Created) != 0 && road.m_startNode == from && road.m_endNode == to
                && road.Info != null && road.Info.name == NagoyaCustomArterial.OdakaRampName;
        }

        internal static bool NearUnboundNode(NetManager net, Vector3 at)
        {
            foreach (NetNode node in net.m_nodes.m_buffer)
                if ((node.m_flags & NetNode.Flags.Created) != 0 && (node.m_position - at).sqrMagnitude < .0625f)
                    return true;
            return false;
        }

        internal static Vector3 Point(string text, string key)
        {
            return new Vector3(JsonUtil.GetPointNumber(text, key, "x", float.NaN),
                JsonUtil.GetPointNumber(text, key, "y", float.NaN), JsonUtil.GetPointNumber(text, key, "z", float.NaN));
        }

        internal static Vector3 Tangent(string text, string key, Vector3 chord)
        {
            Vector3 direction = new Vector3(JsonUtil.GetPointNumber(text, key, "x", float.NaN), 0,
                JsonUtil.GetPointNumber(text, key, "z", float.NaN)).normalized;
            return Vector3.Dot(direction, chord.normalized) >= .18f ? direction : Vector3.zero;
        }

        internal static string Ids(List<ushort> ids)
        {
            return string.Join(",", ids.ConvertAll(id => id.ToString()).ToArray());
        }
    }
}
