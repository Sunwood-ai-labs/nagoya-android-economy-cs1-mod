using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace SkylinesAgentBridge
{
    internal static class NagoyaStartupLotTrace
    {
        private const string Owner = "sunwood.nagoya.startup-lot-trace";
        private const int ReleaseLimit = 256;
        private static readonly object Gate = new object();
        private static readonly List<string> Releases = new List<string>();
        private static readonly List<string> States = new List<string>();
        private static HashSet<ushort> watched;
        private static ushort[] ordered;
        private static string outputDirectory;
        private static Harmony patch;
        private static int omitted;

        internal static void Prepare(string directory, ushort[] ids)
        {
            if (ids.Length == 0 || ids.Length > 96 || patch != null)
                throw new InvalidOperationException("Building startup audit is unavailable.");
            MethodInfo release = typeof(BuildingManager).GetMethod("ReleaseBuildingImplementation",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new[] { typeof(ushort), typeof(Building).MakeByRefType() }, null);
            if (release == null || release.ReturnType != typeof(void))
                throw new MissingMethodException("BuildingManager", "ReleaseBuildingImplementation(ushort, ref Building)");
            var prefix = new HarmonyMethod(typeof(NagoyaStartupLotTrace).GetMethod("BeforeRelease",
                BindingFlags.Static | BindingFlags.NonPublic));
            var audit = new Harmony(Owner);
            audit.Patch(release, prefix, null, null, null);
            lock (Gate)
            {
                patch = audit;
                watched = new HashSet<ushort>(ids);
                ordered = (ushort[])ids.Clone();
                outputDirectory = directory;
                omitted = 0;
                Releases.Clear();
                States.Clear();
            }
            Checkpoint("before-load");
        }

        private static void BeforeRelease(BuildingManager __instance, ushort __0)
        {
            try
            {
                lock (Gate)
                {
                    if (watched == null || !watched.Contains(__0)) return;
                    if (Releases.Count >= ReleaseLimit) { omitted++; return; }
                    var frames = new List<string>();
                    foreach (StackFrame frame in new StackTrace(1, false).GetFrames())
                    {
                        MethodBase called = frame.GetMethod();
                        if (called != null && called.DeclaringType != null)
                            frames.Add("\"" + JsonUtil.Escape(called.DeclaringType.FullName + "." + called.Name) + "\"");
                        if (frames.Count == 16) break;
                    }
                    Releases.Add("{\"seq\":" + (Releases.Count + 1) + ","
                        + JsonUtil.StringField("clock", Clock()) + ",\"lot\":" + Lot(__instance, __0)
                        + ",\"stack\":[" + string.Join(",", frames.ToArray()) + "]}");
                }
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogWarning("[NagoyaStartupLotTrace] Release observation failed: "
                    + error.GetBaseException().Message);
            }
        }

        internal static void Checkpoint(string stage)
        {
            try
            {
                lock (Gate)
                {
                    if (watched == null || States.Count >= 5) return;
                    BuildingManager manager = BuildingManager.instance;
                    var lots = new List<string>();
                    if (manager != null)
                        foreach (ushort id in ordered)
                            lots.Add(Lot(manager, id));
                    States.Add("{" + JsonUtil.StringField("stage", stage) + ","
                        + JsonUtil.StringField("clock", Clock()) + ",\"releaseCount\":" + Releases.Count
                        + ",\"lots\":[" + string.Join(",", lots.ToArray()) + "]}");
                }
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogWarning("[NagoyaStartupLotTrace] Checkpoint failed: "
                    + error.GetBaseException().Message);
            }
        }

        private static string Clock()
        {
            var simulation = SimulationManager.instance;
            return simulation == null ? "" : simulation.m_currentGameTime.ToString("s", CultureInfo.InvariantCulture);
        }

        private static string Lot(BuildingManager manager, ushort id)
        {
            var buildings = manager.m_buildings.m_buffer;
            if (id >= buildings.Length) return "{\"id\":" + id + "}";
            Building lot = buildings[id];
            BuildingInfo info = (lot.m_flags & Building.Flags.Created) != 0 ? lot.Info : null;
            return "{\"id\":" + id + ",\"buildIndex\":" + lot.m_buildIndex
                + ",\"road\":" + lot.m_accessSegment + ","
                + JsonUtil.StringField("prefab", info == null ? "" : info.name) + ","
                + JsonUtil.StringField("flags", lot.m_flags.ToString()) + "}";
        }

        internal static void Finish()
        {
            Checkpoint("tiles-opened");
            string path, json;
            Harmony audit;
            lock (Gate)
            {
                if (watched == null) return;
                watched = null;
                audit = patch;
                patch = null;
                path = Path.Combine(outputDirectory, "startup-lots-" + Guid.NewGuid().ToString("N") + ".json");
                json = "{" + JsonUtil.StringField("map", NagoyaMapJob.RequestedMap)
                    + ",\"releaseCount\":" + Releases.Count + ",\"omittedReleases\":" + omitted
                    + ",\"releases\":[" + string.Join(",", Releases.ToArray()) + "],\"checkpoints\":["
                    + string.Join(",", States.ToArray()) + "]}";
            }
            try
            {
                audit.UnpatchAll(Owner);
                using (var output = new StreamWriter(new FileStream(path, FileMode.CreateNew), new UTF8Encoding(false)))
                    output.WriteLine(json);
                UnityEngine.Debug.Log("[NagoyaStartupLotTrace] Saved startup evidence " + path);
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogWarning("[NagoyaStartupLotTrace] Could not finish: "
                    + error.GetBaseException().Message);
            }
        }
    }
}
