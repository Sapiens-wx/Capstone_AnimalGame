using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Profiling;
using UnityEngine;

namespace AnimalGame.MapTest
{
    /// <summary>Tile registry, height loading and coordinate queries.</summary>
    public sealed class TiledMapRuntime : IDisposable, IMapHeightSource
    {
        private static readonly ProfilerMarker QueueFilesMarker = new("TerrainTile.HeightFiles.Queue");
        private static readonly ProfilerMarker IntegrateFilesMarker = new("TerrainTile.HeightFiles.Integrate");
        private static readonly ProfilerMarker CaptureBakeMarker = new("TerrainTile.HeightBake.Capture");
        private static readonly ProfilerMarker IntegrateBakeMarker = new("TerrainTile.HeightBake.Integrate");
        private readonly HeightFileLoader fileLoader;

        private struct PendingLoad
        {
#if UNITY_EDITOR
            internal ResourceRequest Resource;
#endif
            internal HeightFileLoader.Request Files;
            internal Task<BakedHeightField.PreparedHeight> Bake;
        }

        public sealed class Tile
        {
            public readonly Vector2Int Coordinate;
            public readonly HeightMapLevelAsset Level;
            public BakedHeightField Field { get; private set; }
            public bool UsesPrebake { get; private set; }
            internal Tile(Vector2Int coordinate, HeightMapLevelAsset level)
            { Coordinate = coordinate; Level = level; }

            internal void SetHeightField(BakedHeightField field, bool cached)
            { Field = field; UsesPrebake = cached; }
        }
        private readonly Dictionary<Vector2Int, Tile> resident = new Dictionary<Vector2Int, Tile>();
        private readonly Dictionary<Tile, PendingLoad> pending = new();
        private readonly Vector2 mapSize, tileSize;
        private readonly Vector2Int gridSize;
        private readonly int resolutionLimit;
        private readonly bool usePrebakes;
        private Vector2Int? requestedNeighborhood;
        public IEnumerable<Tile> Tiles => resident.Values;
        public Vector2 MapSizeMeters => mapSize;
        public int TileCount => resident.Count;
        public bool HasPendingLoads => pending.Count > 0;
        public TiledLevelAsset Definition { get; }
        public TiledMapRuntime(TiledLevelAsset definition, bool usePrebakes, int resolutionLimit = int.MaxValue,
            Vector2? spawnPosition = null, bool useEditorHeightFiles = false)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (!definition.Validate(out string error)) throw new ArgumentException(error);
            Definition = definition;
            mapSize = definition.MapSizeMeters;
            tileSize = definition.TileSizeMeters;
            gridSize = definition.GridSize;
            this.resolutionLimit = resolutionLimit;
            this.usePrebakes = usePrebakes;
#if UNITY_EDITOR
            if (usePrebakes && useEditorHeightFiles) fileLoader = new HeightFileLoader();
#else
            if (usePrebakes) fileLoader = new HeightFileLoader(Application.streamingAssetsPath);
#endif
            try
            {
                foreach (var entry in definition.Tiles)
                    resident.Add(entry.coordinate, new Tile(entry.coordinate, entry.level));

                if (usePrebakes && spawnPosition.HasValue)
                {
                    Vector2 spawn = Vector2.Min(Vector2.Max(spawnPosition.Value, Vector2.zero), mapSize);
                    if (!TryLocate(spawn, out Tile spawnTile, out _))
                        spawnTile = resident[definition.Tiles[0].coordinate];
                    LoadFieldImmediately(spawnTile);
                    RequestNeighborhood(spawnTile.Coordinate);
                    return;
                }

                foreach (var tile in resident.Values)
                    LoadFieldImmediately(tile);
            }
            catch { Dispose(); throw; }
        }

        public void RequestNeighborhood(Vector2 position)
        {
            if (TryLocate(position, out Tile tile, out _)) RequestNeighborhood(tile.Coordinate);
        }

        private void RequestNeighborhood(Vector2Int center)
        {
            if (requestedNeighborhood == center) return;
            requestedNeighborhood = center;
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                if (!resident.TryGetValue(center + new Vector2Int(x, y), out Tile tile)
                    || tile.Field != null || pending.ContainsKey(tile)) continue;

                if (fileLoader != null)
                {
                    HeightFileLoader.Request files = null;
                    if (UsesHeightFiles(tile))
                    {
                        using (QueueFilesMarker.Auto())
                            files = fileLoader.Enqueue(tile.Level);
                    }
                    // A cache path can remain serialized even when the local prebake is missing.
                    pending.Add(tile, new PendingLoad { Files = files });
                    if (files != null)
                        Debug.Log($"[{DateTime.Now:HH:mm:ss.fff}] Queued height file load: ({tile.Coordinate.x}, {tile.Coordinate.y})");
                    continue;
                }

#if UNITY_EDITOR
                ResourceRequest request = tile.Level.RequestPrebakedHeightField();
                pending.Add(tile, new PendingLoad { Resource = request });
                if (request != null)
                    Debug.Log($"[{DateTime.Now:HH:mm:ss.fff}] Loading height tile asynchronously: ({tile.Coordinate.x}, {tile.Coordinate.y})");
#else
                pending.Add(tile, default);
#endif
            }
        }

        public bool TryCompleteNextLoad(out Tile loaded)
        {
            loaded = null;
            foreach (var (tile, load) in pending)
            {
                if (load.Files?.IsDone == false || load.Bake?.IsCompleted == false) continue;
#if UNITY_EDITOR
                if (load.Resource != null && !load.Resource.isDone) continue;
#endif
                try
                {
                    if (load.Bake != null)
                    {
                        CompleteSourceBake(tile, load.Bake);
                    }
                    else if (load.Files == null || !TryCompleteFileLoad(tile, load.Files))
                    {
                        if (fileLoader != null)
                        {
                            pending[tile] = new PendingLoad { Bake = QueueSourceBake(tile) };
                            // Start at most one source snapshot or upload per frame.
                            return false;
                        }
#if UNITY_EDITOR
                        var cache = load.Resource?.asset as HeightMapPrebakedData;
                        BuildField(tile, cache);
                        tile.Level.AssignLoadedPrebake(tile.UsesPrebake ? cache : null);
#else
                        BuildField(tile, null);
#endif
                    }
                    FinishPendingLoad(tile);
                    loaded = tile;
                    return true;
                }
                catch (Exception error)
                {
                    pending.Remove(tile);
                    Debug.LogException(error);
                    return false;
                }
            }
            return false;
        }

        internal Tile LoadDestinationTile(Vector2 position)
        {
            if (!TryLocate(position, out Tile tile, out _) || tile.Field != null) return null;
            if (pending.TryGetValue(tile, out var load) && load.Bake?.IsCompleted == true)
                CompleteSourceBake(tile, load.Bake);
            else if (load.Files?.IsDone == true)
            {
                if (!TryCompleteFileLoad(tile, load.Files)) BuildField(tile, null);
            }
            else
                LoadFieldImmediately(tile);
            FinishPendingLoad(tile);
            return tile;
        }

        private bool TryCompleteFileLoad(Tile tile, HeightFileLoader.Request request)
        {
            BakedHeightField field;
            using (IntegrateFilesMarker.Auto())
                field = request.CreateField();
            if (field == null) return false;
            tile.SetHeightField(field, true);
            Debug.Log($"[{DateTime.Now:HH:mm:ss.fff}] Finished loading height tile from files: ({tile.Coordinate.x}, {tile.Coordinate.y}), worker {request.ReadMilliseconds:F1} ms");
            return true;
        }

        private Task<BakedHeightField.PreparedHeight> QueueSourceBake(Tile tile)
        {
            using var marker = CaptureBakeMarker.Auto();
            var level = tile.Level;
            return fileLoader.EnqueueBake(BakedHeightField.CaptureBake(level.HeightMap,
                Mathf.Min(level.BakedHeightResolution, resolutionLimit), level.MapSizeMeters,
                level.MinimumHeightMeters, level.MaximumHeightMeters, level.NormalizeSourceRange,
                level.SurfaceSmoothingSigmaMeters, level.DetailSmoothingSigmaMeters));
        }

        private static void CompleteSourceBake(Tile tile, Task<BakedHeightField.PreparedHeight> bake)
        {
            using var marker = IntegrateBakeMarker.Auto();
            tile.SetHeightField(bake.GetAwaiter().GetResult().CreateField(), false);
        }

        private void FinishPendingLoad(Tile tile)
        {
#if UNITY_EDITOR
            if (pending.Remove(tile, out var load) && load.Resource != null)
                Debug.Log($"[{DateTime.Now:HH:mm:ss.fff}] Finished loading height tile: ({tile.Coordinate.x}, {tile.Coordinate.y})");
#else
            pending.Remove(tile);
#endif
        }

        private bool UsesHeightFiles(Tile tile) => fileLoader != null && !string.IsNullOrEmpty(tile.Level.PrebakedHeightPath);

        private void LoadFieldImmediately(Tile tile)
        {
            if (UsesHeightFiles(tile))
            {
                BakedHeightField field = fileLoader.ReadImmediately(tile.Level);
                if (field != null)
                {
                    tile.SetHeightField(field, true);
                    return;
                }
            }
#if UNITY_EDITOR
            BuildField(tile, usePrebakes ? tile.Level.LoadPrebakedHeightField() : null);
#else
            BuildField(tile, null);
#endif
        }

        private void BuildField(Tile tile, HeightMapPrebakedData cache)
        {
            var level = tile.Level;
#if UNITY_EDITOR
            if (cache != null && cache.Matches(level))
            {
                tile.SetHeightField(BakedHeightField.FromPrebakedData(cache), true);
                return;
            }
#endif
            var field = BakedHeightField.Bake(level.HeightMap, Mathf.Min(level.BakedHeightResolution, resolutionLimit),
                level.MapSizeMeters, level.MinimumHeightMeters, level.MaximumHeightMeters,
                level.NormalizeSourceRange, level.SurfaceSmoothingSigmaMeters, level.DetailSmoothingSigmaMeters);
            tile.SetHeightField(field, false);
        }
        public bool TryLocate(Vector2 position, out Tile tile, out Vector2 local)
        {
            tile = null;
            local = default;
            Vector2 size = mapSize;
            if (float.IsNaN(position.x) || float.IsNaN(position.y) || position.x < 0 || position.y < 0
                || position.x > size.x || position.y > size.y) return false;
            Vector2 step = tileSize;
            Vector2Int grid = gridSize;
            // Interior boundaries belong to the positive tile; the last outer edge stays in the last tile.
            var coordinate = new Vector2Int(Mathf.Min(Mathf.FloorToInt(position.x / step.x), grid.x - 1),
                Mathf.Min(Mathf.FloorToInt(position.y / step.y), grid.y - 1));
            if (!resident.TryGetValue(coordinate, out tile)) return false;
            local = position - Vector2.Scale(coordinate, step);
            return true;
        }
        public bool TrySample(Vector2 position, out float height, int channel = 0)
        {
            height = 0;
            if (!TryLocate(position, out var tile, out var local) || tile.Field == null) return false;
            Vector2 size = tileSize;
            var uv = new Vector2(local.x / size.x, local.y / size.y);
            if (!tile.Field.IsPlayable(uv)) return false;
            height = channel == 1 ? tile.Field.SampleDetailHeight(uv)
                : channel == 2 ? tile.Field.SampleRawDetailHeight(uv) : tile.Field.SampleSurfaceHeight(uv);
            return true;
        }
        public bool TrySampleWater(Vector2 position, out float depth)
        {
            depth = 0;
            if (!TrySample(position, out _) || !TryLocate(position, out var tile, out var local)) return false;
            depth = tile.Level.SampleStaticWaterDepth(local);
            return true;
        }
        public bool TrySampleWaterFlow(Vector2 position, out Vector2 flow)
        {
            flow = Vector2.zero;
            return TrySample(position, out _) && TryLocate(position, out var tile, out var local)
                && tile.Level.TrySampleStaticWaterFlow(local, out flow);
        }
        public Vector2 SampleSpacing(Vector2 position)
        {
            if (!TryLocate(position, out var tile, out _) || tile.Field == null) return Vector2.zero;
            return new Vector2(tile.Field.TexelSizeXMeters, tile.Field.TexelSizeYMeters);
        }
        public void Dispose()
        {
            fileLoader?.Dispose();
            foreach (var tile in resident.Values)
            {
                tile.Field?.Dispose();
#if UNITY_EDITOR
                if (usePrebakes) tile.Level.AssignLoadedPrebake(null);
#endif
            }
            pending.Clear();
            resident.Clear();
        }
    }
}
