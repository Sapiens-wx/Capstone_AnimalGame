using UnityEngine;

namespace AnimalGame.RobotArm
{
    public sealed partial class RobotArmController
    {
        private const float GoalPlugFoldTime = .52f;
        private const float GoalPlugReturnSpeed = 1.65f;

        // The wrist comes around from ahead of the right shoulder and aims back into the chassis.
        private static readonly Vector2 GoalPlugOutward = new Vector2(.6f, .8f);
        private float goalPlugElapsed = -1f;
        private bool returningGoalPlug;
        private float GoalPlugSequenceEnd =>
            TotalDeploymentTime + ClawSwapTime + PlugExtendTime + GoalPlugFoldTime + PlugInsertTime;

        public bool GoalReprogrammingPlugActive => goalPlugElapsed >= 0f;
        public bool GoalReprogrammingPlugSeated => GoalReprogrammingPlugActive
            && !returningGoalPlug && goalPlugElapsed >= GoalPlugSequenceEnd;
        internal Vector2 GoalReprogrammingPlugImpactDirection =>
            marker.MarkerVisualRoot.TransformDirection(-GoalPlugOutward);

        public void BeginGoalReprogrammingPlug()
        {
            EnsureVisuals();
            CancelArmControl();
            returningGoalPlug = false;
            goalPlugElapsed = 0f;
        }

        public void RetractGoalReprogrammingPlug() => returningGoalPlug = true;

        public void CancelGoalReprogrammingPlug()
        {
            if (!GoalReprogrammingPlugActive) return;
            goalPlugElapsed = -1f;
            returningGoalPlug = false;
            RestoreStationClawArt(right);
            ApplyVisuals(right, default, false);
        }

        private void StepGoalReprogrammingPlug(float deltaTime)
        {
            if (returningGoalPlug)
            {
                goalPlugElapsed = Mathf.MoveTowards(goalPlugElapsed, 0f, deltaTime * GoalPlugReturnSpeed);
                if (goalPlugElapsed <= 0f)
                {
                    CancelGoalReprogrammingPlug();
                    return;
                }
            }
            else goalPlugElapsed = Mathf.Min(GoalPlugSequenceEnd, goalPlugElapsed + deltaTime);

            float swapElapsed = goalPlugElapsed - TotalDeploymentTime;
            Pose pose = DeploymentPose(right, Mathf.Min(goalPlugElapsed, TotalDeploymentTime), StandbyHandCentre);
            if (swapElapsed < ClawSwapTime)
            {
                RestoreStationClawArt(right);
                pose.Hand *= 1f - Mathf.SmoothStep(0f, 1f, swapElapsed / ClawSwapTime);
                ApplyVisuals(right, pose, goalPlugElapsed > 0f);
                return;
            }

            float plugElapsed = swapElapsed - ClawSwapTime;
            float plugGrowth = Mathf.SmoothStep(0f, 1f, plugElapsed / PlugExtendTime);
            float fold = Mathf.SmoothStep(0f, 1f, (plugElapsed - PlugExtendTime) / GoalPlugFoldTime);
            float seat = Mathf.SmoothStep(0f, 1f,
                (plugElapsed - PlugExtendTime - GoalPlugFoldTime) / PlugInsertTime);
            Vector2 mouth = GoalPlugOutward * (marker.VisualBodyDiameter * .5f);
            float insertion = Mathf.Lerp(diameter * .14f, -PlugDepthPixels * StationPlugPixelSize(right), seat);
            Vector2 wristAtSocket = mouth + GoalPlugOutward * (StationPlugLength(right) + insertion);
            Vector2 deployedWrist = right.Socket + Direction(pose.LowerAngle) * pose.LowerLength
                + Direction(pose.UpperAngle) * pose.UpperLength;
            Vector2 wrist = Vector2.Lerp(deployedWrist, wristAtSocket, fold);
            SolveIK(wrist - right.Socket, pose.LowerLength, pose.UpperLength, right.Side,
                out pose.LowerAngle, out pose.UpperAngle);
            pose.Hand = plugGrowth;

            Transform root = marker.MarkerVisualRoot;
            ShowStationPlugArt(right, root.TransformPoint(mouth), root.TransformDirection(-GoalPlugOutward));
            SetStationPlugLip(right, seat > 0f);
            ApplyVisuals(right, pose, true);
            DrawStationPlugAtWrist(right, pose.UpperAngle, -GoalPlugOutward, fold, plugGrowth);
        }
    }
}
