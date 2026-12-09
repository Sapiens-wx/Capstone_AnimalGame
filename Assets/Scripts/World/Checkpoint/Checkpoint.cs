using AnimalGame.Interaction;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.World.Map;
using UnityEngine;

namespace AnimalGame.World.Checkpoints
{
    [DisallowMultipleComponent, RequireComponent(typeof(WorldInteraction), typeof(SpriteRenderer))]
    public sealed class Checkpoint : MonoBehaviour
    {
        [Tooltip("Tower whose log sync unlocks this region.")]
        [SerializeField] private string stationId;
        [Tooltip("Persistent ID of a map sync point. A future tower can keep this ID when it replaces the point.")]
        [SerializeField] private string mapPointId;
        [Tooltip("Maximum survey distance in map meters. Zero uses the full region.")]
        [SerializeField, Min(0f)] private float coverageRadiusMeters;

        [SerializeField] private Material signalMaterial;
        [SerializeField, Min(1f)] private float signalRadius = 36f;

        private bool reachedOnContact;
        private CommunicationsSignalWave wave;
        private WorldInteractionHint hint;

        public string StationId => stationId;
        public string MapPointId => mapPointId;
        public bool Visited => reachedOnContact || (IsStationBound && SaveSystem.IsStationSynced(stationId))
            || (HasMapPointId && SaveSystem.IsMapPointSynced(mapPointId));
        internal CheckpointManager Owner { get; set; }
        internal bool IsStationBound => !string.IsNullOrWhiteSpace(stationId);
        internal bool HasMapPointId => !string.IsNullOrWhiteSpace(mapPointId);
        internal bool IsStandaloneMapPoint => HasMapPointId && !IsStationBound;
        internal bool RevealsOnContact => !IsStationBound && !HasMapPointId;
        internal float CoverageRadiusMeters => coverageRadiusMeters;

        private void Awake() => GetComponent<WorldInteraction>().SetKind(WorldInteractionKind.Checkpoint);
        internal void ResetVisit() => reachedOnContact = false;

        internal bool TryVisitOnContact()
        {
            if (!RevealsOnContact || reachedOnContact) return false;
            reachedOnContact = true;
            return true;
        }

        private void Update()
        {
            if (!IsStandaloneMapPoint || Visited)
            {
                wave?.Hide();
                return;
            }

            var bootstrap = HeightMapPlayerSceneBootstrap.inst;
            RobotMover receiver = bootstrap != null && bootstrap.gameObject.scene == gameObject.scene ? bootstrap.robot : null;
            wave ??= new CommunicationsSignalWave(gameObject, signalMaterial, ReportSignalReceived);
            wave.TickPulse(Time.deltaTime, transform, 6.5f, 2.6f, signalRadius, .64f, receiver);
        }

        private void ReportSignalReceived(RobotMover receiver)
        {
            if (WorldMapUI.Instance != null) WorldMapUI.Instance.ReceiveMapPointSignal(this, receiver);
        }

        internal void SetSyncHint(bool visible, float progress = 0f)
        {
            if (visible && hint == null)
            {
                var anchor = new GameObject("Map Sync Hint");
                anchor.transform.SetParent(transform, false);
                anchor.transform.localPosition = Vector3.up * 1.5f;
                hint = anchor.AddComponent<WorldInteractionHint>();
                hint.SetHoldPrompt("A", "HOLD TO SYNC MAP");
            }
            if (hint == null) return;
            hint.SetHoldProgress(progress);
            hint.enabled = visible;
        }

        private void OnDisable()
        {
            wave?.Hide();
            SetSyncHint(false);
        }

        private void OnDestroy() => wave?.Dispose();
    }
}
