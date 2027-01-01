using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace CityGen
{
    /// <summary>
    /// Plants tree layers by height and slope: terrain trees on a Unity Terrain, prefab copies on a mesh.
    /// Only the trees planted here are ever removed, so trees you paint yourself are kept.
    /// </summary>
    public static class TreeScatterer
    {
        const int MaxTerrainTrees = 200000;
        const int MaxObjectTrees = 20000;
        const string GroupName = "CG Trees";

        struct Spot
        {
            public int layer;
            public Vector2 pos;
            public float height, scale, yaw;
        }

        /// <summary>A list element added to an empty list in the Inspector starts as all zeros.</summary>
        public static bool EnsureDefaults(TreeSettings cfg)
        {
            bool changed = false;
            foreach (var layer in cfg.layers)
            {
                if (layer.scaleRange != Vector2.zero) continue;
                var d = new TreeLayer();
                layer.enabled = d.enabled;
                layer.density = d.density;
                layer.heightRange = d.heightRange;
                layer.slopeRange = d.slopeRange;
                layer.scaleRange = d.scaleRange;
                layer.randomRotation = d.randomRotation;
                layer.noiseMask = d.noiseMask;
                changed = true;
            }
            return changed;
        }

        /// <summary>Replaces previously planted trees. Returns a short report.</summary>
        public static string Plant(CityGenerator gen, HeightGrid grid, List<Line> lines,
            List<(Vector2 center, float radius)> cityAreas)
        {
            Remove(gen);
            var cfg = gen.trees;
            if (cfg == null || !cfg.enabled) return "Trees are disabled.";
            EnsureDefaults(cfg);

            var unityTerrain = gen.terrain.GetComponent<Terrain>();
            var layers = new List<TreeLayer>();
            foreach (var layer in cfg.layers)
            {
                if (!layer.enabled || layer.prefab == null || layer.density <= 0) continue;
                if (unityTerrain != null && !IsTerrainTree(layer.prefab))
                {
                    Debug.LogWarning($"CityGen: tree layer '{layer.name}' skipped. Use a prefab asset " +
                                     "with a MeshRenderer or LODGroup on its root.", layer.prefab);
                    continue;
                }
                layers.Add(layer);
            }
            if (layers.Count == 0) return "No trees: add a prefab to a tree layer.";

            int limit = unityTerrain != null ? MaxTerrainTrees : MaxObjectTrees;
            var spots = Scatter(gen, grid, layers, lines, cityAreas, limit);
            if (unityTerrain != null) AddToTerrain(gen, unityTerrain, layers, spots);
            else AddObjects(gen, layers, spots);
            return $"{spots.Count} trees" + (spots.Count >= limit ? " (limit reached: lower the density)" : "");
        }

        static bool IsTerrainTree(GameObject prefab) =>
            PrefabUtility.IsPartOfPrefabAsset(prefab) &&
            (prefab.GetComponent<MeshRenderer>() != null || prefab.GetComponent<LODGroup>() != null);

        static List<Spot> Scatter(CityGenerator gen, HeightGrid grid, List<TreeLayer> layers,
            List<Line> lines, List<(Vector2 center, float radius)> cityAreas, int limit)
        {
            var cfg = gen.trees;
            var roads = new SegmentIndex(30);
            foreach (var line in lines)
                for (int i = 1; i < line.pts.Count; i++) roads.Add(line.pts[i - 1], line.pts[i], line.width * 0.5f);

            var buildings = new List<Rect>();
            var group = gen.output != null ? gen.output.transform.Find("CG Buildings") : null;
            if (group != null)
                foreach (var r in group.GetComponentsInChildren<Renderer>())
                {
                    var b = r.bounds;
                    float c = cfg.buildingClearance;
                    buildings.Add(Rect.MinMaxRect(b.min.x - c, b.min.z - c, b.max.x + c, b.max.z + c));
                }
            var built = new Hash2D<Rect>(30);
            foreach (var r in buildings) built.Add(r, r.xMin, r.yMin, r.xMax, r.yMax);

            float minH = float.MaxValue, maxH = float.MinValue;
            for (int j = 0; j < grid.nz; j++)
                for (int i = 0; i < grid.nx; i++)
                {
                    if (!grid.valid[j, i]) continue;
                    minH = Mathf.Min(minH, grid.h[j, i]);
                    maxH = Mathf.Max(maxH, grid.h[j, i]);
                }
            float span = Mathf.Max(0.001f, maxH - minH);

            var terrain = gen.terrain.GetComponent<Terrain>();
            var min = grid.Min;
            var size = grid.Max - min;
            float gap = cfg.minSpacing;
            var planted = new Hash2D<Vector2>(Mathf.Max(1f, gap));
            var spots = new List<Spot>();

            for (int k = 0; k < layers.Count; k++)
            {
                var layer = layers[k];
                var random = new System.Random(unchecked(cfg.seed * 7919 + k));
                float Next() => (float)random.NextDouble();
                int noiseSeed = cfg.seed + cfg.layers.IndexOf(layer); // matches the preview
                // one candidate per cell, jittered, so trees cover the ground evenly
                float cell = Mathf.Sqrt(10000f / layer.density);
                int nx = Mathf.CeilToInt(size.x / cell), nz = Mathf.CeilToInt(size.y / cell);

                for (int j = 0; j < nz; j++)
                    for (int i = 0; i < nx; i++)
                    {
                        if (spots.Count >= limit) return spots;
                        var p = min + new Vector2((i + Next()) * cell, (j + Next()) * cell);
                        float chance = Next(), scale = Next(), yaw = Next();

                        var height = grid.Height(p.x, p.y);
                        if (!height.HasValue) continue; // outside the terrain or in a hole
                        float h = (height.Value - minH) / span;
                        if (h < layer.heightRange.x - 1e-4f || h > layer.heightRange.y + 1e-4f) continue;
                        float slope = terrain != null
                            ? terrain.terrainData.GetSteepness((p.x - min.x) / size.x, (p.y - min.y) / size.y)
                            : Slope(grid, p);
                        if (slope < layer.slopeRange.x - 1e-3f || slope > layer.slopeRange.y + 1e-3f) continue;
                        if (chance > layer.noiseMask.Evaluate(p.x, p.y, noiseSeed)) continue;
                        if (roads.Hit(p, cfg.roadClearance)) continue;
                        if (cfg.avoidCities && cityAreas.Any(a => (p - a.center).sqrMagnitude < a.radius * a.radius)) continue;
                        if (built.At(p).Any(r => r.Contains(p))) continue;
                        if (gap > 0)
                        {
                            if (planted.Query(p.x - gap, p.y - gap, p.x + gap, p.y + gap)
                                    .Any(q => (p - q).sqrMagnitude < gap * gap)) continue;
                            planted.Add(p, p.x, p.y, p.x, p.y);
                        }

                        spots.Add(new Spot
                        {
                            layer = k, pos = p, height = height.Value,
                            scale = Mathf.Lerp(layer.scaleRange.x, layer.scaleRange.y, scale),
                            yaw = layer.randomRotation ? yaw * 360f : 0f
                        });
                    }
            }
            return spots;
        }

        static float Slope(HeightGrid grid, Vector2 p)
        {
            float dx = Mathf.Max(0.5f, grid.dx), dz = Mathf.Max(0.5f, grid.dz);
            float gx = (grid.HeightOrNear(p.x + dx, p.y) - grid.HeightOrNear(p.x - dx, p.y)) / (2 * dx);
            float gz = (grid.HeightOrNear(p.x, p.y + dz) - grid.HeightOrNear(p.x, p.y - dz)) / (2 * dz);
            return Mathf.Atan(Mathf.Sqrt(gx * gx + gz * gz)) * Mathf.Rad2Deg;
        }

        // ---------------------------------------------------------------- Unity Terrain

        static void AddToTerrain(CityGenerator gen, Terrain terrain, List<TreeLayer> layers, List<Spot> spots)
        {
            if (spots.Count == 0) return;
            var data = terrain.terrainData;
            var state = ProceduralTerrainTexturer.EnsureState(gen, data);
            Undo.RegisterCompleteObjectUndo(new Object[] { data, state }, "Plant Trees");

            var prototypes = data.treePrototypes.ToList();
            var index = new int[layers.Count];
            for (int k = 0; k < layers.Count; k++)
            {
                var prefab = layers[k].prefab;
                int at = prototypes.FindIndex(t => t.prefab == prefab);
                if (at < 0)
                {
                    at = prototypes.Count;
                    prototypes.Add(new TreePrototype { prefab = prefab });
                    state.addedTreePrefabs.Add(prefab);
                }
                index[k] = at;
            }
            data.treePrototypes = prototypes.ToArray();
            data.RefreshPrototypes();

            var origin = terrain.transform.position;
            var existing = data.treeInstances;
            var before = new HashSet<Vector2>(existing.Select(Key));
            var added = spots.Select(s => new TreeInstance
            {
                position = new Vector3((s.pos.x - origin.x) / data.size.x, 0, (s.pos.y - origin.z) / data.size.z),
                prototypeIndex = index[s.layer],
                widthScale = s.scale,
                heightScale = s.scale,
                rotation = s.yaw * Mathf.Deg2Rad,
                color = Color.white,
                lightmapColor = Color.white
            });
            data.SetTreeInstances(existing.Concat(added).ToArray(), true);

            // remember them as stored, which may be rounded
            state.treeData = data;
            state.plantedTrees = data.treeInstances.Select(Key).Where(p => !before.Contains(p)).ToList();
            EditorUtility.SetDirty(state);
            EditorUtility.SetDirty(data);
        }

        static Vector2 Key(TreeInstance tree) => new Vector2(tree.position.x, tree.position.z);

        /// <summary>Takes out the trees planted on a Unity Terrain (mesh trees go with the output object).</summary>
        public static void Remove(CityGenerator gen)
        {
            var group = gen.output != null ? gen.output.transform.Find(GroupName) : null;
            if (group != null) Undo.DestroyObjectImmediate(group.gameObject);

            var state = gen.terrainState;
            if (state == null || state.treeData == null) return;
            var data = state.treeData;
            Undo.RegisterCompleteObjectUndo(new Object[] { data, state }, "Remove Trees");

            var planted = new HashSet<Vector2>(state.plantedTrees);
            var keep = data.treeInstances.Where(t => !planted.Contains(Key(t))).ToArray();
            data.SetTreeInstances(keep, false);

            // drop the prototypes we added, unless you have painted with them since
            var prototypes = data.treePrototypes.ToList();
            foreach (var prefab in state.addedTreePrefabs)
            {
                int at = prototypes.FindLastIndex(t => t.prefab == prefab);
                if (at < 0 || keep.Any(t => t.prototypeIndex == at) ||
                    state.removedTrees.Any(t => t.prototypeIndex == at)) continue;
                for (int i = 0; i < keep.Length; i++)
                    if (keep[i].prototypeIndex > at) keep[i].prototypeIndex--;
                for (int i = 0; i < state.removedTrees.Count; i++)
                {
                    var tree = state.removedTrees[i];
                    if (tree.prototypeIndex > at) tree.prototypeIndex--;
                    state.removedTrees[i] = tree;
                }
                prototypes.RemoveAt(at);
                data.SetTreeInstances(keep, false);
                data.treePrototypes = prototypes.ToArray();
            }
            data.RefreshPrototypes();

            state.plantedTrees.Clear();
            state.addedTreePrefabs.Clear();
            state.treeData = null;
            EditorUtility.SetDirty(state);
            EditorUtility.SetDirty(data);
        }

        // ---------------------------------------------------------------- mesh terrain

        static void AddObjects(CityGenerator gen, List<TreeLayer> layers, List<Spot> spots)
        {
            if (gen.output == null)
            {
                Undo.RecordObject(gen, "Plant Trees");
                gen.output = new GameObject("CityGen Output");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(gen.output, gen.gameObject.scene);
                Undo.RegisterCreatedObjectUndo(gen.output, "Plant Trees");
            }
            var group = new GameObject(GroupName);
            group.transform.SetParent(gen.output.transform);
            Undo.RegisterCreatedObjectUndo(group, "Plant Trees");

            foreach (var spot in spots)
            {
                var prefab = layers[spot.layer].prefab;
                var go = PrefabUtility.IsPartOfPrefabAsset(prefab)
                    ? (GameObject)PrefabUtility.InstantiatePrefab(prefab, gen.gameObject.scene)
                    : Object.Instantiate(prefab);
                go.transform.SetParent(group.transform);
                go.transform.SetPositionAndRotation(new Vector3(spot.pos.x, spot.height, spot.pos.y),
                    Quaternion.Euler(0, spot.yaw, 0) * prefab.transform.rotation);
                go.transform.localScale = prefab.transform.localScale * spot.scale;
            }
        }
    }
}
