using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace CityGen
{
    /// <summary>
    /// Paints procedural terrain texture layers (by height, slope angle, and noise mask)
    /// and separate road/city overlay layers onto either a Unity Terrain or a Mesh terrain.
    /// </summary>
    public static class ProceduralTerrainTexturer
    {
        const string AssetFolder = "Assets/CityGenGenerated";
        const string LayerFolder = "Assets/CityGenGenerated/Layers";
        const string DefaultTextureName = "Default-Checker-Gray.png";

        static Texture2D cachedDefaultTexture;

        /// <summary>Loads Unity's built-in Default-Checker-Gray texture (with safe fallback).</summary>
        public static Texture2D GetDefaultTexture()
        {
            if (cachedDefaultTexture != null) return cachedDefaultTexture;
            cachedDefaultTexture = AssetDatabase.GetBuiltinExtraResource<Texture2D>(DefaultTextureName);
            if (cachedDefaultTexture == null)
                cachedDefaultTexture = Texture2D.grayTexture != null ? Texture2D.grayTexture : Texture2D.whiteTexture;
            return cachedDefaultTexture;
        }

        /// <summary>
        /// Ensures terrainLayers always has at least one layer and populates missing layer textures
        /// with Default-Checker-Gray and valid default values.
        /// </summary>
        public static bool EnsureDefaultLayers(ProceduralTextureSettings cfg)
        {
            if (cfg == null) return false;
            bool changed = false;
            var defaultTex = GetDefaultTexture();

            if (cfg.terrainLayers == null)
            {
                cfg.terrainLayers = new List<TerrainTextureLayer>();
                changed = true;
            }

            if (cfg.terrainLayers.Count == 0)
            {
                cfg.terrainLayers.Add(CreateDefaultTerrainLayer(defaultTex));
                changed = true;
            }

            for (int i = 0; i < cfg.terrainLayers.Count; i++)
            {
                if (cfg.terrainLayers[i] == null)
                {
                    cfg.terrainLayers[i] = CreateDefaultTerrainLayer(defaultTex);
                    changed = true;
                    continue;
                }
                var layer = cfg.terrainLayers[i];
                if (layer.texture == null && defaultTex != null)
                {
                    layer.texture = defaultTex;
                    changed = true;
                }
                if (layer.tileSize.x <= 0f || layer.tileSize.y <= 0f)
                {
                    layer.tileSize = new Vector2(15f, 15f);
                    changed = true;
                }
                if (layer.noiseMask == null)
                {
                    layer.noiseMask = new NoiseMaskSettings();
                    changed = true;
                }
                if (string.IsNullOrEmpty(layer.name))
                {
                    layer.name = i == 0 ? "Base Layer" : $"Layer {i + 1}";
                    changed = true;
                }
            }

            if (cfg.roadCityLayers == null)
            {
                cfg.roadCityLayers = new List<RoadCityTextureLayer>();
                changed = true;
            }

            for (int i = 0; i < cfg.roadCityLayers.Count; i++)
            {
                if (cfg.roadCityLayers[i] == null)
                {
                    cfg.roadCityLayers[i] = CreateDefaultRoadCityLayer(defaultTex);
                    changed = true;
                    continue;
                }
                var layer = cfg.roadCityLayers[i];
                if (layer.texture == null && defaultTex != null)
                {
                    layer.texture = defaultTex;
                    changed = true;
                }
                if (layer.tileSize.x <= 0f || layer.tileSize.y <= 0f)
                {
                    layer.tileSize = new Vector2(10f, 10f);
                    changed = true;
                }
                if (layer.edgeFalloff <= 0f)
                {
                    layer.edgeFalloff = 6f;
                    changed = true;
                }
                if (layer.tint.a <= 0f)
                {
                    layer.tint = Color.white;
                    changed = true;
                }
                if (layer.noiseMask == null)
                {
                    layer.noiseMask = new NoiseMaskSettings();
                    changed = true;
                }
                if (string.IsNullOrEmpty(layer.name))
                {
                    layer.name = $"Overlay Layer {i + 1}";
                    changed = true;
                }
            }

            return changed;
        }

        static TerrainTextureLayer CreateDefaultTerrainLayer(Texture2D defaultTex)
        {
            return new TerrainTextureLayer
            {
                name = "Base Layer",
                enabled = true,
                texture = defaultTex,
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
            };
        }

        static RoadCityTextureLayer CreateDefaultRoadCityLayer(Texture2D defaultTex)
        {
            return new RoadCityTextureLayer
            {
                name = "Overlay Layer",
                enabled = true,
                target = OverlayMaskTarget.Roads,
                texture = defaultTex,
                tint = Color.white,
                tileSize = new Vector2(10f, 10f),
                metallic = 0f,
                smoothness = 0.1f,
                padding = 3f,
                edgeFalloff = 6f,
                blendAmount = 1f,
                blendType = TextureBlendType.Normal,
                noiseMask = new NoiseMaskSettings()
            };
        }

        public static void ApplyToUnityTerrain(
            CityGenerator gen,
            Terrain terrain,
            HeightGrid grid,
            List<Line> lines,
            List<(Vector2 center, float radius)> cityAreas)
        {
            var cfg = gen.textures;
            if (cfg == null || !cfg.enabled) return;
            EnsureDefaultLayers(cfg);

            var tLayers = cfg.terrainLayers.Where(l => l != null && l.enabled).ToList();
            var rcLayers = cfg.roadCityLayers.Where(l => l != null && l.enabled).ToList();
            int total = tLayers.Count + rcLayers.Count;
            if (total == 0) return;

            EnsureFolders();
            var data = terrain.terrainData;
            var state = EnsureState(gen, data);

            // Backup original terrain paint once per generation cycle
            if (!state.texturesApplied)
            {
                BackupTerrainPaint(data, state);
                state.texturesApplied = true;
            }

            Undo.RegisterCompleteObjectUndo(new Object[] { data, state }, "Apply Procedural Textures");

            // Create/reuse Unity TerrainLayer assets
            var unityLayers = new TerrainLayer[total];
            int idx = 0;
            for (int i = 0; i < tLayers.Count; i++, idx++)
                unityLayers[idx] = GetOrCreateLayer($"Terrain_{i}_{SafeName(tLayers[i].name)}",
                    tLayers[i].texture, tLayers[i].normalMap, tLayers[i].tint,
                    tLayers[i].tileSize, tLayers[i].metallic, tLayers[i].smoothness);

            for (int i = 0; i < rcLayers.Count; i++, idx++)
                unityLayers[idx] = GetOrCreateLayer($"Overlay_{i}_{SafeName(rcLayers[i].name)}",
                    rcLayers[i].texture, rcLayers[i].normalMap, rcLayers[i].tint,
                    rcLayers[i].tileSize, rcLayers[i].metallic, rcLayers[i].smoothness);

            data.terrainLayers = unityLayers;

            int res = Mathf.Clamp(Mathf.ClosestPowerOfTwo(Mathf.Max(32, cfg.alphamapResolution)), 32, 2048);
            data.alphamapResolution = res;

            var alphamaps = new float[res, res, total];
            var origin = terrain.transform.position;
            var size = data.size;
            GetHeightBounds(grid, out float minH, out float maxH);
            float heightSpan = Mathf.Max(0.001f, maxH - minH);

            var roadSegs = BuildRoadIndex(lines, GetMaxOverlayReach(rcLayers));
            var weights = new float[total];
            int seed = cfg.seed;

            for (int y = 0; y < res; y++)
            {
                float nz = y / (float)(res - 1);
                float wz = origin.z + nz * size.z;

                for (int x = 0; x < res; x++)
                {
                    float nx = x / (float)(res - 1);
                    float wx = origin.x + nx * size.x;

                    float h = SampleWorldHeight(grid, wx, wz, origin.y + data.GetInterpolatedHeight(nx, nz));
                    float normH = Mathf.Clamp01((h - minH) / heightSpan);
                    float slope = data.GetSteepness(nx, nz);

                    EvaluateWeights(wx, wz, normH, slope, seed, tLayers, rcLayers, roadSegs, cityAreas, weights);

                    for (int k = 0; k < total; k++)
                        alphamaps[y, x, k] = weights[k];
                }
            }

            data.SetAlphamaps(0, 0, alphamaps);
            EditorUtility.SetDirty(data);
            EditorUtility.SetDirty(state);
        }

        public static void RestoreUnityTerrain(CityGenerator gen)
        {
            var state = gen.terrainState;
            if (state == null || !state.texturesApplied || gen.gradedTerrain == null) return;
            var terrain = gen.gradedTerrain.GetComponent<Terrain>();
            if (terrain == null || terrain.terrainData != state.data) return;

            var data = state.data;
            Undo.RegisterCompleteObjectUndo(new Object[] { data, state }, "Clear Procedural Textures");

            if (state.originalLayers != null)
                data.terrainLayers = state.originalLayers;

            if (state.originalAlphamaps != null && state.originalAlphamapRes > 0 && state.originalAlphamapLayers > 0)
            {
                int r = state.originalAlphamapRes;
                int c = state.originalAlphamapLayers;
                if (state.originalAlphamaps.Length == r * r * c)
                {
                    data.alphamapResolution = r;
                    var restored = new float[r, r, c];
                    int p = 0;
                    for (int y = 0; y < r; y++)
                        for (int x = 0; x < r; x++)
                            for (int k = 0; k < c; k++)
                                restored[y, x, k] = state.originalAlphamaps[p++];
                    data.SetAlphamaps(0, 0, restored);
                }
            }

            state.texturesApplied = false;
            state.originalLayers = null;
            state.originalAlphamaps = null;
            state.originalAlphamapRes = 0;
            state.originalAlphamapLayers = 0;
            EditorUtility.SetDirty(data);
            EditorUtility.SetDirty(state);
        }

        /// <summary>Bakes all procedural terrain and road/city layers into a single Texture2D for mesh terrains.</summary>
        public static Material BakeMeshMaterial(
            CityGenerator gen,
            HeightGrid grid,
            List<Line> lines,
            List<(Vector2 center, float radius)> cityAreas)
        {
            var cfg = gen.textures;
            if (cfg == null || !cfg.enabled) return null;
            EnsureDefaultLayers(cfg);

            var tLayers = cfg.terrainLayers.Where(l => l != null && l.enabled).ToList();
            var rcLayers = cfg.roadCityLayers.Where(l => l != null && l.enabled).ToList();
            int total = tLayers.Count + rcLayers.Count;
            if (total == 0) return null;

            EnsureFolders();
            int res = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(64, cfg.meshTextureResolution)), 64, 2048);

            // Prepare readable color buffers for each layer texture so mesh baking never fails on non-readable assets
            var tSamples = tLayers.Select(l => TextureSampler.Create(l.texture, l.tint, l.tileSize)).ToArray();
            var rcSamples = rcLayers.Select(l => TextureSampler.Create(l.texture, l.tint, l.tileSize)).ToArray();

            var tex = new Texture2D(res, res, TextureFormat.RGBA32, true)
            {
                name = "CG Procedural Terrain",
                wrapMode = TextureWrapMode.Clamp
            };

            var pixels = new Color[res * res];
            GetHeightBounds(grid, out float minH, out float maxH);
            float heightSpan = Mathf.Max(0.001f, maxH - minH);
            var minP = grid.Min;
            var maxP = grid.Max;
            float spanX = Mathf.Max(0.001f, maxP.x - minP.x);
            float spanZ = Mathf.Max(0.001f, maxP.y - minP.y);
            var roadSegs = BuildRoadIndex(lines, GetMaxOverlayReach(rcLayers));
            int seed = cfg.seed;

            for (int y = 0; y < res; y++)
            {
                float nz = y / (float)(res - 1);
                float wz = minP.y + nz * spanZ;
                for (int x = 0; x < res; x++)
                {
                    float nx = x / (float)(res - 1);
                    float wx = minP.x + nx * spanX;

                    float h = SampleWorldHeight(grid, wx, wz, minH);
                    float normH = Mathf.Clamp01((h - minH) / heightSpan);
                    float slope = EstimateSlopeDeg(grid, wx, wz);

                    Color accum = new Color(0.25f, 0.4f, 0.18f, 1f);
                    bool hasBase = false;

                    for (int i = 0; i < tLayers.Count; i++)
                    {
                        var layer = tLayers[i];
                        float mask = EvaluateTerrainMask(layer, wx, wz, normH, slope, seed);
                        float alpha = Mathf.Clamp01(mask * layer.blendAmount);
                        if (alpha <= 0.0001f) continue;

                        Color src = tSamples[i].Sample(wx, wz);
                        if (!hasBase)
                        {
                            accum = Color.Lerp(accum, src, alpha);
                            hasBase = true;
                        }
                        else
                        {
                            accum = BlendColor(accum, src, alpha, layer.blendType);
                        }
                    }

                    for (int i = 0; i < rcLayers.Count; i++)
                    {
                        var layer = rcLayers[i];
                        float mask = EvaluateRoadCityMask(layer, wx, wz, seed, roadSegs, cityAreas);
                        float alpha = Mathf.Clamp01(mask * layer.blendAmount);
                        if (alpha <= 0.0001f) continue;

                        Color src = rcSamples[i].Sample(wx, wz);
                        accum = BlendColor(accum, src, alpha, layer.blendType);
                    }

                    accum.a = 1f;
                    pixels[y * res + x] = accum;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();

            string texKey = SafeName(string.IsNullOrEmpty(gen.gameObject.scene.name) ? gen.gameObject.name : $"{gen.gameObject.scene.name}_{gen.gameObject.name}");
            string texPath = $"{AssetFolder}/ProceduralTerrain_{texKey}.png";
            File.WriteAllBytes(texPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
            var savedTex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

            var mat = CityBuilder.Pick(null, "CG Procedural Ground", Color.white);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", savedTex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", savedTex);
            return mat;
        }

        // ---------------------------------------------------------------- weights & masks

        static void EvaluateWeights(
            float wx, float wz, float normH, float slopeDeg, int seed,
            List<TerrainTextureLayer> tLayers,
            List<RoadCityTextureLayer> rcLayers,
            RoadDistanceIndex roadSegs,
            List<(Vector2 center, float radius)> cityAreas,
            float[] weights)
        {
            int total = weights.Length;
            for (int i = 0; i < total; i++) weights[i] = 0f;

            // 1. Terrain layers (height + slope + noise mask + blend type/amount)
            for (int i = 0; i < tLayers.Count; i++)
            {
                var layer = tLayers[i];
                float mask = EvaluateTerrainMask(layer, wx, wz, normH, slopeDeg, seed);
                float alpha = Mathf.Clamp01(mask * layer.blendAmount);
                if (alpha <= 0.0001f) continue;

                ApplyWeightBlend(weights, i, alpha, layer.blendType);
            }

            // 2. Road & city overlay layers (distance to roads/cities + noise mask + blend type/amount)
            int offset = tLayers.Count;
            for (int i = 0; i < rcLayers.Count; i++)
            {
                var layer = rcLayers[i];
                float mask = EvaluateRoadCityMask(layer, wx, wz, seed, roadSegs, cityAreas);
                float alpha = Mathf.Clamp01(mask * layer.blendAmount);
                if (alpha <= 0.0001f) continue;

                ApplyWeightBlend(weights, offset + i, alpha, layer.blendType);
            }

            // Ensure weights sum to 1 for Unity Terrain splatmaps
            float sum = 0f;
            for (int i = 0; i < total; i++) sum += Mathf.Max(0f, weights[i]);
            if (sum <= 0.0001f)
            {
                weights[0] = 1f;
            }
            else
            {
                float inv = 1f / sum;
                for (int i = 0; i < total; i++) weights[i] = Mathf.Max(0f, weights[i]) * inv;
            }
        }

        static void ApplyWeightBlend(float[] weights, int targetIndex, float alpha, TextureBlendType blendType)
        {
            float current = weights[targetIndex];
            switch (blendType)
            {
                case TextureBlendType.Normal:
                    // Fade other layers down proportionally and push target up
                    float keep = 1f - alpha;
                    for (int k = 0; k < weights.Length; k++)
                        weights[k] *= keep;
                    weights[targetIndex] += alpha;
                    break;
                case TextureBlendType.Add:
                    weights[targetIndex] = Mathf.Clamp01(current + alpha);
                    break;
                case TextureBlendType.Multiply:
                    weights[targetIndex] = Mathf.Lerp(current, current * alpha, alpha);
                    break;
                case TextureBlendType.Overlay:
                    float ov = current < 0.5f ? 2f * current * alpha : 1f - 2f * (1f - current) * (1f - alpha);
                    weights[targetIndex] = Mathf.Lerp(current, ov, alpha);
                    break;
                case TextureBlendType.SoftLight:
                    float sl = (1f - 2f * alpha) * current * current + 2f * alpha * current;
                    weights[targetIndex] = Mathf.Lerp(current, sl, alpha);
                    break;
                case TextureBlendType.Max:
                    weights[targetIndex] = Mathf.Max(current, alpha);
                    break;
                case TextureBlendType.Min:
                    weights[targetIndex] = current > 0f ? Mathf.Min(current, alpha) : alpha;
                    break;
            }
        }

        static float EvaluateTerrainMask(TerrainTextureLayer layer, float wx, float wz, float normH, float slopeDeg, int seed)
        {
            float hMask = RangeMask(normH, layer.heightRange.x, layer.heightRange.y, layer.heightFalloff);
            if (hMask <= 0.0001f) return 0f;

            float sMask = RangeMask(slopeDeg, layer.slopeRange.x, layer.slopeRange.y, layer.slopeFalloff);
            if (sMask <= 0.0001f) return 0f;

            float nMask = layer.noiseMask != null ? layer.noiseMask.Evaluate(wx, wz, seed) : 1f;
            return hMask * sMask * nMask;
        }

        static float EvaluateRoadCityMask(
            RoadCityTextureLayer layer, float wx, float wz, int seed,
            RoadDistanceIndex roadSegs, List<(Vector2 center, float radius)> cityAreas)
        {
            var p = new Vector2(wx, wz);
            float mask = 0f;

            if (layer.target == OverlayMaskTarget.Roads || layer.target == OverlayMaskTarget.Both)
            {
                float d = roadSegs.SignedDistance(p) - layer.padding;
                mask = Mathf.Max(mask, FalloffMask(d, layer.edgeFalloff));
            }

            if ((layer.target == OverlayMaskTarget.City || layer.target == OverlayMaskTarget.Both) && cityAreas != null)
            {
                float cityMask = 0f;
                for (int i = 0; i < cityAreas.Count; i++)
                {
                    var area = cityAreas[i];
                    float d = (p - area.center).magnitude - (area.radius + layer.padding);
                    float m = FalloffMask(d, layer.edgeFalloff);
                    if (m > cityMask) cityMask = m;
                }
                mask = Mathf.Max(mask, cityMask);
            }

            if (mask <= 0.0001f) return 0f;
            float nMask = layer.noiseMask != null ? layer.noiseMask.Evaluate(wx, wz, seed + 193) : 1f;
            return mask * nMask;
        }

        static float RangeMask(float value, float min, float max, float falloff)
        {
            if (value >= min && value <= max) return 1f;
            if (falloff <= 0.0001f) return 0f;
            if (value < min) return Mathf.Clamp01(1f - (min - value) / falloff);
            return Mathf.Clamp01(1f - (value - max) / falloff);
        }

        static float FalloffMask(float signedDistance, float falloff)
        {
            if (signedDistance <= 0f) return 1f;
            if (falloff <= 0.0001f) return 0f;
            return Mathf.Clamp01(1f - signedDistance / falloff);
        }

        // ---------------------------------------------------------------- color blending

        static Color BlendColor(Color dst, Color src, float alpha, TextureBlendType type)
        {
            Color blended;
            switch (type)
            {
                case TextureBlendType.Add:
                    blended = new Color(
                        Mathf.Clamp01(dst.r + src.r),
                        Mathf.Clamp01(dst.g + src.g),
                        Mathf.Clamp01(dst.b + src.b), 1f);
                    break;
                case TextureBlendType.Multiply:
                    blended = new Color(dst.r * src.r, dst.g * src.g, dst.b * src.b, 1f);
                    break;
                case TextureBlendType.Overlay:
                    blended = new Color(Overlay(dst.r, src.r), Overlay(dst.g, src.g), Overlay(dst.b, src.b), 1f);
                    break;
                case TextureBlendType.SoftLight:
                    blended = new Color(SoftLight(dst.r, src.r), SoftLight(dst.g, src.g), SoftLight(dst.b, src.b), 1f);
                    break;
                case TextureBlendType.Max:
                    blended = new Color(Mathf.Max(dst.r, src.r), Mathf.Max(dst.g, src.g), Mathf.Max(dst.b, src.b), 1f);
                    break;
                case TextureBlendType.Min:
                    blended = new Color(Mathf.Min(dst.r, src.r), Mathf.Min(dst.g, src.g), Mathf.Min(dst.b, src.b), 1f);
                    break;
                default:
                    blended = src;
                    break;
            }
            return Color.Lerp(dst, blended, alpha);
        }

        static float Overlay(float a, float b) => a < 0.5f ? 2f * a * b : 1f - 2f * (1f - a) * (1f - b);
        static float SoftLight(float a, float b) => (1f - 2f * b) * a * a + 2f * b * a;

        // ---------------------------------------------------------------- spatial & terrain helpers

        static void GetHeightBounds(HeightGrid grid, out float minH, out float maxH)
        {
            minH = float.MaxValue;
            maxH = float.MinValue;
            for (int j = 0; j < grid.nz; j++)
                for (int i = 0; i < grid.nx; i++)
                {
                    if (!grid.valid[j, i]) continue;
                    float h = grid.h[j, i];
                    if (h < minH) minH = h;
                    if (h > maxH) maxH = h;
                }
            if (minH > maxH) { minH = 0f; maxH = 1f; }
        }

        static float SampleWorldHeight(HeightGrid grid, float wx, float wz, float fallback)
        {
            var y = grid.Height(wx, wz);
            return y.HasValue ? y.Value : fallback;
        }

        static float EstimateSlopeDeg(HeightGrid grid, float wx, float wz)
        {
            float sx = Mathf.Max(0.5f, grid.dx);
            float sz = Mathf.Max(0.5f, grid.dz);
            float hL = grid.HeightOrNear(wx - sx, wz);
            float hR = grid.HeightOrNear(wx + sx, wz);
            float hD = grid.HeightOrNear(wx, wz - sz);
            float hU = grid.HeightOrNear(wx, wz + sz);
            float gx = (hR - hL) / (2f * sx);
            float gz = (hU - hD) / (2f * sz);
            float grad = Mathf.Sqrt(gx * gx + gz * gz);
            return Mathf.Atan(grad) * Mathf.Rad2Deg;
        }

        static float GetMaxOverlayReach(List<RoadCityTextureLayer> rcLayers)
        {
            float reach = 32f;
            if (rcLayers == null) return reach;
            for (int i = 0; i < rcLayers.Count; i++)
            {
                var l = rcLayers[i];
                if (l == null || !l.enabled) continue;
                float r = Mathf.Max(0f, l.padding) + Mathf.Max(0.1f, l.edgeFalloff);
                if (r > reach) reach = r;
            }
            return reach;
        }

        public static void SaveMaskData(CityGenerator gen, List<Line> lines, List<(Vector2 center, float radius)> cityAreas)
        {
            var terrain = gen.terrain != null ? gen.terrain.GetComponent<Terrain>() : null;
            EnsureFolders();
            var state = EnsureState(gen, terrain != null ? terrain.terrainData : null);
            state.savedRoadSegments.Clear();
            if (lines != null)
            {
                foreach (var line in lines)
                {
                    if (line.pts == null) continue;
                    for (int i = 1; i < line.pts.Count; i++)
                        state.savedRoadSegments.Add(new SavedRoadSegment { a = line.pts[i - 1], b = line.pts[i], width = line.width, kind = line.kind });
                }
            }
            state.savedCityAreas.Clear();
            if (cityAreas != null)
            {
                foreach (var area in cityAreas)
                    state.savedCityAreas.Add(new SavedCityArea { center = area.center, radius = area.radius });
            }
            EditorUtility.SetDirty(state);
        }

        static RoadDistanceIndex BuildRoadIndex(List<Line> lines, float maxReach)
        {
            var idx = new RoadDistanceIndex(maxReach);
            if (lines == null) return idx;
            foreach (var line in lines)
            {
                if (line.pts == null) continue;
                float half = line.width * 0.5f;
                for (int i = 1; i < line.pts.Count; i++)
                    idx.Add(line.pts[i - 1], line.pts[i], half);
            }
            return idx;
        }

        class RoadDistanceIndex
        {
            struct Seg { public Vector2 a, b; public float half; }
            readonly List<Seg> segments = new List<Seg>();
            readonly float reach;
            readonly Hash2D<int> grid;

            public RoadDistanceIndex(float maxReach)
            {
                reach = Mathf.Max(32f, maxReach);
                grid = new Hash2D<int>(reach);
            }

            public void Add(Vector2 a, Vector2 b, float half)
            {
                int id = segments.Count;
                segments.Add(new Seg { a = a, b = b, half = half });
                float pad = half + reach;
                grid.Add(id, Mathf.Min(a.x, b.x) - pad, Mathf.Min(a.y, b.y) - pad,
                         Mathf.Max(a.x, b.x) + pad, Mathf.Max(a.y, b.y) + pad);
            }

            public float SignedDistance(Vector2 p)
            {
                float best = float.MaxValue;
                foreach (var id in grid.Query(p.x - reach, p.y - reach, p.x + reach, p.y + reach))
                {
                    var s = segments[id];
                    float d = Geo.SegDist(p, s.a, s.b) - s.half;
                    if (d < best) best = d;
                }
                return best;
            }
        }

        class TextureSampler
        {
            Color[] pixels;
            int w, h;
            Color tint;
            Vector2 tileSize;

            public static TextureSampler Create(Texture2D source, Color tint, Vector2 tileSize)
            {
                var s = new TextureSampler
                {
                    tint = tint,
                    tileSize = new Vector2(Mathf.Max(0.1f, tileSize.x), Mathf.Max(0.1f, tileSize.y))
                };
                if (source == null) source = GetDefaultTexture();
                if (source == null) return s;

                // Copy via RenderTexture so compressed/non-readable textures can always be sampled
                var rt = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(source, rt);
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var readable = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
                readable.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                readable.Apply();
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);

                s.w = readable.width;
                s.h = readable.height;
                s.pixels = readable.GetPixels();
                Object.DestroyImmediate(readable);
                return s;
            }

            public Color Sample(float wx, float wz)
            {
                if (pixels == null || w == 0 || h == 0) return tint;
                float u = Mathf.Repeat(wx / tileSize.x, 1f);
                float v = Mathf.Repeat(wz / tileSize.y, 1f);
                int ix = Mathf.Clamp(Mathf.FloorToInt(u * w), 0, w - 1);
                int iy = Mathf.Clamp(Mathf.FloorToInt(v * h), 0, h - 1);
                return pixels[iy * w + ix] * tint;
            }
        }

        // ---------------------------------------------------------------- asset helpers

        static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder(AssetFolder))
                AssetDatabase.CreateFolder("Assets", "CityGenGenerated");
            if (!AssetDatabase.IsValidFolder(LayerFolder))
                AssetDatabase.CreateFolder(AssetFolder, "Layers");
        }

        internal static TerrainState EnsureState(CityGenerator gen, TerrainData data)
        {
            var state = gen.terrainState;
            if (state == null)
            {
                EnsureFolders();
                state = ScriptableObject.CreateInstance<TerrainState>();
                AssetDatabase.CreateAsset(state, AssetDatabase.GenerateUniqueAssetPath(AssetFolder + "/TerrainState.asset"));
                gen.terrainState = state;
                gen.gradedTerrain = gen.terrain;
            }
            state.data = data;
            return state;
        }

        static void BackupTerrainPaint(TerrainData data, TerrainState state)
        {
            state.originalLayers = data.terrainLayers != null ? (TerrainLayer[])data.terrainLayers.Clone() : null;
            int r = data.alphamapResolution;
            int c = data.alphamapLayers;
            state.originalAlphamapRes = r;
            state.originalAlphamapLayers = c;
            if (r > 0 && c > 0)
            {
                var maps = data.GetAlphamaps(0, 0, r, r);
                var flat = new float[r * r * c];
                int p = 0;
                for (int y = 0; y < r; y++)
                    for (int x = 0; x < r; x++)
                        for (int k = 0; k < c; k++)
                            flat[p++] = maps[y, x, k];
                state.originalAlphamaps = flat;
            }
        }

        static TerrainLayer GetOrCreateLayer(
            string key, Texture2D diffuse, Texture2D normalMap, Color tint,
            Vector2 tileSize, float metallic, float smoothness)
        {
            string path = $"{LayerFolder}/{key}.terrainlayer";
            var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            if (layer == null)
            {
                layer = new TerrainLayer();
                AssetDatabase.CreateAsset(layer, path);
            }
            layer.diffuseTexture = diffuse != null ? diffuse : GetDefaultTexture();
            layer.normalMapTexture = normalMap;
            layer.diffuseRemapMax = tint;
            layer.tileSize = new Vector2(Mathf.Max(0.1f, tileSize.x), Mathf.Max(0.1f, tileSize.y));
            layer.metallic = metallic;
            layer.smoothness = smoothness;
            EditorUtility.SetDirty(layer);
            return layer;
        }

        static string SafeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "Layer";
            foreach (char ch in Path.GetInvalidFileNameChars())
                s = s.Replace(ch, '_');
            return s.Replace(' ', '_');
        }
    }
}
