using AnimalGame.Animals;
using AnimalGame.RobotMap;
using AnimalGame.Tutorial;
using AnimalGame.World;
using Capstone.Audio;
using UnityEngine;
using GameHud = AnimalGame.MainUI.MainUI;

namespace AnimalGame.MapTest
{
    [DefaultExecutionOrder(1090)]
    [DisallowMultipleComponent]
    internal sealed class OpeningFerretGuide : MonoBehaviour
    {
        private enum GuideMotion { FollowingRoute, ReturningToView, RejoiningRoute }

        private const float FollowRadius = .85f;
        private const float LostSightRadius = .96f;
        private const float ReenteredSightRadius = .68f;
        private const float EntryPaddingRadius = .08f;
        private const float SpeedRelativeToPlayer = 1.10f;
        private const float FadeSeconds = .4f;
        private const float CaseTriggerDelay = 7f;
        private static readonly float[] EntryAngles = { 0f, -30f, 30f, -60f, 60f, -90f, 90f, -120f, 120f, -150f, 150f, 180f };
        private static readonly float[] DetourAngles = { -45f, 45f, -90f, 90f, -120f, 120f };
        private static readonly int SeedProperty = Shader.PropertyToID("_Seed");
        private static readonly int RevealProperty = Shader.PropertyToID("_RevealProgress");
        private static readonly int AnimationPhaseProperty = Shader.PropertyToID("_AnimationPhase");
        private static readonly int ShapePhaseProperty = Shader.PropertyToID("_ShapePhase");

        private HeightMapPlayerSceneBootstrap bootstrap;
        private GameHud hud;
        private WildlifeObservationPost post;
        private FieldSampleCase triggerCase;
        private SpriteRenderer unknownAppearance;
        private Sprite waypointSprite;
        private AnimalAgent ferretPrefab;
        private SpriteRenderer guide;
        private MaterialPropertyBlock unknownProperties;
        private TutorialWaypointIndicator waypoint;
        private FerretGuideAudio guideAudio;
        private Vector2 lineSouth, line, outward, previousPlayerPosition;
        private Vector2 guidePosition;
        private Vector2[] route;
        private int captureWaypoint, nextWaypoint;
        private GuideMotion motion;
        private (Vector2 RouteEntry, int Waypoint)? pendingSpawn;
        private Vector2 routeResumePosition;
        private float visualTime, fadeTime;
        private float caseTriggerRemaining;
        private bool checkSavedPosition = true;
        private bool photographed;

        internal void Bind(HeightMapPlayerSceneBootstrap scene, GameHud gameHud, WildlifeObservationPost observationPost,
            Vector2 south, Vector2 north, FieldSampleCase caseTrigger, Vector2[] path, int captureIndex,
            SpriteRenderer appearance, Sprite arrow)
        {
            bootstrap = scene;
            hud = gameHud;
            post = observationPost;
            triggerCase = caseTrigger;
            triggerCase.Interacted += ScheduleCaseTrigger;
            unknownAppearance = appearance;
            waypointSprite = arrow;
            ferretPrefab = AnimalInfoLibrary.Active.BySpecies[AnimalSpecies.BlackFootedFerret].spawnInfo.Prefab;
            lineSouth = scene.map.MapPositionToWorld(south);
            line = (Vector2)scene.map.MapPositionToWorld(north) - lineSouth;
            outward = new Vector2(line.y, -line.x);
            route = new Vector2[path.Length];
            for (int i = 0; i < route.Length; i++) route[i] = scene.map.MapPositionToWorld(path[i]);
            captureWaypoint = captureIndex;
            previousPlayerPosition = scene.robot.MapPosition;
        }

        private void ScheduleCaseTrigger()
        {
            if (guide == null && caseTriggerRemaining <= 0f) caseTriggerRemaining = CaseTriggerDelay;
        }

        private void LateUpdate()
        {
            Vector2 playerPosition = bootstrap.robot.MapPosition;
            Vector2 previous = previousPlayerPosition;
            previousPlayerPosition = playerPosition;
            bool gameplay = hud.CanPresentRuinName && !HeightMapPlayerSceneBootstrap.StationPlugOwnsInput
                && bootstrap.robot.TowerCollisionRoot == null;

            if (guide != null)
            {
                guideAudio.Tick(guide.transform.position, gameplay ? Time.deltaTime : 0f);
                if (gameplay) AdvanceGuide(playerPosition, Time.deltaTime);
                return;
            }

            if (!gameplay || bootstrap.robot.MovementMode != RobotMovementMode.Driven
                || bootstrap.robot.IgnoreCollisionAndTerrain) return;

            if (pendingSpawn is { } entrance)
            {
                SpawnGuide(entrance.RouteEntry, entrance.Waypoint);
                return;
            }

            if (checkSavedPosition)
            {
                checkSavedPosition = false;
                if (post.HasScriptedPhoto)
                {
                    enabled = false;
                    return;
                }

                // A player who leaves partway through may reload on the route, already past the line.
                if (Vector2.Dot(outward, playerPosition - lineSouth) > 0f && TryResumeRoute(playerPosition))
                    return;
            }

            // Case browsing and carrying block gameplay. Count the delay once the robot is free again.
            if (caseTriggerRemaining > 0f)
            {
                caseTriggerRemaining -= Time.deltaTime;
                if (caseTriggerRemaining <= 0f)
                {
                    SpawnGuide(route[0], 0);
                    return;
                }
            }

            float before = Vector2.Dot(outward, previous - lineSouth);
            float after = Vector2.Dot(outward, playerPosition - lineSouth);
            if (before > 0f || after <= 0f) return;
            Vector2 crossing = Vector2.Lerp(previous, playerPosition, -before / (after - before));
            float along = Vector2.Dot(line, crossing - lineSouth);
            if (along >= 0f && along <= line.sqrMagnitude)
                SpawnGuide(route[0], 0);
        }

        private bool TryResumeRoute(Vector2 playerPosition)
        {
            Vector2 closest = default;
            float followDistance = ViewRadius(out _, out _) * FollowRadius;
            float closestDistance = followDistance * followDistance;
            int next = 0;
            for (int i = 1; i <= captureWaypoint; i++)
            {
                Vector2 segment = route[i] - route[i - 1];
                float fraction = Mathf.Clamp01(Vector2.Dot(playerPosition - route[i - 1], segment) / segment.sqrMagnitude);
                Vector2 point = route[i - 1] + segment * fraction;
                float distance = (point - playerPosition).sqrMagnitude;
                if (distance >= closestDistance) continue;
                closestDistance = distance;
                closest = point;
                next = i;
            }

            if (next == 0) return false;
            SpawnGuide(closest, next);
            return true;
        }

        private void SpawnGuide(Vector2 routeEntry, int firstWaypoint)
        {
            var sprite = unknownAppearance.sprite;
            float fieldSize = bootstrap.map.MapMetersToWorldDistance(Vector2.up, 2.6f);
            float scale = fieldSize / sprite.bounds.size.y;
            if (!TryGetEntrance(routeEntry, firstWaypoint, sprite.bounds.extents.magnitude * scale, out Vector2 entrance))
            {
                pendingSpawn = (routeEntry, firstWaypoint);
                return;
            }

            var actor = new GameObject("Black-footed Ferret (Tutorial)");
            actor.transform.SetParent(transform, false);
            guide = actor.AddComponent<SpriteRenderer>();
            guide.sprite = sprite;
            guide.sharedMaterial = unknownAppearance.sharedMaterial;
            guide.sortingLayerID = unknownAppearance.sortingLayerID;
            guide.sortingOrder = 1160;
            actor.transform.localScale = Vector3.one * scale;
            unknownProperties = new MaterialPropertyBlock();
            unknownProperties.SetFloat(SeedProperty, 9.81f);
            unknownProperties.SetFloat(RevealProperty, 0f);
            waypoint = gameObject.AddComponent<TutorialWaypointIndicator>();
            waypoint.Configure(bootstrap, waypointSprite);
            waypoint.SetPhotoModeVisible(true);
            guideAudio = new FerretGuideAudio(ferretPrefab.GetComponent<AnimalSoundEmitter>());

            pendingSpawn = null;
            guidePosition = entrance;
            routeResumePosition = routeEntry;
            nextWaypoint = firstWaypoint;
            motion = GuideMotion.ReturningToView;
            PresentGuide(0f);
            guideAudio.Tick(guide.transform.position, Time.deltaTime);
        }

        private bool TryGetEntrance(Vector2 routeEntry, int firstWaypoint, float spriteRadius, out Vector2 entrance)
        {
            Camera camera = bootstrap.mapCamera;
            float viewRadius = ViewRadius(out Vector2 screenCenter, out _);
            float depth = camera.WorldToScreenPoint(bootstrap.robot.transform.position).z;
            Vector2 viewCenter = camera.ScreenToWorldPoint(new Vector3(screenCenter.x, screenCenter.y, depth));
            Vector2 towardRoute = routeEntry - viewCenter;
            if (towardRoute.sqrMagnitude < .000001f)
            {
                int segmentEnd = Mathf.Max(1, firstWaypoint);
                towardRoute = route[segmentEnd] - route[segmentEnd - 1];
            }

            Vector2 offset = towardRoute.normalized * (viewRadius * (1f + EntryPaddingRadius) + spriteRadius);
            foreach (float angle in EntryAngles)
            {
                entrance = viewCenter + (Vector2)(Quaternion.Euler(0f, 0f, angle) * (Vector3)offset);
                if (!BlocksGuide(entrance, routeEntry)) return true;
            }
            entrance = default;
            return false;
        }

        private float ViewRadius(out Vector2 screenCenter, out float screenRadius)
        {
            Camera camera = bootstrap.mapCamera;
            if (!hud.TryGetRingScreenGeometry(out screenCenter, out screenRadius))
            {
                screenCenter = camera.pixelRect.center;
                screenRadius = camera.pixelHeight * .5f;
            }
            return 2f * camera.orthographicSize * screenRadius / camera.pixelHeight;
        }

        private void AdvanceGuide(Vector2 playerPosition, float deltaTime)
        {
            if (nextWaypoint < route.Length)
            {
                float viewRadius = ViewRadius(out Vector2 center, out float screenRadius);
                Vector2 projected = bootstrap.mapCamera.WorldToScreenPoint(guide.transform.position);
                float viewDistance = Vector2.Distance(projected, center) / screenRadius;
                float travel = bootstrap.robot.UnloadedCruiseSpeed(false) * SpeedRelativeToPlayer * deltaTime;
                MoveGuide(playerPosition, viewDistance, viewRadius * FollowRadius, travel);
            }

            if (!photographed && nextWaypoint > captureWaypoint)
                photographed = post.TryCaptureScriptedPhoto(AnimalSpecies.BlackFootedFerret);

            if (nextWaypoint == route.Length) fadeTime += deltaTime;
            PresentGuide(deltaTime);
            if (fadeTime < FadeSeconds) return;

            StopGuide();
            enabled = false;
        }

        private void MoveGuide(Vector2 playerPosition, float viewDistance, float followDistance, float travel)
        {
            if (motion != GuideMotion.ReturningToView && viewDistance >= LostSightRadius)
            {
                if (motion == GuideMotion.FollowingRoute) routeResumePosition = guidePosition;
                motion = GuideMotion.ReturningToView;
            }

            if (motion == GuideMotion.ReturningToView)
            {
                if (viewDistance <= ReenteredSightRadius) motion = GuideMotion.RejoiningRoute;
                else Approach(playerPosition, travel);
                return;
            }

            float remainingLead = followDistance - Vector2.Distance(guidePosition, playerPosition);
            float distance = Mathf.Min(travel, Mathf.Max(0f, remainingLead));
            if (motion == GuideMotion.RejoiningRoute)
            {
                Approach(routeResumePosition, distance);
                if (guidePosition == routeResumePosition) motion = GuideMotion.FollowingRoute;
                return;
            }

            AdvanceAlongRoute(distance, photographed ? route.Length - 1 : captureWaypoint);
        }

        private void AdvanceAlongRoute(float distance, int lastWaypoint)
        {
            while (nextWaypoint <= lastWaypoint)
            {
                Vector2 target = route[nextWaypoint];
                float length = Vector2.Distance(guidePosition, target);
                if (!TryMoveGuide(Vector2.MoveTowards(guidePosition, target, distance)) || length > distance) return;
                nextWaypoint++;
                distance -= length;
            }
        }

        private void Approach(Vector2 target, float distance)
        {
            Vector2 step = Vector2.MoveTowards(guidePosition, target, distance) - guidePosition;
            if (TryMoveGuide(guidePosition + step)) return;
            foreach (float angle in DetourAngles)
                if (TryMoveGuide(guidePosition + (Vector2)(Quaternion.Euler(0f, 0f, angle) * (Vector3)step))) return;
        }

        private bool TryMoveGuide(Vector2 target)
        {
            if (BlocksGuide(guidePosition, target)) return false;
            guidePosition = target;
            return true;
        }

        private bool BlocksGuide(Vector2 start, Vector2 end)
        {
            var map = bootstrap.map;
            return AnimalIndoorArea.Blocks(InteractionShape.Capsule(InteractionShape.ToQuery(start, map),
                InteractionShape.ToQuery(end, map), ferretPrefab.Config.BodyRadiusMeters), map, gameObject.scene);
        }

        private void PresentGuide(float deltaTime)
        {
            guide.transform.position = new Vector3(guidePosition.x, guidePosition.y, bootstrap.robot.transform.position.z);
            visualTime += deltaTime;
            unknownProperties.SetFloat(AnimationPhaseProperty, visualTime);
            unknownProperties.SetFloat(ShapePhaseProperty, visualTime * 2.2f);
            guide.SetPropertyBlock(unknownProperties);
            Color color = unknownAppearance.color;
            color.a *= 1f - Mathf.Clamp01(fadeTime / FadeSeconds);
            guide.color = color;
            if (photographed)
                waypoint.ClearTarget();
            else if (bootstrap.map.TrySampleWorldPosition(guidePosition, out Vector2 meters, out _))
                waypoint.SetTarget(meters, restartBounceOnMove: false);
        }

        private void StopGuide()
        {
            if (guide == null) return;
            guideAudio.Dispose();
            waypoint.ClearTarget();
            Destroy(waypoint);
            Destroy(guide.gameObject);
            guide = null;
        }

        internal void ResetAfterLoad()
        {
            StopGuide();
            previousPlayerPosition = bootstrap.robot.MapPosition;
            caseTriggerRemaining = visualTime = fadeTime = 0f;
            pendingSpawn = null;
            checkSavedPosition = true;
            photographed = false;
            enabled = true;
        }

        private void OnEnable()
        {
            if (triggerCase != null) triggerCase.Interacted += ScheduleCaseTrigger;
        }

        private void OnDisable()
        {
            if (triggerCase != null) triggerCase.Interacted -= ScheduleCaseTrigger;
            StopGuide();
        }
    }
}
