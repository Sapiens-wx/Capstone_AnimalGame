using System;
using System.Reflection;
using AnimalGame.Garbage;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AnimalGame.Editor
{
    public static class RobotUnstuckRegressionChecks
    {
        private static readonly Vector2 Centre = new(16f, 16f);

        public static void RunBatch()
        {
            try
            {
                CheckNearestOverlapEscape();
                CheckWallsAndGarbage();
                CheckBodyStaysInsideMap();
                CheckWaterAndSlope();
                CheckSkipsDeadEndAndSearchesBeyond24Meters();
                CheckTurnsTowardExit();
                CheckUsesEquippedLegs();
                Debug.Log("Robot unstuck checks PASS: pose, collision, wall, garbage, boundary, water, slope, radius, exit and legs.");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static void CheckNearestOverlapEscape()
        {
            using var f = new Fixture();
            f.Find("AlreadyClear", out _);
            WorldInteraction prop = f.Obstacle(Centre + Vector2.left, new Vector2(1.5f, 2f),
                WorldInteractionKind.BodyCollision | WorldInteractionKind.Pushable);
            Vector3 propBefore = prop.WorldPosition;
            f.Find("Found", out Vector2 destination);
            Require(Vector2.Distance(destination, Centre + Vector2.right) < 0.001f,
                "Unstuck did not choose the nearest sample with room for the full vehicle and its collision skin.");
            Require(prop.WorldPosition == propBefore, "Searching moved the pushable obstacle.");
        }

        private static void CheckWallsAndGarbage()
        {
            using var f = new Fixture();
            var eastWall = f.Obstacle(Centre + Vector2.right * 2f, new Vector2(.2f, 4.2f));
            f.Obstacle(Centre + Vector2.left * 2f, new Vector2(.2f, 4.2f));
            f.Obstacle(Centre + Vector2.up * 2f, new Vector2(4.2f, .2f));
            f.Obstacle(Centre + Vector2.down * 2f, new Vector2(4.2f, .2f));
            f.Place(Centre + Vector2.right * 4f);
            f.Find("AlreadyClear", out _);
            f.Place(Centre);
            f.Find("NoSafePosition", out _);

            eastWall.gameObject.AddComponent<GarbageItem>();
            f.Find("Found", out Vector2 destination);
            Require(destination.x > Centre.x + 2f,
                "The jump did not escape through the garbage opening.");
        }

        private static void CheckBodyStaysInsideMap()
        {
            using var f = new Fixture();
            f.Mover.LocalSize = Vector2.one * 3.5f;
            f.Place(new Vector2(1f, 16f));
            f.Find("Found", out Vector2 inside);
            Require(Vector2.Distance(inside, new Vector2(2f, 16f)) < 0.001f,
                "Unstuck accepted a vehicle that overhangs the map boundary.");
        }

        private static void CheckWaterAndSlope()
        {
            using (var f = new Fixture())
            {
                f.Map.Presentation.FillStaticWaterDepth(0.5f);
                f.Find("AlreadyClear", out _);
                f.Map.Presentation.PaintStaticWaterDepth(Centre, 2.5f, StaticWaterDepthPaintMode.Set,
                    targetDepthMeters: 3f, depthStepMeters: 0f, strength: 1f, hardness: 1f);
                f.Find("Found", out Vector2 destination);
                Require(f.Map.TrySampleStaticWaterMapPosition(destination, out float depth)
                    && depth <= f.Map.Presentation.MaximumPassableStaticWaterDepthMeters,
                    "Unstuck accepted a deep-water landing.");
                f.Map.Presentation.FillStaticWaterDepth(3f);
                f.Find("NoSafePosition", out _);
            }

            using var steep = new Fixture(160f);
            steep.Find("NoSafePosition", out _);
        }

        private static void CheckSkipsDeadEndAndSearchesBeyond24Meters()
        {
            using var f = new Fixture(sizeMeters: 128f);
            Vector2 start = new(40f, 64f);
            f.Map.Presentation.FillStaticWaterDepth(3f);
            f.PaintDry(start + Vector2.up * 4.5f, 3f);
            f.PaintDry(start + Vector2.right * 37f, 9f);
            f.Place(start);
            f.Find("Found", out Vector2 landing, out Quaternion facing);

            Require(Vector2.Distance(landing, start) is > 24f and <= 48f,
                "The search selected the isolated island or failed to reach the outer search ring.");
            f.Place(landing);
            f.Mover.transform.rotation = facing;
            f.Find("AlreadyClear", out _);
        }

        private static void CheckTurnsTowardExit()
        {
            using var f = new Fixture();
            f.Map.Presentation.FillStaticWaterDepth(3f);
            f.PaintDry(Centre + Vector2.left * 8f, 7f);
            f.Obstacle(Centre + Vector2.up * 1.5f, new Vector2(32f, .2f));
            f.Obstacle(Centre + Vector2.down * 1.5f, new Vector2(32f, .2f));
            f.Find("Found", out Vector2 landing, out Quaternion facing);
            Require(landing.x < Centre.x && Vector2.Dot(facing * Vector3.up, Vector2.left) > .999f,
                "The robot did not face the clear end of the corridor.");
            f.Place(landing);
            f.Mover.transform.rotation = facing;
            f.Find("AlreadyClear", out _);
        }

        private static void CheckUsesEquippedLegs()
        {
            using var f = new Fixture(elevationRange: 32f);
            RobotLegType previous = f.Mover.EquippedLegs;
            try
            {
                f.Mover.EquipLegs(RobotLegType.Tracks);
                f.SetTrackSlopeLimit(38f);
                f.Find("NoSafePosition", out _);
                f.Mover.EquipLegs(RobotLegType.Spider);
                f.Find("AlreadyClear", out _);
            }
            finally
            {
                f.Mover.EquipLegs(previous);
            }
        }

        private sealed class Fixture : IDisposable
        {
            private const BindingFlags SearchMembers = BindingFlags.Instance | BindingFlags.NonPublic;
            private static readonly Type SearchType = typeof(RobotMover).Assembly
                .GetType("AnimalGame.RobotMap.RobotUnstuckSearch", throwOnError: true);
            private static readonly MethodInfo AdvanceSearch = SearchType.GetMethod("Advance", SearchMembers);
            private readonly Scene scene = EditorSceneManager.NewPreviewScene();
            private readonly Texture2D height = new(2, 2, TextureFormat.R16, false, true);
            private readonly TiledMapTestFixture mapFixture;
            private readonly HeightMapTraversalEvaluator evaluator;
            public readonly MapTestSceneController Map;
            public readonly RobotMover Mover;

            public Fixture(float elevationRange = 1f, float sizeMeters = 32f)
            {
                ushort high = elevationRange > 1f ? ushort.MaxValue : (ushort)0;
                height.SetPixelData(new ushort[] { 0, 0, high, high }, 0);
                height.Apply();
                Map = MakeObject("Unstuck map").AddComponent<MapTestSceneController>();
                Map.enabled = false;
                mapFixture = new TiledMapTestFixture(Map, height, sizeMeters, 2f, elevationRange);
                evaluator = Map.gameObject.AddComponent<HeightMapTraversalEvaluator>();
                var evaluatorSettings = new SerializedObject(evaluator);
                evaluatorSettings.FindProperty("robotFootprintLengthMeters").floatValue = 2f;
                evaluatorSettings.FindProperty("robotFootprintWidthMeters").floatValue = 1.5f;
                evaluatorSettings.ApplyModifiedPropertiesWithoutUndo();
                evaluator.Initialize(Map);
                Mover = MakeObject("Robot").AddComponent<RobotMover>();
                Mover.transform.localScale = new Vector3(2f, 2f, 1f);
                Mover.CollisionShape = CollisionShape.Box;
                Mover.LocalSize = new Vector2(1.5f, 2f);
                Mover.SetTraversalEvaluator(evaluator);
                Place(Centre);
            }

            public void Place(Vector2 point) => Mover.transform.position = Map.MapPositionToWorld(point);

            public void PaintDry(Vector2 point, float radius) => Map.Presentation.PaintStaticWaterDepth(
                point, radius, StaticWaterDepthPaintMode.Set, targetDepthMeters: 0f,
                depthStepMeters: 0f, strength: 1f, hardness: 1f);

            public void SetTrackSlopeLimit(float degrees) => evaluator.SetMaximumPassableSlopeAngle(degrees);

            public void Find(string expected, out Vector2 destination) => Find(expected, out destination, out _);

            public void Find(string expected, out Vector2 destination, out Quaternion facing)
            {
                Vector3 before = Mover.transform.position;
                Quaternion beforeRotation = Mover.transform.rotation;
                object search = Activator.CreateInstance(SearchType, SearchMembers, binder: null,
                    new object[] { Mover, evaluator, Map }, culture: null);
                var args = new object[] { Vector2.zero, Quaternion.identity };
                string outcome;
                do { outcome = AdvanceSearch.Invoke(search, args).ToString(); }
                while (outcome == "Searching");
                Require(outcome == expected, $"Expected {expected}, received {outcome}.");
                Require(Mover.transform.position == before && Mover.transform.rotation == beforeRotation,
                    "Destination search moved or rotated the robot.");
                destination = default;
                facing = (Quaternion)args[1];
                if (expected == "Found")
                    Require(Map.TrySampleWorldPosition((Vector2)args[0], out destination, out _),
                        "Search returned a position without map height data.");
            }

            public WorldInteraction Obstacle(Vector2 point, Vector2 size,
                WorldInteractionKind kind = WorldInteractionKind.Collision)
            {
                var prop = MakeObject("Unstuck obstacle").AddComponent<WorldInteraction>();
                prop.ColliderType = ColliderType.Custom;
                prop.ColliderShape = WorldInteractionColliderShape.Box;
                prop.LocalSize = size;
                prop.LocalScale = new Vector3(2f, 2f, 1f);
                prop.WorldPosition = Map.MapPositionToWorld(point);
                prop.SetKind(kind);
                return prop;
            }

            private GameObject MakeObject(string name)
            {
                var go = new GameObject(name);
                SceneManager.MoveGameObjectToScene(go, scene);
                return go;
            }

            public void Dispose()
            {
                mapFixture.Dispose();
                Object.DestroyImmediate(height);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
