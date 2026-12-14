using System;
using System.Collections.Generic;
using System.Text;
using AnimalGame.Demos.CheckpointRefit;
using AnimalGame.Garbage;
using AnimalGame.MainUI.Inventory;
using AnimalGame.MapTest;
using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.Tutorial;
using AnimalGame.World;
using AnimalGame.World.Map;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using static AnimalGame.MainUI.OpeningHudTimeline;

namespace AnimalGame.MainUI
{
    public sealed partial class MainUI
    {
        private const float OpeningControlHintFadeOut = .6f;
        private const float OpeningControlHintFadeIn = .24f;
        private const float OpeningHintSideOffset = 150f;
        private const float StickHintTravel = 8f;
        private const float StickHintAngularSpeed = 2f * Mathf.PI / 1.2f;
        private const float HintTapInterval = 1f;
        private const float HintHoldSeconds = .6f;
        private const float OpeningTraversalHintDuration = 8f;
        private const float OpeningCargoSlideDuration = .55f;
        private const int OpeningArmScrapQuantity = 3;
        private OpeningPresentation openingPresentation;
        private bool navigationTelemetryUnavailable;
        private Vector2 openingScreenShift;
        private float openingScreenRoll;
        private RobotMover openingHintRobot;
        private Vector2 openingDrivingHintLinePoint, openingDrivingHintEastNormal;
        private float openingDrivingHintOpacity;
        private float openingSteerStartTime;
        private bool openingDrivingHintDismissed;
        private VisualElement openingTraversalHint, openingDoubleTapKey, openingWeightStick;
        private Vector2? openingTraversalHintLinePoint;
        private Vector2 openingTraversalHintEastNormal;
        private float openingTraversalHintRemaining;
        private VisualElement openingInterestScanHint, openingInterestScanKey, openingWildlifeScanKey;
        private VisualElement openingWildlifeHint, openingWildlifeScan, openingWildlifePhotos, openingWildlifeCamera, openingWildlifeShot;
        internal enum OpeningWildlifePrompt { None, Scan, Photos, Camera, Shot }
        private OpeningWildlifePrompt openingWildlifePrompt;
        private bool openingInterestScanHintPending;
        private float openingInterestScanHintOpacity, openingInterestScanHintElapsed, openingWildlifeScanStartTime;
        private VisualElement openingArmHint, openingArmMotionHint, openingGrabHint;
        private VisualElement openingArmToggleKey, openingArmMotionStick, openingGrabKey;
        private float openingArmHintElapsed, openingGrabHintElapsed;
        private Label openingArmMotionAction, openingGrabAction;
        private RobotArmController openingArms;
        private RobotMarkerView openingArmMarker;
        private Vector2 openingArmHintLineSouth, openingArmHintNorthDirection;
        private float openingArmHintLineLength, openingArmHintDepth, openingArmHintOpacity;
        private string openingArmWasteId;
        private InventoryItem openingArmScrap;
        private TutorialWaypointIndicator openingWasteWaypoint;
        private RecyclingInletOutline openingInletOutline;
        private VisualElement openingHeavyGarbageHint;
        private GarbageFragmentSpawner openingHeavyGarbageTarget;
        private bool openingHeavyGarbageHintCompleted;
        private float openingHeavyGarbageHintOpacity;
        private CheckpointRefitTerminal openingRepairStation;
        private VisualElement openingRepairHint;
        private float openingRepairHintOpacity;
        private VisualElement stationSignalPrompt;
        private WorldMapUI stationSignalMap;
        private float stationSignalPromptOpacity;
        private VisualElement openingCargoHint;
        private float openingCargoSlide = 1f;
        private float openingCargoHintOpacity;
        private bool openingCargoHintPending;
        private bool OpeningCargoSliding => openingCargoSlide < 1f;

        internal void BeginOpeningPresentation(Action onTextTyped)
        {
            if (stage == null) Init();
            navigationTelemetryUnavailable = true;
            IsCargoLocked = true;
            UpdateCargoVisibility();
            ApplyUnknownCoordinateLayout();
            TryApplyUnknownCoordinates();
            openingPresentation = new OpeningPresentation(this, onTextTyped);
            powerRing.style.opacity = 1f;
            UpdateStatus();
            openingPresentation.Apply(-1f, -1f);
            openingPresentation.UpdateStandby(0f, 0);
        }

        internal void UpdateOpeningStandby(float elapsed, int pecks) =>
            openingPresentation.UpdateStandby(elapsed, pecks);

        internal void ResumeOpeningTutorialHud(bool lockCargo)
        {
            IsCargoLocked = lockCargo;
            UpdateCargoVisibility();
            if (SaveSystem.Current.syncedStationIds.Count == 0)
            {
                navigationTelemetryUnavailable = true;
                ApplyUnknownCoordinateLayout();
                TryApplyUnknownCoordinates();
            }
        }

        internal void EndOpeningStandby() => openingPresentation.EndStandby();

        internal void ShowOpeningControlHints(RobotMover robot, Vector2 drivingSouth, Vector2 drivingNorth,
            Vector2 traversalSouth, Vector2 traversalNorth)
        {
            Vector2 drivingLine = drivingNorth - drivingSouth;
            Vector2 traversalLine = traversalNorth - traversalSouth;
            openingHintRobot = robot;
            openingDrivingHintLinePoint = drivingSouth;
            openingDrivingHintEastNormal = new Vector2(drivingLine.y, -drivingLine.x);
            openingDrivingHintOpacity = 1f;
            openingSteerStartTime = Time.time;
            openingDrivingHintDismissed = false;
            openingTraversalHintLinePoint = traversalSouth;
            openingTraversalHintEastNormal = new Vector2(traversalLine.y, -traversalLine.x);
            openingTraversalHintRemaining = 0f;
            UpdateOpeningDrivingHint();
        }

        private void AdvanceOpeningDrivingHint(float deltaTime)
        {
            if (openingDrivingHintOpacity <= 0f) return;
            if (!BlocksGameplay && !RecoveryHintVisible && (openingDrivingHintDismissed
                || Vector2.Dot(openingDrivingHintEastNormal, openingHintRobot.MapPosition - openingDrivingHintLinePoint) > 0f))
            {
                openingDrivingHintDismissed = true;
                openingDrivingHintOpacity = Mathf.MoveTowards(openingDrivingHintOpacity, 0f,
                    deltaTime / OpeningControlHintFadeOut);
            }
            UpdateOpeningDrivingHint();
        }

        private void UpdateOpeningDrivingHint()
        {
            if (openingDrivingHint == null) return;
            bool visible = openingDrivingHintOpacity > 0f && !BlocksGameplay && !RecoveryHintVisible;
            openingDrivingHint.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) return;
            openingDrivingHint.style.opacity = openingDrivingHintOpacity;
            PositionAtDrivingHint(openingDrivingHint);
            float phase = (Time.time - openingSteerStartTime) * StickHintAngularSpeed;
            openingSteerStick.style.translate = new Translate(StickHintTravel * Mathf.Sin(phase), 0f);
        }

        private void PositionAtDrivingHint(VisualElement hint)
        {
            hint.style.marginLeft = OpeningHintSideOffset * fit;
            hint.style.marginTop = -132f * fit;
            hint.style.scale = new Scale(new Vector3(fit, fit, 1f));
        }

        private void AdvanceOpeningTraversalHint(float deltaTime)
        {
            if (openingTraversalHintLinePoint == null && openingTraversalHintRemaining <= 0f) return;

            bool blocked = BlocksGameplay || RecoveryHintVisible;
            if (!blocked)
            {
                openingTraversalHintRemaining = Mathf.Max(0f, openingTraversalHintRemaining - deltaTime);
                if (openingTraversalHintLinePoint is Vector2 point && Vector2.Dot(openingTraversalHintEastNormal,
                        openingHintRobot.MapPosition - point) >= 0f)
                {
                    openingTraversalHintLinePoint = null;
                    openingTraversalHintRemaining = OpeningTraversalHintDuration;
                }
            }

            bool visible = !blocked && openingTraversalHintRemaining > 0f;
            openingTraversalHint.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) return;
            float elapsed = OpeningTraversalHintDuration - openingTraversalHintRemaining;
            float fadeIn = elapsed / OpeningControlHintFadeIn;
            float fadeOut = openingTraversalHintRemaining / OpeningControlHintFadeOut;
            openingTraversalHint.style.opacity = Mathf.Clamp01(Mathf.Min(fadeIn, fadeOut));
            PositionAtDrivingHint(openingTraversalHint);

            // Start after the fade-in so the first tap is visible.
            const float pressDuration = PhotoUnlockPulse.PressSeconds + PhotoUnlockPulse.ReboundSeconds
                + PhotoUnlockPulse.SettleSeconds;
            float cycle = Mathf.Max(0f, elapsed - OpeningControlHintFadeIn) % (2f * pressDuration + 1f);
            AnimateHintPress(openingDoubleTapKey, cycle < 2f * pressDuration ? cycle % pressDuration : pressDuration);

            AnimateHintStickOrbit(openingWeightStick, elapsed);
        }

        private static void AnimateHintPress(VisualElement key, float elapsed, float holdSeconds = 0f)
        {
            // Hold at the end of the shrink phase before playing the release.
            elapsed -= Mathf.Clamp(elapsed - PhotoUnlockPulse.PressSeconds, 0f, holdSeconds);
            PhotoUnlockPulse.EvaluatePress(elapsed, out float scale, out _);
            key.style.scale = new Scale(new Vector3(scale, scale, 1f));
        }

        private static void AnimateHintHold(VisualElement key, float elapsed) =>
            AnimateHintPress(key, elapsed % (HintTapInterval + HintHoldSeconds), HintHoldSeconds);

        private static void AnimateHintStickOrbit(VisualElement stick, float elapsed)
        {
            float phase = elapsed * StickHintAngularSpeed;
            stick.style.translate = new Translate(
                StickHintTravel * Mathf.Sin(phase), -StickHintTravel * Mathf.Cos(phase));
        }

        internal void ShowOpeningInterestScanHint() => openingInterestScanHintPending = true;

        internal void DismissOpeningInterestScanHint() => openingInterestScanHintPending = false;

        private void AdvanceOpeningInterestScanHint(float deltaTime)
        {
            if (openingWildlifePrompt == OpeningWildlifePrompt.Scan)
                AnimateHintHold(openingWildlifeScanKey, Time.unscaledTime - openingWildlifeScanStartTime);

            if (!openingInterestScanHintPending && openingInterestScanHintOpacity <= 0f) return;

            bool blocked = OpeningControlHintsBlocked || openingWildlifePrompt != OpeningWildlifePrompt.None || InventoryProgress > .001f
                || HeightMapPlayerSceneBootstrap.inst?.photoMode?.IsInputLocked == true;
            float duration = openingInterestScanHintPending ? OpeningControlHintFadeIn : OpeningControlHintFadeOut;
            openingInterestScanHintOpacity = blocked ? 0f : Mathf.MoveTowards(openingInterestScanHintOpacity,
                openingInterestScanHintPending ? 1f : 0f, deltaTime / duration);

            bool visible = openingInterestScanHintOpacity > 0f;
            openingInterestScanHint.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible)
            {
                openingInterestScanHintElapsed = 0f;
                return;
            }
            openingInterestScanHint.style.opacity = openingInterestScanHintOpacity;
            openingInterestScanHint.style.marginLeft = 125f * fit;
            openingInterestScanHint.style.marginTop = 54f * fit;
            openingInterestScanHint.style.scale = new Scale(new Vector3(fit, fit, 1f));
            AnimateHintHold(openingInterestScanKey, Mathf.Max(0f, openingInterestScanHintElapsed - OpeningControlHintFadeIn));
            openingInterestScanHintElapsed += deltaTime;
        }

        internal void ShowOpeningWildlifePrompt(OpeningWildlifePrompt prompt)
        {
            bool enteringScan = prompt == OpeningWildlifePrompt.Scan && openingWildlifePrompt != prompt;
            openingWildlifePrompt = prompt;
            if (openingWildlifeHint == null) return;
            if (enteringScan)
            {
                openingWildlifeScanStartTime = Time.unscaledTime;
                AnimateHintHold(openingWildlifeScanKey, 0f);
            }
            openingWildlifeHint.style.display = prompt == OpeningWildlifePrompt.None ? DisplayStyle.None : DisplayStyle.Flex;
            if (prompt == OpeningWildlifePrompt.None) return;
            openingInterestScanHint.style.display = DisplayStyle.None;
            openingWildlifeScan.style.display = prompt == OpeningWildlifePrompt.Scan ? DisplayStyle.Flex : DisplayStyle.None;
            openingWildlifePhotos.style.display = prompt == OpeningWildlifePrompt.Photos ? DisplayStyle.Flex : DisplayStyle.None;
            openingWildlifeCamera.style.display = prompt == OpeningWildlifePrompt.Camera ? DisplayStyle.Flex : DisplayStyle.None;
            openingWildlifeShot.style.display = prompt == OpeningWildlifePrompt.Shot ? DisplayStyle.Flex : DisplayStyle.None;
            openingWildlifeHint.style.marginLeft = 125f * fit;
            openingWildlifeHint.style.marginTop = 54f * fit;
            openingWildlifeHint.style.scale = new Scale(new Vector3(fit, fit, 1f));
        }

        internal void SetOpeningArmWaste(string persistentId, InventoryItem scrap)
        {
            // Loading an earlier save can recreate the object. Both the arrow and its reward follow its ID.
            openingArmWasteId = persistentId;
            openingArmScrap = scrap;
        }

        internal void ShowOpeningArmHints(RobotArmController arms, RobotMarkerView marker,
            Vector2 lineSouth, Vector2 lineNorth, float approachDepth, TutorialWaypointIndicator wasteWaypoint)
        {
            openingArms = arms;
            openingArmMarker = marker;
            openingArmHintLineSouth = lineSouth;
            Vector2 line = lineNorth - lineSouth;
            openingArmHintLineLength = line.magnitude;
            openingArmHintNorthDirection = line / openingArmHintLineLength;
            openingArmHintDepth = approachDepth;
            openingWasteWaypoint = wasteWaypoint;
        }

        internal void AdvanceOpeningArmHint(Camera camera, float deltaTime)
        {
            if (openingArms == null) return;

            Vector2 relative = openingHintRobot.MapPosition - openingArmHintLineSouth;
            Vector2 north = openingArmHintNorthDirection;
            float along = Vector2.Dot(north, relative);
            float east = Vector2.Dot(new Vector2(north.y, -north.x), relative);
            bool atEntrance = east >= 0f && east <= openingArmHintDepth
                && along >= 0f && along <= openingArmHintLineLength;
            bool recycling = openingArms.State == RobotArmState.Recycling;
            bool armsDeployed = openingArms.IsArmModeActive && openingArms.VisibleDeployment01 >= .999f;
            bool blocked = OpeningControlHintsBlocked || IsInventoryOpen || InventoryProgress > .001f
                || openingHeavyGarbageHintOpacity > 0f;
            GarbageItem target = GarbageItem.FindLive(openingArmWasteId);
            bool holdingWaste = armsDeployed && openingArms.HasRecyclableHeldObject;
            bool holdingTarget = holdingWaste && target != null && openingArms.HeldObject == target.Interaction;
            bool show = !blocked && (atEntrance || holdingTarget) && !recycling
                && target != null && target.isActiveAndEnabled && !SaveSystem.Current.completedOfficialMapTutorial;
            if (show && armsDeployed && !holdingTarget && HeightMapPlayerSceneBootstrap.inst.map.TrySampleWorldPosition(
                    target.transform.position, out Vector2 meters, out _))
                openingWasteWaypoint.SetTarget(meters, restartBounceOnMove: false);
            else if (openingWasteWaypoint.HasTarget)
                openingWasteWaypoint.ClearTarget();

            if (show && holdingTarget && stage.panel != null
                && openingArms.TryGetRecyclingInlet(out Vector2 dock, out Vector2 half))
            {
                openingInletOutline ??= new RecyclingInletOutline { name = "OpeningRecyclingInlet" };
                if (openingInletOutline.parent != stage) stage.Add(openingInletOutline);
                openingInletOutline.Show(camera, openingArmMarker.MarkerVisualRoot, dock, half);
            }
            else openingInletOutline?.Hide();

            float fadeDuration = show ? OpeningControlHintFadeIn : OpeningControlHintFadeOut;
            openingArmHintOpacity = Mathf.MoveTowards(openingArmHintOpacity, show ? 1f : 0f, deltaTime / fadeDuration);
            bool visible = !blocked && !recycling && openingArmHintOpacity > 0f;
            openingArmHint.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible)
            {
                openingArmHintElapsed = openingGrabHintElapsed = 0f;
                return;
            }

            bool ready = holdingWaste && openingArms.IsRecycleReady && !openingArmMarker.AreBodyHatchesClosed;
            bool guideToInlet = holdingTarget && !ready;
            bool showGrab = armsDeployed && !guideToInlet;
            openingArmMotionHint.style.display = armsDeployed && !(holdingTarget && ready)
                ? DisplayStyle.Flex : DisplayStyle.None;
            openingGrabHint.style.display = showGrab ? DisplayStyle.Flex : DisplayStyle.None;
            if (armsDeployed)
            {
                openingArmMotionAction.text = guideToInlet ? "PULL WASTE INTO YELLOW AREA"
                    : holdingWaste && !ready ? "PULL WASTE TO FRONT INLET" : "MOVE ARMS";
                if (ready)
                    openingGrabAction.text = openingArms.HeldObject.CanRecycleIntoCargo ? "RELEASE TO RECYCLE" : "CARGO FULL";
                else if (!guideToInlet)
                    openingGrabAction.text = holdingWaste ? "KEEP HOLDING" : "HOLD TO GRAB / RELEASE TO DROP";
            }

            openingArmHint.style.opacity = openingArmHintOpacity;
            PositionAtDrivingHint(openingArmHint);
            AnimateOpeningArmHints(deltaTime, showGrab);
        }

        private void AnimateOpeningArmHints(float deltaTime, bool showGrab)
        {
            float elapsed = Mathf.Max(0f, openingArmHintElapsed - OpeningControlHintFadeIn);
            AnimateHintPress(openingArmToggleKey, elapsed % HintTapInterval);
            AnimateHintStickOrbit(openingArmMotionStick, elapsed);
            openingArmHintElapsed += deltaTime;

            if (showGrab)
            {
                AnimateHintHold(openingGrabKey, openingGrabHintElapsed);
                if (elapsed > 0f) openingGrabHintElapsed += deltaTime;
            }
            else openingGrabHintElapsed = 0f;
        }

        private void AdvanceOpeningHeavyGarbageHint(float deltaTime)
        {
            if (openingArms == null || (openingHeavyGarbageHintCompleted && openingHeavyGarbageHintOpacity <= 0f)) return;

            if (!openingHeavyGarbageHintCompleted)
            {
                WorldInteraction held = openingArms.HeldObject;
                bool holdingHeavyGarbage = held != null && held.Available && held.Owner == openingArms
                    && held.TryGetComponent(out HeavyGarbagePull pull) && pull.isActiveAndEnabled;
                TrackOpeningHeavyGarbage(holdingHeavyGarbage ? held.GetComponent<GarbageFragmentSpawner>() : null);
            }

            bool blocked = OpeningControlHintsBlocked || InventoryProgress > .001f;
            bool show = !blocked && openingHeavyGarbageTarget != null;
            float duration = show ? OpeningControlHintFadeIn : OpeningControlHintFadeOut;
            openingHeavyGarbageHintOpacity = blocked ? 0f : Mathf.MoveTowards(
                openingHeavyGarbageHintOpacity, show ? 1f : 0f, deltaTime / duration);
            bool visible = openingHeavyGarbageHintOpacity > 0f;
            openingHeavyGarbageHint.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) return;
            openingHeavyGarbageHint.style.opacity = openingHeavyGarbageHintOpacity;
            openingHeavyGarbageHint.style.marginLeft = 125f * fit;
            openingHeavyGarbageHint.style.marginTop = 156f * fit;
            openingHeavyGarbageHint.style.scale = new Scale(new Vector3(fit, fit, 1f));
        }

        private void TrackOpeningHeavyGarbage(GarbageFragmentSpawner target)
        {
            if (ReferenceEquals(openingHeavyGarbageTarget, target)) return;
            if (!ReferenceEquals(openingHeavyGarbageTarget, null))
                openingHeavyGarbageTarget.PullBroken -= CompleteOpeningHeavyGarbageHint;
            openingHeavyGarbageTarget = target;
            if (target != null) target.PullBroken += CompleteOpeningHeavyGarbageHint;
        }

        private void CompleteOpeningHeavyGarbageHint()
        {
            openingHeavyGarbageHintCompleted = true;
            TrackOpeningHeavyGarbage(null);
        }

        internal void ShowOpeningRepairHint(CheckpointRefitTerminal station) => openingRepairStation = station;

        internal void AdvanceOpeningRepairHint(Camera camera, float deltaTime)
        {
            if (openingRepairStation == null || IsPauseMenuActive) return;
            bool blocked = OpeningControlHintsBlocked || InventoryProgress > .001f;
            if (blocked || !openingRepairStation.CanGuideRepair(openingHintRobot)
                || !TryPlaceInteractionHint(openingRepairHint,
                    camera.WorldToScreenPoint(openingRepairStation.RepairHintAnchor), new Vector2(26f, -17f)))
            {
                openingRepairHintOpacity = 0f;
                openingRepairHint.style.display = DisplayStyle.None;
                return;
            }

            openingRepairHintOpacity = Mathf.MoveTowards(openingRepairHintOpacity, 1f, deltaTime / OpeningControlHintFadeIn);
            openingRepairHint.style.opacity = openingRepairHintOpacity;
        }

        private bool OpeningHudPresentationBlocked => BlocksGameplay || Time.timeScale <= 0f
            || HeightMapPlayerSceneBootstrap.StationPlugOwnsInput
            || AnimalGame.AnimalDebug.DebugUI.BlocksOtherPanels;
        private bool OpeningControlHintsBlocked => OpeningHudPresentationBlocked || RecoveryHintVisible;

        private void AdvanceOpeningCargoSlide(float deltaTime)
        {
            if (!OpeningCargoSliding || OpeningHudPresentationBlocked) return;
            openingCargoSlide = Mathf.MoveTowards(openingCargoSlide, 1f, deltaTime / OpeningCargoSlideDuration);
            if (OpeningCargoSliding) return;
            UnlockCargo();
            openingCargoHintPending = true;
        }

        private void AdvanceOpeningCargoHint(float deltaTime)
        {
            if (!openingCargoHintPending && openingCargoHintOpacity <= 0f) return;
            bool visible = openingCargoHintPending && !robotNotebookOpen && !OpeningControlHintsBlocked;
            openingCargoHintOpacity = Mathf.MoveTowards(openingCargoHintOpacity, visible ? 1f : 0f,
                deltaTime / OpeningControlHintFadeIn);
            openingCargoHint.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) return;
            openingCargoHint.style.opacity = openingCargoHintOpacity;
            openingCargoHint.style.left = 84f * fit;
            openingCargoHint.style.top = viewportOffset.y + 355f * fit;
            openingCargoHint.style.scale = new Scale(new Vector3(fit, fit, 1f));
        }

        internal void ShowStationSignalPrompt(WorldMapUI worldMap)
        {
            stationSignalMap = worldMap;
            stationSignalPromptOpacity = 0f;
        }

        private void HideStationSignalPrompt()
        {
            stationSignalMap = null;
            stationSignalPrompt.style.display = DisplayStyle.None;
        }

        private void AdvanceStationSignalPrompt(float deltaTime)
        {
            if (stationSignalMap == null) return;
            if (stationSignalMap.IsOpen)
            {
                HideStationSignalPrompt();
                return;
            }

            bool visible = !BlocksGameplay && !RecoveryHintVisible;
            stationSignalPrompt.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) return;
            stationSignalPromptOpacity = Mathf.MoveTowards(stationSignalPromptOpacity, 1f, deltaTime / .24f);
            stationSignalPrompt.style.opacity = stationSignalPromptOpacity;
            stationSignalPrompt.style.marginLeft = 112f * fit;
            stationSignalPrompt.style.marginTop = 196f * fit;
            stationSignalPrompt.style.scale = new Scale(new Vector3(fit, fit, 1f));
            stationSignalPrompt.EnableInClassList("gamepad", Gamepad.current != null);
        }

        public void UpdateOpeningPresentation(float elapsed, float testPromptTime) =>
            openingPresentation.Apply(elapsed, testPromptTime);

        public void EndOpeningPresentation()
        {
            if (openingPresentation == null) return;
            SetOpeningGoalModule(0f, showTab: false);
            openingPresentation.Release();
            openingPresentation = null;
            SetOpeningScreenShake(Vector2.zero, 0f);
            if (SaveSystem.Current.syncedStationIds.Count > 0) UnlockNavigationTelemetry();
            SetDate(CurrentGameTime);
            RefreshTelemetry(System.DateTime.Now, true);
            UpdateStatus();
        }

        /// <summary>Normalized viewport translation with down-positive Y and clockwise roll.</summary>
        public void SetOpeningScreenShake(Vector2 normalizedScreenShift, float rollDegrees)
        {
            openingScreenShift = normalizedScreenShift;
            openingScreenRoll = rollDegrees;
            ApplyPhotoTransform();
        }

        private Vector2 OpeningShakeOffset => openingScreenShift == Vector2.zero
            ? Vector2.zero : Vector2.Scale(openingScreenShift, stage.layout.size);

        private void ApplyUnknownCoordinateLayout()
        {
            VisualElement row = latitudeLabel.parent;
            row.style.width = 340f;
            row.style.alignSelf = Align.FlexEnd;
        }

        private bool TryApplyUnknownCoordinates()
        {
            if (!navigationTelemetryUnavailable) return false;
            latitudeHemisphereLabel.text = "N";
            longitudeHemisphereLabel.text = "E";
            latitudeLabel.text = longitudeLabel.text = UnknownReading;
            return true;
        }

        private sealed class OpeningPresentation
        {
            private const float TerminalLeft = 272f;
            private const float StandbyPromptTop = 148f;
            private const float PromptFontSize = 26f;
            private const string Amber = "<color=#D4B854>";
            private const string PromptButton = "A";
            private const string HighlightedPromptButton = Amber + PromptButton + "</color>";
            private const string ContinueText = "PRESS " + HighlightedPromptButton + " TO CONTINUE";
            private const string RestartText = "PRESS " + HighlightedPromptButton + " TO RESTART";
            private const string NextTestPrefix = "PRESS ";
            private const string NextTestText = NextTestPrefix + PromptButton + " TO PERFORM NEXT TEST";
            private const float NextTestTypingInterval = .027f;
            private static readonly float NextTestTextReady = TypingEnd(NextTestText, 0f, NextTestTypingInterval);
            private const string HiddenKeyword = "<color=#00000000>";
            private readonly MainUI ui;
            private readonly Action onTextTyped;
            private readonly VisualElement position, altitude;
            private readonly VisualElement altitudeDivider, altitudeTick;
            private readonly VisualElement terminal, standby, nextTestPrompt, standbyPrompt;
            private readonly Label titleLabel, percentage, nextTestLabel, nextTestEllipsis, standbyLabel, standbyEllipsis;
            private readonly RestartMeter meter;
            private readonly Label[] logLabels;
            private readonly LogPart[][] logs;
            private readonly StringBuilder typed = new StringBuilder(128);
            private readonly Dictionary<float, float> keywordStartedAt = new();
            private int typedLogCharacters, nextTestTypedCharacters;
            private readonly ScanMask statusMask, clockMask, positionMask, altitudeMask, compassMask, levelMask, receiverMask;

            private static readonly OpeningScanBand[] FrameBands =
            {
                new OpeningScanBand(.14f, .27f, .26f),
                new OpeningScanBand(.39f, .57f, FrameScanDuration, .11f, .23f),
                new OpeningScanBand(.72f, .87f, .34f)
            };

            private readonly struct LogPart
            {
                public readonly string Text;
                public readonly float Start, Interval, Ready;
                public readonly int KeywordLength;
                public readonly bool Accent;

                public LogPart(string text, float start, float interval = 0f, bool accent = false)
                {
                    Text = text;
                    Start = start;
                    Interval = interval;
                    Ready = TypingEnd(text, start, interval);
                    KeywordLength = accent ? text.TrimEnd('.').Length : 0;
                    Accent = accent;
                }
            }

            private static LogPart[][] CreateLogs(bool reprogrammed) => new[]
            {
                new[] { new LogPart(PowerMessage, PowerStart, PowerTypingInterval, true) },
                new[] { new LogPart("QUERYING SYSTEM LOG...", SystemLogStart, .031f),
                    new LogPart(" LAST RUN: ", SystemLogStart + .80f, .031f),
                    new LogPart(LastRunDate, LastRunFound, accent: true), new LogPart("...", LastRunFound) },
                new[] { new LogPart("QUERYING CURRENT TIME...", ClockQuery, .028f),
                    new LogPart(" " + UnknownReading, ClockResult, accent: true) },
                new[] { new LogPart("TESTING GLOBAL POSITIONING SYSTEM......", Positioning.Start, .028f),
                    new LogPart(" ....", Positioning.Start + 1.16f, .030f), new LogPart(" DATA INVALID", Positioning.Result, accent: true) },
                new[] { new LogPart("TESTING ALTIMETER......", Altitude.Start, .030f), new LogPart(" FUNCTIONING!", Altitude.Result, accent: true) },
                new[] { new LogPart("TESTING ELECTRONIC COMPASS..", CompassTest.Start, .030f), new LogPart(" FUNCTIONING!", CompassTest.Result, accent: true) },
                new[] { new LogPart("TESTING LASER LEVEL......", Level.Start, .030f), new LogPart(" FUNCTIONING!", Level.Result, accent: true) },
                new[] { new LogPart("TESTING AUDIO RECEIVER.......", AudioTest, .030f), new LogPart(" FUNCTIONING", AudioResult, accent: true) },
                new[] { new LogPart("ARM TESTING...", ArmLog, .031f), new LogPart(" ...", ArmLog + .57f),
                    new LogPart(" ...", ArmLog + .79f), new LogPart("BASICALLY FUNCTIONING", ArmEnd, accent: true) },
                new[] { new LogPart(reprogrammed ? $"RESTARTING {RobotNotebookView.ReprogrammedTitle}......" : GoalModuleMessage,
                    GoalModuleLogStart, GoalModuleTypingInterval) },
                new[] { new LogPart(reprogrammed ? "MODULE ONLINE." : "MODULE SYSTEM FAULT.",
                    GoalModuleFault, accent: true) },
                new[] { new LogPart(SensorMessage, SensorLogStart, SensorTypingInterval, true) }
            };

            public OpeningPresentation(MainUI ui, Action onTextTyped)
            {
                this.ui = ui;
                this.onTextTyped = onTextTyped;
                position = ui.latitudeLabel.parent;
                altitude = ui.altitudeLabel.parent;
                altitudeDivider = ui.coordinates[1];
                altitudeTick = ui.coordinates[3];
                statusMask = new ScanMask(ui.status, ui.status, true, 0f, 0f,
                    new OpeningScanBand(.045f, .29f, .31f),
                    new OpeningScanBand(.32f, .52f, .44f, .13f, .26f),
                    new OpeningScanBand(.57f, .71f, .21f),
                    new OpeningScanBand(.74f, .90f, StatusScanDuration, .20f, .33f));
                clockMask = new ScanMask(ui.stage, ui.time, true, 0f, 0f,
                    new OpeningScanBand(.0705f, .0983f, .39f), new OpeningScanBand(.106f, .1465f, ClockScanDuration, .15f, .25f),
                    new OpeningScanBand(.156f, .171f, .31f));
                positionMask = new ScanMask(ui.stage, position, false, 0f, 0f,
                    new OpeningScanBand(.859f, .875f, .22f), new OpeningScanBand(.90f, .924f, .36f, .09f, .16f));
                altitudeMask = new ScanMask(ui.stage, altitude, false, 0f, 0f,
                    new OpeningScanBand(.8625f, .8985f, .27f), new OpeningScanBand(.9115f, .948f, .46f, .12f, .23f));
                compassMask = new ScanMask(ui.stage, ui.compassHost, false, 0f, 9f,
                    new OpeningScanBand(.348f, .40f, .27f), new OpeningScanBand(.413f, .496f, .50f, .12f, .23f),
                    new OpeningScanBand(.546f, .617f, .37f));
                levelMask = new ScanMask(ui.stage, ui.levelIndicator, false, 12f, 0f,
                    new OpeningScanBand(.47f, .488f, .26f), new OpeningScanBand(.493f, .5218f, .47f, .12f, .23f),
                    new OpeningScanBand(.5315f, .535f, .34f));
                receiverMask = new ScanMask(ui.stage, ui.sound, false, 0f, 0f,
                    new OpeningScanBand(.782f, .794f, .33f), new OpeningScanBand(.8015f, .8385f, ReceiverScanDuration, .13f, .23f));

                terminal = new VisualElement { name = "OpeningRestart", pickingMode = PickingMode.Ignore };
                terminal.style.position = Position.Absolute;
                terminal.style.transformOrigin = new TransformOrigin(new Length(0f), new Length(0f));
                terminal.style.width = 692f;
                ui.stage.Add(terminal);

                var title = new VisualElement { pickingMode = PickingMode.Ignore };
                title.style.flexDirection = FlexDirection.Row;
                title.style.justifyContent = Justify.SpaceBetween;
                title.style.alignItems = Align.Center;
                titleLabel = MakeLabel(string.Empty, 32f, Color.white);
                title.Add(titleLabel);
                percentage = MakeLabel("0%", 25f, HudDrawing.Yellow);
                title.Add(percentage);
                terminal.Add(title);

                meter = new RestartMeter();
                meter.style.height = 11f;
                meter.style.marginTop = 10f;
                meter.style.marginBottom = 10f;
                terminal.Add(meter);

                logs = CreateLogs(SaveSystem.HasReprogrammedGoalModule);
                logLabels = new Label[logs.Length];
                for (int i = 0; i < logs.Length; i++)
                {
                    Label label = MakeLabel(string.Empty, 20f, new Color32(255, 255, 255, 155));
                    label.enableRichText = true;
                    label.style.marginBottom = 4f;
                    terminal.Add(label);
                    logLabels[i] = label;
                }
                nextTestLabel = MakeLabel(string.Empty, PromptFontSize, Color.white);
                nextTestLabel.enableRichText = true;
                nextTestLabel.name = "OpeningNextTest";
                nextTestPrompt = MakePrompt(nextTestLabel, out nextTestEllipsis);
                nextTestPrompt.style.marginTop = 10f;
                terminal.Add(nextTestPrompt);

                standby = new VisualElement { name = "OpeningStandby", pickingMode = PickingMode.Ignore };
                standby.style.position = Position.Absolute;
                standby.style.left = standby.style.top = standby.style.right = standby.style.bottom = 0f;
                standby.style.backgroundColor = Color.black;
                standbyLabel = MakeLabel(ContinueText, PromptFontSize, Color.white);
                standbyLabel.name = "OpeningStandbyPrompt";
                standbyLabel.enableRichText = true;
                standbyPrompt = MakePrompt(standbyLabel, out standbyEllipsis);
                standbyPrompt.style.position = Position.Absolute;
                standbyPrompt.style.transformOrigin = new TransformOrigin(0f, 0f);
                standby.Add(standbyPrompt);
                ui.root.Add(standby);
            }

            public void UpdateStandby(float elapsed, int pecks)
            {
                standby.style.backgroundColor = pecks > 0 ? Color.clear : Color.black;
                standbyLabel.text = pecks >= WakePecksRequired ? RestartText : ContinueText;
                standbyPrompt.style.left = TerminalLeft * ui.fit;
                standbyPrompt.style.top = StandbyPromptTop * ui.fit;
                standbyPrompt.style.scale = new Scale(new Vector3(ui.fit, ui.fit, 1f));
                float promptAge = elapsed - WakePromptDelay;
                standbyPrompt.style.opacity = promptAge >= 0f ? 1f : 0f;
                standbyEllipsis.style.opacity = BlinkEllipsis(promptAge);
            }

            public void EndStandby() => standby.RemoveFromHierarchy();

            private static Label MakeLabel(string value, float size, Color color)
            {
                var label = new Label(value) { pickingMode = PickingMode.Ignore };
                label.style.fontSize = size;
                label.style.color = color;
                label.style.whiteSpace = WhiteSpace.NoWrap;
                label.style.flexShrink = 0f;
                return label;
            }

            private static VisualElement MakePrompt(Label text, out Label ellipsis)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                ellipsis = MakeLabel("...", PromptFontSize, text.style.color.value);
                row.Add(text);
                row.Add(ellipsis);
                return row;
            }

            private static float BlinkEllipsis(float age) => age % .80f < .48f ? 1f : 0f;

            public void Apply(float elapsed, float testPromptTime)
            {
                float now = Time.unscaledTime;
                ui.SetOpeningGoalModule(GoalModuleSlideProgress(elapsed), showTab: elapsed >= GoalModuleReady);
                ui.status.style.opacity = elapsed >= 0f ? 1f : 0f;
                statusMask.Apply(elapsed);
                ui.ring.style.opacity = Ease(elapsed, ContourStart, ContourLock);

                bool unknownVisible = VisibleKeyword(ClockResult, elapsed, now);
                bool clockDisplayReady = elapsed >= ClockDisplayReady;
                ui.time.style.opacity = elapsed >= LastRunFound ? 1f : 0f;
                clockMask.Apply(clockDisplayReady ? ClockScanDuration : elapsed - LastRunFound);
                ui.dateLabel.style.opacity = clockDisplayReady ? 1f : 0f;
                ui.dateLabel.text = elapsed < ClockResult ? "--_--\n----" : unknownVisible ? UnknownReading : string.Empty;
                ApplyInstrument(position, positionMask, elapsed, Positioning.Result, Positioning.Ready);
                float altitudeOpacity = ApplyInstrument(altitude, altitudeMask, elapsed, Altitude.Result, Altitude.Ready);
                altitudeDivider.style.opacity = altitudeTick.style.opacity = altitudeOpacity;
                ui.frame.style.opacity = elapsed >= Frame ? 1f : 0f;
                int frameMissing = elapsed < FrameReady ? OpeningScanBand.Missing(FrameBands, elapsed - Frame) : 0;
                ui.frame.SetOpeningScan(FrameBands, frameMissing);
                ApplyInstrument(ui.compassHost, compassMask, elapsed, CompassTest.Result, CompassTest.Ready);
                ApplyInstrument(ui.levelIndicator, levelMask, elapsed, Level.Result, Level.Ready);
                ApplyInstrument(ui.sound, receiverMask, elapsed, AudioResult, ReceiverReady);

                float alpha = elapsed < RestartStart ? 0f : 1f - Ease(elapsed, SensorLogEnd + .14f, SensorLogEnd + .58f);
                terminal.style.opacity = alpha;
                if (alpha <= 0f) return;
                terminal.style.left = TerminalLeft * ui.fit;
                terminal.style.top = 62.6f * ui.fit;
                terminal.style.scale = new Scale(new Vector3(ui.fit, ui.fit, 1f));
                int checks = 0;
                foreach (float check in InstrumentChecks)
                    if (elapsed >= check) checks++;
                int progress = elapsed >= SensorLogEnd ? 100 : elapsed >= ArmEnd ? 96 : 11 * checks;
                if (meter.SetProgress(progress))
                    percentage.text = $"{progress}%";
                bool typedCharacter = false;
                if (testPromptTime <= 0f)
                {
                    int titleCount = TypedCharacterCount(RestartTitle, RestartStart, RestartTypingInterval, elapsed);
                    typedCharacter = SetTypedLabel(titleLabel, RestartTitle, titleCount);
                }
                titleLabel.style.opacity = VisibleKeyword(RestartTitleReady, elapsed, now) ? 1f : 0f;
                typedCharacter |= TypeLog(elapsed, now);
                bool showNextTest = testPromptTime >= 0f;
                nextTestPrompt.style.display = showNextTest ? DisplayStyle.Flex : DisplayStyle.None;
                if (showNextTest)
                {
                    int count = TypedCharacterCount(NextTestText, 0f, NextTestTypingInterval, testPromptTime);
                    if (count != nextTestTypedCharacters)
                    {
                        int buttonEnd = NextTestPrefix.Length + PromptButton.Length;
                        nextTestLabel.text = count < buttonEnd ? NextTestText.Substring(0, count)
                            : NextTestPrefix + HighlightedPromptButton
                                + NextTestText.Substring(buttonEnd, count - buttonEnd);
                        typedCharacter |= count > nextTestTypedCharacters;
                        nextTestTypedCharacters = count;
                    }
                    nextTestEllipsis.style.opacity = testPromptTime >= NextTestTextReady
                        ? BlinkEllipsis(testPromptTime - NextTestTextReady) : 0f;
                }
                else if (nextTestTypedCharacters > 0)
                {
                    nextTestTypedCharacters = 0;
                    nextTestLabel.text = string.Empty;
                }
                if (typedCharacter) onTextTyped();
            }

            private bool VisibleKeyword(float ready, float elapsed, float now)
            {
                if (elapsed < ready) return true;
                // Results keep blinking while the test clock is paused for confirmation.
                if (!keywordStartedAt.TryGetValue(ready, out float started))
                    keywordStartedAt.Add(ready, started = now);
                return BlinkKeyword(now - started);
            }

            private static bool BlinkKeyword(float age) =>
                age < 0f || age >= ClockBlinkDuration || age % ClockBlinkPeriod < .13f;

            private static float ApplyInstrument(VisualElement element, ScanMask mask, float elapsed, float start, float ready)
            {
                float blinkAge = elapsed - (ready + BlinkDelay);
                float opacity = elapsed < start ? 0f : blinkAge >= 0f && elapsed < ready + InstrumentFeedbackDuration
                    && blinkAge % BlinkInterval < BlinkDimTime ? .18f : 1f;
                element.style.opacity = opacity;
                mask.Apply(elapsed - start);
                return opacity;
            }

            private bool TypeLog(float elapsed, float now)
            {
                int revealedCharacters = 0;
                for (int i = 0; i < logs.Length; i++)
                {
                    typed.Clear();
                    foreach (LogPart part in logs[i])
                    {
                        if (elapsed < part.Start) continue;
                        int count = TypedCharacterCount(part.Text, part.Start, part.Interval, elapsed);
                        if (part.Interval > 0f) revealedCharacters += count;
                        if (typed.Length == 0) typed.Append("–   ");
                        if (!part.Accent)
                            typed.Append(part.Text, 0, count);
                        else if (VisibleKeyword(part.Ready, elapsed, now))
                            typed.Append(Amber).Append(part.Text, 0, count).Append("</color>");
                        else
                        {
                            typed.Append(HiddenKeyword).Append(part.Text, 0, part.KeywordLength).Append("</color>");
                            if (count > part.KeywordLength)
                                typed.Append(Amber).Append(part.Text, part.KeywordLength, count - part.KeywordLength).Append("</color>");
                        }
                    }
                    Label label = logLabels[i];
                    label.style.display = typed.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
                    if (!typed.Equals(label.text.AsSpan())) label.text = typed.ToString();
                }
                bool advanced = revealedCharacters > typedLogCharacters;
                typedLogCharacters = revealedCharacters;
                return advanced;
            }

            private static bool SetTypedLabel(Label label, string text, int count)
            {
                int previousCount = label.text.Length;
                if (count != previousCount) label.text = text.Substring(0, count);
                return count > previousCount;
            }

            private static int TypedCharacterCount(string text, float start, float interval, float elapsed) =>
                interval > 0f && elapsed < TypingEnd(text, start, interval)
                    ? 1 + Mathf.FloorToInt((elapsed - start) / interval)
                    : text.Length;

            public void Release()
            {
                foreach (VisualElement element in new[] { ui.status, ui.ring, ui.time, ui.dateLabel,
                    position, altitude, altitudeDivider, altitudeTick, ui.frame, ui.compassHost, ui.levelIndicator, ui.sound })
                    element.style.opacity = StyleKeyword.Null;
                foreach (ScanMask mask in new[] { statusMask, clockMask, positionMask, altitudeMask, compassMask, levelMask, receiverMask })
                    mask.RemoveFromHierarchy();
                ui.frame.SetOpeningScan(null, 0);
                terminal.RemoveFromHierarchy();
                EndStandby();
            }

            // The pre-map black background makes these clipped local bands hard cuts in the native HUD.
            private sealed class ScanMask : VisualElement
            {
                private readonly VisualElement reference;
                private readonly OpeningScanBand[] bands;
                private readonly bool horizontal;
                private readonly float topInset, bottomInset;
                private int missing;

                public ScanMask(VisualElement reference, VisualElement element, bool horizontal, float topInset, float bottomInset,
                    params OpeningScanBand[] bands)
                {
                    this.reference = reference;
                    this.bands = bands;
                    this.horizontal = horizontal;
                    this.topInset = topInset;
                    this.bottomInset = bottomInset;
                    pickingMode = PickingMode.Ignore;
                    style.position = Position.Absolute;
                    style.left = style.right = style.top = style.bottom = 0f;
                    generateVisualContent += Draw;
                    element.Add(this);
                }

                public void Apply(float age)
                {
                    int next = OpeningScanBand.Missing(bands, age);
                    if (missing == next) return;
                    missing = next;
                    MarkDirtyRepaint();
                }

                private void Draw(MeshGenerationContext context)
                {
                    if (missing == 0 || contentRect.width <= 0f || contentRect.height <= topInset + bottomInset) return;
                    Painter2D p = context.painter2D;
                    p.fillColor = Color.black;
                    for (int i = 0; i < bands.Length; i++)
                    {
                        if ((missing & (1 << i)) == 0) continue;
                        OpeningScanBand band = bands[i];
                        if (horizontal)
                        {
                            float a = Mathf.Max(0f, reference.ChangeCoordinatesTo(this, new Vector2(0f, reference.layout.height * band.From)).y);
                            float b = Mathf.Min(contentRect.height, reference.ChangeCoordinatesTo(this, new Vector2(0f, reference.layout.height * band.To)).y);
                            if (b > a) HudDrawing.Rect(p, 0f, a, contentRect.width, b - a);
                        }
                        else
                        {
                            float a = Mathf.Max(0f, reference.ChangeCoordinatesTo(this, new Vector2(reference.layout.width * band.From, 0f)).x);
                            float b = Mathf.Min(contentRect.width, reference.ChangeCoordinatesTo(this, new Vector2(reference.layout.width * band.To, 0f)).x);
                            if (b > a) HudDrawing.Rect(p, a, topInset, b - a, contentRect.height - topInset - bottomInset);
                        }
                    }
                }
            }

            private sealed class RestartMeter : VisualElement
            {
                private int progress;

                public RestartMeter()
                {
                    pickingMode = PickingMode.Ignore;
                    generateVisualContent += Draw;
                }

                public bool SetProgress(int value)
                {
                    if (value == progress) return false;
                    progress = value;
                    MarkDirtyRepaint();
                    return true;
                }

                private void Draw(MeshGenerationContext context)
                {
                    const int segments = 8;
                    const float gap = 5f, skew = 4f;
                    float step = contentRect.width / segments;
                    if (step <= gap + skew) return;
                    Painter2D p = context.painter2D;
                    for (int i = 0; i < segments; i++)
                    {
                        float x = i * step;
                        DrawSegment(p, x, step - gap, contentRect.height, skew, new Color32(255, 255, 255, 5));
                        float portion = Mathf.Clamp01(progress / 100f * segments - i);
                        if (portion > 0f) DrawSegment(p, x, (step - gap) * portion, contentRect.height, skew, HudDrawing.Yellow);
                    }
                }

                private static void DrawSegment(Painter2D p, float x, float width, float height, float skew, Color color)
                {
                    p.fillColor = color;
                    HudDrawing.Polygon(p, new[] { new Vector2(x + skew, 0f), new Vector2(x + skew + width, 0f),
                        new Vector2(x + width, height), new Vector2(x, height) }, true);
                }
            }
        }
    }
}
