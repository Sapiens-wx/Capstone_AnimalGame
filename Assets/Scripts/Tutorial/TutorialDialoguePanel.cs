using System;
using AnimalGame.MainUI;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using UnityEngine;
using UnityEngine.UIElements;
using static AnimalGame.MainUI.SideHudCard;

namespace AnimalGame.Tutorial
{
    /// <summary>
    /// Scene-owned tutorial presentation. It neither advances lessons nor owns gameplay input or pause.
    /// All visual resources and the document are created as children and released with this component.
    /// </summary>
    [DefaultExecutionOrder(1800)]
    [DisallowMultipleComponent]
    public sealed class TutorialDialoguePanel : MonoBehaviour
    {
        [Tooltip("Optional; copied at runtime. The shared HUD settings are never changed.")]
        [SerializeField] private PanelSettings panelSettingsTemplate;
        [Tooltip("Optional CJK-capable font. Windows uses Microsoft YaHei when this is unassigned.")]
        [SerializeField] private Font dialogueFont;
        [SerializeField] private bool startCollapsed;

        private GameObject documentObject;
        private UIDocument document;
        private PanelSettings runtimeSettings;
        private Font runtimeFont;
        private VisualElement root, expanded, collapsedTab, progressFill, statusDot, continueBanner;
        private PanelFrame frame;
        private ScanStarGlyph controlStar;
        private DpadGlyphElement controlDpad, collapseDpad, toggleHintDpad;
        private VisualElement controlBadge;
        private RecoveryStickGuide recoveryStickGuide;
        private RecoveryInwardGuide recoveryInwardGuide;
        private Label titleLabel, messageLabel, controlLabel, actionLabel, detailLabel;
        private Label statusLabel, chapterLabel, tabProgressLabel, percentLabel;
        private Label headerLabel, currentLessonLabel, currentActionLabel, toggleHintLabel;
        private Label tabHintLabel, guideLabel;
        private Label lessonHintLabel;
        private Label continueLabel;
        private bool continueReady;
        private int continueReadyFrame;
        private int reopenedFrame;
        private string continuePrompt = "Press A to continue";
        private VisualElement collapseControl;
        private TutorialPanelText panelText = new TutorialPanelText();
        private string lessonHint = string.Empty;
        private string contextLabel = string.Empty;
        private bool visible = true;
        private bool showDuringPhotoMode;
        private bool showDuringTutorialPause;
        private bool showDuringInventory;
        private bool collapseEnabled = true;
        private bool recoveryGuideRequested, recoveryGuideIsBracing, recoveryGuideCorrect;
        private Vector2 recoveryTargetLocal, recoveryInputLocal, recoveryBodyPosition, recoveryBalancePosition;
        private bool collapsed;
        private bool successful;
        private float progress;
        private int chapter = 1, chapters = 8;
        private string title = "Driving Practice", message = "Let's practice driving your robot. Follow each prompt to get started.";
        private string controlGlyph = "L", action = "Push left stick", detail = "Follow the prompts", status = "Awaiting input";

        public bool IsCollapsed => collapsed;
        public bool IsVisible => visible;
        public UIDocument Document => document;
        public VisualElement Root => root;
        public bool CanContinue => continueReady && visible && !collapsed && isActiveAndEnabled;
        public bool ContinueWasPresented => CanContinue && Time.frameCount > continueReadyFrame && Time.frameCount > reopenedFrame;
        public bool ShowDuringPhotoMode => showDuringPhotoMode;
        public bool ShowDuringTutorialPause => showDuringTutorialPause;
        public bool ShowDuringInventory => showDuringInventory;
        public bool CollapseEnabled => collapseEnabled;
        public bool IsRecoveryDirectionGuideVisible => recoveryGuideRequested && visible && !collapsed
            && root != null && root.style.display.value != DisplayStyle.None;
        public bool RecoveryGuideIsBracing => recoveryGuideIsBracing;
        public Vector2 RecoveryStickTargetDirection => recoveryTargetLocal;
        public event Action<bool> CollapsedChanged;

        /// <summary>Content only; presentation visibility and confirmation input are restored separately.</summary>
        public sealed class ContentSnapshot
        {
            internal string Title, Message, ControlGlyph, Action, Detail, Status, ContextLabel, LessonHint;
            internal int Chapter, Chapters;
            internal float Progress;
            internal bool Successful, ShowDuringPhotoMode;
            internal TutorialPanelText PanelText;
        }

        public ContentSnapshot CaptureContent() => new ContentSnapshot
        {
            Title = title, Message = message, ControlGlyph = controlGlyph, Action = action,
            Detail = detail, Status = status, ContextLabel = contextLabel, LessonHint = lessonHint,
            Chapter = chapter, Chapters = chapters, Progress = progress,
            Successful = successful, ShowDuringPhotoMode = showDuringPhotoMode, PanelText = panelText
        };

        public void RestoreContent(ContentSnapshot snapshot)
        {
            if (snapshot == null) return;
            ClearRecoveryDirectionGuide();
            title = snapshot.Title; message = snapshot.Message; controlGlyph = snapshot.ControlGlyph;
            action = snapshot.Action; detail = snapshot.Detail; status = snapshot.Status;
            contextLabel = snapshot.ContextLabel; lessonHint = snapshot.LessonHint;
            chapter = snapshot.Chapter; chapters = snapshot.Chapters; panelText = snapshot.PanelText;
            showDuringPhotoMode = snapshot.ShowDuringPhotoMode;
            // A content snapshot cannot retain permission to display over a later pause.
            showDuringTutorialPause = false;
            showDuringInventory = false;
            SetCollapseEnabled(true);
            SetContinuePrompt(false);
            RefreshPanelText(); RefreshContent(); RefreshLessonHint();
            SetProgress(snapshot.Progress); SetSuccess(snapshot.Successful); RefreshVisibility();
        }

        private void Awake()
        {
            collapsed = startCollapsed || AnimalGame.AnimalDebug.DebugUI.BlocksOtherPanels;
            BuildDocument();
        }

        private void OnEnable()
        {
            if (documentObject != null) documentObject.SetActive(true);
            TutorialContinueInput.Register(this);
        }

        private void OnDisable()
        {
            ClearRecoveryDirectionGuide();
            if (documentObject != null) documentObject.SetActive(false);
            TutorialContinueInput.Unregister(this);
        }

        /// <summary>A completed action stays on its own card until the player confirms it.</summary>
        public void SetContinuePrompt(bool ready, string text = null)
        {
            if (ready && !continueReady) continueReadyFrame = Time.frameCount;
            continueReady = ready;
            continuePrompt = text ?? "Press A to continue";
            RefreshContinuePrompt();
        }

        /// <summary>Replace the current instruction. New content keeps the player's collapsed preference.</summary>
        public void SetContent(string title, string message, string controlGlyph, string action,
            string detail, string status, int chapter = 1, int chapters = 8)
        {
            ClearRecoveryDirectionGuide();
            this.title = title ?? string.Empty;
            this.message = message ?? string.Empty;
            this.controlGlyph = controlGlyph ?? string.Empty;
            this.action = action ?? string.Empty;
            this.detail = detail ?? string.Empty;
            this.status = status ?? string.Empty;
            this.chapters = Mathf.Max(1, chapters);
            this.chapter = Mathf.Clamp(chapter, 1, this.chapters);
            contextLabel = string.Empty;
            RefreshContent();
        }

        /// <summary>A temporary contextual lesson replaces the numeric chapter without changing the main sequence.</summary>
        public void SetContextLabel(string value)
        {
            contextLabel = value ?? string.Empty;
            RefreshChapterLabels();
        }

        public void SetProgress(float normalized)
        {
            progress = Mathf.Clamp01(normalized);
            if (progressFill != null) progressFill.style.width = Length.Percent(progress * 100f);
            if (percentLabel != null) percentLabel.text = Mathf.RoundToInt(progress * 100f) + "%";
            if (!string.IsNullOrEmpty(contextLabel)) RefreshChapterLabels();
        }

        /// <summary>Update fixed panel copy without replacing the document or any lesson/fold state.</summary>
        public void SetPanelText(TutorialPanelText text)
        {
            panelText = text ?? new TutorialPanelText();
            RefreshPanelText();
        }

        /// <summary>Show an optional chapter-specific reminder without changing the standard footer.</summary>
        public void SetLessonHint(string text)
        {
            lessonHint = text ?? string.Empty;
            RefreshLessonHint();
        }

        public void SetSuccess(bool value)
        {
            successful = value;
            if (statusLabel != null) statusLabel.style.color = successful ? Gold : Muted;
            if (frame != null) { frame.Successful = value; frame.MarkDirtyRepaint(); }
        }

        public void SetVisible(bool value)
        {
            if (!value) ClearRecoveryDirectionGuide();
            if (value && !collapsed && AnimalGame.AnimalDebug.DebugUI.BlocksOtherPanels) SetCollapsed(true);
            if (value && !visible) reopenedFrame = Time.frameCount;
            visible = value;
            RefreshVisibility();
        }

        public void SetPhotoModeVisible(bool value)
        {
            showDuringPhotoMode = value;
            RefreshVisibility();
        }

        /// <summary>Only this scene's owned landing lesson can remain visible during its world pause.</summary>
        public void SetTutorialPauseVisible(bool value)
        {
            showDuringTutorialPause = value;
            RefreshVisibility();
        }

        /// <summary>Only the active recycling inventory steps may display over the inventory's owned pause.</summary>
        public void SetInventoryTutorialVisible(bool value)
        {
            showDuringInventory = value;
            RefreshVisibility();
        }

        public void SetCollapseEnabled(bool value)
        {
            collapseEnabled = value;
            if (!value) SetCollapsed(false);
            RefreshCollapseControls();
        }

        /// <summary>The stick uses controller-local coordinates; the world cue receives camera-projected panel positions.</summary>
        public void SetRecoveryDirectionGuide(bool visible, bool isBracing, Vector2 braceLocal,
            Vector2 effortLocal, Vector2 inputLocal, bool supportCorrect, bool effortCorrect,
            Vector2 bodyPanelPosition, Vector2 balancePanelPosition)
        {
            Vector2 target = isBracing ? braceLocal : effortLocal;
            if (!visible || !Finite(target) || target.sqrMagnitude < .000001f)
            { ClearRecoveryDirectionGuide(); return; }
            recoveryGuideRequested = true;
            recoveryGuideIsBracing = isBracing;
            recoveryGuideCorrect = isBracing ? supportCorrect : effortCorrect;
            recoveryTargetLocal = target.normalized;
            recoveryInputLocal = Finite(inputLocal) ? Vector2.ClampMagnitude(inputLocal, 1f) : Vector2.zero;
            recoveryBodyPosition = bodyPanelPosition;
            recoveryBalancePosition = balancePanelPosition;
            RefreshRecoveryDirectionGuide();
        }

        private void ClearRecoveryDirectionGuide()
        {
            recoveryGuideRequested = false;
            recoveryGuideIsBracing = false;
            recoveryTargetLocal = recoveryInputLocal = Vector2.zero;
            RefreshRecoveryDirectionGuide();
        }

        private void RefreshRecoveryDirectionGuide()
        {
            bool show = IsRecoveryDirectionGuideVisible;
            if (recoveryStickGuide != null)
            {
                recoveryStickGuide.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                recoveryStickGuide.SetGuide(recoveryGuideIsBracing, recoveryTargetLocal, recoveryInputLocal, recoveryGuideCorrect);
            }
            if (recoveryInwardGuide != null)
            {
                bool positionsValid = Finite(recoveryBodyPosition) && Finite(recoveryBalancePosition);
                recoveryInwardGuide.style.display = show && !recoveryGuideIsBracing && positionsValid
                    ? DisplayStyle.Flex : DisplayStyle.None;
                recoveryInwardGuide.SetGuide(recoveryBodyPosition, recoveryBalancePosition);
            }
            RefreshControlVisibility(show);
        }

        private void RefreshControlVisibility(bool showingRecoveryGuide)
        {
            if (controlDpad == null) return;
            bool showDpad = controlDpad.Direction != Vector2.zero;
            DisplayStyle badgeDisplay = showingRecoveryGuide || showDpad ? DisplayStyle.None : DisplayStyle.Flex;
            controlBadge.style.display = badgeDisplay;
            controlLabel.style.display = badgeDisplay;
            controlStar.style.display = !showingRecoveryGuide && controlGlyph is "✧" or "✦"
                ? DisplayStyle.Flex : DisplayStyle.None;
            controlDpad.style.display = !showingRecoveryGuide && showDpad ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private static bool Finite(Vector2 value) => !float.IsNaN(value.x) && !float.IsInfinity(value.x)
            && !float.IsNaN(value.y) && !float.IsInfinity(value.y);

        public void ToggleCollapsed() => SetCollapsed(!collapsed);
        internal static bool WasCollapsePressedThisFrame() => AdaptiveLegacyGamepadInput.WasDpadDownPressedThisFrame();

        public void SetCollapsed(bool value)
        {
            if (value && !collapseEnabled) return;
            if (!value && AnimalGame.AnimalDebug.DebugUI.BlocksOtherPanels) return;
            if (collapsed == value) return;
            if (value) ClearRecoveryDirectionGuide();
            collapsed = value;
            if (!value) reopenedFrame = Time.frameCount;
            RefreshVisibility();
            CollapsedChanged?.Invoke(value);
        }

        private void BuildDocument()
        {
            // Use a private document and a private settings instance; this never changes MainUI's tree,
            // PanelSettings resource, time scale, cursor lock, EventSystem or action maps.
            PanelSettings template = panelSettingsTemplate != null ? panelSettingsTemplate
                : Resources.Load<PanelSettings>("UI/Main/MainUISetting");
            runtimeSettings = template != null ? Instantiate(template) : ScriptableObject.CreateInstance<PanelSettings>();
            runtimeSettings.name = "Tutorial Dialogue (Runtime Settings)";
            runtimeSettings.scaleMode = PanelScaleMode.ConstantPixelSize;
            runtimeSettings.scale = 1f;
            runtimeSettings.targetTexture = null;
            runtimeSettings.sortingOrder = 35;
            runtimeSettings.hideFlags = HideFlags.DontSave;

            documentObject = new GameObject("Tutorial Dialogue (Runtime)");
            documentObject.transform.SetParent(transform, false);
            document = documentObject.AddComponent<UIDocument>();
            document.panelSettings = runtimeSettings;
            document.sortingOrder = 0;
            BuildTree();
        }

        private void BuildTree()
        {
            root = document.rootVisualElement;
            root.Clear();
            root.pickingMode = PickingMode.Ignore;
            root.style.position = Position.Absolute;
            root.style.left = root.style.top = root.style.right = root.style.bottom = 0;
            root.style.overflow = Overflow.Hidden;

            Font font = dialogueFont != null ? dialogueFont : Resources.Load<Font>("UI/Font/Orbitron-Regular");
            if (font == null)
            {
                // This is scene-local and does not import or modify any project font resources.
                if (runtimeFont == null)
                    runtimeFont = Font.CreateDynamicFontFromOSFont(new[]
                    {
                        "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "Noto Sans CJK SC",
                        "PingFang SC", "Arial Unicode MS", "Arial"
                    }, 28);
                font = runtimeFont;
            }
            if (font != null) root.style.unityFontDefinition = FontDefinition.FromFont(font);

            recoveryInwardGuide = new RecoveryInwardGuide { name = "TutorialRecoveryInwardGuide" };
            FillParent(recoveryInwardGuide);
            root.Add(recoveryInwardGuide);

            expanded = new VisualElement { name = "TutorialPanel", pickingMode = PickingMode.Position };
            SetRect(expanded, 0, 0, PanelWidth, PanelHeight);
            expanded.style.transformOrigin = new TransformOrigin(0, 0, 0);
            // Only the card and its small collapsed tab participate in pointer picking.
            expanded.RegisterCallback<PointerDownEvent>(evt => evt.StopPropagation());
            root.Add(expanded);
            frame = new PanelFrame();
            FillParent(frame);
            expanded.Add(frame);

            var header = new VisualElement { name = "CollapseTutorial", pickingMode = PickingMode.Position,
                tooltip = panelText.CollapseTooltip };
            collapseControl = header;
            SetRect(header, 16, 16, PanelWidth - 32, 86);
            header.RegisterCallback<ClickEvent>(evt => { SetCollapsed(true); evt.StopPropagation(); });
            expanded.Add(header);
            headerLabel = AddLabel(header, panelText.Header, 11, 27, 244, 41, 27, Gold, true);
            headerLabel.name = "TutorialHeader";
            collapseDpad = new DpadGlyphElement { Direction = Vector2.down };
            SetRect(collapseDpad, 283, 17, 35, 35);
            header.Add(collapseDpad);
            // The existing space below the header fits a single optional reminder without moving
            // the lesson body, input instructions, standard D-pad footer, or the outer frame.
            lessonHintLabel = AddLabel(expanded, lessonHint, 27, 88, 301, 21, 14, Muted);
            lessonHintLabel.name = "TutorialLessonHint";

            AddLine(expanded, 27, 112, PanelWidth - 54, Divider);
            currentLessonLabel = AddLabel(expanded, panelText.CurrentLesson, 27, 128, 180, 26, 16, Muted);
            currentLessonLabel.name = "TutorialCurrentLesson";
            chapterLabel = AddLabel(expanded, "01 / 08", 221, 128, 107, 27, 18, Color.white);
            chapterLabel.name = "TutorialChapter";
            chapterLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            // Keep chapter metadata available to existing observers without rendering an extra row.
            currentLessonLabel.style.display = DisplayStyle.None;
            chapterLabel.style.display = DisplayStyle.None;
            titleLabel = AddLabel(expanded, title, 27, 125, 301, 48, 32, Gold, true);
            titleLabel.name = "TutorialTitle";
            messageLabel = AddLabel(expanded, message, 27, 193, 301, 137, 24, Color.white);
            messageLabel.name = "TutorialMessage";
            messageLabel.style.whiteSpace = WhiteSpace.Normal;
            AddLine(expanded, 27, 338, PanelWidth - 54, Divider);
            currentActionLabel = AddLabel(expanded, panelText.CurrentAction, 27, 352, 220, 26, 16, Muted);
            currentActionLabel.name = "TutorialCurrentAction";

            controlBadge = new ControlBadge();
            SetRect(controlBadge, 29, 382, 74, 70);
            expanded.Add(controlBadge);
            controlLabel = AddLabel(expanded, controlGlyph, 33, 384, 66, 65, 22, Color.white, true);
            controlLabel.name = "TutorialControl";
            controlLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            controlStar = new ScanStarGlyph { name = "TutorialControlStar" };
            SetRect(controlStar, 47, 399, 38, 38);
            expanded.Add(controlStar);
            controlDpad = new DpadGlyphElement { name = "TutorialControlDpad" };
            SetRect(controlDpad, 32, 384, 68, 68);
            expanded.Add(controlDpad);
            recoveryStickGuide = new RecoveryStickGuide { name = "TutorialRecoveryStickGuide" };
            SetRect(recoveryStickGuide, 29, 382, 74, 70);
            expanded.Add(recoveryStickGuide);
            actionLabel = AddLabel(expanded, action, 121, 383, 207, 34, 23, Color.white, true);
            actionLabel.name = "TutorialAction";
            detailLabel = AddLabel(expanded, detail, 121, 419, 207, 45, 16, Muted);
            detailLabel.name = "TutorialDetail";
            detailLabel.style.whiteSpace = WhiteSpace.Normal;
            statusDot = new VisualElement { pickingMode = PickingMode.Ignore };
            SetRect(statusDot, 28, 494, 9, 9);
            statusDot.style.backgroundColor = Gold;
            statusDot.style.borderTopLeftRadius = statusDot.style.borderTopRightRadius = 5;
            statusDot.style.borderBottomLeftRadius = statusDot.style.borderBottomRightRadius = 5;
            expanded.Add(statusDot);
            statusLabel = AddLabel(expanded, status, 47, 484, 231, 25, 17, Muted);
            statusLabel.name = "TutorialStatus";
            continueBanner = new VisualElement { name = "TutorialContinueBanner", pickingMode = PickingMode.Ignore };
            SetRect(continueBanner, 27, 476, 301, 54);
            expanded.Add(continueBanner);
            continueLabel = AddLabel(continueBanner, continuePrompt, 8, 6, 285, 42, 26, Gold, true);
            continueLabel.name = "TutorialContinuePrompt";
            continueLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            percentLabel = AddLabel(expanded, "0%", 280, 484, 47, 25, 16, Gold);
            percentLabel.style.unityTextAlign = TextAnchor.MiddleRight;
            var progressTrack = new VisualElement { pickingMode = PickingMode.Ignore };
            SetRect(progressTrack, 27, 534, 301, 2);
            progressTrack.style.backgroundColor = new Color(.5f, .5f, .5f, .3f);
            expanded.Add(progressTrack);
            progressFill = new VisualElement { pickingMode = PickingMode.Ignore };
            progressFill.style.height = 2;
            progressFill.style.backgroundColor = Gold;
            progressTrack.Add(progressFill);
            // This help has its own persistent row; lesson status/feedback never replaces it.
            toggleHintDpad = new DpadGlyphElement { name = "TutorialToggleDpad", Direction = Vector2.down };
            SetRect(toggleHintDpad, 23, 535, 28, 28);
            expanded.Add(toggleHintDpad);
            toggleHintLabel = AddLabel(expanded, panelText.CollapseHint, 52, 538, 276, 22, 15, Muted);
            toggleHintLabel.name = "TutorialToggleHint";

            collapsedTab = new VisualElement { name = "ExpandTutorial", pickingMode = PickingMode.Position,
                tooltip = panelText.ExpandTooltip };
            SetRect(collapsedTab, 0, 0, TabWidth, TabHeight);
            collapsedTab.style.transformOrigin = new TransformOrigin(0, 0, 0);
            collapsedTab.RegisterCallback<ClickEvent>(evt => { SetCollapsed(false); evt.StopPropagation(); });
            collapsedTab.RegisterCallback<PointerDownEvent>(evt => evt.StopPropagation());
            root.Add(collapsedTab);
            var tabFrame = new PanelFrame { IsTab = true };
            FillParent(tabFrame);
            collapsedTab.Add(tabFrame);
            var tabDpad = new DpadGlyphElement { name = "TutorialTabToggleDpad", Direction = Vector2.down };
            SetRect(tabDpad, 13, 6, 32, 32);
            collapsedTab.Add(tabDpad);
            tabHintLabel = AddLabel(collapsedTab, panelText.ExpandHint, 9, 36, 40, 20, 12, Muted);
            tabHintLabel.name = "TutorialTabToggleHint";
            tabHintLabel.style.unityTextAlign = TextAnchor.UpperCenter;
            guideLabel = AddLabel(collapsedTab, panelText.GuideLabel, 17, 58, 24, 93, 13, Gold, true);
            guideLabel.name = "TutorialGuideLabel";
            guideLabel.style.unityTextAlign = TextAnchor.UpperCenter;
            tabProgressLabel = AddLabel(collapsedTab, "01\n/08", 10, 162, 38, 45, 16, Color.white);
            tabProgressLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            RefreshPanelText();
            RefreshLessonHint();
            RefreshContent();
            RefreshContinuePrompt();
            SetProgress(progress);
            SetSuccess(successful);
            RefreshVisibility();
        }

        private void RefreshContent()
        {
            if (titleLabel == null) return;
            titleLabel.text = title;
            messageLabel.text = message;
            bool star = controlGlyph is "✧" or "✦";
            controlDpad.Direction = controlGlyph switch
            {
                "D-pad right" => Vector2.right,
                "D-pad left" => Vector2.left,
                _ => Vector2.zero
            };
            controlLabel.text = star || controlDpad.Direction != Vector2.zero ? string.Empty : controlGlyph;
            controlStar.Filled = controlGlyph == "✦";
            controlStar.MarkDirtyRepaint();
            RefreshControlVisibility(IsRecoveryDirectionGuideVisible);
            controlLabel.style.fontSize = controlGlyph.Length > 3 ? 17 : 22;
            actionLabel.text = action;
            detailLabel.text = detail;
            statusLabel.text = status;
            RefreshChapterLabels();
            RefreshContinuePrompt();
        }

        private void RefreshChapterLabels()
        {
            if (chapterLabel == null || tabProgressLabel == null) return;
            currentLessonLabel.style.width = string.IsNullOrEmpty(contextLabel) ? 180f : 301f;
            currentLessonLabel.text = string.IsNullOrEmpty(contextLabel) ? panelText.CurrentLesson : contextLabel;
            chapterLabel.style.display = DisplayStyle.None;
            chapterLabel.text = string.IsNullOrEmpty(contextLabel)
                ? chapter.ToString("00") + " / " + chapters.ToString("00") : string.Empty;
            tabProgressLabel.text = string.IsNullOrEmpty(contextLabel)
                ? chapter.ToString("00") + "\n/" + chapters.ToString("00")
                : Mathf.RoundToInt(progress * 100f) + "\n%";
        }

        private void RefreshContinuePrompt()
        {
            if (continueLabel == null || statusLabel == null) return;
            continueLabel.text = continuePrompt;
            continueLabel.style.display = continueReady ? DisplayStyle.Flex : DisplayStyle.None;
            if (continueBanner != null) continueBanner.style.display = continueReady ? DisplayStyle.Flex : DisplayStyle.None;
            statusLabel.style.display = continueReady ? DisplayStyle.None : DisplayStyle.Flex;
            if (statusDot != null) statusDot.style.display = continueReady ? DisplayStyle.None : DisplayStyle.Flex;
            if (percentLabel != null) percentLabel.style.display = continueReady ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void RefreshPanelText()
        {
            if (headerLabel == null) return;
            headerLabel.text = panelText.Header ?? string.Empty;
            currentLessonLabel.text = panelText.CurrentLesson ?? string.Empty;
            currentActionLabel.text = panelText.CurrentAction ?? string.Empty;
            toggleHintLabel.text = panelText.CollapseHint ?? string.Empty;
            tabHintLabel.text = panelText.ExpandHint ?? string.Empty;
            guideLabel.text = panelText.GuideLabel ?? string.Empty;
            collapseControl.tooltip = panelText.CollapseTooltip ?? string.Empty;
            collapsedTab.tooltip = panelText.ExpandTooltip ?? string.Empty;
            RefreshChapterLabels();
            RefreshCollapseControls();
        }

        private void RefreshCollapseControls()
        {
            if (toggleHintLabel != null) toggleHintLabel.style.display = collapseEnabled ? DisplayStyle.Flex : DisplayStyle.None;
            if (toggleHintDpad != null) toggleHintDpad.style.display = collapseEnabled ? DisplayStyle.Flex : DisplayStyle.None;
            if (collapseDpad != null) collapseDpad.style.display = collapseEnabled ? DisplayStyle.Flex : DisplayStyle.None;
            if (collapseControl != null) collapseControl.tooltip = collapseEnabled ? panelText.CollapseTooltip : string.Empty;
        }

        private void RefreshLessonHint()
        {
            if (lessonHintLabel == null) return;
            lessonHintLabel.text = lessonHint;
            lessonHintLabel.style.display = string.IsNullOrWhiteSpace(lessonHint) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void LateUpdate()
        {
            TutorialContinueInput.ObserveRelease();
            if (document == null) return;
            // UIDocument rebuilds its visual tree after re-enabling its GameObject.
            if (root != document.rootVisualElement || expanded == null || expanded.parent == null) BuildTree();
            RefreshVisibility();
            if (root == null) return;
            Vector2 size = root.layout.size;
            if (size.x <= 0 || size.y <= 0 || float.IsNaN(size.x) || float.IsNaN(size.y)) return;
            // Keep the authored card bounds and copy when a font has wider glyphs.
            // Only overflowing labels shrink; short replacement text restores its preferred size.
            FitText(titleLabel, 32, 24);
            FitText(messageLabel, 24, 18);
            FitText(actionLabel, 23, 16);
            FitText(detailLabel, 16, 13);
            FitText(statusLabel, 17, 12);
            FitText(continueLabel, 26, 22);
            float fit = ScreenFit(size);
            PositionPanel(expanded, size, fit);
            PositionTab(collapsedTab, size, fit);
        }

        private void RefreshVisibility()
        {
            if (root == null) return;
            var recovery = showDuringTutorialPause ? GetComponentInParent<TutorialTipOverLesson>() : null;
            bool tutorialPause = recovery != null && recovery.gameObject.scene == gameObject.scene
                && gameObject.scene.path == TutorialDrivingLesson.ScenePath && recovery.OwnsInertiaPause;
            var inventoryLesson = showDuringInventory ? GetComponentInParent<TutorialRecyclingLesson>() : null;
            var mainUi = AnimalGame.MainUI.MainUI.Active;
            bool menuPause = mainUi != null && mainUi.gameObject.scene == gameObject.scene && mainUi.IsPauseMenuActive;
            bool inventoryPause = inventoryLesson != null && inventoryLesson.IsInventoryTeaching
                && inventoryLesson.gameObject.scene == gameObject.scene && mainUi != null
                && mainUi.gameObject.scene == gameObject.scene && AnimalGame.MainUI.MainUI.BlocksGameplay
                && !menuPause
                && !TutorialTipOverLesson.BlocksMainline(gameObject);
            bool obscured = (!menuPause && ((Time.timeScale <= 0f && !tutorialPause && !inventoryPause)
                || (AnimalGame.MainUI.MainUI.BlocksGameplay && !inventoryPause)))
                || ((tutorialPause || inventoryPause) && AnimalGame.AnimalDebug.DebugUI.BlocksOtherPanels);
            HeightMapPlayerSceneBootstrap bootstrap = HeightMapPlayerSceneBootstrap.inst;
            if (bootstrap != null)
                obscured |= ((!showDuringPhotoMode || tutorialPause) && bootstrap.photoMode != null && bootstrap.photoMode.IsActive)
                    || (bootstrap.photoResultView != null && bootstrap.photoResultView.IsShowing);
            float pauseOpacity = menuPause ? mainUi.PauseHudOpacity : 1f;
            root.style.opacity = pauseOpacity;
            root.style.display = visible && !obscured && pauseOpacity > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            expanded.style.display = collapsed ? DisplayStyle.None : DisplayStyle.Flex;
            collapsedTab.style.display = collapsed ? DisplayStyle.Flex : DisplayStyle.None;
            RefreshRecoveryDirectionGuide();
        }

        private void OnDestroy()
        {
            TutorialContinueInput.Unregister(this);
            // PreviewScene checks also dispose this component outside Play mode. These three
            // objects are exclusively created by this component; template/font assets are not owned.
            DestroyOwned(documentObject);
            DestroyOwned(runtimeSettings);
            DestroyOwned(runtimeFont);
            documentObject = null;
            runtimeSettings = null;
            runtimeFont = null;
        }

        private static void DestroyOwned(UnityEngine.Object owned)
        {
            if (owned == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(owned);
            else UnityEngine.Object.DestroyImmediate(owned);
        }

        // Native four-point stars match the scan legend without relying on OS dingbat fonts.
        private sealed class ScanStarGlyph : VisualElement
        {
            public bool Filled;
            public ScanStarGlyph()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += context =>
                {
                    Painter2D p = context.painter2D;
                    p.strokeColor = p.fillColor = Gold;
                    p.lineWidth = 1.6f;
                    p.BeginPath(); p.MoveTo(new Vector2(19, 2));
                    p.BezierCurveTo(new Vector2(17, 14), new Vector2(14, 17), new Vector2(2, 19));
                    p.BezierCurveTo(new Vector2(14, 21), new Vector2(17, 24), new Vector2(19, 36));
                    p.BezierCurveTo(new Vector2(21, 24), new Vector2(24, 21), new Vector2(36, 19));
                    p.BezierCurveTo(new Vector2(24, 17), new Vector2(21, 14), new Vector2(19, 2));
                    p.ClosePath();
                    if (Filled) p.Fill(); else p.Stroke();
                };
            }
        }

        /// <summary>A continuous thumb-stick target in controller coordinates, with the player's actual input.</summary>
        private sealed class RecoveryStickGuide : VisualElement
        {
            private readonly Label stickLabel;
            private Vector2 targetLocal, inputLocal;
            private bool correct;

            public RecoveryStickGuide()
            {
                pickingMode = PickingMode.Ignore;
                stickLabel = AddLabel(this, "R", 2, 0, 17, 17, 12, Gold, true);
                stickLabel.name = "TutorialRecoveryStickLabel";
                RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
                generateVisualContent += Draw;
            }

            public void SetGuide(bool isBracing, Vector2 target, Vector2 input, bool aligned)
            {
                targetLocal = target;
                inputLocal = input;
                correct = aligned;
                stickLabel.text = isBracing ? "L" : "R";
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                if (contentRect.width <= 0f || contentRect.height <= 0f || targetLocal.sqrMagnitude < .000001f) return;
                Painter2D p = context.painter2D;
                Vector2 centre = new Vector2(37f, 36f);
                const float radius = 25f;
                p.strokeColor = Muted; p.lineWidth = 1.3f;
                p.BeginPath(); p.Arc(centre, radius, 0, 360); p.Stroke();
                p.strokeColor = new Color(1f, 1f, 1f, Muted.a * .6f);
                p.BeginPath(); p.Arc(centre, 5f, 0, 360); p.Stroke();

                // Controller up is positive Y, while UI Toolkit panel Y points down.
                Vector2 target = new Vector2(targetLocal.x, -targetLocal.y);
                Vector2 tip = centre + target * radius;
                Vector2 tangent = new Vector2(-target.y, target.x);
                p.strokeColor = Gold; p.lineWidth = 1.8f;
                Stroke(p, centre + target * 7f, tip);
                Stroke(p, tip - target * 7f + tangent * 4f, tip, tip - target * 7f - tangent * 4f);
                p.fillColor = Gold;
                p.BeginPath(); p.Arc(tip, 2.5f, 0, 360); p.Fill();

                Vector2 input = centre + new Vector2(inputLocal.x, -inputLocal.y) * radius;
                p.fillColor = inputLocal.sqrMagnitude < .04f ? Muted
                    : correct ? Color.white : new Color(.95f, .48f, .32f);
                p.BeginPath(); p.Arc(input, 3.8f, 0, 360); p.Fill();
            }
        }

        /// <summary>The desired movement of the outside balance point toward the body, projected by the owner camera.</summary>
        private sealed class RecoveryInwardGuide : VisualElement
        {
            private Vector2 bodyPosition, balancePosition;

            public RecoveryInwardGuide()
            {
                pickingMode = PickingMode.Ignore;
                RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
                generateVisualContent += Draw;
            }

            public void SetGuide(Vector2 body, Vector2 balance)
            {
                bodyPosition = body;
                balancePosition = balance;
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                if (contentRect.width <= 0f || contentRect.height <= 0f
                    || !Finite(bodyPosition) || !Finite(balancePosition)) return;
                float fit = Mathf.Min(contentRect.width / DesignWidth, contentRect.height / DesignHeight);
                Vector2 towardBody = bodyPosition - balancePosition;
                float distance = towardBody.magnitude;
                // Keep clear of both the balance point and the body; do not reverse the arrow near the centre.
                if (fit <= 0f || distance <= 42f * fit) return;
                Vector2 direction = towardBody / distance;
                Vector2 tangent = new Vector2(-direction.y, direction.x);
                Vector2 start = balancePosition + direction * (12f * fit);
                Vector2 tip = balancePosition + direction * Mathf.Min(78f * fit, distance - 24f * fit);
                Vector2 left = tip - direction * (10f * fit) + tangent * (5f * fit);
                Vector2 right = tip - direction * (10f * fit) - tangent * (5f * fit);
                Painter2D p = context.painter2D;
                p.strokeColor = new Color(0f, 0f, 0f, .85f); p.lineWidth = 5f * fit;
                Stroke(p, start, tip);
                Stroke(p, left, tip, right);
                p.strokeColor = Gold; p.lineWidth = 2f * fit;
                Stroke(p, start, tip);
                Stroke(p, left, tip, right);
            }
        }

        private sealed class ControlBadge : VisualElement
        {
            public ControlBadge()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += context =>
                {
                    Painter2D p = context.painter2D;
                    p.strokeColor = new Color(1f, 1f, 1f, 0.59f); p.lineWidth = 1.5f;
                    p.BeginPath(); p.Arc(new Vector2(37, 35), 32, 0, 360); p.Stroke();
                    p.strokeColor = Color.white; p.lineWidth = 1.8f;
                    p.BeginPath(); p.Arc(new Vector2(37, 35), 23, 0, 360); p.Stroke();
                    p.lineWidth = 1.5f;
                    Stroke(p, new Vector2(37, 0), new Vector2(37, 6));
                    Stroke(p, new Vector2(37, 64), new Vector2(37, 70));
                    Stroke(p, new Vector2(1, 35), new Vector2(8, 35));
                    Stroke(p, new Vector2(66, 35), new Vector2(73, 35));
                };
            }
        }
    }
}
