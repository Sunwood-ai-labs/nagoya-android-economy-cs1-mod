using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaHattaShops
    {
        private static readonly string CivicCatalog = DataPath.At(@"road-plan-width9m-v1\full-map-real-scale-20261126\2026-11-27-civic-warning-clearance\catalog");
        private static Shop[] civic = new Shop[0];

        private static void RegisterCivicCatalog(bool landmarkMap)
        {
            string path = Path.Combine(CivicCatalog, "services.tsv");
            if (!landmarkMap || !File.Exists(path)) return;
            var lots = new List<Shop>();
            string[] lines = File.ReadAllLines(path);
            if (lines.Length < 2 || lines.Length > 11) throw new InvalidDataException("Unexpected civic catalog count.");
            for (int row = 1; row < lines.Length; row++)
            {
                string[] c = lines[row].Split('\t');
                if (c.Length != 13 || !c[0].StartsWith("bldg_", StringComparison.Ordinal) || !System.Text.RegularExpressions.Regex.IsMatch(c[0], "^bldg_[0-9a-fA-F-]{36}$"))
                    throw new InvalidDataException("Unrecognized civic source building.");
                var info = new Shop {
                    Id = c[0], LandmarkLabel = c[1], CivicKind = c[2], District = true,
                    Name = "Nagoya PLATEAU civic " + c[0].Substring(5), Zone = ItemClass.Zone.Unzoned,
                    SubService = ItemClass.SubService.None, TemplateName = c[3],
                    X = CivicFloat(c[4]), Z = CivicFloat(c[5]), Angle = CivicFloat(c[6]), FrontageDistance = CivicFloat(c[7]),
                    Road = ushort.Parse(c[8], CultureInfo.InvariantCulture), Count = int.Parse(c[9], CultureInfo.InvariantCulture),
                    CivicWidth = int.Parse(c[10], CultureInfo.InvariantCulture), CivicLength = int.Parse(c[11], CultureInfo.InvariantCulture),
                    Geometry = Path.Combine(CivicCatalog, c[0] + ".meshbin"), Texture = Path.Combine(CivicCatalog, c[0] + ".png"),
                    AllowedRoads = new HashSet<ushort>()
                };
                foreach (var road in c[12].Split(',')) info.AllowedRoads.Add(ushort.Parse(road, CultureInfo.InvariantCulture));
                if (!info.AllowedRoads.Contains(info.Road) || info.Count < 8 || info.Count > 7500 ||
                    info.CivicWidth < 1 || info.CivicWidth > 24 || info.CivicLength < 1 || info.CivicLength > 24 ||
                    !File.Exists(info.Geometry) || !File.Exists(info.Texture) ||
                    (info.CivicKind != "police" && info.CivicKind != "death" && info.CivicKind != "fire"))
                    throw new InvalidDataException("Civic geometry or native service differs from catalog.");
                AddTemplateEntry(info);
                lots.Add(info);
            }
            civic = lots.ToArray();
        }

        private static float CivicFloat(string value)
        {
            return float.Parse(value, CultureInfo.InvariantCulture);
        }

        private static bool CorrectBuildingAI(Shop shop, BuildingInfo info)
        {
            if (shop.CivicKind == "police") return info.m_buildingAI is PoliceStationAI;
            if (shop.CivicKind == "death") return info.m_buildingAI is CemeteryAI;
            if (shop.CivicKind == "fire") return info.m_buildingAI is FireStationAI;
            return shop.Station ? info.m_buildingAI is TransportStationAI : info.m_buildingAI is PrivateBuildingAI;
        }

        internal static CommandResult RelocateCivicTurbine(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Open the verified paused Nagoya map.");
            const ushort id = 37614;
            var manager = BuildingManager.instance;
            var pool = manager.m_buildings.m_buffer;
            Building before = pool[id];
            var expected = new Vector3(-773.786f, before.m_position.y, -314.987f);
            var target = new Vector3(-708.786f, 0f, -249.987f);
            if (before.Info == null || before.Info.name != "Wind Turbine" ||
                (before.m_flags & (Building.Flags.Created | Building.Flags.Completed | Building.Flags.Deleted)) !=
                (Building.Flags.Created | Building.Flags.Completed) || before.m_netNode != 0 ||
                (before.m_position - expected).sqrMagnitude > .02f)
                return CommandResult.Fail("The surveyed turbine has changed or is attached to a network node.");
            target.y = TerrainManager.instance.SampleRawHeightSmoothWithWater(target, false, 0);
            bool dryRun = JsonUtil.GetBool(body, "dryRun", true);
            if (!dryRun)
            {
                manager.RelocateBuilding(id, target, before.m_angle);
                if (pool[id].Info != before.Info || (pool[id].m_position - target).sqrMagnitude > .06f)
                    return CommandResult.Fail("The wind turbine did not relocate to the surveyed vacancy.");
            }
            return CommandResult.FromJson("{\"ok\":true,\"dryRun\":" + JsonUtil.Bool(dryRun) +
                ",\"id\":" + id + ",\"x\":" + JsonUtil.Number(target.x) + ",\"z\":" + JsonUtil.Number(target.z) + "}");
        }

        internal static CommandResult PlaceCivic(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || !SimulationManager.instance.SimulationPaused || civic.Length == 0)
                return CommandResult.Fail("Open the verified paused Nagoya save with the civic catalog.");
            bool dry = JsonUtil.GetBool(body, "dryRun", true);
            var selected = new List<Shop>();
            foreach (string raw in JsonUtil.GetObjectArray(body, "lots"))
            {
                string source = JsonUtil.GetString(raw, "sourceId", "");
                Shop lot = Array.Find(civic, s => s.Id == source);
                if (lot == null || selected.Contains(lot)) return CommandResult.Fail("Civic source ID is unknown or repeated.");
                selected.Add(lot);
            }
            if (selected.Count == 0 && dry) selected.AddRange(civic);
            if (selected.Count == 0) return CommandResult.Fail("Select the surveyed civic lots.");
            CommandResult changed = PlaceLots(selected, Scan(civic), dry, true);
            return dry || !changed.Ok ? changed : CivicStatus();
        }

        internal static CommandResult CivicStatus()
        {
            if (civic.Length == 0) return CommandResult.Fail("No surveyed civic catalog is loaded.");
            var result = new StringBuilder("{\"ok\":true,\"facilities\":[");
            var buildings = BuildingManager.instance.m_buildings.m_buffer;
            var placed = Scan(civic);
            var ids = new HashSet<ushort>(placed.Values);
            foreach (Shop s in civic)
            {
                if (result[result.Length - 1] != '[') result.Append(',');
                BuildingInfo prefab = PrefabCollection<BuildingInfo>.FindLoaded(s.Name);
                ushort id;
                placed.TryGetValue(s, out id);
                Building b = buildings[id];
                int capacity = 0, vehicles = 0;
                if (prefab != null)
                {
                    var p = prefab.m_buildingAI as PoliceStationAI;
                    var c = prefab.m_buildingAI as CemeteryAI;
                    var f = prefab.m_buildingAI as FireStationAI;
                    if (p != null) { vehicles = p.m_policeCarCount; capacity = p.m_jailCapacity; }
                    if (c != null) { vehicles = c.m_hearseCount; capacity = c.m_corpseCapacity; }
                    if (f != null) vehicles = f.m_fireTruckCount;
                }
                result.Append("{\"source\":\"").Append(s.Id).Append("\",\"label\":\"").Append(JsonUtil.Escape(s.LandmarkLabel))
                    .Append("\",\"kind\":\"").Append(s.CivicKind).Append("\",\"id\":").Append(id)
                    .Append(",\"prefab\":\"").Append(JsonUtil.Escape(s.Name)).Append("\",\"active\":")
                    .Append(JsonUtil.Bool(id != 0 && (b.m_flags & Building.Flags.Active) != 0))
                    .Append(",\"completed\":").Append(JsonUtil.Bool(id != 0 && (b.m_flags & Building.Flags.Completed) != 0))
                    .Append(",\"road\":").Append(b.m_accessSegment)
                    .Append(",\"candidateRoad\":").Append(prefab == null ? 0 : ProbeRoad(s, prefab))
                    .Append(",\"triangles\":").Append(prefab == null || prefab.m_mesh == null ? 0 : prefab.m_mesh.triangles.Length / 3)
                    .Append(",\"fleetCapacity\":").Append(vehicles).Append(",\"facilityCapacity\":").Append(capacity)
                    .Append(",\"buffer1\":").Append(b.m_customBuffer1).Append(",\"buffer2\":").Append(b.m_customBuffer2)
                    .Append(",\"problems\":\"").Append(JsonUtil.Escape(b.m_problems.IsNone ? "" : b.m_problems.ToString())).Append("\"}");
            }
            result.Append("],\"vehicles\":[");
            var fleet = VehicleManager.instance.m_vehicles.m_buffer;
            for (int i = 1; i < fleet.Length; i++)
            {
                Vehicle v = fleet[i];
                if ((v.m_flags & Vehicle.Flags.Created) == 0 || v.Info == null || !ids.Contains(v.m_sourceBuilding)) continue;
                if (result[result.Length - 1] != '[') result.Append(',');
                Vector3 position = v.GetLastFramePosition();
                result.Append("{\"id\":").Append(i).Append(",\"source\":").Append(v.m_sourceBuilding)
                    .Append(",\"target\":").Append(v.m_targetBuilding)
                    .Append(",\"path\":").Append(v.m_path).Append(",\"load\":").Append(v.m_transferSize)
                    .Append(",\"ai\":\"").Append(v.Info.m_vehicleAI.GetType().Name)
                    .Append("\",\"purpose\":\"").Append(((TransferManager.TransferReason)v.m_transferType).ToString())
                    .Append("\",\"flags\":\"").Append(v.m_flags)
                    .Append("\",\"x\":").Append(JsonUtil.Number(position.x)).Append(",\"z\":").Append(JsonUtil.Number(position.z)).Append('}');
            }
            return CommandResult.FromJson(result.Append("]}").ToString());
        }
    }
}
