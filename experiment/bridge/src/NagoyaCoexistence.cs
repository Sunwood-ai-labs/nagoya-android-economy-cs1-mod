using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using ColossalFramework.Math;
using HarmonyLib;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaCoexistence
    {
        private const string City = "Nagoya-Coexistence-17280";
        private const string Ledger = "NagoyaCitywide-Coexist-17280";
        private const string Prefix = "Nagoya-PLATEAU17280-20261127-Coexist";
        private const string PatchId = "sunwood.nagoya.coexistence-unlimited-money";
        private static readonly bool Requested = Array.IndexOf(Environment.GetCommandLineArgs(),"-nagoya-coexistence")>=0;
        private static readonly string Root = DataPath.At(@"road-plan-width9m-v1\full-map-real-scale-20261126\2026-11-27-coexist-operations\data\runtime");
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static Harmony money;
        private static MonoBehaviour pilot;
        private static GameObject host;
        private static MethodInfo addResident;
        private static MethodInfo refreshResidents;
        private static string error = "";

        private static bool IsTrial()
        {
            return Requested && NagoyaMapJob.CanEditNativeMap && NagoyaMapJob.RequestedMap != null &&
                (NagoyaMapJob.RequestedMap.StartsWith(Prefix,StringComparison.Ordinal) ||
                 NagoyaWideZoning.IsDeeperSave(NagoyaMapJob.RequestedMap) ||
                 NagoyaMapJob.RequestedMap == "Nagoya-PLATEAU17280-20261127-CivicPlacement-15A" ||
                 NagoyaMapJob.RequestedMap == "Nagoya-PLATEAU17280-20261127-PlateauCivicServices-15");
        }

        internal static void Start()
        {
            if (!IsTrial() || money != null || pilot != null) return;
            try
            {
                SimulationManager.instance.m_metaData.m_CityName=City;
                if(!NagoyaEconomyTrial.Enabled)
                {
                    money=new Harmony(PatchId);
                money.Patch(typeof(EconomyWrapper).GetMethod("OnUpdateMoneyAmount",Instance,null,new[]{typeof(long)},null),
                    new HarmonyMethod(typeof(NagoyaCoexistence).GetMethod("Balance",Static)),null,null,null);
                money.Patch(typeof(EconomyWrapper).GetMethod("OnPeekResource",Instance,null,
                    new[]{typeof(EconomyManager.Resource),typeof(int).MakeByRefType()},null),
                    new HarmonyMethod(typeof(NagoyaCoexistence).GetMethod("Peek",Static)),null,null,null);
                }
                LaunchPilot();
            }
            catch(Exception ex)
            {
                error=ex.GetBaseException().Message;
                if (host!=null) UnityEngine.Object.Destroy(host);
                pilot=null;
                Debug.LogException(ex);
            }
        }

        private static bool Balance(ref long __result)
        {
            if (!IsTrial()) return true;
            __result=long.MaxValue;
            return false;
        }

        private static bool Peek(ref bool __result)
        {
            if (!IsTrial()) return true;
            __result=true;
            return false;
        }

        private static void LaunchPilot()
        {
            Assembly assembly=Array.Find(AppDomain.CurrentDomain.GetAssemblies(),
                a=>a.GetName().Name=="NagoyaAndroidDemo");
            if (assembly==null) throw new InvalidOperationException("Nagoya Android Economy MOD is not loaded.");
            var sceneType=assembly.GetType("NagoyaRoadDelivery.CitywideScene",true);
            var pilotType=assembly.GetType("NagoyaRoadDelivery.AndroidLifePilot",true);
            var ledger=assembly.GetType("NagoyaRoadDelivery.NativeCityLedger",true);
            var loadModel=sceneType.GetMethod("LoadAndroid",Instance);
            var initialize=pilotType.GetMethod("Initialize",Instance);
            addResident=pilotType.GetMethod("CreateResident",Instance,null,
                new[]{typeof(ushort),typeof(uint),typeof(ushort),typeof(Citizen.Gender),typeof(Randomizer).MakeByRefType()},null);
            refreshResidents=pilotType.GetMethod("UpdateResidentIds",Instance);
            if (loadModel==null || initialize==null || addResident==null || refreshResidents==null)
                throw new MissingMethodException("The installed Android Life runtime lacks its native admission functions.");
            Directory.CreateDirectory(Root);
            ledger.GetMethod("Enter",Static).Invoke(null,new object[]{Ledger});
            host=new GameObject("Nagoya native coexistence pilot");
            MonoBehaviour model=(MonoBehaviour)host.AddComponent(sceneType);
            model.enabled=false; // The pilot supplies actors only; the city uses its native map and road meshes.
            var models=new GameObject("Native resident Android models");
            models.transform.parent=host.transform;
            sceneType.GetField("scene",Instance).SetValue(model,models);
            loadModel.Invoke(model,null);
            pilot=(MonoBehaviour)host.AddComponent(pilotType);
            initialize.Invoke(pilot,new object[]{model,Root,DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ"),null});
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-nagoya-co-creation")>=0 &&
                NagoyaMaxDemand.IsCoCreationSave(NagoyaMapJob.RequestedMap))
            {
                var enable=pilotType.GetMethod("EnableNativeMapDeliveries",Instance);
                if(enable==null) throw new MissingMethodException("The Android Life runtime lacks native map deliveries.");
                enable.Invoke(pilot,null);
            }
            var restore=pilotType.GetMethod("RestoreSavedResidents",Instance);
            var path=pilotType.GetField("root",Instance);
            var restored=pilotType.GetField("restored",Instance);
            var nativeRoot=assembly.GetType("NagoyaRoadDelivery.NativeCityRoadBuilder",true).GetField("Root",Static);
            if (restore==null || path==null || restored==null || nativeRoot==null)
                throw new MissingMethodException("Android Life save restoration is unavailable.");
            var active=pilot;
            SimulationManager.instance.AddAction(delegate {
                // The native restore guard uses the ledger's standard root. Use it only during
                // save restoration, then keep trial commands and telemetry in the trial folder.
                path.SetValue(active,nativeRoot.GetValue(null));
                restored.SetValue(active,false);
                try
                {
                    RecoverFirstCohort(ledger);
                    restore.Invoke(active,null);
                }
                finally { path.SetValue(active,Root); }
            });
        }

        private static void RecoverFirstCohort(Type ledger)
        {
            // The first checkpoint predates the compatible Android save header. Recover only
            // those citizens whose IDs, native home address and household membership still match.
            if (NagoyaMapJob.RequestedMap != Prefix+"-09") return;
            string file=Path.Combine(Path.GetDirectoryName(Root),"recovery-09.json");
            if (!File.Exists(file) || new FileInfo(file).Length>13000) return;
            Type type=ledger.GetNestedType("Android",BindingFlags.NonPublic);
            MethodInfo record=ledger.GetMethod("Record",Static,null,new[]{type},null);
            var manager=CitizenManager.instance;
            foreach(string row in JsonUtil.GetObjectArray(File.ReadAllText(file),"androids"))
            {
                uint id=(uint)JsonUtil.GetNumber(row,"id",0);
                uint unit=(uint)JsonUtil.GetNumber(row,"unit",0);
                ushort home=(ushort)JsonUtil.GetNumber(row,"home",0);
                float battery=JsonUtil.GetNumber(row,"battery",float.NaN);
                if(id==0||unit==0||home==0||id>=manager.m_citizens.m_buffer.Length||unit>=manager.m_units.m_buffer.Length||
                    float.IsNaN(battery)||battery<0||battery>100) continue;
                Citizen c=manager.m_citizens.m_buffer[id];
                CitizenUnit u=manager.m_units.m_buffer[unit];
                if((c.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead))!=Citizen.Flags.Created || c.m_homeBuilding!=home ||
                    u.m_building!=home || (u.m_flags&CitizenUnit.Flags.Home)==0)continue;
                bool contains=false;
                for(int i=0;i<5;i++) if(u.GetCitizen(i)==id) contains=true;
                if(!contains)continue;
                object saved=Activator.CreateInstance(type);
                type.GetField("Id").SetValue(saved,id);
                type.GetField("HomeUnit").SetValue(saved,unit);
                type.GetField("Home").SetValue(saved,home);
                type.GetField("Battery").SetValue(saved,battery);
                record.Invoke(null,new[]{saved});
            }
        }

        internal static void End()
        {
            if(money!=null) money.UnpatchAll(PatchId);
            money=null;
            if(host!=null) UnityEngine.Object.Destroy(host);
            pilot=null;
            error="";
        }

        internal static CommandResult Status()
        {
            var e=EconomyManager.instance;
            int sample=int.MaxValue;
            int peek=e.PeekResource(EconomyManager.Resource.Construction,sample);
            return CommandResult.FromJson("{\"ok\":true,\"active\":"+JsonUtil.Bool(money!=null&&IsTrial())+
                ",\"pilot\":"+JsonUtil.Bool(pilot!=null)+",\"constructionProbe\":"+peek+
                ",\"internalCash\":"+e.InternalCashAmount+",\"displayCash\":"+e.LastCashAmount+
                ",\"city\":\""+JsonUtil.Escape(SimulationManager.instance.m_metaData.m_CityName)+
                "\",\"error\":\""+JsonUtil.Escape(error)+"\"}");
        }

        internal static CommandResult Admit(string body)
        {
            if (!IsTrial() || !SimulationManager.instance.SimulationPaused || pilot==null)
                return CommandResult.Fail("A paused Nagoya coexistence save with Android Life loaded is required.");
            int target=(int)JsonUtil.GetNumber(body,"count",0);
            float x=JsonUtil.GetNumber(body,"x",float.NaN), z=JsonUtil.GetNumber(body,"z",float.NaN);
            float radius=JsonUtil.GetNumber(body,"radius",0);
            if(target<1 || target>24 || float.IsNaN(x) || float.IsNaN(z) || radius<50 || radius>1800)
                return CommandResult.Fail("Select a district and one to 24 trial residents.");
            var citizens=CitizenManager.instance;
            var homes=BuildingManager.instance.m_buildings.m_buffer;
            var residents=(uint[])pilot.GetType().GetField("residents",Instance).GetValue(pilot);
            var known=new HashSet<uint>(residents);
            var result=new StringBuilder("{\"ok\":true,\"admissions\":[");
            int count=0;
            Randomizer random=new Randomizer(27112026);
            for (int i=1;i<homes.Length && count<target;i++)
            {
                var b=homes[i];
                const Building.Flags flags=Building.Flags.Created|Building.Flags.Completed|Building.Flags.Active;
                if ((b.m_flags&(flags|Building.Flags.Deleted|Building.Flags.Abandoned))!=flags ||
                    b.Info==null || !(b.Info.m_buildingAI is ResidentialBuildingAI) || b.m_accessSegment==0) continue;
                Vector2 d=new Vector2(b.m_position.x-x,b.m_position.z-z);
                if (d.sqrMagnitude>radius*radius) continue;
                uint u=b.m_citizenUnits;
                for (int step=0;step<512 && u!=0 && u<citizens.m_units.m_buffer.Length;step++)
                {
                    CitizenUnit unit=citizens.m_units.m_buffer[u];
                    if((unit.m_flags&CitizenUnit.Flags.Home)!=0 && unit.m_building==i)
                    {
                        bool androidHere=false;
                        int human=0,slots=0;
                        for (int slot=0;slot<5;slot++)
                        {
                            uint id=unit.GetCitizen(slot);
                            if(id==0){slots++;continue;}
                            androidHere|=known.Contains(id);
                            Citizen person=citizens.m_citizens.m_buffer[id];
                            if(!known.Contains(id)&& person.m_homeBuilding==i &&
                                (person.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead))==Citizen.Flags.Created) human++;
                        }
                        if(human>0 && slots>0 && !androidHere)
                        {
                            object[] args={(ushort)i,u,(ushort)0,count%2==0?Citizen.Gender.Male:Citizen.Gender.Female,random};
                            uint admitted=(uint)addResident.Invoke(pilot,args);
                            random=(Randomizer)args[4];
                            if(admitted==0) {u=unit.m_nextUnit;continue;}
                            if(count++>0)result.Append(',');
                            known.Add(admitted);
                            result.Append("{\"citizen\":").Append(admitted).Append(",\"home\":").Append(i)
                                .Append(",\"unit\":").Append(u).Append(",\"humanHousemates\":").Append(human).Append('}');
                            break;
                        }
                    }
                    u=unit.m_nextUnit;
                }
            }
            refreshResidents.Invoke(pilot,null);
            return CommandResult.FromJson(result.Append("]}").ToString());
        }

        internal static CommandResult TrialJobs(string body)
        {
            if (!IsTrial() || pilot==null || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the verified Android Life trial first.");
            int limit=(int)JsonUtil.GetNumber(body,"count",8);
            if (limit<1||limit>12) return CommandResult.Fail("Select one to twelve supervised trial assignments.");
            var manager=CitizenManager.instance;
            var buildings=BuildingManager.instance.m_buildings.m_buffer;
            var all=(uint[])pilot.GetType().GetField("residents",Instance).GetValue(pilot);
            var cohort=new HashSet<uint>(all);
            var vacancies=new List<ushort>();
            for(int i=1;i<buildings.Length;i++)
            {
                Building b=buildings[i];
                const Building.Flags working=Building.Flags.Created|Building.Flags.Completed|Building.Flags.Active;
                if ((b.m_flags&(working|Building.Flags.Deleted|Building.Flags.Abandoned))!=working ||
                    b.Info==null || b.m_accessSegment==0) continue;
                ItemClass.Service service=b.Info.m_class.m_service;
                if(service!=ItemClass.Service.Commercial&&service!=ItemClass.Service.Office&&service!=ItemClass.Service.Industrial)continue;
                if(OpenTeam((ushort)i,cohort))vacancies.Add((ushort)i);
            }
            var used=new HashSet<ushort>();
            var result=new StringBuilder("{\"ok\":true,\"assignments\":[");
            int count=0;
            foreach(uint id in all)
            {
                if(count>=limit)break;
                Citizen person=manager.m_citizens.m_buffer[id];
                if ((person.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead|Citizen.Flags.Student))!=Citizen.Flags.Created ||
                    person.m_homeBuilding==0||person.m_workBuilding!=0)continue;
                Vector3 home=buildings[person.m_homeBuilding].m_position;
                var options=new List<ushort>();
                foreach(ushort b in vacancies)
                {
                    float distance=(buildings[b].m_position-home).sqrMagnitude;
                    if(distance>=85*85&&distance<=1350*1350&&!used.Contains(b))options.Add(b);
                }
                options.Sort(delegate(ushort a,ushort b){
                    return (buildings[a].m_position-home).sqrMagnitude.CompareTo((buildings[b].m_position-home).sqrMagnitude);
                });
                foreach(ushort job in options)
                {
                    manager.m_citizens.m_buffer[id].SetWorkplace(id,job,0);
                    if (manager.m_citizens.m_buffer[id].m_workBuilding!=job) continue;
                    int humans=HumanMembers(job,id,cohort,CitizenUnit.Flags.Work,false);
                    if(humans==0)
                    {
                        manager.m_citizens.m_buffer[id].SetWorkplace(id,0,0);
                        continue;
                    }
                    used.Add(job);
                    if(count++>0)result.Append(',');
                    result.Append("{\"id\":").Append(id).Append(",\"home\":").Append(person.m_homeBuilding)
                        .Append(",\"work\":").Append(job).Append(",\"humanCoworkers\":").Append(humans).Append('}');
                    break;
                }
            }
            return CommandResult.FromJson(result.Append("]}").ToString());
        }

        private static bool OpenTeam(ushort building,HashSet<uint> androids)
        {
            var manager=CitizenManager.instance;
            uint unit=BuildingManager.instance.m_buildings.m_buffer[building].m_citizenUnits;
            bool teammate=false,space=false;
            for(int i=0;i<512&&unit!=0&&unit<manager.m_units.m_buffer.Length;i++)
            {
                CitizenUnit slots=manager.m_units.m_buffer[unit];
                if((slots.m_flags&CitizenUnit.Flags.Work)!=0 && slots.m_building==building)
                    for(int k=0;k<5;k++)
                    {
                        uint id=slots.GetCitizen(k);
                        if(id==0){space=true;continue;}
                        Citizen human=manager.m_citizens.m_buffer[id];
                        if(!androids.Contains(id)&&human.m_workBuilding==building &&
                            (human.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead))==Citizen.Flags.Created)teammate=true;
                    }
                if(teammate&&space)return true;
                unit=slots.m_nextUnit;
            }
            return false;
        }

        internal static System.Collections.Generic.HashSet<uint> EconomyAndroidIds()
        {
            var all = (uint[])pilot.GetType().GetField("residents",Instance).GetValue(pilot);
            return new System.Collections.Generic.HashSet<uint>(all);
        }

        internal static CommandResult Relations()
        {
            if(!IsTrial() || pilot==null) return CommandResult.Fail("Android Life trial unavailable.");
            var manager=CitizenManager.instance;
            var all=(uint[])pilot.GetType().GetField("residents",Instance).GetValue(pilot);
            var ids=new HashSet<uint>(all);
            var seenHomes=new HashSet<ushort>();
            var seenWorks=new HashSet<ushort>();
            var result=new StringBuilder("{\"ok\":true,\"androids\":[");
            int emitted=0;
            foreach(uint id in all)
            {
                Citizen person=manager.m_citizens.m_buffer[id];
                if((person.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead))!=Citizen.Flags.Created ||
                    person.m_homeBuilding==0) continue;
                int housemates=HumanMembers(person.m_homeBuilding,id,ids,CitizenUnit.Flags.Home,true);
                int coworkers=person.m_workBuilding==0 ? 0 :
                    HumanMembers(person.m_workBuilding,id,ids,CitizenUnit.Flags.Work,false);
                if(housemates>0)seenHomes.Add(person.m_homeBuilding);
                if(coworkers>0)seenWorks.Add(person.m_workBuilding);
                if(emitted++>0)result.Append(',');
                result.Append("{\"id\":").Append(id).Append(",\"home\":").Append(person.m_homeBuilding)
                    .Append(",\"work\":").Append(person.m_workBuilding).Append(",\"housemates\":").Append(housemates)
                    .Append(",\"coworkers\":").Append(coworkers).Append(",\"instance\":").Append(person.m_instance);
                if(person.m_instance!=0 && person.m_vehicle==0)
                {
                    CitizenInstance instance=manager.m_instances.m_buffer[person.m_instance];
                    Vector3 p=instance.GetLastFramePosition();
                    result.Append(",\"path\":").Append(instance.m_path)
                        .Append(",\"position\":{\"x\":").Append(JsonUtil.Number(p.x))
                        .Append(",\"y\":").Append(JsonUtil.Number(p.y))
                        .Append(",\"z\":").Append(JsonUtil.Number(p.z)).Append('}');
                }
                result.Append('}');
            }
            return CommandResult.FromJson(result.Append("],\"mixedHomeBuildings\":").Append(seenHomes.Count)
                .Append(",\"mixedWorkplaces\":").Append(seenWorks.Count).Append('}').ToString());
        }

        private static int HumanMembers(ushort building,uint subject,HashSet<uint> androids,CitizenUnit.Flags type,bool sameUnit)
        {
            var manager=CitizenManager.instance;
            var homes=BuildingManager.instance.m_buildings.m_buffer;
            uint unit=homes[building].m_citizenUnits;
            int total=0;
            bool found=false;
            for(int i=0;i<1024&&unit!=0&&unit<manager.m_units.m_buffer.Length;i++)
            {
                CitizenUnit c=manager.m_units.m_buffer[unit];
                if((c.m_flags&type)!=0 && c.m_building==building)
                {
                    int humans=0;
                    bool includesSubject=false;
                    for(int k=0;k<5;k++)
                    {
                        uint id=c.GetCitizen(k);
                        if(id==subject)includesSubject=true;
                        if(id==0||androids.Contains(id))continue;
                        Citizen human=manager.m_citizens.m_buffer[id];
                        if((human.m_flags&(Citizen.Flags.Created|Citizen.Flags.Dead))==Citizen.Flags.Created &&
                            (sameUnit ? human.m_homeBuilding : human.m_workBuilding)==building) humans++;
                    }
                    found |= includesSubject;
                    if(!sameUnit||includesSubject)total+=humans;
                }
                unit=c.m_nextUnit;
            }
            return found?total:0;
        }

        private sealed class Plot
        {
            internal string Name;
            internal ItemClass.Zone Zone;
            internal Vector2 Center,Half;
            internal int Cells, Painted;
        }

        internal static CommandResult Zone(string body)
        {
            if (!IsTrial() || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the Nagoya coexistence save before editing zones.");
            bool dry=JsonUtil.GetBool(body,"dryRun",true);
            var args=JsonUtil.GetObjectArray(body,"rectangles");
            if(args.Count<1 || args.Count>16) return CommandResult.Fail("Select one to 16 zoning rectangles.");
            var plots=new List<Plot>();
            foreach(string row in args)
            {
                string key=JsonUtil.GetString(row,"zone","");
                var x=JsonUtil.GetNumber(row,"x",float.NaN);
                var z=JsonUtil.GetNumber(row,"z",float.NaN);
                var width=JsonUtil.GetNumber(row,"width",0);
                var length=JsonUtil.GetNumber(row,"depth",0);
                if (float.IsNaN(x)||float.IsNaN(z)||Mathf.Abs(x)>6500||Mathf.Abs(z)>6500 ||
                    width<16||width>620||length<16||length>620 ||
                    Array.IndexOf(new[]{"ResidentialLow","ResidentialHigh","CommercialLow","CommercialHigh","Office","Industrial"},key)<0)
                    return CommandResult.Fail("A zoning rectangle has invalid dimensions, position or land use.");
                plots.Add(new Plot {Name=JsonUtil.GetString(row,"name",key),Zone=(ItemClass.Zone)Enum.Parse(typeof(ItemClass.Zone),key),
                    Center=new Vector2(x,z),Half=new Vector2(width/2,length/2)});
            }

            var manager=ZoneManager.instance;
            var blocks=manager.m_blocks.m_buffer;
            var changed=new List<ushort>();
            for(int i=1;i<blocks.Length;i++)
            {
                ZoneBlock b=blocks[i];
                if((b.m_flags&ZoneBlock.FLAG_CREATED)==0) continue;
                var position=new Vector2(b.m_position.x,b.m_position.z);
                bool close=false;
                foreach(Plot plot in plots)
                    if(Mathf.Abs(plot.Center.x-position.x)<plot.Half.x+48 && Mathf.Abs(plot.Center.y-position.y)<plot.Half.y+48)
                    {close=true;break;}
                if (!close) continue;
                ulong available=b.m_valid & ~(b.m_shared | b.m_occupied1 | b.m_occupied2);
                if (available==0) continue;
                Vector2 across=new Vector2(Mathf.Cos(b.m_angle),Mathf.Sin(b.m_angle))*8f;
                Vector2 along=new Vector2(across.y,-across.x);
                bool touched=false;
                for(int row=0;row<b.RowCount && row<8;row++)
                    for(int column=0;column<4;column++)
                    {
                        ulong cell=1UL<<(row*8+column);
                        if ((available&cell)==0 || b.GetZone(column,row)!=ItemClass.Zone.Unzoned) continue;
                        Vector2 point=position+across*(column-3.5f)+along*(row-3.5f);
                        foreach(Plot q in plots)
                        {
                            Vector2 delta=point-q.Center;
                            if (Mathf.Abs(delta.x)>q.Half.x || Mathf.Abs(delta.y)>q.Half.y) continue;
                            q.Cells++;
                            if(!dry && blocks[i].SetZone(column,row,q.Zone)){q.Painted++;touched=true;}
                            break;
                        }
                    }
                if (touched) changed.Add((ushort)i);
            }
            foreach(ushort id in changed) blocks[id].RefreshZoning(id);
            var receipt=new StringBuilder("{\"ok\":true,\"dryRun\":").Append(JsonUtil.Bool(dry)).Append(",\"rectangles\":[");
            for(int i=0;i<plots.Count;i++)
            {
                Plot q=plots[i];
                if(i>0)receipt.Append(',');
                receipt.Append("{\"name\":\"").Append(JsonUtil.Escape(q.Name)).Append("\",\"zone\":\"")
                    .Append(q.Zone.ToString()).Append("\",\"availableCells\":").Append(q.Cells)
                    .Append(",\"paintedCells\":").Append(q.Painted).Append('}');
            }
            return CommandResult.FromJson(receipt.Append("]}").ToString());
        }

        internal static CommandResult View(string body)
        {
            if(!IsTrial())return CommandResult.Fail("Expected the Nagoya coexistence map.");
            bool visible=JsonUtil.GetBool(body,"zones",false);
            AgentBridgeNotifier.SetVisible(false);
            ToolBase tool=visible?(ToolBase)ToolsModifierControl.GetTool<ZoneTool>():ToolsModifierControl.GetTool<DefaultTool>();
            if(tool==null)return CommandResult.Fail("The native zone view is unavailable.");
            ToolsModifierControl.toolController.CurrentTool=tool;
            return CommandResult.FromJson("{\"ok\":true,\"tool\":\""+tool.GetType().Name+"\"}");
        }
    }
}

