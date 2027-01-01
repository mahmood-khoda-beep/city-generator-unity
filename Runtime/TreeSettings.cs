using System;
using System.Collections.Generic;
using UnityEngine;

namespace CityGen
{
    [Serializable]
    public class TreeLayer
    {
        public string name = "Trees";
        public bool enabled = true;
        [Tooltip("A tree prefab from the Project window")]
        public GameObject prefab;
        [Range(0f, 1000f), Tooltip("Trees per hectare (100 x 100 m)")]
        public float density = 80f;

        [Header("Height & Slope")]
        [MinMaxRange(0f, 1f), Tooltip("Normalized terrain height range (0 = lowest, 1 = highest)")]
        public Vector2 heightRange = new Vector2(0f, 1f);
        [MinMaxRange(0f, 90f), Tooltip("Slope angle range in degrees (0 = flat, 90 = vertical)")]
        public Vector2 slopeRange = new Vector2(0f, 30f);

        [Header("Variation")]
        [MinMaxRange(0.1f, 3f), Tooltip("Random size, as a multiple of the prefab")]
        public Vector2 scaleRange = new Vector2(0.8f, 1.2f);
        public bool randomRotation = true;

        [Header("Noise Mask (clumps and clearings)")]
        public NoiseMaskSettings noiseMask = new NoiseMaskSettings();
    }

    [Serializable]
    public class TreeSettings
    {
        public bool enabled = true;
        public bool applyOnGenerate = true;
        public int seed = 1;
        [Min(0f), Tooltip("No two generated trees closer than this")]
        public float minSpacing = 2f;
        [Min(0f)] public float roadClearance = 3f;
        [Min(0f)] public float buildingClearance = 2f;
        [Tooltip("Keep trees out of the whole city circle")]
        public bool avoidCities = true;
        public List<TreeLayer> layers = new List<TreeLayer> { new TreeLayer() };
    }
}
