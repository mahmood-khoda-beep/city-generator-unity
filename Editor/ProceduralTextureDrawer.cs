using UnityEditor;
using UnityEngine;

namespace CityGen
{
    [CustomPropertyDrawer(typeof(MinMaxRangeAttribute))]
    public class MinMaxRangeDrawer : PropertyDrawer
    {
        const float FieldWidth = 48f;
        const float Padding = 4f;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.Vector2)
            {
                EditorGUI.LabelField(position, label.text, "Use [MinMaxRange] with Vector2.");
                return;
            }

            var range = (MinMaxRangeAttribute)attribute;
            Vector2 val = property.vector2Value;
            float minVal = Mathf.Clamp(val.x, range.min, range.max);
            float maxVal = Mathf.Clamp(Mathf.Max(val.y, minVal), range.min, range.max);

            EditorGUI.BeginProperty(position, label, property);
            position = EditorGUI.PrefixLabel(position, GUIUtility.GetControlID(FocusType.Passive), label);

            float sliderWidth = Mathf.Max(20f, position.width - FieldWidth * 2f - Padding * 2f);
            var minRect = new Rect(position.x, position.y, FieldWidth, position.height);
            var sliderRect = new Rect(minRect.xMax + Padding, position.y, sliderWidth, position.height);
            var maxRect = new Rect(sliderRect.xMax + Padding, position.y, FieldWidth, position.height);

            EditorGUI.BeginChangeCheck();
            minVal = EditorGUI.FloatField(minRect, (float)System.Math.Round(minVal, 2));
            EditorGUI.MinMaxSlider(sliderRect, ref minVal, ref maxVal, range.min, range.max);
            maxVal = EditorGUI.FloatField(maxRect, (float)System.Math.Round(maxVal, 2));

            if (EditorGUI.EndChangeCheck())
            {
                minVal = Mathf.Clamp(minVal, range.min, range.max);
                maxVal = Mathf.Clamp(Mathf.Max(maxVal, minVal), range.min, range.max);
                property.vector2Value = new Vector2(minVal, maxVal);
            }
            EditorGUI.EndProperty();
        }
    }
}
