using System;
using System.IO;
using System.Reflection;
using AnimalGame.MapTest;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AnimalGame.Editor
{
    public static class HeightMapBinaryRegressionChecks
    {
        [MenuItem("Animal Game/Run Binary Height Cache Checks")]
        public static void Run()
        {
            string folder = "Assets/__BinaryHeightChecks_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            Object previousSelection = Selection.activeObject;
            try
            {
                var source = new Texture2D(17, 17, TextureFormat.R16, false, true);
                var pixels = new ushort[17 * 17];
                for (int y = 0; y < 17; y++) for (int x = 0; x < 17; x++)
                    pixels[y * 17 + x] = (ushort)(1000 + x * 1300 + y * 1900 + (x == 8 && y == 8 ? 12000 : 0));
                source.SetPixelData(pixels, 0);
                source.Apply();
                AssetDatabase.CreateAsset(source, folder + "/Source.asset");
                var level = ScriptableObject.CreateInstance<HeightMapLevelAsset>();
                AssetDatabase.CreateAsset(level, folder + "/Level.asset");
                var settings = new SerializedObject(level);
                settings.FindProperty("heightMap").objectReferenceValue = source;
                settings.FindProperty("bakedHeightResolution").intValue = 128;
                settings.FindProperty("mapWidthMeters").floatValue = 20;
                settings.FindProperty("mapHeightMeters").floatValue = 15;
                settings.FindProperty("minimumHeightMeters").floatValue = -35;
                settings.FindProperty("maximumHeightMeters").floatValue = 165;
                settings.FindProperty("normalizeSourceRange").boolValue = false;
                settings.FindProperty("surfaceSmoothingSigmaMeters").floatValue = 0.35f;
                settings.FindProperty("detailSmoothingSigmaMeters").floatValue = 0;
                settings.ApplyModifiedPropertiesWithoutUndo();

                HeightMapPrebakeEditor.Bake(level);
                var data = level.PrebakedHeightField;
                Require(data != null && data.Matches(level), "New bake did not assign a valid cache.");
                string binaryPrefix = HeightMapAssetPaths.HeightBinaryPrefix(HeightMapAssetPaths.StreamingAssetsDirectory,
                    level.PrebakedHeightPath);
                Require(data.DetailHeightGuid == data.RawDetailHeightGuid
                    && !File.Exists(binaryPrefix + HeightMapAssetPaths.DetailHeightSuffix), "Raw/detail were duplicated.");
                VerifySamples(level);
                string cacheGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(data));
                string rawGuid = data.RawDetailHeightGuid;
                string surfaceGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(data.SurfaceTexture));

                settings.Update();
                settings.FindProperty("detailSmoothingSigmaMeters").floatValue = 0.2f;
                settings.ApplyModifiedPropertiesWithoutUndo();
                Require(!data.Matches(level), "Changing smoothing did not invalidate the cache.");
                HeightMapPrebakeEditor.Bake(level);
                data = level.PrebakedHeightField;
                Require(data.DetailHeightGuid != data.RawDetailHeightGuid,
                    "Distinct detail channel was lost.");
                Require(cacheGuid == AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(data))
                    && rawGuid == data.RawDetailHeightGuid
                    && surfaceGuid == AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(data.SurfaceTexture)),
                    "Re-baking changed existing resource GUIDs.");
                VerifySamples(level);

                settings.Update();
                settings.FindProperty("detailSmoothingSigmaMeters").floatValue = 0;
                settings.ApplyModifiedPropertiesWithoutUndo();
                HeightMapPrebakeEditor.Bake(level);
                data = level.PrebakedHeightField;
                Require(data.DetailHeightGuid == data.RawDetailHeightGuid
                    && !File.Exists(binaryPrefix + HeightMapAssetPaths.DetailHeightSuffix), "Obsolete separate detail binary remained after rebake.");
                VerifySamples(level);

                string surfacePath = AssetDatabase.GUIDToAssetPath(data.SurfaceHeightGuid);
                byte[] valid = File.ReadAllBytes(surfacePath);
                try
                {
                    File.WriteAllBytes(surfacePath, new byte[7]);
                    Require(!data.HasHeightData && BakedHeightField.FromPrebakedData(data) == null,
                        "Malformed binary length was accepted.");
                }
                finally { File.WriteAllBytes(surfacePath, valid); }
                VerifyTiledPrebake(folder, level, data);
                Debug.Log("PASS: binary meter heights; all channels and interpolation; raw/detail deduplication; "
                    + "distinct smoothing; GUID and Player path loading; stable GUIDs on rebake; malformed data rejection; "
                    + "GPU texture; tiled prebake output and cleanup.");
            }
            finally
            {
                Selection.activeObject = previousSelection;
                string resources = HeightMapAssetPaths.PrebakeDirectory(folder + "/Level.asset");
                string binaries = HeightMapAssetPaths.StreamingPrebakeDirectory(resources);
                foreach (string path in new[] { resources, resources + "_Map", binaries, binaries + "_Map" })
                    if (AssetDatabase.IsValidFolder(path)) AssetDatabase.DeleteAsset(path);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        private static void VerifyTiledPrebake(string folder, HeightMapLevelAsset level, HeightMapPrebakedData legacy)
        {
            string mapName = Path.GetFileName(folder) + "_Map";
            AssetDatabase.CreateFolder(folder, mapName);
            string tiledPath = folder + "/" + mapName + "/TiledLevel.asset";
            string directory = HeightMapAssetPaths.PrebakeDirectory(tiledPath);
            string binaryDirectory = HeightMapAssetPaths.StreamingPrebakeDirectory(directory);
            var tiled = ScriptableObject.CreateInstance<TiledLevelAsset>();
            tiled.Configure(level.MapSizeMeters, Vector2.one, level,
                new[] { new TiledLevelAsset.Tile(Vector2Int.zero, level) });
            AssetDatabase.CreateAsset(tiled, tiledPath);

            HeightMapPrebakeEditor.Clean(tiled);
            Require(level.PrebakedHeightField == legacy, "Cleaning changed an existing cache outside prebake_data.");

            Selection.activeObject = level;
            Require(EditorApplication.ExecuteMenuItem(HeightMapPrebakeEditor.BakeMenuPath), "Prebake menu could not run.");
            var data = level.PrebakedHeightField;
            Require(data != null && data.Matches(level) && data != legacy, "Tiled bake did not assign a new valid cache.");
            foreach (Object asset in new Object[] { data, data.SurfaceTexture })
                Require(Path.GetDirectoryName(AssetDatabase.GetAssetPath(asset)).Replace('\\', '/') == directory,
                    "A cache asset was written outside the owning tiled level's Resources prebake_data.");
            foreach (string guid in new[] { data.RawDetailHeightGuid, data.DetailHeightGuid, data.SurfaceHeightGuid })
                Require(Path.GetDirectoryName(AssetDatabase.GUIDToAssetPath(guid)).Replace('\\', '/') == binaryDirectory,
                    "A height binary was written outside the owning tiled level's StreamingAssets prebake_data.");
            Require(level.PrebakedHeightPath == HeightMapAssetPaths.ResourcePath(AssetDatabase.GetAssetPath(data)),
                "Tile did not save its Resources path.");
            using (var runtime = new TiledMapRuntime(tiled, true, spawnPosition: Vector2.zero, useEditorHeightFiles: true))
                Require(runtime.TrySample(Vector2.zero, out _) && !runtime.HasPendingLoads,
                    "The spawn tile did not load synchronously.");

            Directory.CreateDirectory(directory + "/Nested");
            File.WriteAllText(directory + "/Nested/Unreferenced.txt", "test");
            HeightMapPrebakeEditor.Clean(tiled);
            Require(Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0,
                "Cleaning did not empty prebake_data.");
            Require(Directory.Exists(binaryDirectory) && Directory.GetFileSystemEntries(binaryDirectory).Length == 0,
                "Cleaning did not empty the owning StreamingAssets prebake directory.");
            Require(level.PrebakedHeightField == null && File.Exists(AssetDatabase.GetAssetPath(legacy))
                && level.HeightMap != null, "Cleaning did not clear only the generated cache.");

            Selection.activeObject = tiled;
            Require(EditorApplication.ExecuteMenuItem(HeightMapPrebakeEditor.BakeMenuPath)
                && level.PrebakedHeightField != null && level.PrebakedHeightField.Matches(level),
                "Tiled level could not be baked after cleaning.");
        }

        private static void VerifySamples(HeightMapLevelAsset level)
        {
            var data = level.PrebakedHeightField;
            Require(data.HasHeightData && !data.SurfaceTexture.isReadable, "GPU height texture retained a CPU copy.");
            using var expected = BakedHeightField.Bake(level.HeightMap, level.BakedHeightResolution,
                level.MapSizeMeters, level.MinimumHeightMeters, level.MaximumHeightMeters,
                level.NormalizeSourceRange, level.SurfaceSmoothingSigmaMeters, level.DetailSmoothingSigmaMeters);
            using var actual = BakedHeightField.FromPrebakedData(data);
            Require(actual != null, "GUID-resolved binaries did not load.");
            var loaderType = typeof(TiledMapRuntime).Assembly.GetType("AnimalGame.MapTest.HeightFileLoader", true);
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            using var playerLoader = (IDisposable)Activator.CreateInstance(loaderType, instance, null,
                new object[] { Application.streamingAssetsPath }, null);
            using var playerField = (BakedHeightField)loaderType.GetMethod("ReadImmediately", instance)
                .Invoke(playerLoader, new object[] { level });
            int side = actual.Width;
            for (int y = 0; y < side; y++) for (int x = 0; x < side; x++)
                Compare(expected, actual, new Vector2(x / (float)(side - 1), y / (float)(side - 1)));
            foreach (var uv in new[] { new Vector2(0.1234f, 0.4567f), new Vector2(0.999f, 0.002f), Vector2.one * 0.5f })
            {
                Compare(expected, actual, uv);
                Compare(expected, playerField, uv);
            }
            Require(actual.GetSurfaceHeightSample(0, 0) == expected.GetSurfaceHeightSample(0, 0),
                "Binary values are not exact meter heights.");
            actual.Dispose();
            Require(data.SurfaceTexture != null, "Disposing a field destroyed the borrowed surface texture.");
        }

        private static void Compare(BakedHeightField expected, BakedHeightField actual, Vector2 uv)
        {
            Require(expected.SampleRawDetailHeight(uv) == actual.SampleRawDetailHeight(uv), "Raw height changed at " + uv);
            Require(expected.SampleDetailHeight(uv) == actual.SampleDetailHeight(uv), "Detail height changed at " + uv);
            Require(expected.SampleSurfaceHeight(uv) == actual.SampleSurfaceHeight(uv), "Surface height changed at " + uv);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
