using UnityEngine;

namespace AnimalGame.RobotArm
{
    public sealed partial class RobotArmController
    {
        private const float CaseClawStrokeTime = .28f;
        private Arm caseArm;
        private Pose caseLeftStart, caseRightStart;
        private Vector2 caseWorldPoint;
        private float caseDeployment, caseInsertion;
        private bool caseWithdrawing, caseGrabRequiresRelease;
        private bool caseCarrying, caseInspecting;
        private Vector2 caseCarryStart, caseInspectTarget, caseInspectOffset;

        public bool CaseSearchActive => caseArm != null;
        public bool CaseSearchDeployed => CaseSearchActive && !caseWithdrawing && caseDeployment >= 1f;
        public bool CaseClawInserted => CaseSearchDeployed && caseInsertion >= 1f;
        public bool CaseCarryActive => CaseSearchActive && caseCarrying;
        public bool CaseCarryGripped => CaseCarryActive && caseDeployment >= 1f && !caseWithdrawing;
        public bool CaseCarryReady => CaseCarryGripped && caseInsertion >= 1f;
        public Vector2 CaseCarryCenterWorld
        {
            get
            {
                Vector2 rest = marker.MarkerVisualRoot.TransformPoint(StandbyHandCentre);
                return CaseCarryActive ? Vector2.Lerp(caseCarryStart, rest,
                    Mathf.SmoothStep(0f, 1f, caseInsertion)) : rest;
            }
        }

        private Arm ReachableCaseArm(Vector2 worldPoint)
        {
            EnsureVisuals();
            if (!initialized || !isActiveAndEnabled || !CanOperate || !Upright || IsTumbleArmLayoutActive
                || openingArmPresentation || inventoryPresentationActive || StationPlugActive || CaseSearchActive
                || heldObject != null || State == RobotArmState.Recycling) return null;
            Vector2 point = marker.MarkerVisualRoot.InverseTransformPoint(worldPoint);
            Arm near = point.x < 0f ? left : right;
            return (point - near.Socket).magnitude <= near.LowerLength + near.UpperLength ? near : null;
        }

        public bool CanReachCase(Vector2 worldPoint) => ReachableCaseArm(worldPoint) != null;

        public bool TryBeginCaseSearch(Vector2 worldPoint)
        {
            Arm arm = ReachableCaseArm(worldPoint);
            if (arm == null) return false;
            caseArm = arm;
            caseWorldPoint = worldPoint;
            caseLeftStart = left.Pose;
            caseRightStart = right.Pose;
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

        public bool TryBeginCaseCarry(Vector2 reachablePoint, Vector2 boxCenter)
        {
            if (!TryBeginCaseSearch(reachablePoint)) return false;
            caseCarrying = true;
            caseCarryStart = boxCenter;
            mover.SetArmInputCaptured(false);
            return true;
        }

        public void InspectCaseSelection(bool cargoSide, int slot, Vector2 worldPoint)
        {
            if (!CaseClawInserted || caseCarrying) return;
            var frame = marker.MarkerVisualRoot;
            Vector2 point = cargoSide
                ? new Vector2((slot % 2 - .5f) * diameter * .31f,
                    armLength * inventoryHandReachOfArmLength + diameter * (.12f - .055f * (slot / 2)))
                : (Vector2)frame.InverseTransformPoint(worldPoint);
            caseInspectTarget = point - (Vector2)frame.InverseTransformPoint(caseWorldPoint);
            caseInspecting = true;
        }

        public void EndCaseSearch()
        {
            if (!CaseSearchActive) return;
            caseWithdrawing = true;
            caseInspecting = false;
            SetHandGrip(false);
        }

        private void StepCaseSearch(float dt)
        {
            if (!CanOperate || !Upright) { CancelArmControl(); return; }
            if (caseWithdrawing)
            {
                if (!caseCarrying && caseInsertion > 0f) caseInsertion = Mathf.MoveTowards(caseInsertion, 0f, dt / CaseClawStrokeTime);
                else caseDeployment = Mathf.MoveTowards(caseDeployment, 0f, dt / retractDuration);
                if (caseDeployment <= 0f) { CancelCaseSearch(); return; }
            }
            else
            {
                float deployTime = HandsDeployed ? CaseClawStrokeTime : TotalDeploymentTime;
                caseDeployment = Mathf.MoveTowards(caseDeployment, 1f, dt / deployTime);
                if (CaseCarryGripped && caseInsertion < 0f)
                {
                    caseInsertion = 0f;
                    SetHandGrip(true);
                }
                if (caseInsertion >= 0f) caseInsertion = Mathf.MoveTowards(caseInsertion, 1f, dt / CaseClawStrokeTime);
            }
            float blend = Mathf.SmoothStep(0f, 1f, caseDeployment);
            Pose leftGoal, rightGoal;
            if (caseCarrying)
            {
                Vector2 center = marker.MarkerVisualRoot.InverseTransformPoint(CaseCarryCenterWorld);
                Vector2 gripOffset = Vector2.right * handSpacing * .46f;
                leftGoal = CaseHandPose(left, center - gripOffset);
                rightGoal = CaseHandPose(right, center + gripOffset);
            }
            else
            {
                caseInspectOffset = Vector2.MoveTowards(caseInspectOffset, caseInspectTarget,
                    diameter * 4f * (caseInspecting ? Time.unscaledDeltaTime : dt));
                Pose reach = CaseClawPose();
                leftGoal = caseArm == left ? reach : DeploymentPose(left, TotalDeploymentTime, StandbyHandCentre);
                rightGoal = caseArm == right ? reach : DeploymentPose(right, TotalDeploymentTime, StandbyHandCentre);
            }
            left.Pose = Pose.Lerp(caseLeftStart, leftGoal, blend);
            right.Pose = Pose.Lerp(caseRightStart, rightGoal, blend);
            ApplyVisuals(left, left.Pose, deploymentTime > 0f || blend > 0f);
            ApplyVisuals(right, right.Pose, deploymentTime > 0f || blend > 0f);
        }

        private Pose CaseClawPose()
        {
            Vector2 point = (Vector2)marker.MarkerVisualRoot.InverseTransformPoint(caseWorldPoint) + caseInspectOffset;
            Vector2 delta = point - caseArm.Socket;
            // Wait just outside the opening until the lid clears, then enter along a straight line.
            float stroke = Mathf.Min(diameter * .32f, delta.magnitude * .65f);
            float insert = Mathf.SmoothStep(0f, 1f, Mathf.Max(0f, caseInsertion));
            delta -= delta.normalized * (stroke * (1f - insert));
            return CaseHandPose(caseArm, caseArm.Socket + delta);
        }

        private static Pose CaseHandPose(Arm arm, Vector2 point)
        {
            Vector2 delta = point - arm.Socket;
            // Shorten the telescoping link as the claw folds back close to its shoulder.
            var pose = new Pose
            {
                LowerLength = Mathf.Min(arm.LowerLength, arm.UpperLength + delta.magnitude),
                UpperLength = Mathf.Min(arm.UpperLength, arm.LowerLength + delta.magnitude),
                Hand = 1f
            };
            float elbowSide = point.y >= 0f ? arm.Side : -arm.Side;
            SolveIK(delta, pose.LowerLength, pose.UpperLength, elbowSide, out pose.LowerAngle, out pose.UpperAngle);
            return pose;
        }

        public void CancelCaseSearch()
        {
            if (!CaseSearchActive) return;
            caseArm = null;
            if (caseCarrying) mover.SetArmInputCaptured(armToggleActive && CanOperate && Upright);
            caseCarrying = caseInspecting = false;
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
