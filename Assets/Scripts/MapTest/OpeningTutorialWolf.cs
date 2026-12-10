using AnimalGame.Animals;
using AnimalGame.Discovery;
using AnimalGame.RobotMap;
using AnimalGame.World;
using UnityEngine;
using GameHud = AnimalGame.MainUI.MainUI;

namespace AnimalGame.MapTest
{
    [DisallowMultipleComponent]
    internal sealed class OpeningTutorialWolf : MonoBehaviour
    {
        private const float MinimumFlightSeconds = .65f;
        private const float MaximumFlightSeconds = 4f;
        private static readonly float[] SpawnAngles = { 0f, -15f, 15f, -30f, 30f, -45f, 45f, -60f, 60f, -80f, 80f };
        private static readonly float[] SpawnDistances = { 1.09f, 1.18f, 1.28f };

        private HeightMapPlayerSceneBootstrap bootstrap;
        private GameHud hud;
        private AnimalAgent wolf;
        private DiscoverableEntity discovery;
        private AnimalPhotoSubject photoSubject;
        private AnimalPhoto loneWolfPhoto;
        private float fleeTime;
        private float nextSpawnAttempt;

        internal bool HasWolf => wolf != null && wolf.IsPresent;
        internal Vector2 MapPosition => HasWolf ? wolf.Motor.CurrentMapPosition : default;
        internal bool IsDiscovered => HasWolf && discovery.IsPermanentlyDiscovered;
        internal bool PhotoCaptured { get; private set; }
        internal bool HasDeparted { get; private set; }
        internal bool IsVisible
        {
            get
            {
                if (!HasWolf || !hud.TryGetRingScreenGeometry(out Vector2 center, out float radius)) return false;
                Camera camera = bootstrap.mapCamera;
                Vector3 screen = camera.WorldToScreenPoint(wolf.transform.position);
                return screen.z >= camera.nearClipPlane && ((Vector2)screen - center).sqrMagnitude <= radius * radius;
            }
        }

        internal void Bind(HeightMapPlayerSceneBootstrap scene, GameHud gameHud, Texture2D photo)
        {
            bootstrap = scene;
            hud = gameHud;
            float cropWidth = (float)photo.height / photo.width;
            float cropLeft = Mathf.Clamp(.406f - cropWidth * .5f, 0f, 1f - cropWidth);
            loneWolfPhoto = new AnimalPhoto(photo, new Rect(cropLeft, 0f, cropWidth, 1f), 1f);
        }

        internal bool TrySpawn()
        {
            if (HasWolf) return true;
            if (PhotoCaptured || Time.time < nextSpawnAttempt) return false;

            if (!hud.TryGetRingScreenGeometry(out Vector2 center, out float radius)) return false;
            nextSpawnAttempt = Time.time + .3f;

            Camera camera = bootstrap.mapCamera;
            Transform player = bootstrap.robot.transform;
            Vector3 playerScreen = camera.WorldToScreenPoint(player.position);
            Vector2 ahead = camera.WorldToScreenPoint(player.position + player.up) - playerScreen;
            Vector2 forward = ahead.normalized;
            AnimalAgent prefab = AnimalInfoLibrary.Active.BySpecies[AnimalSpecies.Wolf].spawnInfo.Prefab;
            MapTestSceneController map = bootstrap.map;
            foreach (float angle in SpawnAngles)
            {
                Vector2 direction = Quaternion.Euler(0f, 0f, angle) * forward;
                foreach (float distance in SpawnDistances)
                {
                    Vector2 screen = center + direction * (radius * distance);
                    Vector3 world = camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, playerScreen.z));
                    if (!map.TrySampleWorldPosition(world, out Vector2 candidate, out _)
                        || (map.TrySampleStaticWaterMapPosition(candidate, out float depth) && depth > .01f)) continue;

                    var body = InteractionShape.Circle(candidate, prefab.Config.BodyRadiusMeters);
                    if (AnimalIndoorArea.Blocks(body, map, gameObject.scene)
                        || WorldInteractionQuery.Query(body, WorldInteractionKind.Collision | WorldInteractionKind.BodyCollision,
                            map, gameObject.scene))
                        continue;

                    var instance = Instantiate(prefab, map.MapPositionToWorld(candidate), prefab.transform.rotation, transform);
                    if (!instance.TryInitialize(spawnedAtRuntime: true))
                    {
                        instance.gameObject.SetActive(false);
                        Destroy(instance.gameObject);
                        continue;
                    }

                    wolf = instance;
                    wolf.name = "Photo Tutorial Wolf";
                    discovery = wolf.GetComponent<DiscoverableEntity>();
                    photoSubject = wolf.GetComponent<AnimalPhotoSubject>();
                    discovery.ResetToUnknown();
                    wolf.SetPerceptionSuppressed(true);
                    wolf.Brain.StartAction(new HowlAction(float.PositiveInfinity));
                    bootstrap.photoResultUi.TutorialWolf = this;
                    return true;
                }
            }
            return false;
        }

        internal bool CanPhotograph(AnimalPhotoSubject subject) => subject != photoSubject || (IsDiscovered && !PhotoCaptured);

        internal AnimalPhoto GetPhoto(AnimalPhotoSubject subject) => subject == photoSubject ? loneWolfPhoto : null;

        internal void MarkPhotographed(Transform photographer)
        {
            PhotoCaptured = true;
            wolf.NotifyPhotographed(photographer);
        }

        private void Update()
        {
            if (!PhotoCaptured || HasDeparted) return;
            fleeTime += Time.deltaTime;
            if (HasWolf && fleeTime < MaximumFlightSeconds && (fleeTime < MinimumFlightSeconds || IsVisible)) return;
            if (wolf != null) wolf.Despawn();
            HasDeparted = true;
        }

        private void OnDestroy()
        {
            if (bootstrap != null && bootstrap.photoResultUi != null && bootstrap.photoResultUi.TutorialWolf == this)
                bootstrap.photoResultUi.TutorialWolf = null;
            if (wolf != null) wolf.Despawn();
        }
    }
}
