using System;
using System.Collections.Generic;
using UnityEngine;

namespace CityGen
{
    [Serializable]
    public class CityGeneratorSettings
    {
        [Header("Cities")]
        public int seed = 1;
        [Min(10)] public float blockSize = 45;
        [Min(1)] public float streetWidth = 8;
        [Range(1, 80)] public float maxStreetSlope = 20;
        [Min(0), Tooltip("Cities whose edges are closer than this merge")] public float mergeDistance = 30;

        [Header("Highways")]
        [Min(2)] public float highwayWidth = 14;
        [Range(1, 40), Tooltip("Target climb limit in percent")] public float maxGrade = 8;
        [Range(0, 300)] public float hillSmoothing = 60;
        [Min(1), Tooltip("Width of the slope back to the ground")] public float shoulderBlend = 20;
        [Min(0)] public float slopeAvoidance = 1;

        [Header("Buildings")]
        [Min(0.01f)] public float buildingScale = 1;
        [Min(0)] public float buildingGap = 2;
        [Min(0)] public float setback = 1.5f;
        [Range(0, 1)] public float tallCentre = 0.8f;
        [Min(0)] public float maxFoundation = 4;
        [Tooltip("Degrees. Use if building fronts are not +Z")] public float frontRotation = 0;

        [Header("Road Meshes")]
        [Tooltip("Cross section (x across, y up). Empty = automatic")] public List<Vector2> streetProfile = new List<Vector2>();
        [Tooltip("Cross section (x across, y up). Empty = automatic")] public List<Vector2> highwayProfile = new List<Vector2>();
        [Min(0)] public float cornerRadius = 4;
        [Min(0.5f)] public float pointDistance = 2.5f;
        [Min(0.001f)] public float roadLift = 0.25f;
        [Min(0)] public float skirtDepth = 0.8f;
        public bool laneMarkings = true;
        public bool meshColliders = true;
        public bool removeTreesOnRoads = true;

        [Header("Mesh terrain only")]
        [Range(0.5f, 10), Tooltip("Grid spacing of the graded terrain copy")] public float meshResolution = 2.5f;
    }
}
