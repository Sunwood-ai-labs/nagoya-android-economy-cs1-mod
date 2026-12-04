using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using ColossalFramework.Math;
using HarmonyLib;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaZoneDepth
    {
        private const string Owner = "sunwood.nagoya.zone-depth";
        private const int ExtraDepth = 32;
        private const int NativeDistanceMaximum = 16;
        private static Harmony patch;
        private static readonly Dictionary<ushort, Extension> deep = new Dictionary<ushort, Extension>();

        private sealed class Extension
        {
            internal ushort Street;
            internal ushort Front;
            internal ushort Rear;
            internal Vector3 Across;
            internal Vector3 Along;
        }

        internal static int MergeTrialFrontages(Action<ushort,ZoneBlock> transfer)
        {
            if (deep.Count == 0) return 0;
            var trial = new List<Extension>(deep.Values);
            var manager = ZoneManager.instance;
            foreach (Extension item in trial) transfer(item.Front, manager.m_blocks.m_buffer[item.Rear]);
            deep.Clear();
            foreach (Extension item in trial) manager.ReleaseBlock(item.Rear);
            return trial.Count;
        }

        internal static void Restore()
        {
            deep.Clear();
            var pool = ZoneManager.instance.m_blocks.m_buffer;
            var roads = NetManager.instance.m_segments.m_buffer;
            for (int i = 1; i < pool.Length; i++)
            {
                ZoneBlock b = pool[i];
                if (!Created(b) || b.Distance != NativeDistanceMaximum || b.m_segment == 0 || !LiveRoad(roads[b.m_segment])) continue;
                foreach (ushort source in Fronts(roads[b.m_segment]))
                {
                    if (source == 0 || source == i || !Created(pool[source])) continue;
                    ZoneBlock front = pool[source];
                    Vector3 n = Across(front);
                    Vector3 expected = front.m_position + n * ExtraDepth;
                    if (front.RowCount != b.RowCount ||
                        (expected - b.m_position).sqrMagnitude > .04f || Mathf.Abs(front.m_angle - b.m_angle) > .001f) continue;
                    deep.Add((ushort)i, Make(b.m_segment, source, (ushort)i, n));
                    break;
                }
            }
            if (deep.Count > 0) Install();
        }

        private static void Install()
        {
            if (patch != null) return;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            MethodInfo line = typeof(CommonBuildingAI).GetMethod("FindRoadAccess", flags, null,
                new[] { typeof(Vector3), typeof(ushort).MakeByRefType() }, null);
            MethodInfo release = typeof(ZoneManager).GetMethod("ReleaseBlock", flags, null, new[] { typeof(ushort) }, null);
            if (line == null || release == null) throw new InvalidOperationException("The zoning or road-access API is unavailable.");
            var h = new Harmony(Owner);
            try
            {
                h.Patch(line, null, Hook("RoadAccess"), null, null);
                h.Patch(release, Hook("ReleaseExtension"), null, null, null);
                patch = h;
            }
            catch (Exception)
            {
                h.UnpatchAll(Owner);
                throw;
            }
        }

        internal static CommandResult Extend(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the verified Nagoya game.");
            int road = (int)JsonUtil.GetNumber(body, "road", 0);
            int front = (int)JsonUtil.GetNumber(body, "block", 0);
            var network = NetManager.instance.m_segments.m_buffer;
            var zm = ZoneManager.instance;
            var pool = zm.m_blocks.m_buffer;
            if (road <= 0 || road >= network.Length || !LiveRoad(network[road]) ||
                front <= 0 || front >= pool.Length || !Created(pool[front]) ||
                Array.IndexOf(Fronts(network[road]), (ushort)front) < 0)
                return CommandResult.Fail("Choose a valid ground-road block already attached to the street.");
            foreach (Extension entry in deep.Values)
                if (entry.Front == front) return Report(entry);
            if (zm.m_blockCount >= pool.Length - 1) return CommandResult.Fail("The zoning block buffer is full.");
            ZoneBlock source = pool[front];
            if (source.RowCount < 2 || !HasFullRows(source, false))
                return CommandResult.Fail("Choose a straight frontage with at least two full rows.");
            Vector3 across = Across(source);
            Vector3 position = source.m_position + across * ExtraDepth;
            if (JsonUtil.GetBool(body, "dryRun", true))
                return CommandResult.FromJson("{\"ok\":true,\"baseBlock\":" + front + ",\"road\":" + road +
                    ",\"columns\":8,\"depthM\":64,\"x\":" + JsonUtil.Number(position.x) + ",\"z\":" + JsonUtil.Number(position.z) +
                    ",\"blockCount\":" + zm.m_blockCount + ",\"blockCapacity\":" + (pool.Length - 1) + "}");
            Install();
            var sim = SimulationManager.instance;
            ushort id;
            if (!zm.CreateBlock(out id, ref sim.m_randomizer, (ushort)road, position, source.m_angle,
                source.RowCount, NativeDistanceMaximum, sim.m_currentBuildIndex++))
                return CommandResult.Fail("Could not allocate a native rear zoning block.");
            var e = Make((ushort)road, (ushort)front, id, across);
            deep.Add(id, e);
            pool[id].CalculateBlock1(id);
            pool[id].CalculateBlock2(id);
            pool[id].CalculateBlock3(id);
            if (!HasFullRows(pool[id], true))
            {
                zm.ReleaseBlock(id);
                return CommandResult.Fail("Road, terrain or existing lots block the additional depth here.");
            }
            pool[id].RefreshZoning(id);
            return Report(e);
        }

        internal static CommandResult Read()
        {
            var output = new StringBuilder("{\"ok\":true,\"extensions\":[");
            foreach (Extension e in deep.Values)
            {
                if (output[output.Length - 1] != '[') output.Append(',');
                AppendExtension(output, e);
            }
            ZoneManager world = ZoneManager.instance;
            return CommandResult.FromJson(output.Append("],\"blockCount\":").Append(world.m_blockCount)
                .Append(",\"blockCapacity\":").Append(world.m_blocks.m_buffer.Length - 1).Append('}').ToString());
        }

        internal static CommandResult Paint(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the verified Nagoya game.");
            var id = (int)JsonUtil.GetNumber(body, "block", 0);
            Extension owned;
            if (id < 1 || id > ushort.MaxValue || !deep.TryGetValue((ushort)id, out owned))
                return CommandResult.Fail("Choose an already extended rear zoning block.");
            ItemClass.Zone zone;
            try { zone = (ItemClass.Zone)Enum.Parse(typeof(ItemClass.Zone), JsonUtil.GetString(body, "zone", "")); }
            catch (ArgumentException) { return CommandResult.Fail("Invalid zoning type."); }
            if (zone != ItemClass.Zone.ResidentialLow && zone != ItemClass.Zone.ResidentialHigh && zone != ItemClass.Zone.CommercialLow &&
                zone != ItemClass.Zone.CommercialHigh && zone != ItemClass.Zone.Industrial && zone != ItemClass.Zone.Office)
                return CommandResult.Fail("A usable zoning type is required.");
            var pool = ZoneManager.instance.m_blocks.m_buffer;
            int rowFrom = (int)JsonUtil.GetNumber(body, "rowFrom", 0);
            int rowTo = (int)JsonUtil.GetNumber(body, "rowTo", pool[id].RowCount);
            if (rowFrom < 0 || rowTo <= rowFrom || rowTo > pool[id].RowCount) return CommandResult.Fail("Invalid row range.");
            ZoneBlock b = pool[id];
            ulong empty = b.m_valid & ~(b.m_shared | b.m_occupied1 | b.m_occupied2);
            for (int row = rowFrom; row < rowTo; row++)
                for (int col = 0; col < 4; col++)
                    if ((empty & (1UL << (row * 8 + col))) != 0 && b.GetZone(col, row) == ItemClass.Zone.Unzoned)
                        pool[id].SetZone(col, row, zone);
            pool[id].RefreshZoning((ushort)id);
            return Report(owned);
        }

        private static CommandResult Report(Extension e)
        {
            var output = new StringBuilder("{\"ok\":true,\"extension\":");
            AppendExtension(output, e);
            return CommandResult.FromJson(output.Append('}').ToString());
        }

        private static void AppendExtension(StringBuilder s, Extension e)
        {
            ZoneBlock b = ZoneManager.instance.m_blocks.m_buffer[e.Rear];
            s.Append("{\"road\":").Append(e.Street).Append(",\"baseBlock\":").Append(e.Front)
                .Append(",\"rearBlock\":").Append(e.Rear).Append(",\"depthM\":64,\"cells\":[");
            ulong usable = b.m_valid & ~b.m_shared;
            for (int row = 0; row < b.RowCount; row++)
                for (int col = 0; col < 4; col++)
                {
                    ulong bit = 1UL << (row * 8 + col);
                    if ((usable & bit) == 0) continue;
                    Vector3 p = b.m_position + e.Across * (8f * (col - 3.5f)) + e.Along * (8f * (row - 3.5f));
                    if (s[s.Length - 1] != '[') s.Append(',');
                    s.Append("{\"row\":").Append(row).Append(",\"column\":").Append(col + 5)
                        .Append(",\"fromBaseFrontM\":").Append(36 + col * 8)
                        .Append(",\"x\":").Append(JsonUtil.Number(p.x)).Append(",\"z\":").Append(JsonUtil.Number(p.z))
                        .Append(",\"zone\":\"").Append(b.GetZone(col, row)).Append("\",\"occupied\":")
                        .Append(JsonUtil.Bool(((b.m_occupied1 | b.m_occupied2) & bit) != 0)).Append('}');
                }
            s.Append("]}");
        }

        private static void RoadAccess(Vector3 __0, ref ushort __1, ref bool __result)
        {
            if (__result || deep.Count == 0 || !NagoyaMapJob.CanEditNativeMap) return;
            var blocks = ZoneManager.instance.m_blocks.m_buffer;
            var roads = NetManager.instance.m_segments.m_buffer;
            foreach (Extension e in deep.Values)
            {
                ZoneBlock b = blocks[e.Rear];
                if (!Created(b) || !LiveRoad(roads[e.Street])) continue;
                Vector3 delta = __0 - b.m_position;
                float across = Vector3.Dot(delta, e.Across);
                float along = Vector3.Dot(delta, e.Along);
                if (Mathf.Abs(delta.y) > 12f || across < -41f || across > -24f || along < -32f || along > -32f + 8f * b.RowCount) continue;
                __1 = e.Street;
                __result = true;
                return;
            }
        }

        private static void ReleaseExtension(ushort __0)
        {
            if (deep.Remove(__0)) return;
            ushort rear = 0;
            foreach (Extension e in deep.Values)
                if (e.Front == __0) { rear = e.Rear; break; }
            if (rear != 0)
            {
                deep.Remove(rear);
                ZoneManager.instance.ReleaseBlock(rear);
            }
        }

        private static bool HasFullRows(ZoneBlock b, bool requireVacancy)
        {
            ulong valid = b.m_valid & ~b.m_shared;
            if (requireVacancy) valid &= ~(b.m_occupied1 | b.m_occupied2);
            for (int row = 0; row < b.RowCount - 1; row++)
                if (((valid >> (row * 8)) & 0xF0FUL) == 0xF0FUL) return true;
            return false;
        }

        private static Extension Make(ushort road, ushort front, ushort rear, Vector3 across)
        {
            return new Extension { Street = road, Front = front, Rear = rear, Across = across,
                Along = new Vector3(across.z, 0, -across.x) };
        }

        private static bool Created(ZoneBlock b)
        {
            return (b.m_flags & (ZoneBlock.FLAG_CREATED | 2u)) == ZoneBlock.FLAG_CREATED;
        }

        private static bool LiveRoad(NetSegment s)
        {
            return (s.m_flags & (NetSegment.Flags.Created | NetSegment.Flags.Deleted)) == NetSegment.Flags.Created &&
                s.Info != null && s.Info.m_netAI is RoadAI && s.Info.m_class.m_layer == ItemClass.Layer.Default &&
                !s.Info.name.Contains("Elevated") && !s.Info.name.Contains("Bridge") && !s.Info.name.Contains("Tunnel");
        }

        private static ushort[] Fronts(NetSegment s)
        {
            return new[] { s.m_blockStartLeft, s.m_blockStartRight, s.m_blockEndLeft, s.m_blockEndRight };
        }

        private static Vector3 Across(ZoneBlock b)
        {
            return new Vector3(Mathf.Cos(b.m_angle), 0, Mathf.Sin(b.m_angle));
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(NagoyaZoneDepth).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));
        }
    }
}
