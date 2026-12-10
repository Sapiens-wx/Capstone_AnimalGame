using System;
using System.Collections.Generic;
using System.Reflection;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.RobotArm;
using AnimalGame.World;
using AnimalGame.Garbage;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AnimalGame.Editor
{
    public static class RobotArmRegressionChecks
    {
        private static readonly List<string> passed = new();
        public static void RunSpatialIndexChecks()
        {
            CheckGeometry();
            CheckColliderShapes();
            CheckRegistry();
            CheckInteractionKinds();
            CheckQuadTree();
            CheckSpatialDirty();
            Debug.Log("Spatial compatibility checks PASS: geometry, registration, kind masks, quadtree equivalence and dirty updates.");
        }
        [MenuItem("Animal Game/Validation/Run Collider Shape Checks")]
        public static void RunColliderShapeChecks()
        {
            CheckGeometry();
            CheckColliderShapes();
            Debug.Log("Collider shape checks PASS: source priority, circle geometry/motion, index updates and box/circle queries.");
        }

        [MenuItem("Animal Game/Validation/Run Arm Scale Checks")]
        public static void RunArmScaleChecks()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/Resources/Robot/RobotMarker.prefab");
            foreach (float size in new[] { .5f, 2f })
                foreach (float loopSize in new[] { 0f, 1f, 8f })
                foreach (float xOffset in new[] { 0f, .12f, -.07f })
                {
                    Scene scene = EditorSceneManager.NewPreviewScene();
                    try
                    {
                        var root = new GameObject("Arm scale regression");
                        root.SetActive(false);
                        SceneManager.MoveGameObjectToScene(root, scene);
                        var arms = root.AddComponent<RobotArmController>();
                        EditorUtility.CopySerialized(prefab.GetComponent<RobotArmController>(), arms);
                        Set(arms, "armColor", Color.white);
                        Transform frame = Object.Instantiate(prefab.transform.Find("Marker Visual Root"), root.transform);
                        Set(root.GetComponent<RobotMarkerView>(), "markerVisualRoot", frame);
                        Set(arms, "armScale", size);
                        Set(arms, "handScale", .37f);
                        Set(arms, "lowerArmScale", loopSize);
                        Set(arms, "lowerArmXOffset", xOffset);
                        Set(arms, "stepDelta", 1f);
                        Call(arms, "Awake");
                        Call(arms, "EnsureVisuals");
                        float connector = (float)Get(arms, "connectorExtendDuration");
                        float extension = (float)Get(arms, "extendDuration");
                        float total = connector + extension + (float)Get(arms, "handExtendDuration");
                        foreach (string side in new[] { "left", "right" })
                        {
                            object arm = Get(arms, side);
                            var upper = (SpriteRenderer)arm.GetType().GetField("UpperSprite").GetValue(arm);
                            var lower = (SpriteRenderer)arm.GetType().GetField("LowerSprite").GetValue(arm);
                            var hand = (SpriteRenderer)arm.GetType().GetField("HandSprite").GetValue(arm);
                            Transform loop = lower.transform.Find("Loopable");
                            Bounds loopBounds = loop.GetComponent<SpriteRenderer>().sprite.bounds;
                            Vector3 anchorPoint = new Vector3(0f, loopBounds.min.y, 0f);
                            Vector3 anchorBefore = loop.localPosition + loop.localRotation * Vector3.Scale(loop.localScale, anchorPoint);
                            Vector3 upperTarget = upper.transform.localScale, lowerTarget = lower.transform.localScale;
                            Transform source = prefab.transform.Find("Marker Visual Root").Find(upper.transform.parent.name);
                            Vector3 expectedUpper = source.Find("Upper Arm").localScale * size;
                            Vector3 expectedLower = source.Find("Lower Arm").localScale * size;
                            float sign = side == "left" ? 1f : -1f;
                            expectedUpper.x = sign * Mathf.Abs(expectedUpper.x);
                            expectedLower.x = sign * Mathf.Abs(expectedLower.x);
                            Require(upperTarget == expectedUpper && lowerTarget == expectedLower,
                                "Arm Scale did not multiply both authored scales");
                            // Traverse the same phases forward and backward, including repeated deployment.
                            foreach (Vector2 direction in new[] { Vector2.up, new Vector2(.6f, .8f), new Vector2(-.6f, .8f) })
                            foreach (float time in new[] { 0f, connector * .5f, connector,
                                connector + extension * .5f, total, connector + extension * .5f,
                                connector, connector * .5f, 0f, total })
                            {
                                Set(arms, "targetLocal", direction * (float)Get(arms, "armLength") * .8f);
                                object pose = typeof(RobotArmController).GetMethod("DesiredPose",
                                    BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { arm.GetType(), typeof(float) }, null)
                                    .Invoke(arms, new[] { arm, (object)time });
                                arm.GetType().GetField("Pose").SetValue(arm, pose);
                                Set(arms, "deploymentTime", time);
                                Vector3 previousUpperScale = upper.transform.localScale;
                                Vector3 previousLowerScale = lower.transform.localScale;
                                Vector3 previousHandScale = hand.transform.localScale;
                                Call(arms, "ApplyVisuals", arm);
                                Require(upper.transform.parent.gameObject.activeSelf == (time > 0f),
                                    "Arm visibility did not follow deployment");
                                if (time == 0f)
                                {
                                    Require(upper.transform.localScale == previousUpperScale
                                        && lower.transform.localScale == previousLowerScale
                                        && hand.transform.localScale == previousHandScale, "Hidden arm scales changed");
                                    continue;
                                }
                                Vector3 anchorAfter = loop.localPosition + loop.localRotation * Vector3.Scale(loop.localScale, anchorPoint);
                                Require(Vector3.Distance(anchorBefore, anchorAfter) < .00001f,
                                    "Loopable body-side endpoint moved during scaling");
                                Require(upper.color.a == 1f && lower.color.a == 1f,
                                    "Deployment faded the arm instead of scaling it");
                                if (time == connector * .5f)
                                    Require(Vector3.Distance(lower.transform.localScale,
                                        new Vector3(lowerTarget.x, lowerTarget.y * .5f, lowerTarget.z)) < .00001f
                                        && upper.transform.localScale.y == 0f, "Body-side growth phase failed");
                                if (time == connector + extension * .5f)
                                    Require(Vector3.Distance(upper.transform.localScale,
                                        new Vector3(upperTarget.x, upperTarget.y * .5f, upperTarget.z)) < .00001f
                                        && lower.transform.localScale == lowerTarget, "Hand-side growth phase failed");
                                Require(upper.transform.localScale.x == upperTarget.x && lower.transform.localScale.x == lowerTarget.x
                                    && upper.transform.localScale.z == upperTarget.z && lower.transform.localScale.z == lowerTarget.z,
                                    "Deployment changed arm width or Z scale");
                                if (time == total)
                                    Require(upper.transform.localScale == upperTarget && lower.transform.localScale == lowerTarget
                                        && hand.transform.localScale == new Vector3(sign, 1f, 1f) * .37f,
                                        "Final arm/hand scales changed or accumulated across deployment");
                                Vector3 upperTip = upper.transform.TransformPoint(new Vector3(0f, upper.sprite.bounds.max.y, 0f));
                                {
                                    float bodyLength = (float)typeof(RobotArmController).GetMethod("LowerLengthAtScale",
                                        BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new[] { arm, (object)loopSize });
                                    Vector3 socket = (Vector2)arm.GetType().GetField("Socket").GetValue(arm);
                                    float socketX = (float)Get(arms, "diameter") * .5f
                                        * (float)Get(arms, "socketRadiusOfBody") + xOffset;
                                    Require(Vector3.Distance(socket, new Vector3(-sign * socketX, 0f, 0f)) < .0001f,
                                        "Lower Arm socket did not preserve mirrored X offset and player-local Y alignment");
                                    Require(Vector3.Distance(lower.transform.localPosition, socket) < .0001f,
                                        "Lower Arm sprite pivot detached from the body socket");
                                    float lowerGrowth = lower.transform.localScale.y / lowerTarget.y;
                                    Vector3 expectedAnchor = socket + lower.transform.localRotation
                                        * new Vector3(0f, bodyLength * lowerGrowth, 0f);
                                    Require(Vector3.Distance(upper.transform.position,
                                        frame.TransformPoint(expectedAnchor)) < .0001f,
                                        "Upper Arm sprite pivot detached from the Lower Arm tip");
                                }
                                Require(Vector3.Distance(upperTip, hand.transform.position) < .0001f,
                                    "Hand pivot detached from Upper Arm");
                                Vector2 endpoint = side == "left" ? arms.LeftHandWorld : arms.RightHandWorld;
                                Require(Vector2.Distance(endpoint, upperTip) < .0001f,
                                    "Interaction endpoint differs from the visible arm tip");
                            }
                            Sprite opened = (Sprite)Get(arms, "robotHandOpenSprite");
                            Sprite closed = (Sprite)Get(arms, "robotHandClosedSprite");
                            Require(opened != null && closed != null && opened != closed, "Open/closed sprites are not configured");
                            Vector3 handPosition = hand.transform.localPosition;
                            Quaternion handRotation = hand.transform.localRotation;
                            Vector3 handScale = hand.transform.localScale;
                            foreach (bool grip in new[] { true, true, false, false, true, false })
                            {
                                Call(arms, "SetHandGrip", grip);
                                Require(hand.transform.localPosition == handPosition
                                    && hand.transform.localRotation == handRotation && hand.transform.localScale == handScale,
                                    "SetHandGrip changed the hand transform");
                                Call(arms, "ApplyVisuals", arm);
                                Require(hand.sprite == (grip ? closed : opened), "Grab/release did not select the correct sprite");
                                Require(hand.transform.localPosition == handPosition
                                    && hand.transform.localRotation == handRotation && hand.transform.localScale == handScale,
                                    "Sprite bounds changed the hand transform on the next visual update");
                            }
                        }
                    }
                    finally { EditorSceneManager.ClosePreviewScene(scene); }
                }
            Debug.Log("Arm scale checks PASS: mirrored scales, anchored Loopable, growth/retraction, hand states and attachment endpoints.");
        }

        [MenuItem("Animal Game/Validation/Run Mechanical Arm Checks")]
        public static void Run()
        {
            passed.Clear();
            Check("IK reachable, mirrored, near and far limits", CheckIK);
            Check("Box/circle geometry and swept body collision", CheckGeometry);
            Check("Collider shape selection, sources, circle motion and index updates", CheckColliderShapes);
            Check("Unified types, multiple components, vegetations and overlap escape", CheckRegistry);
            Check("Body-only collision, grabbing and per-object push resistance", CheckInteractionKinds);
            Check("QuadTree matches exhaustive queries after movement, resizing, kind and scene changes", CheckQuadTree);
            Check("Dirty queue skips unchanged shapes and coalesces geometry edits", CheckSpatialDirty);
            Check("Held input retries, one/two-hand grabbing and early release", CheckGrabbing);
            Check("Centred input holds waste; deliberate inward input reaches recycling", CheckDocking);
            Check("Production chest settings, raw input and manual recycling", CheckControllerDocking);
            Check("Picking up and releasing a stationary case preserves the grip position", CheckCaseGripPosition);
            Check("Closing Cargo preserves player-deployed arms and folds presentation-only arms", CheckCargoArmReturn);
            Check("Case transfers keep full-sized arms and grasp the box inside the hatch", CheckCaseCarryGrip);
            Check("Chest-zone A release starts recycling immediately without docking or alignment", CheckInstantRecycle);
            Check("Medium garbage remains ready through the chest interior and recycles on close release", CheckMediumNearBodyRecycle);
            Check("Chest-zone recycling excludes outside positions, big garbage and falling", CheckInstantRecycleExclusions);
            Check("Manual medium edge grips retain their offset until recycling", CheckDockGripAdjustment);
            Check("Empty and heavy arm control remain outside automatic docking", CheckDockExclusions);
            Check("Garbage docking creates no runtime indicator", CheckNoDockIndicator);
            Check("Recycle hand tracking, inward limit, whole medium strokes and completion", CheckRecycleAnimation);
            Check("Small and medium recycling survives L3 release and ignores arm/grab input", CheckRecycleInputLatch);
            Check("Chest-zone A and L3 release starts recycling without a drop", CheckSimultaneousRecycleRelease);
            Check("Recycle cancels cleanly on falling, photo mode, external control or disable", CheckRecycleCancellation);
            Check("Recycle completion may disable the controller without restoring its input capture", CheckRecycleCompletionDisable);
            Check("Release A drops before retracting, idle arms stay still, and deployment resumes", RunRetractionChecks);
            Check("Station plug swaps one deployed wrist without retracting the arms", CheckStationPlugAfterClaws);
            Check("Arms deploy, grab and retract through world obstacles", CheckDeploymentCollision);
            Check("Only the body constrains unladen translation and rotation", CheckBodyCollision);
            Check("Player-local rate input, boundary body following and fallen restrictions", CheckTurning);
            Check("Stopped steering retains reverse only while steering continuously", CheckStoppedSteering);
            Check("Grab resistance scales movement and freezes held movement at one", CheckGrabResistance);
            Check("Held replacement updates owner, hand count and resistance", CheckHeldReplacement);
            Check("Held fragments spawn at the hand midpoint despite overlaps", CheckHeldFragmentSpawn);
            Check("Heavy pull needs reverse movement intent away from garbage", CheckHeavyPullIntent);
            Debug.Log("Mechanical arm checks PASS: " + passed.Count + " groups\n" + string.Join("\n", passed));
        }
        public static void RunBatch()
        {
            try { Run(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
        private static void Check(string name, Action test) { test(); passed.Add(name); }
        private static void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }

        private static void CheckIK()
        {
            foreach (float side in new[] { -1f, 1f })
                foreach (Vector2 target in new[] { new Vector2(.3f, .8f), new Vector2(0f, 10f), Vector2.zero })
                {
                    RobotArmController.SolveIK(target, .45f, .65f, side, out float a, out float b);
                    Vector2 end = Direction(a) * .45f + Direction(b) * .65f;
                    float expected = Mathf.Clamp(target.magnitude, .20001f, 1.09999f);
                    Require(!float.IsNaN(a) && !float.IsNaN(b), "IK produced NaN");
                    Require(Mathf.Abs(end.magnitude - expected) < .0002f, "IK length or clamping failed");
                    if (target.sqrMagnitude > 0f) Require(Vector2.Angle(end, target) < .1f, "IK missed requested direction");
                }
        }
        private static void CheckColliderShapes()
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            var texture = new Texture2D(8, 4);
            Sprite artwork = Sprite.Create(texture, new Rect(0f, 0f, 8f, 4f), Vector2.one * .5f, 4f);
            try
            {
                var root = new GameObject("Collider shape checks");
                SceneManager.MoveGameObjectToScene(root, scene);
                var item = root.AddComponent<WorldInteraction>();
                item.ColliderCenter = new Vector2(.25f, -.1f);
                Require(item.ColliderShape == WorldInteractionColliderShape.Box && item.GetShape(null).IsBox,
                    "Default collider shape changed");
                item.ColliderType = ColliderType.Custom;
                item.ColliderShape = WorldInteractionColliderShape.Circle;
                item.ColliderRadius = .4f;
                item.LocalScale = new Vector3(-2f, 3f, 1f);
                item.LocalRotation = Quaternion.Euler(0f, 0f, 25f);
                InteractionShape circle = item.GetShape(null);
                Require(!circle.IsBox && circle.A == circle.B && Mathf.Abs(circle.Radius - 1.2f) < .00001f
                    && Vector2.Distance(circle.Center, root.transform.TransformPoint(item.ColliderCenter)) < .00001f,
                    "Fallback circle ignored center, mirrored scale or radius");
                bool Hit(Vector2 point) => WorldInteractionQuery.Query(InteractionShape.Circle(point, 0f),
                    WorldInteractionKind.Collision, null, scene);
                Vector2 probe = circle.Center + Vector2.right * 1.5f;
                Require(!Hit(probe), "Circle index overestimated radius");
                item.ColliderRadius = .6f;
                Require(Hit(probe), "Circle radius edit did not refresh the index");
                item.ColliderCenter += Vector2.right * 10f;
                Require(!Hit(probe), "Circle center edit did not refresh the index");
                item.ColliderCenter = Vector2.zero;
                item.LocalScale = Vector3.one;
                item.LocalRotation = Quaternion.identity;
                item.LocalSize = Vector2.one * .1f;
                Require(Hit(Vector2.right * .5f), "Circle was missing before shape edit");
                item.ColliderShape = WorldInteractionColliderShape.Box;
                Require(!Hit(Vector2.right * .5f), "Collider shape edit did not refresh the index");

                var source = new GameObject("Sprite source");
                source.transform.SetParent(root.transform, false);
                source.transform.localPosition = new Vector3(2f, 1f);
                source.transform.localScale = new Vector3(-2f, 3f, 1f);
                var renderer = source.AddComponent<SpriteRenderer>();
                renderer.sprite = artwork;
                item.SpriteSource = renderer;
                Require(Vector2.Distance(item.GetShape(null).Center, item.ColliderCenter) < .00001f,
                    "Custom source used an assigned renderer");
                item.ColliderType = ColliderType.Sprite;
                Require(item.GetShape(null).IsBox && Vector2.Distance(item.GetShape(null).Center, renderer.bounds.center) < .00001f,
                    "Sprite box no longer used renderer bounds");
                item.ColliderShape = WorldInteractionColliderShape.Circle;
                item.ColliderCenter = new Vector2(.2f, -.3f);
                item.ColliderRadius = .4f;
                circle = item.GetShape(null);
                Require(Vector2.Distance(circle.Center, source.transform.TransformPoint(renderer.localBounds.center)) < .00001f
                    && Mathf.Abs(circle.Radius - 2f) < .00001f, "Sprite circle did not use artwork bounds");
                Matrix4x4 delta = Matrix4x4.TRS(new Vector3(3f, -1f), Quaternion.Euler(0f, 0f, 40f), new Vector3(2f, .5f, 1f));
                InteractionShape predicted = item.GetShapeAfterMotion(delta, null);
                Require(!predicted.IsBox && Vector2.Distance(predicted.Center, delta.MultiplyPoint3x4(circle.Center)) < .00001f
                    && Mathf.Abs(predicted.Radius - 4f) < .00001f, "Circle motion prediction ignored scale or source");
                source.transform.SetParent(null, true);
                Require(item.GetShapeAfterMotion(delta, null).Center == circle.Center,
                    "External sprite source moved with the interaction");
                item.SpriteSource = null;
                circle = item.GetShape(null);
                Require(Vector2.Distance(circle.Center, item.ColliderCenter) < .00001f
                    && Mathf.Abs(circle.Radius - item.ColliderRadius) < .00001f, "Missing sprite did not fall back to Custom");
                var boxSource = root.AddComponent<BoxCollider2D>();
                boxSource.offset = new Vector2(-1f, 2f);
                item.BoxSource = boxSource;
                Require(!item.GetShape(null).IsBox, "Sprite source used an unselected BoxCollider2D");
                item.ColliderType = ColliderType.Collider2D;
                Require(item.GetShape(null).IsBox, "Circle selection overrode BoxCollider2D");
                Require(Vector2.Distance(item.GetShape(null).Center, boxSource.offset) < .00001f,
                    "Collider2D source ignored its offset");
                item.BoxSource = null;
                Require(!item.GetShape(null).IsBox, "Missing BoxCollider2D did not fall back to Custom");
                predicted = item.GetShapeAfterMotion(delta, null);
                Require(Vector2.Distance(predicted.Center, delta.MultiplyPoint3x4(item.ColliderCenter)) < .00001f
                    && Mathf.Abs(predicted.Radius - .8f) < .00001f, "Custom fallback motion ignored radius scaling");
                item.SpriteSource = renderer;
                item.ColliderType = ColliderType.Custom;
                Require(Vector2.Distance(item.GetShapeAfterMotion(delta, null).Center, predicted.Center) < .00001f,
                    "Unselected external source froze Custom movement");
                item.SetKind(WorldInteractionKind.Climbable);
                item.ClimbableRadius = 2f;
                Require(!item.GetShape(null).IsBox && Mathf.Abs(item.GetShape(null).Radius - 2f) < .00001f,
                    "Collider shape/radius overrode Climbable");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(artwork);
                Object.DestroyImmediate(texture);
            }
        }

        private static void CheckGeometry()
        {
            InteractionShape box = InteractionShape.WorldBox(Vector2.zero, new Vector2(2f, 1f), null);
            Require(WorldInteractionQuery.Penetration(InteractionShape.Capsule(new Vector2(0f, 2f), new Vector2(0f, -2f), .1f), box) >= 0f,
                "Sweep skipped a box between endpoints");
            Require(WorldInteractionQuery.Penetration(InteractionShape.Capsule(new Vector2(1.2f, .7f), new Vector2(1.2f, .7f), .1f), box) < 0f,
                "Box corner false positive");
            Require(WorldInteractionQuery.Penetration(InteractionShape.Capsule(Vector2.zero, Vector2.zero, 0f), box) > 0f,
                "Grab point inside box missed");
            Require(WorldInteractionQuery.Penetration(box, InteractionShape.WorldBox(new Vector2(4f, 0f), Vector2.one, null)) < 0f,
                "Separated boxes overlap");
            float startingDepth = WorldInteractionQuery.Penetration(InteractionShape.Capsule(new Vector2(.9f, 0f), new Vector2(.9f, 0f), .1f), box);
            Require(WorldInteractionQuery.Penetration(InteractionShape.Capsule(new Vector2(.9f, 0f), new Vector2(-2f, 0f), .1f), box) > startingDepth,
                "Overlapped sweep could tunnel through the opposite box edge");
        }
        private static void CheckRegistry()
        {
            using (var f = new Fixture())
            {
                WorldInteraction grab = f.Item(Vector2.zero, Vector2.one, 1);
                WorldInteraction solid = grab.gameObject.AddComponent<WorldInteraction>();
                InteractionShape point = InteractionShape.Capsule(Vector2.zero, Vector2.zero, 0f);
                Require(WorldInteractionQuery.Query(point, WorldInteractionKind.Grabbable, null, f.Scene), "Grab registry missing");
                Require(WorldInteractionQuery.Query(point, WorldInteractionKind.Collision, null, f.Scene), "Multiple components not supported");
                solid.enabled = false;
                Require(!WorldInteractionQuery.Query(point, WorldInteractionKind.Collision, null, f.Scene), "Disabled solid still registered");
                Vegetation vegetation = grab.gameObject.AddComponent<Vegetation>();
                vegetation.ColliderRadius = .3f;
                vegetation.SetKind(WorldInteractionKind.Collision);
                Require(WorldInteractionQuery.Query(point, WorldInteractionKind.Collision, null, f.Scene), "Vegetation not in unified registry");
                InteractionShape start = InteractionShape.Capsule(new Vector2(.25f, 0f), new Vector2(.25f, 0f), .1f);
                Require(!WorldInteractionQuery.Query(InteractionShape.Capsule(new Vector2(.25f, 0f), Vector2.right, .1f),
                    WorldInteractionKind.Collision, null, f.Scene, previous: start), "Cannot escape existing circle contact");
                Require(WorldInteractionQuery.Query(InteractionShape.Capsule(new Vector2(.25f, 0f), Vector2.zero, .1f),
                    WorldInteractionKind.Collision, null, f.Scene, previous: start), "Inward movement escaped collision check");
                vegetation.enabled = false;
                Require(!WorldInteractionQuery.Query(point, WorldInteractionKind.Collision, null, f.Scene), "Disabled vegetation remains");
            }
        }
        private static void CheckInteractionKinds()
        {
            using (var f = new Fixture())
            {
                WorldInteraction item = f.Item(Vector2.zero, Vector2.one, 1);
                item.SetKind(WorldInteractionKind.BodyCollision | WorldInteractionKind.Grabbable | WorldInteractionKind.Pushable);
                Set(item, "pushSpeedMultiplier", .35f);
                InteractionShape point = InteractionShape.Capsule(Vector2.zero, Vector2.zero, 0f);
                Require(!WorldInteractionQuery.Query(point, WorldInteractionKind.Collision, null, f.Scene),
                    "Body-only object blocked the mechanical arm");
                Require(WorldInteractionQuery.Query(point,
                    WorldInteractionKind.Collision | WorldInteractionKind.BodyCollision, null, f.Scene),
                    "Body-only object did not block the body mask");
                Require(WorldInteractionQuery.Query(point, WorldInteractionKind.Grabbable, null, f.Scene)
                    && item.TryGrab(f.Arms), "Body-only object could not be grabbed");
                Require(Mathf.Approximately(item.PushSpeedMultiplier, .35f), "Per-object push resistance was lost");
                item.Release(f.Arms);
            }
        }
        private static void CheckQuadTree()
        {
            using (var f = new Fixture())
            using (var other = new Fixture())
            {
                var random = new System.Random(741);
                var items = new List<WorldInteraction>();
                var actual = new List<WorldInteraction>();
                var expected = new HashSet<WorldInteraction>();
                float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);
                for (int i = 0; i < 100; i++)
                {
                    var item = f.Item(new Vector2(Range(-20, 20), Range(-20, 20)),
                        new Vector2(Range(.1f, 4), Range(.1f, 4)), 1);
                    item.SetKind((WorldInteractionKind)(1 + i % 3));
                    item.WorldRotation = Quaternion.Euler(0, 0, Range(-180, 180));
                    items.Add(item);
                }
                items.Add(f.Solid(Vector2.zero, new Vector2(80, .5f))); // Parent-resident object.
                var edge = f.Solid(new Vector2(100, 100), Vector2.one * 2);
                Compare(InteractionShape.Capsule(new Vector2(101, 100), new Vector2(101, 100), 0),
                    WorldInteractionKind.Collision, f.Scene);
                for (int step = 0; step < 240; step++)
                {
                    WorldInteraction changed = items[step % items.Count];
                    changed.WorldPosition = new Vector2(Range(-40, 40), Range(-40, 40));
                    changed.WorldRotation = Quaternion.Euler(0, 0, Range(-180, 180));
                    changed.LocalSize = new Vector2(Range(.1f, 6), Range(.1f, 6));
                    changed.SetKind((WorldInteractionKind)(step % 4));
                    changed.enabled = step % 7 != 0;
                    Vector2 a = new Vector2(Range(-40, 40), Range(-40, 40));
                    InteractionShape shape = step % 2 == 0
                        ? InteractionShape.Capsule(a, a + new Vector2(Range(-15, 15), Range(-15, 15)), Range(0, 2))
                        : InteractionShape.WorldBox(a, new Vector2(Range(0, 12), Range(0, 12)), null);
                    Compare(shape, (WorldInteractionKind)(step % 4), f.Scene,
                        step % 3 == 0 ? InteractionShape.Capsule(a, a, 1) : (InteractionShape?)null,
                        step % 5 == 0 ? changed.transform : null);
                }
                edge.MoveToScene(other.Scene);
                var edgePoint = InteractionShape.Capsule(new Vector2(100, 100), new Vector2(100, 100), 0);
                Compare(edgePoint, WorldInteractionKind.Collision, f.Scene);
                Compare(edgePoint, WorldInteractionKind.Collision, other.Scene);
                edge.gameObject.SetActive(false);
                Compare(edgePoint, WorldInteractionKind.Collision, other.Scene);
                edge.gameObject.SetActive(true);
                Compare(edgePoint, WorldInteractionKind.Collision, other.Scene);
                Object.DestroyImmediate(edge.gameObject);
                Compare(edgePoint, WorldInteractionKind.Collision, other.Scene);

                void Compare(InteractionShape shape, WorldInteractionKind mask, Scene scene,
                    InteractionShape? previous = null, Transform ignore = null)
                {
                    expected.Clear();
                    foreach (WorldInteraction item in WorldInteraction.Active)
                    {
                        if (item == null || !item.Available || (item.Kind & mask) == 0 || item.gameObject.scene != scene ||
                            (ignore != null && (item.transform == ignore || item.transform.IsChildOf(ignore)))) continue;
                        InteractionShape obstacle = item.GetShape(null);
                        float depth = WorldInteractionQuery.Penetration(shape, obstacle);
                        if (depth < 0 || (previous.HasValue &&
                            WorldInteractionQuery.Penetration(previous.Value, obstacle) >= depth - .000001f)) continue;
                        expected.Add(item);
                    }
                    bool found = WorldInteractionQuery.Query(shape, mask, null, scene, actual, ignore, previous);
                    Require(found == (expected.Count > 0) && expected.SetEquals(actual) && actual.Count == expected.Count,
                        "QuadTree result differs from exhaustive query");
                    Require(WorldInteractionQuery.Query(shape, mask, null, scene, ignore: ignore, previous: previous) == found,
                        "QuadTree early exit differs from collected results");
                    Require(WorldInteractionQuery.Query(shape, mask, null, scene, ignoreHeld: ignore, previous: previous) == found,
                        "QuadTree held hierarchy filtering differs from ignore filtering");
                }
            }
        }

        private static void CheckSpatialDirty()
        {
            using (var f = new Fixture())
            {
                var probes = new List<WorldInteractionQueryProbe>();
                var hits = new List<WorldInteraction>();
                for (int i = 0; i < 32; i++)
                {
                    var go = new GameObject("Spatial dirty probe");
                    SceneManager.MoveGameObjectToScene(go, f.Scene);
                    var probe = go.AddComponent<WorldInteractionQueryProbe>();
                    probe.WorldPosition = new Vector3(i * 4, 0, 0);
                    probes.Add(probe);
                }
                bool Query(Vector2 point, WorldInteractionKind mask = WorldInteractionKind.Collision) =>
                    WorldInteractionQuery.Query(InteractionShape.Capsule(point, point, 0), mask, null, f.Scene, hits);
                Query(Vector2.zero);
                foreach (var probe in probes) probe.ShapeReads = 0;
                for (int i = 0; i < 10; i++) Query(Vector2.zero);
                Require(probes.TrueForAll(p => p.ShapeReads == 0), "Unchanged queries still read registered shapes");

                var moved = probes[0];
                moved.WorldPosition = new Vector3(0, 10, 0);
                moved.LocalSize = Vector2.one * 2;
                moved.MarkSpatialDirty();
                moved.MarkSpatialDirty();
                Require(Query(new Vector2(0, 10)) && hits.Contains(moved), "Dirty movement missing from next query");
                Require(moved.ShapeReads == 1 && probes.GetRange(1, 31).TrueForAll(p => p.ShapeReads == 0),
                    "Dirty queue failed to coalesce or refreshed unchanged entries");
                Require(!Query(Vector2.zero), "Old cached position still hits");

                moved.SetKind(WorldInteractionKind.Grabbable);
                Require(!Query(new Vector2(0, 10)) && Query(new Vector2(0, 10), WorldInteractionKind.Grabbable),
                    "KindMask did not follow notified kind changes");
                moved.SetKind(WorldInteractionKind.Collision);
                moved.transform.position = new Vector3(0, 20, 0);
                moved.MarkSpatialDirty();
                Require(Query(new Vector2(0, 20)) && hits.Contains(moved), "Manual notification failed");

                var sibling = moved.gameObject.AddComponent<WorldInteraction>();
                var child = probes[1];
                child.SetParent(moved.transform);
                child.LocalPosition = Vector3.right * 3;
                Query(new Vector2(0, 20));
                moved.WorldPosition = new Vector3(0, 30, 0);
                Require(Query(new Vector2(0, 30)) && hits.Contains(moved) && hits.Contains(sibling),
                    "Transform wrapper did not update sibling interaction");
                Require(Query(new Vector2(3, 30)) && hits.Contains(child), "Transform wrapper did not update descendant");

                moved.UseCustomShape = true;
                moved.CustomShape = InteractionShape.Capsule(new Vector2(-1, -1), new Vector2(1, 1), .1f);
                moved.MarkSpatialDirty();
                Require(Query(new Vector2(.8f, .8f)) && hits.Contains(moved), "Custom shape missing");
                moved.CustomShape = InteractionShape.Capsule(new Vector2(-1, 1), new Vector2(1, -1), .1f);
                moved.MarkSpatialDirty();
                Require(!Query(new Vector2(.8f, .8f)), "Shape cache not refreshed when AABB stayed identical");

                moved.UseCustomShape = false;
                moved.WorldPosition = Vector3.up * 1000;
                Require(Query(Vector2.up * 1000) && hits.Contains(moved), "Root expansion lost dirty object");
                moved.MarkSpatialDirty();
                moved.enabled = false;
                Query(Vector2.up * 1000);
                Require(!hits.Contains(moved), "Disabled dirty entry reinserted");
                moved.enabled = true;
                Query(Vector2.up * 1000);
                Require(hits.Contains(moved), "Reenabled entry missing");

                var source = moved.gameObject.AddComponent<BoxCollider2D>();
                moved.BoxSource = source;
                // Selecting a source is explicit: assigning BoxSource alone retains Sprite/Custom geometry.
                moved.ColliderType = ColliderType.Collider2D;
                moved.WorldPosition = Vector3.zero;
                Query(Vector2.zero);
                source.offset = Vector2.up * 10;
                source.size = Vector2.one * 2;
                moved.MarkSpatialDirty();
                Require(Query(Vector2.up * 10) && hits.Contains(moved), "External collider edit notification failed");

                foreach (var probe in probes) probe.ShapeReads = 0;
                WorldInteractionQuery.InvalidateSpatialIndex();
                Query(Vector2.zero);
                Require(probes.TrueForAll(p => p.ShapeReads == 1), "Global invalidation did not refresh every shape once");
                foreach (var probe in probes) probe.ShapeReads = 0;
                Query(Vector2.zero);
                Require(probes.TrueForAll(p => p.ShapeReads == 0), "Global invalidation stayed active after flush");
            }
        }

        private static void CheckGrabbing()
        {
            using (var f = new Fixture())
            {
                f.Tick(90, Vector2.up, true);
                Require(f.Arms.HeldObject == null, "Empty grab fabricated an object");
                WorldInteraction item = f.Item(f.Arms.LeftHandWorld, Vector2.one * .05f, 2);
                f.Tick(2, Vector2.up, true);
                Require(f.Arms.HeldObject == null && item.Owner == null, "One hand moved a two-hand object");
                item.LocalSize = new Vector2(.5f, .1f);
                item.WorldPosition = (f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f;
                f.Tick(2, Vector2.up, true);
                Require(f.Arms.HeldObject == item, "Sustained A did not retry a now-valid two-hand grab");
                // The real authored arm length can put this synthetic small-sized object
                // inside the wide chest zone even at full extension. Exercise an explicitly
                // outside release, rather than assuming extension implies a drop.
                Vector2 outside = ChestInlet(f.Arms, false) + Vector2.up
                    * (float)Get(f.Arms, "diameter") * (float)Get(f.Arms, "recycleZoneHalfDepthOfBodyDiameter") * 1.1f;
                PlaceHeldAtLocal(f, item, outside);
                Call(f.Arms, "UpdateReady");
                Require(!f.Arms.IsRecycleReady, "Early-release fixture must be outside the recycling zone");
                Call(f.Arms, "Step", 0f, Vector2.up, true, false);
                Require(f.Arms.HeldObject == null && item.Owner == null && item.gameObject.activeSelf, "Early A release did not drop");
                item.gameObject.SetActive(false);
                Call(f.Arms, "Step", 0f, Vector2.zero, false, false);
                Call(f.Arms, "Step", 0f, Vector2.zero, true, false);
                WorldInteraction single = f.Item(f.Arms.LeftHandWorld, Vector2.one * .05f, 1);
                f.Tick(1, Vector2.up, true);
                Require(f.Arms.HeldObject == single, "Single hand grab failed");
            }
        }
        private static void CheckDocking()
        {
            using (var f = new Fixture())
            {
                // The retained legacy reach band belongs only to the independent tumble path.
                Set(f.Arms, "dockEnterMagnitude", .18f);
                f.Tick(90, Vector2.up, true);
                WorldInteraction item = f.Item((f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f, new Vector2(.5f, .1f), 2);
                f.Tick(1, Vector2.up, true);
                Call(f.Arms, "Step", 0f, Vector2.up * .17f, true, true);
                Require(f.Arms.State == RobotArmState.OuterOperating && !f.Arms.IsRecycleReady,
                    "A legacy input threshold still automatically docks waste");
                Vector3 heldPosition = item.WorldPosition;
                f.Tick(150, Vector2.zero, true);
                Require(!f.Arms.IsRecycleReady && Vector3.Distance(item.WorldPosition, heldPosition) < .0001f,
                    "Centred input moved held waste into the inlet");
                DriveHeldIntoChest(f);
                f.Tick(1, Vector2.zero, false);
                Require(f.Arms.State == RobotArmState.Recycling && item.gameObject.activeSelf, "Ready release skipped recycle animation");
                f.Tick(RecycleFrames(f.Arms, item.Size == RecyclableSize.Medium), Vector2.zero, false);
                Require(!item.gameObject.activeSelf && f.Arms.HeldObject == null, "Recycle failed to finish/clear ownership");
            }
        }
        private static void CheckControllerDocking()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/Resources/Robot/RobotMarker.prefab");
            RobotArmController settings = prefab != null ? prefab.GetComponent<RobotArmController>() : null;
            Require(settings != null, "Production robot prefab is missing its arm settings");
            Require(Mathf.Approximately((float)Get(settings, "leftStickDeadZone"), .08f)
                && Mathf.Approximately((float)Get(settings, "recycleZoneHalfWidthOfBodyDiameter"), .35f)
                && Mathf.Approximately((float)Get(settings, "recycleZoneHalfDepthOfBodyDiameter"), .3f)
                && Mathf.Approximately((float)Get(settings, "mediumRecycleInnerToleranceOfBodyDiameter"), .05f),
                "Production chest recycling geometry or independent tumble dead zone changed");

            foreach (bool medium in new[] { false, true })
            foreach (float drift in new[] { .01f, .10f })
            using (var f = new Fixture(useProductionSettings: true))
            {
                f.Root.transform.rotation = Quaternion.Euler(0f, 0f, 37f);
                WorldInteraction item = GrabProductionGarbage(f, medium);
                int recycleCount = 0;
                Set(item, "onRecycled", (Action)(() => recycleCount++));
                Vector2 stick = Vector2.right * drift;
                Vector3 heldPosition = item.WorldPosition;
                Quaternion heading = f.Root.transform.rotation;
                // Crossing every old docking band without elapsed time must never choose a target.
                foreach (float magnitude in new[] { .17f, .4f, .49f, .5f, .501f })
                {
                    Call(f.Arms, "Step", 0f, Vector2.right * magnitude, true, true);
                    Require(f.Arms.State == RobotArmState.OuterOperating,
                        "A legacy magnitude band still entered automatic docking");
                }
                f.Tick(240, stick, true);
                Require(!f.Arms.IsRecycleReady && Vector3.Distance(item.WorldPosition, heldPosition) < .0001f
                    && Quaternion.Angle(heading, f.Root.transform.rotation) < .001f,
                    "Dead-zone drift moved waste or the body toward a preset inlet");
                Require(Mathf.Approximately(f.Arms.CurrentInputMagnitude, drift)
                    && f.Arms.CurrentTargetLocal == stick,
                    "Rate control changed the raw public input used by self-righting");

                DriveHeldIntoChest(f);
                Vector3 readyPosition = item.WorldPosition;
                f.Tick(120, Vector2.zero, true);
                Require(f.Arms.State == RobotArmState.OuterOperating && f.Arms.IsRecycleReady
                    && Vector3.Distance(item.WorldPosition, readyPosition) < .0001f,
                    "Centred input did not retain the manually reached chest position");
                f.Tick(1, Vector2.zero, false);
                Require(f.Arms.State == RobotArmState.Recycling && !f.Arms.IsRecycleReady
                    && item.gameObject.activeSelf && item.Owner == f.Arms && recycleCount == 0,
                    "Manual chest-zone A release skipped recycling or cleared ownership early");
                f.Tick(RecycleFrames(f.Arms, medium), Vector2.right, false);
                Require(f.Arms.HeldObject == null && item.Owner == null && !item.gameObject.activeSelf
                    && recycleCount == 1, "Manual chest recycling failed to complete exactly once");
            }
        }
        private static void CheckCaseGripPosition()
        {
            using (var f = new Fixture(useProductionSettings: true))
            {
                f.Root.transform.SetPositionAndRotation(new Vector3(3f, -2f), Quaternion.Euler(0f, 0f, 37f));
                var frame = f.Root.GetComponent<RobotMarkerView>().MarkerVisualRoot;
                float reach = (float)Get(f.Arms, "armLength");
                Vector2 pickup = frame.TransformPoint(new Vector2(.17f, .77f) * reach);
                f.Tick(150, Vector2.zero, false);
                Require(f.Arms.TryApproachGroundCase(pickup, pickup), "A reachable off-centre case must be grabbable");
                Vector2 start = f.Arms.RightHandWorld;
                Call(f.Arms, "StepCaseSearch", .24f);
                Require(!f.Arms.CasePickupReached, "A slow frame before pressing A must not count towards the hold");
                f.Arms.TrackApproachedCase(pickup, pickup, .1f);
                Call(f.Arms, "StepCaseSearch", 1f / 60f);
                Require(!f.Arms.CasePickupReached && !f.Arms.CaseCarryGripped
                    && Vector2.Distance(start, f.Arms.RightHandWorld) > .001f,
                    "Both claws should be approaching the grounded case during the hold decision");
                f.Arms.TrackApproachedCase(pickup, pickup, .1f);
                Require(f.Arms.CasePickupReached && !f.Arms.CaseCarryGripped, "The hold should reach the case in 0.2 seconds");
                f.Arms.GripApproachedCase();
                Require(f.Arms.CaseCarryReady && Vector2.Distance(f.Arms.CaseCarryCenterWorld, pickup) < .0001f,
                    "Gripping a case moved its centre away from the pickup point");
                Vector2 left = f.Arms.LeftHandWorld, right = f.Arms.RightHandWorld;
                f.Arms.EndCaseSearch();
                Require(!f.Arms.CaseSearchActive && f.Arms.IsArmModeActive
                    && Vector2.Distance(f.Arms.LeftHandWorld, left) < .0001f
                    && Vector2.Distance(f.Arms.RightHandWorld, right) < .0001f,
                    "Releasing a case must leave the open arms at the visible grip position");

                foreach (Vector2 centre in new[] { new Vector2(-1.14f, .12f), new Vector2(1.14f, .12f),
                    new Vector2(0f, 1.14f), new Vector2(.42f, .02f) })
                {
                    Vector2 edge = frame.TransformPoint(centre - centre.normalized * .1f);
                    Vector2 box = frame.TransformPoint(centre);
                    Require(f.Arms.TryBeginCaseSearch(edge), "The open action could not start at " + centre);
                    f.Arms.CancelCaseSearch();
                    Require(f.Arms.TryApproachGroundCase(edge, box) && f.Arms.TrackApproachedCase(edge, box, .2f),
                        "A long press could not grab a case at the same openable position " + centre);
                    f.Arms.GripApproachedCase();
                    Require(Vector2.Distance(f.Arms.CaseCarryCenterWorld, box) < .0001f,
                        "An edge grip shifted the case on pickup at " + centre);
                    f.Arms.EndCaseSearch();
                }
            }
        }

        private static void CheckCaseCarryGrip()
        {
            using var f = new Fixture(useProductionSettings: true);
            var marker = f.Root.GetComponent<RobotMarkerView>();
            var frame = marker.MarkerVisualRoot;
            var arms = f.Arms;
            f.Root.transform.SetPositionAndRotation(new Vector3(3f, -2f), Quaternion.Euler(0f, 0f, 37f));
            var chains = new[] { frame.Find("Left Mechanical Arm"), frame.Find("Right Mechanical Arm") };
            const float dt = 1f / 60f;
            f.Tick(150, Vector2.zero, false);
            Require(arms.State == RobotArmState.OuterOperating, "Ordinary arm deployment did not finish");
            var deployedScales = new Dictionary<Transform, Vector3>();
            var leftClaw = chains[0].Find("Mechanical Hand").GetComponent<SpriteRenderer>();
            var rightClaw = chains[1].Find("Mechanical Hand").GetComponent<SpriteRenderer>();
            var closedClaw = (Sprite)Get(arms, "robotHandClosedSprite");
            Require(closedClaw != null, "The production closed claw artwork is missing");
            bool ClawsClosed() => leftClaw.sprite == closedClaw;
            Bounds clawBounds = closedClaw.bounds;
            Vector3 spriteContact = new Vector3(clawBounds.center.x,
                Mathf.Lerp(clawBounds.min.y, clawBounds.max.y, .72f));
            float gripHalfWidth = (float)Get(arms, "handSpacing") * .30f;
            foreach (var chain in chains)
                foreach (string name in new[] { "Lower Arm", "Upper Arm", "Lower Arm/Loopable", "Mechanical Hand" })
                {
                    Transform part = chain.Find(name);
                    deployedScales.Add(part, part.localScale);
                }
            void CheckFrame(string phase)
            {
                Require(ClawsClosed() == (rightClaw.sprite == closedClaw), $"Claws do not agree on grip during {phase}");
                if (arms.CaseCarryActive)
                    foreach (var part in deployedScales)
                        Require((part.Key.localScale - part.Value).sqrMagnitude < 1e-8f,
                            $"{part.Key.parent.name}/{part.Key.name} changed artwork scale during {phase}");
                bool gripped = arms.CaseCarryGripped && ClawsClosed();
                for (int i = 0; i < chains.Length && gripped; i++)
                {
                    Vector2 contact = frame.InverseTransformVector(chains[i].Find("Mechanical Hand").TransformPoint(spriteContact)
                        - (Vector3)arms.CaseCarryCenterWorld);
                    Vector2 expected = new Vector2(i == 0 ? -gripHalfWidth : gripHalfWidth, marker.VisualBodyDiameter * .20f);
                    Require(Vector2.Distance(expected, contact) < .001f,
                        $"{chains[i].name} missed its contact on the case during {phase}");
                }
            }
            void StepCase(string phase, int slideDirection = 0)
            {
                bool held = arms.CaseCarryGripped;
                Vector2 before = held ? arms.CaseCarryCenterWorld : default;
                Call(arms, "StepCaseSearch", dt);
                if (held && arms.CaseCarryGripped)
                {
                    Require(Vector2.Distance(before, arms.CaseCarryCenterWorld) < marker.VisualBodyDiameter * .2f,
                        $"Case position jumped during {phase}");
                    float advance = Vector2.Dot(arms.CaseCarryCenterWorld - before, frame.up);
                    Require(slideDirection * advance >= -.0001f, $"The sliding case reversed direction during {phase}");
                }
                CheckFrame(phase);
            }
            void Until(Func<bool> complete, string phase, int slideDirection = 0)
            {
                for (int i = 0; i < 180 && !complete(); i++) StepCase(phase, slideDirection);
                Require(complete(), $"Case handling never completed {phase}");
            }
            void StartFromCargo()
            {
                Call(arms, "HandleInventoryOpenChanged", true);
                for (int i = 0; i < 150; i++) Call(arms, "StepInventoryPresentation", dt);
                Require(arms.TryBeginCaseRetrieval(), "Cargo USE did not take over the displayed arms");
            }

            Set(marker, "bodyHatchOpen01", 1f);
            float diameter = marker.VisualBodyDiameter;
            Vector2 pickup = frame.TransformPoint(new Vector2(.37f, 1.56f) * diameter);
            Require(arms.TryApproachGroundCase(pickup, pickup), "Off-centre case pickup did not start");
            for (int i = 0; i < 16 && !arms.CasePickupReached; i++)
            {
                arms.TrackApproachedCase(pickup, pickup, dt);
                StepCase("approach");
            }
            Require(arms.CasePickupReached, "The claws did not reach the nearby case");
            arms.GripApproachedCase();
            Call(arms, "StepCaseSearch", 0f);
            CheckFrame("off-centre free carry");
            Require(arms.CaseCarryAtInlet && Vector2.Distance(arms.CaseCarryCenterWorld, pickup) < .001f,
                "A case in the enlarged front inlet must be stowable at its original grip position");
            arms.BeginCaseStow();
            Until(() => arms.CaseStowAtDock, "ground case stow", -1);
            Vector2 dock = arms.CaseCarryCenterWorld;
            Vector2 localDock = frame.InverseTransformPoint(dock);
            Require(Mathf.Abs(localDock.x) < .001f && localDock.magnitude < diameter * .5f,
                "The box must reach the inside of the hatch");
            arms.EndCaseSearch();
            Until(() => !arms.CaseSearchActive, "empty claws withdrawing");

            StartFromCargo();
            Until(() => arms.CaseCarryGripped, "Cargo reach into the hatch");
            Require(Vector2.Distance(arms.CaseCarryCenterWorld, dock) < .001f,
                "Cargo extraction must start at the same handover as stowing");
            Require(ClawsClosed(), "Both claws must close on the box inside the hatch before drawing it out");
            foreach (var chain in chains)
            {
                Vector2 shoulder = chain.Find("Lower Arm").position;
                Vector2 elbow = chain.Find("Upper Arm").position;
                Vector2 wrist = chain.Find("Mechanical Hand").position;
                float insideAngle = Vector2.Angle(shoulder - elbow, wrist - elbow);
                Vector2 jaw = frame.InverseTransformPoint(chain.Find("Mechanical Hand").TransformPoint(spriteContact));
                Require(jaw.magnitude < diameter * .5f && frame.InverseTransformPoint(wrist).y < diameter * .5f && insideAngle < 75f,
                    $"{chain.name} must enter the hatch with a deeply bent elbow ({insideAngle:F1} degrees)");
            }
            Until(() => arms.CaseCarryReady, "drawing the case out", 1);
            Vector2 drawn = frame.InverseTransformPoint(arms.CaseCarryCenterWorld);
            Require(drawn.y > diameter * .5f && drawn.x > frame.InverseTransformPoint(arms.LeftHandWorld).x
                && drawn.x < frame.InverseTransformPoint(arms.RightHandWorld).x,
                "The extracted case must reach the outside of the hatch between the two claws");
            arms.BeginCaseStow();
            Until(() => arms.CaseStowAtDock, "returning the held case", -1);
            Require(Vector2.Distance(arms.CaseCarryCenterWorld, dock) < .001f,
                "Returning a held case must use the same hatch handover");
            arms.EndCaseSearch();
            Until(() => !arms.CaseSearchActive, "withdrawing after return");

            StartFromCargo();
            for (int i = 0; i < 15; i++) StepCase("reaching before cancel");
            Require(!arms.CaseCarryGripped, "Early cancellation was tested after grasping the box");
            arms.EndCaseSearch(retractArms: true);
            Until(() => !arms.CaseSearchActive, "cancelling with empty claws");

            f.Tick(150, Vector2.zero, false, deploy: false);
            Require(arms.State == RobotArmState.Retracted && arms.TryBeginCaseRetrieval(),
                "Folded arms must also be able to begin a Cargo retrieval");
            Until(() => arms.CaseCarryGripped, "deploying from folded into the hatch");
            Require(Vector2.Distance(arms.CaseCarryCenterWorld, dock) < .001f,
                "A retrieval starting with folded arms must use the same hatch handover");
        }

        private static void CheckCargoArmReturn()
        {
            const float dt = 1f / 60f;
            using var f = new Fixture(useProductionSettings: true);
            RobotArmController arms = f.Arms;
            RobotMover mover = f.Root.GetComponent<RobotMover>();
            var hudObject = new GameObject("Closing Cargo animation");
            SceneManager.MoveGameObjectToScene(hudObject, f.Scene);
            var hud = hudObject.AddComponent<AnimalGame.MainUI.MainUI>();
            Set(arms, "inventoryHud", hud);

            f.Tick(90, Vector2.zero, false);
            f.Tick(20, new Vector2(.65f, -.4f), false);
            f.Tick(1, Vector2.zero, false);
            Require(arms.State == RobotArmState.OuterOperating && mover.IsArmInputCaptured,
                "The manual return fixture must start with the arms deployed by the player");
            Vector2 leftBefore = arms.LeftHandWorld;
            Vector2 rightBefore = arms.RightHandWorld;

            Call(arms, "HandleInventoryOpenChanged", true);
            Set(hud, "progress", 1f);
            for (int i = 0; i < 120; i++) Call(arms, "StepInventoryPresentation", dt);
            Require(arms.IsInventoryPresentationActive && !mover.IsArmInputCaptured,
                "Open Cargo must own the deployed arms without taking the live controls");
            Require(Vector2.Distance(arms.RightHandWorld, rightBefore) > .01f,
                "Cargo must leave the manual pose for its hand presentation");

            Call(arms, "HandleInventoryOpenChanged", false);
            Set(hud, "progress", .4f);
            Require((bool)Call(arms, "StepInventoryPresentation", dt)
                && arms.VisibleDeployment01 == 1f && !mover.IsArmInputCaptured,
                "Closing Cargo must leave the arms extended and consume input during the panel animation");

            // Reopening before the first close finishes must not replace the return pose.
            Call(arms, "HandleInventoryOpenChanged", true);
            Call(arms, "StepInventoryPresentation", dt);
            Call(arms, "HandleInventoryOpenChanged", false);
            Set(hud, "progress", 0f);
            Require((bool)Call(arms, "StepInventoryPresentation", dt) && !arms.IsInventoryPresentationActive
                && arms.State == RobotArmState.OuterOperating && mover.IsArmInputCaptured,
                "After Cargo finishes closing, the initial manual deployment must own the controls again");
            Require(Vector2.Distance(arms.LeftHandWorld, leftBefore) < .001f
                && Vector2.Distance(arms.RightHandWorld, rightBefore) < .001f,
                "Closing Cargo did not return the arms to their original aim");

            Call(arms, "StepInput", dt, Vector2.zero, false, false, true);
            f.Tick(60, Vector2.zero, false, deploy: false);
            Require(arms.State == RobotArmState.Retracted, "A separate retract press must still fold the arms");
            Call(arms, "HandleInventoryOpenChanged", true);
            for (int i = 0; i < 120; i++) Call(arms, "StepInventoryPresentation", dt);
            Require(arms.VisibleDeployment01 == 1f, "Cargo must display the arms when starting folded");
            Call(arms, "HandleInventoryOpenChanged", false);
            for (int i = 0; i < 60; i++) Call(arms, "StepInventoryPresentation", dt);
            Require(arms.State == RobotArmState.Retracted && !arms.IsInventoryPresentationActive
                && !mover.IsArmInputCaptured, "Presentation-only arms must fold when Cargo closes");
        }

        private static void CheckInstantRecycle()
        {
            Vector2[] positions = {
                Vector2.zero, Vector2.left * .9f, Vector2.right * .9f,
                Vector2.up * .9f, Vector2.down * .9f,
                new Vector2(.6f, .6f), new Vector2(-.6f, -.6f)
            };
            foreach (bool medium in new[] { false, true })
            foreach (Vector2 normalized in positions)
            using (var f = new Fixture(useProductionSettings: true))
            {
                f.Root.transform.SetPositionAndRotation(new Vector3(3f, -2f), Quaternion.Euler(0f, 0f, 37f));
                WorldInteraction item = GrabProductionGarbage(f, medium);
                int recycled = 0;
                Set(item, "onRecycled", (Action)(() => recycled++));
                Vector2 inlet = (float)Get(f.Arms, "armLength")
                    * (Vector2)Get(f.Arms, medium ? "mediumDockPosition" : "smallDockPosition");
                Vector2 zone = (float)Get(f.Arms, "diameter") * new Vector2(
                    (float)Get(f.Arms, "recycleZoneHalfWidthOfBodyDiameter"),
                    (float)Get(f.Arms, "recycleZoneHalfDepthOfBodyDiameter"));
                Require(zone.x > .2f && zone.y > .2f,
                    "Production chest zone is still the old precise inlet tolerance");
                Vector2 localPosition = inlet + Vector2.Scale(normalized, zone);
                Require(f.Arms.State == RobotArmState.OuterOperating && !f.Arms.IsRecycleReady,
                    "Immediate recycle fixture was already docked or ready at full arm extension");
                PlaceHeldAtLocal(f, item, localPosition);
                if (normalized == Vector2.zero)
                {
                    // Readiness describes position, even with the stick still outside.
                    Call(f.Arms, "UpdateReady");
                    Require(f.Arms.IsRecycleReady && f.Arms.State == RobotArmState.OuterOperating,
                        "Chest-zone readiness still required the automatic Docking state");
                }
                // A large nonzero frame and sideways input would pull an edge position out of the
                // zone if aim/body movement ran before sampling the player's release intention.
                Call(f.Arms, "Step", .25f, Vector2.right, true, false);
                Require(f.Arms.State == RobotArmState.Recycling && f.Arms.HeldObject == item
                    && item.Owner == f.Arms && item.gameObject.activeSelf && recycled == 0,
                    "Chest-zone A release did not start its animation immediately: medium=" + medium
                    + ", normalized=" + normalized.ToString("F3"));
                Require(Vector2.Distance((Vector2)(Vector3)Get(f.Arms, "recycleStart"), localPosition) < .0001f,
                    "Release-frame arm motion moved garbage away before the recycling animation began");
                f.Tick(RecycleFrames(f.Arms, medium), Vector2.right, false);
                Require(f.Arms.HeldObject == null && item.Owner == null && !item.gameObject.activeSelf
                    && recycled == 1, "Immediate chest-zone recycling failed to finish exactly once");
            }
        }

        private static void CheckMediumNearBodyRecycle()
        {
            // Follow the same held object from the old dock toward the body, rather than only
            // probing detached geometry. Readiness must never disappear along either side lane.
            foreach (float side in new[] { -.98f, 0f, .98f })
            using (var f = new Fixture(useProductionSettings: true))
            {
                f.Root.transform.SetPositionAndRotation(new Vector3(3f, -2f), Quaternion.Euler(0f, 0f, 37f));
                WorldInteraction item = GrabProductionGarbage(f, true);
                Vector2 inlet = ChestInlet(f.Arms, true);
                float diameter = (float)Get(f.Arms, "diameter");
                float halfWidth = diameter * (float)Get(f.Arms, "recycleZoneHalfWidthOfBodyDiameter");
                Vector3 scale = item.LocalScale;
                foreach (float y in new[] { inlet.y, inlet.y * .75f, inlet.y * .5f,
                    inlet.y * .25f, diameter * .04f, 0f, -diameter * .04f, -diameter * .05f })
                {
                    PlaceHeldAtLocal(f, item, new Vector2(inlet.x + side * halfWidth, y));
                    Call(f.Arms, "UpdateReady");
                    Require(f.Arms.IsRecycleReady && f.Arms.State == RobotArmState.OuterOperating
                        && f.Arms.HeldObject == item && item.Owner == f.Arms && item.LocalScale == scale,
                        "Medium garbage lost readiness while moving toward the body: side=" + side + ", y=" + y);
                }
            }

            foreach (string location in new[] { "front edge", "dock", "inside", "center", "overlap",
                "inner edge", "left inside", "right overlap" })
            foreach (bool armHeld in new[] { false, true })
            using (var f = new Fixture(useProductionSettings: true))
            {
                f.Root.transform.SetPositionAndRotation(new Vector3(3f, -2f), Quaternion.Euler(0f, 0f, 37f));
                WorldInteraction item = GrabProductionGarbage(f, true);
                Vector3 scale = new Vector3(1.2f, .8f, 1f);
                item.LocalScale = scale;
                int recycled = 0;
                Set(item, "onRecycled", (Action)(() => recycled++));
                Vector2 inlet = ChestInlet(f.Arms, true);
                float diameter = (float)Get(f.Arms, "diameter");
                float halfWidth = diameter * (float)Get(f.Arms, "recycleZoneHalfWidthOfBodyDiameter");
                float halfDepth = diameter * (float)Get(f.Arms, "recycleZoneHalfDepthOfBodyDiameter");
                Vector2 position = inlet;
                if (location == "front edge") position.y += halfDepth * .99f;
                else if (location == "inside") position.y *= .5f;
                else if (location == "center") position = Vector2.zero;
                else if (location == "overlap") position.y = -diameter * .04f;
                else if (location == "inner edge") position.y = -diameter * .05f;
                else if (location == "left inside") position = new Vector2(inlet.x - halfWidth * .98f, 0f);
                else if (location == "right overlap") position = new Vector2(inlet.x + halfWidth * .98f, -diameter * .04f);
                PlaceHeldAtLocal(f, item, position);
                Call(f.Arms, "UpdateReady");
                Require(f.Arms.IsRecycleReady, "Close medium release was not advertised ready: " + location);

                // At a rotated world pose, simultaneous A/L3 release and a large sideways
                // input frame must sample the visible held position before changing the aim.
                Call(f.Arms, "Step", .25f, Vector2.right, armHeld, false);
                Require(f.Arms.State == RobotArmState.Recycling && item.Owner == f.Arms
                    && f.Arms.HeldObject == item && item.gameObject.activeSelf && recycled == 0,
                    "Medium release did not start immediately at " + location + ", L3=" + armHeld);
                Require(Vector2.Distance((Vector2)(Vector3)Get(f.Arms, "recycleStart"), position) < .0001f
                    && item.LocalScale == scale,
                    "Near-body release moved or resized garbage before latching its animation: " + location);
                Vector3 expectedEnd = (Vector3)Get(f.Arms, "mediumRecycleEnd");
                for (int i = 0; i < 6; i++)
                {
                    Call(f.Arms, "Step", .02f, i % 2 == 0 ? Vector2.left : Vector2.right,
                        i % 2 == 0, i % 3 == 0);
                    Require(f.Arms.State == RobotArmState.Recycling && item.Owner == f.Arms
                        && f.Arms.HeldObject == item && item.LocalScale == scale && recycled == 0,
                        "Repeated A/L3 input interrupted near-body recycling: " + location);
                }
                Call(f.Arms, "Step", RecycleDuration(f.Arms, true), Vector2.right, false, true);
                Require(f.Arms.HeldObject == null && item.Owner == null && !item.gameObject.activeSelf
                    && item.LocalScale == scale && recycled == 1,
                    "Near-body medium recycling did not complete exactly once with intact scale: " + location);
                Require(Vector3.Distance(f.Root.GetComponent<RobotMarkerView>().MarkerVisualRoot
                    .InverseTransformPoint(item.WorldPosition), expectedEnd) < .0001f,
                    "Close medium garbage did not reach its full ingestion endpoint: " + location);
                f.Tick(90, Vector2.zero, false, false);
                Require(recycled == 1 && f.Arms.State == (armHeld ? RobotArmState.OuterOperating : RobotArmState.Retracted)
                    && f.Arms.IsArmModeActive == armHeld,
                    "Near-body recycling repeated completion or discarded the deployment request: " + location);
            }

            // Both sizes retain their back and side limits. Small garbage now has its own
            // single-hand-width inward corridor, while retaining the strict y > 0 boundary.
            foreach (bool medium in new[] { false, true })
            foreach (string exclusion in new[] { "behind tolerance", "inner side", "small center" })
            using (var f = new Fixture(useProductionSettings: true))
            {
                if (medium && exclusion.StartsWith("small")) continue;
                f.Root.transform.SetPositionAndRotation(new Vector3(3f, -2f), Quaternion.Euler(0f, 0f, 37f));
                WorldInteraction item = GrabProductionGarbage(f, medium);
                Vector2 inlet = ChestInlet(f.Arms, medium);
                float diameter = (float)Get(f.Arms, "diameter");
                float halfWidth = RecycleZone(f.Arms).x;
                Vector2 position = new Vector2(inlet.x, -diameter * .06f);
                if (exclusion == "inner side") position = new Vector2(inlet.x + halfWidth * 1.02f, 0f);
                else if (exclusion == "small center") position = Vector2.zero;
                PlaceHeldAtLocal(f, item, position);
                Call(f.Arms, "UpdateReady");
                Require(!f.Arms.IsRecycleReady, "Inner recycling corridor accepted " + exclusion + ", medium=" + medium);
                Vector3 beforePosition = item.WorldPosition;
                Call(f.Arms, "Step", 0f, Vector2.right, false, false);
                Require(f.Arms.State == RobotArmState.Retracting && f.Arms.HeldObject == null
                    && item.Owner == null && item.gameObject.activeSelf
                    && Vector3.Distance(beforePosition, item.WorldPosition) < .0001f,
                    "Excluded close release recycled or moved garbage: " + exclusion + ", medium=" + medium);
            }

            using (var f = new Fixture(useProductionSettings: true))
            {
                WorldInteraction item = GrabProductionGarbage(f, true);
                float diameter = (float)Get(f.Arms, "diameter");
                Set(f.Arms, "mediumRecycleInnerToleranceOfBodyDiameter", .1f);
                PlaceHeldAtLocal(f, item, new Vector2(0f, -diameter * .08f));
                Call(f.Arms, "UpdateReady");
                Require(f.Arms.IsRecycleReady, "Increasing medium inner tolerance did not widen the close acceptance area");
                PlaceHeldAtLocal(f, item, new Vector2(0f, -diameter * .11f));
                Call(f.Arms, "UpdateReady");
                Require(!f.Arms.IsRecycleReady, "Adjustable medium inner tolerance removed the back boundary");
                Set(f.Arms, "mediumRecycleInnerToleranceOfBodyDiameter", 0f);
                PlaceHeldAtLocal(f, item, Vector2.zero);
                Call(f.Arms, "UpdateReady");
                Require(f.Arms.IsRecycleReady, "Zero inner tolerance rejected medium garbage at body center");
                PlaceHeldAtLocal(f, item, new Vector2(0f, -diameter * .001f));
                Call(f.Arms, "UpdateReady");
                Require(!f.Arms.IsRecycleReady, "Zero medium inner tolerance still accepted garbage behind the body center");
                Set(f.Arms, "mediumRecycleInnerToleranceOfBodyDiameter", -.1f);
                PlaceHeldAtLocal(f, item, Vector2.zero);
                Call(f.Arms, "UpdateReady");
                Require(f.Arms.IsRecycleReady, "Negative serialized inner tolerance was not clamped to zero");
            }
        }

        private static void CheckInstantRecycleExclusions()
        {
            foreach (bool medium in new[] { false, true })
            foreach (string exclusion in new[] { "side", "forward", "diagonal", "behind", "extended",
                "big", "heavy", "not recyclable", "fallen" })
            using (var f = new Fixture(useProductionSettings: true))
            {
                WorldInteraction item = GrabProductionGarbage(f, medium);
                Vector2 inlet = (float)Get(f.Arms, "armLength")
                    * (Vector2)Get(f.Arms, medium ? "mediumDockPosition" : "smallDockPosition");
                Vector2 zone = RecycleZone(f.Arms);
                Vector2 position = inlet;
                if (exclusion == "side") position += Vector2.right * zone.x * 1.02f;
                else if (exclusion == "forward") position += Vector2.up * zone.y * 1.02f;
                else if (exclusion == "diagonal") position += zone * .75f;
                else if (exclusion == "behind") position = Vector2.down * .1f;
                if (exclusion != "extended") PlaceHeldAtLocal(f, item, position);
                if (exclusion == "big") Set(item, "size", RecyclableSize.Big);
                else if (exclusion == "heavy") item.gameObject.AddComponent<HeavyGarbagePull>();
                else if (exclusion == "not recyclable") Set(item, "recyclable", false);
                else if (exclusion == "fallen")
                {
                    var tumble = f.Root.AddComponent<RobotTumbleController>();
                    typeof(RobotTumbleController).GetProperty("State").SetValue(tumble, RobotTumbleState.Fallen);
                    Set(f.Arms, "tumble", tumble);
                }
                int recycled = 0;
                Set(item, "onRecycled", (Action)(() => recycled++));
                Vector3 start = item.WorldPosition;
                // Positional tests have no elapsed time, so moving out of the zone cannot hide a
                // false positive. Falling still prevents recycling at the exact inlet.
                Call(f.Arms, "Step", 0f, Vector2.up, true, false);
                Require(f.Arms.State != RobotArmState.Recycling && f.Arms.HeldObject == null
                    && item.Owner == null && item.gameObject.activeSelf && recycled == 0,
                    "Chest-zone recycle incorrectly accepted " + exclusion + ": medium=" + medium);
                Require(Vector3.Distance(item.WorldPosition, start) < .0001f,
                    "Excluded zero-time release moved garbage before dropping it");
            }
        }

        private static WorldInteraction GrabProductionGarbage(Fixture f, bool medium)
        {
            f.Tick(240, Vector2.up, true);
            string path = medium ? "Assets/Prefabs/Environment/Garbage/Medium_Garbage.prefab"
                : "Assets/Prefabs/Environment/Garbage/Small_Garbage.prefab";
            WorldInteraction settings = AssetDatabase.LoadAssetAtPath<GameObject>(path)?.GetComponent<WorldInteraction>();
            Require(settings != null, "Production garbage settings unavailable for immediate recycle check");
            Vector2 anchor = medium ? (f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f : f.Arms.LeftHandWorld;
            WorldInteraction item = f.Item(anchor, medium ? new Vector2(.7f, .15f) : Vector2.one * .05f,
                medium ? 2 : 1);
            item.WorldRotation = f.Root.transform.rotation;
            Set(item, "size", settings.Size);
            Set(item, "grabResistance", settings.GrabResistance);
            f.Tick(1, Vector2.up, true);
            Require(f.Arms.HeldObject == item && item.Owner == f.Arms,
                "Immediate recycle fixture failed to grab production-sized garbage");
            return item;
        }

        private static void PlaceHeldAtLocal(Fixture f, WorldInteraction item, Vector2 localPosition)
        {
            Transform frame = f.Root.GetComponent<RobotMarkerView>().MarkerVisualRoot;
            int hands = (int)Get(f.Arms, "heldHands");
            Vector2 anchor = hands == 3 ? (f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f
                : hands == 1 ? f.Arms.LeftHandWorld : f.Arms.RightHandWorld;
            item.WorldPosition = frame.TransformPoint(localPosition);
            // Keep a real, owned grip consistent with the requested garbage position.
            Set(f.Arms, "heldOffset", (Vector2)frame.InverseTransformVector(item.WorldPosition - (Vector3)anchor));
        }

        private static void DriveHeldIntoChest(Fixture f)
        {
            // Exercise deliberate two-axis delivery as well as the straight inward lanes
            // covered by SmallRecycleRegressionChecks.
            Transform frame = f.Root.GetComponent<RobotMarkerView>().MarkerVisualRoot;
            for (int i = 0; i < 600 && !f.Arms.IsRecycleReady; i++)
            {
                Vector2 centre = frame.InverseTransformPoint((f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f);
                Vector2 anchor = (Vector2)typeof(RobotArmController).GetMethod("AnchorOffset",
                    BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f.Arms, null);
                Vector2 desired = ChestInlet(f.Arms, f.Arms.HeldObject.Size == RecyclableSize.Medium)
                    - (Vector2)Get(f.Arms, "heldOffset") - anchor;
                float angle = Vector2.SignedAngle(centre, desired);
                float radial = desired.magnitude - centre.magnitude;
                Vector2 input = new Vector2(Mathf.Abs(angle) > 1f ? -Mathf.Sign(angle) * .6f : 0f,
                    Mathf.Abs(radial) > (float)Get(f.Arms, "armLength") * .005f ? Mathf.Sign(radial) * .6f : 0f);
                f.Tick(1, input, true);
            }
            if (!f.Arms.IsRecycleReady || f.Arms.State != RobotArmState.OuterOperating)
            {
                WorldInteraction item = f.Arms.HeldObject;
                Vector2 centre = frame.InverseTransformPoint((f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f);
                Vector2 offset = (Vector2)Get(f.Arms, "heldOffset");
                Vector2 anchor = (Vector2)typeof(RobotArmController).GetMethod("AnchorOffset",
                    BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f.Arms, null);
                Vector2 inlet = ChestInlet(f.Arms, item != null && item.Size == RecyclableSize.Medium);
                throw new InvalidOperationException("Deliberate inward input never brought the held object into its chest recycling zone"
                    + "; size=" + (item != null ? item.Size.ToString() : "none")
                    + "; handCentre=" + centre.ToString("F6") + "; heldOffset=" + offset.ToString("F6")
                    + "; anchorOffset=" + anchor.ToString("F6")
                    + "; objectLocal=" + (item != null ? frame.InverseTransformPoint(item.WorldPosition).ToString("F6") : "none")
                    + "; requestedCentre=" + ((Vector2)Get(f.Arms, "targetLocal")).ToString("F6")
                    + "; inletCentre=" + (inlet - offset - anchor).ToString("F6")
                    + "; radius=" + centre.magnitude + "; minimum=" + (float)Get(f.Arms, "armLength") * (float)Get(f.Arms, "staticArmLengthPercent")
                    + "; maximum=" + typeof(RobotArmController).GetMethod("MaximumCommonReach",
                        BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f.Arms, null) + "; blocked=" + f.Arms.IsBlocked
                    + "; state=" + f.Arms.State + "; movementMultiplier=" + f.Root.GetComponent<RobotMover>().GrabMovementMultiplier);
            }
        }

        private static void CheckDockExclusions()
        {
            using (var f = new Fixture(useProductionSettings: true))
            {
                f.Tick(90, Vector2.up, false);
                Quaternion heading = f.Root.transform.rotation;
                f.Tick(60, Vector2.right * .01f, false);
                Require(f.Arms.State == RobotArmState.OuterOperating && !f.Arms.IsRecycleReady
                    && Quaternion.Angle(heading, f.Root.transform.rotation) < .001f,
                    "Empty-arm drift entered docking or bypassed the stick dead zone");
                f.Tick(30, Vector2.right * .3f, false);
                Require(f.Arms.State == RobotArmState.OuterOperating && f.Arms.HeldObject == null
                    && Mathf.Abs(Vector2.SignedAngle(Vector2.up, (Vector2)Get(f.Arms, "targetLocal"))) > 1f
                    && Quaternion.Angle(heading, f.Root.transform.rotation) < .001f,
                    "Inner-circle empty-arm input lost manual aiming or prematurely started body follow");
            }
            using (var f = new Fixture(useProductionSettings: true))
            {
                f.Tick(90, Vector2.up, true);
                WorldInteraction heavy = f.Item((f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f,
                    new Vector2(.7f, .15f), 2);
                Set(heavy, "size", RecyclableSize.Big);
                Set(heavy, "grabResistance", 1f);
                heavy.gameObject.AddComponent<HeavyGarbagePull>();
                f.Tick(1, Vector2.up, true);
                Require(f.Arms.HeldObject == heavy, "Heavy docking-exclusion fixture failed to grab");
                f.Tick(90, Vector2.right * .3f, true);
                Require(f.Arms.State == RobotArmState.OuterOperating && !f.Arms.IsRecycleReady
                    && f.Arms.CurrentTargetLocal == Vector2.right * .3f,
                    "Automatic docking captured heavy-garbage control");
                f.Tick(1, Vector2.zero, false);
                Require(f.Arms.HeldObject == null && heavy.Owner == null && heavy.gameObject.activeSelf,
                    "Heavy A release entered recycling instead of releasing the grip");
            }
        }
        private static void CheckNoDockIndicator()
        {
            Require(typeof(RobotArmController).GetField("showDockIndicator", BindingFlags.NonPublic | BindingFlags.Instance) == null
                && typeof(RobotArmController).GetField("dockWaitingColor", BindingFlags.NonPublic | BindingFlags.Instance) == null
                && typeof(RobotArmController).GetField("dockReadyColor", BindingFlags.NonPublic | BindingFlags.Instance) == null,
                "Removed garbage indicators still expose display/color settings");
            foreach (bool medium in new[] { false, true })
            using (var f = new Fixture(useProductionSettings: true))
            {
                Transform frame = f.Root.GetComponent<RobotMarkerView>().MarkerVisualRoot;
                // The production visual contains an authored Motion Tail LineRenderer.
                // Recycling must add no indicator; it must not forbid existing robot art.
                var authoredLines = new HashSet<LineRenderer>(frame.GetComponentsInChildren<LineRenderer>(true));
                WorldInteraction item = GrabProductionGarbage(f, medium);
                RequireNoIndicator();
                Call(f.Arms, "Step", 0f, Vector2.right * .39f, true, true);
                Require(f.Arms.State == RobotArmState.OuterOperating && !f.Arms.IsRecycleReady,
                    "Indicator-removal fixture entered automatic docking");
                RequireNoIndicator();
                DriveHeldIntoChest(f);
                Require(f.Arms.IsRecycleReady, "Removing the indicator also removed chest-zone readiness");
                RequireNoIndicator();
                f.Tick(1, Vector2.zero, false);
                Require(f.Arms.State == RobotArmState.Recycling, "Invisible chest zone failed to begin recycling");
                RequireNoIndicator();
                f.Tick(RecycleFrames(f.Arms, medium), Vector2.zero, false, false);
                RequireNoIndicator();
                Require(f.Arms.HeldObject == null && item.Owner == null && !item.gameObject.activeSelf,
                    "Removing the indicator prevented recycling from completing");

                void RequireNoIndicator()
                {
                    bool addedLine = false, namedIndicator = false;
                    foreach (LineRenderer line in frame.GetComponentsInChildren<LineRenderer>(true))
                        if (!authoredLines.Contains(line)) addedLine = true;
                    foreach (Transform child in frame.GetComponentsInChildren<Transform>(true))
                        if (child.name == "Garbage Dock Indicator") namedIndicator = true;
                    Require(!namedIndicator && !addedLine,
                        "Garbage docking still creates a runtime yellow/green indicator");
                }
            }
        }
        private static void CheckDockGripAdjustment()
        {
            foreach (float side in new[] { -1f, 1f })
            using (var f = new Fixture(useProductionSettings: true))
            {
                f.Root.transform.rotation = Quaternion.Euler(0f, 0f, -52f);
                // Let production aim smoothing settle before measuring the intended edge grip.
                f.Tick(240, Vector2.up, true);
                Transform frame = f.Root.GetComponent<RobotMarkerView>().MarkerVisualRoot;
                Vector2 anchor = (f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f;
                Vector2 gripOffset = new Vector2(side * .12f, -.45f);
                WorldInteraction item = f.Item(anchor + (Vector2)frame.TransformVector(gripOffset),
                    new Vector2(.94f, .95f), 2);
                item.WorldRotation = f.Root.transform.rotation;
                WorldInteraction settings = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Prefabs/Environment/Garbage/Medium_Garbage.prefab").GetComponent<WorldInteraction>();
                Set(item, "size", settings.Size);
                Set(item, "grabResistance", settings.GrabResistance);
                f.Tick(1, Vector2.up, true);
                Vector2 initialOffset = (Vector2)Get(f.Arms, "heldOffset");
                Require(f.Arms.HeldObject == item && Vector2.Distance(initialOffset, gripOffset) < .0001f,
                    "Medium edge-grip fixture failed: initial=" + initialOffset.ToString("F6")
                    + ", intended=" + gripOffset.ToString("F6"));
                f.Tick(30, Vector2.up, true);
                Require(f.Arms.State == RobotArmState.OuterOperating
                    && Vector2.Distance((Vector2)Get(f.Arms, "heldOffset"), initialOffset) < .0001f,
                    "Reachable docking adjustment changed the object's outer-operation grip");
                DriveHeldIntoChest(f);
                Require(Vector2.Distance((Vector2)Get(f.Arms, "heldOffset"), initialOffset) < .0001f,
                    "Manual inward motion slid the medium edge grip toward a preset inlet");
                Quaternion heading = f.Root.transform.rotation;
                Vector3 heldPosition = item.WorldPosition;
                f.Tick(30, Vector2.zero, true);
                Require(f.Arms.IsRecycleReady && Quaternion.Angle(heading, f.Root.transform.rotation) < .001f
                    && Vector3.Distance(item.WorldPosition, heldPosition) < .0001f,
                    "Centred input changed the manually positioned medium edge grip");
                f.Tick(1, Vector2.zero, false);
                Require(f.Arms.State == RobotArmState.Recycling, "Adjusted medium grip dropped on ready release");
                f.Tick(RecycleFrames(f.Arms, true), Vector2.zero, false);
                Require(!item.gameObject.activeSelf && item.Owner == null && f.Arms.HeldObject == null,
                    "Adjusted medium grip did not complete recycling");
            }
        }
        private static void CheckRecycleAnimation()
        {
            foreach (bool medium in new[] { false, true })
            using (var f = new Fixture())
            {
                f.Tick(90, Vector2.up, true);
                WorldInteraction item = f.Item(medium ? (f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f
                    : f.Arms.LeftHandWorld, medium ? new Vector2(.5f, .1f) : Vector2.one * .05f, medium ? 2 : 1);
                Set(item, "size", medium ? RecyclableSize.Medium : RecyclableSize.Small);
                Vector3 originalScale = new Vector3(1.2f, .8f, 1f);
                item.LocalScale = originalScale;
                f.Tick(1, Vector2.up, true);
                // This group isolates animation, so place the owned object at the chest directly.
                PlaceHeldAtLocal(f, item, ChestInlet(f.Arms, medium));
                Call(f.Arms, "UpdateReady");
                Require(f.Arms.IsRecycleReady, "Recycle fixture failed to enter the chest zone");
                f.Tick(1, Vector2.zero, false);
                Vector3 start = item.WorldPosition;
                Vector2 handStart = f.Arms.LeftHandWorld;
                Call(f.Arms, "Step", .05f, Vector2.right, true, false);
                Require(Vector2.Distance(f.Arms.LeftHandWorld - handStart, (Vector2)(item.WorldPosition - start)) < .0002f,
                    "Recycle logical hand did not track garbage displacement or was steered by input");
                Require(item.LocalScale == originalScale, "Recycle resized the intact garbage");
                if (medium)
                {
                    float clamp = (float)Get(f.Arms, "mediumRecycleClampDuration");
                    Vector3 strokes = (Vector3)Get(f.Arms, "mediumRecycleStrokeDurations");
                    // Late lock samples are beyond the brief recoil: the intact object must stay
                    // still while the visible claws may continue to strain without moving logical grips.
                    for (int stage = 0; stage < 3; stage++)
                    {
                        float stageStart = clamp + (stage > 0 ? strokes.x : 0f) + (stage > 1 ? strokes.y : 0f);
                        float pauseTime = stageStart + strokes[stage] * .88f;
                        Call(f.Arms, "Step", pauseTime - (float)Get(f.Arms, "recycleTime"), Vector2.zero, true, false);
                        Vector3 pausedPosition = item.WorldPosition, pausedScale = item.LocalScale;
                        Vector2 pausedHand = f.Arms.LeftHandWorld;
                        Call(f.Arms, "Step", strokes[stage] * .04f, Vector2.zero, true, false);
                        Require(Vector3.Distance(item.WorldPosition, pausedPosition) < .00001f
                            && item.LocalScale == pausedScale && Vector2.Distance(f.Arms.LeftHandWorld, pausedHand) < .0002f,
                            "Medium recycle did not lock its position and logical hand while retaining scale");
                    }
                }
                else
                {
                    Call(f.Arms, "Step", .24f, Vector2.zero, true, false);
                    Vector2 stoppedHand = f.Arms.LeftHandWorld;
                    Vector3 before = item.WorldPosition;
                    Call(f.Arms, "Step", .01f, Vector2.zero, true, false);
                    Require(Vector2.Distance(stoppedHand, f.Arms.LeftHandWorld) < .0002f
                        && Vector3.Distance(before, item.WorldPosition) > .00001f,
                        "Small recycle hand did not stop while garbage continued inward");
                }
                // A delta crossing the remaining animation phases must still finish once.
                Vector3 expectedEnd = (Vector3)Get(f.Arms, "mediumRecycleEnd");
                Call(f.Arms, "Step", RecycleDuration(f.Arms, medium), Vector2.zero, true, false);
                Require(!item.gameObject.activeSelf && item.Owner == null && f.Arms.HeldObject == null
                    && item.LocalScale == originalScale, "Recycle completion failed to clear ownership or restore reusable scale");
                Vector3 actualEnd = f.Root.GetComponent<RobotMarkerView>().MarkerVisualRoot.InverseTransformPoint(item.WorldPosition);
                Require(Vector3.Distance(actualEnd, expectedEnd) < .0001f,
                    "Recycled garbage did not reach its complete ingestion endpoint");
            }
        }
        private static void CheckRecycleInputLatch()
        {
            foreach (bool medium in new[] { false, true })
            foreach (bool finalArmHeld in new[] { false, true })
            foreach (float releaseFraction in new[] { .1f, .85f })
            using (var f = new Fixture(useProductionSettings: true))
            {
                f.Root.transform.SetPositionAndRotation(new Vector3(3f, -2f), Quaternion.Euler(0f, 0f, 37f));
                WorldInteraction item = GrabProductionGarbage(f, medium);
                Vector3 originalScale = new Vector3(1.2f, .8f, 1f);
                item.LocalScale = originalScale;
                int recycled = 0;
                Set(item, "onRecycled", (Action)(() => recycled++));
                PlaceHeldAtLocal(f, item, ChestInlet(f.Arms, medium));
                Call(f.Arms, "Step", 0f, Vector2.right, true, false);
                Require(f.Arms.State == RobotArmState.Recycling,
                    "Latch fixture failed to start recycling immediately");
                float duration = RecycleDuration(f.Arms, medium);
                Vector3 expectedEnd = (Vector3)Get(f.Arms, "mediumRecycleEnd");
                Call(f.Arms, "Step", duration * releaseFraction, Vector2.left, true, false);
                float beforeTime = (float)Get(f.Arms, "recycleTime");
                Quaternion heading = f.Root.transform.rotation;
                Vector3 beforePosition = item.WorldPosition;

                // Releasing L3 and pressing A again must not drop, re-grab, or steer the animation.
                Call(f.Arms, "Step", .04f, Vector2.right, false, true);
                Require(f.Arms.State == RobotArmState.Recycling && f.Arms.IsArmModeActive
                    && f.Root.GetComponent<RobotMover>().IsArmInputCaptured
                        == (f.Arms.CurrentMediumRecycleFrame.Phase != MediumRecyclePhase.Processing)
                    && f.Arms.HeldObject == item && item.Owner == f.Arms
                    && item.gameObject.activeSelf && recycled == 0,
                    "L3 release interrupted or released an in-progress recycle: medium=" + medium
                    + ", release fraction=" + releaseFraction);
                Require(Mathf.Abs((float)Get(f.Arms, "recycleTime") - beforeTime - .04f) < .0001f
                    && f.Arms.CurrentInputMagnitude == 0f && f.Arms.CurrentTargetLocal == Vector2.zero
                    && Quaternion.Angle(heading, f.Root.transform.rotation) < .001f,
                    "Latched recycling stopped advancing or allowed arm input to turn the body");
                if (!medium && beforeTime < (float)Get(f.Arms, "recycleDuration"))
                    Require(Vector3.Distance(item.WorldPosition, beforePosition) > .00001f,
                        "Small recycle froze when L3 was released");
                else if (!medium)
                    Require(Vector3.Distance(item.WorldPosition, beforePosition) < .0001f
                        && f.Arms.CurrentMediumRecycleFrame.Phase == MediumRecyclePhase.Processing,
                        "Small in-body processing moved the ingested waste or stopped after L3 release");
                Require(item.LocalScale == originalScale,
                    "Recycle resized its intact object while L3 was released");

                // Re-pressing L3 during the operation also keeps control with the animation.
                Call(f.Arms, "Step", .02f, Vector2.left, true, true);
                Require(f.Arms.State == RobotArmState.Recycling && item.Owner == f.Arms
                    && f.Root.GetComponent<RobotMover>().IsArmInputCaptured
                        == (f.Arms.CurrentMediumRecycleFrame.Phase != MediumRecyclePhase.Processing)
                    && recycled == 0 && Quaternion.Angle(heading, f.Root.transform.rotation) < .001f,
                    "Re-pressing L3/A regained aiming or recycled garbage before completion");
                Call(f.Arms, "Step", duration, Vector2.right, finalArmHeld, true);
                RobotMover mover = f.Root.GetComponent<RobotMover>();
                Require(f.Arms.HeldObject == null && item.Owner == null && !item.gameObject.activeSelf
                    && item.LocalScale == originalScale && recycled == 1,
                    "Latched recycle did not finish exactly once and restore reusable garbage scale");
                Require(f.Arms.State == RobotArmState.OuterOperating
                    && f.Arms.IsArmModeActive && mover.IsArmInputCaptured,
                    "Recycle completion discarded the pre-recycle deployment switch or input capture");
                Require(Vector3.Distance(f.Root.GetComponent<RobotMarkerView>().MarkerVisualRoot
                    .InverseTransformPoint(item.WorldPosition), expectedEnd) < .0001f,
                    "Latched garbage did not finish at its ingestion endpoint");
                f.Tick(90, Vector2.zero, false, finalArmHeld);
                Require(recycled == 1 && f.Arms.HeldObject == null
                    && f.Arms.State == RobotArmState.OuterOperating && mover.IsArmInputCaptured,
                    "Post-recycle input repeated completion or lost retained deployment");
                f.Tick(120, Vector2.zero, false, true);
                Require(f.Arms.State == RobotArmState.OuterOperating && f.Arms.IsArmModeActive
                    && mover.IsArmInputCaptured && recycled == 1,
                    "Post-recycle open request lost deployment or repeated garbage completion");
            }
        }

        private static void CheckSimultaneousRecycleRelease()
        {
            foreach (bool medium in new[] { false, true })
            foreach (string release in new[] { "A and L3 inside", "A and L3 outside", "L3 only inside" })
            using (var f = new Fixture(useProductionSettings: true))
            {
                WorldInteraction item = GrabProductionGarbage(f, medium);
                Vector2 position = ChestInlet(f.Arms, medium);
                bool accepts = release == "A and L3 inside";
                if (release == "A and L3 outside")
                    position.x += RecycleZone(f.Arms).x * 1.02f;
                PlaceHeldAtLocal(f, item, position);
                int recycled = 0;
                Set(item, "onRecycled", (Action)(() => recycled++));
                Call(f.Arms, "Step", 0f, Vector2.right, false, release == "L3 only inside");
                if (accepts)
                {
                    Require(f.Arms.State == RobotArmState.Recycling && f.Arms.IsArmModeActive
                        && f.Root.GetComponent<RobotMover>().IsArmInputCaptured
                        && f.Arms.HeldObject == item && item.Owner == f.Arms && recycled == 0,
                        "Simultaneous A/L3 release dropped garbage inside the chest zone");
                    Require(Vector2.Distance((Vector2)(Vector3)Get(f.Arms, "recycleStart"), position) < .0001f,
                        "Simultaneous release moved garbage before starting recycling");
                    f.Tick(RecycleFrames(f.Arms, medium), Vector2.right, false, false);
                    Require(recycled == 1 && !item.gameObject.activeSelf && item.Owner == null
                        && f.Arms.State == RobotArmState.Retracted
                        && !f.Root.GetComponent<RobotMover>().IsArmInputCaptured,
                        "Simultaneous release failed to complete and retract automatically");
                }
                else if (release == "L3 only inside")
                {
                    Require(f.Arms.State == RobotArmState.OuterOperating && f.Arms.HeldObject == item
                        && item.Owner == f.Arms && f.Arms.IsArmModeActive
                        && f.Root.GetComponent<RobotMover>().IsArmInputCaptured && recycled == 0,
                        "L3-only release dropped chest garbage despite A maintaining the grip");
                    Require(Vector2.Distance(item.WorldPosition,
                        f.Root.GetComponent<RobotMarkerView>().MarkerVisualRoot.TransformPoint(position)) < .0001f,
                        "L3-only zero-time release moved garbage from the chest position");
                    Call(f.Arms, "Step", 0f, Vector2.right, false, false);
                    Require(f.Arms.State == RobotArmState.Recycling && item.Owner == f.Arms,
                        "A release after L3-only release failed to retain chest recycling priority");
                    f.Tick(RecycleFrames(f.Arms, medium), Vector2.right, false, false);
                    Require(recycled == 1 && !item.gameObject.activeSelf && item.Owner == null
                        && f.Arms.State == RobotArmState.OuterOperating && f.Arms.IsArmModeActive
                        && f.Root.GetComponent<RobotMover>().IsArmInputCaptured,
                        "A-maintained chest grip failed to recycle and retain deployment after A release");
                }
                else
                {
                    Require(f.Arms.State == RobotArmState.Retracting && f.Arms.HeldObject == null
                        && item.Owner == null && item.gameObject.activeSelf && recycled == 0,
                        "Release accepted garbage without chest-zone A release: " + release);
                    Require(Vector2.Distance(item.WorldPosition,
                        f.Root.GetComponent<RobotMarkerView>().MarkerVisualRoot.TransformPoint(position)) < .0001f,
                        "Zero-time L3 drop changed garbage position");
                }
            }
        }

        private static void CheckRecycleCancellation()
        {
            foreach (bool medium in new[] { false, true })
            foreach (string cancellation in new[] { "fallen", "photo mode", "external control", "disable",
                "disabled item", "lost owner", "destroyed item", "release held" })
            using (var f = new Fixture(useProductionSettings: true))
            {
                WorldInteraction item = GrabProductionGarbage(f, medium);
                Vector3 originalScale = new Vector3(1.2f, .8f, 1f);
                item.LocalScale = originalScale;
                int recycled = 0;
                Set(item, "onRecycled", (Action)(() => recycled++));
                PlaceHeldAtLocal(f, item, ChestInlet(f.Arms, medium));
                Call(f.Arms, "Step", .1f, Vector2.zero, true, false);
                Require(f.Arms.State == RobotArmState.Recycling && item.Owner == f.Arms,
                    "Cancellation fixture failed to start the animation");
                Require(item.LocalScale == originalScale,
                    "Recycle resized garbage before its cancellation");

                if (cancellation == "fallen")
                {
                    var tumble = f.Root.AddComponent<RobotTumbleController>();
                    typeof(RobotTumbleController).GetProperty("State").SetValue(tumble, RobotTumbleState.Fallen);
                    Set(f.Arms, "tumble", tumble);
                    typeof(RobotMover).GetProperty("MovementMode")
                        .SetValue(f.Root.GetComponent<RobotMover>(), RobotMovementMode.Fallen);
                }
                else if (cancellation == "photo mode")
                {
                    var photo = f.Root.AddComponent<PhotoModeController>();
                    FieldInfo state = typeof(PhotoModeController).GetField("state", BindingFlags.NonPublic | BindingFlags.Instance);
                    state.SetValue(photo, Enum.Parse(state.FieldType, "Active"));
                    Set(f.Arms, "photoMode", photo);
                }
                else if (cancellation == "external control")
                    typeof(RobotMover).GetProperty("MovementMode")
                        .SetValue(f.Root.GetComponent<RobotMover>(), RobotMovementMode.ExternalTumble);
                else if (cancellation == "disabled item") item.enabled = false;
                else if (cancellation == "lost owner") item.Release(f.Arms);
                else if (cancellation == "destroyed item") Object.DestroyImmediate(item.gameObject);
                else if (cancellation == "release held") f.Arms.ReleaseHeldObject(item);

                if (cancellation == "disable") Call(f.Arms, "OnDisable");
                else Call(f.Arms, "Step", .05f, Vector2.right, false, false);
                bool itemClean = item == null || (item.Owner == null && item.LocalScale == originalScale
                    && item.gameObject.activeSelf);
                Require(f.Arms.State != RobotArmState.Recycling && f.Arms.HeldObject == null
                    && itemClean
                    && recycled == 0 && !f.Arms.IsArmModeActive && !(bool)Get(f.Arms, "armToggleActive")
                    && !f.Root.GetComponent<RobotMover>().IsArmInputCaptured,
                    "Strong recycle cancellation failed to release/restore without completing: " + cancellation
                    + ", medium=" + medium);
                f.Tick(120, Vector2.zero, false, false);
                Require(recycled == 0 && f.Arms.State != RobotArmState.Recycling
                    && !f.Arms.IsArmModeActive && !(bool)Get(f.Arms, "armToggleActive")
                    && !f.Root.GetComponent<RobotMover>().IsArmInputCaptured,
                    "Cancelled operation resumed or left arm input captured: " + cancellation);
            }
        }

        private static void CheckRecycleCompletionDisable()
        {
            foreach (bool medium in new[] { false, true })
            using (var f = new Fixture(useProductionSettings: true))
            {
                WorldInteraction item = GrabProductionGarbage(f, medium);
                int recycled = 0;
                Set(item, "onRecycled", (Action)(() => {
                    recycled++;
                    f.Arms.enabled = false;
                    // Edit-mode fixtures drive runtime lifecycle callbacks explicitly.
                    Call(f.Arms, "OnDisable");
                }));
                PlaceHeldAtLocal(f, item, ChestInlet(f.Arms, medium));
                Call(f.Arms, "Step", 0f, Vector2.zero, true, false);
                Call(f.Arms, "Step", RecycleDuration(f.Arms, medium) + .01f, Vector2.right, true, true);
                Require(recycled == 1 && !item.gameObject.activeSelf && item.Owner == null
                    && f.Arms.HeldObject == null && f.Arms.State == RobotArmState.Retracted
                    && !f.Arms.IsArmModeActive && !f.Root.GetComponent<RobotMover>().IsArmInputCaptured,
                    "Recycle completion restored arm state or input after its callback disabled the controller");
            }
        }

        private static Vector2 ChestInlet(RobotArmController arms, bool medium) =>
            (float)Get(arms, "armLength") * (Vector2)Get(arms, medium ? "mediumDockPosition" : "smallDockPosition");

        public static void RunRetractionChecks()
        {
            using (var f = new Fixture())
            {
                f.Tick(90, Vector2.up, true);
                WorldInteraction item = f.Item(f.Arms.LeftHandWorld, Vector2.one * .05f, 1);
                f.Tick(1, Vector2.up, true);
                f.Tick(1, Vector2.zero, false, false);
                Require(f.Arms.State == RobotArmState.Retracting && f.Arms.HeldObject == null && item.Owner == null,
                    "A/L3 release failed to drop before retracting");
                Vector3 dropped = item.transform.position;
                f.Tick(60, Vector2.zero, false, false);
                Require(f.Arms.State == RobotArmState.Retracted && item.transform.position == dropped, "Dropped object moved with retracting arm");

                var probe = item.gameObject.AddComponent<WorldInteractionQueryProbe>();
                probe.SetKind(WorldInteractionKind.Grabbable);
                object left = Get(f.Arms, "left");
                FieldInfo pose = left.GetType().GetField("Pose");
                object stowedPose = pose.GetValue(left);
                Set(f.Arms, "targetLocal", Vector2.left * (float)Get(f.Arms, "armLength") * .8f);
                f.Tick(5, Vector2.zero, false, false);
                Require(probe.ShapeReads == 0 && stowedPose.Equals(pose.GetValue(left)),
                    "A fully retracted arm queried world contacts or changed its joint pose");

                f.Tick(90, Vector2.zero, false);
                Require(f.Arms.State == RobotArmState.OuterOperating, "Reopening did not fully deploy the arms");
                Require(probe.ShapeReads > 0, "Reopening did not resume spatial queries");
            }
        }
        private static void CheckStationPlugAfterClaws()
        {
            using (var f = new Fixture(useProductionSettings: true))
            {
                f.Tick(120, Vector2.up, false);
                WorldInteraction item = f.Item(f.Arms.LeftHandWorld, Vector2.one * .05f, 1);
                f.Tick(1, Vector2.zero, true);
                Require(f.Arms.HeldObject == item, "The plug fixture did not start with deployed claws holding an item");

                object rightArm = Get(f.Arms, "right");
                Vector2 shoulder = (Vector2)rightArm.GetType().GetField("Socket").GetValue(rightArm);
                float plugLength = (float)typeof(RobotArmController).GetMethod("StationPlugLength",
                    BindingFlags.Instance | BindingFlags.NonPublic).Invoke(f.Arms, new[] { rightArm });
                float armLength = (float)Get(f.Arms, "armLength");
                Transform frame = f.Root.GetComponent<RobotMarkerView>().MarkerVisualRoot;
                Vector2 socket = frame.TransformPoint(shoulder + Vector2.up * (plugLength + armLength * .5f));
                Vector2 axis = frame.TransformVector(Vector2.up);
                bool reachesInsideShoulder = (bool)typeof(RobotArmController).GetMethod("StationWristReachable",
                    BindingFlags.Instance | BindingFlags.NonPublic).Invoke(f.Arms,
                    new[] { rightArm, (object)(shoulder + Vector2.up * plugLength), Vector2.up });
                Require(!reachesInsideShoulder,
                    "A deployed wrist accepted a socket inside its rigid links' minimum reach");
                var wrist = (SpriteRenderer)rightArm.GetType().GetField("HandSprite").GetValue(rightArm);
                var otherWrist = frame.Find("Left Mechanical Arm/Mechanical Hand");
                var lowerLink = frame.Find("Right Mechanical Arm/Lower Arm");
                var upperLink = frame.Find("Right Mechanical Arm/Upper Arm");
                Sprite openClaw = (Sprite)rightArm.GetType().GetField("OpenHandSprite").GetValue(rightArm);
                Sprite plug = (Sprite)Get(f.Arms, "stationPlugSprite");
                Vector3 deployedLowerScale = lowerLink.localScale;
                Vector3 deployedUpperScale = upperLink.localScale;
                Vector3 deployedWristPosition = wrist.transform.localPosition;
                Quaternion deployedWristRotation = wrist.transform.localRotation;
                Vector3 standbyPosition = otherWrist.localPosition;
                Quaternion standbyRotation = otherWrist.localRotation;
                float deployedClawSize = wrist.transform.localScale.magnitude;

                void CheckFixedLinks()
                {
                    Require(f.Arms.VisibleDeployment01 >= .999f && f.Arms.IsArmModeActive,
                        "The wrist swap changed the deployed arm mode");
                    Require(Vector3.Distance(lowerLink.localScale, deployedLowerScale) < .00001f
                        && Vector3.Distance(upperLink.localScale, deployedUpperScale) < .00001f,
                        "The wrist swap changed a link's length");
                    Require(Vector3.Distance(otherWrist.localPosition, standbyPosition) < .00001f
                        && Quaternion.Angle(otherWrist.localRotation, standbyRotation) < .01f,
                        "The wrist swap moved the other arm");
                }

                Require(f.Arms.TryBeginStationPlug(socket, axis), "An in-range socket refused the deployed claws");
                Require(f.Arms.StationPlugActive && !f.Arms.StationPlugSeated && item.Owner == null,
                    "Claiming the plug seated immediately or kept the old grip");
                Call(f.Arms, "StepStationPlug", .09f);
                Require(wrist.sprite == openClaw && wrist.transform.localScale.magnitude < deployedClawSize
                    && Vector3.Distance(wrist.transform.localPosition, deployedWristPosition) < .00001f,
                    "The selected claw did not retract into its own wrist");
                CheckFixedLinks();
                Call(f.Arms, "StepStationPlug", .25f);
                Require(wrist.sprite == plug && wrist.transform.localScale.magnitude > 0f
                    && !f.Arms.StationPlugSeated, "The plug did not extend from the selected wrist before seating");
                CheckFixedLinks();
                Call(f.Arms, "StepStationPlug", 2f);
                Require(f.Arms.StationPlugSeated, "The plug never seated after the wrist swap");
                Vector2 tip = wrist.transform.TransformPoint((new Vector2(24f, 75.5f) - plug.pivot) / plug.pixelsPerUnit);
                Require(Vector2.Dot(tip - socket, axis) > 0f && Mathf.Abs(Vector2.Dot(tip - socket, Vector2.Perpendicular(axis))) < .002f,
                    "The deployed wrist did not align its plug with the socket");
                CheckFixedLinks();

                f.Arms.RetractStationPlug();
                bool regrewClaw = false;
                for (int i = 0; i < 120 && f.Arms.StationPlugActive; i++)
                {
                    Call(f.Arms, "StepStationPlug", .01f);
                    CheckFixedLinks();
                    regrewClaw |= f.Arms.StationPlugActive && wrist.sprite == openClaw
                        && wrist.transform.localScale.magnitude < deployedClawSize;
                }
                Require(!f.Arms.StationPlugActive && regrewClaw && wrist.sprite == openClaw
                    && Vector3.Distance(wrist.transform.localPosition, deployedWristPosition) < .00001f
                    && Quaternion.Angle(wrist.transform.localRotation, deployedWristRotation) < .01f,
                    "The plug withdrawal did not restore the original deployed claw pose");

                f.Arms.CancelArmControl();
                Require(f.Arms.TryBeginStationPlug(socket, axis), "The stowed-arm plug path rejected a valid socket");
                Call(f.Arms, "StepStationPlug", 2f);
                Require(f.Arms.VisibleDeployment01 == 0f && f.Arms.StationPlugSeated,
                    "A stowed-arm interaction changed the normal deployed state");
            }
        }

        private static void CheckDeploymentCollision()
        {
            using (var f = new Fixture())
            {
                f.Solid(new Vector2(-.3f, .1f), new Vector2(.5f, .12f));
                f.Tick(120, Vector2.up, false);
                Require(f.Arms.VisibleDeployment01 > .999f && !f.Arms.IsBlocked,
                    "A stationary world obstacle blocked bare arm deployment");

                WorldInteraction item = f.Item(f.Arms.LeftHandWorld, Vector2.one * .05f, 1);
                f.Tick(1, Vector2.zero, true);
                Require(f.Arms.HeldObject == item, "The arm could not grab beyond the obstacle");

                f.Tick(60, Vector2.zero, false, false);
                Require(f.Arms.State == RobotArmState.Retracted && f.Arms.HeldObject == null,
                    "A stationary world obstacle prevented unclasping and retracting");
            }
        }
        private static void CheckBodyCollision()
        {
            using (var f = new Fixture())
            {
                RobotMover mover = f.Root.GetComponent<RobotMover>();
                mover.ColliderRadius = .12f;
                f.Tick(90, Vector2.up, false);
                WorldInteraction wall = f.Solid(new Vector2(0f, .85f), new Vector2(2f, .04f));
                Vector3 armOnlyContact = Vector3.up * .5f;
                Call(f.Arms, "ConstrainBodyPose", Vector3.zero, Quaternion.identity, armOnlyContact, Quaternion.identity);
                Require(Vector3.Distance(f.Root.transform.position, armOnlyContact) < .001f,
                    "An arm-only wall stopped translation before the body touched it");

                Call(f.Arms, "ConstrainBodyPose", armOnlyContact, Quaternion.identity, Vector3.up, Quaternion.identity);
                Require(f.Root.transform.position.y < .85f
                    && WorldInteractionQuery.Penetration(mover.GetCollisionShape(null), wall.GetShape(null)) < .0001f,
                    "The body crossed the wall while the arms were deployed");
            }
            using (var f = new Fixture())
            {
                f.Root.GetComponent<RobotMover>().ColliderRadius = .12f;
                f.Tick(90, Vector2.up, false);
                f.Solid(new Vector2(.5f, 0f), new Vector2(.05f, .8f));
                Quaternion heading = Quaternion.Euler(0f, 0f, -90f);
                f.Arms.ConstrainBodyRotation(heading);
                Require(Quaternion.Angle(f.Root.transform.rotation, heading) < .01f,
                    "An arm-only obstacle prevented the chassis rotating in place");
            }
        }
        private static void CheckTurning()
        {
            using var tracks = new TrackedRobotTestSave(); // Authored 52.8 and 45 degrees/s tracked rates below.
            using (var f = new Fixture())
            {
                RobotMover mover = f.Root.GetComponent<RobotMover>();
                Set(mover, "turnSpeed", 60f);
                Set(mover, "overallMotionScale", .88f);
                f.Root.transform.rotation = Quaternion.Euler(0f, 0f, 125f);
                Quaternion heading = f.Root.transform.rotation;
                f.Tick(120, Vector2.up, false);
                Require(Quaternion.Angle(heading, f.Root.transform.rotation) < .001f,
                    "Local forward input rotated an already-rotated player");
                Require(Vector2.Angle((Vector2)Get(f.Arms, "targetLocal"), Vector2.up) < .1f
                    && f.Arms.CurrentTargetLocal == Vector2.up, "Forward input is not body-local");
                f.Tick(15, Vector2.right, false);
                Require(Quaternion.Angle(heading, f.Root.transform.rotation) < .001f,
                    "The body followed before the manually rotated arms reached their boundary");
                f.Tick(480, Vector2.right, false);
                heading = f.Root.transform.rotation;
                f.Tick(60, Vector2.right, false);
                Require(Mathf.Abs(Mathf.DeltaAngle(heading.eulerAngles.z, f.Root.transform.eulerAngles.z) + 52.8f) < .1f,
                    "Boundary follow did not use the scaled base turning speed");
                heading = f.Root.transform.rotation;
                f.Tick(60, Vector2.right, false);
                Require(Mathf.Abs(Mathf.DeltaAngle(heading.eulerAngles.z, f.Root.transform.eulerAngles.z) + 52.8f) < .1f,
                    "Sustained local input stopped turning after reaching a world heading");
                heading = f.Root.transform.rotation;
                f.Tick(60, Vector2.up, false);
                Require(Quaternion.Angle(heading, f.Root.transform.rotation) < .001f,
                    "Radial input kept turning the body without a horizontal rate command");
                f.Tick(480, Vector2.left, false);
                heading = f.Root.transform.rotation;
                f.Tick(60, Vector2.left, false);
                Require(Mathf.Abs(Mathf.DeltaAngle(heading.eulerAngles.z, f.Root.transform.eulerAngles.z) - 52.8f) < .1f,
                    "Left local input did not rotate counterclockwise");
                heading = f.Root.transform.rotation;
                f.Tick(1, Vector2.zero, false);
                Require(Quaternion.Angle(heading, f.Root.transform.rotation) < .001f, "Centred stick kept turning");
                Set(mover, "turnSpeed", 90f);
                Set(mover, "overallMotionScale", .5f);
                f.Tick(480, Vector2.right, false);
                heading = f.Root.transform.rotation;
                f.Tick(60, Vector2.right, false);
                Require(Mathf.Abs(Mathf.DeltaAngle(heading.eulerAngles.z, f.Root.transform.eulerAngles.z) + 45f) < .1f,
                    "Boundary body-follow did not follow updated base movement settings");
                Set(mover, "overallMotionScale", 0f);
                heading = f.Root.transform.rotation;
                f.Tick(60, Vector2.right, false);
                Require(Quaternion.Angle(heading, f.Root.transform.rotation) < .001f,
                    "Boundary body-follow ignored zero overall motion scale");
                Set(mover, "turnSpeed", 60f);
                Set(mover, "overallMotionScale", .88f);
                float upper = (float)Get(f.Arms, "upperLength");
                float length = (float)Get(f.Arms, "armLength");
                Set(f.Arms, "armLength", 8f);
                f.Tick(1, Vector2.right, false);
                Require((float)Get(f.Arms, "upperLength") == upper, "Runtime inspector edit changed fixed length");
                Set(f.Arms, "armLength", length);
                var tumble = f.Root.AddComponent<RobotTumbleController>();
                typeof(RobotTumbleController).GetProperty("State").SetValue(tumble, RobotTumbleState.Fallen);
                typeof(RobotTumbleController).GetProperty("DirectionWorld").SetValue(tumble,
                    (Vector2)f.Root.transform.TransformDirection(Vector2.left));
                Set(f.Arms, "tumble", tumble);
                Quaternion rotation = f.Root.transform.rotation;
                f.Item(Vector2.zero, Vector2.one * 10f, 1);
                f.Tick(180, Vector2.left, true);
                Require(f.Arms.HeldObject == null && Quaternion.Angle(rotation, f.Root.transform.rotation) < .001f,
                    "Fallen robot grabbed or rotated");
                Vector2 target = (Vector2)Get(f.Arms, "targetLocal");
                object leftArm = Get(f.Arms, "left"), rightArm = Get(f.Arms, "right");
                object leftPose = leftArm.GetType().GetField("Pose").GetValue(leftArm);
                object rightPose = rightArm.GetType().GetField("Pose").GetValue(rightArm);
                MethodInfo socketAt = typeof(RobotArmController).GetMethod("SocketAt", BindingFlags.NonPublic | BindingFlags.Static);
                Require(Vector2.Angle(f.Arms.TumbleArmSupportDirectionLocal, target) <= 70.01f,
                    "Fallen arm exceeded its tumble-relative angle limit: target=" + target
                    + ", direction=" + f.Arms.TumbleArmSupportDirectionLocal + ", blocked=" + f.Arms.IsBlocked
                    + ", left=" + socketAt.Invoke(null, new[] { leftArm, leftPose })
                    + " @ " + leftPose.GetType().GetField("SocketAngle").GetValue(leftPose)
                    + ", right=" + socketAt.Invoke(null, new[] { rightArm, rightPose })
                    + " @ " + rightPose.GetType().GetField("SocketAngle").GetValue(rightPose));
            }
        }
        private static void CheckGrabResistance()
        {
            using (var f = new Fixture())
            {
                RobotMover mover = f.Root.GetComponent<RobotMover>();
                mover.SetGrabResistance(0f);
                Require(Mathf.Approximately(mover.GrabMovementMultiplier, 1f), "Zero resistance slowed movement");
                mover.SetGrabResistance(.5f);
                Require(Mathf.Approximately(mover.GrabMovementMultiplier, .5f), "Half resistance used wrong multiplier");
                typeof(RobotMover).GetProperty("CurrentSpeed").SetValue(mover, 2f);
                typeof(RobotMover).GetProperty("CurrentTerrainVelocity").SetValue(mover, Vector2.right);
                mover.SetGrabResistance(1f);
                Require(mover.CurrentSpeed == 0f && mover.CurrentTerrainVelocity == Vector2.zero,
                    "Full resistance retained forward or terrain velocity");
                f.Tick(90, Vector2.up, true);
                WorldInteraction item = f.Item(f.Arms.LeftHandWorld, Vector2.one * .05f, 1);
                Set(item, "grabResistance", 1f);
                f.Tick(1, Vector2.up, true);
                Require(f.Arms.HeldObject == item && mover.GrabMovementMultiplier == 0f,
                    "Grabbing did not apply full resistance immediately");
                Vector3 itemPosition = item.transform.position;
                Quaternion heading = f.Root.transform.rotation;
                f.Tick(30, Vector2.right, true);
                Require(item.transform.position == itemPosition && f.Root.transform.rotation == heading,
                    "Full resistance moved the held object or rotated the player");
                f.Tick(1, Vector2.zero, false);
                Require(mover.GrabMovementMultiplier == 1f, "Release left grab resistance active");
            }
        }

        private static void CheckStoppedSteering()
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("Stationary steering check");
                root.SetActive(false);
                SceneManager.MoveGameObjectToScene(root, scene);
                var mover = root.AddComponent<RobotMover>();
                const float stepSeconds = 1f / 60f;
                void Steer(float input) => Call(mover, "StepTurning", input, false, stepSeconds);
                var speed = typeof(RobotMover).GetProperty("CurrentSpeed");
                var turn = typeof(RobotMover).GetProperty("CurrentTurnSpeed");
                Require((float)Get(mover, "lastMovingSpeedSign") == 1f,
                    "Initial stationary steering should use the forward direction");
                foreach (float sign in new[] { -1f, 1f })
                {
                    // A slow movement still determines direction, even below the old .05 threshold.
                    speed.SetValue(mover, sign * .01f);
                    Require((float)Get(mover, "lastMovingSpeedSign") == sign,
                        "Nonzero speed did not update steering direction");
                    Steer(1f);
                    mover.SetPhotoModeInputLocked(true);
                    mover.SetPhotoModeInputLocked(false);
                    Require(mover.CurrentSpeed == 0f && (float)Get(mover, "lastMovingSpeedSign") == sign,
                        "An external stop erased the previous movement direction");
                    speed.SetValue(mover, -sign * Mathf.Epsilon);
                    Require((float)Get(mover, "lastMovingSpeedSign") == sign,
                        "Approximately zero speed changed the remembered direction");
                    speed.SetValue(mover, 0f);
                    root.transform.rotation = Quaternion.identity;
                    turn.SetValue(mover, 100f);
                    Steer(1f);
                    Quaternion expected = Quaternion.Euler(0f, 0f, -mover.CurrentTurnSpeed * sign * stepSeconds);
                    Require(Quaternion.Angle(root.transform.rotation, expected) < .001f,
                        "Stationary steering did not use the last movement direction");
                    Require((float)Get(mover, "lastMovingSpeedSign") == sign,
                        "Continuous steering lost direction at rest");
                    Steer(0f);
                    Require((float)Get(mover, "lastMovingSpeedSign") == 1f,
                        "Releasing steering at rest did not reset direction");
                    Steer(1f);
                    Require((float)Get(mover, "lastMovingSpeedSign") == 1f,
                        "Resuming stationary steering restored the old reverse direction");
                }
                speed.SetValue(mover, -1f);
                Steer(0f);
                Require((float)Get(mover, "lastMovingSpeedSign") == -1f,
                    "Releasing steering while moving changed the movement direction");
                speed.SetValue(mover, 0f);
                Steer(1f);
                Require((float)Get(mover, "lastMovingSpeedSign") == 1f,
                    "Starting a new turn at rest incorrectly retained reverse direction");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        private static void CheckHeldReplacement()
        {
            using (var f = new Fixture())
            {
                f.Tick(90, Vector2.up, true);
                WorldInteraction oldItem = f.Item(
                    (f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f,
                    new Vector2(.5f, .1f), 2);
                Set(oldItem, "grabResistance", 1f);
                f.Tick(1, Vector2.up, true);
                Require(f.Arms.HeldObject == oldItem && (int)Get(f.Arms, "heldHands") == 3,
                    "Fixture did not grab the two-hand source");
                f.Tick(1, Vector2.zero, true, false);
                Require(f.Arms.HeldObject == oldItem && f.Arms.IsArmModeActive
                    && f.Root.GetComponent<RobotMover>().IsArmInputCaptured,
                    "L3 release lost the source before its fragment handoff");
                WorldInteraction replacement = f.Item(oldItem.transform.position, Vector2.one * .05f, 1);
                Set(replacement, "grabResistance", .5f);
                Require(f.Arms.TryReplaceHeldObject(oldItem, replacement), "Direct handoff failed");
                Require(f.Arms.HeldObject == replacement && replacement.Owner == f.Arms && oldItem.Owner == null,
                    "Handoff left ownership on the old object");
                Require((int)Get(f.Arms, "heldHands") != 3
                    && Mathf.Approximately(f.Root.GetComponent<RobotMover>().GrabMovementMultiplier, .5f),
                    "Handoff kept the old hand count or resistance");
                Require(!f.Arms.ReleaseHeldObject(oldItem), "An old garbage release cleared the replacement grip");
                f.Tick(1, Vector2.zero, true, false);
                Require(f.Arms.HeldObject == replacement && replacement.Owner == f.Arms
                    && f.Arms.IsArmModeActive && f.Root.GetComponent<RobotMover>().IsArmInputCaptured,
                    "A-held input session did not survive replacing its held garbage");
                f.Tick(1, Vector2.zero, false, false);
                Require(f.Arms.HeldObject == null && replacement.Owner == null && oldItem.Owner == null,
                    "Release after handoff retained an owner");
            }
        }

        private static void CheckHeldFragmentSpawn()
        {
            using (var f = new Fixture())
            {
                f.Root.transform.SetPositionAndRotation(new Vector3(3f, -2f), Quaternion.Euler(0f, 0f, 35f));
                f.Tick(90, Vector2.up, true);
                Vector2 midpoint = (f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f;
                WorldInteraction source = f.Item(midpoint, new Vector2(.5f, .5f), 2);
                f.Tick(1, Vector2.up, true);
                Require(f.Arms.HeldObject == source, "Fixture did not grab the source");
                midpoint = (f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f;
                source.WorldPosition += new Vector3(.12f, -.08f, .3f);
                GarbageFragmentSpawner spawner = source.gameObject.AddComponent<GarbageFragmentSpawner>();
                Call(spawner, "Awake");
                Set(spawner, "arm", f.Arms);
                Set(spawner, "player", f.Root.GetComponent<RobotMover>());
                Set(spawner, "placementAttempts", 0);
                WorldInteraction template = f.Item(new Vector2(20f, 20f), Vector2.one * .05f, 1);
                Set(spawner, "heldFragments", new GameObject[] { null, template.gameObject });
                f.Solid(midpoint, Vector2.one * 2f);
                Require(WorldInteractionQuery.Query(InteractionShape.Capsule(midpoint, midpoint, 0f),
                    WorldInteractionKind.Collision, null, f.Scene), "Fixture has no overlapping obstacle");
                object[] args = { null };
                bool spawned = (bool)typeof(GarbageFragmentSpawner).GetMethod("TrySpawnHeldFragment",
                    BindingFlags.Instance | BindingFlags.NonPublic).Invoke(spawner, args);
                WorldInteraction fragment = args[0] as WorldInteraction;
                try
                {
                    Require(spawned && fragment != null, "Overlap or placement attempts prevented held spawning");
                    Vector3 expected = new Vector3(midpoint.x, midpoint.y, source.WorldPosition.z);
                    Require(Vector3.Distance(fragment.WorldPosition, expected) < .0001f,
                        "Held fragment did not spawn at the hand midpoint");
                    Require(fragment.TryGetComponent(out GarbageMotion motion) && motion.Velocity == Vector2.zero,
                        "Held fragment has missing motion or was launched");
                    Require(f.Arms.TryReplaceHeldObject(source, fragment)
                        && fragment.Owner == f.Arms && source.Owner == null, "Spawned fragment handoff failed");
                    Call(f.Arms, "FollowHeldObject");
                    Require(Vector3.Distance(fragment.WorldPosition, expected) < .0001f,
                        "Handoff moved the fragment away from the hand midpoint");
                    f.Arms.ReleaseHeldObject(fragment);
                }
                finally { if (fragment != null) Object.DestroyImmediate(fragment.gameObject); }
            }
        }

        private static void CheckHeavyPullIntent()
        {
            using (var f = new Fixture())
            {
                f.Tick(90, Vector2.up, true);
                WorldInteraction item = f.Item(
                    (f.Arms.LeftHandWorld + f.Arms.RightHandWorld) * .5f,
                    new Vector2(.5f, .1f), 2);
                Set(item, "grabResistance", 1f);
                HeavyGarbagePull pull = item.gameObject.AddComponent<HeavyGarbagePull>();
                Call(pull, "Awake");
                Set(pull, "requiredPullDuration", 2f);
                Set(pull, "requiredPullIntentDistance", 10f);
                f.Tick(1, Vector2.up, true);
                Require(f.Arms.HeldObject == item, "Fixture did not grab heavy garbage");
                RobotMover mover = f.Root.GetComponent<RobotMover>();
                Vector2 away = ((Vector2)f.Root.transform.position - (Vector2)item.transform.position).normalized;
                var throttle = typeof(RobotMover).GetProperty("CurrentThrottleIntent");
                var velocity = typeof(RobotMover).GetProperty("UnresistedMovementIntentWorld");
                throttle.SetValue(mover, -1f);
                velocity.SetValue(mover, -away * 3f);
                Call(pull, "Step", .05f);
                Require((float)Get(pull, "pullTime") == 0f, "Moving toward garbage counted as pulling");
                throttle.SetValue(mover, 1f);
                velocity.SetValue(mover, away * 3f);
                Call(pull, "Step", .05f);
                Require((float)Get(pull, "pullTime") == 0f, "Forward throttle counted as pulling");
                throttle.SetValue(mover, -1f);
                for (int i = 0; i < 8; i++) Call(pull, "Step", .05f);
                Require(Mathf.Abs((float)Get(pull, "pullTime") - .4f) < .0001f
                    && Mathf.Abs((float)Get(pull, "pullDistance") - 1.2f) < .0001f,
                    "Valid pull did not integrate time and unresisted intended distance");
                Call(pull, "Step", .2f);
                Require(Mathf.Abs((float)Get(pull, "pullTime") - .6f) < .0001f
                    && Mathf.Abs((float)Get(pull, "pullDistance") - 1.8f) < .0001f,
                    "Pull accumulation depends on frame rate");
                velocity.SetValue(mover, Vector2.zero);
                Call(pull, "Step", .05f);
                Require((float)Get(pull, "pullTime") == 0f && (float)Get(pull, "pullDistance") == 0f,
                    "Interrupted pull retained progress");
            }
        }
        private static Vector2 Direction(float angle) => (Vector2)(Quaternion.Euler(0f, 0f, angle) * Vector3.up);
        private static float RecycleDuration(RobotArmController arms, bool medium) => medium
            ? MediumRecycleMotion.Duration((float)Get(arms, "mediumRecycleClampDuration"),
                (Vector3)Get(arms, "mediumRecycleStrokeDurations"), (float)Get(arms, "mediumRecycleFinishDuration"),
                (float)Get(arms, "mediumRecycleProcessingDuration"))
            : (float)Get(arms, "recycleDuration") + Mathf.Max((float)Get(arms, "mediumRecycleFinishDuration"),
                (float)Get(arms, "smallRecycleProcessingDuration"));
        private static int RecycleFrames(RobotArmController arms, bool medium) =>
            Mathf.CeilToInt((RecycleDuration(arms, medium) + .5f) * 60f);
        private static Vector2 RecycleZone(RobotArmController arms) =>
            (Vector2)typeof(RobotArmController).GetProperty("RecycleZoneHalfExtents",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(arms);
        private static void Set(object target, string name, object value) =>
            target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);
        private static object Get(object target, string name) =>
            target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(target);
        private static object Call(object target, string name, params object[] args)
        {
            if (target is RobotArmController arms && name == "Step")
            {
                StepForDesiredDeployment(arms, (float)args[0], (Vector2)args[1], (bool)args[2], (bool)args[3]);
                return null;
            }
            return target.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, args);
        }

        // Geometry/feedback fixtures express a desired deployment state. Convert changes to real
        // button edges; the separate ArmToggleRegressionChecks suite exercises raw held input.
        private sealed class DeploymentRequest { public bool Previous; }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RobotArmController,
            DeploymentRequest> DeploymentRequests = new();
        internal static object StepForDesiredDeployment(RobotArmController arms, float dt, Vector2 stick,
            bool deploy, bool grab)
        {
            DeploymentRequest request = DeploymentRequests.GetValue(arms, _ => new DeploymentRequest());
            bool changed = deploy != request.Previous;
            request.Previous = deploy;
            bool active = (bool)Get(arms, "armToggleActive");
            bool maintainedGrab = grab && (bool)Get(arms, "grabArmSession") && arms.HeldObject != null;
            bool press = changed && (deploy ? !active : active && !maintainedGrab)
                && arms.State != RobotArmState.Recycling;
            MethodInfo step = typeof(RobotArmController).GetMethod("Step", BindingFlags.NonPublic | BindingFlags.Instance);
            if (press && (bool)Get(arms, "previousArmButtonHeld"))
                step.Invoke(arms, new object[] { 0f, Vector2.zero, false, grab });
            return step.Invoke(arms, new object[] { dt, stick, press, grab });
        }

        private static Sprite fixtureArmSprite;
        internal static void CreateFixtureArtwork(Transform frame, bool production = false)
        {
            // Runtime arm binding now requires the authored hierarchy. Keep the
            // geometry fixture independent of production artwork/import settings.
            if (production)
            {
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Resources/Robot/RobotMarker.prefab");
                foreach (Transform child in prefab.transform.Find("Marker Visual Root"))
                {
                    Transform copy = Object.Instantiate(child, frame, false);
                    copy.name = child.name;
                }
                return;
            }
            var body = new GameObject("Body Visual");
            body.transform.SetParent(frame, false);
            if (fixtureArmSprite == null)
            {
                Texture2D texture = Texture2D.whiteTexture;
                fixtureArmSprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                    new Vector2(.5f, 0f), texture.height);
                fixtureArmSprite.hideFlags = HideFlags.HideAndDontSave;
            }
            foreach (string side in new[] { "Left Mechanical Arm", "Right Mechanical Arm" })
            {
                var root = new GameObject(side); root.transform.SetParent(frame, false);
                foreach (string name in new[] { "Upper Arm", "Lower Arm", "Mechanical Hand" })
                {
                    var part = new GameObject(name); part.transform.SetParent(root.transform, false);
                    part.AddComponent<SpriteRenderer>().sprite = fixtureArmSprite;
                    part.transform.localScale = new Vector3(.1f, 1f, 1f);
                    if (name != "Lower Arm") continue;
                    var loop = new GameObject("Loopable"); loop.transform.SetParent(part.transform, false);
                    loop.AddComponent<SpriteRenderer>().sprite = fixtureArmSprite;
                }
            }
        }

        private sealed class Fixture : IDisposable
        {
            public Scene Scene { get; }
            public GameObject Root { get; }
            public RobotArmController Arms { get; }
            public Fixture(bool useProductionSettings = false)
            {
                Scene = EditorSceneManager.NewPreviewScene();
                Root = new GameObject("Arm regression robot");
                SceneManager.MoveGameObjectToScene(Root, Scene);
                Arms = Root.AddComponent<RobotArmController>();
                // Bind the actual authored visual hierarchy without running marker UI generation.
                // Control values remain the component defaults unless this fixture asks for production settings.
                RobotMarkerView marker = Root.GetComponent<RobotMarkerView>();
                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Prefabs/Resources/Robot/RobotMarker.prefab");
                Require(!useProductionSettings || prefab != null,
                    "Production robot visual hierarchy is unavailable to regression fixtures");
                if (useProductionSettings)
                {
                    EditorUtility.CopySerialized(prefab.GetComponent<RobotArmController>(), Arms);
                    EditorUtility.CopySerialized(prefab.GetComponent<RobotMarkerView>(), marker);
                    EditorUtility.CopySerialized(prefab.GetComponent<RobotMover>(), Root.GetComponent<RobotMover>());
                }
                var visual = new GameObject("Marker Visual Root"); visual.transform.SetParent(Root.transform, false);
                CreateFixtureArtwork(visual.transform, useProductionSettings);
                Set(marker, "markerVisualRoot", visual.transform);
                Transform body = visual.transform.Find("Body Visual");
                Set(marker, "bodyVisualRoot", body);
                Set(marker, "mediumRecycleBodyBasePosition", body.localPosition);
                Set(marker, "mediumRecycleBodyBaseRotation", body.localRotation);
                Call(Arms, "Awake"); Call(Arms, "EnsureVisuals");
            }
            public void Tick(int frames, Vector2 stick, bool grab, bool deploy = true)
            {
                for (int i = 0; i < frames; i++) Call(Arms, "Step", 1f / 60f, stick, deploy, grab);
            }
            public WorldInteraction Item(Vector2 position, Vector2 size, int hands)
            {
                var go = new GameObject("Regression item"); SceneManager.MoveGameObjectToScene(go, Scene);
                go.transform.position = position;
                var item = go.AddComponent<WorldInteraction>();
                item.SetKind(WorldInteractionKind.Grabbable); item.LocalSize = size; Set(item, "requiredHands", hands);
                return item;
            }
            public WorldInteraction Solid(Vector2 position, Vector2 size)
            { WorldInteraction item = Item(position, size, 1); item.SetKind(WorldInteractionKind.Collision); return item; }
            public void Dispose()
            {
                // Destroy children before the component's runtime cleanup (Destroy is deferred in play mode).
                Arms.enabled = false;
                Transform frame = Root.GetComponent<RobotMarkerView>().MarkerVisualRoot;
                for (int i = frame.childCount - 1; i >= 0; i--) Object.DestroyImmediate(frame.GetChild(i).gameObject);
                EditorSceneManager.ClosePreviewScene(Scene);
            }
        }
    }
}
