using System;
using System.Collections.Generic;
using System.Text;
using ColossalFramework.Math;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class ZoneGroundGrowth
    {
        internal static CommandResult LocalHire(string body)
        {
            if(!SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause before matching a nearby resident to a vacancy.");
            ushort home=(ushort)JsonUtil.GetNumber(body,"home",0),job=(ushort)JsonUtil.GetNumber(body,"work",0);
            var buildings=BuildingManager.instance.m_buildings.m_buffer;
            if(home==0||job==0||home>=buildings.Length||job>=buildings.Length)
                return CommandResult.Fail("A completed home and workplace are required.");
            Building src=buildings[home],dest=buildings[job];
            const Building.Flags usable=Building.Flags.Created|Building.Flags.Completed|Building.Flags.Active;
            var office=dest.Info==null?null:dest.Info.m_buildingAI as OfficeBuildingAI;
            if(office==null||src.Info==null||!(src.Info.m_buildingAI is ResidentialBuildingAI)||
                (src.m_flags&usable)!=usable||(dest.m_flags&usable)!=usable||
                src.m_accessSegment==0||dest.m_accessSegment==0||
                (src.m_position-dest.m_position).sqrMagnitude>230f*230f)
                return CommandResult.Fail("Select an operating local office and occupied home.");
            var places=new int[4];
            office.CalculateWorkplaceCount(dest.Info.m_class.m_level,new Randomizer(job),dest.Width,dest.Length,
                out places[0],out places[1],out places[2],out places[3]);
            var people=CitizenManager.instance.m_citizens.m_buffer;
            for(int i=1;i<people.Length;i++)
                if(people[i].m_workBuilding==job && (people[i].m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead))==Citizen.Flags.Created)
                    places[(int)people[i].EducationLevel]--;
            bool dry=JsonUtil.GetBool(body,"dryRun",true);
            bool allowTransfer=JsonUtil.GetBool(body,"allowTransfer",false);
            uint preferred=(uint)JsonUtil.GetNumber(body,"citizen",0);
            for(uint i=1;i<people.Length;i++)
            {
                Citizen c=people[i];
                if((preferred!=0&&i!=preferred)||c.m_homeBuilding!=home||c.m_workBuilding==job||
                    (c.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead|Citizen.Flags.Tourist|Citizen.Flags.Student))!=Citizen.Flags.Created||
                    c.Age<Citizen.AGE_LIMIT_TEEN||c.Age>=Citizen.AGE_LIMIT_ADULT||
                    c.CurrentLocation!=Citizen.Location.Home||c.m_vehicle!=0||c.m_instance!=0||places[(int)c.EducationLevel]<=0) continue;
                ushort previous=c.m_workBuilding;
                if(previous!=0)
                {
                    Building old=buildings[previous];
                    if(!allowTransfer||old.Info==null||!(old.Info.m_buildingAI is PrivateBuildingAI)||
                        old.Info.m_class.m_service==ItemClass.Service.Residential) continue;
                }
                var departureChoice=new Randomizer(i);
                if(departureChoice.Int32(100u)<20)continue;
                if(!dry)
                {
                    people[i].SetWorkplace(i,job,0);
                    if(people[i].m_workBuilding!=job)
                    {
                        if(people[i].m_workBuilding!=previous)people[i].SetWorkplace(i,previous,0);
                        continue;
                    }
                }
                return CommandResult.FromJson("{\"ok\":true,\"citizen\":"+i+",\"home\":"+home+
                    ",\"work\":"+job+",\"previousWork\":"+previous+",\"dryRun\":"+JsonUtil.Bool(dry)+"}");
            }
            return CommandResult.FromJson("{\"ok\":true,\"citizen\":0,\"home\":"+home+",\"work\":"+job+
                ",\"dryRun\":"+JsonUtil.Bool(dry)+"}");
        }

        internal static CommandResult Depart(string body)
        {
            if(!SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause before requesting an existing resident's trip.");
            uint id=(uint)JsonUtil.GetNumber(body,"citizen",0);
            var roster=CitizenManager.instance.m_citizens.m_buffer;
            if(id==0||id>=roster.Length)return CommandResult.Fail("A real resident is required.");
            Citizen c=roster[id];
            if((c.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead|Citizen.Flags.Student|Citizen.Flags.Tourist))!=Citizen.Flags.Created ||
                c.m_instance!=0||c.m_vehicle!=0||c.m_homeBuilding==0||c.m_workBuilding==0)
                return CommandResult.Fail("This resident is already travelling or has no workplace.");
            bool back=c.CurrentLocation==Citizen.Location.Work;
            if(!back&&c.CurrentLocation!=Citizen.Location.Home)return CommandResult.Fail("The resident must be at home or work.");
            ushort from=back?c.m_workBuilding:c.m_homeBuilding,to=back?c.m_homeBuilding:c.m_workBuilding;
            CitizenInfo info=c.GetCitizenInfo(id);
            var ai=info==null?null:info.m_citizenAI as ResidentAI;
            if(ai==null||!ai.StartMoving(id,ref roster[id],from,to)||roster[id].m_instance==0)
                return CommandResult.Fail("The game did not start the resident's trip.");
            return CommandResult.FromJson("{\"ok\":true,\"citizen\":"+id+",\"source\":"+from+
                ",\"target\":"+to+",\"instance\":"+roster[id].m_instance+"}");
        }

        internal static CommandResult Operate(string body)
        {
            if (!SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the city before editing zoning.");
            ushort id=(ushort)JsonUtil.GetNumber(body,"road",0);
            var roads=NetManager.instance.m_segments.m_buffer;
            if(id==0||id>=roads.Length||(roads[id].m_flags&NetSegment.Flags.Created)==0)
                return CommandResult.Fail("The selected road is missing.");
            RoadAI ai=roads[id].Info.m_netAI as RoadAI;
            if(ai==null||!ai.m_enableZoning)
                return CommandResult.Fail("Choose an existing surface road that supports zoning.");
            string mode=JsonUtil.GetString(body,"mode","inspect");
            float x=JsonUtil.GetNumber(body,"x",0),z=JsonUtil.GetNumber(body,"z",0);
            float radius=Mathf.Clamp(JsonUtil.GetNumber(body,"radius",80),12,160);
            bool outsideWest=JsonUtil.GetBool(body,"outsideWest",true);
            int requestedBlock=(int)JsonUtil.GetNumber(body,"block",0);
            if(mode=="restore")
            {
                if(roads[id].m_blockStartLeft!=0||roads[id].m_blockStartRight!=0||
                   roads[id].m_blockEndLeft!=0||roads[id].m_blockEndRight!=0)
                    return CommandResult.Fail("This road already has native zone blocks.");
                ai.CreateZoneBlocks(id,ref roads[id]);
            }
            NetSegment road=roads[id];
            ushort[] slices={road.m_blockStartLeft,road.m_blockStartRight,road.m_blockEndLeft,road.m_blockEndRight};
            var zones=ZoneManager.instance;
            var blocks=zones.m_blocks.m_buffer;
            var output=new StringBuilder("{\"ok\":true,\"road\":").Append(id).Append(",\"blocks\":[");
            int edits=0,pulses=0,eligible=0;
            foreach(ushort slice in slices)
            {
                if(slice==0)continue;
                ZoneBlock b=blocks[slice];
                if(output[output.Length-1]!='[')output.Append(',');
                float fx=b.m_position.x-x,fz=b.m_position.z-z;
                bool selected=(outsideWest?fx<0:fx>0)&&fx*fx+fz*fz<radius*radius&&
                    (requestedBlock==0||requestedBlock==slice);
                output.Append("{\"id\":").Append(slice).Append(",\"x\":").Append(JsonUtil.Number(b.m_position.x))
                    .Append(",\"z\":").Append(JsonUtil.Number(b.m_position.z)).Append(",\"selected\":").Append(JsonUtil.Bool(selected));
                if(selected&&(mode=="paint"||mode=="paint-rows"))
                {
                    ItemClass.Zone zone,previous;
                    string color=JsonUtil.GetString(body,"zone","ResidentialLow");
                    string oldColor=JsonUtil.GetString(body,"replace","Unzoned");
                    if(!Enum.IsDefined(typeof(ItemClass.Zone),color)||!Enum.IsDefined(typeof(ItemClass.Zone),oldColor))
                        return CommandResult.Fail("Unknown zoning type.");
                    zone=(ItemClass.Zone)Enum.Parse(typeof(ItemClass.Zone),color);
                    previous=(ItemClass.Zone)Enum.Parse(typeof(ItemClass.Zone),oldColor);
                    int first=(int)JsonUtil.GetNumber(body,"rowFrom",0);
                    int last=(int)JsonUtil.GetNumber(body,"rowTo",b.RowCount);
                    if(first<0||last>b.RowCount||last<=first||previous==zone)
                        return CommandResult.Fail("Choose a valid row range and a different zoning type.");
                    bool dry=JsonUtil.GetBool(body,"dryRun",false);
                    ulong allowed=b.m_valid&~(b.m_shared|b.m_occupied1|b.m_occupied2);
                    for(int row=first;row<last;row++)
                        for(int col=0;col<4;col++)
                            if((allowed&(1UL<<(row*8+col)))!=0 && b.GetZone(col,row)==previous)
                            {
                                eligible++;
                                if(!dry&&blocks[slice].SetZone(col,row,zone))edits++;
                            }
                    if(!dry)
                    {
                        blocks[slice].RefreshZoning(slice);
                        zones.UpdateBlock(slice);
                    }
                }
                if(selected&&mode=="pulse")
                {
                    int count=Mathf.Clamp((int)JsonUtil.GetNumber(body,"turns",20),1,60);
                    for(int n=0;n<count;n++)blocks[slice].SimulationStep(slice);
                    pulses+=count;
                }
                output.Append('}');
            }
            return CommandResult.FromJson(output.Append("],\"edits\":").Append(edits)
                .Append(",\"eligible\":").Append(eligible).Append(",\"pulses\":").Append(pulses).Append('}').ToString());
        }
    }
}
