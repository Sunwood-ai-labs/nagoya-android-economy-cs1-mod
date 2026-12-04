using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using ColossalFramework.Math;
using HarmonyLib;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaCityRecovery
    {
        private const string Source = "Nagoya-PLATEAU17280-20261127-CoexistCivicClear-16";
        private const string Working = "Nagoya-PLATEAU17280-20261127-CoexistCityRecovery-17A";
        private const string WorkingAfterServices = "Nagoya-PLATEAU17280-20261127-CoexistCityRecovery-17B";
        internal const string Final = "Nagoya-PLATEAU17280-20261127-CoexistCityRecovery-17";
        private static Harmony retailPolicy;

        internal static void Restore()
        {
            if (IsRecoverySave(NagoyaMapJob.RequestedMap) || NagoyaWideZoning.IsFollow(NagoyaMapJob.RequestedMap))
                EnableRetail();
        }

        internal static bool IsRecoverySave(string name) { return name == Working || name == WorkingAfterServices || name == "Nagoya-PLATEAU17280-20261127-CoexistCityRecovery-17C" || name == Final; }
        internal static bool RetailEnabled { get { return retailPolicy != null; } }
        internal static bool Ready()
        {
            string name = NagoyaMapJob.RequestedMap;
            return NagoyaMapJob.CanEditNativeMap && SimulationManager.instance.SimulationPaused &&
                (name == Source || IsRecoverySave(name));
        }

        internal static CommandResult Policy(string body)
        {
            if (!Ready()) return CommandResult.Fail("The paused city-recovery save is required.");
            if (JsonUtil.GetBool(body, "apply", false)) EnableRetail();
            return CommandResult.FromJson("{\"ok\":true,\"retailApprenticeships\":" +
                JsonUtil.Bool(retailPolicy != null) + "}");
        }

        private static void EnableRetail()
        {
            if (retailPolicy != null) return;
            Type byRef = typeof(int).MakeByRefType();
            var args = new[] { typeof(ItemClass.Level), typeof(Randomizer), typeof(int), typeof(int), byRef, byRef, byRef, byRef };
            var distribute = typeof(NagoyaCityRecovery).GetMethod("BalanceEntryRoles", BindingFlags.Static | BindingFlags.NonPublic);
            var harmony = new Harmony("sunwood.nagoya.local-entry-roles");
            foreach (Type service in new[] { typeof(CommercialBuildingAI), typeof(OfficeBuildingAI) })
            {
                var compute = service.GetMethod("CalculateWorkplaceCount", args);
                if (compute == null) throw new MissingMethodException(service.Name + ".CalculateWorkplaceCount");
                harmony.Patch(compute, null, new HarmonyMethod(distribute), null, null);
            }
            retailPolicy = harmony;
        }

        private static void BalanceEntryRoles(PrivateBuildingAI __instance, ItemClass.Level __0,
            ref int __4, ref int __5, ref int __6, ref int __7)
        {
            if (!NagoyaMapJob.CanEditNativeMap || __instance.m_info == null) return;
            var subService = __instance.m_info.m_class.m_subService;
            int total = __4 + __5 + __6 + __7;
            if (total == 0) return;
            bool localShop = (subService == ItemClass.SubService.CommercialHigh &&
                (__0 == ItemClass.Level.Level1 || __0 == ItemClass.Level.Level2)) ||
                (subService == ItemClass.SubService.CommercialLow && __0 == ItemClass.Level.Level2);
            if (localShop)
            {
                __7 = 0;
                __6 = total >= 10 ? 1 : 0;
                __5 = total >= 4 ? Math.Max(1, total / 5) : 0;
                __4 = total - __5 - __6;
            }
            else if (subService == ItemClass.SubService.OfficeGeneric && __0 == ItemClass.Level.Level1)
            {
                __7 = 0;
                __6 = total >= 5 ? 1 : 0;
                __5 = total >= 2 ? Math.Max(1, total / 4) : 0;
                __4 = total - __5 - __6;
            }
        }


        internal static CommandResult InspectServices(string body)
        {
            if (!Ready()) return CommandResult.Fail("Open the paused Nagoya operations save.");
            var sites = JsonUtil.GetObjectArray(body, "sites");
            if (sites.Count < 1 || sites.Count > 16) return CommandResult.Fail("Supply one to sixteen facility IDs.");
            var all = BuildingManager.instance.m_buildings.m_buffer;
            var vehicles = VehicleManager.instance.m_vehicles.m_buffer;
            var json = new StringBuilder("{\"ok\":true,\"sites\":[");
            foreach (string row in sites)
            {
                int id = (int)JsonUtil.GetNumber(row, "id", 0);
                if (id < 1 || id >= all.Length || all[id].Info == null)
                    return CommandResult.Fail("A facility was not found.");
                var info = all[id].Info;
                BuildingAI ai = info.m_buildingAI;
                bool restoredHome = ai is ResidentialBuildingAI &&
                    Mathf.Abs(all[id].m_position.x + 860.757f) < .1f && Mathf.Abs(all[id].m_position.z + 1718.961f) < .1f;
                if (!(ai is SchoolAI || ai is FireStationAI || ai is LandfillSiteAI || restoredHome))
                    return CommandResult.Fail("The building is not a verified city service.");
                int students = 0, capacity = 0, citywideCapacity = 0;
                var school = ai as SchoolAI;
                if (school != null) school.GetStudentCount((ushort)id, ref all[id], out students, out capacity, out citywideCapacity);
                int living = 0;
                if (restoredHome)
                {
                    var citizens = CitizenManager.instance;
                    var units = citizens.m_units.m_buffer;
                    uint unit = all[id].m_citizenUnits;
                    for (int n = 0; unit != 0 && unit < units.Length && n < 64; n++)
                    {
                        CitizenUnit group = units[unit];
                        if ((group.m_flags & CitizenUnit.Flags.Home) != 0)
                        {
                            for (int i=0; i<5; i++)
                            {
                                uint person = group.GetCitizen(i);
                                if (person == 0) continue;
                                Citizen c = citizens.m_citizens.m_buffer[person];
                                if (c.m_homeBuilding == id && (c.m_flags & (Citizen.Flags.Created | Citizen.Flags.Dead)) == Citizen.Flags.Created)
                                    living++;
                            }
                        }
                        unit = group.m_nextUnit;
                    }
                }

                if (json[json.Length - 1] != '[') json.Append(',');
                json.Append("{\"id\":").Append(id)
                    .Append(",\"active\":").Append(JsonUtil.Bool((all[id].m_flags & Building.Flags.Active) != 0))
                    .Append(",\"road\":").Append(all[id].m_accessSegment).Append(",\"rate\":").Append(all[id].m_productionRate)
                    .Append(",\"students\":").Append(students).Append(",\"schoolCapacity\":").Append(capacity)
                    .Append(",\"citywideSchoolCapacity\":").Append(citywideCapacity).Append(",\"livingResidents\":").Append(living).Append(",\"vehicles\":[");
                for (int v=1; v < vehicles.Length; v++)
                {
                    Vehicle car = vehicles[v];
                    if (car.m_sourceBuilding != id || car.Info == null || (car.m_flags & Vehicle.Flags.Spawned) == 0) continue;
                    if (json[json.Length - 1] != '[') json.Append(',');
                    json.Append("{\"id\":").Append(v).Append(",\"target\":").Append(car.m_targetBuilding)
                        .Append(",\"type\":\"").Append(JsonUtil.Escape(car.Info.m_vehicleAI.GetType().Name))
                        .Append("\",\"load\":").Append(car.m_transferSize).Append(",\"path\":").Append(car.m_path).Append('}');
                }
                json.Append("]}");
            }
            return CommandResult.FromJson(json.Append("]}").ToString());
        }


        internal static CommandResult PlaceServices(string body)
        {
            if (!Ready()) return CommandResult.Fail("Pause the verified Nagoya city.");
            var requests = JsonUtil.GetObjectArray(body, "sites");
            if (requests.Count < 1 || requests.Count > 80)
                return CommandResult.Fail("Supply one to eighty surveyed positions.");
            bool dry = JsonUtil.GetBool(body, "dryRun", true);
            var bm = BuildingManager.instance;
            var nm = NetManager.instance;
            var sim = SimulationManager.instance;
            var roads = nm.m_segments.m_buffer;
            var json = new StringBuilder("{\"ok\":true,\"sites\":[");
            var hitsRoad = new ulong[(roads.Length + 63) / 64];
            var hitsBuildings = new ulong[(bm.m_buildings.m_buffer.Length + 63) / 64];
            foreach (string item in requests)
            {
                string name = JsonUtil.GetString(item, "prefab", "");
                if (name != "Elementary School" && name != "Fire House" && name != "Combustion Plant")
                    return CommandResult.Fail("Choose a valid local-service prefab.");
                var info = PrefabCollection<BuildingInfo>.FindLoaded(name);
                var pos = new Vector3(JsonUtil.GetNumber(item, "x", float.NaN), 0, JsonUtil.GetNumber(item, "z", float.NaN));
                var angle = JsonUtil.GetNumber(item, "angle", float.NaN);
                if (info == null || float.IsNaN(pos.x) || float.IsNaN(pos.z) || float.IsNaN(angle) ||
                    Mathf.Abs(pos.x) > 8640 || Mathf.Abs(pos.z) > 8640)
                    return CommandResult.Fail("Missing service prefab or surveyed position.");
                int requiredRoad = (int)JsonUtil.GetNumber(item, "road", 0);
                if (requiredRoad <= 0 || requiredRoad >= roads.Length)
                    return CommandResult.Fail("Specify the surveyed public street.");
                pos.y = TerrainManager.instance.SampleRawHeightSmoothWithWater(pos, false, 0);
                var test = new Building { Info = info, m_position = pos, m_angle = angle };
                test.Width = info.GetWidth();
                test.Length = info.GetLength();
                ushort access = NagoyaBuildingFrontage.Probe(test, roads);
                Array.Clear(hitsRoad, 0, hitsRoad.Length);
                Array.Clear(hitsBuildings, 0, hitsBuildings.Length);
                var errors = BuildingTool.CheckSpace(info, info.m_placementMode, 0, pos, pos.y, pos.y + Mathf.Max(1, info.m_collisionHeight),
                    angle, test.Width, test.Length, true, hitsRoad, hitsBuildings);
                ushort placed = 0;
                if (!dry && access == requiredRoad && errors == ToolBase.ToolErrors.None)
                {
                    Randomizer random = sim.m_randomizer;
                    if (!bm.CreateBuilding(out placed, ref random, info, pos, angle, test.Length, sim.m_currentBuildIndex))
                        return CommandResult.Fail("The native service allocation failed.");
                    sim.m_randomizer = random;
                    sim.m_currentBuildIndex++;
                    info.m_buildingAI.CheckRoadAccess(placed, ref bm.m_buildings.m_buffer[placed]);
                    if (bm.m_buildings.m_buffer[placed].m_accessSegment != requiredRoad)
                    {
                        GameThreadHelpers.ReleaseBuilding(bm, placed);
                        return CommandResult.Fail("Vehicle frontage changed during placement.");
                    }
                }
                if (json[json.Length - 1] != '[') json.Append(',');
                json.Append("{\"road\":").Append(access).Append(",\"id\":").Append(placed).Append(",\"eligible\":")
                    .Append(JsonUtil.Bool(access == requiredRoad && errors == ToolBase.ToolErrors.None))
                    .Append(",\"width\":").Append(test.Width).Append(",\"length\":").Append(test.Length)
                    .Append(",\"errors\":\"").Append(JsonUtil.Escape(errors.ToString())).Append("\"}");
            }
            return CommandResult.FromJson(json.Append("]}").ToString());
        }
    }
}

