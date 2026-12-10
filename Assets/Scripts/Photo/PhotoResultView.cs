using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AnimalGame.Animals;
using UnityEngine;
using UnityEngine.UIElements;
using AnimalGame.MapTest;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AnimalGame.RobotMap
{
    /// <summary>Prefab presentation only: no subject detection, review state or album ownership.</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(400)]
    public sealed class PhotoResultView : MonoBehaviour
    {
        [Header("Assets")]
        [SerializeField] private UIDocument document;
        [SerializeField] private Shader compositeShader;
        [Tooltip("Optional. Finds the MainUI animation component when unset.")]
        [SerializeField] private PhotoResultMainUIAnimation mainUIAnimation;
        [Header("Design layout")]
        [SerializeField] private Vector2 designSize = new Vector2(1920, 1080);
        [SerializeField] private Vector2 snapshotCircleCenter = new Vector2(1150, 815);
        [Header("Animation tracks (normalized start/end)")]
        [SerializeField] private PhotoResultAnimation animationSettings = new PhotoResultAnimation();
        [Header("Photo perspective")]
        [SerializeField] private Vector2 restingTiltDegrees = new Vector2(3, -8);
        [Tooltip("Maximum absolute tilt on either axis; must cover both resting tilt angles.")]
        [SerializeField, Range(0, 20)] private float interactiveTiltDegrees = 9;
        [SerializeField, Min(0.01f)] private float tiltResponse = 9;
        [SerializeField, Range(0, 0.9f)] private float stickDeadZone = 0.16f;
        [Header("Rendering")]
        [SerializeField, Range(256, 2048)] private int photoResolution = 1024;
        [SerializeField, Range(128, 2048)] private int snapshotResolution = 768;

        public int SnapshotResolution => snapshotResolution;
        internal float SnapshotDisplayDiameter => snapshotImage?.parent != null
            ? snapshotImage.parent.style.width.value.value
                * Mathf.Min(Screen.width / designSize.x, Screen.height / designSize.y)
            : snapshotResolution;
        public bool IsReady => root != null;
        public bool IsClosing => animationSettings.IsClosing;
        public bool IsWarmingUp { get; private set; }
        public bool IsShowing => showing || HasPendingReview;
        internal bool HasPendingReview { get; set; }
        public bool IsWarmupReady => isActiveAndEnabled && document != null && document.isActiveAndEnabled
            && root != null && root == document.rootVisualElement && root.panel != null
            && stage != null && zoomContent != null && backdrop != null && vectors != null
            && photo != null && textContent != null && snapshotCircle != null
            && snapshotCloseBadge != null && snapshotImg != null && photosLabel != null
            && photoImage != null && snapshotImage != null
            && root.Q<Label>("animal-name") != null && root.Q<Label>("scientific-name") != null
            && root.Q<Label>("region") != null && root.Q<Label>("altitude") != null
            && identifiedLabel != null
            && root.Q<Label>("longitude") != null && root.Q<Label>("latitude") != null;
        public Vector2 WarmupLayoutSize => root == null ? Vector2.zero : root.layout.size;
        public bool HasWarmupLayout => IsWarmupReady && PositiveSize(root.layout.size) && PositiveSize(stage.layout.size);
        private static bool PositiveSize(Vector2 size) => size.x > 0 && size.y > 0
            && !float.IsInfinity(size.x) && !float.IsInfinity(size.y);
        public event Action Closed;

        private VisualElement root, stage, zoomContent, backdrop, vectors, photo, textContent;
        private PhotoResultArcElement snapshotCircle;
        private VisualElement snapshotCloseBadge, snapshotImg;
        private Label photosLabel, identifiedLabel;
        private int lastIdentifiedValue = -1;
        private Image photoImage, snapshotImage;
        private readonly List<PhotoResultArcElement> arcs = new List<PhotoResultArcElement>();
        private readonly List<PhotoResultLineElement> lines = new List<PhotoResultLineElement>();
        private readonly PhotoResultRecognition recognition = new PhotoResultRecognition();
        private readonly Dictionary<Label, string> revealTargets = new Dictionary<Label, string>();
        private readonly Dictionary<Label, bool> revealRichTextStates = new Dictionary<Label, bool>();
        private readonly Dictionary<Label, int> revealVisibleCharacters = new Dictionary<Label, int>();
        private readonly HashSet<Label> revealingLabels = new HashSet<Label>();
        private readonly List<Label> pendingTextRevealLabels = new List<Label>();
        private Coroutine textRevealSequence;
        private bool textRevealStarted;
        private Material cardMaterial, circleMaterial;
        private RenderTexture cardOutput, circleOutput;
        private RenderTexture processedPhoto;
        private Texture photoSource, contourSource;
        private Vector2 tilt;
        private PhotoUnlockPulse unlockPulse;
        private VisualElement feedbackBadge;
        private float feedbackElapsed;
        private readonly PhotoIdleTilt idleTilt = new PhotoIdleTilt();
        private Vector2 previousMousePosition;
        private bool hasMousePosition;
        private float lastAnimationProgress = -1;
        private Vector2 lastPanelSize = new Vector2(-1, -1);
        private Vector2 transitionCenterViewport;
        private float transitionRadiusViewportHeight;
        private MapTestSceneController terrainMap;
        private bool showing;
        private PhotoResultSnapshot currentResult;
        private RobotBalanceView hiddenBalanceView;
        private bool previousBalanceDisplayVisible;
        private float MaximumTiltDegrees => Mathf.Max(interactiveTiltDegrees,
            Mathf.Max(Mathf.Abs(restingTiltDegrees.x), Mathf.Abs(restingTiltDegrees.y)));

        private void OnValidate()
        {
            interactiveTiltDegrees = MaximumTiltDegrees;
        }

        private void Awake()
        {
            if (document == null) document = GetComponent<UIDocument>();
            RefreshDocumentTree();
            if (HeightMapPlayerSceneBootstrap.inst != null)
                HeightMapPlayerSceneBootstrap.inst.photoResultView = this;
        }

        private void OnEnable() => RefreshDocumentTree();

        private void RefreshDocumentTree()
        {
            if (document == null || !document.isActiveAndEnabled) return;
            VisualElement nextRoot = document.rootVisualElement;
            if (nextRoot == null || (nextRoot == root && stage == nextRoot.Q("stage"))) return;

            // Enabling a parent UIDocument can recreate its nested result document after Awake.
            // Bind the actual tree before rendering, so the authored example never appears as gameplay UI.
            StopTextReveal();
            BuildDocumentTree();
            if (!showing || currentResult == null) return;
            PopulateResultText(currentResult);
            if (!IsWarmingUp && !textRevealStarted) PrepareTextReveal();
            photoImage.image = cardOutput;
            snapshotImage.image = circleOutput;
            root.style.display = DisplayStyle.Flex;
            ApplyAnimation();
        }

        private void BuildDocumentTree()
        {
            root = document.rootVisualElement;
            lastPanelSize = new Vector2(-1, -1);
            lastAnimationProgress = -1;
            arcs.Clear();
            lines.Clear();
            root.pickingMode = PickingMode.Ignore;
            root.style.position = Position.Absolute;
            root.style.left = root.style.top = root.style.right = root.style.bottom = 0;
            root.style.overflow = Overflow.Hidden;
            stage = root.Q("stage");
            zoomContent = root.Q("zoom-content");
            backdrop = root.Q("backdrop");
            vectors = root.Q("vectors");
            snapshotCircle = root.Q<PhotoResultArcElement>("snapshot-outline");
            snapshotCloseBadge = root.Q("close-badge");
            snapshotImg = root.Q("snapshot-image");
            photo = root.Q("photo");
            unlockPulse = new PhotoUnlockPulse();
            zoomContent.Insert(zoomContent.IndexOf(photo) + 1, unlockPulse);
            textContent = root.Q("text-content");
            photosLabel = root.Q<Label>("save-label");
            identifiedLabel = root.Q<Label>("identified-progress");
            lastIdentifiedValue = -1;
            photoImage = root.Q<Image>("photo-image");
            snapshotImage = root.Q<Image>("snapshot-image");
            foreach (VisualElement element in root.Query<VisualElement>().ToList())
                element.pickingMode = PickingMode.Ignore;
            CollectVectorElements();
            recognition.Bind(root);
            ConfigureDesignLayout();
            BindActionUnderline("save-label", "catalog-rule");
            BindActionUnderline("catalog-label", "photo-save-rule");
            var catalogLabel = root.Q<Label>("catalog-label");
            var catalogStar = root.Q<Label>("catalog-new-star");
            catalogLabel.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                catalogStar.style.width = catalogStar.MeasureTextSize("*", 0, VisualElement.MeasureMode.Undefined,
                    0, VisualElement.MeasureMode.Undefined).x;
                Vector2 position = catalogLabel.ChangeCoordinatesTo(catalogStar.parent,
                    new Vector2(catalogLabel.contentRect.xMax, catalogLabel.contentRect.center.y - catalogStar.resolvedStyle.height * .5f));
                catalogStar.style.left = position.x;
                catalogStar.style.top = position.y;
            });
            root.style.display = DisplayStyle.None;
        }

        private void BindActionUnderline(string labelName, string lineName)
        {
            var label = root.Q<Label>(labelName);
            var line = root.Q<PhotoResultLineElement>(lineName);
            Vector2 authoredStart = line.startPoint;
            label.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                float right = label.ChangeCoordinatesTo(line, new Vector2(label.contentRect.xMax, 0)).x;
                float letterWidth = label.MeasureTextSize("n", 0, VisualElement.MeasureMode.Undefined,
                    0, VisualElement.MeasureMode.Undefined).x;
                line.startPoint = authoredStart;
                line.endPoint = new Vector2(right + letterWidth, line.endPoint.y);
            });
        }

        private void ConfigureDesignLayout()
        {
            if (stage == null || zoomContent == null) return;

            float designWidth = Mathf.Max(1f, designSize.x);
            float designHeight = Mathf.Max(1f, designSize.y);
            stage.style.width = designWidth;
            stage.style.height = designHeight;
            zoomContent.style.width = designWidth;
            zoomContent.style.height = designHeight;
            ConfigureCircleLayout();
            Vector2 initialOffset = new Vector2(designWidth, designHeight) * 0.5f
                - snapshotCircleCenter;
            zoomContent.style.left = 0;
            zoomContent.style.top = 0;
            zoomContent.style.translate = new Translate(initialOffset.x, initialOffset.y);
            zoomContent.style.scale = new Scale(Vector3.one * animationSettings.zoomedScale);
        }

        private void ConfigureCircleLayout()
        {
            zoomContent.style.transformOrigin = new TransformOrigin(
                new Length(snapshotCircleCenter.x, LengthUnit.Pixel),
                new Length(snapshotCircleCenter.y, LengthUnit.Pixel));
        }

        private void CollectVectorElements()
        {
            VisualElement arcElements = root.Q("arc-vectors");
            VisualElement lineElements = root.Q("line-vectors");
            if (arcElements != null) arcs.AddRange(arcElements.Query<PhotoResultArcElement>().ToList());
            if (lineElements != null) lines.AddRange(lineElements.Query<PhotoResultLineElement>().ToList());
        }

        internal void Show(PhotoResultSnapshot result, PhotoContourCapture capture, MapTestSceneController map)
        {
            if (IsWarmingUp) return;
            HasPendingReview = false;
            if (mainUIAnimation == null)
                mainUIAnimation = FindFirstObjectByType<PhotoResultMainUIAnimation>();
            RefreshDocumentTree();
            transitionCenterViewport = capture.TransitionCenterViewport;
            transitionRadiusViewportHeight = capture.TransitionRadiusViewportHeight;
            ShowCore(result, capture.Texture);
            terrainMap = map;
            if (terrainMap != null) terrainMap.FadeOutSurfaceForOverlay(animationSettings.openDuration);
        }

        public bool TryBeginWarmup()
        {
            if (IsShowing || IsWarmingUp || !IsWarmupReady) return false;
            IsWarmingUp = true;
            try
            {
                PhotoModeController controller = FindFirstObjectByType<PhotoModeController>();
                PhotoCaptureSettings settings = controller != null && controller.CurrentCamera != null
                    ? controller.CurrentCamera.Capture(0) : PhotoCaptureSettings.Basic();
                var sample = new AnimalPhoto(Texture2D.whiteTexture,
                    new Rect(0, 0, 1, 1), 1, settings);
                var result = new PhotoResultSnapshot("Animal", "Scientific name",
                    "Region", Color.white, 1, 1, 1, sample, new Vector2(12, 34), 56, 1,
                    new DateTime(2026, 1, 1, 12, 0, 0), AnimalSpecies.Muskrat, AnimalState.Daily, true, true);
                ShowCore(result, Texture2D.blackTexture);
                return true;
            }
            catch { EndWarmup(); throw; }
        }

        public void SetWarmupProgress(float progress)
        {
            if (!IsWarmingUp) return;
            animationSettings.SetWarmupProgress(progress);
            ApplyAnimation();
        }

        public void EndWarmup()
        {
            if (!IsWarmingUp) return;
            HideImmediately();
        }

        private void ShowCore(PhotoResultSnapshot result, Texture contours)
        {
            if (compositeShader == null || !compositeShader.isSupported)
                throw new InvalidOperationException("Photo result composite shader is missing or unsupported.");
            StopTextReveal();
            ReleaseTextures();
            processedPhoto = result.Photo.Render(photoResolution);
            photoSource = processedPhoto;
            contourSource = contours;
            currentResult = result;
            recognition.Begin(result.RecognitionBefore, result.RecognitionAfter);
            if (feedbackBadge != null) feedbackBadge.style.scale = new Scale(Vector3.one);
            feedbackBadge = null;
            unlockPulse.style.display = DisplayStyle.None;
            root.Q("catalog-badge").style.scale = new Scale(Vector3.one);
            root.Q("catalog-new-star").style.scale = new Scale(Vector3.one);
            PopulateResultText(result);
            if (!IsWarmingUp) PrepareTextReveal();
            cardMaterial = new Material(compositeShader) { hideFlags = HideFlags.HideAndDontSave };
            circleMaterial = new Material(compositeShader) { hideFlags = HideFlags.HideAndDontSave };
            circleMaterial.SetFloat("_Mode", 1);
            cardMaterial.SetVector("_Crop", new Vector4(0, 0, 1, 1));
            // Fit the entire processed image into the square card without another crop.
            cardMaterial.SetFloat("_ImageAspect", (float)photoSource.width / photoSource.height);
            cardOutput = CreateOutput("Perspective Animal Photo", photoResolution);
            photoImage.image = cardOutput;
            circleOutput = CreateOutput("Circular Frozen Contours", snapshotResolution);
            Blit(contourSource != null ? contourSource : Texture2D.blackTexture, circleOutput, circleMaterial);
            snapshotImage.image = circleOutput;
            tilt = restingTiltDegrees;
            idleTilt.Reset();
            hasMousePosition = false;
            lastAnimationProgress = -1;
            animationSettings.Open();
            textRevealStarted = false;
            showing = true;
            if (!IsWarmingUp && hiddenBalanceView == null)
            {
                hiddenBalanceView = HeightMapPlayerSceneBootstrap.inst != null
                    ? HeightMapPlayerSceneBootstrap.inst.balanceView : null;
                if (hiddenBalanceView == null)
                    hiddenBalanceView = FindFirstObjectByType<RobotBalanceView>();
                if (hiddenBalanceView != null)
                {
                    previousBalanceDisplayVisible = hiddenBalanceView.IsBalanceDisplayVisible;
                    hiddenBalanceView.SetBalanceDisplayVisible(false);
                }
            }
            root.style.display = DisplayStyle.Flex;
            RenderCard();
            ApplyAnimation();
        }

        private void PrepareTextReveal()
        {
            // Authored top-to-bottom order; the animal name intentionally stays visible.
            string[] labelNames = { "identified-progress", "save-label", "region",
                "catalog-label", "catalog-new-star", "altitude", "latitude", "longitude", "scientific-name" };
            pendingTextRevealLabels.Clear();
            foreach (string name in labelNames)
            {
                Label label = root.Q<Label>(name);
                if (label == null || label.style.display.value == DisplayStyle.None) continue;
                revealTargets[label] = label.text ?? string.Empty;
                revealRichTextStates[label] = label.enableRichText;
                revealVisibleCharacters[label] = 0;
                label.enableRichText = true;
                label.text = HideUnrevealedTail(0, revealTargets[label]);
                pendingTextRevealLabels.Add(label);
            }
        }

        private IEnumerator RevealLabelsInOrder(List<Label> labels)
        {
            foreach (Label label in labels)
            {
                revealingLabels.Add(label);
                StartCoroutine(RevealLabel(label));
                yield return new WaitForSecondsRealtime(.1f);
            }
            textRevealSequence = null;
        }

        private IEnumerator RevealLabel(Label label)
        {
            while (revealTargets.TryGetValue(label, out string target)
                && revealVisibleCharacters[label] < Regex.Replace(target, "<[^>]+>", string.Empty).Length)
            {
                int visibleCharacters = ++revealVisibleCharacters[label];
                label.text = HideUnrevealedTail(visibleCharacters, target);
                yield return new WaitForSecondsRealtime(.012f);
            }
            if (revealTargets.TryGetValue(label, out string finalText)) label.text = finalText;
            revealVisibleCharacters[label] = int.MaxValue;
            RestoreRichTextState(label);
            revealingLabels.Remove(label);
        }

        internal static string HideUnrevealedTail(int visibleCharacters, string fullText)
        {
            var text = new StringBuilder();
            int character = 0;
            bool hiding = false;
            for (int i = 0; i < fullText.Length; i++)
            {
                if (fullText[i] == '<')
                {
                    if (hiding) { text.Append("</color>"); hiding = false; }
                    int end = fullText.IndexOf('>', i);
                    text.Append(fullText, i, end - i + 1);
                    i = end;
                    continue;
                }
                if (character++ >= visibleCharacters && !hiding)
                {
                    text.Append("<color=#FFFFFF00>");
                    hiding = true;
                }
                text.Append(fullText[i]);
            }
            if (hiding) text.Append("</color>");
            return text.ToString();
        }

        private void RestoreRichTextState(Label label)
        {
            if (revealRichTextStates.TryGetValue(label, out bool wasEnabled))
                label.enableRichText = wasEnabled;
        }

        private void StopTextReveal()
        {
            if (textRevealSequence != null || revealingLabels.Count > 0) StopAllCoroutines();
            textRevealSequence = null;
            revealingLabels.Clear();
            foreach (KeyValuePair<Label, string> target in revealTargets)
                if (target.Key != null)
                {
                    target.Key.text = target.Value;
                    RestoreRichTextState(target.Key);
                }
            revealTargets.Clear();
            revealRichTextStates.Clear();
            revealVisibleCharacters.Clear();
            pendingTextRevealLabels.Clear();
        }

        private void UpdateLocation(PhotoResultSnapshot result)
        {
            root.Q<Label>("region").text = result.RegionName;
            root.Q<Label>("altitude").text = "<color=#FFFFFF>Altitude</color> "
                + (result.HasHeight ? $"{result.HeightMeters:0}m" : "--m");
            root.Q<Label>("longitude").text = result.HasGeographicCoordinates
                ? "<color=#FFFFFF>" + (result.Longitude < 0 ? "W" : "E") + "</color> "
                    + Mathf.Abs(result.Longitude).ToString("F5", CultureInfo.InvariantCulture) + "\u00b0" : "--";
            root.Q<Label>("latitude").text = result.HasGeographicCoordinates
                ? "<color=#FFFFFF>" + (result.Latitude < 0 ? "S" : "N") + "</color> "
                    + Mathf.Abs(result.Latitude).ToString("F5", CultureInfo.InvariantCulture) + "\u00b0" : "--";
        }

        private void PopulateResultText(PhotoResultSnapshot result)
        {
            root.Q<Label>("animal-name").text = result.DisplayName;
            root.Q<Label>("scientific-name").text = result.ScientificName;
            UpdateLocation(result);
            UpdateRecognitionText();
            bool showCatalog = IsWarmingUp || OpeningWildlifeTutorial.CatalogUnlocked(gameObject.scene);
            DisplayStyle catalogDisplay = showCatalog ? DisplayStyle.Flex : DisplayStyle.None;
            root.Q("catalog-badge").style.display = catalogDisplay;
            root.Q("catalog-label").style.display = catalogDisplay;
            root.Q("photo-save-rule").style.display = catalogDisplay;
            root.Q("catalog-new-star").style.display = showCatalog && result.ShowCatalogStar ? DisplayStyle.Flex : DisplayStyle.None;
            photosLabel.text = "Photos";
        }

        internal void DismissCatalogUnlock()
        {
            currentResult.CatalogUnlockAcknowledged = true;
            root.Q("catalog-new-star").style.display = DisplayStyle.None;
        }

        private void UpdateRecognitionText()
        {
            int value = recognition.DisplayedRecognition;
            if (value == lastIdentifiedValue) return;
            lastIdentifiedValue = value;
            string text = $"<color=#D4B854>{value}%</color> Identified";
            if (revealTargets.ContainsKey(identifiedLabel))
            {
                revealTargets[identifiedLabel] = text;
                identifiedLabel.text = HideUnrevealedTail(revealVisibleCharacters[identifiedLabel], text);
            }
            else identifiedLabel.text = text;
        }

        public void Close()
        {
            if (!showing || IsWarmingUp || animationSettings.IsClosing) return;
            if (terrainMap != null) terrainMap.HoldOverlaySurfaceFade();
            animationSettings.Close();
        }

        public void HideImmediately()
        {
            recognition.Cancel();
            if (feedbackBadge != null) feedbackBadge.style.scale = new Scale(Vector3.one);
            feedbackBadge = null;
            StopTextReveal();
            RestoreBalanceDisplay();
            showing = false;
            currentResult = null;
            textRevealStarted = false;
            HasPendingReview = false;
            if (!IsWarmingUp && mainUIAnimation != null) mainUIAnimation.Restore();
            if (root != null) root.style.display = DisplayStyle.None;
            if (terrainMap != null) terrainMap.FadeInSurfaceOnOverlayClose(animationSettings.closeDuration);
            terrainMap = null;
            ReleaseTextures();
            IsWarmingUp = false;
            animationSettings.Open();
            lastAnimationProgress = -1;
            lastPanelSize = new Vector2(-1, -1);
            transitionRadiusViewportHeight = 0f;
        }

        private void RestoreBalanceDisplay()
        {
            if (hiddenBalanceView != null)
                hiddenBalanceView.SetBalanceDisplayVisible(previousBalanceDisplayVisible);
            hiddenBalanceView = null;
        }

        // Run after RobotTumbleUiRotation's LateUpdate (350), which locks the HUD position.
        private void LateUpdate()
        {
            RefreshDocumentTree();
            if (!showing || IsWarmingUp) return;
            animationSettings.Tick(Time.unscaledDeltaTime);
            if (terrainMap != null && animationSettings.IsClosing)
                terrainMap.FadeInSurfaceOnOverlayClose(animationSettings.closeDuration,
                    animationSettings.Progress * Mathf.Max(.05f, animationSettings.closeDuration));
            ApplyAnimation();
            recognition.Tick(Time.unscaledDeltaTime, animationSettings.Progress >= 1f,
                AnimalGame.Animals.UI.AnimalArchiveUI.BlocksGameplay, animationSettings.IsClosing);
            UpdateRecognitionText();
            if (!animationSettings.IsClosing && animationSettings.Progress >= 1f && !textRevealStarted)
            {
                textRevealStarted = true;
                textRevealSequence = StartCoroutine(RevealLabelsInOrder(pendingTextRevealLabels));
            }
            // Keep the existing card texture throughout opening and closing.
            if (!animationSettings.IsClosing && animationSettings.Progress >= 1f) UpdateTilt();
            UpdateUnlockPulse();
            if (!animationSettings.IsClosed) return;
            HideImmediately();
            Closed?.Invoke();
        }

        private void ApplyAnimation()
        {
            float width = root.resolvedStyle.width;
            float height = root.resolvedStyle.height;
            if (float.IsNaN(width) || width <= 0 || float.IsNaN(height) || height <= 0)
                return;

            float designWidth = Mathf.Max(1f, designSize.x);
            float designHeight = Mathf.Max(1f, designSize.y);
            Vector2 panelSize = new Vector2(width, height);
            Vector2 design = new Vector2(designWidth, designHeight);
            float scale = Mathf.Max(0.01f, Mathf.Min(width / designWidth, height / designHeight));
            Vector2 offset = (panelSize - design * scale) * .5f;
            bool resized = panelSize != lastPanelSize;
            if (resized)
            {
                stage.style.left = offset.x;
                stage.style.top = offset.y;
                stage.style.scale = new Scale(new Vector3(scale, scale, 1));
                backdrop.style.left = -offset.x / scale;
                backdrop.style.top = -offset.y / scale;
                backdrop.style.width = width / scale;
                backdrop.style.height = height / scale;
                lastPanelSize = panelSize;
            }
            Vector2 screenCenter = design * .5f;
            Vector2 entryCenter = screenCenter;
            float entryZoom = animationSettings.zoomedScale;
            if (transitionRadiusViewportHeight > 0f)
            {
                float outlineRadius = snapshotCircle.radius + snapshotCircle.width * .5f;
                entryZoom = transitionRadiusViewportHeight * height / (outlineRadius * scale);
                Vector2 entryPanelPoint = new Vector2(transitionCenterViewport.x * width,
                    (1f - transitionCenterViewport.y) * height);
                entryCenter = (entryPanelPoint - offset) / scale;
            }
            float zoomProgress = animationSettings.Evaluate(animationSettings.zoomWindow);
            float zoom = Mathf.Lerp(entryZoom,
                animationSettings.restingScale, zoomProgress);
            float positionProgress = animationSettings.Evaluate(animationSettings.contentPositionWindow);
            Vector2 contentOffset = Vector2.Lerp(entryCenter - snapshotCircleCenter,
                Vector2.zero, positionProgress);
            if (!IsWarmingUp && mainUIAnimation != null && mainUIAnimation.isActiveAndEnabled)
            {
                float relativeScale = zoom / Mathf.Max(0.01f, entryZoom);
                Vector2 scaledHudCenter = screenCenter + (entryCenter - screenCenter) * relativeScale;
                mainUIAnimation.SetZoomPose(relativeScale, design,
                    snapshotCircleCenter + contentOffset - scaledHudCenter);
                mainUIAnimation.RevealAnimation(animationSettings.Evaluate(animationSettings.mainUIWindow));
            }
            if (!resized && lastAnimationProgress == animationSettings.Progress) return;
            lastAnimationProgress = animationSettings.Progress;
            zoomContent.style.scale = new Scale(new Vector3(zoom, zoom, 1));
            zoomContent.style.translate = new Translate(contentOffset.x, contentOffset.y);
            float circleProgress = animationSettings.Evaluate(animationSettings.circleWindow);
            float arcProgress = animationSettings.Evaluate(animationSettings.arcWindow);
            float lineProgress = animationSettings.Evaluate(animationSettings.lineWindow);
            float photoProgress = animationSettings.Evaluate(animationSettings.photoWindow);
            float textProgress = animationSettings.Evaluate(animationSettings.textWindow);
            float snapshotImgProgress = animationSettings.Evaluate(animationSettings.snapshotImgWindow);
            backdrop.style.opacity = circleProgress;
            vectors.style.opacity = circleProgress;
            foreach (var element in arcs) element.Reveal(arcProgress);
            foreach (var element in lines) element.Reveal(lineProgress);
            photo.style.opacity = photoProgress;
            textContent.style.opacity = textProgress;
            snapshotCircle.style.opacity=circleProgress;
            snapshotCloseBadge.style.opacity=circleProgress;
            snapshotImg.style.opacity=snapshotImgProgress;
        }

        private void UpdateUnlockPulse()
        {
            var star = root.Q("catalog-new-star");
            star.style.scale = new Scale(Vector3.one);
            star.style.opacity = currentResult.ShowCatalogStar
                ? AnimalGame.MainUI.Inventory.InventoryController.EvaluateNewItemStarOpacity(
                    Time.unscaledTime, AnimalGame.MainUI.MainUI.Active.NewItemBlinkPeriod) : 1f;
            if (feedbackBadge == null) return;
            feedbackElapsed += Time.unscaledDeltaTime;
            ApplyButtonFeedback();
        }

        public void PlayButtonFeedback(string badgeName)
        {
            if (!showing || IsWarmingUp) return;
            if (feedbackBadge != null) feedbackBadge.style.scale = new Scale(Vector3.one);
            feedbackBadge = root.Q(badgeName);
            feedbackElapsed = 0f;
            ApplyButtonFeedback();
        }

        private void ApplyButtonFeedback()
        {
            bool rippleVisible = PhotoUnlockPulse.EvaluatePress(feedbackElapsed, out float badgeScale, out float expansion);
            feedbackBadge.style.scale = new Scale(Vector3.one * badgeScale);
            unlockPulse.style.display = rippleVisible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!rippleVisible) { feedbackBadge = null; return; }
            Vector2 center = feedbackBadge.ChangeCoordinatesTo(unlockPulse, feedbackBadge.layout.size * .5f);
            unlockPulse.SetPulse(center, feedbackBadge.layout.width * .5f - 2f, PhotoUnlockPulse.MaximumRadius, expansion);
        }

        private void UpdateTilt()
        {
            if (AnimalGame.Animals.UI.AnimalArchiveUI.BlocksGameplay) return;
            Vector2 input = Vector2.zero;
            bool gamepadConnected = false;
            bool takeControl = false;
#if ENABLE_INPUT_SYSTEM
            foreach (Gamepad pad in Gamepad.all)
            {
                if (!pad.added) continue;
                gamepadConnected = true;
                Vector2 value = pad.rightStick.ReadValue();
                if (value.sqrMagnitude > input.sqrMagnitude) input = value;
            }
#endif
            if (!gamepadConnected)
            {
                input = AdaptiveLegacyGamepadInput.ReadRightStick();
                gamepadConnected = AdaptiveLegacyGamepadInput.HasConnectedGamepad;
            }
            if (gamepadConnected)
            {
                float magnitude = input.magnitude;
                takeControl = magnitude > stickDeadZone;
                input = magnitude <= stickDeadZone ? Vector2.zero
                    : input.normalized * Mathf.InverseLerp(stickDeadZone, 1, magnitude);
            }
            else
            {
                Vector2 mouse = Vector2.zero;
#if ENABLE_LEGACY_INPUT_MANAGER
                mouse = Input.mousePosition;
#endif
#if ENABLE_INPUT_SYSTEM
                if (Mouse.current != null) mouse = Mouse.current.position.ReadValue();
#endif
                takeControl = hasMousePosition && (mouse - previousMousePosition).sqrMagnitude > 1f;
                previousMousePosition = mouse;
                hasMousePosition = true;
                Vector2 point = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(mouse.x, Screen.height - mouse.y));
                Rect bounds = photo.worldBound;
                input = new Vector2(Mathf.Clamp((point.x - bounds.center.x) / (bounds.width * 0.5f), -1, 1),
                    Mathf.Clamp((bounds.center.y - point.y) / (bounds.height * 0.5f), -1, 1));
            }
            float maximumTilt = MaximumTiltDegrees;
            Vector2 target = new Vector2(
                MapTilt(-input.y, restingTiltDegrees.x, maximumTilt),
                MapTilt(input.x, restingTiltDegrees.y, maximumTilt));
            if (idleTilt.TryGetTarget(takeControl, Time.unscaledDeltaTime, restingTiltDegrees, out Vector2 automatic))
                target = automatic;
            Vector2 next = Vector2.Lerp(tilt, target, 1 - Mathf.Exp(-tiltResponse * Time.unscaledDeltaTime));
            if ((next - tilt).sqrMagnitude < 0.000001f) return;
            tilt = next;
            RenderCard();
        }

        private static float MapTilt(float input, float restingTilt, float maximumTilt)
        {
            return input < 0
                ? Mathf.Lerp(restingTilt, -maximumTilt, -input)
                : Mathf.Lerp(restingTilt, maximumTilt, input);
        }

        private void RenderCard()
        {
            cardMaterial.SetVector("_Tilt", new Vector4(tilt.x * Mathf.Deg2Rad, tilt.y * Mathf.Deg2Rad, 0, 0));
            Blit(photoSource, cardOutput, cardMaterial);
        }

        private static void Blit(Texture source, RenderTexture target, Material material)
        {
            RenderTexture previous = RenderTexture.active;
            bool previousSRGBWrite = GL.sRGBWrite;
            try
            {
                GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear && target.sRGB;
                Graphics.Blit(source, target, material);
            }
            finally
            {
                RenderTexture.active = previous;
                GL.sRGBWrite = previousSRGBWrite;
            }
        }

        private static RenderTexture CreateOutput(string label, int size)
        {
            var texture = new RenderTexture(Mathf.Clamp(size, 128, 2048), Mathf.Clamp(size, 128, 2048), 0, RenderTextureFormat.ARGB32)
            { name = label, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear };
            if (!texture.Create())
            {
                Destroy(texture);
                throw new InvalidOperationException($"Could not allocate {label} texture.");
            }
            return texture;
        }

        private void ReleaseTextures()
        {
            if (photoImage != null) photoImage.image = null;
            if (snapshotImage != null) snapshotImage.image = null;
            if (cardOutput != null) { cardOutput.Release(); Destroy(cardOutput); }
            if (circleOutput != null) { circleOutput.Release(); Destroy(circleOutput); }
            if (cardMaterial != null) Destroy(cardMaterial);
            if (circleMaterial != null) Destroy(circleMaterial);
            AnimalPhotoProcessing.Release(processedPhoto);
            processedPhoto = null;
            cardOutput = circleOutput = null;
            cardMaterial = circleMaterial = null;
            photoSource = contourSource = null;
        }

        private void OnDisable() => HideImmediately();
        private void OnDestroy()
        {
            RestoreBalanceDisplay();
            ReleaseTextures();
        }
    }
}
