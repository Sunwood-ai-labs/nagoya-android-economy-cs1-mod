using ColossalFramework.Math;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaWideZoning
    {
        private static bool fullGrid;
        private static int GridSize() { return fullGrid ? 270 : 150; }
        private static int GridLast() { return GridSize() - 1; }
        private static float GridOrigin() { return GridSize() / 2f; }

        private static int GridCell(float coordinate)
        {
            return Mathf.Clamp((int)(coordinate / 64f + GridOrigin()),0,GridLast());
        }

        private static void ResizeSearchGrid()
        {
            if (fullGrid) return;
            var manager = ZoneManager.instance;
            var pool = manager.m_blocks.m_buffer;
            var expanded = new ushort[270 * 270];
            for (int i=1;i<pool.Length;i++)
            {
                if (!Created(pool[i])) continue;
                int x=Mathf.Clamp((int)(pool[i].m_position.x / 64f + 135f),0,269);
                int z=Mathf.Clamp((int)(pool[i].m_position.z / 64f + 135f),0,269);
                int cell=z*270+x;
                pool[i].m_nextGridBlock=expanded[cell];
                expanded[cell]=(ushort)i;
            }
            manager.m_zoneGrid=expanded;
            fullGrid=true;
        }

        private static bool OutsideZoningArea(GameAreaManager manager, Quad2 quad, ref ZoneBlock block)
        {
            if (!fullGrid || (Columns(ref block) != 8 && !IsFarBand(block))) return manager.QuadOutOfArea(quad);
            Vector2 min=quad.Min(),max=quad.Max();
            return min.x < -8640f || min.y < -8640f || max.x > 8640f || max.y > 8640f;
        }
    }
}

