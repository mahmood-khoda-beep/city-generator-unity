using System;
using System.Collections.Generic;
using UnityEngine;

namespace CityGen
{
    /// <summary>Draws a Vector2 field as a Min-Max range slider in the Inspector and Editor window.</summary>
    public class MinMaxRangeAttribute : PropertyAttribute
    {
        public readonly float min;
        public readonly float max;

        public MinMaxRangeAttribute(float min, float max)
        {
            this.min = min;
            this.max = max;
        }
    }

    public enum TextureBlendType
    {
        Normal,
        Add,
        Multiply,
        Overlay,
        SoftLight,
        Max,
        Min
    }

    public enum OverlayMaskTarget
    {
        Roads,
        City,
        Both
    }

    [Serializable]
    public class NoiseMaskSettings
    {
        public bool enabled = false;
        [Min(0.1f), Tooltip("World-space size of the noise pattern")]
        public float scale = 40f;
        [Range(1, 6)]
        public int octaves = 3;
        [Range(0.1f, 1f)]
        public float persistence = 0.5f;
        [Range(1f, 4f)]
        public float lacunarity = 2f;
        public Vector2 offset = Vector2.zero;
        [Range(0f, 1f), Tooltip("Values below this threshold fade toward 0")]
        public float threshold = 0f;
        [Range(0.1f, 4f)]
        public float contrast = 1f;
        [Range(0f, 1f), Tooltip("How strongly the noise mask modulates the layer")]
        public float strength = 1f;
        public bool invert = false;

        /// <summary>Samples fractal Perlin noise in [0, 1] at world position (x, z).</summary>
        public float Evaluate(float x, float z, int seed)
        {
            if (!enabled || strength <= 0.0001f) return 1f;

            float seedOffX = (seed * 73.137f) % 10000f;
            float seedOffZ = (seed * 41.913f) % 10000f;
            float invScale = 1f / Mathf.Max(0.01f, scale);

            float amplitude = 1f;
            float frequency = 1f;
            float sum = 0f;
            float maxAmp = 0f;

            int oct = Mathf.Clamp(octaves, 1, 6);
            for (int i = 0; i < oct; i++)
            {
                float sx = (x + offset.x + seedOffX) * invScale * frequency;
                float sz = (z + offset.y + seedOffZ) * invScale * frequency;
                sum += Mathf.PerlinNoise(sx, sz) * amplitude;
                maxAmp += amplitude;
                amplitude *= persistence;
                frequency *= lacunarity;
            }

            float n = maxAmp > 0f ? sum / maxAmp : 0.5f;
            if (invert) n = 1f - n;

            // Threshold remap
            if (threshold > 0f)
                n = Mathf.InverseLerp(threshold, 1f, n);

            // Contrast around 0.5
            n = Mathf.Clamp01((n - 0.5f) * contrast + 0.5f);

            return Mathf.Lerp(1f, n, strength);
        }
    }

    [Serializable]
    public class TerrainTextureLayer
    {
        public string name = "Layer";
        public bool enabled = true;
        public Texture2D texture;
        public Texture2D normalMap;
        public Color tint = Color.white;
        public Vector2 tileSize = new Vector2(15f, 15f);
        [Range(0f, 1f)] public float metallic = 0f;
        [Range(0f, 1f)] public float smoothness = 0.1f;

        [Header("Height & Slope")]
        [MinMaxRange(0f, 1f), Tooltip("Normalized terrain height range (0 = lowest, 1 = highest)")]
        public Vector2 heightRange = new Vector2(0f, 1f);
        [Range(0f, 0.5f), Tooltip("Soft transition width outside the height range")]
        public float heightFalloff = 0.1f;

        [MinMaxRange(0f, 90f), Tooltip("Slope angle range in degrees (0 = flat, 90 = vertical)")]
        public Vector2 slopeRange = new Vector2(0f, 90f);
        [Range(0f, 30f), Tooltip("Soft transition width outside the slope range (degrees)")]
        public float slopeFalloff = 8f;

        [Header("Blending")]
        [Range(0f, 1f)] public float blendAmount = 1f;
        public TextureBlendType blendType = TextureBlendType.Normal;

        [Header("Noise Mask")]
        public NoiseMaskSettings noiseMask = new NoiseMaskSettings();
    }

    [Serializable]
    public class RoadCityTextureLayer
    {
        public string name = "Overlay Layer";
        public bool enabled = true;
        public OverlayMaskTarget target = OverlayMaskTarget.Roads;
        public Texture2D texture;
        public Texture2D normalMap;
        public Color tint = Color.white;
        public Vector2 tileSize = new Vector2(10f, 10f);
        [Range(0f, 1f)] public float metallic = 0f;
        [Range(0f, 1f)] public float smoothness = 0.1f;

        [Header("Mask Shape")]
        [Min(0f), Tooltip("Extra world-space padding around roads or city radius")]
        public float padding = 2f;
        [Min(0.1f), Tooltip("Fade width beyond the padded edge")]
        public float edgeFalloff = 6f;

        [Header("Blending")]
        [Range(0f, 1f)] public float blendAmount = 1f;
        public TextureBlendType blendType = TextureBlendType.Normal;

        [Header("Noise Mask")]
        public NoiseMaskSettings noiseMask = new NoiseMaskSettings();
    }

    [Serializable]
    public class ProceduralTextureSettings
    {
        public bool enabled = true;
        public bool applyOnGenerate = true;
        public int seed = 1;

        [Header("Resolution")]
        [Tooltip("Splatmap resolution for Unity Terrain (power of two recommended)")]
        public int alphamapResolution = 512;
        [Tooltip("Baked texture resolution for Mesh Terrain")]
        public int meshTextureResolution = 512;

        [Header("Terrain Texture Layers (Height & Slope)")]
        public List<TerrainTextureLayer> terrainLayers = new List<TerrainTextureLayer>
        {
            new TerrainTextureLayer
            {
                name = "Base Layer",
                enabled = true,
                tint = Color.white,
                tileSize = new Vector2(15f, 15f),
                metallic = 0f,
                smoothness = 0.1f,
                heightRange = new Vector2(0f, 1f),
                heightFalloff = 0.1f,
                slopeRange = new Vector2(0f, 90f),
                slopeFalloff = 8f,
                blendAmount = 1f,
                blendType = TextureBlendType.Normal,
                noiseMask = new NoiseMaskSettings()
            }
        };

        [Header("Road & City Texture Layers")]
        public List<RoadCityTextureLayer> roadCityLayers = new List<RoadCityTextureLayer>
        {
            new RoadCityTextureLayer
            {
                name = "Road Overlay",
                enabled = true,
                target = OverlayMaskTarget.Roads,
                tint = Color.white,
                tileSize = new Vector2(10f, 10f),
                metallic = 0f,
                smoothness = 0.1f,
                padding = 3f,
                edgeFalloff = 6f,
                blendAmount = 1f,
                blendType = TextureBlendType.Normal,
                noiseMask = new NoiseMaskSettings()
            }
        };
    }
}
