using UnityEngine;

namespace CityGen
{
    public static class TerrainEdits
    {
        /// <summary>Adds whatever was sculpted since generation to the ungraded ground.</summary>
        public static float[] Merge(float[] ground, float[] graded, float[] current)
        {
            var result = (float[])ground.Clone();
            for (int i = 0; i < result.Length; i++)
            {
                float edit = current[i] - graded[i];
                if (Mathf.Abs(edit) > 0.001f) result[i] += edit;
            }
            return result;
        }
    }
}
