using System;
using AnimalGame.Rendering;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AnimalGame.RobotMap
{
    /// <summary>
    /// Owns scan gestures, camera feedback and the release ring. The live HUD supplies its screen geometry.
    /// </summary>
    [DefaultExecutionOrder(300)]
    [DisallowMultipleComponent]
    public sealed class ScanChargeUI : MonoBehaviour
    {
        private enum ScanVisualState
        {
            Idle,
            Charging,
            Charged,
            Releasing
        }

        private enum ScanRingPhase
        {
            Hidden,
            Expanding,
            ExpansionComplete
        }

        private enum ScanCameraZoomPhase
        {
            Base,
            Charging,
            Charged,
            Releasing,
            Cancelling
        }

        private enum DiscoveryObservationPhase
        {
            None,
            Expanding,
            Rebounding,
            Holding,
            Returning
        }

        [Header("References")]
        [SerializeField] private AnimalGame.MainUI.MainUI mainUI;

        [Tooltip("Main UI artwork whose scale defines the visible circular UI boundary.")]
        [SerializeField] private RectTransform uiRingVisualReference;

        [Header("Charge Input")]
        [Tooltip("Keyboard key held to charge a scan.")]
        [SerializeField] private KeyCode keyboardScanKey = KeyCode.E;

        [Tooltip("Legacy Input Manager fallback for Xbox LB and Sony L1. JoystickButton4 is the left shoulder button on both supported layouts.")]
        [SerializeField] private KeyCode gamepadScanButton =
            KeyCode.JoystickButton4;

        [Tooltip("LB must remain held for at least this many seconds before the biological-scan charge, camera animation, and radar deployment begin. Shorter presses become terrain-scan tap candidates.")]
        [FormerlySerializedAs("terrainScanMinimumHoldDuration")]
        [SerializeField, Min(0.05f)]
        private float biologicalScanMinimumHoldDuration = 0.25f;

        [Tooltip("Maximum seconds allowed between the releases of two short LB presses. A valid double tap requests an immediate terrain scan.")]
        [FormerlySerializedAs("biologicalScanDoubleTapWindow")]
        [SerializeField, Min(0.05f)]
        private float terrainScanDoubleTapWindow = 0.3f;

        [Header("Animation Timing")]
        [Tooltip("Seconds required to fully charge the biological scan and deploy its radar after the minimum-hold threshold has been crossed.")]
        [SerializeField, Min(0.05f)] private float maximumChargeDuration = 1.5f;

        [Tooltip("Seconds required to finish the scan release phase.")]
        [SerializeField, Min(0.05f)] private float releaseDuration = 0.3f;

        [Tooltip("Independent duration of the outward scan ring. This starts with Scan_Release but may finish before or after the activation-key animation.")]
        [SerializeField, Min(0.05f)] private float releaseRingExpansionDuration = 0.65f;

        [Header("Scan Camera Zoom")]
        [Tooltip("Enables the camera-size animation during Scan_Hold and Scan_Release.")]
        [SerializeField] private bool enableScanCameraZoom = true;

        [Tooltip("Calibration size for the authored scan targets. The gameplay camera's actual base Size automatically scales both targets, preserving zoom strength when its Size changes.")]
        [SerializeField, Min(0.01f)] private float scanZoomReferenceOrthographicSize = 9f;

        [Tooltip("Full-charge Size at the reference camera size. Smaller than the reference means a closer view; the actual target scales with the gameplay camera's base Size.")]
        [SerializeField, Min(0.01f)] private float holdTargetOrthographicSize = 7.5f;

        [Tooltip("Release peak Size at the reference camera size. Larger than the reference means a wider view; the actual target scales with the gameplay camera's base Size.")]
        [SerializeField, Min(0.01f)] private float releasePeakOrthographicSize = 11f;

        [Tooltip("Wide view held while released discovery waves remain visible. This is an absolute Size, with the normal camera Size as its lower limit.")]
        [SerializeField, Min(0.01f)] private float discoveryObservationOrthographicSize = 13.5f;

        [Tooltip("Seconds used to pull back when no released discovery wave is available. Discovery observation uses its independent zoom-out duration.")]
        [SerializeField, Min(0.05f)] private float releaseZoomOutDuration = 0.45f;

        [Tooltip("Seconds to reach the wide discovery view, independently of scan wave speed. Captured once per observation transition; a brief rebound follows before holding until all released waves disappear.")]
        [SerializeField, Min(0.05f)] private float discoveryObservationZoomOutDuration = 0.541f;

        [Tooltip("One outward rebound after reaching the discovery view, as a fraction of its Size. Zero disables it. Captured once per observation transition.")]
        [SerializeField, Range(0f, 0.1f)] private float discoveryObservationReboundRatio = 0.03f;

        [Tooltip("Seconds for the discovery view's brief outward rebound and return to its observation Size. Captured once per observation transition.")]
        [SerializeField, Min(0.01f)] private float discoveryObservationReboundDuration = 0.32f;

        [Tooltip("Independent seconds used to move from the large release view back to the normal camera size.")]
        [SerializeField, Min(0.05f)] private float releaseZoomReturnDuration = 0.7857143f;

        [Tooltip("Seconds used to return to the original size when charging is cancelled before completion.")]
        [SerializeField, Min(0.01f)] private float cancelledChargeZoomReturnDuration = 0.2f;

        [Header("Fully Charged Camera Shake")]
        [Tooltip("Adds a continuous camera vibration while a fully charged scan is still being held.")]
        [SerializeField] private bool enableFullyChargedCameraShake = true;

        [Tooltip("Seconds for the fully charged vibration to build from zero to full strength.")]
        [SerializeField, Min(0.01f)] private float fullyChargedShakeBuildUpDuration = 0.4f;

        [Tooltip("Maximum camera position vibration caused by holding a fully charged scan, in world units.")]
        [SerializeField, Min(0f)] private float fullyChargedShakePositionAmplitude = 0.035f;

        [Tooltip("Maximum camera rotation vibration caused by holding a fully charged scan, in degrees.")]
        [SerializeField, Min(0f)] private float fullyChargedShakeRotationAmplitude = 0.45f;

        [Tooltip("Frequency of the fully charged scan vibration.")]
        [SerializeField, Min(0.1f)] private float fullyChargedShakeFrequency = 4.5f;

        [Header("Scan Ring")]
        [Tooltip("Shows the outward-release scan ring.")]
        [SerializeField] private bool showScanRing = true;

        [Tooltip("Final release-ring radius at the main UI boundary, in reference-canvas pixels.")]
        [SerializeField, Min(8f)] private float uiRingRadiusPixels = 430f;

        [Tooltip("Initial release-ring radius at the fixed player UI centre, in reference-canvas pixels.")]
        [SerializeField, Min(1f)] private float robotRingRadiusPixels = 43f;

        [Tooltip("Thickness of the scan ring in reference-canvas pixels.")]
        [SerializeField, Min(0.25f)] private float scanRingThicknessPixels = 2f;

        [Tooltip("Number of segments used for the procedural circle. Higher values make a smoother circle.")]
        [SerializeField, Range(24, 256)] private int scanRingSegments = 128;

        [Tooltip("Colour and opacity used while the released scan ring expands.")]
        [SerializeField] private Color releaseRingColor =
            new Color(1f, 1f, 1f, .857f);

        [Header("Plant And Animal UI Visibility")]
        [Tooltip("Sprite shader used to clip all plants and known animal visuals to the fixed circular player UI.")]
        [SerializeField] private Shader playerUiClippedSpriteShader;
        [Tooltip("Soft edge width shared by plants, animals, and unknown-animal fields at the player UI boundary, in screen pixels.")]
        [SerializeField, Min(0f)]
        private float organicVisibilityClipSoftnessPixels = 1.5f;

        private ScanVisualState state;
        private ScanRingPhase ringPhase;
        private float chargeElapsed;
        private float releaseElapsed;
        private float releaseRingElapsed;
        private float releaseCameraZoomElapsed;
        private float rawScanHoldElapsed;
        private float shortTapWindowRemaining;
        private bool rawScanHeldLastFrame;
        private bool biologicalScanHoldActive;
        private bool shortTapWaiting;

        private ScanCameraZoomPhase cameraZoomPhase;
        private RobotCameraShake cameraShake;
        private bool cameraZoomInitialized;
        private float baseCameraOrthographicSize = 9f;
        private float currentScanOrthographicSize = 9f;
        private float chargeZoomStartSize = 9f;
        private float releaseZoomStartSize = 9f;
        private float cancelledZoomStartSize = 9f;
        private float cancelledZoomElapsed;
        private float fullyChargedShakeElapsed;
        private BioScanController discoveryScanController;
        private DiscoveryObservationPhase discoveryObservationPhase;
        private float discoveryObservationElapsed;
        private float discoveryObservationStartSize;
        private float discoveryObservationExpansionDuration;
        private float discoveryObservationReboundAmplitude;
        private float discoveryObservationReboundTime;

        private Camera mapCamera;
        private PhotoModeController photoMode;
        private RectTransform ringCoordinateSpace;
        private ScanPulseRingGraphic ringGraphic;

        public float Charge01 => Mathf.Clamp01(
            chargeElapsed / Mathf.Max(0.05f, maximumChargeDuration));
        public bool IsFullyCharged => state == ScanVisualState.Charged;
        public bool IsCharging => state == ScanVisualState.Charging
                                  || state == ScanVisualState.Charged;
        public bool IsGestureHeld => rawScanHeldLastFrame;
        public bool IsTapPending => shortTapWaiting;
        internal enum GestureResult { None, SingleTap, EarlyRelease, Fired }
        internal GestureResult LastGesture { get; private set; }
        public float GestureHold01 => Mathf.Clamp01(rawScanHoldElapsed
            / (biologicalScanMinimumHoldDuration + maximumChargeDuration));
        public event Action ScanHoldReleased;
        public float ReleaseRingExpansionDuration => releaseRingExpansionDuration;
        public float BaseCameraOrthographicSize => Mathf.Max(0.01f, baseCameraOrthographicSize);
        public float UiRingRadiusPixels
        {
            get
            {
                Canvas canvas = GetComponentInParent<Canvas>();
                float canvasScale = canvas != null
                    ? Mathf.Max(0.0001f, canvas.scaleFactor)
                    : 1f;
                return GetUiRingScreenRadiusPixels() / canvasScale;
            }
        }

        /// <summary>
        /// Raised when two short LB presses are completed. Terrain systems use
        /// this event and remain independent from biological charge presentation.
        /// </summary>
        public event Action TerrainScanRequested;

        /// <summary>
        /// Raised when the minimum LB hold is crossed and biological charging
        /// actually begins. The radar uses this to deploy during the charge.
        /// </summary>
        public event Action BiologicalScanChargeStarted;

        /// <summary>
        /// Raised when LB is released before the biological charge completes.
        /// </summary>
        public event Action BiologicalScanChargeCancelled;

        /// <summary>
        /// Raised after a fully charged biological scan is released.
        /// </summary>
        public event Action FullyChargedBiologicalScanReleased;

        internal float PauseWorldShadeProgress => mainUI != null ? mainUI.PauseWorldShadeProgress : 0f;

        public float GetUiRingScreenRadiusPixels()
        {
            if (mainUI != null)
                return mainUI.TryGetRingScreenGeometry(out _, out float radius) ? radius : 0;
            Canvas canvas = GetComponentInParent<Canvas>();
            RectTransform reference = GetUiRingVisualReference();
            if (reference == null)
            {
                return uiRingRadiusPixels
                       * (canvas != null ? canvas.scaleFactor : 1f);
            }

            Camera eventCamera = GetCanvasEventCamera(canvas);
            Vector3 localCenter = reference.rect.center;
            float localRadius = GetUiRingLocalRadius(reference);
            Vector2 center = RectTransformUtility.WorldToScreenPoint(
                eventCamera,
                reference.TransformPoint(localCenter));
            Vector2 horizontalEdge = RectTransformUtility.WorldToScreenPoint(
                eventCamera,
                reference.TransformPoint(
                    localCenter + Vector3.right * localRadius));
            Vector2 verticalEdge = RectTransformUtility.WorldToScreenPoint(
                eventCamera,
                reference.TransformPoint(
                    localCenter + Vector3.up * localRadius));

            // The UI is authored as a circle. Using the smaller axis prevents
            // a non-uniform accidental scale from revealing content outside it.
            return Mathf.Max(
                1f,
                Mathf.Min(
                    Vector2.Distance(center, horizontalEdge),
                    Vector2.Distance(center, verticalEdge)));
        }

        private float GetUiRingLocalRadius(RectTransform reference)
        {
            Image referenceImage = reference.GetComponent<Image>();
            if (referenceImage == null
                || !referenceImage.preserveAspect
                || referenceImage.sprite == null)
            {
                return uiRingRadiusPixels;
            }

            Vector2 spriteSize = referenceImage.sprite.rect.size;
            Rect referenceRect = reference.rect;
            if (spriteSize.x <= 0.0001f
                || spriteSize.y <= 0.0001f
                || referenceRect.width <= 0.0001f
                || referenceRect.height <= 0.0001f)
            {
                return uiRingRadiusPixels;
            }

            // A preserve-aspect Image does not necessarily occupy its complete
            // RectTransform. Reproduce the scale Unity applies while fitting the
            // sprite so this screen-space radius follows the visible artwork on
            // aspect ratios other than the authored 16:9 layout.
            float spriteUnitsToLocalUnits = Mathf.Min(
                referenceRect.width / spriteSize.x,
                referenceRect.height / spriteSize.y);
            return uiRingRadiusPixels * spriteUnitsToLocalUnits;
        }

        public Vector2 GetUiCenterScreenPoint()
        {
            if (mainUI != null)
            {
                mainUI.TryGetRingScreenGeometry(out Vector2 center, out _);
                return center;
            }
            Canvas canvas = GetComponentInParent<Canvas>();
            RectTransform rect = GetUiRingVisualReference();
            if (rect == null)
            {
                return new Vector2(
                    Screen.width * 0.5f,
                    Screen.height * 0.5f);
            }

            Camera eventCamera = GetCanvasEventCamera(canvas);
            Vector3 worldCenter = rect.TransformPoint(rect.rect.center);
            return RectTransformUtility.WorldToScreenPoint(
                eventCamera,
                worldCenter);
        }

        public void SetPhotoModeController(PhotoModeController controller)
        {
            photoMode = controller;
        }

        public void BindDiscoveryScanController(BioScanController controller)
        {
            discoveryScanController = controller;
        }

        internal Transform DroneScanOrigin { get; private set; }
        private bool waitForScanRelease;

        internal void SetDroneScanOrigin(Transform origin)
        {
            if (state is ScanVisualState.Charging or ScanVisualState.Charged)
                BiologicalScanChargeCancelled?.Invoke();
            DroneScanOrigin = origin;
            ResetScanGesture();
            EnterIdle(false);
            ClearFullyChargedCameraShake();
            ResetScanCameraZoomImmediate();
            waitForScanRelease = IsScanInputHeld();
        }

        internal bool TryGetDroneVisionPixels(out Rect rectangle)
        {
            rectangle = default;
            return DroneScanOrigin != null && mainUI != null && mainUI.TryGetDroneVisionPixels(out rectangle);
        }

        private void Awake()
        {
            PlayerUiOrganicVisibility.ConfigureSpriteShader(
                playerUiClippedSpriteShader);
            if (mainUI == null) mainUI = GetComponentInParent<AnimalGame.MainUI.MainUI>();

            ResolveUiRingVisualReference();
            ringCoordinateSpace = transform as RectTransform;
            CreateScanRing();
            ResolveTrackingReferences();
        }

        private void OnEnable()
        {
            Canvas.willRenderCanvases += UpdateOrganicVisibilityClip;
            PlayerUiOrganicVisibility.ConfigureSpriteShader(
                playerUiClippedSpriteShader);
            UpdateOrganicVisibilityClip();
            ResetScanGesture();
            EnterIdle(false);
            ResetScanCameraZoomImmediate();
        }

        private void Update()
        {
            LastGesture = GestureResult.None;
            float deltaTime = Time.unscaledDeltaTime;

            if (!showScanRing && ringPhase != ScanRingPhase.Hidden)
                HideScanRing();

            UpdateReleaseRing(deltaTime);

            bool usingStationPlug = AnimalGame.MapTest.HeightMapPlayerSceneBootstrap.StationPlugOwnsInput;
            bool droneScan = DroneScanOrigin != null;
            bool inputAvailable = !usingStationPlug && (droneScan
                ? !AnimalGame.MainUI.MainUI.GameplayModalOpen
                    && AnimalGame.MapTest.HeightMapPlayerSceneBootstrap.inst?.Drone?.CanScan == true
                : !AnimalGame.MainUI.MainUI.BlocksGameplay
                    && (mainUI == null || mainUI.TryGetRingScreenGeometry(out _, out _))
                    && (photoMode == null || !photoMode.IsInputLocked));
            bool held = IsScanInputHeld();
            if (!held) waitForScanRelease = false;
            bool rawScanHeld = inputAvailable && held && !waitForScanRelease;
            bool scanHeld;
            if (inputAvailable)
            {
                scanHeld = UpdateScanGesture(rawScanHeld, deltaTime);
            }
            else
            {
                // An input lock cancels the current gesture without converting
                // the interrupted press into a terrain-scan tap.
                ResetScanGesture();
                scanHeld = false;
            }
            switch (state)
            {
                case ScanVisualState.Idle:
                    if (scanHeld)
                        BeginCharge();
                    break;

                case ScanVisualState.Charging:
                    if (!scanHeld)
                    {
                        // Releasing before maximum charge cancels the scan.
                        if (inputAvailable && !droneScan) LastGesture = GestureResult.EarlyRelease;
                        CancelCharge();
                        break;
                    }

                    chargeElapsed = Mathf.Min(
                        maximumChargeDuration,
                        chargeElapsed + deltaTime);
                    float charge01 = Charge01;
                    if (charge01 >= 1f)
                    {
                        state = ScanVisualState.Charged;
                        cameraZoomPhase = ScanCameraZoomPhase.Charged;
                    }
                    break;

                case ScanVisualState.Charged:
                    // Keep the completed charge until the scan button is released.
                    if (!inputAvailable)
                        CancelCharge();
                    else if (!scanHeld)
                        BeginRelease();
                    break;

                case ScanVisualState.Releasing:
                    releaseElapsed = Mathf.Min(
                        releaseDuration,
                        releaseElapsed + deltaTime);
                    float release01 = Mathf.Clamp01(
                        releaseElapsed / releaseDuration);
                    if (release01 >= 1f)
                    {
                        // The biological camera release may continue after this phase ends.
                        EnterIdle(true);
                    }
                    break;
            }

            if (!droneScan)
            {
                UpdateScanCameraZoom(deltaTime);
                ApplyScanCameraZoom();
                UpdateFullyChargedCameraShake(scanHeld, deltaTime);
            }
        }

        private bool UpdateScanGesture(bool rawScanHeld, float deltaTime)
        {
            if (shortTapWaiting)
            {
                shortTapWindowRemaining -= Mathf.Max(0f, deltaTime);
                if (shortTapWindowRemaining <= 0f)
                {
                    LastGesture = GestureResult.SingleTap;
                    shortTapWaiting = false;
                    shortTapWindowRemaining = 0f;
                }
            }

            if (rawScanHeld)
            {
                if (!rawScanHeldLastFrame)
                    rawScanHoldElapsed = 0f;

                rawScanHoldElapsed += Mathf.Max(0f, deltaTime);
                if (!biologicalScanHoldActive
                    && rawScanHoldElapsed
                    >= Mathf.Max(0.05f, biologicalScanMinimumHoldDuration))
                {
                    // A long second press always belongs to the biological
                    // charge, even when it began inside the double-tap window.
                    biologicalScanHoldActive = true;
                    shortTapWaiting = false;
                    shortTapWindowRemaining = 0f;
                }
            }
            else if (rawScanHeldLastFrame)
            {
                if (biologicalScanHoldActive)
                    ScanHoldReleased?.Invoke();
                else if (DroneScanOrigin == null)
                    RegisterShortScanTap();

                rawScanHoldElapsed = 0f;
                biologicalScanHoldActive = false;
            }

            rawScanHeldLastFrame = rawScanHeld;
            return rawScanHeld && biologicalScanHoldActive;
        }

        private void RegisterShortScanTap()
        {
            if (state != ScanVisualState.Idle)
            {
                shortTapWaiting = false;
                shortTapWindowRemaining = 0f;
                return;
            }

            if (shortTapWaiting && shortTapWindowRemaining > 0f)
            {
                shortTapWaiting = false;
                shortTapWindowRemaining = 0f;
                BeginTerrainScan();
                return;
            }

            shortTapWaiting = true;
            shortTapWindowRemaining = Mathf.Max(
                0.05f,
                terrainScanDoubleTapWindow);
        }

        private void ResetScanGesture()
        {
            rawScanHoldElapsed = 0f;
            shortTapWindowRemaining = 0f;
            rawScanHeldLastFrame = false;
            biologicalScanHoldActive = false;
            shortTapWaiting = false;
        }

        private void LateUpdate()
        {
            UpdateOrganicVisibilityClip();
        }

        private void UpdateOrganicVisibilityClip()
        {
            if (TryGetDroneVisionPixels(out Rect rectangle))
            {
                PlayerUiOrganicVisibility.SetRectClip(rectangle, organicVisibilityClipSoftnessPixels);
                return;
            }
            if (mainUI != null && !mainUI.TryGetRingScreenGeometry(out _, out _))
            {
                PlayerUiOrganicVisibility.DisableClip();
                return;
            }
            PlayerUiOrganicVisibility.SetClip(
                GetUiCenterScreenPoint(),
                GetUiRingScreenRadiusPixels(),
                organicVisibilityClipSoftnessPixels);
        }

        private void BeginCharge()
        {
            ResolveTrackingReferences();
            // A new charge can smoothly take over a completed scan's return.
            // While older waves still exist, observation retains the wide view.
            if (discoveryObservationPhase == DiscoveryObservationPhase.Returning)
                discoveryObservationPhase = DiscoveryObservationPhase.None;
            state = ScanVisualState.Charging;
            chargeElapsed = 0f;
            releaseElapsed = 0f;
            fullyChargedShakeElapsed = 0f;
            chargeZoomStartSize = currentScanOrthographicSize;
            cameraZoomPhase = ScanCameraZoomPhase.Charging;
            HideScanRing();
            BiologicalScanChargeStarted?.Invoke();
        }

        private void CancelCharge()
        {
            cancelledZoomStartSize = currentScanOrthographicSize;
            cancelledZoomElapsed = 0f;
            cameraZoomPhase = ScanCameraZoomPhase.Cancelling;
            BiologicalScanChargeCancelled?.Invoke();
            EnterIdle(false);
        }

        private void BeginRelease()
        {
            LastGesture = GestureResult.Fired;
            ClearFullyChargedCameraShake();
            state = ScanVisualState.Releasing;
            releaseElapsed = 0f;
            releaseRingElapsed = 0f;
            releaseCameraZoomElapsed = 0f;
            releaseZoomStartSize = currentScanOrthographicSize;
            cameraZoomPhase = ScanCameraZoomPhase.Releasing;
            HideScanRing();
            FullyChargedBiologicalScanReleased?.Invoke();
        }

        private void BeginTerrainScan()
        {
            LastGesture = GestureResult.Fired;
            releaseRingElapsed = 0f;
            ringPhase = ScanRingPhase.Expanding;
            ShowRingAt(robotRingRadiusPixels, releaseRingColor);
            TerrainScanRequested?.Invoke();
        }

        private void EnterIdle(bool preserveReleaseRing)
        {
            state = ScanVisualState.Idle;
            chargeElapsed = 0f;
            releaseElapsed = 0f;

            if (!preserveReleaseRing
                || (ringPhase != ScanRingPhase.Expanding
                    && ringPhase != ScanRingPhase.ExpansionComplete))
            {
                HideScanRing();
            }
        }

        private void UpdateScanCameraZoom(float deltaTime)
        {
            ResolveTrackingReferences();
            if (!cameraZoomInitialized)
                return;

            if (!enableScanCameraZoom)
            {
                discoveryObservationPhase = DiscoveryObservationPhase.None;
                discoveryObservationElapsed = 0f;
                cameraZoomPhase = ScanCameraZoomPhase.Base;
                currentScanOrthographicSize = baseCameraOrthographicSize;
                return;
            }

            if (UpdateDiscoveryObservationZoom(deltaTime))
                return;

            switch (cameraZoomPhase)
            {
                case ScanCameraZoomPhase.Charging:
                    currentScanOrthographicSize = Mathf.Lerp(
                        chargeZoomStartSize,
                        GetHoldTargetOrthographicSize(),
                        Mathf.SmoothStep(0f, 1f, Charge01));
                    break;

                case ScanCameraZoomPhase.Charged:
                    currentScanOrthographicSize = GetHoldTargetOrthographicSize();
                    break;

                case ScanCameraZoomPhase.Releasing:
                    releaseCameraZoomElapsed += deltaTime;
                    float outwardDuration = Mathf.Max(
                        0.05f,
                        releaseZoomOutDuration);
                    float returnDuration = Mathf.Max(
                        0.05f,
                        releaseZoomReturnDuration);
                    if (releaseCameraZoomElapsed <= outwardDuration)
                    {
                        float outward01 = Mathf.Clamp01(
                            releaseCameraZoomElapsed / outwardDuration);
                        currentScanOrthographicSize = Mathf.Lerp(
                            releaseZoomStartSize,
                            GetReleasePeakOrthographicSize(),
                            Mathf.SmoothStep(0f, 1f, outward01));
                    }
                    else
                    {
                        float returnElapsed =
                            releaseCameraZoomElapsed - outwardDuration;
                        float return01 = Mathf.Clamp01(
                            returnElapsed / returnDuration);
                        currentScanOrthographicSize = Mathf.Lerp(
                            GetReleasePeakOrthographicSize(),
                            baseCameraOrthographicSize,
                            Mathf.SmoothStep(0f, 1f, return01));
                        if (return01 >= 1f)
                            cameraZoomPhase = ScanCameraZoomPhase.Base;
                    }
                    break;

                case ScanCameraZoomPhase.Cancelling:
                    cancelledZoomElapsed = Mathf.Min(
                        cancelledChargeZoomReturnDuration,
                        cancelledZoomElapsed + deltaTime);
                    float cancel01 = Mathf.Clamp01(
                        cancelledZoomElapsed
                        / Mathf.Max(0.01f, cancelledChargeZoomReturnDuration));
                    currentScanOrthographicSize = Mathf.Lerp(
                        cancelledZoomStartSize,
                        baseCameraOrthographicSize,
                        Mathf.SmoothStep(0f, 1f, cancel01));
                    if (cancel01 >= 1f)
                        cameraZoomPhase = ScanCameraZoomPhase.Base;
                    break;

                default:
                    currentScanOrthographicSize = baseCameraOrthographicSize;
                    break;
            }
        }

        private bool UpdateDiscoveryObservationZoom(float deltaTime)
        {
            bool scannerAvailable = discoveryScanController != null
                && discoveryScanController.isActiveAndEnabled;
            bool wavesActive = scannerAvailable
                && discoveryScanController.HasActiveReleasedScanWaves;
            if (wavesActive
                && (discoveryObservationPhase == DiscoveryObservationPhase.None
                    || discoveryObservationPhase == DiscoveryObservationPhase.Returning))
            {
                discoveryObservationPhase = DiscoveryObservationPhase.Expanding;
                discoveryObservationElapsed = 0f;
                discoveryObservationStartSize = currentScanOrthographicSize;
                discoveryObservationExpansionDuration = Mathf.Max(0.05f,
                    discoveryObservationZoomOutDuration);
                float observationSize = Mathf.Max(baseCameraOrthographicSize,
                    discoveryObservationOrthographicSize);
                discoveryObservationReboundAmplitude = observationSize > baseCameraOrthographicSize
                    && observationSize > discoveryObservationStartSize
                    ? observationSize * Mathf.Clamp(discoveryObservationReboundRatio, 0f, 0.1f)
                    : 0f;
                discoveryObservationReboundTime = Mathf.Max(0.01f,
                    discoveryObservationReboundDuration);
            }

            if (discoveryObservationPhase == DiscoveryObservationPhase.None)
                return false;

            // A follow-up charge keeps the observation view until it is released
            // or cancelled, even if the previous wave finishes in the meantime.
            bool keepObserving = wavesActive || (scannerAvailable && IsCharging);
            if (!keepObserving
                && discoveryObservationPhase != DiscoveryObservationPhase.Returning)
            {
                discoveryObservationPhase = DiscoveryObservationPhase.Returning;
                discoveryObservationElapsed = 0f;
                discoveryObservationStartSize = currentScanOrthographicSize;
                cameraZoomPhase = ScanCameraZoomPhase.Base;
                // The wave may have ended part-way through this frame. Begin
                // the return at the last visible size rather than consuming
                // an unknown portion of the frame as return animation time.
                return true;
            }

            discoveryObservationElapsed += Mathf.Max(0f, deltaTime);
            if (discoveryObservationPhase == DiscoveryObservationPhase.Expanding)
            {
                float progress = Mathf.Clamp01(discoveryObservationElapsed
                    / discoveryObservationExpansionDuration);
                currentScanOrthographicSize = Mathf.Lerp(
                    discoveryObservationStartSize,
                    Mathf.Max(baseCameraOrthographicSize, discoveryObservationOrthographicSize),
                    EvaluateDiscoveryPullback(progress));
                if (progress < 1f)
                    return true;
                discoveryObservationPhase = discoveryObservationReboundAmplitude > 0f
                    ? DiscoveryObservationPhase.Rebounding
                    : DiscoveryObservationPhase.Holding;
            }
            if (discoveryObservationPhase == DiscoveryObservationPhase.Rebounding)
            {
                // Keep time beyond the arrival frame so a low frame rate does
                // not lengthen the rebound or delay the final observation pose.
                float progress = Mathf.Clamp01((discoveryObservationElapsed
                    - discoveryObservationExpansionDuration) / discoveryObservationReboundTime);
                currentScanOrthographicSize = Mathf.Max(baseCameraOrthographicSize,
                    discoveryObservationOrthographicSize)
                    + discoveryObservationReboundAmplitude * EvaluateDiscoveryRebound(progress);
                if (progress >= 1f)
                    discoveryObservationPhase = DiscoveryObservationPhase.Holding;
            }
            else if (discoveryObservationPhase == DiscoveryObservationPhase.Holding)
            {
                currentScanOrthographicSize = Mathf.Max(
                    baseCameraOrthographicSize, discoveryObservationOrthographicSize);
            }
            else
            {
                float progress = Mathf.Clamp01(discoveryObservationElapsed
                    / Mathf.Max(0.05f, releaseZoomReturnDuration));
                currentScanOrthographicSize = Mathf.Lerp(
                    discoveryObservationStartSize,
                    baseCameraOrthographicSize,
                    Mathf.SmoothStep(0f, 1f, progress));
                if (progress >= 1f)
                {
                    discoveryObservationPhase = DiscoveryObservationPhase.None;
                    cameraZoomPhase = ScanCameraZoomPhase.Base;
                    releaseCameraZoomElapsed = 0f;
                    cancelledZoomElapsed = 0f;
                }
            }

            return true;
        }

        private static float EvaluateDiscoveryPullback(float progress)
        {
            float t = Mathf.Clamp01(progress);
            // Build speed quickly, then spend the latter half braking gently.
            // The timing remains independent of wave speed and arrival duration.
            const float acceleration = 0.04f;
            const float braking = 0.55f;
            const float speed = 1f / (1f - (acceleration + braking) * 0.5f);
            if (t < acceleration)
                return speed * t * t / (2f * acceleration);
            if (t < 1f - braking)
                return speed * (t - acceleration * 0.5f);
            float remaining = 1f - t;
            return 1f - speed * remaining * remaining / (2f * braking);
        }

        private static float EvaluateDiscoveryRebound(float progress)
        {
            float t = Mathf.Clamp01(progress);
            // A short outward nudge followed by a longer, single recovery.
            const float peak = 0.32f;
            return t < peak
                ? Mathf.SmoothStep(0f, 1f, t / peak)
                : 1f - Mathf.SmoothStep(0f, 1f, (t - peak) / (1f - peak));
        }

        private float GetHoldTargetOrthographicSize()
        {
            float multiplier = Mathf.Clamp(
                holdTargetOrthographicSize
                / Mathf.Max(0.01f, scanZoomReferenceOrthographicSize),
                0.05f,
                1f);
            return Mathf.Max(0.01f, baseCameraOrthographicSize * multiplier);
        }

        private float GetReleasePeakOrthographicSize()
        {
            float multiplier = Mathf.Clamp(
                releasePeakOrthographicSize
                / Mathf.Max(0.01f, scanZoomReferenceOrthographicSize),
                1f,
                4f);
            return Mathf.Max(0.01f, baseCameraOrthographicSize * multiplier);
        }

        private void ApplyScanCameraZoom()
        {
            ResolveTrackingReferences();
            // Keep the revealed world radius fixed while the released discovery view pulls back.
            // Use the scan track instead of the camera's final size, which also contains shake/photo effects.
            float discScale = isActiveAndEnabled && enableScanCameraZoom
                && cameraZoomInitialized && mapCamera != null && mapCamera.isActiveAndEnabled
                && discoveryObservationPhase != DiscoveryObservationPhase.None
                ? baseCameraOrthographicSize / Mathf.Max(baseCameraOrthographicSize, currentScanOrthographicSize)
                : 1f;
            if (mainUI != null) mainUI.SetDiscoveryScanDiscScale(discScale);
            if (!cameraZoomInitialized || mapCamera == null)
                return;

            float desiredSize = enableScanCameraZoom
                ? currentScanOrthographicSize
                : baseCameraOrthographicSize;
            desiredSize = Mathf.Max(0.01f, desiredSize);

            if (cameraShake != null && cameraShake.isActiveAndEnabled)
            {
                cameraShake.SetScanZoomMultiplier(
                    desiredSize / Mathf.Max(0.01f, baseCameraOrthographicSize));
            }
            else
            {
                mapCamera.orthographicSize = desiredSize;
            }
        }

        private void ResetScanCameraZoomImmediate()
        {
            ResolveTrackingReferences();
            discoveryObservationPhase = DiscoveryObservationPhase.None;
            discoveryObservationElapsed = 0f;
            cameraZoomPhase = ScanCameraZoomPhase.Base;
            releaseCameraZoomElapsed = 0f;
            cancelledZoomElapsed = 0f;
            if (cameraZoomInitialized)
                currentScanOrthographicSize = baseCameraOrthographicSize;
            ApplyScanCameraZoom();
        }

        private void UpdateFullyChargedCameraShake(
            bool scanHeld,
            float deltaTime)
        {
            ResolveTrackingReferences();
            bool shouldShake = enableFullyChargedCameraShake
                               && scanHeld
                               && state == ScanVisualState.Charged;
            if (!shouldShake)
            {
                ClearFullyChargedCameraShake();
                return;
            }

            fullyChargedShakeElapsed += Mathf.Max(0f, deltaTime);
            float buildUp01 = Mathf.Clamp01(
                fullyChargedShakeElapsed
                / Mathf.Max(0.01f, fullyChargedShakeBuildUpDuration));
            float strength = Mathf.SmoothStep(0f, 1f, buildUp01);
            if (cameraShake != null)
            {
                cameraShake.SetScanChargeShake(
                    strength,
                    fullyChargedShakePositionAmplitude,
                    fullyChargedShakeRotationAmplitude,
                    fullyChargedShakeFrequency);
            }
        }

        private void ClearFullyChargedCameraShake()
        {
            fullyChargedShakeElapsed = 0f;
            if (cameraShake != null)
                cameraShake.SetScanChargeShake(0f, 0f, 0f, 1f);
        }

        private void UpdateReleaseRing(float deltaTime)
        {
            if (ringPhase == ScanRingPhase.ExpansionComplete)
            {
                HideScanRing();
                return;
            }

            if (ringPhase != ScanRingPhase.Expanding)
                return;

            if (!showScanRing)
            {
                HideScanRing();
                return;
            }

            releaseRingElapsed = Mathf.Min(
                releaseRingExpansionDuration,
                releaseRingElapsed + deltaTime);
            float progress = Mathf.Clamp01(
                releaseRingElapsed / releaseRingExpansionDuration);
            float eased = Mathf.SmoothStep(0f, 1f, progress);
            float radius = Mathf.Lerp(
                robotRingRadiusPixels,
                UiRingRadiusPixels,
                eased);
            ShowRingAt(radius, releaseRingColor);

            // Leave the exact final radius visible for one rendered frame.
            if (progress >= 1f)
                ringPhase = ScanRingPhase.ExpansionComplete;
        }

        private void ShowRingAt(float radius, Color displayedColor)
        {
            if (!showScanRing || ringGraphic == null)
                return;

            if (!ringGraphic.gameObject.activeSelf)
                ringGraphic.gameObject.SetActive(true);

            Canvas canvas = GetComponentInParent<Canvas>();
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(ringCoordinateSpace,
                GetUiCenterScreenPoint(), GetCanvasEventCamera(canvas), out Vector2 localCenter))
                ringGraphic.rectTransform.localPosition = new Vector3(localCenter.x, localCenter.y, 0);

            float localUnitsPerCanvasPixel = GetRingLocalUnitsPerCanvasPixel();
            ringGraphic.SetRing(
                radius * localUnitsPerCanvasPixel,
                scanRingThicknessPixels * localUnitsPerCanvasPixel,
                scanRingSegments,
                displayedColor);
        }

        private RectTransform GetUiRingVisualReference()
        {
            return uiRingVisualReference != null
                ? uiRingVisualReference
                : transform as RectTransform;
        }

        private void ResolveUiRingVisualReference()
        {
            if (uiRingVisualReference != null || transform.parent == null)
                return;

            Transform candidate = transform.parent.Find("Main UI Artwork");
            uiRingVisualReference = candidate as RectTransform;
        }

        private float GetRingLocalUnitsPerCanvasPixel()
        {
            if (ringCoordinateSpace == null)
                return 1f;

            Canvas canvas = GetComponentInParent<Canvas>();
            Camera eventCamera = GetCanvasEventCamera(canvas);
            Vector2 center = RectTransformUtility.WorldToScreenPoint(
                eventCamera,
                ringCoordinateSpace.TransformPoint(Vector3.zero));
            Vector2 oneUnitRight = RectTransformUtility.WorldToScreenPoint(
                eventCamera,
                ringCoordinateSpace.TransformPoint(Vector3.right));
            float screenPixelsPerLocalUnit = Vector2.Distance(
                center,
                oneUnitRight);
            if (screenPixelsPerLocalUnit <= 0.0001f)
                return 1f;

            float canvasScale = canvas != null
                ? Mathf.Max(0.0001f, canvas.scaleFactor)
                : 1f;
            return canvasScale / screenPixelsPerLocalUnit;
        }

        private static Camera GetCanvasEventCamera(Canvas canvas)
        {
            return canvas != null
                   && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;
        }

        private void HideScanRing()
        {
            ringPhase = ScanRingPhase.Hidden;
            releaseRingElapsed = 0f;
            if (ringGraphic != null && ringGraphic.gameObject.activeSelf)
                ringGraphic.gameObject.SetActive(false);
        }

        private void CreateScanRing()
        {
            if (ringGraphic != null || ringCoordinateSpace == null)
                return;

            var ringObject = new GameObject(
                "Scan Release Ring",
                typeof(RectTransform),
                typeof(CanvasRenderer));
            ringObject.layer = gameObject.layer;
            ringObject.transform.SetParent(ringCoordinateSpace, false);

            ringGraphic = ringObject.AddComponent<ScanPulseRingGraphic>();
            ringGraphic.raycastTarget = false;

            RectTransform rect = ringGraphic.rectTransform;
            rect.anchorMin = Vector2.one * 0.5f;
            rect.anchorMax = Vector2.one * 0.5f;
            rect.pivot = Vector2.one * 0.5f;
            rect.anchoredPosition = Vector2.zero;
            rect.localScale = Vector3.one;
            ringObject.SetActive(false);
        }

        private void ResolveTrackingReferences()
        {
            if (mapCamera == null || !mapCamera.isActiveAndEnabled)
            {
                Camera resolvedCamera = Camera.main;
                if (resolvedCamera != mapCamera)
                {
                    if (cameraShake != null)
                    {
                        cameraShake.SetScanZoomMultiplier(1f);
                        cameraShake.SetScanChargeShake(0f, 0f, 0f, 1f);
                    }
                    mapCamera = resolvedCamera;
                    cameraShake = null;
                    cameraZoomInitialized = false;
                }
            }

            if (!cameraZoomInitialized && mapCamera != null)
            {
                cameraShake = mapCamera.GetComponent<RobotCameraShake>();
                baseCameraOrthographicSize = cameraShake != null
                    ? cameraShake.BaseOrthographicSize
                    : Mathf.Max(0.01f, mapCamera.orthographicSize);
                currentScanOrthographicSize = baseCameraOrthographicSize;
                chargeZoomStartSize = baseCameraOrthographicSize;
                releaseZoomStartSize = baseCameraOrthographicSize;
                cancelledZoomStartSize = baseCameraOrthographicSize;
                cameraZoomInitialized = true;
            }

        }

        private bool IsScanInputHeld()
        {
            if (Input.GetKey(keyboardScanKey)
                || Input.GetKey(gamepadScanButton))
            {
                return true;
            }

#if ENABLE_INPUT_SYSTEM
            foreach (Gamepad gamepad in Gamepad.all)
            {
                if (gamepad != null
                    && gamepad.added
                    // The Input System maps Xbox LB and Sony L1 to leftShoulder.
                    && gamepad.leftShoulder.isPressed)
                {
                    return true;
                }
            }
#endif
            return false;
        }

        private void OnDisable()
        {
            Canvas.willRenderCanvases -= UpdateOrganicVisibilityClip;
            PlayerUiOrganicVisibility.DisableClip();
            if (IsCharging)
                BiologicalScanChargeCancelled?.Invoke();
            ResetScanGesture();
            HideScanRing();
            ClearFullyChargedCameraShake();
            ResetScanCameraZoomImmediate();
        }

        private void OnValidate()
        {
            biologicalScanMinimumHoldDuration = Mathf.Max(
                0.05f,
                biologicalScanMinimumHoldDuration);
            terrainScanDoubleTapWindow = Mathf.Max(
                0.05f,
                terrainScanDoubleTapWindow);
            maximumChargeDuration = Mathf.Max(0.05f, maximumChargeDuration);
            releaseDuration = Mathf.Max(0.05f, releaseDuration);
            releaseRingExpansionDuration = Mathf.Max(
                0.05f,
                releaseRingExpansionDuration);
            scanZoomReferenceOrthographicSize = Mathf.Max(
                0.01f,
                scanZoomReferenceOrthographicSize);
            holdTargetOrthographicSize = Mathf.Max(
                0.01f,
                holdTargetOrthographicSize);
            releasePeakOrthographicSize = Mathf.Max(
                0.01f,
                releasePeakOrthographicSize);
            discoveryObservationOrthographicSize = Mathf.Max(
                0.01f,
                discoveryObservationOrthographicSize);
            releaseZoomOutDuration = Mathf.Max(
                0.05f,
                releaseZoomOutDuration);
            discoveryObservationZoomOutDuration = Mathf.Max(
                0.05f,
                discoveryObservationZoomOutDuration);
            discoveryObservationReboundRatio = Mathf.Clamp(discoveryObservationReboundRatio, 0f, 0.1f);
            discoveryObservationReboundDuration = Mathf.Max(0.01f, discoveryObservationReboundDuration);
            releaseZoomReturnDuration = Mathf.Max(
                0.05f,
                releaseZoomReturnDuration);
            cancelledChargeZoomReturnDuration = Mathf.Max(
                0.01f,
                cancelledChargeZoomReturnDuration);
            fullyChargedShakeBuildUpDuration = Mathf.Max(
                0.01f,
                fullyChargedShakeBuildUpDuration);
            fullyChargedShakePositionAmplitude = Mathf.Max(
                0f,
                fullyChargedShakePositionAmplitude);
            fullyChargedShakeRotationAmplitude = Mathf.Max(
                0f,
                fullyChargedShakeRotationAmplitude);
            fullyChargedShakeFrequency = Mathf.Max(
                0.1f,
                fullyChargedShakeFrequency);
            uiRingRadiusPixels = Mathf.Max(8f, uiRingRadiusPixels);
            robotRingRadiusPixels = Mathf.Clamp(
                robotRingRadiusPixels,
                1f,
                uiRingRadiusPixels);
            scanRingThicknessPixels = Mathf.Max(
                0.25f,
                scanRingThicknessPixels);
            scanRingSegments = Mathf.Clamp(scanRingSegments, 24, 256);
            organicVisibilityClipSoftnessPixels = Mathf.Max(
                0f,
                organicVisibilityClipSoftnessPixels);
        }
    }

    [AddComponentMenu("")]
    public sealed class ScanPulseRingGraphic : MaskableGraphic
    {
        private float ringRadius = 100f;
        private float ringThickness = 2f;
        private int ringSegments = 128;
        private Color32 ringColor = Color.white;

        public void SetRing(
            float radius,
            float thickness,
            int segments,
            Color displayedColor)
        {
            ringRadius = Mathf.Max(0f, radius);
            ringThickness = Mathf.Max(0.25f, thickness);
            ringSegments = Mathf.Clamp(segments, 24, 256);
            ringColor = displayedColor;

            float diameter = (ringRadius + ringThickness + 2f) * 2f;
            rectTransform.sizeDelta = Vector2.one * diameter;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vertexHelper)
        {
            vertexHelper.Clear();

            Vector2 center = rectTransform.rect.center;
            float innerRadius = Mathf.Max(
                0f,
                ringRadius - ringThickness * 0.5f);
            float outerRadius = ringRadius + ringThickness * 0.5f;
            int startIndex = vertexHelper.currentVertCount;

            for (int i = 0; i <= ringSegments; i++)
            {
                float angle = i / (float)ringSegments * Mathf.PI * 2f;
                Vector2 radial = new Vector2(
                    Mathf.Cos(angle),
                    Mathf.Sin(angle));
                AddVertex(
                    vertexHelper,
                    center + radial * innerRadius,
                    ringColor);
                AddVertex(
                    vertexHelper,
                    center + radial * outerRadius,
                    ringColor);
            }

            for (int i = 0; i < ringSegments; i++)
            {
                int index = startIndex + i * 2;
                vertexHelper.AddTriangle(index, index + 1, index + 3);
                vertexHelper.AddTriangle(index, index + 3, index + 2);
            }
        }

        private static void AddVertex(
            VertexHelper vertexHelper,
            Vector2 position,
            Color32 vertexColor)
        {
            UIVertex vertex = UIVertex.simpleVert;
            vertex.position = position;
            vertex.color = vertexColor;
            vertex.uv0 = Vector2.zero;
            vertexHelper.AddVert(vertex);
        }
    }
}
