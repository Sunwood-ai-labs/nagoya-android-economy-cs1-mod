using System;
using ColossalFramework.Math;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaWideZoning
    {
        [ThreadStatic]
        private static ushort rearSimulation;
        private static int nativeRearGrowth;

        private static Vector3 Cell(ref ZoneBlock b, int row, int column)
        {
            var across = new Vector3(Mathf.Cos(b.m_angle),0,Mathf.Sin(b.m_angle))*8f;
            var along = new Vector3(across.z,0,-across.x);
            return b.m_position + across*(column-3.5f)+along*(row-3.5f);
        }

        private static void ContinueNativeGrowth(ref ZoneBlock __instance, ushort __0)
        {
            if (opened && completedPass==4 && rearSimulation==0) ContinueFarBandGrowth(__0);
            if (!opened || completedPass != 4 || rearSimulation != 0 || __0 == 0 || __0 >= fifthSixth.Length ||
                Columns(ref __instance) != 8 || (fifthSixth[__0] | seventhEighth[__0]) == 0) return;
            var sim = SimulationManager.instance;
            if ((sim.m_currentFrameIndex / 256 + __0) % 3 != 0) return;
            ulong free = __instance.m_valid & ~(__instance.m_shared | __instance.m_occupied1 | __instance.m_occupied2) & RearBits;
            if ((free & 0x1010101010101010UL) == 0) return;
            ZoneBlock rear = __instance;
            rear.m_flags &= ~WideFlag;
            rear.m_position += new Vector3(Mathf.Cos(rear.m_angle),0,Mathf.Sin(rear.m_angle))*32f;
            rear.m_valid = free >> 4;
            rear.m_shared = 0;
            rear.m_occupied1 = 0;
            rear.m_occupied2 = 0;
            rear.m_zone1 = fifthSixth[__0];
            rear.m_zone2 = seventhEighth[__0];
            uint index = sim.m_currentBuildIndex;
            rearSimulation = __0;
            try
            {
                rear.SimulationStep(__0);
                if (sim.m_currentBuildIndex > index)
                {
                    nativeRearGrowth++;
                    __instance.CalculateBlock3(__0);
                }
            }
            finally { rearSimulation = 0; }
        }

        private static bool CollectRearGrowth(ushort __0, ushort __1, ref ZoneBlock __2,
            int[] __3, ItemClass.Zone __4, Vector2 __5, Vector2 __6, Vector2 __7)
        {
            if (rearSimulation == 0) return true;
            // Give vanilla spawning a frontage at column five of this owner.
            // The outer method retains its own demand, terrain, evacuation and prefab checks.
            if (rearSimulation != __0 || __0 != __1 || Columns(ref __2) != 8) return false;
            ulong free = __2.m_valid & ~(__2.m_shared | __2.m_occupied1 | __2.m_occupied2) & RearBits;
            for (int row=0;row<__2.RowCount;row++)
                for (int col=4;col<8;col++)
                {
                    if ((free & (1UL << (row*8+col)))==0 || GetColor(__1,col,row)!=__4) continue;
                    Vector3 pos=Cell(ref __2,row,col);
                    Vector2 offset=new Vector2(pos.x,pos.z)-__5;
                    int depth=Mathf.RoundToInt(Vector2.Dot(offset,__6)/64f);
                    int cross=Mathf.RoundToInt(Vector2.Dot(offset,__7)/64f);
                    if (depth>=0 && depth<4 && cross>=-6 && cross<=6) __3[cross+6] |= 1 << depth;
                }
            return false;
        }

        private static void PaintOfficialRear(ushort id, ref ZoneBlock b)
        {
            ulong free = b.m_valid & ~(b.m_shared | b.m_occupied1 | b.m_occupied2) & RearBits;
            if (free == 0) return;
            for (int row=0;row<b.RowCount;row++)
                for (int col=4;col<8;col++)
                {
                    if ((free & (1UL << (row*8+col)))==0 || GetColor(id,col,row)!=ItemClass.Zone.Unzoned) continue;
                    Vector3 pos=Cell(ref b,row,col);
                    ItemClass.Zone zone=NagoyaLandUse.SurveyedZone(pos.x,pos.z);
                    if (zone!=ItemClass.Zone.Unzoned && PutColor(id,col,row,zone)) b.m_flags |= 8u;
                }
        }
    }
}

