using AnimalGame.Animals;
using AnimalGame.Animals.UI;
using AnimalGame.Save;
using AnimalGame.Tutorial;
using AnimalGame.World;
using UnityEngine;
using UnityEngine.SceneManagement;
using GameHud = AnimalGame.MainUI.MainUI;
using Prompt = AnimalGame.MainUI.MainUI.OpeningWildlifePrompt;

namespace AnimalGame.MapTest
{
    [DefaultExecutionOrder(1110)]
    [DisallowMultipleComponent]
    internal sealed class OpeningWildlifeTutorial : MonoBehaviour
    {
        private const string ScenePath = "Assets/Scenes/GameMaps/Official_Map_Test_22.unity";
        private const float WolfArrowLead = .8f;

        internal static bool IsCompleteOrNotRequired(Scene scene) => scene.path != ScenePath
            || SaveSystem.HasCompletedOpeningWildlifeTutorial;

        internal static bool CatalogUnlocked(Scene scene) => IsCompleteOrNotRequired(scene)
            || FindLesson(scene)?.wolfSpawned == true;

        internal static bool CameraUnlocked(Scene scene) => IsCompleteOrNotRequired(scene)
            || FindLesson(scene)?.cameraLessonStarted == true;

        internal static bool ShouldTeachExpansion(Scene scene) => scene.path == ScenePath
            && SaveSystem.HasCompletedOpeningWildlifeTutorial && !SaveSystem.HasCompletedOpeningExpansionTutorial;

        private static OpeningWildlifeTutorial FindLesson(Scene scene)
        {
            var player = HeightMapPlayerSceneBootstrap.inst;
            return player != null && player.gameObject.scene == scene
                && player.TryGetComponent(out OpeningWildlifeTutorial lesson) ? lesson : null;
        }

        private HeightMapPlayerSceneBootstrap bootstrap;
        private GameHud hud;
        private WildlifeObservationPost post;
        private AnimalArchiveUI archive;
        private TutorialWaypointIndicator waypoint;
        private OpeningTutorialWolf wolf;
        private Vector2 postMapPosition;
        private PhotoCameraDefinition trainingZoomCamera, previousCamera;
        private Texture2D wolfPhoto;
        private bool viewedPhotos, wolfSpawned, cameraLessonStarted, usingTrainingCamera;
        private float wolfArrowTime;

        internal void Bind(HeightMapPlayerSceneBootstrap scene, GameHud gameHud, WildlifeObservationPost observationPost,
            Vector2 stationPosition, Sprite arrowSprite, PhotoCameraDefinition zoomCamera, Texture2D loneWolfPhoto)
        {
            bootstrap = scene;
            hud = gameHud;
            post = observationPost;
            postMapPosition = stationPosition;
            trainingZoomCamera = zoomCamera;
            wolfPhoto = loneWolfPhoto;
            archive = scene.GetComponentInChildren<AnimalArchiveUI>(true);

            var arrowOwner = new GameObject("Wildlife Tutorial Waypoint");
            arrowOwner.transform.SetParent(transform, false);
            waypoint = arrowOwner.AddComponent<TutorialWaypointIndicator>();
            waypoint.Configure(scene, arrowSprite);
        }

        private void LateUpdate()
        {
            if (SaveSystem.HasCompletedOpeningWildlifeTutorial) return;

            bool inGame = hud.CanPresentRuinName && !hud.IsInventoryOpen && !HeightMapPlayerSceneBootstrap.StationPlugOwnsInput
                && bootstrap.photoResultView?.IsShowing != true;
            if (wolfSpawned)
            {
                AdvanceWolfLesson(inGame);
                return;
            }

            if (!viewedPhotos)
            {
                var progress = post.ScriptedTutorialProgress;
                if (!progress.Captured || !progress.Downloaded || !progress.CameraTaken)
                {
                    // Both items are required, even if the player closed the panel midway.
                    bool guideToPost = progress.Captured && inGame && !bootstrap.photoMode.IsActive;
                    if (guideToPost) waypoint.SetTarget(postMapPosition);
                    else waypoint.ClearTarget();
                    hud.ShowOpeningWildlifePrompt(guideToPost && post.NeedsDiscoveryScan ? Prompt.Scan : Prompt.None);
                    return;
                }

                waypoint.ClearTarget();
                viewedPhotos = archive.IsViewingPhotos;
                hud.ShowOpeningWildlifePrompt(inGame && !bootstrap.photoMode.IsActive ? Prompt.Photos : Prompt.None);
                return;
            }

            hud.ShowOpeningWildlifePrompt(Prompt.None);
            if (!inGame || bootstrap.photoMode.IsActive || bootstrap.robot.TowerCollisionRoot != null) return;
            if (wolf == null)
            {
                wolf = gameObject.AddComponent<OpeningTutorialWolf>();
                wolf.Bind(bootstrap, hud, wolfPhoto);
            }
            if (!wolf.TrySpawn()) return;

            wolfSpawned = true;
            hud.DismissOpeningInterestScanHint();
            previousCamera = bootstrap.photoMode.CurrentCamera;
            usingTrainingCamera = previousCamera?.Handling != PhotoCameraHandling.ZoomFocus;
            if (usingTrainingCamera) bootstrap.photoMode.SetCamera(trainingZoomCamera);
            waypoint.SetTarget(wolf.MapPosition, restartBounceOnMove: false);
        }

        private void AdvanceWolfLesson(bool inGame)
        {
            if (wolf.PhotoCaptured)
            {
                waypoint.ClearTarget();
                hud.ShowOpeningWildlifePrompt(Prompt.None);
                if (wolf.HasDeparted)
                {
                    SaveSystem.CompleteOpeningWildlifeTutorial();
                    ReleaseWolfLesson();
                }
                return;
            }

            if (!wolf.HasWolf)
            {
                waypoint.ClearTarget();
                hud.ShowOpeningWildlifePrompt(Prompt.None);
                if (inGame && !bootstrap.photoMode.IsActive && bootstrap.robot.TowerCollisionRoot == null
                    && wolf.TrySpawn())
                    wolfArrowTime = 0f;
                return;
            }

            Prompt prompt = Prompt.None;
            bool needsDirection = !wolf.IsDiscovered || !wolf.IsVisible;
            if (inGame && !bootstrap.photoMode.IsActive && needsDirection)
                waypoint.SetTarget(wolf.MapPosition, restartBounceOnMove: false);
            else waypoint.ClearTarget();

            if (inGame)
            {
                wolfArrowTime += Time.deltaTime;
                if (wolf.IsDiscovered && bootstrap.photoMode.IsActive)
                    prompt = Prompt.Shot;
                else if (wolf.IsDiscovered && wolf.IsVisible)
                {
                    cameraLessonStarted = true;
                    prompt = Prompt.Camera;
                }
                else if (!wolf.IsDiscovered && !bootstrap.photoMode.IsActive && wolfArrowTime >= WolfArrowLead)
                    prompt = Prompt.Scan;
            }
            hud.ShowOpeningWildlifePrompt(prompt);
        }

        internal void ResetAfterLoad()
        {
            hud?.ShowOpeningWildlifePrompt(Prompt.None);
            waypoint.ClearTarget();
            ReleaseWolfLesson();
            viewedPhotos = wolfSpawned = cameraLessonStarted = false;
            wolfArrowTime = 0f;
        }

        private void ReleaseWolfLesson()
        {
            if (usingTrainingCamera && bootstrap.photoMode != null && bootstrap.photoMode.CurrentCamera == trainingZoomCamera)
                bootstrap.photoMode.SetRefitCamera(previousCamera);
            previousCamera = null;
            usingTrainingCamera = false;
            if (wolf != null) Destroy(wolf);
            wolf = null;
        }

        private void OnDisable()
        {
            hud?.ShowOpeningWildlifePrompt(Prompt.None);
            ReleaseWolfLesson();
            if (waypoint != null)
            {
                waypoint.ClearTarget();
                Destroy(waypoint.gameObject);
            }
        }
    }
}
