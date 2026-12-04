using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaHattaShops
    {
        internal const string JrStationPrefab = "Nagoya PLATEAU JR Nagoya Station";
        private static Shop jrStation;
        private static Vector3 trackCenter, entrance;
        private static Vector3 trackAxis;
        private static float stationGround;
        private static int platformTriangles;

        private static void PrepareJrStation(Harmony harmony, string[] args)
        {
            if (Array.IndexOf(args, "-nagoya-jr-station") < 0 || district == null)
                return;
            string path = DataPath.At(@"road-plan-width9m-v1\full-map-real-scale-20261126\jr-nagoya-station-20261127\station-layout.tsv");
            string[] values = File.ReadAllText(path).Trim().Split('\t');
            if (values.Length != 10) throw new InvalidDataException("Expected a single surveyed JR station layout.");
            Shop source = Array.Find(district, item => item.Id == values[0] && item.Landmark);
            if (source == null) throw new InvalidDataException("JR station CityGML lot not found.");
            jrStation = new Shop {
                Id = source.Id, Name = JrStationPrefab, TemplateName = "Train Station",
                Geometry = source.Geometry, Texture = source.Texture, Count = source.Count,
                Landmark = true, District = true, Station = true, LandmarkLabel = "JR 名古屋駅",
                X = source.X, Z = source.Z, Angle = source.Angle, FrontageDistance = source.FrontageDistance,
                Road = source.Road, AllowedRoads = source.AllowedRoads,
                SubService = ItemClass.SubService.PublicTransportTrain
            };
            trackCenter = new Vector3(Parse(values[1]), Parse(values[2]), Parse(values[3]));
            trackAxis = new Vector3(Parse(values[4]), 0, Parse(values[5])).normalized;
            entrance = new Vector3(Parse(values[6]), Parse(values[7]), Parse(values[8]));
            stationGround = Parse(values[9]);
            if (trackAxis.sqrMagnitude < .9f || trackCenter.y - stationGround < 3f ||
                Vector2.Distance(new Vector2(trackCenter.x, trackCenter.z), new Vector2(source.X, source.Z)) > 150f)
                throw new InvalidDataException("JR platform axis or grade is out of range.");
            AddTemplateEntry(jrStation);
            JrPassengerEvents.Install(harmony);
        }

        private static Vector3 StationLocal(Vector3 world)
        {
            Quaternion inverse = Quaternion.AngleAxis(jrStation.Angle * Mathf.Rad2Deg, Vector3.up);
            return inverse * (world - new Vector3(jrStation.X, stationGround, jrStation.Z));
        }

        private static Vector3 StationTemplatePoint(Vector3 template)
        {
            Vector3 right = new Vector3(-trackAxis.z, 0, trackAxis.x);
            return StationLocal(trackCenter + trackAxis * template.x + right * (template.z - 8f) + Vector3.up * template.y);
        }

        private static Vector3 StationPathLocal(Vector3 world)
        {
            Vector3 local = StationLocal(world);
            local.z = -local.z;
            return local;
        }

        private static Vector3 StationPathPoint(Vector3 template)
        {
            Vector3 local = StationTemplatePoint(template);
            local.z = -local.z;
            return local;
        }

        private static void ConfigureJrStation(BuildingInfo target, BuildingInfo template)
        {
            BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            MethodInfo clone = typeof(object).GetMethod("MemberwiseClone", flags);
            BuildingInfo.PathInfo[] paths = template.m_paths;
            if (paths == null || paths.Length != 3 || paths[0] == null || paths[0].m_nodes == null || paths[0].m_nodes.Length != 2)
                throw new InvalidDataException("The native Train Station path layout differs.");
            target.m_paths = new BuildingInfo.PathInfo[paths.Length];
            for (int i = 0; i < paths.Length; i++)
            {
                BuildingInfo.PathInfo entry = (BuildingInfo.PathInfo)clone.Invoke(paths[i], null);
                entry.m_nodes = Array.ConvertAll<Vector3, Vector3>(paths[i].m_nodes, StationPathPoint);
                if (entry.m_curveTargets != null)
                    entry.m_curveTargets = Array.ConvertAll<Vector3, Vector3>(paths[i].m_curveTargets, StationPathPoint);
                if (i == 1)
                {
                    // The concourse reaches the surveyed street frontage at ground level.
                    entry.m_nodes[0] = StationPathLocal(entrance);
                    if (entry.m_curveTargets != null && entry.m_curveTargets.Length != 0)
                        entry.m_curveTargets[0] = (entry.m_nodes[0] + entry.m_nodes[1]) * .5f;
                }
                entry.m_keepElevation = true;
                entry.m_maxSnapDistance = .5f;
                target.m_paths[i] = entry;
            }
            TransportStationAI station = target.GetComponent<TransportStationAI>();
            DepotAI native = template.GetComponent<DepotAI>();
            if (station == null || native == null) throw new InvalidDataException("Missing native station component on the prefab clone.");
            station.m_spawnPosition = StationPathPoint(native.m_spawnPosition);
            station.m_spawnTarget = StationPathPoint(native.m_spawnTarget);
            station.m_spawnPosition2 = StationPathPoint(native.m_spawnPosition2);
            station.m_spawnTarget2 = StationPathPoint(native.m_spawnTarget2);
        }

        private static void AppendJrPlatforms(Mesh mesh)
        {
            var positions = new List<Vector3>(mesh.vertices);
            var normal = new List<Vector3>(mesh.normals);
            var tangent = new List<Vector4>(mesh.tangents);
            var colors = new List<Color32>(mesh.colors32);
            var uv = new List<Vector2>(mesh.uv);
            var indices = new List<int>(mesh.triangles);
            int previousTriangles = indices.Count / 3;
            foreach (float side in new[] { -1f, 1f })
            {
                float inner = side * 5f + 8f;
                float outer = side * 9f + 8f;
                float a = Mathf.Min(inner, outer), b = Mathf.Max(inner, outer);
                Vector3 p = StationTemplatePoint(new Vector3(-66f, .93f, a));
                Vector3 q = StationTemplatePoint(new Vector3(-66f, .93f, b));
                Vector3 r = StationTemplatePoint(new Vector3(66f, .93f, b));
                Vector3 s = StationTemplatePoint(new Vector3(66f, .93f, a));
                AppendPlatformFace(positions, normal, tangent, colors, uv, indices, p, q, r, s);
                Vector3 down = Vector3.down * 1.1f;
                AppendPlatformFace(positions, normal, tangent, colors, uv, indices, q, p, p + down, q + down);
                AppendPlatformFace(positions, normal, tangent, colors, uv, indices, r, q, q + down, r + down);
                AppendPlatformFace(positions, normal, tangent, colors, uv, indices, s, r, r + down, s + down);
                AppendPlatformFace(positions, normal, tangent, colors, uv, indices, p, s, s + down, p + down);
            }
            mesh.Clear();
            mesh.vertices = positions.ToArray(); mesh.normals = normal.ToArray();
            mesh.tangents = tangent.ToArray(); mesh.colors32 = colors.ToArray();
            mesh.uv = uv.ToArray(); mesh.triangles = indices.ToArray();
            mesh.RecalculateBounds();
            platformTriangles = indices.Count / 3 - previousTriangles;
        }
        
        private static void AppendPlatformFace(List<Vector3> positions, List<Vector3> normals,
            List<Vector4> tangents, List<Color32> colors, List<Vector2> uv, List<int> indices,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int start = positions.Count;
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            Vector3 t = (b - a).normalized;
            positions.AddRange(new[] { a, b, c, d });
            for (int i = 0; i < 4; i++)
            {
                normals.Add(n); tangents.Add(new Vector4(t.x, t.y, t.z, 1f));
                colors.Add(new Color32(255, 255, 255, 255));
                uv.Add(new Vector2(.98f, .98f));
            }
            indices.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
        }

        internal static bool JrPlacementMatches(Vector3 position, float angle)
        {
            return jrStation != null && AtSource(position, jrStation) && Math.Abs(angle - jrStation.Angle) < .0001f;
        }

        internal static CommandResult CommissionJrPlatform(int id)
        {
            CommandResult validation = JrGeometry(id);
            if (!validation.Ok) return validation;
            BuildingManager manager = BuildingManager.instance;
            Building[] buildings = manager.m_buildings.m_buffer;
            buildings[id].m_flags |= Building.Flags.FixedHeight;
            buildings[id].m_frame0.m_constructState = buildings[id].m_frame1.m_constructState = byte.MaxValue;
            buildings[id].m_frame2.m_constructState = buildings[id].m_frame3.m_constructState = byte.MaxValue;
            manager.UpdateBuilding((ushort)id);
            manager.UpdateBuildingRenderer((ushort)id, true);
            NetManager network = NetManager.instance;
            ushort railId = 0;
            ushort node = buildings[id].m_netNode;
            for (int count = 0; node != 0 && count < 64; ++count)
            {
                NetNode current = network.m_nodes.m_buffer[node];
                for (int index = 0; index < 8; ++index)
                {
                    ushort proposed = current.GetSegment(index);
                    if (proposed == 0) continue;
                    NetInfo info = network.m_segments.m_buffer[proposed].Info;
                    if (info != null && (info.name == "Train Station Track" || info.name == "Train Station Track Elevated"))
                        railId = proposed;
                }
                node = current.m_nextBuildingNode;
            }
            if (railId == 0) return CommandResult.Fail("JR Nagoya station platform track is absent.");
            NetInfo elevated = PrefabCollection<NetInfo>.FindLoaded("Train Station Track Elevated");
            if (elevated == null) return CommandResult.Fail("Native elevated train station track is unavailable.");
            NetSegment rail = network.m_segments.m_buffer[railId];
            if (rail.Info != elevated)
            {
                if (rail.Info.m_lanes.Length != elevated.m_lanes.Length)
                    return CommandResult.Fail("Native elevated platform has incompatible lanes.");
                network.m_segments.m_buffer[railId].Info = elevated;
                network.UpdateNode(rail.m_startNode);
                network.UpdateNode(rail.m_endNode);
                network.UpdateSegment(railId);
                network.UpdateSegmentRenderer(railId, true);
            }
            return CommandResult.FromJson("{\"ok\":true,\"stationId\":" + id + ",\"trackId\":" + railId +
                ",\"prefab\":\"" + JsonUtil.Escape(network.m_segments.m_buffer[railId].Info.name) +
                "\",\"constructState\":" + buildings[id].m_frame0.m_constructState + "}");
        }

        internal static CommandResult JrGeometry(int id)
        {
            if (jrStation == null || id <= 0 || id >= BuildingManager.instance.m_buildings.m_buffer.Length)
                return CommandResult.Fail("JR Nagoya station is not active in this save.");
            Building building = BuildingManager.instance.m_buildings.m_buffer[id];
            if ((building.m_flags & Building.Flags.Created) == 0 || building.Info == null || building.Info.name != JrStationPrefab ||
                !(building.Info.m_buildingAI is TransportStationAI) || !AtSource(building.m_position, jrStation))
                return CommandResult.Fail("The native JR building or its original PLATEAU location differs.");
            if (Math.Abs(building.m_position.y - stationGround) > .03f)
                return CommandResult.Fail("The surveyed JR station ground level differs.");
            int additional;
            string mismatch = VerifyLandmarkGeometry(jrStation, building, out additional);
            if (mismatch != null) return CommandResult.Fail(mismatch);
            return CommandResult.FromJson("{\"ok\":true,\"buildingId\":" + id + ",\"verifiedSourceTriangles\":" + jrStation.Count +
                ",\"platformTriangles\":" + platformTriangles + ",\"templateVisible\":" +
                JsonUtil.Bool(building.Info.gameObject.activeInHierarchy) + "}");
        }
    }

    internal static class JrPassengerEvents
    {
        private sealed class Event
        {
            internal ushort Line, Train, Stop;
            internal uint Frame;
            internal int Passengers;
        }
        private static readonly Queue<Event> Recent = new Queue<Event>();
        internal static void Install(Harmony harmony)
        {
            foreach (string method in new[] { "LoadPassengers", "UnloadPassengers" })
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                MethodInfo target = typeof(PassengerTrainAI).GetMethod(method, flags, null,
                    new[] { typeof(ushort), typeof(Vehicle).MakeByRefType(), typeof(ushort), typeof(ushort) }, null);
                const BindingFlags hook = BindingFlags.Static | BindingFlags.NonPublic;
                harmony.Patch(target, new HarmonyMethod(typeof(JrPassengerEvents).GetMethod("Before", hook)),
                    new HarmonyMethod(typeof(JrPassengerEvents).GetMethod("After", hook)), null, null);
            }
        }

        private static void Before(ref Vehicle __1, out int __state)
        {
            __state = __1.m_transferSize;
        }
        private static void After(ushort __0, ref Vehicle __1, ushort __2, int __state)
        {
            int change = __1.m_transferSize - __state;
            if (change == 0 || __1.m_transportLine == 0) return;
            if (Recent.Count == 500) Recent.Dequeue();
            Recent.Enqueue(new Event { Line = __1.m_transportLine, Train = __0, Stop = __2, Passengers = change,
                Frame = SimulationManager.instance.m_currentFrameIndex });
        }

        internal static CommandResult Status(ushort line)
        {
            var json = new StringBuilder("{\"ok\":true,\"events\":[");
            bool first = true;
            foreach (Event e in Recent)
            {
                if (e.Line != line) continue;
                if (!first) json.Append(',');
                first = false;
                json.Append("{\"train\":").Append(e.Train).Append(",\"stop\":").Append(e.Stop)
                    .Append(",\"frame\":").Append(e.Frame).Append(",\"change\":").Append(e.Passengers).Append('}');
            }
            return CommandResult.FromJson(json.Append("]}").ToString());
        }
    }
}

