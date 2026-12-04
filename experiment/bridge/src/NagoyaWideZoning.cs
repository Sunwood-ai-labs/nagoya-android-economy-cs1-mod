using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using ColossalFramework.Math;
using HarmonyLib;
using ICities;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaWideZoning
    {
        internal const string Prior = "Nagoya-PLATEAU17280-20261127-CoexistCityRecovery-17";
        internal const string Follow = "Nagoya-PLATEAU17280-20261127-CoexistZoneCitywide64-18";
        private const string PatcherId = "sunwood.nagoya.zone-width-8";
        private const uint WideFlag = 0x20000000u;
        private const ulong RearBits = 0xf0f0f0f0f0f0f0f0UL;
        private static ulong[] fifthSixth;
        private static ulong[] seventhEighth;
        private static Harmony patcher;
        private static ushort[] fronts = new ushort[0];
        private static int completedPass, passCursor;
        internal static byte[] pending;
        private static bool opened;

        internal static bool IsFollow(string save) { return opened || pending != null || IsDeeperSave(save) || save == Follow || save == Follow + "A" || save == Follow + "B"; }

        internal static void Restore()
        {
            if (!IsFollow(NagoyaMapJob.RequestedMap)) return;
            if (pending == null) throw new InvalidDataException("Citywide zoning data was not found in this save.");
            Install();
            var pool = ZoneManager.instance.m_blocks.m_buffer;
            using (var stream = new MemoryStream(pending, false))
            using (var reader = new BinaryReader(stream))
            {
                int format = reader.ReadInt32();
                int count = reader.ReadInt32();
                if (format != 1 || count < 1 || count >= pool.Length) throw new InvalidDataException("Unexpected wide zoning format.");
                fronts = new ushort[count];
                var seen = new HashSet<ushort>();
                for (int i = 0; i < count; i++)
                {
                    ushort id = reader.ReadUInt16();
                    uint build = reader.ReadUInt32();
                    ushort street = reader.ReadUInt16();
                    if (id == 0 || id >= pool.Length || !seen.Add(id) || !Created(pool[id]) ||
                        pool[id].m_buildIndex != build || pool[id].m_segment != street)
                        throw new InvalidDataException("The original zone frontage no longer matches block " + id);
                    fronts[i] = id;
                    pool[id].m_flags |= WideFlag;
                    fifthSixth[id] = reader.ReadUInt64();
                    seventhEighth[id] = reader.ReadUInt64();
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("Extra zoning records after end of list.");
            }
            ResizeSearchGrid();
            pending = null;
            opened = true;
            completedPass = 4;
            passCursor = 0;
            RestoreFar();
            RestoreGapMasks();
            RefreshLoadedZoneRendering();
        }

        private static void RefreshLoadedZoneRendering()
        {
            // Terrain zone textures are generated before the extended save data is restored.
            // The native scratch buffer fits one 120-cell terrain tile with a four-cell border.
            for (int index=0; index<81; index++) RefreshZoneTile(index,false);
        }

        internal static bool RefreshZoneTile(int index,bool surface)
        {
            if (TerrainManager.instance.m_patches[index].m_simDetailIndex==0) return false;
            const int terrainTileSize = 120;
            const int border = 4;
            int minX=index%9*terrainTileSize,minZ=index/9*terrainTileSize;
            TerrainModify.UpdateArea(minX-border,minZ-border,minX+terrainTileSize+border,
                minZ+terrainTileSize+border,false,surface,true);
            return true;
        }

        internal static void EndLevel()
        {
            if (patcher != null) patcher.UnpatchAll(PatcherId);
            patcher = null;
            opened = false;
            fullGrid = false;
            pending = null;
            fronts = new ushort[0];
            fifthSixth = null;
            seventhEighth = null;
            farBands = farOwners = null;
            pendingFar = null;
            plannedBands = null;
            nativeRearGrowth = 0;
            GapMasks.Clear();
            GapStrips.Clear();
            PendingGapMasks = null;
            completedPass = passCursor = 0;
        }

        internal static byte[] Snapshot()
        {
            if (!opened || completedPass != 4) return null;
            var pool = ZoneManager.instance.m_blocks.m_buffer;
            var savedFronts = new List<ushort>();
            for (int i = 1; i < pool.Length; i++)
                if (Created(pool[i]) && (pool[i].m_flags & WideFlag) != 0)
                    savedFronts.Add((ushort)i);
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(1);
                writer.Write(savedFronts.Count);
                foreach (ushort id in savedFronts)
                {
                    ZoneBlock b = pool[id];
                    writer.Write(id);
                    writer.Write(b.m_buildIndex);
                    writer.Write(b.m_segment);
                    writer.Write(fifthSixth[id]);
                    writer.Write(seventhEighth[id]);
                }
                writer.Flush();
                return stream.ToArray();
            }
        }

        private static void Install()
        {
            if (patcher != null) return;
            if (typeof(ZoneBlock).Module.ModuleVersionId != new Guid(NativeAssemblyVersion))
                throw new InvalidOperationException("Citywide zoning has not been checked on the installed game version.");
            var harmony = new Harmony(PatcherId);
            int size = ZoneManager.instance.m_blocks.m_buffer.Length;
            fifthSixth = new ulong[size];
            seventhEighth = new ulong[size];
            try
            {
                foreach (var item in GetPatches()) harmony.Patch(item.Key, null, null, Hook("RewriteDepth"), null);
                harmony.Patch(typeof(ZoneBlock).GetMethod("GetZone"), Hook("GetRearZone"), null, null, null);
                harmony.Patch(typeof(ZoneBlock).GetMethod("SetZone"), Hook("SetRearZone"), null, null, null);
                harmony.Patch(typeof(ZoneBlock).GetMethod("SimulationStep"), null, Hook("ContinueNativeGrowth"), null, null);
                harmony.Patch(typeof(ZoneBlock).GetMethod("CheckBlock",BindingFlags.NonPublic | BindingFlags.Instance), Hook("CollectRearGrowth"), null, null, null);
                harmony.Patch(typeof(ZoneBlock).GetMethod("CalculateBlock3"), null, Hook("EraseUnderPublicBuildings"), null, null);
                harmony.Patch(typeof(ZoneManager).GetMethod("CreateBlock"), null, Hook("NewStreetBlock"), null, null);
                harmony.Patch(typeof(ZoneManager).GetMethod("ReleaseBlock"), Hook("ReleaseRearZone"), null, null, null);
                var access = typeof(CommonBuildingAI).GetMethod("FindRoadAccess", BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new[] { typeof(Vector3), typeof(ushort).MakeByRefType() }, null);
                if (access == null) throw new MissingMethodException("CommonBuildingAI.FindRoadAccess");
                harmony.Patch(access, null, Hook("RearRoadAccess"), null, null);
                var position = typeof(Building).GetMethod("CalculateAccessPosition",new[] {typeof(float),typeof(float)});
                if (position == null) throw new MissingMethodException("Building.CalculateAccessPosition");
                harmony.Patch(position,null,Hook("ProjectRearAccessToStreet"),null,null);
                InstallFarBands(harmony);
                harmony.Patch(typeof(ZoneBlock).GetMethod("CalculateBlock2"), null, Hook("KeepGapCells"), null, null);
                patcher = harmony;
            }
            catch
            {
                harmony.UnpatchAll(PatcherId);
                throw;
            }
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(NagoyaWideZoning).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
        }

        private static int Columns(ref ZoneBlock block) { return (block.m_flags & WideFlag) != 0 ? 8 : 4; }
        private static int Last(ref ZoneBlock block) { return Columns(ref block) - 1; }
        private static float Far(ref ZoneBlock block) { return Columns(ref block) - 4; }
        private static int FarInt(ref ZoneBlock block) { return Columns(ref block) - 4; }

        private static bool Created(ZoneBlock b) { return (b.m_flags & 3u) == 1u; }

        private static bool ZoningStreet(ushort id)
        {
            var roads = NetManager.instance.m_segments.m_buffer;
            if (id == 0 || id >= roads.Length) return false;
            var s = roads[id];
            var info = s.Info;
            return (s.m_flags & (NetSegment.Flags.Created | NetSegment.Flags.Deleted)) == NetSegment.Flags.Created &&
                info != null && info.m_netAI is RoadAI && info.m_class.m_layer == ItemClass.Layer.Default &&
                !info.name.Contains("Elevated") && !info.name.Contains("Bridge") && !info.name.Contains("Tunnel") &&
                !info.name.Contains("Slope");
        }

        private static ushort[] Candidates()
        {
            var roads = NetManager.instance.m_segments.m_buffer;
            var pool = ZoneManager.instance.m_blocks.m_buffer;
            var candidates = new HashSet<ushort>();
            for (int i = 1; i < roads.Length; i++)
            {
                if (!ZoningStreet((ushort)i)) continue;
                NetSegment road = roads[i];
                foreach (ushort block in new[] { road.m_blockStartLeft, road.m_blockStartRight, road.m_blockEndLeft, road.m_blockEndRight })
                    if (block != 0 && block < pool.Length && Created(pool[block]) && pool[block].m_segment == i)
                        candidates.Add(block);
            }
            var result = new ushort[candidates.Count];
            candidates.CopyTo(result);
            Array.Sort(result);
            return result;
        }

        internal static CommandResult Begin(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || !SimulationManager.instance.SimulationPaused || NagoyaMapJob.RequestedMap != Prior)
                return CommandResult.Fail("Open the verified paused source save.");
            if (opened) return CommandResult.Fail("The current zone expansion is already running.");
            fronts = Candidates();
            if (fronts.Length == 0) return CommandResult.Fail("The city has no verified road zone fronts.");
            bool dry = JsonUtil.GetBool(body, "dryRun", true);
            if (!dry)
            {
                if (!NagoyaLandUse.HasSurvey()) return CommandResult.Fail("The verified land-use survey is unavailable.");
                Install();
                var pool = ZoneManager.instance.m_blocks.m_buffer;
                foreach (ushort id in fronts) pool[id].m_flags |= WideFlag;
                NagoyaZoneDepth.MergeTrialFrontages(delegate(ushort front, ZoneBlock extra)
                {
                    if ((pool[front].m_flags & WideFlag) == 0)
                        throw new InvalidOperationException("The trial frontage is not part of the expansion.");
                    for (int row=0;row<extra.RowCount;row++)
                        for (int col=0;col<4;col++)
                            if (extra.GetZone(col,row)!=ItemClass.Zone.Unzoned)
                                PutColor(front,col+4,row,extra.GetZone(col,row));
                });
                ResizeSearchGrid();
                opened = true;
                completedPass = 0;
                passCursor = 0;
            }
            return CommandResult.FromJson("{\"ok\":true,\"fronts\":" + fronts.Length + ",\"dryRun\":" + JsonUtil.Bool(dry) + "}");
        }

        internal static CommandResult Advance(string body)
        {
            if (!opened || completedPass >= 4 || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Start the paused expansion before calculating native zoning.");
            int pass = (int)JsonUtil.GetNumber(body, "pass", -1);
            int start = (int)JsonUtil.GetNumber(body, "from", -1);
            int count = (int)JsonUtil.GetNumber(body, "count", 0);
            if (pass != completedPass || start != passCursor || count < 1 || count > 1100)
                return CommandResult.Fail("Submit continuous, bounded zone-conversion work.");
            int end = Math.Min(fronts.Length, start + count);
            var pool = ZoneManager.instance.m_blocks.m_buffer;
            for (int i = start; i < end; i++)
            {
                ushort id = fronts[i];
                if (pass == 0) pool[id].CalculateBlock1(id);
                else if (pass == 1) pool[id].CalculateBlock2(id);
                else if (pass == 2) pool[id].CalculateBlock3(id);
                else { PaintOfficialRear(id,ref pool[id]); pool[id].UpdateBlock(id); }
            }
            passCursor = end;
            if (end == fronts.Length)
            {
                completedPass++;
                passCursor = 0;
            }
            return CommandResult.FromJson("{\"ok\":true,\"finishedPass\":" + pass + ",\"completedThrough\":" + end +
                ",\"total\":" + fronts.Length + ",\"nextPass\":" + completedPass + ",\"nextFrom\":" + passCursor + "}");
        }

        internal static CommandResult Read()
        {
            var zm = ZoneManager.instance;
            var pool = zm.m_blocks.m_buffer;
            var survey = Candidates();
            var roads = new HashSet<ushort>();
            var eight = new HashSet<ushort>();
            var usableByColumn = new int[4];
            int widened = 0, rearFronts = 0, painted = 0, closed = 0, occupied = 0;
            foreach (ushort id in survey)
            {
                ZoneBlock b = pool[id];
                roads.Add(b.m_segment);
                if ((b.m_flags & WideFlag) == 0) continue;
                widened++;
                ulong usable = b.m_valid & ~b.m_shared & RearBits;
                bool hasExtra = false;
                for (int row = 0; row < b.RowCount; row++)
                    for (int col = 4; col < 8; col++)
                    {
                        ulong bit = 1UL << (row * 8 + col);
                        if ((usable & bit) == 0) continue;
                        hasExtra = true;
                        if (col == 7) eight.Add(b.m_segment);
                        usableByColumn[col - 4]++;
                        if (((b.m_occupied1 | b.m_occupied2) & bit) != 0) occupied++;
                        if (GetColor(id, col, row) != ItemClass.Zone.Unzoned) painted++;
                    }
                if (hasExtra) rearFronts++;
                else closed++;
            }
            var json = new StringBuilder("{\"ok\":true,\"installed\":").Append(JsonUtil.Bool(patcher != null))
                .Append(",\"searchGridWidth\":").Append(GridSize()).Append(",\"pass\":").Append(completedPass).Append(",\"eligibleRoads\":").Append(roads.Count)
                .Append(",\"eligibleFronts\":").Append(survey.Length).Append(",\"widened\":").Append(widened)
                .Append(",\"frontsWithSafeRearCells\":").Append(rearFronts).Append(",\"frontsWithoutSafeRearCells\":").Append(closed)
                .Append(",\"roadsWith8thColumn\":").Append(eight.Count)
                .Append(",\"nativeRearGrowth\":").Append(nativeRearGrowth).Append(",\"paintedRear\":").Append(painted).Append(",\"occupiedRear\":").Append(occupied)
                .Append(",\"blocksUsed\":").Append(zm.m_blockCount).Append(",\"validRearByColumn\":[");
            for (int i = 0; i < 4; i++)
            {
                if (i != 0) json.Append(',');
                json.Append(usableByColumn[i]);
            }
            return CommandResult.FromJson(json.Append("]}").ToString());
        }

        private static ushort Locate(ref ZoneBlock b)
        {
            var zl = ZoneManager.instance;
            var pool = zl.m_blocks.m_buffer;
            int x = GridCell(b.m_position.x);
            int z = GridCell(b.m_position.z);
            ushort id = zl.m_zoneGrid[z * GridSize() + x];
            for (int i = 0; id != 0 && id < pool.Length && i < pool.Length; i++)
            {
                ZoneBlock candidate = pool[id];
                if (candidate.m_segment == b.m_segment && candidate.m_buildIndex == b.m_buildIndex &&
                    candidate.m_position == b.m_position && candidate.m_angle == b.m_angle)
                    return id;
                id = candidate.m_nextGridBlock;
            }
            return 0;
        }

        private static ItemClass.Zone GetColor(ushort block, int col, int row)
        {
            ulong mask = col < 6 ? fifthSixth[block] : seventhEighth[block];
            return (ItemClass.Zone)((mask >> (row * 8 + (col & 1) * 4)) & 15);
        }

        private static bool PutColor(ushort block, int col, int row, ItemClass.Zone zone)
        {
            ulong[] masks = col < 6 ? fifthSixth : seventhEighth;
            int shift = row * 8 + (col & 1) * 4;
            ulong old = masks[block];
            ulong updated = (old & ~(15UL << shift)) | ((ulong)zone << shift);
            if (old == updated) return false;
            masks[block] = updated;
            return true;
        }

        private static bool GetRearZone(ref ZoneBlock __instance, int __0, int __1, ref ItemClass.Zone __result)
        {
            if (__0 < 4 || __0 >= Columns(ref __instance) || __1 < 0 || __1 >= __instance.RowCount) return true;
            ushort id = Locate(ref __instance);
            __result = id == 0 ? ItemClass.Zone.Unzoned : GetColor(id, __0, __1);
            return false;
        }

        private static bool SetRearZone(ref ZoneBlock __instance, int __0, int __1, ItemClass.Zone __2, ref bool __result)
        {
            if (__0 < 4 || __0 >= Columns(ref __instance) || __1 < 0 || __1 >= __instance.RowCount) return true;
            ushort id = Locate(ref __instance);
            ItemClass.Zone zone = __2 == ItemClass.Zone.Distant ? ItemClass.Zone.Unzoned : __2;
            __result = id != 0 && PutColor(id, __0, __1, zone);
            if (__result) __instance.m_flags |= 8;
            return false;
        }

        private static void EraseUnderPublicBuildings(ref ZoneBlock __instance, ushort __0)
        {
            if ((__instance.m_flags & WideFlag) == 0 || __0 >= fifthSixth.Length) return;
            ulong occupied = __instance.m_occupied2 & RearBits;
            if (occupied == 0) return;
            for (int row = 0; row < __instance.RowCount; row++)
                for (int col = 4; col < 8; col++)
                    if ((occupied & (1UL << (row * 8 + col))) != 0)
                        PutColor(__0, col, row, ItemClass.Zone.Unzoned);
        }

        private static void NewStreetBlock(bool __result, ref ushort __0, ushort __2)
        {
            if (!opened || !__result || !ZoningStreet(__2)) return;
            var pool = ZoneManager.instance.m_blocks.m_buffer;
            if (__0 != 0 && __0 < pool.Length) pool[__0].m_flags |= WideFlag;
        }

        private static void ReleaseRearZone(ushort __0)
        {
            GapMasks.Remove(__0);
            GapStrips.Remove(__0);
            ReleaseFarBand(__0);
            if (__0 >= fifthSixth.Length) return;
            fifthSixth[__0] = 0;
            seventhEighth[__0] = 0;
        }

        private static bool MissingFrontage(int column, ref Building building, ref ZoneBlock block)
        {
            if (column == 0) return false;
            if ((!IsFarBand(block) && (column < 4 || Columns(ref block) != 8)) || !ZoningStreet(block.m_segment)) return true;
            float alignment = Mathf.Sin(building.m_angle - block.m_angle);
            if (alignment < .98f) return true;
            return building.m_accessSegment != block.m_segment &&
                NagoyaBuildingFrontage.Probe(building, NetManager.instance.m_segments.m_buffer) != block.m_segment;
        }

        private static void ProjectRearAccessToStreet(ref Building __instance, ref Vector3 __result)
        {
            if (!opened || __instance.m_accessSegment == 0 ||
                (__instance.m_flags2 & Building.Flags2.EventRouteClosed) != 0) return;
            var net = NetManager.instance;
            ushort road = __instance.m_accessSegment;
            if (!ZoningStreet(road)) return;
            Vector3 street, tangent;
            net.m_segments.m_buffer[road].GetClosestPositionAndDirection(__result,out street,out tangent);
            Vector3 delta = __result - street;
            float planar = delta.x*delta.x + delta.z*delta.z;
            if (planar <= 24f*24f || planar > 112f*112f || Mathf.Abs(delta.y) > 12f) return;
            ushort actual = 0;
            bool matched = false;
            RearRoadAccess(__result,ref actual,ref matched);
            if (!matched || actual != road) return;
            float halfWidth = net.m_segments.m_buffer[road].Info.m_halfWidth;
            Vector3 direction = new Vector3(delta.x,0,delta.z).normalized;
            __result = street + direction * halfWidth;
        }

        private static void RearRoadAccess(Vector3 __0, ref ushort __1, ref bool __result)
        {
            if (!opened || __result) return;
            var zm = ZoneManager.instance;
            var pool = zm.m_blocks.m_buffer;
            int minX = GridCell(__0.x-48f);
            int maxX = GridCell(__0.x+48f);
            int minZ = GridCell(__0.z-48f);
            int maxZ = GridCell(__0.z+48f);
            float closest = 90f;
            for (int iz = minZ; iz <= maxZ; iz++)
                for (int ix = minX; ix <= maxX; ix++)
                {
                    ushort id = zm.m_zoneGrid[iz * GridSize() + ix];
                    for (int cur = 0; id != 0 && id < pool.Length && cur < pool.Length; cur++)
                    {
                        ZoneBlock b = pool[id];
                        id = b.m_nextGridBlock;
                        if (!Created(b) || ((b.m_flags & WideFlag) == 0 && !IsFarBand(b)) || !ZoningStreet(b.m_segment)) continue;
                        Vector3 d = __0 - b.m_position;
                        if (Mathf.Abs(d.y) > 12f) continue;
                        Vector2 cross = new Vector2(Mathf.Cos(b.m_angle), Mathf.Sin(b.m_angle));
                        float delta = d.x * cross.x + d.z * cross.y;
                        float along = d.x * cross.y - d.z * cross.x;
                        int col = Mathf.FloorToInt(delta / 8f + 4f);
                        int row = Mathf.FloorToInt(along / 8f + 4f);
                        float frontageDistance = IsFarBand(b) ? delta + 64f : delta;
                        if (frontageDistance > closest || (!IsFarBand(b) && col < 3) || col < 0 || col >= Columns(ref b) || row < 0 || row >= b.RowCount ||
                            (b.m_valid & ~b.m_shared & (1UL << (row * 8 + col))) == 0) continue;
                        closest = frontageDistance;
                        __1 = b.m_segment;
                        __result = true;
                    }
                }
        }
    }

    public sealed class NagoyaWideZoningSave : SerializableDataExtensionBase
    {
        private const string Key = "sunwood.nagoya-wide-zones-v1";

        public override void OnLoadData()
        {
            NagoyaWideZoning.pending = serializableDataManager.LoadData(Key);
        }

        public override void OnSaveData()
        {
            byte[] data = NagoyaWideZoning.Snapshot();
            if (data != null) serializableDataManager.SaveData(Key, data);
        }
    }
}

