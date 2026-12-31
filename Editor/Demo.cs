using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CityGen
{
    /// <summary>A hilly terrain, box buildings and three cities.</summary>
    public static class Demo
    {
        const string Folder = "Assets/CityGenDemo";

        public static void Create(CityGenerator gen)
        {
            CityBuilder.Clear(gen);
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "CityGenDemo");

            var data = new TerrainData { heightmapResolution = 513 };
            data.size = new Vector3(1000, 100, 1000);
            data.SetDetailResolution(1024, 32);
            var heights = new float[513, 513];
            for (int j = 0; j < 513; j++)
                for (int i = 0; i < 513; i++)
                    heights[j, i] = Mathf.PerlinNoise(i / 130f + 3.1f, j / 130f + 7.7f) * 0.6f;
            data.SetHeights(0, 0, heights);
            AssetDatabase.CreateAsset(data, AssetDatabase.GenerateUniqueAssetPath(Folder + "/DemoTerrain.asset"));
            var terrain = Terrain.CreateTerrainGameObject(data);
            terrain.name = "Demo Terrain";
            terrain.transform.position = new Vector3(-500, 0, -500);
            Undo.RegisterCreatedObjectUndo(terrain, "Create Demo");

            Undo.RecordObject(gen, "Create Demo");
            gen.terrain = terrain;
            gen.buildings = new List<GameObject>();
            var sizes = new[] { new Vector3(10, 7, 10), new Vector3(14, 12, 10), new Vector3(12, 24, 12), new Vector3(14, 40, 14) };
            for (int i = 0; i < sizes.Length; i++)
            {
                var shade = 0.85f - i * 0.12f;
                var material = CityBuilder.Pick(null, "CG Demo " + i, new Color(shade, shade * 0.9f, 0.75f));
                AssetDatabase.CreateAsset(material, AssetDatabase.GenerateUniqueAssetPath($"{Folder}/House{i}.mat"));
                var root = new GameObject("House " + i);
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.transform.SetParent(root.transform);
                box.transform.localScale = sizes[i];
                box.transform.localPosition = new Vector3(0, sizes[i].y / 2, 0);
                box.GetComponent<Renderer>().sharedMaterial = material;
                gen.buildings.Add(PrefabUtility.SaveAsPrefabAsset(root, $"{Folder}/House{i}.prefab"));
                Object.DestroyImmediate(root);
            }

            foreach (var marker in gen.GetComponentsInChildren<CityMarker>()) Undo.DestroyObjectImmediate(marker.gameObject);
            var cities = new[] { new Vector3(-260, -200, 130), new Vector3(-90, -150, 100), new Vector3(240, 220, 140) };
            for (int i = 0; i < cities.Length; i++)
            {
                var go = new GameObject("City " + (i + 1));
                Undo.RegisterCreatedObjectUndo(go, "Create Demo");
                go.transform.SetParent(gen.transform);
                var p = new Vector3(cities[i].x, 0, cities[i].y);
                p.y = terrain.GetComponent<Terrain>().SampleHeight(p);
                go.transform.position = p;
                go.AddComponent<CityMarker>().radius = cities[i].z;
            }
            EditorUtility.SetDirty(gen);
        }
    }
}
