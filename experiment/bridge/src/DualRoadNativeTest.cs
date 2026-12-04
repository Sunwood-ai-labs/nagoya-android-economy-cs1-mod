using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class DualRoadNativeTest
    {
        private struct Trial
        {
            internal string Label;
            internal ushort Building;
            internal ushort Goal;
            internal uint Path;
        }

        private static readonly List<Trial> trials = new List<Trial>();

        internal static CommandResult Begin()
        {
            if (!SimulationManager.instance.SimulationPaused || trials.Count!=0)
                return CommandResult.Fail("Start the route test in a paused city, without another active test.");
            Assembly assembly=Array.Find(AppDomain.CurrentDomain.GetAssemblies(),
                delegate(Assembly item) { return item.GetName().Name=="DualRoadAccess"; });
            if (assembly==null) return CommandResult.Fail("The standalone Dual Road Access assembly is not loaded.");
            MethodInfo alternative=assembly.GetType("DualRoadAccess.RearFrontage",true).GetMethod(
                "TryAlternate",BindingFlags.Static|BindingFlags.NonPublic);
            var find=typeof(CitizenAI).GetMethod("StartPathFind",BindingFlags.Instance|BindingFlags.NonPublic,null,
                new[]{typeof(ushort),typeof(CitizenInstance).MakeByRefType(),typeof(Vector3),typeof(Vector3),
                    typeof(VehicleInfo),typeof(bool),typeof(bool)},null);
            var drive=typeof(CarAI).GetMethod("StartPathFind",BindingFlags.Instance|BindingFlags.NonPublic,null,
                new[]{typeof(ushort),typeof(Vehicle).MakeByRefType(),typeof(Vector3),typeof(Vector3),
                    typeof(bool),typeof(bool),typeof(bool)},null);
            CitizenAI walker=null;
            var citizens=CitizenManager.instance.m_instances.m_buffer;
            for (int i=1;i<citizens.Length;i++)
                if (citizens[i].m_citizen!=0 && citizens[i].Info!=null)
                { walker=citizens[i].Info.m_citizenAI; break; }
            if (walker==null) return CommandResult.Fail("The city did not have a usable resident prefab.");
            VehicleInfo truck=null;
            for (uint i=0;i<PrefabCollection<VehicleInfo>.LoadedCount();i++)
            {
                VehicleInfo vehicle=PrefabCollection<VehicleInfo>.GetLoaded(i);
                if (vehicle!=null && vehicle.m_vehicleAI is CargoTruckAI) { truck=vehicle;break; }
            }
            var homes=BuildingManager.instance.m_buildings.m_buffer;
            ushort fixture=0, front=0, rear=0;
            PathUnit.Position frontWalking=default(PathUnit.Position), rearWalking=default(PathUnit.Position);
            Vector3 target=Vector3.zero;
            for (int i=1;i<homes.Length;i++)
            {
                if ((homes[i].m_flags & Building.Flags.Created)==0 || homes[i].m_accessSegment==0) continue;
                Vector3 entrance=homes[i].CalculateAccessPosition(0f,0f);
                PathUnit.Position a;
                if (!PathManager.FindPathPosition(entrance,ItemClass.Service.Road,NetInfo.LaneType.Pedestrian,
                    VehicleInfo.VehicleType.None,VehicleInfo.VehicleCategory.None,false,false,32f,false,true,out a) ||
                    a.m_segment!=homes[i].m_accessSegment) continue;
                PathUnit.Position b;
                if (!Alternate(alternative,(ushort)i,entrance,a,NetInfo.LaneType.Pedestrian,VehicleInfo.VehicleType.None,
                    VehicleInfo.VehicleCategory.None,out b)) continue;
                if (!HasRoom(a) || !HasRoom(b)) continue;
                fixture=(ushort)i; front=a.m_segment; rear=b.m_segment; target=entrance;
                frontWalking=a;rearWalking=b;break;
            }
            if (fixture==0) return CommandResult.Fail("No native building satisfied both street-frontage and routing checks.");
            AddWalking(find,walker,fixture,frontWalking,target,"walking-front");
            AddWalking(find,walker,fixture,rearWalking,target,"walking-rear");
            if (truck!=null)
            {
                PathUnit.Position a,b;
                if (PathManager.FindPathPosition(target,ItemClass.Service.Road,
                    NetInfo.LaneType.Vehicle|NetInfo.LaneType.TransportVehicle,truck.m_vehicleType,truck.vehicleCategory,
                    false,false,32f,false,false,out a) && a.m_segment==front &&
                    Alternate(alternative,fixture,target,a,NetInfo.LaneType.Vehicle|NetInfo.LaneType.TransportVehicle,
                        truck.m_vehicleType,truck.vehicleCategory,out b))
                {
                    AddTruck(drive,truck,fixture,a,target,"truck-front",-.35f);
                    AddTruck(drive,truck,fixture,a,target,"truck-front",.35f);
                    AddTruck(drive,truck,fixture,b,target,"truck-rear",-.35f);
                    AddTruck(drive,truck,fixture,b,target,"truck-rear",.35f);
                }
            }
            return CommandResult.FromJson("{\"ok\":true,\"building\":"+fixture+",\"front\":"+front+",\"rear\":"+rear+
                ",\"x\":"+JsonUtil.Number(homes[fixture].m_position.x)+",\"z\":"+JsonUtil.Number(homes[fixture].m_position.z)+
                ",\"attempts\":"+trials.Count+"}");
        }

        private static bool Alternate(MethodInfo method,ushort building,Vector3 site,PathUnit.Position start,
            NetInfo.LaneType lanes,VehicleInfo.VehicleType vehicles,VehicleInfo.VehicleCategory categories,
            out PathUnit.Position alternative)
        {
            object[] args={building,site,start,lanes,vehicles,categories,false,default(PathUnit.Position)};
            bool ok=(bool)method.Invoke(null,args);
            alternative=(PathUnit.Position)args[7];
            return ok;
        }

        private static bool HasRoom(PathUnit.Position p)
        {
            var segment=NetManager.instance.m_segments.m_buffer[p.m_segment];
            return segment.m_averageLength>18f;
        }

        private static Vector3 Approach(PathUnit.Position p, float offset)
        {
            uint id=PathManager.GetLaneID(p);
            float t=p.m_offset/255f;
            return NetManager.instance.m_lanes.m_buffer[id].m_bezier.Position(Mathf.Clamp(t+(offset!=0f?offset:t>.5f?-.35f:.35f),.04f,.96f));
        }

        private static void AddWalking(MethodInfo method,CitizenAI ai,ushort home,PathUnit.Position approach,
            Vector3 end,string tag)
        {
            var data=new CitizenInstance{m_targetBuilding=home};
            object[] args={(ushort)0,data,Approach(approach,0f),end,null,false,false};
            method.Invoke(ai,args);
            trials.Add(new Trial{Label=tag,Building=home,Goal=approach.m_segment,Path=((CitizenInstance)args[1]).m_path});
        }

        private static void AddTruck(MethodInfo method,VehicleInfo prefab,ushort home,PathUnit.Position approach,
            Vector3 end,string tag,float offset)
        {
            var data=new Vehicle{Info=prefab,m_targetBuilding=home,m_flags=Vehicle.Flags.Spawned};
            object[] args={(ushort)0,data,Approach(approach,offset),end,true,false,false};
            method.Invoke(prefab.m_vehicleAI,args);
            trials.Add(new Trial{Label=tag,Building=home,Goal=approach.m_segment,Path=((Vehicle)args[1]).m_path});
        }

        internal static CommandResult Finish(bool clear)
        {
            var paths=PathManager.instance;
            var pool=paths.m_pathUnits.m_buffer;
            var output=new StringBuilder("{\"ok\":true,\"trials\":[");
            bool first=true;
            foreach (Trial trial in trials)
            {
                bool ready=trial.Path!=0 && (pool[trial.Path].m_pathFindFlags&PathUnit.FLAG_READY)!=0;
                ushort start=0,end=0;
                for (uint unit=trial.Path,count=0;ready && unit!=0 && unit<pool.Length && count<64;unit=pool[unit].m_nextPathUnit,count++)
                {
                    for (int slot=0;slot<pool[unit].m_positionCount && slot<PathUnit.MAX_POSITIONS;slot++)
                    {
                        ushort segment=pool[unit].GetPosition(slot).m_segment;
                        if (start==0) start=segment;
                        end=segment;
                    }
                }
                if (!first) output.Append(',');
                first=false;
                output.Append("{\"mode\":\"").Append(trial.Label).Append("\",\"building\":").Append(trial.Building)
                    .Append(",\"expected\":").Append(trial.Goal).Append(",\"start\":").Append(start)
                    .Append(",\"end\":").Append(end).Append(",\"ready\":").Append(JsonUtil.Bool(ready))
                    .Append(",\"pass\":").Append(JsonUtil.Bool(ready && end==trial.Goal)).Append('}');
                if (clear && trial.Path!=0) paths.ReleasePath(trial.Path);
            }
            if (clear) trials.Clear();
            return CommandResult.FromJson(output.Append("]}").ToString());
        }
    }
}
