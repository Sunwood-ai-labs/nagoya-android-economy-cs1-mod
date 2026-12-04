using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaFrontageWalk
    {
        private static readonly string Folder = DataPath.At(@"real-terrain-20261120\frontage-walks");
        private const float Width = .68f;
        private static readonly Dictionary<int, GameObject> Applied = new Dictionary<int, GameObject>();
        private static Material paving;

        internal static CommandResult Place(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap)
                return CommandResult.Fail("The frontage walkway needs the verified Nagoya map.");
            bool dry = JsonUtil.GetBool(body, "dryRun", true);
            int id = (int)JsonUtil.GetNumber(body, "buildingId", 0f);
            string firstMap = JsonUtil.GetString(body, "firstMap", "");
            string current = NagoyaMapJob.RequestedMap;
            if (MapNumber(firstMap) < 0 || !IsCityBatch(current)
                || firstMap.Substring(0, firstMap.Length - 2) != current.Substring(0, current.Length - 2))
                return CommandResult.Fail("Specify the CityBatch map that receives this surveyed walkway.");
            Building[] buildings = BuildingManager.instance.m_buildings.m_buffer;
            if (id < 1 || id >= buildings.Length)
                return CommandResult.Fail("Building ID is outside the native buffer.");
            Building building = buildings[id];
            Vector3 site = new Vector3(JsonUtil.GetNumber(body, "x", float.NaN), building.m_position.y,
                JsonUtil.GetNumber(body, "z", float.NaN));
            if ((building.m_flags & (Building.Flags.Created | Building.Flags.Deleted | Building.Flags.Completed))
                    != (Building.Flags.Created | Building.Flags.Completed)
                || building.Info == null || building.Info.name != JsonUtil.GetString(body, "prefab", "")
                || !((building.m_position - site).sqrMagnitude <= .001f)
                || building.m_accessSegment == 0 || building.m_accessSegment != JsonUtil.GetNumber(body, "roadId", 0f))
                return CommandResult.Fail("The verified house, location or connecting road changed.");
            Vector3 start = building.CalculateSidewalkPosition(0, 0);
            Vector3 walk;
            uint lane;
            if (!FindWalk(start, building.m_accessSegment, out walk, out lane))
                return CommandResult.Fail("No native pedestrian lane is available on the confirmed road.");
            float span = new Vector2(walk.x - start.x, walk.z - start.z).magnitude;
            if (span < .8f || span > 18f)
                return CommandResult.Fail("The native entrance and sidewalk are outside the frontage walkway's range.");

            bool restored = Applied.ContainsKey(id);
            if (!dry && !restored)
            {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, firstMap + "-" + id + ".json");
                if (File.Exists(path) && File.ReadAllText(path) != body)
                    return CommandResult.Fail("A different walkway request is already recorded for this map and house.");
                GameObject host = DrawWalk(start, walk, id);
                try
                {
                    if (!File.Exists(path)) File.WriteAllText(path, body);
                    Applied.Add(id, host);
                }
                catch
                {
                    DestroyWalk(host);
                    throw;
                }
            }
            return CommandResult.FromJson("{\"ok\":true,\"dryRun\":" + JsonUtil.Bool(dry)
                + ",\"alreadyVisible\":" + JsonUtil.Bool(restored) + ",\"buildingId\":" + id
                + ",\"roadId\":" + building.m_accessSegment + ",\"pedestrianLaneId\":" + lane
                + ",\"width\":" + JsonUtil.Number(Width) + ",\"length\":" + JsonUtil.Number(span)
                + ",\"start\":" + PointJson(start) + ",\"sidewalk\":" + PointJson(walk)
                + ",\"startSurfaceHeight\":" + JsonUtil.Number(SurfaceHeight(start))
                + ",\"middleSurfaceHeight\":" + JsonUtil.Number(SurfaceHeight((start + walk) * .5f))
                + ",\"sidewalkSurfaceHeight\":" + JsonUtil.Number(SurfaceHeight(walk)) + "}");
        }

        private static bool FindWalk(Vector3 start, ushort road, out Vector3 end, out uint chosen)
        {
            NetManager net = NetManager.instance;
            NetSegment segment = net.m_segments.m_buffer[road];
            NetInfo info = segment.Info;
            end = Vector3.zero;
            chosen = 0;
            if (info == null || (segment.m_flags & NetSegment.Flags.Created) == 0) return false;
            uint laneId = segment.m_lanes;
            float best = float.MaxValue;
            for (int index = 0; laneId != 0 && index < info.m_lanes.Length; ++index)
            {
                NetLane lane = net.m_lanes.m_buffer[laneId];
                if ((info.m_lanes[index].m_laneType & NetInfo.LaneType.Pedestrian) != 0)
                {
                    for (int i = 0; i <= 100; ++i)
                    {
                        Vector3 p = lane.m_bezier.Position(i / 100f);
                        float distance = new Vector2(p.x - start.x, p.z - start.z).sqrMagnitude;
                        if (distance >= best) continue;
                        end = p;
                        best = distance;
                        chosen = laneId;
                    }
                }
                laneId = lane.m_nextLane;
            }
            return chosen != 0;
        }

        private static GameObject DrawWalk(Vector3 from, Vector3 to, int id)
        {
            if (paving == null)
            {
                var shader = Shader.Find("Diffuse");
                if (shader == null) throw new InvalidOperationException("The diffuse pavement shader is unavailable.");
                paving = new Material(shader);
                paving.color = new Color(.16f, .18f, .19f);
            }
            var across = new Vector3(to.z - from.z, 0, from.x - to.x).normalized * (Width / 2f);
            const int pieces = 20;
            var vertices = new Vector3[2 * (pieces + 1)];
            var triangles = new int[pieces * 6];
            for (int i = 0; i <= pieces; ++i)
            {
                float step = i / (float)pieces;
                Vector3 center = Vector3.Lerp(from, to, step);
                for (int edge = 0; edge < 2; ++edge)
                {
                    Vector3 p = center + (edge == 0 ? across : -across);
                    p.y = SurfaceHeight(p) + .15f;
                    vertices[2 * i + edge] = p;
                }
                if (i == pieces) break;
                int q = 2 * i, t = 6 * i;
                triangles[t] = q; triangles[t + 1] = q + 1; triangles[t + 2] = q + 2;
                triangles[t + 3] = q + 1; triangles[t + 4] = q + 3; triangles[t + 5] = q + 2;
            }
            var mesh = new Mesh();
            mesh.name = "Nagoya frontage paving " + id;
            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var host = new GameObject(mesh.name);
            host.AddComponent<MeshFilter>().sharedMesh = mesh;
            host.AddComponent<MeshRenderer>().sharedMaterial = paving;
            return host;
        }

        internal static void Restore(string map)
        {
            if (!IsCityBatch(map) || !Directory.Exists(Folder)) return;
            foreach (string path in Directory.GetFiles(Folder, map.Substring(0, map.Length - 2) + "*.json"))
            {
                string body = File.ReadAllText(path);
                int first = MapNumber(JsonUtil.GetString(body, "firstMap", ""));
                if (first < 0 || first > MapNumber(map)) continue;
                CommandResult result = Place(body);
                if (!result.Ok) Debug.LogWarning("[NagoyaFrontageWalk] " + result.Error);
            }
        }

        private static bool IsCityBatch(string map) { return MapNumber(map) >= 0; }

        private static float SurfaceHeight(Vector3 position)
        {
            return TerrainManager.instance.SampleDetailHeightSmooth(position);
        }

        private static int MapNumber(string map)
        {
            var match = Regex.Match(map ?? "", @"\ANagoya-Real-Citywide-CityBatch-[0-9]{8}-([0-9]{2})\z");
            return match.Success ? int.Parse(match.Groups[1].Value) : -1;
        }

        private static string PointJson(Vector3 p)
        {
            return "{\"x\":" + JsonUtil.Number(p.x) + ",\"y\":" + JsonUtil.Number(p.y) + ",\"z\":" + JsonUtil.Number(p.z) + "}";
        }

        private static void DestroyWalk(GameObject host)
        {
            UnityEngine.Object.Destroy(host.GetComponent<MeshFilter>().sharedMesh);
            UnityEngine.Object.Destroy(host);
        }

        internal static void Release()
        {
            foreach (GameObject host in Applied.Values) DestroyWalk(host);
            Applied.Clear();
            if (paving != null) UnityEngine.Object.Destroy(paving);
            paving = null;
        }
    }
}
