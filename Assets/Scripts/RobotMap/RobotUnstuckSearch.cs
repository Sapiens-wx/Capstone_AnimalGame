using System.Collections.Generic;
using System.Diagnostics;
using AnimalGame.MapTest;
using AnimalGame.World;
using UnityEngine;

namespace AnimalGame.RobotMap
{
    internal enum RobotUnstuckResult { Searching, AlreadyClear, Found, NoSafePosition }

    internal sealed class RobotUnstuckSearch
    {
        private const float MaximumRadiusMeters = 48f;
        private const float EscapeDistanceMeters = 6f;
        private static readonly long SearchBudgetTicks = Stopwatch.Frequency / 250; // 4 ms per frame.
        private static readonly float[] SearchRadiiMeters = { 8f, 24f, MaximumRadiusMeters };
        private static readonly float[] HeadingChanges = { 0f, -45f, 45f, -90f, 90f, -135f, 135f, 180f };
        private static readonly float[] ExitTurns = { -45f, 45f, -90f, 90f };

        private readonly RobotMover mover;
        private readonly HeightMapTraversalEvaluator evaluator;
        private readonly MapTestSceneController map;
        private readonly Vector2 origin;
        private readonly IEnumerator<Vector2> candidates = CandidateOffsets().GetEnumerator();
        private bool checkedOrigin;

        internal RobotUnstuckSearch(RobotMover mover, HeightMapTraversalEvaluator evaluator, MapTestSceneController map)
        {
            this.mover = mover;
            this.evaluator = evaluator;
            this.map = map;
            origin = InteractionShape.ToQuery(mover.transform.position, map);
        }

        internal RobotUnstuckResult Advance(out Vector2 destination, out Quaternion rotation)
        {
            Vector2 currentWorld = mover.transform.position;
            Vector2 currentMap = InteractionShape.ToQuery(currentWorld, map);
            Quaternion currentRotation = mover.transform.rotation;
            destination = currentWorld;
            rotation = currentRotation;

            bool resumed = checkedOrigin;
            if (!resumed)
            {
                checkedOrigin = true;
                if (TryFindExit(currentMap, currentRotation, requirePivot: true, out _))
                    return RobotUnstuckResult.AlreadyClear;
            }

            long deadline = Stopwatch.GetTimestamp() + SearchBudgetTicks;
            InteractionShape sourceBody = BodyAt(currentWorld, currentRotation);
            while (candidates.MoveNext())
            {
                Vector2 point = origin + candidates.Current;
                if ((point - currentMap).sqrMagnitude <= MaximumRadiusMeters * MaximumRadiusMeters
                    && TryFindExit(point, currentRotation, requirePivot: false, out Quaternion heading))
                {
                    Vector2 world = map.MapPositionToWorld(point);
                    InteractionShape targetBody = BodyAt(world, heading);
                    // Skip garbage on the jump only. Station walls and boundary colliders still block it.
                    if (!mover.QueryCollisionSweep(sourceBody, targetBody, map, skipGarbage: true)
                        && StaysWithinPlayableMap(currentMap, point))
                    {
                        if (PlayerDroveClear()) return RobotUnstuckResult.AlreadyClear;
                        destination = world;
                        rotation = heading;
                        return RobotUnstuckResult.Found;
                    }
                }
                if (Stopwatch.GetTimestamp() >= deadline) return RobotUnstuckResult.Searching;
            }

            return PlayerDroveClear() ? RobotUnstuckResult.AlreadyClear : RobotUnstuckResult.NoSafePosition;

            // The player and nearby props can move between search frames.
            bool PlayerDroveClear() => resumed
                && TryFindExit(currentMap, currentRotation, requirePivot: true, out _);
        }

        private bool TryFindExit(Vector2 position, Quaternion rotation, bool requirePivot, out Quaternion heading)
        {
            heading = rotation;
            if (!map.TrySampleStaticWaterMapPosition(position, out float depth)
                || depth > map.Presentation.MaximumPassableStaticWaterDepthMeters + .0001f)
                return false;

            Vector2 world = map.MapPositionToWorld(position);
            foreach (float turn in HeadingChanges)
            {
                Quaternion facing = rotation * Quaternion.Euler(0f, 0f, turn);
                InteractionShape body = BodyAt(world, facing);
                if (!CanOccupy(body))
                {
                    if (requirePivot && turn == 0f) return false;
                    continue;
                }

                Vector2 forward = map.WorldDirectionToMapDirection(facing * Vector3.up);
                bool canLeave = HasExitRoute(position, forward, facing, body);
                if (!canLeave && (requirePivot || turn == 0f))
                    canLeave = HasExitRoute(position, -forward, facing, body);
                if (!canLeave) continue;
                if (requirePivot && turn != 0f && !CanPivot(world, rotation, turn)) continue;

                heading = facing;
                return true;
            }
            return false;
        }

        private bool HasExitRoute(Vector2 position, Vector2 direction, Quaternion rotation, InteractionShape body)
        {
            Vector2 exit = position + direction * EscapeDistanceMeters;
            if (!CanDrive(position, exit, direction, body)) return false;

            // A clear strip between obstacles still needs an exit at the far end.
            float continuation = evaluator.RobotFootprintLengthMeters;
            InteractionShape exitBody = body.Translated(exit - position);
            if (CanDrive(exit, exit + direction * continuation, direction, exitBody)) return true;

            Vector2 exitWorld = map.MapPositionToWorld(exit);
            Vector2 exitWorldDirection = map.MapDirectionToWorldDirection(direction);
            foreach (float turn in ExitTurns)
            {
                Quaternion delta = Quaternion.Euler(0f, 0f, turn);
                Vector2 turnedDirection = map.WorldDirectionToMapDirection(delta * exitWorldDirection);
                InteractionShape turnedBody = BodyAt(exitWorld, rotation * delta);
                if (CanOccupy(turnedBody)
                    && CanDrive(exit, exit + turnedDirection * continuation, turnedDirection, turnedBody)
                    && CanPivot(exitWorld, rotation, turn))
                    return true;
            }
            return false;
        }

        private bool CanDrive(Vector2 start, Vector2 end, Vector2 direction, InteractionShape body)
        {
            InteractionShape endBody = body.Translated(end - start);
            if (!InteractionPushPlan.FitsMap(endBody, map) || mover.QueryCollisionSweep(body, endBody, map))
                return false;

            Vector2 worldDirection = map.MapDirectionToWorldDirection(direction);
            if (!IsStable(evaluator.EvaluateCurrentSurface(map.MapPositionToWorld(start), worldDirection))
                || !IsStable(evaluator.EvaluateMapTerrainPath(start, end))
                || !IsStable(evaluator.EvaluateCurrentSurface(map.MapPositionToWorld(end), worldDirection)))
                return false;

            float length = Vector2.Distance(start, end);
            float spacing = Mathf.Max(.1f, evaluator.PathSampleSpacingMeters);
            for (float distance = spacing; distance < length; distance += spacing)
                if (!InteractionPushPlan.FitsMap(body.Translated(direction * distance), map)) return false;

            return true;
        }

        private bool CanPivot(Vector2 world, Quaternion initialRotation, float turn)
        {
            InteractionShape previous = BodyAt(world, initialRotation);
            int samples = Mathf.CeilToInt(Mathf.Abs(turn) / 15f);
            for (int i = 1; i <= samples; i++)
            {
                Quaternion rotation = initialRotation * Quaternion.Euler(0f, 0f, turn * i / samples);
                InteractionShape next = BodyAt(world, rotation);
                if (!InteractionPushPlan.FitsMap(next, map) || mover.QueryCollisionSweep(previous, next, map))
                    return false;
                previous = next;
            }
            return true;
        }

        private InteractionShape BodyAt(Vector2 world, Quaternion rotation) =>
            mover.GetCollisionShapeAt(world, rotation, map, mover.CollisionSkin);

        private bool CanOccupy(InteractionShape body) => InteractionPushPlan.FitsMap(body, map)
            && !WorldInteractionQuery.Query(body, InteractionPushPlan.Solids, map, mover.gameObject.scene,
                ignore: mover.transform);

        private bool IsStable(SlopeTraversalResult result) => result.HasData && result.IsPassable
            && !result.RequiresHardStop && result.MaximumDownhillAngle <= evaluator.MaximumDownhillSlopeAngle
            && evaluator.ClassifyUphillSlope(result.MaximumSurfaceSlopeAngle) != UphillSlopeLevel.LevelThree;

        private bool StaysWithinPlayableMap(Vector2 start, Vector2 end)
        {
            // A starting pose beyond the boundary can reenter the map before checking the remaining segment.
            bool enteredMap = map.TrySampleMapPosition(start, out _);
            int samples = Mathf.CeilToInt(Vector2.Distance(start, end) / .5f);
            for (int i = 1; i < samples; i++)
            {
                bool insideMap = map.TrySampleMapPosition(Vector2.Lerp(start, end, i / (float)samples), out _);
                if (enteredMap && !insideMap) return false;
                enteredMap = insideMap;
            }
            return true;
        }

        private static IEnumerable<Vector2> CandidateOffsets()
        {
            float innerRadius = 0f;
            foreach (float outerRadius in SearchRadiiMeters)
            {
                float spacing = innerRadius == 0f ? .5f : 1f;
                int inner = Mathf.FloorToInt(innerRadius / spacing);
                int outer = Mathf.FloorToInt(outerRadius / spacing);
                var offsets = new List<Vector2Int>();
                for (int x = -outer; x <= outer; x++)
                for (int y = -outer; y <= outer; y++)
                {
                    int distanceSquared = x * x + y * y;
                    if (distanceSquared > inner * inner && distanceSquared <= outer * outer)
                        offsets.Add(new Vector2Int(x, y));
                }

                offsets.Sort((first, second) =>
                {
                    int order = first.sqrMagnitude.CompareTo(second.sqrMagnitude);
                    if (order != 0) return order;
                    order = first.x.CompareTo(second.x);
                    return order != 0 ? order : first.y.CompareTo(second.y);
                });
                foreach (Vector2Int offset in offsets)
                    yield return (Vector2)offset * spacing;

                innerRadius = outerRadius;
            }
        }
    }
}
