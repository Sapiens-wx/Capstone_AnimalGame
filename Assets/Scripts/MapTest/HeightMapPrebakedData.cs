using UnityEngine;
#if UNITY_EDITOR
using System.IO;
using UnityEditor;
#endif

namespace AnimalGame.MapTest
{
    /// <summary>Editor-generated physical terrain data for a fixed level.</summary>
    public sealed class HeightMapPrebakedData : ScriptableObject
    {
        public const int CurrentHeightDataVersion = 1;
        [SerializeField] private Texture2D sourceHeightMap;
        [SerializeField] private int resolution;
        [SerializeField] private Vector2 mapSizeMeters;
        [SerializeField] private float minimumHeightMeters;
        [SerializeField] private float maximumHeightMeters;
        [SerializeField] private float sourceMinimum;
        [SerializeField] private float sourceMaximum;
        [SerializeField] private bool normalizeSourceRange;
        [SerializeField] private float surfaceSmoothingSigmaMeters;
        [SerializeField] private float detailSmoothingSigmaMeters;
        [SerializeField] private int heightDataVersion;
#if UNITY_EDITOR
        [SerializeField] private string rawDetailHeightGuid;
        [SerializeField] private string detailHeightGuid;
        [SerializeField] private string surfaceHeightGuid;
#endif
        [SerializeField] private Texture2D surfaceTexture;
#if UNITY_EDITOR
        // Retained only for the explicit editor migration of existing texture caches.
        [SerializeField, HideInInspector] private Texture2D rawDetailTexture;
        [SerializeField, HideInInspector] private Texture2D detailTexture;
        public Texture2D LegacyRawDetailTexture => rawDetailTexture;
        public Texture2D LegacyDetailTexture => detailTexture;
#endif

        public int Resolution => resolution;
        public Vector2 MapSizeMeters => mapSizeMeters;
        public float MinimumHeightMeters => minimumHeightMeters;
        public float MaximumHeightMeters => maximumHeightMeters;
        public float SourceMinimum => sourceMinimum;
        public float SourceMaximum => sourceMaximum;
        public Texture2D SurfaceTexture => surfaceTexture;
#if UNITY_EDITOR
        public string RawDetailHeightGuid => rawDetailHeightGuid;
        public string DetailHeightGuid => detailHeightGuid;
        public string SurfaceHeightGuid => surfaceHeightGuid;

        public bool HasHeightData => heightDataVersion == CurrentHeightDataVersion
            && System.BitConverter.IsLittleEndian && resolution > 0 && resolution <= 4096
            && HasSampleCount(rawDetailHeightGuid) && HasSampleCount(detailHeightGuid)
            && HasSampleCount(surfaceHeightGuid) && surfaceTexture != null
            && surfaceTexture.width == resolution && surfaceTexture.height == resolution;

        private bool HasSampleCount(string guid)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            return File.Exists(path) && new FileInfo(path).Length == (long)resolution * resolution * sizeof(float);
        }

        public (float[] Raw, float[] Detail, float[] Surface) ReadHeightSamples()
        {
            int count = resolution * resolution;
            float[] raw = HeightFileLoader.ReadFloats(AssetDatabase.GUIDToAssetPath(rawDetailHeightGuid), count);
            float[] detail = detailHeightGuid == rawDetailHeightGuid
                ? raw : HeightFileLoader.ReadFloats(AssetDatabase.GUIDToAssetPath(detailHeightGuid), count);
            return (raw, detail, HeightFileLoader.ReadFloats(AssetDatabase.GUIDToAssetPath(surfaceHeightGuid), count));
        }

        public bool Matches(HeightMapLevelAsset level)
        {
            return HasHeightData && MatchesSourceSettings(level);
        }

        public bool MatchesSourceSettings(HeightMapLevelAsset level)
        {
            return level != null && sourceHeightMap == level.HeightMap
                   && resolution == level.BakedHeightResolution
                   && mapSizeMeters == level.MapSizeMeters
                   && Mathf.Approximately(minimumHeightMeters, level.MinimumHeightMeters)
                   && Mathf.Approximately(maximumHeightMeters, level.MaximumHeightMeters)
                   && normalizeSourceRange == level.NormalizeSourceRange
                   && Mathf.Approximately(surfaceSmoothingSigmaMeters, level.SurfaceSmoothingSigmaMeters)
                   && Mathf.Approximately(detailSmoothingSigmaMeters, level.DetailSmoothingSigmaMeters);
        }

        public void SetBakedData(
            HeightMapLevelAsset level, float bakedSourceMinimum,
            float bakedSourceMaximum, string rawGuid,
            string detailGuid, string surfaceGuid, Texture2D bakedSurfaceTexture)
        {
            sourceHeightMap = level.HeightMap;
            resolution = level.BakedHeightResolution;
            mapSizeMeters = level.MapSizeMeters;
            minimumHeightMeters = level.MinimumHeightMeters;
            maximumHeightMeters = level.MaximumHeightMeters;
            sourceMinimum = bakedSourceMinimum;
            sourceMaximum = bakedSourceMaximum;
            normalizeSourceRange = level.NormalizeSourceRange;
            surfaceSmoothingSigmaMeters = level.SurfaceSmoothingSigmaMeters;
            detailSmoothingSigmaMeters = level.DetailSmoothingSigmaMeters;
            heightDataVersion = CurrentHeightDataVersion;
            rawDetailHeightGuid = rawGuid;
            detailHeightGuid = detailGuid;
            surfaceHeightGuid = surfaceGuid;
            surfaceTexture = bakedSurfaceTexture;
            rawDetailTexture = null;
            detailTexture = null;
        }
#endif
    }
}
