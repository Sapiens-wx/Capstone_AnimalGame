using AnimalGame.Save;
using AnimalGame.World;
using AnimalGame.World.Map;
using UnityEngine;
using UnityEngine.UIElements;

namespace Capstone.Audio
{
    internal sealed class MapAudioObserver
    {
        // Full-speed audio references for the map's 90%-height viewport and exponential zoom.
        private const float CursorPixelsPerSecond = 500f;
        private const float ZoomLogUnitsPerSecond = 1.4f;
        private readonly Milestone1AudioSettings settings;
        private readonly Milestone1AudioVoices voices;
        private readonly Vector2?[] pins = new Vector2?[MapViewState.PinLimit];
        private readonly Milestone1AudioVoice[] mapOneShots = new Milestone1AudioVoice[
            (int)Milestone1Cue.MapClose - (int)Milestone1Cue.MapPinPlace + 1];
        private readonly bool hearFogReveal;
        private WorldMapUI closedMap;
        private GameSave terminalSave;
        private int syncedStationCount;
        private Milestone1AudioVoice movement;
        private Vector2 lastCursor, lastDisplayCursor, lastCenter, lastSize;
        private float lastZoom, movementIdle, playbackRate;
        private int lastShape;
        private bool moving, recentering;
        private bool closing, consoleSurvey;

        internal WorldMapUI Source { get; private set; }

        internal MapAudioObserver(Milestone1AudioSettings settings)
        {
            this.settings = settings;
            voices = new Milestone1AudioVoices(settings);
            hearFogReveal = !settings.GetCue(Milestone1Cue.MapFogReveal).EventReference.Guid.IsNull;
        }

        internal void Tick(WorldMapUI map, float deltaTime)
        {
            if (map == null || !map.isActiveAndEnabled)
            {
                if (!ReferenceEquals(Source, null) || !ReferenceEquals(closedMap, null)) Reset();
                return;
            }
            if (!map.IsOpen)
            {
                if (ReferenceEquals(Source, map))
                {
                    // An immediate close can skip the animated closing state.
                    if (!closing) BeginClose();
                    Source = null;
                }
                else if (!ReferenceEquals(Source, null)) Reset();
                if (closing)
                {
                    voices.Tick(deltaTime);
                    var tail = mapOneShots[(int)Milestone1Cue.MapClose - (int)Milestone1Cue.MapPinPlace];
                    closing = tail != null && !tail.IsReleased;
                }
                closedMap = map;
                if (hearFogReveal)
                {
                    terminalSave = StationLogUI.BlocksGameplay ? SaveSystem.Current : null;
                    syncedStationCount = terminalSave?.syncedStationIds.Count ?? 0;
                }
                return;
            }

            MapViewState view = map.View;
            bool first = !ReferenceEquals(Source, map);
            if (first)
            {
                bool opened = ReferenceEquals(closedMap, map);
                // A survey map opens only after the terminal commits a new station region.
                bool revealed = opened && terminalSave != null && ReferenceEquals(terminalSave, SaveSystem.Current)
                    && StationLogUI.BlocksGameplay && terminalSave.syncedStationIds.Count > syncedStationCount;
                Reset();
                Source = map;
                consoleSurvey = StationLogUI.BlocksGameplay && map.GetComponent<UIDocument>()
                    .rootVisualElement.Q("map-data-notice").ClassListContains("survey-notice");
                // Binding or resuming halfway through a close should not replay its sound.
                closing = !opened && map.IsClosing;
                if (opened) PlayMapCue(Milestone1Cue.MapOpen);
                if (revealed) PlayMapCue(Milestone1Cue.MapFogReveal);
            }
            if (map.IsClosing)
            {
                if (!closing) BeginClose();
                voices.Tick(deltaTime);
                return;
            }
            bool placed = false, removed = false;
            for (int shape = 0; shape < pins.Length; shape++)
            {
                Vector2? current = view.TryGetPinPosition(shape, out Vector2 position) ? position : (Vector2?)null;
                if (current != pins[shape])
                {
                    placed |= current.HasValue;  // A previously placed shape can be moved.
                    removed |= !current.HasValue;
                    pins[shape] = current;
                }
            }
            if (!first)
            {
                bool zoomChanged = !Mathf.Approximately(map.CurrentZoom, lastZoom);
                bool resized = !Mathf.Approximately(view.ViewSize.x / view.ViewSize.y, lastSize.x / lastSize.y);
                bool shapeChanged = view.SelectedPinShape != lastShape && !placed;
                // Manual scrolling only moves the viewport to keep the cursor or its
                // snapped pin/checkpoint inside the central rectangle. A separate
                // center translation with unchanged zoom is observable recentering.
                bool centerMoved = !zoomChanged && !resized && !placed && !removed
                    && view.Center != lastCenter
                    && view.Center != KeepCursorVisible(KeepCursorVisible(lastCenter, view.Cursor, view.ViewSize),
                        view.DisplayCursor, view.ViewSize);

                if (placed) PlayMapCue(Milestone1Cue.MapPinPlace);
                if (removed) PlayMapCue(Milestone1Cue.MapPinRemove);
                if (shapeChanged || (centerMoved && !recentering))
                {
                    if (consoleSurvey) InventoryAudioRuntime.PlayConsoleNavigate();
                    else PlayMapCue(Milestone1Cue.MapSelect);
                }
                recentering = centerMoved || (shapeChanged && view.HasPinShape(view.SelectedPinShape));

                bool cursorMoved = !centerMoved && !resized && !placed && !removed
                    && view.Cursor != lastCursor && view.DisplayCursor != lastDisplayCursor
                    && !(zoomChanged && Mathf.Approximately(map.CurrentZoom, map.MaximumZoom));
                float cursorTravel = cursorMoved
                    ? (view.Cursor - lastCursor).magnitude / lastSize.y * (.9f * Screen.height) / CursorPixelsPerSecond
                    : 0f;
                float zoomTravel = zoomChanged && !resized
                    ? Mathf.Abs(Mathf.Log(map.CurrentZoom / lastZoom)) / ZoomLogUnitsPerSecond
                    : 0f;
                float speed = deltaTime > 0f ? Mathf.Max(cursorTravel, zoomTravel) / deltaTime : 0f;
                FollowMotion(speed, deltaTime);
            }
            lastCursor = view.Cursor;
            lastDisplayCursor = view.DisplayCursor;
            lastCenter = view.Center;
            lastSize = view.ViewSize;
            lastZoom = map.CurrentZoom;
            lastShape = view.SelectedPinShape;
            voices.Tick(deltaTime);
        }

        private static Vector2 KeepCursorVisible(Vector2 center, Vector2 cursor, Vector2 viewSize)
        {
            Vector2 offset = cursor - center;
            Vector2 extent = viewSize * .25f;
            return center + new Vector2(offset.x - Mathf.Clamp(offset.x, -extent.x, extent.x),
                offset.y - Mathf.Clamp(offset.y, -extent.y, extent.y));
        }

        private void FollowMotion(float speed, float deltaTime)
        {
            if (speed > 0f)
            {
                movementIdle = 0f;
                float target = settings.CameraMovePlaybackRateEnabled
                    ? Mathf.Lerp(settings.CameraMoveMinimumPlaybackRate, settings.CameraMoveMaximumPlaybackRate, speed)
                    : 1f;
                if (!moving)
                {
                    moving = true;
                    playbackRate = target;
                    voices.Stop(movement, true);
                    movement = voices.Play(Milestone1Cue.CameraMove, null, 0f, playbackRate);
                }
                else
                {
                    float seconds = settings.CameraParameterSmoothingSeconds;
                    float blend = seconds > 0f ? 1f - Mathf.Exp(-deltaTime / seconds) : 1f;
                    playbackRate = Mathf.Lerp(playbackRate, target, blend);
                    movement?.SetPlaybackRate(playbackRate);
                }
            }
            else if (moving)
            {
                movementIdle += deltaTime;
                if (movementIdle < settings.CameraMoveStopDelay) return;
                moving = false;
                voices.Stop(movement);
            }
        }

        private void PlayMapCue(Milestone1Cue cue)
        {
            if (settings.GetCue(cue).EventReference.Guid.IsNull) return;
            int index = (int)cue - (int)Milestone1Cue.MapPinPlace;
            voices.Stop(mapOneShots[index], true);
            mapOneShots[index] = voices.Play(cue);
        }

        private void BeginClose()
        {
            voices.StopAll(true);
            movement = null;
            moving = false;
            closing = true;
            PlayMapCue(Milestone1Cue.MapClose);
        }

        internal void Reset()
        {
            voices.StopAll(true);
            System.Array.Clear(mapOneShots, 0, mapOneShots.Length);
            Source = null;
            closedMap = null;
            closing = false;
            consoleSurvey = false;
            terminalSave = null;
            movement = null;
            moving = recentering = false;
        }
    }
}
