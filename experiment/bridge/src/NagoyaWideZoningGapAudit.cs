using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ColossalFramework.Math;
using ICities;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaWideZoning
    {
        private static readonly Dictionary<ushort,ulong> GapMasks=new Dictionary<ushort,ulong>();
        private static readonly HashSet<ushort> GapStrips=new HashSet<ushort>();
        internal static byte[] PendingGapMasks;

        private static bool HasClearGround(Vector3 site, float angle, bool testBuildings)
        {
            var terrain=TerrainManager.instance;
            site.y=terrain.SampleDetailHeightSmooth(site);
            if (terrain.SampleRawHeightSmoothWithWater(site,false,0)>site.y+.6f) return false;
            var cross=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*3.92f;
            var along=new Vector2(cross.y,-cross.x);
            var p=new Vector2(site.x,site.z);
            var q=new Quad2(p-cross-along,p+cross-along,p+cross+along,p-cross+along);
            foreach(var v in new[]{q.a,q.b,q.c,q.d})
                if (Mathf.Abs(terrain.SampleDetailHeightSmooth(new Vector3(v.x,site.y,v.y))-site.y)>1.2f)
                    return false;
            if (NetManager.instance.OverlapQuad(q,site.y-2,site.y+4,ItemClass.CollisionType.Terrain,
                ItemClass.Layer.Default,0,0,0)) return false;
            return !testBuildings || !BuildingManager.instance.OverlapQuad(q,site.y-2,site.y+6,
                ItemClass.CollisionType.Terrain,ItemClass.Layer.Default,0,0,0);
        }

        private static void KeepGapCells(ref ZoneBlock __instance, ushort __0)
        {
            ulong mask;
            if (!GapMasks.TryGetValue(__0,out mask)) return;
            for(int row=0;row<__instance.RowCount;row++)
                for(int col=0;col<Columns(ref __instance);col++)
                {
                    ulong bit=1UL<<(row*8+col);
                    if((mask&bit)!=0 && !HasClearGround(Cell(ref __instance,row,col),__instance.m_angle,false))
                        mask&=~bit;
                }
            if(GapStrips.Contains(__0)) __instance.m_valid=mask;
            else __instance.m_valid|=mask;
            __instance.m_shared&=~mask;
        }

        private static bool ZoneGapHasOverlap(ushort ignore, Vector3 site, float angle)
        {
            var cross=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*3.7f;
            var along=new Vector2(cross.y,-cross.x);
            var p=new Vector2(site.x,site.z);
            var quad=new Quad2(p-cross-along,p+cross-along,p+cross+along,p-cross+along);
            var zm=ZoneManager.instance;
            return OwnerOverlaps(ignore,quad,site,zm.m_blocks.m_buffer,zm,null,true);
        }

        internal static CommandResult RepairZoneGap(string body)
        {
            if(!opened || !NagoyaMaxDemand.Enabled || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the verified maximum-demand map.");
            int id=(int)JsonUtil.GetNumber(body,"block",0);
            int row=(int)JsonUtil.GetNumber(body,"row",-1);
            int col=(int)JsonUtil.GetNumber(body,"column",-1);
            var pool=ZoneManager.instance.m_blocks.m_buffer;
            if(id<=0 || id>=pool.Length || !Created(pool[id]) || row<0 || row>=pool[id].RowCount ||
                col<0 || col>=Columns(ref pool[id])) return CommandResult.Fail("Choose a valid zone cell identity.");
            var block=pool[id];
            var site=Cell(ref block,row,col);
            ulong bit=1UL<<(row*8+col);
            bool dry=JsonUtil.GetBool(body,"dryRun",true);
            bool eligible=Array.IndexOf(CompactRoads,block.m_segment)>=0 && CompactEligible(block,site) &&
                ((block.m_valid&~block.m_shared)&bit)==0 && HasClearGround(site,block.m_angle,true);
            if (eligible && ZoneGapHasOverlap((ushort)id,site,block.m_angle)) eligible=false;
            if(eligible && !dry)
            {
                ulong mask;
                GapMasks.TryGetValue((ushort)id,out mask);
                GapMasks[(ushort)id]=mask|bit;
                KeepGapCells(ref pool[id],(ushort)id);
                pool[id].RefreshZoning((ushort)id);
            }
            return CommandResult.FromJson("{\"ok\":true,\"eligible\":"+JsonUtil.Bool(eligible)+
                ",\"applied\":"+JsonUtil.Bool(eligible&&!dry)+"}");
        }

        internal static CommandResult AddZoneGapStrip(string body)
        {
            if(!opened || !NagoyaMaxDemand.Enabled || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the verified maximum-demand map.");
            int source=(int)JsonUtil.GetNumber(body,"source",0);
            int shift=(int)JsonUtil.GetNumber(body,"shiftRows",0);
            int rows=(int)JsonUtil.GetNumber(body,"rows",0);
            var zm=ZoneManager.instance;
            var pool=zm.m_blocks.m_buffer;
            if(source<=0 || source>=StockZoneCapacity || !Created(pool[source]) || GapStrips.Contains((ushort)source) ||
                Array.IndexOf(CompactRoads,pool[source].m_segment)<0 || Math.Abs(shift)>32 || rows<1 || rows>8)
                return CommandResult.Fail("Use a verified local road zone block and a bounded row range.");
            ZoneBlock draft=pool[source];
            var cross=new Vector3(Mathf.Cos(draft.m_angle),0,Mathf.Sin(draft.m_angle));
            draft.m_position+=new Vector3(cross.z,0,-cross.x)*(shift*8f);
            var segment=NetManager.instance.m_segments.m_buffer[draft.m_segment];
            ulong safe=0;
            for(int row=0;row<rows;row++)
                for(int col=0;col<8;col++)
                {
                    Vector3 site=Cell(ref draft,row,col);
                    if (!CompactEligible(draft,site) || !HasClearGround(site,draft.m_angle,true) ||
                        ZoneGapHasOverlap(0,site,draft.m_angle)) continue;
                    Vector3 street, tangent;
                    segment.GetClosestPositionAndDirection(site,out street,out tangent);
                    Vector3 delta=street-site;
                    delta.y=0f;
                    if(delta.sqrMagnitude>96f*96f) continue;
                    safe|=1UL<<(row*8+col);
                }
            bool dry=JsonUtil.GetBool(body,"dryRun",true);
            ushort id=0;
            ushort reclaimed=0;
            if(safe!=0 && !dry)
            {
                var sim=SimulationManager.instance;
                reclaimed=ReclaimEmptyBlock(zm,draft.m_position);
                if(reclaimed==0) return CommandResult.Fail("No empty and unused native zoning block could be reused.");
                if(!zm.CreateBlock(out id,ref sim.m_randomizer,draft.m_segment,draft.m_position,
                    draft.m_angle,rows,draft.Distance,sim.m_currentBuildIndex))
                    return CommandResult.Fail("The reclaimed native zone slot could not be allocated.");
                sim.m_currentBuildIndex++;
                GapMasks.Add(id,safe);
                GapStrips.Add(id);
                pool[id].CalculateBlock1(id);
                pool[id].CalculateBlock2(id);
                pool[id].CalculateBlock3(id);
                pool[id].RefreshZoning(id);
            }
            return CommandResult.FromJson("{\"ok\":true,\"block\":"+id+",\"reclaimedBlock\":"+reclaimed+
                ",\"cells\":"+ValidCellCount(safe)+"}");
        }

        private static ushort ReclaimEmptyBlock(ZoneManager manager, Vector3 requested)
        {
            var pool=manager.m_blocks.m_buffer;
            var roads=NetManager.instance.m_segments.m_buffer;
            int selected=0;
            float closest=Single.MaxValue;
            for(int i=1;i<StockZoneCapacity;i++)
            {
                ZoneBlock b=pool[i];
                if (!Created(b) || b.m_segment==0 || GapMasks.ContainsKey((ushort)i) ||
                    (b.m_valid|b.m_occupied1|b.m_occupied2|b.m_zone1|b.m_zone2)!=0 ||
                    (i<fifthSixth.Length && (fifthSixth[i]|seventhEighth[i])!=0) ||
                    (farBands!=null && farBands[i]!=0)) continue;
                var road=roads[b.m_segment];
                if ((road.m_flags&NetSegment.Flags.Created)==0 ||
                    (road.m_blockStartLeft!=i && road.m_blockStartRight!=i &&
                     road.m_blockEndLeft!=i && road.m_blockEndRight!=i)) continue;
                float distance=(requested-b.m_position).sqrMagnitude;
                if(distance>=closest) continue;
                closest=distance;
                selected=i;
            }
            if(selected==0) return 0;
            int segment=pool[selected].m_segment;
            if(roads[segment].m_blockStartLeft==selected) roads[segment].m_blockStartLeft=0;
            if(roads[segment].m_blockStartRight==selected) roads[segment].m_blockStartRight=0;
            if(roads[segment].m_blockEndLeft==selected) roads[segment].m_blockEndLeft=0;
            if(roads[segment].m_blockEndRight==selected) roads[segment].m_blockEndRight=0;
            manager.ReleaseBlock((ushort)selected);
            return (ushort)selected;
        }

        internal static CommandResult AuditZoneGaps()
        {
            if (!opened || !NagoyaMaxDemand.Enabled || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the verified maximum-demand map.");
            var pool=ZoneManager.instance.m_blocks.m_buffer;
            var json=new StringBuilder("{\"ok\":true,\"cells\":[");
            for (int id=1;id<pool.Length;id++)
            {
                var block=pool[id];
                if (!Created(block) || Mathf.Abs(block.m_position.x-1180)>180 ||
                    Mathf.Abs(block.m_position.z+1970)>170) continue;
                for (int row=0;row<block.RowCount;row++)
                    for (int col=0;col<Columns(ref block);col++)
                    {
                        var site=Cell(ref block,row,col);
                        if (site.x<1100 || site.x>1260 || site.z<=-2100 || site.z>=-1835) continue;
                        ulong bit=1UL<<(row*8+col);
                        if (json[json.Length-1]!='[') json.Append(',');
                        json.Append("{\"block\":").Append(id).Append(",\"row\":").Append(row)
                            .Append(",\"column\":").Append(col).Append(",\"band\":").Append(IsFarBand(block)?8:0)
                            .Append(",\"x\":").Append(JsonUtil.Number(site.x)).Append(",\"z\":").Append(JsonUtil.Number(site.z))
                            .Append(",\"angle\":").Append(JsonUtil.Number(block.m_angle*Mathf.Rad2Deg))
                            .Append(",\"road\":").Append(block.m_segment)
                            .Append(",\"zone\":\"").Append(block.GetZone(col,row)).Append('"')
                            .Append(",\"valid\":").Append(JsonUtil.Bool((block.m_valid&bit)!=0))
                            .Append(",\"shared\":").Append(JsonUtil.Bool((block.m_shared&bit)!=0))
                            .Append(",\"occupied\":").Append(JsonUtil.Bool(((block.m_occupied1|block.m_occupied2)&bit)!=0))
                            .Append(",\"lotArea\":").Append(JsonUtil.Bool(Array.IndexOf(CompactRoads,block.m_segment)>=0 && CompactEligible(block,site)))
                            .Append(",\"strip\":").Append(JsonUtil.Bool(GapStrips.Contains((ushort)id)))
                            .Append(",\"crossing\":").Append(JsonUtil.Bool(NagoyaMaxDemand.InCrossing(site,8f))).Append('}');
                    }
            }
            return CommandResult.FromJson(json.Append("]}").ToString());
        }

        private static void RestoreGapMasks()
        {
            if(PendingGapMasks==null) return;
            var pool=ZoneManager.instance.m_blocks.m_buffer;
            using(var stream=new MemoryStream(PendingGapMasks,false))
            using(var reader=new BinaryReader(stream))
            {
                int header=reader.ReadInt32();
                bool strips=header==-2;
                int count=strips?reader.ReadInt32():header;
                if(count<0 || count>pool.Length) throw new InvalidDataException("Invalid saved zone-gap coverage.");
                for(int i=0;i<count;i++)
                {
                    ushort id=reader.ReadUInt16();
                    uint build=reader.ReadUInt32();
                    ushort road=reader.ReadUInt16();
                    ulong mask=reader.ReadUInt64();
                    if(id==0 || id>=pool.Length || !Created(pool[id]) || pool[id].m_buildIndex!=build ||
                        pool[id].m_segment!=road) throw new InvalidDataException("A repaired zoning block no longer matches its save.");
                    GapMasks.Add(id,mask);
                    if(strips && reader.ReadBoolean()) GapStrips.Add(id);
                    KeepGapCells(ref pool[id],id);
                }
                if(stream.Position!=stream.Length) throw new InvalidDataException("Unexpected saved zone-gap data.");
            }
            PendingGapMasks=null;
        }

        internal static byte[] SnapshotGapMasks()
        {
            if(GapMasks.Count==0) return null;
            var pool=ZoneManager.instance.m_blocks.m_buffer;
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream))
            {
                writer.Write(-2);
                writer.Write(GapMasks.Count);
                foreach(var entry in GapMasks)
                {
                    writer.Write(entry.Key);
                    writer.Write(pool[entry.Key].m_buildIndex);
                    writer.Write(pool[entry.Key].m_segment);
                    writer.Write(entry.Value);
                    writer.Write(GapStrips.Contains(entry.Key));
                }
                writer.Flush();
                return stream.ToArray();
            }
        }
    }

    public sealed class NagoyaZoneGapData : SerializableDataExtensionBase
    {
        private const string Key="sunwood.nagoya-zone-gap-mask-v1";
        public override void OnLoadData() { NagoyaWideZoning.PendingGapMasks=serializableDataManager.LoadData(Key); }
        public override void OnSaveData()
        {
            byte[] data=NagoyaWideZoning.SnapshotGapMasks();
            if(data!=null) serializableDataManager.SaveData(Key,data);
            else serializableDataManager.EraseData(Key);
        }
    }
}
