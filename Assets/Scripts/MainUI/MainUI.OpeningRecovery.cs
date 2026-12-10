using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    public sealed partial class MainUI
    {
        private const float RecoveryStableSeconds = .8f;
        private const float RecoverySafeBalance = .9f;

        private HeightMapPlayerSceneBootstrap recoveryPlayer;
        private VisualElement recoveryHint, recoveryBrace, recoveryBraceArrow, recoveryActionRow, recoveryActionArrow;
        private VisualElement recoveryEffort, recoveryEffortFill;
        private Label recoveryTitle, recoveryKey, recoveryAction, recoveryCadence;
        private bool recoveryActive;
        private float recoveryStableTime, recoveryOpacity;
        private bool RecoveryHintVisible => recoveryOpacity > 0f;

        internal void EnableOpeningRecoveryTutorial(HeightMapPlayerSceneBootstrap player) => recoveryPlayer = player;

        private void BindOpeningRecoveryHint()
        {
            var hint = root.Q("OpeningRecoveryHint");
            if (hint == recoveryHint) return;
            recoveryHint = hint;
            recoveryTitle = hint.Q<Label>("OpeningRecoveryTitle");
            recoveryBrace = hint.Q("OpeningRecoveryBrace");
            recoveryBraceArrow = recoveryBrace.Q("OpeningRecoveryBraceArrow");
            recoveryActionRow = hint.Q("OpeningRecoveryActionRow");
            recoveryKey = recoveryActionRow.Q<Label>("OpeningRecoveryKey");
            recoveryActionArrow = recoveryActionRow.Q("OpeningRecoveryActionArrow");
            recoveryAction = recoveryActionRow.Q<Label>("OpeningRecoveryAction");
            recoveryEffort = hint.Q("OpeningRecoveryEffort");
            recoveryCadence = recoveryEffort.Q<Label>("OpeningRecoveryCadence");
            recoveryEffortFill = recoveryEffort.Q("OpeningRecoveryEffortFill");
            recoveryBraceArrow.generateVisualContent += DrawRecoveryArrow;
            recoveryActionArrow.generateVisualContent += DrawRecoveryArrow;
        }

        internal void ResetOpeningRecoveryTutorial()
        {
            recoveryActive = false;
            recoveryStableTime = recoveryOpacity = 0f;
            if (recoveryHint != null) recoveryHint.style.display = DisplayStyle.None;
        }

        private void AdvanceOpeningRecoveryTutorial(float deltaTime)
        {
            if (recoveryPlayer == null || recoveryHint == null) return;
            if (OpeningHudPresentationBlocked || IsInventoryOpen || InventoryProgress > .001f
                || recoveryPlayer.photoMode.IsActive || recoveryPlayer.photoMode.IsInputLocked
                || recoveryPlayer.photoResultView?.IsShowing == true)
            {
                recoveryOpacity = 0f;
                recoveryHint.style.display = DisplayStyle.None;
                return;
            }

            var tumble = recoveryPlayer.tumble;
            var balance = recoveryPlayer.balance;
            var counter = balance.SelfRightingCounterDirectionLocal;
            if (tumble.State != RobotTumbleState.Upright || tumble.IsBalanceRecoveryActive || counter != Vector2.zero)
            {
                recoveryActive = true;
                recoveryStableTime = 0f;
            }
            else if (recoveryActive)
            {
                var robot = recoveryPlayer.robot;
                bool stable = !balance.IsTippedOver && balance.CurrentState.Magnitude <= RecoverySafeBalance
                    && !robot.IsLevelThreeUnstable && !robot.IsAutoAligningDownhill;
                recoveryStableTime = stable ? recoveryStableTime + Mathf.Min(Time.deltaTime, .1f) : 0f;
                if (recoveryStableTime >= RecoveryStableSeconds) recoveryActive = false;
            }

            if (!recoveryActive && !RecoveryHintVisible) return;
            float duration = recoveryActive ? OpeningControlHintFadeIn : OpeningControlHintFadeOut;
            recoveryOpacity = Mathf.MoveTowards(recoveryOpacity, recoveryActive ? 1f : 0f, deltaTime / duration);
            recoveryHint.style.display = RecoveryHintVisible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!RecoveryHintVisible) return;

            recoveryHint.style.opacity = recoveryOpacity;
            recoveryHint.style.marginLeft = OpeningHintSideOffset * fit;
            recoveryHint.style.marginTop = -132f * fit;
            recoveryHint.style.scale = new Scale(new Vector3(fit, fit, 1f));
            recoveryTitle.text = recoveryActive ? "ROLLOVER DETECTED" : "BALANCE RESTORED";
            recoveryActionRow.style.display = recoveryActive ? DisplayStyle.Flex : DisplayStyle.None;
            recoveryBrace.style.display = recoveryEffort.style.display = DisplayStyle.None;
            if (recoveryActive) ShowRecoveryAction(tumble, counter);
        }

        private void ShowRecoveryAction(RobotTumbleController tumble, Vector2 counter)
        {
            var righting = recoveryPlayer.selfRightingController;
            var arms = recoveryPlayer.armController;
            if (tumble.State is RobotTumbleState.Tumbling or RobotTumbleState.FinalRocking)
                SetRecoveryAction("WAIT FOR CHASSIS TO SETTLE");
            else if (tumble.IsSelfRightingVisualActive)
                SetRecoveryAction("GET READY TO COUNTER LANDING INERTIA", "R", righting.RequiredBraceDirectionLocal);
            else if (tumble.State == RobotTumbleState.Upright)
            {
                if (counter != Vector2.zero) SetRecoveryAction("HOLD TO COUNTER LANDING INERTIA", "R", counter);
                else SetRecoveryAction("STEADY THE BALANCE POINT", "R");
            }
            else if (!arms.IsArmModeActive)
                SetRecoveryAction("PRESS TO EXTEND ARMS", "L");
            else if (arms.VisibleDeployment01 < .999f)
                SetRecoveryAction("ARMS DEPLOYING");
            else if (!righting.IsArmSupportCorrect)
                SetRecoveryAction("HOLD TOWARD THE SUPPORT", "L", righting.RequiredBraceDirectionLocal);
            else
            {
                recoveryBrace.style.display = DisplayStyle.Flex;
                SetRecoveryArrow(recoveryBraceArrow, righting.RequiredBraceDirectionLocal);
                if (righting.State == RobotSelfRightingState.ReturningAfterFailure)
                {
                    SetRecoveryAction("WAIT FOR BALANCE POINT TO RESET");
                    return;
                }
                SetRecoveryAction("FLICK TOWARD CENTER, RELEASE, REPEAT", "R", righting.RequiredEffortDirectionLocal);
                recoveryEffort.style.display = DisplayStyle.Flex;
                recoveryCadence.text = $"{righting.RequiredEffortPushFrequency:0.#} FLICKS / SEC";
                recoveryEffortFill.style.width = Length.Percent(righting.PullProgress01 * 100f);
            }
        }

        private void SetRecoveryAction(string text, string key = "", Vector2 direction = default)
        {
            recoveryAction.text = text;
            recoveryKey.text = key;
            recoveryKey.style.display = key.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            SetRecoveryArrow(recoveryActionArrow, direction);
        }

        private static void SetRecoveryArrow(VisualElement arrow, Vector2 direction)
        {
            arrow.style.display = direction == Vector2.zero ? DisplayStyle.None : DisplayStyle.Flex;
            arrow.style.rotate = new Rotate(Mathf.Atan2(-direction.y, direction.x) * Mathf.Rad2Deg);
        }

        private static void DrawRecoveryArrow(MeshGenerationContext context)
        {
            Vector2 center = context.visualElement.contentRect.center;
            Vector2 tip = center + Vector2.right * 8f;
            var painter = context.painter2D;
            painter.strokeColor = HudDrawing.Yellow;
            painter.lineWidth = 1.5f;
            painter.lineJoin = LineJoin.Round;
            HudDrawing.Line(painter, center - Vector2.right * 8f, tip);
            painter.BeginPath();
            painter.MoveTo(center + new Vector2(2f, -5f));
            painter.LineTo(tip);
            painter.LineTo(center + new Vector2(2f, 5f));
            painter.Stroke();
        }
    }
}
