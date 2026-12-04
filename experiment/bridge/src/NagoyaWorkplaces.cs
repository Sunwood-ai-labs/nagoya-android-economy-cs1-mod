using System;
using System.Collections.Generic;
using System.Text;
using ColossalFramework.Math;

namespace SkylinesAgentBridge
{
    internal static class NagoyaWorkplaces
    {
        private static void Jobs(StringBuilder json,string name,DistrictPrivateData group,bool comma)
        {
            if (comma) json.Append(',');
            json.Append('"').Append(name).Append("\":{\"total\":").Append(group.m_finalHomeOrWorkCount)
                .Append(",\"empty\":").Append(group.m_finalEmptyCount)
                .Append(",\"buildings\":").Append(group.m_finalBuildingCount).Append('}');
        }

        internal static CommandResult Town()
        {
            var z=ZoneManager.instance;
            var d=DistrictManager.instance.m_districts.m_buffer[0];
            var a=new StringBuilder("{\"ok\":true,\"demand\":{\"residential\":").Append(z.m_actualResidentialDemand)
                .Append(",\"commercial\":").Append(z.m_actualCommercialDemand)
                .Append(",\"workplace\":").Append(z.m_actualWorkplaceDemand).Append('}')
                .Append(",\"unlocked\":{\"industry\":").Append(JsonUtil.Bool(UnlockManager.instance.Unlocked(ItemClass.Zone.Industrial)))
                .Append(",\"office\":").Append(JsonUtil.Bool(UnlockManager.instance.Unlocked(ItemClass.Zone.Office))).Append('}')
                .Append(",\"education\":[");
            var education=new[]{d.m_educated0Data,d.m_educated1Data,d.m_educated2Data,d.m_educated3Data};
            for(int i=0;i<education.Length;i++)
            {
                if(i>0)a.Append(',');
                var t=education[i];
                a.Append("{\"level\":").Append(i).Append(",\"residents\":").Append(t.m_finalCount)
                    .Append(",\"eligible\":").Append(t.m_finalEligibleWorkers)
                    .Append(",\"unemployed\":").Append(t.m_finalUnemployed).Append('}');
            }
            a.Append("],\"schools\":[");
            int[] capacity={d.GetEducation1Capacity(),d.GetEducation2Capacity(),d.GetEducation3Capacity()};
            int[] need={d.GetEducation1Need(),d.GetEducation2Need(),d.GetEducation3Need()};
            for(int i=0;i<capacity.Length;i++)
            {
                if(i>0)a.Append(',');
                a.Append("{\"level\":").Append(i+1).Append(",\"capacity\":").Append(capacity[i])
                    .Append(",\"need\":").Append(need[i]).Append('}');
            }
            a.Append("],\"jobs\":{");
            Jobs(a,"residential",d.m_residentialData,false);
            Jobs(a,"commercial",d.m_commercialData,true);
            Jobs(a,"industry",d.m_industrialData,true);
            Jobs(a,"office",d.m_officeData,true);
            Jobs(a,"services",d.m_playerData,true);
            return CommandResult.FromJson(a.Append("}}").ToString());
        }

        private static void Numbers(StringBuilder a,int[] values)
        {
            a.Append('[');
            for(int i=0;i<values.Length;i++)
            {
                if(i>0)a.Append(',');
                a.Append(values[i]);
            }
            a.Append(']');
        }

        internal static CommandResult CommissionOffice(string body)
        {
            if(!NagoyaMapJob.CanEditNativeMap || !SimulationManager.instance.SimulationPaused ||
                NagoyaMapJob.RequestedMap==null || (!NagoyaMapJob.RequestedMap.StartsWith("Nagoya-PLATEAU17280-20261127-Coexist",StringComparison.Ordinal) &&
                !NagoyaWideZoning.IsDeeperSave(NagoyaMapJob.RequestedMap)))
                return CommandResult.Fail("Pause the Nagoya employment trial first.");
            int id=(int)JsonUtil.GetNumber(body,"building",0);
            int limit=(int)JsonUtil.GetNumber(body,"count",0);
            var buildings=BuildingManager.instance.m_buildings.m_buffer;
            if(id<1 || id>=buildings.Length || limit<1 || limit>3)
                return CommandResult.Fail("Select a native office and one through three participants.");
            Building target=buildings[id];
            if(target.Info==null || !(target.Info.m_buildingAI is OfficeBuildingAI) || target.m_accessSegment==0 ||
                (target.m_flags&(Building.Flags.Abandoned|Building.Flags.Deleted|Building.Flags.Completed))!=Building.Flags.Completed)
                return CommandResult.Fail("The surveyed office is not available.");
            var ai=(OfficeBuildingAI)target.Info.m_buildingAI;
            var places=new int[4];
            ai.CalculateWorkplaceCount(target.Info.m_class.m_level,new Randomizer(id),target.Width,target.Length,
                out places[0],out places[1],out places[2],out places[3]);
            var people=CitizenManager.instance.m_citizens.m_buffer;
            for(int i=1;i<people.Length;i++)
            {
                Citizen already=people[i];
                if(already.m_workBuilding==id && (already.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead))==Citizen.Flags.Created)
                    places[(int)already.EducationLevel]--;
            }
            var candidates=new List<uint>();
            for(uint i=1;i<people.Length;i++)
            {
                Citizen c=people[i];
                if((c.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead|Citizen.Flags.Student|Citizen.Flags.Tourist))!=Citizen.Flags.Created ||
                    c.m_homeBuilding==0 || c.m_workBuilding==id || c.Age<Citizen.AGE_LIMIT_TEEN || c.Age>=Citizen.AGE_LIMIT_ADULT ||
                    c.m_instance!=0 || c.m_vehicle!=0 || c.CurrentLocation!=Citizen.Location.Home)continue;
                int q=(int)c.EducationLevel;
                Building source=buildings[c.m_homeBuilding];
                if(q<1 || q>3 || places[q]<=0 || source.m_accessSegment==0 ||
                    (source.m_position-target.m_position).sqrMagnitude>4200f*4200f)
                    continue;
                // Prefer adults already looking for work. A transfer from a retail job is
                // eligible only when a real coworker remains at the original shop.
                if(c.m_workBuilding!=0)
                {
                    Building previous=buildings[c.m_workBuilding];
                    if(previous.Info==null || previous.Info.m_class.m_service!=ItemClass.Service.Commercial ||
                        WorkMembers(c.m_workBuilding,people)<3)
                        continue;
                }
                candidates.Add(i);
            }
            candidates.Sort(delegate(uint a,uint b) {
                Citizen ca=people[a],cb=people[b];
                int unemployed=(ca.m_workBuilding!=0?1:0)-(cb.m_workBuilding!=0?1:0);
                if(unemployed!=0)return unemployed;
                float da=(buildings[ca.m_homeBuilding].m_position-target.m_position).sqrMagnitude;
                float db=(buildings[cb.m_homeBuilding].m_position-target.m_position).sqrMagnitude;
                return da.CompareTo(db);
            });
            var result=new StringBuilder("{\"ok\":true,\"target\":").Append(id).Append(",\"workers\":[");
            bool dry=JsonUtil.GetBool(body,"dryRun",true);
            int count=0;
            foreach(uint i in candidates)
            {
                if(count>=limit) break;
                Citizen c=people[i];
                int q=(int)c.EducationLevel;
                if(places[q]<=0)continue;
                ushort from=c.m_workBuilding;
                ushort home=c.m_homeBuilding;
                if(!dry)
                {
                    people[i].SetWorkplace(i,(ushort)id,0);
                    if(people[i].m_workBuilding!=id)
                    {
                        if(people[i].m_workBuilding!=from)people[i].SetWorkplace(i,from,0);
                        continue;
                    }
                }
                if(count++>0)result.Append(',');
                places[q]--;
                result.Append("{\"id\":").Append(i).Append(",\"home\":").Append(home)
                    .Append(",\"previousWork\":").Append(from).Append(",\"education\":").Append(q).Append('}');
            }
            return CommandResult.FromJson(result.Append("]}").ToString());
        }

        private static int WorkMembers(ushort building,Citizen[] people)
        {
            var b=BuildingManager.instance.m_buildings.m_buffer[building];
            var units=CitizenManager.instance.m_units.m_buffer;
            uint u=b.m_citizenUnits;
            int employees=0;
            for(int k=0;k<256&&u!=0&&u<units.Length;k++)
            {
                CitizenUnit unit=units[u];
                if((unit.m_flags&CitizenUnit.Flags.Work)!=0&&unit.m_building==building)
                    for(int i=0;i<5;i++)
                    {
                        uint person=unit.GetCitizen(i);
                        if(person!=0&&people[person].m_workBuilding==building&&
                            (people[person].m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead))==Citizen.Flags.Created)
                            employees++;
                    }
                if(employees>=3) break;
                u=unit.m_nextUnit;
            }
            return employees;
        }

        internal static CommandResult WorkerTrips(string body)
        {
            if(!NagoyaMapJob.CanEditNativeMap||!SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the verified Nagoya map first.");
            int id=(int)JsonUtil.GetNumber(body,"building",0);
            var buildings=BuildingManager.instance.m_buildings.m_buffer;
            if(id<=0||id>=buildings.Length||buildings[id].Info==null||
                !(buildings[id].Info.m_buildingAI is OfficeBuildingAI) || buildings[id].m_accessSegment==0)
                return CommandResult.Fail("Use the verified native office.");
            var people=CitizenManager.instance.m_citizens.m_buffer;
            var run=new StringBuilder("{\"ok\":true,\"departures\":[");
            int count=0;
            for(uint i=1;i<people.Length&&count<3;i++)
            {
                Citizen c=people[i];
                if(c.m_workBuilding!=id||c.m_homeBuilding==0 || c.m_instance!=0||c.m_vehicle!=0 ||
                   (c.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead|Citizen.Flags.Student))!=Citizen.Flags.Created||
                   c.CurrentLocation!=Citizen.Location.Home)continue;
                CitizenInfo info=c.GetCitizenInfo(i);
                if(info==null || !(info.m_citizenAI is ResidentAI))continue;
                var native = (ResidentAI)info.m_citizenAI;
                if (!native.StartMoving(i, ref people[i], c.m_homeBuilding, (ushort)id) || people[i].m_instance == 0)
                    continue;
                if(count++>0)run.Append(',');
                run.Append("{\"id\":").Append(i).Append(",\"home\":").Append(c.m_homeBuilding)
                    .Append(",\"instance\":").Append(people[i].m_instance).Append('}');
            }
            return CommandResult.FromJson(run.Append("]}").ToString());
        }

        internal static CommandResult ReadSites(string body)
        {
            var keys=JsonUtil.GetObjectArray(body,"buildings");
            if(keys.Count<1||keys.Count>40)return CommandResult.Fail("Select one to 40 sites to observe.");
            var pool=BuildingManager.instance.m_buildings.m_buffer;
            var people=CitizenManager.instance;
            var all=new HashSet<ushort>();
            var a=new StringBuilder("{\"ok\":true,\"buildings\":[");
            foreach(string raw in keys)
            {
                int id=(int)JsonUtil.GetNumber(raw,"id",0);
                if(id<1||id>=pool.Length) return CommandResult.Fail("Invalid site id.");
                Building b=pool[id];
                if(b.Info==null||(b.m_flags&Building.Flags.Created)==0)continue;
                if(!all.Add((ushort)id))continue;
                if(a[a.Length-1]!='[')a.Append(',');
                var slots=new int[4];
                var present=new int[4];
                var qualified=new int[4];
                bool trackJobs=b.Info.m_buildingAI is PrivateBuildingAI;
                uint unit=b.m_citizenUnits;
                for(int loop=0;loop<2048&&unit!=0&&unit<people.m_units.m_buffer.Length;loop++)
                {
                    CitizenUnit u=people.m_units.m_buffer[unit];
                    if((u.m_flags&CitizenUnit.Flags.Work)!=0 && u.m_building==id)
                    {
                        for(int k=0;k<5;k++)
                        {
                            uint person=u.GetCitizen(k);
                            if(person==0)continue;
                            Citizen c=people.m_citizens.m_buffer[person];
                            if((c.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead|Citizen.Flags.Student))!=Citizen.Flags.Created||c.m_workBuilding!=id)
                                continue;
                            int ed=(int)c.EducationLevel;
                            if(ed<0||ed>3)continue;
                            slots[ed]++;
                            if(c.CurrentLocation==Citizen.Location.Work)present[ed]++;
                        }
                    }
                    unit=u.m_nextUnit;
                }
                if(trackJobs)
                {
                    var rand=new Randomizer(id);
                    ((PrivateBuildingAI)b.Info.m_buildingAI).CalculateWorkplaceCount(b.Info.m_class.m_level,rand,b.Width,b.Length,
                        out qualified[0],out qualified[1],out qualified[2],out qualified[3]);
                }
                a.Append("{\"id\":").Append(id).Append(",\"prefab\":\"").Append(JsonUtil.Escape(b.Info.name))
                    .Append("\",\"ai\":\"").Append(b.Info.m_buildingAI.GetType().Name).Append("\",\"active\":")
                    .Append(JsonUtil.Bool((b.m_flags&Building.Flags.Active)!=0))
                    .Append(",\"completed\":").Append(JsonUtil.Bool((b.m_flags&Building.Flags.Completed)!=0))
                    .Append(",\"abandoned\":").Append(JsonUtil.Bool((b.m_flags&Building.Flags.Abandoned)!=0))
                    .Append(",\"road\":").Append(b.m_accessSegment).Append(",\"rate\":").Append(b.m_productionRate)
                    .Append(",\"buffer1\":").Append(b.m_customBuffer1).Append(",\"buffer2\":").Append(b.m_customBuffer2)
                    .Append(",\"problems\":\"").Append(JsonUtil.Escape(b.m_problems.IsNone?"":b.m_problems.ToString()))
                    .Append("\",\"slots\":");Numbers(a,qualified);
                a.Append(",\"workers\":");Numbers(a,slots);
                a.Append(",\"atWork\":");Numbers(a,present);
                a.Append('}');
            }
            a.Append("],\"cargo\":[");
            var cars=VehicleManager.instance.m_vehicles.m_buffer;
            int printed=0;
            for(int i=1;i<cars.Length&&printed<200;i++)
            {
                var car=cars[i];
                if((car.m_flags&(Vehicle.Flags.Created|Vehicle.Flags.Spawned))!=(Vehicle.Flags.Created|Vehicle.Flags.Spawned)
                    || car.Info==null || !(car.Info.m_vehicleAI is CargoTruckAI)
                    || (!all.Contains(car.m_sourceBuilding)&&!all.Contains(car.m_targetBuilding)))continue;
                if(printed++>0)a.Append(',');
                a.Append("{\"id\":").Append(i).Append(",\"source\":").Append(car.m_sourceBuilding)
                    .Append(",\"target\":").Append(car.m_targetBuilding).Append(",\"load\":").Append(car.m_transferSize)
                    .Append(",\"material\":\"").Append(((TransferManager.TransferReason)car.m_transferType).ToString())
                    .Append("\",\"path\":").Append(car.m_path).Append('}');
            }
            return CommandResult.FromJson(a.Append("]}").ToString());
        }
    }
}

