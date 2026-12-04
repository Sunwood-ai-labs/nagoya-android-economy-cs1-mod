using System;
using System.Collections.Generic;
using System.Text;
using ColossalFramework.Math;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaWideZoning
    {
        private static readonly ushort[] CompactRoads={17867,25700,28413,23529};

        private static bool CompactEligible(ZoneBlock block, Vector3 position)
        {
            if (position.z<=-2090f || position.z>=-1850f || position.x>=1238f ||
                NagoyaMaxDemand.InCrossing(position,8f)) return false;
            if (position.x>1138f) return true;
            float west=1130.19f+(position.z+2027f)*(1116.006f-1130.19f)/156.877f;
            return block.m_segment==17867 && position.z>=-2027f && position.z<=-1870.123f && position.x>west+6f;
        }

        internal static CommandResult CompactLots(string body)
        {
            if(!NagoyaMaxDemand.Enabled || !NagoyaMapJob.CanEditNativeMap ||
                !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the verified maximum-demand map.");
            int onlyBlock=(int)JsonUtil.GetNumber(body,"block",0);
            int onlyRow=(int)JsonUtil.GetNumber(body,"row",-1);
            int onlyColumn=(int)JsonUtil.GetNumber(body,"column",-1);
            bool dry=JsonUtil.GetBool(body,"dryRun",true);
            string prefabName=JsonUtil.GetString(body,"prefab","");
            var zoning=ZoneManager.instance;
            var pool=zoning.m_blocks.m_buffer;
            bool requestLot=onlyBlock!=0;
            if (onlyBlock<0 || onlyBlock>=pool.Length ||
                (requestLot && (onlyRow<0 || onlyRow>7 || onlyColumn<0 || onlyColumn>7)) ||
                (!dry && !requestLot))
                return CommandResult.Fail("Specify an exact block, row and column for a placement.");
            BuildingInfo prefab=null;
            if (requestLot)
            {
                prefab=PrefabCollection<BuildingInfo>.FindLoaded(prefabName);
                if (prefab==null || AssetPolicy.IsBlockedBuildingPrefab(prefab) ||
                    !(prefab.m_buildingAI is PrivateBuildingAI) || prefab.GetWidth()!=1 || prefab.GetLength()!=1 ||
                    prefab.m_class.m_level!=ItemClass.Level.Level1)
                    return CommandResult.Fail("Choose an available Level 1 one-cell growable.");
            }
            NetSegment[] roads=NetManager.instance.m_segments.m_buffer;
            var buildings=BuildingManager.instance;
            var output=new StringBuilder("{\"ok\":true,\"lots\":[");
            for(int i=requestLot?onlyBlock:1;i<(requestLot?onlyBlock+1:pool.Length);i++)
            {
                ZoneBlock block=pool[i];
                if (!Created(block) || Array.IndexOf(CompactRoads,block.m_segment)<0) continue;
                ulong available=block.m_valid & ~(block.m_shared|block.m_occupied1|block.m_occupied2);
                if (available==0) continue;
                for(int row=0;row<block.RowCount;row++)
                    for(int col=0;col<Columns(ref block);col++)
                    {
                        if (requestLot && (row!=onlyRow || col!=onlyColumn)) continue;
                        if ((available & (1UL<<(row*8+col)))==0) continue;
                        Vector3 position=Cell(ref block,row,col);
                        if (!CompactEligible(block,position)) continue;
                        float angle=block.m_angle+Mathf.PI*.5f;
                        var zone=block.GetZone(col,row);
                        ushort building=0, road=0;
                        if (requestLot)
                        {
                            ItemClass.Zone wanted;
                            var selected=JsonUtil.GetString(body,"zone","");
                            if (!Enum.IsDefined(typeof(ItemClass.Zone),selected))
                                return CommandResult.Fail("Specify the matching zone.");
                            wanted=(ItemClass.Zone)Enum.Parse(typeof(ItemClass.Zone),selected);
                            var sub=prefab.m_class.m_subService.ToString();
                            if (!((wanted==ItemClass.Zone.Office && prefab.m_class.m_service==ItemClass.Service.Office) ||
                                sub==wanted.ToString()) || (zone!=wanted && zone!=ItemClass.Zone.Unzoned))
                                return CommandResult.Fail("Prefab and existing zoning must agree.");
                            var candidate=new Building {Info=prefab,m_position=position,m_angle=angle,m_width=1,m_length=1};
                            position.y=NagoyaBuildingFrontage.GroundHeight(candidate,prefab);
                            candidate.m_position=position;
                            road=NagoyaBuildingFrontage.Probe(candidate,roads);
                            if (Array.IndexOf(CompactRoads,road)<0) continue;
                            var p=new Vector2(position.x,position.z);
                            var dir=new Vector2(Mathf.Cos(block.m_angle),Mathf.Sin(block.m_angle))*3.95f;
                            var along=new Vector2(dir.y,-dir.x);
                            var plot=new Quad2(p-dir-along,p+dir-along,p+dir+along,p-dir+along);
                            if (buildings.OverlapQuad(plot,position.y-2,position.y+6,ItemClass.CollisionType.Terrain,ItemClass.Layer.Default,0,0,0) ||
                                NetManager.instance.OverlapQuad(plot,position.y-2,position.y+4,ItemClass.CollisionType.Terrain,ItemClass.Layer.Default,0,0,0)) continue;
                            if (!dry)
                            {
                                if(zone!=wanted) pool[i].SetZone(col,row,wanted);
                                var sim=SimulationManager.instance;
                                Randomizer random=sim.m_randomizer;
                                if(!buildings.CreateBuilding(out building,ref random,prefab,position,angle,1,sim.m_currentBuildIndex))
                                {
                                    if(zone!=wanted) pool[i].SetZone(col,row,zone);
                                    return CommandResult.Fail("The native building did not fit the candidate lot.");
                                }
                                sim.m_randomizer=random;
                                sim.m_currentBuildIndex++;
                                pool[i].CalculateBlock3((ushort)i);
                                pool[i].RefreshZoning((ushort)i);
                                zoning.UpdateBlock((ushort)i);
                            }
                        }
                        if (output[output.Length-1]!='[') output.Append(',');
                        output.Append("{\"block\":").Append(i).Append(",\"row\":").Append(row)
                            .Append(",\"column\":").Append(col).Append(",\"x\":").Append(JsonUtil.Number(position.x))
                            .Append(",\"z\":").Append(JsonUtil.Number(position.z)).Append(",\"zone\":\"").Append(zone)
                            .Append("\",\"ownerRoad\":").Append(block.m_segment).Append(",\"accessRoad\":").Append(road)
                            .Append(",\"building\":").Append(building).Append('}');
                    }
            }
            return CommandResult.FromJson(output.Append("]}").ToString());
        }
    }
}
