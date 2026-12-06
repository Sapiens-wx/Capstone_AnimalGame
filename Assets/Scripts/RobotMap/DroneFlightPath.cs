using System.Collections.Generic;
using AnimalGame.MapTest;
using AnimalGame.World;
using UnityEngine;

namespace AnimalGame.RobotMap
{
    internal sealed class DroneFlightPath
    {
        private const float TerrainClearance = 2f;
        private const float ReturnBodyClearance = 1.9f;
        private const float AirframeRadius = .65f;
        private const float GridStep = 5f;
        private static readonly Vector2Int[] Neighbors =
        {
            Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left,
            new(-1, 1), new(1, 1), new(1, -1), new(-1, -1)
        };

        private readonly MapTestSceneController map;
        private readonly RobotMover player;
        private readonly List<WorldInteraction> obstacles = new();
        private readonly List<Vector2Int> frontier = new();
        private readonly Dictionary<Vector2Int, RouteNode> nodes = new();

        private readonly struct RouteNode
        {
            public readonly Vector2Int Parent;
            public readonly float Distance;

            public RouteNode(Vector2Int parent, float distance)
            {
                Parent = parent;
                Distance = distance;
            }
        }

        public DroneFlightPath(MapTestSceneController map, RobotMover player)
        {
            this.map = map;
            this.player = player;
        }

        // A single segment query covers prop footprints. Sample along the segment
        // as well, since most of the landscape is a height field without colliders.
        public bool TryGetClearElevation(Vector2 start, Vector2 end, float ceiling, out float elevation)
        {
            elevation = float.NegativeInfinity;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / 1.25f));
            for (int i = 0; i <= steps; i++)
            {
                Vector2 point = Vector2.Lerp(start, end, (float)i / steps);
                if (!map.TrySampleMapPosition(point, out float terrain)) return false;
                elevation = Mathf.Max(elevation, terrain + TerrainClearance);
                if (elevation > ceiling) return false;
            }

            WorldInteractionQuery.Query(InteractionShape.Capsule(start, end, AirframeRadius),
                InteractionPushPlan.Solids, map, player.gameObject.scene, obstacles, ignore: player.transform);
            foreach (WorldInteraction obstacle in obstacles)
            {
                WeatherTower tower = obstacle.GetComponentInParent<WeatherTower>();
                if (tower != null)
                    elevation = Mathf.Max(elevation, tower.RoofElevationMeters + TerrainClearance);
                else if (map.TrySampleMapPosition(obstacle.GetShape(map).Center, out float baseHeight))
                {
                    float propHeight = obstacle is Vegetation { vegetationKind: VegetationKind.Tree or VegetationKind.DeadTree }
                        ? 8f : 2f;
                    elevation = Mathf.Max(elevation, baseHeight + propHeight + TerrainClearance);
                }
                if (elevation > ceiling) return false;
            }

            // The player may be out on a roof whose floor-only colliders are excluded
            // from world queries. Preserve that floor along the final approach.
            if (player.TowerSupportHeightMeters is float support
                && player.SupportingWeatherTower is { Phase: WeatherTowerPhase.Outdoor }
                && (end - InteractionShape.ToQuery(player.MapPosition, map)).sqrMagnitude < 4f)
                elevation = Mathf.Max(elevation, support + TerrainClearance);
            return elevation <= ceiling;
        }

        public bool TryGetReturnClearElevation(Vector2 start, Vector2 end, Vector2 home, float ceiling, out float elevation)
        {
            Vector2 fromBody = start - home;
            Vector2 segment = end - start;
            float closest = Mathf.Clamp01(-Vector2.Dot(fromBody, segment) / Mathf.Max(.000001f, segment.sqrMagnitude));
            float clearanceSquared = ReturnBodyClearance * ReturnBodyClearance;
            // An aircraft already above the body can leave it, but subsequent
            // return segments detour around the body until the hatches open.
            if (fromBody.sqrMagnitude >= clearanceSquared
                && (fromBody + segment * closest).sqrMagnitude < clearanceSquared)
            {
                elevation = float.NegativeInfinity;
                return false;
            }
            return TryGetClearElevation(start, end, ceiling, out elevation);
        }

        public bool PlanReturn(Vector2 start, Vector2 home, Vector2 approach, float radius, float ceiling, List<Vector2> route)
        {
            route.Clear();
            if (TryGetReturnClearElevation(start, approach, home, ceiling, out _))
            {
                route.Add(approach);
                return true;
            }

            // Search a local grid bounded by the wireless range. Exact segment
            // tests join the current aircraft position to that grid.
            frontier.Clear();
            nodes.Clear();
            Vector2Int source = Vector2Int.RoundToInt((start - approach) / GridStep);
            Vector2Int startKey = new(int.MinValue, int.MinValue);
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                Vector2Int seed = source + new Vector2Int(x, y);
                Vector2 point = approach + (Vector2)seed * GridStep;
                if ((point - home).sqrMagnitude > radius * radius
                    || !TryGetReturnClearElevation(start, point, home, ceiling, out _)) continue;
                nodes.Add(seed, new RouteNode(startKey, Vector2.Distance(start, point)));
                frontier.Add(seed);
            }

            while (frontier.Count > 0)
            {
                int bestIndex = 0;
                float bestScore = float.PositiveInfinity;
                for (int i = 0; i < frontier.Count; i++)
                {
                    Vector2Int candidate = frontier[i];
                    float score = nodes[candidate].Distance + ((Vector2)candidate).magnitude * GridStep;
                    if (score >= bestScore) continue;
                    bestIndex = i;
                    bestScore = score;
                }
                Vector2Int current = frontier[bestIndex];
                frontier.RemoveAt(bestIndex);
                Vector2 position = approach + (Vector2)current * GridStep;

                if (current == Vector2Int.zero)
                {
                    for (Vector2Int next = current; next != startKey; next = nodes[next].Parent)
                        route.Add(approach + (Vector2)next * GridStep);
                    route.Reverse();
                    return true;
                }

                foreach (Vector2Int step in Neighbors)
                {
                    Vector2Int next = current + step;
                    Vector2 point = approach + (Vector2)next * GridStep;
                    if ((point - home).sqrMagnitude > radius * radius) continue;
                    float distance = nodes[current].Distance + ((Vector2)step).magnitude * GridStep;
                    bool known = nodes.TryGetValue(next, out RouteNode old);
                    if ((known && distance >= old.Distance)
                        || !TryGetReturnClearElevation(position, point, home, ceiling, out _)) continue;
                    nodes[next] = new RouteNode(current, distance);
                    if (!known) frontier.Add(next);
                }
            }
            return false;
        }
    }
}
