using System.Collections.Generic;
using UnityEngine;

namespace CityGen
{
    /// <summary>Holds the scene's city settings. Edited through Tools > City Generator.</summary>
    public class CityGenerator : MonoBehaviour
    {
        [Tooltip("A Unity Terrain, or an object with a MeshFilter")]
        public GameObject terrain;
        public List<GameObject> buildings = new List<GameObject>();
        public CityGeneratorSettings settings = new CityGeneratorSettings();
        public ProceduralTextureSettings textures = new ProceduralTextureSettings();
        public TreeSettings trees = new TreeSettings();
        public Material streetMaterial, highwayMaterial, markingMaterial, concreteMaterial, groundMaterial;

        [HideInInspector] public GameObject output;
        [HideInInspector] public GameObject hiddenTerrain;   // mesh terrain only
        [HideInInspector] public GameObject gradedTerrain;   // Unity Terrain only
        [HideInInspector] public TerrainState terrainState;
    }
}
