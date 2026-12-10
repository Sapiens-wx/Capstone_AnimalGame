using System.Collections.Generic;
using AnimalGame.MapTest;
using AnimalGame.World;
using UnityEngine;

namespace AnimalGame.Animals
{
    [DisallowMultipleComponent]
    [AddComponentMenu("Animal Game/Animals/Animal Motor")]
    public sealed class AnimalMotor : MonoBehaviour
    {
        internal const float ShallowTurnDegrees = 45f;
        private const float MaxGroundTurnSpeedLoss = .8f;
        private const float EscapeClearanceSeconds = .15f;
        private const float MaxTurnSweepDegrees = 15f;

        private static readonly float[] avoidanceAngles =
        {
            0f,
            30f,
            -30f,
            60f,
            -60f,
            90f,
            -90f,
            120f,
            -120f
        };

        public bool HasTarget { get; private set; }
        public bool HasArrived { get; private set; }
        public float CurrentSpeedMetersPerSecond { get; private set; }
        public Vector2 TargetMapPosition { get; private set; }
        public Vector2 FacingMapDirection { get; private set; } = Vector2.up;
        public bool IsAerialMovement { get; private set; }
        public bool IsPerchedMovement { get; private set; }
        private List<Vector2> aerialPath;
        private int pathIndex;
        public void SetPerchedMode(bool perched) { IsPerchedMovement = perched; }
        public void SetMovementSpeed(float speed) { targetSpeedMetersPerSecond = Mathf.Max(0f, speed); }
        public Vector2 CurrentMapPosition
        {
            get
            {
                if (map != null
                    && map.TrySampleWorldPosition(
                        transform.position,
                        out Vector2 mapPosition,
                        out _))
                {
                    return mapPosition;
                }

                return Vector2.zero;
            }
        }

        private MapTestSceneController map;
        private AnimalSpeciesConfig config;
        private float targetSpeedMetersPerSecond;
        private Vector2 desiredFacingMapDirection = Vector2.up;
        private int sharpFacingTurnDirection;
        private Vector2 impactVelocity;
        private float blockedTime;
        private bool wasDisplaced;
        private bool facingLocked;
        private bool isEscapeTarget;
        private Vector2 escapeAvoidanceDirection;
        private int escapeAvoidanceSide;
        private float escapeClearanceTime;
        // Optional constraints apply to the actual avoidance step as well as planned segments.
        public System.Func<Vector2, Vector2, bool> SegmentFilter { get; set; }
        public bool IsFacingLocked => facingLocked;
        public float? FacingTurnSpeedDegreesPerSecond { get; set; }
        public void LockFacing(Vector2 direction) { facingLocked = true; FaceMapDirection(direction); }
        public void ClearMovementOverrides() { facingLocked = false; SegmentFilter = null; FacingTurnSpeedDegreesPerSecond = null; IsPerchedMovement = false; }
        public AnimalMovementResult Result { get; private set; }
        public bool IsDisplaced => impactVelocity.sqrMagnitude > .001f || wasDisplaced;
        public void Knockback(Vector2 direction, float distance)
        {
            if (direction.sqrMagnitude < .000001f || distance <= 0f) return;
            impactVelocity += direction.normalized * distance * 5f;
            wasDisplaced = true;
        }

        public void Initialize(
            MapTestSceneController mapController,
            AnimalSpeciesConfig speciesConfig)
        {
            map = mapController;
            config = speciesConfig;
            FacingMapDirection = map != null
                ? map.WorldDirectionToMapDirection(transform.up)
                : Vector2.up;
            if (FacingMapDirection.sqrMagnitude < 0.000001f)
                FacingMapDirection = Vector2.up;
            desiredFacingMapDirection = FacingMapDirection;
            sharpFacingTurnDirection = 0;
            Stop();
        }

        public bool SetTarget(
            Vector2 mapPositionMeters,
            float speedMetersPerSecond)
        {
            return SetTargetInternal(
                mapPositionMeters,
                speedMetersPerSecond,
                false);
        }

        internal bool SetEscapeTarget(Vector2 mapPositionMeters, float speedMetersPerSecond) =>
            SetTargetInternal(mapPositionMeters, speedMetersPerSecond, false, escapeTarget: true);

        /// <summary>
        /// Starts a free flight to a playable map
        /// position, with map bounds and enclosed rooms checked at each step.
        /// </summary>
        public bool SetAerialTarget(
            Vector2 mapPositionMeters,
            float speedMetersPerSecond)
        {
            return SetTargetInternal(
                mapPositionMeters,
                speedMetersPerSecond,
                true);
        }

        // A distance budget may cross several samples in one frame. Never skip a
        // collision check, or consume path distance while the motor is blocked.
        public bool SetAerialPath(IReadOnlyList<Vector2> points, float speed)
        {
            if (points == null || points.Count == 0) return false;
            Vector2 previous = CurrentMapPosition;
            foreach (Vector2 point in points)
            {
                if (!CanFlySegment(previous, point)) return false;
                previous = point;
            }
            if (!SetAerialTarget(points[points.Count - 1], speed)) return false;
            aerialPath = new List<Vector2>(points);
            pathIndex = 0;
            return true;
        }

        public bool CanFlySegment(Vector2 start, Vector2 end)
        {
            if (map == null || config == null || !map.TrySampleMapPosition(start, out _)
                || !map.TrySampleMapPosition(end, out _)) return false;
            float radius = config.BodyRadiusMeters;
            var sweep = InteractionShape.Capsule(start, end, radius);
            if (AnimalIndoorArea.Blocks(sweep, map, gameObject.scene)) return false;
            if (!map.TrySampleMapPosition(end + Vector2.right * radius, out _)
                || !map.TrySampleMapPosition(end - Vector2.right * radius, out _)
                || !map.TrySampleMapPosition(end + Vector2.up * radius, out _)
                || !map.TrySampleMapPosition(end - Vector2.up * radius, out _)) return false;
            int count = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / .1f));
            Vector2 previous = start;
            for (int i = 1; i <= count; i++)
            {
                Vector2 next = Vector2.Lerp(start, end, i / (float)count);
                if (!map.TrySampleMapPosition(next, out _)
                    || (SegmentFilter != null && !SegmentFilter(previous, next))) return false;
                previous = next;
            }
            return !WorldInteractionQuery.Query(sweep,
                WorldInteractionKind.Actor, map, gameObject.scene, ignore: transform,
                previous: InteractionShape.Circle(start, config.BodyRadiusMeters));
        }

        private bool SetTargetInternal(
            Vector2 mapPositionMeters,
            float speedMetersPerSecond,
            bool aerialMovement,
            bool escapeTarget = false)
        {
            if (map == null || !map.TrySampleMapPosition(mapPositionMeters, out _) || IsIndoor(mapPositionMeters))
                return false;

            TargetMapPosition = mapPositionMeters;
            aerialPath = null;
            targetSpeedMetersPerSecond = Mathf.Max(0f, speedMetersPerSecond);
            IsAerialMovement = aerialMovement;
            if (isEscapeTarget && !escapeTarget) ResetEscapeAvoidance();
            isEscapeTarget = escapeTarget;
            if (!HasTarget || HasArrived) { Result = AnimalMovementResult.Moving; blockedTime = 0f; }
            HasTarget = true;
            HasArrived = false;
            return true;
        }

        public void Stop()
        {
            aerialPath = null;
            HasTarget = false;
            HasArrived = false;
            CurrentSpeedMetersPerSecond = 0f;
            IsAerialMovement = false;
            isEscapeTarget = false;
            ResetEscapeAvoidance();
            Result = AnimalMovementResult.Stopped;
            blockedTime = 0f;
        }

        public void FaceMapPosition(Vector2 mapPositionMeters)
        {
            Vector2 direction = mapPositionMeters - CurrentMapPosition;
            FaceMapDirection(direction);
        }

        public void FaceMapDirection(Vector2 mapDirection)
        {
            if (mapDirection.sqrMagnitude <= 0.000001f)
                return;

            desiredFacingMapDirection = mapDirection.normalized;
        }

        public void Tick(float deltaTime)
        {
            if (map == null || config == null || deltaTime <= 0f)
                return;

            Vector2 currentMapPosition = CurrentMapPosition;
            if (TickDisplacement(deltaTime)) return;
            if (HasTarget && aerialPath != null)
            {
                TickAerialPath(deltaTime);
                RotateTowardsDesiredFacing(deltaTime);
                return;
            }
            if (HasTarget)
            {
                Vector2 toTarget = TargetMapPosition - currentMapPosition;
                float distance = toTarget.magnitude;
                if (distance <= config.ArrivalDistanceMeters)
                {
                    HasTarget = false;
                    HasArrived = true;
                    CurrentSpeedMetersPerSecond = 0f;
                    IsAerialMovement = false;
                    ResetEscapeAvoidance();
                    Result = AnimalMovementResult.Reached;
                }
                else
                {
                    float travelBudget = targetSpeedMetersPerSecond * deltaTime;
                    if (travelBudget > 0f
                        && TryChooseMovementStep(
                            currentMapPosition,
                            toTarget / distance,
                            distance,
                            travelBudget,
                            deltaTime,
                            out Vector2 movementDirection,
                            out float step))
                    {
                        if (facingLocked)
                        {
                            ApplyMapPosition(currentMapPosition + movementDirection * step);
                            RotateTowardsDesiredFacing(deltaTime);
                        }
                        else
                        {
                            desiredFacingMapDirection = movementDirection;
                            step = AdvanceAlongFacing(currentMapPosition, movementDirection, distance, step, deltaTime);
                        }

                        RecordMovement(step, deltaTime);
                        return;
                    }

                    RecordMovement(0f, deltaTime);
                }
            }
            else
            {
                CurrentSpeedMetersPerSecond = 0f;
            }

            RotateTowardsDesiredFacing(deltaTime);
        }

        public bool TeleportToMapPosition(Vector2 mapPositionMeters)
        {
            if (map == null || !map.TrySampleMapPosition(mapPositionMeters, out _) || IsIndoor(mapPositionMeters))
                return false;

            ApplyMapPosition(mapPositionMeters);
            sharpFacingTurnDirection = 0;
            aerialPath = null;
            HasTarget = false;
            HasArrived = true;
            CurrentSpeedMetersPerSecond = 0f;
            IsAerialMovement = false;
            isEscapeTarget = false;
            ResetEscapeAvoidance();
            GetComponent<AnimalTurnDeformation>()?.ResetDeformation();
            return true;
        }

        public bool CanOccupyMapPosition(Vector2 mapPositionMeters, bool ignoreGround = false)
        {
            if (map == null || config == null
                || !map.TrySampleMapPosition(mapPositionMeters, out _) || IsIndoor(mapPositionMeters))
            {
                return false;
            }

            if (!ignoreGround && !CanWalkAt(mapPositionMeters)) return false;
            return !WorldInteractionQuery.Query(
                InteractionShape.Capsule(mapPositionMeters, mapPositionMeters, config.BodyRadiusMeters),
                ignoreGround ? WorldInteractionKind.Actor : WorldInteractionKind.Collision | WorldInteractionKind.BodyCollision,
                map, gameObject.scene, ignore: transform);
        }

        private bool TryChooseMovementStep(
            Vector2 currentMapPosition,
            Vector2 directDirection,
            float distance,
            float travelBudget,
            float deltaTime,
            out Vector2 movementDirection,
            out float step)
        {
            if (IsAerialMovement)
            {
                movementDirection = directDirection;
                step = Mathf.Min(distance, travelBudget);
                return CanFlySegment(currentMapPosition, currentMapPosition + movementDirection * step);
            }

            if (isEscapeTarget)
                return TryChooseEscapeStep(currentMapPosition, directDirection, distance, travelBudget, deltaTime,
                    out movementDirection, out step);
            return TryChooseGroundStep(currentMapPosition, directDirection, distance, travelBudget,
                out movementDirection, out step);
        }

        private bool TryChooseGroundStep(
            Vector2 currentMapPosition,
            Vector2 directDirection,
            float distance,
            float travelBudget,
            out Vector2 movementDirection,
            out float step,
            int side = 0)
        {
            foreach (float angle in avoidanceAngles)
            {
                if (side != 0 && angle * side <= 0f) continue;
                Vector2 candidateDirection = Rotate(directDirection, angle);
                if (!TryGroundStep(currentMapPosition, candidateDirection, distance, travelBudget, out step))
                    continue;

                movementDirection = candidateDirection;
                return true;
            }

            movementDirection = Vector2.zero;
            step = 0f;
            return false;
        }

        private bool TryGroundStep(Vector2 position, Vector2 direction, float distance, float travelBudget, out float step)
        {
            // An animal can retreat backwards while it keeps facing the threat.
            Vector2 facing = facingLocked ? desiredFacingMapDirection : direction;
            Vector2 targetFacing = map.MapDirectionToWorldDirection(facing);
            float turn = Mathf.Clamp01(.5f * (1f - Vector2.Dot(transform.up, targetFacing)));
            step = Mathf.Min(distance, travelBudget * (1f - MaxGroundTurnSpeedLoss * turn));
            return CanTraverseSegment(position, position + direction * step);
        }

        private void ResetEscapeAvoidance()
        {
            escapeAvoidanceDirection = Vector2.zero;
            escapeAvoidanceSide = 0;
            escapeClearanceTime = 0f;
        }

        private bool TryChooseEscapeStep(Vector2 position, Vector2 direct, float distance, float travelBudget,
            float deltaTime, out Vector2 movementDirection, out float step)
        {
            if (escapeAvoidanceSide == 0)
            {
                if (!TryChooseGroundStep(position, direct, distance, travelBudget, out movementDirection, out step))
                    return false;
                if (movementDirection == direct) return true;
            }
            else
            {
                float probeDistance = config.BodyRadiusMeters * 2f;
                bool clear = CanTraverseSegment(position, position + direct * probeDistance);
                escapeClearanceTime = clear ? escapeClearanceTime + deltaTime : 0f;
                if (escapeClearanceTime >= EscapeClearanceSeconds
                    && TryGroundStep(position, direct, distance, travelBudget, out step))
                {
                    ResetEscapeAvoidance();
                    movementDirection = direct;
                    return true;
                }

                // Keep the same heading while it is inside the existing 120-degree steering range.
                if (Vector2.Dot(direct, escapeAvoidanceDirection) >= -.5f
                    && TryGroundStep(position, escapeAvoidanceDirection, distance, travelBudget, out step))
                {
                    movementDirection = escapeAvoidanceDirection;
                    return true;
                }
                if (!TryChooseGroundStep(position, direct, distance, travelBudget, out movementDirection, out step, escapeAvoidanceSide)
                    && !TryChooseGroundStep(position, direct, distance, travelBudget, out movementDirection, out step, -escapeAvoidanceSide))
                    return false;
            }

            escapeAvoidanceDirection = movementDirection;
            escapeAvoidanceSide = Vector2.SignedAngle(direct, movementDirection) > 0f ? 1 : -1;
            return true;
        }

        private void TickAerialPath(float dt)
        {
            float remaining = targetSpeedMetersPerSecond * dt, moved = 0f;
            while (aerialPath != null && pathIndex < aerialPath.Count)
            {
                Vector2 current = CurrentMapPosition;
                Vector2 delta = aerialPath[pathIndex] - current;
                float distance = delta.magnitude;
                if (distance < .00001f) { pathIndex++; continue; }
                if (remaining <= 0f) break;
                float step = Mathf.Min(distance, remaining);
                Vector2 next = current + delta / distance * step;
                if (!CanFlySegment(current, next))
                {
                    blockedTime += dt;
                    Result = blockedTime > 2f ? AnimalMovementResult.NoProgress : AnimalMovementResult.Blocked;
                    CurrentSpeedMetersPerSecond = moved / dt;
                    return;
                }
                if (!facingLocked) desiredFacingMapDirection = delta / distance;
                ApplyMapPosition(next);
                remaining -= step;
                moved += step;
                if (step >= distance - .00001f) pathIndex++;
            }
            blockedTime = 0f;
            CurrentSpeedMetersPerSecond = moved / dt;
            Result = AnimalMovementResult.Moving;
            if (aerialPath != null && pathIndex >= aerialPath.Count)
            {
                aerialPath = null;
                HasTarget = false;
                HasArrived = true;
                IsAerialMovement = false;
                CurrentSpeedMetersPerSecond = 0f;
                Result = AnimalMovementResult.Reached;
            }
        }

        private bool IsObstacleSweepBlocked(
            Vector2 startMapPosition,
            Vector2 endMapPosition)
        {
            var sweep = InteractionShape.Capsule(startMapPosition, endMapPosition, config.BodyRadiusMeters);
            return AnimalIndoorArea.Blocks(sweep, map, gameObject.scene)
                || WorldInteractionQuery.Query(sweep, WorldInteractionKind.Collision | WorldInteractionKind.BodyCollision,
                    map, gameObject.scene, ignore: transform,
                    previous: InteractionShape.Circle(startMapPosition, config.BodyRadiusMeters));
        }

        private bool IsIndoor(Vector2 mapPosition) => AnimalIndoorArea.Blocks(
            InteractionShape.Circle(mapPosition, config.BodyRadiusMeters), map, gameObject.scene);

        private bool CanWalkAt(Vector2 position)
        {
            if (map.TrySampleStaticWaterMapPosition(position, out float depth) && depth > config.MaximumWalkWaterDepthMeters) return false;
            if (config.MaximumWalkSlopeDegrees >= 90f) return map.TrySampleMapPosition(position, out _);
            return AnimalTerrainQuery.TrySample(map, position, out var sample)
                && sample.SlopeDegrees <= config.MaximumWalkSlopeDegrees + .001f;
        }

        public bool CanTraverseSegment(Vector2 start, Vector2 end)
        {
            if (map == null || config == null || IsObstacleSweepBlocked(start, end)) return false;
            if (SegmentFilter != null && !SegmentFilter(start, end)) return false;
            Vector2 spacing = map.SampleSpacing(start);
            float stride = Mathf.Clamp(Mathf.Min(spacing.x, spacing.y) * .5f, .05f, .25f);
            int count = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / stride));
            Vector2 previous = start;
            for (int i = 0; i <= count; i++)
            {
                Vector2 position = Vector2.Lerp(start, end, i / (float)count);
                if (!CanWalkAt(position) || (i > 0 && SegmentFilter != null && !SegmentFilter(previous, position))) return false;
                previous = position;
            }
            return true;
        }

        private void RecordMovement(float distance, float deltaTime)
        {
            CurrentSpeedMetersPerSecond = distance / deltaTime;
            blockedTime = distance > 0f ? 0f : blockedTime + deltaTime;
            Result = distance > 0f ? AnimalMovementResult.Moving
                : blockedTime > 2f ? AnimalMovementResult.NoProgress : AnimalMovementResult.Blocked;
        }

        private float AdvanceAlongFacing(Vector2 start, Vector2 direction, float distanceToTarget,
            float distanceBudget, float deltaTime)
        {
            Vector2 targetFacing = map.MapDirectionToWorldDirection(direction);
            float remainingTurn = Vector2.SignedAngle(transform.up, targetFacing);
            float turnBudget = GetFacingTurnSpeed(remainingTurn, deltaTime) * deltaTime;
            float startAngle = transform.eulerAngles.z;
            float turn = Mathf.Clamp(remainingTurn, -turnBudget, turnBudget);
            ApplyFacingAngle(startAngle + turn);

            if (Mathf.Abs(remainingTurn) <= .001f)
            {
                ApplyMapPosition(start + direction * distanceBudget);
                return distanceBudget;
            }
            if (turnBudget <= 0f) return 0f;

            // Tighten the turn near a fixed destination so the animal can reach
            // it. Escape steering refreshes its short target as the animal moves.
            float turnFraction = Mathf.Abs(turn) / turnBudget;
            if (!isEscapeTarget)
                distanceBudget = Mathf.Min(distanceBudget, .5f * distanceToTarget * turnBudget * Mathf.Deg2Rad);
            int sweeps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(turn) / MaxTurnSweepDegrees));
            float arcStep = distanceBudget * turnFraction / sweeps;
            Vector2 position = start;
            Vector2 startTangent = map.WorldDirectionToMapDirection(Rotate(Vector2.up, startAngle));
            float traveled = 0f;
            int sweep;
            for (sweep = 1; sweep <= sweeps; sweep++)
            {
                Vector2 endTangent = map.WorldDirectionToMapDirection(Rotate(Vector2.up, startAngle + turn * sweep / sweeps));
                float halfAngle = .5f * Vector2.Angle(startTangent, endTangent) * Mathf.Deg2Rad;
                float chordScale = halfAngle > .001f ? Mathf.Sin(halfAngle) / halfAngle : 1f;
                Vector2 next = position + (startTangent + endTangent).normalized * (arcStep * chordScale);
                if (!CanMoveSegment(position, next)) break;
                position = next;
                traveled += arcStep;
                startTangent = endTangent;
            }

            if (sweep > sweeps && turnFraction < 1f)
            {
                float straightStep = distanceBudget * (1f - turnFraction);
                Vector2 next = position + direction * straightStep;
                if (CanMoveSegment(position, next))
                {
                    position = next;
                    traveled += straightStep;
                }
            }

            if (traveled > 0f) ApplyMapPosition(position);
            return traveled;
        }

        private bool CanMoveSegment(Vector2 start, Vector2 end)
            => IsAerialMovement ? CanFlySegment(start, end) : CanTraverseSegment(start, end);

        private void ApplyMapPosition(Vector2 mapPositionMeters)
        {
            Vector3 worldPosition = map.MapPositionToWorld(mapPositionMeters);
            worldPosition.z = transform.position.z;
            transform.position = worldPosition;
            WorldInteraction.MarkHierarchySpatialDirty(transform);
        }

        internal bool TryGetDesiredFacingAngle(out float targetAngle)
        {
            Vector2 worldDirection = map != null ? map.MapDirectionToWorldDirection(desiredFacingMapDirection) : Vector2.zero;
            targetAngle = Vector2.SignedAngle(Vector2.up, worldDirection);
            return worldDirection.sqrMagnitude > 0.000001f;
        }

        private void RotateTowardsDesiredFacing(float deltaTime)
        {
            if (!TryGetDesiredFacingAngle(out float targetAngle)) return;
            float currentAngle = transform.eulerAngles.z;
            float remainingTurn = Mathf.DeltaAngle(currentAngle, targetAngle);
            float turnBudget = GetFacingTurnSpeed(remainingTurn, deltaTime) * deltaTime;
            ApplyFacingAngle(Mathf.MoveTowardsAngle(currentAngle, targetAngle, turnBudget));
        }

        private float GetFacingTurnSpeed(float remainingTurn, float deltaTime)
        {
            float turnSpeed = Mathf.Max(0f, FacingTurnSpeedDegreesPerSecond ?? config.TurnSpeedDegreesPerSecond);
            if (config.ShallowTurnSpeedMultiplier < 1f)
            {
                int direction = remainingTurn < 0f ? -1 : 1;
                // Carry a sharp turn through to its target at full speed.
                if (Mathf.Abs(remainingTurn) > ShallowTurnDegrees + .001f)
                    sharpFacingTurnDirection = direction;
                else if (sharpFacingTurnDirection != direction)
                {
                    sharpFacingTurnDirection = 0;
                    turnSpeed *= config.ShallowTurnSpeedMultiplier;
                }

                if (Mathf.Abs(remainingTurn) <= turnSpeed * deltaTime)
                    sharpFacingTurnDirection = 0;
            }

            return turnSpeed;
        }

        private void ApplyFacingAngle(float angle)
        {
            transform.rotation = Quaternion.Euler(0f, 0f, angle);
            WorldInteraction.MarkHierarchySpatialDirty(transform);
            FacingMapDirection = map.WorldDirectionToMapDirection(transform.up);
        }

        private bool TickDisplacement(float deltaTime)
        {
            Vector2 position = CurrentMapPosition;
            bool steep = !IsAerialMovement && !IsPerchedMovement && config.MaximumWalkSlopeDegrees < 90f
                && AnimalTerrainQuery.TrySample(map, position, out var ground)
                && ground.SlopeDegrees > config.SlideSlopeDegrees + .001f;
            if (!steep && !wasDisplaced && impactVelocity.sqrMagnitude <= .001f) return false;
            ResetEscapeAvoidance();
            wasDisplaced = true;
            // Passive movement uses solid sweeps, but may enter dangerous slopes/water.
            if (!IsAerialMovement && !IsPerchedMovement && AnimalTerrainQuery.TrySample(map, position, out var sampledGround))
            {
                if (sampledGround.SlopeDegrees > config.SlideSlopeDegrees + .001f)
                    impactVelocity += -sampledGround.Gradient.normalized * 6f * deltaTime;
            }
            float damping = Mathf.Exp(-5f * deltaTime);
            Vector2 delta = impactVelocity * ((1f - damping) / 5f);
            impactVelocity *= damping;
            int steps = Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / .1f));
            for (int i = 0; i < steps; i++)
            {
                Vector2 next = position + delta / steps;
                if (!map.TrySampleMapPosition(next, out _) || IsObstacleSweepBlocked(position, next))
                { impactVelocity = Vector2.zero; wasDisplaced = false; CurrentSpeedMetersPerSecond = 0f; return true; }
                ApplyMapPosition(next);
                position = next;
            }
            CurrentSpeedMetersPerSecond = impactVelocity.magnitude;
            if (impactVelocity.sqrMagnitude < .001f) { impactVelocity = Vector2.zero; wasDisplaced = false; }
            return true;
        }

        private static Vector2 Rotate(Vector2 value, float degrees)
        {
            float radians = degrees * Mathf.Deg2Rad;
            float cosine = Mathf.Cos(radians);
            float sine = Mathf.Sin(radians);
            return new Vector2(
                value.x * cosine - value.y * sine,
                value.x * sine + value.y * cosine).normalized;
        }

        private static float DistanceSquaredToSegment(
            Vector2 point,
            Vector2 segmentStart,
            Vector2 segmentEnd)
        {
            Vector2 segment = segmentEnd - segmentStart;
            float lengthSquared = segment.sqrMagnitude;
            if (lengthSquared <= 0.000001f)
                return (point - segmentStart).sqrMagnitude;

            float t = Mathf.Clamp01(
                Vector2.Dot(point - segmentStart, segment) / lengthSquared);
            Vector2 closest = segmentStart + segment * t;
            return (point - closest).sqrMagnitude;
        }
    }
}
