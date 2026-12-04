namespace SkylinesAgentBridge
{
    internal static partial class NagoyaWideZoning
    {
        private static void AddGeometryPatches()
        {
            Add(typeof(ZoneBlock), "OverlapQuad", 1,
                new Change(160,"ldc.i4.4","",0,"Columns"));
            Add(typeof(ZoneBlock), "CalculateBlock1", 1,
                new Change(46,"ldc.r4","0",0,"Far"),
                new Change(57,"ldc.r4","0",0,"Far"),
                new Change(288,"ldc.i4.4","",0,"Columns"));
            Add(typeof(ZoneBlock), "CalculateImplementation2", 8,
                new Change(95,"ldc.r4","0",2,"Far"),
                new Change(106,"ldc.r4","0",2,"Far"),
                new Change(173,"ldc.r4","0",0,"Far"),
                new Change(184,"ldc.r4","0",0,"Far"),
                new Change(243,"ldc.r4","0",0,"Far"),
                new Change(252,"ldc.r4","0",0,"Far"),
                new Change(684,"ldc.i4.4","",2,"Columns"),
                new Change(740,"ldc.i4.4","",0,"Columns"));
            Add(typeof(ZoneBlock), "CalculateBlock2", 1,
                new Change(42,"ldc.r4","0",0,"Far"),
                new Change(52,"ldc.r4","0",0,"Far"));
            Add(typeof(ZoneBlock), "CalculateImplementation3", 11,
                new Change(167,"ldc.r4","0",0,"Far"),
                new Change(178,"ldc.r4","0",0,"Far"));
            Add(typeof(ZoneBlock), "CalculateBlock3", 1,
                new Change(42,"ldc.r4","0",0,"Far"),
                new Change(52,"ldc.r4","0",0,"Far"));
            Add(typeof(ZoneBlock), "UpdateBlock", 1,
                new Change(41,"ldc.r4","0",0,"Far"),
                new Change(52,"ldc.r4","0",0,"Far"));
            Add(typeof(ZoneBlock), "PointDistanceSq", 2,
                new Change(38,"ldc.r4","0",0,"Far"),
                new Change(49,"ldc.r4","0",0,"Far"),
                new Change(229,"ldc.i4.4","",0,"Columns"));
            Add(typeof(ZoneBlock), "ZonesUpdated", 5,
                new Change(42,"ldc.r4","0",0,"Far"),
                new Change(52,"ldc.r4","0",0,"Far"),
                new Change(266,"ldc.i4.4","",0,"Columns"),
                new Change(271,"ldc.i4.4","",0,"Columns"),
                new Change(386,"ldc.i4.3","",0,"Last"),
                new Change(454,"ldc.i4.4","",0,"Columns"));
        }
    }
}

