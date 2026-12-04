using System;
using System.Reflection;
using System.Text;
using HarmonyLib;
using ICities;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaZonedAsphalt
    {
        private const string PatchId="sunwood.nagoya.zoned-asphalt";
        private static Harmony harmony;
        private static bool enabled;
        private static long rendered;
        private static bool joinGaps;
        private static long joined;
        internal static byte[] Pending;
        internal static bool Enabled { get { return enabled; } }
        internal static bool JoinGaps { get { return joinGaps; } }

        private static bool Allowed()
        {
            return NagoyaMapJob.CanEditNativeMap && NagoyaMaxDemand.IsDemandSave(NagoyaMapJob.RequestedMap);
        }

        internal static CommandResult Configure(string body)
        {
            if(!Allowed() || !SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause a verified Nagoya zoning save.");
            int first=(int)JsonUtil.GetNumber(body,"firstTile",0);
            int count=(int)JsonUtil.GetNumber(body,"tileCount",0);
            if(first<0 || count<0 || count>3 || first+count>81)
                return CommandResult.Fail("Refresh up to three terrain tiles per request.");
            string mode=JsonUtil.GetString(body,"mode","refresh");
            if(mode=="enable") Enable();
            else if(mode=="join")
            {
                Enable();
                joinGaps=true;
            }
            else if(mode!="refresh") return CommandResult.Fail("Choose enable or refresh.");
            if(!enabled) return CommandResult.Fail("Automatic asphalt is not enabled.");
            long previous=rendered;
            long beforeGaps=joined;
            int refreshed=0;
            for(int index=first;index<first+count;index++)
                if(NagoyaWideZoning.RefreshZoneTile(index,true)) refreshed++;
            return CommandResult.FromJson("{\"ok\":true,\"enabled\":true,\"tiles\":"+refreshed+
                ",\"surfaceSamples\":"+(rendered-previous)+",\"gapSamples\":"+(joined-beforeGaps)+"}");
        }

        private static void Enable()
        {
            if(harmony==null)
            {
                var patch=new Harmony(PatchId);
                var flags=BindingFlags.Static|BindingFlags.NonPublic;
                var signature=new[]{typeof(int),typeof(int),typeof(int),typeof(int),typeof(bool),typeof(bool),typeof(bool)};
                try
                {
                    patch.Patch(typeof(TerrainModify).GetMethod("UpdateArea",signature),
                        new HarmonyMethod(typeof(NagoyaZonedAsphalt).GetMethod("CombineTerrainLayers",flags)),null,null,null);
                    patch.Patch(typeof(TerrainManager).GetMethod("Managers_TerrainUpdated"),null,
                        new HarmonyMethod(typeof(NagoyaZonedAsphalt).GetMethod("DrawZonedAsphalt",flags)),null,null);
                }
                catch
                {
                    patch.UnpatchAll(PatchId);
                    throw;
                }
                harmony=patch;
            }
            enabled=true;
        }

        private static void CombineTerrainLayers(ref bool __5,ref bool __6)
        {
            if(enabled && (__5 || __6)) __5=__6=true;
        }

        private static bool IsZoned(byte raster)
        {
            switch((ItemClass.Zone)(raster&15))
            {
                case ItemClass.Zone.ResidentialLow:
                case ItemClass.Zone.ResidentialHigh:
                case ItemClass.Zone.CommercialLow:
                case ItemClass.Zone.CommercialHigh:
                case ItemClass.Zone.Industrial:
                case ItemClass.Zone.Office:
                    return true;
                default: return false;
            }
        }

        private static void DrawZonedAsphalt(TerrainArea surfaceArea,TerrainArea zoneArea)
        {
            if(!enabled) return;
            var terrain=TerrainManager.instance;
            if(!terrain.m_modifyingZones || !terrain.m_modifyingSurface) return;
            int widthZone=((zoneArea.m_maxX-zoneArea.m_minX)<<2)+1;
            int widthSurface=((surfaceArea.m_maxX-surfaceArea.m_minX)<<2)+1;
            if(widthZone<1||widthSurface<1) return;
            int left=Math.Max(zoneArea.m_minX,surfaceArea.m_minX)<<2;
            int right=Math.Min(zoneArea.m_maxX,surfaceArea.m_maxX)<<2;
            int bottom=Math.Max(zoneArea.m_minZ,surfaceArea.m_minZ)<<2;
            int top=Math.Min(zoneArea.m_maxZ,surfaceArea.m_maxZ)<<2;
            var raster=terrain.m_tempZones;
            var surface=terrain.m_tempSurface;
            for(int z=bottom;z<=top;z++)
            {
                int rowZone=(z-(zoneArea.m_minZ<<2))*widthZone-(zoneArea.m_minX<<2);
                int rowSurface=(z-(surfaceArea.m_minZ<<2))*widthSurface-(surfaceArea.m_minX<<2);
                for(int x=left;x<=right;x++)
                {
                    var cell=raster[rowZone+x];
                    if(!IsZoned(cell.m_zone)) continue;
                    float opacity=1f-Mathf.Sqrt(Mathf.Max(cell.m_minD2,0))*.25f;
                    int amount=Mathf.Clamp(Mathf.RoundToInt(opacity*255f),0,255);
                    if(amount==0) continue;
                    int index=rowSurface+x;
                    var result=surface[index];
                    if(result.m_clipped>0 || result.m_pavementA>=amount) continue;
                    Vector3 point=new Vector3(x*4-8638,0,z*4-8638);
                    float water=terrain.WaterLevel(new Vector2(point.x,point.z));
                    if(water>0 && water>terrain.SampleDetailHeightSmooth(point)+.4f) continue;
                    result.m_pavementA=(byte)amount;
                    surface[index]=result;
                    rendered++;
                }
            }
            if(joinGaps) JoinAsphaltGaps(terrain,surfaceArea,zoneArea,left,bottom,right,top,widthSurface,widthZone);
        }

        internal static CommandResult Read(string body)
        {
            var rows=JsonUtil.GetObjectArray(body,"points");
            if(rows.Count>128) return CommandResult.Fail("Read at most 128 terrain samples at once.");
            var terrain=TerrainManager.instance;
            var result=new StringBuilder("{\"ok\":true,\"enabled\":"+JsonUtil.Bool(enabled)+
                ",\"joinGaps\":"+JsonUtil.Bool(joinGaps)+",\"points\":[");
            foreach(string row in rows)
            {
                float x=JsonUtil.GetNumber(row,"x",float.NaN),z=JsonUtil.GetNumber(row,"z",float.NaN);
                if(!(x>-8640&&x<8640&&z>-8640&&z<8640))
                    return CommandResult.Fail("Sample terrain coordinates inside the map.");
                int ix=Mathf.Clamp(Mathf.RoundToInt((x+8638)/4),0,4319);
                int iz=Mathf.Clamp(Mathf.RoundToInt((z+8638)/4),0,4319);
                if(result[result.Length-1]!='[') result.Append(',');
                var cell=terrain.GetSurfaceCell(ix,iz);
                returnPoint(result,x,z,cell,terrain.GetZoneCell(ix,iz).m_zone);
            }
            return CommandResult.FromJson(result.Append("]}").ToString());
        }

        private static void returnPoint(StringBuilder output,float x,float z,TerrainManager.SurfaceCell cell,byte zone)
        {
            output.Append("{\"x\":").Append(JsonUtil.Number(x)).Append(",\"z\":").Append(JsonUtil.Number(z))
                .Append(",\"asphalt\":").Append(cell.m_pavementA).Append(",\"pavingB\":")
                .Append(cell.m_pavementB).Append(",\"zone\":").Append(zone&15).Append('}');
        }

        internal static void Restore()
        {
            if(Pending==null) return;
            if(Pending.Length!=1 || Pending[0]<1 || Pending[0]>2)
                throw new InvalidOperationException("Invalid automatic asphalt save flag.");
            joinGaps=Pending[0]==2;
            Pending=null;
            Enable();
        }

        internal static void Release()
        {
            if(harmony!=null) harmony.UnpatchAll(PatchId);
            harmony=null;
            Pending=null;
            enabled=false;
            rendered=0;
            joined=0;
            joinGaps=false;
        }
    }

    public sealed class NagoyaZonedAsphaltData : SerializableDataExtensionBase
    {
        private const string Key="sunwood.nagoya-zoned-asphalt-v1";
        public override void OnLoadData() { NagoyaZonedAsphalt.Pending=serializableDataManager.LoadData(Key); }
        public override void OnSaveData()
        {
            if(NagoyaZonedAsphalt.Enabled) serializableDataManager.SaveData(Key,new byte[]{NagoyaZonedAsphalt.JoinGaps?(byte)2:(byte)1});
            else serializableDataManager.EraseData(Key);
        }
    }
}
