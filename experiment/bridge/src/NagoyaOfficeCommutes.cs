using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaOfficeCommutes
    {
        private sealed class Trip
        {
            internal uint Citizen;
            internal ushort Home;
            internal ushort Office;
            internal ushort Instance;
            internal uint Departure;
            internal uint Arrival;
            internal Vector3 Where;
            internal Vector3 OfficePosition;
            internal float Distance;
            internal bool Character;
        }

        private const string Owner = "sunwood.nagoya.office-commutes-observation";
        private static Harmony observer;
        private static readonly Dictionary<uint, Trip> travelling = new Dictionary<uint, Trip>();
        private static readonly List<Trip> arrivals = new List<Trip>();

        internal static CommandResult Read()
        {
            if (observer == null)
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                MethodInfo start = typeof(HumanAI).GetMethod("StartMoving", flags, null,
                    new[] { typeof(uint), typeof(Citizen).MakeByRefType(), typeof(ushort), typeof(ushort) }, null);
                MethodInfo finish = typeof(HumanAI).GetMethod("ArriveAtDestination", flags, null,
                    new[] { typeof(ushort), typeof(CitizenInstance).MakeByRefType(), typeof(bool) }, null);
                if (start == null || finish == null) return CommandResult.Fail("Native commute methods are unavailable.");
                var patch = new Harmony(Owner);
                try
                {
                    patch.Patch(start, null, Hook("AfterDeparture"), null, null);
                    patch.Patch(finish, Hook("BeforeArrival"), Hook("AfterArrival"), null, null);
                    observer = patch;
                }
                catch
                {
                    patch.UnpatchAll(Owner);
                    throw;
                }
            }
            var text = new StringBuilder("{\"ok\":true,\"arrivals\":[");
            foreach (Trip t in arrivals)
            {
                Separate(text);
                WriteTrip(text, t, true);
            }
            text.Append("],\"travelling\":[");
            var citizens = CitizenManager.instance;
            foreach (Trip t in travelling.Values)
            {
                Separate(text);
                var citizen = citizens.m_citizens.m_buffer[t.Citizen];
                ushort instance = citizen.m_instance;
                var physical = citizens.m_instances.m_buffer[instance];
                WriteTrip(text, t, false);
                text.Append(",\"location\":\"").Append(citizen.CurrentLocation).Append("\",\"currentInstance\":").Append(instance)
                    .Append(",\"target\":").Append(physical.m_targetBuilding).Append(",\"path\":").Append(physical.m_path)
                    .Append(",\"flags\":\"").Append(physical.m_flags).Append("\",\"where\":");
                Vector(text, physical.GetLastFramePosition());
                text.Append('}');
            }
            return CommandResult.FromJson(text.Append("]}").ToString());
        }

        internal static CommandResult Depart(string body)
        {
            var wanted = new HashSet<ushort>();
            foreach (string raw in JsonUtil.GetObjectArray(body, "offices"))
            {
                int id = (int)JsonUtil.GetNumber(raw, "id", 0);
                if (id > 0 && id < BuildingManager.instance.m_buildings.m_buffer.Length) wanted.Add((ushort)id);
            }
            if (observer == null || wanted.Count < 1 || wanted.Count > 30) return CommandResult.Fail("Start the observatory and select one to 30 offices.");
            var members = CitizenManager.instance.m_citizens.m_buffer;
            var result = new StringBuilder("{\"ok\":true,\"departed\":[");
            var done = new HashSet<ushort>();
            for (uint id = 1; id < members.Length && done.Count < wanted.Count; id++)
            {
                Citizen c = members[id];
                if (!wanted.Contains(c.m_workBuilding) || done.Contains(c.m_workBuilding) || c.m_homeBuilding == 0 ||
                    c.m_vehicle != 0 || c.m_instance != 0 || c.CurrentLocation != Citizen.Location.Home ||
                    (c.m_flags & (Citizen.Flags.Created | Citizen.Flags.Dead | Citizen.Flags.Student | Citizen.Flags.Tourist)) != Citizen.Flags.Created) continue;
                CitizenInfo info = c.GetCitizenInfo(id);
                var ai = info == null ? null : info.m_citizenAI as ResidentAI;
                if (ai == null || !ai.StartMoving(id, ref members[id], c.m_homeBuilding, c.m_workBuilding) ||
                    members[id].m_instance == 0) continue;
                done.Add(c.m_workBuilding);
                Separate(result);
                result.Append("{\"citizen\":").Append(id).Append(",\"home\":").Append(c.m_homeBuilding)
                    .Append(",\"office\":").Append(c.m_workBuilding).Append(",\"instance\":").Append(members[id].m_instance).Append('}');
            }
            return CommandResult.FromJson(result.Append("]}").ToString());
        }

        private static void AfterDeparture(uint __0, ref Citizen __1, ushort __2, ushort __3, bool __result)
        {
            if (!__result || __0 == 0 || __2 == 0 || __3 == 0 || __1.m_homeBuilding != __2 || __1.m_workBuilding != __3 ||
                __1.m_instance == 0 || __1.CurrentLocation != Citizen.Location.Moving ||
                (__1.m_flags & (Citizen.Flags.Created | Citizen.Flags.Dead | Citizen.Flags.Student | Citizen.Flags.Tourist)) != Citizen.Flags.Created) return;
            Building office = BuildingManager.instance.m_buildings.m_buffer[__3];
            if (office.Info == null || !(office.Info.m_buildingAI is OfficeBuildingAI)) return;
            if (travelling.Count >= 2048 && !travelling.ContainsKey(__0)) return;
            travelling[__0] = new Trip { Citizen = __0, Home = __2, Office = __3, Instance = __1.m_instance,
                Departure = SimulationManager.instance.m_currentFrameIndex };
        }

        private static void BeforeArrival(ushort __0, ref CitizenInstance __1, bool __2, out Trip __state)
        {
            __state = null;
            Trip existing;
            if (!__2 || __0 == 0 || (__1.m_flags & CitizenInstance.Flags.TargetIsNode) != 0 ||
                !travelling.TryGetValue(__1.m_citizen, out existing) ||
                __1.m_targetBuilding != existing.Office || __0 != existing.Instance) return;
            var member = CitizenManager.instance.m_citizens.m_buffer[existing.Citizen];
            if (member.m_workBuilding != existing.Office || member.CurrentLocation != Citizen.Location.Moving) return;
            Vector3 where = __1.GetLastFramePosition();
            Vector3 target = BuildingManager.instance.m_buildings.m_buffer[existing.Office].m_position;
            float distance = Vector3.Distance(where, target);
            if (distance > 72f) return;
            existing.Where = where;
            existing.OfficePosition = target;
            existing.Distance = distance;
            existing.Character = (__1.m_flags & CitizenInstance.Flags.Character) != 0;
            __state = existing;
        }

        private static void AfterArrival(Trip __state)
        {
            if (__state == null) return;
            Citizen adult = CitizenManager.instance.m_citizens.m_buffer[__state.Citizen];
            if (adult.m_workBuilding != __state.Office || adult.CurrentLocation != Citizen.Location.Work) return;
            __state.Arrival = SimulationManager.instance.m_currentFrameIndex;
            travelling.Remove(__state.Citizen);
            if (arrivals.Count < 256) arrivals.Add(__state);
        }

        private static void WriteTrip(StringBuilder b, Trip t, bool arrived)
        {
            b.Append("{\"citizen\":").Append(t.Citizen).Append(",\"home\":").Append(t.Home)
                .Append(",\"office\":").Append(t.Office).Append(",\"instance\":").Append(t.Instance)
                .Append(",\"departureFrame\":").Append(t.Departure);
            if (!arrived) return;
            b.Append(",\"arrivalFrame\":").Append(t.Arrival).Append(",\"physicalCharacter\":").Append(JsonUtil.Bool(t.Character))
                .Append(",\"distanceToBuildingM\":").Append(t.Distance.ToString("0.00", CultureInfo.InvariantCulture))
                .Append(",\"locationAfter\":\"Work\",\"where\":");
            Vector(b, t.Where);
            b.Append(",\"officePosition\":");
            Vector(b, t.OfficePosition);
            b.Append('}');
        }

        private static void Vector(StringBuilder b, Vector3 position)
        {
            b.Append("{\"x\":").Append(position.x.ToString("0.00", CultureInfo.InvariantCulture))
                .Append(",\"y\":").Append(position.y.ToString("0.00", CultureInfo.InvariantCulture))
                .Append(",\"z\":").Append(position.z.ToString("0.00", CultureInfo.InvariantCulture)).Append('}');
        }

        private static void Separate(StringBuilder b)
        {
            if (b[b.Length - 1] != '[') b.Append(',');
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(NagoyaOfficeCommutes).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
        }
    }
}
