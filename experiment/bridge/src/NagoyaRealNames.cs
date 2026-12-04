using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaRealNames
    {
        private const string Blank = "\u200b";
        private sealed class Entry
        {
            internal ushort Id;
            internal bool Road;
            internal bool Preserve;
            internal string Name;
        }
        private static CommandResult Guard()
        {
            if (!NagoyaMapJob.CanEditNativeMap || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Open the paused, verified Nagoya city first.");
            return null;
        }
        internal static CommandResult Apply(string body)
        {
            var gate = Guard();
            if (gate != null) return gate;
            bool write = JsonUtil.GetBool(body, "apply", false);
            List<string> input = JsonUtil.GetObjectArray(body, "entries");
            if (input.Count < 1 || input.Count > 350)
                return CommandResult.Fail("Supply 1 to 350 surveyed names per batch.");
            var entries = new List<Entry>();
            var ids = new HashSet<int>();
            var road = NetManager.instance;
            var buildings = BuildingManager.instance;
            foreach (string item in input)
            {
                int id = (int)JsonUtil.GetNumber(item, "id", 0);
                bool segment = JsonUtil.GetBool(item, "road", true);
                string title = JsonUtil.GetString(item, "name", "").Trim();
                string prefab = JsonUtil.GetString(item, "prefab", "");
                if (id <= 0 || title.Length > 80 || !ids.Add(segment ? id : -id))
                    return CommandResult.Fail("Invalid identity, duplicate entry, or name.");
                bool preserve = false;
                if (segment)
                {
                    if (id >= road.m_segments.m_buffer.Length) return CommandResult.Fail("Road ID outside the game buffer.");
                    NetSegment s = road.m_segments.m_buffer[id];
                    if (s.Info == null || s.Info.name != prefab || s.Info.m_class.m_service != ItemClass.Service.Road ||
                        (s.m_flags & NetSegment.Flags.Created) == 0 ||
                        s.m_startNode != (int)JsonUtil.GetNumber(item, "from", -1) ||
                        s.m_endNode != (int)JsonUtil.GetNumber(item, "to", -1))
                        return CommandResult.Fail("Road source identity differs: " + id);
                    preserve = title.Length == 0 && (s.m_flags & NetSegment.Flags.CustomName) != 0
                        && road.GetSegmentName((ushort)id) != Blank;
                }
                else
                {
                    if (id >= buildings.m_buildings.m_buffer.Length) return CommandResult.Fail("Building ID outside the game buffer.");
                    Building b = buildings.m_buildings.m_buffer[id];
                    float x = JsonUtil.GetNumber(item, "x", float.NaN), z = JsonUtil.GetNumber(item, "z", float.NaN);
                    if (!(Mathf.Abs(b.m_position.x-x) < .035f && Mathf.Abs(b.m_position.z-z) < .035f)
                        || b.Info == null || b.Info.name != prefab || (b.m_flags & Building.Flags.Created) == 0 || title.Length == 0)
                        return CommandResult.Fail("Building source identity differs: " + id);
                }
                entries.Add(new Entry{Id=(ushort)id, Road=segment, Preserve=preserve, Name=title.Length==0 ? Blank : title});
            }
            var output = new StringBuilder("{\"ok\":true,\"entries\":[");
            bool first = true;
            foreach (Entry e in entries)
            {
                InstanceID target = default(InstanceID);
                if (e.Road) target.NetSegment=e.Id; else target.Building=e.Id;
                string before=e.Road ? road.GetSegmentName(e.Id) : buildings.GetBuildingName(e.Id, target);
                if (write && !e.Preserve && before != e.Name)
                {
                    if (e.Road) road.SetSegmentNameImpl(e.Id,e.Name);
                    else
                    {
                        var task = buildings.SetBuildingName(e.Id,e.Name);
                        for (int step=0; step<8 && task.MoveNext(); step++) { }
                    }
                }
                string after=e.Road ? road.GetSegmentName(e.Id) : buildings.GetBuildingName(e.Id, target);
                if (write && !e.Preserve && after != e.Name)
                    return CommandResult.Fail("Native game did not retain the exact name: "+e.Id);
                if (!first) output.Append(',');
                first=false;
                output.Append("{\"id\":").Append(e.Id).Append(",\"road\":").Append(JsonUtil.Bool(e.Road))
                    .Append(",\"before\":\"").Append(JsonUtil.Escape(before))
                    .Append("\",\"name\":\"").Append(JsonUtil.Escape(after))
                    .Append("\",\"preserved\":").Append(JsonUtil.Bool(e.Preserve)).Append('}');
            }
            return CommandResult.FromJson(output.Append("]}").ToString());
        }
        internal static CommandResult Show(string body)
        {
            int id = (int)JsonUtil.GetNumber(body, "id", 0);
            bool road = JsonUtil.GetBool(body, "road", false);
            if (!NagoyaMapJob.CanEditNativeMap) return CommandResult.Fail("Open the verified Nagoya map.");
            WorldInfoPanel.HideAllWorldInfoPanels();
            if (id == 0) return CommandResult.FromJson("{\"ok\":true}");
            InstanceID instance=default(InstanceID);
            if (road)
            {
                var segments=NetManager.instance.m_segments.m_buffer;
                if (id < 1 || id >= segments.Length || (segments[id].m_flags & NetSegment.Flags.Created)==0)
                    return CommandResult.Fail("Road segment not found.");
                instance.NetSegment=(ushort)id;
                WorldInfoPanel.Show<RoadWorldInfoPanel>(segments[id].m_middlePosition,instance);
            }
            else
            {
                var buildings=BuildingManager.instance.m_buildings.m_buffer;
                if (id < 1 || id >= buildings.Length || (buildings[id].m_flags & Building.Flags.Created)==0)
                    return CommandResult.Fail("Building not found.");
                instance.Building=(ushort)id;
                WorldInfoPanel.Show<ZonedBuildingWorldInfoPanel>(buildings[id].m_position,instance);
            }
            return CommandResult.FromJson("{\"ok\":true}");
        }
    }
}

