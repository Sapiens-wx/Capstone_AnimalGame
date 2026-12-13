using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using AnimalGame.Save;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace AnimalGame.MainUI
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class StartMenuController : MonoBehaviour
    {
        internal const string ScenePath = "Assets/Scenes/StartMenu.unity";
        private const float DesignWidth = 1920f;
        private const float DesignHeight = 1080f;
        private const float RingCenterX = 640f;
        private const float RingRadius = 468f;
        private const float CreditsArcInset = 40f;
        private const float SatelliteOrbitSeconds = 9f;
        private const float SatelliteOrbitTilt = 25f * Mathf.Deg2Rad;
        private static readonly Vector2 SatelliteOrbitCenter = new Vector2(-56f, -46f);
        private static readonly Vector2 SatelliteOrbitMajor = new Vector2(
            Mathf.Cos(SatelliteOrbitTilt), -Mathf.Sin(SatelliteOrbitTilt)) * 544f;
        private static readonly Vector2 SatelliteOrbitMinor = new Vector2(
            Mathf.Sin(SatelliteOrbitTilt), Mathf.Cos(SatelliteOrbitTilt)) * 103f;

#if UNITY_EDITOR
        [SerializeField] private UnityEditor.SceneAsset gameScene;

        private void OnValidate() => gameScenePath = UnityEditor.AssetDatabase.GetAssetPath(gameScene);
#endif
        [SerializeField, HideInInspector] private string gameScenePath;

        private enum LeftPanel { None, Continue, Replace, Credits }

        private VisualElement root, stage, options, satellite, credits;
        private ViewRingElement globeOutline;
        private StartMenuGlobeElement globe;
        private Label status, creditsOption;
        private double globeStartTime;
        private readonly List<(Label Row, string Caption)> rows = new();
        private SaveSlotList slots;
        private LeftPanel panel;
        private GameMenuNavigation navigation;
        private int selection;
        private bool satelliteInFront;
        private bool cursorWasVisible;
        private bool enterGameRequested;
        private AsyncOperation gameSceneLoad;
        private bool SlotsFocused => panel is LeftPanel.Continue or LeftPanel.Replace;

        private void OnEnable()
        {
            cursorWasVisible = Cursor.visible;
            Cursor.visible = false;
            navigation = default;
            selection = 0;
            root = GetComponent<UIDocument>().rootVisualElement;
            stage = root.Q("StartMenuStage");
            options = stage.Q("StartMenuOptions");
            globe = stage.Q<StartMenuGlobeElement>("StartMenuGlobe");
            globeOutline = stage.Q<ViewRingElement>("OuterRing");
            satellite = stage.Q("StartMenuSatellite");
            credits = stage.Q("StartMenuCredits");
            creditsOption = options.Q<Label>("Credits");
            satellite.PlaceInFront(globeOutline);
            satelliteInFront = true;
            globeStartTime = Time.unscaledTimeAsDouble;
            UpdateGlobe(0);
            status = stage.Q<Label>("StartMenuStatus");
            slots = new SaveSlotList(stage.Q("StartSaveSlots"));
            rows.Clear();
            options.Query<Label>(className: "pause-menu-item").ForEach(row =>
            {
                row.style.fontSize = GameMenuRow.FontSize;
                rows.Add((row, row.text));
            });
            ShowPanel(LeftPanel.None);
            root.RegisterCallback<GeometryChangedEvent>(FitStage);
            options.RegisterCallback<GeometryChangedEvent>(PositionRows);
            credits.RegisterCallback<GeometryChangedEvent>(PositionCredits);
            creditsOption.RegisterCallback<ClickEvent>(OnCreditsClicked);
        }

        private IEnumerator Start()
        {
            // Let the menu process input and render its first frame before starting the preload.
            yield return null;

            string path = gameScenePath;
            if (!GameSceneTransition.CanLoad(path)) yield break;

            AsyncOperation operation = GameSceneTransition.Load(path);
            operation.allowSceneActivation = enterGameRequested;
            gameSceneLoad = operation;

            int nextProgress = 10;
            void LogProgress(AsyncOperation load)
            {
                int progress = load.isDone ? 100 : Mathf.Min(99, Mathf.FloorToInt(load.progress * 100f + .001f));
                while (nextProgress <= progress)
                {
                    Debug.Log($"Loading game scene {path}: {nextProgress}%");
                    nextProgress += 10;
                }
            }

            // Single-scene activation unloads this menu and stops its coroutine.
            operation.completed += LogProgress;
            while (nextProgress < 100 && !operation.isDone)
            {
                LogProgress(operation);
                yield return null;
            }
        }

        private void OnDisable()
        {
            Cursor.visible = cursorWasVisible;
            root.UnregisterCallback<GeometryChangedEvent>(FitStage);
            options.UnregisterCallback<GeometryChangedEvent>(PositionRows);
            credits.UnregisterCallback<GeometryChangedEvent>(PositionCredits);
            creditsOption.UnregisterCallback<ClickEvent>(OnCreditsClicked);
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused && isActiveAndEnabled) Cursor.visible = false;
        }

        private void Update()
        {
            if (panel != LeftPanel.Credits) UpdateGlobe(Time.unscaledTimeAsDouble - globeStartTime);
            if (enterGameRequested) return;
            bool back = GameMenuNavigation.BackPressed;
            bool confirm = GameMenuNavigation.GamepadConfirmPressed || GameMenuNavigation.KeyboardConfirmPressed;
            try
            {
                if (panel != LeftPanel.None && back)
                {
                    ShowPanel(LeftPanel.None);
                    return;
                }
                if (panel == LeftPanel.Credits) return;
                if (SlotsFocused)
                {
                    slots.Move(ref navigation);
                    if (slots.UpdateDeleteInput()) return;
                    if (confirm) EnterGame(slots.Selection, panel == LeftPanel.Replace);
                    return;
                }

                int next = navigation.Move(selection, rows.Count);
                if (next != selection)
                {
                    selection = next;
                    RefreshSelection();
                }
                if (!confirm || back) return;
                status.text = string.Empty;
                switch (rows[selection].Row.name)
                {
                    case "NewGame":
                        int empty = SaveSystem.Slots.FirstEmptySlot();
                        if (empty >= 0)
                        {
                            EnterGame(empty, true);
                        }
                        else ShowPanel(LeftPanel.Replace);
                        break;
                    case "ContinueGame":
                        ShowPanel(LeftPanel.Continue);
                        break;
                    case "Credits":
                        ShowPanel(LeftPanel.Credits);
                        break;
                    case "QuitGame":
#if !UNITY_EDITOR
                        Application.Quit();
#endif
                        break;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                if (SlotsFocused) slots.ShowError("Save data unavailable", error);
                else
                {
                    status.text = "Save data unavailable";
                    Debug.LogException(error);
                }
            }
        }

        private void EnterGame(int slot, bool newGame)
        {
            if (gameSceneLoad == null && !GameSceneTransition.CanLoad(gameScenePath))
            {
                status.text = "Game scene unavailable";
                return;
            }
            if (newGame) SaveSystem.StartNewGame(slot);
            else if (!SaveSystem.TryLoadSlot(slot)) return;
            status.text = "Loading...";
            enterGameRequested = true;
            if (gameSceneLoad != null) gameSceneLoad.allowSceneActivation = true;
        }

        private void OnCreditsClicked(ClickEvent evt)
        {
            if (evt.button != 0 || enterGameRequested || SlotsFocused) return;
            selection = rows.FindIndex(entry => entry.Row == creditsOption);
            ShowPanel(panel == LeftPanel.Credits ? LeftPanel.None : LeftPanel.Credits);
        }

        private void ShowPanel(LeftPanel next)
        {
            panel = next;
            if (SlotsFocused)
            {
                bool continuing = next == LeftPanel.Continue;
                slots.Open(loadMode: continuing, yellowWhenSelected: continuing);
            }
            status.text = next == LeftPanel.Replace ? "Select a slot to replace" : string.Empty;
            slots.Show(SlotsFocused ? 1f : 0f);
            bool showingCredits = next == LeftPanel.Credits;
            credits.style.display = showingCredits ? DisplayStyle.Flex : DisplayStyle.None;
            satellite.style.visibility = showingCredits ? Visibility.Hidden : Visibility.Visible;
            globe.style.opacity = showingCredits ? 0f : SlotsFocused ? .2f : 1f;
            RefreshSelection();
        }

        private void RefreshSelection()
        {
            for (int i = 0; i < rows.Count; i++)
            {
                var (row, caption) = rows[i];
                int distance = Mathf.Abs(i - selection);
                bool confirmed = (panel == LeftPanel.Continue && row.name == "ContinueGame")
                    || (panel == LeftPanel.Replace && row.name == "NewGame")
                    || (panel == LeftPanel.Credits && row == creditsOption);
                GameMenuRow.Apply(row, caption, panel == LeftPanel.None && distance == 0, confirmed, SlotsFocused ? 0 : distance);
            }
        }

        private void FitStage(GeometryChangedEvent evt)
        {
            Vector2 size = evt.newRect.size;
            float fit = Mathf.Min(size.x / DesignWidth, size.y / DesignHeight);
            Vector2 offset = (size - new Vector2(DesignWidth, DesignHeight) * fit) * .5f;
            stage.style.scale = new Scale(new Vector3(fit, fit, 1f));
            stage.style.translate = new Translate(offset.x, offset.y);
        }

        private void UpdateGlobe(double elapsed)
        {
            globe.SetElapsed(elapsed);
            float angle = (float)(elapsed % SatelliteOrbitSeconds) * (2f * Mathf.PI / SatelliteOrbitSeconds);
            float depth = Mathf.Sin(angle);
            Vector2 position = SatelliteOrbitCenter + SatelliteOrbitMajor * Mathf.Cos(angle) + SatelliteOrbitMinor * depth;
            satellite.style.translate = new Translate(position.x, position.y);

            bool inFront = depth >= 0f;
            if (inFront == satelliteInFront) return;
            satelliteInFront = inFront;
            if (inFront) satellite.PlaceInFront(globeOutline);
            else satellite.SendToBack();
        }

        private void PositionRows(GeometryChangedEvent evt)
        {
            float rowHeight = evt.newRect.height / 6f; // Match the six rows in the pause menu.
            float centerY = DesignHeight * .5f - evt.newRect.y;
            float middleRow = (rows.Count - 1) * .5f;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i].Row;
                float y = rowHeight * (i - middleRow);
                float x = RingCenterX + Mathf.Sqrt(Mathf.Max(0f, RingRadius * RingRadius - y * y));
                row.style.height = rowHeight;
                row.style.top = centerY + y - rowHeight * .5f;
                row.style.translate = new Translate(x + 68f, 0f);
            }
        }

        private void PositionCredits(GeometryChangedEvent evt)
        {
            if (evt.newRect.width <= 0f) return;

            Vector2 center = globeOutline.ChangeCoordinatesTo(credits, globeOutline.contentRect.center);
            float radius = globeOutline.Radius - globeOutline.lineWidth * .5f - CreditsArcInset;
            AlignSection("credits-team", -1f);
            AlignSection("credits-help", 1f);

            void AlignSection(string className, float side)
            {
                credits.Q(className: className).Query<Label>().ForEach(label =>
                {
                    Rect bounds = label.layout;
                    Vector2 line = label.parent.ChangeCoordinatesTo(credits, bounds.center);
                    float y = line.y - center.y;
                    float arcX = center.x + side * Mathf.Sqrt(Mathf.Max(0f, radius * radius - y * y));
                    float edgeX = line.x + side * bounds.width * .5f;
                    label.style.translate = new Translate(arcX - edgeX, 0f);
                });
            }
        }
    }
}
