using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using ColossalFramework.Math;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class ZoneGroundCheck
    {
        private sealed class Person
        {
            internal ushort Id;
            internal uint Citizen;
            internal ushort End;
        }
        private static readonly List<Person> people=new List<Person>();

        private static MethodInfo Method(string type,string name)
        {
            var dll=Array.Find(AppDomain.CurrentDomain.GetAssemblies(),delegate(Assembly a)
            {return a.GetName().Name=="DualRoadAccess";});
            if (dll==null) throw new InvalidOperationException("Enable Dual Road Access.");
            return dll.GetType("DualRoadAccess."+type,true).GetMethod(name,BindingFlags.Public|BindingFlags.Static);
        }

        internal static CommandResult Survey()
        {
            return CommandResult.FromJson((string)Method("ZoneGround","Survey").Invoke(null,new object[0]));
        }

        internal static CommandResult Inspect(string body)
        {
            ushort a=(ushort)JsonUtil.GetNumber(body,"first",0),b=(ushort)JsonUtil.GetNumber(body,"last",0);
            return CommandResult.FromJson((string)Method("ZoneGround","Inspect").Invoke(null,new object[]{a,b}));
        }

        internal static CommandResult Residents(string body)
        {
            var read=Method("ZoneTransit","Read");
            var flags=BindingFlags.NonPublic|BindingFlags.Static;
            var examples=(System.Collections.IDictionary)read.DeclaringType.GetField("examples",flags).GetValue(null);
            var roster=CitizenManager.instance;
            var citizens=roster.m_citizens.m_buffer;
            var instances=roster.m_instances.m_buffer;
            float x=JsonUtil.GetNumber(body,"x",0),z=JsonUtil.GetNumber(body,"z",0);
            float radius=Mathf.Clamp(JsonUtil.GetNumber(body,"radius",220),32,360);
            var buildings=BuildingManager.instance.m_buildings.m_buffer;
            var nearby=new HashSet<ushort>();
            for(int i=1;i<buildings.Length;i++)
            {
                Building b=buildings[i];
                if ((b.m_flags&Building.Flags.Created)==0 || b.Info==null) continue;
                float dx=b.m_position.x-x,dz=b.m_position.z-z;
                if(dx*dx+dz*dz<radius*radius)nearby.Add((ushort)i);
            }
            var json=new StringBuilder("{\"ok\":true,\"frame\":").Append(SimulationManager.instance.m_currentFrameIndex);
            uint watch=(uint)JsonUtil.GetNumber(body,"watch",0);
            if(watch!=0)
            {
                var decision=Method("ZoneTransit","ObserveDecision");
                var value=(string)decision.Invoke(null,new object[]{watch,JsonUtil.GetBool(body,"reset",false)});
                json.Append(",\"decision\":\"").Append(JsonUtil.Escape(value)).Append('"');
            }
            json.Append(",\"trips\":[");
            foreach(System.Collections.DictionaryEntry item in examples)
            {
                ushort id=(ushort)item.Key;
                uint person=(uint)item.Value.GetType().GetField("Citizen",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(item.Value);
                if(person==0 || person>=citizens.Length)continue;
                Citizen c=citizens[person];
                if((c.m_flags&Citizen.Flags.Created)==0 || c.m_homeBuilding==0)continue;
                if(json[json.Length-1]!='[')json.Append(',');
                CitizenInstance live=instances[id];
                bool present=(live.m_flags&CitizenInstance.Flags.Created)!=0&&live.m_citizen==person;
                Vector3 p=present?live.GetLastFramePosition():Vector3.zero;
                json.Append("{\"id\":").Append(person).Append(",\"instance\":").Append(id)
                    .Append(",\"home\":").Append(c.m_homeBuilding).Append(",\"work\":").Append(c.m_workBuilding)
                    .Append(",\"visit\":").Append(c.m_visitBuilding)
                    .Append(",\"source\":").Append(present?live.m_sourceBuilding:0)
                    .Append(",\"target\":").Append(present?live.m_targetBuilding:0)
                    .Append(",\"location\":\"").Append(c.CurrentLocation).Append("\"")
                    .Append(",\"walking\":").Append(JsonUtil.Bool(present&&(live.m_flags&(CitizenInstance.Flags.Character|CitizenInstance.Flags.RidingBicycle))==CitizenInstance.Flags.Character))
                    .Append(",\"x\":").Append(JsonUtil.Number(p.x)).Append(",\"z\":").Append(JsonUtil.Number(p.z))
                    .Append(",\"path\":").Append((string)read.Invoke(null,new object[]{id})).Append('}');
            }
            json.Append("],\"members\":[");
            if(JsonUtil.GetBool(body,"members",false) && nearby.Count!=0)
                for(uint id=1;id<citizens.Length;id++)
                {
                    Citizen c=citizens[id];
                    if((c.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead|Citizen.Flags.Tourist))!=Citizen.Flags.Created||
                        c.m_homeBuilding==0||!nearby.Contains(c.m_homeBuilding)&&!nearby.Contains(c.m_workBuilding))continue;
                    if(json[json.Length-1]!='[')json.Append(',');
                    json.Append("{\"id\":").Append(id).Append(",\"home\":").Append(c.m_homeBuilding)
                        .Append(",\"work\":").Append(c.m_workBuilding).Append(",\"instance\":").Append(c.m_instance)
                        .Append(",\"location\":\"").Append(c.CurrentLocation).Append("\"}");
                }
            return CommandResult.FromJson(json.Append("]}").ToString());
        }

        internal static CommandResult Start(string body)
        {
            if (!SimulationManager.instance.SimulationPaused || people.Count!=0)
                return CommandResult.Fail("Pause before the ground movement test.");
            PathUnit.Position a=Position(body,"roadA","laneA","offsetA");
            PathUnit.Position b=Position(body,"roadB","laneB","offsetB");
            ushort na=(ushort)JsonUtil.GetNumber(body,"first",0),nb=(ushort)JsonUtil.GetNumber(body,"last",0);
            if (a.m_segment==0 || b.m_segment==0 || a.m_segment==b.m_segment || na==0 || nb==0)
                return CommandResult.Fail("Pass an audited pair of original road sidewalks.");
            MethodInfo start=Method("ZoneTransit","StartTestTrip");
            var cm=CitizenManager.instance;
            CitizenInfo prefab=null;
            for (int i=1;i<cm.m_instances.m_buffer.Length;i++)
            {
                CitizenInstance donor=cm.m_instances.m_buffer[i];
                if (donor.m_citizen!=0 && donor.Info!=null && donor.Info.m_citizenAI is ResidentAI)
                {prefab=donor.Info;break;}
            }
            if (prefab==null) return CommandResult.Fail("No resident prefab is available.");
            if (!Spawn(a,b,nb,prefab,start) || !Spawn(b,a,na,prefab,start))
            {
                Finish(true);
                return CommandResult.Fail("The ordinary route planner did not recognize both zoned directions.");
            }
            return Finish(false);
        }

        private static PathUnit.Position Position(string body,string road,string lane,string offset)
        {
            return new PathUnit.Position{m_segment=(ushort)JsonUtil.GetNumber(body,road,0),
                m_lane=(byte)JsonUtil.GetNumber(body,lane,0),m_offset=(byte)JsonUtil.GetNumber(body,offset,0)};
        }

        private static Vector3 OnRoad(PathUnit.Position p)
        {
            float t=p.m_offset/255f;
            var lane=NetManager.instance.m_lanes.m_buffer[PathManager.GetLaneID(p)];
            float adjusted= t>.5f ? Mathf.Max(.1f,t-.19f) : Mathf.Min(.9f,t+.19f);
            return lane.CalculatePosition(adjusted);
        }

        private static bool Spawn(PathUnit.Position origin,PathUnit.Position goal,ushort end,
            CitizenInfo prefab,MethodInfo start)
        {
            var cm=CitizenManager.instance;
            var sim=SimulationManager.instance;
            uint person;
            ushort id;
            if (!cm.CreateCitizen(out person,70,0,ref sim.m_randomizer)) return false;
            if (!cm.CreateCitizenInstance(out id,ref sim.m_randomizer,prefab,person))
            {cm.ReleaseCitizen(person);return false;}
            people.Add(new Person{Citizen=person,Id=id,End=goal.m_segment});
            Vector3 from=OnRoad(origin),to=OnRoad(goal);
            var pool=cm.m_instances.m_buffer;
            var frame=new CitizenInstance.Frame{m_position=from,m_rotation=Quaternion.LookRotation((to-from).normalized)};
            pool[id].m_frame0=pool[id].m_frame1=pool[id].m_frame2=pool[id].m_frame3=frame;
            pool[id].m_targetBuilding=end;
            pool[id].m_targetPos=from;
            pool[id].m_flags|=CitizenInstance.Flags.TargetIsNode|CitizenInstance.Flags.CannotUseTransport|CitizenInstance.Flags.CannotUseTaxi;
            cm.m_citizens.m_buffer[person].CurrentLocation=Citizen.Location.Moving;
            return (bool)start.Invoke(null,new object[]{id,from,to});
        }

        internal static CommandResult Finish(bool clear)
        {
            MethodInfo read=Method("ZoneTransit","Read");
            var cm=CitizenManager.instance;
            var pathPool=PathManager.instance.m_pathUnits.m_buffer;
            var body=new StringBuilder("{\"ok\":true,\"people\":[");
            for (int i=0;i<people.Count;i++)
            {
                Person tracked=people[i];
                CitizenInstance live=cm.m_instances.m_buffer[tracked.Id];
                bool exists=live.m_citizen==tracked.Citizen&&(live.m_flags&CitizenInstance.Flags.Created)!=0;
                Vector3 pos=exists?live.GetLastFramePosition():Vector3.zero;
                bool pedestrian=exists&&(live.m_flags&(CitizenInstance.Flags.Character|CitizenInstance.Flags.RidingBicycle))==
                    CitizenInstance.Flags.Character;
                bool roadB=false;
                PathUnit.Position point;
                if (exists&&live.m_path!=0&&pathPool[live.m_path].GetPosition(
                    live.m_pathPositionIndex==byte.MaxValue?0:live.m_pathPositionIndex>>1,out point))
                    roadB=point.m_segment==tracked.End;
                if (i!=0) body.Append(',');
                body.Append("{\"citizen\":").Append(tracked.Citizen).Append(",\"instance\":").Append(tracked.Id)
                    .Append(",\"walking\":").Append(JsonUtil.Bool(pedestrian)).Append(",\"backOnRoad\":").Append(JsonUtil.Bool(roadB))
                    .Append(",\"x\":").Append(JsonUtil.Number(pos.x)).Append(",\"z\":").Append(JsonUtil.Number(pos.z))
                    .Append(",\"planned\":").Append((string)read.Invoke(null,new object[]{tracked.Id})).Append('}');
                if (clear&&(cm.m_citizens.m_buffer[tracked.Citizen].m_flags&Citizen.Flags.Created)!=0)
                {
                    if (exists) cm.ReleaseCitizenInstance(tracked.Id);
                    cm.ReleaseCitizen(tracked.Citizen);
                }
            }
            if (clear) people.Clear();
            return CommandResult.FromJson(body.Append("]}").ToString());
        }
    }
}
