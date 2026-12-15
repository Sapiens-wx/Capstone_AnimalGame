using System;
using System.Collections.Generic;
using System.IO;
using AnimalGame.AnimalDebug;
using AnimalGame.Garbage;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.Tutorial;
using AnimalGame.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    public sealed partial class MainUI
    {
        private const float PauseRowStagger = .1f;
        private const float PauseRowDuration = .2f;
        private const float PauseRowEntryDistance = 48f;
        private const float PauseRowExitDistance = 144f;
        private const float PauseRowRingGap = 40f;
        private const float PauseRowRightOffset = 28f;
        private const float PausePanelFadeSeconds = .3f;
        private const float PauseControlsVerticalOffset = 24f;

        private enum PausePanel { None, Controls, Save, Load }

        private VisualElement pauseMenu;
        private VisualElement pauseControlsGuide;
        private SaveSlotList pauseSlots;
        private VisualElement pauseWorldShade;
        private Vector2 pauseShadeCenter;
        private float pauseShadeRadius;
        private readonly List<(Label Element, string Caption)> pauseOptions = new();
        private readonly List<(VisualElement element, StyleFloat inlineOpacity, float resolvedOpacity)> pauseHud = new();
        private bool pauseMenuOpen;
        private PausePanel pausePanel, visiblePausePanel;
        private float pausePanelProgress;
        private bool pauseSlotsFocused;
        private bool changingSceneFromPause;
        private float pauseMenuProgress;
        private float pauseCloseStartProgress;
        private int pauseSelection;
        private GameMenuNavigation pauseNavigation;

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
            pauseControlsGuide = ring.Q("PauseControlsGuide");
            BindPauseControlsArtwork();
            pauseSlots = new SaveSlotList(ring.Q("PauseSaveSlots"));
            if (pausePanel is PausePanel.Save or PausePanel.Load)
            {
                pauseSlots.Open(loadMode: pausePanel == PausePanel.Load);
                pauseSlots.SetFocused(pauseSlotsFocused);
            }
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
                    pauseNavigation = default;
                    AcquirePause();
                    ShowPauseMenu();
                    RefreshPauseSelection();
                }
                return;
            }

            if (!pauseMenuOpen || changingSceneFromPause) return;
            bool backPressed = GameMenuNavigation.BackPressed;
            bool gamepadConfirmPressed = GameMenuNavigation.GamepadConfirmPressed;
            bool confirmPressed = gamepadConfirmPressed || GameMenuNavigation.KeyboardConfirmPressed;
            if (pauseSlotsFocused)
            {
                if (backPressed)
                {
                    pauseSlotsFocused = false;
                    pauseSlots.SetFocused(false);
                    RefreshPauseSelection();
                    return;
                }
                pauseSlots.Move(ref pauseNavigation);
                if (pauseSlots.UpdateDeleteInput()) return;
                if (confirmPressed)
                {
                    if (gamepadConfirmPressed) TutorialContinueInput.DisarmUntilRelease(gameObject.scene);
                    ConfirmPauseSlot();
                }
                return;
            }

            int next = pauseNavigation.Move(pauseSelection, pauseOptions.Count);
            if (next != pauseSelection)
            {
                pauseSelection = next;
                RefreshPauseSelection();
            }
            if (backPressed)
            {
                if (pausePanel == PausePanel.Controls) SelectPausePanel(PausePanel.None);
                else ClosePauseMenu();
                return;
            }
            if (!confirmPressed) return;

            switch (pauseOptions[pauseSelection].Element.name)
            {
                case "PauseContinueOption":
                    if (gamepadConfirmPressed) TutorialContinueInput.DisarmUntilRelease(gameObject.scene);
                    ClosePauseMenu();
                    break;
                case "PauseSaveOption":
                    SelectPausePanel(PausePanel.Save);
                    break;
                case "PauseLoadOption":
                    SelectPausePanel(PausePanel.Load);
                    break;
                case "PauseControlsOption":
                    if (gamepadConfirmPressed) TutorialContinueInput.DisarmUntilRelease(gameObject.scene);
                    SelectPausePanel(PausePanel.Controls);
                    break;
                case "PauseQuitOption":
                    GameSceneTransition.Load(StartMenuController.ScenePath);
                    changingSceneFromPause = true;
                    break;
                default:
                    SelectPausePanel(PausePanel.None);
                    break;
            }
        }

        private void SelectPausePanel(PausePanel panel)
        {
            pauseSlotsFocused = panel is PausePanel.Save or PausePanel.Load;
            if (pauseSlotsFocused) pauseSlots.Open(loadMode: panel == PausePanel.Load);
            pausePanel = panel;
            if (panel != PausePanel.None) visiblePausePanel = panel;
            RefreshPauseSelection();
        }

        private void ConfirmPauseSlot()
        {
            try
            {
                int slot = pauseSlots.Selection;
                if (pausePanel == PausePanel.Save)
                {
                    var bootstrap = HeightMapPlayerSceneBootstrap.inst;
                    var player = bootstrap != null ? bootstrap.robot : null;
                    if (player != null)
                    {
                        if (player.MovementMode == RobotMovementMode.TowerLift)
                        {
                            pauseSlots.ShowStatus("Save after the lift docks");
                            return;
                        }
                        var tower = player.SupportingWeatherTower;
                        var floor = tower?.Phase switch
                        {
                            WeatherTowerPhase.Ground => SavedPlayerFloor.Ground,
                            WeatherTowerPhase.Outdoor => SavedPlayerFloor.Roof,
                            _ => SavedPlayerFloor.Exterior
                        };
                        string stationId = floor == SavedPlayerFloor.Exterior ? null : tower.StationId;
                        if (floor != SavedPlayerFloor.Exterior && string.IsNullOrEmpty(stationId))
                            throw new InvalidDataException("The player's tower has no station ID.");
                        SaveSystem.SaveToSlot(slot, bootstrap.gameObject.scene.name,
                            new PlayerSaveLocation(player.transform.position, floor, stationId), (Power, Integrity), Inventory,
                            bootstrap.CaptureGarbage());
                    }
                    else
                        SaveSystem.SaveToSlot(slot, gameObject.scene.name, null, (Power, Integrity), Inventory,
                            GarbageSceneSnapshot.Capture(gameObject.scene));
                    pauseSlots.Refresh();
                    pauseSlots.SetFocused(true);
                }
                else if (SaveSystem.Slots.Read(slot) is { } game)
                {
                    var bootstrap = HeightMapPlayerSceneBootstrap.inst;
                    if (bootstrap != null) bootstrap.ApplyLoadedGame(game);
                    else
                    {
                        if (game.sceneGarbage.TryGetValue(gameObject.scene.name, out var garbage))
                            garbage.Apply(gameObject.scene, null, null);
                        SaveSystem.UseLoadedGame(game);
                    }
                    ApplyLoadedHud(game);
                    SaveSystem.NotifyLoaded();
                    ClosePauseMenu();
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                pauseSlots.ShowError(pausePanel == PausePanel.Save ? "Save failed" : "Load failed", error);
            }
        }

        private void ClosePauseMenu()
        {
            SelectPausePanel(PausePanel.None);
            pauseCloseStartProgress = pauseMenuProgress;
            pauseMenuOpen = false;
            if (pauseMenuProgress == 0f) ResetPauseMenu();
        }

        private void BindPauseControlsArtwork()
        {
            if (pauseControlsGuide == null || pauseControlsGuide.Q("ControlsArtwork") != null) return;
            var texture = Resources.Load<Texture2D>("UI/Main/PauseControlsGuide");
            var artwork = new VisualElement { name = "ControlsArtwork", pickingMode = PickingMode.Ignore };
            artwork.style.position = Position.Absolute;
            pauseControlsGuide.Add(artwork);

            // Keep the authored controller and leader lines. Its old X caption
            // occupies the right end of this row, which is drawn as live text.
            const float rightColumn = .758f, captionTop = .345f, captionBottom = .413f;
            AddGuideRegion(artwork, texture, new Rect(0f, 0f, 1f, captionTop));
            AddGuideRegion(artwork, texture, new Rect(0f, captionBottom, 1f, 1f - captionBottom));
            AddGuideRegion(artwork, texture, new Rect(0f, captionTop, rightColumn, captionBottom - captionTop));
            var expansion = new Label("Use expansion") { pickingMode = PickingMode.Ignore };
            expansion.style.position = Position.Absolute;
            expansion.style.left = Length.Percent(rightColumn * 100f);
            expansion.style.top = Length.Percent(captionTop * 100f);
            expansion.style.height = Length.Percent((captionBottom - captionTop) * 100f);
            expansion.style.color = HudDrawing.Yellow;
            expansion.style.unityFontDefinition = FontDefinition.FromFont(Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
            expansion.style.unityFontStyleAndWeight = FontStyle.Bold;
            expansion.style.unityTextAlign = TextAnchor.MiddleLeft;
            artwork.Add(expansion);

            var fieldControls = new Label("D-PAD DOWN    CONTROLS        U    UNSTUCK (KEYBOARD)")
                { pickingMode = PickingMode.Ignore };
            fieldControls.style.position = Position.Absolute;
            fieldControls.style.top = Length.Percent(100f);
            fieldControls.style.width = Length.Percent(100f);
            fieldControls.style.unityTextAlign = TextAnchor.MiddleCenter;
            fieldControls.style.color = HudDrawing.Yellow;
            artwork.Add(fieldControls);

            pauseControlsGuide.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                Vector2 area = evt.newRect.size;
                float width = Mathf.Min(area.x, area.y * texture.width / texture.height);
                float height = width * texture.height / texture.width;
                artwork.style.width = width;
                artwork.style.height = height;
                artwork.style.left = (area.x - width) * .5f;
                artwork.style.top = (area.y - height) * .5f;
                expansion.style.fontSize = width * .029f;
                fieldControls.style.fontSize = width * .019f;
            });
        }

        private static void AddGuideRegion(VisualElement parent, Texture2D texture, Rect region)
        {
            var section = new Image { image = texture, scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore,
                uv = new Rect(region.x, 1f - region.yMax, region.width, region.height) };
            section.style.position = Position.Absolute;
            section.style.left = Length.Percent(region.x * 100f);
            section.style.top = Length.Percent(region.y * 100f);
            section.style.width = Length.Percent(region.width * 100f);
            section.style.height = Length.Percent(region.height * 100f);
            parent.Add(section);
        }

        private bool CanOpenPauseMenu()
        {
            if (GameplayModalOpen || Time.timeScale <= 0f || DebugUI.BlocksOtherPanels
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
                bool confirmed = pausePanel switch
                {
                    PausePanel.Controls => option.name == "PauseControlsOption",
                    PausePanel.Save => option.name == "PauseSaveOption",
                    PausePanel.Load => option.name == "PauseLoadOption",
                    _ => false
                };
                GameMenuRow.Apply(option, caption, distance == 0 && !pauseSlotsFocused, confirmed,
                    pauseSlotsFocused ? 0 : distance);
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
                option.style.fontSize = GameMenuRow.FontSize * fit;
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

        private void ApplyPausePanelPresentation()
        {
            float blend = Mathf.SmoothStep(0f, 1f, pausePanelProgress);
            outerRing.InteriorCover = blend;
            innerRing.style.opacity = blend > 0f ? new StyleFloat(1f - blend) : StyleKeyword.Null;
            float controlsOpacity = visiblePausePanel == PausePanel.Controls ? blend : 0f;
            pauseControlsGuide.style.opacity = controlsOpacity;
            pauseControlsGuide.style.display = controlsOpacity > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            pauseSlots.Show(visiblePausePanel is PausePanel.Save or PausePanel.Load ? blend : 0f);
            if (controlsOpacity > 0f)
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
            CapturePauseHud(ringPins);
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
            pausePanel = visiblePausePanel = PausePanel.None;
            pausePanelProgress = 0f;
            pauseSlotsFocused = changingSceneFromPause = false;
            if (pauseControlsGuide != null) ApplyPausePanelPresentation();
            if (pauseWorldShade != null) pauseWorldShade.style.display = DisplayStyle.None;
            if (pauseMenu != null) pauseMenu.style.display = DisplayStyle.None;
            RestorePauseHud();
        }
    }
}
