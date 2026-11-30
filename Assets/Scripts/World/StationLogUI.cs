using System;
using System.IO;
using AnimalGame.Animals.UI;
using AnimalGame.Interaction;
using AnimalGame.MainUI;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.World.Map;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;
using GameHud = AnimalGame.MainUI.MainUI;

namespace AnimalGame.World
{
    [DefaultExecutionOrder(-90)]
    [RequireComponent(typeof(UIDocument))]
    public sealed class StationLogUI : MonoBehaviour
    {
        private const float SyncHoldDuration = .65f;
        private const float SyncDuration = .2f;
        private const float LogReadDwellDuration = 1f;
        private const string DamagedTitle = "Archive damaged";
        private static StationLogUI active;
        private static int closedFrame = -1;
        public static bool BlocksGameplay => active != null || closedFrame == Time.frameCount;
        internal static event Action<StationLogConsole> Closed;

        private StationLogConsole station;
        internal StationLogConsole Station => station;
        private VisualElement root, syncProgress;
        private FacilityWindowTransition transition;
        private ScrollView list, body;
        private Button sync;
        private ArchiveHoldCircleElement syncHold;
        private Label syncStatus, syncLabel;
        private VisualElement selectedUnreadStar;
        private int selectedIndex, heldDirection;
        private int syncPointerId = -1;
        private float nextStep, syncHoldElapsed, syncElapsed, previousTimeScale;
        private float selectedReadElapsed;
        private bool syncHoldArmed, syncing, previousCursorVisible;
        private CursorLockMode previousCursorLock;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { active = null; closedFrame = -1; Closed = null; }

        // Each physical console retains its reading position between visits.
        internal static bool Open(StationLogConsole source, Vector3? socketWorld)
        {
            if (BlocksGameplay) return false;
            var view = source.GetComponentInChildren<StationLogUI>(true);
            if (view == null)
            {
                var host = new GameObject("Station Logs UI");
                host.SetActive(false);
                host.transform.SetParent(source.transform, false);
                var document = host.AddComponent<UIDocument>();
                document.panelSettings = Resources.Load<PanelSettings>("UI/AnimalCatalog/AnimalArchivePanel");
                document.sortingOrder = 1;
                view = host.AddComponent<StationLogUI>();
                view.station = source;
            }
            view.gameObject.SetActive(true);
            view.Show(socketWorld);
            return true;
        }

        internal static void CloseFor(StationLogConsole source)
        {
            if (IsOpenFor(source)) active.CloseImmediately();
        }

        internal static bool IsOpenFor(StationLogConsole source) => active != null && active.station == source;

        private void Show(Vector3? socketWorld)
        {
            var documentRoot = GetComponent<UIDocument>().rootVisualElement;
            documentRoot.Clear();
            Resources.Load<VisualTreeAsset>("UI/StationLogs/StationLogs").CloneTree(documentRoot);
            root = documentRoot.Q("station-logs");
            if (socketWorld.HasValue)
                transition = new FacilityWindowTransition(documentRoot, root, socketWorld.Value);
            root.Q<Label>("station-type").text = station.StationName;
            root.Q<Label>("station-code").text = station.StationId;
            root.Q<Label>("log-maintainer-name").text = station.LogMaintainer;
            root.Q<Label>("sync-station-name").text = $"{station.StationName} {station.StationId}";
            list = root.Q<ScrollView>("record-list");
            body = root.Q<ScrollView>("log-body");
            sync = root.Q<Button>("sync");
            syncHold = sync.Q<ArchiveHoldCircleElement>("sync-hold");
            sync.generateVisualContent += DrawSyncWaves;
            syncProgress = root.Q("sync-progress");
            syncStatus = root.Q<Label>("sync-status");
            syncLabel = root.Q<Label>("sync-label");
            sync.RegisterCallback<PointerDownEvent>(OnSyncPointerDown, TrickleDown.TrickleDown);
            sync.RegisterCallback<PointerMoveEvent>(OnSyncPointerMove);
            sync.RegisterCallback<PointerUpEvent>(OnSyncPointerUp);
            sync.RegisterCallback<PointerCancelEvent>(OnSyncPointerCancel);
            sync.RegisterCallback<PointerCaptureOutEvent>(OnSyncPointerCaptureOut);
            root.Q<Button>("close").clicked += Close;
            BuildList();
            if (selectedIndex >= station.Entries.Count) selectedIndex = 0;
            ShowSelection();
            ShowSyncState(SaveSystem.IsStationSynced(station.StationId));
            // Gamepad/keyboard navigation is handled below. Pointer clicks still use Toolkit.
            root.Query<Button>().ForEach(button => button.focusable = false);
            root.RegisterCallback<NavigationMoveEvent>(evt => evt.StopPropagation(), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationSubmitEvent>(evt => evt.StopPropagation(), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationCancelEvent>(evt => evt.StopPropagation(), TrickleDown.TrickleDown);
            heldDirection = 0;
            previousTimeScale = Time.timeScale;
            previousCursorLock = Cursor.lockState;
            previousCursorVisible = Cursor.visible;
            active = this;
            Time.timeScale = 0f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void BuildList()
        {
            int readableCount = 0;
            for (int i = 0; i < station.Entries.Count; i++)
            {
                StationLogEntry entry = station.Entries[i];
                int index = i;
                var row = new Button(() => SelectRecord(index));
                list.Add(row);
                if (entry.IsDamagedRange)
                {
                    row.AddToClassList("damaged-range");
                    var heading = new VisualElement { pickingMode = PickingMode.Ignore };
                    heading.AddToClassList("damaged-heading");
                    heading.Add(Text("!", "damaged-mark"));
                    heading.Add(Text(DamagedTitle, "damaged-title"));
                    row.Add(heading);
                    row.Add(Text(entry.DamagedRangeLabel, "damaged-dates"));
                    row.Add(Text("Log entries found. Contents unreadable.", "damaged-note"));
                    continue;
                }

                readableCount++;
                row.AddToClassList("record");
                row.Add(Text(entry.id, "record-number"));
                var copy = new VisualElement { pickingMode = PickingMode.Ignore };
                copy.AddToClassList("record-copy");
                copy.Add(Text(entry.title, "record-title"));
                copy.Add(Text(entry.timestamp, "record-date"));
                row.Add(copy);
                if (!SaveSystem.HasReadStationLog(station.StationId, entry.id)) row.Add(Text("*", "record-unread"));
            }
            root.Q<Label>("record-count").text = readableCount == 1 ? "1 readable record" : $"{readableCount} readable records";
        }

        private static Label Text(string text, string styleClass)
        {
            var label = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList(styleClass);
            return label;
        }

        private void SelectRecord(int index)
        {
            if (index < 0 || index >= station.Entries.Count || index == selectedIndex) return;
            selectedIndex = index;
            ShowSelection();
        }

        private void ShowSelection()
        {
            selectedUnreadStar = null;
            selectedReadElapsed = 0f;
            var section = root.Q<Label>(className: "station-section-title");
            if (station.Entries.Count == 0)
            {
                root.Q<Label>("detail-title").text = "No stored logs";
                root.Q(className: "station-detail-meta").style.display = DisplayStyle.None;
                section.style.display = DisplayStyle.None;
                return;
            }
            var entry = station.Entries[selectedIndex];
            bool damaged = entry.IsDamagedRange;
            root.Q<Label>("record-id").text = damaged ? "ARCHIVE RANGE" : $"RECORD {entry.id}";
            root.Q<Label>("detail-title").text = damaged ? DamagedTitle : entry.title;
            root.Q<Label>("detail-date").text = damaged ? entry.DamagedRangeLabel : entry.timestamp;
            section.text = damaged ? "ARCHIVE STATUS" : "LOG ENTRY";
            for (int i = 0; i < list.childCount; i++)
                list[i].EnableInClassList("record-selected", i == selectedIndex);
            var row = list[selectedIndex];
            selectedUnreadStar = row.Q(className: "record-unread");
            list.schedule.Execute(() => list.ScrollTo(row));
            body.Clear();
            string contents = damaged ? "Log entries from this period were found, but their contents could not be recovered." : entry.body;
            foreach (string paragraph in contents.Split(new[] { "\n\n" }, StringSplitOptions.None))
                body.Add(Text(paragraph, "log-paragraph"));
            body.scrollOffset = Vector2.zero;
        }

        private void UpdateReadDwell(float deltaTime)
        {
            if (selectedUnreadStar == null || !Application.isFocused) return;
            selectedReadElapsed += deltaTime;
            if (selectedReadElapsed < LogReadDwellDuration) return;

            var star = selectedUnreadStar;
            selectedUnreadStar = null;
            try
            {
                SaveSystem.MarkStationLogRead(station.StationId, station.Entries[selectedIndex].id);
                star.RemoveFromHierarchy();
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Debug.LogException(error, this);
            }
        }

        private void DrawSyncWaves(MeshGenerationContext context)
        {
            if (sync.enabledInHierarchy)
                HudDrawing.DrawControlReminderWaves(context.painter2D, syncHold.parent.layout, .64f);
        }

        private void SyncStation()
        {
            ReleaseSyncPointer();
            syncHoldArmed = false;
            syncing = true;
            syncElapsed = 0f;
            sync.SetEnabled(false);
            sync.MarkDirtyRepaint();
            sync.AddToClassList("sync-busy");
            syncLabel.text = "Syncing…";
            syncStatus.text = "Syncing station data…";
        }

        private void UpdateSyncHold(bool pressed, float deltaTime)
        {
            if (!sync.enabledInHierarchy) return;
            if (!pressed) syncHoldArmed = true;
            if (syncPointerId < 0 && (!pressed || !syncHoldArmed))
            {
                ResetSyncHold();
                return;
            }

            syncHoldElapsed = Mathf.Min(syncHoldElapsed + deltaTime, SyncHoldDuration);
            syncHold.Progress = syncHoldElapsed / SyncHoldDuration;
            if (syncHoldElapsed >= SyncHoldDuration) SyncStation();
        }

        private void ResetSyncHold()
        {
            if (syncHoldElapsed <= 0f) return;
            syncHoldElapsed = 0f;
            syncHold.Progress = 0f;
        }

        private void OnSyncPointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0 || syncPointerId >= 0 || !sync.enabledInHierarchy) return;
            syncPointerId = evt.pointerId;
            sync.CapturePointer(syncPointerId);
            evt.StopImmediatePropagation();
        }

        private void OnSyncPointerMove(PointerMoveEvent evt)
        {
            if (evt.pointerId == syncPointerId && !sync.worldBound.Contains((Vector2)evt.position))
                CancelSyncPointer();
        }

        private void OnSyncPointerUp(PointerUpEvent evt)
        {
            if (evt.pointerId == syncPointerId && evt.button == 0) CancelSyncPointer();
        }

        private void OnSyncPointerCancel(PointerCancelEvent evt)
        {
            if (evt.pointerId == syncPointerId) CancelSyncPointer();
        }

        private void OnSyncPointerCaptureOut(PointerCaptureOutEvent evt)
        {
            if (evt.pointerId != syncPointerId) return;
            syncPointerId = -1;
            ResetSyncHold();
        }

        private void CancelSyncPointer()
        {
            ReleaseSyncPointer();
            ResetSyncHold();
        }

        private void ReleaseSyncPointer()
        {
            if (syncPointerId < 0) return;
            int pointerId = syncPointerId;
            syncPointerId = -1;
            sync.ReleasePointer(pointerId);
        }

        private void OpenSurveyMap()
        {
            var map = WorldMapUI.Instance;
            try
            {
                if (map != null && map.OpenMap(this))
                {
                    ShowSyncState(true);
                    GameHud hud = GameHud.Active;
                    if (hud != null && hud.gameObject.scene == gameObject.scene) hud.QueueNavigationTelemetryReveal();
                    return;
                }
                ShowSyncState(SaveSystem.IsStationSynced(station.StationId));
                if (sync.enabledSelf) syncStatus.text = "Station map unavailable. Hold to retry.";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Debug.LogException(error, this);
                ShowSyncState(false);
                syncStatus.text = "Could not save station data. Hold to retry.";
            }
        }

        internal void ReturnFromMap()
        {
            heldDirection = 0;
            selectedReadElapsed = 0f;
            root.style.display = DisplayStyle.Flex;
        }

        private void ShowSyncState(bool complete)
        {
            syncing = false;
            sync.RemoveFromClassList("sync-busy");
            sync.EnableInClassList("sync-complete", complete);
            sync.SetEnabled(!complete);
            sync.MarkDirtyRepaint();
            ResetSyncHold();
            syncProgress.style.width = Length.Percent(0);
            syncLabel.text = complete ? "Station Synced" : "Hold to Sync";
            syncStatus.text = complete ? "Station data synced" : "Ready to sync station data";
        }

        private void Update()
        {
            if (active != this || WorldMapUI.BlocksGameplay) return;
            if (transition != null && transition.BlocksInput)
            {
                transition.Tick(Time.unscaledDeltaTime);
                return;
            }
            if (syncing)
            {
                syncElapsed += Time.unscaledDeltaTime;
                syncProgress.style.width = Length.Percent(100f * Mathf.Clamp01(syncElapsed / SyncDuration));
                if (syncElapsed >= SyncDuration) OpenSurveyMap();
                return;
            }
            if (sync.enabledInHierarchy) sync.MarkDirtyRepaint();
            Keyboard keyboard = Keyboard.current;
            if ((keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
                || AdaptiveLegacyGamepadInput.WasEastFaceButtonPressedThisFrame())
            {
                Close();
                return;
            }
            UpdateReadDwell(Time.unscaledDeltaTime);
            if (Application.isFocused)
                UpdateSyncHold((keyboard != null && keyboard.sKey.isPressed)
                    || AdaptiveLegacyGamepadInput.IsSouthFaceButtonHeld(), Time.unscaledDeltaTime);
            if (syncing) return;

            float vertical = AdaptiveLegacyGamepadInput.ReadLeftStick().y;
            var pad = Gamepad.current;
            if (pad != null && pad.dpad.y.ReadValue() != 0) vertical = pad.dpad.y.ReadValue();
            if (keyboard != null && keyboard.upArrowKey.isPressed) vertical = 1f;
            if (keyboard != null && keyboard.downArrowKey.isPressed) vertical = -1f;
            int direction = Mathf.Abs(vertical) < .5f ? 0 : vertical > 0f ? -1 : 1;
            if (direction != 0 && (direction != heldDirection || Time.unscaledTime >= nextStep))
            {
                SelectRecord(selectedIndex + direction);
                nextStep = Time.unscaledTime + (direction == heldDirection ? .15f : .35f);
            }
            heldDirection = direction;
            float scroll = -AdaptiveLegacyGamepadInput.ReadRightStick().y;
            if (keyboard != null && keyboard.pageDownKey.isPressed) scroll = 1f;
            if (keyboard != null && keyboard.pageUpKey.isPressed) scroll = -1f;
            if (Mathf.Abs(scroll) > .15f)
                body.verticalScroller.value += scroll * body.contentViewport.layout.height * Time.unscaledDeltaTime;
        }

        private void Close()
        {
            ReleaseSyncPointer();
            ResetSyncHold();
            if (transition != null) transition.Close(FinishClose);
            else FinishClose();
        }

        private void FinishClose()
        {
            CloseImmediately();
            Closed?.Invoke(station);
        }

        private void CloseImmediately() => gameObject.SetActive(false);

        private void OnApplicationFocus(bool focused)
        {
            if (focused || active != this) return;
            selectedReadElapsed = 0f;
            syncHoldArmed = false;
            ReleaseSyncPointer();
            if (!syncing) ResetSyncHold();
        }

        private void OnDisable()
        {
            if (active != this) return;
            sync.generateVisualContent -= DrawSyncWaves;
            syncHoldArmed = false;
            ReleaseSyncPointer();
            ResetSyncHold();
            if (WorldMapUI.Instance != null) WorldMapUI.Instance.CloseFor(this);
            active = null;
            closedFrame = Time.frameCount;
            transition?.Dispose();
            transition = null;
            if (Time.timeScale == 0f) Time.timeScale = previousTimeScale;
            Cursor.lockState = previousCursorLock;
            Cursor.visible = previousCursorVisible;
        }
    }
}
