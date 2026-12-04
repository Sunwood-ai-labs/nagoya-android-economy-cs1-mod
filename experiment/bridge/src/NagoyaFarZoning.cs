using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using ColossalFramework.Math;
using HarmonyLib;
using ICities;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaWideZoning
    {
        private const int StockZoneCapacity = 49152;
        private const int ExtendedZoneCapacity = 65536;
        private const uint FarBandFlag = 0x40000000u;
        private const ulong FirstFourColumns = 0x0f0f0f0f0f0f0f0fUL;
        internal const string Deeper = "Nagoya-PLATEAU17280-20261128-CoexistZoneCitywide96-19";
        private static ushort[] farOwners;
        private static ushort[] farBands;
        internal static byte[] pendingFar;
        private static List<KeyValuePair<ushort,ZoneBlock>> plannedBands;
        private static int discardedShallowBands;
        private delegate ulong ZoneOverlap(ref ZoneBlock block, Quad2 polygon);
        private static ZoneOverlap overlap;

        internal static bool IsDeeperSave(string name)
        {
            return name==Deeper || name==Deeper+"A" || name=="Nagoya-PLATEAU17280-20261128-CoexistZoneGround-21" ||
                name=="Nagoya-PLATEAU17280-20261128-CoexistZoneGrowth-22" ||
                name=="Nagoya-PLATEAU17280-20261128-CoexistZoneGrowth-22A" ||
                name=="Nagoya-PLATEAU17280-20261128-CoexistZoneGrowth-22B" ||
                name=="Nagoya-PLATEAU17280-20261128-CoexistZoneGrowth-22C" ||
                name=="Nagoya-PLATEAU17280-20261128-CoexistZoneGrowth-23" ||
                name=="Nagoya-PLATEAU17280-20261128-CoexistBuiltCrossing-24" ||
                NagoyaMaxDemand.IsDemandSave(name);
        }

        private static bool IsFarBand(ZoneBlock block) { return (block.m_flags & FarBandFlag) != 0; }

        private static void ContinueFarBandGrowth(ushort owner)
        {
            if (farBands==null || owner>=farBands.Length) return;
            ushort id=farBands[owner];
            if (id==0 || (SimulationManager.instance.m_currentFrameIndex/256+owner)%4!=0) return;
            var pool=ZoneManager.instance.m_blocks.m_buffer;
            if ((pool[id].m_zone1|pool[id].m_zone2)==0) return;
            pool[id].SimulationStep(id);
        }
        private static void InstallFarBands(Harmony patch)
        {
            const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
            var method = typeof(ZoneBlock).GetMethod("OverlapQuad",hidden);
            if (method == null) throw new MissingMethodException("ZoneBlock.OverlapQuad");
            var invoke = new DynamicMethod("IntersectsNagoyaFarZone",typeof(ulong),
                new[] {typeof(ZoneBlock).MakeByRefType(),typeof(Quad2)},typeof(NagoyaWideZoning),true);
            var code = invoke.GetILGenerator();
            code.Emit(OpCodes.Ldarg_0);
            code.Emit(OpCodes.Ldarg_1);
            code.Emit(OpCodes.Call,method);
            code.Emit(OpCodes.Ret);
            overlap = (ZoneOverlap)invoke.CreateDelegate(typeof(ZoneOverlap));
            patch.Patch(typeof(ZoneManager.Data).GetMethod("Serialize"),null,null,Hook("SerializeVanillaZoneCount"),null);
            patch.Patch(typeof(ZoneBlock).GetMethod("CalculateImplementation2",hidden),Hook("SeparateBandPriority"),null,null,null);
            patch.Patch(typeof(ZoneBlock).GetMethod("CalculateBlock1"),null,Hook("KeepFarBandRoadAccess"),null,null);
        }

        private static IEnumerable<CodeInstruction> SerializeVanillaZoneCount(IEnumerable<CodeInstruction> code)
        {
            var list = new List<CodeInstruction>(code);
            int length = list.FindIndex(delegate(CodeInstruction item) { return item.opcode == OpCodes.Ldlen; });
            if (length < 0 || list.FindLastIndex(delegate(CodeInstruction item) { return item.opcode == OpCodes.Ldlen; }) != length)
                throw new InvalidOperationException("Unexpected native zone serializer layout.");
            CodeInstruction original = list[length];
            var replacement = new CodeInstruction(OpCodes.Call,typeof(NagoyaWideZoning).GetMethod(
                "SavedZoneCount",BindingFlags.Static | BindingFlags.NonPublic));
            replacement.labels.AddRange(original.labels);
            replacement.blocks.AddRange(original.blocks);
            list[length] = replacement;
            return list;
        }

        private static int SavedZoneCount(ZoneBlock[] pool) { return Math.Min(pool.Length,StockZoneCapacity); }

        private static bool SeparateBandPriority(ref ZoneBlock __instance, ref ZoneBlock __1)
        {
            return !IsFarBand(__instance) && !IsFarBand(__1);
        }

        private static void KeepFarBandRoadAccess(ref ZoneBlock __instance, ushort __0)
        {
            if (!IsFarBand(__instance) || farOwners == null || __0 < StockZoneCapacity) return;
            ushort parent = farOwners[__0];
            if (parent == 0) return;
            var pool = ZoneManager.instance.m_blocks.m_buffer;
            __instance.m_valid = ValidFarMask(parent,ref __instance,pool,null);
            if(parent==23361 && NagoyaMaxDemand.Enabled)
                KeepCrossingFarCells(ref __instance);
        }

        private static int KeepCrossingFarCells(ref ZoneBlock band)
        {
            if(band.m_segment!=28413||band.RowCount<1)return 0;
            int safe=0;
            Vector2 east=new Vector2(Mathf.Cos(band.m_angle),Mathf.Sin(band.m_angle))*3.8f;
            Vector2 north=new Vector2(east.y,-east.x);
            for(int column=0;column<4;column++)
            {
                Vector3 center=Cell(ref band,0,column);
                if(center.x<1140f||center.x>1172f||Mathf.Abs(center.z+2030f)>3f)continue;
                var p=new Vector2(center.x,center.z);
                var q=new Quad2(p-east-north,p+east-north,p+east+north,p-east+north);
                if(BuildingManager.instance.OverlapQuad(q,center.y-3f,center.y+4f,ItemClass.CollisionType.Terrain,
                    ItemClass.Layer.Default,0,0,0)||
                    NetManager.instance.OverlapQuad(q,center.y-3f,center.y+4f,ItemClass.CollisionType.Terrain,
                    ItemClass.Layer.Default,0,0,0))continue;
                ulong bit=1UL<<column;
                band.m_valid|=bit;
                band.m_shared&=~bit;
                band.m_occupied1&=~bit;
                band.m_occupied2&=~bit;
                if(band.GetZone(column,0)==ItemClass.Zone.Unzoned)
                    band.SetZone(column,0,ItemClass.Zone.CommercialLow);
                safe++;
            }
            return safe;
        }

        internal static CommandResult RepairCrossingFarBand()
        {
            if(farBands==null||farBands[23361]==0)return CommandResult.Fail("The original crossing has no saved rear zoning.");
            ushort id=farBands[23361];
            var pool=ZoneManager.instance.m_blocks.m_buffer;
            int restored=KeepCrossingFarCells(ref pool[id]);
            pool[id].RefreshZoning(id);
            return CommandResult.FromJson("{\"ok\":true,\"block\":"+id+",\"cells\":"+restored+"}");
        }

        private static ZoneBlock FarBand(ref ZoneBlock front)
        {
            return new ZoneBlock
            {
                m_flags = (front.m_flags & ~(WideFlag | 12u)) | FarBandFlag,
                m_buildIndex = front.m_buildIndex,
                m_position = front.m_position + new Vector3(Mathf.Cos(front.m_angle),0,Mathf.Sin(front.m_angle))*64f,
                m_angle = front.m_angle,
                m_segment = front.m_segment
            };
        }

        private static ulong ValidFarMask(ushort parent, ref ZoneBlock band, ZoneBlock[] pool, Dictionary<int,List<ZoneBlock>> pending)
        {
            if (!Created(pool[parent]) || pool[parent].m_segment != band.m_segment) return 0;
            ulong attached = (pool[parent].m_valid & ~pool[parent].m_shared & 0x8080808080808080UL) >> 7;
            ulong activeRows = band.RowCount == 8 ? ulong.MaxValue : (1UL << (8 * band.RowCount)) - 1UL;
            ulong valid = band.m_valid & (attached * 15UL) & FirstFourColumns & activeRows;
            if (valid == 0) return 0;
            var manager = ZoneManager.instance;
            Vector2 across = new Vector2(Mathf.Cos(band.m_angle),Mathf.Sin(band.m_angle))*3.2f;
            Vector2 along = new Vector2(across.y,-across.x);
            for (int row = 0; row < band.RowCount; row++)
            {
                for (int col = 0; col < 4; col++)
                {
                    ulong cell = 1UL << (row*8+col);
                    if ((valid & cell) == 0) break;
                    Vector3 site = Cell(ref band,row,col);
                    Vector2 p = new Vector2(site.x,site.z);
                    var quad = new Quad2(p-across-along,p+across-along,p+across+along,p-across+along);
                    if (OwnerOverlaps(parent,quad,site,pool,manager,pending,false))
                    {
                        valid &= ~((ulong)(15 << col) << (8*row));
                        break;
                    }
                }
            }
            return valid;
        }

        private static bool OwnerOverlaps(ushort parent, Quad2 quad, Vector3 point, ZoneBlock[] pool, ZoneManager manager, Dictionary<int,List<ZoneBlock>> pending, bool includeAllBands)
        {
            int lowX = GridCell(point.x-51f), highX = GridCell(point.x+51f);
            int lowZ = GridCell(point.z-51f), highZ = GridCell(point.z+51f);
            for (int z=lowZ; z<=highZ; z++)
                for (int x=lowX; x<=highX; x++)
                {
                    int bucket = z*GridSize()+x;
                    List<ZoneBlock> shadows;
                    if (pending!=null && pending.TryGetValue(bucket,out shadows))
                        foreach (ZoneBlock shadow in shadows)
                        {
                            ZoneBlock candidate=shadow;
                            if ((overlap(ref candidate,quad)&candidate.m_valid)!=0) return true;
                        }
                    ushort id = manager.m_zoneGrid[bucket];
                    for (int visited=0; id!=0 && visited<pool.Length; visited++)
                    {
                        ZoneBlock candidate = pool[id];
                        if (Created(candidate) && id != parent && (includeAllBands || !IsFarBand(candidate) ||
                            (farOwners != null && farOwners[id] < parent)) &&
                            (overlap(ref candidate,quad) & candidate.m_valid & ~candidate.m_shared) != 0)
                            return true;
                        id = candidate.m_nextGridBlock;
                    }
                }
            return false;
        }

        private static void ExpandPool()
        {
            var manager = ZoneManager.instance;
            var old = manager.m_blocks.m_buffer;
            if (old.Length == ExtendedZoneCapacity) return;
            if (old.Length != StockZoneCapacity) throw new InvalidOperationException("Another mod resized the native zone pool.");
            var newPool = new Array16<ZoneBlock>(ExtendedZoneCapacity);
            Array.Copy(old,newPool.m_buffer,old.Length);
            // Upper IDs are allocated by this mod. Road construction still uses the original free list.
            newPool.m_size = StockZoneCapacity;
            newPool.ClearUnused();
            for (int i=1; i<old.Length; i++)
                if (old[i].m_flags == 0) newPool.ReleaseItem((ushort)i);
            Array.Resize(ref manager.m_updatedBlocks,ExtendedZoneCapacity/64);
            manager.m_blocks = newPool;
            farOwners = new ushort[ExtendedZoneCapacity];
            farBands = new ushort[StockZoneCapacity];
        }

        private static void LinkBand(ushort id)
        {
            var manager = ZoneManager.instance;
            var pool = manager.m_blocks.m_buffer;
            Vector3 p = pool[id].m_position;
            int index = GridCell(p.z)*GridSize()+GridCell(p.x);
            pool[id].m_nextGridBlock = manager.m_zoneGrid[index];
            manager.m_zoneGrid[index] = id;
        }

        private static void ReleaseFarBand(ushort owner)
        {
            if (farBands == null || owner >= farBands.Length) return;
            ushort id = farBands[owner];
            if (id == 0) return;
            var manager = ZoneManager.instance;
            var pool = manager.m_blocks.m_buffer;
            Vector3 p = pool[id].m_position;
            int index = GridCell(p.z)*GridSize()+GridCell(p.x);
            ushort before = 0;
            ushort probe=manager.m_zoneGrid[index];
            for (int visited=0; probe!=0 && visited<pool.Length; visited++, probe=pool[probe].m_nextGridBlock)
            {
                if (probe != id) { before = probe; continue; }
                if (before == 0) manager.m_zoneGrid[index] = pool[id].m_nextGridBlock;
                else pool[before].m_nextGridBlock = pool[id].m_nextGridBlock;
                break;
            }
            farBands[owner] = 0;
            farOwners[id] = 0;
            pool[id] = default(ZoneBlock);
            TerrainModify.UpdateArea(p.x-48f,p.z-48f,p.x+48f,p.z+48f,false,false,true);
        }

        internal static CommandResult ExtendTo96(string body)
        {
            if (!opened || !fullGrid || completedPass != 4 || farBands != null ||
                NagoyaMapJob.RequestedMap != Follow || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Load the unchanged paused 64m save first.");
            if (!NagoyaLandUse.HasSurvey())
                return CommandResult.Fail("Install the verified official land-use grid before adding zoning.");
            if (plannedBands == null)
            {
                plannedBands = new List<KeyValuePair<ushort,ZoneBlock>>();
                var basePool=ZoneManager.instance.m_blocks.m_buffer;
                var shadows=new Dictionary<int,List<ZoneBlock>>();
                foreach (ushort id in Candidates())
                {
                    if ((basePool[id].m_valid & ~basePool[id].m_shared & 0x8080808080808080UL)==0) continue;
                    ZoneBlock extra=FarBand(ref basePool[id]);
                    extra.CalculateBlock1(ushort.MaxValue);
                    extra.m_valid=ValidFarMask(id,ref extra,basePool,shadows);
                    if (extra.m_valid==0) continue;
                    int bucket=GridCell(extra.m_position.z)*GridSize()+GridCell(extra.m_position.x);
                    List<ZoneBlock> within;
                    if (!shadows.TryGetValue(bucket,out within))
                    {
                        within=new List<ZoneBlock>();
                        shadows.Add(bucket,within);
                    }
                    within.Add(extra);
                    plannedBands.Add(new KeyValuePair<ushort,ZoneBlock>(id,extra));
                }
                const int capacity=ExtendedZoneCapacity-StockZoneCapacity;
                if (plannedBands.Count>capacity)
                {
                    plannedBands.Sort(delegate(KeyValuePair<ushort,ZoneBlock> left,KeyValuePair<ushort,ZoneBlock> right)
                    {
                        int compare=MaximumColumn(right.Value).CompareTo(MaximumColumn(left.Value));
                        if (compare==0) compare=ValidCellCount(right.Value.m_valid).CompareTo(ValidCellCount(left.Value.m_valid));
                        return compare!=0?compare:left.Key.CompareTo(right.Key);
                    });
                    discardedShallowBands=plannedBands.Count-capacity;
                    plannedBands.RemoveRange(capacity,discardedShallowBands);
                }
            }
            bool dryRun=JsonUtil.GetBool(body,"dryRun",true);
            if (dryRun) return CommandResult.FromJson("{\"ok\":true,\"dryRun\":true,\"eligibleBands\":"+plannedBands.Count+
                ",\"availableBands\":"+(ExtendedZoneCapacity-StockZoneCapacity)+
                ",\"shallowerBandsExcluded\":"+discardedShallowBands+"}");
            if (plannedBands.Count==0 || plannedBands.Count>ExtendedZoneCapacity-StockZoneCapacity)
                return CommandResult.Fail("The native rear bank does not have room for every viable nine-to-twelve-column frontage.");
            ExpandPool();
            var pool=ZoneManager.instance.m_blocks.m_buffer;
            int next=StockZoneCapacity;
            foreach (var item in plannedBands)
            {
                ZoneBlock extra=item.Value;
                ushort id=(ushort)next++;
                farBands[item.Key]=id;
                farOwners[id]=item.Key;
                pool[id]=extra;
                LinkBand(id);
                pool[id].CalculateBlock3(id);
                ulong free=pool[id].m_valid & ~(pool[id].m_shared | pool[id].m_occupied1 | pool[id].m_occupied2);
                for (int row=0; row<pool[id].RowCount; row++)
                    for (int col=0; col<4; col++)
                    {
                        if ((free & (1UL<<(row*8+col))) == 0) continue;
                        Vector3 p=Cell(ref pool[id],row,col);
                        ItemClass.Zone zone=NagoyaLandUse.SurveyedZone(p.x,p.z);
                        if (zone!=ItemClass.Zone.Unzoned) pool[id].SetZone(col,row,zone);
                    }
            }
            plannedBands=null;
            RefreshLoadedZoneRendering();
            return Read96();
        }

        private static int MaximumColumn(ZoneBlock block)
        {
            for (int i=3;i>=0;i--)
                if ((block.m_valid&(0x0101010101010101UL<<i))!=0) return i+9;
            return 8;
        }

        private static int ValidCellCount(ulong mask)
        {
            int count=0;
            while (mask!=0) { count++; mask &= mask-1; }
            return count;
        }

        internal static CommandResult Read96()
        {
            var owners=new HashSet<ushort>();
            var deepest=new HashSet<ushort>();
            int[] valid=new int[4];
            int blocks=0, colors=0;
            if (farBands!=null)
            {
                var pool=ZoneManager.instance.m_blocks.m_buffer;
                for (int i=StockZoneCapacity;i<pool.Length;i++)
                {
                    if (farOwners[i]==0) continue;
                    ZoneBlock extra=pool[i];
                    blocks++;
                    owners.Add(extra.m_segment);
                    for (int row=0;row<extra.RowCount;row++)
                        for (int col=0;col<4;col++)
                        {
                            if ((extra.m_valid & ~extra.m_shared & (1UL<<(row*8+col)))==0) continue;
                            valid[col]++;
                            if (col==3) deepest.Add(extra.m_segment);
                            if (extra.GetZone(col,row)!=ItemClass.Zone.Unzoned) colors++;
                        }
                }
            }
            var json=new StringBuilder("{\"ok\":true,\"depthMetres\":").Append(farBands==null?64:96);
            return CommandResult.FromJson(json.Append(",\"bands\":").Append(blocks)
                .Append(",\"roadsWithFarCells\":").Append(owners.Count)
                .Append(",\"roadsWith12thColumn\":").Append(deepest.Count)
                .Append(",\"zonedFarCells\":").Append(colors)
                .Append(",\"validByColumn\":[").Append(valid[0]).Append(',').Append(valid[1]).Append(',')
                .Append(valid[2]).Append(',').Append(valid[3]).Append("]}").ToString());
        }

        internal static byte[] SnapshotFar()
        {
            if (farBands==null) return null;
            var pool=ZoneManager.instance.m_blocks.m_buffer;
            using (var stream=new MemoryStream())
            using (var writer=new BinaryWriter(stream))
            {
                writer.Write(1);
                int count=0;
                for (int i=StockZoneCapacity;i<pool.Length;i++) if (farOwners[i]!=0) count++;
                writer.Write(count);
                for (int i=StockZoneCapacity;i<pool.Length;i++)
                {
                    ushort owner=farOwners[i];
                    if (owner==0) continue;
                    ZoneBlock z=pool[i];
                    writer.Write((ushort)i); writer.Write(owner); writer.Write(z.m_buildIndex); writer.Write(z.m_segment);
                    writer.Write(z.m_valid); writer.Write(z.m_occupied1); writer.Write(z.m_occupied2);
                    writer.Write(z.m_zone1); writer.Write(z.m_zone2);
                }
                writer.Flush();
                return stream.ToArray();
            }
        }

        private static void RestoreFar()
        {
            if (pendingFar==null)
            {
                if (NagoyaMapJob.RequestedMap == Deeper) throw new InvalidDataException("96 m zoning data is missing.");
                return;
            }
            ExpandPool();
            var pool=ZoneManager.instance.m_blocks.m_buffer;
            using (var stream=new MemoryStream(pendingFar,false))
            using (var reader=new BinaryReader(stream))
            {
                int version=reader.ReadInt32(), count=reader.ReadInt32();
                if (version!=1 || count<1 || count>ExtendedZoneCapacity-StockZoneCapacity)
                    throw new InvalidDataException("Unrecognized 96 m zoning data.");
                for (int i=0;i<count;i++)
                {
                    ushort id=reader.ReadUInt16(), owner=reader.ReadUInt16();
                    uint build=reader.ReadUInt32();
                    ushort road=reader.ReadUInt16();
                    if (id<StockZoneCapacity || owner==0 || owner>=StockZoneCapacity ||
                        farOwners[id]!=0 || farBands[owner]!=0 || !Created(pool[owner]) ||
                        pool[owner].m_buildIndex!=build || pool[owner].m_segment!=road)
                        throw new InvalidDataException("Invalid 96 m zoning road association.");
                    ZoneBlock extra=FarBand(ref pool[owner]);
                    extra.m_valid=reader.ReadUInt64(); extra.m_occupied1=reader.ReadUInt64();
                    extra.m_occupied2=reader.ReadUInt64(); extra.m_zone1=reader.ReadUInt64();
                    extra.m_zone2=reader.ReadUInt64();
                    pool[id]=extra;
                    farBands[owner]=id; farOwners[id]=owner;
                    LinkBand(id);
                }
                if (stream.Position!=stream.Length) throw new InvalidDataException("Unexpected trailing zone data.");
            }
            pendingFar=null;
        }
    }

    public sealed class NagoyaFarZoneData : SerializableDataExtensionBase
    {
        private const string Key="sunwood.nagoya-far-zones-v1";
        public override void OnLoadData() { NagoyaWideZoning.pendingFar=serializableDataManager.LoadData(Key); }
        public override void OnSaveData()
        {
            byte[] data=NagoyaWideZoning.SnapshotFar();
            if (data!=null) serializableDataManager.SaveData(Key,data);
        }
    }
}
