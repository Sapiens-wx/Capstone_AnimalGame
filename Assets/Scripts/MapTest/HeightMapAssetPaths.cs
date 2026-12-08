using System;
using System.IO;

namespace AnimalGame.MapTest
{
    /// <summary>One path policy for exporters, painters and local cache discovery.</summary>
    public static class HeightMapAssetPaths
    {
        public const string RawHeightSuffix = "_RawDetail.bytes";
        public const string DetailHeightSuffix = "_Detail.bytes";
        public const string SurfaceHeightSuffix = "_Surface.bytes";
        private const string PrebakeRoot = "prebake_data/";
        private const string PrebakeSuffix = "_HeightPrebake";

        public static string HeightBinaryPrefix(string streamingAssetsPath, string prebakeResourcePath)
        {
            if (!prebakeResourcePath.StartsWith(PrebakeRoot, StringComparison.Ordinal)
                || !prebakeResourcePath.EndsWith(PrebakeSuffix, StringComparison.Ordinal))
                throw new ArgumentException("Invalid height prebake resource path: " + prebakeResourcePath);
            return Path.Combine(streamingAssetsPath, prebakeResourcePath.Substring(0,
                prebakeResourcePath.Length - PrebakeSuffix.Length));
        }

#if UNITY_EDITOR
        public static bool IsOrganized(string path) => path.StartsWith("Assets/Maps/TerrainGridV1/", StringComparison.Ordinal)
            || path.StartsWith("Assets/Maps/MainHeightMapLevel/", StringComparison.Ordinal);
        public static string DataDirectory(string levelPath)
        {
            string directory = Path.GetDirectoryName(levelPath).Replace('\\', '/');
            return IsOrganized(levelPath) ? directory + "/data" : directory;
        }
        public static string PrebakePath(string levelPath, string outputDirectory = null) => (outputDirectory ?? DataDirectory(levelPath)) + "/"
            + Path.GetFileNameWithoutExtension(levelPath) + PrebakeSuffix + ".asset";

        public const string ResourcesDirectory = "Assets/Resources/";
        public const string StreamingAssetsDirectory = "Assets/StreamingAssets";

        public static string PrebakeDirectory(string ownerPath) => ResourcesDirectory + PrebakeRoot
            + Path.GetFileName(Path.GetDirectoryName(ownerPath));

        public static string StreamingPrebakeDirectory(string resourcesPrebakeDirectory) =>
            StreamingAssetsDirectory + "/" + resourcesPrebakeDirectory.Substring(ResourcesDirectory.Length);

        public static string ResourcePath(string assetPath) => assetPath.Substring(ResourcesDirectory.Length,
            assetPath.Length - ResourcesDirectory.Length - ".asset".Length);
#endif
    }
}
