using System;
using System.Collections.Generic;
using System.Text;
using System.Reflection;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaJrAcceptance
    {
        private static bool IsUtility(NetInfo info)
        {
            return info != null && (info.name == "Power Line" || info.name == "Water Pipe");
        }

        internal static CommandResult UtilityGrid(bool dryRun)
        {
            if (!NagoyaMapJob.CanEditNativeMap ||
                NagoyaUnlimitedUtilities.Status().Json.IndexOf("\"enabled\":true", StringComparison.Ordinal) < 0)
                return CommandResult.Fail("Enable map-wide service in the saved Nagoya city first.");
            NetManager network = NetManager.instance;
            var segments = network.m_segments.m_buffer;
            var found = new List<ushort>();
            for (int i = 1; i < segments.Length; i++)
                if ((segments[i].m_flags & NetSegment.Flags.Created) != 0 && IsUtility(segments[i].Info))
                    found.Add((ushort)i);
            if (found.Count > 500) return CommandResult.Fail("Unexpected utility network size.");
            int removed = 0;
            if (!dryRun)
            {
                foreach (ushort id in found)
                {
                    network.ReleaseSegment(id, true);
                    if ((segments[id].m_flags & NetSegment.Flags.Created) == 0) removed++;
                }
                var nodes = network.m_nodes.m_buffer;
                for (int i = 1; i < nodes.Length; i++)
                {
                    NetNode node = nodes[i];
                    if ((node.m_flags & NetNode.Flags.Created) != 0 && IsUtility(node.Info)
                        && node.m_building == 0 && node.m_nextBuildingNode == 0 && node.CountSegments() == 0)
                        network.ReleaseNode((ushort)i);
                }
            }
            var json = new StringBuilder("{\"ok\":true,\"existingUtilitySegments\":").Append(found.Count)
                .Append(",\"removedUtilitySegments\":").Append(removed).Append(",\"samples\":[");
            float[] values = { -8500, -4320, 0, 4320, 8500 };
            bool first = true;
            foreach (float x in values)
                foreach (float z in values)
                {
                    var point = new Vector3(x, 0, z);
                    point.y = TerrainManager.instance.SampleRawHeightSmoothWithWater(point, false, 0);
                    bool power, water, sewer;
                    byte pollution;
                    ElectricityManager.instance.CheckElectricity(point, out power);
                    WaterManager.instance.CheckWater(point, out water, out sewer, out pollution);
                    if (!first) json.Append(',');
                    first = false;
                    json.Append("{\"x\":").Append(JsonUtil.Number(x)).Append(",\"z\":").Append(JsonUtil.Number(z))
                        .Append(",\"power\":").Append(JsonUtil.Bool(power)).Append(",\"water\":").Append(JsonUtil.Bool(water))
                        .Append(",\"sewer\":").Append(JsonUtil.Bool(sewer)).Append(",\"pollution\":").Append(pollution).Append('}');
                }
            return CommandResult.FromJson(json.Append("]}").ToString());
        }

        internal static CommandResult ResidentTrips(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap) return CommandResult.Fail("Open the playable station district first.");
            int home = (int)JsonUtil.GetNumber(body,"homeId",0), destination = (int)JsonUtil.GetNumber(body,"destinationId",0);
            var buildings = BuildingManager.instance.m_buildings.m_buffer;
            if (home < 1 || home >= buildings.Length || destination < 1 || destination >= buildings.Length)
                return CommandResult.Fail("Provide exact existing home and destination.");
            var from = buildings[home];
            var target = buildings[destination];
            if (from.Info == null || !(from.Info.m_buildingAI is ResidentialBuildingAI) ||
                target.Info == null || !(target.Info.m_buildingAI is CommercialBuildingAI) ||
                from.m_accessSegment == 0 || target.m_accessSegment == 0 ||
                Vector3.Distance(from.m_position,target.m_position)<1500f ||
                Vector3.Distance(from.m_position,target.m_position)>4300f)
                return CommandResult.Fail("Need an occupied home and reachable local shop near different stations.");
            bool dryRun = JsonUtil.GetBool(body,"dryRun",true);
            var manager = CitizenManager.instance;
            var citizens = manager.m_citizens.m_buffer;
            var json = new StringBuilder("{\"ok\":true,\"dryRun\":").Append(JsonUtil.Bool(dryRun)).Append(",\"trips\":[");
            int emitted = 0;
            for (uint id=1;id<citizens.Length && emitted<6;id++)
            {
                Citizen person = citizens[id];
                if (person.m_homeBuilding != home ||
                    (person.m_flags & (Citizen.Flags.Created | Citizen.Flags.Dead | Citizen.Flags.Evacuating)) != Citizen.Flags.Created ||
                    person.CurrentLocation != Citizen.Location.Home || person.m_instance != 0 || person.m_vehicle != 0 ||
                    person.m_parkedVehicle != 0 || person.Age < Citizen.AGE_LIMIT_TEEN)
                    continue;
                CitizenInfo info = person.GetCitizenInfo(id);
                if (info == null || !(info.m_citizenAI is ResidentAI)) continue;
                bool accepted = false;
                if (!dryRun)
                {
                    const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
                    MethodInfo method = info.m_citizenAI.GetType().GetMethod("StartMoving", flags, null,
                        new[] { typeof(uint), typeof(Citizen).MakeByRefType(), typeof(ushort), typeof(ushort) }, null);
                    if (method == null) return CommandResult.Fail("Native resident StartMoving unavailable.");
                    object[] args = { id, citizens[id], (ushort)home, (ushort)destination };
                    accepted = (bool)method.Invoke(info.m_citizenAI,args);
                    citizens[id] = (Citizen)args[1];
                }
                if (emitted++ != 0) json.Append(',');
                json.Append("{\"citizen\":").Append(id).Append(",\"instance\":").Append(citizens[id].m_instance)
                    .Append(",\"nativeAccepted\":").Append(JsonUtil.Bool(accepted)).Append('}');
            }
            return CommandResult.FromJson(json.Append("]}").ToString());
        }
    }
}

