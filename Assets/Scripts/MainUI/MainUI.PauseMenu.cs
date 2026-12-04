using System.Collections.Generic;
using AnimalGame.AnimalDebug;
using AnimalGame.MapTest;
using AnimalGame.Tutorial;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    public sealed partial class MainUI
    {
        private const float PauseStickThreshold = .55f;
        private const float PauseNavigationDelay = .35f;
        private const float PauseNavigationRepeat = .13f;
        private const float PauseRowStagger = .1f;
        private const float PauseRowDuration = .2f;
        private const float PauseRowEntryDistance = 48f;
        private const float PauseRowExitDistance = 144f;
        private const float PauseRowRingGap = 40f;
        private const float PauseRowRightOffset = 28f;
        private const float PauseControlsFadeSeconds = .3f;
        private const float PauseControlsVerticalOffset = 24f;
        private const string SelectedPauseOption = "pause-menu-item--selected";
        private const string ConfirmedPauseOption = "pause-menu-item--confirmed";
        private static readonly string PauseSelectionDash = $"<color=#{ColorUtility.ToHtmlStringRGB(HudDrawing.Yellow)}>-</color>";

        private VisualElement pauseMenu;
        private Label pauseControlsOption;
        private VisualElement pauseControlsGuide;
        private VisualElement pauseWorldShade;
        private Vector2 pauseShadeCenter;
        private float pauseShadeRadius;
        private readonly List<(Label Element, string Caption)> pauseOptions = new();
        private readonly List<(VisualElement element, StyleFloat inlineOpacity, float resolvedOpacity)> pauseHud = new();
        private bool pauseMenuOpen;
        private bool pauseControlsOpen;
        private float pauseControlsProgress;
        private float pauseMenuProgress;
        private float pauseCloseStartProgress;
        private int pauseSelection, pauseDirection;
        private float nextPauseRepeat;

        internal bool IsPauseMenuActive => pauseMenuOpen || pauseMenuProgress > 0f;
        internal float PauseWorldShadeProgress => IsPauseMenuActive
            ? EasePanel(pauseMenuProgress, pauseMenuOpen) : 0f;
        internal float PauseHudOpacity => 1f - Mathf.SmoothStep(0f, 1f, pauseMenuProgress);
        private float PauseTransitionDuration =>
            Mathf.Max(animationDuration, (pauseOptions.Count - 1) * PauseRowStagger + PauseRowDuration);

        private void BindPauseMenu()
        {
            RestorePauseHud();
            if (pauseWorldShade != null) pauseWorldShade.generateVisualContent -= DrawPauseWorldShade;
            pauseWorldShade = stage.Q("PauseWorldShade");
            pauseWorldShade.generateVisualContent += DrawPauseWorldShade;
            VisualElement menu = stage.Q("PauseMenu");
            if (pauseMenu != menu)
            {
                pauseMenu = menu;
                pauseOptions.Clear();
                pauseMenu.Query<Label>().ForEach(option =>
                {
                    option.enableRichText = true;
                    pauseOptions.Add((option, option.text));
                });
            }
            pauseControlsOption = pauseMenu.Q<Label>("PauseControlsOption");
            pauseControlsGuide = ring.Q("PauseControlsGuide");
            if (IsPauseMenuActive)
            {
                ShowPauseMenu();
                RefreshPauseSelection();
            }
        }

        private void UpdatePauseMenuInput()
        {
            Gamepad pad = Gamepad.current;
            if (!IsPauseMenuActive)
            {
                bool openPressed = Input.GetKeyDown(KeyCode.X) || pad?.startButton.wasPressedThisFrame == true;
                if (openPressed && CanOpenPauseMenu())
                {
                    pauseMenuOpen = true;
                    pauseSelection = 0;
                    pauseDirection = 0;
                    AcquirePause();
                    ShowPauseMenu();
                    RefreshPauseSelection();
                }
                return;
            }

            if (!pauseMenuOpen) return;
            Vector2 stick = pad?.leftStick.ReadValue() ?? Vector2.zero;
            float vertical = pad?.dpad.ReadValue().y ?? 0f;
            if (vertical == 0f && Mathf.Abs(stick.y) > Mathf.Abs(stick.x)) vertical = stick.y;
            int keyboardVertical = (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0);
            if (keyboardVertical != 0) vertical = keyboardVertical;
            int direction = vertical > PauseStickThreshold ? -1 : vertical < -PauseStickThreshold ? 1 : 0;
            float now = Time.unscaledTime;
            if (direction != 0 && (direction != pauseDirection || now >= nextPauseRepeat))
            {
                pauseSelection = (pauseSelection + direction + pauseOptions.Count) % pauseOptions.Count;
                RefreshPauseSelection();
                nextPauseRepeat = now + (direction != pauseDirection ? PauseNavigationDelay : PauseNavigationRepeat);
            }
            pauseDirection = direction;

            bool backPressed = Input.GetKeyDown(KeyCode.Escape) || pad?.buttonEast.wasPressedThisFrame == true;
            bool gamepadConfirmPressed = pad?.buttonSouth.wasPressedThisFrame == true;
            bool confirmPressed = gamepadConfirmPressed || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
            if (backPressed && (pauseControlsOpen || pauseControlsProgress > 0f))
            {
                pauseControlsOpen = false;
                RefreshPauseSelection();
                return;
            }

            if (confirmPressed && !backPressed)
            {
                bool controlsSelected = pauseOptions[pauseSelection].Element == pauseControlsOption;
                if (pauseControlsOpen != controlsSelected)
                {
                    pauseControlsOpen = controlsSelected;
                    RefreshPauseSelection();
                }
                if (controlsSelected)
                {
                    if (gamepadConfirmPressed) TutorialContinueInput.DisarmUntilRelease(gameObject.scene);
                    return;
                }
            }

            bool continuePressed = pauseSelection == 0 && confirmPressed;
            if (backPressed || continuePressed)
            {
                if (continuePressed && gamepadConfirmPressed) TutorialContinueInput.DisarmUntilRelease(gameObject.scene);
                pauseCloseStartProgress = pauseMenuProgress;
                pauseMenuOpen = false;
                if (pauseMenuProgress == 0f) ResetPauseMenu();
            }
        }

        private bool CanOpenPauseMenu()
        {
            if (BlocksGameplay || Time.timeScale <= 0f || DebugUI.BlocksOtherPanels
                || HeightMapPlayerSceneBootstrap.StationPlugOwnsInput
                || TutorialTipOverLesson.BlocksGameplayForReading(gameObject)
                || !TryGetRingScreenGeometry(out _, out _)) return false;

            var bootstrap = HeightMapPlayerSceneBootstrap.inst;
            return bootstrap == null || ((bootstrap.photoMode == null
                || (!bootstrap.photoMode.IsActive && !bootstrap.photoMode.IsInputLocked))
                && (bootstrap.photoResultView == null || !bootstrap.photoResultView.IsShowing));
        }

        private void RefreshPauseSelection()
        {
            for (int i = 0; i < pauseOptions.Count; i++)
            {
                var (option, caption) = pauseOptions[i];
                int distance = Mathf.Abs(i - pauseSelection);
                bool selected = distance == 0;
                bool confirmed = pauseControlsOpen && option == pauseControlsOption;
                option.EnableInClassList(SelectedPauseOption, selected);
                option.EnableInClassList(ConfirmedPauseOption, confirmed);
                option.text = selected ? $"{PauseSelectionDash}{caption}{PauseSelectionDash}" : caption;
                Color color = confirmed ? HudDrawing.Yellow : Color.white;
                color.a = confirmed ? 1f : Mathf.Clamp01(1f - .16f * distance);
                option.style.color = color;
            }
        }

        private void ApplyPauseMenuLayout(float settledRingDisplacement)
        {
            if (!Positive(pauseMenu.layout.height)) return;

            Vector2 center = viewportOffset + GetAuthoredRingCenter(outerRing) * fit;
            center.x += settledRingDisplacement * fit;
            float radius = (outerRing.Radius + outerRing.lineWidth * .5f) * fit * discoveryScanDiscScale;
            float duration = PauseTransitionDuration;
            float elapsed = pauseMenuProgress * duration;
            float entryElapsed = pauseMenuOpen ? elapsed : pauseCloseStartProgress * duration;
            float exitMotion = pauseMenuOpen ? 0f : Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(0f, Mathf.Min(entryElapsed, PauseRowDuration), entryElapsed - elapsed));

            for (int i = 0; i < pauseOptions.Count; i++)
            {
                Label option = pauseOptions[i].Element;
                float lineY = pauseMenu.layout.y + option.layout.yMax;
                float vertical = lineY - center.y;
                float edgeX = center.x + Mathf.Sqrt(Mathf.Max(0f, radius * radius - vertical * vertical));
                float entryMotion = Mathf.SmoothStep(0f, 1f, (entryElapsed - i * PauseRowStagger) / PauseRowDuration);
                float slide = PauseRowEntryDistance * (entryMotion - 1f) + PauseRowExitDistance * exitMotion;
                option.style.opacity = entryMotion * (1f - exitMotion);
                option.style.fontSize = 62f * fit;
                option.style.translate = new Translate(
                    edgeX - pauseMenu.layout.x + (PauseRowRingGap + slide) * fit + PauseRowRightOffset, 0f);
            }
        }

        private void RefreshPauseWorldShade(float motion)
        {
            pauseWorldShade.style.opacity = motion;
            if (!TryGetOuterRingScreenGeometry(out Vector2 center, out float radius)) return;

            center.y = Screen.height - center.y;
            Vector2 localCenter = pauseWorldShade.WorldToLocal(RuntimePanelUtils.ScreenToPanel(root.panel, center));
            Vector2 localEdge = pauseWorldShade.WorldToLocal(
                RuntimePanelUtils.ScreenToPanel(root.panel, center + Vector2.right * radius));
            float localRadius = Vector2.Distance(localCenter, localEdge);
            if (localCenter == pauseShadeCenter && Mathf.Approximately(localRadius, pauseShadeRadius)) return;
            pauseShadeCenter = localCenter;
            pauseShadeRadius = localRadius;
            pauseWorldShade.MarkDirtyRepaint();
        }

        private void ApplyPauseControlsPresentation()
        {
            float blend = Mathf.SmoothStep(0f, 1f, pauseControlsProgress);
            outerRing.InteriorCover = blend;
            innerRing.style.opacity = 1f - blend;
            pauseControlsGuide.style.opacity = blend;
            pauseControlsGuide.style.display = blend > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            if (blend > 0f)
                pauseControlsGuide.style.translate = new Translate(0f,
                    PauseControlsVerticalOffset / (fit * discoveryScanDiscScale));
        }

        private void DrawPauseWorldShade(MeshGenerationContext context)
        {
            if (pauseShadeRadius <= 0f) return;
            Vector2 size = pauseWorldShade.contentRect.size;
            Painter2D painter = context.painter2D;
            painter.fillColor = new Color(0f, 0f, 0f, .94f);
            painter.BeginPath();
            painter.MoveTo(Vector2.zero);
            painter.LineTo(new Vector2(size.x, 0f));
            painter.LineTo(size);
            painter.LineTo(new Vector2(0f, size.y));
            painter.ClosePath();
            painter.MoveTo(pauseShadeCenter + Vector2.right * pauseShadeRadius);
            for (int degrees = 2; degrees < 360; degrees += 2)
                painter.LineTo(pauseShadeCenter + HudDrawing.Radial(degrees) * pauseShadeRadius);
            painter.ClosePath();
            painter.Fill(FillRule.OddEven);
        }

        private void ShowPauseMenu()
        {
            foreach (VisualElement child in stage.Children())
                if (child != view && child != frame && child != pauseMenu && child != pauseWorldShade)
                    CapturePauseHud(child);
            foreach (VisualElement child in root.Children())
                if (child != stage && !child.Contains(stage)) CapturePauseHud(child);
            CapturePauseHud(inventory);
            pauseWorldShade.style.opacity = 0f;
            pauseWorldShade.style.display = DisplayStyle.Flex;
            foreach (var option in pauseOptions) option.Element.style.opacity = 0f;
            pauseMenu.style.display = DisplayStyle.Flex;
        }

        private void CapturePauseHud(VisualElement element)
        {
            pauseHud.Add((element, element.style.opacity, element.resolvedStyle.opacity));
        }

        private void RefreshPauseHud()
        {
            float opacity = PauseHudOpacity;
            foreach (var item in pauseHud) item.element.style.opacity = item.resolvedOpacity * opacity;
        }

        private void RestorePauseHud()
        {
            foreach (var item in pauseHud) item.element.style.opacity = item.inlineOpacity;
            pauseHud.Clear();
        }

        private void ResetPauseMenu()
        {
            pauseMenuOpen = false;
            pauseMenuProgress = 0f;
            pauseControlsOpen = false;
            pauseControlsProgress = 0f;
            if (pauseControlsGuide != null) ApplyPauseControlsPresentation();
            if (pauseWorldShade != null) pauseWorldShade.style.display = DisplayStyle.None;
            if (pauseMenu != null) pauseMenu.style.display = DisplayStyle.None;
            RestorePauseHud();
        }
    }
}
