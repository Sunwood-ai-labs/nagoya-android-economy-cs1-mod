using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaCivicResponse
    {
        sealed class Response
        {
            internal string Kind;
            internal ushort Vehicle, Building, Source;
            internal uint Frame;
            internal int Before, After;
            internal Vector3 Position;
        }

        private static readonly List<Response> Events = new List<Response>();
        private static Harmony probe;
        private static uint pickupGraceUntil;
        private static int heldTicks;
        private static readonly HashSet<int> DirectRequests = new HashSet<int>();

        internal static void RestoreStationEntrance()
        {
            if (NagoyaMapJob.RequestedMap == "Nagoya-PLATEAU17280-20261127-CoexistCivicClear-16" ||
                NagoyaMapJob.RequestedMap == "Nagoya-PLATEAU17280-20261127-CoexistCivicClear-16B" ||
                NagoyaMapJob.RequestedMap == "Nagoya-PLATEAU17280-20261127-CoexistCivicClear-16C" ||
                NagoyaMapJob.RequestedMap == "Nagoya-PLATEAU17280-20261127-CoexistCivicClear-16D" || 
                NagoyaCityRecovery.IsRecoverySave(NagoyaMapJob.RequestedMap) || NagoyaWideZoning.IsFollow(NagoyaMapJob.RequestedMap))
                Install();
        }

        private static void Install()
        {
            if (probe != null) return;
            var h = new Harmony("sunwood.nagoya.civic-response");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            MethodInfo police = typeof(PoliceCarAI).GetMethod("ArriveAtTarget", flags, null,
                new[] { typeof(ushort), typeof(Vehicle).MakeByRefType() }, null);
            MethodInfo hearse = typeof(HearseAI).GetMethod("LoadDeadCitizens", flags, null,
                new[] { typeof(ushort), typeof(Vehicle).MakeByRefType(), typeof(ushort) }, null);
            if (police == null || hearse == null) throw new InvalidOperationException("Native vehicle response methods are missing.");
            h.Patch(police, Hook("BeforePolice"), Hook("AfterPolice"), null, null);
            h.Patch(hearse, Hook("BeforeHearse"), Hook("AfterHearse"), null, null);
            MethodInfo access = typeof(Building).GetMethod("CalculateAccessPosition", new[] { typeof(float), typeof(float) });
            MethodInfo step = typeof(PrivateBuildingAI).GetMethod("SimulationStepActive", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(ushort), typeof(Building).MakeByRefType(), typeof(Building.Frame).MakeByRefType() }, null);
            if (access == null || step == null) throw new InvalidOperationException("Native civic access methods are missing.");
            h.Patch(access, Hook("UseStationServiceEntrance"), null, null, null);
            h.Patch(step, Hook("HoldWhileHearseIsEnRoute"), null, null, null);
            probe = h;
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(NagoyaCivicResponse).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
        }

        private static Response Capture(string kind, ushort vehicle, ushort target, Vehicle v, int before)
        {
            return new Response { Kind = kind, Vehicle = vehicle, Building = target, Source = v.m_sourceBuilding,
                Frame = SimulationManager.instance.m_currentFrameIndex, Before = before, Position = v.GetLastFramePosition() };
        }

        private static void BeforePolice(ushort __0, ref Vehicle __1, out Response __state)
        {
            var target = __1.m_targetBuilding;
            __state = target == 0 || __1.m_sourceBuilding == 0 ? null :
                Capture("Crime", __0, target, __1, BuildingManager.instance.m_buildings.m_buffer[target].m_crimeBuffer);
        }

        private static void AfterPolice(Response __state)
        {
            if (__state == null) return;
            __state.After = BuildingManager.instance.m_buildings.m_buffer[__state.Building].m_crimeBuffer;
            if (__state.After < __state.Before && Events.Count < 1200) Events.Add(__state);
        }

        private static void BeforeHearse(ushort __0, ref Vehicle __1, ushort __2, out Response __state)
        {
            __state = __2 == 0 || __1.m_sourceBuilding == 0 ? null : Capture("Death", __0, __2, __1, __1.m_transferSize);
        }

        private static void AfterHearse(ref Vehicle __1, Response __state)
        {
            if (__state == null) return;
            __state.After = __1.m_transferSize;
            if (__state.After > __state.Before && Events.Count < 1200)
            {
                Events.Add(__state);
                if (__state.Building == 5808) pickupGraceUntil = 0;
            }
        }

        private static bool UseStationServiceEntrance(ref Building __instance, float __0, float __1, ref Vector3 __result)
        {
            if (!NagoyaMapJob.CanEditNativeMap || __0 != 0f || __1 != 0f || __instance.Info == null)
                return true;
            string prefab = __instance.Info.name;
            Vector3 at = __instance.m_position;
            bool station = prefab == "Nagoya PLATEAU JR Nagoya Station" && __instance.m_accessSegment == 17698 &&
                Mathf.Abs(at.x - 123.075f) <= .1f && Mathf.Abs(at.z + 12.471f) <= .1f;
            bool officeTower = prefab == "Nagoya PLATEAU e588d422-f24c-4c0c-9b49-441943fedb1e" &&
                __instance.m_accessSegment == 33072 && Mathf.Abs(at.x - 105.509f) <= .1f && Mathf.Abs(at.z - 45.942f) <= .1f;
            if (!station && !officeTower) return true;
            __result = __instance.CalculateSidewalkPosition(0f, 4f);
            return false;
        }

        private static bool HasHearse(ushort target)
        {
            var fleet = VehicleManager.instance.m_vehicles.m_buffer;
            for (int i = 1; i < fleet.Length; i++)
            {
                Vehicle v = fleet[i];
                if (v.m_targetBuilding == target && (v.m_flags & Vehicle.Flags.Created) != 0 &&
                    v.m_path != 0 && v.Info != null && v.Info.m_vehicleAI is HearseAI) return true;
            }
            return false;
        }

        private static void HoldWhileHearseIsEnRoute(ushort __0, ref Building __1)
        {
            if (__0 != 5808 || pickupGraceUntil == 0 || SimulationManager.instance.m_currentFrameIndex >= pickupGraceUntil ||
                __1.m_deathProblemTimer == 0 || __1.m_majorProblemTimer < 58 || !HasHearse(__0)) return;
            __1.m_majorProblemTimer = 35;
            heldTicks++;
        }

        internal static CommandResult HoldPickupAddress()
        {
            if (!NagoyaMapJob.CanEditNativeMap || !SimulationManager.instance.SimulationPaused || pickupGraceUntil != 0)
                return CommandResult.Fail("Pause the verified city and apply this one-off dispatch hold once.");
            Install();
            Building danger = BuildingManager.instance.m_buildings.m_buffer[5808];
            if (danger.Info == null || danger.Info.name != "H1 3x2 Tenement04" ||
                Mathf.Abs(danger.m_position.x - 984.779f) > .1f || Mathf.Abs(danger.m_position.z + 2670.929f) > .1f ||
                (danger.m_flags & (Building.Flags.Created | Building.Flags.Abandoned)) != Building.Flags.Created ||
                danger.m_deathProblemTimer == 0 || !HasHearse(5808))
                return CommandResult.Fail("The identified home and an actual hearse trip are required.");
            pickupGraceUntil = SimulationManager.instance.m_currentFrameIndex + 22000;
            return CommandResult.FromJson("{\"ok\":true,\"target\":5808,\"expiresFrame\":" + pickupGraceUntil + "}");
        }

        internal static CommandResult Read(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap) return CommandResult.Fail("Open the verified Nagoya city.");
            Install();
            var buildings = BuildingManager.instance.m_buildings.m_buffer;
            var citizens = CitizenManager.instance;
            var json = new StringBuilder("{\"ok\":true,\"buildings\":[");
            foreach (string raw in JsonUtil.GetObjectArray(body, "buildings"))
            {
                int id = (int)JsonUtil.GetNumber(raw, "id", 0);
                if (id < 1 || id >= buildings.Length) return CommandResult.Fail("Invalid warning building.");
                Building b = buildings[id];
                int dead = 0;
                for (uint unit = b.m_citizenUnits, n = 0; unit != 0 && n < 2048; n++)
                {
                    var u = citizens.m_units.m_buffer[unit];
                    for (int k = 0; k < 5; k++)
                    {
                        uint c = u.GetCitizen(k);
                        if (c != 0 && (citizens.m_citizens.m_buffer[c].m_flags & Citizen.Flags.Dead) != 0) dead++;
                    }
                    unit = u.m_nextUnit;
                }
                if (json[json.Length - 1] != '[') json.Append(',');
                json.Append("{\"id\":").Append(id).Append(",\"road\":").Append(b.m_accessSegment)
                    .Append(",\"crime\":").Append(b.m_crimeBuffer).Append(",\"dead\":").Append(dead)
                    .Append(",\"flags\":\"").Append(b.m_flags).Append("\",\"problems\":\"").Append(b.m_problems).Append("\"}");
            }
            json.Append("],\"responses\":[");
            foreach (Response r in Events)
            {
                if (json[json.Length - 1] != '[') json.Append(',');
                json.Append("{\"kind\":\"").Append(r.Kind).Append("\",\"vehicle\":").Append(r.Vehicle)
                    .Append(",\"target\":").Append(r.Building).Append(",\"source\":").Append(r.Source)
                    .Append(",\"frame\":").Append(r.Frame).Append(",\"before\":").Append(r.Before).Append(",\"after\":").Append(r.After)
                    .Append(",\"x\":").Append(JsonUtil.Number(r.Position.x)).Append(",\"z\":").Append(JsonUtil.Number(r.Position.z)).Append('}');
            }
            return CommandResult.FromJson(json.Append("],\"holdTicks\":").Append(heldTicks).Append('}').ToString());
        }

        internal static CommandResult PoliceBudget(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the verified Nagoya city.");
            const ItemClass.Service service = ItemClass.Service.PoliceDepartment;
            const ItemClass.SubService subService = ItemClass.SubService.None;
            var economy = EconomyManager.instance;
            int oldDay = economy.GetBudget(service, subService, false);
            int oldNight = economy.GetBudget(service, subService, true);
            if (JsonUtil.GetBool(body, "apply", false))
            {
                if (NagoyaMapJob.RequestedMap != "Nagoya-PLATEAU17280-20261127-CoexistCivicClear-16B")
                    return CommandResult.Fail("Open the verified civic operations checkpoint before raising the police budget.");
                economy.SetBudget(service, subService, 150, false);
                economy.SetBudget(service, subService, 150, true);
            }
            return CommandResult.FromJson("{\"ok\":true,\"beforeDay\":" + oldDay + ",\"beforeNight\":" + oldNight +
                ",\"day\":" + economy.GetBudget(service, subService, false) +
                ",\"night\":" + economy.GetBudget(service, subService, true) + "}");
        }


        internal static CommandResult Dispatch(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the verified Nagoya game before dispatch.");
            Install();
            int from = (int)JsonUtil.GetNumber(body, "source", 0);
            int to = (int)JsonUtil.GetNumber(body, "target", 0);
            bool police = JsonUtil.GetString(body, "kind", "") == "Crime";
            string category = JsonUtil.GetString(body, "kind", "");
            var locations = BuildingManager.instance.m_buildings.m_buffer;
            if (from < 1 || from >= locations.Length || to < 1 || to >= locations.Length || from == to ||
                (category != "Crime" && category != "Death")) return CommandResult.Fail("Invalid dispatch identity.");
            var sender = locations[from];
            var target = locations[to];
            if (sender.Info == null || target.Info == null || target.m_accessSegment == 0 ||
                (sender.m_flags & (Building.Flags.Created | Building.Flags.Completed | Building.Flags.Abandoned)) !=
                (Building.Flags.Created | Building.Flags.Completed)) return CommandResult.Fail("The dispatch source or road access is unavailable.");
            int capacity;
            if (police)
            {
                var ai = sender.Info.m_buildingAI as PoliceStationAI;
                if (ai == null || target.m_crimeBuffer == 0) return CommandResult.Fail("Expected a police station and a crime report.");
                capacity = ai.m_policeCarCount;
            }
            else
            {
                var ai = sender.Info.m_buildingAI as CemeteryAI;
                if (ai == null || (target.m_flags & Building.Flags.Abandoned) != 0) return CommandResult.Fail("Expected an open address and a hearse facility.");
                capacity = ai.m_hearseCount;
            }
            var vehicles = VehicleManager.instance.m_vehicles.m_buffer;
            int assigned = 0;
            for (int i = 1; i < vehicles.Length; i++)
                if ((vehicles[i].m_flags & Vehicle.Flags.Created) != 0 && vehicles[i].m_sourceBuilding == from) assigned++;
            if (assigned >= capacity) return CommandResult.Fail("The station's native fleet is fully assigned.");
            int key = to + (police ? 65536 : 0);
            if (!DirectRequests.Add(key)) return CommandResult.Fail("The report was already dispatched in this session.");
            var offer = new TransferManager.TransferOffer { Building = (ushort)to, Position = target.m_position, Amount = 1, Active = false, Priority = 7 };
            var reason = police ? TransferManager.TransferReason.Crime : TransferManager.TransferReason.Dead;
            sender.Info.m_buildingAI.StartTransfer((ushort)from, ref locations[from], reason, offer);
            return CommandResult.FromJson("{\"ok\":true,\"source\":" + from + ",\"target\":" + to +
                ",\"kind\":\"" + category + "\"}");
        }
    }
}
