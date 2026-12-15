using AnimalGame.Animals;
using AnimalGame.Garbage;
using AnimalGame.MapTest;
using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.Tutorial;
using AnimalGame.World.Map;
using UnityEngine;
using UnityEngine.UIElements;
using Gesture = AnimalGame.RobotMap.ScanChargeUI.GestureResult;

namespace AnimalGame.MainUI
{
    public sealed partial class MainUI
    {
        internal const float HintDelay = .8f;
        internal const float HintDuration = 3f;
        private const float RetryWindow = 4f;
        private enum Suggestion { None, Deploy, MoveArms, Inlet, Throttle, Terrain, Legend, Interest, Animal, Camera, Socket }

        // Only the current situation has a timer. Briefly crossing a boundary
        // cannot keep restarting a reminder that has already finished.
        private struct Dwell
        {
            private Suggestion suggestion;
            private int target;
            private float start, lastSeen;

            // A single sound ripple can fade before the player has finished looking.
            internal bool ObservingSound => suggestion == Suggestion.Interest && Time.time < start + HintDelay + HintDuration;

            internal bool Show(Suggestion next, int id = 0, float delay = HintDelay)
            {
                float now = Time.time;
                if (next != suggestion || id != target || now - lastSeen >= 1f)
                {
                    suggestion = next;
                    target = id;
                    start = now;
                }
                lastSeen = now;
                float age = now - start - delay;
                return age >= 0f && age < HintDuration;
            }
        }

        private ContextHintView contextHints;
        private VisualElement contextHelpKey, missingHandRing;
        private Label cargoTabTitle;
        private RecyclingInletOutline inletOutline;
        private Dwell dwell;
        private float helpUntil, cargoOverflowUntil, scanRetryUntil, frameRetryUntil, frameAdviceUntil;
        private Gesture scanAdvice;
        private PhotoResultUI.FrameIssue frameIssue;
        private bool aimed, contextOwnsInput, correctingBalance;
        private bool ManualHelp => Time.time < helpUntil;

        internal static float TabPulse(float remaining) =>
            remaining > 0f ? .75f + .25f * Mathf.Cos(remaining * Mathf.PI * 2f) : 1f;

        internal void ResetContextHints()
        {
            dwell = default;
            scanRetryUntil = helpUntil = cargoOverflowUntil = 0f;
            scanAdvice = Gesture.None;
            aimed = contextOwnsInput = correctingBalance = false;
            ResetFrameAdvice();
            if (contextHints != null) contextHints.style.display = DisplayStyle.None;
            if (contextHelpKey != null) contextHelpKey.style.display = DisplayStyle.None;
            if (cargoTabTitle != null) cargoTabTitle.style.opacity = 1f;
            if (socketArrow != null) socketArrow.style.display = DisplayStyle.None;
            if (missingHandRing != null) missingHandRing.style.display = DisplayStyle.None;
            inletOutline?.Hide();
            if (openingWasteWaypoint != null && openingWasteWaypoint.HasTarget) openingWasteWaypoint.ClearTarget();
        }

        internal void AdvanceContextHints(Camera camera)
        {
            if (hintPlayer == null) return;
            var robot = hintPlayer.robot;
            var photo = hintPlayer.photoMode;
            var arms = hintPlayer.armController;
            if (OpeningControlHintsBlocked || IsInventoryOpen || InventoryProgress > .001f || robotNotebookOpen
                || stage?.panel == null || robot.IgnoreCollisionAndTerrain || robot.IsMovementLocked
                || hintPlayer.photoResultView?.IsShowing == true || photo.IsReviewing || hintPlayer.heightMotion.IsAirborne)
            {
                ResetContextHints();
                return;
            }

            contextHints ??= new ContextHintView();
            if (contextHints.parent != stage) stage.Add(contextHints);
            contextHints.Begin();
            cargoTabTitle.style.opacity = TabPulse(cargoOverflowUntil - Time.time);
            contextOwnsInput = correctingBalance = false;
            if (socketArrow != null) socketArrow.style.display = DisplayStyle.None;
            if (missingHandRing != null) missingHandRing.style.display = DisplayStyle.None;
            inletOutline?.Hide();

            bool driving = !photo.IsActive && arms.isActiveAndEnabled && arms.CanControlArms;
            bool lesson = GuideOpeningWaste(arms, driving);
            bool canQuery = driving || (photo.IsActive && !photo.IsInputLocked);
            contextHelpKey.style.display = canQuery ? DisplayStyle.Flex : DisplayStyle.None;
            if (!canQuery) helpUntil = 0f;
            else if (AdaptiveLegacyGamepadInput.WasDpadDownPressedThisFrame())
                helpUntil = ManualHelp ? 0f : Time.time + 5f;

            if (photo.IsActive)
            {
                scanRetryUntil = 0f;
                ShowPhotoHints(photo, robot);
            }
            else
            {
                aimed = false;
                ResetFrameAdvice();
                if (driving) ShowRobotHints(camera, robot, arms, lesson);
                else dwell = default;
            }
            contextHints.Present(fit, photo.IsActive, correctingBalance);
            if (contextHints.HasRows || photo.IsActive || arms.IsArmModeActive)
            {
                // Each opening lesson restores its own display on the next frame.
                openingExpansionHint.style.display = DisplayStyle.None;
                openingDrivingHint.style.display = openingTraversalHint.style.display = DisplayStyle.None;
                openingInterestScanHint.style.display = stationSignalPrompt.style.display = DisplayStyle.None;
                openingWildlifeHint.style.display = DisplayStyle.None;
                openingGoalHint.style.display = openingCargoHint.style.display = DisplayStyle.None;
            }
        }

        // World prompts are placed after HUD projection. A device that has
        // captured input keeps its prompt. Idle suggestions yield to nearby A actions.
        internal bool AllowInteractionPrompt(bool ownsInput)
        {
            if (hintPlayer == null || ownsInput) return true;
            if (RecoveryHintVisible || contextOwnsInput) return false;
            if (socketArrow != null) socketArrow.style.display = DisplayStyle.None;
            if (contextHints != null) contextHints.style.display = DisplayStyle.None;
            return true;
        }

        private void ShowRobotHints(Camera camera, RobotMover robot, RobotArmController arms, bool lesson)
        {
            var balance = hintPlayer.balance;
            var state = balance.CurrentState;
            var scan = hintPlayer.scanChargeUi;
            TrackScanGesture(scan.LastGesture);
            if (dwell.ObservingSound && (scan.LastGesture == Gesture.Fired || arms.IsArmModeActive || ManualHelp))
                dwell = default;
            if (state.Level >= RobotBalanceLevel.Critical && !robot.SpiderAnchorBlocksSteering
                && balance.NeedsCounterbalance)
            {
                correctingBalance = contextOwnsInput = true;
                contextHints.Line("R", "SHIFT WEIGHT", -state.NormalizedLocalOffset);
                return;
            }

            if (arms.HeldObject != null)
            {
                contextOwnsInput = true;
                ShowHeldHints(camera, robot, arms, lesson);
                return;
            }
            if (Time.time < cargoOverflowUntil && !ManualHelp)
            {
                contextHints.Line(null, "SOME MATERIALS DID NOT FIT");
                if (!IsCargoLocked) contextHints.Line(null, "OPEN CARGO", dpad: Vector2.right);
                return;
            }
            if (socketFrame == Time.frameCount && !ManualHelp)
            {
                if (dwell.Show(Suggestion.Socket)) ShowSocketSide(camera);
                return;
            }
            if (arms.IsArmModeActive)
            {
                if (arms.ClawsCanContactWorld) ShowClawHints(camera, arms, lesson);
                return;
            }
            if (arms.State != RobotArmState.Retracted) return;
            if (ManualHelp)
            {
                contextOwnsInput = true;
                ShowDrivingControls();
                return;
            }
            if (lesson)
            {
                ShowArmToggleHint();
                return;
            }
            if (scan.IsFullyCharged)
            {
                contextOwnsInput = true;
                contextHints.Line("LB", "RELEASE TO SCAN");
                return;
            }
            if (openingDrivingHintOpacity > 0f || openingTraversalHintRemaining > 0f
                || openingInterestScanHintOpacity > 0f || openingWildlifePrompt != OpeningWildlifePrompt.None
                || openingGoalHintOpacity > 0f || openingCargoHintOpacity > 0f || openingRepairHintOpacity > 0f
                || robot.SpiderAnchorBlocksSteering) return;

            bool uphill = IsStrugglingUphill(robot);
            if (Time.time < scanRetryUntil && scanAdvice != Gesture.None)
            {
                if (scanAdvice == Gesture.SingleTap) contextHints.Line("LBx2", "LANDSCAPE SCAN");
                if (!uphill || scanAdvice == Gesture.EarlyRelease)
                    contextHints.Line("LB", "HOLD UNTIL FULL, THEN RELEASE");
                return;
            }
            if (scan.IsCharging || scan.IsGestureHeld || scan.LastGesture == Gesture.Fired) return;
            if (uphill)
            {
                if (hintPlayer.scanOverlay.HasActiveSnapshot)
                {
                    if (dwell.Show(Suggestion.Legend)) contextHints.Line(null, "+ PASSABLE    X BLOCKED");
                }
                else if (dwell.Show(Suggestion.Terrain, delay: robot.IsLevelThreeUnstable ? 0f : HintDelay))
                    contextHints.Line("LBx2", "LANDSCAPE SCAN");
                return;
            }

            if (Mathf.Abs(robot.CurrentSpeed) > .08f || Mathf.Abs(robot.CurrentTurnSpeed) > 5f
                || Mathf.Abs(robot.CurrentThrottleInput) > .05f || robot.CurrentTerrainVelocity.sqrMagnitude > .01f
                || robot.CurrentWaterFlowVelocity.sqrMagnitude > .01f)
            {
                if (dwell.ObservingSound) dwell = default;
                return;
            }
            if (Mathf.Abs(AdaptiveLegacyGamepadInput.ReadLeftStick().y) > .65f)
            {
                if (dwell.Show(Suggestion.Throttle))
                {
                    contextHints.Line("RT", "FORWARD");
                    contextHints.Line("LT", "REVERSE");
                }
                return;
            }

            var waste = arms.WasteInFront();
            if (waste != null)
            {
                if (dwell.Show(Suggestion.Deploy, waste.GetInstanceID())) ShowArmToggleHint();
            }
            else if (hintPlayer.bioScan.AnimalMarkers.HasVisibleScannedAnimal())
            {
                if (hintPlayer.photoMode.CanOfferCamera && dwell.Show(Suggestion.Animal))
                    contextHints.Line("RB", "OPEN CAMERA");
            }
            else if (stationSignalMap == null && WorldMapUI.Instance != null && WorldMapUI.Instance.RemindOpenMap)
                contextHints.Line(WorldMapUI.OpenControlLabel, "OPEN MAP");
            else if (!hintPlayer.bioScan.HasActiveReleasedScanWaves
                && (dwell.ObservingSound || (TryGetRingScreenGeometry(out var center, out float radius)
                    && AnimalSoundWaveManager.HasVisibleCue(camera, center, radius)))
                && dwell.Show(Suggestion.Interest))
                contextHints.Line("LB", "HOLD & RELEASE FOR INTEREST SCAN");
        }

        private static bool IsStrugglingUphill(RobotMover robot)
        {
            var result = robot.CurrentTraversalResult;
            if (result.BlockReason is TraversalBlockReason.Obstacle or TraversalBlockReason.Boundary
                or TraversalBlockReason.DeepWater or TraversalBlockReason.UnsafeDownhill) return false;
            if (robot.IsLevelThreeUnstable) return true;
            if (Mathf.Abs(robot.CurrentThrottleInput) < .05f) return false;
            if (robot.IsSlopeBlocked && result.BlockReason == TraversalBlockReason.Slope) return true;
            Vector2 drive = (Vector2)robot.transform.up * Mathf.Sign(robot.CurrentThrottleInput);
            return result.SignedSlopeAngle > 0f
                && Vector2.Dot(robot.CurrentTerrainVelocity, drive) < -Mathf.Abs(robot.CurrentSpeed) - .05f;
        }

        private void TrackScanGesture(Gesture result)
        {
            if (result == Gesture.None) return;
            if (result == Gesture.Fired)
            {
                scanAdvice = Gesture.None;
                scanRetryUntil = 0f;
                return;
            }
            scanAdvice = Time.time < scanRetryUntil ? result : Gesture.None;
            scanRetryUntil = Time.time + (scanAdvice == Gesture.None ? RetryWindow : HintDuration);
        }

        private void ShowArmToggleHint() =>
            contextHints.Line("L", "Press Left Joystick to Extend Arm", motion: HintKeyMotion.Tap);

        private void ShowDrivingControls()
        {
            contextHints.Line("RT / LT", "FORWARD / REVERSE");
            contextHints.Line("L", "STEER");
            contextHints.Line("R", "SHIFT WEIGHT");
            ShowArmToggleHint();
            contextHints.Line("LBx2", "LANDSCAPE SCAN");
            contextHints.Line("LB", "HOLD & RELEASE FOR INTEREST SCAN");
            if (hintPlayer.photoMode.CanOfferCamera) contextHints.Line("RB", "OPEN CAMERA");
            contextHints.Line(WorldMapUI.OpenControlLabel, "OPEN MAP");
            if (HasRobotNotebook) contextHints.Line(null, SaveSystem.HasReprogrammedGoalModule
                ? RobotNotebookView.ReprogrammedTitle : "GOAL", dpad: Vector2.left);
            if (!IsCargoLocked) contextHints.Line(null, "CARGO", dpad: Vector2.right);
            if (OpeningWildlifeTutorial.CatalogUnlocked(gameObject.scene))
                contextHints.Line(null, "PHOTOS / CATALOG", dpad: Vector2.up);
        }

        private void ShowClawHints(Camera camera, RobotArmController arms, bool lesson)
        {
            var grip = arms.FindGrip(out _, out int missing);
            if (arms.IsGripClosed && missing != 0)
            {
                contextOwnsInput = true;
                MarkMissingHand(camera, missing == 1 ? arms.LeftHandWorld : arms.RightHandWorld);
                contextHints.Line("L", "ALIGN BOTH CLAWS");
                return;
            }
            if (ManualHelp || lesson)
            {
                contextOwnsInput = ManualHelp;
                contextHints.Line("L", "MOVE ARMS", motion: lesson ? HintKeyMotion.Orbit : HintKeyMotion.None);
                if (ManualHelp) contextHints.Line("R", "STEER LEFT / RIGHT");
                contextHints.Line("A", "HOLD TO GRAB / RELEASE TO DROP",
                    motion: lesson ? HintKeyMotion.Hold : HintKeyMotion.None);
                contextHints.Line("B", "RETRACT ARMS", motion: HintKeyMotion.Tap);
            }
            else if (grip != null && !arms.IsGripClosed) contextHints.Line("A", "HOLD TO GRAB");
            else if (arms.VisualControlInput == Vector2.zero && dwell.Show(Suggestion.MoveArms))
            {
                contextHints.Line("L", "MOVE ARMS");
                contextHints.Line("B", "RETRACT ARMS", motion: HintKeyMotion.Tap);
            }
        }

        private void ShowHeldHints(Camera camera, RobotMover robot, RobotArmController arms, bool lesson)
        {
            var held = arms.HeldObject;
            if (held.TryGetComponent(out HeavyGarbagePull pull) && pull.isActiveAndEnabled)
            {
                contextHints.Line("A", "KEEP HOLDING");
                if (pull.HasGripAnchor && (robot.HeavyPullMovementBlocked || arms.IsBlocked))
                    contextHints.Line(null, "CLEAR SPACE BEHIND YOU");
                else
                {
                    contextHints.Line("LT", "REVERSE TO BREAK");
                    contextHints.PullProgress(pull.Progress);
                }
                return;
            }
            if (!arms.TryGetRecyclingInlet(out Vector2 center, out Vector2 half))
            {
                contextHints.Line("A", "RELEASE TO DROP");
                return;
            }
            inletOutline ??= new RecyclingInletOutline();
            if (inletOutline.parent != stage) stage.Add(inletOutline);
            inletOutline.Show(camera, hintPlayer.robotObject.GetComponent<RobotMarkerView>().MarkerVisualRoot, center, half);
            if (arms.IsRecycleReady)
            {
                if (held.CanRecycleIntoCargo) contextHints.Line("A", "RELEASE TO RECYCLE");
                else contextHints.Line(null, "CARGO FULL");
            }
            else if (lesson || ManualHelp || (arms.VisualControlInput == Vector2.zero
                && dwell.Show(Suggestion.Inlet, held.GetInstanceID())))
            {
                contextHints.Line("A", "KEEP HOLDING");
                contextHints.Line("L", "MOVE TO YELLOW INLET");
            }
        }

        internal void ReportFramingResult(PhotoResultUI source, PhotoResultUI.FrameIssue issue)
        {
            if (hintPlayer == null || hintPlayer.photoResultUi != source) return;
            if (issue == PhotoResultUI.FrameIssue.None) { ResetFrameAdvice(); return; }
            if (Time.time < frameRetryUntil) frameAdviceUntil = Time.time + HintDuration;
            frameIssue = issue;
            frameRetryUntil = Time.time + RetryWindow;
        }

        private void ResetFrameAdvice()
        {
            frameIssue = PhotoResultUI.FrameIssue.None;
            frameRetryUntil = frameAdviceUntil = 0f;
        }

        private void ShowPhotoHints(PhotoModeController photo, RobotMover robot)
        {
            contextOwnsInput = true;
            if (photo.IsEntering || photo.IsExiting)
            {
                dwell = default;
                return;
            }
            if (photo.IsCapturing || photo.IsFocusing) return;
            if (photo.IsFocused)
            {
                if (photo.AwaitingShutterPress) contextHints.Line("RB", "TAKE PHOTO");
                else if (!photo.HoldTakesPhoto) contextHints.Line("RB", "RELEASE, THEN PRESS TO SHOOT");
                return;
            }
            if (Time.time < frameAdviceUntil && !ManualHelp)
            {
                contextHints.Line(null, frameIssue == PhotoResultUI.FrameIssue.TooSmall
                    ? "MOVE CLOSER" : "KEEP SUBJECT IN FRAME");
                return;
            }
            bool fixedLens = photo.UsesFixedPrimeHandling;
            aimed |= fixedLens ? Mathf.Abs(robot.CurrentTurnSpeed) > 5f || Mathf.Abs(robot.CurrentThrottleInput) > .05f
                : AdaptiveLegacyGamepadInput.ReadRightStick().sqrMagnitude > .04f;
            if (!ManualHelp && openingWildlifePrompt != OpeningWildlifePrompt.Shot
                && !dwell.Show(Suggestion.Camera, delay: .25f)) return;
            if (!aimed || ManualHelp)
            {
                if (fixedLens) contextHints.Line("L", "TURN TO FRAME");
                else contextHints.Line("R", "AIM", motion: HintKeyMotion.Orbit);
            }
            if (fixedLens && ManualHelp) contextHints.Line("RT / LT", "MOVE TO FRAME");
            contextHints.Line("RB", photo.HoldTakesPhoto ? "HOLD TO TAKE PHOTO" : "HOLD TO FOCUS", motion: HintKeyMotion.Hold);
            if (ManualHelp) contextHints.Line("B", "CLOSE CAMERA");
        }
    }
}
