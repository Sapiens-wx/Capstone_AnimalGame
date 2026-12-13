using System;
using System.Collections;
using System.Collections.Generic;
using AnimalGame.Animals;
using AnimalGame.MapTest;
using UnityEngine;

namespace AnimalGame.RobotMap
{
    [DefaultExecutionOrder(360)]
    [DisallowMultipleComponent]
    [AddComponentMenu("Animal Game/UI/Photo Result UI")]
    public sealed class PhotoResultUI : MonoBehaviour
    {
        [Header("Result Prefab")]
        [SerializeField] private PhotoResultView resultView;

        [Header("Animal Photos")]
        [SerializeField] private AnimalInfoLibrary animalInfoLibrary;

        [Header("Subject Detection")]
        [Tooltip("Shrinks the visible camera frame slightly before evaluating subjects, preventing a barely touching animal from counting as photographed.")]
        [SerializeField, Range(0f, 0.2f)]
        private float frameInsetNormalized = 0.025f;
        [Tooltip("Minimum fraction of the animal's authored body bounds that must lie inside the camera frame.")]
        [SerializeField, Range(0.01f, 1f)]
        private float minimumSubjectCoverage = 0.18f;
        [SerializeField, Min(1f)]
        private float minimumSubjectLongestSidePixels = 24f;
        [SerializeField, Min(1f)]
        private float minimumSubjectAreaPixels = 400f;
        [SerializeField, Min(0f)] private float coverageScoreWeight = 0.55f;
        [SerializeField, Min(0f)] private float centerednessScoreWeight = 0.3f;
        [SerializeField, Min(0f)] private float sizeScoreWeight = 0.15f;

        [Header("Keyboard Result Controls")]
        [SerializeField] private KeyCode closeKey = KeyCode.B;
        [SerializeField] private KeyCode alternateCloseKey = KeyCode.Escape;
        [SerializeField] private KeyCode photosKey = KeyCode.Y;
        [SerializeField] private KeyCode catalogKey = KeyCode.X;

        private readonly Vector2[] captureFrameCorners = new Vector2[4];
        private readonly Vector3[] subjectWorldCorners = new Vector3[4];
        private readonly List<Vector2> clipInput = new List<Vector2>(12);
        private readonly List<Vector2> clipOutput = new List<Vector2>(12);

        private PhotoModeController controller;
        private PhotoModeUI photoModeUi;
        private Camera mapCamera;
        private MapTestSceneController map;

        private readonly PhotoContourCapture contourCapture = new PhotoContourCapture();
        private PhotoResultSnapshot pendingResult;
        private PhotoResultSnapshot displayedResult;
        private AnimalPhotoSubject pendingSubject;
        private AnimalPhotoSubject displayedSubject;
        private bool visible;
        private Coroutine pendingAction;
        private PhotoResultView subscribedView;

        public bool IsVisible => visible;
        public bool IsResultVisible => visible;
        public PhotoResultSnapshot DisplayedResult => displayedResult;
        public AnimalPhotoSubject DisplayedSubject => displayedSubject;
        public bool HasSavedDisplayedResult => displayedResult != null;
        public AnimalInfoLibrary Library { get => animalInfoLibrary; set => animalInfoLibrary = value; }
        internal OpeningTutorialWolf TutorialWolf { get; set; }

        public event Action<AnimalPhotoSubject, PhotoResultSnapshot> ResultShown;
        public event Action<AnimalPhotoSubject, PhotoResultSnapshot> PhotoSaved;

        /// <summary>Uses the shutter's actual coverage, size and main-subject selection rules.</summary>
        public bool IsSubjectInCaptureFrame(AnimalPhotoSubject subject) =>
            subject != null
            && TrySelectMainSubject(out AnimalPhotoSubject selectedSubject, out _)
            && ReferenceEquals(selectedSubject, subject);

        private void OnEnable() => BindResultView();

        private void BindResultView()
        {
            if (subscribedView == resultView) return;
            UnbindResultView();
            subscribedView = resultView;
            if (subscribedView != null)
                subscribedView.Closed += HandleViewClosed;
        }

        private void UnbindResultView()
        {
            if (subscribedView != null)
                subscribedView.Closed -= HandleViewClosed;
            subscribedView = null;
        }

        public void Initialize(
            PhotoModeController photoModeController,
            PhotoModeUI cameraUi,
            Camera camera,
            MapTestSceneController mapController)
        {
            if (controller != null)
                controller.PhotoCaptured -= HandlePhotoCaptured;

            controller = photoModeController;
            photoModeUi = cameraUi;
            mapCamera = camera;
            map = mapController;

            if (controller != null)
                controller.PhotoCaptured += HandlePhotoCaptured;

            HideResult(false);
        }

        private void Update()
        {
            if (pendingResult != null
                && controller != null
                && controller.IsReviewing
                && !visible)
            {
                ShowPendingResult();
            }

            if (!visible)
            {
                if (pendingResult != null && (controller == null || !controller.IsActive))
                    HideResult(false);
                return;
            }

            if (controller == null
                || !controller.IsActive
                || !controller.IsReviewing)
            {
                HideResult(false);
                return;
            }

            if (resultView == null || resultView.IsClosing || pendingAction != null
                || AnimalGame.Animals.UI.AnimalArchiveUI.BlocksGameplay) return;
            bool closePressed = Input.GetKeyDown(closeKey)
                || Input.GetKeyDown(alternateCloseKey)
                || AdaptiveLegacyGamepadInput.WasEastFaceButtonPressedThisFrame();
            if (closePressed) { PlayResultAction("close-badge", () => resultView.Close()); return; }
            bool photosPressed = Input.GetKeyDown(photosKey)
                || AdaptiveLegacyGamepadInput.WasNorthFaceButtonPressedThisFrame();
            bool catalogPressed = OpeningWildlifeTutorial.CatalogUnlocked(gameObject.scene)
                && (Input.GetKeyDown(catalogKey) || AdaptiveLegacyGamepadInput.WasWestFaceButtonPressedThisFrame());
            if (photosPressed || catalogPressed)
                PlayResultAction(catalogPressed ? "catalog-badge" : "save-badge", () =>
                {
                    var archive = FindFirstObjectByType<AnimalGame.Animals.UI.AnimalArchiveUI>();
                    bool opened = archive != null && archive.OpenFromPhotoResult(catalogPressed, displayedResult.Species);
                    if (catalogPressed && opened) resultView.DismissCatalogUnlock();
                });
        }

        private void PlayResultAction(string badgeName, Action action)
        {
            resultView.PlayButtonFeedback(badgeName);
            pendingAction = StartCoroutine(CompleteResultAction(action));
        }

        private IEnumerator CompleteResultAction(Action action)
        {
            yield return new WaitForSecondsRealtime(PhotoUnlockPulse.ActionDelaySeconds);
            pendingAction = null;
            if (visible) action();
        }

        private void HandlePhotoCaptured()
        {
            if (!isActiveAndEnabled || (resultView != null && resultView.IsWarmingUp)) return;
            contourCapture.Dispose();
            pendingResult = null;
            pendingSubject = null;
            var markers = controller.GetComponent<BioScanAnimalMarkerUI>();
            bool selected = EvaluateFrame(out AnimalPhotoSubject subject, out float frameCoverage,
                out FrameIssue issue, markers);
            AnimalGame.MainUI.MainUI.Active?.ReportFramingResult(this, selected ? FrameIssue.None : issue);
            if (!selected) return;

            AnimalPhoto selectedPhoto = TutorialWolf != null ? TutorialWolf.GetPhoto(subject) : null;
            bool isTutorialPhoto = selectedPhoto != null;
            if (!isTutorialPhoto)
            {
                if (animalInfoLibrary == null)
                {
                    Debug.LogError("Cannot photograph animal: assign AnimalInfoLibrary on PhotoResultUI.", this);
                    return;
                }
                if (!animalInfoLibrary.TryChoosePhoto(subject.Species, subject.PhotoEnvironment, out selectedPhoto)) return;
            }

            pendingResult = CreateSnapshot(
                subject,
                selectedPhoto.WithCaptureSettings(controller != null
                    ? controller.LastCaptureSettings : null),
                frameCoverage);
            pendingSubject = subject;
            PhotoAlbumService.Save(pendingResult);
            if (isTutorialPhoto) TutorialWolf.MarkPhotographed(controller.transform);
            if (resultView != null) resultView.HasPendingReview = true;
            if (resultView == null || controller == null || !controller.RequestPhotoReview())
            {
                if (resultView != null) resultView.HasPendingReview = false;
                pendingResult = null;
                pendingSubject = null;
                return;
            }
            // Freeze at the shutter event, before the review transition.
            contourCapture.Capture(mapCamera, map, resultView.SnapshotResolution, resultView.SnapshotDisplayDiameter);
            if (!isTutorialPhoto && subject.TryGetComponent(out AnimalAgent photographedAnimal))
                photographedAnimal.NotifyPhotographed(controller.transform);
        }

        internal enum FrameIssue { None, OutsideFrame, TooSmall }

        private bool TrySelectMainSubject(out AnimalPhotoSubject selectedSubject, out float selectedCoverage)
            => EvaluateFrame(out selectedSubject, out selectedCoverage, out _, null);

        private bool EvaluateFrame(
            out AnimalPhotoSubject selectedSubject,
            out float selectedCoverage, out FrameIssue issue, BioScanAnimalMarkerUI markers)
        {
            issue = FrameIssue.None;
            selectedSubject = null;
            selectedCoverage = 0f;
            if (mapCamera == null
                || photoModeUi == null
                || !photoModeUi.TryGetCaptureFrameScreenCorners(
                    captureFrameCorners,
                    frameInsetNormalized))
            {
                return false;
            }

            Vector2 frameCenter = Vector2.zero;
            for (int index = 0; index < captureFrameCorners.Length; index++)
                frameCenter += captureFrameCorners[index];
            frameCenter *= 0.25f;

            float frameWidth = Mathf.Max(
                Vector2.Distance(
                    captureFrameCorners[0],
                    captureFrameCorners[3]),
                Vector2.Distance(
                    captureFrameCorners[1],
                    captureFrameCorners[2]));
            float frameHeight = Mathf.Max(
                Vector2.Distance(
                    captureFrameCorners[0],
                    captureFrameCorners[1]),
                Vector2.Distance(
                    captureFrameCorners[3],
                    captureFrameCorners[2]));
            float frameHalfDiagonal = Mathf.Max(
                1f,
                0.5f * Mathf.Sqrt(
                    frameWidth * frameWidth
                    + frameHeight * frameHeight));
            float frameLongestSide = Mathf.Max(1f, frameWidth, frameHeight);

            float bestScore = float.NegativeInfinity;
            foreach (AnimalPhotoSubject subject in AnimalPhotoSubject.Active)
            {
                if (subject == null
                    || !subject.IsPhotographable()
                    || (TutorialWolf != null && !TutorialWolf.CanPhotograph(subject))
                    || !subject.TryGetWorldBounds(out Bounds worldBounds)
                    || !TryProjectBoundsToScreen(
                        worldBounds,
                        out Rect subjectScreenRect))
                {
                    continue;
                }

                float subjectArea = subjectScreenRect.width
                                    * subjectScreenRect.height;
                float subjectLongestSide = Mathf.Max(
                    subjectScreenRect.width,
                    subjectScreenRect.height);
                bool tooSmall = subjectArea < minimumSubjectAreaPixels
                    || subjectLongestSide < minimumSubjectLongestSidePixels;
                if (tooSmall && markers == null) continue;

                float intersectionArea = CalculateRectFrameIntersectionArea(
                    subjectScreenRect,
                    captureFrameCorners);
                float coverage = subjectArea > 0.0001f
                    ? intersectionArea / subjectArea
                    : 0f;
                if (tooSmall || coverage < minimumSubjectCoverage)
                {
                    // Only diagnose an actual shutter release on a known, visible subject.
                    if (markers != null && issue != FrameIssue.TooSmall && markers.HasVisibleScannedAnimal(subject))
                        issue = coverage < minimumSubjectCoverage ? FrameIssue.OutsideFrame : FrameIssue.TooSmall;
                    continue;
                }

                float centeredness = 1f - Mathf.Clamp01(
                    Vector2.Distance(
                        subjectScreenRect.center,
                        frameCenter)
                    / frameHalfDiagonal);
                float relativeSize = Mathf.Clamp01(
                    subjectLongestSide / frameLongestSide);
                float score = coverage * coverageScoreWeight
                              + centeredness * centerednessScoreWeight
                              + relativeSize * sizeScoreWeight;
                if (score <= bestScore)
                    continue;

                bestScore = score;
                selectedSubject = subject;
                selectedCoverage = coverage;
            }

            return selectedSubject != null;
        }

        private bool TryProjectBoundsToScreen(
            Bounds bounds,
            out Rect screenRect)
        {
            screenRect = default;
            subjectWorldCorners[0] = new Vector3(
                bounds.min.x,
                bounds.min.y,
                bounds.center.z);
            subjectWorldCorners[1] = new Vector3(
                bounds.min.x,
                bounds.max.y,
                bounds.center.z);
            subjectWorldCorners[2] = new Vector3(
                bounds.max.x,
                bounds.max.y,
                bounds.center.z);
            subjectWorldCorners[3] = new Vector3(
                bounds.max.x,
                bounds.min.y,
                bounds.center.z);

            float minimumX = float.PositiveInfinity;
            float minimumY = float.PositiveInfinity;
            float maximumX = float.NegativeInfinity;
            float maximumY = float.NegativeInfinity;
            for (int index = 0; index < subjectWorldCorners.Length; index++)
            {
                Vector3 screenPoint = mapCamera.WorldToScreenPoint(
                    subjectWorldCorners[index]);
                if (screenPoint.z <= 0f)
                    return false;

                minimumX = Mathf.Min(minimumX, screenPoint.x);
                minimumY = Mathf.Min(minimumY, screenPoint.y);
                maximumX = Mathf.Max(maximumX, screenPoint.x);
                maximumY = Mathf.Max(maximumY, screenPoint.y);
            }

            screenRect = Rect.MinMaxRect(
                minimumX,
                minimumY,
                maximumX,
                maximumY);
            return screenRect.width > 0.0001f
                   && screenRect.height > 0.0001f;
        }

        private float CalculateRectFrameIntersectionArea(
            Rect subjectRect,
            Vector2[] frameCorners)
        {
            clipInput.Clear();
            clipInput.Add(new Vector2(subjectRect.xMin, subjectRect.yMin));
            clipInput.Add(new Vector2(subjectRect.xMax, subjectRect.yMin));
            clipInput.Add(new Vector2(subjectRect.xMax, subjectRect.yMax));
            clipInput.Add(new Vector2(subjectRect.xMin, subjectRect.yMax));

            float frameOrientation = Mathf.Sign(
                CalculateSignedArea(frameCorners));
            if (Mathf.Approximately(frameOrientation, 0f))
                return 0f;

            List<Vector2> input = clipInput;
            List<Vector2> output = clipOutput;
            for (int edgeIndex = 0;
                 edgeIndex < frameCorners.Length;
                 edgeIndex++)
            {
                output.Clear();
                if (input.Count == 0)
                    return 0f;

                Vector2 edgeStart = frameCorners[edgeIndex];
                Vector2 edgeEnd = frameCorners[
                    (edgeIndex + 1) % frameCorners.Length];
                Vector2 previous = input[input.Count - 1];
                bool previousInside = IsInsideClipEdge(
                    previous,
                    edgeStart,
                    edgeEnd,
                    frameOrientation);

                for (int pointIndex = 0;
                     pointIndex < input.Count;
                     pointIndex++)
                {
                    Vector2 current = input[pointIndex];
                    bool currentInside = IsInsideClipEdge(
                        current,
                        edgeStart,
                        edgeEnd,
                        frameOrientation);
                    if (currentInside)
                    {
                        if (!previousInside)
                        {
                            output.Add(IntersectLines(
                                previous,
                                current,
                                edgeStart,
                                edgeEnd));
                        }

                        output.Add(current);
                    }
                    else if (previousInside)
                    {
                        output.Add(IntersectLines(
                            previous,
                            current,
                            edgeStart,
                            edgeEnd));
                    }

                    previous = current;
                    previousInside = currentInside;
                }

                List<Vector2> swap = input;
                input = output;
                output = swap;
            }

            return Mathf.Abs(CalculateSignedArea(input));
        }

        private static bool IsInsideClipEdge(
            Vector2 point,
            Vector2 edgeStart,
            Vector2 edgeEnd,
            float orientation)
        {
            float cross = Cross(edgeEnd - edgeStart, point - edgeStart);
            return cross * orientation >= -0.001f;
        }

        private static Vector2 IntersectLines(
            Vector2 segmentStart,
            Vector2 segmentEnd,
            Vector2 lineStart,
            Vector2 lineEnd)
        {
            Vector2 segment = segmentEnd - segmentStart;
            Vector2 line = lineEnd - lineStart;
            float denominator = Cross(segment, line);
            if (Mathf.Abs(denominator) <= 0.00001f)
                return segmentEnd;

            float time = Cross(lineStart - segmentStart, line)
                         / denominator;
            return segmentStart + segment * time;
        }

        private static float Cross(Vector2 first, Vector2 second)
        {
            return first.x * second.y - first.y * second.x;
        }

        private static float CalculateSignedArea(IList<Vector2> polygon)
        {
            if (polygon == null || polygon.Count < 3)
                return 0f;

            float twiceArea = 0f;
            for (int index = 0; index < polygon.Count; index++)
            {
                Vector2 current = polygon[index];
                Vector2 next = polygon[(index + 1) % polygon.Count];
                twiceArea += current.x * next.y - next.x * current.y;
            }

            return twiceArea * 0.5f;
        }

        private PhotoResultSnapshot CreateSnapshot(
            AnimalPhotoSubject subject,
            AnimalPhoto selectedPhoto,
            float frameCoverage)
        {
            AnimalPhotoLibrary animalLibrary = animalInfoLibrary.GetPhotoLibrary(subject.Species);
            Vector2 mapPosition = controller.transform.position;
            float heightMeters = 0f;
            float latitude = 0f, longitude = 0f;
            bool hasMapPosition = false;
            bool hasHeight = false;
            if (map != null)
            {
                hasMapPosition = map.TrySampleWorldPosition(controller.transform.position,
                    out Vector2 sampledPosition, out _);
                if (hasMapPosition) mapPosition = sampledPosition;
                // PhotoModeController lives on the robot: freeze the player's shutter location.
                if (controller != null)
                    hasHeight = map.TrySampleGeographicWorldPosition(controller.transform.position,
                        out latitude, out longitude, out heightMeters);
            }

            string levelName = map != null && map.LevelAsset != null
                ? map.LevelAsset.name.Replace('_', ' ')
                : animalLibrary.RegionName;
            return new PhotoResultSnapshot(
                animalLibrary.DisplayName,
                animalLibrary.ScientificName,
                string.IsNullOrWhiteSpace(animalLibrary.RegionName)
                    ? levelName
                    : animalLibrary.RegionName,
                subject.AccentColor,
                subject.CognitionDegrees,
                subject.BaseReward,
                subject.CognitionReward,
                selectedPhoto,
                mapPosition,
                heightMeters,
                Mathf.Clamp01(frameCoverage),
                AnimalGame.MainUI.MainUI.Active.CurrentGameTime,
                subject.Species,
                subject.PhotoState,
                hasMapPosition,
                hasHeight,
                latitude,
                longitude,
                hasHeight,
                controller.transform.position);
        }

        private void ShowPendingResult()
        {
            if (pendingResult == null) return;
            if (resultView == null) { HideResult(true); return; }
            if (resultView.IsWarmingUp) return;
            BindResultView();
            displayedResult = pendingResult;
            displayedSubject = pendingSubject;
            pendingResult = null;
            pendingSubject = null;
            visible = true;
            try { resultView.Show(displayedResult, contourCapture, map); }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                HideResult(true);
                return;
            }
            ResultShown?.Invoke(displayedSubject, displayedResult);
            PhotoSaved?.Invoke(displayedSubject, displayedResult);
        }

        private void HandleViewClosed() => HideResult(true);

        private void HideResult(bool returnToCamera)
        {
            if (pendingAction != null) { StopCoroutine(pendingAction); pendingAction = null; }
            if (resultView != null) resultView.HasPendingReview = false;
            visible = false;
            pendingResult = null;
            displayedResult = null;
            pendingSubject = null;
            displayedSubject = null;
            if (resultView != null && !resultView.IsWarmingUp) resultView.HideImmediately();
            contourCapture.Dispose();
            if (returnToCamera) controller?.EndPhotoReview();
        }

        private void OnDisable()
        {
            UnbindResultView();
            HideResult(true);
        }

        private void OnDestroy()
        {
            if (controller != null) controller.PhotoCaptured -= HandlePhotoCaptured;
            UnbindResultView();
            contourCapture.Dispose();
        }

        private void OnValidate()
        {
            frameInsetNormalized = Mathf.Clamp(
                frameInsetNormalized,
                0f,
                0.2f);
            minimumSubjectCoverage = Mathf.Clamp01(
                minimumSubjectCoverage);
            minimumSubjectLongestSidePixels = Mathf.Max(
                1f,
                minimumSubjectLongestSidePixels);
            minimumSubjectAreaPixels = Mathf.Max(
                1f,
                minimumSubjectAreaPixels);
            coverageScoreWeight = Mathf.Max(0f, coverageScoreWeight);
            centerednessScoreWeight = Mathf.Max(
                0f,
                centerednessScoreWeight);
            sizeScoreWeight = Mathf.Max(0f, sizeScoreWeight);
        }
    }

    public sealed class PhotoResultSnapshot
    {
        public PhotoResultSnapshot(
            string displayName,
            string scientificName,
            string regionName,
            Color accentColor,
            int cognitionDegrees,
            int baseReward,
            int cognitionReward,
            AnimalPhoto photo,
            Vector2 mapPositionMeters,
            float heightMeters,
            float frameCoverage,
            DateTime capturedAt,
            AnimalSpecies species,
            AnimalState state,
            bool hasMapPosition,
            bool hasHeight,
            float latitude = 0f,
            float longitude = 0f,
            bool hasGeographicCoordinates = false,
            Vector3 playerPosition = default)
        {
            PlayerPosition = playerPosition;
            DisplayName = displayName;
            ScientificName = scientificName;
            RegionName = regionName;
            AccentColor = accentColor;
            CognitionDegrees = cognitionDegrees;
            BaseReward = baseReward;
            CognitionReward = cognitionReward;
            Photo = photo;
            MapPositionMeters = mapPositionMeters;
            HeightMeters = heightMeters;
            FrameCoverage = frameCoverage;
            CapturedAt = capturedAt;
            Species = species;
            State = state;
            HasMapPosition = hasMapPosition;
            HasHeight = hasHeight;
            Latitude = latitude;
            Longitude = longitude;
            HasGeographicCoordinates = hasGeographicCoordinates;
        }

        public Vector3 PlayerPosition { get; }
        public string DisplayName { get; }
        public string ScientificName { get; }
        public string RegionName { get; }
        public Color AccentColor { get; }
        public int CognitionDegrees { get; }
        public int BaseReward { get; }
        public int CognitionReward { get; }
        public int TotalReward => BaseReward + CognitionReward;
        public AnimalPhoto Photo { get; }
        public AnimalSpecies Species { get; }
        public AnimalState State { get; }
        public bool HasMapPosition { get; }
        public bool HasHeight { get; }
        public Vector2 MapPositionMeters { get; }
        public float HeightMeters { get; }
        public bool HasGeographicCoordinates { get; }
        public float Latitude { get; }
        public float Longitude { get; }
        public float FrameCoverage { get; }
        public DateTime CapturedAt { get; }
        internal bool IsFirstSpeciesPhoto { get; set; }
        internal bool CatalogUnlockAcknowledged { get; set; }
        public bool ShowCatalogStar => IsFirstSpeciesPhoto && !CatalogUnlockAcknowledged;
        public int RecognitionBefore { get; internal set; }
        public int RecognitionAfter { get; internal set; }
        internal bool IsSaved { get; set; }
    }

    public static class PhotoAlbumService
    {
        public static IReadOnlyList<AnimalGame.Save.AnimalPhotoRecord> Photos
        { get { AnimalGame.Save.SaveSystem.Initialize(); return AnimalGame.Save.SaveSystem.Current.photos; } }
        public static void Save(PhotoResultSnapshot snapshot)
        {
            if (snapshot.IsSaved) return;
            AnimalGame.Save.SaveSystem.Initialize();
            int before = AnimalGame.Save.SaveSystem.Current.Progress(snapshot.Species)?.recognition ?? 0;
            snapshot.IsFirstSpeciesPhoto = AnimalGame.Save.SaveSystem.StorePhoto(AnimalGame.Save.AnimalPhotoRecord.Capture(snapshot));
            int after = AnimalGame.Save.SaveSystem.Current.Progress(snapshot.Species)?.recognition ?? 0;
            snapshot.RecognitionBefore = Mathf.Clamp(before, 0, 100);
            snapshot.RecognitionAfter = Mathf.Clamp(after, 0, 100);
            snapshot.IsSaved = true;
        }
    }
}
