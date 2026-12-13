using System;
using System.Collections.Generic;
using AnimalGame.Discovery;
using AnimalGame.World;
using UnityEngine;
using UnityEngine.Serialization;

namespace AnimalGame.RobotMap
{
    /// <summary>
    /// Deploys the player's biological radar and owns its radial signal points.
    /// Input gesture recognition remains in ScanChargeUI so
    /// LB has one authoritative short-tap/long-hold router.
    /// </summary>
    [DefaultExecutionOrder(310)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RobotMarkerView))]
    [RequireComponent(typeof(BioScanAnimalMarkerUI))]
    [RequireComponent(typeof(BioScanStaticAreaUI))]
    [AddComponentMenu("Animal Game/Robot/Biological Scan Controller")]
    public sealed class BioScanController : MonoBehaviour
    {
        private static readonly int PointCoreRatioProperty =
            Shader.PropertyToID("_PointCoreRatio");

        private enum ScannerPhase
        {
            Hidden,
            Charging,
            Holding,
            Retracting
        }

        private const float ArmVisibleLengthPixels = 37f;
        private const float ArmLowerPaddingPixels = 3.5f;
        private const float RadarVisibleHeightPixels = 46f;

        [Header("Scanner Artwork")]
        [Tooltip("Arts/Robot_Arm_2, used as the extending connector between the robot and radar detector.")]
        [SerializeField] private Sprite mechanicalArmSprite;
        [Tooltip("Arts/robot_bioradar, displayed at the end of the mechanical arm.")]
        [SerializeField] private Sprite biologicalRadarSprite;
        [Tooltip("Procedural point shader for biological signals across the full game view.")]
        [SerializeField] private Shader biologicalSignalClipShader;
        [SerializeField] private Color scannerArtworkColor = Color.white;
        [SerializeField, Min(0.05f)] private float mechanicalArmArtworkScale = 0.9f;
        [Tooltip("Length multiplier for the biological radar arm. This shortens the arm without changing its width.")]
        [InspectorName("Mechanical Arm Length")]
        [SerializeField, Range(0.2f, 1.5f)]
        private float mechanicalArmLengthMultiplier = 0.68f;
        [SerializeField, Min(0.05f)] private float radarArtworkScale = 0.72f;

        [Header("Charge-Synchronised Preparation")]
        [Tooltip("Charge progress at which the ready points begin becoming visible around the deployed radar.")]
        [SerializeField, Range(0f, 0.95f)]
        private float signalFormationStartCharge01 = 0.62f;
        [Tooltip("Fractional radius pulse of the ready-point ring while a fully charged scan is still held.")]
        [SerializeField, Range(0f, 0.3f)]
        private float readyRingPulseAmplitude = 0.07f;
        [Tooltip("Ready-point ring pulse frequency while fully charged, in cycles per second.")]
        [SerializeField, Min(0.1f)] private float readyRingPulseFrequency = 2.5f;
        [SerializeField, Min(0f)] private float deployedHoldDuration = 0.12f;
        [SerializeField, Min(0.05f)] private float retractionDuration = 0.25f;

        [Header("Biological Signal")]
        [Tooltip("Minimum number of evenly distributed signal points in one 360-degree scan.")]
        [InspectorName("Minimum Point Count")]
        [SerializeField, Range(24, 360)] private int signalPointCount = 240;
        [Tooltip("Automatically adds enough points to keep the outer edge of the scan densely covered.")]
        [SerializeField] private bool automaticAngularCoverage = true;
        [Tooltip("Safety cap for automatically calculated point density.")]
        [SerializeField, Range(24, 720)] private int maximumPointCount = 360;
        [Tooltip("How much neighbouring points overlap at the scan's maximum radius.")]
        [SerializeField, Range(0f, 0.75f)]
        private float pointCoverageOverlap = 0.1f;
        [SerializeField, Min(0.01f)] private float formedRingRadius = 0.2f;
        [SerializeField, Min(0.1f)] private float signalSpeed = 13.92f;
        [SerializeField, Min(0.1f)] private float maximumSignalDistance = 12.550968f;
        [Tooltip("Seconds at the end of the outgoing wave used to fade its points to transparent. Detection still reaches the full scan range.")]
        [SerializeField, Min(0f)] private float signalFadeOutDuration = 0.12f;
        [Tooltip("Diameter of the solid leading point at the front of each biological signal.")]
        [InspectorName("Signal Head Diameter")]
        [SerializeField, Min(0.01f)] private float signalPointDiameter = 0.12f;
        [Tooltip("Fraction of the leading point occupied by its bright solid core.")]
        [SerializeField, Range(0.2f, 0.9f)]
        private float signalHeadCoreRatio = 0.5f;
        [Tooltip("Subtle scale pulse used while the ready-point ring is charging.")]
        [SerializeField, Range(0f, 0.25f)]
        private float signalHeadPulseAmount = 0.06f;
        [SerializeField, Min(0.1f)] private float signalHeadPulseFrequency = 4.5f;
        [Tooltip("Half-thickness of the invisible expanding detection wave. Points never collide or stop.")]
        [FormerlySerializedAs("signalCollisionRadius")]
        [SerializeField, Min(0.01f)] private float scanWaveHalfThickness = 0.14f;
        [Tooltip("Temporary reveal duration retained for non-animal biological targets. Scanned animals are discovered permanently.")]
        [SerializeField, Min(0.1f)] private float temporaryRevealDuration = 5f;

        [Tooltip("Color used by every biological signal point.")]
        [SerializeField] private Color biologicalSignalColor =
            new Color32(212, 184, 84, 255);

        private readonly HashSet<int> revealedEntityIds = new HashSet<int>();
        private readonly List<ScannableInteractable> scanTargetSnapshot = new List<ScannableInteractable>();

        private RobotMarkerView markerView;
        private BioScanAnimalMarkerUI animalMarkers;
        internal BioScanAnimalMarkerUI AnimalMarkers => animalMarkers;
        private BioScanStaticAreaUI staticAreaMarkers;
        private ScanChargeUI scanInput;
        private bool detectsAnimals = true;
        private bool revealsAnimalAppearance = true;
        private Transform scannerRoot;
        private Transform armRevealRoot;
        private Transform radarTransform;
        private Transform signalOrigin;
        private Transform signalParticleRoot;
        private ParticleSystem formingPointSystem;
        private ParticleSystem emittedPointSystem;
        private ParticleSystem.Particle[] formationParticles =
            Array.Empty<ParticleSystem.Particle>();
        private Material signalPointMaterial;
        private int formingPointCount;
        private bool signalFormationActive;
        private Vector2 scanWaveOrigin;
        private float scanWaveRadius;
        private float scanWaveMaximumRadius;
        private float scanWaveSpeed;
        private bool scanWaveActive;
        private ScannerPhase phase;
        private float phaseElapsed;
        private float currentDeployment01;
        private float retractionStartDeployment01;
        private bool subscribed;
        private int scanSequence;

        public bool IsScanning => phase != ScannerPhase.Hidden;
        public bool IsCharging => phase == ScannerPhase.Charging;
        public int ScanSequence => scanSequence;
        /// <summary>Travel time frozen when the latest wave was actually emitted, including its final fade.</summary>
        public float LastReleasedWaveTravelDuration { get; private set; }
        public bool HasActiveScanWave => scanWaveActive;
        public bool HasActiveReleasedScanWaves => isActiveAndEnabled
            && (scanWaveActive
                || (emittedPointSystem != null && emittedPointSystem.particleCount > 0));
        public float MaximumScanRadiusWorld => Mathf.Max(0.01f, formedRingRadius)
            + Mathf.Max(0.1f, maximumSignalDistance);
        public Vector2 FullyDeployedScanOriginWorld
        {
            get
            {
                float armPpu = mechanicalArmSprite != null ? Mathf.Max(1f, mechanicalArmSprite.pixelsPerUnit) : 100f;
                float radarPpu = biologicalRadarSprite != null ? Mathf.Max(1f, biologicalRadarSprite.pixelsPerUnit) : 100f;
                float offset = ArmVisibleLengthPixels / armPpu * mechanicalArmArtworkScale
                    * Mathf.Clamp(mechanicalArmLengthMultiplier, .2f, 1.5f)
                    + RadarVisibleHeightPixels / radarPpu * radarArtworkScale * .42f;
                if (scannerRoot != null) return scannerRoot.TransformPoint(Vector3.up * offset);
                // Placement can be queried before the first charge binds the inactive scanner rig.
                if (markerView != null && markerView.MarkerVisualRoot != null)
                    return markerView.MarkerVisualRoot.TransformPoint(Vector3.up
                        * (markerView.VisualBodyDiameter * .48f + offset));
                return transform.TransformPoint(Vector3.up * offset);
            }
        }
        public event Action<int, DiscoverableEntity> AnimalDetected;
        public event Action<int, ScannableInteractable> InteractableDetected;

        private void Awake()
        {
            markerView = GetComponent<RobotMarkerView>();
            animalMarkers = GetComponent<BioScanAnimalMarkerUI>();
            EnsureStaticAreaMarkers();
            CreateSignalResources();
        }

        private void Start()
        {
            TryBindScannerVisuals();
        }

        private void OnEnable()
        {
            scanInput?.BindDiscoveryScanController(this);
            SubscribeToInput();
        }

        public void Initialize(ScanChargeUI input, Camera worldCamera = null, bool detectsAnimals = true,
            bool revealsAnimalAppearance = true)
        {
            this.detectsAnimals = detectsAnimals;
            this.revealsAnimalAppearance = revealsAnimalAppearance;
            if (animalMarkers == null)
                animalMarkers = GetComponent<BioScanAnimalMarkerUI>();
            animalMarkers.Initialize(input, worldCamera);
            EnsureStaticAreaMarkers().Initialize(input, worldCamera);
            if (scanInput == input)
            {
                scanInput?.BindDiscoveryScanController(this);
                SubscribeToInput();
                return;
            }

            UnsubscribeFromInput();
            scanInput?.BindDiscoveryScanController(null);
            scanInput = input;
            scanInput?.BindDiscoveryScanController(this);
            SubscribeToInput();
        }

        private BioScanStaticAreaUI EnsureStaticAreaMarkers()
        {
            if (staticAreaMarkers == null)
                staticAreaMarkers = GetComponent<BioScanStaticAreaUI>();
            // Existing scene instances predate the new RequireComponent attribute.
            if (staticAreaMarkers == null)
                staticAreaMarkers = gameObject.AddComponent<BioScanStaticAreaUI>();
            return staticAreaMarkers;
        }

        private void Update()
        {
            float visualDeltaTime = Mathf.Max(0f, Time.unscaledDeltaTime);
            UpdateSignalMaterial();
            TickScanWave(Mathf.Max(0f, Time.deltaTime));

            if (phase == ScannerPhase.Hidden)
                return;

            bool droneScan = scanInput != null && scanInput.DroneScanOrigin != null;
            if (!droneScan && scannerRoot == null && !TryBindScannerVisuals())
            {
                phase = ScannerPhase.Hidden;
                return;
            }

            phaseElapsed += visualDeltaTime;
            switch (phase)
            {
                case ScannerPhase.Charging:
                {
                    float charge01 = scanInput != null
                        ? scanInput.Charge01
                        : 0f;
                    if (!droneScan) ApplyDeployment(charge01);
                    float formation01 = Mathf.InverseLerp(
                        signalFormationStartCharge01,
                        1f,
                        charge01);
                    float radiusMultiplier = charge01 >= 0.999f
                        ? 1f
                          + Mathf.Sin(
                              Time.unscaledTime
                              * Mathf.Max(0.1f, readyRingPulseFrequency)
                              * Mathf.PI
                              * 2f)
                          * readyRingPulseAmplitude
                        : 1f;
                    UpdateSignalFormation(formation01, radiusMultiplier);
                    break;
                }

                case ScannerPhase.Holding:
                    if (phaseElapsed >= Mathf.Max(0f, deployedHoldDuration))
                        BeginRetraction();
                    break;

                case ScannerPhase.Retracting:
                {
                    float progress = Mathf.Clamp01(
                        phaseElapsed / Mathf.Max(0.05f, retractionDuration));
                    ApplyDeployment(Mathf.Lerp(
                        retractionStartDeployment01,
                        0f,
                        Mathf.SmoothStep(0f, 1f, progress)));
                    if (progress >= 1f)
                    {
                        phase = ScannerPhase.Hidden;
                        scannerRoot.gameObject.SetActive(false);
                    }
                    break;
                }
            }
        }

        private void BeginBiologicalScanCharge()
        {
            if (!isActiveAndEnabled)
                return;

            DeactivateFormingSignals();
            if (scanInput == null || scanInput.DroneScanOrigin == null)
            {
                if (!TryBindScannerVisuals()) return;
                scannerRoot.gameObject.SetActive(true);
                ApplyDeployment(0f);
            }
            BeginSignalFormation();
            phase = ScannerPhase.Charging;
            phaseElapsed = 0f;
        }

        private void CancelBiologicalScanCharge()
        {
            if (phase != ScannerPhase.Charging)
                return;

            DeactivateFormingSignals();
            if (scanInput != null && scanInput.DroneScanOrigin != null)
                phase = ScannerPhase.Hidden;
            else
                BeginRetraction();
        }

        private void ReleaseFullyChargedBiologicalScan()
        {
            if (!isActiveAndEnabled) return;
            if (scanInput != null && scanInput.DroneScanOrigin != null)
            {
                LaunchFormedSignals();
                phase = ScannerPhase.Hidden;
                return;
            }
            if (!TryBindScannerVisuals()) return;

            scannerRoot.gameObject.SetActive(true);
            if (!signalFormationActive)
                BeginSignalFormation();
            ApplyDeployment(1f);
            UpdateSignalFormation(1f, 1f);
            LaunchFormedSignals();
            phase = ScannerPhase.Holding;
            phaseElapsed = 0f;
        }

        private void BeginRetraction()
        {
            retractionStartDeployment01 = currentDeployment01;
            phase = ScannerPhase.Retracting;
            phaseElapsed = 0f;
        }

        private bool TryBindScannerVisuals()
        {
            if (scannerRoot != null)
                return true;

            if (markerView == null)
                markerView = GetComponent<RobotMarkerView>();
            if (markerView == null || markerView.MarkerVisualRoot == null)
                return false;
            if (mechanicalArmSprite == null || biologicalRadarSprite == null)
            {
                Debug.LogError(
                    "Biological Scan Controller is missing its arm or radar artwork.",
                    this);
                return false;
            }

            scannerRoot = markerView.MarkerVisualRoot.Find("Biological Scanner Rig");
            scannerRoot.localPosition = Vector3.up
                                        * (markerView.VisualBodyDiameter * 0.48f);

            armRevealRoot = scannerRoot.Find("Mechanical Arm Reveal");

            Transform armTransform = armRevealRoot.Find("Mechanical Arm");
            float armPixelsPerUnit = Mathf.Max(
                1f,
                mechanicalArmSprite.pixelsPerUnit);
            armTransform.localPosition = Vector3.up
                                         * (ArmLowerPaddingPixels
                                            / armPixelsPerUnit
                                            * mechanicalArmArtworkScale);
            armTransform.localRotation = Quaternion.Euler(0f, 0f, 180f);
            armTransform.localScale = new Vector3(
                mechanicalArmArtworkScale,
                mechanicalArmArtworkScale
                * Mathf.Clamp(mechanicalArmLengthMultiplier, 0.2f, 1.5f),
                mechanicalArmArtworkScale);
            SpriteRenderer armRenderer = armTransform.GetComponent<SpriteRenderer>();
            ConfigureScannerRenderer(armRenderer, mechanicalArmSprite, 1240);

            radarTransform = scannerRoot.Find("Biological Radar Detector");
            SpriteRenderer radarRenderer =
                radarTransform.GetComponent<SpriteRenderer>();
            ConfigureScannerRenderer(radarRenderer, biologicalRadarSprite, 1241);

            signalOrigin = scannerRoot.Find("Biological Signal Origin");

            scannerRoot.gameObject.SetActive(false);
            return true;
        }

        private void ConfigureScannerRenderer(
            SpriteRenderer renderer,
            Sprite sprite,
            int sortingOrder)
        {
            renderer.sprite = sprite;
            renderer.color = scannerArtworkColor;
            renderer.sortingOrder = sortingOrder;
            if (markerView.ForegroundSpriteMaterial != null)
                renderer.sharedMaterial = markerView.ForegroundSpriteMaterial;
        }

        private void ApplyDeployment(float deployment01)
        {
            deployment01 = Mathf.Clamp01(deployment01);
            currentDeployment01 = deployment01;
            float armProgress = Mathf.SmoothStep(
                0f,
                1f,
                Mathf.InverseLerp(0f, 0.68f, deployment01));
            float radarProgress = Mathf.SmoothStep(
                0f,
                1f,
                Mathf.InverseLerp(0.42f, 1f, deployment01));

            float armPixelsPerUnit = mechanicalArmSprite != null
                ? Mathf.Max(1f, mechanicalArmSprite.pixelsPerUnit)
                : 100f;
            float radarPixelsPerUnit = biologicalRadarSprite != null
                ? Mathf.Max(1f, biologicalRadarSprite.pixelsPerUnit)
                : 100f;
            float armLength = ArmVisibleLengthPixels
                              / armPixelsPerUnit
                              * mechanicalArmArtworkScale
                              * Mathf.Clamp(
                                  mechanicalArmLengthMultiplier,
                                  0.2f,
                                  1.5f);
            float radarHeight = RadarVisibleHeightPixels
                                / radarPixelsPerUnit
                                * radarArtworkScale;

            armRevealRoot.localScale = new Vector3(1f, armProgress, 1f);
            radarTransform.localPosition = Vector3.up * (armLength * armProgress);
            radarTransform.localScale = Vector3.one
                                        * (radarArtworkScale * radarProgress);
            signalOrigin.localPosition = Vector3.up
                                         * (armLength * armProgress
                                            + radarHeight
                                            * radarProgress
                                            * 0.42f);
        }

        private void BeginSignalFormation()
        {
            DeactivateFormingSignals();
            if (formingPointSystem == null)
                CreateSignalResources();

            formingPointCount = CalculateEffectivePointCount();
            if (formationParticles.Length < formingPointCount)
                Array.Resize(ref formationParticles, formingPointCount);

            signalFormationActive = formingPointSystem != null;
            if (formingPointSystem != null)
            {
                formingPointSystem.Clear(true);
                if (!formingPointSystem.isPlaying)
                    formingPointSystem.Play(true);
            }
        }

        private void UpdateSignalFormation(
            float progress,
            float radiusMultiplier)
        {
            if (!signalFormationActive || formingPointSystem == null)
                return;

            Vector2 center = GetSignalOriginWorld();
            progress = Mathf.Clamp01(progress);
            if (progress <= 0.001f)
            {
                formingPointSystem.Clear(true);
                return;
            }

            float radius = Mathf.SmoothStep(0f, 1f, progress)
                           * Mathf.Max(0.01f, formedRingRadius)
                           * Mathf.Max(0f, radiusMultiplier);
            float baseSize = Mathf.Max(0.01f, signalPointDiameter)
                             * Mathf.Lerp(0.35f, 1f, progress);
            float pulseTime = Time.unscaledTime
                              * Mathf.Max(0.1f, signalHeadPulseFrequency)
                              * Mathf.PI
                              * 2f;
            Color32 pointColor = biologicalSignalColor;
            for (int index = 0; index < formingPointCount; index++)
            {
                float angle01 = index / (float)formingPointCount;
                float angle = angle01 * Mathf.PI * 2f;
                Vector2 direction = new Vector2(
                    Mathf.Cos(angle),
                    Mathf.Sin(angle));
                float pulse = 1f
                              + Mathf.Sin(pulseTime + angle)
                              * Mathf.Clamp(signalHeadPulseAmount, 0f, 0.25f);
                formationParticles[index].position = new Vector3(
                    center.x + direction.x * radius,
                    center.y + direction.y * radius,
                    -0.22f);
                formationParticles[index].velocity = Vector3.zero;
                formationParticles[index].startLifetime = 1000f;
                formationParticles[index].remainingLifetime = 1000f;
                formationParticles[index].startSize = baseSize * pulse;
                formationParticles[index].startColor = pointColor;
            }

            formingPointSystem.SetParticles(
                formationParticles,
                formingPointCount);
        }

        private void LaunchFormedSignals()
        {
            if (emittedPointSystem == null)
                CreateSignalResources();
            if (emittedPointSystem == null)
            {
                DeactivateFormingSignals();
                return;
            }

            if (!emittedPointSystem.isPlaying)
                emittedPointSystem.Play(true);

            Vector2 center = GetSignalOriginWorld();
            float initialRadius = Mathf.Max(0.01f, formedRingRadius);
            float speed = Mathf.Max(0.1f, signalSpeed);
            float lifetime = Mathf.Max(0.1f, maximumSignalDistance) / speed;
            ConfigureSignalFade(lifetime);
            int pointCount = signalFormationActive && formingPointCount > 0
                ? formingPointCount
                : CalculateEffectivePointCount();
            var emit = new ParticleSystem.EmitParams
            {
                startLifetime = lifetime,
                startSize = Mathf.Max(0.01f, signalPointDiameter),
                startColor = biologicalSignalColor
            };
            for (int index = 0; index < pointCount; index++)
            {
                float angle = index / (float)pointCount * Mathf.PI * 2f;
                Vector2 direction = new Vector2(
                    Mathf.Cos(angle),
                    Mathf.Sin(angle));
                emit.position = new Vector3(
                    center.x + direction.x * initialRadius,
                    center.y + direction.y * initialRadius,
                    -0.22f);
                emit.velocity = new Vector3(
                    direction.x * speed,
                    direction.y * speed,
                    0f);
                emittedPointSystem.Emit(emit, 1);
            }

            scanWaveOrigin = center;
            scanWaveRadius = initialRadius;
            // A launched wave keeps the same travel distance and speed as its
            // particles even when Inspector values change before it finishes.
            scanWaveMaximumRadius = initialRadius + lifetime * speed;
            scanWaveSpeed = speed;
            LastReleasedWaveTravelDuration = lifetime;
            scanWaveActive = true;
            scanSequence = scanSequence == int.MaxValue ? 1 : scanSequence + 1;
            revealedEntityIds.Clear();
            RevealTargetsCrossedByWave(0f, initialRadius);
            DeactivateFormingSignals();
        }

        private void ConfigureSignalFade(float lifetime)
        {
            ParticleSystem.ColorOverLifetimeModule fade = emittedPointSystem.colorOverLifetime;
            fade.enabled = signalFadeOutDuration > 0f;
            if (!fade.enabled)
                return;

            float fadeStart = 1f - Mathf.Clamp01(signalFadeOutDuration / lifetime);
            // Each particle fades by its own age, so a new scan cannot brighten
            // an older wave. White preserves the authored signal-point color.
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[]
                {
                    new GradientAlphaKey(1f, fadeStart),
                    new GradientAlphaKey(0.84375f, Mathf.Lerp(fadeStart, 1f, 0.25f)),
                    new GradientAlphaKey(0.5f, Mathf.Lerp(fadeStart, 1f, 0.5f)),
                    new GradientAlphaKey(0.15625f, Mathf.Lerp(fadeStart, 1f, 0.75f)),
                    new GradientAlphaKey(0f, 1f)
                });
            fade.color = new ParticleSystem.MinMaxGradient(gradient);
        }

        private void DeactivateFormingSignals()
        {
            signalFormationActive = false;
            formingPointCount = 0;
            if (formingPointSystem != null)
                formingPointSystem.Clear(true);
        }

        private int CalculateEffectivePointCount()
        {
            int maximum = Mathf.Clamp(maximumPointCount, 24, 720);
            int minimum = Mathf.Clamp(signalPointCount, 24, maximum);
            if (!automaticAngularCoverage)
                return minimum;

            float outerRadius = Mathf.Max(0.01f, formedRingRadius)
                                + Mathf.Max(0.1f, maximumSignalDistance);
            float spacing = Mathf.Max(0.01f, signalPointDiameter)
                            * Mathf.Max(
                                0.05f,
                                1f - Mathf.Clamp01(pointCoverageOverlap));
            int required = Mathf.CeilToInt(
                Mathf.PI * 2f * outerRadius / spacing);
            return Mathf.Clamp(Mathf.Max(minimum, required), 24, maximum);
        }

        private void TickScanWave(float deltaTime)
        {
            if (!scanWaveActive || deltaTime <= 0f)
                return;

            float previousRadius = scanWaveRadius;
            scanWaveRadius = Mathf.Min(
                scanWaveMaximumRadius,
                scanWaveRadius + scanWaveSpeed * deltaTime);
            RevealTargetsCrossedByWave(previousRadius, scanWaveRadius);
            if (scanWaveRadius >= scanWaveMaximumRadius - 0.0001f)
                scanWaveActive = false;
        }

        private void RevealTargetsCrossedByWave(
            float previousRadius,
            float currentRadius)
        {
            float thickness = Mathf.Max(0.01f, scanWaveHalfThickness);
            float innerRadius = Mathf.Max(0f, previousRadius - thickness);
            float outerRadius = currentRadius + thickness;
            foreach (DiscoverableEntity entity in DiscoverableEntity.Active)
            {
                if (entity == null)
                    continue;
                bool isAnimal = entity.Kind == DiscoverableKind.Animal;
                if ((isAnimal && !detectsAnimals) || !entity.IsScannable)
                    continue;
                int entityId = entity.GetInstanceID();
                if (revealedEntityIds.Contains(entityId))
                    continue;

                float targetRadius = Mathf.Max(
                    0f,
                    entity.GetBiologicalScanCollisionRadiusWorld());
                float distance = Vector2.Distance(
                    scanWaveOrigin,
                    entity.transform.position);
                if (distance + targetRadius < innerRadius
                    || distance - targetRadius > outerRadius)
                    continue;
                revealedEntityIds.Add(entityId);
                if (isAnimal)
                {
                    if (revealsAnimalAppearance) entity.SetDiscovered(true);
                    animalMarkers?.ShowScannedAnimal(entity);
                    AnimalDetected?.Invoke(scanSequence, entity);
                }
                else
                    entity.RevealTemporarily(temporaryRevealDuration);
            }

            // A scan callback may disable, destroy or spawn props. Snapshot the
            // registry before notifying targets so those changes cannot break iteration.
            scanTargetSnapshot.Clear();
            scanTargetSnapshot.AddRange(ScannableInteractable.Active);
            foreach (ScannableInteractable target in scanTargetSnapshot)
            {
                if (target == null || !target.CanScan
                    || target.ScanType != InteractableScanType.StaticArea
                    || target.gameObject.scene != gameObject.scene)
                    continue;
                int targetId = target.GetInstanceID();
                if (revealedEntityIds.Contains(targetId)
                    || !target.IntersectsScanWave(scanWaveOrigin, innerRadius, outerRadius))
                    continue;
                if (target.TryGetComponent<FieldSampleCase>(out var fieldCase))
                {
                    var player = GetComponent<RobotMover>();
                    if (!fieldCase.Body.IsInQueryScope(player != null ? player.TowerCollisionRoot : null)) continue;
                    animalMarkers.PlayHitBurst(targetId, target.SpriteSource.bounds.center, ringOnly: true);
                }
                revealedEntityIds.Add(targetId);
                EnsureStaticAreaMarkers().ShowScannedInteractable(target);
                InteractableDetected?.Invoke(scanSequence, target);
            }
        }

        private Vector2 GetSignalOriginWorld()
        {
            if (scanInput != null && scanInput.DroneScanOrigin != null)
                return scanInput.DroneScanOrigin.position;
            Transform origin = signalOrigin != null ? signalOrigin : transform;
            return origin.position;
        }

        private void CreateSignalResources()
        {
            if (formingPointSystem != null && emittedPointSystem != null)
                return;

            Shader signalShader = biologicalSignalClipShader != null
                ? biologicalSignalClipShader
                : Shader.Find("AnimalGame/Biological Signal UI Clip");
            if (signalShader == null)
            {
                Debug.LogError(
                    "Biological Scan Controller could not find its signal point shader.",
                    this);
                signalShader = Shader.Find("Sprites/Default");
            }
            if (signalShader != null)
            {
                signalPointMaterial = new Material(signalShader)
                {
                    name = "Runtime Biological Signal Point Material"
                };
                signalPointMaterial.SetFloat(
                    PointCoreRatioProperty,
                    Mathf.Clamp(signalHeadCoreRatio, 0.2f, 0.9f));
            }

            var rootObject = new GameObject("Biological Signal Particles");
            signalParticleRoot = rootObject.transform;
            formingPointSystem = CreatePointParticleSystem(
                "Biological Signal Ready Ring",
                Mathf.Clamp(maximumPointCount, 24, 720));
            emittedPointSystem = CreatePointParticleSystem(
                "Biological Signal Emitted Points",
                Mathf.Max(2048, Mathf.Clamp(maximumPointCount, 24, 720) * 8));
            UpdateSignalMaterial();
        }

        private ParticleSystem CreatePointParticleSystem(
            string systemName,
            int maxParticles)
        {
            var systemObject = new GameObject(systemName);
            systemObject.transform.SetParent(signalParticleRoot, false);
            var system = systemObject.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = system.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.useUnscaledTime = false;
            main.startLifetime = 1000f;
            main.startSpeed = 0f;
            main.startSize = 1f;
            main.startColor = Color.white;
            main.maxParticles = Mathf.Max(24, maxParticles);
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false;
            ParticleSystem.TrailModule trails = system.trails;
            trails.enabled = false;

            var renderer = system.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sortingOrder = 1261;
            renderer.sharedMaterial = signalPointMaterial;
            system.Play(true);
            return system;
        }

        private void UpdateSignalMaterial()
        {
            if (signalPointMaterial != null)
            {
                signalPointMaterial.SetFloat(
                    PointCoreRatioProperty,
                    Mathf.Clamp(signalHeadCoreRatio, 0.2f, 0.9f));
            }
        }

        private void SubscribeToInput()
        {
            if (subscribed || scanInput == null || !isActiveAndEnabled)
                return;

            scanInput.BiologicalScanChargeStarted +=
                BeginBiologicalScanCharge;
            scanInput.BiologicalScanChargeCancelled +=
                CancelBiologicalScanCharge;
            scanInput.FullyChargedBiologicalScanReleased +=
                ReleaseFullyChargedBiologicalScan;
            subscribed = true;
        }

        private void UnsubscribeFromInput()
        {
            if (!subscribed || scanInput == null)
                return;

            scanInput.BiologicalScanChargeStarted -=
                BeginBiologicalScanCharge;
            scanInput.BiologicalScanChargeCancelled -=
                CancelBiologicalScanCharge;
            scanInput.FullyChargedBiologicalScanReleased -=
                ReleaseFullyChargedBiologicalScan;
            subscribed = false;
        }

        private void OnDisable()
        {
            UnsubscribeFromInput();
            phase = ScannerPhase.Hidden;
            DeactivateFormingSignals();
            if (scannerRoot != null)
                scannerRoot.gameObject.SetActive(false);
            if (emittedPointSystem != null)
                emittedPointSystem.Clear(true);
            scanWaveActive = false;
            revealedEntityIds.Clear();
        }

        private void OnDestroy()
        {
            UnsubscribeFromInput();
            scanWaveActive = false;
            if (emittedPointSystem != null)
                emittedPointSystem.Clear(true);
            if (signalParticleRoot != null)
                Destroy(signalParticleRoot.gameObject);
            if (signalPointMaterial != null)
                Destroy(signalPointMaterial);
        }

        private void OnValidate()
        {
            mechanicalArmArtworkScale = Mathf.Max(
                0.05f,
                mechanicalArmArtworkScale);
            mechanicalArmLengthMultiplier = Mathf.Clamp(
                mechanicalArmLengthMultiplier,
                0.2f,
                1.5f);
            radarArtworkScale = Mathf.Max(0.05f, radarArtworkScale);
            signalFormationStartCharge01 = Mathf.Clamp(
                signalFormationStartCharge01,
                0f,
                0.95f);
            readyRingPulseAmplitude = Mathf.Clamp(
                readyRingPulseAmplitude,
                0f,
                0.3f);
            readyRingPulseFrequency = Mathf.Max(
                0.1f,
                readyRingPulseFrequency);
            deployedHoldDuration = Mathf.Max(0f, deployedHoldDuration);
            retractionDuration = Mathf.Max(0.05f, retractionDuration);
            maximumPointCount = Mathf.Clamp(maximumPointCount, 24, 720);
            signalPointCount = Mathf.Clamp(
                signalPointCount,
                24,
                maximumPointCount);
            pointCoverageOverlap = Mathf.Clamp(
                pointCoverageOverlap,
                0f,
                0.75f);
            formedRingRadius = Mathf.Max(0.01f, formedRingRadius);
            signalSpeed = Mathf.Max(0.1f, signalSpeed);
            maximumSignalDistance = Mathf.Max(0.1f, maximumSignalDistance);
            signalFadeOutDuration = Mathf.Max(0f, signalFadeOutDuration);
            signalPointDiameter = Mathf.Max(0.01f, signalPointDiameter);
            signalHeadCoreRatio = Mathf.Clamp(
                signalHeadCoreRatio,
                0.2f,
                0.9f);
            signalHeadPulseAmount = Mathf.Clamp(
                signalHeadPulseAmount,
                0f,
                0.25f);
            signalHeadPulseFrequency = Mathf.Max(
                0.1f,
                signalHeadPulseFrequency);
            scanWaveHalfThickness = Mathf.Max(0.01f, scanWaveHalfThickness);
            temporaryRevealDuration = Mathf.Max(0.1f, temporaryRevealDuration);
        }
    }
}
