using System;
using AnimalGame.Animals;
using AnimalGame.MapTest;
using AnimalGame.RobotArm;
using UnityEngine;

namespace AnimalGame.RobotMap
{
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RobotMover))]
    public sealed class PhotoModeController : MonoBehaviour
    {
        [Header("Camera Model")]
        [Tooltip("The equipped camera controls framing, shutter handling and photo processing. Empty uses the original zoom handling and Basic processing.")]
        [SerializeField] private PhotoCameraDefinition currentCamera;
        [Tooltip("Additional refit camera this player can restore from a save.")]
        [SerializeField] private PhotoCameraDefinition alternateRefitCamera;
        [SerializeField] private PhotoCameraDefinition repairedRefitCamera;

        public PhotoCameraDefinition CurrentCamera => currentCamera;
        public PhotoCaptureSettings LastCaptureSettings { get; private set; }
        public bool UsesFixedPrimeHandling => PresentationCamera != null
            && PresentationCamera.Handling == PhotoCameraHandling.FixedPrimeHold;
        private bool UsesZoomHoldShutter => PresentationCamera != null
            && PresentationCamera.Handling == PhotoCameraHandling.ZoomFocus;
        public float FixedFrameWidthOfRange => PresentationCamera != null
            ? PresentationCamera.FixedFrameWidthOfRange : 0.9f;
        public float FixedFrameAspect => PresentationCamera != null
            ? PresentationCamera.FixedFrameAspect : 2f;

        private PhotoCameraDefinition PresentationCamera =>
            IsCapturing || IsReviewing ? captureCamera : currentCamera;
        private float RequiredHoldDuration => UsesFixedPrimeHandling
            ? Mathf.Max(0.05f, PresentationCamera.AutomaticHoldSeconds)
            : Mathf.Max(0.05f, focusDuration);

        /// <summary>Equipment systems may switch models even while an existing photo is being reviewed.</summary>
        public void SetCamera(PhotoCameraDefinition camera) => ApplyCameraProfile(camera, unequipped: false);

        // A controller without an authored profile still supports Basic capture. Explicit removal disables photo mode.
        internal void SetRefitCamera(PhotoCameraDefinition camera) => ApplyCameraProfile(camera, unequipped: camera == null);

        internal void ApplyStartingEquipment(PhotoCameraDefinition sceneCamera, string savedCameraId)
        {
            if (savedCameraId == null)
            {
                if (sceneCamera != null) SetCamera(sceneCamera);
                return;
            }

            if (savedCameraId.Length == 0) SetRefitCamera(null);
            else if (currentCamera != null && currentCamera.CameraId == savedCameraId) SetCamera(currentCamera);
            else if (sceneCamera != null && sceneCamera.CameraId == savedCameraId) SetCamera(sceneCamera);
            else if (alternateRefitCamera != null && alternateRefitCamera.CameraId == savedCameraId)
                SetCamera(alternateRefitCamera);
            else if (repairedRefitCamera != null && repairedRefitCamera.CameraId == savedCameraId)
                SetCamera(repairedRefitCamera);
            else throw new InvalidOperationException($"Cannot restore equipped camera '{savedCameraId}'.");
        }

        private void ApplyCameraProfile(PhotoCameraDefinition camera, bool unequipped)
        {
            if (currentCamera == camera && cameraUnequipped == unequipped)
                return;

            currentCamera = camera;
            cameraUnequipped = unequipped;
            if (IsCapturing || IsReviewing)
            {
                // The exposure and its review keep their original frame and copied
                // photo settings. Apply the next model when framing resumes.
                cameraHandlingChangePending = true;
                return;
            }

            ApplyCameraHandlingChange();
        }

        [Header("Input")]
        [Tooltip("Keyboard fallback used to enter or leave photo mode while testing without a gamepad.")]
        [SerializeField] private KeyCode keyboardToggleKey = KeyCode.P;

        [Tooltip("Keyboard fallback for RB: enter photo mode and operate the equipped camera's focus/shutter control.")]
        [SerializeField] private KeyCode keyboardFocusAndShutterKey =
            KeyCode.Space;

        [Tooltip("Radial dead zone applied to the right stick while positioning the photo frame.")]
        [SerializeField, Range(0f, 0.9f)] private float rightStickDeadZone = 0.2f;

        [Tooltip("Response curve applied after the right-stick dead zone. Values above one make fine framing gentler.")]
        [SerializeField, Range(1f, 3f)] private float rightStickExponent = 1.35f;

        [Header("Photo Range")]
        [Tooltip("Horizontal distance from the robot centre to each dashed guide origin, in world units.")]
        [SerializeField, Min(0f)] private float guideOriginSideOffset;

        [Tooltip("Forward distance from the robot centre to the two dashed guide origins, in world units.")]
        [SerializeField, Min(0f)] private float guideOriginForwardDistance = 0.6f;

        [Tooltip("Outward angle of each dashed range guide from the robot's forward direction.")]
        [SerializeField, Range(1f, 75f)]
        private float guideHalfAngleDegrees = 28.88889f;

        [Tooltip("Nearest allowed photo-frame distance in front of the robot.")]
        [SerializeField, Min(0f)] private float minimumAimDistance = 2f;

        [Tooltip("Farthest allowed photo-frame distance in front of the robot.")]
        [SerializeField, Min(0.1f)]
        private float maximumAimDistance = 6.066667f;

        [Tooltip("World-space margin kept between the photo-frame centre and either dashed guide.")]
        [SerializeField, Min(0f)] private float lateralFramePadding = 0.2f;

        [Header("Frame Motion")]
        [Tooltip("Maximum horizontal photo-frame motion speed in world units per second.")]
        [SerializeField, Min(0f)] private float lateralAimSpeed = 5f;

        [Tooltip("Maximum near/far photo-frame motion speed in world units per second.")]
        [SerializeField, Min(0f)] private float depthAimSpeed = 4f;

        [Header("Focus")]
        [Tooltip("How long RB must remain held to complete focus.")]
        [SerializeField, Min(0.05f)] private float focusDuration = 0.75f;

        [Tooltip("After zoom focus completes, keep RB held this long to take one photo automatically. Releasing instead retains the manual second-press shutter.")]
        [SerializeField, Min(0.01f)] private float zoomHoldShutterDelaySeconds = 0.3f;

        [Tooltip("Seconds used to return camera and UI presentation after focus is cancelled.")]
        [SerializeField, Min(0.05f)] private float focusCancelBlendDuration =
            0.25f;

        [Tooltip("Final camera magnification after focus completes.")]
        [SerializeField, Min(1f)] private float focusZoomMagnification = 1.3f;

        [Tooltip("Fraction of the aim offset used by the camera while normally framing a photo.")]
        [SerializeField, Range(0f, 1f)]
        private float normalCameraAimFollowFraction = 0.5f;

        [Tooltip("Fraction of the aim offset used by the camera after focus completes.")]
        [SerializeField, Range(0f, 1f)]
        private float focusedCameraAimFollowFraction = 1f;

        [Tooltip("Right-stick magnitude that cancels a completed focus so the frame can be repositioned. This remains above normal stick drift.")]
        [SerializeField, Range(0.1f, 1f)]
        private float focusRetargetCancelDeadZone = 0.3f;

        [Header("Shutter")]
        [Tooltip("Seconds for the white shutter flash to reach full opacity.")]
        [SerializeField, Min(0.01f)] private float shutterFlashInDuration =
            0.04f;

        [Tooltip("Seconds the shutter flash remains fully white.")]
        [SerializeField, Min(0f)] private float shutterFlashHoldDuration =
            0.02f;

        [Tooltip("Seconds for the white shutter flash to fade away.")]
        [SerializeField, Min(0.01f)] private float shutterFlashOutDuration =
            0.14f;

        [Header("Transition Presentation")]
        [Tooltip("Seconds during which the photo range is revealed. Right-stick aiming remains available while other player commands are locked.")]
        [SerializeField, Min(0.05f)] private float entryDuration = 0.7f;

        [Tooltip("Seconds during which the photo range is hidden and all player commands are locked.")]
        [SerializeField, Min(0.05f)] private float exitDuration = 0.6f;

        [Tooltip("Camera position damping while following the photo aim.")]
        [SerializeField, Min(0f)] private float photoCameraPositionDamping =
            0.15f;

        [Tooltip("Camera position damping while returning to the robot after leaving photo mode.")]
        [SerializeField, Min(0f)] private float returnCameraPositionDamping =
            0.15f;

        [Tooltip("How long the return-to-player damping override remains active.")]
        [SerializeField, Min(0.05f)] private float returnCameraBlendDuration =
            0.45f;

        [Header("Transition Camera Shake")]
        [SerializeField, Min(0f)] private float entryShakePositionAmplitude =
            0.02f;
        [SerializeField, Min(0f)] private float entryShakeRotationAmplitude =
            0.15f;
        [SerializeField, Min(0.1f)] private float entryShakeFrequency = 5f;

        public bool IsActive => state != PhotoModeState.Inactive;
        public bool IsEntering => state == PhotoModeState.Entering;
        public bool IsExiting => state == PhotoModeState.Exiting;
        public bool IsFocusing => captureState == PhotoCaptureState.Focusing;
        public bool IsFocused => captureState == PhotoCaptureState.Focused;
        internal bool AwaitingShutterPress => IsFocused && shutterArmed;
        internal bool HoldTakesPhoto => UsesFixedPrimeHandling || UsesZoomHoldShutter;
        internal bool CanOfferCamera => isActiveAndEnabled && !IsActive && CanEnterPhotoMode()
            && OpeningWildlifeTutorial.CameraUnlocked(gameObject.scene);
        public bool IsFocusComplete =>
            captureState == PhotoCaptureState.Focused
            || captureState == PhotoCaptureState.Capturing
            || captureState == PhotoCaptureState.Reviewing;
        public bool IsCapturing =>
            captureState == PhotoCaptureState.Capturing;
        public bool IsReviewing =>
            captureState == PhotoCaptureState.Reviewing;
        public bool IsInputLocked =>
            IsEntering
            || IsExiting
            || captureState != PhotoCaptureState.Framing;
        public float FocusProgress01
        {
            get
            {
                if (captureState == PhotoCaptureState.Focusing)
                {
                    return Mathf.Clamp01(
                        focusElapsed / RequiredHoldDuration);
                }

                return IsFocusComplete ? 1f : 0f;
            }
        }
        public float FocusPresentation01 => focusPresentation01;
        public float ShutterFlash01
        {
            get
            {
                if (captureState != PhotoCaptureState.Capturing)
                    return 0f;

                float flashIn = Mathf.Max(0.01f, shutterFlashInDuration);
                float holdEnd = flashIn
                                + Mathf.Max(0f, shutterFlashHoldDuration);
                if (shutterElapsed < flashIn)
                {
                    return Mathf.SmoothStep(
                        0f,
                        1f,
                        shutterElapsed / flashIn);
                }

                if (shutterElapsed <= holdEnd)
                    return 1f;

                float flashOut = Mathf.Max(0.01f, shutterFlashOutDuration);
                return 1f - Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.InverseLerp(
                        holdEnd,
                        holdEnd + flashOut,
                        shutterElapsed));
            }
        }
        public float Reveal01
        {
            get
            {
                if (state == PhotoModeState.Active)
                    return 1f;
                if (state == PhotoModeState.Entering)
                {
                    return Mathf.Clamp01(
                        entryElapsed / Mathf.Max(0.05f, entryDuration));
                }
                if (state == PhotoModeState.Exiting)
                {
                    return 1f - Mathf.Clamp01(
                        exitElapsed / Mathf.Max(0.05f, exitDuration));
                }

                return 0f;
            }
        }
        public Vector2 AimLocalPosition { get; private set; }
        public float Zoom01 => Mathf.InverseLerp(
            minimumAimDistance,
            maximumAimDistance,
            AimLocalPosition.y);

        public float NormalizedLateralAim
        {
            get
            {
                float halfWidth = CalculateHalfWidthAtDistance(
                    AimLocalPosition.y);
                return halfWidth > 0.0001f
                    ? Mathf.Clamp(AimLocalPosition.x / halfWidth, -1f, 1f)
                    : 0f;
            }
        }

        public Vector3 AimWorldPosition => LocalPointToWorld(AimLocalPosition);
        public Transform AimFollowTarget
        {
            get
            {
                EnsureAimFollowTarget();
                return aimFollowTarget;
            }
        }

        public event Action<bool> ModeChanged;
        public event Action PhotoCaptured;

        private enum PhotoModeState
        {
            Inactive,
            Entering,
            Active,
            Exiting
        }

        private enum PhotoCaptureState
        {
            Framing,
            Focusing,
            Focused,
            Capturing,
            Reviewing
        }

        private RobotMover mover;
        private RobotBalanceController balance;
        private RobotCameraFollow cameraFollow;
        private RobotCameraShake cameraShake;
        private Transform aimFollowTarget;
        private PhotoModeState state;
        private float entryElapsed;
        private float exitElapsed;
        private PhotoCaptureState captureState;
        private float focusElapsed;
        private float zoomHoldShutterElapsed;
        private float focusPresentation01;
        private float focusPresentationVelocity;
        private bool shutterArmed;
        private float shutterElapsed;
        private bool captureMomentFired;
        private bool photoReviewRequested;
        private bool fixedHoldRequiresRelease;
        private bool zoomCaptureRequiresRelease;
        private bool cameraUnequipped;
        private PhotoCameraDefinition captureCamera;
        private bool cameraHandlingChangePending;
        private bool entryInProgress;
        private uint entryCancellationVersion;

        private void Awake()
        {
            mover = GetComponent<RobotMover>();
            balance = GetComponent<RobotBalanceController>();
            ResetAimToNearest();
            EnsureAimFollowTarget();
            UpdateAimFollowTarget();
        }

        private void OnEnable()
        {
            if (balance == null)
                balance = GetComponent<RobotBalanceController>();
            if (balance != null)
                balance.TippedOver += OnRobotTippedOver;
        }

        private void Update()
        {
            if (AnimalGame.MainUI.MainUI.BlocksGameplay
                || AnimalGame.Tutorial.TutorialTipOverLesson.BlocksGameplayForReading(gameObject)) return;
            bool shoulderHeld = Input.GetKey(keyboardFocusAndShutterKey)
                                || AdaptiveLegacyGamepadInput
                                    .IsRightShoulderHeld();
            bool shoulderPressed = (Input.GetKeyDown(keyboardFocusAndShutterKey)
                                    && CanUseKeyboardShutterForEntry())
                                   || AdaptiveLegacyGamepadInput
                                       .WasRightShoulderPressedThisFrame();
            HandleModeInput(shoulderPressed);

            if (!IsActive)
                return;

            if (!CanRemainInPhotoMode())
            {
                ExitPhotoModeImmediately();
                return;
            }

            if (state == PhotoModeState.Entering)
            {
                // Accept aim input from the entry press frame through the range reveal.
                UpdateAimFromRightStick();
                UpdateFocusPresentation();
                UpdateEntryPresentation(shoulderHeld);
                return;
            }

            if (state == PhotoModeState.Exiting)
            {
                UpdateFocusPresentation();
                UpdateExitPresentation();
                return;
            }

            UpdateCaptureState(shoulderHeld, shoulderPressed);
            UpdateFocusPresentation();
            if (captureState == PhotoCaptureState.Framing)
                UpdateAimFromRightStick();
            UpdateAimFollowTarget();
            ApplyFocusCameraPresentation();
        }

        private void HandleModeInput(bool shoulderPressed)
        {
            // The result UI owns close input until its closing animation finishes.
            // In particular, gamepad B must not also exit the underlying photo mode.
            if (IsReviewing) return;

            bool togglePressed = Input.GetKeyDown(keyboardToggleKey);

            // Keep mode changes locked during entry and exit transitions.
            switch (state)
            {
                case PhotoModeState.Inactive:
                    if (togglePressed || shoulderPressed)
                        SetPhotoModeActive(true);
                    break;

                case PhotoModeState.Active:
                    if (togglePressed || AdaptiveLegacyGamepadInput
                            .WasEastFaceButtonPressedThisFrame())
                    {
                        SetPhotoModeActive(false);
                    }
                    break;
            }
        }

        public void InitializeCamera(
            RobotCameraFollow photoCameraFollow,
            RobotCameraShake photoCameraShake)
        {
            cameraFollow = photoCameraFollow;
            cameraShake = photoCameraShake;
            if (state == PhotoModeState.Exiting)
            {
                cameraFollow?.FollowBalanceTargetSmooth(
                    balance,
                    returnCameraPositionDamping,
                    returnCameraBlendDuration);
            }
            else if (IsActive)
            {
                cameraFollow?.FollowTarget(
                    AimFollowTarget,
                    photoCameraPositionDamping);
            }

            ApplyFocusCameraPresentation();
        }

        public void SetPhotoModeActive(bool active)
        {
            if (!this) return;
            if (active && (!OpeningWildlifeTutorial.CameraUnlocked(gameObject.scene)
                || AnimalGame.Tutorial.TutorialTipOverLesson.BlocksGameplayForReading(gameObject))) return;
            if (!active && entryInProgress) entryCancellationVersion++;
            if (active)
            {
                if (entryInProgress || !isActiveAndEnabled || state != PhotoModeState.Inactive
                    || !CanRemainInPhotoMode())
                {
                    return;
                }

                uint cancellationVersion = entryCancellationVersion;
                entryInProgress = true;
                try
                {
                    var arm = GetComponent<RobotArmController>();
                    if (arm != null && arm.StationPlugActive) return;
                    arm?.CancelArmControl();
                    // Releasing held waste can invoke gameplay callbacks. Respect any
                    // cancellation, disable or control-mode change before entering.
                    if (!this || !isActiveAndEnabled || cancellationVersion != entryCancellationVersion
                        || state != PhotoModeState.Inactive || !CanEnterPhotoMode()) return;

                    ResetAimToNearest();
                    UpdateAimFollowTarget();
                    ResolveCameraReferences();
                    state = PhotoModeState.Entering;
                    entryElapsed = 0f;
                    exitElapsed = 0f;
                    ResetCaptureState(true);
                    mover?.SetPhotoModeInputLocked(true);
                    cameraFollow?.FollowTarget(
                        AimFollowTarget,
                        photoCameraPositionDamping);
                    cameraShake?.SetPhotoModeRevealShake(
                        0f,
                        entryShakePositionAmplitude,
                        entryShakeRotationAmplitude,
                        entryShakeFrequency);
                    ModeChanged?.Invoke(true);
                }
                finally { entryInProgress = false; }
            }
            else
            {
                if (state == PhotoModeState.Inactive
                    || state == PhotoModeState.Exiting)
                {
                    return;
                }

                BeginExitPresentation();
            }
        }

        public void GetGuideWorldPoints(
            out Vector3 leftStart,
            out Vector3 leftEnd,
            out Vector3 rightStart,
            out Vector3 rightEnd)
        {
            if (UsesFixedPrimeHandling)
            {
                // The prime keeps its large frame and opens a wider range around
                // it. Derive the rays from the frame's near corners, rather than
                // using the narrower zoom range to dim part of the photograph.
                const float frameMargin = 0.15f;
                float frameWidth = CalculateFixedFrameWorldWidth();
                float frameHeight = frameWidth / Mathf.Max(0.1f, FixedFrameAspect);
                float nearDistance = AimLocalPosition.y - frameHeight * 0.5f;
                float nearRun = Mathf.Max(
                    0.01f,
                    nearDistance - guideOriginForwardDistance);
                float farDistance = Mathf.Max(
                    guideOriginForwardDistance + 0.01f,
                    AimLocalPosition.y + frameHeight * 0.5f + frameMargin);
                float outwardSlope = Mathf.Max(
                    0f,
                    frameWidth * 0.5f + frameMargin - guideOriginSideOffset)
                    / nearRun;
                float farHalfWidth = guideOriginSideOffset
                    + outwardSlope * (farDistance - guideOriginForwardDistance);

                leftStart = LocalPointToWorld(new Vector2(
                    -guideOriginSideOffset,
                    guideOriginForwardDistance));
                leftEnd = LocalPointToWorld(new Vector2(-farHalfWidth, farDistance));
                rightStart = LocalPointToWorld(new Vector2(
                    guideOriginSideOffset,
                    guideOriginForwardDistance));
                rightEnd = LocalPointToWorld(new Vector2(farHalfWidth, farDistance));
                return;
            }

            float radians = guideHalfAngleDegrees * Mathf.Deg2Rad;
            float forwardRun = Mathf.Max(
                0f,
                maximumAimDistance - guideOriginForwardDistance);
            float lateralRun = Mathf.Tan(radians) * forwardRun;

            leftStart = LocalPointToWorld(new Vector2(
                -guideOriginSideOffset,
                guideOriginForwardDistance));
            leftEnd = LocalPointToWorld(new Vector2(
                -guideOriginSideOffset - lateralRun,
                maximumAimDistance));
            rightStart = LocalPointToWorld(new Vector2(
                guideOriginSideOffset,
                guideOriginForwardDistance));
            rightEnd = LocalPointToWorld(new Vector2(
                guideOriginSideOffset + lateralRun,
                maximumAimDistance));
        }

        public void GetFixedFrameWorldPoints(out Vector3 left, out Vector3 right)
        {
            float halfWidth = CalculateFixedFrameWorldWidth() * 0.5f;
            Vector3 offset = transform.right * halfWidth;
            left = AimWorldPosition - offset;
            right = AimWorldPosition + offset;
        }

        private float CalculateFixedFrameWorldWidth()
        {
            // Always use the authored zoom reference. Reading the expanded prime
            // guide ends here would recursively enlarge the frame every update.
            float referenceHalfWidth = guideOriginSideOffset
                + Mathf.Tan(guideHalfAngleDegrees * Mathf.Deg2Rad)
                * Mathf.Max(0f, maximumAimDistance - guideOriginForwardDistance);
            return Mathf.Max(0.01f, referenceHalfWidth * 2f * FixedFrameWidthOfRange);
        }

        public bool RequestPhotoReview()
        {
            if (captureState != PhotoCaptureState.Capturing
                || !captureMomentFired)
            {
                return false;
            }

            photoReviewRequested = true;
            return true;
        }

        public void EndPhotoReview()
        {
            if (captureState != PhotoCaptureState.Reviewing)
                return;

            captureState = PhotoCaptureState.Framing;
            focusElapsed = 0f;
            zoomHoldShutterElapsed = 0f;
            shutterArmed = false;
            shutterElapsed = 0f;
            captureMomentFired = false;
            photoReviewRequested = false;
            captureCamera = null;
            ApplyPendingCameraHandlingChange();
            if (state == PhotoModeState.Active)
                mover?.SetPhotoModeInputLocked(false);
        }

        private void UpdateCaptureState(bool shoulderHeld, bool shoulderPressed)
        {
            AdvanceCaptureState(
                shoulderHeld,
                shoulderPressed,
                Mathf.Max(0f, Time.unscaledDeltaTime));
        }

        private void AdvanceCaptureState(
            bool shoulderHeld,
            bool shoulderPressed,
            float deltaTime)
        {
            deltaTime = Mathf.Max(0f, deltaTime);

            switch (captureState)
            {
                case PhotoCaptureState.Framing:
                    if (!shoulderHeld)
                    {
                        fixedHoldRequiresRelease = false;
                        zoomCaptureRequiresRelease = false;
                    }
                    if (shoulderPressed
                        && (!UsesFixedPrimeHandling || !fixedHoldRequiresRelease)
                        && (!UsesZoomHoldShutter || !zoomCaptureRequiresRelease))
                        BeginFocus();
                    break;

                case PhotoCaptureState.Focusing:
                    if (!shoulderHeld)
                    {
                        CancelFocus();
                        break;
                    }

                    focusElapsed = Mathf.Min(
                        RequiredHoldDuration,
                        focusElapsed + deltaTime);
                    if (FocusProgress01 >= 1f)
                    {
                        if (UsesFixedPrimeHandling)
                            BeginCapture();
                        else
                            CompleteFocus();
                    }
                    break;

                case PhotoCaptureState.Focused:
                    if (AdaptiveLegacyGamepadInput
                            .ReadRightStick().magnitude
                        > focusRetargetCancelDeadZone)
                    {
                        CancelFocus();
                        break;
                    }

                    if (!shoulderHeld)
                    {
                        shutterArmed = true;
                        zoomHoldShutterElapsed = 0f;
                        break;
                    }
                    if (shutterArmed && shoulderPressed)
                    {
                        BeginCapture();
                        break;
                    }
                    if (UsesZoomHoldShutter && !shutterArmed)
                    {
                        zoomHoldShutterElapsed += deltaTime;
                        if (zoomHoldShutterElapsed >= Mathf.Max(0.01f, zoomHoldShutterDelaySeconds))
                            BeginCapture();
                    }
                    break;

                case PhotoCaptureState.Capturing:
                    UpdateShutter(deltaTime);
                    break;

                case PhotoCaptureState.Reviewing:
                    break;
            }
        }

        private void BeginFocus()
        {
            captureState = PhotoCaptureState.Focusing;
            focusElapsed = 0f;
            zoomHoldShutterElapsed = 0f;
            shutterArmed = false;
            shutterElapsed = 0f;
            captureMomentFired = false;
            photoReviewRequested = false;
            mover?.SetPhotoModeInputLocked(true);
        }

        private void CompleteFocus()
        {
            focusElapsed = Mathf.Max(0.05f, focusDuration);
            captureState = PhotoCaptureState.Focused;
            zoomHoldShutterElapsed = 0f;
            shutterArmed = false;
            mover?.SetPhotoModeInputLocked(true);
        }

        private void CancelFocus()
        {
            captureState = PhotoCaptureState.Framing;
            focusElapsed = 0f;
            zoomHoldShutterElapsed = 0f;
            shutterArmed = false;
            shutterElapsed = 0f;
            captureMomentFired = false;
            photoReviewRequested = false;
            if (state == PhotoModeState.Active)
                mover?.SetPhotoModeInputLocked(false);
        }

        private void BeginCapture()
        {
            // Independent from Unity's gameplay random stream. The delayed flash event must
            // use these copied settings even if the player switches models in the meantime.
            int seed = Guid.NewGuid().GetHashCode();
            LastCaptureSettings = currentCamera != null
                ? currentCamera.Capture(seed) : PhotoCaptureSettings.Basic(seed);
            captureCamera = currentCamera;
            fixedHoldRequiresRelease = UsesFixedPrimeHandling;
            zoomCaptureRequiresRelease = UsesZoomHoldShutter;
            zoomHoldShutterElapsed = 0f;
            captureState = PhotoCaptureState.Capturing;
            shutterElapsed = 0f;
            captureMomentFired = false;
            shutterArmed = false;
            photoReviewRequested = false;
            mover?.SetPhotoModeInputLocked(true);
        }

        private void UpdateShutter(float deltaTime)
        {
            float flashIn = Mathf.Max(0.01f, shutterFlashInDuration);
            float hold = Mathf.Max(0f, shutterFlashHoldDuration);
            float flashOut = Mathf.Max(0.01f, shutterFlashOutDuration);
            float totalDuration = flashIn + hold + flashOut;
            shutterElapsed = Mathf.Min(
                totalDuration,
                shutterElapsed + deltaTime);

            if (!captureMomentFired && shutterElapsed >= flashIn)
            {
                captureMomentFired = true;
                PhotoCaptured?.Invoke();
            }

            if (shutterElapsed < totalDuration)
                return;

            bool enterReview = photoReviewRequested;
            captureState = enterReview
                ? PhotoCaptureState.Reviewing
                : PhotoCaptureState.Framing;
            focusElapsed = 0f;
            zoomHoldShutterElapsed = 0f;
            shutterArmed = false;
            captureMomentFired = false;
            photoReviewRequested = false;
            if (!enterReview)
            {
                captureCamera = null;
                ApplyPendingCameraHandlingChange();
            }
            mover?.SetPhotoModeInputLocked(enterReview);
        }

        private void UpdateFocusPresentation()
        {
            // A damaged fixed prime has no focus travel or focus magnification.
            // Its hold duration is only a shutter safeguard.
            if (UsesFixedPrimeHandling)
            {
                focusPresentation01 = 0f;
                focusPresentationVelocity = 0f;
                return;
            }

            bool focusPresentationActive =
                captureState == PhotoCaptureState.Focusing
                || captureState == PhotoCaptureState.Focused
                || captureState == PhotoCaptureState.Capturing
                || captureState == PhotoCaptureState.Reviewing;
            if (focusPresentationActive)
            {
                focusPresentation01 = FocusProgress01;
                focusPresentationVelocity = 0f;
                return;
            }

            focusPresentation01 = Mathf.SmoothDamp(
                focusPresentation01,
                0f,
                ref focusPresentationVelocity,
                Mathf.Max(0.05f, focusCancelBlendDuration),
                Mathf.Infinity,
                Mathf.Max(0f, Time.unscaledDeltaTime));
            if (focusPresentation01 <= 0.0001f)
            {
                focusPresentation01 = 0f;
                focusPresentationVelocity = 0f;
            }
        }

        private void ApplyFocusCameraPresentation()
        {
            float easedFocus = Mathf.SmoothStep(
                0f,
                1f,
                focusPresentation01);
            cameraShake?.SetPhotoFocusMagnification(
                Mathf.Lerp(1f, focusZoomMagnification, easedFocus));
        }

        private void ResetCaptureState(bool resetPresentation)
        {
            LastCaptureSettings = null;
            captureState = PhotoCaptureState.Framing;
            focusElapsed = 0f;
            zoomHoldShutterElapsed = 0f;
            shutterArmed = false;
            shutterElapsed = 0f;
            captureMomentFired = false;
            photoReviewRequested = false;
            fixedHoldRequiresRelease = false;
            zoomCaptureRequiresRelease = false;
            captureCamera = null;
            ApplyPendingCameraHandlingChange();
            if (!resetPresentation)
                return;

            focusPresentation01 = 0f;
            focusPresentationVelocity = 0f;
            cameraShake?.SetPhotoFocusMagnification(1f);
        }

        private void UpdateAimFromRightStick()
        {
            if (UsesFixedPrimeHandling)
                return;

            Vector2 rawStick = AdaptiveLegacyGamepadInput.ReadRightStick();
            Vector2 input = ApplyRadialDeadZone(rawStick, rightStickDeadZone);
            if (input.sqrMagnitude > 0.000001f)
            {
                input = input.normalized
                        * Mathf.Pow(
                            Mathf.Clamp01(input.magnitude),
                            rightStickExponent);
            }

            Vector2 target = AimLocalPosition;
            target.x += input.x * lateralAimSpeed * Time.deltaTime;
            target.y += input.y * depthAimSpeed * Time.deltaTime;
            target.y = Mathf.Clamp(
                target.y,
                minimumAimDistance,
                maximumAimDistance);

            float halfWidth = CalculateHalfWidthAtDistance(target.y);
            target.x = Mathf.Clamp(target.x, -halfWidth, halfWidth);
            AimLocalPosition = target;
        }

        private void UpdateEntryPresentation(bool shoulderHeld)
        {
            entryElapsed = Mathf.Min(
                entryDuration,
                entryElapsed + Mathf.Max(0f, Time.unscaledDeltaTime));
            UpdateAimFollowTarget();
            ApplyFocusCameraPresentation();

            float progress = Reveal01;
            float shakeEnvelope = Mathf.Sin(progress * Mathf.PI);
            cameraShake?.SetPhotoModeRevealShake(
                shakeEnvelope,
                entryShakePositionAmplitude,
                entryShakeRotationAmplitude,
                entryShakeFrequency);

            if (progress < 1f)
                return;

            state = PhotoModeState.Active;
            mover?.SetPhotoModeInputLocked(false);
            cameraShake?.SetPhotoModeRevealShake(0f, 0f, 0f, 1f);

            // The original press may predate this frame; carry a held input
            // into focus only at the entry boundary, not after cancelling focus.
            if (shoulderHeld)
                BeginFocus();
        }

        private void BeginExitPresentation()
        {
            ResolveCameraReferences();
            state = PhotoModeState.Exiting;
            exitElapsed = 0f;
            ResetCaptureState(false);
            mover?.SetPhotoModeInputLocked(true);
            cameraFollow?.FollowBalanceTargetSmooth(
                balance,
                returnCameraPositionDamping,
                returnCameraBlendDuration);
            cameraShake?.SetPhotoModeRevealShake(
                0f,
                entryShakePositionAmplitude,
                entryShakeRotationAmplitude,
                entryShakeFrequency);
        }

        private void UpdateExitPresentation()
        {
            exitElapsed = Mathf.Min(
                exitDuration,
                exitElapsed + Mathf.Max(0f, Time.unscaledDeltaTime));
            UpdateAimFollowTarget();
            ApplyFocusCameraPresentation();

            float progress = Mathf.Clamp01(
                exitElapsed / Mathf.Max(0.05f, exitDuration));
            float shakeEnvelope = Mathf.Sin(progress * Mathf.PI) * 0.65f;
            cameraShake?.SetPhotoModeRevealShake(
                shakeEnvelope,
                entryShakePositionAmplitude,
                entryShakeRotationAmplitude,
                entryShakeFrequency);

            if (progress < 1f)
                return;

            CompleteExitPresentation();
        }

        private void CompleteExitPresentation()
        {
            state = PhotoModeState.Inactive;
            entryElapsed = 0f;
            exitElapsed = 0f;
            ResetCaptureState(true);
            mover?.SetPhotoModeInputLocked(false);
            cameraShake?.SetPhotoModeRevealShake(0f, 0f, 0f, 1f);
            ModeChanged?.Invoke(false);
        }

        private void ExitPhotoModeImmediately()
        {
            bool wasActive = IsActive;
            state = PhotoModeState.Inactive;
            entryElapsed = 0f;
            exitElapsed = 0f;
            ResetCaptureState(true);
            mover?.SetPhotoModeInputLocked(false);
            cameraShake?.SetPhotoModeRevealShake(0f, 0f, 0f, 1f);
            if (wasActive)
            {
                cameraFollow?.FollowBalanceTargetSmooth(
                    balance,
                    returnCameraPositionDamping,
                    returnCameraBlendDuration);
                ModeChanged?.Invoke(false);
            }
        }

        private float CalculateHalfWidthAtDistance(float forwardDistance)
        {
            float forwardRun = Mathf.Max(
                0f,
                forwardDistance - guideOriginForwardDistance);
            float halfWidth = guideOriginSideOffset
                              + Mathf.Tan(
                                  guideHalfAngleDegrees * Mathf.Deg2Rad)
                              * forwardRun;
            return Mathf.Max(0f, halfWidth - lateralFramePadding);
        }

        private void ResetAimToNearest()
        {
            float distance = UsesFixedPrimeHandling
                ? Mathf.Lerp(
                    minimumAimDistance,
                    maximumAimDistance,
                    Mathf.Clamp01(PresentationCamera.FixedAimDistance01))
                : minimumAimDistance;
            AimLocalPosition = new Vector2(0f, distance);
        }

        private void ApplyPendingCameraHandlingChange()
        {
            if (!cameraHandlingChangePending)
                return;

            cameraHandlingChangePending = false;
            ApplyCameraHandlingChange();
        }

        private void ApplyCameraHandlingChange()
        {
            CancelFocus();
            focusPresentation01 = 0f;
            focusPresentationVelocity = 0f;
            cameraShake?.SetPhotoFocusMagnification(1f);
            ResetAimToNearest();
            UpdateAimFollowTarget();
        }

        private void EnsureAimFollowTarget()
        {
            if (aimFollowTarget != null)
                return;

            aimFollowTarget = transform.Find("Photo Aim Camera Target");
        }

        private void UpdateAimFollowTarget()
        {
            EnsureAimFollowTarget();
            if (aimFollowTarget == null)
                return;

            float followFraction = Mathf.Lerp(
                normalCameraAimFollowFraction,
                focusedCameraAimFollowFraction,
                Mathf.SmoothStep(0f, 1f, focusPresentation01));
            aimFollowTarget.localPosition = new Vector3(
                AimLocalPosition.x * followFraction,
                AimLocalPosition.y * followFraction,
                0f);
            aimFollowTarget.localRotation = Quaternion.identity;
        }

        private void ResolveCameraReferences()
        {
            if (cameraFollow != null && cameraShake != null)
                return;

            Camera mainCamera = Camera.main;
            if (mainCamera == null)
                return;

            if (cameraFollow == null)
                cameraFollow = mainCamera.GetComponent<RobotCameraFollow>();
            if (cameraShake == null)
                cameraShake = mainCamera.GetComponent<RobotCameraShake>();
        }

        private bool CanEnterPhotoMode()
        {
            return CanRemainInPhotoMode() && !mover.IsArmInputCaptured;
        }

        private bool CanUseKeyboardShutterForEntry()
        {
            if (IsActive) return true;
            RobotArmController arms = GetComponent<RobotArmController>();
            return arms == null || !arms.UsesActiveGrabKey(keyboardFocusAndShutterKey);
        }

        private bool CanRemainInPhotoMode()
        {
            return !cameraUnequipped && mover != null
                   && mover.MovementMode == RobotMovementMode.Driven
                   && (balance == null || !balance.IsTippedOver);
        }

        private Vector3 LocalPointToWorld(Vector2 localPoint)
        {
            return transform.position
                   + transform.right * localPoint.x
                   + transform.up * localPoint.y;
        }

        private void OnRobotTippedOver(RobotTipOverInfo _)
        {
            ExitPhotoModeImmediately();
        }

        private static Vector2 ApplyRadialDeadZone(
            Vector2 value,
            float deadZone)
        {
            float magnitude = value.magnitude;
            if (magnitude <= deadZone)
                return Vector2.zero;

            float normalizedMagnitude = Mathf.InverseLerp(
                deadZone,
                1f,
                magnitude);
            return value.normalized * Mathf.Clamp01(normalizedMagnitude);
        }

        private void OnDisable()
        {
            entryCancellationVersion++;
            if (balance != null)
                balance.TippedOver -= OnRobotTippedOver;
            ExitPhotoModeImmediately();
        }

        private void OnValidate()
        {
            rightStickDeadZone = Mathf.Clamp(rightStickDeadZone, 0f, 0.9f);
            rightStickExponent = Mathf.Clamp(rightStickExponent, 1f, 3f);
            guideOriginSideOffset = Mathf.Max(0f, guideOriginSideOffset);
            guideOriginForwardDistance = Mathf.Max(
                0f,
                guideOriginForwardDistance);
            guideHalfAngleDegrees = Mathf.Clamp(
                guideHalfAngleDegrees,
                1f,
                75f);
            minimumAimDistance = Mathf.Max(
                guideOriginForwardDistance + 0.01f,
                minimumAimDistance);
            maximumAimDistance = Mathf.Max(
                minimumAimDistance + 0.1f,
                maximumAimDistance);
            lateralFramePadding = Mathf.Max(0f, lateralFramePadding);
            lateralAimSpeed = Mathf.Max(0f, lateralAimSpeed);
            depthAimSpeed = Mathf.Max(0f, depthAimSpeed);
            focusDuration = Mathf.Max(0.05f, focusDuration);
            zoomHoldShutterDelaySeconds = Mathf.Max(0.01f, zoomHoldShutterDelaySeconds);
            focusCancelBlendDuration = Mathf.Max(
                0.05f,
                focusCancelBlendDuration);
            focusZoomMagnification = Mathf.Max(
                1f,
                focusZoomMagnification);
            normalCameraAimFollowFraction = Mathf.Clamp01(
                normalCameraAimFollowFraction);
            focusedCameraAimFollowFraction = Mathf.Clamp01(
                focusedCameraAimFollowFraction);
            focusRetargetCancelDeadZone = Mathf.Clamp(
                focusRetargetCancelDeadZone,
                0.1f,
                1f);
            shutterFlashInDuration = Mathf.Max(
                0.01f,
                shutterFlashInDuration);
            shutterFlashHoldDuration = Mathf.Max(
                0f,
                shutterFlashHoldDuration);
            shutterFlashOutDuration = Mathf.Max(
                0.01f,
                shutterFlashOutDuration);
            entryDuration = Mathf.Max(0.05f, entryDuration);
            exitDuration = Mathf.Max(0.05f, exitDuration);
            photoCameraPositionDamping = Mathf.Max(
                0f,
                photoCameraPositionDamping);
            returnCameraPositionDamping = Mathf.Max(
                0f,
                returnCameraPositionDamping);
            returnCameraBlendDuration = Mathf.Max(
                0.05f,
                returnCameraBlendDuration);
            entryShakePositionAmplitude = Mathf.Max(
                0f,
                entryShakePositionAmplitude);
            entryShakeRotationAmplitude = Mathf.Max(
                0f,
                entryShakeRotationAmplitude);
            entryShakeFrequency = Mathf.Max(0.1f, entryShakeFrequency);
        }
    }
}
