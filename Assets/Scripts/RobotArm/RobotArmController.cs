using System.Collections.Generic;
using AnimalGame.MapTest;
using UnityEngine;
using UnityEngine.Serialization;
using AnimalGame.RobotMap;
using AnimalGame.World;
using AnimalGame.Garbage;
using System.Runtime.CompilerServices;

namespace AnimalGame.RobotArm
{
    public enum RobotArmState { Retracted, Extending, OuterOperating, Docking, Retracting, Recycling }

    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RobotMover), typeof(RobotMarkerView))]
    public sealed partial class RobotArmController : MonoBehaviour
    {
        [Header("Input")]
        [SerializeField] private KeyCode keyboardArmKey = KeyCode.CapsLock;
        [SerializeField] private KeyCode keyboardGrabKey = KeyCode.Space;
        [SerializeField] private KeyCode keyboardRetractKey = KeyCode.B;
        [SerializeField, Range(0f, .17f)] private float leftStickDeadZone = .08f;
        [Header("Artwork")]
        [FormerlySerializedAs("robotHandSprite")]
        [SerializeField] private Sprite robotHandOpenSprite;
        [SerializeField] private Sprite robotHandClosedSprite;
        [SerializeField] private Sprite stationPlugSprite;
        [SerializeField, Min(.01f), Tooltip("Plug size relative to the claw's authored pixel scale.")]
        private float stationPlugScale = 3f;
        [SerializeField] private Color armColor = Color.white;
        [Tooltip("Uniform multiplier of the authored Upper Arm and Lower Arm scales. Also determines their IK lengths.")]
        [SerializeField, Min(.01f)] private float armScale = 1f;
        [FormerlySerializedAs("artworkScale")]
        [SerializeField, Min(.01f)] private float handScale = .7f;
        [Header("Fixed geometry (cached when created)")]
        [SerializeField, Range(0f, 1.2f)] private float socketRadiusOfBody = .88f;
        [Tooltip("Additional outward X offset of each Lower Arm pivot from its body socket, in robot-local units. Negative values move inward; the two arms are mirrored. Cached when created.")]
        [SerializeField] private float lowerArmXOffset;
        [Tooltip("Deployed Y scale multiplier of Lower Arm/Loopable. The body-side end stays at its authored attachment while the other end extends forward.")]
        [SerializeField, Min(0f)] private float lowerArmScale = 1f;
        [SerializeField, Range(.05f, 1f)] private float staticArmLengthPercent = .4f;
        [Tooltip("Total distance between hands, measured along robot-local X in body diameters.")]
        [SerializeField, Min(0f)] private float handSpacingOfBodyDiameter = .28f;
        [SerializeField, Min(.01f)] private float collisionWidthOfBodyDiameter = .08f;
        [Header("Deployment")]
        [SerializeField, Min(.01f)] private float connectorExtendDuration = .24f;
        [SerializeField, Min(.01f)] private float extendDuration = .3f;
        [SerializeField, Min(.01f)] private float handExtendDuration = .12f;
        [SerializeField, Min(.01f)] private float retractDuration = .4f;
        [Header("Control")]
        [Tooltip("Only the tumble layout maps raw stick magnitude to reach; ordinary arms use incremental velocity.")]
        [SerializeField, Range(0f, 1f)] private float dockEnterMagnitude = .4f;
        [SerializeField, Range(.3f, 1f)] private float maximumMagnitude = .95f;
        [SerializeField, Range(1f, 179f)] private float followAngle = 70f;
        [SerializeField, Min(1f)] private float maximumAimSpeedDegreesPerSecond = 240f;
        [SerializeField, Min(.01f)] private float aimSmoothingTime = .2f;
        [Header("Docking (robot-local, arm length fractions)")]
        [SerializeField] private Vector2 smallDockPosition = new Vector2(0f, .65f);
        [SerializeField] private Vector2 mediumDockPosition = new Vector2(0f, .8f);
        [Tooltip("Half-width of the chest recycling area, measured in body diameters. Releasing A inside starts recycling immediately.")]
        [SerializeField, Min(.01f)] private float recycleZoneHalfWidthOfBodyDiameter = .35f;
        [Tooltip("Half-depth of the chest recycling area, measured in body diameters.")]
        [SerializeField, Min(.01f)] private float recycleZoneHalfDepthOfBodyDiameter = .3f;
        [Tooltip("Small garbage has an inward receiving channel wide enough for either single-hand lane, plus this lateral margin in body diameters.")]
        [SerializeField, Range(0f, .5f)] private float smallRecycleSideToleranceOfBodyDiameter = .15f;
        [Tooltip("Medium garbage can enter the chest recycling channel this far behind the body centre, measured in body diameters.")]
        [SerializeField, Min(0f)] private float mediumRecycleInnerToleranceOfBodyDiameter = .05f;
        [SerializeField, Min(.01f)] private float recycleDuration = .35f;
        [Header("Recycling")]
        [Tooltip("Minimum forward hand position during recycling, as a fraction of arm length.")]
        [SerializeField, Min(0f)] private float recycleHandMinimumForward = .4f;
        [Header("Small Recycling Processing")]
        [Tooltip("Small garbage post-feed processing time, including the simultaneous hand release.")]
        [SerializeField, Min(.01f)] private float smallRecycleProcessingDuration = .45f;
        [Tooltip("Small garbage processing screen and gamepad strength, including the inlet confirmation, relative to medium garbage.")]
        [SerializeField, Range(0f, 1f)] private float smallRecycleProcessingFeedbackMultiplier = .6f;
        [Header("Medium Recycling")]
        [SerializeField] private Shader mediumRecycleInletShader;
        [SerializeField, Min(.01f)] private float mediumRecycleClampDuration = .2f;
        [Tooltip("Fraction of the full feed distance reached while aligning, before the first loaded press.")]
        [SerializeField, Range(0f, .25f)] private float mediumRecycleInitialFeedFraction = .12f;
        [SerializeField] private Vector3 mediumRecycleStrokeDurations = new Vector3(.75f, .85f, .95f);
        [SerializeField, Min(.01f)] private float mediumRecycleFinishDuration = .25f;
        [Tooltip("Medium garbage post-feed processing time, including the simultaneous hand release.")]
        [SerializeField, Min(.01f)] private float mediumRecycleProcessingDuration = .95f;
        [SerializeField, Min(0f)] private float mediumRecycleProcessingFadeDuration = .10f;
        [SerializeField, Range(0f, .05f)] private float mediumRecycleProcessingBodyShakeOfBodyDiameter = .01f;
        [SerializeField, Range(0f, .05f)] private float mediumRecycleLockRecoilFraction = .012f;
        [SerializeField, Range(0f, .05f)] private float mediumRecycleHandShakeOfBodyDiameter = .012f;
        [SerializeField, Min(1f)] private float mediumRecycleHandShakeFrequency = 24f;
        [SerializeField, Range(0f, 8f)] private float mediumRecycleHandShakeDegrees = 2.5f;
        [SerializeField, Range(0f, .05f)] private float mediumRecycleGarbageShakeOfBodyDiameter = .03f;
        [SerializeField, Min(1f)] private float mediumRecycleGarbageShakeFrequency = 19f;
        [SerializeField, Range(0f, .08f)] private float mediumRecycleBodyRecoilOfBodyDiameter = .03f;
        [SerializeField, Range(0f, 3f)] private float mediumRecycleBodyRollDegrees = .6f;

        public RobotArmState State { get; private set; }
        public bool IsArmModeActive { get; private set; }
        // Accepted dedicated close command for tutorial observers.
        public bool ManualRetractRequestedThisFrame { get; private set; }
        // Kept for self-righting: input direction remains robot-local, using raw magnitude.
        public Vector2 CurrentTargetLocal { get; private set; }
        public float CurrentInputMagnitude { get; private set; }
        public float VisibleDeployment01 => Mathf.Clamp01(deploymentTime / TotalDeploymentTime);
        public bool IsGripClosed => previousGrab;
        /// <summary>Effective hand-control direction in robot-local space, for the body indicator.</summary>
        public Vector2 VisualControlInput
        {
            get
            {
                if (!IsArmModeActive || !HandsDeployed || State == RobotArmState.Recycling)
                    return Vector2.zero;
                if (normalManualActive)
                    return normalHoldPose ? Vector2.zero
                        : Rotate(normalRateInput, Vector2.SignedAngle(Vector2.up, targetLocal));
                return CurrentInputMagnitude > leftStickDeadZone ? inputLocal : Vector2.zero;
            }
        }
        public bool IsRecycleReady { get; private set; }
        internal bool UseUnscaledHatchTime => inventoryPresentationActive || caseInspecting || CaseUsesClosingCargoTime;
        public bool ShouldOpenBodyHatches => inventoryPresentationActive ? inventoryPresentationOpen
            : CaseSearchActive ? CaseHatchOpen
            : State == RobotArmState.Recycling || (IsArmModeActive && IsRecycleReady);
        public bool IsBlocked { get; private set; }
        public WorldInteraction HeldObject => heldObject;
        internal event System.Action<WorldInteraction> ObjectGrabbed;
        internal bool CanControlArms => initialized && Upright && CanOperate
            && !inventoryPresentationActive && !openingArmPresentation && !StationPlugActive
            && !GoalReprogrammingPlugActive && !CaseSearchActive && State != RobotArmState.Recycling;
        internal bool ClawsCanContactWorld => CanControlArms && HandsReady
            && !IsTumbleArmLayoutActive && !mover.IgnoreCollisionAndTerrain
            && !AnimalGame.MainUI.MainUI.BlocksGameplay
            && !AnimalGame.Tutorial.TutorialTipOverLesson.BlocksGameplayForReading(gameObject);
        /// <summary>Read-only native inlet geometry for optional scene-local teaching cues, in MarkerVisualRoot coordinates.</summary>
        public bool TryGetRecyclingInlet(out Vector2 center, out Vector2 halfExtents)
        {
            center = initialized ? DockLocal : Vector2.zero;
            halfExtents = initialized ? RecycleZoneHalfExtents : Vector2.zero;
            return initialized && marker != null && HasRecyclableHeldObject;
        }
        public Vector2 LeftHandWorld => HandWorld(left);
        public Vector2 RightHandWorld => HandWorld(right);
        public MediumRecycleFrame CurrentMediumRecycleFrame { get; private set; }
        public Vector2 MediumRecycleHandVisualOffset => handShakeOffset;
        public float MediumRecycleHandVisualRollDegrees => handShakeRoll;
        public Vector2 MediumRecycleGarbageVisualOffset => garbageShakeOffset;

        private RobotMover mover;
        private RobotMarkerView marker;
        private RobotTumbleController tumble;
        private PhotoModeController photoMode;
        private RobotCameraShake grabFeedback;
        private MapTestSceneController map;
        private Arm left, right;
        private float diameter, upperLength, lowerLength, handSpacing, armWidth, deploymentTime;
        private float armLength;
        private float recycleTime, stepDelta;
        private bool previousGrab, initialized;
        private bool grabArmSession, armRequiresFreshPress, armToggleActive, previousArmButtonHeld;
        private bool stationGrabRequiresRelease, grabRequiresRelease;
        private Vector2 inputLocal, targetLocal;
        private Vector3 framePosition;
        private Quaternion frameRotation;
        private WorldInteraction heldObject;
        private int heldHands;
        private Vector2 heldOffset;
        private Quaternion heldRotation;
        private Vector3 recycleStart;
        private Vector3 recycleSafePosition;
        private Quaternion recycleSafeRotation;
        private Vector3 recycleStartScale, recyclePosition;
        private Vector2 recycleHandStart;
        private MediumRecycleInletClip mediumRecycleClip;
        private Vector3 mediumRecycleEnd;
        private float mediumRecycleInletY, mediumRecycleClipY;
        private Vector2 handShakeOffset;
        private float handShakeRoll;
        private Vector2 garbageShakeOffset;
        private int mediumRecycleStopsPlayed;
        private bool mediumRecycleActive, mediumRecycleCompletionPlayed, recyclePresentationActive, recycleCompleting;
        private bool recycleKeepArmsOpen;
        private readonly List<WorldInteraction> leftHits = new();
        private readonly List<WorldInteraction> rightHits = new();
        private readonly List<WorldInteraction> heldSolids = new();
        private readonly InteractionPushPlan contactPlan = new();
        public Transform HeldMotionRoot => heldObject != null ? heldObject.MotionRoot : null;
        private bool FollowsHands => heldObject != null && heldObject.Available && heldObject.Owner == this
            && State != RobotArmState.Recycling && mover.GrabMovementMultiplier > 0f
            && !heldObject.TryGetComponent<HeavyGarbagePull>(out _);
        private float TotalDeploymentTime => connectorExtendDuration + extendDuration + handExtendDuration;
        private Vector2 StandbyHandCentre => Vector2.up * armLength * .8f;
        private bool Upright => tumble == null || tumble.State == RobotTumbleState.Upright;
        private bool CanOperate => (photoMode == null || !photoMode.IsActive)
            && (mover.MovementMode == RobotMovementMode.Driven || !Upright);
        private bool HandsDeployed => deploymentTime >= TotalDeploymentTime - .00001f;
        private bool HandsReady => HandsDeployed && IsArmModeActive;
        private bool IsProcessingRecycle => State == RobotArmState.Recycling
            && (CurrentMediumRecycleFrame.Phase == MediumRecyclePhase.Processing
                || CurrentMediumRecycleFrame.Phase == MediumRecyclePhase.Complete);

        private struct Pose
        {
            public float UpperAngle, LowerAngle, UpperLength, LowerLength, Hand;
            // Tumble and inventory layouts move sockets; ordinary poses keep the authored socket.
            public bool HasSocket;
            public float SocketAngle;
            public static Pose Lerp(Pose a, Pose b, float t) => new Pose {
                UpperAngle = Mathf.LerpAngle(a.UpperAngle, b.UpperAngle, t),
                LowerAngle = Mathf.LerpAngle(a.LowerAngle, b.LowerAngle, t),
                UpperLength = Mathf.Lerp(a.UpperLength, b.UpperLength, t),
                LowerLength = Mathf.Lerp(a.LowerLength, b.LowerLength, t),
                Hand = Mathf.Lerp(a.Hand, b.Hand, t),
                HasSocket = a.HasSocket || b.HasSocket,
                SocketAngle = Mathf.Lerp(a.SocketAngle, b.SocketAngle, t) };
        }
        private sealed class Arm
        {
            public float Side;
            public int HandSortingOrder;
            public Vector2 Socket;
            public Pose Pose;
            public Transform Root, Upper, Lower, Hand;
            public SpriteRenderer UpperSprite, LowerSprite, HandSprite;
            public SpriteRenderer LoopSprite;
            public Vector3 UpperScale, LowerScale, LoopScale;
            public Vector3 LoopPosition, LoopAnchor;
            public Quaternion LoopRotation;
            public Sprite OpenHandSprite;
            public float HandBottom;
            public float UpperLength, LowerLength, LowerBaseLength, DeployedLoopScale;
            public RobotHandAnimation Animation;
        }

        private void Awake()
        {
            mover = GetComponent<RobotMover>();
            marker = GetComponent<RobotMarkerView>();
            tumble = GetComponent<RobotTumbleController>();
            photoMode = GetComponent<PhotoModeController>();
        }
        private void Start() { EnsureVisuals(); }

        internal (SpriteRenderer Lower, SpriteRenderer Upper, Vector2 WidthScales, Vector2 Lengths) GetAnchorArtwork()
        {
            if (right == null) EnsureVisuals();
            return (right.LowerSprite, right.UpperSprite,
                new Vector2(Mathf.Abs(right.LowerScale.x), Mathf.Abs(right.UpperScale.x)),
                new Vector2(right.LowerBaseLength, right.UpperLength));
        }

        private void EnsureVisuals()
        {
            if (left != null || marker == null || marker.MarkerVisualRoot == null) return;
            foreach (MapTestSceneController candidate in FindObjectsOfType<MapTestSceneController>())
                if (candidate.gameObject.scene == gameObject.scene) { map = candidate; break; }
            diameter = Mathf.Max(.01f, marker.BodyDiameter);
            handSpacing = diameter * handSpacingOfBodyDiameter;
            armWidth = diameter * collisionWidthOfBodyDiameter;
            left = BindArm("Left Mechanical Arm", -1f);
            right = BindArm("Right Mechanical Arm", 1f);
            var gripSprite = robotHandClosedSprite != null ? robotHandClosedSprite : left.OpenHandSprite;
            // The middle of the grasp in the closed-claw artwork is 72% up the sprite.
            caseJawReach = (gripSprite.rect.height * .72f - gripSprite.pivot.y) * handScale / gripSprite.pixelsPerUnit;
            upperLength = Mathf.Max(left.UpperLength, right.UpperLength);
            lowerLength = Mathf.Max(left.LowerLength, right.LowerLength);
            armLength = Mathf.Max(left.UpperLength + left.LowerLength, right.UpperLength + right.LowerLength);
            targetLocal = StandbyHandCentre;
            initialized = true;
            framePosition = transform.position; frameRotation = transform.rotation;
        }

        private void Update()
        {
            ManualRetractRequestedThisFrame = false;
            deferredStationGrab = false;
            bool armButtonHeld = Input.GetKey(keyboardArmKey) || AdaptiveLegacyGamepadInput.IsLeftStickButtonHeld();
            bool gamepadGrabHeld = AdaptiveLegacyGamepadInput.IsSouthFaceButtonHeld();
            bool keyboardGrabHeld = Input.GetKey(keyboardGrabKey);
            // A held through an insertion sequence belongs to that sequence until released.
            stationGrabRequiresRelease = gamepadGrabHeld
                && (StationPlugActive || GoalReprogrammingPlugActive || stationGrabRequiresRelease);
            grabRequiresRelease = (keyboardGrabHeld || gamepadGrabHeld)
                && (CaseSearchActive || inventoryPresentationActive || grabRequiresRelease);
            if (StationPlugActive || CaseSearchActive || GoalReprogrammingPlugActive)
            {
                previousArmButtonHeld = armButtonHeld;
                armRequiresFreshPress = armButtonHeld;
                return;
            }
            if (openingArmPresentation)
            {
                previousArmButtonHeld = armButtonHeld;
                armRequiresFreshPress = armButtonHeld;
                return;
            }
            if (StepInventoryPresentation(Time.unscaledDeltaTime))
            {
                previousArmButtonHeld = armButtonHeld;
                armRequiresFreshPress = armButtonHeld;
                return;
            }
            if (AnimalGame.MainUI.MainUI.BlocksGameplay
                || AnimalGame.Tutorial.TutorialTipOverLesson.BlocksGameplayForReading(gameObject))
            {
                // Menu presses must not become a new toggle when gameplay resumes.
                previousArmButtonHeld = armButtonHeld;
                armRequiresFreshPress = armButtonHeld;
                ResetNormalArmInput();
                return;
            }
            EnsureVisuals();
            if (!initialized) return;
            bool grab = (keyboardGrabHeld || (gamepadGrabHeld && !stationGrabRequiresRelease))
                && !grabRequiresRelease && !AnimalGame.Tutorial.TutorialContinueInput.BlocksWorldSouth(gameObject.scene);
            // Tower devices claim a fresh A press before it can pick up nearby garbage.
            deferredStationGrab = grab && HandsReady && heldObject == null
                && AdaptiveLegacyGamepadInput.WasSouthFaceButtonPressedThisFrame()
                && (mover.HasTowerSupport || WeatherTower.CanClaimExteriorPlugPress(mover));
            bool retractPressed = Input.GetKeyDown(keyboardRetractKey)
                || AdaptiveLegacyGamepadInput.WasEastFaceButtonPressedThisFrame();
            StepInput(Time.deltaTime, ReadLocalInput(), armButtonHeld, grab, retractPressed);
        }

        // Separate input sampling from simulation so the same transitions can be regression checked.
        private void Step(float deltaTime, Vector2 localInput, bool armButtonHeld, bool grab)
            => StepInput(deltaTime, localInput, armButtonHeld, grab, false);

        private void StepInput(float deltaTime, Vector2 localInput, bool armButtonHeld, bool grab, bool retractPressed)
        {
            ManualRetractRequestedThisFrame = false;
            stepDelta = Mathf.Max(0f, deltaTime);
            IsBlocked = false;
            if (!this || !isActiveAndEnabled) return;
            bool canOperate = CanOperate;
            bool wasRecyclingAtInput = State == RobotArmState.Recycling;
            bool armButtonPressed = armButtonHeld && !previousArmButtonHeld;
            previousArmButtonHeld = armButtonHeld;
            if (!armButtonHeld && !wasRecyclingAtInput) armRequiresFreshPress = false;
            if ((heldObject != null && (!heldObject.Available || heldObject.Owner != this))
                || (grabArmSession && heldObject == null)
                || (State == RobotArmState.Recycling && heldObject == null))
            {
                bool wasRecycling = State == RobotArmState.Recycling;
                ClearHeld();
                if (wasRecycling) FinishArmAction();
            }
            mover.SetGrabResistance(heldObject != null && !IsProcessingRecycle ? heldObject.GrabResistance : 0f);

            if (!canOperate)
            {
                armToggleActive = false;
                armRequiresFreshPress = true;
            }
            else if (retractPressed && (armToggleActive || wasRecyclingAtInput || deploymentTime > .00001f))
            {
                // B only closes an existing deployment. Feeding already committed waste
                // must finish first; its completion then honours this manual close.
                ManualRetractRequestedThisFrame = true;
                armToggleActive = false;
                armRequiresFreshPress = true;
                if (wasRecyclingAtInput) recycleKeepArmsOpen = false;
            }
            else if (armButtonPressed && !armRequiresFreshPress && !wasRecyclingAtInput)
                armToggleActive = !armToggleActive;

            bool armHeld = WantsArmMode(canOperate);
            if (!canOperate) Drop();
            else if (!Upright)
            {
                // Falling releases the grip, while the deployment switch continues to
                // control the independent tumble layout.
                bool keepToggle = armToggleActive;
                Drop();
                if (this && isActiveAndEnabled && CanOperate) armToggleActive = keepToggle;
            }
            else if (State != RobotArmState.Recycling)
            {
                // A release at the visible chest position wins over a simultaneous
                // toggle-off command, aim or body motion.
                if (!grab && HandsDeployed && IsHeldInRecycleZone()) BeginRecycle();
                else if (grabArmSession && !grab) Drop(armHeld);
                else if (!armHeld) Drop();
            }
            if (!this || !isActiveAndEnabled) return;

            armHeld = WantsArmMode(canOperate);
            bool recycling = State == RobotArmState.Recycling;
            IsArmModeActive = armHeld || recycling;
            mover.SetArmInputCaptured(IsArmModeActive && !IsProcessingRecycle);
            inputLocal = armHeld && !recycling ? Vector2.ClampMagnitude(localInput, 1f) : Vector2.zero;
            CurrentInputMagnitude = inputLocal.magnitude;
            CurrentTargetLocal = inputLocal;
            PrepareTumbleArmLayout(armHeld);
            if (!recycling)
            {
                if (!armHeld)
                {
                    State = deploymentTime > 0f ? RobotArmState.Retracting : RobotArmState.Retracted;
                }
                else if (!HandsDeployed) State = RobotArmState.Extending;
                else UpdateDockState();
            }

            PrepareNormalArmInput(armHeld);
            if (State != RobotArmState.Recycling)
            {
                UpdateTarget();
                AdvanceArms(armHeld);
                CompleteNormalArmMotion();
                TurnBodyForLocalInput(NormalHandCentre);
            }
            FollowHeldObject();
            UpdateReady();
            if (State == RobotArmState.Recycling) UpdateRecycle();
            else if (armHeld && Upright && HandsReady && !IsTumbleArmLayoutActive)
            {
                if (!grab && heldObject != null)
                {
                    if (IsRecycleReady) BeginRecycle(); else Drop(armHeld);
                }
                else if (grab && heldObject == null && !deferredStationGrab) TryGrab();
            }
            // A recycle callback may disable this component; do not restore its controls or visuals afterwards.
            if (!this || !isActiveAndEnabled) return;
            // Do not overwrite PlayRecycle with a release clip on the same A-release frame.
            if (State != RobotArmState.Recycling)
                SetHandGrip(HandsReady && Upright && !IsTumbleArmLayoutActive && grab && !deferredStationGrab);
            ApplyVisuals(left); ApplyVisuals(right);
            framePosition = transform.position; frameRotation = transform.rotation;
            // A release ends the old hold, but a button already released is ready for a
            // genuinely new press. Presses during recycling are deliberately not queued.
            if (!armButtonHeld && State != RobotArmState.Recycling) armRequiresFreshPress = false;
        }

        private bool WantsArmMode(bool canOperate) => canOperate && armToggleActive;

        internal bool UsesActiveGrabKey(KeyCode key) => keyboardGrabKey == key
            && (armToggleActive || deploymentTime > 0f || heldObject != null || State == RobotArmState.Recycling);

        private void EndGrabArmSession()
        {
            grabArmSession = false;
            armToggleActive = false;
            armRequiresFreshPress = true;
            ResetNormalArmInput();
            inputLocal = Vector2.zero; CurrentInputMagnitude = 0f; CurrentTargetLocal = Vector2.zero;
            IsArmModeActive = false;
            mover?.SetArmInputCaptured(false);
            if (State != RobotArmState.Recycling)
                State = deploymentTime > 0f ? RobotArmState.Retracting : RobotArmState.Retracted;
        }

        private void LateUpdate()
        {
            bool tryDeferredGrab = deferredStationGrab;
            deferredStationGrab = false;
            if (!initialized || openingArmPresentation) return;
            if (GoalReprogrammingPlugActive)
            {
                StepGoalReprogrammingPlug(Time.deltaTime);
                return;
            }
            if (CaseSearchActive)
            {
                StepCaseSearch(CaseUsesClosingCargoTime ? Time.unscaledDeltaTime : Time.deltaTime);
                return;
            }
            if (StationPlugActive)
            {
                // RobotMover and marker bobbing have now applied the frame's world pose.
                StepStationPlug(Time.deltaTime);
                return;
            }
            // RobotMover runs after this controller. Check its translation AND rotation before rendering.
            if (Upright && deploymentTime > 0f && !IsProcessingRecycle &&
                (transform.position != framePosition || Quaternion.Angle(transform.rotation, frameRotation) > .00001f))
                ConstrainBodyPose(framePosition, frameRotation, transform.position, transform.rotation);
            if (State == RobotArmState.Recycling && heldObject != null)
            {
                if (recyclePresentationActive)
                    SetHeldRootPose(marker.MarkerVisualRoot.TransformPoint(recyclePosition),
                        transform.rotation * heldRotation);
                else SetHeldRootPosition(marker.MarkerVisualRoot.TransformPoint(recyclePosition));
                if (recyclePresentationActive)
                {
                    mediumRecycleClip?.SetVisualOffset(marker.MarkerVisualRoot, garbageShakeOffset);
                    mediumRecycleClip?.Update(marker.MarkerVisualRoot, mediumRecycleClipY);
                }
            }
            FollowHeldObject();
            if (tryDeferredGrab && Time.timeScale > 0f && !AnimalGame.MainUI.MainUI.BlocksGameplay
                && CanOperate && Upright && HandsReady
                && State != RobotArmState.Recycling && !IsTumbleArmLayoutActive && heldObject == null)
            {
                SetHandGrip(true);
                TryGrab();
                if (!this || !isActiveAndEnabled) return;
            }
            UpdateReady();
        }

        private Vector2 ReadLocalInput()
        {
            Vector2 keyboard = new Vector2((Input.GetKey(KeyCode.L) ? 1f : 0f) - (Input.GetKey(KeyCode.J) ? 1f : 0f),
                (Input.GetKey(KeyCode.I) ? 1f : 0f) - (Input.GetKey(KeyCode.K) ? 1f : 0f));
            keyboard = Vector2.ClampMagnitude(keyboard, 1f);
            Vector2 stick = AdaptiveLegacyGamepadInput.ReadRawLeftStick();
            return keyboard.sqrMagnitude >= stick.sqrMagnitude ? keyboard : stick;
        }
        // Kept as the deployment state transition for both layouts. Ordinary input no
        // longer enters automatic docking when the stick returns to its inner circle.
        private void UpdateDockState() => State = RobotArmState.OuterOperating;
        private Vector2 DockLocal => armLength * (heldObject != null && heldObject.Size == RecyclableSize.Medium
            ? mediumDockPosition : smallDockPosition);
        private void UpdateTarget()
        {
            if (IsTumbleArmLayoutActive) { UpdateTumbleArmTarget(); return; }
            if (heldObject != null && heldObject.TryGetComponent(out HeavyGarbagePull pull))
            {
                if (pull.HasGripAnchor || pull.IsReturningGrip)
                    targetLocal = marker.MarkerVisualRoot.InverseTransformPoint(pull.GripAnchorWorld);
                return;
            }
            UpdateNormalArmTarget(NormalHandCentre);
        }
        private Vector2 GripOffset(Arm arm, bool caseGrip) => caseGrip
            ? CaseGripOffset(arm) : Vector2.right * (arm.Side * handSpacing * .5f);

        private bool CommonTargetReachable(Vector2 target, bool caseGrip = false)
        {
            float jaw = caseGrip ? caseJawReach : 0f;
            if (caseGrip && caseEdgeGripCentre.HasValue)
                return TargetReachable(caseArm, target + CaseGripOffset(caseArm) - caseArm.Socket, jaw);
            return TargetReachable(left, target + GripOffset(left, caseGrip) - left.Socket, jaw)
                && TargetReachable(right, target + GripOffset(right, caseGrip) - right.Socket, jaw);
        }
        private bool TargetReachable(Arm arm, Vector2 delta, float jaw)
        {
            float minimum = Mathf.Abs(arm.UpperLength + jaw - arm.LowerLength) + .00002f;
            float maximum = arm.UpperLength + jaw + arm.LowerLength - armLength * .005f;
            return delta.sqrMagnitude >= minimum * minimum && delta.sqrMagnitude <= maximum * maximum;
        }
        private float MaximumCommonReach()
        {
            return Mathf.Min(ForwardReach(left), ForwardReach(right));
        }
        private float ForwardReach(Arm arm)
        {
            float lateral = arm.Socket.x - arm.Side * handSpacing * .5f;
            float reach = arm.UpperLength + arm.LowerLength - armLength * .005f;
            return Mathf.Sqrt(Mathf.Max(0f, reach * reach - lateral * lateral));
        }

        private void AdvanceArms(bool extending)
        {
            // Keep the last joint angles as the starting pose for the next deployment.
            if (!extending && deploymentTime == 0f) return;
            if (IsTumbleArmLayoutActive) { AdvanceTumbleArms(extending); return; }
            if (normalManualActive && normalHoldPose) return;
            float next = extending ? Mathf.Min(TotalDeploymentTime, deploymentTime + stepDelta)
                : Mathf.Max(0f, deploymentTime - stepDelta * TotalDeploymentTime / retractDuration);
            Pose lp = DesiredPose(left, next), rp = DesiredPose(right, next);
            if (FollowsHands) deploymentTime = Mathf.Lerp(deploymentTime, next, ConstrainHeldArmMotion(lp, rp));
            else
            {
                left.Pose = lp;
                right.Pose = rp;
                deploymentTime = next;
            }
            if (extending && HandsReady && State == RobotArmState.Extending) UpdateDockState();
            if (!extending && deploymentTime <= .00001f) State = RobotArmState.Retracted;
        }

        private float ConstrainHeldArmMotion(Pose lp, Pose rp)
        {
            Pose oldL = left.Pose, oldR = right.Pose;
            int steps = Mathf.Max(MotionSteps(oldL, lp, oldR, rp),
                Mathf.CeilToInt((PoseTravel(oldL, lp) + PoseTravel(oldR, rp)) / .005f));
            steps = Mathf.Clamp(steps, 1, 4096);
            float accepted = 0f;
            for (int i = 1; i <= steps; i++)
            {
                float t = accepted + 1f / steps;
                Pose nextL = Pose.Lerp(oldL, lp, t), nextR = Pose.Lerp(oldR, rp, t);
                BuildHeldArmPlan(nextL, nextR);
                bool legal = contactPlan.Evaluate();
                float multiplier = contactPlan.SpeedMultiplier;
                if (multiplier < 1f)
                {
                    t = accepted + multiplier / steps;
                    nextL = Pose.Lerp(oldL, lp, t); nextR = Pose.Lerp(oldR, rp, t);
                    BuildHeldArmPlan(nextL, nextR);
                    legal = contactPlan.Evaluate();
                }
                if (!legal || multiplier <= 0f || !contactPlan.Commit()) { IsBlocked = true; break; }
                left.Pose = nextL; right.Pose = nextR; accepted = t;
                FollowHeldObject();
            }
            return accepted;
        }
        private Pose DesiredPose(Arm arm, float progress)
            => DesiredPose(arm, progress, targetLocal);

        private Pose DesiredPose(Arm arm, float progress, Vector2 handCentre)
        {
            Pose pose = DeploymentPose(arm, progress, handCentre);
            // Recycling supplies an animation target, while normal rate input has already
            // limited the hand-centre velocity. Neither should acquire a second joint-rate lag.
            bool heavyGrip = heldObject != null && heldObject.TryGetComponent<HeavyGarbagePull>(out _);
            float delta = State == RobotArmState.Recycling || normalManualActive ? 360f
                : heavyGrip ? maximumAimSpeedDegreesPerSecond * stepDelta
                : maximumAimSpeedDegreesPerSecond * stepDelta * mover.GrabMovementMultiplier;
            pose.UpperAngle = Mathf.MoveTowardsAngle(arm.Pose.UpperAngle, pose.UpperAngle, delta);
            pose.LowerAngle = Mathf.MoveTowardsAngle(arm.Pose.LowerAngle, pose.LowerAngle, delta);
            return pose;
        }

        private Pose DeploymentPose(Arm arm, float progress, Vector2 handCentre)
        {
            Vector2 desired = handCentre + Vector2.right * arm.Side * handSpacing * .5f;
            float lowerGrowth = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress / connectorExtendDuration));
            float upperGrowth = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((progress - connectorExtendDuration) / extendDuration));
            // Lower Arm is the body-side segment; Upper Arm carries the hand.
            // Aim the full-size chain, then grow each segment from its attachment point.
            SolveIK(desired - arm.Socket, arm.LowerLength, arm.UpperLength, arm.Side, out float lower, out float upper);
            return new Pose {
                UpperAngle = upper,
                LowerAngle = lower,
                UpperLength = arm.UpperLength * upperGrowth,
                LowerLength = arm.LowerLength * lowerGrowth,
                Hand = Mathf.Clamp01((progress - connectorExtendDuration - extendDuration) / handExtendDuration) };
        }
        public static void SolveIK(Vector2 target, float upper, float lower, float side, out float upperAngle, out float lowerAngle)
        {
            upper = Mathf.Max(.0001f, upper); lower = Mathf.Max(.0001f, lower);
            float distance = Mathf.Clamp(target.magnitude, Mathf.Abs(upper - lower) + .00001f, upper + lower - .00001f);
            Vector2 direction = target.sqrMagnitude > 1e-10f ? target.normalized : Vector2.up;
            float cosine = Mathf.Clamp((upper * upper + distance * distance - lower * lower) / (2f * upper * distance), -1f, 1f);
            upperAngle = Vector2.SignedAngle(Vector2.up, direction) + Mathf.Acos(cosine) * Mathf.Rad2Deg * -side;
            Vector2 elbow = Direction(upperAngle) * upper;
            lowerAngle = Vector2.SignedAngle(Vector2.up, direction * distance - elbow);
        }
        private int MotionSteps(Pose a, Pose b, Pose c, Pose d)
        {
            float travel = Mathf.Max(PoseTravel(a, b), PoseTravel(c, d));
            return Mathf.Max(1, Mathf.CeilToInt(travel / Mathf.Max(.0001f, armWidth * .2f)));
        }
        private float PoseTravel(Pose a, Pose b) =>
            Mathf.Abs(Mathf.DeltaAngle(a.UpperAngle, b.UpperAngle)) * Mathf.Deg2Rad * upperLength
            + Mathf.Abs(Mathf.DeltaAngle(a.LowerAngle, b.LowerAngle)) * Mathf.Deg2Rad * lowerLength
            + Mathf.Abs(a.UpperLength - b.UpperLength) + Mathf.Abs(a.LowerLength - b.LowerLength)
            + (a.HasSocket || b.HasSocket ? Mathf.Abs(b.SocketAngle - a.SocketAngle) * Mathf.Deg2Rad
                * Mathf.Max(left.Socket.magnitude, right.Socket.magnitude) : 0f);
#if UNITY_EDITOR
        // Geometry for editor checks. World motion uses the body and the held item.
        private InteractionShape SegmentShape(Arm arm, Pose pose, int segment)
        {
            Vector2 socket = SocketAt(arm, pose);
            Vector2 elbow = socket + Direction(pose.LowerAngle) * pose.LowerLength;
            Vector2 a = segment == 0 ? socket : elbow;
            Vector2 b = segment == 0 ? elbow : elbow + Direction(pose.UpperAngle) * pose.UpperLength;
            float growth = segment == 0 ? pose.LowerLength / arm.LowerLength : pose.UpperLength / arm.UpperLength;
            Vector2 normal = new Vector2(-(b - a).y, (b - a).x).normalized * armWidth * growth * .5f;
            Transform frame = marker.MarkerVisualRoot;
            return new InteractionShape { IsBox = true,
                A = InteractionShape.ToQuery(frame.TransformPoint(a - normal), map),
                B = InteractionShape.ToQuery(frame.TransformPoint(b - normal), map),
                C = InteractionShape.ToQuery(frame.TransformPoint(b + normal), map),
                D = InteractionShape.ToQuery(frame.TransformPoint(a + normal), map) };
        }
#endif
        private void ConstrainBodyPose(Vector3 start, Quaternion rotation, Vector3 end, Quaternion endRotation)
        {
            if (mover.IsSpiderAnchored) return;
            if (!initialized || deploymentTime <= 0f) { mover.ConstrainCollisionPose(end, endRotation); return; }
            float scale = Mathf.Max(.0001f, marker.MarkerVisualRoot.lossyScale.x);
            float distance = Vector3.Distance(start, end) / scale
                + Quaternion.Angle(rotation, endRotation) * Mathf.Deg2Rad * (diameter + upperLength + lowerLength);
            // A held prop can extend far beyond the hands. Its radius participates in
            // the angular subdivision, independently of the arm's visual width.
            float heldRadius = mover.BodyRadiusInQuery(map) + mover.ColliderCenter.magnitude;
            if (FollowsHands)
            {
                HeldMotionRoot.GetComponentsInChildren(false, heldSolids);
                foreach (WorldInteraction part in heldSolids)
                {
                    if (!part.Available || (part.Kind & InteractionPushPlan.Solids) == 0) continue;
                    InteractionShape shape = part.GetShape(map);
                    Vector2 pivot = InteractionShape.ToQuery(start, map);
                    for (int j = 0; j < (shape.IsBox ? 4 : 2); j++)
                        heldRadius = Mathf.Max(heldRadius, Vector2.Distance(shape.Vertex(j), pivot) + shape.Radius);
                }
            }
            int steps = Mathf.Clamp(Mathf.CeilToInt((distance + Quaternion.Angle(rotation, endRotation)
                * Mathf.Deg2Rad * heldRadius) / .005f), 1, 8192);
            transform.SetPositionAndRotation(start, rotation);
            float accepted = 0f;
            for (int i = 1; i <= steps; i++)
            {
                float t = accepted + 1f / steps;
                Vector3 position = Vector3.Lerp(start, end, t);
                Quaternion heading = Quaternion.Slerp(rotation, endRotation, t);
                BuildBodyPlan(position, heading);
                bool legal = contactPlan.Evaluate();
                float multiplier = contactPlan.SpeedMultiplier;
                if (multiplier < 1f)
                {
                    t = accepted + multiplier / steps;
                    position = Vector3.Lerp(start, end, t); heading = Quaternion.Slerp(rotation, endRotation, t);
                    BuildBodyPlan(position, heading); legal = contactPlan.Evaluate();
                }
                if (!legal || multiplier <= 0f || (!position.Equals(transform.position) && !mover.CanEnterLoadedTerrain(position))
                    || !contactPlan.Commit()) { IsBlocked = true; break; }
                transform.SetPositionAndRotation(position, heading);
                FollowHeldObject(); accepted = t;
            }
            ConfirmBodyMotion();
        }

        public void ConstrainBodyRotation(Quaternion rotation) =>
            ConstrainBodyPose(transform.position, transform.rotation, transform.position, rotation);

        public void ConfirmBodyMotion()
        {
            FollowHeldObject();
            framePosition = transform.position; frameRotation = transform.rotation;
        }

        public void ReportBodyBlocked() => IsBlocked = true;

        private Matrix4x4 FrameAt(Vector3 position, Quaternion rotation) =>
            Matrix4x4.TRS(position, rotation, Vector3.one)
            * Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one).inverse
            * marker.MarkerVisualRoot.localToWorldMatrix;

        private Vector3 HeldPosition(Pose lp, Pose rp, Matrix4x4 frame, Vector2 offset)
        {
            Vector2 l = HandPoint(left, lp), r = HandPoint(right, rp);
            Vector2 anchor = heldHands == 3 ? (l + r) * .5f : heldHands == 1 ? l : r;
            Vector3 position = frame.MultiplyPoint3x4(anchor + offset);
            position.z = HeldMotionRoot.position.z;
            return position;
        }
        private static Vector2 HandPoint(Arm arm, Pose pose) => SocketAt(arm, pose)
            + Direction(pose.UpperAngle) * pose.UpperLength + Direction(pose.LowerAngle) * pose.LowerLength;

        private void AddHeldMotion(InteractionPushPlan plan, Pose lp, Pose rp, Matrix4x4 frame,
            Quaternion heading, Vector2 offset)
        {
            if (!FollowsHands) return;
            Transform root = HeldMotionRoot;
            Matrix4x4 delta = Matrix4x4.TRS(HeldPosition(lp, rp, frame, offset), heading * heldRotation, Vector3.one)
                * Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse;
            root.GetComponentsInChildren(false, heldSolids);
            foreach (WorldInteraction part in heldSolids)
                if (part.Available && (part.Kind & InteractionPushPlan.Solids) != 0)
                    plan.Add(part.GetShape(map), part.GetShapeAfterMotion(delta, map), true);
        }

        private void BuildHeldArmPlan(Pose lp, Pose rp)
        {
            contactPlan.Begin(map, gameObject.scene, transform, HeldMotionRoot, mover.TowerCollisionRoot);
            mover.AppendBodyShape(contactPlan, transform.position, transform.position, map);
            AddHeldMotion(contactPlan, lp, rp, marker.MarkerVisualRoot.localToWorldMatrix, transform.rotation, heldOffset);
        }

        private void BuildBodyPlan(Vector3 position, Quaternion rotation)
        {
            contactPlan.Begin(map, gameObject.scene, transform, HeldMotionRoot, mover.TowerCollisionRoot);
            mover.AppendBodyShape(contactPlan, transform.position, position, rotation, map);
            AppendBodyMotion(contactPlan, position, rotation);
        }

        // Called by RobotMover BEFORE its terrain/contact bookkeeping is committed.
        public void AppendBodyMotion(InteractionPushPlan plan, Vector3 position, Quaternion rotation)
        {
            // Fully ingested waste leaves only the physical body constraining driving.
            if (!initialized || !Upright || !FollowsHands) return;
            AddHeldMotion(plan, left.Pose, right.Pose, FrameAt(position, rotation), rotation, heldOffset);
        }

        // Use the same two hand contacts and tie-break as TryGrab. A single contact
        // only matters when neither hand could already grab another object.
        internal WorldInteraction FindGrip(out int mask, out int missingHand)
        {
            QueryHand(left, leftHits); QueryHand(right, rightHits);
            mask = missingHand = 0;
            WorldInteraction best = null;
            float bestDistance = float.PositiveInfinity;
            for (int pass = 0; pass < 2; pass++)
            {
                List<WorldInteraction> hits = pass == 0 ? leftHits : rightHits;
                foreach (WorldInteraction item in hits)
                {
                    if (item.Owner != null) continue;
                    int hands = (leftHits.Contains(item) ? 1 : 0) | (rightHits.Contains(item) ? 2 : 0);
                    if (item.RequiredHands == 2 && hands != 3)
                    {
                        if (missingHand == 0) missingHand = hands == 1 ? 2 : 1;
                        continue;
                    }
                    if (item.RequiredHands == 1) hands = (hands & 1) != 0 ? 1 : 2;
                    Vector2 anchor = hands == 3 ? (HandWorld(left) + HandWorld(right)) * .5f
                        : HandWorld(hands == 1 ? left : right);
                    float distance = ((Vector2)item.transform.position - anchor).sqrMagnitude;
                    if (distance < bestDistance || (Mathf.Approximately(distance, bestDistance)
                        && best != null && item.GetInstanceID() < best.GetInstanceID()))
                    { best = item; mask = hands; bestDistance = distance; }
                }
            }
            if (best != null) missingHand = 0;
            return best;
        }

        internal WorldInteraction WasteInFront()
        {
            float reach = MaximumCommonReach();
            float near = diameter * .5f;
            var area = InteractionShape.Box(marker.MarkerVisualRoot, Vector2.up * ((near + reach) * .5f),
                new Vector2(handSpacing + diameter, reach - near), map);
            if (!WorldInteractionQuery.Query(area, WorldInteractionKind.Grabbable, map,
                    gameObject.scene, leftHits, transform, restrictTo: mover.TowerCollisionRoot)) return null;

            Vector2 origin = InteractionShape.ToQuery(transform.position, map);
            WorldInteraction best = null;
            float nearest = float.PositiveInfinity;
            foreach (var item in leftHits)
            {
                if (item.Owner != null || !item.TryGetComponent<GarbageItem>(out _)
                    || (!item.Recyclable && !item.TryGetComponent<HeavyGarbagePull>(out _))) continue;
                Vector2 center = item.GetShape(map).Center;
                float distance = (center - origin).sqrMagnitude;
                if (distance >= nearest || WorldInteractionQuery.Query(InteractionShape.Capsule(origin, center, 0f),
                        WorldInteractionKind.Collision | WorldInteractionKind.SightBlocking, map, gameObject.scene,
                        ignore: transform, ignoreHeld: item.MotionRoot, restrictTo: mover.TowerCollisionRoot)) continue;
                best = item;
                nearest = distance;
            }
            return best;
        }

        private void TryGrab()
        {
            WorldInteraction best = FindGrip(out int mask, out _);
            if (best == null || !best.TryGrab(this)) return;
            if (!this || !isActiveAndEnabled || best == null || !best.Available || best.Owner != this)
            {
                if (best != null) best.Release(this);
                return;
            }
            heldObject = best; heldHands = mask;
            grabArmSession = true;
            mover.SetGrabResistance(best.GrabResistance);
            heldOffset = marker.MarkerVisualRoot.InverseTransformVector(HeldMotionRoot.position - (Vector3)HeldAnchor());
            heldRotation = Quaternion.Inverse(transform.rotation) * HeldMotionRoot.rotation;
            SetHandGrip(true);
            PlayGarbageGrabFeedback(best);
            ObjectGrabbed?.Invoke(best);
        }
        private void PlayGarbageGrabFeedback(WorldInteraction item)
        {
            // The garbage marker also covers the fixed, non-recyclable large obstacle.
            // Automatic fragment handoffs use TryReplaceHeldObject and do not play another grip.
            if (!item.TryGetComponent<GarbageItem>(out _)) return;
            if (grabFeedback == null || !grabFeedback.isActiveAndEnabled || !grabFeedback.FollowsRobot(mover))
            {
                grabFeedback = null;
                Camera main = Camera.main;
                RobotCameraShake candidate = main != null ? main.GetComponent<RobotCameraShake>() : null;
                if (candidate != null && candidate.isActiveAndEnabled && candidate.FollowsRobot(mover))
                    grabFeedback = candidate;
                else
                    foreach (RobotCameraShake shake in FindObjectsByType<RobotCameraShake>(FindObjectsSortMode.None))
                        if (shake.isActiveAndEnabled && shake.FollowsRobot(mover))
                        { grabFeedback = shake; break; }
            }
            if (grabFeedback != null)
                grabFeedback.PlayGarbageGrabFeedback(item.Size, (Vector2)(item.transform.position - transform.position));
        }
        private void QueryHand(Arm arm, List<WorldInteraction> results)
        {
            Vector2 point = InteractionShape.ToQuery(HandWorld(arm), map);
            WorldInteractionQuery.Query(InteractionShape.Capsule(point, point, 0f), WorldInteractionKind.Grabbable,
                map, gameObject.scene, results, transform, restrictTo: mover.TowerCollisionRoot);
        }

        internal void QueryClawContacts(bool leftHand, List<WorldInteraction> results)
        {
            Arm arm = leftHand ? left : right;
            // Keep the same contact footprint through the closing animation.
            Bounds bounds = arm.OpenHandSprite.bounds;
            InteractionShape shape = InteractionShape.Box(arm.Hand, bounds.center, bounds.size, map);
            WorldInteractionQuery.Query(shape, WorldInteractionKind.Collision | WorldInteractionKind.BodyCollision
                | WorldInteractionKind.Climbable | WorldInteractionKind.Grabbable,
                map, gameObject.scene, results, transform, restrictTo: mover.TowerCollisionRoot);
        }
        private Vector2 AnchorOffset() => heldHands == 3 ? Vector2.zero
            : Vector2.right * (heldHands == 1 ? -1f : 1f) * handSpacing * .5f;
        private Vector2 HeldAnchor() => heldHands == 3 ? (HandWorld(left) + HandWorld(right)) * .5f
            : HandWorld(heldHands == 1 ? left : right);
        private void FollowHeldObject()
        {
            if (!FollowsHands) return;
            Vector3 position = (Vector3)HeldAnchor() + marker.MarkerVisualRoot.TransformVector(heldOffset);
            position.z = HeldMotionRoot.position.z;
            HeldMotionRoot.SetPositionAndRotation(position, transform.rotation * heldRotation);
            WorldInteraction.MarkHierarchySpatialDirty(HeldMotionRoot);
        }

        public bool TryReplaceHeldObject(WorldInteraction oldItem, WorldInteraction replacement)
        {
            if (State == RobotArmState.Recycling || oldItem == null || replacement == null || heldObject != oldItem
                || oldItem.Owner != this || (replacement.RequiredHands == 2 && heldHands != 3)
                || !replacement.TryGrab(this)) return false;
            // OnGrabbed may disable the controller or invalidate either side of the handoff.
            // Never restore a grip/session after its cleanup has already run.
            if (!this || !isActiveAndEnabled || replacement == null || !replacement.Available
                || replacement.Owner != this || oldItem == null || heldObject != oldItem || oldItem.Owner != this)
            {
                if (replacement != null) replacement.Release(this);
                return false;
            }
            if (replacement.RequiredHands == 1 && heldHands == 3)
            {
                float leftDistance = ((Vector2)replacement.transform.position - HandWorld(left)).sqrMagnitude;
                float rightDistance = ((Vector2)replacement.transform.position - HandWorld(right)).sqrMagnitude;
                heldHands = leftDistance <= rightDistance ? 1 : 2;
            }
            heldObject = replacement;
            heldOffset = marker.MarkerVisualRoot.InverseTransformVector(
                HeldMotionRoot.position - (Vector3)HeldAnchor());
            heldRotation = Quaternion.Inverse(transform.rotation) * HeldMotionRoot.rotation;
            IsRecycleReady = false;
            mover.SetGrabResistance(replacement.GrabResistance);
            oldItem.Release(this);
            return true;
        }

        public bool ReleaseHeldObject(WorldInteraction expected)
        {
            if (expected == null || heldObject != expected) return false;
            Drop();
            return true;
        }
        internal bool HasRecyclableHeldObject => heldObject != null && heldObject.Available && heldObject.Owner == this
            && heldObject.Recyclable && heldObject.Size != RecyclableSize.Big
            && !heldObject.TryGetComponent<HeavyGarbagePull>(out _);
        private Vector2 RecycleZoneHalfExtents
        {
            get
            {
                float width = diameter * Mathf.Max(.01f, recycleZoneHalfWidthOfBodyDiameter);
                if (heldObject != null && heldObject.Size == RecyclableSize.Small)
                    width = Mathf.Max(width, handSpacing * .5f
                        + diameter * Mathf.Clamp(smallRecycleSideToleranceOfBodyDiameter, 0f, .5f));
                return new Vector2(width, diameter * Mathf.Max(.01f, recycleZoneHalfDepthOfBodyDiameter));
            }
        }
        private void UpdateReady()
        {
            IsRecycleReady = State != RobotArmState.Recycling && CanOperate && Upright && HandsReady
                && IsHeldInRecycleZone();
        }
        private bool IsHeldInRecycleZone()
        {
            if (!HasRecyclableHeldObject) return false;
            Vector2 position = marker.MarkerVisualRoot.InverseTransformPoint(heldObject.transform.position);
            Vector2 offset = position - DockLocal;
            if (heldObject.Size == RecyclableSize.Medium)
            {
                float innerLimit = -diameter * Mathf.Max(0f, mediumRecycleInnerToleranceOfBodyDiameter);
                if (position.y < innerLimit - diameter * .00001f) return false;
                // Retain the forward ellipse while filling its inward side with a constant-width channel.
                // Moving waste closer to the body must not remove its recycling eligibility.
                offset.y = Mathf.Max(0f, offset.y);
            }
            else
            {
                if (position.y <= 0f) return false;
                // A single hand naturally sits at either side of the chest. Once waste
                // reaches the inlet, pulling closer must not leave a narrowing ellipse.
                offset.y = Mathf.Max(0f, offset.y);
            }
            Vector2 halfExtents = RecycleZoneHalfExtents;
            Vector2 normalized = new Vector2(offset.x / halfExtents.x, offset.y / halfExtents.y);
            return normalized.sqrMagnitude <= 1.00001f;
        }
        private void BeginRecycle()
        {
            bool keepArmsOpen = armToggleActive;
            if (!heldObject.CanRecycleIntoCargo)
            {
                Drop(keepArmsOpen);
                return;
            }
            EndGrabArmSession();
            // Finish the grip without discarding the player's deployment switch.
            // A simultaneous L3 close still takes effect after the full recycle animation.
            recycleKeepArmsOpen = keepArmsOpen;
            State = RobotArmState.Recycling; recycleTime = 0f;
            recycleSafePosition = HeldMotionRoot.position; recycleSafeRotation = HeldMotionRoot.rotation;
            recycleStart = marker.MarkerVisualRoot.InverseTransformPoint(HeldMotionRoot.position);
            recyclePosition = recycleStart;
            recycleStartScale = HeldMotionRoot.localScale;
            recycleHandStart = (HandLocal(left) + HandLocal(right)) * .5f;
            bool medium = heldObject.Size == RecyclableSize.Medium;
            SetHandGrip(medium);
            recyclePresentationActive = true;
            mediumRecycleActive = medium;
            mediumRecycleStopsPlayed = 0;
            mediumRecycleCompletionPlayed = false;
            garbageShakeOffset = Vector2.zero;
            mediumRecycleInletY = marker.VisualBodyDiameter * .5f;
            mediumRecycleClipY = mediumRecycleInletY;
            mediumRecycleClip = new MediumRecycleInletClip(heldObject, mediumRecycleInletShader);
            if (!mediumRecycleClip.Begin(marker.MarkerVisualRoot, mediumRecycleInletY))
            {
                Drop();
                return;
            }
            float trailingExtent = Mathf.Max(diameter * .01f,
                mediumRecycleClip.MaximumLocalY(marker.MarkerVisualRoot) - recycleStart.y);
            // Leave the complete sprite/icon inside throughout the shared body vibration.
            float insideY = mediumRecycleInletY - trailingExtent - diameter * .06f;
            mediumRecycleEnd = new Vector3(0f, medium ? insideY : Mathf.Min(0f, insideY), recycleStart.z);
            CurrentMediumRecycleFrame = default;
            if (medium)
            {
                CurrentMediumRecycleFrame = MediumRecycleMotion.Sample(0f, mediumRecycleClampDuration,
                    mediumRecycleStrokeDurations, mediumRecycleFinishDuration, mediumRecycleLockRecoilFraction,
                    mediumRecycleProcessingDuration, mediumRecycleProcessingFadeDuration);
            }
            ResolveRecycleFeedback();
            left.Animation?.PlayRecycle(); right.Animation?.PlayRecycle();
            IsRecycleReady = false;
            IsArmModeActive = true;
            mover.SetArmInputCaptured(true);
            inputLocal = Vector2.zero; CurrentInputMagnitude = 0f; CurrentTargetLocal = Vector2.zero;
        }
        private void UpdateRecycle()
        {
            if (heldObject == null) { ClearHeld(); FinishArmAction(); return; }
            recycleTime += stepDelta;
            bool medium = mediumRecycleActive;
            float duration = medium ? MediumRecycleMotion.Duration(mediumRecycleClampDuration,
                mediumRecycleStrokeDurations, mediumRecycleFinishDuration, mediumRecycleProcessingDuration)
                : recycleDuration + MediumRecycleMotion.ProcessingDuration(mediumRecycleFinishDuration, smallRecycleProcessingDuration);
            float t;
            if (medium)
            {
                CurrentMediumRecycleFrame = MediumRecycleMotion.Sample(recycleTime, mediumRecycleClampDuration,
                    mediumRecycleStrokeDurations, mediumRecycleFinishDuration, mediumRecycleLockRecoilFraction,
                    mediumRecycleProcessingDuration, mediumRecycleProcessingFadeDuration);
                float initialFeed = Mathf.Clamp(mediumRecycleInitialFeedFraction, 0f, .25f);
                float alignment = Mathf.SmoothStep(0f, 1f,
                    Mathf.Clamp01(recycleTime / Mathf.Max(.01f, mediumRecycleClampDuration)));
                float alignedFeed = initialFeed * alignment;
                t = Mathf.Lerp(alignedFeed, 1f, CurrentMediumRecycleFrame.Progress);
                HeldMotionRoot.localScale = recycleStartScale;
            }
            else t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(recycleTime / recycleDuration));
            Vector3 inlet = mediumRecycleEnd;
            recyclePosition = Vector3.Lerp(recycleStart, inlet, t);
            if (medium)
                recyclePosition.x = Mathf.Lerp(recycleStart.x, 0f,
                    Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(recycleTime / Mathf.Max(.01f, mediumRecycleClampDuration))));
            SetHeldRootPose(marker.MarkerVisualRoot.TransformPoint(recyclePosition),
                transform.rotation * heldRotation);

            // Preserve the original grip offset, then stop both hands at the inward limit.
            if (medium)
            {
                Vector2 handTravel = (Vector2)(recyclePosition - recycleStart);
                float minimumHandY = Mathf.Min(recycleHandStart.y, armLength * recycleHandMinimumForward);
                targetLocal = recycleHandStart + handTravel;
                targetLocal.y = Mathf.Max(minimumHandY, targetLocal.y);
                targetLocal.y += diameter * .12f * CurrentMediumRecycleFrame.HandRelease01;
                UpdateMediumRecyclePresentation();
                SetHandGrip(CurrentMediumRecycleFrame.Phase != MediumRecyclePhase.Finish
                    && CurrentMediumRecycleFrame.Phase != MediumRecyclePhase.Processing
                    && CurrentMediumRecycleFrame.Phase != MediumRecyclePhase.Complete);
            }
            else
            {
                Vector2 travel = (Vector2)(inlet - recycleStart);
                float followLimit = travel.y < 0f
                    ? Mathf.Clamp01((recycleHandStart.y - armLength * recycleHandMinimumForward) / -travel.y) : 1f;
                targetLocal = recycleHandStart + travel * Mathf.Min(t, followLimit);
                if (recycleTime >= recycleDuration)
                {
                    float processingTime = recycleTime - recycleDuration;
                    CurrentMediumRecycleFrame = MediumRecycleMotion.SampleProcessing(processingTime,
                        mediumRecycleFinishDuration, smallRecycleProcessingDuration, mediumRecycleProcessingFadeDuration);
                    targetLocal.y += diameter * .12f * CurrentMediumRecycleFrame.HandRelease01;
                    UpdateRecycleProcessingPresentation(CurrentMediumRecycleFrame, processingTime);
                    PlayRecycleCompletionFeedback();
                }
                else mediumRecycleClip?.Update(marker.MarkerVisualRoot, mediumRecycleClipY);
            }
            AdvanceArms(true);
            if (recycleTime < duration) return;
            WorldInteraction item = heldObject;
            bool keepArmsOpen = recycleKeepArmsOpen;
            if (!item.CanRecycleIntoCargo)
            {
                Drop(keepArmsOpen);
                return;
            }
            recycleCompleting = true;
            ClearHeld();
            recycleCompleting = false;
            FinishArmAction(keepArmsOpen);
            item.Recycle(this);
            // Callbacks may change gameplay mode after the successful handoff. A disable
            // already performs its own cleanup and must never be followed by a restore.
            if (this && isActiveAndEnabled && (!CanOperate || !Upright)) FinishArmAction();
        }

        private void ResolveRecycleFeedback()
        {
            if (grabFeedback != null && grabFeedback.FollowsRobot(mover)) return;
            grabFeedback = null;
            foreach (RobotCameraShake candidate in FindObjectsByType<RobotCameraShake>(FindObjectsSortMode.None))
                if (candidate.gameObject.scene == gameObject.scene && candidate.FollowsRobot(mover))
                { grabFeedback = candidate; break; }
        }

        private void UpdateMediumRecyclePresentation()
        {
            MediumRecycleFrame frame = CurrentMediumRecycleFrame;
            bool processing = frame.Phase == MediumRecyclePhase.Processing || frame.Phase == MediumRecyclePhase.Complete;
            if (processing)
                UpdateRecycleProcessingPresentation(frame,
                    recycleTime - MediumRecycleMotion.ProcessingStartTime(mediumRecycleClampDuration, mediumRecycleStrokeDurations));
            else
            {
                float shakePhase = recycleTime * mediumRecycleHandShakeFrequency * Mathf.PI * 2f;
                handShakeOffset = new Vector2(Mathf.Sin(shakePhase), Mathf.Sin(shakePhase * 1.17f + 1.1f))
                    * diameter * mediumRecycleHandShakeOfBodyDiameter * frame.Effort01;
                handShakeOffset.y += diameter * mediumRecycleHandShakeOfBodyDiameter * frame.Recoil01;
                handShakeRoll = Mathf.Sin(shakePhase * .93f + .4f) * mediumRecycleHandShakeDegrees * frame.Effort01;
                float reaction = .35f * frame.Effort01 + frame.Recoil01;
                Vector2 bodyOffset = new Vector2(.15f * Mathf.Sin(shakePhase * .5f), -1f)
                    * diameter * mediumRecycleBodyRecoilOfBodyDiameter * reaction;
                float bodyRoll = Mathf.Sin(shakePhase * .45f) * mediumRecycleBodyRollDegrees * reaction;
                marker.SetMediumRecycleVisualRecoil(bodyOffset, bodyRoll);
                float crushStrength = 0f;
                if (frame.Phase == MediumRecyclePhase.Push)
                {
                    float pushStart = MediumRecycleMotion.PushTime(mediumRecycleClampDuration, mediumRecycleStrokeDurations, frame.Stage);
                    float pushEnd = MediumRecycleMotion.StopTime(mediumRecycleClampDuration, mediumRecycleStrokeDurations, frame.Stage);
                    float push01 = Mathf.Clamp01((recycleTime - pushStart) / Mathf.Max(.001f, pushEnd - pushStart));
                    crushStrength = Mathf.Max(0f, Mathf.Sin(push01 * Mathf.PI));
                }
                else if (frame.Phase == MediumRecyclePhase.Load) crushStrength = .15f * frame.Effort01;
                else if (frame.Phase == MediumRecyclePhase.Lock) crushStrength = .65f * frame.Recoil01;
                float garbagePhase = recycleTime * mediumRecycleGarbageShakeFrequency * Mathf.PI * 2f;
                float stageStrength = .75f + .125f * Mathf.Clamp(frame.Stage, 0, 2);
                // Sideways chatter and inward kicks suggest the leading edge being crushed.
                // Keeping the longitudinal offset inward avoids shaking ingested vertices back outside.
                garbageShakeOffset = new Vector2(.75f * Mathf.Sin(garbagePhase) + .25f * Mathf.Sin(garbagePhase * 2.31f),
                    -.5f * Mathf.Abs(Mathf.Sin(garbagePhase * 1.37f + .6f)))
                    * diameter * mediumRecycleGarbageShakeOfBodyDiameter * stageStrength * crushStrength;
                mediumRecycleClip?.SetVisualOffset(marker.MarkerVisualRoot, garbageShakeOffset);
                mediumRecycleClipY = mediumRecycleInletY + bodyOffset.y;
                mediumRecycleClip?.Update(marker.MarkerVisualRoot, mediumRecycleClipY);
            }
            if (grabFeedback == null) return;
            if (!processing)
            {
                grabFeedback.SetMediumRecycleEffort(this, frame.Effort01);
                grabFeedback.SetMediumRecycleContinuous(this, frame.Stage, frame.Effort01, recycleTime, -transform.up);
            }
            for (int stage = 0; stage < 3; stage++)
            {
                int bit = 1 << stage;
                if ((mediumRecycleStopsPlayed & bit) != 0 || recycleTime + .000001f
                    < MediumRecycleMotion.StopTime(mediumRecycleClampDuration, mediumRecycleStrokeDurations, stage)) continue;
                mediumRecycleStopsPlayed |= bit;
                grabFeedback.PlayMediumRecycleImpact(this, stage, -transform.up);
            }
            if (processing || frame.Phase == MediumRecyclePhase.Finish) PlayRecycleCompletionFeedback();
        }

        private void UpdateRecycleProcessingPresentation(MediumRecycleFrame frame, float processingTime)
        {
            // The automatic claw release continues while the normal drive controls return.
            mover.SetArmInputCaptured(false);
            mover.SetGrabResistance(0f);
            handShakeOffset = Vector2.zero; handShakeRoll = 0f;
            garbageShakeOffset = Vector2.zero;
            float phase = processingTime * 10.5f * Mathf.PI * 2f;
            Vector2 bodyOffset = new Vector2(.3f * Mathf.Sin(phase * 1.19f), Mathf.Sin(phase))
                * diameter * mediumRecycleProcessingBodyShakeOfBodyDiameter * frame.ProcessingEnvelope01;
            float bodyRoll = Mathf.Sin(phase * .83f) * mediumRecycleBodyRollDegrees * .25f * frame.ProcessingEnvelope01;
            marker.SetMediumRecycleVisualRecoil(bodyOffset, bodyRoll);
            mediumRecycleClipY = mediumRecycleInletY + bodyOffset.y;
            mediumRecycleClip?.SetVisualOffset(marker.MarkerVisualRoot, Vector2.zero);
            mediumRecycleClip?.Update(marker.MarkerVisualRoot, mediumRecycleClipY);
            float feedbackMultiplier = mediumRecycleActive ? 1f : Mathf.Clamp01(smallRecycleProcessingFeedbackMultiplier);
            grabFeedback?.SetMediumRecycleProcessing(this, frame.ProcessingEnvelope01 * feedbackMultiplier,
                processingTime, -transform.up);
        }

        private void PlayRecycleCompletionFeedback()
        {
            if (!mediumRecycleCompletionPlayed && grabFeedback != null)
            {
                mediumRecycleCompletionPlayed = true;
                grabFeedback.PlayMediumRecycleImpact(this, 3, -transform.up);
            }
        }

        internal void PlayCaseStowLatchFeedback()
        {
            ResolveRecycleFeedback();
            if (grabFeedback == null) return;
            grabFeedback.PlayMediumRecycleImpact(this, 3, -transform.up);
            grabFeedback.FinishMediumRecycleFeedback(this);
        }

        private void EndMediumRecyclePresentation()
        {
            mediumRecycleClip?.Dispose(); mediumRecycleClip = null;
            if (!recyclePresentationActive) return;
            marker?.ClearMediumRecycleVisualRecoil();
            handShakeOffset = Vector2.zero; handShakeRoll = 0f;
            garbageShakeOffset = Vector2.zero;
            CurrentMediumRecycleFrame = default;
            if (grabFeedback != null)
            {
                if (recycleCompleting) grabFeedback.CompleteMediumRecycleFeedback(this);
                else grabFeedback.CancelMediumRecycleFeedback(this);
            }
            mediumRecycleActive = false;
            recyclePresentationActive = false;
        }
        private void FinishArmAction(bool keepArmsOpen = false)
        {
            EndGrabArmSession();
            armToggleActive = keepArmsOpen && isActiveAndEnabled && CanOperate && Upright;
            IsArmModeActive = armToggleActive;
            State = armToggleActive ? RobotArmState.OuterOperating
                : deploymentTime > 0f ? RobotArmState.Retracting : RobotArmState.Retracted;
            if (armToggleActive) targetLocal = NormalHandCentre;
            mover?.SetArmInputCaptured(armToggleActive);
        }
        private void Drop(bool keepArmsOpen = false)
        {
            WorldInteraction item = heldObject;
            // Cancellation restores the physical pose before removing the inlet clip.
            if (item != null && State == RobotArmState.Recycling && item.Owner == this)
                SetHeldRootPose(recycleSafePosition, recycleSafeRotation);
            // Unity's destroyed-object null must still release the presentation session.
            ClearHeld();
            // Releasing A ends the grip while retaining the deployment switch. Restore
            // before callbacks so a disable/re-enable cannot revive the old controls.
            if (keepArmsOpen) FinishArmAction(true);
            if (item != null) item.Release(this);
            if (!this) return;
            SetHandGrip(false);
            if (State == RobotArmState.Recycling) State = RobotArmState.OuterOperating;
            if (keepArmsOpen && this && isActiveAndEnabled && (!CanOperate || !Upright)) FinishArmAction();
        }
        private void SetHandGrip(bool closed)
        {
            if (closed == previousGrab || left == null || right == null) return;
            previousGrab = closed;
            left.HandSprite.sprite = closed && robotHandClosedSprite != null ? robotHandClosedSprite : left.OpenHandSprite;
            right.HandSprite.sprite = closed && robotHandClosedSprite != null ? robotHandClosedSprite : right.OpenHandSprite;
        }
        private void ClearHeld()
        {
            EndMediumRecyclePresentation();
            // Restore for interrupted recycling and for objects reused by a pool after completion.
            if (State == RobotArmState.Recycling && heldObject != null)
            {
                HeldMotionRoot.localScale = recycleStartScale;
                WorldInteraction.MarkHierarchySpatialDirty(HeldMotionRoot);
            }
            if (grabArmSession) EndGrabArmSession();
            recycleKeepArmsOpen = false;
            heldObject = null; heldHands = 0;
            IsRecycleReady = false; mover?.SetGrabResistance(0f);
        }
        private void SetHeldRootPose(Vector3 position, Quaternion rotation)
        {
            HeldMotionRoot.SetPositionAndRotation(position, rotation);
            WorldInteraction.MarkHierarchySpatialDirty(HeldMotionRoot);
        }
        private void SetHeldRootPosition(Vector3 position)
        {
            HeldMotionRoot.position = position;
            WorldInteraction.MarkHierarchySpatialDirty(HeldMotionRoot);
        }
        private Vector2 HandLocal(Arm arm) => SocketAt(arm, arm.Pose) + Direction(arm.Pose.UpperAngle) * arm.Pose.UpperLength
            + Direction(arm.Pose.LowerAngle) * arm.Pose.LowerLength;
        private Vector2 HandWorld(Arm arm) => arm == null ? (Vector2)transform.position
            : (Vector2)marker.MarkerVisualRoot.TransformPoint(HandLocal(arm));

        private Arm BindArm(string name, float side)
        {
            var arm = new Arm { Side = side,
                Socket = new Vector2(side * (diameter * .5f * socketRadiusOfBody + lowerArmXOffset), 0f) };
            arm.Root = marker.MarkerVisualRoot.Find(name);
            arm.UpperSprite = BindSprite(arm.Root, "Upper Arm", null);
            arm.LowerSprite = BindSprite(arm.Root, "Lower Arm", null);
            arm.LoopSprite = BindSprite(arm.LowerSprite.transform, "Loopable", null);
            arm.LoopScale = arm.LoopSprite.transform.localScale;
            arm.LoopPosition = arm.LoopSprite.transform.localPosition;
            arm.LoopRotation = arm.LoopSprite.transform.localRotation;
            // Older prefabs may still contain the retired cuff.
            Transform legacyCuff = arm.Root.Find("Wrist Cuff");
            if (legacyCuff != null) legacyCuff.gameObject.SetActive(false);
            arm.HandSprite = BindSprite(arm.Root, "Mechanical Hand", robotHandOpenSprite);
            arm.HandSortingOrder = arm.HandSprite.sortingOrder;
            arm.OpenHandSprite = arm.HandSprite.sprite;
            arm.HandBottom = arm.OpenHandSprite != null ? arm.OpenHandSprite.bounds.min.y : 0f;
            arm.Upper = arm.UpperSprite.transform; arm.Lower = arm.LowerSprite.transform; arm.Hand = arm.HandSprite.transform;
            arm.UpperScale = arm.Upper.localScale * armScale;
            arm.LowerScale = arm.Lower.localScale * armScale;
            // Mirror once at the arm segments; Loopable inherits Lower Arm's reflection.
            arm.UpperScale.x = -side * Mathf.Abs(arm.UpperScale.x);
            arm.LowerScale.x = -side * Mathf.Abs(arm.LowerScale.x);
            float loopDirection = (arm.LoopRotation * Vector3.up).y * arm.LoopScale.y * arm.LowerScale.y;
            arm.LoopAnchor = new Vector3(0f, loopDirection >= 0f
                ? arm.LoopSprite.sprite.bounds.min.y : arm.LoopSprite.sprite.bounds.max.y, 0f);
            arm.Upper.localScale = arm.UpperScale;
            arm.Lower.localScale = arm.LowerScale;
            // Sprite-local zero is the authored pivot; measure from it to the hand attachment.
            arm.UpperLength = Mathf.Max(.0001f, SpriteTop(arm.UpperSprite));
            arm.LowerBaseLength = Mathf.Max(.0001f, SpriteTop(arm.LowerSprite));
            arm.DeployedLoopScale = lowerArmScale;
            arm.LowerLength = LowerLengthAtScale(arm, arm.DeployedLoopScale);
            arm.Pose = default;
            arm.Animation = arm.Hand.GetComponent<RobotHandAnimation>();
            arm.Root.gameObject.SetActive(false);
            return arm;
        }
        private SpriteRenderer BindSprite(Transform parent, string name, Sprite sprite)
        {
            var renderer = parent.Find(name).GetComponent<SpriteRenderer>();
            if (sprite != null) renderer.sprite = sprite;
            renderer.color = armColor;
            if (marker.ForegroundSpriteMaterial != null) renderer.sharedMaterial = marker.ForegroundSpriteMaterial;
            return renderer;
        }
        private void ApplyVisuals(Arm arm) => ApplyVisuals(arm, arm.Pose, deploymentTime > 0f);

        private void ApplyVisuals(Arm arm, Pose visualPose, bool visible)
        {
            if (!visible)
            {
                if (arm.Root.gameObject.activeSelf) arm.Root.gameObject.SetActive(false);
                return;
            }
            if (!arm.Root.gameObject.activeSelf) arm.Root.gameObject.SetActive(true);
            Vector2 socket = SocketAt(arm, visualPose);
            if (mediumRecycleActive && visualPose.Hand > 0f)
            {
                Vector2 exertedHand = HandLocal(arm) + new Vector2(arm.Side * handShakeOffset.x, handShakeOffset.y);
                SolveIK(exertedHand - socket, visualPose.LowerLength, visualPose.UpperLength, arm.Side,
                    out visualPose.LowerAngle, out visualPose.UpperAngle);
            }
            Vector2 elbow = socket + Direction(visualPose.LowerAngle) * visualPose.LowerLength;
            SetSegmentVisual(arm.LowerSprite, socket, visualPose.LowerAngle,
                arm.LowerScale, visualPose.LowerLength / arm.LowerLength);
            SetSegmentVisual(arm.UpperSprite, elbow, visualPose.UpperAngle,
                arm.UpperScale, visualPose.UpperLength / arm.UpperLength);
            Vector3 scale = arm.LoopScale;
            scale.y *= arm.DeployedLoopScale;
            arm.LoopSprite.transform.localScale = scale;
            arm.LoopSprite.transform.localPosition = LoopPositionAtScale(arm, scale);
            arm.LoopSprite.enabled = arm.DeployedLoopScale > 0f && visualPose.LowerLength > 0f;
            arm.HandSprite.enabled = visualPose.Hand > 0f;
            arm.HandSprite.sortingOrder = (inventoryPresentationActive && arm.Side > 0f) || (caseInspecting && arm == caseArm)
                || (CaseCarryActive && CaseHatchOpen)
                ? 3 : arm.HandSortingOrder;
            arm.Hand.localRotation = Quaternion.Euler(0f, 0f, visualPose.UpperAngle
                + (mediumRecycleActive ? arm.Side * handShakeRoll : 0f));
            arm.Hand.localScale = new Vector3(-arm.Side, 1f, 1f) * handScale * visualPose.Hand;
            // Keep the open hand's attachment offset when swapping sprites of different sizes/pivots.
            arm.Hand.localPosition = elbow + Direction(visualPose.UpperAngle) * visualPose.UpperLength;
        }
        private static float SpriteTop(SpriteRenderer renderer) => Mathf.Max(
            renderer.sprite.bounds.min.y * renderer.transform.localScale.y,
            renderer.sprite.bounds.max.y * renderer.transform.localScale.y);
        private static Vector3 LoopPositionAtScale(Arm arm, Vector3 scale) =>
            arm.LoopPosition + arm.LoopRotation * Vector3.Scale(arm.LoopScale - scale, arm.LoopAnchor);
        private static float LoopTip(Arm arm, float multiplier)
        {
            Bounds bounds = arm.LoopSprite.sprite.bounds;
            Vector3 scale = arm.LoopScale;
            scale.y *= multiplier;
            Matrix4x4 matrix = Matrix4x4.TRS(LoopPositionAtScale(arm, scale), arm.LoopRotation, scale);
            float tip = float.NegativeInfinity;
            for (int x = 0; x < 2; x++)
                for (int y = 0; y < 2; y++)
                    tip = Mathf.Max(tip, matrix.MultiplyPoint3x4(new Vector3(
                        x == 0 ? bounds.min.x : bounds.max.x, y == 0 ? bounds.min.y : bounds.max.y, 0f)).y
                        * arm.LowerScale.y);
            return tip;
        }
        private static float LowerLengthAtScale(Arm arm, float multiplier) =>
            multiplier <= 0f ? arm.LowerBaseLength
                : Mathf.Max(arm.LowerBaseLength, LoopTip(arm, multiplier));
        private void SetSegmentVisual(SpriteRenderer renderer, Vector2 start, float angle,
            Vector3 targetScale, float growth)
        {
            renderer.enabled = growth > 0f;
            targetScale.y *= growth;
            renderer.transform.localScale = targetScale;
            renderer.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
            renderer.transform.localPosition = start;
        }
        private static Vector2 Direction(float angle) => Rotate(Vector2.up, angle);
        private static Vector2 Rotate(Vector2 vector, float angle)
        {
            float radians = angle * Mathf.Deg2Rad, c = Mathf.Cos(radians), s = Mathf.Sin(radians);
            return new Vector2(c * vector.x - s * vector.y, s * vector.x + c * vector.y);
        }
        public void CancelArmControl()
        {
            CancelCaseSearch();
            CancelStationPlug();
            CancelGoalReprogrammingPlug();
            EndOpeningPresentation();
            inventoryPresentationActive = inventoryPresentationOpen = false;
            ManualRetractRequestedThisFrame = false;
            ResetNormalArmInput();
            if (heldObject != null && heldObject.TryGetComponent<HeavyGarbagePull>(out var pull))
                pull.CancelPullImmediately();
            Drop();
            if (!this) return;
            IsArmModeActive = false; CurrentInputMagnitude = 0f; CurrentTargetLocal = Vector2.zero;
            armToggleActive = false;
            armRequiresFreshPress = true;
            mover?.SetArmInputCaptured(false);
            deploymentTime = 0f; State = RobotArmState.Retracted; previousGrab = false;
            marker?.CloseBodyHatchesImmediately();
            ResetTumbleArmLayout();
            if (left != null) { left.Pose = default; if (left.Root != null) left.Root.gameObject.SetActive(false); }
            if (right != null) { right.Pose = default; if (right.Root != null) right.Root.gameObject.SetActive(false); }
        }
        private void OnDisable() => CancelArmControl();
        private void OnDrawGizmosSelected()
        {
            if (!initialized || marker == null || marker.MarkerVisualRoot == null) return;
            Matrix4x4 previous = Gizmos.matrix;
            Color previousColor = Gizmos.color;
            Gizmos.matrix = marker.MarkerVisualRoot.localToWorldMatrix;
            Gizmos.color = IsBlocked ? Color.red : Color.cyan;
            DrawArmBoxes(left); DrawArmBoxes(right);
            Gizmos.matrix = previous; Gizmos.color = previousColor;
        }
        private void DrawArmBoxes(Arm arm)
        {
            Vector2 socket = SocketAt(arm, arm.Pose);
            Vector2 elbow = socket + Direction(arm.Pose.LowerAngle) * arm.Pose.LowerLength;
            DrawBox(socket, elbow);
            DrawBox(elbow, HandLocal(arm));
        }
        private void DrawBox(Vector2 start, Vector2 end)
        {
            Vector2 normal = new Vector2(-(end - start).y, (end - start).x).normalized * armWidth * .5f;
            Gizmos.DrawLine(start - normal, end - normal); Gizmos.DrawLine(end - normal, end + normal);
            Gizmos.DrawLine(end + normal, start + normal); Gizmos.DrawLine(start + normal, start - normal);
        }
        private void OnValidate()
        {
            ValidateNormalArmInput();
            tumbleSocketQuarterTurnDuration = Mathf.Max(.01f, tumbleSocketQuarterTurnDuration);
            armScale = Mathf.Max(.01f, armScale);
            handScale = Mathf.Max(.01f, handScale);
            lowerArmScale = Mathf.Max(0f, lowerArmScale);
            connectorExtendDuration = Mathf.Max(.01f, connectorExtendDuration); extendDuration = Mathf.Max(.01f, extendDuration);
            handExtendDuration = Mathf.Max(.01f, handExtendDuration); retractDuration = Mathf.Max(.01f, retractDuration);
            recycleDuration = Mathf.Max(.01f, recycleDuration);
            recycleHandMinimumForward = Mathf.Max(0f, recycleHandMinimumForward);
            mediumRecycleClampDuration = Mathf.Max(.01f, mediumRecycleClampDuration);
            mediumRecycleStrokeDurations = new Vector3(Mathf.Max(.01f, mediumRecycleStrokeDurations.x),
                Mathf.Max(.01f, mediumRecycleStrokeDurations.y), Mathf.Max(.01f, mediumRecycleStrokeDurations.z));
            mediumRecycleFinishDuration = Mathf.Max(.01f, mediumRecycleFinishDuration);
            smallRecycleProcessingDuration = Mathf.Max(mediumRecycleFinishDuration, smallRecycleProcessingDuration);
            smallRecycleProcessingFeedbackMultiplier = Mathf.Clamp01(smallRecycleProcessingFeedbackMultiplier);
            mediumRecycleProcessingDuration = Mathf.Max(mediumRecycleFinishDuration, mediumRecycleProcessingDuration);
            mediumRecycleProcessingFadeDuration = Mathf.Clamp(mediumRecycleProcessingFadeDuration, 0f, mediumRecycleProcessingDuration);
            mediumRecycleHandShakeFrequency = Mathf.Max(1f, mediumRecycleHandShakeFrequency);
            mediumRecycleGarbageShakeFrequency = Mathf.Max(1f, mediumRecycleGarbageShakeFrequency);
            recycleZoneHalfWidthOfBodyDiameter = Mathf.Max(.01f, recycleZoneHalfWidthOfBodyDiameter);
            recycleZoneHalfDepthOfBodyDiameter = Mathf.Max(.01f, recycleZoneHalfDepthOfBodyDiameter);
            smallRecycleSideToleranceOfBodyDiameter = Mathf.Clamp(smallRecycleSideToleranceOfBodyDiameter, 0f, .5f);
            mediumRecycleInnerToleranceOfBodyDiameter = Mathf.Max(0f, mediumRecycleInnerToleranceOfBodyDiameter);
            dockEnterMagnitude = Mathf.Clamp(dockEnterMagnitude, 0f, .9f);
            maximumMagnitude = Mathf.Clamp(maximumMagnitude, dockEnterMagnitude + .001f, 1f);
            leftStickDeadZone = Mathf.Clamp(leftStickDeadZone, 0f, dockEnterMagnitude);
        }
    }
}
