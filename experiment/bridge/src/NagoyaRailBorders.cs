using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaRailBorders
    {
        internal static bool IsRailPortal(NetInfo info)
        {
            return info != null && info.m_class.m_service == ItemClass.Service.PublicTransport &&
                info.m_class.m_subService == ItemClass.SubService.PublicTransportTrain &&
                (info.name == "Train Connection Track" || info.name == "Train Connection Track Elevated");
        }

        internal static CommandResult Refresh(string body)
        {
            int id=(int)JsonUtil.GetNumber(body,"node",0);
            var net=NetManager.instance;
            if (!NagoyaMapJob.CanEditNativeMap || id<1 || id>=net.m_nodes.m_buffer.Length)
                return CommandResult.Fail("Expected an existing Nagoya rail portal node.");
            NetNode node=net.m_nodes.m_buffer[id];
            if (!IsRailPortal(node.Info) || (node.m_flags & (NetNode.Flags.Created|NetNode.Flags.Outside))!=(NetNode.Flags.Created|NetNode.Flags.Outside) ||
                node.CountSegments()!=1 || Mathf.Abs(Mathf.Max(Mathf.Abs(node.m_position.x),Mathf.Abs(node.m_position.z))-8640f)>.02f)
                return CommandResult.Fail("Node is not a terminal rail portal on the map edge.");
            BuildingInfo outside;
            float angle;
            node.Info.m_netAI.GetNodeBuilding((ushort)id,ref node,out outside,out angle);
            if (outside==null || !(outside.m_buildingAI is OutsideConnectionAI))
                return CommandResult.Fail("Rail prefab did not resolve a native outside connection building.");
            if(node.m_building==0)
            {
                net.m_nodes.m_buffer[id].UpdateBuilding((ushort)id,outside,angle);
                net.UpdateNodeFlags((ushort)id);
                net.UpdateNode((ushort)id);
            }
            return Status();
        }

        internal static CommandResult Status()
        {
            var net = NetManager.instance;
            var buildings = BuildingManager.instance;
            var registered = buildings.GetOutsideConnections();
            var active = new HashSet<ushort>();
            for (int i=0;i<registered.m_size;i++) active.Add(registered.m_buffer[i]);
            var outp = new StringBuilder("{\"ok\":true,\"portals\":[");
            int emitted=0;
            for (int i=1;i<net.m_nodes.m_buffer.Length;i++)
            {
                NetNode node=net.m_nodes.m_buffer[i];
                if ((node.m_flags & (NetNode.Flags.Created|NetNode.Flags.Outside))!=(NetNode.Flags.Created|NetNode.Flags.Outside) || !IsRailPortal(node.Info))
                    continue;
                Building building=buildings.m_buildings.m_buffer[node.m_building];
                if (emitted++>0) outp.Append(',');
                outp.Append("{\"id\":").Append(i).Append(",\"buildingId\":").Append(node.m_building)
                    .Append(",\"registered\":").Append(JsonUtil.Bool(active.Contains(node.m_building)))
                    .Append(",\"nativeOutsideAI\":").Append(JsonUtil.Bool(building.Info != null && building.Info.m_buildingAI is OutsideConnectionAI))
                    .Append(",\"prefab\":\"").Append(JsonUtil.Escape(node.Info.name))
                    .Append("\",\"flags\":\"").Append(JsonUtil.Escape(node.m_flags.ToString()))
                    .Append("\",\"buildingFlags\":\"").Append(JsonUtil.Escape(building.m_flags.ToString()))
                    .Append("\",\"buildingPrefab\":\"").Append(JsonUtil.Escape(building.Info == null ? "" : building.Info.name))
                    .Append("\",\"x\":").Append(JsonUtil.Number(node.m_position.x))
                    .Append(",\"y\":").Append(JsonUtil.Number(node.m_position.y))
                    .Append(",\"z\":").Append(JsonUtil.Number(node.m_position.z)).Append('}');
            }
            outp.Append("],\"trains\":[");
            emitted=0;
            var vehicles=VehicleManager.instance.m_vehicles.m_buffer;
            for (int i=1;i<vehicles.Length;i++)
            {
                Vehicle v=vehicles[i];
                if ((v.m_flags & Vehicle.Flags.Created)==0 || v.m_transportLine!=0 || v.m_leadingVehicle!=0 ||
                    v.Info==null || !(v.Info.m_vehicleAI is TrainAI) ||
                    !active.Contains(v.m_sourceBuilding) && !active.Contains(v.m_targetBuilding)) continue;
                if (emitted++>0) outp.Append(',');
                Vector3 p=v.GetSmoothPosition((ushort)i);
                outp.Append("{\"id\":").Append(i).Append(",\"source\":").Append(v.m_sourceBuilding)
                    .Append(",\"target\":").Append(v.m_targetBuilding).Append(",\"passengers\":").Append(v.m_transferSize)
                    .Append(",\"path\":").Append(v.m_path)
                    .Append(",\"flags\":\"").Append(JsonUtil.Escape(v.m_flags.ToString()))
                    .Append("\",\"x\":").Append(JsonUtil.Number(p.x))
                    .Append(",\"z\":").Append(JsonUtil.Number(p.z)).Append('}');
            }
            return CommandResult.FromJson(outp.Append("]}").ToString());
        }
    }
}

