using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace CityGen
{
    /// <summary>Grades your Unity Terrain in place, and can take the city back out while keeping sculpting.</summary>
    public static class TerrainGrader
    {
        const string AssetFolder = "Assets/CityGenGenerated";

        public static void Apply(CityGenerator gen, Terrain terrain, HeightGrid grid, List<Line> lines)
        {
            var data = terrain.terrainData;
            var state = gen.terrainState;
            if (state == null)
            {
                if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets", "CityGenGenerated");
                state = ScriptableObject.CreateInstance<TerrainState>();
                AssetDatabase.CreateAsset(state, AssetDatabase.GenerateUniqueAssetPath(AssetFolder + "/TerrainState.asset"));
            }
            Undo.RecordObject(gen, "Generate Cities");
            Undo.RegisterCompleteObjectUndo(new Object[] { data, state }, "Generate Cities");
            Undo.RecordObject(terrain.transform, "Generate Cities");
            gen.terrainState = state;
            gen.gradedTerrain = terrain.gameObject;

            state.data = data;
            state.originalY = terrain.transform.position.y;
            state.originalHeight = data.size.y;
            state.ground = Read(terrain);
            var target = new float[state.ground.Length];
            for (int j = 0; j < grid.nz; j++)
                for (int i = 0; i < grid.nx; i++) target[j * grid.nx + i] = grid.h[j, i];
            Write(terrain, target, state.originalY, state.originalHeight);
            state.graded = Read(terrain); // read back: the heightmap rounds values

            state.removedTrees.Clear();
            if (gen.settings.removeTreesOnRoads) RemoveTrees(terrain, state, lines);
            state.applied = true;
            EditorUtility.SetDirty(state);
            EditorUtility.SetDirty(data);
        }

        public static void Remove(CityGenerator gen)
        {
            ProceduralTerrainTexturer.RestoreUnityTerrain(gen);
            var state = gen.terrainState;
            if (state == null || !state.applied || gen.gradedTerrain == null) return;
            var terrain = gen.gradedTerrain.GetComponent<Terrain>();
            if (terrain == null || terrain.terrainData != state.data) return;
            var data = state.data;
            Undo.RegisterCompleteObjectUndo(new Object[] { data, state }, "Clear City");
            Undo.RecordObject(terrain.transform, "Clear City");

            var current = Read(terrain);
            if (current.Length == state.ground.Length) // else the resolution was changed: keep it as it is
                Write(terrain, TerrainEdits.Merge(state.ground, state.graded, current), state.originalY, state.originalHeight);
            if (state.removedTrees.Count > 0)
                data.SetTreeInstances(data.treeInstances.Concat(state.removedTrees).ToArray(), true);
            state.removedTrees.Clear();
            state.applied = false;
            EditorUtility.SetDirty(state);
            EditorUtility.SetDirty(data);
        }

        static float[] Read(Terrain terrain)
        {
            var data = terrain.terrainData;
            int n = data.heightmapResolution;
            var heights = data.GetHeights(0, 0, n, n);
            var result = new float[n * n];
            float y = terrain.transform.position.y;
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++) result[j * n + i] = y + heights[j, i] * data.size.y;
            return result;
        }

        /// <summary>Writes world heights, widening the height range only if a cut or fill needs it.</summary>
        static void Write(Terrain terrain, float[] world, float baseY, float baseHeight)
        {
            var data = terrain.terrainData;
            int n = data.heightmapResolution;
            float lo = Mathf.Min(baseY, world.Min()), hi = Mathf.Max(baseY + baseHeight, world.Max());
            var position = terrain.transform.position;
            terrain.transform.position = new Vector3(position.x, lo, position.z);
            data.size = new Vector3(data.size.x, hi - lo, data.size.z);
            var heights = new float[n, n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++) heights[j, i] = (world[j * n + i] - lo) / (hi - lo);
            data.SetHeights(0, 0, heights);
        }

        static void RemoveTrees(Terrain terrain, TerrainState state, List<Line> lines)
        {
            var roads = new SegmentIndex(30);
            foreach (var line in lines)
                for (int i = 1; i < line.pts.Count; i++) roads.Add(line.pts[i - 1], line.pts[i], line.width * 0.5f);
            var data = terrain.terrainData;
            var origin = terrain.transform.position;
            var keep = new List<TreeInstance>();
            foreach (var tree in data.treeInstances)
            {
                var at = new Vector2(origin.x + tree.position.x * data.size.x, origin.z + tree.position.z * data.size.z);
                if (roads.Hit(at, 2)) state.removedTrees.Add(tree);
                else keep.Add(tree);
            }
            data.SetTreeInstances(keep.ToArray(), true);
        }
    }
}
