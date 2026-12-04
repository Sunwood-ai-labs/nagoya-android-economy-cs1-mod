using System;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaWideZoning
    {
        internal static CommandResult ProbeTools(string body)
        {
            if (!opened || completedPass != 4 || !SimulationManager.instance.SimulationPaused || !fullGrid)
                return CommandResult.Fail("Finish the paused full-map expansion first.");
            float x=JsonUtil.GetNumber(body,"x",float.NaN), z=JsonUtil.GetNumber(body,"z",float.NaN);
            bool build=JsonUtil.GetBool(body,"build",false);
            bool far=JsonUtil.GetNumber(body,"column",8)==12;
            int depth=far?12:8;
            if (far && farBands==null) return CommandResult.Fail("96 m zoning is unavailable.");
            if (float.IsNaN(x) || float.IsNaN(z) || Mathf.Abs(x)>8640 || Mathf.Abs(z)>8640)
                return CommandResult.Fail("Provide a point within the Nagoya map.");
            var requested=new Vector3(x,0,z);
            var zones=ZoneManager.instance;
            var pool=zones.m_blocks.m_buffer;
            var network=NetManager.instance.m_segments.m_buffer;
            var homes=BuildingManager.instance;
            BuildingInfo prefab=build?PrefabCollection<BuildingInfo>.FindLoaded("L1_1x1_detached_13"):null;
            if (build && prefab==null) return CommandResult.Fail("The 1x1 test home is unavailable.");
            float best=1750f*1750f;
            ushort selected=0;
            int foundRow=0, foundColumn=0;
            Vector3 where=Vector3.zero;
            for (int i=1;i<pool.Length;i++)
            {
                if (!Created(pool[i]) || IsFarBand(pool[i])!=far || (!far && Columns(ref pool[i])!=8)) continue;
                Vector3 delta=pool[i].m_position-requested;
                if (delta.x*delta.x+delta.z*delta.z>2000f*2000f) continue;
                int col=far?3:7;
                ulong free=pool[i].m_valid & ~(pool[i].m_shared|pool[i].m_occupied1|pool[i].m_occupied2);
                for (int row=0;row<pool[i].RowCount;row++)
                {
                    if ((free & (1UL<<(row*8+col)))==0 || (build &&
                        pool[i].GetZone(col,row)!=ItemClass.Zone.ResidentialLow)) continue;
                    Vector3 here= Cell(ref pool[i],row,col);
                    delta=here-requested;
                    float d=delta.x*delta.x+delta.z*delta.z;
                    if (d>=best) continue;
                    if (build)
                    {
                        var draft=new Building{Info=prefab,m_position=here,m_angle=pool[i].m_angle+Mathf.PI/2f};
                        draft.Length=1; draft.Width=1;
                        int missing;
                        if (!zones.CheckSpace(here,draft.m_angle,1,1,out missing) ||
                            NagoyaBuildingFrontage.Probe(draft,network)!=pool[i].m_segment) continue;
                    }
                    best=d;selected=(ushort)i;foundRow=row;foundColumn=col;where=here;
                }
            }
            if (selected==0) return CommandResult.Fail("No safe eighth-row cell matched this request.");
            ItemClass.Zone before=pool[selected].GetZone(foundColumn,foundRow);
            ushort road=pool[selected].m_segment;
            if (build)
            {
                var sim=SimulationManager.instance;
                ushort id;
                if (!homes.CreateBuilding(out id,ref sim.m_randomizer,prefab,where,pool[selected].m_angle+Mathf.PI/2f,
                    1,sim.m_currentBuildIndex))
                    return CommandResult.Fail("Native allocation of the surveyed home failed.");
                sim.m_currentBuildIndex++;
                prefab.m_buildingAI.CheckRoadAccess(id,ref homes.m_buildings.m_buffer[id]);
                ushort actualRoad=homes.m_buildings.m_buffer[id].m_accessSegment;
                bool zoning = homes.m_buildings.m_buffer[id].CheckZoning(ItemClass.Zone.ResidentialLow,ItemClass.Zone.None,false);
                Vector3 access = homes.m_buildings.m_buffer[id].CalculateAccessPosition(0f,0f);
                PathUnit.Position path;
                bool routable = PathManager.FindPathPosition(access,ItemClass.Service.Road,
                    NetInfo.LaneType.Pedestrian,VehicleInfo.VehicleType.None,VehicleInfo.VehicleCategory.All,
                    false,false,24f,false,false,out path) && path.m_segment==road;
                if (actualRoad!=road || !zoning || !routable)
                {
                    GameThreadHelpers.ReleaseBuilding(homes,id);
                    return CommandResult.Fail("Native home rejected: owner=" + road + ", actual=" + actualRoad + ", zoning=" + zoning + ", pedestrianLane=" + (routable ? road : path.m_segment));
                }
                pool[selected].CalculateBlock3(selected);
                if (((pool[selected].m_occupied1|pool[selected].m_occupied2)&(1UL<<(foundRow*8+foundColumn)))==0)
                {
                    GameThreadHelpers.ReleaseBuilding(homes,id);
                    return CommandResult.Fail("Native zoning did not register the home footprint.");
                }
                pool[selected].RefreshZoning(selected);
                return Receipt(selected,foundRow,depth,road,where,before,"build",id);
            }
            var tool=ToolsModifierControl.GetTool<ZoneTool>();
            var flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
            var brush=typeof(ZoneTool).GetMethod("ApplyBrush",flags,null,
                new[]{typeof(ushort),typeof(ZoneBlock).MakeByRefType(),typeof(Vector3),typeof(float)},null);
            var zoneField=typeof(ZoneTool).GetField("m_zone",flags);
            var paintField=typeof(ZoneTool).GetField("m_zoning",flags);
            var eraseField=typeof(ZoneTool).GetField("m_dezoning",flags);
            if (tool==null || brush==null || zoneField==null || paintField==null || eraseField==null)
                return CommandResult.Fail("The native paint tool is unavailable.");
            object oldZone=zoneField.GetValue(tool);
            object oldPaint=paintField.GetValue(tool);
            object oldErase=eraseField.GetValue(tool);
            try
            {
                paintField.SetValue(tool,false);
                eraseField.SetValue(tool,true);
                object[] stroke={selected,pool[selected],where,1f};
                brush.Invoke(tool,stroke);
                if (far) pool[selected]=(ZoneBlock)stroke[1];
                if (pool[selected].GetZone(foundColumn,foundRow)!=ItemClass.Zone.Unzoned)
                    return CommandResult.Fail("The native brush did not erase column eight.");
                ItemClass.Zone changed=before==ItemClass.Zone.Unzoned?ItemClass.Zone.ResidentialLow:before;
                paintField.SetValue(tool,true); eraseField.SetValue(tool,false); zoneField.SetValue(tool,changed);
                stroke[1]=pool[selected];
                brush.Invoke(tool,stroke);
                if (far) pool[selected]=(ZoneBlock)stroke[1];
                if (pool[selected].GetZone(foundColumn,foundRow)!=changed)
                    return CommandResult.Fail("The native brush did not paint column eight.");
            }
            finally
            {
                pool[selected].SetZone(foundColumn,foundRow,before);
                pool[selected].RefreshZoning(selected);
                zoneField.SetValue(tool,oldZone);
                paintField.SetValue(tool,oldPaint);
                eraseField.SetValue(tool,oldErase);
            }
            return Receipt(selected,foundRow,depth,road,where,before,"brush",0);
        }

        private static CommandResult Receipt(ushort selected,int row,int depth,ushort road,Vector3 point,ItemClass.Zone before,string operation,ushort id)
        {
            return CommandResult.FromJson("{\"ok\":true,\"operation\":\""+operation+"\",\"road\":"+road+
                ",\"block\":"+selected+",\"row\":"+row+",\"column\":"+depth+",\"x\":"+JsonUtil.Number(point.x)+
                ",\"z\":"+JsonUtil.Number(point.z)+",\"originalZone\":\""+before+"\",\"building\":"+id+"}");
        }
    }
}

