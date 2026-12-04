using System;
using System.Collections.Generic;
using System.Text;
using ColossalFramework.Math;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaStationAccess
    {
        private sealed class Walk
        {
            internal ushort Building;
            internal ushort Street;
            internal ushort Platform;
            internal ushort Interior;
            internal uint ToPlatform;
            internal uint FromPlatform;
        }
        private static readonly List<Walk> Probes = new List<Walk>();

        private static bool LaneCandidates(ushort id,Vector3 reference,out PathUnit.Position a,out PathUnit.Position b)
        {
            a=default(PathUnit.Position);
            b=default(PathUnit.Position);
            var net=NetManager.instance;
            if (id==0 || id>=net.m_segments.m_buffer.Length) return false;
            NetSegment segment=net.m_segments.m_buffer[id];
            if (segment.Info==null || (segment.m_flags & NetSegment.Flags.Created)==0) return false;
            uint li=segment.m_lanes;
            for (int index=0;index<segment.Info.m_lanes.Length && li!=0;index++,li=net.m_lanes.m_buffer[li].m_nextLane)
            {
                if ((segment.Info.m_lanes[index].m_laneType & NetInfo.LaneType.Pedestrian)==0) continue;
                float closest=float.MaxValue;
                int offset=128;
                for (int t=0;t<=255;t+=5)
                {
                    Vector3 point=net.m_lanes.m_buffer[li].m_bezier.Position(t/255f);
                    float distance=(reference-point).sqrMagnitude;
                    if (distance<closest){closest=distance;offset=t;}
                }
                var pos=new PathUnit.Position{m_segment=id,m_lane=(byte)index,m_offset=(byte)offset};
                if (a.m_segment==0) a=pos;
                else if (b.m_segment==0) b=pos;
            }
            return a.m_segment!=0;
        }

        private static uint Path(PathUnit.Position a,PathUnit.Position a2,PathUnit.Position b,PathUnit.Position b2)
        {
            var random=new Randomizer(1616);
            uint result;
            return PathManager.instance.CreatePath(out result,ref random,SimulationManager.instance.m_currentBuildIndex,
                a,a2,b,b2,NetInfo.LaneType.Pedestrian,VehicleInfo.VehicleType.None,VehicleInfo.VehicleCategory.None,
                3900f,false,false,false,false)?result:0;
        }

        internal static CommandResult BuildConcourse(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap)
                return CommandResult.Fail("Expected a playable Nagoya save.");
            int id=(int)JsonUtil.GetNumber(body,"building",0);
            int first=(int)JsonUtil.GetNumber(body,"platformNode",0);
            int last=(int)JsonUtil.GetNumber(body,"doorNode",0);
            var buildings=BuildingManager.instance;
            var net=NetManager.instance;
            if (id<1 || id>=buildings.m_buildings.m_buffer.Length || first==last || first<1 || last<1 ||
                first>=net.m_nodes.m_buffer.Length || last>=net.m_nodes.m_buffer.Length)
                return CommandResult.Fail("Invalid station or node ids.");
            Building b=buildings.m_buildings.m_buffer[id];
            if (b.Info==null || !(b.Info.m_buildingAI is TransportStationAI))
                return CommandResult.Fail("Expected a running native station.");
            bool hasPlatform=false,hasDoor=false;
            ushort child=b.m_netNode;
            for (int at=0;at<64 && child!=0;at++)
            {
                NetNode n=net.m_nodes.m_buffer[child];
                NetInfo path=n.Info;
                bool terminal=path!=null && path.name=="Pedestrian Connection Inside" && n.CountSegments()==1;
                hasPlatform |= child==first && terminal;
                hasDoor |= child==last && terminal;
                child=n.m_nextBuildingNode;
            }
            if (!hasPlatform || !hasDoor)
                return CommandResult.Fail("The two ids must be unused native concourse ends of this station.");
            NetInfo paving=PrefabCollection<NetInfo>.FindLoaded("Pedestrian Pavement");
            PedestrianPathAI prefabAI=paving==null?null:paving.m_netAI as PedestrianPathAI;
            if (prefabAI==null || prefabAI.m_elevatedInfo==null)
                return CommandResult.Fail("Native pedestrian pavement profile is missing.");
            var positions=new List<Vector3>();
            positions.Add(net.m_nodes.m_buffer[first].m_position);
            List<string> rows=JsonUtil.GetObjectArray(body,"points");
            if (rows.Count>10)
                return CommandResult.Fail("Too many points for this station approach.");
            foreach (string row in rows)
            {
                var pos=new Vector3(JsonUtil.GetNumber(row,"x",float.NaN),JsonUtil.GetNumber(row,"y",float.NaN),
                    JsonUtil.GetNumber(row,"z",float.NaN));
                if (float.IsNaN(pos.sqrMagnitude) || (pos-b.m_position).sqrMagnitude>350f*350f)
                    return CommandResult.Fail("Concourse control lies outside the station.");
                positions.Add(pos);
            }
            positions.Add(net.m_nodes.m_buffer[last].m_position);
            var grade=new List<float>();
            foreach (Vector3 p in positions)
                grade.Add(p.y-TerrainManager.instance.SampleRawHeightSmoothWithWater(p,false,0f));
            var variants=new List<NetInfo>();
            for (int i=1;i<positions.Count;i++)
            {
                Vector3 delta=positions[i]-positions[i-1];
                float span=new Vector2(delta.x,delta.z).magnitude;
                if (span<6f || span>105f || Mathf.Abs(delta.y)>span*.108f || grade[i]<-.4f || grade[i]>14f)
                    return CommandResult.Fail("Concourse segment violates the pedestrian grade or length limits.");
                variants.Add(Mathf.Max(grade[i],grade[i-1])>2f ? prefabAI.m_elevatedInfo : paving);
            }
            var simulation=SimulationManager.instance;
            var random=simulation.m_randomizer;
            var createdNodes=new List<ushort>();
            var createdSegments=new List<ushort>();
            ushort previous=(ushort)first;
            for (int i=1;i<positions.Count;i++)
            {
                ushort next;
                if (i==positions.Count-1) next=(ushort)last;
                else
                {
                    if (!net.CreateNode(out next,ref random,variants[i-1],positions[i],simulation.m_currentBuildIndex++))
                        break;
                    createdNodes.Add(next);
                }
                ushort segment;
                Vector3 axis=(positions[i]-positions[i-1]).normalized;
                if (!net.CreateSegment(out segment,ref random,variants[i-1],previous,next,axis,-axis,
                    simulation.m_currentBuildIndex,simulation.m_currentBuildIndex,false))
                    break;
                simulation.m_currentBuildIndex+=2;
                createdSegments.Add(segment);
                previous=next;
            }
            simulation.m_randomizer=random;
            if (createdSegments.Count!=variants.Count)
            {
                for (int i=createdSegments.Count-1;i>=0;i--) net.ReleaseSegment(createdSegments[i],false);
                foreach(ushort node in createdNodes)
                    if ((net.m_nodes.m_buffer[node].m_flags & NetNode.Flags.Created)!=0) net.ReleaseNode(node);
                return CommandResult.Fail("Concourse could not be created. Partial segments were rolled back.");
            }
            var receipt=new StringBuilder("{\"ok\":true,\"segments\":[");
            for (int i=0;i<createdSegments.Count;i++)
            {
                if(i>0)receipt.Append(',');
                receipt.Append(createdSegments[i]);
            }
            return CommandResult.FromJson(receipt.Append("]}").ToString());
        }

        internal static CommandResult Begin(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || Probes.Count>0)
                return CommandResult.Fail("A paused station survey or the previous inspection is incomplete.");
            List<string> rows=JsonUtil.GetObjectArray(body,"stations");
            if (rows.Count<1 || rows.Count>8) return CommandResult.Fail("Supply one to eight actual stations.");
            foreach(string row in rows)
            {
                int id=(int)JsonUtil.GetNumber(row,"id",0);
                int track=(int)JsonUtil.GetNumber(row,"track",0);
                var manager=BuildingManager.instance;
                var net=NetManager.instance;
                if (id<1 || id>=manager.m_buildings.m_buffer.Length || track<1 || track>=net.m_segments.m_buffer.Length)
                    return CommandResult.Fail("Building or platform is outside game buffers.");
                Building b=manager.m_buildings.m_buffer[id];
                NetSegment platform=net.m_segments.m_buffer[track];
                if (b.Info==null || !(b.Info.m_buildingAI is TransportStationAI) || platform.Info==null ||
                    platform.Info.m_class.m_subService!=ItemClass.SubService.PublicTransportTrain)
                    return CommandResult.Fail("Station identity differs.");
                bool hasA=false,hasB=false;
                ushort node=b.m_netNode;
                ushort interior=0;
                Vector3 door=b.CalculateSidewalkPosition(0,4);
                float min=float.MaxValue;
                for(int at=0;at<64 && node!=0;at++)
                {
                    NetNode n=net.m_nodes.m_buffer[node];
                    hasA=hasA||node==platform.m_startNode;
                    hasB=hasB||node==platform.m_endNode;
                    for(int i=0;i<8;i++)
                    {
                        ushort seg=n.GetSegment(i);
                        if(seg==0) continue;
                        NetInfo inf=net.m_segments.m_buffer[seg].Info;
                        float d=(n.m_position-door).sqrMagnitude;
                        if(inf!=null && inf.name=="Pedestrian Connection Inside" && d<min)
                        { min=d; interior=seg; }
                    }
                    node=n.m_nextBuildingNode;
                }
                if (!hasA || !hasB) return CommandResult.Fail("Track does not belong to the declared station.");
                var walk=new Walk {Building=(ushort)id,Street=b.m_accessSegment,Platform=(ushort)track,Interior=interior};
                PathUnit.Position entry,entryAlt,end,endAlt;
                if (LaneCandidates(walk.Street,door,out entry,out entryAlt) &&
                    LaneCandidates(walk.Platform,platform.m_middlePosition,out end,out endAlt))
                {
                    walk.ToPlatform=Path(entry,entryAlt,end,endAlt);
                    walk.FromPlatform=Path(end,endAlt,entry,entryAlt);
                }
                Probes.Add(walk);
            }
            return CommandResult.FromJson("{\"ok\":true,\"count\":"+Probes.Count+"}");
        }

        internal static CommandResult Finish()
        {
            var units=PathManager.instance.m_pathUnits.m_buffer;
            foreach (Walk w in Probes)
                foreach(uint pos in new[]{w.ToPlatform,w.FromPlatform})
                    if(pos!=0 && (units[pos].m_pathFindFlags&(PathUnit.FLAG_READY|PathUnit.FLAG_FAILED))==0)
                        return CommandResult.FromJson("{\"ok\":true,\"pending\":true}");
            var outp=new StringBuilder("{\"ok\":true,\"pending\":false,\"stations\":[");
            bool first=true;
            foreach(Walk row in Probes)
            {
                if(!first)outp.Append(',');
                first=false;
                outp.Append("{\"id\":").Append(row.Building).Append(",\"street\":").Append(row.Street)
                    .Append(",\"platform\":").Append(row.Platform).Append(",\"doorPath\":").Append(row.Interior);
                AppendPath(outp,"toPlatform",row.ToPlatform);
                AppendPath(outp,"fromPlatform",row.FromPlatform);
                outp.Append('}');
                if(row.ToPlatform!=0)PathManager.instance.ReleasePath(row.ToPlatform);
                if(row.FromPlatform!=0)PathManager.instance.ReleasePath(row.FromPlatform);
            }
            Probes.Clear();
            return CommandResult.FromJson(outp.Append("]}").ToString());
        }

        private static void AppendPath(StringBuilder outp,string name,uint id)
        {
            var units=PathManager.instance.m_pathUnits.m_buffer;
            outp.Append(",\"").Append(name).Append("\":{\"queued\":").Append(JsonUtil.Bool(id!=0));
            bool ready=id!=0 && (units[id].m_pathFindFlags&PathUnit.FLAG_READY)!=0;
            outp.Append(",\"ready\":").Append(JsonUtil.Bool(ready));
            outp.Append(",\"length\":").Append(JsonUtil.Number(ready?units[id].m_length:0));
            outp.Append(",\"segments\":[");
            ushort previous=0;
            for(int t=0;ready && id!=0 && t<128;t++)
            {
                PathUnit unit=units[id];
                for(int i=0;i<unit.m_positionCount && i<PathUnit.MAX_POSITIONS;i++)
                {
                    ushort segment=unit.GetPosition(i).m_segment;
                    if (segment==0 || segment==previous) continue;
                    if(previous!=0)outp.Append(',');
                    outp.Append(segment);
                    previous=segment;
                }
                id=unit.m_nextPathUnit;
            }
            outp.Append("]}");
        }
    }
}

