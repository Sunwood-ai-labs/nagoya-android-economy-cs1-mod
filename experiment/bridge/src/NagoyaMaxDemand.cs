using System;
using System.Reflection;
using ColossalFramework.Math;
using HarmonyLib;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static class NagoyaMaxDemand
    {
        internal const string SaveName="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-25";
        internal const string ContinuedSaveName="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-26";
        internal const string InfillSaveName="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-27";
        private const string GrowthCheckpoint="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-28";
        private const string GrowthFinal="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-29";
        private const string GapCheckpoint="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-30";
        private const string GapFinal="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-31";
        private const string GapStripFinal="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-32";
        private const string GapInfillFinal="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-33";
        private const string AsphaltFinal="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-34";
        private const string FinishedAsphalt="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-35";
        private const string MarkedAsphalt="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-36";
        private const string ZonedAsphalt="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-37";
        private const string JoinedAsphalt="Nagoya-PLATEAU17280-20261128-CoexistMaxDemand-38";
        private const string SourceName="Nagoya-PLATEAU17280-20261128-CoexistBuiltCrossing-24";
        private const string PatchId="sunwood.nagoya.max-demand";
        private const int Max=100;
        private const float CorridorHalfWidth=13f;
        private static readonly Vector2 Entry=new Vector2(1135.84f,-2027.50f);
        private static readonly Vector2 Exit=new Vector2(1240.67f,-2031.01f);
        private static readonly Vector2 Axis=(Exit-Entry).normalized;
        private static readonly Vector2 Across=new Vector2(-Axis.y,Axis.x);
        private static Harmony harmony;
        private static int protectedAttempts;
        private static int overlapAttempts;
        internal static bool Enabled { get { return harmony!=null; } }

        internal static bool IsCoCreationSave(string name)
        {
            return name==JoinedAsphalt || name==JoinedAsphalt+"-CoCreation";
        }

        internal static bool IsDemandSave(string name)
        {
            return name==SaveName||name==SaveName+"Check"||name==ContinuedSaveName||name==InfillSaveName||
                name==GrowthCheckpoint||name==GrowthFinal||name==GapCheckpoint||name==GapFinal||
                name==GapStripFinal||name==GapInfillFinal||name==AsphaltFinal||
                    name==FinishedAsphalt||name==MarkedAsphalt||name==ZonedAsphalt||IsCoCreationSave(name);
        }

        internal static bool InCrossing(Vector3 position, float footprint)
        {
            Vector2 offset=new Vector2(position.x,position.z)-Entry;
            float distance=Vector2.Dot(offset,Axis);
            return Mathf.Abs(Vector2.Dot(offset,Across))<CorridorHalfWidth+footprint &&
                distance>=-footprint && distance<=(Exit-Entry).magnitude+footprint;
        }

        internal static void Restore()
        {
            if (IsDemandSave(NagoyaMapJob.RequestedMap))
            {
                Enable();
                TopUp();
            }
        }

        internal static CommandResult Begin()
        {
            string map=NagoyaMapJob.RequestedMap;
            if (!NagoyaMapJob.CanEditNativeMap||!SimulationManager.instance.SimulationPaused||
                (map!=SourceName&&!IsDemandSave(map)))
                return CommandResult.Fail("Pause the intended Nagoya save before enabling maximum demand.");
            Enable();
            TopUp();
            return Status();
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(NagoyaMaxDemand).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static));
        }

        private static void Enable()
        {
            if (harmony!=null) return;
            var create=typeof(BuildingManager).GetMethod("CreateBuilding",new[]{
                typeof(ushort).MakeByRefType(),typeof(Randomizer).MakeByRefType(),typeof(BuildingInfo),
                typeof(Vector3),typeof(float),typeof(int),typeof(uint)});
            var step=typeof(ZoneManager).GetMethod("SimulationStepImpl",BindingFlags.Instance|BindingFlags.NonPublic);
            if(create==null||step==null)throw new MissingMethodException("Native zoning/building entry points changed.");
            harmony=new Harmony(PatchId);
            harmony.Patch(create,Hook("KeepCorridor"),null,null,null);
            harmony.Patch(step,null,Hook("TopUp"),null,null);
            harmony.Patch(typeof(ZoneBlock).GetMethod("SimulationStep"),Hook("TopUp"),null,null,null);
            protectedAttempts=0;
            overlapAttempts=0;
        }

        internal static void Stop()
        {
            if(harmony==null)return;
            harmony.UnpatchAll(PatchId);
            harmony=null;
            if(ZoneManager.exists)ZoneManager.instance.m_fullDemand=false;
        }

        private static void TopUp()
        {
            var z=ZoneManager.instance;
            if(NagoyaEconomyTrial.Enabled)
            {
                z.m_fullDemand=false;
                return;
            }
            z.m_fullDemand=true;
            z.m_actualResidentialDemand=z.m_actualCommercialDemand=z.m_actualWorkplaceDemand=Max;
            z.m_residentialDemand=z.m_commercialDemand=z.m_workplaceDemand=Max;
        }

        private static bool KeepCorridor(ref ushort __0,BuildingInfo __2,Vector3 __3,float __4,int __5,ref bool __result)
        {
            if (__2==null||!(__2.m_buildingAI is PrivateBuildingAI)||
                __3.x<1100f||__3.x>1280f||__3.z< -2140f||__3.z> -1815f)return true;
            Vector2 offset=new Vector2(__3.x,__3.z)-Entry;
            var depth=new Vector2(Mathf.Sin(__4),Mathf.Cos(__4));
            var width=new Vector2(depth.y,-depth.x);
            float halfWidth=4f*__2.GetWidth(),halfDepth=4f*__5;
            float reachAcross=Mathf.Abs(Vector2.Dot(width,Across))*halfWidth+
                              Mathf.Abs(Vector2.Dot(depth,Across))*halfDepth;
            float reachAlong=Mathf.Abs(Vector2.Dot(width,Axis))*halfWidth+
                             Mathf.Abs(Vector2.Dot(depth,Axis))*halfDepth;
            float distance=Vector2.Dot(offset,Axis);
            bool crosses=Mathf.Abs(Vector2.Dot(offset,Across))<reachAcross+CorridorHalfWidth &&
                         distance>=-reachAlong && distance<=(Exit-Entry).magnitude+reachAlong;
            if (crosses)
            {
                protectedAttempts++;
            }
            else
            {
                var center=new Vector2(__3.x,__3.z);
                Vector2 w=width*(halfWidth-.45f),d=depth*(halfDepth-.45f);
                var plot=new Quad2(center-w-d,center+w-d,center+w+d,center-w+d);
                if(!BuildingManager.instance.OverlapQuad(plot,__3.y-1f,__3.y+Mathf.Max(1f,__2.m_collisionHeight),
                    ItemClass.CollisionType.Terrain,ItemClass.Layer.Default,0,0,0))return true;
                overlapAttempts++;
            }
            __0=0;
            __result=false;
            return false;
        }

        internal static CommandResult Status()
        {
            var z=ZoneManager.instance;
            return CommandResult.FromJson("{\"ok\":true,\"enabled\":"+JsonUtil.Bool(harmony!=null)+
                ",\"fullDemand\":"+JsonUtil.Bool(z.m_fullDemand)+",\"residential\":"+z.m_actualResidentialDemand+
                ",\"commercial\":"+z.m_actualCommercialDemand+",\"workplace\":"+z.m_actualWorkplaceDemand+
                ",\"protectedAttempts\":"+protectedAttempts+",\"overlapAttempts\":"+overlapAttempts+"}");
        }

        internal static CommandResult RestoreCrossingZone()
        {
            if(!Enabled||!SimulationManager.instance.SimulationPaused)
                return CommandResult.Fail("Pause the maximum-demand layout.");
            return NagoyaWideZoning.RepairCrossingFarBand();
        }
    }
}
