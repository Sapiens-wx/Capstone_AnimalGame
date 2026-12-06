using UnityEngine;

namespace AnimalGame.RobotMap
{
    [DefaultExecutionOrder(200)]
    public sealed class RobotCameraFollow : MonoBehaviour
    {
        [Header("Position Follow")]
        [SerializeField, Min(0f)] private float positionDamping = 0.18f;

        [Header("Rotation Follow")]
        [SerializeField, Min(0f)] private float rotationDamping = 0.22f;

        [Tooltip("Keeps the robot's forward direction at the top of the screen. The target may be the robot's balance-follow point rather than the body transform itself.")]
        [SerializeField] private bool followTargetRotation = true;

        public Transform Target { get; set; }

        private RobotBalanceController balanceTargetSource;
        private Vector3 followPoint;
        private Vector3 followVelocity;
        private float followAngle;
        private float followAngularVelocity;
        private float cameraDistance = 10f;
        private bool followPoseInitialized;
        private float positionDampingOverride = -1f;
        private float positionDampingOverrideEndTime = float.PositiveInfinity;

        public void FollowBalanceTarget(RobotBalanceController balanceController)
        {
            positionDampingOverride = -1f;
            positionDampingOverrideEndTime = float.PositiveInfinity;
            balanceTargetSource = balanceController;
            Target = balanceTargetSource != null
                ? balanceTargetSource.CameraFollowTarget
                : null;
            followPoseInitialized = false;
        }

        public void FollowTarget(Transform followTarget, float damping)
        {
            balanceTargetSource = null;
            Target = followTarget;
            positionDampingOverride = Mathf.Max(0f, damping);
            positionDampingOverrideEndTime = float.PositiveInfinity;
        }

        public void FollowBalanceTargetSmooth(
            RobotBalanceController balanceController,
            float damping,
            float dampingDuration)
        {
            balanceTargetSource = balanceController;
            Target = balanceTargetSource != null
                ? balanceTargetSource.CameraFollowTarget
                : null;
            positionDampingOverride = Mathf.Max(0f, damping);
            positionDampingOverrideEndTime = Time.unscaledTime
                                              + Mathf.Max(
                                                  0.05f,
                                                  dampingDuration);
        }

        private void ResolveBalanceTarget()
        {
            if (balanceTargetSource != null)
                Target = balanceTargetSource.CameraFollowTarget;
        }

        private Vector3 GetFollowPosition()
        {
            Vector3 point = Target.position;
            if (balanceTargetSource == null || positionDampingOverride >= 0f)
                return point;

            // Only ordinary spider driving supplies a stride offset. Keep the actual balance target intact.
            return point - (Vector3)balanceTargetSource.SpiderCameraStrideOffset;
        }

        public void SnapToTarget()
        {
            ResolveBalanceTarget();
            if (Target == null)
                return;

            cameraDistance = Mathf.Max(
                0.1f,
                Mathf.Abs(transform.position.z - Target.position.z));
            followPoint = GetFollowPosition();
            followAngle = followTargetRotation
                ? Target.eulerAngles.z
                : transform.eulerAngles.z;
            followVelocity = Vector3.zero;
            followAngularVelocity = 0f;
            followPoseInitialized = true;
            ApplyCameraPose();
        }

        private void LateUpdate()
        {
            ResolveBalanceTarget();
            if (Target == null)
                return;

            if (!followPoseInitialized)
                SnapToTarget();

            if (Time.unscaledTime >= positionDampingOverrideEndTime)
            {
                positionDampingOverride = -1f;
                positionDampingOverrideEndTime = float.PositiveInfinity;
            }

            if (Time.deltaTime <= 0f)
            {
                ApplyCameraPose();
                return;
            }

            float activePositionDamping = positionDampingOverride >= 0f
                ? positionDampingOverride
                : positionDamping;
            followPoint = Vector3.SmoothDamp(
                followPoint,
                GetFollowPosition(),
                ref followVelocity,
                Mathf.Max(0.0001f, activePositionDamping));

            if (followTargetRotation)
            {
                followAngle = Mathf.SmoothDampAngle(
                    followAngle,
                    Target.eulerAngles.z,
                    ref followAngularVelocity,
                    Mathf.Max(0.0001f, rotationDamping));
            }

            ApplyCameraPose();
        }

        private void ApplyCameraPose()
        {
            Quaternion cameraRotation = Quaternion.Euler(0f, 0f, followAngle);
            Vector3 cameraPosition = followPoint
                                     - cameraRotation
                                     * Vector3.forward
                                     * cameraDistance;
            transform.SetPositionAndRotation(cameraPosition, cameraRotation);
        }

        private void OnValidate()
        {
            positionDamping = Mathf.Max(0f, positionDamping);
            rotationDamping = Mathf.Max(0f, rotationDamping);
        }
    }
}
