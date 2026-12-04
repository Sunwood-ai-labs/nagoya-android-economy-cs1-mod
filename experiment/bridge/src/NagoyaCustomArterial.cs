using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;

namespace SkylinesAgentBridge
{
    // The prefab is generated in the game from a ground-road template so its junction meshes
    // retain the vertex channels expected by the native road shader.
    internal static class NagoyaCustomArterial
    {
        internal const string PrefabName = "Nagoya Arterial 14.5";
        private const string TemplateName = "Small 4 Lane Road";
        private const string PatchId = "sunwood.nagoya.arterial14";
        internal const string FacilityName = "Nagoya Facility Access 6.0";
        internal const string SharedLaneName = "Nagoya Shared Access 1.4";
        internal const string NarrowStreetName = "Nagoya Local Street 2.2";
        internal const string NarrowOneWayName = "Nagoya One-Way Street 2.2";
        internal const string TenpakuStreetName = "Nagoya Local Street 2.8";
        internal const string TenpakuOneWayName = "Nagoya One-Way Street 2.8";
        internal const string ConnectorName = "Nagoya Neighborhood Street 3.4";
        internal const string RiversideStreetName = "Nagoya Riverside Street 4.0";
        internal const string MainStreetName = "Nagoya Main Street 5.0";
        internal const string OneWayTwoLaneName = "Nagoya One-Way Two Lane 4.0";
        internal const string CompactOneWayTwoLaneName = "Nagoya One-Way Two Lane 2.8";
        internal const string OneWayThreeLaneName = "Nagoya One-Way Three Lane 5.8";
        internal const string HattaJunctionMap = "Nagoya-Real-Citywide-HattaJunction-20261121";
        internal const string HattaSignalMap = "Nagoya-Real-Citywide-HattaNamikiSignal-20261121";
        internal const string HattaEastMainMap = "Nagoya-Real-Citywide-HattaEastMain-20261121";
        internal const string HattaEastAccessMap = "Nagoya-Real-Citywide-HattaEastAccess-20261121";
        internal const string HattaEastShopsMap = "Nagoya-Real-Citywide-HattaEastShops-20261121";
        internal const string StationWidthMap = "Nagoya-Real-Citywide-StationWidth-20261121";

        internal static bool UsesEastShops(string map)
        {
            return map == HattaEastAccessMap || map == HattaEastShopsMap || map == StationWidthMap
                || (map != null && Regex.IsMatch(map, @"^Nagoya-Real-Citywide-CityBatch-[0-9]{8}(-[0-9]{2})?$"));
        }

        internal static bool UsesNamikiSignal(string map)
        {
            return map == HattaSignalMap || map == HattaEastMainMap || UsesEastShops(map);
        }
        private static readonly Profile Arterial = new Profile(TemplateName, PrefabName, 7.25f, 2.9f, 1.45f, 7, false);
        private static readonly Profile Facility = new Profile("Basic Road", FacilityName, 3f, 2.2f, 0.8f, 6, true);
        private static readonly Profile SharedLane = new Profile("Basic Road", SharedLaneName, .7f, .94f, .23f, 6, true, false, true);
        private static readonly Profile NarrowStreet = new Profile("Basic Road", NarrowStreetName, 1.1f, .73f, .37f, 6, true);
        private static readonly Profile NarrowOneWay = new Profile("Oneway Road", NarrowOneWayName, 1.1f, 1.46f, .37f, 0, true, true);
        private static readonly Profile TenpakuStreet = new Profile("Basic Road", TenpakuStreetName, 1.4f, 1f, .4f, 6, true);
        private static readonly Profile TenpakuOneWay = new Profile("Oneway Road", TenpakuOneWayName, 1.4f, 2f, .4f, 0, true, true);
        private static readonly Profile Connector = new Profile("Basic Road", ConnectorName, 1.7f, 1.2f, .5f, 6, true);
        private static readonly Profile RiversideStreet = new Profile("Basic Road", RiversideStreetName, 2f, 1.4f, .6f, 6, true);
        private static readonly Profile MainStreet = new Profile("Basic Road", MainStreetName, 2.5f, 1.5f, 1f, 6, true);
        private static readonly Profile OneWayTwoLane = new Profile("Oneway Road", OneWayTwoLaneName, 2f, 1.35f, .65f, 0, true);
        private static readonly Profile CompactOneWayTwoLane = new Profile("Oneway Road", CompactOneWayTwoLaneName, 1.4f, 1f, .4f, 0, true);
        private static readonly Profile OneWayThreeLane = new Profile("Small 3 Lane 1 Way Road", OneWayThreeLaneName, 2.9f, 1.4f, .8f, 0, true);
        internal const string ChitaHighwayName = "Nagoya Chita Highway";
        internal const string ChitaElevatedName = "Nagoya Chita Highway Elevated";
        internal const string ChitaOutsideName = "Nagoya Chita Highway Connection";
        internal const string OdakaRampName = "Nagoya Odaka Ramp 2.2";
        internal const string OdakaRampElevatedName = "Nagoya Odaka Ramp Elevated 2.2";
        internal const string OdakaTrunkName = "Nagoya Odaka Trunk 4.0";
        internal const string OdakaTrunkElevatedName = "Nagoya Odaka Trunk Elevated 4.0";
        internal const string Route247FourLaneName = "Nagoya Route 247 Four Lane 4.8";
        private static readonly Profile ChitaHighway = new Profile("Two Lane Highway", ChitaHighwayName, 1.325f, 1.05f, .22f, 0, false);
        private static readonly Profile ChitaElevated = new Profile("Two Lane Highway Elevated", ChitaElevatedName, 1.325f, 1.05f, .22f, 0, false);
        private static readonly Profile ChitaOutside = new Profile("Two Lane Highway", ChitaOutsideName, 1.325f, 1.05f, .22f, 0, false);
        private static readonly Profile OdakaRamp = new Profile("HighwayRamp", OdakaRampName, 1.1f, 1.26f, .42f, 0, false);
        private static readonly Profile OdakaRampElevated = new Profile("HighwayRampElevated", OdakaRampElevatedName, 1.1f, 1.26f, .42f, 0, false);
        private static readonly Profile OdakaTrunk = new Profile("Highway", OdakaTrunkName, 2f, 1.12f, .32f, 0, false);
        private static readonly Profile OdakaTrunkElevated = new Profile("Highway Elevated", OdakaTrunkElevatedName, 2f, 1.12f, .32f, 0, false);
        private static readonly Profile Route247FourLane = new Profile("Four Lane Highway", Route247FourLaneName, 2.4f, 1.05f, .3f, 0, false);
        private static readonly Profile[] Profiles = {Arterial, Facility, SharedLane, NarrowStreet, NarrowOneWay,
            TenpakuStreet, TenpakuOneWay, Connector, RiversideStreet, MainStreet, ChitaHighway, ChitaElevated, ChitaOutside,
            OdakaRamp, OdakaRampElevated, OdakaTrunk, OdakaTrunkElevated, Route247FourLane,
            OneWayTwoLane, CompactOneWayTwoLane, OneWayThreeLane};

        private const string TrialTwoWayPrefix = "Nagoya Trial 1to1 Street ";
        private const string TrialOneWayPrefix = "Nagoya Trial 1to1 One-Way ";
        private static readonly Profile[] RealScaleProfiles = MakeRealScaleProfiles();
        private static readonly Profile[] FullMapStructures = MakeFullMapStructures();

        private static Profile[] MakeFullMapStructures()
        {
            var structures = new List<Profile>();
            foreach (Profile ground in RealScaleProfiles)
            {
                foreach (string form in new string[] {"Bridge", "Elevated", "Slope", "Tunnel"})
                    structures.Add(new Profile(ground.Template + " " + form, ground.Name + " " + form,
                        ground.HalfWidth, ground.LaneWidth, ground.WalkWidth, 0, true));
            }
            return structures.ToArray();
        }

        private static Profile[] MakeRealScaleProfiles()
        {
            var profiles = new List<Profile>();
            foreach (int width in new int[] { 7, 9, 12, 16, 22, 30 })
            {
                float half = width / 2f;
                float walk = width <= 9 ? 1.25f : width <= 16 ? 1.75f : 2.5f;
                float lane = Math.Min(3.25f, half - walk);
                bool arterial = width >= 22;
                profiles.Add(new Profile(arterial ? "Small 4 Lane Road" : "Basic Road",
                    TrialTwoWayPrefix + width, half, lane, walk, arterial ? 7 : 6, !arterial));
                profiles.Add(new Profile(width >= 16 ? "Small 3 Lane 1 Way Road" : "Oneway Road",
                    TrialOneWayPrefix + width, half, lane, walk, 0, true));
            }
            return profiles.ToArray();
        }

        private static IEnumerable<Profile> ActiveProfiles()
        {
            foreach (Profile profile in Profiles) yield return profile;
            if (NagoyaMapJob.RealScaleTrial)
                foreach (Profile profile in RealScaleProfiles) yield return profile;
            if (NagoyaMapJob.FullExtent)
                foreach (Profile profile in FullMapStructures) yield return profile;
        }

        internal static bool IsSurveyedGroundStreet(string name)
        {
            return name == SharedLaneName || name == NarrowStreetName || name == NarrowOneWayName || name == TenpakuStreetName
                || name == TenpakuOneWayName || name == ConnectorName || name == RiversideStreetName || name == MainStreetName
                || name == OneWayTwoLaneName || name == CompactOneWayTwoLaneName || name == OneWayThreeLaneName;
        }

        private sealed class Profile
        {
            internal readonly string Template, Name;
            internal readonly float HalfWidth, LaneWidth, WalkWidth;
            internal readonly int TemplateLanes;
            internal readonly bool LocalAccess, SingleOneWay, SharedCarLane;
            internal int GroundOneWayLanes
            {
                get
                {
                    if (Name.StartsWith(TrialOneWayPrefix, StringComparison.Ordinal))
                        return HalfWidth >= 8f ? 3 : 2;
                    return Name == OneWayTwoLaneName || Name == CompactOneWayTwoLaneName ? 2 : Name == OneWayThreeLaneName ? 3 : 0;
                }
            }
            // Keep compact ground surfaces and their lanes above the detailed terrain.
            internal float PavementLift
            {
                get
                {
                    if (Name == ChitaHighwayName) return .25f;
                    return Name == SharedLaneName || Name == NarrowStreetName || Name == MainStreetName
                        || GroundOneWayLanes != 0 ? .45f : 0f;
                }
            }
            internal bool TrialStructure
            {
                get { return Name.StartsWith(TrialTwoWayPrefix, StringComparison.Ordinal) ||
                             Name.StartsWith(TrialOneWayPrefix, StringComparison.Ordinal)
                    ? Name.EndsWith("Bridge") || Name.EndsWith("Elevated") || Name.EndsWith("Slope") || Name.EndsWith("Tunnel")
                    : false; }
            }
            internal bool RegionalHighway { get { return HighwayCarLanes != 0; } }
            internal int HighwayCarLanes
            {
                get
                {
                    if (Template == "HighwayRamp" || Template == "HighwayRampElevated") return 1;
                    if (Template == "Highway" || Template == "Highway Elevated") return 3;
                    if (Template == "Four Lane Highway") return 4;
                    return Template.StartsWith("Two Lane Highway", StringComparison.Ordinal) ? 2 : 0;
                }
            }
            internal string Registration = "not registered";

            internal Profile(string template, string name, float halfWidth, float laneWidth, float walkWidth,
                int templateLanes, bool localAccess)
                : this(template, name, halfWidth, laneWidth, walkWidth, templateLanes, localAccess, false, false)
            {
            }

            internal Profile(string template, string name, float halfWidth, float laneWidth, float walkWidth,
                int templateLanes, bool localAccess, bool singleOneWay)
                : this(template, name, halfWidth, laneWidth, walkWidth, templateLanes, localAccess, singleOneWay, false)
            {
            }

            internal Profile(string template, string name, float halfWidth, float laneWidth, float walkWidth,
                int templateLanes, bool localAccess, bool singleOneWay, bool sharedCarLane)
            {
                Template = template;
                Name = name;
                HalfWidth = halfWidth;
                LaneWidth = laneWidth;
                WalkWidth = walkWidth;
                TemplateLanes = templateLanes;
                LocalAccess = localAccess;
                SingleOneWay = singleOneWay;
                SharedCarLane = sharedCarLane;
            }
        }
        private static readonly MethodInfo CopyFields = typeof(object).GetMethod("MemberwiseClone",
            BindingFlags.Instance | BindingFlags.NonPublic);
        private static Harmony hook;
        private static bool enabled;
        private static bool registering;

        internal static void PrepareLevel()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-nagoya-custom-arterial") < 0)
                return;
            enabled = true;
            if (hook != null) return;
            hook = new Harmony(PatchId);
            MethodInfo original = typeof(NetInfo).GetMethod("InitializePrefab", Type.EmptyTypes);
            MethodInfo postfix = typeof(NagoyaCustomArterial).GetMethod("AfterTemplateReady",
                BindingFlags.Static | BindingFlags.NonPublic);
            hook.Patch(original, null, new HarmonyMethod(postfix), null, null);
            if (UsesEastShops(NagoyaMapJob.RequestedMap))
                hook.Patch(typeof(BuildingInfo).GetMethod("InitializePrefab", Type.EmptyTypes), null,
                    new HarmonyMethod(typeof(NagoyaCustomArterial).GetMethod("AfterOutsideBuildingReady", BindingFlags.Static | BindingFlags.NonPublic)), null, null);
        }

        private static void AfterOutsideBuildingReady(BuildingInfo __instance)
        {
            if (__instance != null && __instance.name == "Road Connection") AttachOutsideBuilding(__instance);
        }

        internal static bool AttachOutsideBuilding(BuildingInfo building)
        {
            NetInfo road = PrefabCollection<NetInfo>.FindLoaded(ChitaOutsideName);
            var ai = road == null ? null : road.m_netAI as RoadBaseAI;
            if (ai == null || building == null || !(building.m_buildingAI is OutsideConnectionAI)) return false;
            ai.m_outsideConnection = building;
            return true;
        }

        private static void AfterTemplateReady(NetInfo __instance)
        {
            if (!enabled || __instance == null || registering) return;
            foreach (Profile profile in ActiveProfiles())
                if ((!profile.RegionalHighway || UsesEastShops(NagoyaMapJob.RequestedMap))
                    && __instance.name == profile.Template && PrefabCollection<NetInfo>.FindLoaded(profile.Name) == null)
                    TryRegister(__instance, profile, "template initialization");
        }

        internal static CommandResult Ensure()
        {
            return Ensure(Arterial);
        }

        internal static CommandResult EnsureFacility()
        {
            return Ensure(Facility);
        }

        private static CommandResult Ensure(Profile profile)
        {
            if (!enabled || !NagoyaMapJob.CanEditNativeMap)
                return CommandResult.Fail("The custom road requires a verified Nagoya opt-in map.");
            if (PrefabCollection<NetInfo>.FindLoaded(profile.Name) == null)
            {
                NetInfo template = PrefabCollection<NetInfo>.FindLoaded(profile.Template);
                if (template == null)
                    return CommandResult.Fail("Ground template is unavailable: " + profile.Template);
                TryRegister(template, profile, "manual registration");
            }
            return Status(profile);
        }

        private static void TryRegister(NetInfo source, Profile profile, string phase)
        {
            registering = true;
            GameObject instance = null;
            try
            {
                if (!profile.RegionalHighway && !profile.TrialStructure && (Math.Abs(source.m_halfWidth - 8f) > .01f
                    || (!profile.SingleOneWay && profile.GroundOneWayLanes == 0 && source.m_lanes.Length != profile.TemplateLanes)))
                    throw new InvalidOperationException("The loaded template cross-section differs.");
                var highwayAI = source.m_netAI as RoadBaseAI;
                if (profile.RegionalHighway && (highwayAI == null || source.m_halfWidth <= 2 ||
                    Array.FindAll(source.m_lanes, lane => (lane.m_vehicleType & VehicleInfo.VehicleType.Car) != 0).Length != profile.HighwayCarLanes))
                    throw new InvalidOperationException("The regional highway template has a different car lane count.");
                NetInfo.Lane onlyCarLane = profile.SingleOneWay ? ReadOneWayTemplate(source, 2)
                    : profile.SharedCarLane ? Array.Find(source.m_lanes, lane => lane.m_laneType == NetInfo.LaneType.Vehicle) : null;
                if (!profile.TrialStructure && profile.GroundOneWayLanes != 0) ReadOneWayTemplate(source, profile.GroundOneWayLanes);
                float oldEdge = profile.SingleOneWay || profile.GroundOneWayLanes != 0
                    ? source.m_halfWidth - source.m_pavementWidth : 5.6f;
                float scale = profile.RegionalHighway || profile.TrialStructure ? profile.HalfWidth / source.m_halfWidth : 0f;
                instance = UnityEngine.Object.Instantiate(source.gameObject);
                instance.name = profile.Name;
                NetInfo result = instance.GetComponent<NetInfo>();
                result.name = profile.Name;
                result.m_prefabInitialized = false;
                result.m_prefabDataIndex = -1;
                result.m_halfWidth = profile.HalfWidth;
                result.m_pavementWidth = profile.WalkWidth;
                result.m_minCornerOffset *= profile.HalfWidth / source.m_halfWidth;
                result.m_enableBendingNodes = true;
                result.m_enableMiddleNodes = true;
                result.m_flatJunctions = false;

                var lanes = new List<NetInfo.Lane>();
                foreach (NetInfo.Lane lane in source.m_lanes)
                {
                    if (onlyCarLane != null && lane != onlyCarLane && lane.m_laneType != NetInfo.LaneType.Pedestrian)
                        continue;
                    if (profile.LocalAccess && lane.m_laneType == NetInfo.LaneType.Parking)
                        continue;
                    if (profile.RegionalHighway)
                    {
                        var copy = Clone(lane);
                        copy.m_position *= scale;
                        copy.m_verticalOffset += profile.PavementLift;
                        if ((lane.m_vehicleType & VehicleInfo.VehicleType.Car) != 0)
                        {
                            if (profile.HighwayCarLanes == 4)
                            {
                                int rank = Array.FindAll(source.m_lanes, part => (part.m_vehicleType & VehicleInfo.VehicleType.Car) != 0
                                    && part.m_position < lane.m_position).Length;
                                copy.m_position = (rank - 1.5f) * profile.LaneWidth;
                            }
                            else
                                copy.m_position = Math.Sign(lane.m_position) * profile.LaneWidth * (profile.HighwayCarLanes == 3 ? 1f : .5f);
                            copy.m_width = profile.LaneWidth;
                        }
                        else copy.m_width *= scale;
                        copy.m_laneProps = null;
                        lanes.Add(copy);
                    }
                    else if (profile.TrialStructure)
                    {
                        var copy = Clone(lane);
                        copy.m_position *= scale;
                        copy.m_width *= scale;
                        copy.m_laneProps = null;
                        lanes.Add(copy);
                    }
                    else lanes.Add(CopyLane(lane, profile, oldEdge));
                }
                result.m_lanes = lanes.ToArray();
                var meshes = new Dictionary<Mesh, Mesh>();
                result.m_segments = Array.ConvertAll<NetInfo.Segment, NetInfo.Segment>(source.m_segments, item =>
                {
                    NetInfo.Segment part = Clone(item);
                    part.m_mesh = Narrow(item.m_mesh, meshes, profile, oldEdge, scale);
                    part.m_lodMesh = Narrow(item.m_lodMesh, meshes, profile, oldEdge, scale);
                    part.m_segmentMesh = null;
                    return part;
                });
                result.m_nodes = Array.ConvertAll<NetInfo.Node, NetInfo.Node>(source.m_nodes, item =>
                {
                    NetInfo.Node part = Clone(item);
                    part.m_mesh = Narrow(item.m_mesh, meshes, profile, oldEdge, scale);
                    part.m_lodMesh = Narrow(item.m_lodMesh, meshes, profile, oldEdge, scale);
                    part.m_nodeMesh = null;
                    return part;
                });
                PrefabCollection<NetInfo>.InitializePrefabs("Nagoya local roads", result, null);
                if (PrefabCollection<NetInfo>.FindLoaded(profile.Name) != result)
                    throw new InvalidOperationException("Prefab collection did not expose the new road.");
                if (profile == ChitaOutside)
                    AttachOutsideBuilding(PrefabCollection<BuildingInfo>.FindLoaded("Road Connection"));
                profile.Registration = phase;
                Debug.Log("[NagoyaCustomArterial] Registered " + profile.Name + " during " + phase + ".");
            }
            catch (Exception error)
            {
                profile.Registration = phase + ": " + error.GetBaseException().Message;
                if (instance != null && PrefabCollection<NetInfo>.FindLoaded(profile.Name) == null)
                    UnityEngine.Object.Destroy(instance);
                Debug.LogError("[NagoyaCustomArterial] " + profile.Registration);
            }
            finally { registering = false; }
        }

        private static NetInfo.Lane ReadOneWayTemplate(NetInfo source, int count)
        {
            NetInfo.Lane car = null;
            int vehicles = 0, left = 0, right = 0;
            foreach (NetInfo.Lane lane in source.m_lanes)
            {
                if (lane.m_laneType == NetInfo.LaneType.Vehicle)
                {
                    var direction = lane.m_direction;
                    if ((lane.m_vehicleType & VehicleInfo.VehicleType.Car) == 0
                        || (direction != NetInfo.Direction.Forward && direction != NetInfo.Direction.Backward)
                        || (car != null && car.m_direction != direction))
                        throw new InvalidOperationException("Expected car lanes with the same one-way direction.");
                    car = lane;
                    vehicles++;
                }
                if (lane.m_laneType == NetInfo.LaneType.Pedestrian && lane.m_position < 0) left++;
                if (lane.m_laneType == NetInfo.LaneType.Pedestrian && lane.m_position > 0) right++;
            }
            if (vehicles != count || left != 1 || right != 1 || source.m_pavementWidth <= 0f
                || source.m_pavementWidth >= source.m_halfWidth)
                throw new InvalidOperationException("Unexpected car lane count or missing sidewalk.");
            return car;
        }

        private static T Clone<T>(T value) where T : class
        {
            return (T)CopyFields.Invoke(value, null);
        }

        private static NetInfo.Lane CopyLane(NetInfo.Lane source, Profile profile, float oldEdge)
        {
            NetInfo.Lane lane = Clone(source);
            if (source.m_laneType == NetInfo.LaneType.Vehicle)
            {
                lane.m_verticalOffset += profile.PavementLift;
                if (profile.GroundOneWayLanes == 2)
                    lane.m_position = Math.Sign(source.m_position) * profile.LaneWidth / 2f;
                else if (profile.GroundOneWayLanes == 3)
                    lane.m_position = ScaleX(source.m_position, profile, oldEdge);
                else
                    lane.m_position = profile.SingleOneWay || profile.SharedCarLane ? 0f : profile.LocalAccess
                        ? Math.Sign(source.m_position) * profile.LaneWidth / 2f : ScaleX(source.m_position, profile);
                if (profile.SharedCarLane)
                {
                    lane.m_direction = NetInfo.Direction.Both;
                    lane.m_finalDirection = NetInfo.Direction.Both;
                }
                lane.m_width = profile.LaneWidth;
                if (profile.LocalAccess && profile.GroundOneWayLanes == 0) lane.m_speedLimit = 0.4f;
            }
            else if (source.m_laneType == NetInfo.LaneType.Pedestrian)
            {
                lane.m_verticalOffset += profile.PavementLift;
                lane.m_position = Math.Sign(source.m_position) * (profile.HalfWidth - profile.WalkWidth / 2f);
                lane.m_width = profile.WalkWidth;
            }
            string map = NagoyaMapJob.RequestedMap;
            if ((profile == MainStreet || profile == Connector) && (map == HattaJunctionMap || UsesNamikiSignal(map)))
                lane.m_laneProps = ScaleSignalProps(source, lane, profile);
            else if (profile.LocalAccess) lane.m_laneProps = null;
            return lane;
        }

        private static NetLaneProps ScaleSignalProps(NetInfo.Lane source, NetInfo.Lane lane, Profile profile)
        {
            if (source.m_laneProps == null || source.m_laneProps.m_props == null) return null;
            var props = new List<NetLaneProps.Prop>();
            foreach (var item in source.m_laneProps.m_props)
            {
                if (((item.m_startFlagsRequired | item.m_endFlagsRequired) & NetNode.Flags.TrafficLights) == 0) continue;
                var prop = Clone(item);
                prop.m_position.x = ScaleX(source.m_position + item.m_position.x, profile) - lane.m_position;
                prop.m_position.z *= profile.HalfWidth / 8f;
                prop.m_minLength *= profile.HalfWidth / 8f;
                props.Add(prop);
            }
            if (props.Count == 0) return null;
            var result = ScriptableObject.CreateInstance<NetLaneProps>();
            result.m_props = props.ToArray();
            return result;
        }

        private static float ScaleX(float x, Profile profile)
        {
            return ScaleX(x, profile, 5.6f);
        }

        private static float ScaleX(float x, Profile profile, float oldEdge)
        {
            float newEdge = profile.HalfWidth - profile.WalkWidth;
            float a = Math.Abs(x);
            return Math.Sign(x) * (a <= oldEdge ? a * newEdge / oldEdge
                : newEdge + (a - oldEdge) * profile.WalkWidth / (8f - oldEdge));
        }

        private static Mesh Narrow(Mesh original, Dictionary<Mesh, Mesh> cache, Profile profile, float oldEdge, float scale)
        {
            if (original == null) return null;
            Mesh mesh;
            if (cache.TryGetValue(original, out mesh)) return mesh;
            mesh = UnityEngine.Object.Instantiate(original);
            mesh.name = "Nagoya " + original.name;
            Vector3[] vertices = mesh.vertices;
            float lift = profile.PavementLift;
            for (int i = 0; i < vertices.Length; ++i)
            {
                vertices[i].x = profile.RegionalHighway || profile.TrialStructure ? vertices[i].x * scale : ScaleX(vertices[i].x, profile, oldEdge);
                vertices[i].y += lift;
            }
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            cache.Add(original, mesh);
            return mesh;
        }

        internal static CommandResult Status(string name)
        {
            foreach (Profile profile in ActiveProfiles())
                if (profile.Name == name) return Status(profile);
            return CommandResult.Fail("Unknown custom road profile.");
        }

        private static CommandResult Status(Profile profile)
        {
            NetInfo asset = PrefabCollection<NetInfo>.FindLoaded(profile.Name);
            if (asset == null)
                return CommandResult.Fail("Road prefab is unavailable: " + profile.Registration);
            StringBuilder result = new StringBuilder("{\"ok\":true,");
            result.Append(JsonUtil.StringField("prefab", asset.name)).Append(',')
                .Append(JsonUtil.StringField("registration", profile.Registration)).Append(",\"width\":")
                .Append(JsonUtil.Number(2 * asset.m_halfWidth)).Append(",\"sidewalkWidth\":")
                .Append(JsonUtil.Number(asset.m_pavementWidth)).Append(",\"lanes\":[");
            for (int i = 0; i < asset.m_lanes.Length; i++)
            {
                NetInfo.Lane lane = asset.m_lanes[i];
                if (i != 0) result.Append(',');
                result.Append('{').Append(JsonUtil.StringField("type", lane.m_laneType.ToString()))
                    .Append(",\"width\":").Append(JsonUtil.Number(lane.m_width))
                    .Append(",\"offset\":").Append(JsonUtil.Number(lane.m_position))
                    .Append(',').Append(JsonUtil.StringField("direction", lane.m_finalDirection.ToString())).Append('}');
            }
            result.Append("],\"segmentMeshes\":").Append(asset.m_segments.Length)
                .Append(",\"junctionMeshes\":").Append(asset.m_nodes.Length).Append('}');
            return CommandResult.FromJson(result.ToString());
        }

        internal static CommandResult Refit(string body)
        {
            return Refit(body, false);
        }

        internal static CommandResult Refit(string body, bool chita)
        {
            return Refit(body, chita, false, false);
        }

        internal static CommandResult RefitOdakaRamp(string body)
        {
            if (NagoyaMapJob.RequestedMap != "Nagoya-Real-Citywide-CityBatch-20261121-15"
                || SimulationManager.instance.m_metaData.m_updateMode != SimulationManager.UpdateMode.LoadMap)
                return CommandResult.Fail("Open the surveyed Odaka checkpoint in the map editor.");
            return Refit(body, false, true, false);
        }

        internal static CommandResult RefitGroundTrunk(string body)
        {
            if (SimulationManager.instance.m_metaData.m_updateMode != SimulationManager.UpdateMode.LoadMap)
                return CommandResult.Fail("Open the surveyed Nagoya map in the map editor.");
            return Refit(body, false, false, true);
        }

        private static CommandResult Refit(string body, bool chita, bool odaka, bool groundTrunk)
        {
            if (!enabled || !NagoyaMapJob.CanEditNativeMap)
                return CommandResult.Fail("Refit requires the verified Nagoya opt-in map.");
            string prefabName = JsonUtil.GetString(body, "prefab", PrefabName);
            bool oneWay = prefabName == OneWayTwoLaneName || prefabName == CompactOneWayTwoLaneName || prefabName == OneWayThreeLaneName;
            if (oneWay && SimulationManager.instance.m_metaData.m_updateMode != SimulationManager.UpdateMode.LoadMap)
                return CommandResult.Fail("Open the surveyed Nagoya map in the map editor.");
            bool local = prefabName == NarrowStreetName || prefabName == ConnectorName || prefabName == RiversideStreetName
                || prefabName == MainStreetName || prefabName == FacilityName;
            if (odaka ? prefabName != OdakaRampName
                : groundTrunk ? prefabName != ChitaHighwayName && prefabName != OdakaTrunkName && prefabName != Route247FourLaneName
                : !oneWay && !local && prefabName != PrefabName && !(chita && (prefabName == ChitaHighwayName || prefabName == ChitaElevatedName)))
                return CommandResult.Fail("Unknown road refit profile.");
            NetInfo asset = PrefabCollection<NetInfo>.FindLoaded(prefabName);
            if (asset == null || asset.m_prefabDataIndex < 0 || asset.m_prefabDataIndex > ushort.MaxValue)
                return CommandResult.Fail("Custom arterial is not registered with the game.");
            List<string> requests = JsonUtil.GetObjectArray(body, "segments");
            if (odaka ? requests.Count != 2 : requests.Count == 0 || requests.Count > 36)
                return CommandResult.Fail("Refit requires between 1 and 36 verified source segments.");
            NetManager net = NetManager.instance;
            var edits = new Dictionary<ushort, NetSegment>();
            var previousLaneLists = new Dictionary<ushort, uint>();
            foreach (string request in requests)
            {
                int id = (int)JsonUtil.GetNumber(request, "id", 0);
                if (id <= 0 || id >= net.m_segments.m_buffer.Length || edits.ContainsKey((ushort)id))
                    return CommandResult.Fail("Invalid or duplicate source segment ID.");
                NetSegment segment = net.m_segments.m_buffer[id];
                if ((segment.m_flags & NetSegment.Flags.Created) == 0 || segment.Info == null
                    || (odaka ? !MatchesOdakaRamp(net, id, segment, request)
                        : groundTrunk ? !MatchesSurveyedTrunk(net, segment, request)
                        : chita ? segment.Info.name != (prefabName == ChitaElevatedName ? "Highway Elevated" : "Highway")
                        : oneWay ? !MatchesSurveyedOneWay(net, segment, prefabName, request)
                        : local ? !(LocalSourceMatches(id, segment.Info.name, prefabName)
                                  || SurveyedMediumSourceMatches(net, segment, prefabName, request))
                              : segment.Info.name != TemplateName)
                    || segment.m_startNode != (int)JsonUtil.GetNumber(request, "startNode", 0)
                    || segment.m_endNode != (int)JsonUtil.GetNumber(request, "endNode", 0))
                    return CommandResult.Fail("Source segment, road type or connected node changed.");
                if (segment.m_lanes != 0 && segment.Info.m_lanes.Length != asset.m_lanes.Length)
                {
                    previousLaneLists.Add((ushort)id, segment.m_lanes);
                    segment.m_lanes = 0;
                }
                if (groundTrunk)
                {
                    bool oldForward, oldBackward, newForward, newBackward;
                    GameState.ReadCarDirections(segment.Info, segment.m_flags, out oldForward, out oldBackward);
                    GameState.ReadCarDirections(asset, segment.m_flags, out newForward, out newBackward);
                    if (oldForward == oldBackward || oldForward != newForward || oldBackward != newBackward)
                        return CommandResult.Fail("The ground trunk refit must preserve the native one-way direction.");
                }
                segment.m_infoIndex = (ushort)asset.m_prefabDataIndex;
                if (!groundTrunk && !oneWay)
                {
                    segment.m_startDirection = Tangent(request, "startDirection", segment.m_startDirection);
                    segment.m_endDirection = Tangent(request, "endDirection", segment.m_endDirection);
                }
                if (odaka || oneWay)
                {
                    bool forward, backward;
                    GameState.ReadCarDirections(asset, segment.m_flags, out forward, out backward);
                    if (forward == backward)
                        return CommandResult.Fail("The profile must carry cars in a single direction.");
                    string expected = oneWay ? JsonUtil.GetString(request, "carDirection", "") : "startToEnd";
                    if (expected != "startToEnd" && expected != "endToStart")
                        return CommandResult.Fail("Specify the surveyed one-way travel direction.");
                    if (forward != (expected == "startToEnd")) segment.m_flags ^= NetSegment.Flags.Invert;
                }
                edits.Add((ushort)id, segment);
            }
            var positions = new Dictionary<ushort, Vector3>();
            foreach (string request in JsonUtil.GetObjectArray(body, "moveNodes"))
            {
                int id = (int)JsonUtil.GetNumber(request, "id", 0);
                if (!local || id < 1 || id >= net.m_nodes.m_buffer.Length || positions.ContainsKey((ushort)id))
                    return CommandResult.Fail("Invalid local road node move.");
                bool isEndpoint = false;
                foreach (NetSegment segment in edits.Values)
                    if (segment.m_startNode == id || segment.m_endNode == id) isEndpoint = true;
                if (!isEndpoint) return CommandResult.Fail("Node is outside the refit corridor.");
                NetNode node = net.m_nodes.m_buffer[id];
                Vector3 previous = node.m_position;
                Vector3 expected = new Vector3(JsonUtil.GetPointNumber(request, "from", "x", float.NaN),
                    previous.y, JsonUtil.GetPointNumber(request, "from", "z", float.NaN));
                Vector3 next = new Vector3(JsonUtil.GetPointNumber(request, "to", "x", float.NaN),
                    previous.y, JsonUtil.GetPointNumber(request, "to", "z", float.NaN));
                if ((node.m_flags & NetNode.Flags.Created) == 0 || !((previous - expected).sqrMagnitude < .01f)
                    || !((previous - next).sqrMagnitude <= 4f))
                    return CommandResult.Fail("Existing node position changed or shift exceeds two metres.");
                positions.Add((ushort)id, next);
            }
            bool dryRun = JsonUtil.GetBool(body, "dryRun", true);
            if (!dryRun)
            {
                var replacements = new Dictionary<ushort, uint>();
                var simulation = SimulationManager.instance;
                var randomizer = simulation.m_randomizer;
                foreach (ushort id in previousLaneLists.Keys)
                {
                    uint firstLane;
                    if (!net.CreateLanes(out firstLane, ref randomizer, id, asset.m_lanes.Length))
                    {
                        if (firstLane != 0) net.ReleaseLanes(firstLane);
                        foreach (uint lane in replacements.Values) net.ReleaseLanes(lane);
                        return CommandResult.Fail("The native lane pool could not allocate the replacement lanes.");
                    }
                    replacements.Add(id, firstLane);
                }
                simulation.m_randomizer = randomizer;
                foreach (uint lanes in previousLaneLists.Values)
                    net.ReleaseLanes(lanes);
                foreach (var edit in edits)
                {
                    NetSegment segment = edit.Value;
                    uint firstLane;
                    if (replacements.TryGetValue(edit.Key, out firstLane)) segment.m_lanes = firstLane;
                    net.m_segments.m_buffer[edit.Key] = segment;
                }
                foreach (var entry in positions)
                    net.MoveNode(entry.Key, entry.Value);
                foreach (var edit in edits)
                {
                    net.m_segments.m_buffer[edit.Key].UpdateLanes(edit.Key, false);
                    net.UpdateSegment(edit.Key);
                    net.UpdateNode(edit.Value.m_startNode);
                    net.UpdateNode(edit.Value.m_endNode);
                }
            }
            return CommandResult.FromJson("{\"ok\":true,\"dryRun\":" + JsonUtil.Bool(dryRun)
                + ",\"refittedSegments\":" + edits.Count + ",\"movedNodes\":" + positions.Count + "}");
        }

        private static bool MatchesOdakaRamp(NetManager net, int id, NetSegment segment, string request)
        {
            if (segment.Info.name != "HighwayRamp" && segment.Info.name != OdakaRampName) return false;
            bool surveyed = id == 1468 && segment.m_startNode == 11101 && segment.m_endNode == 20709
                || id == 21720 && segment.m_startNode == 20709 && segment.m_endNode == 23072;
            return surveyed
                && EndpointMatches(net.m_nodes.m_buffer[segment.m_startNode].m_position, request, "sourceStart")
                && EndpointMatches(net.m_nodes.m_buffer[segment.m_endNode].m_position, request, "sourceEnd");
        }

        private static bool MatchesSurveyedTrunk(NetManager net, NetSegment segment, string request)
        {
            if (segment.Info.name != "Highway") return false;
            Vector3 start = net.m_nodes.m_buffer[segment.m_startNode].m_position;
            Vector3 end = net.m_nodes.m_buffer[segment.m_endNode].m_position;
            var terrain = TerrainManager.instance;
            return EndpointMatches(start, request, "sourceStart") && EndpointMatches(end, request, "sourceEnd")
                && Math.Abs(start.y - terrain.SampleRawHeightSmoothWithWater(start, false, 0)) <= .25f
                && Math.Abs(end.y - terrain.SampleRawHeightSmoothWithWater(end, false, 0)) <= .25f;
        }

        private static bool MatchesSurveyedOneWay(NetManager net, NetSegment segment, string destination, string request)
        {
            string source = segment.Info.name;
            if (JsonUtil.GetString(request, "sourcePrefab", "") != source
                || !EndpointMatches(net.m_nodes.m_buffer[segment.m_startNode].m_position, request, "sourceStart")
                || !EndpointMatches(net.m_nodes.m_buffer[segment.m_endNode].m_position, request, "sourceEnd"))
                return false;
            if (source == "Medium Road") return true;
            if (source != OneWayTwoLaneName || destination != CompactOneWayTwoLaneName) return false;
            bool forward, backward;
            GameState.ReadCarDirections(segment.Info, segment.m_flags, out forward, out backward);
            return forward != backward && JsonUtil.GetString(request, "carDirection", "") == (forward ? "startToEnd" : "endToStart");
        }

        private static bool LocalSourceMatches(int id, string source, string destination)
        {
            if (destination == FacilityName)
                return NagoyaMapJob.RequestedMap == HattaEastShopsMap && source == "Basic Road" && (id == 10189 || id == 12923);
            if (source == "Basic Road" || source == FacilityName) return true;
            if (NagoyaMapJob.RequestedMap != NagoyaHattaShops.MapName) return false;
            return (destination == ConnectorName && source == "Medium Road" && (id == 7554 || id == 10619))
                || (destination == MainStreetName && source == ConnectorName && id == 19317);
        }

        private static bool SurveyedMediumSourceMatches(NetManager net, NetSegment source, string destination, string request)
        {
            if (source.Info.name != "Medium Road" || JsonUtil.GetString(request, "sourcePrefab", "") != source.Info.name
                || (destination != MainStreetName && destination != ConnectorName && destination != RiversideStreetName))
                return false;
            return EndpointMatches(net.m_nodes.m_buffer[source.m_startNode].m_position, request, "sourceStart")
                && EndpointMatches(net.m_nodes.m_buffer[source.m_endNode].m_position, request, "sourceEnd");
        }

        private static bool EndpointMatches(Vector3 position, string request, string endpoint)
        {
            var expected = new Vector3(JsonUtil.GetPointNumber(request, endpoint, "x", float.NaN),
                JsonUtil.GetPointNumber(request, endpoint, "y", float.NaN),
                JsonUtil.GetPointNumber(request, endpoint, "z", float.NaN));
            return (expected - position).sqrMagnitude < .0004f;
        }

        internal static CommandResult JoinHattaWestApproach(bool dryRun)
        {
            if (!enabled || !NagoyaMapJob.CanEditNativeMap || NagoyaMapJob.RequestedMap != NagoyaHattaShops.MapName)
                return CommandResult.Fail("The join requires the Hatta shops source map.");
            const ushort oldId = 14573, westId = 4241, junction = 10757, oldEnd = 12328, westEnd = 2898;
            NetManager net = NetManager.instance;
            NetSegment stub = net.m_segments.m_buffer[oldId], west = net.m_segments.m_buffer[westId];
            NetInfo profile = PrefabCollection<NetInfo>.FindLoaded(MainStreetName);
            NetNode westNode = net.m_nodes.m_buffer[westEnd], oldNode = net.m_nodes.m_buffer[oldEnd];
            NetNode intersection = net.m_nodes.m_buffer[junction];
            if (profile == null || stub.Info == null || stub.Info.name != "Basic Road" || west.Info == null
                || (west.Info.name != "Basic Road" && west.Info != profile) || stub.m_startNode != oldEnd
                || stub.m_endNode != junction || west.m_endNode != westEnd || westNode.CountSegments() != 1
                || oldNode.CountSegments() != 1 || intersection.CountSegments() != 4
                || (westNode.m_position - new Vector3(-2466.891f, 140.36f, 96.529f)).sqrMagnitude > .01f
                || (oldNode.m_position - new Vector3(-2465.61f, 140.36f, 96.905f)).sqrMagnitude > .01f)
                return CommandResult.Fail("The surveyed gap, road or junction changed.");
            float gap = Vector3.Distance(westNode.m_position, oldNode.m_position);
            if (dryRun) return CommandResult.FromJson("{\"ok\":true,\"gapGameM\":" + JsonUtil.Number(gap) + "}");

            var sim = SimulationManager.instance;
            var random = sim.m_randomizer;
            Vector3 direction = intersection.m_position - westNode.m_position;
            direction.y = 0;
            direction.Normalize();
            ushort replacement;
            if (!net.CreateSegment(out replacement, ref random, profile, westEnd, junction, direction, -direction,
                sim.m_currentBuildIndex, sim.m_currentBuildIndex, (stub.m_flags & NetSegment.Flags.Invert) != 0))
                return CommandResult.Fail("The game could not join the approaches. The old segment still exists.");
            sim.m_randomizer = random;
            sim.m_currentBuildIndex += 2u;
            net.ReleaseSegment(oldId, false);
            net.UpdateNode(westEnd);
            net.UpdateNode(junction);
            return CommandResult.FromJson("{\"ok\":true,\"removedSegment\":" + oldId + ",\"replacementSegment\":"
                + replacement + ",\"gapGameM\":" + JsonUtil.Number(gap) + "}");
        }

        private static Vector3 Tangent(string json, string key, Vector3 original)
        {
            Vector3 tangent = new Vector3(JsonUtil.GetPointNumber(json, key, "x", original.x), 0,
                JsonUtil.GetPointNumber(json, key, "z", original.z));
            Vector3 toward = new Vector3(original.x, 0, original.z).normalized;
            if (tangent.sqrMagnitude < .8f || Vector3.Dot(tangent.normalized, toward) < .82f)
                throw new ArgumentException("A tangent turns away from the source road.");
            return tangent.normalized;
        }
    }
}
