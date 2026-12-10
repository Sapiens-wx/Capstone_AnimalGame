using AnimalGame.Animals.UI;
using AnimalGame.Demos.CheckpointRefit;
using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Capstone.Audio
{
    [DefaultExecutionOrder(210)]
    [DisallowMultipleComponent]
    public sealed class Milestone3AudioRuntime : MonoBehaviour
    {
        private static Milestone3AudioRuntime instance;
        private Milestone3AudioSettings settings;
        private Milestone3AudioVoices voices;
        private Milestone3BalanceAudio balance;
        private Milestone3GarbageAudio garbage;
        private Milestone3HatchAudio hatch;
        private Milestone3StationAudio station;
        private Milestone3WorldAudio world;
        private AnimalMovementAudio animals;
        private Milestone3WorldMotionSampler worldMotionSampler;
        private Milestone3TerrainCollisionAudio terrainCollision;
        private Milestone3TerrainMotionSampler terrainMotionSampler;
        private Milestone3ScanAudio scan;
        private RobotMover mover;
        private RobotMover openingRightingLanding;
        private RobotArmController arm;
        private RobotTumbleController tumble;
        private RobotSelfRightingController righting;
        private ScanChargeUI scanSource;
        private BioScanController hitSource;
        private bool initialized, applicationPaused, timePaused, shuttingDown;
        private ArchiveHoldCircleElement repairHold;
        private bool checkedRepairView, repairWasHeld;
        private bool needsScanChargeSource, needsScanHitSource;
        private float nextDiscovery;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { instance = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void CreateRuntime()
        {
            var config = Resources.Load<Milestone3AudioSettings>("Milestone3AudioSettings");
            // Empty or only-reserved slots create no object, scan, or Update work.
            if (config == null || !config.Enabled || !config.HasAssignedEvents) return;
            var existing = FindFirstObjectByType<Milestone3AudioRuntime>();
            if (existing != null) { instance = existing; existing.Initialize(config); return; }
            new GameObject("Milestone 3 FMOD Foley").AddComponent<Milestone3AudioRuntime>();
        }
        private void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
            DontDestroyOnLoad(gameObject);
            Initialize(Resources.Load<Milestone3AudioSettings>("Milestone3AudioSettings"));
        }
        private void Initialize(Milestone3AudioSettings config)
        {
            ReleaseBindings();
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            settings = config;
            initialized = false;
            shuttingDown = applicationPaused = timePaused = false;
            if (config == null || !config.Enabled || !config.HasAssignedEvents) { enabled = false; return; }
            voices = new Milestone3AudioVoices(config);
            balance = new Milestone3BalanceAudio(config, voices);
            garbage = new Milestone3GarbageAudio(config, voices);
            hatch = config.HasCue(Milestone3Cue.HatchOpen) || config.HasCue(Milestone3Cue.HatchClose)
                ? new Milestone3HatchAudio(voices) : null;
            station = config.HasCue(Milestone3Cue.TowerSignalReceive) || config.HasCue(Milestone3Cue.TowerSignalEmit) || config.HasLiftEvents
                || config.HasCue(Milestone3Cue.StationPlugSeat) || config.HasCue(Milestone3Cue.StationPopupStart)
                ? new Milestone3StationAudio(config, voices) : null;
            // Unbound extensions do not discover world objects or scan UI.
            world = config.HasWorldEvents ? new Milestone3WorldAudio(config, voices) : null;
            animals = config.HasAnimalContacts ? new AnimalMovementAudio(config) : null;
            if (world != null && world.NeedsMotionSampling)
            {
                if (worldMotionSampler == null)
                    worldMotionSampler = gameObject.AddComponent<Milestone3WorldMotionSampler>();
                worldMotionSampler.Bind(world);
            }
            terrainCollision = config.HasCue(Milestone3Cue.DeadTreeImpact)
                || config.HasCue(Milestone3Cue.LiveTreeImpact) || config.HasCue(Milestone3Cue.RuinImpact)
                || config.HasCue(Milestone3Cue.BigGarbageImpact)
                ? new Milestone3TerrainCollisionAudio(config, voices) : null;
            if (terrainCollision != null)
            {
                if (terrainMotionSampler == null)
                    terrainMotionSampler = gameObject.AddComponent<Milestone3TerrainMotionSampler>();
                terrainMotionSampler.Bind(terrainCollision);
            }
            scan = config.HasScanEvents ? new Milestone3ScanAudio(config, voices) : null;
            needsScanChargeSource = config.HasCue(Milestone3Cue.ScanDeploy) || config.HasCue(Milestone3Cue.ScanReady);
            needsScanHitSource = config.HasCue(Milestone3Cue.ScanHit);
            initialized = true;
            enabled = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            Discover();
        }
        private void Update()
        {
            if (!initialized || shuttingDown || applicationPaused || PauseMenuAudio.MenuActive) return;
            bool nowPaused = Time.timeScale <= 0f;
            if (nowPaused != timePaused)
            {
                timePaused = nowPaused;
                // An equipment screen can pause the world as the plug seats.
                if (timePaused)
                {
                    station?.ObservePlug();
                    station?.WatchSeatedPlugPopup();
                }
                animals?.SetPaused(timePaused);
                ReleaseBindings(preserveScanHitState: true, keepStationAudio: true, keepAnimals: true);
                if (!timePaused) Discover();
            }
            if (timePaused) return;
            if (Time.unscaledTime >= nextDiscovery && (!Usable(mover) || !Usable(arm)
                || !Usable(tumble) || !Usable(righting) || (scan != null
                    && ((needsScanChargeSource && !Usable(scanSource))
                        || (needsScanHitSource && !Usable(hitSource)))))) Discover();
        }
        private void LateUpdate()
        {
            if (!initialized || shuttingDown || applicationPaused || PauseMenuAudio.MenuActive) return;
            station?.ObservePlug();
            if (timePaused || Time.timeScale <= 0f)
            {
                ObserveRepairHold();
                station?.ObservePopupExpansion();
                voices.TickStationUI(Time.unscaledDeltaTime);
                return;
            }
            if (openingRightingLanding != null && ReferenceEquals(openingRightingLanding, mover))
                voices.Play(Milestone3Cue.RightingLand);
            openingRightingLanding = null;
            balance.Tick(Time.deltaTime);
            garbage.Tick(Time.deltaTime);
            hatch?.Tick();
            station?.ObserveBroadcasts();
            station?.ObserveLift();
            world?.Tick(Time.deltaTime);
            if (mover != null) animals?.Tick(mover, Time.deltaTime);
            terrainCollision?.Tick(Time.deltaTime);
            scan?.Tick(Time.deltaTime);
            voices.Tick(Time.unscaledDeltaTime);
        }

        // Map terminals with an instantaneous open have no transition frame to observe.
        internal static void PlayConsolePopup()
        {
            if (instance != null && instance.initialized && instance.isActiveAndEnabled
                && !instance.shuttingDown && !instance.applicationPaused)
                instance.voices.Play(Milestone3Cue.StationPopupStart);
        }

        private void ObserveRepairHold()
        {
            if (!checkedRepairView)
            {
                checkedRepairView = true;
                if (!settings.HasCue(Milestone3Cue.ScrapRepair)) return;
                // The terminal owns the pause and its DontSave view. Resolve it once on opening.
                foreach (var terminal in FindObjectsByType<CheckpointRefitTerminal>(FindObjectsSortMode.None))
                {
                    if (!terminal.IsOpen) continue;
                    repairHold = terminal.View.Document.rootVisualElement.Q<ArchiveHoldCircleElement>("repair-hold");
                    // Resuming the application mid-hold must not repeat the start.
                    repairWasHeld = repairHold.Progress > 0f;
                    break;
                }
            }
            if (repairHold == null) return;
            // The game advances this ring only after its repair eligibility checks.
            // Goal reprogramming uses a separate ring.
            bool holding = repairHold.Progress > 0f;
            if (holding && !repairWasHeld) voices.PlayRepair();
            repairWasHeld = holding;
        }
        private void Discover()
        {
            if (!initialized || shuttingDown || applicationPaused || Time.timeScale <= 0f || !isActiveAndEnabled) return;
            nextDiscovery = Time.unscaledTime + 0.25f;
            if (!Usable(mover)) mover = FindMover();
            arm = null; tumble = null; righting = null;
            if (mover != null)
            {
                mover.TryGetComponent(out arm);
                mover.TryGetComponent(out tumble);
                mover.TryGetComponent(out righting);
            }
            balance.Bind(mover, tumble, righting);
            garbage.Bind(mover, arm);
            hatch?.Bind(arm);
            station?.Bind(mover, arm);
            world?.Bind(mover, arm);
            worldMotionSampler?.Bind(world);
            terrainCollision?.Bind(mover, arm);
            terrainMotionSampler?.Bind(terrainCollision);
            if (scan != null)
            {
                if (needsScanChargeSource && !Usable(scanSource)) scanSource = FindScanSource();
                hitSource = null;
                if (needsScanHitSource && mover != null) mover.TryGetComponent(out hitSource);
                scan.Bind(scanSource, hitSource);
            }
        }
        private ScanChargeUI FindScanSource()
        {
            Scene preferred = mover != null ? mover.gameObject.scene : SceneManager.GetActiveScene();
            ScanChargeUI fallback = null;
            foreach (var candidate in FindObjectsByType<ScanChargeUI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!Usable(candidate)) continue;
                if (candidate.gameObject.scene == preferred) return candidate;
                if (fallback == null) fallback = candidate;
            }
            return fallback;
        }
        internal static void PlayOpeningDriveImpact(RobotMover source, float strength)
        {
            if (instance == null || instance.mover != source || !instance.isActiveAndEnabled
                || instance.shuttingDown || instance.applicationPaused || instance.timePaused) return;
            Milestone3Cue cue = instance.settings.HasCue(Milestone3Cue.DamagedDriveImpact)
                ? Milestone3Cue.DamagedDriveImpact : Milestone3Cue.RuinImpact;
            instance.voices.Play(cue, strength);
        }

        private static RobotMover FindMover()
        {
            Scene active = SceneManager.GetActiveScene();
            RobotMover fallback = null;
            foreach (var candidate in FindObjectsByType<RobotMover>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!Usable(candidate)) continue;
                if (candidate.gameObject.scene == active) return candidate;
                if (fallback == null) fallback = candidate;
            }
            return fallback;
        }
        private static bool Usable(Behaviour source) => source != null && source.isActiveAndEnabled
            && source.gameObject.scene.IsValid() && source.gameObject.scene.isLoaded;

        internal static void SetOpeningRightingProgress(float progress)
        {
            if (instance == null || !instance.isActiveAndEnabled || !instance.initialized
                || instance.applicationPaused || instance.shuttingDown) return;
            instance.voices.SetParameter(Milestone3Cue.RightingChassis, Milestone3Parameter.Progress, progress);
            instance.voices.SetLoop(Milestone3Cue.RightingChassis, true);
        }

        internal static void EndOpeningRighting(RobotMover landingSource)
        {
            if (instance == null) return;
            instance.voices?.Stop(Milestone3Cue.RightingChassis, true);
            // Play after Update has rebound the gameplay voices on the first resumed frame.
            instance.openingRightingLanding = landingSource;
        }

        internal static bool SuppressesOrdinaryLanding(RobotMover source) => instance != null
            && instance.isActiveAndEnabled && !instance.shuttingDown && !instance.applicationPaused
            && !instance.timePaused && instance.balance != null && instance.balance.SuppressesOrdinaryLanding(source);
        private void ReleaseBindings(bool preserveScanHitState = false, bool keepStationAudio = false, bool keepAnimals = false)
        {
            checkedRepairView = repairWasHeld = false;
            repairHold = null;
            balance?.Bind(null, null, null);
            garbage?.Bind(null, null);
            hatch?.Bind(null);
            if (!keepStationAudio || !timePaused) station?.ForgetPopup();
            station?.Bind(null, null);
            world?.Bind(null, null);
            if (!keepAnimals) animals?.Reset();
            worldMotionSampler?.Bind(null);
            terrainCollision?.Bind(null, null);
            terrainMotionSampler?.Bind(null);
            if (preserveScanHitState) scan?.Suspend();
            else scan?.Bind(null);
            voices?.StopAllImmediately(keepStationAudio);
            mover = null; arm = null; tumble = null; righting = null; scanSource = null; hitSource = null;
            nextDiscovery = 0f;
        }
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) ReleaseBindings();
            Discover();
        }
        private void OnSceneUnloaded(Scene scene)
        {
            if (mover == null || mover.gameObject.scene == scene
                || (scanSource != null && scanSource.gameObject.scene == scene)) ReleaseBindings();
        }
        private void OnApplicationPause(bool value)
        {
            applicationPaused = value;
            animals?.SetPaused(value || timePaused);
            if (value) ReleaseBindings(preserveScanHitState: true, keepAnimals: true); else Discover();
        }
        private void OnEnable() { Discover(); }
        private void OnDisable() { ReleaseBindings(); }
        private void OnApplicationQuit() { shuttingDown = true; ReleaseBindings(); }
        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            ReleaseBindings();
            if (instance == this) instance = null;
        }
    }
}
