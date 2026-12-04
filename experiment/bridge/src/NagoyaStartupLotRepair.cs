using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaStartupLotRepair
    {
        private const string SourceMap = "Nagoya-Real-Citywide-CityBatch-20261121-16";
        private const Building.Flags ToRestore = Building.Flags.Abandoned | Building.Flags.Demolishing;

        internal static CommandResult ReviewOrRestore(string body)
        {
            var simulation = SimulationManager.instance;
            if (!NagoyaMapJob.CanEditNativeMap || NagoyaMapJob.RequestedMap != SourceMap
                || simulation.m_metaData.m_updateMode != SimulationManager.UpdateMode.LoadMap)
                return CommandResult.Fail("Open the surveyed -16 map in the editor.");
            bool dryRun = JsonUtil.GetBool(body, "dryRun", true);
            if (!dryRun && !simulation.SimulationPaused)
                return CommandResult.Fail("Pause the original map editor before repairing its saved buildings.");

            List<string> rows = JsonUtil.GetObjectArray(body, "lots");
            if (rows.Count == 0 || rows.Count > 64)
                return CommandResult.Fail("Supply between one and 64 traced lots.");
            BuildingManager manager = BuildingManager.instance;
            Building[] buildings = manager.m_buildings.m_buffer;
            NetSegment[] roads = NetManager.instance.m_segments.m_buffer;
            var seen = new HashSet<ushort>();
            var valid = new List<ushort>();
            var details = new List<string>();
            foreach (string row in rows)
            {
                float raw = JsonUtil.GetNumber(row, "id", 0f);
                if (!(raw >= 1 && raw < buildings.Length) || raw != (ushort)raw || !seen.Add((ushort)raw))
                    return CommandResult.Fail("The audit contains an invalid or duplicate building ID.");
                ushort id = (ushort)raw;
                Building lot = buildings[id];
                BuildingInfo info = lot.Info;
                if ((lot.m_flags & (Building.Flags.Created | Building.Flags.Deleted)) != Building.Flags.Created
                    || info == null || !(info.m_buildingAI is PrivateBuildingAI)
                    || info.name != JsonUtil.GetString(row, "prefab", "")
                    || lot.m_buildIndex != JsonUtil.GetNumber(row, "buildIndex", 0f))
                    return CommandResult.Fail("The saved lot ID, prefab or generation differs: " + id);
                if (!(Math.Abs(lot.m_position.x - JsonUtil.GetNumber(row, "x", float.NaN)) <= .031f
                    && Math.Abs(lot.m_position.z - JsonUtil.GetNumber(row, "z", float.NaN)) <= .031f))
                    return CommandResult.Fail("The saved lot moved: " + id);

                var zone = info.m_class.GetZone();
                var secondary = info.m_class.GetSecondaryZone();
                bool zoning = lot.CheckZoning(zone, secondary, true);
                ushort road = NagoyaBuildingFrontage.Probe(lot, roads);
                bool correctRoad = road != 0 && road == lot.m_accessSegment && road == JsonUtil.GetNumber(row, "road", 0f);
                bool repairable = zoning && correctRoad && lot.m_parentBuilding == 0 && lot.m_subBuilding == 0
                    && (lot.m_flags & Building.Flags.Abandoned) != 0
                    && (lot.m_flags & (Building.Flags.Completed | Building.Flags.Collapsed)) == Building.Flags.Completed
                    && lot.m_citizenUnits == 0;
                if (repairable) valid.Add(id);
                details.Add("{\"id\":" + id + "," + JsonUtil.StringField("zone", zone.ToString()) + ","
                    + JsonUtil.StringField("flags", lot.m_flags.ToString()) + ","
                    + JsonUtil.StringField("problems", lot.m_problems.ToString())
                    + ",\"width\":" + lot.Width + ",\"depth\":" + lot.Length
                    + ",\"savedRoad\":" + lot.m_accessSegment + ",\"measuredRoad\":" + road
                    + ",\"citizenUnits\":" + lot.m_citizenUnits
                    + ",\"zoningMatches\":" + JsonUtil.Bool(zoning) + ",\"canRestore\":" + JsonUtil.Bool(repairable) + "}");
            }
            if (!dryRun && valid.Count != rows.Count)
                return CommandResult.Fail("Apply only the lots that passed the native zone and frontage checks.");

            var restored = new List<string>();
            if (!dryRun)
            {
                foreach (ushort id in valid)
                {
                    Restore(manager, id);
                    Building lot = buildings[id];
                    restored.Add("{\"id\":" + id + ",\"road\":" + lot.m_accessSegment + ",\"citizenUnits\":"
                        + lot.m_citizenUnits + "," + JsonUtil.StringField("flags", lot.m_flags.ToString()) + "}");
                }
            }
            return CommandResult.FromJson("{\"ok\":true,\"dryRun\":" + JsonUtil.Bool(dryRun)
                + ",\"eligible\":" + valid.Count + ",\"reviewed\":[" + string.Join(",", details.ToArray())
                + "],\"restored\":[" + string.Join(",", restored.ToArray()) + "]}");
        }

        private static void Restore(BuildingManager manager, ushort id)
        {
            Building[] buildings = manager.m_buildings.m_buffer;
            BuildingInfo info = buildings[id].Info;
            buildings[id].m_flags &= ~ToRestore;
            buildings[id].m_flags |= Building.Flags.Active;
            buildings[id].m_frame0.m_constructState = byte.MaxValue;
            buildings[id].m_frame1.m_constructState = byte.MaxValue;
            buildings[id].m_frame2.m_constructState = byte.MaxValue;
            buildings[id].m_frame3.m_constructState = byte.MaxValue;
            buildings[id].m_workerProblemTimer = 0;
            buildings[id].m_majorProblemTimer = 0;
            // Recreate native household and work units without applying legacy save migrations.
            info.m_buildingAI.BuildingLoaded(id, ref buildings[id], uint.MaxValue);
            manager.UpdateBuilding(id);
        }
    }
}
