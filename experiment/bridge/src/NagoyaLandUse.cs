using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaLandUse
    {
        private const int Size=2160;
        private static readonly ItemClass.Zone[] Zones={ItemClass.Zone.Unzoned,ItemClass.Zone.ResidentialLow,
            ItemClass.Zone.ResidentialHigh,ItemClass.Zone.CommercialLow,ItemClass.Zone.CommercialHigh,
            ItemClass.Zone.Industrial,ItemClass.Zone.Office};
        private static byte[] grid;

        private static bool LoadGrid()
        {
            if(grid!=null) return true;
            string path=DataPath.At(@"road-plan-width9m-v1\full-map-real-scale-20261126\2026-11-27-coexist-operations\data\official\zoning-grid-8m.bin");
            if(!File.Exists(path)||new FileInfo(path).Length!=Size*Size) return false;
            grid=File.ReadAllBytes(path);
            return true;
        }

        private static Vector2 Across(ZoneBlock block)
        {
            return new Vector2(Mathf.Cos(block.m_angle),Mathf.Sin(block.m_angle))*8f;
        }

        private static Vector2 Cell(ZoneBlock b,Vector2 across,int row,int column)
        {
            return new Vector2(b.m_position.x,b.m_position.z)+across*(column-3.5f)+new Vector2(across.y,-across.x)*(row-3.5f);
        }

        private static byte LandUse(Vector2 p)
        {
            int x=Mathf.FloorToInt((p.x+8640f)/8f),z=Mathf.FloorToInt((p.y+8640f)/8f);
            return x<0||z<0||x>=Size||z>=Size?(byte)0:grid[z*Size+x];
        }

        internal static bool HasSurvey() { return LoadGrid(); }

        internal static ItemClass.Zone SurveyedZone(float x,float z)
        {
            byte value=LandUse(new Vector2(x,z));
            return value<Zones.Length?Zones[value]:ItemClass.Zone.Unzoned;
        }

        private static ushort[] Blocks(NetSegment s)
        {
            return new[]{s.m_blockStartLeft,s.m_blockStartRight,s.m_blockEndLeft,s.m_blockEndRight};
        }

        internal static CommandResult Apply(string body)
        {
            if(!NagoyaMapJob.CanEditNativeMap||!SimulationManager.instance.SimulationPaused||!LoadGrid())
                return CommandResult.Fail("Pause the verified Nagoya map and install the official land-use grid.");
            var scope=new HashSet<ushort>();
            var paths=JsonUtil.GetObjectArray(body,"segments");
            var read=NetManager.instance.m_segments.m_buffer;
            if(paths.Count>100) return CommandResult.Fail("Too many specified frontages.");
            foreach(string s in paths)
            {
                int id=(int)JsonUtil.GetNumber(s,"id",0);
                if(id<1||id>=read.Length||read[id].Info==null||(read[id].m_flags&NetSegment.Flags.Created)==0)
                    return CommandResult.Fail("Road frontage is missing.");
                foreach(ushort block in Blocks(read[id]))
                    if(block!=0)scope.Add(block);
            }
            if(paths.Count>0&&scope.Count==0) return CommandResult.Fail("The specified roads have no native zoning blocks.");
            int tile=(int)JsonUtil.GetNumber(body,"sector",-1);
            if(paths.Count==0&&(tile<0||tile>=36))return CommandResult.Fail("Specify one survey sector from 0 through 35.");
            float left=-8640f+(tile%6)*2880,top=-8640f+(tile/6)*2880;
            bool dry=JsonUtil.GetBool(body,"dryRun",true);
            var count=new int[Zones.Length];
            int touched=0, protectedCount=0;
            var manager=ZoneManager.instance;
            var blocks=manager.m_blocks.m_buffer;
            for(int i=1;i<blocks.Length;i++)
            {
                ZoneBlock b=blocks[i];
                if((b.m_flags&ZoneBlock.FLAG_CREATED)==0)continue;
                if(paths.Count>0 ? !scope.Contains((ushort)i) :
                   b.m_position.x<left-50||b.m_position.x>left+2930||b.m_position.z<top-50||b.m_position.z>top+2930)continue;
                bool changed=false;
                Vector2 axis=Across(b);
                ulong allowed=b.m_valid & ~(b.m_shared|b.m_occupied1|b.m_occupied2);
                for(int row=0;row<b.RowCount&&row<8;row++)
                    for(int col=0;col<4;col++)
                    {
                        if((allowed&(1UL<<(row*8+col)))==0 || b.GetZone(col,row)!=ItemClass.Zone.Unzoned)continue;
                        var p=Cell(b,axis,row,col);
                        if(paths.Count==0 && (p.x<left||p.x>=left+2880||p.y<top||p.y>=top+2880))continue;
                        byte value=LandUse(p);
                        if(value==0||value>=Zones.Length){protectedCount++;continue;}
                        if(dry||blocks[i].SetZone(col,row,Zones[value]))
                        {
                            changed=true;
                            count[value]++;
                        }
                    }
                if(!changed)continue;
                touched++;
                if(!dry) blocks[i].RefreshZoning((ushort)i);
            }
            var json=new StringBuilder("{\"ok\":true,\"dryRun\":").Append(JsonUtil.Bool(dry))
                .Append(",\"sector\":").Append(tile).Append(",\"blocks\":").Append(touched)
                .Append(",\"skippedMaskZero\":").Append(protectedCount).Append(",\"zones\":{");
            for(int i=1;i<Zones.Length;i++)
            {
                if(i>1)json.Append(',');
                json.Append('"').Append(Zones[i]).Append("\":").Append(count[i]);
            }
            return CommandResult.FromJson(json.Append("}}").ToString());
        }

        private sealed class Donor
        {
            internal ushort Owner, Block;
            internal int Link;
        }

        internal static CommandResult Reclaim(string body)
        {
            if(!NagoyaMapJob.CanEditNativeMap||!SimulationManager.instance.SimulationPaused||!LoadGrid())
                return CommandResult.Fail("Pause the verified Nagoya map and install the official land-use grid.");
            int max=(int)JsonUtil.GetNumber(body,"count",0);
            bool dry=JsonUtil.GetBool(body,"dryRun",true);
            if(max<1||max>100)return CommandResult.Fail("Select one to one hundred unused zoning blocks.");
            var zm=ZoneManager.instance;
            var pool=zm.m_blocks.m_buffer;
            var roads=NetManager.instance.m_segments.m_buffer;
            var owners=new Dictionary<ushort,Donor>();
            var shared=new HashSet<ushort>();
            for(int i=1;i<roads.Length;i++)
            {
                NetSegment s=roads[i];
                if((s.m_flags&NetSegment.Flags.Created)==0 || s.Info==null)continue;
                ushort[] ids=Blocks(s);
                for(int k=0;k<ids.Length;k++)
                {
                    ushort id=ids[k];
                    if(id==0)continue;
                    if(owners.ContainsKey(id))shared.Add(id);
                    else owners.Add(id,new Donor{Owner=(ushort)i,Block=id,Link=k});
                }
            }
            var found=new List<Donor>();
            for(int pass=0;pass<2 && found.Count<max;pass++)
                for(int i=1;i<pool.Length && found.Count<max;i++)
                {
                    ushort id=(ushort)i;
                    ZoneBlock b=pool[i];
                    if((b.m_flags&ZoneBlock.FLAG_CREATED)==0 || (b.m_occupied1|b.m_occupied2|b.m_shared)!=0 || shared.Contains(id))continue;
                    Donor road;
                    bool hasOwner=owners.TryGetValue(id,out road);
                    if((pass==0&&hasOwner)||(pass==1&&!hasOwner))continue;
                    if(hasOwner && (roads[road.Owner].Info.m_class.m_service!=ItemClass.Service.Road ||
                        Mathf.Max(Mathf.Abs(b.m_position.x),Mathf.Abs(b.m_position.z))<4300f))continue;
                    var axis=Across(b);
                    bool preserve=false;
                    for(int row=0;row<b.RowCount&&row<8&&!preserve;row++)
                        for(int col=0;col<4;col++)
                            if(b.GetZone(col,row)!=ItemClass.Zone.Unzoned || LandUse(Cell(b,axis,row,col))!=0)
                            {preserve=true;break;}
                    if(!preserve)found.Add(hasOwner?road:new Donor{Block=id});
                }
            if(found.Count!=max)
                return CommandResult.Fail("Located "+found.Count+" eligible off-plan empty blocks; requested "+max+".");
            var result=new StringBuilder("{\"ok\":true,\"dryRun\":").Append(JsonUtil.Bool(dry)).Append(",\"released\":[");
            foreach(Donor v in found)
            {
                if(result[result.Length-1]!='[')result.Append(',');
                Vector3 p=pool[v.Block].m_position;
                result.Append("{\"id\":").Append(v.Block).Append(",\"owner\":").Append(v.Owner)
                    .Append(",\"x\":").Append(JsonUtil.Number(p.x)).Append(",\"z\":").Append(JsonUtil.Number(p.z)).Append('}');
                if(dry)continue;
                if(v.Owner!=0)
                {
                    switch(v.Link)
                    {
                        case 0: roads[v.Owner].m_blockStartLeft=0;break;
                        case 1: roads[v.Owner].m_blockStartRight=0;break;
                        case 2: roads[v.Owner].m_blockEndLeft=0;break;
                        case 3: roads[v.Owner].m_blockEndRight=0;break;
                    }
                }
                zm.ReleaseBlock(v.Block);
            }
            return CommandResult.FromJson(result.Append("]}").ToString());
        }

        internal static CommandResult Frontage(string body)
        {
            var segments=NetManager.instance.m_segments.m_buffer;
            var blocks=ZoneManager.instance.m_blocks.m_buffer;
            var list=JsonUtil.GetObjectArray(body,"segments");
            if(list.Count<1||list.Count>100)return CommandResult.Fail("Select the new native frontages.");
            var seen=new HashSet<ushort>();
            var json=new StringBuilder("{\"ok\":true,\"cells\":[");
            foreach(string s in list)
            {
                int id=(int)JsonUtil.GetNumber(s,"id",0);
                if(id<1||id>=segments.Length||(segments[id].m_flags&NetSegment.Flags.Created)==0)
                    return CommandResult.Fail("A surveyed street changed.");
                foreach(ushort block in Blocks(segments[id]))
                {
                    if(block==0||!seen.Add(block))continue;
                    var b=blocks[block];
                    if((b.m_flags&ZoneBlock.FLAG_CREATED)==0)continue;
                    var axis=Across(b);
                    for(int row=0;row<b.RowCount&&row<8;row++)
                        for(int col=0;col<4;col++)
                        {
                            ulong bit=1UL<<(row*8+col);
                            if((b.m_valid&~b.m_shared&bit)==0)continue;
                            var p=Cell(b,axis,row,col);
                            if(json[json.Length-1]!='[')json.Append(',');
                            json.Append("{\"segment\":").Append(id)
                                .Append(",\"x\":").Append(JsonUtil.Number(p.x)).Append(",\"z\":").Append(JsonUtil.Number(p.y))
                                .Append(",\"zone\":\"").Append(b.GetZone(col,row).ToString())
                                .Append("\",\"occupied\":").Append(JsonUtil.Bool(((b.m_occupied1|b.m_occupied2)&bit)!=0)).Append('}');
                        }
                }
            }
            return CommandResult.FromJson(json.Append("]}").ToString());
        }
    }
}

