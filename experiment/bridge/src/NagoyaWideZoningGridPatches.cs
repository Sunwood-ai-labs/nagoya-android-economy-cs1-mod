namespace SkylinesAgentBridge
{
    internal static partial class NagoyaWideZoning
    {
        private static void AddGridPatches()
        {
            Add(typeof(Building),"CheckZoning",3,
                new Change(83,"ldc.r4","75",-1,"GridOrigin"),
                new Change(95,"ldc.r4","75",-1,"GridOrigin"),
                new Change(107,"ldc.r4","75",-1,"GridOrigin"),
                new Change(110,"ldc.i4","149",-1,"GridLast"),
                new Change(119,"ldc.r4","75",-1,"GridOrigin"),
                new Change(122,"ldc.i4","149",-1,"GridLast"),
                new Change(140,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(BuildingTool),"SimulationStep",0,
                new Change(90,"ldc.r4","75",-1,"GridOrigin"),
                new Change(101,"ldc.r4","75",-1,"GridOrigin"),
                new Change(112,"ldc.r4","75",-1,"GridOrigin"),
                new Change(115,"ldc.i4","149",-1,"GridLast"),
                new Change(123,"ldc.r4","75",-1,"GridOrigin"),
                new Change(126,"ldc.i4","149",-1,"GridLast"),
                new Change(149,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneBlock),"CalculateBlock2",1,
                new Change(164,"ldc.r4","75",-1,"GridOrigin"),
                new Change(175,"ldc.r4","75",-1,"GridOrigin"),
                new Change(186,"ldc.r4","75",-1,"GridOrigin"),
                new Change(189,"ldc.i4","149",-1,"GridLast"),
                new Change(197,"ldc.r4","75",-1,"GridOrigin"),
                new Change(200,"ldc.i4","149",-1,"GridLast"),
                new Change(212,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneBlock),"SimulationStep",1,
                new Change(266,"ldc.r4","75",-1,"GridOrigin"),
                new Change(278,"ldc.r4","75",-1,"GridOrigin"),
                new Change(290,"ldc.r4","75",-1,"GridOrigin"),
                new Change(293,"ldc.i4","149",-1,"GridLast"),
                new Change(302,"ldc.r4","75",-1,"GridOrigin"),
                new Change(305,"ldc.i4","149",-1,"GridLast"),
                new Change(317,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneManager),"CheckSpace",5,
                new Change(48,"ldc.r4","75",-1,"GridOrigin"),
                new Change(59,"ldc.r4","75",-1,"GridOrigin"),
                new Change(70,"ldc.r4","75",-1,"GridOrigin"),
                new Change(73,"ldc.i4","149",-1,"GridLast"),
                new Change(81,"ldc.r4","75",-1,"GridOrigin"),
                new Change(84,"ldc.i4","149",-1,"GridLast"),
                new Change(96,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneManager),"InitializeBlock",2,
                new Change(5,"ldc.r4","75",-1,"GridOrigin"),
                new Change(9,"ldc.i4","149",-1,"GridLast"),
                new Change(17,"ldc.r4","75",-1,"GridOrigin"),
                new Change(21,"ldc.i4","149",-1,"GridLast"),
                new Change(25,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneManager),"ReleaseBlockImplementation",2,
                new Change(105,"ldc.r4","75",-1,"GridOrigin"),
                new Change(109,"ldc.i4","149",-1,"GridLast"),
                new Change(117,"ldc.r4","75",-1,"GridOrigin"),
                new Change(121,"ldc.i4","149",-1,"GridLast"),
                new Change(125,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneManager),"TerrainUpdated",3,
                new Change(21,"ldc.r4","75",-1,"GridOrigin"),
                new Change(32,"ldc.r4","75",-1,"GridOrigin"),
                new Change(43,"ldc.r4","75",-1,"GridOrigin"),
                new Change(46,"ldc.i4","149",-1,"GridLast"),
                new Change(54,"ldc.r4","75",-1,"GridOrigin"),
                new Change(57,"ldc.i4","149",-1,"GridLast"),
                new Change(69,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneManager),"UpdateBlocks",1,
                new Change(12,"ldc.r4","75",-1,"GridOrigin"),
                new Change(24,"ldc.r4","75",-1,"GridOrigin"),
                new Change(36,"ldc.r4","75",-1,"GridOrigin"),
                new Change(39,"ldc.i4","149",-1,"GridLast"),
                new Change(48,"ldc.r4","75",-1,"GridOrigin"),
                new Change(51,"ldc.i4","149",-1,"GridLast"),
                new Change(63,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneTool),"ApplyBrush",0,
                new Change(35,"ldc.r4","75",-1,"GridOrigin"),
                new Change(46,"ldc.r4","75",-1,"GridOrigin"),
                new Change(57,"ldc.r4","75",-1,"GridOrigin"),
                new Change(60,"ldc.i4","149",-1,"GridLast"),
                new Change(68,"ldc.r4","75",-1,"GridOrigin"),
                new Change(71,"ldc.i4","149",-1,"GridLast"),
                new Change(83,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneTool),"ApplyFill",0,
                new Change(42,"ldc.r4","75",-1,"GridOrigin"),
                new Change(53,"ldc.r4","75",-1,"GridOrigin"),
                new Change(64,"ldc.r4","75",-1,"GridOrigin"),
                new Change(67,"ldc.i4","149",-1,"GridLast"),
                new Change(75,"ldc.r4","75",-1,"GridOrigin"),
                new Change(78,"ldc.i4","149",-1,"GridLast"),
                new Change(94,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneTool),"ApplyZoning",0,
                new Change(160,"ldc.r4","75",-1,"GridOrigin"),
                new Change(172,"ldc.r4","75",-1,"GridOrigin"),
                new Change(184,"ldc.r4","75",-1,"GridOrigin"),
                new Change(187,"ldc.i4","149",-1,"GridLast"),
                new Change(196,"ldc.r4","75",-1,"GridOrigin"),
                new Change(199,"ldc.i4","149",-1,"GridLast"),
                new Change(213,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneTool),"CalculateFillBuffer",5,
                new Change(50,"ldc.r4","75",-1,"GridOrigin"),
                new Change(61,"ldc.r4","75",-1,"GridOrigin"),
                new Change(72,"ldc.r4","75",-1,"GridOrigin"),
                new Change(75,"ldc.i4","149",-1,"GridLast"),
                new Change(83,"ldc.r4","75",-1,"GridOrigin"),
                new Change(86,"ldc.i4","149",-1,"GridLast"),
                new Change(100,"ldc.i4","150",-1,"GridSize"));
            Add(typeof(ZoneBlock),"CalculateBlock1",1,
                new Change(144,"callvirt","",0,"OutsideZoningArea"),
                new Change(266,"callvirt","",0,"OutsideZoningArea"));
        }
    }
}
