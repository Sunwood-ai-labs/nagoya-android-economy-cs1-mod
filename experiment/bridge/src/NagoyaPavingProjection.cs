using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaPavingProjection
    {
        internal static CommandResult Read(string body)
        {
            if(!NagoyaMapJob.CanEditNativeMap || Camera.main==null)
                return CommandResult.Fail("The verified map camera is unavailable.");
            var pixels=JsonUtil.GetObjectArray(body,"pixels");
            var sites=JsonUtil.GetObjectArray(body,"sites");
            if(pixels.Count+sites.Count>256) return CommandResult.Fail("Too many projection points.");
            var camera=Camera.main;
            var terrain=TerrainManager.instance;
            var result=new StringBuilder("{\"ok\":true,\"ground\":[");
            foreach(string row in pixels)
            {
                float u=JsonUtil.GetNumber(row,"u",-1);
                float v=JsonUtil.GetNumber(row,"v",-1);
                if(u<0 || u>1 || v<0 || v>1)
                    return CommandResult.Fail("Use normalized screenshot coordinates.");
                Ray ray=camera.ViewportPointToRay(new Vector3(u,1-v,0));
                Vector3 site;
                if(!HitGround(ray,terrain,out site)) return CommandResult.Fail("The camera ray did not reach terrain.");
                if(result[result.Length-1]!='[') result.Append(',');
                result.Append("{\"x\":").Append(JsonUtil.Number(site.x)).Append(",\"y\":")
                    .Append(JsonUtil.Number(site.y)).Append(",\"z\":").Append(JsonUtil.Number(site.z))
                    .Append(",\"raw\":").Append(JsonUtil.Number(terrain.SampleRawHeightSmooth(site)))
                    .Append(",\"rawWithWater\":").Append(JsonUtil.Number(terrain.SampleRawHeightSmoothWithWater(site,false,0)))
                    .Append(",\"water\":").Append(JsonUtil.Number(terrain.WaterLevel(new Vector2(site.x,site.z)))).Append('}');
            }
            result.Append("],\"pixels\":[");
            foreach(string row in sites)
            {
                float x=JsonUtil.GetNumber(row,"x",float.NaN);
                float z=JsonUtil.GetNumber(row,"z",float.NaN);
                if(float.IsNaN(x) || float.IsNaN(z) || Mathf.Abs(x)>8640 || Mathf.Abs(z)>8640)
                    return CommandResult.Fail("Use finite ground coordinates.");
                Vector3 site=new Vector3(x,0,z);
                site.y=terrain.SampleDetailHeightSmooth(site);
                Vector3 point=camera.WorldToViewportPoint(site);
                if(result[result.Length-1]!='[') result.Append(',');
                result.Append("{\"u\":").Append(JsonUtil.Number(point.x)).Append(",\"v\":")
                    .Append(JsonUtil.Number(1-point.y)).Append('}');
            }
            return CommandResult.FromJson(result.Append("]}").ToString());
        }

        private static bool HitGround(Ray ray,TerrainManager terrain,out Vector3 hit)
        {
            hit=Vector3.zero;
            for(int t=2;t<=1200;t+=2)
            {
                var p=ray.GetPoint(t);
                if(p.y>terrain.SampleDetailHeightSmooth(p)) continue;
                float a=t-2,b=t;
                for(int i=0;i<13;i++)
                {
                    float mid=(a+b)*.5f;
                    p=ray.GetPoint(mid);
                    if(p.y>terrain.SampleDetailHeightSmooth(p)) a=mid;
                    else b=mid;
                }
                hit=ray.GetPoint((a+b)*.5f);
                return true;
            }
            return false;
        }
    }
}
