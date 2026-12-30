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
    }
}
