using System.Collections.Generic;
using UnityEngine;

namespace CityGen
{
    /// <summary>What the generator changed on a Unity Terrain, so your own edits can be told apart.</summary>
    public class TerrainState : ScriptableObject
    {
        public TerrainData data;
        public bool applied;
        public float originalY, originalHeight;            // position.y and size.y before grading
        [HideInInspector] public float[] ground, graded;   // world heights without / with the city
        public List<TreeInstance> removedTrees = new List<TreeInstance>();
        public TerrainData treeData;                       // set while generated trees are planted
        [HideInInspector] public List<Vector2> plantedTrees = new List<Vector2>();
        public List<GameObject> addedTreePrefabs = new List<GameObject>();
        public bool texturesApplied;
        public TerrainLayer[] originalLayers;
        public int originalAlphamapRes, originalAlphamapLayers;
        [HideInInspector] public float[] originalAlphamaps;
        [HideInInspector] public List<SavedRoadSegment> savedRoadSegments = new List<SavedRoadSegment>();
        [HideInInspector] public List<SavedCityArea> savedCityAreas = new List<SavedCityArea>();
    }

    [System.Serializable]
    public struct SavedRoadSegment
    {
        public Vector2 a, b;
        public float width;
        public int kind;
    }

    [System.Serializable]
    public struct SavedCityArea
    {
        public Vector2 center;
        public float radius;
    }
}
