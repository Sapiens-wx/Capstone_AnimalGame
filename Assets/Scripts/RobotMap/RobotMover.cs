using System.Collections.Generic;
using AnimalGame.MapTest;
using AnimalGame.RobotArm;
using AnimalGame.World;
using AnimalGame.Garbage;
using UnityEngine;

namespace AnimalGame.RobotMap
{
    public enum CollisionShape { Box, Circle, Capsule }

    public enum RobotMovementMode
    {
        Driven,
        ExternalTumble,
        Fallen,
        TowerLift,
        StationDocking
    }

    public enum LevelThreeClimbFailurePhase
    {
        None,
        Grip,
        Strain,
        Slip
    }

    public sealed partial class RobotMover : MonoBehaviour
    {
        private const float OpeningDriveImpactInterval = 2.05f;
        private const float OpeningTurnImpactInterval = 3.6f;
        private const float OpeningDriveImpactDuration = .24f;

        private PlayerCombatReceiver animalCombat;
        [Header("Collision")]
        [SerializeField] private CollisionShape collisionShape = CollisionShape.Circle;
        [Tooltip("Collision center in local Transform units.")]
        [SerializeField] private Vector2 colliderCenter;
        [SerializeField] private Vector2 localSize = Vector2.one * 1.5f;
        [Tooltip("Circle/capsule radius in local Transform units, scaled by the largest XY scale.")]
        [SerializeField, Min(0f)] private float colliderRadius = .75f;
        [Tooltip("Total length along local Y, including round caps. Minimum effective length is the diameter.")]
        [SerializeField, Min(0f)] private float colliderLength = 2f;
        [SerializeField, Min(0f)] private float collisionSkin = .02f;
        private readonly List<WorldInteraction> bodySweepCandidates = new();
        private readonly List<WorldInteraction> towerWallContacts = new();
        private readonly InteractionPushPlan bodySweepGeometry = new();

        public CollisionShape CollisionShape { get => collisionShape; set { collisionShape = value; MarkBodyDirty(); } }
        public Vector2 ColliderCenter { get => colliderCenter; set { colliderCenter = value; MarkBodyDirty(); } }
        public Vector2 LocalSize { get => localSize; set { localSize = value; MarkBodyDirty(); } }
        public float ColliderRadius { get => Mathf.Max(0f, colliderRadius); set { colliderRadius = Mathf.Max(0f, value); MarkBodyDirty(); } }
        public float ColliderLength { get => Mathf.Max(0f, colliderLength); set { colliderLength = Mathf.Max(0f, value); MarkBodyDirty(); } }
        public float CollisionSkin => Mathf.Max(0f, collisionSkin);
        private void MarkBodyDirty()
        {
            if (TryGetComponent<PlayerWorldBody>(out var body)) body.MarkSpatialDirty();
        }

        public InteractionShape GetCollisionShape(MapTestSceneController map) =>
            GetCollisionShapeAt(transform.position, transform.rotation, map);

        public InteractionShape GetCollisionShapeAt(Vector2 position, Quaternion rotation,
            MapTestSceneController map, float padding = 0f)
        {
            Matrix4x4 localToWorld = transform.localToWorldMatrix;
            Quaternion turn = rotation * Quaternion.Inverse(transform.rotation);
            Vector2 worldUnits = InteractionShape.WorldUnitsPerQueryUnit(map);
            Vector2 mapOrigin = map != null && map.HasGeneratedMap ? (Vector2)map.WorldBounds.min : Vector2.zero;
            Vector2 Offset(Vector3 world) => (Vector2)(turn * world) / worldUnits;
            Vector2 Point(Vector2 point) =>
                (position + (Vector2)(turn * localToWorld.MultiplyVector(point)) - mapOrigin) / worldUnits;
            Vector3 worldRight = localToWorld.MultiplyVector(Vector3.right);
            Vector3 worldUp = localToWorld.MultiplyVector(Vector3.up);
            if (collisionShape == CollisionShape.Box)
            {
                Vector2 h = new Vector2(Mathf.Abs(localSize.x), Mathf.Abs(localSize.y)) * .5f;
                // Padding is expressed in query units.
                Vector2 right = Offset(worldRight).normalized * padding;
                Vector2 up = Offset(worldUp).normalized * padding;
                return new InteractionShape { IsBox = true,
                    A = Point(colliderCenter - h) - right - up,
                    B = Point(colliderCenter + new Vector2(h.x, -h.y)) + right - up,
                    C = Point(colliderCenter + h) + right + up,
                    D = Point(colliderCenter + new Vector2(-h.x, h.y)) - right + up };
            }
            // Keep the round footprint stable when turning in a map with equal XY scale.
            float scale = worldUnits.x == worldUnits.y
                ? Mathf.Max(((Vector2)worldRight).magnitude, ((Vector2)worldUp).magnitude) / worldUnits.x
                : Mathf.Max(Offset(worldRight).magnitude, Offset(worldUp).magnitude);
            Vector2 offset = collisionShape == CollisionShape.Capsule
                ? Vector2.up * Mathf.Max(0f, ColliderLength * .5f - ColliderRadius) : Vector2.zero;
            return InteractionShape.Capsule(Point(colliderCenter - offset), Point(colliderCenter + offset),
                ColliderRadius * scale + padding);
        }

        // Uses the same continuous convex sweep as pushing, including thin obstacles.
        public bool QueryCollisionSweep(Vector2 startWorld, Vector2 endWorld, MapTestSceneController map,
            List<WorldInteraction> results = null, Transform ignoreHeld = null)
        {
            InteractionShape before = GetCollisionShapeAt(startWorld, transform.rotation, map, CollisionSkin);
            InteractionShape after = GetCollisionShapeAt(endWorld, transform.rotation, map, CollisionSkin);
            return QueryCollisionSweep(before, after, map, results, ignoreHeld);
        }

        internal bool QueryCollisionSweep(InteractionShape before, InteractionShape after, MapTestSceneController map,
            List<WorldInteraction> results = null, Transform ignoreHeld = null, bool skipGarbage = false)
        {
            Rect a = WorldInteractionQuadTree.BoundsOf(before), b = WorldInteractionQuadTree.BoundsOf(after);
            Vector2 min = Vector2.Min(a.min, b.min), max = Vector2.Max(a.max, b.max);
            WorldInteractionQuery.Query(new InteractionShape { IsBox = true, A = min,
                B = new Vector2(max.x, min.y), C = max, D = new Vector2(min.x, max.y) },
                InteractionPushPlan.Solids, map, gameObject.scene, bodySweepCandidates,
                ignore: transform, ignoreHeld: ignoreHeld, restrictTo: TowerCollisionRoot);
            results?.Clear();
            bool blocked = false;
            foreach (var item in bodySweepCandidates)
            {
                if (skipGarbage && item.GetComponentInParent<GarbageItem>() != null) continue;
                if (bodySweepGeometry.Blocks(before, after, item.GetShape(map)))
                {
                    if (results == null) return true;
                    blocked = true;
                    results.Add(item);
                }
            }
            return blocked;
        }
        [Header("Base Movement")]
        [Tooltip("Global scale applied once to every absolute movement speed, linear/angular acceleration, terrain slide rate and recovery rate. Relative slope multipliers and phase durations are intentionally unchanged. Set to 0.85 for an overall 15 percent reduction.")]
        [SerializeField, Range(0f, 2f)] private float overallMotionScale = 1f;

        [Tooltip("Maximum forward speed on Level One terrain, in Unity world units per second.")]
        [SerializeField, Min(0f)] private float forwardSpeed = 5f;

        [Tooltip("Maximum commanded reverse speed on Level One terrain, in Unity world units per second.")]
        [SerializeField, Min(0f)] private float reverseSpeed = 3f;

        [Tooltip("Maximum turning speed, in degrees per second.")]
        [SerializeField, Min(0f)] private float turnSpeed = 100f;

        [Header("Turning Feel")]
        [Tooltip("How quickly angular speed builds while holding a turn input, in degrees per second squared.")]
        [SerializeField, Min(0f)] private float turnAcceleration = 180f;

        [Tooltip("How quickly angular speed returns to zero after releasing the turn input.")]
        [SerializeField, Min(0f)] private float turnDeceleration = 240f;

        [Header("Input")]
        [Tooltip("Unchecked: left-stick Y controls forward/reverse and left-stick X controls steering. Checked: left-stick X controls steering, right trigger drives forward, and left trigger drives in reverse.")]
        [SerializeField] private bool useTriggerThrottleGamepadMode;

        [Tooltip("Ignores small gamepad stick movement while keeping keyboard input unchanged.")]
        [SerializeField, Range(0f, 0.9f)] private float stickDeadZone = 0.15f;

        [Tooltip("Dead zone applied to the combined analog trigger throttle in Trigger Throttle mode.")]
        [SerializeField, Range(0f, 0.9f)] private float triggerDeadZone = 0.05f;

        [Tooltip("Reverses the combined trigger axis for controller drivers that report the two triggers in the opposite direction.")]
        [SerializeField] private bool invertTriggerThrottle;

        [Header("Acceleration Feel")]
        [Tooltip("Acceleration from rest. Lower values make the initial launch feel heavier.")]
        [SerializeField, Min(0f)] private float launchAcceleration = 2.2f;

        [Tooltip("Acceleration after the robot has started moving.")]
        [SerializeField, Min(0f)] private float runningAcceleration = 4.8f;

        [Tooltip("Natural deceleration after releasing the movement input. Terrain sliding is applied separately and can still move the robot downhill.")]
        [SerializeField, Min(0f)] private float coastDeceleration = 2.6f;

        [Tooltip("Deceleration when pressing the opposite movement direction.")]
        [SerializeField, Min(0f)] private float brakingDeceleration = 8f;

        [Header("Slope Level II")]
        [Tooltip("Smallest top-speed multiplier reached at the top of Level Two. A value of 0.5 means the commanded uphill top speed falls to 50 percent before Level Three begins.")]
        [SerializeField, Range(0.05f, 1f)] private float levelTwoMinimumTopSpeedMultiplier = 0.55f;

        [Tooltip("Maximum natural downhill slide speed at the end of Level Two, expressed as a fraction of base forward speed.")]
        [SerializeField, Range(0f, 1f)] private float levelTwoMaximumSlideSpeedFraction = 0.18f;

        [Tooltip("How quickly the terrain velocity builds toward the Level Two slide speed, in Unity world units per second squared.")]
        [SerializeField, Min(0f)] private float levelTwoSlideAcceleration = 2.2f;

        [Tooltip("How much Level Two sliding follows the terrain's physical steepest-downhill direction. The remaining weight follows the robot's fore/aft traction axis.")]
        [SerializeField, Range(0f, 1f)] private float levelTwoPhysicalDownhillWeight = 0.3f;

        [Tooltip("Fraction of Level Two slide perpendicular to the robot's fore/aft axis that remains after lateral traction. Lower values reduce sideways drifting.")]
        [SerializeField, Range(0f, 1f)] private float levelTwoLateralSlipRetention = 0.2f;

        [Tooltip("How quickly old Level Two lateral velocity is pulled toward the traction-limited target, in Unity world units per second squared.")]
        [SerializeField, Min(0f)] private float levelTwoLateralGripAcceleration = 12f;

        [Header("Slope Level III")]
        [Tooltip("Commanded uphill top-speed multiplier on Level Three. A moderate value lets the robot struggle forward near the Level Three entrance, while increasingly strong slide can still overpower it on steeper terrain.")]
        [SerializeField, Range(0f, 1f)] private float levelThreeForwardSpeedMultiplier = 0.5f;

        [Tooltip("Natural downhill slide speed on an almost vertical Level Three surface, expressed as a fraction of base forward speed.")]
        [SerializeField, Range(0f, 2f)] private float levelThreeSlideSpeedFraction = 0.55f;

        [Tooltip("How much Level Three sliding follows the terrain's physical steepest-downhill direction. The remaining weight follows the robot's fore/aft axis; high values represent a major loss of grip.")]
        [SerializeField, Range(0f, 1f)] private float levelThreePhysicalDownhillWeight = 0.85f;

        [Tooltip("How quickly the terrain velocity builds toward the Level Three downhill and lateral target, in Unity world units per second squared.")]
        [SerializeField, Min(0f)] private float levelThreeSlideAcceleration = 6f;

        [Tooltip("Maximum uncontrolled sideways speed while the player tries to climb Level Three, expressed as a fraction of base forward speed.")]
        [SerializeField, Range(0f, 2f)] private float levelThreeLateralDriftSpeedFraction = 0.65f;

        [Tooltip("Fraction of the chosen left or right drift applied immediately when Level Three instability begins. This prevents the first response from looking like pure backward sliding.")]
        [SerializeField, Range(0f, 1f)] private float levelThreeInitialLateralDriftStrength = 0.3f;

        [Tooltip("Average time in seconds before Level Three chooses a new random left or right drift direction.")]
        [SerializeField, Min(0.1f)] private float levelThreeDriftDirectionChangeInterval = 0.55f;

        [Tooltip("Time in seconds used to blend between random left and right drift targets. Higher values make the instability smoother.")]
        [SerializeField, Min(0.01f)] private float levelThreeDriftSmoothing = 0.12f;

        [Header("Slope Level III Climb Failure Sequence")]
        [Tooltip("Uses a Grip -> Strain -> Slip sequence instead of immediately balancing uphill drive against downhill slide on Level Three.")]
        [SerializeField] private bool useLevelThreeClimbFailureSequence = true;

        [Tooltip("Time for which the robot initially grips Level Three and makes visible uphill progress.")]
        [SerializeField, Min(0.05f)] private float levelThreeGripDuration = 0.35f;

        [Tooltip("Commanded uphill top-speed multiplier during the initial Grip phase.")]
        [SerializeField, Range(0f, 1f)] private float levelThreeGripForwardSpeedMultiplier = 0.75f;

        [Tooltip("Fraction of normal Level Three downhill slide applied during the initial Grip phase.")]
        [SerializeField, Range(0f, 1f)] private float levelThreeGripSlideMultiplier = 0.25f;

        [Tooltip("Time over which drive fades and slide/instability build after the initial Grip phase.")]
        [SerializeField, Min(0.05f)] private float levelThreeStrainDuration = 0.45f;

        [Tooltip("Commanded uphill top-speed multiplier reached at the end of Strain, immediately before grip failure.")]
        [SerializeField, Range(0f, 1f)] private float levelThreeStrainEndForwardSpeedMultiplier = 0.25f;

        [Tooltip("Fixed time for which player drive remains disabled while full Level Three slide and instability take over. The existing downhill recovery event begins afterwards.")]
        [SerializeField, Min(0.05f)] private float levelThreeSlipDuration = 0.45f;

        [Header("Slope Level III Uncontrolled Rotation")]
        [Tooltip("Maximum uncontrolled angular speed while slipping on Level Three, in degrees per second. This rotates the actual robot transform, so the Indicator shows the forced change in facing direction.")]
        [SerializeField, Min(0f)] private float levelThreeAngularDriftSpeed = 180f;

        [Tooltip("How quickly Level Three builds toward its uncontrolled angular speed, in degrees per second squared. Raise this when the Indicator should be snapped sideways more violently.")]
        [SerializeField, Min(0f)] private float levelThreeAngularDriftAcceleration = 720f;

        [Tooltip("How quickly uncontrolled angular velocity returns to zero after the robot stops trying to climb Level Three or leaves that surface.")]
        [SerializeField, Min(0f)] private float levelThreeAngularRecoveryAcceleration = 420f;

        [Header("Downhill Heading Recovery")]
        [Tooltip("After a Level Three climbing failure, automatically turns the robot and its Indicator toward the measured downhill direction instead of leaving it sliding sideways.")]
        [SerializeField] private bool automaticallyAlignDownhillAfterLevelThreeSlip = true;

        [Tooltip("Automatic downhill-facing rotation speed after a Level Three climbing failure, in degrees per second.")]
        [SerializeField, Min(0f)] private float downhillHeadingAlignmentSpeed = 260f;

        [Tooltip("Fixed duration of the downhill-recovery event. Steering is returned when this time expires, even if the visual heading has not completely aligned.")]
        [SerializeField, Min(0.05f)] private float downhillHeadingRecoveryDuration = 0.45f;

        [Tooltip("How quickly velocity perpendicular to the measured downhill direction is removed during recovery, in Unity world units per second squared. This can be high while visual rotation remains slow.")]
        [SerializeField, Min(0f)] private float downhillSlideLateralDamping = 18f;

        [Header("Terrain Velocity Recovery")]
        [Tooltip("How quickly old sliding velocity returns to zero after the robot reaches Level One terrain or loses valid terrain data, in Unity world units per second squared.")]
        [SerializeField, Min(0f)] private float terrainVelocityRecoveryAcceleration = 4f;

        [Header("Downhill Response")]
        [Tooltip("Downhill angle at which the speed bonus begins.")]
        [SerializeField, Range(0f, 89f)] private float downhillBoostStartAngle = 4f;

        [Tooltip("Downhill angle at which the maximum speed bonus is reached. The traversal evaluator can still hard-stop a steeper unsafe descent.")]
        [SerializeField, Range(0.1f, 89f)] private float downhillFullBoostAngle = 35f;

        [Tooltip("Maximum downhill top-speed multiplier. A value of 1.5 allows 150 percent of normal top speed.")]
        [SerializeField, Range(1f, 3f)] private float downhillMaximumSpeedMultiplier = 1.5f;

        [Tooltip("Additional acceleration applied while travelling downhill, scaled by the downhill-angle progress.")]
        [SerializeField, Min(0f)] private float downhillAccelerationBonus = 3f;

        [Header("Static Water Flow")]
        [Tooltip("Acceleration along the authored water direction at flow speed 1, in world units per second squared, before Overall Motion Scale.")]
        [SerializeField, Min(0f)] private float waterFlowForceMultiplier = 2f;
        [Tooltip("Drag on water drift, per second. Terminal drift speed is force / drag; prevents unlimited acceleration.")]
        [SerializeField, Min(0.01f)] private float waterFlowDrag = 2f;

        [Header("Static Water Resistance")]
        [Tooltip("Linear movement-speed reduction applied as soon as the player enters traversable water.")]
        [SerializeField, Range(0f, 1f)]
        private float shallowWaterSpeedReduction = 0.2f;

        [Tooltip("Linear movement-speed reduction at the deepest still-traversable water depth.")]
        [SerializeField, Range(0f, 1f)]
        private float deepWaterSpeedReduction = 0.3f;

        public float CurrentSpeed
        {
            get => currentSpeed;
            private set
            {
                currentSpeed = value;
                // Remember direction at every speed change, including before an external stop.
                if (!Mathf.Approximately(value, 0f))
                    lastMovingSpeedSign = Mathf.Sign(value);
            }
        }
        public bool IgnoreCollisionAndTerrain { get; private set; }
        private bool ignoreAnimalDetection;
        public bool IgnoreAnimalDetection
        {
            get => ignoreAnimalDetection || HasTowerSupport;
            set => ignoreAnimalDetection = value;
        }
        private Object towerSupportOwner;
        public bool HasTowerSupport => towerSupportOwner != null;
        internal WeatherTower SupportingWeatherTower => towerSupportOwner as WeatherTower;
        public float? TowerSupportHeightMeters { get; private set; }
        public Transform TowerCollisionRoot { get; private set; }

        public bool SetTowerSupport(Object owner, Transform collisionRoot, float? heightMeters, bool riding)
        {
            if (owner == null || collisionRoot == null || IgnoreCollisionAndTerrain
                || (HasTowerSupport && towerSupportOwner != owner)
                || (riding && (IsSpiderAnchored
                    || (MovementMode != RobotMovementMode.Driven && MovementMode != RobotMovementMode.TowerLift))))
                return false;

            bool entering = !HasTowerSupport;
            bool wasRiding = MovementMode == RobotMovementMode.TowerLift;
            towerSupportOwner = owner;
            TowerCollisionRoot = collisionRoot;
            TowerSupportHeightMeters = heightMeters;
            if (riding != wasRiding)
            {
                MovementMode = riding ? RobotMovementMode.TowerLift : RobotMovementMode.Driven;
                ClearMotionForExternalControl();
            }
            else if (entering)
                ClearSurfaceMotion();
            if (entering)
                MarkBodyDirty();
            return true;
        }

        public void ClearTowerSupport(Object owner)
        {
            if (towerSupportOwner != owner)
                return;
            towerSupportOwner = null;
            TowerCollisionRoot = null;
            TowerSupportHeightMeters = null;
            if (MovementMode == RobotMovementMode.TowerLift)
            {
                MovementMode = RobotMovementMode.Driven;
                ClearMotionForExternalControl();
            }
            else
                ClearSurfaceMotion();
            MarkBodyDirty();
        }

        internal bool TryBeginStationDocking()
        {
            if (MovementMode != RobotMovementMode.Driven || IsSpiderAnchored || IgnoreCollisionAndTerrain)
                return false;
            MovementMode = RobotMovementMode.StationDocking;
            ClearMotionForExternalControl();
            return true;
        }

        internal bool TryStepStationDocking(Quaternion rotation, Vector2 displacement)
        {
            ConstrainCollisionPose(transform.position, rotation);
            // Keep the same swept collision and wall sliding as driving through the station entrance.
            return Quaternion.Angle(transform.rotation, rotation) <= .1f && TryMoveSafely(displacement, null);
        }

        internal void EndStationDocking()
        {
            if (MovementMode != RobotMovementMode.StationDocking) return;
            MovementMode = RobotMovementMode.Driven;
            ClearMotionForExternalControl();
        }

        public float? DebugMoveSpeed { get; set; }
        public float DefaultMoveSpeed => ScaleMotion(forwardSpeed);
        private float DriveSpeed(float configuredSpeed) => DebugMoveSpeed.HasValue
            ? DebugMoveSpeed.Value * (configuredSpeed / forwardSpeed) : ScaleMotion(configuredSpeed);
        internal float UnloadedCruiseSpeed(bool reverse) => DriveSpeed(reverse ? reverseSpeed : forwardSpeed) * MeanDriveFraction;

        public void SetIgnoreCollisionAndTerrain(bool value)
        {
            IgnoreCollisionAndTerrain = value;
            if (value) RecallRecoveryWinch();
            ClearMotionForExternalControl();
            GetComponent<PlayerWorldBody>().MarkSpatialDirty();
        }

        public void Teleport(Vector2 worldPosition) => Teleport(worldPosition, transform.rotation);

        internal void Teleport(Vector2 worldPosition, Quaternion rotation)
        {
            var player = HeightMapPlayerSceneBootstrap.inst;
            if (player != null && player.robot == this) AnimalGame.MainUI.MainUI.Active?.ResetContextHints();
            RecallRecoveryWinch();
            ClearMotionForExternalControl();
            transform.SetPositionAndRotation(new Vector3(worldPosition.x, worldPosition.y, transform.position.z), rotation);
            WorldInteraction.MarkHierarchySpatialDirty(transform);
        }

        public float CurrentTurnSpeed { get; private set; }
        public float BaseTurnSpeed => ScaleMotion(turnSpeed);
        public float ActiveSteeringSpeed => BaseTurnSpeed * ActiveSteeringScale(out _);
        public float UnloadedReverseSpeed => UnloadedCruiseSpeed(true);
        public bool HeavyPullMovementBlocked { get; private set; }
        public float CurrentTerrainTurnSpeed { get; private set; }
        public Vector2 CurrentTerrainVelocity { get; private set; }
        public Vector2 CurrentWaterFlow { get; private set; }
        public Vector2 CurrentWaterFlowVelocity { get; private set; }
        public Vector2 MapPosition => transform.position;
        public Vector2 Forward => transform.up;
        public bool IsSlopeBlocked { get; private set; }
        public bool IsLevelThreeUnstable { get; private set; }
        public bool IsAutoAligningDownhill { get; private set; }
        public bool IsDownhillBoosted { get; private set; }
        public float CurrentWaterSpeedMultiplier { get; private set; } = 1f;
        public RobotMovementMode MovementMode { get; private set; }
        public bool IsMovementLocked => MovementMode != RobotMovementMode.Driven;
        public bool IsExternallyTumbling =>
            MovementMode == RobotMovementMode.ExternalTumble;
        public bool IsPermanentlyFallen => MovementMode == RobotMovementMode.Fallen;
        public bool IsArmInputCaptured { get; private set; }
        public float GrabMovementMultiplier { get; private set; } = 1f;
        public float CurrentThrottleIntent { get; private set; }
        /// <summary>Signed drive input after dead zones and input locks, before balance or movement resistance.</summary>
        public float CurrentThrottleInput { get; private set; }
        public Vector2 UnresistedMovementIntentWorld { get; private set; }
        public bool IsPhotoModeInputLocked { get; private set; }
        public LevelThreeClimbFailurePhase CurrentLevelThreeClimbPhase
        {
            get;
            private set;
        }
        public SlopeTraversalResult CurrentTraversalResult { get; private set; }
        public ClimbableSurface CurrentClimbableSurface { get; private set; }
        public float CurrentClimbableAreaSpeedMultiplier { get; private set; } = 1f;
        public bool ClimbableLandedThisFrame { get; private set; }
        public Vector2 ClimbableLandingDirection { get; private set; }
        public float ClimbableLandingCameraMultiplier { get; private set; } = 1f;
        public float ClimbableLandingRumbleMultiplier { get; private set; } = 1f;
        public float ClimbableLandingDurationMultiplier { get; private set; } = 1f;
        public Vector2 ClimbableResistanceVelocityLossThisFrame { get; private set; }
        private readonly List<WorldInteraction> climbableScratch = new();
        private readonly ClimbableContactTracker climbableContacts = new();
        private readonly ClimbableEntryResistance climbableResistance = new();
        private float climbableNormalSpeedLimit = float.PositiveInfinity;
        private Vector2 lastCommittedPosition;
        private bool hasCommittedPosition;

        private float currentSpeed;
        private float lastMovingSpeedSign = 1f;
        private float openingDriveFaultProgress = -1f;
        private float openingDriveImpactElapsed = OpeningDriveImpactDuration;
        private Vector2 openingDriveFaultInput;
        private Vector2? openingDriveFaultTriggerPoint;
        private Vector2 openingDriveFaultTriggerEastNormal;
        private bool wasSteering;
        private HeightMapTraversalEvaluator traversalEvaluator;
        private RobotArmController armController;
        private readonly InteractionPushPlan movementPlan = new();
        private RobotBalanceController balanceController;
        private float unstableLateralTarget;
        private float unstableLateralBlend;
        private float unstableLateralBlendVelocity;
        private float nextUnstableDirectionChangeTime;
        private float downhillHeadingRecoveryEndTime;
        private Vector2 downhillHeadingRecoveryDirection;
        private float levelThreeClimbPhaseStartTime;
        private bool pendingDownhillRecoveryFromLevelThreeSlip;
        private Object heavyPullOwner;
        private Vector2 heavyPullTargetPosition;
        private Vector2 heavyPullDirection;
        private float heavyPullSpeedLimit;
        private int heavyPullConstraintFrame = -1;
        private Vector2 heavyReleaseVelocity;
        private float heavyReleaseDeceleration;

        private void Awake()
        {
            if (GetComponent<PlayerWorldBody>() == null) gameObject.AddComponent<PlayerWorldBody>();
            if (GetComponent<PlayerCombatReceiver>() == null) gameObject.AddComponent<PlayerCombatReceiver>();
            animalCombat = GetComponent<PlayerCombatReceiver>();
            armController = GetComponent<RobotArmController>();
            balanceController = GetComponent<RobotBalanceController>();
        }

        public void SetTraversalEvaluator(HeightMapTraversalEvaluator evaluator)
        {
            if (traversalEvaluator != evaluator) RecallRecoveryWinch();
            ResetClimbableContact();
            ClearHeavyPullMotion();
            HeavyPullMovementBlocked = false;
            traversalEvaluator = evaluator;
            if (evaluator != null) evaluator.CollisionBody = this;
            WorldInteraction.MarkHierarchySpatialDirty(transform);
            if (balanceController == null)
                balanceController = GetComponent<RobotBalanceController>();
            balanceController?.SetTraversalEvaluator(evaluator);
            RobotTumbleController tumbleController =
                GetComponent<RobotTumbleController>();
            tumbleController?.Initialize(evaluator);
            IsSlopeBlocked = false;
            IsLevelThreeUnstable = false;
            IsAutoAligningDownhill = false;
            IsDownhillBoosted = false;
            ResetLevelThreeClimbFailureSequence();
            CurrentTerrainTurnSpeed = 0f;
            CurrentTerrainVelocity = Vector2.zero;
            downhillHeadingRecoveryEndTime = 0f;
            downhillHeadingRecoveryDirection = Vector2.zero;
            pendingDownhillRecoveryFromLevelThreeSlip = false;
            CurrentTraversalResult = SlopeTraversalResult.NoData;
            CurrentWaterSpeedMultiplier = 1f;
            CurrentWaterFlow = Vector2.zero;
            CurrentWaterFlowVelocity = Vector2.zero;
        }

        internal void SetOpeningDriveFault(bool active)
        {
            openingDriveFaultTriggerPoint = null;
            openingDriveFaultProgress = active ? 0f : -1f;
            openingDriveImpactElapsed = OpeningDriveImpactDuration;
            openingDriveFaultInput = Vector2.zero;
        }

        internal void SetOpeningDriveFaultTrigger(Vector2 lineSouth, Vector2 lineNorth)
        {
            Vector2 line = lineNorth - lineSouth;
            openingDriveFaultTriggerPoint = lineSouth;
            openingDriveFaultTriggerEastNormal = new Vector2(line.y, -line.x);
        }

        private void AdvanceOpeningDriveFault(float throttle, float steering, float deltaTime)
        {
            if (openingDriveFaultTriggerPoint is Vector2 point)
            {
                if (Vector2.Dot(openingDriveFaultTriggerEastNormal, MapPosition - point) <= 0f) return;
                SetOpeningDriveFault(true);
            }
            if (openingDriveFaultProgress < 0f) return;
            openingDriveFaultInput = new Vector2(steering, throttle);
            if (openingDriveFaultInput == Vector2.zero)
            {
                openingDriveFaultProgress = 0f;
                openingDriveImpactElapsed = OpeningDriveImpactDuration;
                return;
            }

            openingDriveImpactElapsed = Mathf.Min(openingDriveImpactElapsed + deltaTime, OpeningDriveImpactDuration);
            float interval = Mathf.Lerp(OpeningDriveImpactInterval, OpeningTurnImpactInterval, Mathf.Abs(steering) * 2f);
            openingDriveFaultProgress += deltaTime / interval;
            if (openingDriveFaultProgress < 1f) return;
            openingDriveFaultProgress = Mathf.Repeat(openingDriveFaultProgress, 1f);
            openingDriveImpactElapsed = 0f;
        }

        internal bool TryGetOpeningDriveImpact(out Vector2 worldDirection, out float progress, out float strength,
            out bool started)
        {
            worldDirection = Vector2.zero;
            progress = strength = 0f;
            started = false;
            if (openingDriveFaultInput == Vector2.zero || openingDriveImpactElapsed >= OpeningDriveImpactDuration) return false;
            progress = openingDriveImpactElapsed / OpeningDriveImpactDuration;
            worldDirection = transform.TransformDirection(openingDriveFaultInput);
            strength = .92f * Mathf.Lerp(.6f, 1f, openingDriveFaultInput.magnitude);
            started = openingDriveImpactElapsed == 0f;
            return true;
        }

        private void Update()
        {
            SpiderFootfallStrengthThisFrame = 0f;
            openingDriveFaultInput = Vector2.zero;
            ClimbableLandedThisFrame = false;
            ClimbableResistanceVelocityLossThisFrame = Vector2.zero;
            climbableNormalSpeedLimit = float.PositiveInfinity;
            HeavyPullMovementBlocked = false;
            if (MovementMode == RobotMovementMode.StationDocking) return;
            bool driveBlocked = GoalModuleReprogramming.LocksMovement(this) || !IgnoreCollisionAndTerrain && (MovementMode != RobotMovementMode.Driven
                || (armController != null && (armController.StationPlugActive
                    || (armController.CaseSearchActive && !armController.CaseCarryReady)))
                || FieldSampleCaseInteractor.BlocksDriving);
            UpdateRecoveryWinchInput();
            Vector2 triggers = AdaptiveLegacyGamepadInput.ReadDriveTriggers();
            bool armInputCaptured = IsArmInputCaptured;
            bool useDriveTriggers = useTriggerThrottleGamepadMode || armInputCaptured;
            float steering = ReadDriveSteering(armInputCaptured, useDriveTriggers, out float stickThrottle);
            bool droneInput = RobotDroneController.CapturesPlayerInput;
            bool suppressTriggerThrottle = StepSpiderAnchorInput(droneInput ? Vector2.zero : triggers,
                droneInput ? 0f : steering, Time.deltaTime > 0f && !driveBlocked && !droneInput
                && MovementMode == RobotMovementMode.Driven && !IsPhotoModeInputLocked
                && (!IsRecoveryWinchPulling || AnchorPhase != SpiderAnchorPhase.Stowed)
                && balanceController?.IsTippedOver != true, Time.deltaTime);
            if (Time.deltaTime <= 0f) { pendingArmPivotDegrees = 0f; return; }
            if (driveBlocked || (!IgnoreCollisionAndTerrain && animalCombat != null && animalCombat.IsDisplaced))
            {
                if (!IsSpiderAnchored) ClearMotionForExternalControl();
                return;
            }
            if (AdvanceSpiderAnchor(Time.deltaTime)) return;

            if (hasCommittedPosition && ((Vector2)transform.position - lastCommittedPosition).sqrMagnitude > 0.000001f)
            {
                CurrentWaterFlowVelocity = Vector2.zero;
                ResetClimbableContact(); // External relocation is not a driven landing.
                WorldInteraction.MarkHierarchySpatialDirty(transform);
            }
            if (!IgnoreCollisionAndTerrain && !HasTowerSupport) RefreshClimbableSurface();
            UpdateWaterFlow(Time.deltaTime);
            lastCommittedPosition = transform.position;
            hasCommittedPosition = true;
            if (CurrentClimbableSurface.IsActive)
            {
                ResetLevelThreeClimbFailureSequence();
                IsAutoAligningDownhill = false;
                IsLevelThreeUnstable = false;
                downhillHeadingRecoveryEndTime = 0f;
                pendingDownhillRecoveryFromLevelThreeSlip = false;
                CurrentTerrainVelocity = Vector2.zero;
                CurrentTerrainTurnSpeed = 0f;
            }

            float keyboardThrottle = ReadKeyboardAxis(
                KeyCode.S,
                KeyCode.None,
                KeyCode.W,
                KeyCode.None);
            float triggerThrottle = suppressTriggerThrottle ? 0f : triggers.y - triggers.x;
            if (invertTriggerThrottle && !armInputCaptured) triggerThrottle = -triggerThrottle;
            float gamepadThrottle = useDriveTriggers ? ApplyAxisDeadZone(triggerThrottle, triggerDeadZone) : stickThrottle;
            float throttle = SelectStrongerInput(keyboardThrottle, gamepadThrottle);
            if (IsPhotoModeInputLocked || droneInput)
            {
                throttle = 0f;
                steering = 0f;
                ClearHeavyPullMotion();
                CurrentSpeed = 0f;
                CurrentTurnSpeed = 0f;
            }
            ApplyDriveThrottle(throttle);
            if (IgnoreCollisionAndTerrain)
            {
                CurrentThrottleIntent = throttle;
                UpdateTurning(steering, false);
                UpdateDriveSpeed(throttle, throttle * UnloadedCruiseSpeed(throttle < 0f),
                    1f, 1f, 0f, Time.deltaTime);
                float distance = GetDriveStepDistance(CurrentSpeed, Time.deltaTime, out float advance);
                TryMoveDriveStep((Vector2)transform.up * distance, advance, null);
                return;
            }
            AdvanceOpeningDriveFault(throttle, steering, Time.deltaTime);
            if (balanceController != null)
            {
                throttle *= balanceController.DriveAuthority;
                steering *= balanceController.SteeringAuthority;
            }
            CurrentThrottleIntent = throttle;
            UnresistedMovementIntentWorld = (Vector2)transform.up
                * (throttle * UnloadedCruiseSpeed(throttle < 0f));
            WorldInteraction heldObject = armController != null ? armController.HeldObject : null;
            if (heldObject != null && heldObject.TryGetComponent(out HeavyGarbagePull _))
            {
                // Heavy garbage stays anchored. Only its pull controller may allow a
                // short retreat; grab resistance continues to stop ordinary drive.
                FreezeDrivenMotion();
                heavyReleaseVelocity = Vector2.zero;
                heavyReleaseDeceleration = 0f;
                StepHeavyPullMovement(Time.deltaTime);
                return;
            }
            ClearHeavyPullConstraint(heavyPullOwner);
            if (GrabMovementMultiplier <= 0f)
            {
                FreezeDrivenMotion();
                Vector2 releaseDisplacement = StepHeavyReleaseVelocity(Time.deltaTime);
                if (releaseDisplacement.sqrMagnitude > 0f)
                    TryMoveSafely(releaseDisplacement, heldObject != null ? heldObject.MotionRoot : null, true);
                return;
            }
            steering *= GrabMovementMultiplier;

            ExpireDownhillHeadingRecoveryIfNeeded();

            float probeSign = DetermineProbeSign(throttle);
            bool winchAligned = IsDriveAlignedWithRecoveryWinch(throttle);
            Vector2 probeDirection = !winchAligned && IsAutoAligningDownhill
                                     && downhillHeadingRecoveryDirection
                                         .sqrMagnitude > 0.000001f
                ? downhillHeadingRecoveryDirection
                : (Vector2)transform.up * probeSign;
            if (heavyReleaseVelocity.sqrMagnitude > 0.000001f)
                probeDirection = heavyReleaseVelocity.normalized;
            SlopeTraversalResult pathResult = traversalEvaluator != null && !HasTowerSupport
                ? traversalEvaluator.EvaluateImmediateSafety(
                    transform.position,
                    probeDirection, true)
                : SlopeTraversalResult.NoData;
            SlopeTraversalResult groundResult = traversalEvaluator != null && !HasTowerSupport
                ? traversalEvaluator.EvaluateCurrentSurface(transform.position, probeDirection)
                : SlopeTraversalResult.NoData;

            if (CurrentClimbableSurface.IsActive)
                groundResult = SlopeTraversalResult.NoData;
            groundResult = ApplyRecoveryWinchClimbSupport(groundResult, winchAligned);
            UpdateLevelThreeClimbFailureSequence(groundResult, throttle);

            bool steeringLocked = IsAutoAligningDownhill
                                  || CurrentLevelThreeClimbPhase
                                  != LevelThreeClimbFailurePhase.None
                                  || (!useLevelThreeClimbFailureSequence
                                      && IsTryingToClimbLevelThree(
                                          groundResult,
                                          throttle));
            UpdateTurning(steering, steeringLocked);

            if (pathResult.HasData && pathResult.RequiresHardStop
                && pathResult.BlockReason != TraversalBlockReason.UnsafeDownhill)
            {
                HardStop(pathResult);
                ApplyRecoveryWinchPull(Time.deltaTime);
                return;
            }

            IsSlopeBlocked = false;
            CurrentTraversalResult = groundResult.HasData ? groundResult : pathResult;
            if (CurrentClimbableSurface.IsActive)
                CurrentTraversalResult = CurrentClimbableSurface.Traversal(probeDirection);

            float topSpeedMultiplier = 1f;
            float accelerationBonus = 0f;
            float terrainVelocityAcceleration = ScaleMotion(terrainVelocityRecoveryAcceleration);
            float targetTerrainTurnSpeed;
            bool wasLevelThreeUnstable = IsLevelThreeUnstable;
            bool suppressPlayerDrive = IsAutoAligningDownhill
                                       || CurrentLevelThreeClimbPhase
                                       == LevelThreeClimbFailurePhase.Slip;
            float terrainThrottle = suppressPlayerDrive ? 0f : throttle;
            Vector2 targetTerrainVelocity = CalculateTerrainTargetVelocity(
                groundResult,
                terrainThrottle,
                ref topSpeedMultiplier,
                ref accelerationBonus,
                ref terrainVelocityAcceleration,
                out targetTerrainTurnSpeed);
            if (CurrentClimbableSurface.IsActive)
            {
                topSpeedMultiplier = CurrentClimbableSurface.SpeedMultiplier((Vector2)transform.up * probeSign);
                IsDownhillBoosted = topSpeedMultiplier > 1f;
            }
            targetTerrainVelocity *= GrabMovementMultiplier;
            targetTerrainTurnSpeed *= GrabMovementMultiplier;
            bool shouldStartDownhillRecovery = useLevelThreeClimbFailureSequence
                ? pendingDownhillRecoveryFromLevelThreeSlip
                : wasLevelThreeUnstable;
            UpdateDownhillHeadingRecoveryState(
                shouldStartDownhillRecovery,
                groundResult);
            pendingDownhillRecoveryFromLevelThreeSlip = false;
            if (IsAutoAligningDownhill
                && downhillHeadingRecoveryDirection.sqrMagnitude > 0.000001f)
            {
                targetTerrainVelocity = downhillHeadingRecoveryDirection.normalized
                                        * targetTerrainVelocity.magnitude;
            }
            CurrentTerrainVelocity = Vector2.MoveTowards(
                CurrentTerrainVelocity,
                targetTerrainVelocity,
                terrainVelocityAcceleration * Time.deltaTime);
            ApplyLevelTwoLateralGrip(groundResult, targetTerrainVelocity);
            ApplyDownhillSlideDirectionRecovery();
            float terrainTurnAcceleration = IsLevelThreeUnstable
                ? ScaleMotion(levelThreeAngularDriftAcceleration)
                : ScaleMotion(levelThreeAngularRecoveryAcceleration);
            CurrentTerrainTurnSpeed = Mathf.MoveTowards(
                CurrentTerrainTurnSpeed,
                targetTerrainTurnSpeed,
                terrainTurnAcceleration * Time.deltaTime);

            float movementThrottle = suppressPlayerDrive ? 0f : throttle;
            if (suppressPlayerDrive)
                CurrentSpeed = 0f;
            float baseTargetSpeed = movementThrottle * UnloadedCruiseSpeed(movementThrottle < 0f);
            CurrentWaterSpeedMultiplier =
                CalculateStaticWaterSpeedMultiplier();
            float normalSurfaceSpeedMultiplier = topSpeedMultiplier
                                                 * CurrentWaterSpeedMultiplier
                                                 * GrabMovementMultiplier;
            float climbableTopSpeedMultiplier = CurrentClimbableAreaSpeedMultiplier < 1f
                ? Mathf.Min(topSpeedMultiplier, CurrentClimbableAreaSpeedMultiplier) : topSpeedMultiplier;
            float surfaceSpeedMultiplier = climbableTopSpeedMultiplier
                                           * CurrentWaterSpeedMultiplier * GrabMovementMultiplier;
            if (CurrentClimbableAreaSpeedMultiplier < 1f) IsDownhillBoosted = false;
            float targetSpeed = baseTargetSpeed * surfaceSpeedMultiplier;
            Transform heldTransform = armController != null && armController.HeldObject != null
                ? armController.HeldMotionRoot : null;
            float pushSpeedMultiplier = 1f;
            float probeSpeed = Mathf.Abs(targetSpeed) >= Mathf.Abs(CurrentSpeed) ? targetSpeed : CurrentSpeed;
            Vector2 pushProbe = (Vector2)transform.up
                * GetDriveStepDistance(probeSpeed, Time.deltaTime, out _);
            PrepareMovementPlan(pushProbe, heldTransform);
            movementPlan.Evaluate();
            pushSpeedMultiplier = movementPlan.SpeedMultiplier;
            float speedWithoutAreaResistance = CurrentClimbableAreaSpeedMultiplier < 1f
                ? CalculateDriveSpeed(movementThrottle, baseTargetSpeed * normalSurfaceSpeedMultiplier,
                    normalSurfaceSpeedMultiplier, pushSpeedMultiplier, accelerationBonus, Time.deltaTime)
                : CurrentSpeed;
            UpdateDriveSpeed(movementThrottle, targetSpeed, surfaceSpeedMultiplier,
                pushSpeedMultiplier, accelerationBonus, Time.deltaTime);
            if (CurrentClimbableAreaSpeedMultiplier < 1f)
                ClimbableResistanceVelocityLossThisFrame += (Vector2)transform.up
                    * (speedWithoutAreaResistance - CurrentSpeed);

            float driveDistance = GetDriveStepDistance(CurrentSpeed, Time.deltaTime, out float phaseAdvance);
            Vector2 releaseStep = StepHeavyReleaseVelocity(Time.deltaTime);
            Vector2 desiredDisplacement = (Vector2)transform.up * driveDistance
                + (CurrentTerrainVelocity + CurrentWaterFlowVelocity) * Time.deltaTime + releaseStep;
            bool reversing = Vector2.Dot(desiredDisplacement, transform.up) < 0f;
            climbableNormalSpeedLimit = ScaleMotion(reversing ? reverseSpeed : forwardSpeed)
                * CurrentWaterSpeedMultiplier * GrabMovementMultiplier * pushSpeedMultiplier;
            bool drove = TryMoveDriveStep(desiredDisplacement, phaseAdvance, heldTransform, releaseStep.sqrMagnitude > 0f);
            ApplyRecoveryWinchPull(Time.deltaTime);
            if (!drove) return;
            RotateSafely(-CurrentTerrainTurnSpeed * Time.deltaTime);
            ApplyDownhillHeadingRecovery();
        }

        private bool TryMoveDriveStep(Vector2 displacement, float phaseAdvance, Transform heldTransform,
            bool stopUnsafeDownhill = false)
        {
            committedCameraStride = Vector2.zero;
            if (phaseAdvance == 0f)
                return TryMoveSafely(displacement, heldTransform, stopUnsafeDownhill);
            Vector2 start = transform.position;
            bool finishingStride = FinishingSpiderStride;
            bool reachesBoundary = finishingStride && phaseAdvance >= 1f - spiderStridePhase;
            // Same two limits as the stride clock. Sample before contact resistance changes CurrentSpeed.
            float signedStrideLength = Mathf.Clamp(CurrentSpeed * SpiderMaxStrideSeconds, -SpiderStrideLength, SpiderStrideLength);
            if (!TryMoveSafely(displacement, heldTransform, stopUnsafeDownhill))
            {
                if (finishingStride) StopSpiderWalk();
                return false;
            }
            float fraction = 0f;
            if (displacement.sqrMagnitude > 0f)
            {
                // A partially obstructed step advances only as far as the committed body motion.
                fraction = Mathf.Clamp01(Vector2.Dot((Vector2)transform.position - start, displacement)
                    / displacement.sqrMagnitude);
                CommitSpiderStride(phaseAdvance, fraction);
                committedCameraStride = (Vector2)transform.up * (signedStrideLength * fraction);
            }
            if (finishingStride && (reachesBoundary || fraction < 0.999f))
                StopSpiderWalk();
            return true;
        }

        private bool TryMoveSafely(Vector2 desiredDisplacement, Transform heldTransform,
            bool stopUnsafeDownhill = false)
        {
            if (desiredDisplacement.sqrMagnitude <= 0f)
                return true;
            if (IgnoreCollisionAndTerrain)
            {
                transform.position += (Vector3)desiredDisplacement;
                WorldInteraction.MarkHierarchySpatialDirty(transform);
                return true;
            }
            if (HasTowerSupport)
            {
                if (!TryCommitTranslation(ref desiredDisplacement, heldTransform)) return false;
                lastCommittedPosition = transform.position;
                return true;
            }
            MapTestSceneController climbableMap = traversalEvaluator != null ? traversalEvaluator.Map : null;
            float bodyRadius = BodyRadiusInQuery(climbableMap);
            Vector2 movementStart = transform.position;
            float normalSpeedLimit = climbableNormalSpeedLimit;
            if (float.IsPositiveInfinity(normalSpeedLimit))
            {
                // Special pull/release paths bypass the ordinary drive target.
                bool reversing = Vector2.Dot(desiredDisplacement, transform.up) < 0f;
                normalSpeedLimit = heavyPullOwner != null
                    ? Mathf.Min(heavyPullSpeedLimit, UnloadedReverseSpeed)
                    : GrabMovementMultiplier <= 0f
                        ? UnloadedReverseSpeed
                        : ScaleMotion(reversing ? reverseSpeed : forwardSpeed)
                            * CurrentWaterSpeedMultiplier * GrabMovementMultiplier;
            }
            Vector2 resistedEnd = climbableResistance.Plan(movementStart,
                movementStart + desiredDisplacement, climbableMap, gameObject.scene,
                Time.deltaTime > 0f ? Time.deltaTime : 1f / 60f, bodyRadius, normalSpeedLimit);
            desiredDisplacement = resistedEnd - movementStart;
            if (IsHardTerrainStop(desiredDisplacement, out SlopeTraversalResult actualPathResult))
            {
                HardStop(actualPathResult);
                return false;
            }
            if (!TryCommitTranslation(ref desiredDisplacement, heldTransform)) return false;
            climbableResistance.Commit();
            // Camera motion observes drive and terrain velocity, excluding the
            // separate heavy-release step. Reconstruct only the observed loss.
            ClimbableResistanceVelocityLossThisFrame +=
                ((Vector2)transform.up * CurrentSpeed + CurrentTerrainVelocity + CurrentWaterFlowVelocity)
                * (1f - climbableResistance.VelocityScale);
            CurrentSpeed *= climbableResistance.VelocityScale;
            CurrentTerrainVelocity *= climbableResistance.VelocityScale;
            CurrentWaterFlowVelocity *= climbableResistance.VelocityScale;
            heavyReleaseVelocity *= climbableResistance.VelocityScale;
            TrackClimbableMotion(movementStart, desiredDisplacement, climbableMap, bodyRadius);
            lastCommittedPosition = transform.position;
            bool wasClimbable = CurrentClimbableSurface.IsActive;
            if (!IgnoreCollisionAndTerrain) RefreshClimbableSurface();
            if (CurrentClimbableSurface.IsActive)
                CurrentTraversalResult = CurrentClimbableSurface.Traversal(desiredDisplacement);
            else if (wasClimbable || stopUnsafeDownhill)
                CurrentTraversalResult = traversalEvaluator != null
                    ? traversalEvaluator.EvaluateCurrentSurface(transform.position, desiredDisplacement.normalized)
                    : SlopeTraversalResult.NoData;
            if (stopUnsafeDownhill)
                IsSlopeBlocked = false;
            return true;
        }

        private void TrackClimbableMotion(Vector2 start, Vector2 displacement, MapTestSceneController map, float bodyRadius)
        {
            if (!climbableContacts.Move(start, transform.position, map, gameObject.scene, Time.time, bodyRadius)) return;
            ClimbableLandedThisFrame = true;
            ClimbableLandingDirection = displacement.normalized;
            ClimbableLandingCameraMultiplier = climbableContacts.LandingCameraMultiplier;
            ClimbableLandingRumbleMultiplier = climbableContacts.LandingRumbleMultiplier;
            ClimbableLandingDurationMultiplier = climbableContacts.LandingDurationMultiplier;
        }

        private bool IsHardTerrainStop(Vector2 displacement, out SlopeTraversalResult result)
        {
            result = traversalEvaluator != null
                ? traversalEvaluator.EvaluateImmediateSafety(transform.position, displacement.normalized, true)
                : SlopeTraversalResult.NoData;
            return result.HasData && result.RequiresHardStop
                && result.BlockReason != TraversalBlockReason.UnsafeDownhill;
        }

        private bool TryCommitTranslation(ref Vector2 displacement, Transform heldRoot, bool drivenMotion = true)
        {
            if (!CanEnterLoadedTerrain((Vector2)transform.position + displacement))
            {
                if (drivenMotion) HardStop(SlopeTraversalResult.BlockedBoundary);
                return false;
            }
            PrepareMovementPlan(displacement, heldRoot);
            if (!(movementPlan.Evaluate() || (drivenMotion && TryPlanTowerWallSlide(ref displacement, heldRoot)))
                || !movementPlan.Commit())
            {
                if (drivenMotion)
                {
                    armController?.ReportBodyBlocked();
                    HardStop(SlopeTraversalResult.BlockedObstacle);
                }
                return false;
            }
            transform.position += (Vector3)displacement;
            WorldInteraction.MarkHierarchySpatialDirty(transform);
            armController?.ConfirmBodyMotion();
            return true;
        }

        private bool TryPlanTowerWallSlide(ref Vector2 displacement, Transform heldRoot)
        {
            Vector2 start = transform.position;
            MapTestSceneController map = traversalEvaluator != null ? traversalEvaluator.Map : null;
            QueryCollisionSweep(start, start + displacement, map, towerWallContacts, heldRoot);
            foreach (WorldInteraction wall in towerWallContacts)
            {
                if (wall.Kind != WorldInteractionKind.Collision || wall.GetComponentInParent<WeatherTower>() == null)
                    continue;

                // The tower's wall segments have their long edge along local X.
                Vector2 tangent = wall.transform.right;
                Vector2 slide = Vector2.Dot(displacement, tangent) * tangent;
                if (slide.sqrMagnitude < .00000001f || !CanEnterLoadedTerrain(start + slide)
                    || (!HasTowerSupport && IsHardTerrainStop(slide, out _)))
                    continue;

                // Recheck the whole sweep, including the neighboring wall and any carried object.
                PrepareMovementPlan(slide, heldRoot);
                if (!movementPlan.Evaluate()) continue;
                displacement = slide;
                return true;
            }
            return false;
        }

        private void PrepareMovementPlan(Vector2 displacement, Transform heldRoot)
        {
            MapTestSceneController sceneMap = traversalEvaluator != null ? traversalEvaluator.Map : null;
            movementPlan.Begin(sceneMap, gameObject.scene, transform, heldRoot, TowerCollisionRoot);
            AppendBodyShape(movementPlan, transform.position, (Vector2)transform.position + displacement, sceneMap);
            armController?.AppendBodyMotion(movementPlan, transform.position + (Vector3)displacement, transform.rotation);
        }

        public void AppendBodyShape(InteractionPushPlan plan, Vector2 start, Vector2 end, MapTestSceneController sceneMap)
        {
            AppendBodyShape(plan, start, end, transform.rotation, sceneMap);
        }
        public void AppendBodyShape(InteractionPushPlan plan, Vector2 start, Vector2 end,
            Quaternion endRotation, MapTestSceneController sceneMap) =>
            plan.Add(GetCollisionShapeAt(start, transform.rotation, sceneMap, CollisionSkin),
                GetCollisionShapeAt(end, endRotation, sceneMap, CollisionSkin), true);


        public bool ApplyAnimalImpact(Vector2 displacement)
        {
            if (HasTowerSupport || IsSpiderAnchored) return false;
            if (IgnoreCollisionAndTerrain) return TryMoveSafely(displacement, null);
            return TryCommitTranslation(ref displacement,
                armController != null && armController.HeldObject != null ? armController.HeldObject.transform : null,
                drivenMotion: false);
        }

        internal bool CanEnterLoadedTerrain(Vector2 worldPosition) =>
            traversalEvaluator?.Map?.IsHeightTileUnloadedAtWorldPosition(worldPosition) != true;

        private void RotateSafely(float angle)
        {
            Quaternion desired = Quaternion.Euler(0f, 0f, transform.eulerAngles.z + angle);
            if (!IgnoreCollisionAndTerrain && armController != null && armController.isActiveAndEnabled)
                armController.ConstrainBodyRotation(desired);
            else if (IgnoreCollisionAndTerrain) transform.rotation = desired;
            else ConstrainCollisionPose(transform.position, desired);
        }

        public void ConstrainCollisionPose(Vector3 end, Quaternion endRotation)
        {
            if (IsSpiderAnchored) return;
            Vector3 start = transform.position;
            Quaternion rotation = transform.rotation;
            MapTestSceneController map = traversalEvaluator != null ? traversalEvaluator.Map : null;
            if (end.Equals(start) && collisionShape == CollisionShape.Circle && colliderCenter.Equals(Vector2.zero)
                && transform.parent == null && rotation.x == 0f && rotation.y == 0f
                && endRotation.x == 0f && endRotation.y == 0f)
            {
                Vector2 units = InteractionShape.WorldUnitsPerQueryUnit(map);
                if (units.x == units.y)
                {
                    // This in-place turn leaves the centred circle unchanged in map space.
                    transform.rotation = endRotation;
                    WorldInteraction.MarkHierarchySpatialDirty(transform);
                    return;
                }
            }
            float travel = Vector2.Distance(InteractionShape.ToQuery(start, map), InteractionShape.ToQuery(end, map))
                + Quaternion.Angle(rotation, endRotation) * Mathf.Deg2Rad
                * (BodyRadiusInQuery(map) + ColliderCenter.magnitude);
            int steps = Mathf.Clamp(Mathf.CeilToInt(travel / .005f), 1, 8192);
            for (int i = 1; i <= steps; i++)
            {
                float t = i / (float)steps;
                Vector3 position = Vector3.Lerp(start, end, t);
                if (!position.Equals(transform.position) && !CanEnterLoadedTerrain(position)) break;
                Quaternion heading = Quaternion.Slerp(rotation, endRotation, t);
                movementPlan.Begin(map, gameObject.scene, transform, null, TowerCollisionRoot);
                AppendBodyShape(movementPlan, transform.position, position, heading, map);
                if (!movementPlan.Evaluate() || !movementPlan.Commit()) break;
                transform.SetPositionAndRotation(position, heading);
                WorldInteraction.MarkHierarchySpatialDirty(transform);
            }
        }

        public void SetHeavyPullConstraint(Object owner, Vector2 targetPosition,
            Vector2 pullDirection, float speedLimit)
        {
            if (owner == null || SpiderAnchorBlocksSteering || MovementMode != RobotMovementMode.Driven
                || IsPhotoModeInputLocked || overallMotionScale <= 0f
                || !IsFinite(targetPosition) || !IsFinite(pullDirection)
                || !IsFinite(speedLimit) || pullDirection.sqrMagnitude < 0.000001f)
            {
                ClearHeavyPullConstraint(owner);
                return;
            }
            heavyPullOwner = owner;
            heavyPullTargetPosition = targetPosition;
            heavyPullDirection = pullDirection.normalized;
            // The pull constraint limits actual retreat, including the fastest part of a stride.
            heavyPullSpeedLimit = Mathf.Clamp(speedLimit, 0f, UnloadedReverseSpeed)
                / (HasSpiderLegs ? SpiderPeakToMean : 1f);
            heavyPullConstraintFrame = Time.frameCount;
        }

        public void ClearHeavyPullConstraint(Object owner)
        {
            if (heavyPullOwner != owner)
                return;
            heavyPullOwner = null;
            heavyPullSpeedLimit = 0f;
            heavyPullConstraintFrame = -1;
        }

        private void StepHeavyPullMovement(float deltaTime)
        {
            HeavyPullMovementBlocked = false;
            if (heavyPullOwner == null || Time.frameCount - heavyPullConstraintFrame > 1
                || IsPhotoModeInputLocked || MovementMode != RobotMovementMode.Driven
                || overallMotionScale <= 0f || CurrentThrottleIntent >= -.01f
                || Vector2.Dot(UnresistedMovementIntentWorld, heavyPullDirection) <= 0f)
                return;
            float remaining = Mathf.Max(0f, Vector2.Dot(
                heavyPullTargetPosition - (Vector2)transform.position, heavyPullDirection));
            float speed = Mathf.Min(heavyPullSpeedLimit, UnloadedReverseSpeed,
                Mathf.Max(0f, Vector2.Dot(UnresistedMovementIntentWorld, heavyPullDirection)));
            float meanDistance = speed * Mathf.Max(0f, deltaTime);
            float phaseAdvance = GetStridePhaseAdvance(meanDistance, deltaTime);
            float stride = DriveStepDistance(meanDistance, phaseAdvance);
            float distance = Mathf.Min(remaining, stride);
            Vector2 step = heavyPullDirection * distance;
            Transform heldTransform = armController != null && armController.HeldObject != null
                ? armController.HeldMotionRoot : null;
            if (!TryMoveDriveStep(step, stride > remaining ? phaseAdvance * (remaining / stride) : phaseAdvance, heldTransform, true))
                HeavyPullMovementBlocked = true;
        }

        public void ReleaseHeavyPullVelocity(Vector2 direction, float speed, float decayTime)
        {
            ClearHeavyPullConstraint(heavyPullOwner);
            heavyReleaseVelocity = Vector2.zero;
            heavyReleaseDeceleration = 0f;
            if (SpiderAnchorBlocksSteering || MovementMode != RobotMovementMode.Driven || IsPhotoModeInputLocked
                || overallMotionScale <= 0f || !IsFinite(direction) || !IsFinite(speed)
                || !IsFinite(decayTime) || direction.sqrMagnitude < 0.000001f)
                return;
            float cappedSpeed = Mathf.Clamp(speed, 0f, UnloadedReverseSpeed);
            heavyReleaseVelocity = direction.normalized * cappedSpeed;
            heavyReleaseDeceleration = cappedSpeed / Mathf.Clamp(decayTime, .01f, 2f);
        }

        private Vector2 StepHeavyReleaseVelocity(float deltaTime)
        {
            if (heavyReleaseVelocity.sqrMagnitude < 0.000001f
                || IsPhotoModeInputLocked || MovementMode != RobotMovementMode.Driven
                || overallMotionScale <= 0f)
            {
                heavyReleaseVelocity = Vector2.zero;
                heavyReleaseDeceleration = 0f;
                return Vector2.zero;
            }
            float dt = Mathf.Clamp(deltaTime, 0f,
                heavyReleaseVelocity.magnitude / Mathf.Max(.000001f, heavyReleaseDeceleration));
            Vector2 previous = heavyReleaseVelocity;
            heavyReleaseVelocity = Vector2.MoveTowards(previous, Vector2.zero,
                heavyReleaseDeceleration * dt);
            return (previous + heavyReleaseVelocity) * (.5f * dt);
        }

        private void FreezeDrivenMotion()
        {
            pendingArmPivotDegrees = 0f;
            CurrentWaterFlowVelocity = Vector2.zero;
            CurrentSpeed = 0f;
            CurrentTurnSpeed = 0f;
            CurrentTerrainVelocity = Vector2.zero;
            CurrentTerrainTurnSpeed = 0f;
        }

        private void ClearHeavyPullMotion()
        {
            ClearHeavyPullConstraint(heavyPullOwner);
            heavyReleaseVelocity = Vector2.zero;
            heavyReleaseDeceleration = 0f;
        }

        private void LateUpdate()
        {
            RecallWinchIfOutOfRange();
            // Arm collision constraints run first and may shorten this frame's move.
            if (armController == null || !armController.IsBlocked)
                return;
            if (heavyPullOwner != null)
                HeavyPullMovementBlocked = true;
            heavyReleaseVelocity = Vector2.zero;
            heavyReleaseDeceleration = 0f;
        }

        private static bool IsFinite(Vector2 value) => IsFinite(value.x) && IsFinite(value.y);
        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private void ApplyDriveThrottle(float throttle)
        {
            CurrentThrottleInput = throttle;
            if (throttle == 0f && HasSpiderLegs && !FinishingSpiderStride)
                StopSpiderWalk();
        }

        private void UpdateDriveSpeed(float throttle, float targetSpeed,
            float surfaceSpeedMultiplier, float pushSpeedMultiplier,
            float accelerationBonus, float deltaTime)
        {
            CurrentSpeed = CalculateDriveSpeed(throttle, targetSpeed, surfaceSpeedMultiplier,
                pushSpeedMultiplier, accelerationBonus, deltaTime);
        }

        private float CalculateDriveSpeed(float throttle, float targetSpeed,
            float surfaceSpeedMultiplier, float pushSpeedMultiplier,
            float accelerationBonus, float deltaTime)
        {
            targetSpeed *= pushSpeedMultiplier;
            float speedChangeRate = GetSpeedChangeRate(throttle, targetSpeed)
                                    + accelerationBonus;
            // Keep the throttle and braking response times proportional to the lower cruise speed.
            if (HasSpiderLegs) speedChangeRate *= SpiderDriveAccelerationScale;
            float nextSpeed = FinishingSpiderStride ? CurrentSpeed
                : Mathf.MoveTowards(CurrentSpeed, targetSpeed, speedChangeRate * deltaTime);
            if (pushSpeedMultiplier < 1f || HasSpiderLegs)
            {
                // Apply contact resistance before this frame moves the robot or garbage.
                // A fixed speed cap avoids multiplying the remaining momentum every frame.
                float pushScale = surfaceSpeedMultiplier * pushSpeedMultiplier;
                nextSpeed = Mathf.Clamp(nextSpeed,
                    -UnloadedCruiseSpeed(true) * pushScale,
                    UnloadedCruiseSpeed(false) * pushScale);
            }
            return nextSpeed;
        }

        private void RefreshClimbableSurface()
        {
            MapTestSceneController map = traversalEvaluator != null ? traversalEvaluator.Map : null;
            float bodyRadius = BodyRadiusInQuery(map);
            CurrentClimbableSurface = ClimbableSurface.Sample(transform.position,
                map, gameObject.scene, climbableScratch, CurrentClimbableSurface.Source, bodyRadius);
            CurrentClimbableAreaSpeedMultiplier = ClimbableSurface.AreaSpeedMultiplier(
                transform.position, map, gameObject.scene, climbableScratch, bodyRadius);
        }

        public float BodyRadiusInQuery(MapTestSceneController map)
        {
            InteractionShape shape = GetCollisionShape(map);
            // Radial effects use a circumscribed radius derived from the body geometry.
            if (!shape.IsBox) return Vector2.Distance(shape.A, shape.B) * .5f + shape.Radius;
            float radius = 0f;
            for (int i = 0; i < 4; i++) radius = Mathf.Max(radius, Vector2.Distance(shape.Center, shape.Vertex(i)));
            return radius;
        }

        private void ResetClimbableContact()
        {
            climbableContacts.Reset();
            climbableResistance.Reset();
            ClimbableResistanceVelocityLossThisFrame = Vector2.zero;
            ClimbableLandingCameraMultiplier = ClimbableLandingRumbleMultiplier = ClimbableLandingDurationMultiplier = 1f;
            CurrentClimbableSurface = default;
            CurrentClimbableAreaSpeedMultiplier = 1f;
            climbableNormalSpeedLimit = float.PositiveInfinity;
            ClimbableLandedThisFrame = false;
            hasCommittedPosition = false;
        }

        private void OnEnable()
        {
            recoveryWinchYWasHeld = EquippedBackModule == RobotBackModule.RecoveryWinch && ReadRecoveryWinchButton();
        }

        private void OnDisable()
        {
            recoveryWinchPickupHoldRemaining = 0f;
            ResetRecoveryWinchMotion();
            ClearSpiderAnchor();
            ResetSpiderStride();
            openingDriveFaultInput = Vector2.zero;
            CurrentWaterFlow = Vector2.zero;
            CurrentWaterFlowVelocity = Vector2.zero;
            ResetClimbableContact();
            ClearHeavyPullMotion();
        }

        internal Vector2 BeginExternalTumble()
        {
            Vector2 capturedWorldVelocity = (Vector2)transform.up * CurrentSpeed
                                            + CurrentTerrainVelocity + CurrentWaterFlowVelocity + heavyReleaseVelocity
                                            + RecoveryWinchPullVelocity;
            if (IsSpiderAnchored || MovementMode != RobotMovementMode.Driven)
                return Vector2.zero;

            MovementMode = RobotMovementMode.ExternalTumble;
            ClearMotionForExternalControl();
            return capturedWorldVelocity;
        }

        public void SetArmInputCaptured(bool captured)
        {
            IsArmInputCaptured = captured
                                 && MovementMode == RobotMovementMode.Driven;
        }

        public void SetGrabResistance(float resistance)
        {
            float previous = GrabMovementMultiplier;
            GrabMovementMultiplier = 1f - Mathf.Clamp01(resistance);
            if (GrabMovementMultiplier < previous && previous > 0f)
            {
                float ratio = GrabMovementMultiplier / previous;
                CurrentSpeed *= ratio;
                CurrentTurnSpeed *= ratio;
                CurrentTerrainVelocity *= ratio;
                CurrentTerrainTurnSpeed *= ratio;
            }
            if (GrabMovementMultiplier > 0f) return;
            CurrentSpeed = 0f;
            CurrentTurnSpeed = 0f;
            CurrentTerrainVelocity = Vector2.zero;
            CurrentTerrainTurnSpeed = 0f;
        }

        public void SetPhotoModeInputLocked(bool locked)
        {
            IsPhotoModeInputLocked = locked
                                     && MovementMode
                                     == RobotMovementMode.Driven;
            if (!IsPhotoModeInputLocked)
                return;

            ClearHeavyPullMotion();
            ClearTerrainMotion();
            CurrentSpeed = 0f;
            CurrentTurnSpeed = 0f;
        }

        internal void MarkFallenPermanently()
        {
            MovementMode = RobotMovementMode.Fallen;
            ClearMotionForExternalControl();
        }

        internal void RestoreDrivenAfterCompletedTumble()
        {
            ClearMotionForExternalControl();
            IsArmInputCaptured = false;
            IsPhotoModeInputLocked = false;
            MovementMode = RobotMovementMode.Driven;
        }

        private void ClearMotionForExternalControl()
        {
            if (IsRecoveryWinchTumbleBlocked) StopRecoveryWinchPull();
            else ResetRecoveryWinchMotion();
            ClearSpiderAnchor();
            ClearDrivenMotion();
        }

        private void ClearDrivenMotion()
        {
            ResetSpiderStride();
            ClearSurfaceMotion();
            ClearHeavyPullMotion();
            HeavyPullMovementBlocked = false;
            wasSteering = false;
            CurrentThrottleIntent = 0f;
            CurrentThrottleInput = 0f;
            UnresistedMovementIntentWorld = Vector2.zero;
            CurrentSpeed = 0f;
            CurrentTurnSpeed = 0f;
        }

        // Driving through a doorway changes the supporting surface while the player keeps control.
        private void ClearSurfaceMotion()
        {
            CurrentWaterFlow = Vector2.zero;
            CurrentWaterFlowVelocity = Vector2.zero;
            ResetClimbableContact();
            ClearTerrainMotion();
            IsSlopeBlocked = false;
            CurrentTraversalResult = SlopeTraversalResult.NoData;
            CurrentWaterSpeedMultiplier = 1f;
        }

        private void ClearTerrainMotion()
        {
            CurrentTerrainTurnSpeed = 0f;
            CurrentTerrainVelocity = Vector2.zero;
            IsLevelThreeUnstable = false;
            IsAutoAligningDownhill = false;
            IsDownhillBoosted = false;
            ResetLevelThreeClimbFailureSequence();
            unstableLateralTarget = 0f;
            unstableLateralBlend = 0f;
            unstableLateralBlendVelocity = 0f;
            nextUnstableDirectionChangeTime = 0f;
            downhillHeadingRecoveryEndTime = 0f;
            downhillHeadingRecoveryDirection = Vector2.zero;
            pendingDownhillRecoveryFromLevelThreeSlip = false;
        }

        private void UpdateTurning(
            float steering,
            bool steeringLocked)
        {
            StepTurning(steering, steeringLocked, Time.deltaTime);
        }

        private float ActiveSteeringScale(out bool stationarySpider)
        {
            stationarySpider = false;
            if (SpiderAnchorBlocksSteering) return 0f;
            if (!HasSpiderLegs) return 1f;
            float motionSquared = Mathf.Max(Mathf.Max(CurrentSpeed * CurrentSpeed, CurrentTerrainVelocity.sqrMagnitude),
                Mathf.Max(CurrentWaterFlowVelocity.sqrMagnitude, heavyReleaseVelocity.sqrMagnitude));
            bool noDriveInput = CurrentThrottleInput == 0f;
            stationarySpider = noDriveInput && motionSquared == 0f;
            // Any effective throttle is a travelling turn. Ignore speed noise up to 0.001 world units/s.
            return noDriveInput && motionSquared <= 0.001f * 0.001f ? 1.30f : 0.595f;
        }

        internal void ReportArmSteering(float committedDegrees)
        {
            if (committedDegrees == 0f || !isActiveAndEnabled || IsMovementLocked || Time.timeScale == 0f) return;
            ActiveSteeringScale(out bool stationarySpider);
            if (stationarySpider) pendingArmPivotDegrees += committedDegrees;
        }

        private void StepTurning(float steering, bool steeringLocked, float deltaTime)
        {
            bool isSteering = !steeringLocked && !Mathf.Approximately(steering, 0f);
            // Only uninterrupted steering carries the reverse direction through a stop.
            if (Mathf.Approximately(CurrentSpeed, 0f) && (!wasSteering || !isSteering))
                lastMovingSpeedSign = 1f;
            wasSteering = isSteering;

            bool stationarySpider = false;
            float turnScale = steeringLocked ? 1f : ActiveSteeringScale(out stationarySpider);

            float targetTurnSpeed = steeringLocked
                ? 0f
                : steering * BaseTurnSpeed * turnScale;
            float turnChangeRate = TurnChangeRate(steeringLocked ? 0f : steering);
            CurrentTurnSpeed = Mathf.MoveTowards(
                CurrentTurnSpeed,
                targetTurnSpeed,
                turnChangeRate * turnScale * deltaTime);

            float reverseDirection = lastMovingSpeedSign;
            bool pivotInput = stationarySpider && isSteering;
            float previousHeading = pivotInput ? transform.eulerAngles.z : 0f;
            RotateSafely(-CurrentTurnSpeed * reverseDirection * deltaTime);
            if (stationarySpider)
            {
                // Consume the arm's separately committed boundary turn once. Opposite commands cancel.
                float degrees = pivotInput ? Mathf.DeltaAngle(previousHeading, transform.eulerAngles.z) : 0f;
                degrees += pendingArmPivotDegrees;
                if (degrees != 0f) RecordSpiderPivotTurn(degrees);
            }
            pendingArmPivotDegrees = 0f;
        }

        private Vector2 CalculateTerrainTargetVelocity(
            SlopeTraversalResult groundResult,
            float throttle,
            ref float topSpeedMultiplier,
            ref float accelerationBonus,
            ref float terrainVelocityAcceleration,
            out float targetTerrainTurnSpeed)
        {
            targetTerrainTurnSpeed = 0f;
            IsLevelThreeUnstable = false;
            IsDownhillBoosted = false;
            if (IsPhotoModeInputLocked) return Vector2.zero;
            if (!groundResult.HasData || traversalEvaluator == null)
            {
                RelaxUnstableDrift();
                terrainVelocityAcceleration = ScaleMotion(
                    terrainVelocityRecoveryAcceleration);
                return Vector2.zero;
            }

            Vector2 terrainVelocity = Vector2.zero;
            float levelTwoAngle = traversalEvaluator.LevelTwoUphillAngle;
            float levelThreeAngle = RecoveryWinchAssistsClimb ? RecoveryWinchAssistedClimbAngle : traversalEvaluator.LevelThreeUphillAngle;
            float directionalAngle = Mathf.Abs(groundResult.SignedSlopeAngle);
            UphillSlopeLevel surfaceLevel = ClassifyDrivenSurface(groundResult);

            if (surfaceLevel == UphillSlopeLevel.LevelTwo)
            {
                terrainVelocityAcceleration = ScaleMotion(
                    levelTwoSlideAcceleration);
                float levelTwoProgress = Mathf.InverseLerp(
                    levelTwoAngle,
                    levelThreeAngle,
                    directionalAngle);
                float slideSpeed = DriveSpeed(forwardSpeed)
                                   * levelTwoMaximumSlideSpeedFraction
                                   * levelTwoProgress;
                Vector2 slideVector = CalculateTractionAdjustedSlideVector(
                    groundResult.DownhillWorldDirection,
                    levelTwoPhysicalDownhillWeight,
                    levelTwoLateralSlipRetention);
                terrainVelocity += slideVector * slideSpeed;
            }
            else if (surfaceLevel == UphillSlopeLevel.LevelThree)
            {
                terrainVelocityAcceleration = ScaleMotion(
                    levelThreeSlideAcceleration);
                float effectiveLevelThreeAngle = Mathf.Max(
                    levelThreeAngle,
                    directionalAngle);
                float levelThreeProgress = Mathf.InverseLerp(
                    levelThreeAngle,
                    89f,
                    effectiveLevelThreeAngle);
                float slideFraction = Mathf.Lerp(
                    levelTwoMaximumSlideSpeedFraction,
                    levelThreeSlideSpeedFraction,
                    levelThreeProgress);
                Vector2 slideVector = CalculateTractionAdjustedSlideVector(
                    groundResult.DownhillWorldDirection,
                    levelThreePhysicalDownhillWeight,
                    1f);
                terrainVelocity += slideVector
                                   * DriveSpeed(forwardSpeed)
                                   * slideFraction
                                   * GetLevelThreeSlideMultiplier();
            }

            if (groundResult.SignedSlopeAngle >= levelTwoAngle)
            {
                if (groundResult.UphillLevel == UphillSlopeLevel.LevelTwo)
                {
                    float levelTwoProgress = Mathf.InverseLerp(
                        levelTwoAngle,
                        levelThreeAngle,
                        groundResult.MaximumUphillAngle);
                    topSpeedMultiplier = GetLevelTwoUphillSpeedMultiplier(levelTwoProgress);
                }
                else if (groundResult.UphillLevel == UphillSlopeLevel.LevelThree)
                {
                    topSpeedMultiplier = GetLevelThreeForwardSpeedMultiplier();
                }
            }

            float levelThreeInstability = GetLevelThreeInstability(
                groundResult,
                throttle);
            if (levelThreeInstability > 0f)
            {
                IsLevelThreeUnstable = true;
                UpdateUnstableDriftTarget();
                Vector2 crossSlopeDirection = new Vector2(
                    -groundResult.DownhillWorldDirection.y,
                    groundResult.DownhillWorldDirection.x);
                terrainVelocity += crossSlopeDirection
                                   * unstableLateralBlend
                                   * DriveSpeed(forwardSpeed)
                                   * levelThreeLateralDriftSpeedFraction
                                   * levelThreeInstability;
                targetTerrainTurnSpeed = unstableLateralBlend
                                         * ScaleMotion(levelThreeAngularDriftSpeed)
                                         * levelThreeInstability;
            }
            else
            {
                RelaxUnstableDrift();
            }

            if (surfaceLevel == UphillSlopeLevel.LevelOne)
            {
                terrainVelocityAcceleration = ScaleMotion(
                    terrainVelocityRecoveryAcceleration);
            }

            if (groundResult.SignedSlopeAngle < -downhillBoostStartAngle)
            {
                float downhillProgress = Mathf.InverseLerp(
                    downhillBoostStartAngle,
                    downhillFullBoostAngle,
                    groundResult.MaximumDownhillAngle);
                topSpeedMultiplier = Mathf.Max(
                    topSpeedMultiplier,
                    Mathf.Lerp(1f, downhillMaximumSpeedMultiplier, downhillProgress));
                accelerationBonus += ScaleMotion(downhillAccelerationBonus)
                                     * downhillProgress;
                IsDownhillBoosted = downhillProgress > 0f;
            }

            return terrainVelocity;
        }

        private float GetLevelTwoUphillSpeedMultiplier(float progress) =>
            Mathf.Lerp(1f, HasSpiderLegs ? 0.75f : levelTwoMinimumTopSpeedMultiplier, progress);

        private UphillSlopeLevel ClassifyDrivenSurface(SlopeTraversalResult groundResult) => RecoveryWinchAssistsClimb
            ? UphillSlopeLevel.LevelTwo
            : traversalEvaluator.ClassifyUphillSlope(groundResult.MaximumSurfaceSlopeAngle);

        private float GetLevelThreeForwardSpeedMultiplier()
        {
            if (!useLevelThreeClimbFailureSequence)
                return levelThreeForwardSpeedMultiplier;

            return CurrentLevelThreeClimbPhase switch
            {
                LevelThreeClimbFailurePhase.Grip =>
                    levelThreeGripForwardSpeedMultiplier,
                LevelThreeClimbFailurePhase.Strain => Mathf.Lerp(
                    levelThreeGripForwardSpeedMultiplier,
                    levelThreeStrainEndForwardSpeedMultiplier,
                    GetCurrentLevelThreePhaseProgress(levelThreeStrainDuration)),
                LevelThreeClimbFailurePhase.Slip => 0f,
                _ => levelThreeForwardSpeedMultiplier
            };
        }

        private float GetLevelThreeSlideMultiplier()
        {
            if (!useLevelThreeClimbFailureSequence)
                return 1f;

            return CurrentLevelThreeClimbPhase switch
            {
                LevelThreeClimbFailurePhase.Grip =>
                    levelThreeGripSlideMultiplier,
                LevelThreeClimbFailurePhase.Strain => Mathf.Lerp(
                    levelThreeGripSlideMultiplier,
                    1f,
                    GetCurrentLevelThreePhaseProgress(levelThreeStrainDuration)),
                _ => 1f
            };
        }

        private float GetLevelThreeInstability(
            SlopeTraversalResult groundResult,
            float throttle)
        {
            if (!useLevelThreeClimbFailureSequence)
            {
                return IsTryingToClimbLevelThree(groundResult, throttle)
                    ? 1f
                    : 0f;
            }

            return CurrentLevelThreeClimbPhase switch
            {
                LevelThreeClimbFailurePhase.Strain => Mathf.Lerp(
                    0.15f,
                    1f,
                    GetCurrentLevelThreePhaseProgress(levelThreeStrainDuration)),
                LevelThreeClimbFailurePhase.Slip => 1f,
                _ => 0f
            };
        }

        private float GetCurrentLevelThreePhaseProgress(float duration)
        {
            return Mathf.Clamp01(
                (Time.time - levelThreeClimbPhaseStartTime)
                / Mathf.Max(0.05f, duration));
        }

        private Vector2 CalculateTractionAdjustedSlideVector(
            Vector2 physicalDownhillDirection,
            float physicalDownhillWeight,
            float lateralSlipRetention)
        {
            if (physicalDownhillDirection.sqrMagnitude < 0.000001f)
                return Vector2.zero;

            Vector2 downhill = physicalDownhillDirection.normalized;
            Vector2 bodyForward = ((Vector2)transform.up).normalized;
            Vector2 bodyAxisDownhill = bodyForward
                                       * Vector2.Dot(downhill, bodyForward);
            float physicalWeight = Mathf.Clamp01(physicalDownhillWeight);
            Vector2 blendedSlide = bodyAxisDownhill * (1f - physicalWeight)
                                   + downhill * physicalWeight;

            Vector2 longitudinal = bodyForward
                                   * Vector2.Dot(blendedSlide, bodyForward);
            Vector2 lateral = blendedSlide - longitudinal;
            return longitudinal + lateral * Mathf.Clamp01(lateralSlipRetention);
        }

        private void ApplyLevelTwoLateralGrip(
            SlopeTraversalResult groundResult,
            Vector2 targetTerrainVelocity)
        {
            if (IsAutoAligningDownhill
                || !groundResult.HasData
                || traversalEvaluator == null
                || ClassifyDrivenSurface(groundResult) != UphillSlopeLevel.LevelTwo)
            {
                return;
            }

            Vector2 bodyForward = ((Vector2)transform.up).normalized;
            Vector2 currentLongitudinal = bodyForward
                                          * Vector2.Dot(
                                              CurrentTerrainVelocity,
                                              bodyForward);
            Vector2 currentLateral = CurrentTerrainVelocity
                                     - currentLongitudinal;
            Vector2 targetLongitudinal = bodyForward
                                         * Vector2.Dot(
                                             targetTerrainVelocity,
                                             bodyForward);
            Vector2 targetLateral = targetTerrainVelocity
                                    - targetLongitudinal;
            Vector2 correctedLateral = Vector2.MoveTowards(
                currentLateral,
                targetLateral,
                ScaleMotion(levelTwoLateralGripAcceleration) * Time.deltaTime);
            CurrentTerrainVelocity = currentLongitudinal + correctedLateral;
        }

        private void UpdateLevelThreeClimbFailureSequence(
            SlopeTraversalResult groundResult,
            float throttle)
        {
            if (RecoveryWinchAssistsClimb || !useLevelThreeClimbFailureSequence
                || IsAutoAligningDownhill
                || traversalEvaluator == null
                || !groundResult.HasData)
            {
                ResetLevelThreeClimbFailureSequence();
                return;
            }

            bool onLevelThreeSurface = traversalEvaluator.ClassifyUphillSlope(
                                           groundResult.MaximumSurfaceSlopeAngle)
                                       == UphillSlopeLevel.LevelThree;
            bool tryingToClimb = IsTryingToClimbLevelThree(
                groundResult,
                throttle);

            switch (CurrentLevelThreeClimbPhase)
            {
                case LevelThreeClimbFailurePhase.None:
                    if (tryingToClimb)
                    {
                        EnterLevelThreeClimbPhase(
                            LevelThreeClimbFailurePhase.Grip);
                    }
                    break;

                case LevelThreeClimbFailurePhase.Grip:
                    if (!onLevelThreeSurface)
                    {
                        ResetLevelThreeClimbFailureSequence();
                    }
                    else if (!tryingToClimb
                             || GetCurrentLevelThreePhaseProgress(
                                 levelThreeGripDuration) >= 1f)
                    {
                        EnterLevelThreeClimbPhase(
                            tryingToClimb
                                ? LevelThreeClimbFailurePhase.Strain
                                : LevelThreeClimbFailurePhase.Slip);
                    }
                    break;

                case LevelThreeClimbFailurePhase.Strain:
                    if (!onLevelThreeSurface)
                    {
                        ResetLevelThreeClimbFailureSequence();
                    }
                    else if (!tryingToClimb
                             || GetCurrentLevelThreePhaseProgress(
                                 levelThreeStrainDuration) >= 1f)
                    {
                        EnterLevelThreeClimbPhase(
                            LevelThreeClimbFailurePhase.Slip);
                    }
                    break;

                case LevelThreeClimbFailurePhase.Slip:
                    if (GetCurrentLevelThreePhaseProgress(
                            levelThreeSlipDuration) >= 1f)
                    {
                        pendingDownhillRecoveryFromLevelThreeSlip = true;
                        ResetLevelThreeClimbFailureSequence();
                    }
                    break;
            }
        }

        private void EnterLevelThreeClimbPhase(
            LevelThreeClimbFailurePhase phase)
        {
            CurrentLevelThreeClimbPhase = phase;
            levelThreeClimbPhaseStartTime = Time.time;
            CurrentTurnSpeed = 0f;
            if (phase == LevelThreeClimbFailurePhase.Slip)
                CurrentSpeed = 0f;
        }

        private void ResetLevelThreeClimbFailureSequence()
        {
            CurrentLevelThreeClimbPhase = LevelThreeClimbFailurePhase.None;
            levelThreeClimbPhaseStartTime = 0f;
        }

        private static bool IsTryingToClimbLevelThree(
            SlopeTraversalResult groundResult,
            float throttle)
        {
            return groundResult.HasData
                   && Mathf.Abs(throttle) > 0.01f
                   && groundResult.SignedSlopeAngle > 0f
                   && groundResult.UphillLevel == UphillSlopeLevel.LevelThree;
        }

        private void UpdateDownhillHeadingRecoveryState(
            bool shouldStartRecovery,
            SlopeTraversalResult groundResult)
        {
            if (!automaticallyAlignDownhillAfterLevelThreeSlip)
            {
                IsAutoAligningDownhill = false;
                return;
            }

            if (IsLevelThreeUnstable)
            {
                IsAutoAligningDownhill = false;
                return;
            }

            bool hasUsableDownhillDirection = groundResult.HasData
                                              && groundResult.DownhillWorldDirection
                                                  .sqrMagnitude > 0.000001f;

            if (shouldStartRecovery
                && hasUsableDownhillDirection)
            {
                IsAutoAligningDownhill = true;
                downhillHeadingRecoveryEndTime = Time.time
                                                   + downhillHeadingRecoveryDuration;
                downhillHeadingRecoveryDirection =
                    groundResult.DownhillWorldDirection.normalized;
                CurrentSpeed = 0f;
                CurrentTurnSpeed = 0f;
                CurrentTerrainTurnSpeed = 0f;
            }

            if (IsAutoAligningDownhill && hasUsableDownhillDirection)
            {
                downhillHeadingRecoveryDirection = Vector2.Lerp(
                        downhillHeadingRecoveryDirection,
                        groundResult.DownhillWorldDirection.normalized,
                        1f - Mathf.Exp(-12f * Time.deltaTime))
                    .normalized;
            }
            else if (IsAutoAligningDownhill)
            {
                IsAutoAligningDownhill = false;
            }
        }

        private void ExpireDownhillHeadingRecoveryIfNeeded()
        {
            if (IsAutoAligningDownhill
                && Time.time >= downhillHeadingRecoveryEndTime)
            {
                IsAutoAligningDownhill = false;
            }
        }

        private void ApplyDownhillSlideDirectionRecovery()
        {
            if (!IsAutoAligningDownhill
                || downhillHeadingRecoveryDirection.sqrMagnitude < 0.000001f)
            {
                return;
            }

            Vector2 downhill = downhillHeadingRecoveryDirection.normalized;
            float downhillSpeed = Mathf.Max(
                0f,
                Vector2.Dot(CurrentTerrainVelocity, downhill));
            Vector2 downhillVelocity = downhill * downhillSpeed;
            Vector2 lateralVelocity = CurrentTerrainVelocity - downhillVelocity;
            lateralVelocity = Vector2.MoveTowards(
                lateralVelocity,
                Vector2.zero,
                ScaleMotion(downhillSlideLateralDamping) * Time.deltaTime);
            CurrentTerrainVelocity = downhillVelocity + lateralVelocity;
        }

        private void ApplyDownhillHeadingRecovery()
        {
            if (!IsAutoAligningDownhill
                || downhillHeadingRecoveryDirection.sqrMagnitude < 0.000001f)
            {
                return;
            }

            Vector2 downhill = downhillHeadingRecoveryDirection.normalized;
            float targetAngle = Mathf.Atan2(downhill.y, downhill.x)
                                * Mathf.Rad2Deg
                                - 90f;
            float currentAngle = transform.eulerAngles.z;
            float alignedAngle = Mathf.MoveTowardsAngle(
                currentAngle,
                targetAngle,
                ScaleMotion(downhillHeadingAlignmentSpeed) * Time.deltaTime);
            RotateSafely(Mathf.DeltaAngle(currentAngle, alignedAngle));
        }

        private void UpdateUnstableDriftTarget()
        {
            if (Time.time >= nextUnstableDirectionChangeTime)
            {
                bool instabilityJustStarted = Mathf.Approximately(
                    unstableLateralTarget,
                    0f);
                unstableLateralTarget = Random.value < 0.5f ? -1f : 1f;
                if (instabilityJustStarted
                    && Mathf.Abs(unstableLateralBlend)
                    < levelThreeInitialLateralDriftStrength)
                {
                    unstableLateralBlend = unstableLateralTarget
                                           * levelThreeInitialLateralDriftStrength;
                }
                float intervalVariation = Random.Range(0.65f, 1.35f);
                nextUnstableDirectionChangeTime = Time.time
                                                  + levelThreeDriftDirectionChangeInterval
                                                  * intervalVariation;
            }

            unstableLateralBlend = Mathf.SmoothDamp(
                unstableLateralBlend,
                unstableLateralTarget,
                ref unstableLateralBlendVelocity,
                levelThreeDriftSmoothing);
        }

        private void RelaxUnstableDrift()
        {
            unstableLateralTarget = 0f;
            unstableLateralBlend = Mathf.SmoothDamp(
                unstableLateralBlend,
                0f,
                ref unstableLateralBlendVelocity,
                levelThreeDriftSmoothing);
        }

        private void HardStop(SlopeTraversalResult result)
        {
            CurrentWaterFlowVelocity = Vector2.zero;
            ClearHeavyPullMotion();
            CurrentSpeed = 0f;
            CurrentTerrainTurnSpeed = 0f;
            CurrentTerrainVelocity = Vector2.zero;
            IsSlopeBlocked = true;
            IsLevelThreeUnstable = false;
            IsAutoAligningDownhill = false;
            IsDownhillBoosted = false;
            ResetLevelThreeClimbFailureSequence();
            downhillHeadingRecoveryEndTime = 0f;
            downhillHeadingRecoveryDirection = Vector2.zero;
            pendingDownhillRecoveryFromLevelThreeSlip = false;
            CurrentTraversalResult = result;
            RelaxUnstableDrift();
        }

        private float DetermineProbeSign(float throttle)
        {
            if (Mathf.Abs(throttle) > 0.01f)
                return Mathf.Sign(throttle);
            if (Mathf.Abs(CurrentSpeed) > 0.05f)
                return Mathf.Sign(CurrentSpeed);
            return 1f;
        }

        private static float ReadKeyboardAxis(
            KeyCode negativeKey,
            KeyCode negativeAlternate,
            KeyCode positiveKey,
            KeyCode positiveAlternate)
        {
            bool negative = Input.GetKey(negativeKey) || Input.GetKey(negativeAlternate);
            bool positive = Input.GetKey(positiveKey) || Input.GetKey(positiveAlternate);
            return (positive ? 1f : 0f) - (negative ? 1f : 0f);
        }

        private static float SelectStrongerInput(float first, float second)
        {
            return Mathf.Abs(first) >= Mathf.Abs(second) ? first : second;
        }

        private float ReadDriveSteering(bool armInputCaptured, bool useDriveTriggers, out float stickThrottle)
        {
            float keyboard = ReadKeyboardAxis(KeyCode.A, KeyCode.None, KeyCode.D, KeyCode.None);
            // L3 reserves the left stick for the arm. Right stick steers while the triggers drive.
            float stickX = armInputCaptured ? AdaptiveLegacyGamepadInput.ReadRightStick().x : AdaptiveLegacyGamepadInput.ReadSteering();
            stickThrottle = 0f;
            if (useDriveTriggers)
                return SelectStrongerInput(keyboard, ApplyAxisDeadZone(stickX, stickDeadZone));

            Vector2 stick = ApplyRadialDeadZone(new Vector2(stickX, AdaptiveLegacyGamepadInput.ReadMove()));
            stickThrottle = stick.y;
            return SelectStrongerInput(keyboard, stick.x);
        }

        private Vector2 ApplyRadialDeadZone(Vector2 value)
        {
            float magnitude = value.magnitude;
            if (magnitude <= stickDeadZone)
                return Vector2.zero;

            float remappedMagnitude = Mathf.InverseLerp(stickDeadZone, 1f, magnitude);
            return value.normalized * remappedMagnitude;
        }

        private static float ApplyAxisDeadZone(float value, float deadZone)
        {
            float magnitude = Mathf.Abs(value);
            if (magnitude <= deadZone)
                return 0f;

            float remappedMagnitude = Mathf.InverseLerp(deadZone, 1f, magnitude);
            return Mathf.Sign(value) * remappedMagnitude;
        }

        private float GetSpeedChangeRate(float throttle, float targetSpeed) =>
            GetSpeedChangeRate(throttle, targetSpeed, CurrentSpeed, UnloadedCruiseSpeed(targetSpeed < 0f));

        private float GetSpeedChangeRate(float throttle, float targetSpeed, float currentSpeed, float relevantTopSpeed)
        {
            if (Mathf.Approximately(throttle, 0f))
                return ScaleMotion(coastDeceleration);

            bool isBraking = !Mathf.Approximately(currentSpeed, 0f)
                             && Mathf.Sign(targetSpeed) != Mathf.Sign(currentSpeed);
            if (isBraking)
                return ScaleMotion(brakingDeceleration);

            float normalizedSpeed = relevantTopSpeed > 0f
                ? Mathf.Clamp01(Mathf.Abs(currentSpeed) / relevantTopSpeed)
                : 0f;

            return ScaleMotion(
                Mathf.Lerp(launchAcceleration, runningAcceleration, normalizedSpeed));
        }

        private float TurnChangeRate(float steering) =>
            ScaleMotion(Mathf.Approximately(steering, 0f) ? turnDeceleration : turnAcceleration);

        internal void ReadDroneFlightInput(out Vector2 movement, out float lift)
        {
            Vector2 stick = ApplyRadialDeadZone(AdaptiveLegacyGamepadInput.ReadLeftStick());
            float sideways = SelectStrongerInput(ReadKeyboardAxis(KeyCode.A, KeyCode.None, KeyCode.D, KeyCode.None), stick.x);
            float forward = SelectStrongerInput(ReadKeyboardAxis(KeyCode.S, KeyCode.None, KeyCode.W, KeyCode.None), stick.y);
            movement = Vector2.ClampMagnitude(new Vector2(sideways, forward), 1f);
            lift = SelectStrongerInput(ReadKeyboardAxis(KeyCode.Q, KeyCode.None, KeyCode.E, KeyCode.None),
                ApplyAxisDeadZone(AdaptiveLegacyGamepadInput.ReadRightStick().y, stickDeadZone));
        }

        internal float TrackForwardSpeed => DriveSpeed(forwardSpeed);

        internal Vector2 StepDroneFlightDrive(Vector2 movement, Vector2 currentVelocity, float dt)
        {
            float throttle = movement.magnitude;
            float longitudinalSpeed = movement.y < 0f ? DriveSpeed(reverseSpeed) : TrackForwardSpeed;
            Vector2 targetVelocity = new Vector2(movement.x * TrackForwardSpeed, movement.y * longitudinalSpeed);
            float targetSpeed = targetVelocity.magnitude;
            float directedSpeed = Vector2.Dot(currentVelocity, targetVelocity.normalized);
            float topSpeed = throttle > 0f ? targetSpeed / throttle : 0f;
            float changeRate = GetSpeedChangeRate(throttle, targetSpeed, directedSpeed, topSpeed);
            return Vector2.MoveTowards(currentVelocity, targetVelocity, changeRate * dt);
        }

        private void UpdateWaterFlow(float deltaTime)
        {
            CurrentWaterFlow = Vector2.zero;
            MapTestSceneController map = traversalEvaluator != null ? traversalEvaluator.Map : null;
            Vector2 flow = Vector2.zero;
            bool inWater = !IgnoreCollisionAndTerrain && !HasTowerSupport && !CurrentClimbableSurface.IsActive
                && map != null && map.TrySampleStaticWaterFlowWorldPosition(transform.position, out flow);
            if (inWater)
            {
                // Exact integration of dv/dt = current force - drag * velocity.
                CurrentWaterFlow = flow;
                float drag = waterFlowDrag;
                Vector2 terminalVelocity = flow * ScaleMotion(waterFlowForceMultiplier)
                    * GrabMovementMultiplier / drag;
                CurrentWaterFlowVelocity = Vector2.Lerp(CurrentWaterFlowVelocity,
                    terminalVelocity, 1f - Mathf.Exp(-drag * deltaTime));
            }
            else
            {
                CurrentWaterFlowVelocity = Vector2.MoveTowards(CurrentWaterFlowVelocity,
                    Vector2.zero, ScaleMotion(coastDeceleration) * deltaTime);
            }
        }

        private float CalculateStaticWaterSpeedMultiplier()
        {
            if (HasTowerSupport || traversalEvaluator == null
                || !traversalEvaluator.TrySamplePassableStaticWater(
                    transform.position,
                    out float depthMeters,
                    out float maximumPassableDepthMeters))
            {
                return 1f;
            }

            float normalizedDepth = maximumPassableDepthMeters > 0.0001f
                ? Mathf.Clamp01(depthMeters / maximumPassableDepthMeters)
                : 1f;
            float speedReduction = Mathf.Lerp(
                shallowWaterSpeedReduction,
                deepWaterSpeedReduction,
                normalizedDepth);
            return 1f - Mathf.Clamp01(speedReduction);
        }

        private float ScaleMotion(float value)
        {
            return value * overallMotionScale;
        }

        private void OnValidate()
        {
            MarkBodyDirty();
            overallMotionScale = Mathf.Clamp(overallMotionScale, 0f, 2f);
            stickDeadZone = Mathf.Clamp(stickDeadZone, 0f, 0.9f);
            triggerDeadZone = Mathf.Clamp(triggerDeadZone, 0f, 0.9f);
            forwardSpeed = Mathf.Max(0f, forwardSpeed);
            reverseSpeed = Mathf.Max(0f, reverseSpeed);
            turnSpeed = Mathf.Max(0f, turnSpeed);
            turnAcceleration = Mathf.Max(0f, turnAcceleration);
            turnDeceleration = Mathf.Max(0f, turnDeceleration);
            launchAcceleration = Mathf.Max(0f, launchAcceleration);
            runningAcceleration = Mathf.Max(0f, runningAcceleration);
            coastDeceleration = Mathf.Max(0f, coastDeceleration);
            brakingDeceleration = Mathf.Max(0f, brakingDeceleration);
            levelTwoMinimumTopSpeedMultiplier = Mathf.Clamp(
                levelTwoMinimumTopSpeedMultiplier,
                0.05f,
                1f);
            levelThreeForwardSpeedMultiplier = Mathf.Clamp01(
                levelThreeForwardSpeedMultiplier);
            levelTwoMaximumSlideSpeedFraction = Mathf.Clamp01(
                levelTwoMaximumSlideSpeedFraction);
            levelTwoSlideAcceleration = Mathf.Max(0f, levelTwoSlideAcceleration);
            levelTwoPhysicalDownhillWeight = Mathf.Clamp01(
                levelTwoPhysicalDownhillWeight);
            levelTwoLateralSlipRetention = Mathf.Clamp01(
                levelTwoLateralSlipRetention);
            levelTwoLateralGripAcceleration = Mathf.Max(
                0f,
                levelTwoLateralGripAcceleration);
            levelThreeSlideSpeedFraction = Mathf.Max(
                levelTwoMaximumSlideSpeedFraction,
                levelThreeSlideSpeedFraction);
            levelThreePhysicalDownhillWeight = Mathf.Clamp01(
                levelThreePhysicalDownhillWeight);
            levelThreeSlideAcceleration = Mathf.Max(0f, levelThreeSlideAcceleration);
            levelThreeLateralDriftSpeedFraction = Mathf.Max(
                0f,
                levelThreeLateralDriftSpeedFraction);
            levelThreeInitialLateralDriftStrength = Mathf.Clamp01(
                levelThreeInitialLateralDriftStrength);
            levelThreeDriftDirectionChangeInterval = Mathf.Max(
                0.1f,
                levelThreeDriftDirectionChangeInterval);
            levelThreeDriftSmoothing = Mathf.Max(0.01f, levelThreeDriftSmoothing);
            levelThreeGripDuration = Mathf.Max(0.05f, levelThreeGripDuration);
            levelThreeGripForwardSpeedMultiplier = Mathf.Clamp01(
                levelThreeGripForwardSpeedMultiplier);
            levelThreeGripSlideMultiplier = Mathf.Clamp01(
                levelThreeGripSlideMultiplier);
            levelThreeStrainDuration = Mathf.Max(0.05f, levelThreeStrainDuration);
            levelThreeStrainEndForwardSpeedMultiplier = Mathf.Clamp01(
                levelThreeStrainEndForwardSpeedMultiplier);
            levelThreeSlipDuration = Mathf.Max(0.05f, levelThreeSlipDuration);
            levelThreeAngularDriftSpeed = Mathf.Max(
                0f,
                levelThreeAngularDriftSpeed);
            levelThreeAngularDriftAcceleration = Mathf.Max(
                0f,
                levelThreeAngularDriftAcceleration);
            levelThreeAngularRecoveryAcceleration = Mathf.Max(
                0f,
                levelThreeAngularRecoveryAcceleration);
            downhillHeadingAlignmentSpeed = Mathf.Max(
                0f,
                downhillHeadingAlignmentSpeed);
            downhillHeadingRecoveryDuration = Mathf.Max(
                0.05f,
                downhillHeadingRecoveryDuration);
            downhillSlideLateralDamping = Mathf.Max(
                0f,
                downhillSlideLateralDamping);
            terrainVelocityRecoveryAcceleration = Mathf.Max(
                0f,
                terrainVelocityRecoveryAcceleration);
            downhillBoostStartAngle = Mathf.Clamp(downhillBoostStartAngle, 0f, 88f);
            downhillFullBoostAngle = Mathf.Clamp(
                downhillFullBoostAngle,
                downhillBoostStartAngle + 0.1f,
                89f);
            downhillMaximumSpeedMultiplier = Mathf.Max(
                1f,
                downhillMaximumSpeedMultiplier);
            downhillAccelerationBonus = Mathf.Max(0f, downhillAccelerationBonus);
            waterFlowForceMultiplier = Mathf.Max(0f, waterFlowForceMultiplier);
            waterFlowDrag = Mathf.Max(0.01f, waterFlowDrag);
            shallowWaterSpeedReduction = Mathf.Clamp01(
                shallowWaterSpeedReduction);
            deepWaterSpeedReduction = Mathf.Clamp(
                deepWaterSpeedReduction,
                shallowWaterSpeedReduction,
                1f);
        }
    }
}
