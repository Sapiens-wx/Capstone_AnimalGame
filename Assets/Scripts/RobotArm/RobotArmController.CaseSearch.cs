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

        public bool CaseSearchActive => caseArm != null;
        public bool CaseSearchDeployed => CaseSearchActive && !caseWithdrawing && caseDeployment >= 1f;
        public bool CaseClawInserted => CaseSearchDeployed && caseInsertion >= 1f;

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

        public void EndCaseSearch()
        {
            if (CaseSearchActive) caseWithdrawing = true;
        }

        private void StepCaseSearch(float dt)
        {
            if (!CanOperate || !Upright) { CancelArmControl(); return; }
            if (caseWithdrawing)
            {
                if (caseInsertion > 0f) caseInsertion = Mathf.MoveTowards(caseInsertion, 0f, dt / CaseClawStrokeTime);
                else caseDeployment = Mathf.MoveTowards(caseDeployment, 0f, dt / retractDuration);
                if (caseDeployment <= 0f) { CancelCaseSearch(); return; }
            }
            else
            {
                float deployTime = HandsDeployed ? CaseClawStrokeTime : TotalDeploymentTime;
                caseDeployment = Mathf.MoveTowards(caseDeployment, 1f, dt / deployTime);
                if (caseInsertion >= 0f) caseInsertion = Mathf.MoveTowards(caseInsertion, 1f, dt / CaseClawStrokeTime);
            }
            float blend = Mathf.SmoothStep(0f, 1f, caseDeployment);
            Pose reach = CaseClawPose();
            Pose leftGoal = caseArm == left ? reach : DeploymentPose(left, TotalDeploymentTime, StandbyHandCentre);
            Pose rightGoal = caseArm == right ? reach : DeploymentPose(right, TotalDeploymentTime, StandbyHandCentre);
            left.Pose = Pose.Lerp(caseLeftStart, leftGoal, blend);
            right.Pose = Pose.Lerp(caseRightStart, rightGoal, blend);
            ApplyVisuals(left, left.Pose, deploymentTime > 0f || blend > 0f);
            ApplyVisuals(right, right.Pose, deploymentTime > 0f || blend > 0f);
        }

        private Pose CaseClawPose()
        {
            Vector2 point = marker.MarkerVisualRoot.InverseTransformPoint(caseWorldPoint);
            Vector2 delta = point - caseArm.Socket;
            // Wait just outside the opening until the lid clears, then enter along a straight line.
            float stroke = Mathf.Min(diameter * .32f, delta.magnitude * .65f);
            float insert = Mathf.SmoothStep(0f, 1f, Mathf.Max(0f, caseInsertion));
            delta -= delta.normalized * (stroke * (1f - insert));
            // Shorten the telescoping link as the claw folds back close to its shoulder.
            var pose = new Pose
            {
                LowerLength = Mathf.Min(caseArm.LowerLength, caseArm.UpperLength + delta.magnitude),
                UpperLength = Mathf.Min(caseArm.UpperLength, caseArm.LowerLength + delta.magnitude),
                Hand = 1f
            };
            float elbowSide = point.y >= 0f ? caseArm.Side : -caseArm.Side;
            SolveIK(delta, pose.LowerLength, pose.UpperLength, elbowSide, out pose.LowerAngle, out pose.UpperAngle);
            return pose;
        }

        public void CancelCaseSearch()
        {
            if (!CaseSearchActive) return;
            caseArm = null;
            left.Pose = caseLeftStart;
            right.Pose = caseRightStart;
            ApplyVisuals(left);
            ApplyVisuals(right);
            framePosition = transform.position;
            frameRotation = transform.rotation;
        }
    }
}
