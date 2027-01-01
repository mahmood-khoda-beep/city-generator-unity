using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace CityGen
{
    /// <summary>Reads the scene, runs the pipeline and writes the result back.</summary>
    public static class CityBuilder
    {
        public static string Generate(CityGenerator gen)
        {
            Validate(gen);
            Clear(gen);
            var s = gen.settings;
            var input = new CityInput { settings = s, terrain = ReadTerrain(gen.terrain, s.meshResolution) };

            foreach (var m in gen.GetComponentsInChildren<CityMarker>())
            {
                var right = m.transform.right;
                input.sites.Add(new Site
                {
                    pos = Flat(m.transform.position), radius = m.radius,
                    angle = Mathf.Atan2(right.z, right.x), connections = m.connections
                });
            }
            foreach (var path in gen.GetComponentsInChildren<RoadPath>())
            {
                var pts = new List<Vector2>();
                foreach (var p in path.WorldPolyline())
                    if (pts.Count == 0 || (Flat(p) - pts[pts.Count - 1]).magnitude > 0.05f) pts.Add(Flat(p));
                if (pts.Count > 1) input.drawn.Add((pts, path.width));
            }
            if (input.sites.Count == 0 && input.drawn.Count == 0)
                throw new InvalidOperationException("Add a city or a road first.");

            var models = gen.buildings.Where(b => b != null).Select(Model.Read).Where(m => m != null).ToList();
            if (input.sites.Count > 0 && models.Count == 0)
                throw new InvalidOperationException("Add at least one building prefab with a mesh.");
            input.models = models.Select(m => m.footprint).ToList();

            CityResult result;
            string trees = null;
            try
            {
                result = Pipeline.Run(input, (text, t) => EditorUtility.DisplayProgressBar("City Generator", text, t));
                EditorUtility.DisplayProgressBar("City Generator", "Creating objects", 0.95f);
                Write(gen, result, models);
                if (result.graded) ProceduralTerrainTexturer.SaveMaskData(gen, result.lines, result.cityAreas);
                if (gen.trees.enabled && gen.trees.applyOnGenerate)
                    trees = TreeScatterer.Plant(gen, CurrentGround(gen), result.lines, result.cityAreas);
            }
            finally { EditorUtility.ClearProgressBar(); }
            EditorSceneManager.MarkSceneDirty(gen.gameObject.scene);
            return $"{result.cityCount} cities, {result.highwayCount} highways, {result.junctionCount} junctions, " +
                   $"{result.buildings.Count} buildings, steepest highway {result.steepest * 100:0}%" +
                   (trees != null ? "\n" + trees : "");
        }

        public static void Clear(CityGenerator gen)
        {
            Undo.RecordObject(gen, "Clear City");
            TreeScatterer.Remove(gen); // before the grader puts back trees it took off roads
            TerrainGrader.Remove(gen);
            if (gen.terrainState != null)
            {
                Undo.RecordObject(gen.terrainState, "Clear City");
                gen.terrainState.savedRoadSegments.Clear();
                gen.terrainState.savedCityAreas.Clear();
                EditorUtility.SetDirty(gen.terrainState);
            }
            if (gen.output != null) Undo.DestroyObjectImmediate(gen.output);
            if (gen.hiddenTerrain != null)
            {
                Undo.RecordObject(gen.hiddenTerrain, "Clear City");
                gen.hiddenTerrain.SetActive(true);
                gen.hiddenTerrain = null;
            }
        }

        static void Validate(CityGenerator gen)
        {
            if (gen.terrain == null) throw new InvalidOperationException("Pick a terrain first.");
            if (gen.output != null && (gen.terrain == gen.output || gen.terrain.transform.IsChildOf(gen.output.transform)))
                throw new InvalidOperationException("Pick your original terrain, not the generated copy.");
            if (gen.terrain.GetComponent<Terrain>() == null &&
                (gen.terrain.GetComponent<MeshFilter>() == null || gen.terrain.GetComponent<MeshFilter>().sharedMesh == null))
                throw new InvalidOperationException("The terrain needs a Terrain or MeshFilter component.");
        }

        static Vector2 Flat(Vector3 p) => new Vector2(p.x, p.z);

        // ---------------------------------------------------------------- terrain

        static HeightGrid ReadTerrain(GameObject source, float resolution)
        {
            var terrain = source.GetComponent<Terrain>();
            if (terrain != null)
            {
                var data = terrain.terrainData;
                int n = data.heightmapResolution;
                var origin = terrain.transform.position;
                var grid = new HeightGrid(origin.x, origin.z, data.size.x / (n - 1), data.size.z / (n - 1), n, n);
                var heights = data.GetHeights(0, 0, n, n);
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        grid.h[j, i] = origin.y + heights[j, i] * data.size.y;
                        grid.valid[j, i] = true;
                    }
                return grid;
            }
            return ReadMesh(source.GetComponent<MeshFilter>(), resolution);
        }

        /// <summary>Resamples a mesh (world space) into a height grid.</summary>
        static HeightGrid ReadMesh(MeshFilter filter, float resolution)
        {
            var mesh = filter.sharedMesh;
            var v = mesh.vertices.Select(filter.transform.TransformPoint).ToArray();
            var t = mesh.triangles;
            float x0 = v.Min(p => p.x), x1 = v.Max(p => p.x), z0 = v.Min(p => p.z), z1 = v.Max(p => p.z);
            int nx = Mathf.Clamp(Mathf.CeilToInt((x1 - x0) / resolution) + 1, 2, 2049);
            int nz = Mathf.Clamp(Mathf.CeilToInt((z1 - z0) / resolution) + 1, 2, 2049);
            var grid = new HeightGrid(x0, z0, (x1 - x0) / (nx - 1), (z1 - z0) / (nz - 1), nx, nz);
            for (int k = 0; k < t.Length; k += 3)
            {
                Vector3 a = v[t[k]], b = v[t[k + 1]], c = v[t[k + 2]];
                float det = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
                if (Mathf.Abs(det) < 1e-8f) continue;
                int i0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.x, b.x, c.x) - x0) / grid.dx - 0.001f));
                int i1 = Mathf.Min(nx - 1, Mathf.FloorToInt((Mathf.Max(a.x, b.x, c.x) - x0) / grid.dx + 0.001f));
                int j0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.z, b.z, c.z) - z0) / grid.dz - 0.001f));
                int j1 = Mathf.Min(nz - 1, Mathf.FloorToInt((Mathf.Max(a.z, b.z, c.z) - z0) / grid.dz + 0.001f));
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        var p = grid.Point(i, j);
                        float wa = ((b.z - c.z) * (p.x - c.x) + (c.x - b.x) * (p.y - c.z)) / det;
                        float wb = ((c.z - a.z) * (p.x - c.x) + (a.x - c.x) * (p.y - c.z)) / det;
                        float wc = 1 - wa - wb;
                        if (wa < -0.001f || wb < -0.001f || wc < -0.001f) continue;
                        float y = wa * a.y + wb * b.y + wc * c.y;
                        if (!grid.valid[j, i] || y > grid.h[j, i]) grid.h[j, i] = y;
                        grid.valid[j, i] = true;
                    }
            }
            return grid;
        }

        public static string ApplyTexturesOnly(CityGenerator gen)
        {
            Validate(gen);
            if (gen.textures == null || !gen.textures.enabled)
                return "Enable procedural textures first.";
            var grid = ReadTerrain(gen.terrain, gen.settings.meshResolution);
            CollectMasks(gen, out var lines, out var cityAreas);
            var unityTerrain = gen.terrain.GetComponent<Terrain>();
            if (unityTerrain != null)
            {
                ProceduralTerrainTexturer.ApplyToUnityTerrain(gen, unityTerrain, grid, lines, cityAreas);
            }
            else
            {
                var mat = ProceduralTerrainTexturer.BakeMeshMaterial(gen, grid, lines, cityAreas);
                if (mat != null && gen.output != null)
                {
                    var copy = gen.output.transform.Find("CityGen Terrain");
                    var r = copy != null ? copy.GetComponent<MeshRenderer>() : null;
                    if (r != null) r.sharedMaterial = mat;
                }
            }
            EditorSceneManager.MarkSceneDirty(gen.gameObject.scene);
            return "Procedural terrain textures applied.";
        }

        public static string ApplyTreesOnly(CityGenerator gen)
        {
            Validate(gen);
            CollectMasks(gen, out var lines, out var cityAreas);
            var report = TreeScatterer.Plant(gen, CurrentGround(gen), lines, cityAreas);
            EditorSceneManager.MarkSceneDirty(gen.gameObject.scene);
            return report;
        }

        /// <summary>The ground as it is now: the graded copy of a mesh terrain if there is one.</summary>
        static HeightGrid CurrentGround(CityGenerator gen)
        {
            var copy = gen.output != null ? gen.output.transform.Find("CityGen Terrain") : null;
            return ReadTerrain(copy != null ? copy.gameObject : gen.terrain, gen.settings.meshResolution);
        }

        /// <summary>Roads and city circles, for painting textures and keeping trees off them.</summary>
        static void CollectMasks(CityGenerator gen, out List<Line> lines,
            out List<(Vector2 center, float radius)> cityAreas)
        {
            lines = new List<Line>();
            cityAreas = new List<(Vector2 center, float radius)>();

            // Reuse generated streets/highways & city areas when available so Apply Textures Only covers all roads
            if (gen.terrainState != null && gen.terrainState.savedRoadSegments != null && gen.terrainState.savedRoadSegments.Count > 0)
            {
                foreach (var seg in gen.terrainState.savedRoadSegments)
                    lines.Add(new Line(new List<Vector2> { seg.a, seg.b }, seg.width, seg.kind));
            }
            if (gen.terrainState != null && gen.terrainState.savedCityAreas != null && gen.terrainState.savedCityAreas.Count > 0)
            {
                foreach (var area in gen.terrainState.savedCityAreas)
                    cityAreas.Add((area.center, area.radius));
            }
            else
            {
                foreach (var m in gen.GetComponentsInChildren<CityMarker>())
                    cityAreas.Add((Flat(m.transform.position), m.radius));
            }
            foreach (var path in gen.GetComponentsInChildren<RoadPath>())
            {
                var pts = path.WorldPolyline().Select(Flat).ToList();
                if (pts.Count > 1) lines.Add(new Line(pts, path.width > 0 ? path.width : gen.settings.streetWidth, 2));
            }
        }

        static void WriteTerrain(CityGenerator gen, CityResult result, Transform parent)
        {
            var grid = result.terrain;
            var source = gen.terrain.GetComponent<Terrain>();
            if (source != null)
            {
                TerrainGrader.Apply(gen, source, grid, result.lines);
                if (gen.textures != null && gen.textures.enabled && gen.textures.applyOnGenerate)
                    ProceduralTerrainTexturer.ApplyToUnityTerrain(gen, source, grid, result.lines, result.cityAreas);
                return;
            }
            var data = new MeshData();
            for (int j = 0; j < grid.nz; j++)
                for (int i = 0; i < grid.nx; i++)
                {
                    var p = grid.Point(i, j);
                    data.vertices.Add(new Vector3(p.x, grid.h[j, i], p.y));
                    data.uvs.Add(new Vector2(i / (float)(grid.nx - 1), j / (float)(grid.nz - 1)));
                }
            for (int j = 0; j < grid.nz - 1; j++)
                for (int i = 0; i < grid.nx - 1; i++)
                {
                    if (!(grid.valid[j, i] && grid.valid[j, i + 1] && grid.valid[j + 1, i] && grid.valid[j + 1, i + 1])) continue;
                    int k = j * grid.nx + i;
                    data.triangles.AddRange(new[] { k, k + grid.nx + 1, k + 1, k, k + grid.nx, k + grid.nx + 1 });
                }
            var renderer = gen.terrain.GetComponent<MeshRenderer>();
            Material baked = (gen.textures != null && gen.textures.enabled && gen.textures.applyOnGenerate)
                ? ProceduralTerrainTexturer.BakeMeshMaterial(gen, grid, result.lines, result.cityAreas) : null;
            var mat = baked != null ? baked
                : (renderer != null && renderer.sharedMaterial != null ? renderer.sharedMaterial
                   : Pick(gen.groundMaterial, "CG Ground", new Color(0.25f, 0.4f, 0.18f)));
            var copy = MeshObject("CityGen Terrain", data, mat, parent, true);
            copy.name = "CityGen Terrain";
            copy.layer = gen.terrain.layer;
            copy.transform.SetParent(parent, true);

            Undo.RecordObject(gen, "Generate Cities");
            Undo.RecordObject(gen.terrain, "Generate Cities");
            gen.hiddenTerrain = gen.terrain;
            gen.terrain.SetActive(false);
        }

        // ---------------------------------------------------------------- objects

        class Model
        {
            public GameObject source;
            public Quaternion basis;
            public Vector3 offset; // footprint centre at ground level, after basis and scale
            public Footprint footprint;

            public static Model Read(GameObject go)
            {
                // drop the model's own yaw so its +Z is the front
                var rotation = go.transform.rotation;
                var f = rotation * Vector3.forward;
                if (new Vector2(f.x, f.z).magnitude > 0.1f)
                    rotation = Quaternion.Euler(0, -Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 0) * rotation;
                var toModel = Matrix4x4.TRS(Vector3.zero, rotation, go.transform.lossyScale);
                var rootInverse = go.transform.worldToLocalMatrix;
                bool any = false;
                var bounds = new Bounds();
                void Add(Mesh mesh, Transform at)
                {
                    if (mesh == null) return;
                    var m = toModel * rootInverse * at.localToWorldMatrix;
                    var b = mesh.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        var corner = m.MultiplyPoint3x4(new Vector3(
                            (i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z));
                        if (!any) { bounds = new Bounds(corner, Vector3.zero); any = true; }
                        else bounds.Encapsulate(corner);
                    }
                }
                foreach (var m in go.GetComponentsInChildren<MeshFilter>()) Add(m.sharedMesh, m.transform);
                foreach (var m in go.GetComponentsInChildren<SkinnedMeshRenderer>()) Add(m.sharedMesh, m.transform);
                if (!any) return null;
                return new Model
                {
                    source = go,
                    basis = rotation,
                    offset = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z),
                    footprint = new Footprint { width = bounds.size.x, depth = bounds.size.z, height = bounds.size.y }
                };
            }
        }

        static void Write(CityGenerator gen, CityResult result, List<Model> models)
        {
            var root = new GameObject("CityGen Output");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, gen.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(root, "Generate Cities");
            Undo.RecordObject(gen, "Generate Cities");
            gen.output = root;
            if (result.graded) WriteTerrain(gen, result, root.transform);

            var asphalt = Pick(gen.streetMaterial, "CG Street", new Color(0.18f, 0.18f, 0.2f));
            var dark = Pick(gen.highwayMaterial, "CG Highway", new Color(0.11f, 0.11f, 0.13f));
            var paint = Pick(gen.markingMaterial, "CG Marking", new Color(0.9f, 0.85f, 0.65f));
            var concrete = Pick(gen.concreteMaterial, "CG Concrete", new Color(0.53f, 0.52f, 0.5f));
            bool collide = gen.settings.meshColliders;
            MeshObject("CG Streets", result.streets, asphalt, root.transform, collide);
            MeshObject("CG Highways", result.highways, dark, root.transform, collide);
            MeshObject("CG Junction Surfaces", result.junctions, asphalt, root.transform, collide);
            MeshObject("CG Junction Kerbs", result.kerbs, concrete, root.transform, collide);
            MeshObject("CG Markings", result.markings, paint, root.transform, false);
            MeshObject("CG Foundations", result.foundations, concrete, root.transform, collide);

            var group = new GameObject("CG Buildings").transform;
            group.SetParent(root.transform);
            foreach (var p in result.buildings)
            {
                var model = models[p.model];
                var go = PrefabUtility.IsPartOfPrefabAsset(model.source)
                    ? (GameObject)PrefabUtility.InstantiatePrefab(model.source, gen.gameObject.scene)
                    : UnityEngine.Object.Instantiate(model.source);
                go.SetActive(true);
                var turn = Quaternion.Euler(0, p.yaw, 0);
                float scale = gen.settings.buildingScale;
                go.transform.SetParent(group);
                go.transform.localScale = model.source.transform.lossyScale * scale;
                go.transform.SetPositionAndRotation(
                    new Vector3(p.pos.x, p.top, p.pos.y) - turn * (model.offset * scale), turn * model.basis);
            }
        }

        static GameObject MeshObject(string name, MeshData data, Material material, Transform parent, bool collider)
        {
            if (data.triangles.Count == 0) return null;
            var mesh = new Mesh { name = name, indexFormat = data.vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(data.vertices);
            mesh.SetUVs(0, data.uvs);
            mesh.SetTriangles(data.triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            var go = new GameObject(name);
            go.transform.SetParent(parent);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            if (collider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            return go;
        }

        /// <summary>The user's material, or a plain one for the active render pipeline.</summary>
        public static Material Pick(Material chosen, string name, Color color)
        {
            if (chosen != null) return chosen;
            var pipeline = GraphicsSettings.currentRenderPipeline;
            var shader = pipeline != null ? pipeline.defaultMaterial.shader : Shader.Find("Standard");
            var mat = new Material(shader) { name = name };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.1f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.1f);
            return mat;
        }
    }
}
