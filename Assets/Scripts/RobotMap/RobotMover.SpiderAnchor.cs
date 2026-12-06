using System;
using AnimalGame.MapTest;
using UnityEngine;

namespace AnimalGame.RobotMap
{
    internal enum SpiderAnchorPhase { Stowed, Deploying, Braking, Anchored, Lifting, Folding }

    public sealed partial class RobotMover
    {
        internal const float SpiderAnchorWindupSeconds = .40f;
        internal const float SpiderAnchorBrakingSeconds = .28f;
        internal const float SpiderAnchorRockSeconds = .90f;
        internal const float SpiderAnchorLiftSeconds = .14f;
        internal const float SpiderAnchorFoldSeconds = .26f;
        private const float SpiderAnchorChordGraceSeconds = .10f;
        private const float SpiderAnchorMaximumBrakingDistanceInDiameters = .10f;

        [Flags]
        private enum DriveTrigger { None = 0, Left = 1, Right = 2, Both = Left | Right }

        internal SpiderAnchorPhase AnchorPhase { get; private set; }
        internal float AnchorPhaseSeconds { get; private set; }
        internal Pose AnchorPlantPose { get; private set; }
        internal Pose AnchorLiftPose { get; private set; }
        internal float AnchorCancelledWindupSeconds { get; private set; }
        internal float AnchorRockSecondsAtLift { get; private set; }
        internal float AnchorImpactProgress => AnchorPhase == SpiderAnchorPhase.Braking
            ? AnchorPhaseSeconds / SpiderAnchorBrakingSeconds : 1f;
        public bool IsSpiderAnchored => AnchorPhase == SpiderAnchorPhase.Anchored || AnchorPhase == SpiderAnchorPhase.Lifting;
        internal bool SpiderAnchorBlocksSteering => IsSpiderAnchored || SpiderAnchorInApproach;
        private bool SpiderAnchorInApproach => AnchorPhase == SpiderAnchorPhase.Deploying || AnchorPhase == SpiderAnchorPhase.Braking;

        private DriveTrigger previousDriveTriggers;
        private int previousAnchorSteeringDirection;
        private float spiderSingleUnlockRemaining;
        private bool waitForTriggerRelease, releaseAfterSpiderImpact;
        private float spiderAnchorApproachDeceleration;

        // True when the original buttons still belong to a double-trigger exit gesture.
        private bool StepSpiderAnchorInput(Vector2 triggers, float steering, bool allowInput, float deltaTime)
        {
            DriveTrigger held = (triggers.x > triggerDeadZone ? DriveTrigger.Left : DriveTrigger.None)
                | (triggers.y > triggerDeadZone ? DriveTrigger.Right : DriveTrigger.None);
            DriveTrigger pressed = held & ~previousDriveTriggers;
            previousDriveTriggers = held;
            int direction = steering > 0f ? 1 : steering < 0f ? -1 : 0;
            bool turned = direction != 0 && direction != previousAnchorSteeringDirection;
            previousAnchorSteeringDirection = direction;
            bool spider = HasSpiderLegs;
            if (!spider || held == DriveTrigger.None) waitForTriggerRelease = false;
            if (!allowInput || !spider)
            {
                spiderSingleUnlockRemaining = 0f;
                if (deltaTime > 0f && SpiderAnchorInApproach) ClearSpiderAnchor();
                return waitForTriggerRelease;
            }
            if (waitForTriggerRelease) return true;

            if (held == DriveTrigger.Both && pressed != DriveTrigger.None)
            {
                if (AnchorPhase == SpiderAnchorPhase.Stowed)
                {
                    if (CanPlantSpiderAnchor()) StartSpiderAnchor();
                }
                else
                {
                    RequestSpiderAnchorRelease();
                    waitForTriggerRelease = true;
                }
            }
            else if (SpiderAnchorInApproach || AnchorPhase == SpiderAnchorPhase.Anchored)
            {
                // A new turn can release the anchor without the trigger chord's grace period.
                if (turned)
                    RequestSpiderAnchorRelease();
                else if (pressed != DriveTrigger.None)
                    spiderSingleUnlockRemaining = SpiderAnchorChordGraceSeconds;
                else if (spiderSingleUnlockRemaining > 0f)
                {
                    spiderSingleUnlockRemaining -= deltaTime;
                    if (spiderSingleUnlockRemaining <= 0f || held == DriveTrigger.None)
                        RequestSpiderAnchorRelease();
                }
            }
            return waitForTriggerRelease;
        }

        private bool CanPlantSpiderAnchor() =>
            !TryGetComponent(out RobotHeightMotionDetector heightMotion) || !heightMotion.IsAirborne;

        private void StartSpiderAnchor()
        {
            SetSpiderAnchorPhase(SpiderAnchorPhase.Deploying);
            AnchorCancelledWindupSeconds = 0f;
            spiderAnchorApproachDeceleration = Mathf.Abs(CurrentSpeed) * (.82f / SpiderAnchorWindupSeconds);
            ResetSpiderStride();
            ClearHeavyPullConstraint(heavyPullOwner);
            CurrentThrottleInput = CurrentThrottleIntent = 0f;
            UnresistedMovementIntentWorld = Vector2.zero;
            CurrentTurnSpeed = CurrentTerrainTurnSpeed = 0f;
            IsAutoAligningDownhill = false;
            ResetLevelThreeClimbFailureSequence();
        }

        private void RequestSpiderAnchorRelease()
        {
            spiderSingleUnlockRemaining = 0f;
            switch (AnchorPhase)
            {
                case SpiderAnchorPhase.Deploying:
                    if (AnchorPhaseSeconds == 0f)
                    {
                        ClearSpiderAnchor();
                        break;
                    }
                    AnchorCancelledWindupSeconds = AnchorPhaseSeconds;
                    SetSpiderAnchorPhase(SpiderAnchorPhase.Folding);
                    break;
                case SpiderAnchorPhase.Braking:
                    releaseAfterSpiderImpact = true;
                    break;
                case SpiderAnchorPhase.Anchored:
                    AnchorRockSecondsAtLift = AnchorPhaseSeconds;
                    AnchorLiftPose = new Pose(transform.position, transform.rotation);
                    SetSpiderAnchorPhase(SpiderAnchorPhase.Lifting);
                    break;
            }
        }

        private void SetSpiderAnchorPhase(SpiderAnchorPhase phase)
        {
            AnchorPhase = phase;
            AnchorPhaseSeconds = 0f;
        }

        private void ClearSpiderAnchor()
        {
            SetSpiderAnchorPhase(SpiderAnchorPhase.Stowed);
            spiderSingleUnlockRemaining = 0f;
            releaseAfterSpiderImpact = false;
        }

        // Return true when this phase owns driving for the frame.
        private bool AdvanceSpiderAnchor(float deltaTime)
        {
            if (AnchorPhase == SpiderAnchorPhase.Stowed) return false;

            // Preserve a visible strike even after a long dropped frame.
            float dt = Mathf.Min(deltaTime, .05f);
            if (SpiderAnchorInApproach && !CanPlantSpiderAnchor())
            {
                ClearSpiderAnchor();
                return false;
            }
            if (AnchorPhase == SpiderAnchorPhase.Deploying)
            {
                float step = Mathf.Min(dt, SpiderAnchorWindupSeconds - AnchorPhaseSeconds);
                MoveIntoSpiderAnchor(step);
                AnchorPhaseSeconds += step;
                if (AnchorPhaseSeconds < SpiderAnchorWindupSeconds) return true;
                dt -= step;
                AnchorPlantPose = new Pose(transform.position, transform.rotation);
                SetSpiderAnchorPhase(SpiderAnchorPhase.Braking);
                balanceController?.BeginSpiderAnchorCentering();
                float maximumSpeed = 4f * BodyRadiusInQuery(null) * SpiderAnchorMaximumBrakingDistanceInDiameters
                    / SpiderAnchorBrakingSeconds;
                float speed = SpiderAnchorWorldVelocity().magnitude;
                if (speed > maximumSpeed) ScaleSpiderAnchorVelocity(maximumSpeed / speed);
            }
            if (AnchorPhase == SpiderAnchorPhase.Braking)
            {
                float remaining = SpiderAnchorBrakingSeconds - AnchorPhaseSeconds;
                float step = Mathf.Min(dt, remaining);
                float speedRatio = 1f - step / remaining;
                Vector2 displacement = SpiderAnchorWorldVelocity() * (.5f * (1f + speedRatio) * step);
                ScaleSpiderAnchorVelocity(speedRatio);
                TryMoveSafely(displacement, SpiderAnchorHeldRoot);
                AnchorPhaseSeconds = Mathf.Min(SpiderAnchorBrakingSeconds, AnchorPhaseSeconds + step);
                if (AnchorPhaseSeconds < SpiderAnchorBrakingSeconds)
                {
                    balanceController?.UpdateSpiderAnchorCentering(AnchorImpactProgress);
                    return true;
                }

                ClearDrivenMotion();
                SetSpiderAnchorPhase(SpiderAnchorPhase.Anchored);
                balanceController?.ResetBalance();
                if (releaseAfterSpiderImpact) RequestSpiderAnchorRelease();
                releaseAfterSpiderImpact = false;
                AnchorPhaseSeconds = dt - step;
                return true;
            }
            if (AnchorPhase == SpiderAnchorPhase.Anchored)
            {
                AnchorPhaseSeconds = Mathf.Min(SpiderAnchorRockSeconds, AnchorPhaseSeconds + dt);
                return true;
            }
            if (AnchorPhase == SpiderAnchorPhase.Lifting)
            {
                AnchorPhaseSeconds += dt;
                if (AnchorPhaseSeconds < SpiderAnchorLiftSeconds) return true;
                float foldTime = AnchorPhaseSeconds - SpiderAnchorLiftSeconds;
                SetSpiderAnchorPhase(SpiderAnchorPhase.Folding);
                AnchorPhaseSeconds = foldTime;
                return false;
            }

            AnchorPhaseSeconds += dt;
            if (AnchorPhaseSeconds >= SpiderAnchorFoldSeconds) ClearSpiderAnchor();
            return false;
        }

        private Transform SpiderAnchorHeldRoot =>
            armController != null && armController.HeldObject != null ? armController.HeldMotionRoot : null;

        private Vector2 SpiderAnchorWorldVelocity() => (Vector2)transform.up * CurrentSpeed
            + CurrentTerrainVelocity + CurrentWaterFlowVelocity + heavyReleaseVelocity;

        private void ScaleSpiderAnchorVelocity(float ratio)
        {
            CurrentSpeed *= ratio;
            CurrentTerrainVelocity *= ratio;
            CurrentWaterFlowVelocity *= ratio;
            heavyReleaseVelocity *= ratio;
        }

        private void MoveIntoSpiderAnchor(float dt)
        {
            if (!IgnoreCollisionAndTerrain)
            {
                if (!HasTowerSupport) RefreshClimbableSurface();
                UpdateWaterFlow(dt);
                if (CurrentClimbableSurface.IsActive || HasTowerSupport)
                {
                    CurrentTerrainVelocity = Vector2.zero;
                }
                else if (traversalEvaluator != null)
                {
                    Vector2 direction = (Vector2)transform.up * (CurrentSpeed < 0f ? -1f : 1f);
                    CurrentTraversalResult = traversalEvaluator.EvaluateCurrentSurface(transform.position, direction);
                    float acceleration = 0f, speedMultiplier = 1f;
                    float slideRate = ScaleMotion(terrainVelocityRecoveryAcceleration);
                    Vector2 slide = CalculateTerrainTargetVelocity(CurrentTraversalResult, 0f,
                        ref speedMultiplier, ref acceleration, ref slideRate, out _) * GrabMovementMultiplier;
                    CurrentTerrainVelocity = Vector2.MoveTowards(CurrentTerrainVelocity, slide, slideRate * dt);
                    ApplyLevelTwoLateralGrip(CurrentTraversalResult, slide);
                }
            }
            float previousSpeed = CurrentSpeed;
            CurrentSpeed = Mathf.MoveTowards(previousSpeed, 0f, spiderAnchorApproachDeceleration * dt);
            Vector2 drift = ((Vector2)transform.up * (.5f * (previousSpeed + CurrentSpeed))
                + CurrentTerrainVelocity + CurrentWaterFlowVelocity) * dt;
            TryMoveSafely(drift + StepHeavyReleaseVelocity(dt), SpiderAnchorHeldRoot);
        }
    }
}
