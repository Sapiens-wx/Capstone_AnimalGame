using System;
using System.Collections.Generic;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.World.Map;
using UnityEngine;
using UnityEngine.Rendering;

namespace AnimalGame.World.Checkpoints
{
    public sealed class CheckpointManager : Singleton<CheckpointManager>
    {
        private const float SyncHoldDuration = .65f;
        private const int CoverageSides = 64;
        [SerializeField] private Shader fogShader;
        [SerializeField, Range(128, 4096)] private int fogResolution = 1024;
        [SerializeField, Min(0.01f)] private float transitionWidthMeters = 8f;
        [SerializeField, Min(0.01f)] private float noiseScaleMeters = 24f;
        [SerializeField, Min(0f)] private float noiseAmplitudeMeters = 4f;

        private Checkpoint[] checkpoints;
        private Vector2[] positions;
        private Vector4[] seeds;
        private readonly List<WorldInteraction> overlaps = new();
        private MapTestSceneController map;
        private ComputeBuffer seedBuffer;
        private Material fogMaterial;
        private RenderTexture fogTexture;
        private Checkpoint syncTarget;
        private bool interactWasHeld, syncHolding;
        private float syncElapsed;
        public IReadOnlyList<Checkpoint> Checkpoints => checkpoints;
        public int Revision { get; private set; }
        internal bool HasSurveyData => Array.Exists(checkpoints, checkpoint => checkpoint.Visited);

        protected override void Awake()
        {
            base.Awake();
            // Survey points can belong to a tower or sit elsewhere in the scene.
            var regions = new List<Checkpoint>();
            var candidates = new List<Checkpoint>();
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                root.GetComponentsInChildren(true, candidates);
                foreach (Checkpoint candidate in candidates)
                    if (!candidate.RevealsOnContact || candidate.transform.IsChildOf(transform))
                        regions.Add(candidate);
            }
            checkpoints = regions.ToArray();
            positions = new Vector2[checkpoints.Length];
            seeds = new Vector4[Mathf.Max(1, checkpoints.Length)];
            var pointIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (Checkpoint checkpoint in checkpoints)
            {
                if (checkpoint.HasMapPointId && !pointIds.Add(checkpoint.MapPointId))
                    throw new InvalidOperationException($"Duplicate map sync point ID: {checkpoint.MapPointId}");
                checkpoint.Owner = this;
                checkpoint.ResetVisit();
            }
            interactWasHeld = WorldStationInteraction.IsInteractHeld();
            SaveSystem.Changed += RefreshFog;
        }

        private void LateUpdate()
        {
            bool held = WorldStationInteraction.IsInteractHeld();
            bool pressed = held && !interactWasHeld;
            interactWasHeld = held;
            var player = HeightMapPlayerSceneBootstrap.inst;
            if (player == null || player.gameObject.scene != gameObject.scene || player.map == null
                || !player.map.HasGeneratedMap || player.robot == null)
            {
                SetSyncTarget(null);
                return;
            }
            EnsureFog(player.map);
            if (Time.timeScale <= 0f || !Array.Exists(checkpoints, CanUseInWorld))
            {
                SetSyncTarget(null);
                return;
            }

            RobotMover robot = player.robot;
            bool canSync = Application.isFocused && robot.TowerCollisionRoot == null
                && WorldStationInteraction.CanUseControls(robot);
            WorldInteractionQuery.Query(robot.GetCollisionShape(map), WorldInteractionKind.Checkpoint,
                map, gameObject.scene, overlaps);
            bool changed = false;
            Checkpoint nearest = null;
            float closest = float.PositiveInfinity;
            foreach (WorldInteraction interaction in overlaps)
            {
                if (!interaction.TryGetComponent(out Checkpoint checkpoint) || checkpoint.Owner != this
                    || !checkpoint.isActiveAndEnabled) continue;
                changed |= checkpoint.TryVisitOnContact();
                if (!canSync || !checkpoint.IsStandaloneMapPoint || checkpoint.Visited) continue;
                float distance = ((Vector2)(checkpoint.transform.position - robot.transform.position)).sqrMagnitude;
                if (distance >= closest) continue;
                closest = distance;
                nearest = checkpoint;
            }
            if (changed) RefreshFog();
            SetSyncTarget(nearest);
            if (syncTarget == null) return;
            if (!held)
            {
                syncHolding = false;
                syncElapsed = 0f;
            }
            else if (pressed) syncHolding = true;

            if (syncHolding) syncElapsed += Time.deltaTime;
            if (syncElapsed >= SyncHoldDuration)
            {
                syncHolding = false;
                syncElapsed = 0f;
                var menu = WorldMapUI.Instance;
                if (menu != null && menu.OpenMapPoint(syncTarget)) SetSyncTarget(null);
            }
            syncTarget?.SetSyncHint(true, syncElapsed / SyncHoldDuration);
        }

        private static bool CanUseInWorld(Checkpoint checkpoint) => !checkpoint.IsStationBound && !checkpoint.Visited;

        private void SetSyncTarget(Checkpoint target)
        {
            if (syncTarget == target) return;
            if (syncTarget != null) syncTarget.SetSyncHint(false);
            syncTarget = target;
            syncHolding = false;
            syncElapsed = 0f;
        }

        public RenderTexture GetFog(MapTestSceneController sceneMap)
        {
            EnsureFog(sceneMap);
            return fogTexture;
        }

        public bool TryGetStationRegion(MapTestSceneController sceneMap, string stationId, Vector2 stationPosition,
            out Vector2 revealOrigin, out Rect bounds)
            => TryGetSurveyRegion(sceneMap, stationId, null, stationPosition, out revealOrigin, out bounds);

        internal bool TryGetMapPointRegion(MapTestSceneController sceneMap, Checkpoint point,
            out Vector2 revealOrigin, out Rect bounds)
            => TryGetSurveyRegion(sceneMap, null, point, Vector2.zero, out revealOrigin, out bounds);

        private bool TryGetSurveyRegion(MapTestSceneController sceneMap, string stationId, Checkpoint point,
            Vector2 stationPosition, out Vector2 revealOrigin, out Rect bounds)
        {
            revealOrigin = default;
            bounds = default;
            if (point == null && string.IsNullOrWhiteSpace(stationId)) return false;

            EnsureFog(sceneMap);
            Vector2 size = map.MapSizeMeters;
            var polygon = new List<Vector2>();
            var clipped = new List<Vector2>();
            Vector2 min = size, max = Vector2.zero;
            float nearestSeedDistance = float.PositiveInfinity;
            for (int index = 0; index < checkpoints.Length; index++)
            {
                Checkpoint checkpoint = checkpoints[index];
                if (point != null ? checkpoint != point : checkpoint.StationId != stationId) continue;
                Vector2 seed = positions[index];
                polygon.Clear();
                polygon.Add(Vector2.zero);
                polygon.Add(new Vector2(size.x, 0f));
                polygon.Add(size);
                polygon.Add(new Vector2(0f, size.y));
                // Frame the same nearest-point region and distance cap used by the fog.
                for (int i = 0; i < positions.Length && polygon.Count > 0; i++)
                {
                    if (i == index) continue;
                    ClipRegion(ref polygon, ref clipped, (seed + positions[i]) * .5f, positions[i] - seed);
                }
                float radius = checkpoint.CoverageRadiusMeters;
                if (radius > 0f)
                {
                    for (int side = 0; side < CoverageSides && polygon.Count > 0; side++)
                    {
                        float angle = 2f * Mathf.PI * side / CoverageSides;
                        var outward = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                        ClipRegion(ref polygon, ref clipped, seed + outward * radius, outward);
                    }
                }
                if (polygon.Count == 0) continue;

                foreach (Vector2 vertex in polygon)
                {
                    min = Vector2.Min(min, vertex);
                    max = Vector2.Max(max, vertex);
                }
                float distance = (seed - stationPosition).sqrMagnitude;
                if (distance >= nearestSeedDistance) continue;
                nearestSeedDistance = distance;
                revealOrigin = seed;
            }
            if (float.IsPositiveInfinity(nearestSeedDistance)) return false;
            bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return true;
        }

        private static void ClipRegion(ref List<Vector2> polygon, ref List<Vector2> clipped, Vector2 midpoint, Vector2 normal)
        {
            Vector2 from = polygon[^1];
            float fromDistance = Vector2.Dot(from - midpoint, normal);
            foreach (Vector2 to in polygon)
            {
                float toDistance = Vector2.Dot(to - midpoint, normal);
                bool fromInside = fromDistance <= 0f;
                bool toInside = toDistance <= 0f;
                if (fromInside != toInside)
                    clipped.Add(Vector2.LerpUnclamped(from, to, fromDistance / (fromDistance - toDistance)));
                if (toInside) clipped.Add(to);
                from = to;
                fromDistance = toDistance;
            }
            (polygon, clipped) = (clipped, polygon);
            clipped.Clear();
        }

        // The caller owns this temporary snapshot and releases it with RenderTexture.ReleaseTemporary.
        public RenderTexture CaptureFog(MapTestSceneController sceneMap)
        {
            RenderTexture source = GetFog(sceneMap);
            var snapshot = RenderTexture.GetTemporary(source.descriptor);
            snapshot.filterMode = source.filterMode;
            snapshot.wrapMode = source.wrapMode;
            try
            {
                RenderTexture previous = RenderTexture.active;
                try { Graphics.Blit(source, snapshot); }
                finally { RenderTexture.active = previous; }
                return snapshot;
            }
            catch
            {
                RenderTexture.ReleaseTemporary(snapshot);
                throw;
            }
        }

        private void EnsureFog(MapTestSceneController sceneMap)
        {
            if (fogTexture != null) return;
            map = sceneMap;
            for (int i = 0; i < checkpoints.Length; i++)
            {
                positions[i] = InteractionShape.ToQuery(checkpoints[i].transform.position, map);
                seeds[i] = new Vector4(positions[i].x, positions[i].y, 0, checkpoints[i].CoverageRadiusMeters);
            }
            seedBuffer = new ComputeBuffer(seeds.Length, sizeof(float) * 4);
            fogMaterial = new Material(fogShader) { hideFlags = HideFlags.HideAndDontSave };
            fogMaterial.SetBuffer("_Checkpoints", seedBuffer);
            fogMaterial.SetInt("_CheckpointCount", checkpoints.Length);
            fogMaterial.SetVector("_MapSize", map.MapSizeMeters);
            fogMaterial.SetFloat("_TransitionWidth", transitionWidthMeters);
            fogMaterial.SetFloat("_NoiseScale", noiseScaleMeters);
            fogMaterial.SetFloat("_NoiseAmplitude", noiseAmplitudeMeters);
            Vector2 size = map.MapSizeMeters;
            float scale = fogResolution / Mathf.Max(size.x, size.y);
            fogTexture = new RenderTexture(Mathf.Max(1, Mathf.RoundToInt(size.x * scale)),
                Mathf.Max(1, Mathf.RoundToInt(size.y * scale)), 0, RenderTextureFormat.R8, RenderTextureReadWrite.Linear)
            {
                name = "Checkpoint discovery fog", filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
            };
            fogTexture.Create();
            RefreshSeeds();
            RenderFog();
        }

        private void RefreshFog()
        {
            if (fogTexture == null || !RefreshSeeds()) return;
            RenderFog();
        }

        private bool RefreshSeeds()
        {
            bool changed = false;
            for (int i = 0; i < checkpoints.Length; i++)
            {
                float visible = checkpoints[i].Visited ? 1f : 0f;
                changed |= seeds[i].z != visible;
                seeds[i].z = visible;
            }
            return changed;
        }

        private void RenderFog()
        {
            seedBuffer.SetData(seeds);
            RenderTexture previous = RenderTexture.active;
            try { Graphics.Blit(Texture2D.blackTexture, fogTexture, fogMaterial); }
            finally { RenderTexture.active = previous; }
            Revision++;
        }

        private void OnDestroy()
        {
            SaveSystem.Changed -= RefreshFog;
            seedBuffer?.Release();
            seedBuffer = null;
            if (fogTexture != null) { fogTexture.Release(); CoreUtils.Destroy(fogTexture); fogTexture = null; }
            if (fogMaterial != null) { CoreUtils.Destroy(fogMaterial); fogMaterial = null; }
            if (inst == this) inst = null;
        }

        private void OnDisable() => SetSyncTarget(null);
    }
}
