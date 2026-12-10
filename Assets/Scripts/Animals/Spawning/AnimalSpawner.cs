using System.Collections;
using System.Collections.Generic;
using AnimalGame.MapTest;
using AnimalGame.World;
using Clipper2Lib;
using UnityEngine;

namespace AnimalGame.Animals
{
    public sealed class AnimalSpawner : MonoBehaviour
    {
        internal const float OuterRadiusMultiplier = 5f;
        private const float SpawnCheckInterval = 9f;
        private const int Scale = 10000;
        [SerializeField, Min(0)] private int maximumAnimals = 30;

        private sealed class Candidate
        {
            public AnimalSpawnInfo Info;
            public Paths64 Region, Triangles;
            public readonly List<Vegetation> Plants = new();
            public double Area;
            public float Probability;
            public bool HasWonSpawnRoll;
            public AnimalGroup Group;
            public Vector2 GroupSpawnCenter;
            public Vegetation GroupVegetation;
        }

        private IEnumerator Start()
        {
            yield return new WaitForSeconds(3f + Random.value);
            while (true)
            {
                double nextCheckAt = Time.timeAsDouble + SpawnCheckInterval;
                var level = HeightMapPlayerSceneBootstrap.inst;
                if (level != null && level.robot != null && level.map != null && level.InitialViewRadiusMeters > 0f && level.map.HasGeneratedMap
                    && level.map.LevelAsset.AnimalSpawnRegions != null && CanSpawnInLevel(level))
                    yield return Check(level);
                yield return new WaitForSeconds(Mathf.Max(0f, (float)(nextCheckAt - Time.timeAsDouble)));
            }
        }

        private IEnumerator Check(HeightMapPlayerSceneBootstrap level)
        {
            if (AnimalAgent.ActiveAgentCount >= maximumAnimals) yield break;

            var map = level.map;
            Vector2 center = InteractionShape.ToQuery(ObservationPosition(level), map);
            float radius = level.InitialViewRadiusMeters;
            float outer = radius * OuterRadiusMultiplier;
            float inner = ExclusionRadius(level, radius);
            if (inner >= outer) yield break;
            Vector2 extent = Vector2.one * outer;
            Vector2 boundsMin = center - extent, boundsMax = center + extent;
            var origin = ToPoint(center);
            const int sides = 128;
            // Circumscribe the exclusion circle so every sampled point is at least 2R away.
            var hole = Clipper.Ellipse(origin, inner * Scale / Mathf.Cos(Mathf.PI / sides), 0, sides);
            hole.Reverse();
            var ring = new Paths64 { Clipper.Ellipse(origin, outer * Scale, 0, sides), hole };
            var candidates = new List<Candidate>();
            List<WorldInteraction> vegetation = null;
            foreach (var species in map.LevelAsset.AnimalSpawnRegions.Regions)
            {
                if (species.species == AnimalSpecies.Unknown)
                    continue;

                var info = AnimalInfoLibrary.Active.BySpecies[species.species].spawnInfo;
                if (info == null || info.Prefab == null || info.BaseSpawnProbability <= 0f) continue;
                yield return NextSpawnFrame();
                if (!CanContinueCheck(level, map)) yield break;

                var paths = new Paths64();
                foreach (var polygon in species.polygons)
                {
                    if (!OverlapsBounds(polygon.vertices, boundsMin, boundsMax)) continue;
                    paths.Add(Path(polygon.vertices, false));
                    foreach (var h in polygon.holes) paths.Add(Path(h.vertices, true));
                }
                if (paths.Count == 0) continue;
                var region = Clipper.Intersect(paths, ring, FillRule.NonZero);
                if (region.Count == 0) continue;
                var candidate = new Candidate { Info = info, Region = region, Probability = info.BaseSpawnProbability };
                if (info.BoundVegetation != VegetationKind.None)
                {
                    if (vegetation == null)
                    {
                        vegetation = new List<WorldInteraction>();
                        WorldInteractionQuery.Query(InteractionShape.Circle(center, outer), WorldInteractionKind.Vegetation,
                            map, gameObject.scene, vegetation);
                    }
                    foreach (var item in vegetation)
                        if (item is Vegetation plant && plant != null && plant.isActiveAndEnabled && plant.vegetationKind == info.BoundVegetation)
                        {
                            var shape = plant.GetShape(map);
                            if (Contains(region, shape.Center)) candidate.Plants.Add(plant);
                        }
                    if (candidate.Plants.Count == 0) continue;
                }
                candidates.Add(candidate);
            }
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
            }
            try
            {
                bool remaining;
                do
                {
                    remaining = false;
                    foreach (var c in candidates)
                    {
                        if (c.Probability <= 0f) continue;
                        if (c.Probability >= 1f || Random.value < c.Probability)
                        {
                            yield return NextSpawnFrame();
                            if (!CanContinueCheck(level, map)) yield break;
                            if (c.Plants.Count == 0 && c.Triangles == null && !Triangulate(c))
                            {
                                c.Probability = 0f;
                                continue;
                            }
                            Vector2 currentCenter = InteractionShape.ToQuery(ObservationPosition(level), map);
                            SpawnCandidate(c, map, currentCenter, ExclusionRadius(level, radius), outer);
                            if (AnimalAgent.ActiveAgentCount >= maximumAnimals) yield break;
                        }
                        float next = c.Probability - c.Info.ProbabilityReduction;
                        c.Probability = next < c.Probability ? next : 0f;
                        remaining |= c.Probability > 0f;
                    }
                } while (remaining);
            }
            finally
            {
                foreach (var c in candidates) c.Group?.ChooseRandomLeader();
            }
        }

        private bool CanContinueCheck(HeightMapPlayerSceneBootstrap level, MapTestSceneController map) =>
            level != null && level.robot != null && map != null && level.map == map
            && map.HasGeneratedMap && CanSpawnInLevel(level)
            && AnimalAgent.ActiveAgentCount < maximumAnimals;

        private static bool CanSpawnInLevel(HeightMapPlayerSceneBootstrap level) =>
            OpeningWildlifeTutorial.IsCompleteOrNotRequired(level.gameObject.scene);

        private static Vector2 ObservationPosition(HeightMapPlayerSceneBootstrap level) =>
            level.Drone?.HasDroneView == true ? level.Drone.Position : level.robot.MapPosition;

        private static float ExclusionRadius(HeightMapPlayerSceneBootstrap level, float groundRadius)
        {
            float radius = groundRadius * 2f;
            if (!level.scanChargeUi.TryGetDroneVisionPixels(out Rect viewport)) return radius;

            Camera camera = level.mapCamera;
            Vector2 origin = InteractionShape.ToQuery(level.Drone.Position, level.map);
            for (int i = 0; i < 4; i++)
            {
                Vector3 pixel = new((i & 1) == 0 ? viewport.xMin : viewport.xMax, i < 2 ? viewport.yMin : viewport.yMax, 0f);
                Vector2 corner = InteractionShape.ToQuery(camera.ScreenToWorldPoint(pixel), level.map);
                radius = Mathf.Max(radius, (corner - origin).magnitude);
            }
            return radius;
        }

        private static IEnumerator NextSpawnFrame()
        {
            do { yield return null; } while (Time.timeScale <= 0f);
        }

        private static bool OverlapsBounds(Vector2[] vertices, Vector2 min, Vector2 max)
        {
            if (vertices.Length < 3) return false;
            Vector2 polygonMin = vertices[0], polygonMax = vertices[0];
            for (int i = 1; i < vertices.Length; i++)
            {
                polygonMin = Vector2.Min(polygonMin, vertices[i]);
                polygonMax = Vector2.Max(polygonMax, vertices[i]);
            }
            return polygonMin.x <= max.x && polygonMax.x >= min.x &&
                   polygonMin.y <= max.y && polygonMax.y >= min.y;
        }

        private static bool Triangulate(Candidate candidate)
        {
            if (Clipper.Triangulate(candidate.Region, out candidate.Triangles) != TriangulateResult.success) return false;
            foreach (var triangle in candidate.Triangles) candidate.Area += System.Math.Abs(Clipper.Area(triangle));
            return candidate.Area > 0;
        }

        private static void SpawnCandidate(Candidate c, MapTestSceneController map, Vector2 center, float inner, float outer)
        {
            bool firstGroupRoll = c.Info.IsSocial && !c.HasWonSpawnRoll;
            c.HasWonSpawnRoll = true;
            if (c.Group?.Members.Count > 0)
            {
                Vegetation groupVegetation = c.GroupVegetation;
                if (c.Plants.Count > 0 && (groupVegetation == null || !groupVegetation.isActiveAndEnabled)) return;
                Vector2 groupCenter = c.GroupSpawnCenter;
                Vector2 memberPoint = groupCenter + Direction(Random.value * Mathf.PI * 2f)
                    * (Random.Range(2f, 3f) * GroupSpacing(c));
                SpawnAt(c, map, center, inner, outer, memberPoint, groupVegetation, groupCenter);
                return;
            }

            if (!TrySampleSpawnPoint(c, map, out Vector2 point, out Vegetation vegetation)) return;
            if (!firstGroupRoll)
            {
                SpawnAt(c, map, center, inner, outer, point, vegetation, point);
                return;
            }

            float radius = GroupSpacing(c) / Mathf.Sqrt(3f);
            float angle = Random.value * Mathf.PI * 2f;
            for (int i = 0; i < 3; i++)
            {
                Vector2 memberPoint = point + Direction(angle + i * Mathf.PI * 2f / 3f) * radius;
                SpawnAt(c, map, center, inner, outer, memberPoint, vegetation, point);
            }
        }

        private static float GroupSpacing(Candidate c) => c.Info.Prefab.Config.BodyRadiusMeters * 2f + .1f;

        private static Vector2 Direction(float angle) => new(Mathf.Cos(angle), Mathf.Sin(angle));

        private static bool TrySampleSpawnPoint(Candidate c, MapTestSceneController map, out Vector2 point,
            out Vegetation vegetation)
        {
            vegetation = null;
            if (c.Plants.Count > 0)
            {
                vegetation = c.Plants[Random.Range(0, c.Plants.Count)];
                if (vegetation == null || !vegetation.isActiveAndEnabled)
                {
                    point = default;
                    return false;
                }
                var plant = vegetation.GetShape(map);
                point = plant.Center + Direction(Random.value * Mathf.PI * 2f)
                    * (plant.Radius + c.Info.Prefab.Config.BodyRadiusMeters + .01f);
            }
            else
            {
                double pick = Random.value * c.Area;
                int i = 0;
                for (; i < c.Triangles.Count - 1; i++)
                    if ((pick -= System.Math.Abs(Clipper.Area(c.Triangles[i]))) <= 0) break;
                var t = c.Triangles[i];
                float u = Mathf.Sqrt(Random.value);
                point = Vector2.Lerp(InMeters(t[0]), Vector2.Lerp(InMeters(t[1]), InMeters(t[2]), Random.value), u);
            }
            return true;
        }

        private static void SpawnAt(Candidate c, MapTestSceneController map, Vector2 center, float inner, float outer,
            Vector2 point, Vegetation vegetation, Vector2 groupCenter)
        {
            if ((c.Info.IsSocial || vegetation != null) && !Contains(c.Region, point)) return;
            float distanceSquared = (point - center).sqrMagnitude;
            if (distanceSquared < inner * inner || distanceSquared > outer * outer) return;
            if (!map.TrySampleMapPosition(point, out float altitude)) return;
            if ((c.Info.MinimumAltitude > 0 || c.Info.MaximumAltitude < int.MaxValue)
                && (altitude < c.Info.MinimumAltitude || altitude > c.Info.MaximumAltitude))
                return;
            if (AnimalIndoorArea.Blocks(InteractionShape.Circle(point, c.Info.Prefab.Config.BodyRadiusMeters),
                    map, map.gameObject.scene)) return;

            var animal = Instantiate(c.Info.Prefab, map.MapPositionToWorld(point), c.Info.Prefab.transform.rotation, map.transform);
            if (vegetation != null && animal.Behaviour is TreeBirdBehaviour bird)
                bird.BindBirthTree(vegetation.GetComponentInParent<TreeHabitat>(), false);
            if (!animal.TryInitialize(spawnedAtRuntime: true))
            {
                animal.gameObject.SetActive(false);
                Destroy(animal.gameObject);
                return;
            }
            if (!c.Info.IsSocial) return;
            animal.Runtime.Group?.Remove(animal);
            c.Group ??= new AnimalGroup();
            if (c.Group.Members.Count == 0)
            {
                c.GroupSpawnCenter = groupCenter;
                c.GroupVegetation = vegetation;
                animal.Simulation.RegisterSpawnGroup(c.Group);
            }
            c.Group.Add(animal);
        }

        private static Point64 ToPoint(Vector2 p) => new Point64((double)p.x * Scale, (double)p.y * Scale);
        private static Vector2 InMeters(Point64 p) => new Vector2(p.X, p.Y) / Scale;
        private static Path64 Path(Vector2[] points, bool hole)
        {
            var path = new Path64(points.Length);
            foreach (var p in points) path.Add(ToPoint(p));
            if (Clipper.IsPositive(path) == hole) path.Reverse();
            return path;
        }
        private static bool Contains(Paths64 region, Vector2 position)
        {
            var point = ToPoint(position);
            bool inside = false;
            foreach (var path in region)
            {
                var result = Clipper.PointInPolygon(point, path);
                if (result == PointInPolygonResult.IsOn) return true;
                if (result == PointInPolygonResult.IsInside) inside = !inside;
            }
            return inside;
        }
    }
}
