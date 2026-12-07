using System;
using System.Reflection;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AnimalGame.Editor
{
    public static class SpiderLegBalanceChecks
    {
        [MenuItem("Animal Game/Validation/Run Spider Leg Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run the spider leg checks in Edit Mode.");

            // Use a temporary in-memory equipment selection and numeric terrain samples only.
            var currentSave = typeof(SaveSystem).GetProperty(nameof(SaveSystem.Current));
            GameSave previousSave = SaveSystem.Current;
            Scene scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var testSave = new GameSave();
                currentSave.SetValue(null, testSave);
                var go = new GameObject("Spider leg checks");
                SceneManager.MoveGameObjectToScene(go, scene);
                RobotMover mover = go.AddComponent<RobotMover>();
                RobotBalanceController balance = go.AddComponent<RobotBalanceController>();
                var robot = Resources.Load<GameObject>("Robot/RobotMarker");
                EditorUtility.CopySerialized(robot.GetComponent<RobotMover>(), mover);
                EditorUtility.CopySerialized(robot.GetComponent<RobotBalanceController>(), balance);
                Method("Awake").Invoke(balance, null);
                var terrain = Resources.Load<GameObject>("Traversal/HeightMapTraversalEvaluator");
                var evaluator = go.AddComponent<HeightMapTraversalEvaluator>();
                EditorUtility.CopySerialized(terrain.GetComponent<HeightMapTraversalEvaluator>(), evaluator);
                mover.SetTraversalEvaluator(evaluator);
                CheckClimbingAndStride(testSave, mover, evaluator);
                CheckCameraStride(testSave);

                var simulate = (Action<float>)Delegate.CreateDelegate(typeof(Action<float>), balance, Method("SimulateBalance"));
                var restore = (Action)Delegate.CreateDelegate(typeof(Action), balance, Method("RestoreUprightAfterCompletedTumble"));
                var ground = typeof(RobotMover).GetProperty(nameof(RobotMover.CurrentTraversalResult));
                var inertia = typeof(RobotBalanceController).GetField("filteredWorldAcceleration", Private);
                var manual = typeof(RobotBalanceController).GetField("currentCounterbalanceLocal", Private);

                Vector2 Settle(RobotLegType legs, float degrees = 0f, Vector2 downhill = default,
                    Vector2 acceleration = default, Vector2 counterbalance = default)
                {
                    testSave.equippedLegs = legs;
                    restore();
                    ground.SetValue(mover, new SlopeTraversalResult(true, true, false, UphillSlopeLevel.LevelOne,
                        degrees, 0f, 0f, 0f, degrees, 0f, 0f, downhill, TraversalBlockReason.None));
                    inertia.SetValue(balance, acceleration);
                    manual.SetValue(balance, counterbalance);
                    for (int frame = 0; frame < 240 && !balance.IsTippedOver; frame++)
                        simulate(1f / 60f);
                    return balance.CurrentState.NormalizedLocalOffset;
                }

                void CheckAxes(float degrees, Vector2 downhill, Vector2 acceleration)
                {
                    Vector2 track = Settle(RobotLegType.Tracks, degrees, downhill, acceleration);
                    Vector2 spider = Settle(RobotLegType.Spider, degrees, downhill, acceleration);
                    Require(track.x > 0.01f && track.y > 0.01f &&
                        (spider - track / 0.72f).magnitude < 0.0005f,
                        "Ground pressure must use the spider support radius equally on both axes.");
                }
                CheckAxes(15f, Vector2.one.normalized, Vector2.zero);
                CheckAxes(0f, Vector2.zero, -Vector2.one * 8f);

                Vector2 correction = Vector2.right * 0.3f;
                Require((Settle(RobotLegType.Spider, counterbalance: correction) - correction).magnitude < 0.0005f,
                    "Spider legs amplified manual counterbalance on level ground.");
                Settle(RobotLegType.Tracks, 40f, Vector2.right);
                Require(balance.CurrentState.Level == RobotBalanceLevel.Loaded, "Track cross-slope baseline changed.");
                Settle(RobotLegType.Spider, 40f, Vector2.right);
                Require(balance.CurrentState.Level == RobotBalanceLevel.Critical, "Spider cross-slope warning was missing.");
                Settle(RobotLegType.Spider, 52f, Vector2.right);
                Require(balance.IsTippedOver, "Sustained sideways pressure should tip the spider legs.");
                Settle(RobotLegType.Spider, 52f, Vector2.right, counterbalance: Vector2.left * 0.5f);
                Require(!balance.IsTippedOver, "Uphill counterbalance should recover the same cross-slope.");
                Settle(RobotLegType.Tracks, 52f, Vector2.right);
                Require(!balance.IsTippedOver, "Reinstalling tracks did not restore their support.");
                CheckTurning(testSave, mover);
                CheckAnchor(testSave, mover, balance);
                Debug.Log("Spider leg checks passed for climbing, stride, speed, camera, balance, turning and anchoring.");
            }
            finally
            {
                currentSave.SetValue(null, previousSave);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void CheckAnchor(GameSave save, RobotMover mover, RobotBalanceController balance)
        {
            var type = typeof(RobotMover);
            var step = (Func<Vector2, float, bool, float, bool>)Delegate.CreateDelegate(typeof(Func<Vector2, float, bool, float, bool>),
                mover, type.GetMethod("StepSpiderAnchorInput", Private));
            var advance = (Func<float, bool>)Delegate.CreateDelegate(typeof(Func<float, bool>),
                mover, type.GetMethod("AdvanceSpiderAnchor", Private));
            var phaseProperty = type.GetProperty("AnchorPhase", Private);
            var impactProperty = type.GetProperty("AnchorImpactProgress", Private);
            var speedProperty = type.GetProperty(nameof(RobotMover.CurrentSpeed));
            var ignoreCollision = type.GetProperty(nameof(RobotMover.IgnoreCollisionAndTerrain));
            var recoilField = type.GetField("heavyReleaseVelocity", Private);
            const float frame = 1f / 60f;
            string Phase() => phaseProperty.GetValue(mover).ToString();
            float Impact() => (float)impactProperty.GetValue(mover);
            bool Input(Vector2 axes, bool allowed = true, float steering = 0f)
            {
                bool suppressed = step(axes, steering, allowed, frame);
                advance(frame);
                return suppressed;
            }

            save.equippedLegs = RobotLegType.Tracks;
            Input(Vector2.one);
            Require(Phase() == "Stowed", "Tracks accepted the spider anchor gesture.");
            Input(Vector2.zero);
            save.equippedLegs = RobotLegType.Spider;
            ignoreCollision.SetValue(mover, true);
            foreach (int fps in new[] { 30, 60, 120 })
            {
                mover.Teleport(Vector2.zero);
                float dt = 1f / fps;
                step(Vector2.zero, 0f, true, dt);
                Vector2 startBalance = Vector2.one * .6f;
                typeof(RobotBalanceController).GetField("currentBalanceLocal", Private).SetValue(balance, startBalance);
                Method("PublishState").Invoke(balance, null);
                speedProperty.SetValue(mover, 1f);
                type.GetProperty(nameof(RobotMover.CurrentTerrainVelocity)).SetValue(mover, Vector2.right);
                type.GetProperty(nameof(RobotMover.CurrentWaterFlowVelocity)).SetValue(mover, Vector2.up);
                mover.ReleaseHeavyPullVelocity(Vector2.down, 1f, .5f);
                step(new Vector2(.6f, 1f), 0f, true, dt);
                Require(Phase() == "Deploying" && !mover.IsSpiderAnchored && Impact() == 1f,
                    "The first press skipped the windup or played impact feedback early.");
                step(Vector2.zero, 0f, true, dt);
                float strikeTime = -1f, lockTime = -1f;
                float lastMagnitude = startBalance.magnitude;
                Vector2 plantPosition = default;
                for (int i = 1; i <= fps * 2 && !mover.IsSpiderAnchored; i++)
                {
                    Require(advance(dt), "Normal driving took over during the anchor preparation.");
                    float impact = Impact();
                    if (impact < 1f && strikeTime < 0f)
                    {
                        strikeTime = i * dt;
                        plantPosition = ((Pose)type.GetProperty("AnchorPlantPose", Private).GetValue(mover)).position;
                        Require(!mover.IsSpiderAnchored && balance.CurrentState.Magnitude > .5f
                            && mover.CurrentSpeed != 0f && plantPosition.sqrMagnitude > .001f,
                            "The strike snapped the balance or stopped all movement before the braking phase.");
                    }
                    if (impact < 1f)
                    {
                        Vector2 expected = startBalance * (1f - Mathf.SmoothStep(0f, 1f, impact));
                        Require(Vector2.Distance(balance.CurrentState.NormalizedLocalOffset, expected) < .00001f
                            && balance.CurrentState.Magnitude <= lastMagnitude + .00001f,
                            "The physical balance reset or moved outwards during the anchor brake.");
                        lastMagnitude = balance.CurrentState.Magnitude;
                    }
                    if (mover.IsSpiderAnchored) lockTime = i * dt;
                }
                Require(strikeTime >= .40f - .0001f && strikeTime < .40f + dt + .0001f
                    && lockTime >= .68f - .0001f && lockTime < .68f + dt + .0001f
                    && lastMagnitude < .05f,
                    $"Wrong timing or centering at {fps} FPS. Strike at {strikeTime}, lock at {lockTime}, residual {lastMagnitude}.");
                Require(Vector2.Distance(mover.MapPosition, plantPosition) > .001f && Impact() == 1f,
                    "The robot did not use the post-strike braking travel before the feedback ended.");
            }
            Require(mover.IsSpiderAnchored && mover.CurrentSpeed == 0f && mover.CurrentTurnSpeed == 0f
                && mover.CurrentTerrainVelocity == Vector2.zero && mover.CurrentWaterFlowVelocity == Vector2.zero
                && (Vector2)recoilField.GetValue(mover) == Vector2.zero
                && balance.CurrentState.NormalizedLocalOffset == Vector2.zero
                && balance.CurrentState.Level == RobotBalanceLevel.Stable && mover.ActiveSteeringSpeed == 0f,
                "Completing the strike did not clear motion and put the balance point at the centre.");
            ignoreCollision.SetValue(mover, false);
            Vector3 position = mover.transform.position;
            Quaternion rotation = mover.transform.rotation;
            mover.ConstrainCollisionPose(position + Vector3.right, Quaternion.Euler(0f, 0f, 45f));
            mover.ReleaseHeavyPullVelocity(Vector2.down, 1f, 0.5f);
            Require(!mover.ApplyAnimalImpact(Vector2.up) && !mover.SetTowerSupport(mover, mover.transform, 1f, true)
                && mover.transform.position.Equals(position) && mover.transform.rotation.Equals(rotation)
                && (Vector2)recoilField.GetValue(mover) == Vector2.zero,
                "The anchor allowed an external move or queued an impulse.");

            step(Vector2.one, 0f, false, 0f); // Retain the original press across a paused frame.
            for (int i = 0; i < 20; i++) Input(Vector2.right);
            Input(Vector2.zero, false);
            Require(mover.IsSpiderAnchored, "Holding or releasing the original chord unlocked the spider.");
            Input(Vector2.right); // Start a new, slightly staggered chord.
            Require(mover.IsSpiderAnchored, "A single frame of a staggered chord unlocked early.");
            Require(Input(Vector2.one) && Phase() == "Lifting" && mover.IsSpiderAnchored,
                "A fresh chord did not start lifting with the feet still in contact.");
            for (int i = 0; i < 8; i++) Input(Vector2.up);
            Require(Phase() == "Folding" && !mover.IsSpiderAnchored, "Driving did not return after the feet lifted.");
            Require(Input(Vector2.up) && !mover.IsSpiderAnchored, "A remaining trigger leaked into throttle after the chord.");
            Require(!Input(Vector2.zero), "Throttle stayed suppressed after releasing both triggers.");
            for (int i = 0; i < 17; i++) Input(Vector2.zero);
            Require(Phase() == "Stowed", "The legs never folded away after leaving the anchor.");

            Input(Vector2.one);
            for (int i = 0; i < 8; i++) Input(Vector2.zero);
            Require(Input(Vector2.one) && Phase() == "Folding" && !mover.IsSpiderAnchored && Impact() == 1f,
                "Cancelling a windup played an impact or planted the feet.");
            for (int i = 0; i < 20; i++) Input(Vector2.zero);

            foreach (Vector2 single in new[] { Vector2.right, Vector2.up })
            {
                Input(Vector2.one);
                for (int i = 0; i < 60; i++) Input(Vector2.zero);
                Require(mover.IsSpiderAnchored, "The fresh chord did not finish planting.");
                Input(single);
                for (int i = 0; i < 9; i++) Input(single);
                Require(Phase() == "Lifting", "The single trigger never began lifting after the chord grace.");
                for (int i = 0; i < 30; i++) Input(Vector2.zero);
                Require(Phase() == "Stowed" && !mover.IsSpiderAnchored, "Single-trigger release did not finish.");
            }

            foreach (float turn in new[] { -1f, 1f })
            {
                Input(Vector2.one, steering: -turn);
                for (int i = 0; i < 60; i++) Input(Vector2.zero, steering: -turn);
                Require(Phase() == "Anchored", "Steering already held from before the gesture killed the new anchor.");
                Input(Vector2.zero, steering: turn);
                Require(Phase() == "Lifting" && mover.IsSpiderAnchored, "A new turn did not immediately begin lifting.");
                for (int i = 0; i < 8; i++) Input(Vector2.zero, steering: turn);
                Require(Phase() == "Folding" && mover.ActiveSteeringSpeed > 0f,
                    "Steering remained blocked after the feet lifted.");
                for (int i = 0; i < 18; i++) Input(Vector2.zero);
            }
            Input(Vector2.one);
            for (int i = 0; i < 9; i++) Input(Vector2.zero);
            Input(Vector2.zero, steering: .5f);
            Require(Phase() == "Folding" && Impact() == 1f, "A new turn did not cancel the windup before striking.");
            for (int i = 0; i < 20; i++) Input(Vector2.zero);

            Input(Vector2.one);
            mover.EquipLegs(RobotLegType.Tracks);
            Require(Phase() == "Stowed", "Changing chassis left the anchor animation active.");
            Input(Vector2.zero);
            mover.EquipLegs(RobotLegType.Spider);
            var height = mover.gameObject.AddComponent<RobotHeightMotionDetector>();
            var airborne = typeof(RobotHeightMotionDetector).GetProperty(nameof(RobotHeightMotionDetector.IsAirborne));
            airborne.SetValue(height, true);
            Input(Vector2.one);
            Require(Phase() == "Stowed", "Spider prepared the anchor while airborne.");
            Input(Vector2.zero);
            airborne.SetValue(height, false);
            Input(Vector2.one);
            airborne.SetValue(height, true);
            Input(Vector2.zero);
            Require(Phase() == "Stowed" && Impact() == 1f, "Leaving the ground did not cancel the windup.");
        }

        private static void CheckTurning(GameSave save, RobotMover mover)
        {
            var type = typeof(RobotMover);
            var step = (Action<float, bool, float>)Delegate.CreateDelegate(typeof(Action<float, bool, float>),
                mover, type.GetMethod("StepTurning", Private));
            var linear = type.GetProperty(nameof(RobotMover.CurrentSpeed));
            var angular = type.GetProperty(nameof(RobotMover.CurrentTurnSpeed));
            var throttle = type.GetProperty(nameof(RobotMover.CurrentThrottleInput));
            var terrain = type.GetProperty(nameof(RobotMover.CurrentTerrainVelocity));
            var water = type.GetProperty(nameof(RobotMover.CurrentWaterFlowVelocity));
            var release = type.GetField("heavyReleaseVelocity", Private);
            var pivot = type.GetField("spiderPivotPhase", Private);

            Vector3 Profile(RobotLegType legs, float drive = 0f, float input = 0f,
                float slopeSlide = 0f, float waterFlow = 0f, float recoil = 0f)
            {
                save.equippedLegs = legs;
                linear.SetValue(mover, 0f);
                angular.SetValue(mover, 0f);
                step(0f, false, 0f); // Reset the remembered direction of a stationary turn.
                linear.SetValue(mover, drive);
                throttle.SetValue(mover, input);
                terrain.SetValue(mover, Vector2.left * slopeSlide);
                water.SetValue(mover, Vector2.right * waterFlow);
                release.SetValue(mover, Vector2.up * recoil);
                pivot.SetValue(mover, 0f);
                mover.transform.rotation = Quaternion.identity;
                step(1f, false, 0.1f);
                float start = mover.CurrentTurnSpeed;
                float heading = Mathf.DeltaAngle(0f, mover.transform.eulerAngles.z);
                Require(drive < 0f ? heading > 0f : heading < 0f, "Steering did not respect the direction of travel.");
                bool inPlace = legs == RobotLegType.Spider && drive == 0f && input == 0f
                    && slopeSlide == 0f && waterFlow == 0f && recoil == 0f;
                Require(((float)pivot.GetValue(mover) > 0f) == inPlace,
                    "Only an actively steered, stationary spider should advance its pivot footfalls.");
                step(1f, false, 1.1f);
                float held = mover.CurrentTurnSpeed;
                step(0f, false, 0.05f);
                return new Vector3(start, held, mover.CurrentTurnSpeed);
            }

            const RobotLegType spider = RobotLegType.Spider, tracks = RobotLegType.Tracks;
            Vector3 baseline = Profile(tracks);
            void Expect(Vector3 observed, float scale, string state) =>
                Require((observed - baseline * scale).sqrMagnitude < 0.00001f,
                    $"Wrong turn acceleration, speed or release response during {state}.");
            Expect(Profile(tracks, drive: -1f, input: -1f), 1f, "tracked reverse");
            Expect(Profile(spider), 1.30f, "a stationary pivot");
            const float spiderTravelScale = 0.595f;
            Expect(Profile(spider, drive: 1f, input: 1f), spiderTravelScale, "forward travel");
            Expect(Profile(spider, drive: -1f, input: -1f), spiderTravelScale, "reverse travel");
            Expect(Profile(spider, drive: 0.02f, input: 0.01f), spiderTravelScale, "one-percent throttle creeping");
            Expect(Profile(spider, input: 0.01f), spiderTravelScale, "one-percent throttle from rest");
            Expect(Profile(spider, drive: 0.0001f), 1.30f, "negligible velocity noise");
            Expect(Profile(spider, input: 1f), spiderTravelScale, "a forward launch");
            Expect(Profile(spider, slopeSlide: 0.5f), spiderTravelScale, "a terrain slide");
            Expect(Profile(spider, waterFlow: 0.5f), spiderTravelScale, "water drift");
            Expect(Profile(spider, recoil: 0.5f), spiderTravelScale, "release recoil");
            Profile(spider);
            angular.SetValue(mover, 1.30f * mover.BaseTurnSpeed);
            throttle.SetValue(mover, 0.01f);
            step(1f, false, 1f / 60f);
            Require(mover.CurrentTurnSpeed < 1.30f * mover.BaseTurnSpeed
                && mover.CurrentTurnSpeed > spiderTravelScale * mover.BaseTurnSpeed,
                "Starting to travel snapped the angular speed to the new turn target.");
            float Locked(RobotLegType legs)
            {
                Profile(legs);
                angular.SetValue(mover, 20f);
                step(1f, true, 0.04f);
                return mover.CurrentTurnSpeed;
            }
            float locked = Locked(tracks);
            Require(locked > 0f && locked < 20f && Mathf.Abs(Locked(spider) - locked) < 0.0001f,
                "Spider pivot modified the existing locked-turn deceleration.");
        }

        private static void CheckCameraStride(GameSave save)
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            RobotLegType previous = save.equippedLegs;
            try
            {
                var root = new GameObject("Camera stride check");
                SceneManager.MoveGameObjectToScene(root, scene);
                Transform Child(Transform parent, string name)
                {
                    var child = new GameObject(name).transform;
                    child.SetParent(parent, false);
                    return child;
                }
                Transform body = Child(root.transform, "Player");
                var anchor = Child(body, "Balance Camera Target");
                body.gameObject.AddComponent<PlayerWorldBody>();
                var mover = body.gameObject.AddComponent<RobotMover>();
                var balance = body.gameObject.AddComponent<RobotBalanceController>();
                Method("Awake").Invoke(balance, null);
                var anchorOffset = new Vector3(0.13f, -0.09f, 0f);
                anchor.localPosition = anchorOffset;
                mover.SetIgnoreCollisionAndTerrain(true);
                var camera = Child(root.transform, "Camera").gameObject.AddComponent<RobotCameraFollow>();
                camera.transform.position = Vector3.back * 10f;
                camera.FollowBalanceTarget(balance);

                var advance = (Func<float, float, float>)Delegate.CreateDelegate(typeof(Func<float, float, float>),
                    mover, typeof(RobotMover).GetMethod("GetStridePhaseAdvance", Private));
                var distance = (Func<float, float, float>)Delegate.CreateDelegate(typeof(Func<float, float, float>),
                    mover, typeof(RobotMover).GetMethod("DriveStepDistance", Private));
                var commit = (Func<Vector2, float, Transform, bool, bool>)Delegate.CreateDelegate(
                    typeof(Func<Vector2, float, Transform, bool, bool>), mover, typeof(RobotMover).GetMethod("TryMoveDriveStep", Private));
                var speed = typeof(RobotMover).GetProperty(nameof(RobotMover.CurrentSpeed));
                var footfall = typeof(RobotMover).GetProperty("SpiderFootfallStrengthThisFrame", Private);
                var applyThrottle = (Action<float>)Delegate.CreateDelegate(typeof(Action<float>), mover,
                    typeof(RobotMover).GetMethod("ApplyDriveThrottle", Private));
                Vector2 CameraPosition()
                {
                    camera.SnapToTarget(); // Read the production target without accumulating SmoothDamp lag.
                    return camera.transform.position;
                }
                void CheckRaw(string context) => Require(Vector2.Distance(CameraPosition(), anchor.position) < 0.00001f,
                    "Camera must resolve to the actual balance target " + context);

                body.rotation = Quaternion.Euler(0f, 0f, 37f);
                Vector2 forward = body.up, sideways = body.right;
                float strongestSeparation = 0f;
                foreach (var legs in new[] { RobotLegType.Tracks, RobotLegType.Spider })
                foreach (float signedSpeed in new[] { 2.9f, -2.1f, 0.29f, -0.21f })
                foreach (int fps in new[] { 30, 60, 120 })
                {
                    mover.EquipLegs(legs);
                    mover.Teleport(Vector2.zero);
                    applyThrottle(Mathf.Sign(signedSpeed));
                    speed.SetValue(mover, signedSpeed);
                    float dt = 1f / fps, mean = signedSpeed * dt;
                    Vector2 passive = (sideways * 0.16f + forward * 0.04f) * dt;
                    float phaseStep = advance(mean, dt), maxPulse = 0f;
                    Vector2 firstTarget = default, linearStep = forward * mean + passive;
                    for (int frame = 0; frame < fps; frame++)
                    {
                        footfall.SetValue(mover, 0f); // Update clears the contact before this frame's drive.
                        Vector2 start = body.position;
                        Require(commit(forward * distance(mean, phaseStep) + passive, phaseStep, null, false),
                            "Unobstructed drive step rejected.");
                        bool crossesPlant = Mathf.FloorToInt((frame + 1) * phaseStep - .12f)
                            > Mathf.FloorToInt(frame * phaseStep - .12f);
                        float contact = (float)footfall.GetValue(mover);
                        Require((contact > 0f) == crossesPlant && contact <= 1f,
                            $"Unexpected foot contact on {legs}, speed {signedSpeed}, frame {frame} at {fps} FPS.");
                        Vector2 target = CameraPosition();
                        if (frame == 0) firstTarget = target;
                        Require(Vector2.Distance(target, firstTarget + frame * linearStep) < 0.00015f,
                            $"Camera lost mean travel or passive drift on {legs}, speed {signedSpeed}, {fps} FPS.");
                        maxPulse = Mathf.Max(maxPulse, Mathf.Abs(Vector2.Dot((Vector2)body.position - start - linearStep, forward)));
                        if (legs == RobotLegType.Tracks) CheckRaw("on tracks.");
                        else strongestSeparation = Mathf.Max(strongestSeparation, Vector2.Distance(target, anchor.position));
                    }
                    Require(legs == RobotLegType.Spider ? maxPulse > Mathf.Abs(mean) * 0.08f : maxPulse < 0.00001f,
                        "Camera adjustment changed the actual movement of " + legs);
                    Require(anchor.localPosition == anchorOffset, "Camera adjustment moved the gameplay balance anchor.");
                }
                Require(strongestSeparation > 0.01f, "The camera never separated from the pulsing body.");
                mover.Teleport(Vector2.zero);
                // At rest, passive displacement and uncommitted steps must stay silent.
                Require(commit(sideways * 0.2f, 0f, null, false)
                    && commit(Vector2.zero, 0.8f, null, false) && (float)footfall.GetValue(mover) == 0f,
                    "Passive drift or a step with no committed travel emitted a foot contact.");

                // Hold at a phase where a normal follow actually has a nonzero correction.
                mover.Teleport(Vector2.zero);
                applyThrottle(1f);
                speed.SetValue(mover, 2.9f);
                for (int frame = 0; frame < 30 && Vector2.Distance(CameraPosition(), anchor.position) < 0.01f; frame++)
                {
                    float mean = 2.9f / 60f, phaseStep = advance(mean, 1f / 60f);
                    commit(forward * distance(mean, phaseStep), phaseStep, null, false);
                }
                Require(Vector2.Distance(CameraPosition(), anchor.position) >= 0.01f, "Expected a stride offset for camera mode checks.");
                Vector2 committedOffset = (Vector2)anchor.position - CameraPosition();
                var originalRotation = body.rotation;
                body.Rotate(0f, 0f, 58f); // A turn can be applied after this frame's translation.
                Require(Vector2.Distance((Vector2)anchor.position - CameraPosition(), committedOffset) < 0.00001f,
                    "Post-movement rotation rotated a stride offset that was already committed in world space.");
                body.rotation = originalRotation;
                var second = Child(root.transform, "Photo camera").gameObject.AddComponent<RobotCameraFollow>();
                var aim = Child(body, "Photo Aim Camera Target");
                aim.localPosition = new Vector3(-1.4f, 2.1f, 0f);
                second.FollowTarget(aim, 0.18f);
                second.SnapToTarget();
                Require(Vector2.Distance(second.transform.position, aim.position) < 0.00001f, "Photo aim received a stride offset.");
                second.FollowBalanceTargetSmooth(balance, 0.18f, 0.5f);
                second.SnapToTarget();
                Require(Vector2.Distance(second.transform.position, anchor.position) < 0.00001f, "Photo return received a stride offset.");
                var tipped = typeof(RobotBalanceController).GetProperty(nameof(RobotBalanceController.IsTippedOver));
                tipped.SetValue(balance, true);
                CheckRaw("while tipped over.");
                tipped.SetValue(balance, false);
                typeof(RobotMover).GetMethod("HardStop", Private).Invoke(mover, new object[] { SlopeTraversalResult.BlockedObstacle });
                CheckRaw("after a blocked movement.");
                commit(sideways * 0.12f, 0f, null, false);
                CheckRaw("during passive movement without driving.");
                commit(Vector2.zero, 0f, null, false);
                CheckRaw("at rest.");
                mover.Teleport(Vector2.zero);
                applyThrottle(1f);
                speed.SetValue(mover, 2.9f);
                float swapDistance = 2.9f / 60f, swapPhase = advance(swapDistance, 1f / 60f);
                commit(forward * distance(swapDistance, swapPhase), swapPhase, null, false);
                Require(Vector2.Distance(CameraPosition(), anchor.position) > 0.001f, "Expected an active stride before swapping legs.");
                mover.EquipLegs(RobotLegType.Tracks);
                CheckRaw("after switching back to tracks.");

                var updateSpeed = typeof(RobotMover).GetMethod("UpdateDriveSpeed", Private);
                var phase = typeof(RobotMover).GetField("spiderStridePhase", Private);
                var getStep = typeof(RobotMover).GetMethod("GetDriveStepDistance", Private);
                float ReleaseFrame(float dt)
                {
                    applyThrottle(0f);
                    footfall.SetValue(mover, 0f);
                    updateSpeed.Invoke(mover, new object[] { 0f, 0f, 1f, 1f, 0f, dt });
                    object[] stepArgs = { mover.CurrentSpeed, dt, 0f };
                    float drive = (float)getStep.Invoke(mover, stepArgs);
                    Require(commit(forward * drive, (float)stepArgs[2], null, false), "Release step was blocked.");
                    return (float)footfall.GetValue(mover);
                }
                foreach (float signedSpeed in new[] { 2f, -2f })
                {
                    mover.EquipLegs(RobotLegType.Tracks);
                    mover.Teleport(Vector2.zero);
                    speed.SetValue(mover, signedSpeed);
                    ReleaseFrame(1f / 60f);
                    Require(Vector2.Dot(body.position, forward) * signedSpeed > 0f,
                        "Tracks stopped coasting after the throttle was released.");
                }

                mover.EquipLegs(RobotLegType.Spider);
                foreach (float signedSpeed in new[] { 2f, -2f, 0.28f, -0.28f })
                foreach (int fps in new[] { 4, 30, 60, 120 })
                foreach (float startPhase in new[] { 0f, 0.07f, 0.41f, 0.91f })
                {
                    mover.Teleport(Vector2.zero);
                    applyThrottle(Mathf.Sign(signedSpeed));
                    speed.SetValue(mover, signedSpeed);
                    phase.SetValue(mover, startPhase);
                    float dt = 1f / fps;
                    float phaseRemainder = startPhase == 0f ? 0f : 1f - startPhase;
                    float seconds = phaseRemainder / advance(signedSpeed, 1f);
                    float expected = distance(signedSpeed * seconds, phaseRemainder);
                    int frames = Mathf.Max(1, Mathf.CeilToInt(seconds / dt));
                    int contacts = 0;
                    for (int frame = 0; frame < frames; frame++)
                        if (ReleaseFrame(dt) > 0f) contacts++;
                    Require(mover.CurrentSpeed == 0f && (float)phase.GetValue(mover) == 0f
                        && Vector2.Distance(body.position, forward * expected) < 0.00001f,
                        "Spider release did not travel exactly to the end of its current stride.");
                    Require(contacts == (startPhase > 0f && startPhase < 0.12f ? 1 : 0),
                        "The released stride missed its contact or started a new step.");
                    Vector3 stopped = body.position;
                    Require(ReleaseFrame(dt) == 0f && body.position.Equals(stopped),
                        "Spider moved again after finishing the released stride.");
                    Require(Mathf.Approximately(mover.ActiveSteeringSpeed, 1.30f * mover.BaseTurnSpeed),
                        "Finishing the spider stride did not select pivot steering.");
                    CheckRaw("after finishing the spider stride.");
                }

                mover.Teleport(Vector2.zero);
                applyThrottle(1f);
                speed.SetValue(mover, 2f);
                phase.SetValue(mover, 0.35f);
                applyThrottle(0f);
                footfall.SetValue(mover, 0f);
                Require(commit(Vector2.zero, advance(2f / 60f, 1f / 60f), null, false)
                    && mover.CurrentSpeed == 0f && (float)phase.GetValue(mover) == 0f
                    && ReleaseFrame(1f / 60f) == 0f && body.position.Equals(Vector3.zero),
                    "An obstructed release step kept trying to advance.");
            }
            finally
            {
                save.equippedLegs = previous;
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void CheckClimbingAndStride(GameSave testSave, RobotMover mover, HeightMapTraversalEvaluator evaluator)
        {
            var terrainVelocity = typeof(RobotMover).GetMethod("CalculateTerrainTargetVelocity", Private);
            var cruise = (Func<bool, float>)Delegate.CreateDelegate(typeof(Func<bool, float>), mover,
                typeof(RobotMover).GetMethod("UnloadedCruiseSpeed", Private));
            testSave.equippedLegs = RobotLegType.Tracks;
            float trackForward = cruise(false), trackReverse = cruise(true);
            using var settings = new SerializedObject(mover);
            float scale = settings.FindProperty("overallMotionScale").floatValue;
            Require(Mathf.Approximately(trackForward, scale * settings.FindProperty("forwardSpeed").floatValue)
                && Mathf.Approximately(trackReverse, scale * settings.FindProperty("reverseSpeed").floatValue),
                "Tracks must retain the authored forward and reverse speeds.");
            foreach (var legs in new[] { RobotLegType.Tracks, RobotLegType.Spider, RobotLegType.Tracks })
            {
                testSave.equippedLegs = legs;
                bool spider = legs == RobotLegType.Spider;
                float lower = spider ? 30f : 12f, upper = spider ? 59f : 38f, floor = spider ? 0.75f : 0.55f;
                Require(evaluator.CollisionBody == mover && evaluator.LevelTwoUphillAngle == lower
                    && evaluator.LevelThreeUphillAngle == upper && evaluator.BlockSlopeAngle == upper
                    && evaluator.MaximumDownhillSlopeAngle == 55f && evaluator.MaximumStepHeightMeters == 0.65f,
                    "Wrong uphill, downhill or step limits for " + legs);
                Require(evaluator.ClassifyUphillSlope(lower - 0.001f) == UphillSlopeLevel.LevelOne
                    && evaluator.ClassifyUphillSlope(lower) == (spider ? UphillSlopeLevel.LevelTwo : UphillSlopeLevel.LevelOne)
                    && evaluator.ClassifyUphillSlope(lower + 0.001f) == UphillSlopeLevel.LevelTwo
                    && evaluator.ClassifyUphillSlope(upper - 0.001f) == UphillSlopeLevel.LevelTwo
                    && evaluator.ClassifyUphillSlope(upper) == UphillSlopeLevel.LevelThree
                    && evaluator.ClassifyUphillSlope(upper + 0.001f) == UphillSlopeLevel.LevelThree,
                    "Unexpected uphill classification at a level boundary for " + legs);
                foreach (float angle in new[] { lower - 1f, lower, Mathf.Lerp(lower, upper, 0.25f),
                    Mathf.Lerp(lower, upper, 0.5f), Mathf.Lerp(lower, upper, 0.75f), upper - 0.001f })
                {
                    var sample = new SlopeTraversalResult(true, true, false, evaluator.ClassifyUphillSlope(angle),
                        angle, angle, angle, 0f, angle, 0f, 0f, Vector2.down, TraversalBlockReason.None);
                    object[] args = { sample, 1f, 1f, 0f, 0f, 0f };
                    terrainVelocity.Invoke(mover, args);
                    float expected = Mathf.Lerp(1f, floor, Mathf.InverseLerp(lower, upper, angle));
                    Require(Mathf.Abs((float)args[2] - expected) < 0.00002f,
                        $"Wrong commanded uphill speed multiplier for {legs} at {angle} degrees.");
                }
                CheckStride(mover, spider, cruise, trackForward, trackReverse);
            }
        }

        private static void CheckStride(RobotMover mover, bool spider, Func<bool, float> cruise, float trackForward, float trackReverse)
        {
            var phase = typeof(RobotMover).GetField("spiderStridePhase", Private);
            var advance = (Func<float, float, float>)Delegate.CreateDelegate(typeof(Func<float, float, float>), mover,
                typeof(RobotMover).GetMethod("GetStridePhaseAdvance", Private));
            var distance = (Func<float, float, float>)Delegate.CreateDelegate(typeof(Func<float, float, float>), mover,
                typeof(RobotMover).GetMethod("DriveStepDistance", Private));
            const float newMean = 0.8f, previousStride = 0.479284f, previousPeriod = 0.24375f, stepScale = 1.10f;
            const float stride = previousStride * stepScale, cycleTime = 0.16f;
            Require(distance(0f, advance(0f, cycleTime)) == 0f && advance(0f, cycleTime) == 0f,
                "A stationary robot advanced its gait.");

            const int samples = 512;
            foreach (float direction in new[] { 1f, -1f })
            {
                float trackSpeed = direction < 0f ? trackReverse : trackForward;
                float mean = cruise(direction < 0f) / trackSpeed;
                Require(Mathf.Abs(mean - (spider ? newMean : 1f)) < 0.00001f,
                    "Wrong unloaded cruise speed relative to tracks in direction " + direction);
                float bin = direction * stride / samples;
                float binPhase = advance(bin, cycleTime / samples);
                Require(Mathf.Abs(binPhase - (spider ? 1f / samples : 0f)) < 0.000001f,
                    "Full-speed stride must cover 0.5272124 world units.");
                float previousSpeed = 0f, sum = 0f;
                for (int i = 0; i < samples; i++)
                {
                    // Centre the first bin on the 20% peak and its opposite on the 70% trough.
                    float begin = Mathf.Repeat(0.2f + (i - 0.5f) / samples, 1f);
                    phase.SetValue(mover, begin);
                    float speed = distance(bin, binPhase) / bin * mean;
                    double reference = spider ? MeanReferenceSpeed(begin, binPhase) : 1d;
                    Require(Math.Abs(speed - reference) < 0.00001, "Stride differs from the selected curve at sample " + i);
                    sum += speed;
                    if (spider)
                    {
                        if (i == 0) Require(Math.Abs(speed - ReferenceSpeed(0.2d)) < 0.0001, "Expected peak at 20% of the stride.");
                        if (i == samples / 2) Require(Math.Abs(speed - ReferenceSpeed(0.7d)) < 0.00001,
                            "Expected trough at 70% of the stride.");
                        if (i > 0) Require(i <= samples / 2 ? speed <= previousSpeed + 0.00001f
                            : speed >= previousSpeed - 0.00001f, "Each stride should have exactly one push.");
                    }
                    previousSpeed = speed;
                }
                Require(Mathf.Abs(sum / samples - (spider ? newMean : 1f)) < 0.00001f,
                    "Actual movement over a full cycle must average 80% of same-direction track speed on spider legs.");

                const float start = 0.83f;
                phase.SetValue(mover, start);
                Require(Mathf.Abs(distance(direction * stride, advance(direction * stride, cycleTime))
                    - direction * stride) < 0.00001f,
                    "A complete stride must cover its nominal distance from any phase.");
                // Exercise both branches of the stride clock and the unchanged crossover speed.
                float crossover = previousStride / (previousPeriod * trackSpeed * newMean);
                foreach (float throttle in new[] { 0.1f, crossover * 0.98f, crossover, Mathf.Min(1f, crossover * 1.02f), 1f })
                {
                    const float seconds = 1.7f;
                    float speed = cruise(direction < 0f) * throttle;
                    float total = direction * speed * seconds;
                    float fullAdvance = advance(total, seconds);
                    if (spider)
                    {
                        float previousHz = Mathf.Max(speed / previousStride, 1f / previousPeriod);
                        float hz = fullAdvance / seconds;
                        Require(Mathf.Abs(hz - previousHz / stepScale) < 0.0001f,
                            "A 10% longer step must reduce cadence by 1 / 1.10 at the same trigger input.");
                        float perStride = direction * speed / hz;
                        float travel = distance(perStride, advance(perStride, 1f / hz));
                        float expectedStride = stepScale * Mathf.Min(previousStride, speed * previousPeriod);
                        Require(Mathf.Abs(travel - direction * expectedStride) < 0.00001f,
                            "A complete spider stride must cover 110% of its previous distance at this input.");
                    }
                    else Require(fullAdvance == 0f, "Tracks should not advance the spider gait.");
                    phase.SetValue(mover, start);
                    double expected = spider ? total * MeanReferenceSpeed(start, fullAdvance) / newMean : total;
                    Require(Math.Abs(distance(total, fullAdvance) - expected) < 0.00001,
                        "Travel across multiple cycles differs from the selected curve.");
                    foreach (int fps in new[] { 30, 60, 120 })
                    {
                        int frames = Mathf.RoundToInt(fps * seconds);
                        float step = total / frames, accumulated = 0f, currentPhase = start;
                        float phaseStep = advance(step, 1f / fps);
                        for (int i = 0; i < frames; i++)
                        {
                            phase.SetValue(mover, currentPhase);
                            accumulated += distance(step, phaseStep);
                            currentPhase = Mathf.Repeat(currentPhase + phaseStep, 1f);
                        }
                        Require(Math.Abs(accumulated - expected) < 0.0001, "Stride distance changed at " + fps + " FPS.");
                    }
                }
            }
        }

        private static double ReferenceSpeed(double phase)
        {
            // Both powers retain their phase and are calibrated to the new mean and peak before mixing.
            const double peak = 1.3712, mean = 0.8, k8 = 35d / 128d, k6 = 5d / 16d;
            const double base8 = (mean - peak * k8) / (1d - k8), base6 = (mean - peak * k6) / (1d - k6);
            double c = Math.Cos(Math.PI * (phase - 0.2));
            return 0.5 * (base8 + (peak - base8) * Math.Pow(c, 8) + base6 + (peak - base6) * Math.Pow(c, 6));
        }

        private static double MeanReferenceSpeed(double start, double advance)
        {
            // Simpson integration of the reference speed also covers intervals that wrap over complete strides.
            int slices = Math.Max(1, (int)Math.Ceiling(advance * 64));
            double step = advance / slices, sum = 0d;
            for (int i = 0; i < slices; i++)
            {
                double p = start + step * i;
                sum += ReferenceSpeed(p) + 4d * ReferenceSpeed(p + step * 0.5) + ReferenceSpeed(p + step);
            }
            return sum / (6d * slices);
        }

        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static MethodInfo Method(string name) => typeof(RobotBalanceController).GetMethod(name, Private);
        private static void Require(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
        }
    }
}
