using ColossalFramework.Math;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace SkylinesAgentBridge
{
    internal static partial class NagoyaHattaShops
    {
        internal const string MapName = "Nagoya-Real-Citywide-HattaShops-20261121";
        private const string Template = "H1 1x1 Shop07";
        private static readonly string Root = DataPath.At(@"real-terrain-20261120\buildings\hatta-native-commercial");
        private static readonly string DistrictRoot = DataPath.At(@"real-terrain-20261120\buildings\native-district-lots");
        private static Shop[] shops;
        private static Shop[] district;
        private static readonly Dictionary<string, Shop> ByPrefab = new Dictionary<string, Shop>(StringComparer.Ordinal);
        private static readonly Dictionary<string, List<Shop>> ByTemplate = new Dictionary<string, List<Shop>>(StringComparer.Ordinal);
        private static bool registering;
        private static readonly Dictionary<Mesh, int[]> OriginalTriangles = new Dictionary<Mesh, int[]>();
        private static readonly Dictionary<string, SurfaceMaps> Surfaces = new Dictionary<string, SurfaceMaps>(StringComparer.OrdinalIgnoreCase);
        private static readonly MethodInfo FindRoad = typeof(CommonBuildingAI).GetMethod("FindRoadAccess",
            BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Vector3), typeof(ushort).MakeByRefType() }, null);
        private delegate void CompleteBuilding(CommonBuildingAI ai, ushort id, ref Building building);
        private static CompleteBuilding completeBuilding;

        private sealed class SurfaceMaps
        {
            internal Texture2D Diffuse, Xys, Aci;
        }

        private sealed class Shop
        {
            internal string Id, Chunk, Name, Geometry, Texture;
            internal string TemplateName = Template;
            internal ItemClass.Zone Zone = ItemClass.Zone.CommercialHigh;
            internal ItemClass.SubService SubService = ItemClass.SubService.CommercialHigh;
            internal int First, Count, ChunkTriangles;
            internal float X, Z, Angle, FrontageDistance;
            internal ushort Road;
            internal bool District, Landmark, Station;
            internal string LandmarkLabel, CivicKind;
            internal int CivicWidth, CivicLength;
            internal HashSet<ushort> AllowedRoads;

            internal bool MatchesRoad(ushort road)
            {
                return Landmark ? road != 0 && AllowedRoads.Contains(road) : road == Road;
            }

            internal Vector3 Ground()
            {
                var point = new Vector3(X, 0, Z);
                point.y = TerrainManager.instance.SampleRawHeightSmoothWithWater(point, false, 0);
                return point;
            }
        }

        internal static void Prepare(string map)
        {
            string[] command = Environment.GetCommandLineArgs();
            bool landmarkMap = Array.IndexOf(command, "-nagoya-plateau-landmarks") >= 0
                && (map == "Nagoya-Functional17280-20261126-11-CivicMetro"
                    || NagoyaWideZoning.IsDeeperSave(map)
                    || (map != null && map.StartsWith("Nagoya-PLATEAU17280-20261127-", StringComparison.Ordinal)));
            if (!landmarkMap && ((map != NagoyaArterialCrossing.HattaFrontageMap && map != MapName && map != NagoyaCustomArterial.HattaJunctionMap && !NagoyaCustomArterial.UsesNamikiSignal(map))
                || Array.IndexOf(command, "-nagoya-hatta-shops") < 0)) return;
            MethodInfo completed = typeof(CommonBuildingAI).GetMethod("BuildingCompleted", BindingFlags.Instance | BindingFlags.NonPublic);
            completeBuilding = (CompleteBuilding)Delegate.CreateDelegate(typeof(CompleteBuilding), completed);
            var catalog = new List<Shop>();
            if (!landmarkMap) LoadCatalog(catalog, Root, false);
            if (NagoyaCustomArterial.UsesEastShops(map)) LoadCatalog(catalog, Path.Combine(Root, "east"), true);
            shops = catalog.ToArray();
            district = landmarkMap ? LoadLandmarks() : null;
            ByPrefab.Clear();
            ByTemplate.Clear();
            if (Array.IndexOf(command, "-nagoya-district-buildings") >= 0 && map.StartsWith("Nagoya-Real-Citywide-CityBatch-", StringComparison.Ordinal))
            {
                const string catalogOption = "-nagoya-district-catalog=";
                string selected = Array.Find(command, value => value.StartsWith(catalogOption, StringComparison.Ordinal));
                string directory = selected == null ? DistrictRoot : Path.GetFullPath(selected.Substring(catalogOption.Length));
                district = LoadDistrict(directory);
            }
            foreach (Shop shop in shops) AddTemplateEntry(shop);
            if (district != null) foreach (Shop lot in district) AddTemplateEntry(lot);
            RegisterCivicCatalog(landmarkMap);
            var harmony = new Harmony("sunwood.nagoya.hatta-individual-shops");
            PrepareJrStation(harmony, command);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            harmony.Patch(typeof(BuildingInfo).GetMethod("InitializePrefab", Type.EmptyTypes), null,
                new HarmonyMethod(typeof(NagoyaHattaShops).GetMethod("RegisterFromTemplate", flags)), null, null);
            harmony.Patch(typeof(Building).GetMethod("CheckZoning", new[] { typeof(ItemClass.Zone), typeof(ItemClass.Zone), typeof(bool) }),
                new HarmonyMethod(typeof(NagoyaHattaShops).GetMethod("CheckGeoreferencedLot", flags)), null, null, null);
            if (district != null || NagoyaCustomArterial.UsesEastShops(map))
                harmony.Patch(typeof(Building).GetMethod("CalculateSidewalkPosition", new[] { typeof(float), typeof(float) }),
                    new HarmonyMethod(typeof(NagoyaHattaShops).GetMethod("UseSurveyedFrontage", flags)), null, null, null);
        }

        private static void AddTemplateEntry(Shop shop)
        {
            ByPrefab.Add(shop.Name, shop);
            List<Shop> group;
            if (!ByTemplate.TryGetValue(shop.TemplateName, out group))
            {
                group = new List<Shop>();
                ByTemplate.Add(shop.TemplateName, group);
            }
            group.Add(shop);
        }

        private static void LoadCatalog(List<Shop> result, string directory, bool east)
        {
            string[] rows = File.ReadAllLines(Path.Combine(directory, "shops.tsv"));
            if (rows.Length != (east ? 3 : 4)) throw new InvalidDataException("The surveyed Hatta shop catalog differs.");
            for (int i = 1; i < rows.Length; i++)
            {
                string[] p = rows[i].Split('\t');
                if (p.Length != (east ? 12 : 11) || !p[0].StartsWith("bldg_", StringComparison.Ordinal)
                    || p[0].Length != 41 || p[9] != p[0] + ".meshbin" || Path.GetFileName(p[9]) != p[9]
                    || p[10] != p[1] + ".png" || Path.GetFileName(p[10]) != p[10])
                    throw new InvalidDataException("A source shop or file name is invalid.");
                var id = new Guid(p[0].Substring(5));
                var shop = new Shop { Id = p[0], Chunk = p[1], Name = "Nagoya Shop " + id.ToString("D"),
                    First = int.Parse(p[2]), Count = int.Parse(p[3]), ChunkTriangles = int.Parse(p[4]),
                    X = Parse(p[5]), Z = Parse(p[6]), Road = ushort.Parse(p[7]), Angle = Parse(p[8]),
                    Geometry = Path.Combine(directory, p[9]), Texture = Path.Combine(directory, p[10]),
                    FrontageDistance = east ? Parse(p[11]) : 0f };
                bool atSurveyedBlock = east
                    ? shop.X > -2360 && shop.X < -2348 && shop.Z > 114 && shop.Z < 123
                    : shop.X >= -2420 && shop.X <= -2400 && shop.Z >= 83 && shop.Z <= 103;
                if (shop.Count != 12 || shop.First < 0 || shop.ChunkTriangles > 20000
                    || shop.First + shop.Count > shop.ChunkTriangles || !atSurveyedBlock
                    || (east && (shop.FrontageDistance < 2f || shop.FrontageDistance > 6f))
                    || shop.Road == 0 || result.Exists(s => s.Id == shop.Id))
                    throw new InvalidDataException("A shop is outside its verified model span or block.");
                result.Add(shop);
            }
        }

        private static float Parse(string text)
        {
            float value = float.Parse(text, CultureInfo.InvariantCulture);
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new InvalidDataException("Non-finite shop data.");
            return value;
        }

        private static Shop[] LoadDistrict(string directory)
        {
            var catalog = new List<Shop>();
            string[] rows = File.ReadAllLines(Path.Combine(directory, "lots.tsv"));
            if (rows.Length < 2 || rows.Length - 1 > ushort.MaxValue)
                throw new InvalidDataException("The district catalog exceeds the native building prefab ID range.");
            var ids = new HashSet<Guid>();
            for (int i = 1; i < rows.Length; ++i)
            {
                string[] p = rows[i].Split('\t');
                if (p.Length != 13 || !p[0].StartsWith("bldg_", StringComparison.Ordinal) || p[0].Length != 41
                    || p[9] != p[0] + ".meshbin" || Path.GetFileName(p[9]) != p[9]
                    || !System.Text.RegularExpressions.Regex.IsMatch(p[1], @"\A[a-zA-Z0-9_-]{1,100}\z")
                    || p[10] != p[1] + ".png" || Path.GetFileName(p[10]) != p[10])
                    throw new InvalidDataException("A district catalog asset name is invalid.");
                var id = new Guid(p[0].Substring(5));
                var lot = new Shop { Id = p[0], Chunk = p[1], Name = "Nagoya PLATEAU " + id.ToString("D"),
                    First = int.Parse(p[2]), Count = int.Parse(p[3]), ChunkTriangles = int.Parse(p[4]),
                    X = Parse(p[5]), Z = Parse(p[6]), Road = ushort.Parse(p[7]), Angle = Parse(p[8]),
                    Geometry = Path.Combine(directory, p[9]), Texture = Path.Combine(directory, p[10]),
                    FrontageDistance = Parse(p[11]), District = true };
                if (!ids.Add(id) || lot.First < 0 || lot.Count < 8 || lot.Count > 240 || lot.ChunkTriangles > 20000
                    || lot.First > lot.ChunkTriangles - lot.Count || Math.Abs(lot.X) > 4500f || Math.Abs(lot.Z) > 4500f
                    || lot.Road == 0 || lot.FrontageDistance < 2.7f || lot.FrontageDistance > 7f || Math.Abs(lot.Angle) > Mathf.PI + .01f)
                    throw new InvalidDataException("Unexpected district lot geometry or frontage: " + lot.Id);
                switch (p[12])
                {
                    case "ResidentialLow": lot.Zone = ItemClass.Zone.ResidentialLow; lot.SubService = ItemClass.SubService.ResidentialLow; lot.TemplateName = "L1 1x1 Detached"; break;
                    case "ResidentialHigh": lot.Zone = ItemClass.Zone.ResidentialHigh; lot.SubService = ItemClass.SubService.ResidentialHigh; lot.TemplateName = "H1 1x1 Tenement"; break;
                    case "CommercialLow": lot.Zone = ItemClass.Zone.CommercialLow; lot.SubService = ItemClass.SubService.CommercialLow; lot.TemplateName = "L1 1x1 Shop"; break;
                    case "Office": lot.Zone = ItemClass.Zone.Office; lot.SubService = ItemClass.SubService.OfficeGeneric; lot.TemplateName = "H1 1x1 Office"; break;
                    case "Industrial": lot.Zone = ItemClass.Zone.Industrial; lot.SubService = ItemClass.SubService.IndustrialGeneric; lot.TemplateName = "H1 1x1 Facility01"; break;
                    default: throw new InvalidDataException("Unrecognized surveyed building use: " + p[12]);
                }
                catalog.Add(lot);
            }
            return catalog.ToArray();
        }

        private static Shop[] LoadLandmarks()
        {
            string directory = DataPath.At(@"road-plan-width9m-v1\full-map-real-scale-20261126\plateau-landmarks-20261127\catalog");
            string[] rows = File.ReadAllLines(Path.Combine(directory, "landmarks.tsv"));
            if (rows.Length < 2 || rows.Length > 17) throw new InvalidDataException("Expected a bounded PLATEAU landmark catalog.");
            var lots = new List<Shop>();
            var seen = new HashSet<Guid>();
            for (int index = 1; index < rows.Length; ++index)
            {
                string[] p = rows[index].Split('\t');
                if (p.Length != 10 || !p[0].StartsWith("bldg_", StringComparison.Ordinal) || p[0].Length != 41)
                    throw new InvalidDataException("Invalid landmark source ID or row.");
                var id = new Guid(p[0].Substring(5));
                var lot = new Shop { Id = p[0], Name = "Nagoya PLATEAU " + id.ToString("D"),
                    X = Parse(p[3]), Z = Parse(p[4]), Angle = Parse(p[5]), FrontageDistance = Parse(p[6]),
                    Landmark = true, District = true, LandmarkLabel = p[1], Road = ushort.Parse(p[7]),
                    Count = int.Parse(p[9]), Geometry = Path.Combine(directory, p[0] + ".meshbin"),
                    Texture = Path.Combine(directory, p[0] + ".png"),
                    AllowedRoads = new HashSet<ushort>() };
                foreach (string road in p[8].Split(',')) lot.AllowedRoads.Add(ushort.Parse(road));
                if (!seen.Add(id) || lot.Count < 8 || lot.Count > 20000 || Math.Abs(lot.X) > 1800f || Math.Abs(lot.Z) > 1800f
                    || lot.FrontageDistance < 5f || lot.FrontageDistance > 155f || !lot.MatchesRoad(lot.Road))
                    throw new InvalidDataException("Landmark geometry or survey frontage differs: " + lot.Id);
                if (p[2] == "Office")
                {
                    lot.Zone = ItemClass.Zone.Office; lot.SubService = ItemClass.SubService.OfficeGeneric;
                    lot.TemplateName = "H1 1x1 Office";
                }
                else if (p[2] == "CommercialLow")
                {
                    lot.Zone = ItemClass.Zone.CommercialLow; lot.SubService = ItemClass.SubService.CommercialLow;
                    lot.TemplateName = "L1 1x1 Shop";
                }
                else throw new InvalidDataException("A landmark requires a supported surveyed use.");
                lots.Add(lot);
            }
            return lots.ToArray();
        }
        private static void RegisterFromTemplate(BuildingInfo __instance)
        {
            if (__instance == null) return;
            if (ByPrefab.ContainsKey(__instance.name))
            {
                // InitializePrefab resets this flag. Keep surveyed buildings out of the stock growable pools.
                __instance.m_dontSpawnNormally = true;
                return;
            }
            List<Shop> group;
            if (registering || !ByTemplate.TryGetValue(__instance.name, out group)) return;
            registering = true;
            try
            {
                foreach (Shop shop in group)
                    if (PrefabCollection<BuildingInfo>.FindLoaded(shop.Name) == null)
                        Register(__instance, shop);
            }
            catch (Exception error)
            {
                Debug.LogError("[NagoyaHattaShops] " + error);
            }
            finally { registering = false; }
        }

        private static void Register(BuildingInfo template, Shop shop)
        {
            byte[] data = File.ReadAllBytes(shop.Geometry);
            int count = shop.Count * 3;
            if (data.Length != 12 + count * 32 || Encoding.ASCII.GetString(data, 0, 4) != "NCM1"
                || BitConverter.ToInt32(data, 4) != count || BitConverter.ToInt32(data, 8) != shop.Count)
                throw new InvalidDataException("Unexpected individual PLATEAU mesh encoding.");
            var vertices = new Vector3[count];
            var normals = new Vector3[count];
            var tangents = new Vector4[count];
            var colors = new Color32[count];
            var uv = new Vector2[count];
            var triangles = new int[count];
            Quaternion reverse = Quaternion.AngleAxis(shop.Angle * Mathf.Rad2Deg, Vector3.up);
            for (int i = 0; i < count; i++)
            {
                int at = 12 + 32 * i;
                vertices[i] = reverse * new Vector3(BitConverter.ToSingle(data, at), BitConverter.ToSingle(data, at + 4), -BitConverter.ToSingle(data, at + 8));
                normals[i] = reverse * new Vector3(BitConverter.ToSingle(data, at + 12), BitConverter.ToSingle(data, at + 16), -BitConverter.ToSingle(data, at + 20));
                // Flat source colors use a neutral normal map, so an orthogonal tangent is sufficient.
                Vector3 axis = Mathf.Abs(normals[i].y) > .9f ? Vector3.forward : Vector3.up;
                Vector3 tangent = Vector3.Cross(axis, normals[i]).normalized;
                tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, 1);
                colors[i] = new Color32(255, 255, 255, 255);
                uv[i] = new Vector2(BitConverter.ToSingle(data, at + 24), BitConverter.ToSingle(data, at + 28));
            }
            for (int i = 0; i < count; i += 3)
            {
                triangles[i] = i; triangles[i + 1] = i + 2; triangles[i + 2] = i + 1;
            }
            var mesh = new Mesh();
            mesh.name = shop.Name;
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.tangents = tangents;
            mesh.colors32 = colors;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            if (shop.Station) AppendJrPlatforms(mesh);
            if (float.IsNaN(mesh.bounds.size.sqrMagnitude) || mesh.bounds.size.sqrMagnitude > (shop.Landmark || shop.CivicKind != null ? 144400f : shop.District ? 225f : 100f))
                throw new InvalidDataException("Shop mesh exceeds its surveyed footprint.");
            SurfaceMaps surface = LoadSurface(shop.Texture);

            var host = UnityEngine.Object.Instantiate(template.gameObject);
            host.name = shop.Name;
            BuildingInfo info = host.GetComponent<BuildingInfo>();
            info.name = shop.Name;
            info.m_prefabInitialized = false;
            info.m_prefabDataIndex = -1;
            // BuildingInfo.InitializePrefab reads the override and Unity renderers, not derived mesh fields.
            info.m_overrideMainMesh = mesh;
            Renderer main = info.m_overrideMainRenderer ?? host.GetComponent<Renderer>();
            if (main == null || (main.transform != host.transform && !main.transform.IsChildOf(host.transform)))
                throw new InvalidOperationException("Template main renderer is not part of the shop clone.");
            MeshFilter mainFilter = main.GetComponent<MeshFilter>();
            if (mainFilter == null) throw new InvalidOperationException("Template has no main mesh filter.");
            mainFilter.sharedMesh = mesh;
            main.sharedMaterial = ShopMaterial(template.m_material, surface);
            info.m_lodObject = new GameObject("Nagoya shop LOD");
            info.m_lodObject.transform.parent = host.transform;
            Mesh distanceMesh = shop.Landmark ? ReadPreparedLandmarkLod(shop, reverse) : UnityEngine.Object.Instantiate(mesh);
            info.m_lodObject.AddComponent<MeshFilter>().sharedMesh = distanceMesh;
            Renderer lod = info.m_lodObject.AddComponent<MeshRenderer>();
            lod.sharedMaterial = ShopMaterial(template.m_lodMaterial ?? template.m_material, surface);
            if (shop.CivicKind != null)
            {
                var localPolice = info.m_buildingAI as PoliceStationAI;
                if (localPolice != null && shop.LandmarkLabel.EndsWith("交番", StringComparison.Ordinal))
                    localPolice.m_policeCarCount = Math.Min(localPolice.m_policeCarCount, 3);
                info.m_cellWidth = shop.CivicWidth;
                info.m_cellLength = shop.CivicLength;
                info.m_collisionHeight = mesh.bounds.size.y;
            }
            else if (shop.Landmark)
            {
                info.m_cellWidth = 4;
                info.m_cellLength = 4;
                info.m_collisionHeight = mesh.bounds.size.y;
            }
            info.m_placementOffset = 0;
            info.m_fullPavement = info.m_fullGravel = info.m_flattenTerrain = info.m_flattenFullArea = info.m_clipTerrain = false;
            info.m_expandFrontYard = info.m_useColorVariations = false;
            info.m_props = new BuildingInfo.Prop[0];
            info.m_subMeshes = new BuildingInfo.MeshInfo[0];
            info.m_pavementAreas = new Vector2[0];
            info.m_color0 = info.m_color1 = info.m_color2 = info.m_color3 = Color.white;
            info.m_noBase = true;
            if (shop.Station) ConfigureJrStation(info, template);
            info.m_generatedInfo = ScriptableObject.CreateInstance<BuildingInfoGen>();
            info.CalculateGeneratedInfo(new[] { mainFilter }, new SkinnedMeshRenderer[0]);
            PrefabCollection<BuildingInfo>.InitializePrefabs("Nagoya survey shops", info, null);
            if (PrefabCollection<BuildingInfo>.FindLoaded(shop.Name) != info || !CorrectBuildingAI(shop, info)
                || info.m_class.m_subService != shop.SubService
                || info.m_mesh != mesh || info.m_lodMesh.triangles.Length != distanceMesh.triangles.Length
                || info.m_lodMesh.tangents.Length != info.m_lodMesh.vertexCount)
                throw new InvalidOperationException("Could not register the native commercial prefab: " + shop.Name);
            if (shop.Landmark || shop.CivicKind != null)
            {
                // Keep the prefab template out of the scene renderer. BuildingManager renders placed instances.
                host.SetActive(false);
                Debug.Log("[NagoyaHattaShops] Landmark template inactive " + shop.Name);
            }
            Debug.Log("[NagoyaHattaShops] Registered " + shop.Name);
        }

        private static Mesh ReadPreparedLandmarkLod(Shop lot, Quaternion reverse)
        {
            string path = Path.ChangeExtension(lot.Geometry, ".lod.meshbin");
            byte[] data = File.ReadAllBytes(path);
            int count = BitConverter.ToInt32(data, 4);
            if (count < 60 || count > 1500 || data.Length != 12 + count * 32
                || Encoding.ASCII.GetString(data, 0, 4) != "NCM1" || BitConverter.ToInt32(data, 8) * 3 != count)
                throw new InvalidDataException("Landmark distance mesh exceeds its verified budget.");
            var vertices = new Vector3[count];
            var normals = new Vector3[count];
            var tangents = new Vector4[count];
            var colors = new Color32[count];
            var uv = new Vector2[count];
            var triangles = new int[count];
            for (int i = 0; i < count; ++i)
            {
                int offset = 12 + i * 32;
                vertices[i] = reverse * new Vector3(BitConverter.ToSingle(data, offset), BitConverter.ToSingle(data, offset + 4), -BitConverter.ToSingle(data, offset + 8));
                normals[i] = reverse * new Vector3(BitConverter.ToSingle(data, offset + 12), BitConverter.ToSingle(data, offset + 16), -BitConverter.ToSingle(data, offset + 20));
                Vector3 axis = Mathf.Abs(normals[i].y) > .9f ? Vector3.forward : Vector3.up;
                Vector3 tangent = Vector3.Cross(axis, normals[i]).normalized;
                tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, 1);
                colors[i] = new Color32(255, 255, 255, 255);
                uv[i] = new Vector2(BitConverter.ToSingle(data, offset + 24), BitConverter.ToSingle(data, offset + 28));
            }
            for (int i = 0; i < count; i += 3)
            {
                triangles[i] = i; triangles[i + 1] = i + 2; triangles[i + 2] = i + 1;
            }
            var mesh = new Mesh { name = lot.Name + " LOD", vertices = vertices, normals = normals,
                tangents = tangents, colors32 = colors, uv = uv, triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }
        private static SurfaceMaps LoadSurface(string path)
        {
            SurfaceMaps value;
            if (Surfaces.TryGetValue(path, out value)) return value;
            var texture = new Texture2D(2, 2, TextureFormat.RGB24, true);
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = 4;
            if (!texture.LoadImage(File.ReadAllBytes(path)) || texture.width > 4096 || texture.height > 4096)
                throw new InvalidDataException("Shop diffuse source is invalid.");
            // The source contains diffuse color only. Stock normal/light maps use another atlas size.
            value = new SurfaceMaps { Diffuse = texture, Xys = SolidMap(texture, new Color32(128, 128, 0, 255)),
                Aci = SolidMap(texture, new Color32(0, 0, 192, 255)) };
            Surfaces.Add(path, value);
            return value;
        }

        private static Texture2D SolidMap(Texture2D diffuse, Color32 value)
        {
            var map = new Texture2D(diffuse.width, diffuse.height, TextureFormat.RGBA32, true, true);
            var colors = new Color32[diffuse.width * diffuse.height];
            for (int i = 0; i < colors.Length; i++) colors[i] = value;
            map.SetPixels32(colors);
            map.Apply();
            return map;
        }

        private static Material ShopMaterial(Material source, SurfaceMaps surface)
        {
            var material = new Material(source);
            material.mainTexture = surface.Diffuse;
            material.SetTexture(BuildingManager.instance.ID_XYSMap, surface.Xys);
            material.SetTexture(BuildingManager.instance.ID_ACIMap, surface.Aci);
            material.SetOverrideTag("BuildingType", "NoBase");
            return material;
        }

        private static bool CheckGeoreferencedLot(ref Building __instance, ItemClass.Zone zone1, ItemClass.Zone zone2, ref bool __result)
        {
            BuildingInfo info = __instance.Info;
            Shop shop;
            if (info == null || !ByPrefab.TryGetValue(info.name, out shop) || !AtSource(__instance.m_position, shop)
                || (zone1 != shop.Zone && zone2 != shop.Zone)) return true;
            __result = true;
            return false;
        }

        private static bool AtSource(Vector3 position, Shop shop)
        {
            return Math.Abs(position.x - shop.X) < .03f && Math.Abs(position.z - shop.Z) < .03f;
        }

        private static float AccessDepthOffset(Shop shop, int length)
        {
            return shop.FrontageDistance > 0f ? shop.FrontageDistance - 4f * length : 4f;
        }

        private static void UseSurveyedFrontage(ref Building __instance, float __0, ref float __1)
        {
            // CommonBuildingAI adds a four-metre search offset beyond its standard lot depth.
            Shop shop;
            if (__0 == 0f && __1 == 4f && __instance.Info != null && ByPrefab.TryGetValue(__instance.Info.name, out shop)
                && shop.FrontageDistance > 0f && AtSource(__instance.m_position, shop))
                __1 = AccessDepthOffset(shop, __instance.Length);
        }

        internal static CommandResult Place(bool dryRun)
        {
            if (shops == null || FindRoad == null || completeBuilding == null)
                return CommandResult.Fail("The Hatta shop catalog or native building lifecycle is unavailable.");
            Dictionary<Shop, ushort> existing = Scan(shops);
            if (existing.Count == shops.Length) return Status();
            bool addingEast = shops.Length == 5 && existing.Count == 3
                && existing.ContainsKey(shops[0]) && existing.ContainsKey(shops[1]) && existing.ContainsKey(shops[2]);
            if ((shops.Length == 5 && !addingEast) || (shops.Length == 3 && existing.Count != 0))
                return CommandResult.Fail("The existing Hatta shops differ from the surveyed placement stage.");
            return PlaceLots(shops, existing, dryRun, false);
        }

        internal static CommandResult PlaceDistrict(string body)
        {
            if (!NagoyaMapJob.CanEditNativeMap || district == null || FindRoad == null || completeBuilding == null)
                return CommandResult.Fail("Surveyed district building catalog is unavailable.");
            var ids = JsonUtil.GetObjectArray(body, "lots");
            bool dryRun = JsonUtil.GetBool(body, "dryRun", true);
            var selected = new List<Shop>();
            if (ids.Count == 0 && dryRun) selected.AddRange(district);
            else foreach (string item in ids)
            {
                string id = JsonUtil.GetString(item, "sourceId", "");
                Shop lot = Array.Find(district, row => row.Id == id);
                if (lot == null || selected.Contains(lot)) return CommandResult.Fail("Unknown or duplicate source lot.");
                selected.Add(lot);
            }
            if (selected.Count == 0) return CommandResult.Fail("Select surveyed PLATEAU lots from the catalog.");
            return PlaceLots(selected, Scan(district), dryRun, true);
        }

        private static CommandResult PlaceLots(IList<Shop> selected, Dictionary<Shop, ushort> existing, bool dryRun, bool districtPlacement)
        {
            var buildingManager = BuildingManager.instance;
            var prefabs = new Dictionary<Shop, BuildingInfo>();
            var candidates = new StringBuilder();
            foreach (Shop shop in selected)
            {
                if (existing.ContainsKey(shop)) continue;
                BuildingInfo prefab = PrefabCollection<BuildingInfo>.FindLoaded(shop.Name);
                bool registered = prefab != null && prefab.m_class.m_subService == shop.SubService && CorrectBuildingAI(shop, prefab) && !shop.Station;
                ushort road = registered ? ProbeRoad(shop, prefab) : (ushort)0;
                bool eligible = registered && shop.MatchesRoad(road);
                if (eligible) prefabs.Add(shop, prefab);
                if (!eligible && (!districtPlacement || !dryRun))
                    return CommandResult.Fail("Native prefab or road access " + road + " differs from road " + shop.Road + " for " + shop.Id);
                if (candidates.Length != 0) candidates.Append(',');
                candidates.Append('{').Append(JsonUtil.StringField("source", shop.Id)).Append(",\"registered\":")
                    .Append(JsonUtil.Bool(registered)).Append(",\"candidateRoad\":").Append(road)
                    .Append(",\"expectedRoad\":").Append(shop.Road).Append(",\"eligible\":").Append(JsonUtil.Bool(eligible)).Append('}');
            }
            if (dryRun && districtPlacement)
                return CommandResult.FromJson("{\"ok\":true,\"dryRun\":true,\"qualifiedLots\":" + prefabs.Count + ",\"candidates\":[" + candidates + "]}");
            if (dryRun) return CommandResult.FromJson("{\"ok\":true,\"dryRun\":true,\"qualifiedShops\":" + prefabs.Count + "}");

            var simulation = SimulationManager.instance;
            Randomizer random = simulation.m_randomizer;
            var created = new List<ushort>();
            foreach (Shop shop in selected)
            {
                if (existing.ContainsKey(shop)) continue;
                ushort id;
                BuildingInfo prefab = prefabs[shop];
                Vector3 sourcePosition = shop.Ground();
                if (buildingManager.CreateBuilding(out id, ref random, prefab, sourcePosition, shop.Angle,
                    prefab.GetLength(), simulation.m_currentBuildIndex))
                {
                    created.Add(id);
                    simulation.m_currentBuildIndex++;
                    if (shop.District)
                    {
                        // The source chunks already use the raw height at each original building position.
                        buildingManager.m_buildings.m_buffer[id].m_flags |= Building.Flags.FixedHeight;
                        buildingManager.RelocateBuilding(id, sourcePosition, shop.Angle);
                    }
                    prefab.m_buildingAI.CheckRoadAccess(id, ref buildingManager.m_buildings.m_buffer[id]);
                    Building placed = buildingManager.m_buildings.m_buffer[id];
                    if (shop.MatchesRoad(placed.m_accessSegment) && (!shop.District || Mathf.Abs(placed.m_position.y - sourcePosition.y) < .02f)) continue;
                }
                foreach (ushort rollback in created) buildingManager.ReleaseBuilding(rollback);
                return CommandResult.Fail("Native placement or frontage validation failed for " + shop.Id);
            }
            try
            {
                foreach (ushort id in created)
                {
                    FinishExistingShop(buildingManager, id, ref buildingManager.m_buildings.m_buffer[id]);
                    Shop lot = ByPrefab[buildingManager.m_buildings.m_buffer[id].Info.name];
                    if (lot.Landmark) buildingManager.m_buildings.m_buffer[id].m_flags |= Building.Flags.Historical;
                    if (lot.Landmark || lot.CivicKind != null)
                    {
                        var name = buildingManager.SetBuildingName(id, lot.LandmarkLabel);
                        for (int i = 0; i < 8 && name.MoveNext(); i++) { }
                    }
                }
            }
            catch
            {
                foreach (ushort id in created) buildingManager.ReleaseBuilding(id);
                throw;
            }
            simulation.m_randomizer = random;
            return districtPlacement ? DistrictStatus() : Status();
        }

        private static ushort ProbeRoad(Shop shop, BuildingInfo prefab)
        {
            int length = prefab.GetLength();
            var spot = Building.CalculateSidewalkPosition(shop.Ground(), shop.Angle, length, 0, AccessDepthOffset(shop, length));
            object[] args = { spot, (ushort)0 };
            return (bool)FindRoad.Invoke(prefab.m_buildingAI, args) ? (ushort)args[1] : (ushort)0;
        }

        private static void FinishExistingShop(BuildingManager manager, ushort id, ref Building building)
        {
            // The imported buildings already exist in the source city. The map editor does not run their construction.
            building.m_frame0.m_constructState = building.m_frame1.m_constructState = byte.MaxValue;
            building.m_frame2.m_constructState = building.m_frame3.m_constructState = byte.MaxValue;
            Shop lot = ByPrefab[building.Info.name];
            if (lot.Zone == ItemClass.Zone.ResidentialHigh || lot.Zone == ItemClass.Zone.CommercialHigh)
                building.m_flags |= Building.Flags.HighDensity;
            completeBuilding((CommonBuildingAI)building.Info.m_buildingAI, id, ref building);
            if ((building.m_flags & Building.Flags.Completed) == 0)
                throw new InvalidOperationException("The native completion callback did not complete " + id);
            manager.UpdateBuildingRenderer(id, true);
        }

        private static Dictionary<Shop, ushort> Scan(IEnumerable<Shop> selected)
        {
            var found = new Dictionary<Shop, ushort>();
            var targets = new HashSet<Shop>(selected);
            Building[] buffer = BuildingManager.instance.m_buildings.m_buffer;
            for (int id = 1; id < buffer.Length; id++)
            {
                var building = buffer[id];
                if ((building.m_flags & (Building.Flags.Created | Building.Flags.Deleted)) != Building.Flags.Created) continue;
                Shop shop;
                if (building.Info == null || !ByPrefab.TryGetValue(building.Info.name, out shop) || !targets.Contains(shop)) continue;
                if (found.ContainsKey(shop) || !AtSource(building.m_position, shop))
                    throw new InvalidOperationException("Duplicate or moved native source lot: " + shop.Name);
                found.Add(shop, (ushort)id);
            }
            return found;
        }

        internal static CommandResult Status()
        {
            if (shops == null) return CommandResult.Fail("The Hatta shop map is not active.");
            return StatusFor(shops, "shops");
        }

        internal static CommandResult LandmarkGeometryStatus()
        {
            if (district == null || district.Length == 0 || !district[0].Landmark)
                return CommandResult.Fail("No PLATEAU landmark catalog is loaded.");
            var instances = Scan(district);
            var result = new StringBuilder("{\"ok\":true,\"landmarks\":[");
            foreach (Shop shop in district)
            {
                ushort id;
                if (!instances.TryGetValue(shop, out id))
                {
                    if (jrStation == null || jrStation.Id != shop.Id || !Scan(new[] { jrStation }).TryGetValue(jrStation, out id))
                        return CommandResult.Fail("Missing landmark " + shop.Id);
                }
                Building building = BuildingManager.instance.m_buildings.m_buffer[id];
                int added;
                string mismatch = VerifyLandmarkGeometry(shop, building, out added);
                if (mismatch != null) return CommandResult.Fail(shop.Id + ": " + mismatch);
                if (result[result.Length - 1] != '[') result.Append(',');
                result.Append('{').Append(JsonUtil.StringField("source", shop.Id))
                    .Append(",\"id\":").Append(id)
                    .Append(",\"verifiedSourceTriangles\":").Append(shop.Count)
                    .Append(",\"nativeFoundationTriangles\":").Append(added)
                    .Append(",\"distanceVertices\":").Append(building.Info.m_lodMesh.vertexCount)
                    .Append(",\"templateVisible\":").Append(JsonUtil.Bool(building.Info.gameObject.activeInHierarchy))
                    .Append(",\"worldToleranceM\":0.03}");
            }
            return CommandResult.FromJson(result.Append("]}").ToString());
        }

        private static string VerifyLandmarkGeometry(Shop shop, Building building, out int foundation)
        {
            byte[] data = File.ReadAllBytes(shop.Geometry);
            var source = new Vector3[shop.Count * 3];
            Vector3 location = building.m_position;
            for (int i = 0; i < source.Length; ++i)
            {
                int at = 12 + i * 32;
                source[i] = location + new Vector3(BitConverter.ToSingle(data, at),
                    BitConverter.ToSingle(data, at + 4), -BitConverter.ToSingle(data, at + 8));
            }
            Vector3 pivot;
            Quaternion pose;
            building.CalculateMeshPosition(out pivot, out pose);
            Vector3[] actual = building.Info.m_mesh.vertices;
            for (int i = 0; i < actual.Length; ++i) actual[i] = pivot + pose * actual[i];
            int[] indices = building.Info.m_mesh.triangles;
            int total = indices.Length / 3;
            foundation = total - shop.Count;
            if (foundation < 0) return "Some source faces are absent.";
            var buckets = new Dictionary<string, List<int>>();
            for (int i = 0; i < total; ++i)
            {
                int start = i * 3;
                Vector3 center = (actual[indices[start]] + actual[indices[start + 1]] + actual[indices[start + 2]]) / 3f;
                string key = CentroidKey(Mathf.FloorToInt(center.x * 4), Mathf.FloorToInt(center.y * 4), Mathf.FloorToInt(center.z * 4));
                List<int> group;
                if (!buckets.TryGetValue(key, out group)) buckets.Add(key, group = new List<int>());
                group.Add(i);
            }
            var matched = new bool[total];
            for (int i = 0; i < shop.Count; ++i)
            {
                int p = i * 3;
                Vector3 center = (source[p] + source[p + 1] + source[p + 2]) / 3f;
                int x = Mathf.FloorToInt(center.x * 4), y = Mathf.FloorToInt(center.y * 4), z = Mathf.FloorToInt(center.z * 4);
                int found = -1;
                for (int dx = -1; dx <= 1 && found < 0; ++dx)
                    for (int dy = -1; dy <= 1 && found < 0; ++dy)
                        for (int dz = -1; dz <= 1 && found < 0; ++dz)
                        {
                            List<int> group;
                            if (!buckets.TryGetValue(CentroidKey(x + dx, y + dy, z + dz), out group)) continue;
                            foreach (int candidate in group)
                                if (!matched[candidate] && SameFace(source, p, actual, indices, candidate * 3))
                                {
                                    found = candidate;
                                    break;
                                }
                        }
                if (found < 0) return "Native coordinates differ at source triangle " + i;
                matched[found] = true;
            }
            for (int j = 0; j < indices.Length; ++j)
                if (!matched[j / 3] && actual[indices[j]].y > location.y + .04f &&
                    !(jrStation != null && building.Info.name == JrStationPrefab && j / 3 >= shop.Count && j / 3 < shop.Count + platformTriangles))
                    return "Unexpected non-source triangles above ground.";
            return null;
        }

        private static string CentroidKey(int x, int y, int z) { return x + ":" + y + ":" + z; }
        internal static CommandResult DistrictStatus()
        {
            if (district == null) return CommandResult.Fail("No surveyed district building catalog is active.");
            return StatusFor(district, "lots");
        }

        private static CommandResult StatusFor(Shop[] selected, string key)
        {
            var result = new StringBuilder("{\"ok\":true,\"").Append(key).Append("\":[");
            var buildings = Scan(selected);
            foreach (Shop shop in selected)
            {
                if (result[result.Length - 1] != '[') result.Append(',');
                BuildingInfo prefab = PrefabCollection<BuildingInfo>.FindLoaded(shop.Name);
                ushort id;
                buildings.TryGetValue(shop, out id);
                result.Append('{').Append(JsonUtil.StringField("source", shop.Id)).Append(',')
                    .Append(JsonUtil.StringField("prefab", shop.Name)).Append(',').Append(JsonUtil.StringField("zone", shop.Zone.ToString()))
                    .Append(",\"registered\":").Append(JsonUtil.Bool(prefab != null))
                    .Append(",\"expectedRoad\":").Append(shop.Road).Append(",\"id\":").Append(id);
                if (id != 0)
                {
                    Building b = BuildingManager.instance.m_buildings.m_buffer[id];
                    int low = 0, first = 0, second = 0, high = 0;
                    if (b.Info.m_class.m_service != ItemClass.Service.Residential)
                        ((PrivateBuildingAI)b.Info.m_buildingAI).CalculateWorkplaceCount((ItemClass.Level)b.m_level,
                            new Randomizer(id), b.Width, b.Length, out low, out first, out second, out high);
                    int homeUnits = 0, residents = 0, workers = 0;
                    var units = CitizenManager.instance.m_units.m_buffer;
                    uint unitId = b.m_citizenUnits;
                    for (int depth = 0; unitId != 0 && unitId < units.Length && depth < 256; depth++)
                    {
                        CitizenUnit unit = units[unitId];
                        bool home = (unit.m_flags & CitizenUnit.Flags.Home) != 0;
                        bool work = (unit.m_flags & CitizenUnit.Flags.Work) != 0;
                        if (home) homeUnits++;
                        for (int pos = 0; pos < 5; pos++)
                        {
                            if (unit.GetCitizen(pos) == 0) continue;
                            if (home) residents++;
                            if (work) workers++;
                        }
                        unitId = unit.m_nextUnit;
                    }
                    result.Append(",\"buildIndex\":").Append(b.m_buildIndex).Append(",\"accessRoad\":").Append(b.m_accessSegment)
                        .Append(",\"completed\":").Append(JsonUtil.Bool((b.m_flags & Building.Flags.Completed) != 0))
                        .Append(",\"sourceZoningCheck\":").Append(JsonUtil.Bool(b.CheckZoning(shop.Zone, ItemClass.Zone.Unzoned, false)))
                        .Append(",\"problems\":\"").Append(JsonUtil.Escape(b.m_problems.ToString())).Append('\"')
                        .Append(",\"x\":").Append(JsonUtil.Number(b.m_position.x)).Append(",\"y\":").Append(JsonUtil.Number(b.m_position.y))
                        .Append(",\"z\":").Append(JsonUtil.Number(b.m_position.z)).Append(",\"workplaces\":").Append(low + first + second + high)
                        .Append(",\"citizenUnitsHead\":").Append(b.m_citizenUnits)
                        .Append(",\"homeUnits\":").Append(homeUnits).Append(",\"residents\":").Append(residents)
                        .Append(",\"workers\":").Append(workers)
                                                .Append(",\"geometryTriangles\":").Append(b.Info.m_mesh.triangles.Length / 3)
                        .Append(",\"height\":").Append(JsonUtil.Number(b.Info.m_mesh.bounds.size.y))
                        .Append(",\"aiType\":\"").Append(JsonUtil.Escape(b.Info.m_buildingAI.GetType().Name)).Append('\"')
                        .Append(",\"flags\":\"").Append(JsonUtil.Escape(b.m_flags.ToString())).Append('\"');
                }
                result.Append('}');
            }
            result.Append("]}");
            return CommandResult.FromJson(result.ToString());
        }

        internal static CommandResult SyncVisuals()
        {
            if (shops == null) return CommandResult.FromJson("{\"ok\":true,\"replacedShops\":0}");
            var placed = Scan(ByPrefab.Values);
            var filters = new Dictionary<Mesh, HashSet<int>>();
            int sourceFaces = 0;
            int foundationFaces = 0;
            foreach (Shop shop in ByPrefab.Values)
            {
                GameObject chunk = GameObject.Find("PLATEAU_Station_" + shop.Chunk);
                if (chunk == null) return CommandResult.Fail("Aligned source chunk is missing: " + shop.Chunk);
                var mesh = chunk.GetComponent<MeshFilter>().sharedMesh;
                if (mesh.vertexCount != shop.ChunkTriangles * 3)
                    return CommandResult.Fail("Source vertex ranges changed: " + shop.Chunk);
                if (!OriginalTriangles.ContainsKey(mesh))
                {
                    int[] baseline = mesh.triangles;
                    if (baseline.Length != shop.ChunkTriangles * 3) return CommandResult.Fail("Unexpected source triangle list.");
                    OriginalTriangles.Add(mesh, baseline);
                }
                HashSet<int> cut;
                if (!filters.TryGetValue(mesh, out cut)) filters.Add(mesh, cut = new HashSet<int>());
                ushort id;
                if (!placed.TryGetValue(shop, out id)) continue;
                Building building = BuildingManager.instance.m_buildings.m_buffer[id];
                if ((building.m_flags & Building.Flags.Completed) == 0)
                    return CommandResult.Fail("The native shop is still under construction: " + id);
                int additional;
                string mismatch = CheckSourceFaces(shop, mesh, chunk.transform, building, out additional);
                if (mismatch != null) return CommandResult.Fail(shop.Id + ": " + mismatch);
                sourceFaces += shop.Count;
                foundationFaces += additional;
                for (int i = shop.First; i < shop.First + shop.Count; i++) cut.Add(i);
            }
            foreach (var group in filters)
            {
                int[] baseline = OriginalTriangles[group.Key];
                var next = new List<int>(baseline.Length - 3 * group.Value.Count);
                for (int i = 0; i < baseline.Length; i += 3)
                {
                    if (group.Value.Contains(i / 3)) continue;
                    next.Add(baseline[i]); next.Add(baseline[i + 1]); next.Add(baseline[i + 2]);
                }
                group.Key.triangles = next.ToArray();
            }
            int districtCount = 0;
            foreach (Shop lot in placed.Keys) if (lot.District) districtCount++;
            return CommandResult.FromJson("{\"ok\":true,\"replacedShops\":" + (placed.Count - districtCount) + ",\"replacedDistrictLots\":" + districtCount
                + ",\"verifiedSourceTriangles\":" + sourceFaces + ",\"foundationTriangles\":" + foundationFaces
                + ",\"maximumAllowedPositionError\":0.03}");
        }

        private static string CheckSourceFaces(Shop shop, Mesh source, Transform chunk, Building building, out int foundation)
        {
            foundation = 0;
            Vector3[] originals = source.vertices;
            var expected = new Vector3[shop.Count * 3];
            for (int i = 0; i < expected.Length; i++)
            {
                expected[i] = chunk.TransformPoint(originals[shop.First * 3 + i]);
                if (!IsFinite(expected[i])) return "A surveyed face has invalid coordinates.";
            }
            var footprint = new Bounds(expected[0], Vector3.zero);
            foreach (Vector3 vertex in expected) footprint.Encapsulate(vertex);
            Vector3 pivot;
            Quaternion rotation;
            building.CalculateMeshPosition(out pivot, out rotation);
            Mesh replacement = building.Info.m_mesh;
            Vector3[] actual = replacement.vertices;
            for (int i = 0; i < actual.Length; i++)
            {
                actual[i] = pivot + rotation * actual[i];
                if (!IsFinite(actual[i])) return "A native face has invalid coordinates.";
            }
            int[] indices = replacement.triangles;
            foundation = indices.Length / 3 - shop.Count;
            if (foundation < 0 || (!shop.District && foundation > 8)) return "Unexpected count of native mesh faces.";
            var matched = new bool[indices.Length / 3];
            for (int face = 0; face < shop.Count; face++)
            {
                int match = -1;
                for (int i = 0; i < matched.Length; i++)
                {
                    if (matched[i] || !SameFace(expected, face * 3, actual, indices, i * 3)) continue;
                    match = i;
                    break;
                }
                if (match < 0) return "Native geometry differs from source face " + face + " at its surveyed position.";
                matched[match] = true;
            }
            for (int i = 0; i < indices.Length; i++)
            {
                if (matched[i / 3]) continue;
                Vector3 vertex = actual[indices[i]];
                if (vertex.x < footprint.min.x - .03f || vertex.x > footprint.max.x + .03f
                    || vertex.z < footprint.min.z - .03f || vertex.z > footprint.max.z + .03f
                    || vertex.y > footprint.min.y + .03f)
                    return "Added native geometry extends above or outside the surveyed foundation.";
            }
            return null;
        }

        private static bool IsFinite(Vector3 point)
        {
            return !float.IsNaN(point.x) && !float.IsInfinity(point.x)
                && !float.IsNaN(point.y) && !float.IsInfinity(point.y)
                && !float.IsNaN(point.z) && !float.IsInfinity(point.z);
        }

        private static bool SameFace(Vector3[] expected, int a, Vector3[] actual, int[] indices, int b)
        {
            for (int first = 0; first < 3; first++)
            {
                if ((expected[a] - actual[indices[b + first]]).sqrMagnitude > .0009f) continue;
                Vector3 next = actual[indices[b + (first + 1) % 3]];
                Vector3 last = actual[indices[b + (first + 2) % 3]];
                if (((expected[a + 1] - next).sqrMagnitude <= .0009f && (expected[a + 2] - last).sqrMagnitude <= .0009f)
                    || ((expected[a + 1] - last).sqrMagnitude <= .0009f && (expected[a + 2] - next).sqrMagnitude <= .0009f)) return true;
            }
            return false;
        }

        internal static void Release()
        {
            OriginalTriangles.Clear();
            Surfaces.Clear();
        }
    }
}
