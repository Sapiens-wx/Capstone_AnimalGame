using System;
using System.Collections.Generic;
using System.Reflection;
using AnimalGame.Animals;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.World;
using Clipper2Lib;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace AnimalGame.Editor
{
    public static class AnimalAIRegressionChecks
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        [MenuItem("Animal Game/Validation/Run Animal AI Checks")]
        public static void Run()
        {
            CheckDistanceDetection();
            CheckIndependentHealthAndDecay();
            CheckBodyAndIndex();
            CheckDelayedDamage();
            CheckHiddenIdentityAndPhoto();
            CheckGroupPropagation();
            CheckNaturalSpawnGroups();
            CheckFeedingAndCapacity();
            CheckEscapeDirection();
            CheckEscapeSteering();
            CheckActionsAndPause();
            CheckGroundTurnSpeed();
            CheckAerialAndPlayerExclusion();
            CheckSpeciesAdapters();
            CheckViewLifecycle();
            RobotArmRegressionChecks.RunSpatialIndexChecks();
            GarbageRegressionChecks.Run();
            Debug.Log("Animal AI checks PASS: individual data, continuous decay, bodies/index/self-exclusion, delayed pair damage, hidden identity/photo, groups, feeding/capacity, escape direction, cancellation and pause.");
        }
        public static void RunBatch()
        {
            try { Run(); EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }
        public static void CheckDistanceDetection()
        {
            var random = UnityEngine.Random.state;
            try
            {
                using var f = new Fixture();
                var observer = f.Animal("Observer", new Vector2(8f, 8f));
                Set(observer.Config, "alertRadiusMeters", 10f);
                Set(observer.Config, "baseDetectionChancePerCheck", .25f);
                Set(observer.Config, "nearestDetectionMultiplier", 2f);
                Set(observer.Config, "directLineOfSightDetectionMultiplier", 1f);
                var player = f.New("Player", f.Map.MapPositionToWorld(new Vector2(9f, 8f))).AddComponent<RobotMover>();
                Set(f.Simulation.World, "<Player>k__BackingField", player);
                observer.Perception.Initialize(f.Map, observer.Config);
                CheckGradient(player.transform, false);

                Set(f.Simulation.World, "<Player>k__BackingField", null);
                observer.Perception.Initialize(f.Map, observer.Config);
                var predator = f.Animal("Predator", new Vector2(9f, 8f));
                Set(predator.Config, "preySpecies", new List<AnimalSpeciesConfig> { observer.Config });
                CheckGradient(predator.transform, true);

                void CheckGradient(Transform threat, bool isPredator)
                {
                    foreach (float baseChance in new[] { .25f, 1f })
                    {
                        Set(observer.Config, "baseDetectionChancePerCheck", baseChance);
                        int previous = int.MaxValue;
                        foreach (float distance in new[] { 1f, 5f, 9.9f, 10f, 10.1f })
                        {
                            Vector2 position = new Vector2(8f + distance, 8f);
                            if (isPredator) Require(threat.GetComponent<AnimalAgent>().Motor.TeleportToMapPosition(position), "Could not position predator");
                            else threat.position = f.Map.MapPositionToWorld(position);
                            observer.Perception.ResetDetection();
                            if (!isPredator) Require(!observer.Perception.TickDetection(0f), "Entering detection range skipped its check interval");
                            UnityEngine.Random.InitState(140126);
                            int detected = 0;
                            for (int trial = 0; trial < 6000; trial++)
                                if (observer.Perception.TickDetection(observer.Config.DetectionIntervalSeconds)) detected++;
                            if (distance < 10f)
                            {
                                Require(detected > 0 && detected < previous,
                                    "Detection probability did not decrease with distance: " + distance + " / " + detected);
                                previous = detected;
                            }
                            else Require(detected == 0, "Range edge/outside retained a detection probability");
                        }
                    }
                }
            }
            finally { UnityEngine.Random.state = random; }
            Debug.Log("Distance detection PASS: player/predator near-to-far falloff, zero at/outside radius, and entry interval.");
        }
        private static void CheckIndependentHealthAndDecay()
        {
            var config = ScriptableObject.CreateInstance<AnimalSpeciesConfig>();
            try
            {
                Set(config, "initialHealthRange", new Vector2(100f, 100f));
                var a = new AnimalHealth(config);
                var b = new AnimalHealth(config);
                a.Damage(20f);
                Near(a.CurrentHealth, 80f, "Damage amount"); Near(b.CurrentHealth, 100f, "Shared config leaked health");
                int deaths = 0; a.Died += () => deaths++;
                a.Damage(100f); a.Damage(100f);
                Require(deaths == 1, "Death fired more than once");
                a.Tick(60f); Near(a.CorpseRemaining, 50f, "Continuous half-life");
                a.Consume(10f); a.Tick(48f); Near(a.CorpseRemaining, 0f, "Feeding must advance depletion");
                Near(b.CorpseRemaining, 100f, "Corpse value leaked between individuals");
                var natural = new AnimalHealth(config); natural.Damage(100f); natural.Tick(120f);
                Near(natural.CorpseRemaining, 0f, "Corpse must expire in 120 scaled seconds");
            }
            finally { Object.DestroyImmediate(config); }
        }
        private static void CheckBodyAndIndex()
        {
            using var f = new Fixture();
            AnimalAgent a = f.Animal("A", new Vector2(3f, 3f));
            AnimalAgent b = f.Animal("B", new Vector2(5f, 3f));
            Require(a.Motor.CanOccupyMapPosition(a.Motor.CurrentMapPosition), "Body collided with itself");
            Require(!a.Motor.CanOccupyMapPosition(b.Motor.CurrentMapPosition), "Animal missed another living body");
            var hits = new List<WorldInteraction>();
            Require(WorldInteractionQuery.Query(InteractionShape.Circle(new Vector2(5f, 3f), .01f), WorldInteractionKind.Collision, f.Map, f.Scene, hits), "Body is absent from shared index");
            Require(hits.Contains(b.GetComponent<AnimalBody>()), "Wrong collision candidate");
            b.Motor.TeleportToMapPosition(new Vector2(7f, 3f));
            Require(a.Motor.CanOccupyMapPosition(new Vector2(5f, 3f)), "Index kept stale body position");
            Require(!a.Motor.CanOccupyMapPosition(new Vector2(7f, 3f)), "Index missed moved body");
            b.ReceiveDamage(1000f, a.transform);
            AnimalBody body = b.GetComponent<AnimalBody>();
            Require((body.Kind & WorldInteractionKind.Pushable) != 0 && (body.Kind & WorldInteractionKind.Grabbable) == 0, "Corpse interaction capabilities");
            Require(body.Available && !b.IsPresent, "Corpse physical/photo availability");
            b.GetComponent<AnimalPhotoSubject>();
            GameObject player = f.New("Player", f.Map.MapPositionToWorld(new Vector2(10f, 3f)));
            player.AddComponent<RobotMover>();
            if (player.GetComponent<PlayerWorldBody>() == null) player.AddComponent<PlayerWorldBody>();
            Require(!a.Motor.CanOccupyMapPosition(new Vector2(10f, 3f)), "Animal missed player body");
        }
        private static void CheckDelayedDamage()
        {
            using var f = new Fixture();
            AnimalAgent attacker = f.Animal("Attacker", new Vector2(3f, 3f));
            AnimalAgent second = f.Animal("Second", new Vector2(4f, 3f));
            AnimalAgent target = f.Animal("Target", new Vector2(5f, 3f));
            float health = target.Health.CurrentHealth;
            Require(attacker.Simulation.Hit(attacker, target.transform, false), "First hit not registered");
            Require(!attacker.Simulation.Hit(attacker, target.transform, false), "Pair cooldown allowed duplicate hit");
            Require(attacker.Simulation.Hit(second, target.transform, false), "Independent attacker cooldown");
            Near(target.Health.CurrentHealth, health, "Health reduced before delay");
            target.Motor.TeleportToMapPosition(new Vector2(12f, 12f));
            f.Simulation.Tick(.5f); Near(target.Health.CurrentHealth, health, "Damage before one second");
            f.Simulation.Tick(.5f); Near(target.Health.CurrentHealth, health - 30f, "Detached target lost registered hits");
            Require(attacker.Simulation.Hit(attacker, target.transform, false), "Pair cooldown did not expire");
        }
        private static void CheckHiddenIdentityAndPhoto()
        {
            using var f = new Fixture();
            AnimalAgent animal = f.Animal("Identity", new Vector2(3f, 3f));
            var subject = animal.gameObject.AddComponent<AnimalPhotoSubject>();
            AnimalHealth original = animal.Health;
            animal.BeginHiding(); Require(!subject.IsPhotographable(), "Hidden animal photographable");
            animal.CompleteHiding();
            Require(ReferenceEquals(original, animal.Health), "Hiding recreated individual health");
            animal.gameObject.SetActive(false); animal.gameObject.SetActive(true);
            Require(ReferenceEquals(original, animal.Health), "Re-enable reset same individual");
            animal.Brain.Request(AnimalState.Fleeing);
            Require(subject.PhotoState == AnimalState.Fleeing, "Photo action overrode fleeing");
            animal.ReceiveDamage(1000f, null);
            Require(!subject.IsPhotographable(), "Corpse photographable");
        }
        private static void CheckGroupPropagation()
        {
            using var f = new Fixture();
            AnimalAgent a = f.Animal("Leader", new Vector2(3f, 3f));
            AnimalAgent b = f.Animal("Member", new Vector2(5f, 3f));
            var group = new AnimalGroup(); group.Add(a); group.Add(b);
            a.Brain.Request(AnimalState.Fleeing);
            Require(b.CurrentState == AnimalState.Daily, "Group reacted before delay");
            group.Remove(a);
            group.Tick(.49f); Require(b.CurrentState == AnimalState.Daily, "Group reacted too early");
            group.Tick(.5f); Require(b.CurrentState == AnimalState.Fleeing || b.CurrentState == AnimalState.Aggressive, "Trigger removal cancelled propagation");
            Require(group.Leader == b, "Leader was not replaced");
            int version = b.ReactionVersion; group.Tick(1f); Require(b.ReactionVersion == version, "Propagation looped");
        }
        public static void CheckNaturalSpawnGroups()
        {
            using var f = new Fixture();
            var info = ScriptableObject.CreateInstance<AnimalSpawnInfo>();
            var random = UnityEngine.Random.state;
            try
            {
                info.Prefab = f.Animal("Spawn template", new Vector2(3f, 3f));
                info.IsSocial = true;
                Type spawner = typeof(AnimalSpawner);
                const BindingFlags privateStatic = BindingFlags.Static | BindingFlags.NonPublic;
                Type candidateType = spawner.GetNestedType("Candidate", BindingFlags.NonPublic);
                MethodInfo triangulate = spawner.GetMethod("Triangulate", privateStatic);
                MethodInfo spawn = spawner.GetMethod("SpawnCandidate", privateStatic);
                FieldInfo groupField = candidateType.GetField("Group");

                Paths64 Square(long min, long max) => new() { new Path64
                {
                    new Point64(min, min), new Point64(max, min), new Point64(max, max), new Point64(min, max)
                } };
                object Candidate(long location)
                {
                    object candidate = Activator.CreateInstance(candidateType, true);
                    Set(candidate, "Info", info);
                    Set(candidate, "Region", Square(location, location + 10000));
                    Require((bool)triangulate.Invoke(null, new[] { candidate }), "Spawn test region did not triangulate");
                    Set(candidate, "Region", Square(location - 30000, location + 40000));
                    return candidate;
                }
                void Roll(object candidate, float inner = 0f) =>
                    spawn.Invoke(null, new object[] { candidate, f.Map, Vector2.zero, inner, 100f });

                UnityEngine.Random.InitState(122);
                object social = Candidate(120000);
                Roll(social);
                var group = (AnimalGroup)groupField.GetValue(social);
                Require(group?.Members.Count == 3, "First winning roll should spawn three members");
                for (int i = 0; i < 3; i++)
                    for (int j = i + 1; j < 3; j++)
                    {
                        AnimalAgent a = group.Members[i], b = group.Members[j];
                        float distance = Vector2.Distance(a.Motor.CurrentMapPosition, b.Motor.CurrentMapPosition);
                        Require(distance > a.Config.BodyRadiusMeters * 2f, "Spawned group members overlap");
                    }
                Roll(social);
                Require(group.Members.Count == 4, "Later winning roll should add one to the same group");

                object blocked = Candidate(230000);
                Roll(blocked, 90f);
                Require(groupField.GetValue(blocked) == null, "Rejected spawn should leave no group");
                Roll(blocked);
                Require(((AnimalGroup)groupField.GetValue(blocked))?.Members.Count == 1,
                    "A failed first placement should still consume the three-animal roll");
            }
            finally
            {
                UnityEngine.Random.state = random;
                Object.DestroyImmediate(info);
            }
        }
        private static void CheckFeedingAndCapacity()
        {
            using var f = new Fixture();
            var prey = f.Animal("Corpse", new Vector2(5f, 5f));
            prey.ReceiveDamage(1000f, null);
            var eater = f.Animal("Eater", new Vector2(5.4f, 5f));
            Set(eater.Config, "preySpecies", new List<AnimalSpeciesConfig> { prey.Config });
            var action = new HuntAction(prey);
            action.Enter(eater.Context);
            float before = prey.Health.CorpseRemaining;
            action.Tick(eater.Context, 10f);
            Near(prey.Health.CorpseRemaining, before - eater.Config.AttackDamage * .5f, "Eating was not continuous/proportional");
            action.Exit(eater.Context);
            Near(eater.Runtime.FeedCooldownUntil, eater.Runtime.Time + 150f, "Partial feeding cooldown");
            var members = new List<AnimalAgent>();
            for (int i = 0; i < 6; i++) members.Add(f.Animal("Eater " + i, new Vector2(8f + i, 6f)));
            for (int i = 0; i < 5; i++) Require(prey.Health.Reserve(members[i]), "Valid feeding slot rejected");
            Require(!prey.Health.Reserve(members[5]), "Sixth eater accepted");
            prey.Health.Release(members[0]); Require(prey.Health.Reserve(members[5]), "Feeding slot not released");
        }
        private static void CheckEscapeDirection()
        {
            using var f = new Fixture();
            var animal = f.Animal("Prey", new Vector2(5f, 5f));
            var east = f.New("East threat", f.Map.MapPositionToWorld(new Vector2(6f, 5f)));
            var north = f.New("North threat", f.Map.MapPositionToWorld(new Vector2(5f, 6f)));
            animal.Perception.Remember(east.transform); animal.Perception.Remember(north.transform);
            Vector2 direction = animal.Perception.EscapeDirection();
            Require(direction.x < -.5f && direction.y < -.5f, "Escape did not bisect largest empty sector");
        }
        public static void CheckEscapeSteering()
        {
            using var f = new Fixture();
            var animal = f.Animal("Escaping animal", new Vector2(10f, 10f));
            var threat = f.New("Escape threat", Vector3.zero).transform;
            Set(animal.Config, "fleeSpeedMetersPerSecond", 1f);
            animal.Perception.Remember(threat);
            var action = new RunAwayAction();
            const float dt = .04f;
            FieldInfo desiredFacing = typeof(AnimalMotor).GetField("desiredFacingMapDirection", Flags);
            Func<float, float, bool> allow = (_, angle) => angle > 10f;
            animal.Motor.SegmentFilter = (start, end) =>
            {
                Vector2 travel = end - start;
                return allow(travel.magnitude, Vector2.SignedAngle(Vector2.right, travel));
            };

            float ExpectedTravel(float angle)
            {
                float radians = angle * Mathf.Deg2Rad;
                var heading = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
                return dt * (.6f + .4f * Vector2.Dot(animal.transform.up, f.Map.MapDirectionToWorldDirection(heading)));
            }

            void Step(float expectedAngle, bool flee = true)
            {
                Vector2 start = animal.Motor.CurrentMapPosition;
                threat.position = f.Map.MapPositionToWorld(start - Vector2.right);
                if (flee) action.Tick(animal.Context, dt);
                else animal.Motor.SetTarget(start + Vector2.right, 1f);
                animal.Motor.Tick(dt);
                // The avoidance decision remains separate from the arc the motor can travel this frame.
                Vector2 heading = (Vector2)desiredFacing.GetValue(animal.Motor);
                Near(Vector2.SignedAngle(Vector2.right, heading), expectedAngle, "Escape steering chose the wrong heading");
            }

            Step(30f);
            allow = (distance, angle) => Mathf.Abs(angle) > 10f || distance < .06f;
            for (int i = 0; i < 5; i++) Step(30f);

            allow = (_, _) => true;
            Step(30f);
            Step(30f);
            allow = (distance, angle) => Mathf.Abs(angle) > 10f || distance < .06f;
            Step(30f);
            allow = (_, _) => true;
            for (int i = 0; i < 3; i++) Step(30f);
            float straightStep = ExpectedTravel(0f);
            allow = (distance, angle) => Mathf.Abs(angle) > 10f || Mathf.Abs(distance - straightStep) > .002f;
            Step(30f);
            allow = (_, _) => true;
            Step(0f);

            allow = (_, angle) => angle > 10f;
            Step(30f);
            allow = (_, angle) => angle > 45f || angle < -20f;
            Step(60f);
            allow = (_, angle) => angle < -20f;
            Step(-30f);
            allow = (_, _) => true;
            Step(0f, flee: false);
        }
        private static void CheckActionsAndPause()
        {
            using var f = new Fixture();
            var animal = f.Animal("Action lifecycle", new Vector2(3f, 3f));
            var action = new TrackingAction();
            Require(animal.Brain.StartAction(action), "Cannot start runtime action");
            animal.Brain.Request(AnimalState.Curious);
            Require(action.Exits == 1, "Interrupt did not clean up exactly once");
            float time = f.Simulation.Time;
            f.Simulation.Tick(0f); Near(f.Simulation.Time, time, "Pause advanced simulation clock");
            var configAction = ScriptableObject.CreateInstance<BasicAnimalActionDefinition>();
            try { Require(!ReferenceEquals(configAction.CreateRuntime(), configAction.CreateRuntime()), "Shared action runtime"); }
            finally { Object.DestroyImmediate(configAction); }
        }
        private static void CheckGroundTurnSpeed()
        {
            using var f = new Fixture();
            var origin = new Vector2(16f, 16f);
            const float speed = 4f, stepTime = .05f;
            AnimalAgent wolf = f.Animal("Turn speed wolf", origin, typeof(WolfBehaviour));
            AnimalMotor motor = wolf.Motor;
            Set(wolf.Config, "turnSpeedDegreesPerSecond", 210f);

            void ResetFacing()
            {
                motor.ClearMovementOverrides();
                wolf.transform.rotation = Quaternion.identity;
                motor.Initialize(f.Map, wolf.Config);
                Require(motor.TeleportToMapPosition(origin), "Could not reset the turn-speed fixture");
            }

            void StepTowards(Vector2 direction, float expectedSpeed)
            {
                Require(motor.SetTarget(origin + direction * 12f, speed), "Could not set the turn-speed target");
                motor.Tick(stepTime);
                Near(motor.CurrentSpeedMetersPerSecond, expectedSpeed, "Turn speed did not match the facing change");
                Near(Vector2.Distance(origin, motor.CurrentMapPosition), expectedSpeed * stepTime, "Turn speed did not change distance traveled");
            }

            void CheckTravelTangent(Vector2 start, Vector2 before)
            {
                Vector2 travel = motor.CurrentMapPosition - start;
                Vector2 after = motor.FacingMapDirection;
                Require(travel.sqrMagnitude > .000001f, "The animal stopped on a clear turn");
                Near(Vector2.Dot(travel.normalized, (before + after).normalized), 1f,
                    "Displacement did not follow the arc between the old and new headings");
            }

            void CheckFacingTurn(float targetAngle, float degreesPerSecond)
            {
                motor.FaceMapDirection(Quaternion.Euler(0f, 0f, targetAngle) * Vector2.up);
                float before = wolf.transform.eulerAngles.z;
                int steps = Mathf.CeilToInt(Mathf.Abs(Mathf.DeltaAngle(before, targetAngle)) / (degreesPerSecond * stepTime));
                for (int i = 0; i < steps; i++)
                {
                    float expected = Mathf.MoveTowardsAngle(before, targetAngle, degreesPerSecond * stepTime);
                    motor.Tick(stepTime);
                    before = wolf.transform.eulerAngles.z;
                    Near(Mathf.DeltaAngle(before, expected), 0f, "Facing turn used the wrong angular speed");
                }
                Near(Mathf.DeltaAngle(before, targetAngle), 0f, "Facing turn fell short of the target");
            }

            ResetFacing();
            CheckFacingTurn(45f, 210f);
            var wolfConfig = AssetDatabase.LoadAssetAtPath<AnimalSpeciesConfig>("Assets/Data/Animals/Behaviour/WolfConfig.asset");
            Require(wolfConfig != null && Mathf.Approximately(wolfConfig.ShallowTurnSpeedMultiplier, .5f),
                "The Wolf must use half speed for shallow turns");
            Set(wolf.Config, "shallowTurnSpeedMultiplier", wolfConfig.ShallowTurnSpeedMultiplier);
            foreach (int direction in new[] { -1, 1 })
            {
                ResetFacing();
                CheckFacingTurn(45f * direction, 105f);
                ResetFacing();
                CheckFacingTurn(90f * direction, 210f);
                CheckFacingTurn(120f * direction, 105f);
            }

            ResetFacing();
            StepTowards(Vector2.up, speed);
            ResetFacing();
            StepTowards(Vector2.right, speed * .6f);
            CheckTravelTangent(origin, Vector2.up);
            Require(motor.CurrentMapPosition.y > origin.y, "A right turn jumped directly sideways");
            ResetFacing();
            StepTowards(Vector2.down, speed * .2f);
            CheckTravelTangent(origin, Vector2.up);
            Require(motor.CurrentMapPosition.y > origin.y, "A U-turn immediately moved backwards");
            for (int i = 0; i < 20; i++)
            {
                float previous = motor.CurrentSpeedMetersPerSecond;
                Vector2 start = motor.CurrentMapPosition;
                Vector2 before = motor.FacingMapDirection;
                motor.Tick(stepTime);
                Require(motor.CurrentSpeedMetersPerSecond >= previous - .001f, "Speed dropped while the wolf straightened out");
                CheckTravelTangent(start, before);
            }
            Near(motor.CurrentSpeedMetersPerSecond, speed, "Ground turn did not restore full speed");

            ResetFacing();
            Vector2 nearby = origin + Vector2.right * .35f;
            Require(motor.SetTarget(nearby, 16f), "Could not set a nearby high-speed turn target");
            for (int i = 0; i < 100 && !motor.HasArrived; i++) motor.Tick(stepTime);
            Require(motor.HasArrived && Vector2.Distance(motor.CurrentMapPosition, nearby) <= wolf.Config.ArrivalDistanceMeters,
                "The wolf circled a target inside its normal turning radius");

            ResetFacing();
            motor.LockFacing(Vector2.up);
            StepTowards(Vector2.down, speed);
            Near(Vector2.Dot(motor.FacingMapDirection, Vector2.up), 1f, "Retreat changed the locked facing");

            ResetFacing();
            motor.SegmentFilter = (start, end) => Mathf.Abs(end.x - start.x) > .8f * Mathf.Abs(end.y - start.y);
            Require(motor.SetTarget(origin + Vector2.up * 12f, speed), "Could not set the avoidance target");
            motor.Tick(stepTime);
            Near(Vector2.Distance(origin, motor.CurrentMapPosition), 0f, "The turn crossed a blocked section of its arc");
            Near(Vector2.Angle(Vector2.up, motor.FacingMapDirection), 210f * stepTime, "The animal did not steer around the blocked section");
            for (int i = 0; i < 8 && motor.CurrentSpeedMetersPerSecond == 0f; i++) motor.Tick(stepTime);
            Require(motor.CurrentSpeedMetersPerSecond > 0f, "The animal did not resume movement on a clear tangent");

            ResetFacing();
            Require(motor.SetAerialTarget(origin + Vector2.down * 12f, speed), "Could not set the flight target");
            motor.Tick(stepTime);
            Near(motor.CurrentSpeedMetersPerSecond, speed, "Ground turn slowdown also affected flying");
            CheckTravelTangent(origin, Vector2.up);
        }

        private static void CheckAerialAndPlayerExclusion()
        {
            using var f = new Fixture();
            AnimalAgent animal = f.Animal("Flying actor", new Vector2(5f, 5f));
            GameObject rock = f.New("Ground rock", f.Map.MapPositionToWorld(new Vector2(6f, 5f)));
            WorldInteraction obstacle = rock.AddComponent<WorldInteraction>();
            obstacle.ColliderType = ColliderType.Custom;
            obstacle.ColliderShape = WorldInteractionColliderShape.Circle;
            obstacle.ColliderRadius = .1f;
            Require(!animal.Motor.CanOccupyMapPosition(new Vector2(6f, 5f)), "Ground obstacle ignored by walking");
            Require(animal.Motor.CanOccupyMapPosition(new Vector2(6f, 5f), true), "Flight failed to ignore ground props");
            AnimalAgent other = f.Animal("Other actor", new Vector2(8f, 5f));
            Require(!animal.Motor.CanOccupyMapPosition(other.Motor.CurrentMapPosition, true), "Flight ignored actor separation");
            var player = f.New("Player with separate terrain evaluator", f.Map.MapPositionToWorld(new Vector2(12f, 5f))).AddComponent<RobotMover>();
            var evaluator = f.New("Separate evaluator", Vector3.zero).AddComponent<HeightMapTraversalEvaluator>();
            evaluator.Initialize(f.Map); player.SetTraversalEvaluator(evaluator);
            if (player.GetComponent<PlayerWorldBody>() == null) player.gameObject.AddComponent<PlayerWorldBody>();
            Require(evaluator.CollisionQueryIgnore == player.transform, "Evaluator excludes its own host instead of robot root");
            var plan = new InteractionPushPlan();
            plan.Begin(f.Map, f.Scene, player.transform, null);
            Vector2 start = new Vector2(12f, 5f);
            plan.Add(InteractionShape.Circle(start, .75f), InteractionShape.Circle(start + Vector2.right * .2f, .75f), true);
            Require(plan.Evaluate(), "Player's own indexed body blocked a clear move");
            GameObject artwork = f.New("Robot artwork", Vector3.zero);
            artwork.transform.SetParent(player.transform, false);
            SpriteRenderer renderer = artwork.AddComponent<SpriteRenderer>();
            MethodInfo capture = typeof(AnimalGame.Demos.CheckpointRefit.RefitPlayerPreview).GetMethod("ShouldCapture", BindingFlags.NonPublic | BindingFlags.Static);
            Require((bool)capture.Invoke(null, new object[] { renderer }), "Player's indexed body excluded robot artwork from refit preview");
            artwork.AddComponent<WorldInteraction>();
            Require(!(bool)capture.Invoke(null, new object[] { renderer }), "Refit preview included a nested world prop");
        }
        private static void CheckSpeciesAdapters()
        {
            using var f = new Fixture();
            AnimalAgent muskrat = f.Animal("Muskrat adapter", new Vector2(4f, 4f), typeof(MuskratBehaviour));
            AnimalAgent bird = f.Animal("Woodpecker adapter", new Vector2(10f, 10f), typeof(PileatedWoodpeckerBehaviour));
            Require(muskrat.GetComponent<MuskratBehaviour>().CreateEscapeAction() is DiveEscapeAction, "Muskrat lost dive escape adapter");
            Require(bird.GetComponent<PileatedWoodpeckerBehaviour>().CreateEscapeAction() is BirdFleeAction, "Woodpecker lost aerial escape");
            AnimalHealth identity = muskrat.Health;
            muskrat.Brain.Request(AnimalState.Fleeing);
            muskrat.BeginHiding(); muskrat.CompleteHiding();
            Require(ReferenceEquals(identity, muskrat.Health) && muskrat.CurrentState == AnimalState.Daily, "Special species failed hide/return lifecycle");
            bird.Brain.Request(AnimalState.Fleeing); bird.BeginHiding(); bird.CompleteHiding();
            Require(bird.CurrentState == AnimalState.Fleeing, "Bird must not re-enter tree hiding");
        }
        public static void CheckViewLifecycle()
        {
            using var f = new Fixture();
            var player = f.New("Lifecycle player", f.Map.MapPositionToWorld(new Vector2(2f, 2f))).AddComponent<RobotMover>();
            Camera camera = f.New("Lifecycle camera", new Vector3(0f, 0f, -10f)).AddComponent<Camera>();
            camera.orthographic = true; camera.orthographicSize = .25f; camera.aspect = 1f;
            Set(f.Simulation.World, "<Player>k__BackingField", player);
            Set(f.Simulation.World, "<Camera>k__BackingField", camera);
            f.Simulation.World.ConfigureView(f.Map, 2f);
            var animal = f.Animal("Distant animal", new Vector2(20f, 20f));
            Require(f.Simulation.World.IsBeyondView(animal), "Five view radii distance threshold");
            animal.ReceiveDamage(1000f, null);
            f.Simulation.Tick(.01f);
            Require(animal.Runtime.Removed, "Distant corpse remained outside five view radii");

            var dormant = f.Animal("Dormant wildlife", new Vector2(24f, 20f), waitForPlayerInRange: true);
            f.Simulation.Tick(.01f);
            Require(!dormant.IsInitialized, "Distant scene wildlife initialized before the player arrived");
            player.transform.position = f.Map.MapPositionToWorld(new Vector2(23f, 20f));
            f.Simulation.Tick(.01f);
            Require(dormant.IsInitialized && !dormant.Runtime.Removed, "Nearby scene wildlife failed to activate");
            player.transform.position = f.Map.MapPositionToWorld(new Vector2(2f, 2f));
            f.Simulation.Tick(.01f);
            Require(dormant.Runtime.Removed, "Activated wildlife skipped the normal distance culling");
        }
        private sealed class TrackingAction : AnimalAction
        {
            public int Exits;
            public override AnimalActionStatus Tick(AnimalContext c, float dt) => AnimalActionStatus.Running;
            public override void Exit(AnimalContext c) { Exits++; base.Exit(c); }
        }
        private sealed class Fixture : IDisposable
        {
            public readonly Scene Scene = EditorSceneManager.NewPreviewScene();
            public readonly MapTestSceneController Map;
            public readonly AnimalSimulation Simulation;
            private readonly Texture2D texture;
            private readonly TiledMapTestFixture tile;
            private readonly List<Object> assets = new();
            public Fixture()
            {
                Map = New("Flat map", Vector3.zero).AddComponent<MapTestSceneController>();
                Map.enabled = false;
                texture = new Texture2D(2, 2); texture.SetPixels(new[] { Color.gray, Color.gray, Color.gray, Color.gray }); texture.Apply();
                tile = new TiledMapTestFixture(Map, texture, 32f, .25f);
                Simulation = AnimalSimulation.ForScene(Scene);
            }
            public GameObject New(string name, Vector3 position)
            { var go = new GameObject(name); SceneManager.MoveGameObjectToScene(go, Scene); go.transform.position = position; return go; }
            public AnimalAgent Animal(string name, Vector2 position, Type speciesBehaviour = null,
                bool waitForPlayerInRange = false)
            {
                var config = ScriptableObject.CreateInstance<AnimalSpeciesConfig>(); assets.Add(config);
                Set(config, "initialHealthRange", new Vector2(100f, 100f));
                Set(config, "baseDetectionChancePerCheck", 0f);
                Set(config, "baseFleeChancePerCheck", 0f);
                Set(config, "dailyBehaviours", new List<AnimalDailyBehaviourSettings> { new AnimalDailyBehaviourSettings(AnimalDailyBehaviourKind.Idle, 1f, 1f, 1f) });
                var go = New(name, Map.MapPositionToWorld(position));
                if (speciesBehaviour != null) go.AddComponent(speciesBehaviour);
                var agent = go.AddComponent<AnimalAgent>();
                agent.ConfigureEditorDefaults(config, null, null);
                Set(go.GetComponent<HeightMapPlacedObject>(), "map", Map);
                if (waitForPlayerInRange)
                {
                    Set(agent, "waitForPlayerInRange", true);
                    Set(agent, "<Simulation>k__BackingField", Simulation);
                    Simulation.Register(agent);
                }
                else Require(agent.TryInitialize(), "Fixture animal did not initialize");
                return agent;
            }
            public void Dispose()
            {
                tile.Dispose(); EditorSceneManager.ClosePreviewScene(Scene);
                foreach (Object asset in assets) Object.DestroyImmediate(asset);
                Object.DestroyImmediate(texture); WorldInteractionQuery.InvalidateSpatialIndex();
            }
        }
        private static void Set(object instance, string field, object value)
        {
            FieldInfo info = instance.GetType().GetField(field, Flags);
            if (info == null) throw new Exception("Missing test field: " + field);
            info.SetValue(instance, value);
        }
        private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
        private static void Near(float actual, float expected, string message) { Require(Mathf.Abs(actual - expected) < .002f, message + ": " + actual + " != " + expected); }
    }
}
