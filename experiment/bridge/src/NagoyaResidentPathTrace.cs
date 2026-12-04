using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaResidentPathTrace
    {
        private const int SampleLimit = 128;
        private static readonly object Gate = new object();
        private static readonly List<string> Transfers = new List<string>();
        private static readonly List<string> Journeys = new List<string>();
        private static readonly List<string> Results = new List<string>();
        private static int totalJourneys;
        private static int totalQueued;
        [ThreadStatic] private static Journey current;

        private sealed class Journey
        {
            internal ushort Source, Target;
            internal Vector3 Origin, Destination;
            internal readonly List<string> Lookups = new List<string>(2);
        }

        internal static void Install(Harmony patch)
        {
            Type instance = typeof(CitizenInstance).MakeByRefType();
            var journey = new[] { typeof(ushort), instance, typeof(Vector3), typeof(Vector3),
                typeof(VehicleInfo), typeof(bool), typeof(bool) };
            var lookup = new[] { typeof(ushort), instance, typeof(Vector3), typeof(NetInfo.LaneType),
                typeof(VehicleInfo.VehicleType), typeof(VehicleInfo.VehicleCategory), typeof(bool),
                typeof(bool), typeof(PathUnit.Position).MakeByRefType() };
            var pathResult = new[] { typeof(ushort), instance };
            patch.Patch(Find(typeof(CitizenAI), "StartPathFind", journey), Hook("BeginJourney"),
                Hook("EndJourney"), null, Hook("ClearJourneyOnError"));
            patch.Patch(Find(typeof(CitizenAI), "FindPathPosition", lookup), null, Hook("CaptureLookup"), null, null);
            patch.Patch(Find(typeof(HumanAI), "PathfindSuccess", pathResult), Hook("PathSucceeded"), null, null, null);
            patch.Patch(Find(typeof(HumanAI), "PathfindFailure", pathResult), Hook("PathFailed"), null, null, null);
        }

        internal static void RecordTransfer(ushort source, ushort target, bool accepted)
        {
            lock (Gate)
            {
                if (Transfers.Count < SampleLimit)
                    Transfers.Add("{\"from\":" + source + ",\"to\":" + target
                        + ",\"accepted\":" + JsonUtil.Bool(accepted) + "}");
            }
        }

        internal static string Read()
        {
            lock (Gate)
                return "{\"started\":" + totalJourneys + ",\"queued\":" + totalQueued
                    + ",\"transfers\":[" + string.Join(",", Transfers.ToArray())
                    + "],\"journeys\":[" + string.Join(",", Journeys.ToArray())
                    + "],\"results\":[" + string.Join(",", Results.ToArray()) + "]}";
        }

        private static MethodInfo Find(Type type, string name, Type[] parameters)
        {
            var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, parameters, null);
            if (method == null) throw new MissingMethodException(type.Name, name);
            return method;
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(NagoyaResidentPathTrace).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic));
        }

        private static bool FromOutsideToHome(CitizenAI ai, ref CitizenInstance citizen)
        {
            ushort from = citizen.m_sourceBuilding, to = citizen.m_targetBuilding;
            if (!(ai is ResidentAI) || from == 0 || to == 0) return false;
            var buildings = BuildingManager.instance.m_buildings.m_buffer;
            var source = buildings[from].Info;
            var target = buildings[to].Info;
            return source != null && source.m_buildingAI is OutsideConnectionAI
                && target != null && target.m_buildingAI is ResidentialBuildingAI;
        }

        private static void BeginJourney(CitizenAI __instance, ref CitizenInstance __1, Vector3 __2, Vector3 __3,
            out Journey __state)
        {
            __state = null;
            if (current != null || !FromOutsideToHome(__instance, ref __1)) return;
            current = __state = new Journey { Source = __1.m_sourceBuilding, Target = __1.m_targetBuilding,
                Origin = __2, Destination = __3 };
        }

        private static void CaptureLookup(Vector3 __2, NetInfo.LaneType __3, ref PathUnit.Position __8, bool __result)
        {
            if (current == null || current.Lookups.Count >= 4) return;
            current.Lookups.Add("{\"position\":" + Point(__2) + "," + JsonUtil.StringField("laneTypes", __3.ToString())
                + ",\"found\":" + JsonUtil.Bool(__result) + ",\"segment\":" + __8.m_segment
                + ",\"lane\":" + __8.m_lane + ",\"offset\":" + __8.m_offset + "}");
        }

        private static void EndJourney(ushort __0, ref CitizenInstance __1, Journey __state, bool __result)
        {
            if (__state == null) return;
            current = null;
            lock (Gate)
            {
                totalJourneys++;
                if (__result) totalQueued++;
                if (Journeys.Count >= SampleLimit) return;
                Journeys.Add("{\"instance\":" + __0 + ",\"citizen\":" + __1.m_citizen
                    + ",\"from\":" + __state.Source + ",\"to\":" + __state.Target
                    + ",\"origin\":" + Point(__state.Origin) + ",\"destination\":" + Point(__state.Destination)
                    + ",\"queued\":" + JsonUtil.Bool(__result) + ",\"path\":" + __1.m_path
                    + ",\"lookups\":[" + string.Join(",", __state.Lookups.ToArray()) + "]}");
            }
        }

        private static void ClearJourneyOnError(Journey __state, Exception __exception)
        {
            if (__state != null && __exception != null && current == __state)
                current = null;
        }

        private static void PathSucceeded(HumanAI __instance, ushort __0, ref CitizenInstance __1)
        {
            RecordResult(__instance, __0, ref __1, true);
        }

        private static void PathFailed(HumanAI __instance, ushort __0, ref CitizenInstance __1)
        {
            RecordResult(__instance, __0, ref __1, false);
        }

        private static void RecordResult(HumanAI ai, ushort instance, ref CitizenInstance citizen, bool succeeded)
        {
            if (!FromOutsideToHome(ai, ref citizen)) return;
            lock (Gate)
            {
                if (Results.Count < SampleLimit)
                    Results.Add("{\"instance\":" + instance + ",\"citizen\":" + citizen.m_citizen
                        + ",\"from\":" + citizen.m_sourceBuilding + ",\"to\":" + citizen.m_targetBuilding
                        + ",\"success\":" + JsonUtil.Bool(succeeded) + "}");
            }
        }

        private static string Point(Vector3 value)
        {
            if (float.IsNaN(value.x) || float.IsInfinity(value.x)
                || float.IsNaN(value.y) || float.IsInfinity(value.y)
                || float.IsNaN(value.z) || float.IsInfinity(value.z)) return "null";
            return "{\"x\":" + JsonUtil.Number(value.x) + ",\"y\":" + JsonUtil.Number(value.y)
                + ",\"z\":" + JsonUtil.Number(value.z) + "}";
        }
    }
}
