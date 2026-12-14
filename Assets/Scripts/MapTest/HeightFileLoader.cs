using System;
using System.Collections.Generic;
using System.Diagnostics;
#if UNITY_EDITOR
using System.Globalization;
#endif
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;

namespace AnimalGame.MapTest
{
    internal sealed class HeightFileLoader : IDisposable
    {
        private readonly Queue<Action> queue = new();
        private readonly string streamingAssetsPath;
        private bool stopped;

        internal HeightFileLoader(string streamingAssetsPath = null)
        {
            this.streamingAssetsPath = streamingAssetsPath;
            var thread = new Thread(ProcessQueue) { IsBackground = true, Name = "Terrain height loading" };
            thread.Start();
        }

        internal Request Enqueue(HeightMapLevelAsset level)
        {
            var request = CreateRequest(level);
            if (request == null) return null;
            Enqueue(request.Read);
            return request;
        }

        internal Task<BakedHeightField.PreparedHeight> EnqueueBake(Func<BakedHeightField.PreparedHeight> bake)
        {
            var completion = new TaskCompletionSource<BakedHeightField.PreparedHeight>();
            Enqueue(() =>
            {
                try { completion.SetResult(bake()); }
                catch (Exception error) { completion.SetException(error); }
            });
            return completion.Task;
        }

        private void Enqueue(Action work)
        {
            lock (queue)
            {
                queue.Enqueue(work);
                Monitor.Pulse(queue);
            }
        }

        internal BakedHeightField ReadImmediately(HeightMapLevelAsset level)
        {
            var request = CreateRequest(level);
            if (request == null) return null;
            request.Read();
            return request.CreateField();
        }

        private Request CreateRequest(HeightMapLevelAsset level)
        {
#if UNITY_EDITOR
            if (streamingAssetsPath == null)
            {
                try { return new Request(level); }
                catch (Exception exception) when (IsMissingFile(exception)) { return null; }
            }
#endif
            return new Request(level, streamingAssetsPath);
        }

        private static bool IsMissingFile(Exception exception) => exception is FileNotFoundException or DirectoryNotFoundException;

        private void ProcessQueue()
        {
            while (true)
            {
                Action work;
                lock (queue)
                {
                    while (queue.Count == 0 && !stopped) Monitor.Wait(queue);
                    if (stopped) return;
                    work = queue.Dequeue();
                }
                work();
            }
        }

        public void Dispose()
        {
            // Drop queued work and let the active load finish off the main thread.
            lock (queue)
            {
                stopped = true;
                queue.Clear();
                Monitor.Pulse(queue);
            }
        }

        internal sealed class Request
        {
            private readonly string assetPath, rawPath, detailPath, surfacePath;
            private readonly int resolution;
            private readonly Vector2 mapSize;
            private readonly float minimum, maximum, sourceMinimum, sourceMaximum;
            private readonly bool optionalDetailFile;
            private float[] raw, detail, surface, pixels;
            private Exception error;
            private volatile bool done;
            internal bool IsDone => done;
            internal double ReadMilliseconds { get; private set; }

            internal Request(HeightMapLevelAsset level, string streamingAssetsPath)
            {
                assetPath = HeightMapAssetPaths.HeightBinaryPrefix(streamingAssetsPath, level.PrebakedHeightPath);
                resolution = level.BakedHeightResolution;
                mapSize = level.MapSizeMeters;
                minimum = level.MinimumHeightMeters;
                maximum = level.MaximumHeightMeters;
                sourceMinimum = 0f;
                sourceMaximum = 1f;
                rawPath = assetPath + HeightMapAssetPaths.RawHeightSuffix;
                detailPath = assetPath + HeightMapAssetPaths.DetailHeightSuffix;
                surfacePath = assetPath + HeightMapAssetPaths.SurfaceHeightSuffix;
                optionalDetailFile = true;
            }

#if UNITY_EDITOR
            internal Request(HeightMapLevelAsset level)
            {
                string projectRoot = Path.GetDirectoryName(Application.dataPath);
                assetPath = Path.Combine(projectRoot, HeightMapAssetPaths.ResourcesDirectory + level.PrebakedHeightPath + ".asset");
                // Read the text metadata without instantiating the Unity asset and its texture dependencies.
                var fields = ReadFields(assetPath);
                string sourcePath = ResolvePath(fields, "sourceHeightMap", projectRoot, assetPath);
                resolution = int.Parse(fields["resolution"], CultureInfo.InvariantCulture);
                mapSize = level.MapSizeMeters;
                minimum = ParseFloat(fields, "minimumHeightMeters");
                maximum = ParseFloat(fields, "maximumHeightMeters");
                sourceMinimum = ParseFloat(fields, "sourceMinimum");
                sourceMaximum = ParseFloat(fields, "sourceMaximum");
                string[] dimensions = fields["mapSizeMeters"].Trim('{', '}').Split(',');
                var cachedSize = new Vector2(float.Parse(dimensions[0].Substring(2), CultureInfo.InvariantCulture),
                    float.Parse(dimensions[1].TrimStart().Substring(2), CultureInfo.InvariantCulture));
                if (!BitConverter.IsLittleEndian || resolution <= 0 || resolution > 4096
                    || fields["heightDataVersion"] != HeightMapPrebakedData.CurrentHeightDataVersion.ToString(CultureInfo.InvariantCulture)
                    || sourcePath != Path.GetFullPath(Path.Combine(projectRoot, AssetDatabase.GetAssetPath(level.HeightMap)))
                    || resolution != level.BakedHeightResolution || cachedSize != mapSize
                    || !Mathf.Approximately(minimum, level.MinimumHeightMeters)
                    || !Mathf.Approximately(maximum, level.MaximumHeightMeters)
                    || (fields["normalizeSourceRange"] == "1") != level.NormalizeSourceRange
                    || !Mathf.Approximately(ParseFloat(fields, "surfaceSmoothingSigmaMeters"), level.SurfaceSmoothingSigmaMeters)
                    || !Mathf.Approximately(ParseFloat(fields, "detailSmoothingSigmaMeters"), level.DetailSmoothingSigmaMeters))
                    throw new InvalidDataException($"Height prebake does not match the terrain settings: {assetPath}");

                rawPath = ResolveGuid(fields["rawDetailHeightGuid"], projectRoot, assetPath);
                detailPath = ResolveGuid(fields["detailHeightGuid"], projectRoot, assetPath);
                surfacePath = ResolveGuid(fields["surfaceHeightGuid"], projectRoot, assetPath);
            }
#endif

            internal void Read()
            {
                var timer = Stopwatch.StartNew();
                try
                {
                    if (!BitConverter.IsLittleEndian || resolution <= 0 || resolution > 4096)
                        throw new InvalidDataException("Invalid height data format: " + assetPath);
                    int count = resolution * resolution;
                    raw = ReadFloats(rawPath, count);
                    detail = detailPath == rawPath || (optionalDetailFile && !File.Exists(detailPath))
                        ? raw : ReadFloats(detailPath, count);
                    surface = ReadFloats(surfacePath, count);
                    pixels = new float[count];
                    if (minimum != maximum)
                    {
                        float range = maximum - minimum;
                        for (int i = 0; i < count; i++) pixels[i] = Math.Clamp((surface[i] - minimum) / range, 0f, 1f);
                    }
                }
                catch (Exception exception) { error = exception; }
                finally
                {
                    ReadMilliseconds = timer.Elapsed.TotalMilliseconds;
                    done = true;
                }
            }

            internal BakedHeightField CreateField()
            {
                if (IsMissingFile(error)) return null;
                if (error != null) throw new IOException($"Failed to read height files for {assetPath}", error);
                return BakedHeightField.FromHeightFiles(resolution, mapSize, minimum, maximum, sourceMinimum, sourceMaximum,
                    raw, detail, surface, pixels);
            }

#if UNITY_EDITOR
            private static Dictionary<string, string> ReadFields(string path)
            {
                var fields = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string line in File.ReadLines(path))
                {
                    if (line.Length < 4 || line[0] != ' ' || line[1] != ' ' || line[2] == ' ') continue;
                    int colon = line.IndexOf(':', 2);
                    if (colon >= 0) fields.Add(line.Substring(2, colon - 2), line.Substring(colon + 1).Trim());
                }
                return fields;
            }

            private static float ParseFloat(Dictionary<string, string> fields, string name) =>
                float.Parse(fields[name], CultureInfo.InvariantCulture);

            private static string ResolvePath(Dictionary<string, string> fields, string name, string projectRoot, string assetPath)
            {
                string reference = fields[name];
                int guidIndex = reference.IndexOf("guid: ", StringComparison.Ordinal) + 6;
                if (guidIndex >= 6 && reference.Length >= guidIndex + 32)
                {
                    return ResolveGuid(reference.Substring(guidIndex, 32), projectRoot, assetPath);
                }
                throw new InvalidDataException($"Could not resolve {name} in {assetPath}.");
            }

            private static string ResolveGuid(string guid, string projectRoot, string assetPath)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path))
                    throw new FileNotFoundException($"Could not resolve GUID {guid} in {assetPath}.");
                return Path.GetFullPath(Path.Combine(projectRoot, path));
            }
#endif
        }

        internal static float[] ReadFloats(string path, int count)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length != (long)count * sizeof(float))
                throw new InvalidDataException($"Unexpected height file size: {path}");

            var values = new float[count];
            Span<byte> remaining = MemoryMarshal.AsBytes(values.AsSpan());
            while (!remaining.IsEmpty)
            {
                int read = stream.Read(remaining.Slice(0, Math.Min(remaining.Length, 64 * 1024)));
                if (read == 0) throw new EndOfStreamException(path);
                remaining = remaining.Slice(read);
            }
            return values;
        }
    }
}
