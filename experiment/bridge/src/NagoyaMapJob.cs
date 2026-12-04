using ColossalFramework;
using ColossalFramework.Math;
using ColossalFramework.Packaging;
using HarmonyLib;
using ICities;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SkylinesAgentBridge
{
    public sealed class NagoyaMapJob : MonoBehaviour
    {
        private const string LaunchFlag = "-nagoya-real-terrain";
        private const int Resolution = 1081;
        private const int SampleCount = Resolution * Resolution;
        private static readonly string Root = DataPath.At(@"real-terrain-20261120");
        internal static bool RealScaleTrial
        {
            get { return Array.IndexOf(Environment.GetCommandLineArgs(), "-nagoya-real-scale-trial") >= 0; }
        }
        internal static readonly bool FullExtent = Array.IndexOf(Environment.GetCommandLineArgs(), "-nagoya-full-extent") >= 0;
        private static string TerrainRoot
        {
            get { if (FullExtent) return DataPath.At(@"road-plan-width9m-v1\full-map-real-scale-20261126"); return RealScaleTrial ? DataPath.At(@"road-plan-width9m-v1\new-map-real-scale-20261126") : Root; }
        }
        private const string NeighborhoodMap = "Nagoya-Real-Citywide-Neighborhoods-20261120";
        private const string RailwayMap = "Nagoya-Real-Citywide-Railway-20261121";
        private const string WestRampMap = "Nagoya-Real-Citywide-WestRamp-20261121";
        private const string NorthRailMap = "Nagoya-Real-Citywide-NorthRail-20261121";
        private const string RoadRepairMap = "Nagoya-Real-Citywide-MoriyamaRoad-20261121";
        private const string CustomArterialMap = "Nagoya-Real-Citywide-Arterial14-20261121";
        private static bool booted;
        private static bool targetRequested;
        private static bool targetLoaded;
        private static string terrainHash;
        private static string requestedMap;
        internal static string RequestedMap { get { return requestedMap; } }
        private static bool unlimitedUtilitiesRequested;
        private static bool playableRequested;
        private static bool loadFunctionalSave;
        private static bool traceStartupLots;
        private static bool traceHousing;
        private const string PlayableCity = "Nagoya-Real-Play-Verification";
        private const string OdakaMap = "Nagoya-Real-Citywide-CityBatch-20261121-16";
        private const string OdakaRepairedLotsMap = "Nagoya-Real-Citywide-CityBatch-20261121-17";
        internal static bool UseCitywideVisuals { get; private set; }
        internal static bool UseStationPrecinct { get; private set; }
        private static readonly Dictionary<string, ushort> PlannedNodes = new Dictionary<string, ushort>();
        private float expiry;

        internal static void StartIfRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (booted || Array.IndexOf(args, LaunchFlag) < 0)
                return;

            foreach (string arg in args)
            {
                if (arg.StartsWith("-nagoya-load=", StringComparison.Ordinal))
                    requestedMap = arg.Substring("-nagoya-load=".Length);
            }
            foreach (string arg in args)
            {
                if (arg.StartsWith("-nagoya-play-save=", StringComparison.Ordinal))
                {
                    string name = arg.Substring("-nagoya-play-save=".Length);
                    if ((!name.StartsWith("Nagoya-Functional17280-20261126-", StringComparison.Ordinal) && !name.StartsWith("Nagoya-PLATEAU17280-20261127-", StringComparison.Ordinal)
                        && !NagoyaWideZoning.IsDeeperSave(name))
                        || name.Length > 60 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        return;
                    requestedMap = name;
                    loadFunctionalSave = true;
                }
            }
            UseCitywideVisuals = Array.IndexOf(args, "-nagoya-full-buildings") >= 0;
            UseStationPrecinct = UseCitywideVisuals && IsStationMap(requestedMap)
                && Array.IndexOf(args, "-nagoya-station-precinct") >= 0;
            unlimitedUtilitiesRequested = Array.IndexOf(args, "-nagoya-unlimited-utilities") >= 0;
            playableRequested = Array.IndexOf(args, "-nagoya-playable") >= 0;
            traceStartupLots = playableRequested && (requestedMap == OdakaMap || requestedMap == OdakaRepairedLotsMap)
                && Array.IndexOf(args, "-nagoya-trace-startup-lots") >= 0;
            traceHousing = playableRequested && Array.IndexOf(args, "-nagoya-trace-housing") >= 0;
            if (playableRequested && !UseStationPrecinct && !loadFunctionalSave && requestedMap != "Nagoya-Real-SourcePaths17280-20261126-16")
            {
                Debug.LogError("[NagoyaMapJob] Playable loading requires a saved, aligned Nagoya map.");
                return;
            }
            booted = true;
            var host = new GameObject("Nagoya command-line map job");
            DontDestroyOnLoad(host);
            host.AddComponent<NagoyaMapJob>();
        }

        private void Awake()
        {
            expiry = Time.realtimeSinceStartup + 60f;
        }

        private void Update()
        {
            LoadingManager loader = LoadingManager.instance;
            if (!HasLoadedMainMenu() || loader == null || loader.m_currentlyLoading)
            {
                if (Time.realtimeSinceStartup > expiry)
                {
                    Debug.LogError("[NagoyaMapJob] Main menu did not become ready within 60 seconds. Active scene: "
                        + SceneManager.GetActiveScene().name);
                    Destroy(gameObject);
                }
                return;
            }

            Destroy(gameObject);
            NagoyaCustomArterial.PrepareLevel();
            NagoyaArterialCrossing.Prepare(requestedMap);
            NagoyaHattaShops.Prepare(requestedMap);
            var metadata = new SimulationMetaData();
            metadata.m_environment = "Sunny";
            metadata.m_invertTraffic = SimulationMetaData.MetaBool.True;
            metadata.m_gameInstanceIdentifier = Guid.NewGuid().ToString("N");
            metadata.m_updateMode = SimulationManager.UpdateMode.NewMap;
            Package.Asset data = null;
            if (!string.IsNullOrEmpty(requestedMap))
            {
                if (!loadFunctionalSave && !IsMapName(requestedMap))
                {
                    Debug.LogError("[NagoyaMapJob] Invalid map name.");
                    return;
                }
                data = FindMapData(requestedMap, loadFunctionalSave);
                if (data == null)
                {
                    Debug.LogError("[NagoyaMapJob] Map package was not found: " + requestedMap);
                    return;
                }
                metadata.m_updateMode = SimulationManager.UpdateMode.LoadMap;
            }
            if (playableRequested)
            {
                PreparePlayableScene();
                metadata.m_CityName = PlayableCity;
                metadata.m_updateMode = loadFunctionalSave ? SimulationManager.UpdateMode.LoadGame : SimulationManager.UpdateMode.NewGameFromMap;
            }
            if (traceStartupLots) StartLotTrace();
            if (traceHousing)
            {
                try { NagoyaHousingTrace.Start(); }
                catch (Exception error)
                {
                    Debug.LogError("[NagoyaMapJob] Housing trace did not start: " + error.GetBaseException().Message);
                }
            }
            Coroutine loading = loader.LoadLevel(data, playableRequested ? "Game" : "MapEditor",
                playableRequested ? "InGame" : "InMapEditor", metadata, false);
            if (loading == null)
            {
                NagoyaHousingTrace.Stop();
                Debug.LogError("[NagoyaMapJob] The game rejected the requested local map load.");
                return;
            }
            targetRequested = true;
            Debug.Log("[NagoyaMapJob] Loading local " + (playableRequested ? "playable" : "editor") + " map: " + (requestedMap ?? "new map"));
        }

        private static void PreparePlayableScene()
        {
            var harmony = new Harmony("sunwood.nagoya.playable-map-bootstrap");
            var skip = new HarmonyMethod(typeof(NagoyaMapJob).GetMethod("UseVerifiedMapControllers", BindingFlags.Static | BindingFlags.NonPublic));
            string[] legacy = {"NagoyaStationBlock.Loading", "NagoyaPlateauModel.Loading", "NagoyaAndroidDemo.Loading"};
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                foreach (string name in legacy)
                {
                    Type type = assembly.GetType(name, false);
                    if (type == null || !typeof(LoadingExtensionBase).IsAssignableFrom(type)) continue;
                    var callback = type.GetMethod("OnLevelLoaded", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly,
                        null, new[] { typeof(LoadMode) }, null);
                    if (callback != null) harmony.Patch(callback, skip, null, null, null);
                }
            }
        }

        private static bool UseVerifiedMapControllers(LoadMode __0)
        {
            if (playableRequested && ( __0 == LoadMode.NewGame || __0 == LoadMode.LoadGame)
                && Array.IndexOf(Environment.GetCommandLineArgs(), "-nagoya-plateau-landmarks") >= 0)
                return false;
            return !playableRequested || (__0 != LoadMode.NewGame && __0 != LoadMode.LoadGame)
                || SimulationManager.instance.m_metaData == null
                || SimulationManager.instance.m_metaData.m_CityName != PlayableCity;
        }

        private static bool HasLoadedMainMenu()
        {
            var sceneByName = SceneManager.GetSceneByName("MainMenu");
            if (sceneByName.IsValid() && sceneByName.isLoaded)
                return true;
            foreach (MainMenu menu in Resources.FindObjectsOfTypeAll(typeof(MainMenu)))
            {
                var scene = menu.gameObject.scene;
                if (scene.IsValid() && scene.isLoaded)
                    return true;
            }
            return false;
        }

        internal static void LevelLoaded(LoadMode mode)
        {
            targetLoaded = targetRequested && (playableRequested ? mode == (loadFunctionalSave ? LoadMode.LoadGame : LoadMode.NewGame) : (mode == LoadMode.NewMap || mode == LoadMode.LoadMap));
            targetRequested = false;
            if (targetLoaded && (mode == LoadMode.LoadMap || mode == LoadMode.NewGame || mode == LoadMode.LoadGame))
            {
                if (mode == LoadMode.LoadMap && requestedMap != null
                    && requestedMap.StartsWith("Nagoya-Real-Citywide-CityBatch-", StringComparison.Ordinal))
                    SimulationManager.instance.SimulationPaused = true;
                if (playableRequested)
                {
                    SimulationManager.instance.SimulationPaused = true;
                    if (traceStartupLots) NagoyaStartupLotTrace.Checkpoint("level-loaded");
                    if (!loadFunctionalSave) SimulationManager.instance.AddAction(OpenPlayableTiles);
                }
                VerifyReloadedTerrain();
                if (CanEditNativeMap) NagoyaArterialCrossing.Restore();
                if (CanEditNativeMap) SimulationManager.instance.AddAction(NagoyaZoneDepth.Restore);
                if (CanEditNativeMap) SimulationManager.instance.AddAction(NagoyaZonedAsphalt.Restore);
                if (NagoyaWideZoning.IsFollow(RequestedMap)) SimulationManager.instance.AddAction(NagoyaWideZoning.Restore);
                if (CanEditNativeMap) SimulationManager.instance.AddAction(NagoyaAsphaltSeams.Restore);
                if (CanEditNativeMap) SimulationManager.instance.AddAction(NagoyaCivicResponse.RestoreStationEntrance);
                if (CanEditNativeMap) SimulationManager.instance.AddAction(NagoyaCityRecovery.Restore);
                NagoyaCoexistence.Start();
                if (unlimitedUtilitiesRequested && CanEditNativeMap)
                {
                    var utilities = NagoyaUnlimitedUtilities.SetEnabled(true);
                    if (!utilities.Ok)
                        Debug.LogError("[NagoyaUnlimitedUtilities] " + utilities.Error);
                }
                if ((requestedMap == "Nagoya-Real-Citywide-Refined-20261120"
                    || requestedMap == "Nagoya-Real-Citywide-Ramps-20261120"
                    || requestedMap == "Nagoya-Real-Citywide-Streets-20261120"
                    || IsStationMap(requestedMap)) && CanEditNativeMap)
                {
                    CommandResult loaded = NagoyaRefinedVisuals.Apply();
                    if (!loaded.Ok)
                        Debug.LogError("[NagoyaRefinedVisuals] " + loaded.Error);
                    else if (UseStationPrecinct)
                    {
                        NagoyaVerifiedBlocks.RestoreRecorded();
                        CommandResult shops = NagoyaHattaShops.SyncVisuals();
                        if (!shops.Ok) Debug.LogError("[NagoyaHattaShops] " + shops.Error);
                        NagoyaFrontageWalk.Restore(requestedMap);
                    }
                }
            }
        }

        private static void OpenPlayableTiles()
        {
            if (!IsTarget() || !playableRequested) return;
            GameAreaManager areas = GameAreaManager.instance;
            UnlockManager.instance.UnlockAllProgressionMilestones();
            areas.m_maxAreaCount = 25;
            for (int pass = 0; pass < 25 && areas.m_areaCount < 25; ++pass)
            {
                bool progress = false;
                for (int tile = 0; tile < 25; ++tile)
                {
                    int x, z;
                    areas.GetTileXZ(tile, out x, out z);
                    if (!areas.IsUnlocked(x, z) && areas.UnlockArea(tile)) progress = true;
                }
                if (!progress) break;
            }
            Debug.Log("[NagoyaMapJob] Playable tiles " + areas.m_areaCount + "/25.");
            if (traceStartupLots) NagoyaStartupLotTrace.Finish();
        }

        private static void StartLotTrace()
        {
            try
            {
                string traceRoot = Path.Combine(Root, "roads/odaka-live-ramp-audit-20261121/startup-lot-audit");
                string[] lines = File.ReadAllLines(Path.Combine(traceRoot, "watch-lot-ids.txt"));
                if (lines.Length == 0 || lines.Length > 96)
                    throw new InvalidDataException("Startup lot audit requires between 1 and 96 exact IDs.");
                var ids = new ushort[lines.Length];
                for (int i = 0; i < lines.Length; i++)
                    if (!ushort.TryParse(lines[i], NumberStyles.None, CultureInfo.InvariantCulture, out ids[i]) || ids[i] == 0)
                        throw new InvalidDataException("Invalid watched building ID.");
                NagoyaStartupLotTrace.Prepare(traceRoot, ids);
            }
            catch (Exception error)
            {
                Debug.LogError("[NagoyaMapJob] Startup lot auditing did not start: " + error.GetBaseException().Message);
            }
        }

        internal static void LevelUnloading()
        {
            NagoyaHousingTrace.Stop();
            NagoyaArterialRouteProbe.Release();
            NagoyaArterialCrossing.Release();
            NagoyaUnlimitedUtilities.Disable();
            NagoyaVerifiedBlocks.ReleaseAll();
            NagoyaHattaShops.Release();
            NagoyaFrontageWalk.Release();
            NagoyaAsphaltSeams.Release();
            NagoyaZonedAsphalt.Release();
            targetLoaded = false;
            terrainHash = null;
            PlannedNodes.Clear();
            NagoyaRefinedVisuals.Release();
        }

        private static bool IsTarget()
        {
            var simulation = SimulationManager.instance;
            return targetLoaded && simulation != null && simulation.m_metaData != null
                && (playableRequested ? (loadFunctionalSave ? simulation.m_metaData.m_updateMode == SimulationManager.UpdateMode.LoadGame : simulation.m_metaData.m_CityName == PlayableCity)
                    : simulation.m_metaData.m_updateMode == SimulationManager.UpdateMode.NewMap
                        || simulation.m_metaData.m_updateMode == SimulationManager.UpdateMode.LoadMap);
        }

        internal static bool CanEditNativeMap
        {
            get { return IsTarget() && terrainHash != null; }
        }

        internal static CommandResult BuildBatch(string body)
        {
            if (JsonUtil.GetBool(body, "surveyedLinks", false))
                return BuildSurveyedLinks(body);
            if (JsonUtil.GetBool(body, "bindMoriyamaFacilityOrigin", false))
            {
                ushort origin;
                if (!NagoyaArterialCrossing.TryBindFacilityOrigin(out origin))
                    return CommandResult.Fail("The unmodified signalized facility junction is unavailable.");
                PlannedNodes["moriyama-facility-origin"] = origin;
            }
            return BatchCommands.Execute(body, PlannedNodes);
        }

        private static CommandResult BuildSurveyedLinks(string body)
        {
            if (!CanEditNativeMap)
                return CommandResult.Fail("Surveyed links require a verified Nagoya map.");
            var anchors = JsonUtil.GetObjectArray(body, "anchors");
            if (anchors.Count == 0 || anchors.Count > 8)
                return CommandResult.Fail("Supply between one and eight surveyed anchor nodes.");
            var bound = new Dictionary<string, ushort>();
            var ids = new HashSet<ushort>();
            var buffer = NetManager.instance.m_nodes.m_buffer;
            foreach (string anchor in anchors)
            {
                string key = JsonUtil.GetString(anchor, "key", "");
                float id = JsonUtil.GetNumber(anchor, "nodeId", 0f);
                if (!System.Text.RegularExpressions.Regex.IsMatch(key, @"\Aosm:[0-9]{1,20}\z")
                    || !(id >= 1 && id < buffer.Length) || id != (ushort)id
                    || bound.ContainsKey(key) || !ids.Add((ushort)id))
                    return CommandResult.Fail("Invalid or duplicate surveyed anchor.");
                NetNode node = buffer[(ushort)id];
                if ((node.m_flags & NetNode.Flags.Created) == 0 || node.Info == null || node.Info.m_class == null
                    || node.Info.m_class.m_service != ItemClass.Service.Road || node.CountSegments() == 0)
                    return CommandResult.Fail("Surveyed anchor is unavailable or has no existing roads.");
                bound.Add(key, (ushort)id);
            }
            return BatchCommands.Execute(body, bound, true);
        }

        internal static CommandResult ImportTerrain(string body)
        {
            if (!IsTarget())
                return CommandResult.Fail("Launch the command-line Nagoya map job first.");
            if (NetManager.instance.m_segmentCount != 0 || BuildingManager.instance.m_buildingCount != 0)
                return CommandResult.Fail("Terrain import requires the empty editor map.");

            string expectedHash = JsonUtil.GetString(body, "sha256", "");
            string path = Path.Combine(TerrainRoot, "height-north-up.bin");
            if (new FileInfo(path).Length != SampleCount * 2)
                return CommandResult.Fail("Unexpected height grid size.");
            byte[] input = File.ReadAllBytes(path);
            if (input.Length != SampleCount * 2 || Hash(input) != expectedHash)
                return CommandResult.Fail("Height grid content hash does not match.");

            var terrain = TerrainManager.instance;
            terrain.SetRawHeightMap(input);
            if (!ReadbackMatches(terrain, input))
                return CommandResult.Fail("Terrain readback differs from the north-up source.");
            terrainHash = expectedHash;
            return TerrainSample(0, 0);
        }

        private static void VerifyReloadedTerrain()
        {
            string path = Path.Combine(TerrainRoot, "height-north-up.bin");
            if (!File.Exists(path) || new FileInfo(path).Length != SampleCount * 2)
                return;
            byte[] input = File.ReadAllBytes(path);
            if (!ReadbackMatches(TerrainManager.instance, input))
            {
                Debug.LogError("[NagoyaMapJob] Reloaded raw elevations differ from the original DEM.");
                return;
            }
            terrainHash = Hash(input);
        }

        private static bool ReadbackMatches(TerrainManager terrain, byte[] input)
        {
            ushort[] output = terrain.RawHeights;
            if (output == null || output.Length != SampleCount)
                return false;

            byte[] actual = new byte[input.Length];
            Buffer.BlockCopy(output, 0, actual, 0, actual.Length);
            for (int row = 0; row < Resolution; row++)
            {
                int inputRow = (Resolution - 1 - row) * Resolution * 2;
                int outputRow = row * Resolution * 2;
                for (int col = 0; col < Resolution * 2; col++)
                {
                    if (input[inputRow + col] != actual[outputRow + col])
                        return false;
                }
            }
            File.WriteAllBytes(Path.Combine(TerrainRoot, "native-heights-south-up.bin"), actual);
            return true;
        }

        internal static CommandResult TerrainSample(float x, float z)
        {
            if (!IsTarget() || terrainHash == null)
                return CommandResult.Fail("No verified Nagoya terrain in this map session.");
            if (!Coordinate(x) || !Coordinate(z))
                return CommandResult.Fail("Sample is outside the map.");
            var position = new Vector3(x, 0, z);
            var terrain = TerrainManager.instance;
            float ground = terrain.SampleRawHeightSmooth(position);
            float detail = terrain.SampleDetailHeightSmooth(position);
            return CommandResult.FromJson("{\"ok\":true,\"mode\":\"" + SimulationManager.instance.m_metaData.m_updateMode
                + "\",\"nativeHeightCount\":" + SampleCount
                + "," + JsonUtil.StringField("map", requestedMap ?? "")
                + ",\"sourceSha256\":\"" + terrainHash + "\",\"x\":" + JsonUtil.Number(x)
                + ",\"z\":" + JsonUtil.Number(z) + ",\"ground\":" + JsonUtil.Number(ground)
                + ",\"detailGround\":" + JsonUtil.Number(detail) + "}");
        }

        internal static CommandResult PlaceProp(string body)
        {
            if (!IsTarget() || terrainHash == null)
                return CommandResult.Fail("No verified Nagoya terrain in this map session.");
            var point = new Vector3(JsonUtil.GetNumber(body, "x", float.NaN), 0,
                JsonUtil.GetNumber(body, "z", float.NaN));
            if (!Coordinate(point.x) || !Coordinate(point.z))
                return CommandResult.Fail("Prop is outside the map.");
            string name = JsonUtil.GetString(body, "prefab", "");
            PropInfo prefab = PrefabCollection<PropInfo>.FindLoaded(name);
            if (prefab == null)
                return CommandResult.Fail("Prop prefab unavailable: " + name);
            point.y = TerrainManager.instance.SampleRawHeightSmooth(point);
            if (JsonUtil.GetBool(body, "dryRun", false))
                return CommandResult.FromJson("{\"ok\":true,\"dryRun\":true}");
            float angle = JsonUtil.GetNumber(body, "angleDegrees", 0) * Mathf.Deg2Rad;
            Randomizer randomizer = SimulationManager.instance.m_randomizer;
            ushort id;
            if (!PropManager.instance.CreateProp(out id, ref randomizer, prefab, point, angle, true))
                return CommandResult.Fail("Native prop placement failed.");
            SimulationManager.instance.m_randomizer = randomizer;
            return ReadProp(id);
        }

        internal static CommandResult PlaceTree(string body)
        {
            if (!CanEditNativeMap)
                return CommandResult.Fail("No verified Nagoya terrain in this map session.");
            var point = new Vector3(JsonUtil.GetNumber(body, "x", float.NaN), 0,
                JsonUtil.GetNumber(body, "z", float.NaN));
            if (!Coordinate(point.x) || !Coordinate(point.z))
                return CommandResult.Fail("Tree is outside the map.");
            string name = JsonUtil.GetString(body, "prefab", "Tree2Variant");
            TreeInfo prefab = PrefabCollection<TreeInfo>.FindLoaded(name);
            if (prefab == null)
            {
                int count = PrefabCollection<TreeInfo>.LoadedCount();
                for (uint i = 0; i < count; ++i)
                {
                    var candidate = PrefabCollection<TreeInfo>.GetLoaded(i);
                    if (candidate != null && candidate.name == "Tree2")
                    {
                        prefab = candidate;
                        break;
                    }
                }
            }
            if (prefab == null)
                return CommandResult.Fail("A supported native tree prefab was not found.");
            point.y = TerrainManager.instance.SampleRawHeightSmooth(point);
            Randomizer randomizer = SimulationManager.instance.m_randomizer;
            uint id;
            if (!TreeManager.instance.CreateTree(out id, ref randomizer, prefab, point, false))
                return CommandResult.Fail("Native tree placement failed.");
            SimulationManager.instance.m_randomizer = randomizer;
            return CommandResult.FromJson("{\"ok\":true,\"id\":" + id + ",\"prefab\":\""
                + JsonUtil.Escape(prefab.name) + "\",\"x\":" + JsonUtil.Number(point.x)
                + ",\"z\":" + JsonUtil.Number(point.z) + "}");
        }

        internal static CommandResult ReadProp(int id)
        {
            if (!CanEditNativeMap || id <= 0 || id >= PropManager.instance.m_props.m_buffer.Length)
                return CommandResult.Fail("Invalid native prop id for this map.");
            PropInstance prop = PropManager.instance.m_props.m_buffer[id];
            if ((prop.m_flags & (ushort)PropInstance.Flags.Created) == 0 || prop.Info == null)
                return CommandResult.Fail("No created native prop with this id.");
            Vector3 placed = prop.Position;
            return CommandResult.FromJson("{\"ok\":true,\"id\":" + id + ",\"prefab\":\""
                + JsonUtil.Escape(prop.Info.name) + "\",\"x\":" + JsonUtil.Number(placed.x)
                + ",\"y\":" + JsonUtil.Number(placed.y) + ",\"z\":" + JsonUtil.Number(placed.z) + "}");
        }

        internal static CommandResult PropPrefabs(string query)
        {
            if (!IsTarget())
                return CommandResult.Fail("No dedicated Nagoya map job is loaded.");
            var names = new List<string>();
            int count = PrefabCollection<PropInfo>.LoadedCount();
            for (uint i = 0; i < count && names.Count < 50; i++)
            {
                PropInfo prefab = PrefabCollection<PropInfo>.GetLoaded(i);
                if (prefab != null && prefab.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    names.Add("\"" + JsonUtil.Escape(prefab.name) + "\"");
            }
            return CommandResult.FromJson("{\"ok\":true,\"names\":[" + string.Join(",", names.ToArray()) + "]}");
        }

        internal static CommandResult Capture(string body)
        {
            if (!IsTarget() || terrainHash == null)
                return CommandResult.Fail("No verified Nagoya terrain in this map session.");
            string name = JsonUtil.GetString(body, "name", "");
            float x = JsonUtil.GetNumber(body, "x", float.NaN);
            float z = JsonUtil.GetNumber(body, "z", float.NaN);
            float zoom = JsonUtil.GetNumber(body, "zoom", 800f);
            float pitch = JsonUtil.GetNumber(body, "pitch", 52f);
            if (!name.StartsWith("nagoya-", StringComparison.Ordinal) || !name.EndsWith(".png", StringComparison.Ordinal)
                || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !Coordinate(x) || !Coordinate(z)
                || zoom < 45 || zoom > 18000 || pitch < 15 || pitch > 89)
                return CommandResult.Fail("Invalid screenshot coordinates or filename.");
            var camera = ToolsModifierControl.cameraController;
            if (camera == null)
                return CommandResult.Fail("The native map camera is unavailable.");
            var focus = new Vector3(x, 0, z);
            focus.y = TerrainManager.instance.SampleRawHeightSmooth(focus);
            camera.ClearTarget();
            camera.SetOverrideModeOff();
            camera.DisableFocusEffects();
            camera.m_targetPosition = camera.m_currentPosition = focus;
            camera.m_targetSize = camera.m_currentSize = zoom;
            camera.m_targetHeight = camera.m_currentHeight = 60f;
            var angle = new Vector2(JsonUtil.GetNumber(body, "yaw", 35f), pitch);
            camera.m_targetAngle = camera.m_currentAngle = angle;
            string screenshot = Path.Combine(TerrainRoot, name);
            camera.StartCoroutine(CaptureAfterCamera(screenshot));
            return CommandResult.FromJson("{\"ok\":true,\"path\":\"" + JsonUtil.Escape(screenshot) + "\"}");
        }

        private static IEnumerator CaptureAfterCamera(string path)
        {
            yield return null;
            yield return null;
            Application.CaptureScreenshot(path, 1);
        }

        internal static CommandResult Save(string body)
        {
            if (!IsTarget() || terrainHash == null)
                return CommandResult.Fail("No verified Nagoya terrain in this map session.");
            string name = JsonUtil.GetString(body, "name", "");
            if (!IsMapName(name))
                return CommandResult.Fail("Use a unique Nagoya-Real- map name.");
            string maps = Path.Combine(ColossalFramework.IO.DataLocation.localApplicationData, "Maps");
            string path = Path.Combine(maps, name + ".crp");
            if (File.Exists(path))
                return CommandResult.Fail("The map already exists.");

            SimulationMetaData metadata = SimulationManager.instance.m_metaData;
            if (string.IsNullOrEmpty(metadata.m_gameInstanceIdentifier))
                metadata.m_gameInstanceIdentifier = Guid.NewGuid().ToString("N");
            var panels = Resources.FindObjectsOfTypeAll(typeof(SaveMapPanel));
            foreach (var candidate in panels)
            {
                var panel = candidate as SaveMapPanel;
                if (panel == null || !panel.gameObject.activeInHierarchy)
                    continue;
                return SaveWithPanel(panel, name, path);
            }

            var modal = ColossalFramework.UI.UIView.library.ShowModal<SaveMapPanel>("SaveMapPanel");
            if (modal == null)
                return CommandResult.Fail("Native map save panel is unavailable.");
            return SaveWithPanel(modal, name, path);
        }

        private static CommandResult SaveWithPanel(SaveMapPanel panel, string name, string path)
        {
            var method = typeof(SaveMapPanel).GetMethod("SaveRoutine", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(string), typeof(string), typeof(bool) }, null);
            if (method == null)
                return CommandResult.Fail("Native SaveMapPanel.SaveRoutine signature changed.");
            method.Invoke(panel, new object[] { name, name, false });
            return CommandResult.FromJson("{\"ok\":true,\"path\":\"" + JsonUtil.Escape(path) + "\"}");
        }

        private static bool Coordinate(float value)
        {
            return !float.IsNaN(value) && value >= -8640 && value <= 8640;
        }

        private static bool IsMapName(string name)
        {
            return name.StartsWith("Nagoya-Real-", StringComparison.Ordinal) && name.Length <= 60
                && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }

        private static bool IsStationMap(string name)
        {
            return name == NeighborhoodMap || name == RailwayMap || name == WestRampMap || name == NorthRailMap || name == RoadRepairMap || name == CustomArterialMap || name == NagoyaArterialCrossing.CrossingMap || name == NagoyaArterialCrossing.FacilityMap || name == NagoyaArterialCrossing.NakamuraMap || name == NagoyaArterialCrossing.HattaWidthMap || name == NagoyaArterialCrossing.HattaFrontageMap || name == NagoyaHattaShops.MapName || name == NagoyaCustomArterial.HattaJunctionMap || NagoyaCustomArterial.UsesNamikiSignal(name);
        }

        private static Package.Asset FindMapData(string name, bool savedGame)
        {
            string maps = Path.Combine(ColossalFramework.IO.DataLocation.localApplicationData, savedGame ? "Saves" : "Maps");
            string path = Path.GetFullPath(Path.Combine(maps, name + ".crp"));
            foreach (Package package in PackageManager.allPackages)
            {
                if (string.IsNullOrEmpty(package.packagePath)
                    || !string.Equals(Path.GetFullPath(package.packagePath), path, StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (Package.Asset asset in package)
                {
                    if (asset.name == name + "_Data")
                        return asset;
                }
            }
            return null;
        }

        private static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
    }
}
