using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ColossalFramework.Math;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaOfficeRecovery
    {
        private sealed class Applicant
        {
            public uint Person;
            public ushort Home;
            public int Level;
            public Vector3 Position;
        }

        private sealed class Hire
        {
            public Applicant Person;
            public int Level;
            public float Distance;
        }

        private sealed class Reopening
        {
            public ushort Office;
            public bool Abandoned;
            public List<Hire> Hires = new List<Hire>();
        }

        internal static CommandResult Apply(string body)
        {
            var manager = BuildingManager.instance;
            var citizenManager = CitizenManager.instance;
            var buildings = manager.m_buildings.m_buffer;
            var people = citizenManager.m_citizens.m_buffer;
            var ids = new HashSet<ushort>();
            foreach (string raw in JsonUtil.GetObjectArray(body, "offices"))
            {
                int id = (int)JsonUtil.GetNumber(raw, "id", 0);
                if (id <= 0 || id >= buildings.Length) return CommandResult.Fail("Invalid office id.");
                ids.Add((ushort)id);
            }
            if (ids.Count != 30 || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("A paused city and the 30 original office IDs are required.");
            bool dry = JsonUtil.GetBool(body, "dryRun", true);
            bool expandTraining = JsonUtil.GetBool(body, "allowTraining", false);
            var applicants = new List<Applicant>();
            for (uint id = 1; id < people.Length; id++)
            {
                var p = people[id];
                if ((p.m_flags & (Citizen.Flags.Created | Citizen.Flags.Dead | Citizen.Flags.Student | Citizen.Flags.Tourist)) != Citizen.Flags.Created
                    || p.Age < Citizen.AGE_LIMIT_TEEN || p.Age >= Citizen.AGE_LIMIT_ADULT || p.m_homeBuilding == 0 || p.m_workBuilding != 0
                    || p.CurrentLocation != Citizen.Location.Home || p.m_instance != 0 || p.m_vehicle != 0) continue;
                var home = buildings[p.m_homeBuilding];
                if (home.Info == null || home.m_accessSegment == 0 || (home.m_flags & Building.Flags.Abandoned) != 0) continue;
                applicants.Add(new Applicant { Person = id, Home = p.m_homeBuilding, Level = (int)p.EducationLevel, Position = home.m_position });
            }
            var assignment = new List<Reopening>();
            var reserved = new HashSet<uint>();
            var ordered = new List<ushort>(ids);
            ordered.Sort();
            foreach (ushort id in ordered)
            {
                var b = buildings[id];
                var ai = b.Info == null ? null : b.Info.m_buildingAI as OfficeBuildingAI;
                if (ai == null || (b.m_flags & (Building.Flags.Created | Building.Flags.Completed | Building.Flags.Collapsed |
                    Building.Flags.BurnedDown | Building.Flags.Deleted | Building.Flags.Demolishing)) !=
                    (Building.Flags.Created | Building.Flags.Completed) || b.m_accessSegment == 0)
                    return CommandResult.Fail("Original office is absent, under construction, or inaccessible: " + id);
                var row = new Reopening { Office = id, Abandoned = (b.m_flags & Building.Flags.Abandoned) != 0 };
                assignment.Add(row);
                var slots = new int[4];
                ai.CalculateWorkplaceCount((ItemClass.Level)b.m_level, new Randomizer(id), b.Width, b.Length,
                    out slots[0], out slots[1], out slots[2], out slots[3]);
                int[] existing = CurrentStaff(id, b, citizenManager);
                for (int level = 3; level >= 0; level--)
                {
                    int needed = Math.Max(0, slots[level] - existing[level]);
                    for (int vacancy = 0; vacancy < needed; vacancy++)
                    {
                        Applicant best = null;
                        float bestScore = float.MaxValue;
                        float distance = 0;
                        foreach (Applicant p in applicants)
                        {
                            if (p.Level > level || (!expandTraining && p.Level != level) || reserved.Contains(p.Person)) continue;
                            float actual = Vector3.Distance(p.Position, b.m_position);
                            if (actual > 6500f || actual < 18f) continue;
                            float score = actual + (level - p.Level) * 260f;
                            if (score >= bestScore) continue;
                            best = p;
                            bestScore = score;
                            distance = actual;
                        }
                        if (best == null) return CommandResult.Fail("No eligible adults for every selected vacancy, starting at office " + id);
                        reserved.Add(best.Person);
                        row.Hires.Add(new Hire { Person = best, Level = level, Distance = distance });
                    }
                }
            }

            var response = new StringBuilder("{\"ok\":true,\"dryRun\":").Append(JsonUtil.Bool(dry)).Append(",\"offices\":[");
            foreach (Reopening row in assignment)
            {
                ushort id = row.Office;
                if (!dry && row.Abandoned)
                {
                    buildings[id].m_flags &= ~Building.Flags.Abandoned;
                    buildings[id].m_majorProblemTimer = 0;
                    buildings[id].Info.m_buildingAI.BuildingUpgraded(id, ref buildings[id]);
                    manager.UpdateBuildingRenderer(id, true);
                }
                if (response[response.Length - 1] != '[') response.Append(',');
                response.Append("{\"id\":").Append(id).Append(",\"reopened\":").Append(JsonUtil.Bool(row.Abandoned)).Append(",\"hires\":[");
                foreach (Hire h in row.Hires)
                {
                    uint member = h.Person.Person;
                    bool applied = false;
                    if (!dry)
                    {
                        if (h.Person.Level < h.Level)
                        {
                            people[member].Education1 = h.Level >= 1;
                            people[member].Education2 = h.Level >= 2;
                            people[member].Education3 = h.Level >= 3;
                        }
                        people[member].SetWorkplace(member, id, 0);
                        applied = people[member].m_workBuilding == id;
                        if (!applied)
                        {
                            people[member].Education1 = h.Person.Level >= 1;
                            people[member].Education2 = h.Person.Level >= 2;
                            people[member].Education3 = h.Person.Level >= 3;
                        }
                    }
                    if (response[response.Length - 1] != '[') response.Append(',');
                    response.Append("{\"citizen\":").Append(member).Append(",\"home\":").Append(h.Person.Home)
                        .Append(",\"beforeEducation\":").Append(h.Person.Level).Append(",\"jobEducation\":").Append(h.Level)
                        .Append(",\"distanceM\":").Append(h.Distance.ToString("0.0", CultureInfo.InvariantCulture))
                        .Append(",\"applied\":").Append(JsonUtil.Bool(applied)).Append('}');
                }
                response.Append("]}");
            }
            return CommandResult.FromJson(response.Append("]}").ToString());
        }

        internal static CommandResult RestoreLocalJobs(string body)
        {
            if (!NagoyaCityRecovery.Ready() || !NagoyaCityRecovery.RetailEnabled)
                return CommandResult.Fail("Survey the paused city and enable the retail role balance first.");
            var requests = JsonUtil.GetObjectArray(body, "sites");
            if (requests.Count < 1 || requests.Count > 96)
                return CommandResult.Fail("Supply one to 96 surveyed workplace IDs.");
            bool dry = JsonUtil.GetBool(body, "dryRun", true);
            var manager = BuildingManager.instance;
            var citizenManager = CitizenManager.instance;
            var buildings = manager.m_buildings.m_buffer;
            var people = citizenManager.m_citizens.m_buffer;
            var unemployed = new List<Applicant>();
            for (uint id = 1; id < people.Length; id++)
            {
                Citizen p = people[id];
                if ((p.m_flags & (Citizen.Flags.Created | Citizen.Flags.Dead | Citizen.Flags.Student | Citizen.Flags.Tourist)) != Citizen.Flags.Created ||
                    p.Age < Citizen.AGE_LIMIT_TEEN || p.Age >= Citizen.AGE_LIMIT_ADULT || p.m_homeBuilding == 0 || p.m_workBuilding != 0) continue;
                var home = buildings[p.m_homeBuilding];
                if (home.Info == null || home.m_accessSegment == 0 ||
                    (home.m_flags & (Building.Flags.Created | Building.Flags.Abandoned | Building.Flags.Collapsed | Building.Flags.Deleted)) != Building.Flags.Created)
                    continue;
                unemployed.Add(new Applicant { Person = id, Home = p.m_homeBuilding,
                    Level = (int)p.EducationLevel, Position = home.m_position });
            }

            var ids = new HashSet<ushort>();
            var plan = new List<Reopening>();
            foreach (string raw in requests)
            {
                int rawId = (int)JsonUtil.GetNumber(raw, "id", 0);
                if (rawId < 1 || rawId >= buildings.Length || !ids.Add((ushort)rawId))
                    return CommandResult.Fail("Duplicate or invalid workplace.");
                ushort id = (ushort)rawId;
                Building b = buildings[id];
                var ai = b.Info == null ? null : b.Info.m_buildingAI as PrivateBuildingAI;
                var except = Building.Flags.Collapsed | Building.Flags.BurnedDown | Building.Flags.Deleted | Building.Flags.Demolishing;
                var needed = Building.Flags.Created | Building.Flags.Completed;
                if (ai == null || !(ai is CommercialBuildingAI || ai is OfficeBuildingAI) || (b.m_flags & (except | needed)) != needed ||
                    b.m_accessSegment == 0 || b.Info.name != JsonUtil.GetString(raw, "prefab", "") ||
                    Mathf.Abs(b.m_position.x - JsonUtil.GetNumber(raw, "x", float.NaN)) > .05f ||
                    Mathf.Abs(b.m_position.z - JsonUtil.GetNumber(raw, "z", float.NaN)) > .05f)
                    return CommandResult.Fail("A surveyed workplace differs: " + id);

                plan.Add(new Reopening { Office = id, Abandoned = (b.m_flags & Building.Flags.Abandoned) != 0 });
            }
            var reserved = new HashSet<uint>();
            var result = new StringBuilder("{\"ok\":true,\"dryRun\":").Append(JsonUtil.Bool(dry)).Append(",\"sites\":[");
            foreach (Reopening row in plan)
            {
                ushort id = row.Office;
                Building before = buildings[id];
                var ai = (PrivateBuildingAI)before.Info.m_buildingAI;
                var slots = new int[4];
                ai.CalculateWorkplaceCount((ItemClass.Level)before.m_level, new Randomizer(id), before.Width, before.Length,
                    out slots[0], out slots[1], out slots[2], out slots[3]);
                int[] existing = CurrentStaff(id, before, citizenManager);
                int remaining = Math.Max(1, (slots[0] + slots[1] + slots[2] + slots[3] + 1) / 2) -
                    existing[0] - existing[1] - existing[2] - existing[3];
                for (int level = 3; level >= 0 && remaining > 0; level--)
                {
                    int count = Math.Min(remaining, slots[level] - existing[level]);
                    for (int vacancy = 0; vacancy < count; vacancy++)
                    {
                        Applicant best = null;
                        float distance = 1900f * 1900f;
                        foreach (Applicant p in unemployed)
                        {
                            if (p.Level != level || reserved.Contains(p.Person)) continue;
                            float candidate = (p.Position - before.m_position).sqrMagnitude;
                            if (candidate >= distance) continue;
                            distance = candidate;
                            best = p;
                        }
                        if (best == null) break;
                        row.Hires.Add(new Hire { Person = best, Level = level, Distance = Mathf.Sqrt(distance) });
                        reserved.Add(best.Person);
                        remaining--;
                    }
                }

                bool attempt = row.Hires.Count > 0;
                if (!dry && attempt && row.Abandoned)
                {
                    buildings[id].m_flags &= ~Building.Flags.Abandoned;
                    buildings[id].m_majorProblemTimer = 0;
                    ai.BuildingUpgraded(id, ref buildings[id]);
                    manager.UpdateBuildingRenderer(id, true);
                }
                if (result[result.Length - 1] != '[') result.Append(',');
                result.Append("{\"id\":").Append(id).Append(",\"wasAbandoned\":").Append(JsonUtil.Bool(row.Abandoned))
                    .Append(",\"hires\":[");
                int hired = 0;
                foreach (Hire h in row.Hires)
                {
                    uint member = h.Person.Person;
                    if (!dry)
                    {
                        people[member].SetWorkplace(member, id, 0);
                        if (people[member].m_workBuilding != id) continue;
                    }
                    if (hired++ > 0) result.Append(',');
                    result.Append("{\"citizen\":").Append(member).Append(",\"home\":").Append(h.Person.Home)
                        .Append(",\"education\":").Append(h.Level)
                        .Append(",\"distanceM\":").Append(h.Distance.ToString("0.0", CultureInfo.InvariantCulture)).Append('}');
                }
                if (!dry && attempt && row.Abandoned && hired == 0)
                {
                    buildings[id].m_flags |= Building.Flags.Abandoned;
                    buildings[id].m_majorProblemTimer = before.m_majorProblemTimer;
                    manager.UpdateBuildingRenderer(id, true);
                }
                result.Append("]}");
            }
            return CommandResult.FromJson(result.Append("]}").ToString());
        }


        private static int[] CurrentStaff(ushort id, Building b, CitizenManager manager)
        {
            var slots = new int[4];
            var units = manager.m_units.m_buffer;
            uint unit = b.m_citizenUnits;
            for (int n = 0; unit != 0 && unit < units.Length && n < 2048; n++)
            {
                var group = units[unit];
                if (group.m_building == id && (group.m_flags & CitizenUnit.Flags.Work) != 0)
                {
                    for (int k = 0; k < 5; k++)
                    {
                        uint member = group.GetCitizen(k);
                        if (member == 0) continue;
                        Citizen p = manager.m_citizens.m_buffer[member];
                        if (p.m_workBuilding == id &&
                            (p.m_flags & (Citizen.Flags.Created | Citizen.Flags.Dead | Citizen.Flags.Student)) == Citizen.Flags.Created)
                            slots[(int)p.EducationLevel]++;
                    }
                }
                unit = group.m_nextUnit;
            }
            return slots;
        }
    }
}
