using AnimalGame.AnimalDebug;
using AnimalGame.MapTest;
using AnimalGame.RobotArm;
using AnimalGame.Save;
using AnimalGame.Tutorial;
using AnimalGame.World;
using UnityEngine;
using GameMainUI = AnimalGame.MainUI.MainUI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AnimalGame.RobotMap
{
    public enum RobotBackModule : byte { None, RecoveryWinch }

    public sealed partial class RobotMover
    {
        public const float RecoveryWinchRangeMeters = 35f;
        private const float RecoveryWinchPickupMeters = 3f;
        private const float RecoveryWinchPickupHoldSeconds = .4f;
        private const float RecoveryWinchPullScale = .8f;
        private const float RecoveryWinchTensionEaseMeters = .5f;
        private const float RecoveryWinchAssistDirectionDot = .7071068f;
        internal const float RecoveryWinchAssistedClimbAngle = 70f;

        private bool recoveryWinchYWasHeld;
        private float recoveryWinchPickupHoldRemaining;
        private float recoveryWinchSpeed;

        public RobotBackModule EquippedBackModule => SaveSystem.Current?.equippedBackModule ?? RobotBackModule.None;
        internal Vector2? RecoveryWinchAnchorWorld { get; private set; }
        internal bool IsRecoveryWinchPulling { get; private set; }
        internal bool RecoveryWinchAssistsClimb { get; private set; }
        internal Vector2 RecoveryWinchPullVelocity { get; private set; }
        private bool IsRecoveryWinchTumbleBlocked => IsExternallyTumbling || IsPermanentlyFallen || balanceController?.IsTippedOver == true;

        internal Vector2 RecoveryWinchTensionWorld
        {
            get
            {
                if (!IsRecoveryWinchPulling || RecoveryWinchAnchorWorld is not Vector2 anchor || SpiderAnchorBlocksSteering
                    || HasTowerSupport || IsMovementLocked || IsPhotoModeInputLocked || !CanUseRecoveryWinch())
                    return Vector2.zero;
                Vector2 offset = anchor - (Vector2)transform.position;
                return offset.normalized * Mathf.Clamp01(RecoveryWinchDistance(offset) / RecoveryWinchTensionEaseMeters);
            }
        }

        public void EquipBackModule(RobotBackModule module)
        {
            if (module == EquippedBackModule) return;
            SaveSystem.SetEquippedBackModule(module);
            RecallRecoveryWinch();
            recoveryWinchYWasHeld = module == RobotBackModule.RecoveryWinch && ReadRecoveryWinchButton();
        }

        internal bool CanUseRecoveryWinch()
        {
            if (Time.deltaTime <= 0f || !isActiveAndEnabled || traversalEvaluator?.IsInitialized != true
                || IsRecoveryWinchTumbleBlocked || IgnoreCollisionAndTerrain || GameMainUI.BlocksGameplay || DebugUI.BlocksOtherPanels
                || TutorialTipOverLesson.BlocksGameplayForReading(gameObject)) return false;

            var hud = GameMainUI.Active;
            var bootstrap = HeightMapPlayerSceneBootstrap.inst;
            if ((hud != null && (hud.IsInventoryOpen || hud.InventoryProgress > .001f))
                || (bootstrap != null && bootstrap.photoResultUi != null && bootstrap.photoResultUi.IsResultVisible)) return false;

            // Deployment needs a grounded, free body. Once deployed, tension can be toggled during movement and slips.
            if (RecoveryWinchAnchorWorld.HasValue) return true;
            return !HasTowerSupport && !IsMovementLocked && !IsPhotoModeInputLocked && !animalCombat.IsDisplaced
                && !GoalModuleReprogramming.LocksMovement(this) && !FieldSampleCaseInteractor.BlocksDriving
                && (armController == null || (armController.HeldObject == null && !armController.StationPlugActive
                    && !armController.CaseSearchActive && armController.State != RobotArmState.Recycling))
                && (!TryGetComponent(out RobotHeightMotionDetector heightMotion) || !heightMotion.IsAirborne);
        }

        internal bool CanPlantRecoveryWinch => traversalEvaluator.CanPlantRecoveryWinch(transform.position, Forward);

        internal bool CanPickUpRecoveryWinch(Vector2 anchor)
        {
            Vector2 offset = anchor - (Vector2)transform.position;
            float distance = RecoveryWinchDistance(offset);
            if (distance > RecoveryWinchPickupMeters + .0001f) return false;
            if (distance <= .0001f) return true;

            MapTestSceneController map = traversalEvaluator.Map;
            var reach = InteractionShape.Capsule(InteractionShape.ToQuery(transform.position, map),
                InteractionShape.ToQuery(anchor, map), .015f);
            return !WorldInteractionQuery.Query(reach, InteractionPushPlan.Solids, map, gameObject.scene, ignore: transform);
        }

        private static bool ReadRecoveryWinchButton()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current?.yKey.isPressed == true) return true;
#endif
            return Input.GetKey(KeyCode.Y) || AdaptiveLegacyGamepadInput.IsNorthFaceButtonHeld();
        }

        private void UpdateRecoveryWinchInput()
        {
            RecoveryWinchPullVelocity = Vector2.zero;
            RecoveryWinchAssistsClimb = false;
            if (EquippedBackModule != RobotBackModule.RecoveryWinch)
            {
                if (RecoveryWinchAnchorWorld.HasValue) RecallRecoveryWinch();
                return;
            }

            StepRecoveryWinchInput(ReadRecoveryWinchButton(), CanUseRecoveryWinch(), Time.deltaTime);
        }

        private void StepRecoveryWinchInput(bool held, bool allowed, float deltaTime)
        {
            bool pressed = held && !recoveryWinchYWasHeld;
            recoveryWinchYWasHeld = held;
            if (RecallWinchIfOutOfRange()) return;

            if (IsRecoveryWinchTumbleBlocked)
            {
                StopRecoveryWinchPull();
                return;
            }
            if (!allowed) ResetRecoveryWinchMotion();
            if (!held || !allowed)
            {
                recoveryWinchPickupHoldRemaining = 0f;
                return;
            }

            if (RecoveryWinchAnchorWorld is not Vector2 anchor)
            {
                if (pressed && CanPlantRecoveryWinch) RecoveryWinchAnchorWorld = transform.position;
                return;
            }

            if (pressed)
            {
                if (IsRecoveryWinchPulling) StopRecoveryWinchPull();
                else
                {
                    IsRecoveryWinchPulling = true;
                    if (SpiderAnchorBlocksSteering) RequestSpiderAnchorRelease();
                }
                recoveryWinchPickupHoldRemaining = CanPickUpRecoveryWinch(anchor) ? RecoveryWinchPickupHoldSeconds : 0f;
                return;
            }

            if (recoveryWinchPickupHoldRemaining <= 0f) return;
            if (!CanPickUpRecoveryWinch(anchor))
            {
                recoveryWinchPickupHoldRemaining = 0f;
                return;
            }
            recoveryWinchPickupHoldRemaining -= deltaTime;
            if (recoveryWinchPickupHoldRemaining <= .0001f) RecallRecoveryWinch();
        }

        private bool IsDriveAlignedWithRecoveryWinch(float throttle)
        {
            if (!IsRecoveryWinchPulling || Mathf.Abs(throttle) <= .01f) return false;
            Vector2 driveDirection = Forward * Mathf.Sign(throttle);
            return Vector2.Dot(driveDirection, RecoveryWinchTensionWorld.normalized) >= RecoveryWinchAssistDirectionDot;
        }

        private SlopeTraversalResult ApplyRecoveryWinchClimbSupport(SlopeTraversalResult surface, bool driveAligned)
        {
            if (!driveAligned || !surface.HasData || surface.RequiresHardStop || surface.SignedSlopeAngle <= 0f
                || surface.MaximumSurfaceSlopeAngle < traversalEvaluator.LevelThreeUphillAngle
                || surface.MaximumSurfaceSlopeAngle > RecoveryWinchAssistedClimbAngle + .001f)
                return surface;

            RecoveryWinchAssistsClimb = true;
            IsAutoAligningDownhill = false;
            downhillHeadingRecoveryEndTime = 0f;
            pendingDownhillRecoveryFromLevelThreeSlip = false;
            return surface.WithSupportedClimb();
        }

        private void ApplyRecoveryWinchPull(float deltaTime)
        {
            if (!IsRecoveryWinchPulling || GrabMovementMultiplier <= 0f) return;

            Vector2 tension = RecoveryWinchTensionWorld;
            if (tension.sqrMagnitude <= .000001f) return;
            // Use a fraction of a Level Two slide for displacement, with independent balance tension.
            float maximumSpeed = DriveSpeed(forwardSpeed) * levelTwoMaximumSlideSpeedFraction * RecoveryWinchPullScale;
            float speed = Mathf.MoveTowards(recoveryWinchSpeed, maximumSpeed,
                ScaleMotion(levelTwoSlideAcceleration) * RecoveryWinchPullScale * deltaTime);
            float travel = (recoveryWinchSpeed + speed) * .5f * deltaTime * GrabMovementMultiplier;
            recoveryWinchSpeed = speed;
            Vector2 start = transform.position;
            Vector2 offset = RecoveryWinchAnchorWorld.Value - start;
            Vector2 displacement = Vector2.ClampMagnitude(tension * travel, offset.magnitude);

            SlopeTraversalResult path = traversalEvaluator.EvaluateImmediateSafety(start, tension.normalized, true);
            if (!path.HasData || (!path.IsPassable && !(RecoveryWinchAssistsClimb && path.BlockReason == TraversalBlockReason.Slope
                && path.MaximumSurfaceSlopeAngle <= RecoveryWinchAssistedClimbAngle + .001f))) return;

            // Resolve tension independently so a blocked cable cannot cancel the driver's move.
            Transform heldRoot = armController != null ? armController.HeldMotionRoot : null;
            if (!TryCommitTranslation(ref displacement, heldRoot, drivenMotion: false)) return;
            RecoveryWinchPullVelocity = displacement / deltaTime;
            lastCommittedPosition = transform.position;
            TrackClimbableMotion(start, displacement, traversalEvaluator.Map, BodyRadiusInQuery(traversalEvaluator.Map));
            RefreshClimbableSurface();
        }

        private float RecoveryWinchDistance(Vector2 worldOffset) =>
            (worldOffset / InteractionShape.WorldUnitsPerQueryUnit(traversalEvaluator.Map)).magnitude;

        private bool RecallWinchIfOutOfRange()
        {
            if (RecoveryWinchAnchorWorld is not Vector2 anchor
                || RecoveryWinchDistance(anchor - (Vector2)transform.position) <= RecoveryWinchRangeMeters + .0001f)
                return false;
            RecallRecoveryWinch();
            return true;
        }

        private void RecallRecoveryWinch()
        {
            RecoveryWinchAnchorWorld = null;
            StopRecoveryWinchPull();
        }

        private void StopRecoveryWinchPull()
        {
            IsRecoveryWinchPulling = false;
            recoveryWinchPickupHoldRemaining = 0f;
            ResetRecoveryWinchMotion();
        }

        private void ResetRecoveryWinchMotion()
        {
            RecoveryWinchAssistsClimb = false;
            RecoveryWinchPullVelocity = Vector2.zero;
            recoveryWinchSpeed = 0f;
        }
    }
}
