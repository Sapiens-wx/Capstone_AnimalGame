using System;
using System.IO;
using AnimalGame.Animals.Communication;
using AnimalGame.Interaction;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using UnityEngine;

namespace AnimalGame.World
{
    [DefaultExecutionOrder(-1100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider2D))]
    public sealed class CommunicationsStation : MonoBehaviour
    {
        [SerializeField] private GameObject interactionPrompt;
        [SerializeField] private bool useTutorialInteractionHint;
        [Tooltip("Station ID for a standalone communications terminal without a local archive.")]
        [SerializeField] private string stationId;

        [Header("Signal Broadcast")]
        [SerializeField] private Transform signalOrigin;
        [SerializeField] private Material signalMaterial;
        [SerializeField, Min(.1f)] private float signalInterval = 15f;
        [SerializeField, Min(.1f)] private float signalDuration = 6.6f;
        [SerializeField, Min(1f)] private float signalRadius = 40f;
        [SerializeField, Range(0f, 1f)] private float signalOpacity = .64f;

        private BoxCollider2D interactionTrigger;
        private WeatherTower tower;
        private StationLogConsole stationLog;
        private RobotMover player;
        private EarthlineUI earthline;
        private bool interactWasHeld;
        private CommunicationsSignalWave signal;

        internal static event Action<CommunicationsStation, RobotMover> SignalReceived;
        internal static event Action<CommunicationsStation, RobotMover> InteractionCompleted;

        public BoxCollider2D InteractionTrigger => interactionTrigger;
        internal Vector3 InteractionWorldPosition => tower != null && tower.UsesStationPlugs
            ? tower.SocketWorldPosition(WeatherTowerSocket.Log)
            : transform.TransformPoint(interactionTrigger.offset);
        internal Transform SignalOrigin => signalOrigin;
        internal Material SignalMaterial => signalMaterial;
        internal float SignalInterval => signalInterval;
        internal float SignalDuration => signalDuration;
        internal float SignalRadius => signalRadius;
        internal float SignalOpacity => signalOpacity;
        internal string StationId => stationLog != null ? stationLog.StationId : stationId;
        internal bool HasViewedCommunications => !string.IsNullOrWhiteSpace(StationId)
            && SaveSystem.HasViewedStationCommunications(StationId);
        internal bool HasPendingInteraction => stationLog != null ? stationLog.HasPendingInteraction
            : earthline != null && !HasViewedCommunications && earthline.HasPendingIncomingMessages;

        internal void ReportSignalReceived(RobotMover receiver) => SignalReceived?.Invoke(this, receiver);

        internal void ReportInteractionCompleted()
        {
            string id = StationId;
            if (!string.IsNullOrWhiteSpace(id))
            {
                try
                {
                    if (SaveSystem.MarkStationCommunicationsViewed(id)) signal.Hide();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Debug.LogException(error, this);
                }
            }
            InteractionCompleted?.Invoke(this, player);
        }

        public bool IsNearby
        {
            get
            {
                if (!isActiveAndEnabled || player == null || !player.isActiveAndEnabled
                    || player.gameObject.scene != gameObject.scene || !interactionTrigger.enabled)
                    return false;

                Transform floor = player.TowerCollisionRoot;
                if (floor != null && !transform.IsChildOf(floor)) return false;
                if (tower != null && (floor == null || (tower.Phase != WeatherTowerPhase.Ground
                    && tower.Phase != WeatherTowerPhase.Outdoor))) return false;

                return WorldStationInteraction.IsInRange(interactionTrigger, player);
            }
        }

        public bool CanInteract => IsNearby
            && (stationLog != null ? stationLog.isActiveAndEnabled : earthline != null && earthline.isActiveAndEnabled)
            && WorldStationInteraction.CanUseControls(player, tower != null && tower.UsesStationPlugs);

        private void Awake()
        {
            InitializeSignal(GetComponentInParent<WeatherTower>());
            if (useTutorialInteractionHint)
            {
                WorldInteractionHint.ReplaceLegacyPrompt(interactionPrompt);
                interactionPrompt.GetComponent<WorldInteractionHint>().SetActionLabel(
                    stationLog != null ? "OPEN STATION LOG" : "OPEN EARTHLINE");
            }
        }

        internal CommunicationsSignalWave InitializeSignal(WeatherTower owner)
        {
            if (signal != null) return signal;
            tower = owner;
            interactionTrigger = GetComponent<BoxCollider2D>();
            stationLog = GetComponent<StationLogConsole>();
            return signal = new CommunicationsSignalWave(this);
        }

        private void OnEnable()
        {
            interactWasHeld = WorldStationInteraction.IsInteractHeld();
            SetPrompt(false);
        }

        private void Start()
        {
            if (player != null) return;
            HeightMapPlayerSceneBootstrap bootstrap = HeightMapPlayerSceneBootstrap.inst;
            if (bootstrap == null || bootstrap.gameObject.scene != gameObject.scene)
            {
                Debug.LogError("CommunicationsStation requires the scene's HeightMapPlayerSceneBootstrap.", this);
                enabled = false;
                return;
            }
            Bind(bootstrap.robot, stationLog == null ? bootstrap.GetComponentInChildren<EarthlineUI>() : null);
        }

        public void Bind(RobotMover target, EarthlineUI view)
        {
            player = target;
            earthline = view;
        }

        private void Update()
        {
            if (tower == null) signal.Tick(Time.deltaTime, player);
            bool held = WorldStationInteraction.IsInteractHeld();
            bool pressed = held && !interactWasHeld;
            interactWasHeld = held;
            bool usesPlug = tower != null && tower.UsesStationPlugs;
            bool inRange = CanInteract;
            bool available = inRange && (!usesPlug || tower.CanPlug(WeatherTowerSocket.Log, player));
            if (inRange && !available) tower.IndicateSocketSide(WeatherTowerSocket.Log);
            if (available && pressed)
                available = !(usesPlug
                    ? tower.TryPlug(WeatherTowerSocket.Log, player, this, TryOpen, IsPanelOpen)
                    : TryOpen());
            SetPrompt(available);
        }

        public bool TryOpen() => TryOpen(null);

        private bool IsPanelOpen() => stationLog != null ? StationLogUI.IsOpenFor(stationLog) : earthline.IsOpen;

        private bool TryOpen(Vector3? socketWorld)
        {
            if (!CanInteract) return false;
            bool opened = stationLog != null ? StationLogUI.Open(stationLog, socketWorld)
                : earthline.OpenFromStation(this, socketWorld);
            if (!opened) return false;
            SetPrompt(false);
            return true;
        }

        private void OnDisable()
        {
            if (earthline != null) earthline.CloseFor(this);
            SetPrompt(false);
            if (tower == null) signal?.Hide();
        }

        private void OnDestroy() => signal?.Dispose();

        private void SetPrompt(bool visible)
        {
            if (interactionPrompt != null && interactionPrompt.activeSelf != visible)
                interactionPrompt.SetActive(visible);
        }
    }
}
