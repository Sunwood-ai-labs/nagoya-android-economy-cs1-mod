using System;
using ColossalFramework.Math;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaZonedAsphalt
    {
        private const int MaximumSteps=7;
        private static readonly int[] directionsX={1,0,1,1};
        private static readonly int[] directionsZ={0,1,1,-1};

        private static void JoinAsphaltGaps(TerrainManager terrain,TerrainArea surfaceArea,TerrainArea zoneArea,
            int left,int bottom,int right,int top,int surfaceWidth,int zoneWidth)
        {
            int width=right-left+1,height=top-bottom+1;
            if(width<3||height<3) return;
            var mask=new byte[width*height];
            int surfaceOffset=(bottom-(surfaceArea.m_minZ<<2))*surfaceWidth+left-(surfaceArea.m_minX<<2);
            int zoneOffset=(bottom-(zoneArea.m_minZ<<2))*zoneWidth+left-(zoneArea.m_minX<<2);
            var zones=terrain.m_tempZones;
            var surface=terrain.m_tempSurface;
            bool foundZone=false;
            for(int z=0;z<height;z++)
                for(int x=0;x<width;x++)
                {
                    var ground=surface[surfaceOffset+z*surfaceWidth+x];
                    if(ground.m_pavementA<160 && ground.m_pavementB<160) continue;
                    bool zoned=IsZoned(zones[zoneOffset+z*zoneWidth+x].m_zone);
                    mask[z*width+x]=zoned?(byte)2:(byte)1;
                    foundZone|=zoned;
                }
            if(!foundZone) return;
            ProjectRoadDecks(terrain,mask,left,bottom,width,height);
            for(int z=0;z<height;z++)
                for(int x=0;x<width;x++)
                {
                    int key=z*width+x;
                    if(mask[key]==1||mask[key]==2) continue;
                    int index=surfaceOffset+z*surfaceWidth+x;
                    var ground=surface[index];
                    if(ground.m_clipped>0||ground.m_field>100||ground.m_pavementA==255) continue;
                    var zone=zones[zoneOffset+z*zoneWidth+x];
                    if(mask[key]!=3 && !IsZoned(zone.m_zone) && zone.m_minD2<=.01f) continue;
                    if(!BoundedByPaving(mask,x,z,width,height)) continue;
                    Vector3 point=new Vector3((x+left)*4-8638,0,(z+bottom)*4-8638);
                    float water=terrain.WaterLevel(new Vector2(point.x,point.z));
                    if(water>0 && water>terrain.SampleDetailHeightSmooth(point)+.4f) continue;
                    ground.m_pavementA=255;
                    surface[index]=ground;
                    joined++;
                }
        }

        private static bool BoundedByPaving(byte[] mask,int x,int z,int width,int height)
        {
            bool underRoad=mask[z*width+x]==3;
            for(int d=0;d<directionsX.Length;d++)
            {
                int dx=directionsX[d],dz=directionsZ[d],a,b;
                int limit=d<2?MaximumSteps:5;
                if(underRoad &&
                    (HasZonedPaving(mask,x,z,dx,dz,width,height,limit) ||
                     HasZonedPaving(mask,x,z,-dx,-dz,width,height,limit))) return true;
                byte first=Seek(mask,x,z,dx,dz,width,height,limit,out a);
                byte second=Seek(mask,x,z,-dx,-dz,width,height,limit,out b);
                if(first==0||second==0) continue;
                if(a+b<=limit && (first==2||second==2)) return true;
            }
            return false;
        }

        private static bool HasZonedPaving(byte[] mask,int x,int z,int dx,int dz,int width,int height,int limit)
        {
            for(int i=0;i<limit;i++)
            {
                x+=dx; z+=dz;
                if(x<0||x>=width||z<0||z>=height) return false;
                if(mask[z*width+x]==2) return true;
            }
            return false;
        }

        private static byte Seek(byte[] mask,int x,int z,int dx,int dz,int width,int height,int limit,out int distance)
        {
            for(distance=1;distance<limit;distance++)
            {
                x+=dx;z+=dz;
                if(x<0||x>=width||z<0||z>=height) return 0;
                byte value=mask[z*width+x];
                if(value!=0) return value;
            }
            return 0;
        }

        private static void ProjectRoadDecks(TerrainManager terrain,byte[] mask,int left,int bottom,int width,int height)
        {
            var net=NetManager.instance;
            float startX=left*4-8638,startZ=bottom*4-8638;
            int minX=GridIndex(startX-110),minZ=GridIndex(startZ-110);
            int maxX=GridIndex(startX+4*(width-1)+110),maxZ=GridIndex(startZ+4*(height-1)+110);
            for(int z=minZ;z<=maxZ;z++)
                for(int x=minX;x<=maxX;x++)
                {
                    ushort id=net.m_segmentGrid[z*270+x];
                    for(int visited=0;id!=0&&visited<36864;visited++)
                    {
                        var road=net.m_segments.m_buffer[id];
                        id=road.m_nextGridSegment;
                        if((road.m_flags&NetSegment.Flags.Created)==0||road.Info==null||
                            road.Info.m_class.m_service!=ItemClass.Service.Road) continue;
                        float elevation=road.m_middlePosition.y-terrain.SampleDetailHeightSmooth(road.m_middlePosition);
                        if(elevation<3||elevation>30) continue;
                        var curve=new Bezier3();
                        curve.a=net.m_nodes.m_buffer[road.m_startNode].m_position;
                        curve.d=net.m_nodes.m_buffer[road.m_endNode].m_position;
                        NetSegment.CalculateMiddlePoints(curve.a,road.m_startDirection,curve.d,road.m_endDirection,
                            true,true,out curve.b,out curve.c);
                        int steps=Mathf.Clamp(Mathf.CeilToInt((Vector3.Distance(curve.a,curve.b)+
                            Vector3.Distance(curve.b,curve.c)+Vector3.Distance(curve.c,curve.d))/3f),1,180);
                        float half=road.Info.m_halfWidth+2f;
                        for(int i=0;i<=steps;i++)
                        {
                            var point=curve.Position(i/(float)steps);
                            int firstX=Mathf.Max(0,Mathf.CeilToInt((point.x-half-startX)/4f));
                            int lastX=Mathf.Min(width-1,Mathf.FloorToInt((point.x+half-startX)/4f));
                            int firstZ=Mathf.Max(0,Mathf.CeilToInt((point.z-half-startZ)/4f));
                            int lastZ=Mathf.Min(height-1,Mathf.FloorToInt((point.z+half-startZ)/4f));
                            for(int row=firstZ;row<=lastZ;row++)
                                for(int col=firstX;col<=lastX;col++)
                                {
                                    float dx=startX+col*4-point.x,dz=startZ+row*4-point.z;
                                    int key=row*width+col;
                                    if(mask[key]==0 && dx*dx+dz*dz<=half*half) mask[key]=3;
                                }
                        }
                    }
                }
        }

        private static int GridIndex(float value) { return Mathf.Clamp(Mathf.FloorToInt(value/64f+135),0,269); }
    }
}
