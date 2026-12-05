using System;
using System.Collections.Generic;
using System.IO;
using AnimalGame.Save;
using UnityEngine;
using UnityEngine.UIElements;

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

        private enum SlotAction { None, Continue, Replace }

        private VisualElement root, stage, options, globeOutline, satellite;
        private StartMenuGlobeElement globe;
        private Label status;
        private double globeStartTime;
        private readonly List<(Label Row, string Caption)> rows = new();
        private SaveSlotList slots;
        private SlotAction action;
        private GameMenuNavigation navigation;
        private int selection;
        private bool satelliteInFront;
        private bool slotsFocused, loading;

        private void OnEnable()
        {
            action = SlotAction.None;
            navigation = default;
            selection = 0;
            slotsFocused = loading = false;
            root = GetComponent<UIDocument>().rootVisualElement;
            stage = root.Q("StartMenuStage");
            options = stage.Q("StartMenuOptions");
            globe = stage.Q<StartMenuGlobeElement>("StartMenuGlobe");
            globeOutline = stage.Q("OuterRing");
            satellite = stage.Q("StartMenuSatellite");
            satellite.PlaceInFront(globeOutline);
            satelliteInFront = true;
            globeStartTime = Time.unscaledTimeAsDouble;
            globe.style.opacity = 1f;
            UpdateGlobe(0);
            status = stage.Q<Label>("StartMenuStatus");
            slots = new SaveSlotList(stage.Q("StartSaveSlots"));
            slots.Show(0f);
            rows.Clear();
            options.Query<Label>(className: "pause-menu-item").ForEach(row =>
            {
                row.style.fontSize = GameMenuRow.FontSize;
                rows.Add((row, row.text));
            });
            RefreshSelection();
            root.RegisterCallback<GeometryChangedEvent>(FitStage);
            options.RegisterCallback<GeometryChangedEvent>(PositionRows);
        }

        private void OnDisable()
        {
            root.UnregisterCallback<GeometryChangedEvent>(FitStage);
            options.UnregisterCallback<GeometryChangedEvent>(PositionRows);
        }

        private void Update()
        {
            if (loading) return;
            UpdateGlobe(Time.unscaledTimeAsDouble - globeStartTime);
            bool back = GameMenuNavigation.BackPressed;
            bool confirm = GameMenuNavigation.GamepadConfirmPressed || GameMenuNavigation.KeyboardConfirmPressed;
            try
            {
                if (slotsFocused)
                {
                    if (back)
                    {
                        slotsFocused = false;
                        slots.SetFocused(false);
                        status.text = string.Empty;
                        RefreshSelection();
                        return;
                    }
                    slots.Move(ref navigation);
                    if (confirm) EnterGame(slots.Selection, action == SlotAction.Replace);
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
                            ShowSlots(SlotAction.None);
                            EnterGame(empty, true);
                        }
                        else ShowSlots(SlotAction.Replace);
                        break;
                    case "ContinueGame":
                        ShowSlots(SlotAction.Continue);
                        break;
                    case "Credits":
                        ShowSlots(SlotAction.None);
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
                if (slotsFocused) slots.ShowError("Save data unavailable", error);
                else
                {
                    status.text = "Save data unavailable";
                    Debug.LogException(error);
                }
            }
        }

        private void EnterGame(int slot, bool newGame)
        {
            if (!GameSceneTransition.CanLoad(gameScenePath))
            {
                status.text = "Game scene unavailable";
                return;
            }
            if (newGame) SaveSystem.StartNewGame(slot);
            else if (!SaveSystem.TryLoadSlot(slot)) return;
            GameSceneTransition.Load(gameScenePath);
            loading = true;
        }

        private void ShowSlots(SlotAction next)
        {
            if (next != SlotAction.None) slots.Open(yellowWhenSelected: next == SlotAction.Continue);
            action = next;
            slotsFocused = action != SlotAction.None;
            status.text = next == SlotAction.Replace ? "Select a slot to replace" : string.Empty;
            slots.Show(action == SlotAction.None ? 0f : 1f);
            globe.style.opacity = action == SlotAction.None ? 1f : .2f;
            RefreshSelection();
        }

        private void RefreshSelection()
        {
            for (int i = 0; i < rows.Count; i++)
            {
                var (row, caption) = rows[i];
                int distance = Mathf.Abs(i - selection);
                bool confirmed = (action == SlotAction.Continue && row.name == "ContinueGame")
                    || (action == SlotAction.Replace && row.name == "NewGame");
                GameMenuRow.Apply(row, caption, !slotsFocused && distance == 0, confirmed, slotsFocused ? 0 : distance);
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
    }
}
