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
        private const float FollowRadius = .9f;
        private const float FadeSeconds = .4f;

        private HeightMapPlayerSceneBootstrap bootstrap;
        private GameHud hud;
        private WildlifeObservationPost post;
        private Sprite ferretSprite;
        private Sprite waypointSprite;
        private SpriteRenderer guide;
        private TutorialWaypointIndicator waypoint;
        private FerretGuideAudio guideAudio;
        private Vector2 lineSouth, line, outward, previousPlayerPosition;
        private Vector2 guidePosition;
        private Vector2[] route;
        private int captureWaypoint, nextWaypoint;
        private float bodyLength, gaitTime, fadeTime;
        private bool checkSavedPosition = true;
        private bool photographed;

        internal void Bind(HeightMapPlayerSceneBootstrap scene, GameHud gameHud, WildlifeObservationPost observationPost,
            Vector2 south, Vector2 north, Vector2[] path, int captureIndex, Sprite appearance, Sprite arrow)
        {
            bootstrap = scene;
            hud = gameHud;
            post = observationPost;
            ferretSprite = appearance;
            waypointSprite = arrow;
            lineSouth = scene.map.MapPositionToWorld(south);
            line = (Vector2)scene.map.MapPositionToWorld(north) - lineSouth;
            outward = new Vector2(line.y, -line.x);
            route = new Vector2[path.Length];
            for (int i = 0; i < route.Length; i++) route[i] = scene.map.MapPositionToWorld(path[i]);
            captureWaypoint = captureIndex;
            previousPlayerPosition = scene.robot.MapPosition;
            bodyLength = scene.map.MapMetersToWorldDistance(Vector2.up, 2.6f);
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

            float before = Vector2.Dot(outward, previous - lineSouth);
            float after = Vector2.Dot(outward, playerPosition - lineSouth);
            if (before > 0f || after <= 0f) return;
            Vector2 crossing = Vector2.Lerp(previous, playerPosition, -before / (after - before));
            float along = Vector2.Dot(line, crossing - lineSouth);
            if (along >= 0f && along <= line.sqrMagnitude)
                SpawnGuide(crossing, 0);
        }

        private bool TryResumeRoute(Vector2 playerPosition)
        {
            Vector2 closest = default;
            float closestDistance = FollowDistance() * FollowDistance();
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

        private void SpawnGuide(Vector2 start, int firstWaypoint)
        {
            var actor = new GameObject("Black-footed Ferret (Tutorial)");
            actor.transform.SetParent(transform, false);
            guide = actor.AddComponent<SpriteRenderer>();
            guide.sprite = ferretSprite;
            guide.sortingOrder = 1160;
            waypoint = gameObject.AddComponent<TutorialWaypointIndicator>();
            waypoint.Configure(bootstrap, waypointSprite);
            waypoint.SetPhotoModeVisible(true);
            guideAudio = new FerretGuideAudio();
            guidePosition = start;
            nextWaypoint = firstWaypoint;
            Vector2 heading = AdvanceAlongRoute(FollowDistance(), captureWaypoint);
            PresentGuide(heading, 0f);
            guideAudio.Tick(guide.transform.position, Time.deltaTime);
        }

        private float FollowDistance()
        {
            Camera camera = bootstrap.mapCamera;
            float radius = hud.TryGetRingScreenGeometry(out _, out float pixels)
                ? 2f * camera.orthographicSize * pixels / camera.pixelHeight : camera.orthographicSize;
            return radius * FollowRadius;
        }

        private void AdvanceGuide(Vector2 playerPosition, float deltaTime)
        {
            float distance = (guidePosition - playerPosition).magnitude;
            float followDistance = FollowDistance();
            float gap = Mathf.Max(0f, followDistance - distance);
            Vector2 heading = Vector2.zero;
            if (nextWaypoint < route.Length)
            {
                // Stay ahead while chased, wait when the player hangs back, then slip into the bush.
                bool closeToBush = nextWaypoint == route.Length - 1 && distance < followDistance;
                float speed = closeToBush ? followDistance * 1.7f : Mathf.Min(followDistance * 2f, gap * 6f);
                heading = AdvanceAlongRoute(speed * deltaTime, photographed ? route.Length - 1 : captureWaypoint);
            }

            if (!photographed && nextWaypoint > captureWaypoint)
                photographed = post.TryCaptureScriptedPhoto(AnimalSpecies.BlackFootedFerret);

            if (nextWaypoint == route.Length) fadeTime += deltaTime;
            PresentGuide(heading, deltaTime);
            if (fadeTime < FadeSeconds) return;

            StopGuide();
            enabled = false;
        }

        private Vector2 AdvanceAlongRoute(float distance, int lastWaypoint)
        {
            Vector2 heading = Vector2.zero;
            while (nextWaypoint <= lastWaypoint)
            {
                Vector2 step = route[nextWaypoint] - guidePosition;
                float length = step.magnitude;
                if (length > 0f)
                {
                    if (distance <= 0f) break;
                    heading = step / length;
                    if (length > distance)
                    {
                        guidePosition += heading * distance;
                        break;
                    }
                }

                guidePosition = route[nextWaypoint++];
                distance -= length;
            }

            return heading;
        }

        private void PresentGuide(Vector2 heading, float deltaTime)
        {
            var actor = guide.transform;
            actor.position = new Vector3(guidePosition.x, guidePosition.y, bootstrap.robot.transform.position.z);
            if (heading.sqrMagnitude > 0f)
            {
                gaitTime += deltaTime;
                Quaternion facing = Quaternion.Euler(0f, 0f, Vector2.SignedAngle(Vector2.up, heading));
                actor.rotation = deltaTime > 0f ? Quaternion.RotateTowards(actor.rotation, facing, 360f * deltaTime) : facing;
            }

            float stride = Mathf.Sin(gaitTime * 25f) * .12f;
            float scale = bodyLength / ferretSprite.bounds.size.y;
            actor.localScale = new Vector3(scale * (1f - stride * .5f), scale * (1f + stride), 1f);
            guide.color = new Color(1f, 1f, 1f, 1f - Mathf.Clamp01(fadeTime / FadeSeconds));
            if (bootstrap.map.TrySampleWorldPosition(guidePosition, out Vector2 meters, out _))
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

        private void OnDisable() => StopGuide();
    }
}
