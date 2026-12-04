using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using ColossalFramework.Math;
using HarmonyLib;
using ICities;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaAsphaltSeams
    {
        private const string PatchId="sunwood.nagoya.terrain-asphalt-seams";
        private const int Origin=8640;
        private const int Spacing=4;
        private const int Grid=4320;
        private static readonly HashSet<int> active=new HashSet<int>();
        private static Harmony harmony;
        internal static byte[] Pending;

        private static bool InDistrict(float x,float z)
        {
            return x>=1118 && x<=1238 && z>=-2090 && z<=-1850;
        }

        private static int Index(int x,int z) { return ((z+Origin)/Spacing)*Grid+(x+Origin)/Spacing; }

        private static Vector3 Position(int index)
        {
            return new Vector3(index%Grid*Spacing-Origin+2,0,index/Grid*Spacing-Origin+2);
        }

        private static string GroundIssue(Vector3 point)
        {
            const float half=1.94f;
            var terrain=TerrainManager.instance;
            float y=terrain.SampleDetailHeightSmooth(point);
            if (terrain.WaterLevel(new Vector2(point.x,point.z))>y+.4f) return "water";
            var q=new Quad2(new Vector2(point.x-half,point.z-half),new Vector2(point.x+half,point.z-half),
                new Vector2(point.x+half,point.z+half),new Vector2(point.x-half,point.z+half));
            foreach(var c in new[]{q.a,q.b,q.c,q.d})
                if(Mathf.Abs(terrain.SampleDetailHeightSmooth(new Vector3(c.x,y,c.y))-y)>.8f) return "slope";
            if (NetManager.instance.OverlapQuad(q,y-1,y+3,ItemClass.CollisionType.Terrain,ItemClass.Layer.Default,0,0,0))
                return "road";
            if (BuildingManager.instance.OverlapQuad(q,y-1,y+3,ItemClass.CollisionType.Terrain,ItemClass.Layer.Default,0,0,0))
                return "building";
            return null;
        }

        internal static CommandResult Apply(string body)
        {
            string map=NagoyaMapJob.RequestedMap;
            if (!NagoyaMapJob.CanEditNativeMap || !SimulationManager.instance.SimulationPaused ||
                !NagoyaMaxDemand.IsDemandSave(map))
                return CommandResult.Fail("Pause the verified Nagoya zoning save before updating its surfaces.");
            var rows=JsonUtil.GetObjectArray(body,"cells");
            if(rows.Count>256) return CommandResult.Fail("The district paving plan exceeds 256 terrain cells.");
            bool dry=JsonUtil.GetBool(body,"dryRun",true);
            var accepted=new HashSet<int>();
            var rejected=new StringBuilder();
            var terrain=TerrainManager.instance;
            foreach(string row in rows)
            {
                float x=JsonUtil.GetNumber(row,"x",float.NaN);
                float z=JsonUtil.GetNumber(row,"z",float.NaN);
                if(!InDistrict(x,z) || x!=Mathf.Round(x) || z!=Mathf.Round(z) ||
                    ((int)x+Origin-2)%Spacing!=0 || ((int)z+Origin-2)%Spacing!=0)
                    return CommandResult.Fail("Paving points must be native terrain-cell centers inside the district.");
                int index=Index((int)x,(int)z);
                string reason=GroundIssue(Position(index));
                var surface=terrain.GetSurfaceCell(index%Grid,index/Grid);
                if(reason==null && !active.Contains(index) && (surface.m_pavementA>160 || surface.m_pavementB>160))
                    reason="already paved";
                if(reason!=null)
                {
                    if(rejected.Length>0) rejected.Append(',');
                    rejected.Append("{\"x\":").Append(x).Append(",\"z\":").Append(z)
                        .Append(",\"reason\":\"").Append(reason).Append("\"}");
                }
                else accepted.Add(index);
            }
            if (!dry)
            {
                Install();
                var update=new HashSet<int>(active);
                update.UnionWith(accepted);
                active.Clear();
                active.UnionWith(accepted);
                Update(update);
            }
            return CommandResult.FromJson("{\"ok\":true,\"dryRun\":"+JsonUtil.Bool(dry)+",\"accepted\":"+
                JsonCells(accepted)+",\"rejected\":["+rejected+"]}");
        }

        private static string JsonCells(IEnumerable<int> values)
        {
            var terrain=TerrainManager.instance;
            var output=new StringBuilder("[");
            var list=new List<int>(values);
            list.Sort();
            foreach(int i in list)
            {
                if(output.Length>1) output.Append(',');
                var point=Position(i);
                var cell=terrain.GetSurfaceCell(i%Grid,i/Grid);
                output.Append("{\"x\":").Append((int)point.x).Append(",\"z\":").Append((int)point.z)
                    .Append(",\"pavement\":").Append(cell.m_pavementA)
                    .Append(",\"height\":").Append(JsonUtil.Number(terrain.SampleDetailHeightSmooth(point))).Append('}');
            }
            return output.Append(']').ToString();
        }

        private static void Install()
        {
            if(harmony!=null) return;
            var patch=new Harmony(PatchId);
            patch.Patch(typeof(TerrainManager).GetMethod("Managers_TerrainUpdated"),null,
                new HarmonyMethod(typeof(NagoyaAsphaltSeams).GetMethod("ApplyTerrainLayer",
                    BindingFlags.Static|BindingFlags.NonPublic)),null,null);
            harmony=patch;
        }

        private static void ApplyTerrainLayer(TerrainArea surfaceArea)
        {
            var t=TerrainManager.instance;
            if (active.Count==0 || !t.m_modifyingSurface ||
                surfaceArea.m_minX>surfaceArea.m_maxX || surfaceArea.m_minZ>surfaceArea.m_maxZ) return;
            // Same indices and PavementA channel as TerrainModify.ApplyQuad for native ground roads.
            int startX=surfaceArea.m_minX<<2,startZ=surfaceArea.m_minZ<<2;
            int width=((surfaceArea.m_maxX-surfaceArea.m_minX)<<2)+1;
            foreach(int key in active)
            {
                int x=key%Grid,z=key/Grid;
                if(x<startX || z<startZ || x>(surfaceArea.m_maxX<<2) || z>(surfaceArea.m_maxZ<<2)) continue;
                int index=(z-startZ)*width+x-startX;
                var cell=t.m_tempSurface[index];
                if(cell.m_clipped>0 || cell.m_pavementB>160) continue;
                cell.m_pavementA=255;
                t.m_tempSurface[index]=cell;
            }
        }

        private static void Update(IEnumerable<int> values)
        {
            bool any=false;
            float minX=Single.MaxValue,minZ=Single.MaxValue,maxX=Single.MinValue,maxZ=Single.MinValue;
            foreach(int key in values)
            {
                any=true;
                Vector3 p=Position(key);
                minX=Mathf.Min(minX,p.x); minZ=Mathf.Min(minZ,p.z);
                maxX=Mathf.Max(maxX,p.x); maxZ=Mathf.Max(maxZ,p.z);
            }
            if(any) TerrainModify.UpdateArea(minX-4,minZ-4,maxX+4,maxZ+4,false,true,false);
        }

        internal static CommandResult State()
        {
            return CommandResult.FromJson("{\"ok\":true,\"surface\":\"PavementA\",\"cells\":"+JsonCells(active)+"}");
        }

        internal static byte[] Snapshot()
        {
            if(active.Count==0) return null;
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream))
            {
                writer.Write(1);
                writer.Write(active.Count);
                foreach(int value in active) writer.Write(value);
                writer.Flush();
                return stream.ToArray();
            }
        }

        internal static void Restore()
        {
            if(Pending==null) return;
            using(var stream=new MemoryStream(Pending,false))
            using(var reader=new BinaryReader(stream))
            {
                int version=reader.ReadInt32(),count=reader.ReadInt32();
                if(version!=1 || count<1 || count>256 || stream.Length!=8+count*4)
                    throw new InvalidDataException("Invalid Nagoya asphalt surface record.");
                for(int i=0;i<count;i++)
                {
                    int key=reader.ReadInt32();
                    Vector3 point=Position(key);
                    if(!InDistrict(point.x,point.z) || !active.Add(key))
                        throw new InvalidDataException("Invalid or duplicate Nagoya asphalt surface cell.");
                }
            }
            Pending=null;
            Install();
            Update(active);
        }

        internal static void Release()
        {
            if(harmony!=null) harmony.UnpatchAll(PatchId);
            harmony=null;
            Pending=null;
            active.Clear();
        }
    }

    public sealed class NagoyaAsphaltSeamsData : SerializableDataExtensionBase
    {
        private const string Key="sunwood.nagoya-asphalt-seams-v1";
        public override void OnLoadData() { NagoyaAsphaltSeams.Pending=serializableDataManager.LoadData(Key); }
        public override void OnSaveData()
        {
            byte[] data=NagoyaAsphaltSeams.Snapshot();
            if(data!=null) serializableDataManager.SaveData(Key,data);
            else serializableDataManager.EraseData(Key);
        }
    }
}
