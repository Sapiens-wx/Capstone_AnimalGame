using AnimalGame.RobotMap;
using UnityEngine;

namespace AnimalGame.RobotArm
{
    public sealed partial class RobotArmController
    {
        private const float CaseClawStrokeTime = .28f;
        private const float CaseHatchStrokeTime = .5f;
        private const float CasePickupHoldTime = .2f;
        private enum CaseCarryMotion { None, Approach, Deploy, ReachIn, DrawOut, Free, Feed, Docked, Withdraw, ExitEmpty, Cancel }
        private Arm caseArm;
        private Vector2? caseEdgeGripCentre;
        private Pose caseLeftStart, caseRightStart;
        private Vector2 caseWorldPoint;
        private float caseDeployment, caseInsertion;
        private bool caseWithdrawing, caseGrabRequiresRelease;
        private bool caseInspecting;
        private Vector2 caseInspectTarget, caseInspectOffset;
        private CaseCarryMotion caseMotion;
        private Vector2 caseStrokeStart;
        private float caseJawReach, caseDockY;
        private float caseStroke01, caseOriginalDeployment;
        private Pose caseStrokeLeftStart, caseStrokeRightStart;
        private bool caseCancelRetract;

        public bool CaseSearchActive => caseArm != null;
        public bool CaseSearchDeployed => CaseSearchActive && !caseWithdrawing && caseDeployment >= 1f;
        public bool CaseClawInserted => CaseSearchDeployed && caseInsertion >= 1f;
        public bool CaseCarryActive => caseMotion != CaseCarryMotion.None;
        public bool CaseCarryGripped => caseMotion is CaseCarryMotion.DrawOut or CaseCarryMotion.Free
            or CaseCarryMotion.Feed or CaseCarryMotion.Docked;
        public bool CaseCarryReady => caseMotion == CaseCarryMotion.Free;
        public bool CasePickupReached => caseMotion == CaseCarryMotion.Approach && caseStroke01 >= 1f;
        public bool CaseStowAtDock => caseMotion == CaseCarryMotion.Docked;
        public bool CaseAtHatchTransfer => caseMotion is CaseCarryMotion.DrawOut or CaseCarryMotion.Feed or CaseCarryMotion.Docked;
        private Vector2 CaseGripOffset(Arm arm) => Vector2.right * (arm.Side * handSpacing * .30f)
            + (caseEdgeGripCentre ?? Vector2.up * CaseGripForward);
        private float CaseGripForward => marker.VisualBodyDiameter * .20f;
        // The hand transform is at the wrist. The closed fingers hold the box further along the forearm.
        private Vector2 CaseCenterLocal => caseEdgeGripCentre.HasValue
            ? HandLocal(caseArm) + Direction(caseArm.Pose.UpperAngle) * caseJawReach - CaseGripOffset(caseArm)
            : NormalHandCentre + (Direction(left.Pose.UpperAngle) + Direction(right.Pose.UpperAngle)) * (caseJawReach * .5f)
                - Vector2.up * CaseGripForward;
        public Vector2 CaseCarryCenterWorld => marker.MarkerVisualRoot.TransformPoint(CaseCenterLocal);
        private Vector2 CaseDockCentre => Vector2.up * caseDockY;
        private float CaseDockDepth(float boxFrontExtent) =>
            Mathf.Min(marker.VisualBodyDiameter * .055f, marker.VisualBodyDiameter * .48f - boxFrontExtent);
        private Vector2 CasePresentationCentre => Vector2.up * (armLength * .70f);
        private bool CaseUsesClosingCargoTime => CaseCarryActive && !CaseCarryReady
            && inventoryHud != null && !inventoryHud.IsInventoryOpen && inventoryHud.InventoryProgress > 0f;
        public bool CaseCarryAtInlet
        {
            get
            {
                if (!CaseCarryReady) return false;
                Vector2 center = CaseCenterLocal;
                if (center.y < 0f) return false;
                Vector2 offset = center / marker.VisualBodyDiameter;
                // Use the recycling inlet's straight inner channel and rounded forward edge.
                offset.x /= .9f;
                offset.y = Mathf.Max(0f, offset.y - 1.34f) / .36f;
                return offset.sqrMagnitude <= 1f;
            }
        }
        private bool CaseHatchOpen => caseInspecting || CaseCarryAtInlet || caseMotion is CaseCarryMotion.Deploy or CaseCarryMotion.ReachIn
            or CaseCarryMotion.DrawOut or CaseCarryMotion.Feed or CaseCarryMotion.Docked or CaseCarryMotion.Withdraw
            or CaseCarryMotion.ExitEmpty;

        private Arm ReachableCaseArm(Vector2 worldPoint, bool fromInventory = false)
        {
            EnsureVisuals();
            if (!initialized || !isActiveAndEnabled || !CanOperate || !Upright || IsTumbleArmLayoutActive
                || openingArmPresentation || (inventoryPresentationActive && !fromInventory) || StationPlugActive || CaseSearchActive
                || heldObject != null || State == RobotArmState.Recycling) return null;
            Vector2 point = marker.MarkerVisualRoot.InverseTransformPoint(worldPoint);
            Arm near = point.x < 0f ? left : right;
            return InCaseReach(near, point) ? near : null;
        }

        private static bool InCaseReach(Arm arm, Vector2 point) =>
            (point - arm.Socket).magnitude <= arm.LowerLength + arm.UpperLength;

        public bool CanReachCase(Vector2 worldPoint) => ReachableCaseArm(worldPoint) != null;
        public bool CanCarryGroundCase => HandsReady;

        public bool TryBeginCaseSearch(Vector2 worldPoint) => TryBeginCaseSearch(worldPoint, fromInventory: false);

        private bool TryBeginCaseSearch(Vector2 worldPoint, bool fromInventory)
        {
            Arm arm = ReachableCaseArm(worldPoint, fromInventory);
            if (arm == null) return false;
            caseArm = arm;
            caseWorldPoint = worldPoint;
            caseLeftStart = caseStrokeLeftStart = left.Pose;
            caseRightStart = caseStrokeRightStart = right.Pose;
            caseOriginalDeployment = deploymentTime;
            caseDeployment = 0f;
            caseInsertion = -1f;
            caseWithdrawing = false;
            deferredStationGrab = false;
            SetHandGrip(false);
            ResetNormalArmInput();
            inputLocal = CurrentTargetLocal = Vector2.zero;
            CurrentInputMagnitude = 0f;
            return true;
        }

        public void InsertCaseClaw()
        {
            if (CaseSearchDeployed && caseInsertion < 0f) caseInsertion = 0f;
        }

        public bool TryApproachGroundCase(Vector2 reachablePoint, Vector2 boxCenter)
        {
            if (!CanCarryGroundCase || !TryBeginCaseSearch(reachablePoint)) return false;
            caseWorldPoint = boxCenter;
            if (!CommonTargetReachable(marker.MarkerVisualRoot.InverseTransformPoint(boxCenter), caseGrip: true))
                UpdateCaseEdgeGrip(reachablePoint);
            StartCaseStroke(CaseCarryMotion.Approach);
            return true;
        }

        private void UpdateCaseEdgeGrip(Vector2 reachablePoint)
        {
            // Use the near face when the normal two-handed grip is beyond the far shoulder.
            // The nearer claw supports the case even before the second claw can reach it.
            Transform frame = marker.MarkerVisualRoot;
            Vector2 lane = Vector2.right * (caseArm.Side * handSpacing * .30f);
            Vector2 delta = (Vector2)frame.InverseTransformPoint(reachablePoint) + lane - caseArm.Socket;
            float jawLink = caseArm.UpperLength + caseJawReach;
            float distance = Mathf.Clamp(delta.magnitude, Mathf.Abs(caseArm.LowerLength - jawLink) + .00003f,
                caseArm.LowerLength + jawLink - armLength * .005f);
            Vector2 direction = delta.sqrMagnitude > 1e-10f ? delta.normalized : Vector2.up;
            caseEdgeGripCentre = caseArm.Socket + direction * distance - lane
                - (Vector2)frame.InverseTransformPoint(caseWorldPoint);
        }

        public bool TrackApproachedCase(Vector2 reachablePoint, Vector2 boxCenter, float heldDelta)
        {
            if (caseMotion != CaseCarryMotion.Approach) return false;
            caseWorldPoint = boxCenter;
            if (caseEdgeGripCentre.HasValue) UpdateCaseEdgeGrip(reachablePoint);
            caseStroke01 = Mathf.MoveTowards(caseStroke01, 1f, heldDelta / CasePickupHoldTime);
            return true;
        }

        public void OpenApproachedCase(Vector2 reachablePoint)
        {
            caseEdgeGripCentre = null;
            caseWorldPoint = reachablePoint;
            caseMotion = CaseCarryMotion.None;
            caseStrokeLeftStart = left.Pose;
            caseStrokeRightStart = right.Pose;
        }

        public void GripApproachedCase()
        {
            AimCaseHands(marker.MarkerVisualRoot.InverseTransformPoint(caseWorldPoint));
            IsArmModeActive = true;
            mover.SetArmInputCaptured(true);
            SetHandGrip(true);
            EnterFreeCaseCarry();
        }

        public bool TryBeginCaseRetrieval(float boxFrontExtent = 0f)
        {
            EnsureVisuals();
            if (!initialized || !TryBeginCaseSearch(marker.MarkerVisualRoot.TransformPoint(CasePresentationCentre),
                    fromInventory: true)) return false;
            // USE takes ownership before Cargo starts its ordinary close-and-retract animation.
            inventoryPresentationActive = inventoryPresentationOpen = false;
            caseDockY = CaseDockDepth(boxFrontExtent);
            IsArmModeActive = true;
            mover.SetArmInputCaptured(true);
            StartCaseStroke(HandsDeployed ? CaseCarryMotion.ReachIn : CaseCarryMotion.Deploy);
            left.Pose = caseStrokeLeftStart;
            right.Pose = caseStrokeRightStart;
            return true;
        }

        private void StartCaseStroke(CaseCarryMotion motion)
        {
            caseMotion = motion;
            caseStrokeStart = CaseCenterLocal;
            caseStrokeLeftStart = RigidCasePose(left, left.Pose);
            caseStrokeRightStart = RigidCasePose(right, right.Pose);
            caseStroke01 = 0f;
        }

        public void BeginCaseStow(float boxFrontExtent = 0f)
        {
            if (caseMotion is CaseCarryMotion.Free or CaseCarryMotion.DrawOut)
            {
                // A diagonally held case has a longer leading corner to clear the hatch.
                caseDockY = CaseDockDepth(boxFrontExtent);
                ResetNormalArmInput();
                inputLocal = CurrentTargetLocal = Vector2.zero;
                CurrentInputMagnitude = 0f;
                StartCaseStroke(CaseCarryMotion.Feed);
            }
        }

        public void BringCaseBackOut()
        {
            if (CaseStowAtDock) StartCaseStroke(CaseCarryMotion.DrawOut);
        }

        public void InspectCaseSelection(bool cargoSide, int slot, Vector2 worldPoint)
        {
            if (!CaseClawInserted || CaseCarryActive) return;
            var frame = marker.MarkerVisualRoot;
            Vector2 point = cargoSide
                ? new Vector2((slot % 2 - .5f) * diameter * .31f,
                    armLength * inventoryHandReachOfArmLength + diameter * (.12f - .055f * (slot / 2)))
                : (Vector2)frame.InverseTransformPoint(worldPoint);
            caseInspectTarget = point - (Vector2)frame.InverseTransformPoint(caseWorldPoint);
            caseInspecting = true;
        }

        public void EndCaseSearch() => EndCaseSearch(false);

        public void EndCaseSearch(bool retractArms)
        {
            if (!CaseSearchActive) return;
            SetHandGrip(false);
            if (!CaseCarryActive)
            {
                caseInspecting = false;
                caseWithdrawing = true;
            }
            else if (CaseStowAtDock) StartCaseStroke(CaseCarryMotion.Withdraw);
            else if (CaseCarryReady) FinishCaseCarry(retractArms);
            else
            {
                caseCancelRetract = retractArms;
                // Empty hands already inside the hatch leave through the opening before it closes.
                if (caseMotion == CaseCarryMotion.ReachIn && caseStroke01 > 0f) StartCaseStroke(CaseCarryMotion.ExitEmpty);
                else StartCaseStroke(CaseCarryMotion.Cancel);
            }
        }

        private void StepCaseSearch(float dt)
        {
            if (!CanOperate || !Upright) { CancelArmControl(); return; }
            if (CaseCarryActive)
            {
                StepCaseCarry(dt);
                return;
            }
            if (caseWithdrawing && caseInsertion <= 0f)
            {
                if (caseDeployment > 0f)
                {
                    // Return from the current pose even when B interrupted the turn towards the lid.
                    float remaining = caseDeployment;
                    caseDeployment = Mathf.MoveTowards(remaining, 0f, dt / retractDuration);
                    float t = 1f - caseDeployment / remaining;
                    bool manuallyDeployed = caseOriginalDeployment >= TotalDeploymentTime - .00001f;
                    left.Pose = Pose.Lerp(left.Pose, manuallyDeployed ? caseLeftStart : caseStrokeLeftStart, t);
                    right.Pose = Pose.Lerp(right.Pose, manuallyDeployed ? caseRightStart : caseStrokeRightStart, t);
                    ApplyVisuals(left); ApplyVisuals(right);
                }
                else if (deploymentTime > caseOriginalDeployment) StepCaseStandbyDeployment(dt, retract: true);
                else CancelCaseSearch();
                return;
            }
            if (!caseWithdrawing && !HandsDeployed)
            {
                StepCaseStandbyDeployment(dt, retract: false);
                return;
            }
            caseDeployment = Mathf.MoveTowards(caseDeployment, 1f, dt / CaseClawStrokeTime);
            if (caseInsertion >= 0f) caseInsertion = Mathf.MoveTowards(caseInsertion, caseWithdrawing ? 0f : 1f, dt / CaseClawStrokeTime);
            float blend = Mathf.SmoothStep(0f, 1f, caseDeployment);
            caseInspectOffset = Vector2.MoveTowards(caseInspectOffset, caseInspectTarget,
                diameter * 4f * (caseInspecting ? Time.unscaledDeltaTime : dt));
            Pose reach = CaseClawPose();
            Pose leftGoal = caseArm == left ? reach : DeploymentPose(left, TotalDeploymentTime, StandbyHandCentre);
            Pose rightGoal = caseArm == right ? reach : DeploymentPose(right, TotalDeploymentTime, StandbyHandCentre);
            left.Pose = Pose.Lerp(caseStrokeLeftStart, leftGoal, blend);
            right.Pose = Pose.Lerp(caseStrokeRightStart, rightGoal, blend);
            ApplyVisuals(left, left.Pose, deploymentTime > 0f || blend > 0f);
            ApplyVisuals(right, right.Pose, deploymentTime > 0f || blend > 0f);
        }

        private void StepCaseStandbyDeployment(float dt, bool retract)
        {
            stepDelta = dt;
            deploymentTime = Mathf.MoveTowards(deploymentTime, retract ? caseOriginalDeployment : TotalDeploymentTime,
                retract ? dt * TotalDeploymentTime / retractDuration : dt);
            IsArmModeActive = !retract;
            State = retract ? RobotArmState.Retracting : HandsDeployed ? RobotArmState.OuterOperating : RobotArmState.Extending;
            left.Pose = DesiredPose(left, deploymentTime, StandbyHandCentre);
            right.Pose = DesiredPose(right, deploymentTime, StandbyHandCentre);
            ApplyVisuals(left); ApplyVisuals(right);
            if (!retract && HandsDeployed)
            {
                caseStrokeLeftStart = left.Pose;
                caseStrokeRightStart = right.Pose;
            }
            if (retract && deploymentTime <= caseOriginalDeployment) CancelCaseSearch();
        }

        private float AdvanceCaseStroke(float dt, float duration)
        {
            caseStroke01 = Mathf.MoveTowards(caseStroke01, 1f, dt / duration);
            return Mathf.SmoothStep(0f, 1f, caseStroke01);
        }

        private Pose CaseGripPose(Arm arm, Vector2 box)
        {
            Vector2 contact = box + CaseGripOffset(arm);
            SolveIK(contact - arm.Socket, arm.LowerLength, arm.UpperLength + caseJawReach, arm.Side,
                out float lower, out float upper);
            return RigidCasePose(arm, new Pose { LowerAngle = lower, UpperAngle = upper });
        }

        private void AimCaseHands(Vector2 box)
        {
            left.Pose = CaseGripPose(left, box);
            right.Pose = CaseGripPose(right, box);
        }

        private static Pose RigidCasePose(Arm arm, Pose pose)
        {
            pose.LowerLength = arm.LowerLength;
            pose.UpperLength = arm.UpperLength;
            pose.Hand = 1f;
            return pose;
        }

        private static Pose BlendCaseArm(Pose start, Pose goal, float shoulderT, float elbowT)
        {
            float bend = Mathf.Lerp(Mathf.DeltaAngle(start.LowerAngle, start.UpperAngle),
                Mathf.DeltaAngle(goal.LowerAngle, goal.UpperAngle), elbowT);
            start.LowerAngle = Mathf.LerpAngle(start.LowerAngle, goal.LowerAngle, shoulderT);
            start.UpperAngle = start.LowerAngle + bend;
            return start;
        }

        private void BlendCaseHandPoses(Pose leftGoal, Pose rightGoal, float shoulderT, float elbowT)
        {
            left.Pose = BlendCaseArm(caseStrokeLeftStart, leftGoal, shoulderT, elbowT);
            right.Pose = BlendCaseArm(caseStrokeRightStart, rightGoal, shoulderT, elbowT);
        }

        private void StepCaseCarry(float dt)
        {
            switch (caseMotion)
            {
                case CaseCarryMotion.Approach:
                    // Show the first movement on press; a slow render frame must not count as held input.
                    float preview = caseStroke01 + Mathf.Min(dt, 1f / 60f) / CasePickupHoldTime;
                    AimCaseHands(marker.MarkerVisualRoot.InverseTransformPoint(caseWorldPoint));
                    float approach = Mathf.SmoothStep(0f, 1f, preview);
                    BlendCaseHandPoses(left.Pose, right.Pose, approach, approach);
                    break;
                case CaseCarryMotion.Deploy:
                    float deploy = AdvanceCaseStroke(dt, TotalDeploymentTime - caseOriginalDeployment);
                    deploymentTime = Mathf.Lerp(caseOriginalDeployment, TotalDeploymentTime, caseStroke01);
                    AimCaseHands(CasePresentationCentre);
                    BlendCaseHandPoses(left.Pose, right.Pose, deploy, deploy);
                    if (caseStroke01 >= 1f) StartCaseStroke(CaseCarryMotion.ReachIn);
                    break;
                case CaseCarryMotion.ReachIn:
                case CaseCarryMotion.ExitEmpty:
                    if (!marker.AreBodyHatchesOpen) break;
                    bool reachingIn = caseMotion == CaseCarryMotion.ReachIn;
                    AimCaseHands(reachingIn ? CaseDockCentre : CasePresentationCentre);
                    float reach = AdvanceCaseStroke(dt, CaseHatchStrokeTime);
                    // Cargo turns the body-side link first, then bends the forearm toward the item.
                    float shoulders = reachingIn ? Mathf.SmoothStep(0f, 1f, caseStroke01 / .55f) : reach;
                    float elbows = reachingIn ? Mathf.SmoothStep(0f, 1f, (caseStroke01 - .45f) / .55f) : reach;
                    BlendCaseHandPoses(left.Pose, right.Pose, shoulders, elbows);
                    if (caseStroke01 >= 1f)
                    {
                        SetHandGrip(reachingIn);
                        StartCaseStroke(reachingIn ? CaseCarryMotion.DrawOut : CaseCarryMotion.Cancel);
                    }
                    break;
                case CaseCarryMotion.Feed:
                    if (!marker.AreBodyHatchesOpen) break;
                    float feed = AdvanceCaseStroke(dt, CaseHatchStrokeTime);
                    Vector2 feedTarget = Vector2.Lerp(caseStrokeStart, CaseDockCentre, feed);
                    feedTarget.x = Mathf.Lerp(caseStrokeStart.x, 0f, Mathf.SmoothStep(0f, 1f, caseStroke01 / .7f));
                    AimCaseHands(feedTarget);
                    if (caseStroke01 >= 1f) StartCaseStroke(CaseCarryMotion.Docked);
                    break;
                case CaseCarryMotion.DrawOut:
                case CaseCarryMotion.Withdraw:
                    AimCaseHands(Vector2.Lerp(caseStrokeStart, CasePresentationCentre, AdvanceCaseStroke(dt, CaseHatchStrokeTime)));
                    if (caseStroke01 >= 1f)
                    {
                        if (caseMotion == CaseCarryMotion.Withdraw) { FinishCaseCarry(false); return; }
                        EnterFreeCaseCarry();
                    }
                    break;
                case CaseCarryMotion.Free:
                    stepDelta = dt;
                    inputLocal = Vector2.ClampMagnitude(ReadLocalInput(), 1f);
                    CurrentTargetLocal = inputLocal;
                    CurrentInputMagnitude = inputLocal.magnitude;
                    PrepareNormalArmInput(true);
                    UpdateNormalArmTarget(CaseCenterLocal, caseGrip: true);
                    if (!normalHoldPose) AimCaseHands(targetLocal);
                    TurnBodyForLocalInput(CaseCenterLocal);
                    break;
                case CaseCarryMotion.Cancel:
                    float retract = AdvanceCaseStroke(dt, retractDuration);
                    BlendCaseHandPoses(RigidCasePose(left, caseLeftStart), RigidCasePose(right, caseRightStart), retract, retract);
                    if (caseStroke01 >= 1f)
                    {
                        if (caseCancelRetract) FinishCaseCarry(true);
                        else CancelCaseSearch();
                        return;
                    }
                    break;
            }
            ApplyVisuals(left, left.Pose, true);
            ApplyVisuals(right, right.Pose, true);
        }

        private void EnterFreeCaseCarry()
        {
            deploymentTime = TotalDeploymentTime;
            caseMotion = CaseCarryMotion.Free;
            State = RobotArmState.OuterOperating;
            targetLocal = CaseCenterLocal;
        }

        private void FinishCaseCarry(bool retractArms)
        {
            // Placement can end the session before this controller samples the confirming A press.
            caseGrabRequiresRelease = Input.GetKey(keyboardGrabKey) || AdaptiveLegacyGamepadInput.IsSouthFaceButtonHeld();
            caseMotion = CaseCarryMotion.None;
            caseArm = null;
            caseEdgeGripCentre = null;
            armToggleActive = !retractArms;
            IsArmModeActive = armToggleActive;
            deploymentTime = TotalDeploymentTime;
            State = retractArms ? RobotArmState.Retracting : RobotArmState.OuterOperating;
            mover.SetArmInputCaptured(armToggleActive);
            targetLocal = NormalHandCentre;
            ResetNormalArmInput();
            CurrentInputMagnitude = 0f;
            inputLocal = CurrentTargetLocal = Vector2.zero;
            ApplyVisuals(left); ApplyVisuals(right);
            framePosition = transform.position; frameRotation = transform.rotation;
        }

        private Pose CaseClawPose()
        {
            Vector2 point = (Vector2)marker.MarkerVisualRoot.InverseTransformPoint(caseWorldPoint) + caseInspectOffset;
            Vector2 delta = point - caseArm.Socket;
            // Wait just outside the opening until the lid clears, then enter along a straight line.
            float stroke = Mathf.Min(diameter * .32f, delta.magnitude * .65f);
            float insert = Mathf.SmoothStep(0f, 1f, Mathf.Max(0f, caseInsertion));
            delta -= delta.normalized * (stroke * (1f - insert));
            Vector2 hand = caseArm.Socket + delta;
            return CaseHandPose(caseArm, hand, hand.y >= 0f ? caseArm.Side : -caseArm.Side);
        }

        private static Pose CaseHandPose(Arm arm, Vector2 point, float elbowSide)
        {
            Vector2 delta = point - arm.Socket;
            // Shorten the telescoping link as the claw folds back close to its shoulder.
            var pose = new Pose
            {
                LowerLength = Mathf.Min(arm.LowerLength, arm.UpperLength + delta.magnitude),
                UpperLength = Mathf.Min(arm.UpperLength, arm.LowerLength + delta.magnitude),
                Hand = 1f
            };
            SolveIK(delta, pose.LowerLength, pose.UpperLength, elbowSide, out pose.LowerAngle, out pose.UpperAngle);
            return pose;
        }

        public void CancelCaseSearch()
        {
            if (!CaseSearchActive) return;
            caseArm = null;
            caseEdgeGripCentre = null;
            caseMotion = CaseCarryMotion.None;
            deploymentTime = caseOriginalDeployment;
            IsArmModeActive = armToggleActive;
            State = armToggleActive ? HandsDeployed ? RobotArmState.OuterOperating : RobotArmState.Extending
                : deploymentTime > 0f ? RobotArmState.Retracting : RobotArmState.Retracted;
            mover.SetArmInputCaptured(armToggleActive && CanOperate && Upright);
            caseInspecting = false;
            caseInspectOffset = caseInspectTarget = Vector2.zero;
            SetHandGrip(false);
            left.Pose = caseLeftStart;
            right.Pose = caseRightStart;
            ApplyVisuals(left);
            ApplyVisuals(right);
            framePosition = transform.position;
            frameRotation = transform.rotation;
        }
    }
}
