using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaArterialCrossing
    {
        internal const string BaseMap = "Nagoya-Real-Citywide-Arterial14-20261121";
        internal const string CrossingMap = "Nagoya-Real-Citywide-Arterial14Crossing-20261121";
        internal const string FacilityMap = "Nagoya-Real-Citywide-MoriyamaFacilityAccess-20261121";
        internal const string NakamuraMap = "Nagoya-Real-Citywide-NakamuraStreets-20261121";
        internal const string HattaWidthMap = "Nagoya-Real-Citywide-HattaRoadWidths-20261121";
        internal const string HattaFrontageMap = "Nagoya-Real-Citywide-HattaFrontage-20261121";
        private const ushort CrossingNode = 27590;
        private const ushort NamikiNode = 10757;
        private const ushort SouthSegment = 23166;
        private const ushort NorthSegment = 4376;
        private const float NodeX = 2209.808f;
        private const float NodeZ = 3175.675f;
        private static bool available;
        private static bool restore;
        private static bool active;
        private static bool namikiActive;
        private static Harmony patch;

        internal static void Prepare(string map)
        {
            available = (map == BaseMap || map == CrossingMap || map == FacilityMap || map == NakamuraMap || map == HattaWidthMap || map == HattaFrontageMap || map == NagoyaHattaShops.MapName || map == NagoyaCustomArterial.HattaJunctionMap || NagoyaCustomArterial.UsesNamikiSignal(map))
                && Array.IndexOf(Environment.GetCommandLineArgs(), "-nagoya-custom-arterial") >= 0;
            if (!available) return;
            restore = map != BaseMap;
            if (patch != null) return;

            MethodInfo calculate = typeof(NetNode).GetMethod("CalculateNode", new[] { typeof(ushort) });
            MethodInfo after = typeof(NagoyaArterialCrossing).GetMethod("AfterNodeCalculation",
                BindingFlags.Static | BindingFlags.NonPublic);
            if (calculate == null || after == null)
                throw new MissingMethodException("The native road-node update signature changed.");
            patch = new Harmony("sunwood.nagoya.arterial-crossing");
            patch.Patch(calculate, null, new HarmonyMethod(after), null, null);
        }

        internal static void Restore()
        {
            if (!restore) return;
            SimulationManager.instance.AddAction(delegate
            {
                var result = Apply("{\"dryRun\":false}");
                if (result.Ok)
                    Debug.Log("[NagoyaArterialCrossing] Restored the signalized crossing.");
                else
                    Debug.LogError("[NagoyaArterialCrossing] " + result.Error);
                if (NagoyaCustomArterial.UsesNamikiSignal(NagoyaMapJob.RequestedMap))
                {
                    var namiki = ApplyNamiki(false);
                    if (!namiki.Ok) Debug.LogError("[NagoyaArterialCrossing] " + namiki.Error);
                }
            });
        }

        internal static void Release()
        {
            active = false;
            namikiActive = false;
        }

        private static void AfterNodeCalculation(ref NetNode __instance, ushort __0)
        {
            if (active && __0 == CrossingNode && IsExpected(ref __instance))
                SetCrossingFlags(ref __instance);
            if (namikiActive && __0 == NamikiNode && IsNamikiJunction(ref __instance))
                SetCrossingFlags(ref __instance);
        }

        private static void SetCrossingFlags(ref NetNode node)
        {
            node.m_flags = (node.m_flags & ~(NetNode.Flags.Middle | NetNode.Flags.Moveable | NetNode.Flags.Bend))
                | NetNode.Flags.Junction | NetNode.Flags.TrafficLights | NetNode.Flags.CustomTrafficLights;
        }

        private static bool IsExpected(ref NetNode node)
        {
            if ((node.m_flags & NetNode.Flags.Created) == 0
                || (node.m_flags & (NetNode.Flags.Outside | NetNode.Flags.Underground)) != 0
                || Mathf.Abs(node.m_position.x - NodeX) >= 0.15f
                || Mathf.Abs(node.m_position.z - NodeZ) >= 0.15f)
                return false;

            bool south = false, north = false;
            int approaches = 0;
            for (int slot = 0; slot < 8; slot++)
            {
                ushort id = node.GetSegment(slot);
                if (id == 0) continue;
                if (id == SouthSegment) south = true;
                else if (id == NorthSegment) north = true;
                else
                {
                    NetInfo info = NetManager.instance.m_segments.m_buffer[id].Info;
                    if (info == null || info.name != NagoyaCustomArterial.FacilityName) return false;
                    approaches++;
                }
            }
            return south && north && approaches <= 1;
        }

        internal static bool TryBindFacilityOrigin(out ushort nodeId)
        {
            NetNode[] nodes = NetManager.instance.m_nodes.m_buffer;
            nodeId = CrossingNode;
            return active && nodes[CrossingNode].CountSegments() == 2 && IsExpected(ref nodes[CrossingNode]);
        }

        internal static CommandResult Apply(string body)
        {
            if (JsonUtil.GetNumber(body, "node", 0) == NamikiNode)
                return ApplyNamiki(JsonUtil.GetBool(body, "dryRun", true));
            if (!available || !NagoyaMapJob.CanEditNativeMap)
                return CommandResult.Fail("The crossing requires either verified Arterial14 map and the opt-in bridge.");
            NetManager network = NetManager.instance;
            NetNode[] nodes = network.m_nodes.m_buffer;
            if (!IsExpected(ref nodes[CrossingNode]))
                return CommandResult.Fail("The surveyed crossing node does not match this map.");
            NetSegment south = network.m_segments.m_buffer[SouthSegment];
            NetSegment north = network.m_segments.m_buffer[NorthSegment];
            if (south.m_endNode != CrossingNode || north.m_startNode != CrossingNode
                || south.Info == null || north.Info == null
                || south.Info.name != NagoyaCustomArterial.PrefabName || north.Info.name != NagoyaCustomArterial.PrefabName)
                return CommandResult.Fail("The expected arterial lanes are not attached at the crossing.");

            Vector3 pos = nodes[CrossingNode].m_position;
            float surface = TerrainManager.instance.SampleRawHeightSmoothWithWater(pos, false, 0f);
            if (Mathf.Abs(surface - pos.y) > 0.3f)
                return CommandResult.Fail("The surveyed crossing is no longer at road level.");
            bool dryRun = JsonUtil.GetBool(body, "dryRun", true);
            if (!dryRun)
            {
                active = true;
                SetCrossingFlags(ref nodes[CrossingNode]);
                network.UpdateNode(CrossingNode);
                network.UpdateSegment(SouthSegment);
                network.UpdateSegment(NorthSegment);
            }

            return CommandResult.FromJson("{\"ok\":true,\"dryRun\":" + JsonUtil.Bool(dryRun)
                + ",\"node\":" + CrossingNode + ",\"activated\":" + JsonUtil.Bool(active)
                + ",\"flags\":\"" + JsonUtil.Escape(nodes[CrossingNode].m_flags.ToString()) + "\"}");
        }

        private static bool IsNamikiJunction(ref NetNode node)
        {
            return (node.m_flags & NetNode.Flags.Created) != 0 && node.CountSegments() == 4
                && Mathf.Abs(node.m_position.x + 2457.992f) < .03f && Mathf.Abs(node.m_position.z - 99.131f) < .03f;
        }

        private static CommandResult ApplyNamiki(bool dryRun)
        {
            string map = NagoyaMapJob.RequestedMap;
            if (!available || !NagoyaMapJob.CanEditNativeMap
                || (map != NagoyaCustomArterial.HattaJunctionMap && !NagoyaCustomArterial.UsesNamikiSignal(map)))
                return CommandResult.Fail("The signal requires a surveyed Hatta junction map.");
            NetManager net = NetManager.instance;
            NetNode node = net.m_nodes.m_buffer[NamikiNode];
            if (!IsNamikiJunction(ref node)) return CommandResult.Fail("The surveyed Namiki signal node changed.");
            int visibleSignals = 0;
            for (int i = 0; i < 8; i++)
            {
                ushort id = node.GetSegment(i);
                if (id == 0) continue;
                NetSegment road = net.m_segments.m_buffer[id];
                NetInfo prefab = road.Info;
                if (prefab == null || (prefab.name != NagoyaCustomArterial.MainStreetName && prefab.name != NagoyaCustomArterial.ConnectorName))
                    return CommandResult.Fail("An approach to the Namiki signal differs from the measured layout.");
                foreach (var lane in prefab.m_lanes)
                    if (lane.m_laneProps != null) visibleSignals += lane.m_laneProps.m_props.Length;
            }
            if (visibleSignals == 0) return CommandResult.Fail("The measured roads have no compatible signal props.");
            if (!dryRun)
            {
                namikiActive = true;
                SetCrossingFlags(ref net.m_nodes.m_buffer[NamikiNode]);
                net.UpdateNode(NamikiNode);
                for (int i = 0; i < 8; i++)
                {
                    ushort id = net.m_nodes.m_buffer[NamikiNode].GetSegment(i);
                    if (id != 0) net.UpdateSegment(id);
                }
            }
            return CommandResult.FromJson("{\"ok\":true,\"node\":" + NamikiNode + ",\"signalProps\":"
                + visibleSignals + ",\"flags\":\"" + JsonUtil.Escape(net.m_nodes.m_buffer[NamikiNode].m_flags.ToString()) + "\"}");
        }
    }
}
