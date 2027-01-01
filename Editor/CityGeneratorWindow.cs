using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace CityGen
{
    public class CityGeneratorWindow : EditorWindow
    {
        Vector2 scroll;
        string status;
        bool autoUpdate;
        int signature;
        double changedAt = -1, nextCheck;
        int sculpts; // counts heightmap edits, however small

        [MenuItem("Tools/City Generator")]
        static void Open() => GetWindow<CityGeneratorWindow>("City Generator");

        void OnEnable()
        {
            EditorApplication.update += Tick;
            TerrainCallbacks.heightmapChanged += OnSculpt;
        }

        void OnDisable()
        {
            EditorApplication.update -= Tick;
            TerrainCallbacks.heightmapChanged -= OnSculpt;
        }

        void OnSculpt(Terrain terrain, RectInt region, bool synched) => sculpts++;
        void OnSelectionChange() => Repaint();

        static CityGenerator Find() =>
#if UNITY_2023_1_OR_NEWER
            FindAnyObjectByType<CityGenerator>();
#else
            FindObjectOfType<CityGenerator>();
#endif

        static CityGenerator Create()
        {
            var go = new GameObject("City Generator");
            Undo.RegisterCreatedObjectUndo(go, "Create City Generator");
            var gen = go.AddComponent<CityGenerator>();
            if (Terrain.activeTerrain != null) gen.terrain = Terrain.activeTerrain.gameObject;
            return gen;
        }

        void OnGUI()
        {
            var gen = Find();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (GUILayout.Button("Create Demo Scene"))
            {
                Demo.Create(gen != null ? gen : Create());
                GUIUtility.ExitGUI();
            }
            if (gen == null)
            {
                if (GUILayout.Button("Set Up City Generator In This Scene")) Create();
                EditorGUILayout.EndScrollView();
                return;
            }

            if (ProceduralTerrainTexturer.EnsureDefaultLayers(gen.textures))
                EditorUtility.SetDirty(gen);
            if (TreeScatterer.EnsureDefaults(gen.trees))
                EditorUtility.SetDirty(gen);
            var so = new SerializedObject(gen);
            so.Update();
            EditorGUILayout.PropertyField(so.FindProperty("terrain"));
            EditorGUILayout.PropertyField(so.FindProperty("buildings"), true);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Add City")) Add<CityMarker>(gen, "City");
            if (GUILayout.Button("Add Road")) Add<RoadPath>(gen, "Road");
            EditorGUILayout.EndHorizontal();

            DrawSelected();
            EditorGUILayout.Space();
            var settings = so.FindProperty("settings");
            var child = settings.Copy();
            var end = settings.GetEndProperty();
            for (bool enter = true; child.NextVisible(enter) && !SerializedProperty.EqualContents(child, end); enter = false)
                EditorGUILayout.PropertyField(child, true);
            EditorGUILayout.Space();
            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(so.FindProperty("textures"), new GUIContent("Procedural Terrain Textures"), true);
            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(so.FindProperty("trees"), new GUIContent("Procedural Trees"), true);
            EditorGUILayout.Space();
            foreach (var name in new[] { "streetMaterial", "highwayMaterial", "markingMaterial", "concreteMaterial", "groundMaterial" })
                EditorGUILayout.PropertyField(so.FindProperty(name));
            so.ApplyModifiedProperties();

            EditorGUILayout.Space();
            if (GUILayout.Button("Generate Cities", GUILayout.Height(30))) Run(gen);
            if (GUILayout.Button("Apply Textures Only"))
            {
                try { status = CityBuilder.ApplyTexturesOnly(gen); }
                catch (InvalidOperationException e) { status = e.Message; Debug.LogWarning("CityGen: " + e.Message); }
            }
            if (GUILayout.Button("Apply Trees Only"))
            {
                try { status = CityBuilder.ApplyTreesOnly(gen); }
                catch (InvalidOperationException e) { status = e.Message; Debug.LogWarning("CityGen: " + e.Message); }
            }
            bool was = autoUpdate;
            autoUpdate = EditorGUILayout.Toggle("Auto Update", autoUpdate);
            if (autoUpdate && !was) signature = 0;
            if (GUILayout.Button("Clear"))
            {
                autoUpdate = false;
                CityBuilder.Clear(gen);
                status = null;
            }
            if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.Info);
            EditorGUILayout.EndScrollView();
        }

        static void DrawSelected()
        {
            var go = Selection.activeGameObject;
            if (go == null) return;
            Component selected = go.GetComponent<CityMarker>();
            if (selected == null) selected = go.GetComponent<RoadPath>();
            if (selected == null) return;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Selected: " + go.name, EditorStyles.boldLabel);
            var so = new SerializedObject(selected);
            var p = so.GetIterator();
            for (bool enter = true; p.NextVisible(enter); enter = false)
                if (p.name != "m_Script") EditorGUILayout.PropertyField(p, true);
            so.ApplyModifiedProperties();
        }

        static void Add<T>(CityGenerator gen, string label) where T : Component
        {
            var go = new GameObject($"{label} {gen.GetComponentsInChildren<T>().Length + 1}");
            Undo.RegisterCreatedObjectUndo(go, "Add " + label);
            go.AddComponent<T>();
            go.transform.SetParent(gen.transform);
            // place it where the scene view is looking
            var view = SceneView.lastActiveSceneView;
            var at = view != null ? view.pivot : Vector3.zero;
            var terrain = gen.output != null ? gen.output.GetComponentInChildren<Terrain>() : null;
            if (terrain == null && gen.terrain != null) terrain = gen.terrain.GetComponent<Terrain>();
            if (terrain != null) at.y = terrain.SampleHeight(at) + terrain.transform.position.y;
            go.transform.position = at;
            Selection.activeGameObject = go;
        }

        void Run(CityGenerator gen)
        {
            try
            {
                status = CityBuilder.Generate(gen);
                signature = Signature(gen);
            }
            catch (InvalidOperationException e)
            {
                status = e.Message;
                Debug.LogWarning("CityGen: " + e.Message);
            }
        }

        // Regenerates once things have been still for a moment.
        void Tick()
        {
            if (!autoUpdate || EditorApplication.isPlayingOrWillChangePlaymode || GUIUtility.hotControl != 0) return;
            double now = EditorApplication.timeSinceStartup;
            if (now < nextCheck) return;
            nextCheck = now + 0.25;
            var gen = Find();
            if (gen == null || gen.terrain == null) return;
            int current = Signature(gen);
            if (current == signature) { changedAt = -1; return; }
            if (changedAt < 0) { changedAt = now; return; }
            if (now - changedAt < 0.6) return;
            changedAt = -1;
            signature = current;
            Run(gen);
            Repaint();
        }

        int Signature(CityGenerator gen)
        {
            unchecked
            {
                int h = JsonUtility.ToJson(gen.settings).GetHashCode();
                Mix(JsonUtility.ToJson(gen.textures));
                void Mix(object o) => h = h * 31 + (o == null ? 0 : o.GetHashCode());
                Mix(JsonUtility.ToJson(gen.trees));
                Mix(gen.terrain);
                Mix(gen.terrain.transform.localToWorldMatrix);
                foreach (var b in gen.buildings) Mix(b);
                foreach (var m in gen.GetComponentsInChildren<CityMarker>()) Mix(m.transform.localToWorldMatrix + "|" + m.radius + "|" + m.connections);
                foreach (var r in gen.GetComponentsInChildren<RoadPath>())
                {
                    Mix(JsonUtility.ToJson(r));
                    Mix(r.transform.localToWorldMatrix);
                }
                Mix(sculpts);
                var filter = gen.terrain.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null)
                    foreach (var v in filter.sharedMesh.vertices) Mix(v);
                return h;
            }
        }
    }

    [CustomEditor(typeof(RoadPath))]
    class RoadPathEditor : Editor
    {
        void OnSceneGUI()
        {
            var road = (RoadPath)target;
            for (int i = 0; i < road.points.Count; i++)
            {
                EditorGUI.BeginChangeCheck();
                var p = Handles.PositionHandle(road.transform.TransformPoint(road.points[i]), Quaternion.identity);
                if (!EditorGUI.EndChangeCheck()) continue;
                Undo.RecordObject(road, "Move Road Point");
                road.points[i] = road.transform.InverseTransformPoint(p);
            }
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var road = (RoadPath)target;
            if (!GUILayout.Button("Extend Road")) return;
            Undo.RecordObject(road, "Extend Road");
            int n = road.points.Count;
            var step = n > 1 ? (road.points[n - 1] - road.points[n - 2]).normalized * 30 : Vector3.forward * 30;
            road.points.Add(n > 0 ? road.points[n - 1] + step : Vector3.zero);
        }
    }

    [CustomEditor(typeof(CityMarker))]
    class CityMarkerEditor : Editor
    {
        void OnSceneGUI()
        {
            var city = (CityMarker)target;
            EditorGUI.BeginChangeCheck();
            float r = Handles.RadiusHandle(Quaternion.identity, city.transform.position, city.radius);
            if (!EditorGUI.EndChangeCheck()) return;
            Undo.RecordObject(city, "City Radius");
            city.radius = Mathf.Max(10, r);
        }
    }
}
