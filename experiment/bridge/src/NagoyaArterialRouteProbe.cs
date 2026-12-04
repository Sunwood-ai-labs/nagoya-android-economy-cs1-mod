using System;
using System.Collections.Generic;
using System.Text;
using ColossalFramework.Math;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaArterialRouteProbe
    {
        private static readonly uint[] Paths = new uint[4];
        private static readonly string[] Labels = { "car", "carReverse", "pedestrian", "pedestrianReverse" };

        internal static CommandResult Start(string body)
        {
            if (Array.Exists(Paths, value => value != 0))
                return CommandResult.Fail("Read or cancel the existing route probe first.");
            Vector3 start = Locate(body, "start");
            Vector3 end = Locate(body, "end");
            if (float.IsNaN(start.y) || float.IsNaN(end.y)
                || Vector3.Distance(start, end) < 20f || Vector3.Distance(start, end) > 2200f)
                return CommandResult.Fail("Route probe coordinates must be inside the project and 20–2200 game metres apart.");
            Paths[0] = Queue(start, end, false);
            Paths[1] = Queue(end, start, false);
            Paths[2] = Queue(start, end, true);
            Paths[3] = Queue(end, start, true);
            return CommandResult.FromJson("{\"ok\":true,\"queued\":" + Array.FindAll(Paths, value => value != 0).Length + "}");
        }

        internal static CommandResult StartExactRoads(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || Array.Exists(Paths, value => value != 0))
                return CommandResult.Fail("Open the Nagoya map and release the previous route probe.");
            bool walk = JsonUtil.GetBool(body, "pedestrian", false);
            NetInfo.LaneType lane = walk ? NetInfo.LaneType.Pedestrian : NetInfo.LaneType.Vehicle;
            VehicleInfo.VehicleType vehicle = walk ? VehicleInfo.VehicleType.None : VehicleInfo.VehicleType.Car;
            VehicleInfo.VehicleCategory category = walk ? VehicleInfo.VehicleCategory.None : VehicleInfo.VehicleCategory.PassengerCar;
            PathUnit.Position first, firstAlt, last, lastAlt;
            if (!FindRoadLane(body, "start", lane, vehicle, category, out first, out firstAlt)
                || !FindRoadLane(body, "end", lane, vehicle, category, out last, out lastAlt)
                || first.m_segment == last.m_segment)
                return CommandResult.Fail("Supply distinct native road segments and offsets with the requested lane type.");
            int firstSlot = walk ? 2 : 0;
            Paths[firstSlot] = QueueExact(first, firstAlt, last, lastAlt, lane, vehicle, category);
            Paths[firstSlot + 1] = QueueExact(last, lastAlt, first, firstAlt, lane, vehicle, category);
            return CommandResult.FromJson("{\"ok\":true,\"startSegment\":" + first.m_segment
                + ",\"endSegment\":" + last.m_segment + ",\"queued\":" + Array.FindAll(Paths, value => value != 0).Length + "}");
        }

        private static bool FindRoadLane(string body, string key, NetInfo.LaneType lane, VehicleInfo.VehicleType vehicle,
            VehicleInfo.VehicleCategory category, out PathUnit.Position first, out PathUnit.Position second)
        {
            first = default(PathUnit.Position);
            second = default(PathUnit.Position);
            NetManager net = NetManager.instance;
            float raw = JsonUtil.GetPointNumber(body, key, "segment", 0);
            float offset = JsonUtil.GetPointNumber(body, key, "offset", .5f);
            if (!(raw >= 1 && raw < net.m_segments.m_buffer.Length && raw == (ushort)raw && offset >= 0 && offset <= 1))
                return false;
            ushort id = (ushort)raw;
            NetSegment segment = net.m_segments.m_buffer[id];
            NetInfo info = segment.Info;
            if ((segment.m_flags & NetSegment.Flags.Created) == 0 || info == null
                || info.m_class.m_service != ItemClass.Service.Road)
                return false;
            uint laneId = segment.m_lanes;
            for (int i = 0; i < info.m_lanes.Length && laneId != 0 && laneId < net.m_lanes.m_buffer.Length && i <= byte.MaxValue;
                i++, laneId = net.m_lanes.m_buffer[laneId].m_nextLane)
            {
                if (!info.m_lanes[i].CheckType(lane, vehicle, category))
                    continue;
                var point = new PathUnit.Position { m_segment = id, m_lane = (byte)i, m_offset = (byte)Mathf.RoundToInt(255f * offset) };
                if (first.m_segment == 0) first = point;
                else { second = point; break; }
            }
            return first.m_segment != 0;
        }

        private static uint QueueExact(PathUnit.Position first, PathUnit.Position firstAlt, PathUnit.Position last, PathUnit.Position lastAlt,
            NetInfo.LaneType lane, VehicleInfo.VehicleType vehicle, VehicleInfo.VehicleCategory category)
        {
            var random = new Randomizer(3145);
            uint id;
            return PathManager.instance.CreatePath(out id, ref random, SimulationManager.instance.m_currentBuildIndex,
                first, firstAlt, last, lastAlt, lane, vehicle, category, 25000f, false, false, false, false) ? id : 0;
        }

        internal static CommandResult ReadAndRelease()
        {
            PathUnit[] units = PathManager.instance.m_pathUnits.m_buffer;
            foreach (uint id in Paths)
                if (id != 0 && (units[id].m_pathFindFlags & (PathUnit.FLAG_READY | PathUnit.FLAG_FAILED)) == 0)
                    return CommandResult.FromJson("{\"ok\":true,\"pending\":true}");
            var result = new StringBuilder("{\"ok\":true,\"pending\":false,\"routes\":[");
            for (int i = 0; i < Paths.Length; i++)
            {
                uint id = Paths[i];
                bool ready = id != 0 && (units[id].m_pathFindFlags & PathUnit.FLAG_READY) != 0;
                var segments = new List<ushort>();
                float length = ready ? units[id].m_length : 0;
                for (int step = 0; ready && step < 128 && id != 0 && id < units.Length; step++)
                {
                    PathUnit unit = units[id];
                    for (int pos = 0; pos < unit.m_positionCount && pos < PathUnit.MAX_POSITIONS; pos++)
                    {
                        ushort segment = unit.GetPosition(pos).m_segment;
                        if (segment != 0 && (segments.Count == 0 || segments[segments.Count-1] != segment))
                            segments.Add(segment);
                    }
                    id = unit.m_nextPathUnit;
                }
                if (i != 0) result.Append(',');
                result.Append('{').Append(JsonUtil.StringField("mode", Labels[i])).Append(",\"ready\":")
                    .Append(JsonUtil.Bool(ready)).Append(",\"complete\":").Append(JsonUtil.Bool(ready && id == 0))
                    .Append(",\"length\":").Append(JsonUtil.Number(length)).Append(",\"segments\":[");
                for (int j = 0; j < segments.Count; j++)
                {
                    if (j != 0) result.Append(',');
                    result.Append(segments[j]);
                }
                result.Append("]}");
            }
            Release();
            return CommandResult.FromJson(result.Append("]}").ToString());
        }

        internal static void Release()
        {
            for (int i = 0; i < Paths.Length; i++)
            {
                uint id = Paths[i];
                Paths[i] = 0;
                if (id != 0 && PathManager.instance != null) PathManager.instance.ReleasePath(id);
            }
        }

        private static Vector3 Locate(string body, string key)
        {
            var point = new Vector3(JsonUtil.GetPointNumber(body, key, "x", float.NaN), 0,
                JsonUtil.GetPointNumber(body, key, "z", float.NaN));
            point.y = !float.IsNaN(point.x) && !float.IsNaN(point.z) && Mathf.Abs(point.x) < 4500
                && Mathf.Abs(point.z) < 4500 ? TerrainManager.instance.SampleRawHeightSmoothWithWater(point, false, 0) : float.NaN;
            return point;
        }

        private static uint Queue(Vector3 start, Vector3 end, bool walk)
        {
            NetInfo.LaneType lane = walk ? NetInfo.LaneType.Pedestrian : NetInfo.LaneType.Vehicle;
            VehicleInfo.VehicleType vehicle = walk ? VehicleInfo.VehicleType.None : VehicleInfo.VehicleType.Car;
            VehicleInfo.VehicleCategory category = walk ? VehicleInfo.VehicleCategory.None : VehicleInfo.VehicleCategory.PassengerCar;
            PathUnit.Position first, firstAlt, last, lastAlt;
            if (!Find(start, lane, vehicle, category, out first, out firstAlt)
                || !Find(end, lane, vehicle, category, out last, out lastAlt))
                return 0;
            var random = new Randomizer(3145);
            uint id;
            return PathManager.instance.CreatePath(out id, ref random, SimulationManager.instance.m_currentBuildIndex,
                first, firstAlt, last, lastAlt, lane, vehicle, category, 12000f, false, false, false, false) ? id : 0;
        }

        private static bool Find(Vector3 pos, NetInfo.LaneType lane, VehicleInfo.VehicleType vehicle,
            VehicleInfo.VehicleCategory category, out PathUnit.Position first, out PathUnit.Position second)
        {
            float a, b;
            return PathManager.FindPathPosition(pos, ItemClass.Service.Road, ItemClass.Service.Road,
                lane, vehicle, category, VehicleInfo.VehicleType.None, false, false, 24f, false, true,
                out first, out second, out a, out b);
        }
    }
}
