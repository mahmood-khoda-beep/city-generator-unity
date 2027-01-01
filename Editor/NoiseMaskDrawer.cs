using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace CityGen
{
    /// <summary>The noise mask fields plus a top down black and white preview over the terrain.</summary>
    [CustomPropertyDrawer(typeof(NoiseMaskSettings))]
    public class NoiseMaskDrawer : PropertyDrawer
    {
        const int Resolution = 192;
        const float PreviewSize = 192f;

        class Preview
        {
            public Texture2D texture;
            public string key;
        }

        static readonly Dictionary<string, Preview> previews = new Dictionary<string, Preview>();

        static bool ShowPreview(SerializedProperty p) => p.isExpanded && p.FindPropertyRelative("enabled").boolValue;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            float h = EditorGUI.GetPropertyHeight(property, label, true);
            if (ShowPreview(property))
                h += PreviewSize + EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing * 2;
            return h;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            float line = EditorGUIUtility.singleLineHeight, gap = EditorGUIUtility.standardVerticalSpacing;
            var row = new Rect(position.x, position.y, position.width, line);
            property.isExpanded = EditorGUI.Foldout(row, property.isExpanded, label, true);
            if (!property.isExpanded) return;

            EditorGUI.indentLevel++;
            var child = property.Copy();
            var end = property.GetEndProperty();
            float y = row.yMax + gap;
            for (bool enter = true; child.NextVisible(enter) && !SerializedProperty.EqualContents(child, end); enter = false)
            {
                float h = EditorGUI.GetPropertyHeight(child, true);
                EditorGUI.PropertyField(new Rect(position.x, y, position.width, h), child, true);
                y += h + gap;
            }

            if (ShowPreview(property))
            {
                var area = Area(property);
                var caption = EditorGUI.IndentedRect(new Rect(position.x, y, position.width, line));
                EditorGUI.LabelField(new Rect(position.x, y, position.width, line),
                    $"Preview: {area.width:0} x {area.height:0} m (white = full, black = none)", EditorStyles.miniLabel);
                var box = new Rect(caption.x, y + line + gap, Mathf.Min(PreviewSize, caption.width), PreviewSize);
                if (Event.current.type == EventType.Repaint)
                    GUI.DrawTexture(box, Texture(property, area), ScaleMode.ScaleToFit, false);
            }
            EditorGUI.indentLevel--;
        }

        /// <summary>The terrain's footprint in world XZ, or 500 m square without one.</summary>
        static Rect Area(SerializedProperty property)
        {
            var gen = property.serializedObject.targetObject as CityGenerator;
            if (gen != null && gen.terrain != null)
            {
                var terrain = gen.terrain.GetComponent<Terrain>();
                if (terrain != null && terrain.terrainData != null)
                {
                    var at = terrain.transform.position;
                    var size = terrain.terrainData.size;
                    return new Rect(at.x, at.z, size.x, size.z);
                }
                var filter = gen.terrain.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null)
                {
                    var b = filter.sharedMesh.bounds;
                    var m = gen.terrain.transform.localToWorldMatrix;
                    var world = new Bounds(m.MultiplyPoint3x4(b.min), Vector3.zero);
                    for (int i = 1; i < 8; i++)
                        world.Encapsulate(m.MultiplyPoint3x4(new Vector3(
                            (i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z)));
                    return Rect.MinMaxRect(world.min.x, world.min.z, world.max.x, world.max.z);
                }
            }
            return new Rect(0, 0, 500, 500);
        }

        /// <summary>The seed the painter or tree planter uses for this layer.</summary>
        static int Seed(SerializedProperty property)
        {
            var path = property.propertyPath;
            var so = property.serializedObject;
            bool trees = path.StartsWith("trees.");
            var root = so.FindProperty(trees ? "trees.seed" : "textures.seed");
            int seed = root != null ? root.intValue : 1;
            if (path.Contains("roadCityLayers")) return seed + 193;
            if (!trees) return seed;
            var index = Regex.Match(path, @"data\[(\d+)\]");
            return index.Success ? seed + int.Parse(index.Groups[1].Value) : seed;
        }

        static Texture2D Texture(SerializedProperty p, Rect area)
        {
            var noise = new NoiseMaskSettings
            {
                enabled = true,
                scale = p.FindPropertyRelative("scale").floatValue,
                octaves = p.FindPropertyRelative("octaves").intValue,
                persistence = p.FindPropertyRelative("persistence").floatValue,
                lacunarity = p.FindPropertyRelative("lacunarity").floatValue,
                offset = p.FindPropertyRelative("offset").vector2Value,
                threshold = p.FindPropertyRelative("threshold").floatValue,
                contrast = p.FindPropertyRelative("contrast").floatValue,
                strength = p.FindPropertyRelative("strength").floatValue,
                invert = p.FindPropertyRelative("invert").boolValue
            };
            int seed = Seed(p);

            string id = p.serializedObject.targetObject.GetInstanceID() + p.propertyPath;
            if (!previews.TryGetValue(id, out var preview)) previews[id] = preview = new Preview();
            string key = JsonUtility.ToJson(noise) + seed + area;
            if (preview.texture != null && preview.key == key) return preview.texture;

            float longest = Mathf.Max(1f, area.width, area.height);
            int w = Mathf.Max(1, Mathf.RoundToInt(Resolution * area.width / longest));
            int h = Mathf.Max(1, Mathf.RoundToInt(Resolution * area.height / longest));
            if (preview.texture != null) Object.DestroyImmediate(preview.texture);
            preview.texture = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color[w * h];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    float v = noise.Evaluate(area.x + (i + 0.5f) / w * area.width,
                                             area.y + (j + 0.5f) / h * area.height, seed);
                    pixels[j * w + i] = new Color(v, v, v, 1f);
                }
            preview.texture.SetPixels(pixels);
            preview.texture.Apply();
            preview.key = key;
            return preview.texture;
        }
    }
}
