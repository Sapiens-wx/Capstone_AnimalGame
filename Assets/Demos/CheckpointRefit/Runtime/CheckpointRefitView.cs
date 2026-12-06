using System;
using System.Collections.Generic;
using AnimalGame.Animals;
using AnimalGame.Animals.UI;
using AnimalGame.MainUI;
using AnimalGame.RobotMap;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.Demos.CheckpointRefit
{
    /// <summary>
    /// Maintenance presentation. The terminal owns gameplay input, equipment, and repair transactions.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class CheckpointRefitView : MonoBehaviour
    {
        private static readonly string[] SlotNames = { "LEGS", "CAMERA", "BACK", "EXPANSION" };
        private const float GoalFaultIntroDuration = .5f;
        private const float GoalHoldReturnDuration = .22f;
        private static readonly Rect GoalHoldTarget = new Rect(380f, 334f, 1410f, 294f);
        private readonly Button[] slotButtons = new Button[4];
        private readonly Button[] moduleButtons = new Button[3];
        private readonly PhotoCameraDefinition[] cameraModules = new PhotoCameraDefinition[3];
        private readonly List<KeyValuePair<Button, Action>> clickHandlers = new List<KeyValuePair<Button, Action>>();
        private UIDocument document;
        private VisualElement boundRoot;
        private VisualElement screen;
        private VisualElement stage;
        private VisualElement content;
        private VisualElement repairContent;
        private VisualElement footer;
        private VisualElement refitFooterActions;
        private VisualElement tabs;
        private VisualElement tabSelection;
        private VisualElement tabSelectionBorder;
        private Button repairTab;
        private Button refitTab;
        private ArchiveButtonFeedback tabFeedback;
        private VisualElement inspectionModal;
        private CircularProgressElement repairIntegrityRing;
        private CircularProgressElement repairPowerRing;
        private Label repairIntegrity;
        private Label repairPower;
        private Label repairAfter;
        private Label repairCargo;
        private Label repairStorage;
        private Label repairTotal;
        private Label repairCost;
        private Label repairRemaining;
        private Label repairMessage;
        private Image repairIcon;
        private Button repairConfirm;
        private Label repairConfirmCaption;
        private ArchiveHoldCircleElement repairHold;
        private VisualElement goalFaultAlert, goalFaultFlash;
        private Button goalReprogramConfirm;
        private ArchiveHoldCircleElement goalReprogramHold;
        private VisualElement goalHoldFocus, goalHoldBlackout, goalHoldStage, goalHoldBar, goalHoldContents;
        private ArchiveHoldCircleElement goalHoldFocusRing;
        private float goalHoldVisualProgress;
        private float goalFaultIntro;
        private bool repairTutorialPending;
        private int repairPointerId = -1;
        private Label prompt;
        private Label checkpoint;
        private Label libraryLabel;
        private Label moduleId;
        private Label modalCode;
        private Label detailTitle;
        private Label descriptionText;
        private Label equipHint;
        private Label modalTitle;
        private Label modalCaption;
        private Label photoExpand;
        private Label noData;
        private Label modalNoData;
        private RefitModulePreviewElement inspectionPreview;
        private RefitModulePreviewElement modalPreview;
        private Image playerPreview;
        private Label previewCaption;
        private Button inspectButton;
        private Button inspectFooterButton;
        private Button equipButton;
        private Button equipFooterButton;
        private Button inspectionCloseButton;
        private RefitCameraEquipment cameraEquipment;
        private RobotMover player;
        private PhotoCameraDefinition zoomLens300;
        private PhotoCameraDefinition damagedPrime50;
        private PhotoCameraDefinition displayedInstalledCamera;
        private bool refitLocked;

        public event Action CloseRequested;
        public event Action EquipRequested;
        public bool IsVisible { get; private set; }
        public bool IsInspectionOpen { get; private set; }
        public bool IsRepairPage { get; private set; }
        public bool IsPageSwitchPending => tabFeedback?.IsWaitingForAction ?? false;
        public bool IsRepairPointerHeld => repairPointerId >= 0;
        internal bool IsGoalReprogrammingRequired { get; private set; }
        public int SelectedSlotIndex { get; private set; }
        public int SelectedModuleIndex { get; private set; }
        public int SlotCount => SlotNames.Length;
        public int ModuleCount => moduleButtons.Length;
        public bool IsSelectedModuleAvailable => IsModuleAvailable(SelectedSlotIndex, SelectedModuleIndex);
        public bool IsSelectedModuleInstalled => IsModuleInstalled(SelectedSlotIndex, SelectedModuleIndex);
        public PhotoCameraDefinition SelectedCamera => SelectedSlotIndex == 1 ? GetCameraModule(SelectedModuleIndex) : null;
        public RobotLegType SelectedLegs => (RobotLegType)SelectedModuleIndex;
        public RobotBackModule SelectedBackModule => GetBackModule(SelectedModuleIndex);
        public RobotExpansionModule SelectedExpansionModule => GetExpansionModule(SelectedModuleIndex);
        public UIDocument Document => document != null ? document : (document = GetComponent<UIDocument>());
        internal VisualElement ScreenElement => screen;

        public void BindEquipment(RobotMover owner, RefitCameraEquipment equipment, PhotoCameraDefinition zoomCamera, PhotoCameraDefinition damagedCamera)
        {
            if (player != owner)
            {
                SelectedSlotIndex = 0;
                SelectedModuleIndex = (int)owner.EquippedLegs;
            }
            player = owner;
            cameraEquipment = equipment;
            zoomLens300 = zoomCamera;
            damagedPrime50 = damagedCamera;
            RefreshSelection();
        }

        public PhotoCameraDefinition GetCameraModule(int index)
            => index >= 0 && index < cameraModules.Length ? cameraModules[index] : null;

        public bool IsModuleAvailable(int slotIndex, int moduleIndex)
        {
            if (slotIndex == 0) return player != null && (moduleIndex == (int)RobotLegType.Tracks || moduleIndex == (int)RobotLegType.Spider);
            if (slotIndex is 2 or 3) return player != null && moduleIndex is 0 or 1;
            if (slotIndex != 1) return false;
            var camera = GetCameraModule(moduleIndex);
            return camera != null && (camera == zoomLens300 || (cameraEquipment != null && cameraEquipment.IsUnlocked(camera)));
        }

        public bool IsModuleInstalled(int slotIndex, int moduleIndex)
        {
            if (slotIndex == 0) return player != null && (int)player.EquippedLegs == moduleIndex;
            if (slotIndex == 2) return IsModuleAvailable(slotIndex, moduleIndex) && player.EquippedBackModule == GetBackModule(moduleIndex);
            if (slotIndex == 3) return IsModuleAvailable(slotIndex, moduleIndex) && player.EquippedExpansionModule == GetExpansionModule(moduleIndex);
            return slotIndex == 1 && cameraEquipment != null && cameraEquipment.IsInstalled(GetCameraModule(moduleIndex));
        }

        public void RequestEquipSelected()
        {
            if (!CanUseRefit || !CanEquipSelection) return;
            EquipRequested?.Invoke();
        }

        public void RefreshEquipment() => RefreshSelection();

        private Button ActiveRepairButton => IsGoalReprogrammingRequired ? goalReprogramConfirm : repairConfirm;
        private bool CanUseRefit => IsVisible && !IsInspectionOpen && !IsRepairPage && !IsPageSwitchPending;

        private bool CanEquipSelection => IsSelectedModuleAvailable && !IsSelectedModuleInstalled
            && (SelectedSlotIndex != 1 || (cameraEquipment != null && cameraEquipment.IsAvailable));

        private void OnEnable()
        {
            if (EnsureBound() && !IsVisible) Hide();
        }

        private void OnDisable()
        {
            Hide();
        }

        private void OnDestroy()
        {
            Unbind();
        }

        private void LateUpdate()
        {
            if (!IsVisible) return;
            if (IsRepairPage && repairTutorialPending) repairConfirm.MarkDirtyRepaint();
            if (IsGoalReprogrammingRequired)
            {
                goalReprogramConfirm.MarkDirtyRepaint();
                if (goalHoldVisualProgress > goalReprogramHold.Progress)
                    SetGoalHoldFocus(Mathf.MoveTowards(goalHoldVisualProgress, goalReprogramHold.Progress,
                        Time.unscaledDeltaTime / GoalHoldReturnDuration));
                if (goalFaultIntro < GoalFaultIntroDuration)
                {
                    goalFaultIntro = Mathf.Min(goalFaultIntro + Time.unscaledDeltaTime, GoalFaultIntroDuration);
                    ApplyGoalFaultIntro();
                }
            }
            var installed = cameraEquipment != null ? cameraEquipment.CurrentCamera : null;
            if (installed != displayedInstalledCamera) RefreshEquipment();
        }

        public void Show(string checkpointName, string checkpointId, bool refitLocked = false)
        {
            if (!EnsureBound()) return;
            checkpoint.text = (string.IsNullOrWhiteSpace(checkpointName) ? "MAINTENANCE CHECKPOINT" : checkpointName.ToUpperInvariant())
                + " / " + (string.IsNullOrWhiteSpace(checkpointId) ? "DEMO-01" : checkpointId.ToUpperInvariant());
            IsVisible = true;
            IsInspectionOpen = false;
            this.refitLocked = refitLocked;
            IsRepairPage = refitLocked;
            screen.style.display = DisplayStyle.Flex;
            inspectionModal.style.display = DisplayStyle.None;
            SetInspectionControlsEnabled(true);
            SetPrompt(string.Empty, false);
            RefreshPage();
            RefreshSelection();
            FitStage();
            if (IsRepairPage) repairTab.Focus();
            else moduleButtons[SelectedModuleIndex]?.Focus();
        }

        public void Hide()
        {
            tabFeedback?.Stop();
            ReleaseRepairPointer();
            SetRepairHoldProgress(0);
            SetGoalReprogrammingRequired(false);
            SetRepairShake(Vector2.zero);
            if (repairTutorialPending)
            {
                repairTutorialPending = false;
                repairConfirm.MarkDirtyRepaint();
            }
            IsVisible = false;
            IsInspectionOpen = false;
            IsRepairPage = false;
            if (screen != null) screen.style.display = DisplayStyle.None;
            if (inspectionModal != null) inspectionModal.style.display = DisplayStyle.None;
            SetInspectionControlsEnabled(true);
            if (prompt != null) prompt.style.display = DisplayStyle.None;
        }

        public bool RequestPage(bool repair)
        {
            if (!IsVisible || IsInspectionOpen || IsGoalReprogrammingRequired || IsPageSwitchPending
                || repair == IsRepairPage || (!repair && refitLocked)) return false;
            ReleaseRepairPointer();
            SetRepairHoldProgress(0);
            tabFeedback.Run((repair ? repairTab : refitTab).name, () =>
            {
                IsRepairPage = repair;
                RefreshPage();
                if (repair) repairTab.Focus();
                else moduleButtons[SelectedModuleIndex]?.Focus();
            });
            return true;
        }

        public void SetRepairStatus(float integrity, float power, float afterIntegrity, int cargo, int? storage,
            int cost, Sprite icon, bool canRepair, string message, bool showTutorial = false,
            bool requireGoalReprogramming = false)
        {
            if (!EnsureBound()) return;
            int total = cargo + storage.GetValueOrDefault();
            repairIntegrityRing.SetProgress(integrity);
            repairIntegrityRing.SetPreviewProgress(afterIntegrity);
            repairPowerRing.SetProgress(power);
            repairIntegrity.text = FormatPercent(integrity);
            repairPower.text = FormatPercent(power);
            repairAfter.text = FormatPercent(afterIntegrity);
            repairCargo.text = cargo.ToString();
            repairStorage.text = storage?.ToString() ?? "\u2014";
            repairStorage.tooltip = storage.HasValue ? null : "Storage unavailable";
            repairTotal.text = total.ToString();
            repairCost.text = cost > 0 ? "\u2212" + cost : "0";
            repairRemaining.text = total >= cost ? (total - cost).ToString() : "\u2014";
            bool showRepairHint = showTutorial && canRepair;
            bool showScrapHint = showTutorial && !canRepair && integrity < 1f && total < cost;
            repairConfirmCaption.text = showRepairHint ? "HOLD TO REPAIR WITH METAL SCRAP" : "HOLD TO REPAIR";
            repairConfirmCaption.EnableInClassList("repair-tutorial-hint", showRepairHint);
            repairMessage.text = showScrapHint ? "RECYCLE WASTE TO GET METAL SCRAP" : message ?? string.Empty;
            repairMessage.EnableInClassList("repair-tutorial-hint", showScrapHint);
            repairTutorialPending = showTutorial;
            repairConfirm.MarkDirtyRepaint();
            repairIcon.sprite = icon;
            if (!canRepair)
            {
                ReleaseRepairPointer();
                SetRepairHoldProgress(0);
            }
            repairConfirm.SetEnabled(canRepair && !requireGoalReprogramming);
            SetGoalReprogrammingRequired(requireGoalReprogramming);
        }

        private void SetGoalReprogrammingRequired(bool required)
        {
            if (required == IsGoalReprogrammingRequired) return;
            ReleaseRepairPointer();
            SetRepairHoldProgress(0f);
            IsGoalReprogrammingRequired = required;
            repairMessage.style.display = required ? DisplayStyle.None : DisplayStyle.Flex;
            goalFaultAlert.style.display = required ? DisplayStyle.Flex : DisplayStyle.None;
            goalReprogramConfirm.style.display = required ? DisplayStyle.Flex : DisplayStyle.None;
            SetGoalHoldFocus(0f);
            tabs.SetEnabled(!required);
            footer.SetEnabled(!required);
            if (required)
            {
                goalFaultIntro = 0f;
                ApplyGoalFaultIntro();
                FocusGoalReprogramming();
            }
        }

        private void ApplyGoalFaultIntro()
        {
            float arrival = Mathf.SmoothStep(0f, 1f, goalFaultIntro / .16f);
            goalFaultAlert.style.translate = new Translate(0f, -9f * (1f - arrival));
            // Two short flashes draw attention to the fault. The alert stays legible after they settle.
            float firstFlash = 1f - Mathf.Clamp01(goalFaultIntro / .23f);
            float secondFlash = Mathf.Clamp01(1f - Mathf.Abs(goalFaultIntro - .36f) / .13f);
            goalFaultFlash.style.opacity = Mathf.Max(firstFlash * .29f, secondFlash * .18f);
        }

        internal void FocusGoalReprogramming() => goalReprogramConfirm.Focus();

        public void SetRepairHoldProgress(float progress)
        {
            ArchiveHoldCircleElement hold = IsGoalReprogrammingRequired ? goalReprogramHold : repairHold;
            if (hold != null && hold.Progress != progress) hold.Progress = progress;
            if (!IsGoalReprogrammingRequired) return;

            goalHoldFocusRing.Progress = progress;
            if (progress > goalHoldVisualProgress) SetGoalHoldFocus(progress);
        }

        internal void SetGoalHoldBarOpacity(float opacity) => goalHoldBar.style.opacity = opacity;

        private void SetGoalHoldFocus(float progress)
        {
            goalHoldVisualProgress = progress;
            bool active = progress > 0f;
            goalHoldFocus.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
            goalReprogramConfirm.style.opacity = active ? new StyleFloat(0f) : new StyleFloat(StyleKeyword.Null);
            if (!active)
            {
                SetGoalHoldBarOpacity(1f);
                return;
            }

            // The original control keeps its focus and hit area while this copy moves.
            Rect source = goalReprogramConfirm.parent.ChangeCoordinatesTo(stage, goalReprogramConfirm.layout);
            float t = Mathf.SmoothStep(0f, 1f, progress);
            Vector2 position = Vector2.Lerp(source.min, GoalHoldTarget.min, t);
            Vector2 size = Vector2.Lerp(source.size, GoalHoldTarget.size, t);
            goalHoldBar.style.left = position.x;
            goalHoldBar.style.top = position.y;
            goalHoldBar.style.width = size.x;
            goalHoldBar.style.height = size.y;
            float scale = Mathf.Lerp(1f, 1.9f, t);
            goalHoldBar.style.paddingLeft = 18f * scale;
            goalHoldContents.style.scale = new Scale(new Vector3(scale, scale, 1f));
            goalHoldBlackout.style.opacity = t;
        }

        internal void SetRepairShake(Vector2 designOffset)
        {
            if (stage == null) return;
            Vector2 offset = designOffset * stage.transform.scale.x;
            if (offset == Vector2.zero) stage.style.translate = StyleKeyword.Null;
            else stage.style.translate = new Translate(offset.x, offset.y);
        }

        private void DrawRepairWaves(MeshGenerationContext context)
        {
            if (!IsVisible || !IsRepairPage || !repairTutorialPending) return;
            HudDrawing.DrawControlReminderWaves(context.painter2D, repairHold.layout, repairConfirm.enabledSelf ? .64f : .28f);
        }

        private void DrawGoalReprogramWaves(MeshGenerationContext context)
        {
            if (IsGoalReprogrammingRequired)
                HudDrawing.DrawControlReminderWaves(context.painter2D, goalReprogramHold.layout, .64f);
        }

        private static string FormatPercent(float value) =>
            float.IsNaN(value) ? "\u2014" : Mathf.RoundToInt(value * 100f) + "%";

        public void SetPrompt(string text, bool visible)
        {
            if (!EnsureBound() || prompt == null) return;
            prompt.text = text ?? string.Empty;
            prompt.style.display = visible && !IsVisible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public void SetPlayerPreview(Texture texture)
        {
            if (!EnsureBound()) return;
            if (playerPreview != null)
            {
                playerPreview.image = texture;
                playerPreview.scaleMode = ScaleMode.ScaleToFit;
                playerPreview.tintColor = Color.white;
            }
            if (previewCaption != null)
                previewCaption.text = texture != null ? "CURRENT CONFIGURATION" : "PREVIEW UNAVAILABLE";
        }

        public void NavigateSlot(int delta)
        {
            if (!CanUseRefit || delta == 0) return;
            SelectSlot(Wrap(SelectedSlotIndex + delta, SlotNames.Length));
            slotButtons[SelectedSlotIndex]?.Focus();
        }

        public void NavigateModule(int delta)
        {
            if (!CanUseRefit || delta == 0) return;
            SelectModule(Wrap(SelectedModuleIndex + delta, moduleButtons.Length));
            moduleButtons[SelectedModuleIndex]?.Focus();
        }

        public void OpenInspection()
        {
            if (!CanUseRefit || inspectionModal == null || !IsSelectedModuleAvailable) return;
            IsInspectionOpen = true;
            SetInspectionControlsEnabled(false);
            inspectionModal.style.display = DisplayStyle.Flex;
            inspectionCloseButton?.Focus();
        }

        public bool CloseInspection()
        {
            if (!IsInspectionOpen) return false;
            IsInspectionOpen = false;
            if (inspectionModal != null) inspectionModal.style.display = DisplayStyle.None;
            SetInspectionControlsEnabled(true);
            inspectButton?.Focus();
            return true;
        }

        private void SetInspectionControlsEnabled(bool enabled)
        {
            content?.SetEnabled(enabled);
            tabs?.SetEnabled(enabled);
            footer?.SetEnabled(enabled);
        }

        private void RefreshPage()
        {
            screen.EnableInClassList("repair-page", IsRepairPage);
            content.style.display = IsRepairPage ? DisplayStyle.None : DisplayStyle.Flex;
            repairContent.style.display = IsRepairPage ? DisplayStyle.Flex : DisplayStyle.None;
            refitFooterActions.style.display = IsRepairPage ? DisplayStyle.None : DisplayStyle.Flex;
            refitTab.style.display = refitLocked ? DisplayStyle.None : DisplayStyle.Flex;
            repairTab.Q("repair-tab-key").style.display = refitLocked ? DisplayStyle.None : DisplayStyle.Flex;
            repairTab.EnableInClassList("active-tab", IsRepairPage);
            refitTab.EnableInClassList("active-tab", !IsRepairPage);
            UpdateTabSelection();
        }

        private void UpdateTabSelection()
        {
            var tab = IsRepairPage ? repairTab : refitTab;
            if (!(tab.layout.width > 0)) return;
            var style = tab.resolvedStyle;
            Vector2 bottomLeft = tab.ChangeCoordinatesTo(tabSelection.parent,
                new Vector2(0, tab.layout.height - style.borderBottomWidth * .5f));
            tabSelection.style.left = bottomLeft.x;
            tabSelection.style.top = bottomLeft.y;
            tabSelection.style.width = tab.layout.width - style.borderRightWidth;
            tabSelectionBorder.style.height = style.borderBottomWidth;
            tabSelectionBorder.style.backgroundColor = style.borderBottomColor;
        }

        private void OnTabGeometryChanged(GeometryChangedEvent evt) => UpdateTabSelection();

        private void OnRepairPointerDown(PointerDownEvent evt)
        {
            Button button = ActiveRepairButton;
            if (evt.button != 0 || !IsVisible || !IsRepairPage || IsPageSwitchPending
                || IsRepairPointerHeld || evt.currentTarget != button || !button.enabledInHierarchy) return;
            button.Focus();
            repairPointerId = evt.pointerId;
            button.CapturePointer(repairPointerId);
            evt.StopImmediatePropagation();
        }

        private void OnRepairPointerMove(PointerMoveEvent evt)
        {
            if (evt.pointerId == repairPointerId && !ActiveRepairButton.worldBound.Contains((Vector2)evt.position))
                ReleaseRepairPointer();
        }

        private void OnRepairPointerUp(PointerUpEvent evt)
        {
            if (evt.pointerId == repairPointerId && evt.button == 0) ReleaseRepairPointer();
        }

        private void OnRepairPointerCancel(PointerCancelEvent evt)
        {
            if (evt.pointerId == repairPointerId) ReleaseRepairPointer();
        }

        private void OnRepairPointerCaptureOut(PointerCaptureOutEvent evt)
        {
            if (evt.pointerId == repairPointerId) repairPointerId = -1;
        }

        private void ReleaseRepairPointer()
        {
            if (!IsRepairPointerHeld) return;
            int pointerId = repairPointerId;
            repairPointerId = -1;
            ActiveRepairButton.ReleasePointer(pointerId);
        }

        private bool EnsureBound()
        {
            var root = Document != null ? Document.rootVisualElement : null;
            if (root == null) return false;
            if (root == boundRoot && screen != null && screen.parent != null) return true;
            Unbind();
            screen = root.Q<VisualElement>("refit-screen");
            if (screen == null) return false;
            boundRoot = root;
            boundRoot.pickingMode = PickingMode.Ignore;
            stage = root.Q<VisualElement>("refit-stage");
            content = root.Q<VisualElement>("refit-content");
            repairContent = root.Q<VisualElement>("repair-content");
            footer = root.Q<VisualElement>("refit-footer");
            refitFooterActions = root.Q<VisualElement>("refit-footer-actions");
            tabs = root.Q<VisualElement>("maintenance-tabs");
            repairTab = tabs.Q<Button>("repair-tab");
            refitTab = tabs.Q<Button>("refit-tab");
            tabSelection = root.Q<VisualElement>("tab-selection");
            tabSelectionBorder = tabSelection.Q<VisualElement>("tab-selection-border");
            tabFeedback = new ArchiveButtonFeedback(stage);
            repairIntegrityRing = repairContent.Q<CircularProgressElement>("repair-integrity-ring");
            repairPowerRing = repairContent.Q<CircularProgressElement>("repair-power-ring");
            repairIntegrity = repairContent.Q<Label>("repair-integrity");
            repairPower = repairContent.Q<Label>("repair-power");
            repairAfter = repairContent.Q<Label>("repair-after");
            repairCargo = repairContent.Q<Label>("repair-cargo");
            repairStorage = repairContent.Q<Label>("repair-storage");
            repairTotal = repairContent.Q<Label>("repair-total");
            repairCost = repairContent.Q<Label>("repair-cost");
            repairRemaining = repairContent.Q<Label>("repair-remaining");
            repairMessage = repairContent.Q<Label>("repair-message");
            repairIcon = repairContent.Q<Image>("repair-icon");
            repairIcon.scaleMode = ScaleMode.ScaleToFit;
            repairConfirm = repairContent.Q<Button>("repair-confirm");
            repairConfirmCaption = repairConfirm.Q<Label>("repair-confirm-caption");
            repairHold = repairConfirm.Q<ArchiveHoldCircleElement>("repair-hold");
            goalFaultAlert = repairContent.Q("goal-fault-alert");
            goalFaultFlash = goalFaultAlert.Q("goal-fault-flash");
            goalReprogramConfirm = repairContent.Q<Button>("goal-reprogram-confirm");
            goalReprogramHold = goalReprogramConfirm.Q<ArchiveHoldCircleElement>("goal-reprogram-hold");
            goalHoldFocus = screen.Q("goal-reprogram-focus");
            goalHoldBlackout = goalHoldFocus.Q("goal-reprogram-blackout");
            goalHoldStage = goalHoldFocus.Q("goal-reprogram-focus-stage");
            goalHoldBar = goalHoldStage.Q("goal-reprogram-focus-bar");
            goalHoldContents = goalHoldBar.Q("goal-reprogram-focus-content");
            goalHoldFocusRing = goalHoldBar.Q<ArchiveHoldCircleElement>("goal-reprogram-focus-hold");
            goalHoldBar.Q<Label>("goal-reprogram-focus-caption").text =
                goalReprogramConfirm.Q<Label>(className: "repair-confirm-caption").text;
            repairConfirm.generateVisualContent += DrawRepairWaves;
            goalReprogramConfirm.generateVisualContent += DrawGoalReprogramWaves;
            BindClick(repairTab, () => RequestPage(true));
            BindClick(refitTab, () => RequestPage(false));
            repairTab.RegisterCallback<GeometryChangedEvent>(OnTabGeometryChanged);
            refitTab.RegisterCallback<GeometryChangedEvent>(OnTabGeometryChanged);
            RegisterRepairPointerCallbacks(repairConfirm);
            RegisterRepairPointerCallbacks(goalReprogramConfirm);
            prompt = root.Q<Label>("refit-interaction-prompt");
            inspectionModal = root.Q<VisualElement>("refit-inspection-modal");
            checkpoint = root.Q<Label>("refit-checkpoint");
            libraryLabel = root.Q<Label>("refit-library-label");
            moduleId = root.Q<Label>("refit-module-id");
            modalCode = root.Q<Label>("refit-modal-code");
            detailTitle = root.Q<Label>("refit-detail-title");
            descriptionText = root.Q<Label>("refit-description-text");
            equipHint = root.Q<Label>("refit-equip-hint");
            modalTitle = root.Q<Label>("refit-modal-title");
            modalCaption = root.Q<Label>("refit-modal-caption");
            photoExpand = root.Q<Label>("refit-photo-expand");
            noData = root.Q<Label>("refit-no-data");
            modalNoData = root.Q<Label>("refit-modal-no-data");
            inspectionPreview = root.Q<RefitModulePreviewElement>("refit-inspection-preview");
            modalPreview = root.Q<RefitModulePreviewElement>("refit-modal-preview");
            playerPreview = root.Q<Image>("refit-player-preview");
            previewCaption = root.Q<Label>("refit-preview-caption");
            inspectButton = root.Q<Button>("refit-inspect");
            inspectFooterButton = root.Q<Button>("refit-inspect-footer");
            equipButton = root.Q<Button>("refit-equip");
            equipFooterButton = root.Q<Button>("refit-equip-footer");
            inspectionCloseButton = root.Q<Button>("refit-inspection-close");
            for (int i = 0; i < slotButtons.Length; i++)
            {
                int index = i;
                slotButtons[i] = root.Q<Button>("refit-slot-" + i);
                BindClick(slotButtons[i], () => SelectSlot(index));
            }
            for (int i = 0; i < moduleButtons.Length; i++)
            {
                int index = i;
                moduleButtons[i] = root.Q<Button>("refit-module-" + i);
                BindClick(moduleButtons[i], () => SelectModule(index));
            }
            BindClick(inspectButton, OpenInspection);
            BindClick(inspectFooterButton, OpenInspection);
            BindClick(inspectionCloseButton, () => CloseInspection());
            BindClick(root.Q<Button>("refit-close"), () => CloseRequested?.Invoke());
            BindClick(equipButton, RequestEquipSelected);
            BindClick(equipFooterButton, RequestEquipSelected);
            // The terminal owns directional navigation. Capture at the document root, including
            // events targeting that root after a focus change. Pointer clicks and Tab remain native.
            root.RegisterCallback<NavigationMoveEvent>(SuppressMove, TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationSubmitEvent>(SuppressSubmit, TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationCancelEvent>(SuppressCancel, TrickleDown.TrickleDown);
            root.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            screen.style.display = IsVisible ? DisplayStyle.Flex : DisplayStyle.None;
            inspectionModal.style.display = DisplayStyle.None;
            RefreshPage();
            RefreshSelection();
            FitStage();
            return true;
        }

        private void BindClick(Button button, Action action)
        {
            if (button == null) return;
            button.clicked += action;
            clickHandlers.Add(new KeyValuePair<Button, Action>(button, action));
        }

        private void RegisterRepairPointerCallbacks(Button button)
        {
            button.RegisterCallback<PointerDownEvent>(OnRepairPointerDown, TrickleDown.TrickleDown);
            button.RegisterCallback<PointerMoveEvent>(OnRepairPointerMove);
            button.RegisterCallback<PointerUpEvent>(OnRepairPointerUp);
            button.RegisterCallback<PointerCancelEvent>(OnRepairPointerCancel);
            button.RegisterCallback<PointerCaptureOutEvent>(OnRepairPointerCaptureOut);
        }

        private void UnregisterRepairPointerCallbacks(Button button)
        {
            button.UnregisterCallback<PointerDownEvent>(OnRepairPointerDown, TrickleDown.TrickleDown);
            button.UnregisterCallback<PointerMoveEvent>(OnRepairPointerMove);
            button.UnregisterCallback<PointerUpEvent>(OnRepairPointerUp);
            button.UnregisterCallback<PointerCancelEvent>(OnRepairPointerCancel);
            button.UnregisterCallback<PointerCaptureOutEvent>(OnRepairPointerCaptureOut);
        }

        private void Unbind()
        {
            tabFeedback?.Stop();
            tabFeedback = null;
            ReleaseRepairPointer();
            repairTab?.UnregisterCallback<GeometryChangedEvent>(OnTabGeometryChanged);
            refitTab?.UnregisterCallback<GeometryChangedEvent>(OnTabGeometryChanged);
            if (repairConfirm != null)
            {
                repairConfirm.generateVisualContent -= DrawRepairWaves;
                goalReprogramConfirm.generateVisualContent -= DrawGoalReprogramWaves;
                UnregisterRepairPointerCallbacks(repairConfirm);
                UnregisterRepairPointerCallbacks(goalReprogramConfirm);
            }
            foreach (var pair in clickHandlers) pair.Key.clicked -= pair.Value;
            clickHandlers.Clear();
            if (boundRoot != null)
            {
                boundRoot.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                boundRoot.UnregisterCallback<NavigationMoveEvent>(SuppressMove, TrickleDown.TrickleDown);
                boundRoot.UnregisterCallback<NavigationSubmitEvent>(SuppressSubmit, TrickleDown.TrickleDown);
                boundRoot.UnregisterCallback<NavigationCancelEvent>(SuppressCancel, TrickleDown.TrickleDown);
            }
            boundRoot = null;
            screen = null;
        }

        private void SelectSlot(int index)
        {
            if (!CanUseRefit) return;
            RefreshCameraModuleOrder();
            SelectedSlotIndex = Wrap(index, SlotNames.Length);
            SelectedModuleIndex = SelectedSlotIndex == 0 ? (int)player.EquippedLegs : 0;
            RefreshSelection();
        }

        private void SelectModule(int index)
        {
            if (!CanUseRefit) return;
            SelectedModuleIndex = Wrap(index, moduleButtons.Length);
            RefreshSelection();
        }

        private void RefreshSelection()
        {
            bool selectionMoved = RefreshCameraModuleOrder();
            for (int i = 0; i < slotButtons.Length; i++) slotButtons[i]?.EnableInClassList("refit-selected", i == SelectedSlotIndex);
            for (int i = 0; i < moduleButtons.Length; i++)
            {
                var button = moduleButtons[i];
                if (button == null) continue;
                bool available = IsModuleAvailable(SelectedSlotIndex, i);
                bool installed = IsModuleInstalled(SelectedSlotIndex, i);
                string name = GetModuleName(i);
                bool longName = available && name != null && name.Length > 22;
                button.EnableInClassList("refit-selected", i == SelectedModuleIndex);
                button.EnableInClassList("refit-module-unavailable", !available);
                button.EnableInClassList("refit-module-long-name", longName);
                button.tooltip = available ? name + (installed ? " / Installed" : " / Available") : "Module unavailable";
                SetCardLabel(button, "refit-module-code", (i + 1).ToString("00") + " / " + SlotNames[SelectedSlotIndex], available);
                SetCardLabel(button, "refit-module-name", name, available);
                SetCardLabel(button, "refit-module-state", installed ? "INSTALLED" : "AVAILABLE", available);
                var slash = button.Q<VisualElement>(className: "refit-module-slash");
                if (slash != null) slash.style.display = available ? DisplayStyle.None : DisplayStyle.Flex;
            }

            if (libraryLabel != null) libraryLabel.text = SlotNames[SelectedSlotIndex] + " / MODULES";
            bool selectedAvailable = IsSelectedModuleAvailable;
            bool selectedInstalled = IsSelectedModuleInstalled;
            bool selectedDamagedCamera = SelectedSlotIndex == 1 && SelectedCamera != null && SelectedCamera == damagedPrime50;
            bool spider = SelectedSlotIndex == 0 && SelectedLegs == RobotLegType.Spider && selectedAvailable;
            bool emptyBack = SelectedSlotIndex == 2 && SelectedBackModule == RobotBackModule.None;
            bool emptyExpansion = SelectedSlotIndex == 3 && SelectedExpansionModule == RobotExpansionModule.None;
            bool remove = emptyBack || emptyExpansion;
            string kind = !selectedAvailable ? "unavailable" : SelectedSlotIndex switch
            {
                0 => spider ? "spider" : "tracks",
                1 => "camera",
                2 => emptyBack ? "empty-back" : "winch",
                3 => emptyExpansion ? "empty-back" : "drone",
                _ => "unavailable"
            };
            string title = selectedAvailable ? GetModuleName(SelectedModuleIndex) : "NO MODULE DATA";
            string description = kind switch
            {
                "spider" => "Climbs steeper slopes. A narrower balance margin increases rollover risk.",
                "tracks" => "Continuous tracks offer higher cruising speed and a wider balance margin.",
                "camera" => selectedDamagedCamera
                    ? "Damaged 50 mm prime camera. Black-and-white photographs with severe blur and heavy grain."
                    : "Variable-zoom lens in good condition. Captures the unit's original photographic finish.",
                "winch" => $"Tap Y to plant, then tap Y to toggle tension. Drive toward the winch under tension to climb up to {RobotMover.RecoveryWinchAssistedClimbAngle:0}°. Hold Y nearby to pick it up. It recalls beyond cable reach.",
                "drone" => "Press X to deploy. Fly with RT, LT and the left stick. Use the right stick to climb or descend. Hold LB and release to scan. Hold B to return.",
                "empty-back" => emptyExpansion ? "The expansion slot is empty." : "The rear mount is empty.",
                _ => "No module data available."
            };
            string code = SlotNames[SelectedSlotIndex] + (selectedAvailable ? (selectedInstalled ? " / INSTALLED" : " / AVAILABLE") : " / \u2014");
            if (moduleId != null) moduleId.text = code;
            if (modalCode != null) modalCode.text = code;
            if (detailTitle != null)
            {
                detailTitle.text = title;
                detailTitle.EnableInClassList("refit-detail-title-long", title.Length > 22);
            }
            if (modalTitle != null)
            {
                modalTitle.text = title;
                modalTitle.EnableInClassList("refit-modal-title-long", title.Length > 22);
            }
            if (descriptionText != null) descriptionText.text = description;
            if (modalCaption != null) modalCaption.text = description;
            if (equipHint != null) equipHint.text = kind switch
            {
                "spider" => "CLIMBING ASSEMBLY",
                "tracks" => "TRACKED ASSEMBLY",
                "camera" => selectedDamagedCamera ? "CONDITION / DAMAGED" : "CONDITION / GOOD",
                "winch" => $"CABLE REACH / {RobotMover.RecoveryWinchRangeMeters:0} M",
                "drone" => $"FLIGHT RADIUS / {RobotDroneController.FlightRadiusMeters:0} M",
                _ => "\u2014"
            };
            string equipControl = remove ? "A / ENTER   REMOVE" : "A / ENTER   EQUIP";
            if (equipButton != null)
            {
                equipButton.text = selectedAvailable ? (selectedInstalled ? "INSTALLED" : equipControl) : "/";
                equipButton.tooltip = selectedAvailable ? (selectedInstalled ? "Currently installed" : remove ? "Remove module" : "Equip selected module") : "Module unavailable";
                equipButton.EnableInClassList("refit-equip-unavailable", !selectedAvailable);
                equipButton.SetEnabled(CanEquipSelection);
            }
            if (equipFooterButton != null)
            {
                equipFooterButton.text = equipControl;
                equipFooterButton.SetEnabled(CanEquipSelection);
                equipFooterButton.style.display = CanEquipSelection ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (kind is "winch" or "drone")
            {
                Sprite sprite = kind == "drone" ? player.GetComponent<RobotMarkerView>().DroneArtwork
                    : player.GetComponent<RobotRecoveryWinchView>()?.WinchSprite;
                inspectionPreview?.SetModuleSprite(sprite);
                modalPreview?.SetModuleSprite(sprite);
            }
            if (inspectionPreview != null) inspectionPreview.ModuleKind = kind;
            if (modalPreview != null) modalPreview.ModuleKind = kind;
            inspectButton?.SetEnabled(selectedAvailable);
            inspectFooterButton?.SetEnabled(selectedAvailable);
            if (photoExpand != null) photoExpand.style.display = selectedAvailable ? DisplayStyle.Flex : DisplayStyle.None;
            SetPreviewCaption(noData, spider, selectedAvailable);
            SetPreviewCaption(modalNoData, spider, selectedAvailable);
            if (selectionMoved && CanUseRefit) moduleButtons[SelectedModuleIndex]?.Focus();
        }

        private string GetModuleName(int index) => SelectedSlotIndex switch
        {
            0 => index == (int)RobotLegType.Spider ? "SPIDER LEGS" : "TRACKS",
            1 => GetCameraModule(index)?.DisplayName,
            2 when index == 0 => "RECOVERY WINCH",
            2 when index == 1 => "EMPTY BACK",
            3 when index == 0 => "DRONE",
            3 when index == 1 => "EMPTY EXPANSION",
            _ => null
        };

        private static RobotBackModule GetBackModule(int index) => index == 0 ? RobotBackModule.RecoveryWinch : RobotBackModule.None;
        private static RobotExpansionModule GetExpansionModule(int index) => index == 0 ? RobotExpansionModule.Drone : RobotExpansionModule.None;

        private static void SetPreviewCaption(Label label, bool spider, bool available)
        {
            if (label == null) return;
            label.text = spider ? $"CRUISE SPEED  /  {Mathf.RoundToInt(100f * RobotMover.SpiderCruiseSpeedFraction)}% OF TRACKS" : string.Empty;
            label.EnableInClassList("refit-text-preview", spider);
            label.style.display = spider || !available ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private bool RefreshCameraModuleOrder()
        {
            var selected = SelectedCamera;
            int previousIndex = SelectedModuleIndex;
            cameraModules[0] = zoomLens300;
            cameraModules[1] = damagedPrime50;
            cameraModules[2] = null;
            displayedInstalledCamera = cameraEquipment != null ? cameraEquipment.CurrentCamera : null;
            // Move the installed definition to the front without changing the
            // relative order of the other modules or the identity of the selection.
            for (int i = 1; i < cameraModules.Length; i++)
            {
                if (cameraModules[i] == null || cameraModules[i] != displayedInstalledCamera) continue;
                var installed = cameraModules[i];
                for (int j = i; j > 0; j--) cameraModules[j] = cameraModules[j - 1];
                cameraModules[0] = installed;
                break;
            }
            if (selected != null)
            {
                int nextIndex = Array.IndexOf(cameraModules, selected);
                SelectedModuleIndex = nextIndex >= 0 ? nextIndex : 0;
            }
            return SelectedModuleIndex != previousIndex;
        }

        private static void SetCardLabel(Button button, string className, string text, bool visible)
        {
            var label = button.Q<Label>(className: className);
            if (label == null) return;
            label.text = visible ? text : string.Empty;
            label.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void OnGeometryChanged(GeometryChangedEvent evt) => FitStage();

        private void FitStage()
        {
            if (boundRoot == null || stage == null) return;
            var size = boundRoot.contentRect.size;
            if (size.x <= 0 || size.y <= 0) return;
            float scale = Mathf.Min(size.x / 1920f, size.y / 1080f);
            stage.style.scale = new Scale(new Vector3(scale, scale, 1));
            stage.style.left = (size.x - 1920f * scale) * .5f;
            stage.style.top = (size.y - 1080f * scale) * .5f;
            goalHoldStage.style.scale = stage.style.scale;
            goalHoldStage.style.left = stage.style.left;
            goalHoldStage.style.top = stage.style.top;
        }

        private static int Wrap(int value, int length) => (value % length + length) % length;
        private void SuppressMove(NavigationMoveEvent evt)
        {
            if (!IsVisible || evt.direction == NavigationMoveEvent.Direction.Next
                || evt.direction == NavigationMoveEvent.Direction.Previous) return;
            // Stopping callbacks alone still lets the panel focus controller move once more,
            // after NavigateSlot/NavigateModule have already focused the selected button.
            boundRoot?.focusController?.IgnoreEvent(evt);
            evt.StopImmediatePropagation();
        }

        private void SuppressSubmit(NavigationSubmitEvent evt)
        {
            if (!IsVisible) return;
            boundRoot.focusController?.IgnoreEvent(evt);
            evt.StopImmediatePropagation();
        }

        private void SuppressCancel(NavigationCancelEvent evt)
        {
            if (IsVisible) evt.StopImmediatePropagation();
        }
    }
}
