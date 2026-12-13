using System;
using System.Collections.Generic;
using AnimalGame.Animals;
using AnimalGame.Interaction;
using AnimalGame.MainUI.Inventory;
using AnimalGame.MapTest;
using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using Capstone.Audio;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Serialization;
using Hud = AnimalGame.MainUI.MainUI;

namespace AnimalGame.World
{
    [DefaultExecutionOrder(-60)]
    [DisallowMultipleComponent, RequireComponent(typeof(ScannableInteractable))]
    public sealed class WildlifeObservationPost : MonoBehaviour
    {
        private const float RiseSeconds = .28f, LowerSeconds = .24f;
        private const float ShutterDelay = .08f, FlashSeconds = .75f, FlashPeakSeconds = .1f;
        private const float FlashPeakScale = 2.4f, FlashEndScale = 3f;
        private const float FlashScaleForDoubleArea = 1.41421356f;
        private const float ShutterNearMeters = 5f, ShutterAudibleMeters = 24f;
        private const float ProbeInterval = .05f;
        private const float ReflectionSeconds = .8f, ReflectionRadius = 1.8f;
        private const float BearingStart = .125f, BearingEnd = .825f;
        private const float DashPitch = .145f, DashLength = .073f, DashSpeed = .45f;
        private enum State { Hidden, Raising, Active, Connecting, Browsing, Withdrawing, Lowering }
        private enum Prompt { None, Activate, PlugIn, Connecting }
        private static WildlifeObservationPost activePanel;
        private static int closedFrame = -1;
        internal static bool BlocksGameplay => activePanel != null || Time.frameCount == closedFrame;

        [Header("Wildlife Capture")]
        [SerializeField, Min(.5f)] private float rangeMeters = 30f;
        [SerializeField, Range(1f, 175f)] private float fieldOfViewDegrees = 48f;
        [Tooltip("Optional fixed save identity. Blank uses this scene and the placed position.")]
        [SerializeField] private string postId;
        [SerializeField] private InventoryItem cameraItem;
        [Tooltip("When set, only a scripted encounter supplies the stored photo.")]
        [SerializeField] private Texture2D scriptedPhoto;

        [Header("Scan and Plug")]
        [SerializeField, Min(.1f)] private float activationRadiusMeters = 2f;
        [FormerlySerializedAs("scanWakeSeconds")]
        [SerializeField, Min(1f)] private float activeSeconds = 9f;
        [SerializeField] private Transform socketContact;
        [Tooltip("Additional socket positions in post-local space, each facing in toward the post.")]
        [SerializeField] private Vector2[] sideSocketOffsets = Array.Empty<Vector2>();
        [SerializeField] private WorldInteractionHint interactionHint;

        [Header("Appearance")]
        [SerializeField] private Transform lensHead;
        [SerializeField] private SpriteRenderer housing, shutter, statusLight, dataSocket;
        [SerializeField] private WorldInteraction body;

        private readonly List<AnimalPhotoSubject> triggeredAnimals = new();
        private ScannableInteractable scanTarget;
        private GameSave currentGame;
        private string storageKey;
        private Vector3 lampScale, shutterScale;
        private Color shutterColor;
        private AnimalPhotoRecord pendingPhoto;
        private SpriteRenderer[] sideSocketArt;
        private RobotArmController connectedArm;
        private int connectedSocket;
        private WildlifeObservationPostView panel;
        private float previousTimeScale;
        private LineRenderer reflection;
        private LineRenderer[] bearingDashes;
        private State state;
        private Prompt prompt;
        private float opening, deployedUntil, shutterAt, flashUntil, nextProbe, scanHitElapsed;
        private bool scanned, interactWasHeld, playerInView;

        internal bool IsUnderground => state == State.Hidden;
        internal bool NeedsDiscoveryScan => IsUnderground && !scanned;

        internal (bool Captured, bool Opened, bool Downloaded, bool CameraTaken) ScriptedTutorialProgress
        {
            get
            {
                if (scriptedPhoto == null || !TryGetLevel(out var level)) return default;
                BindSave(level.map);
                return SaveSystem.GetScriptedObservationPostProgress(storageKey);
            }
        }

        public bool HasScriptedPhoto
        {
            get
            {
                if (scriptedPhoto == null || !TryGetLevel(out var level)) return false;
                BindSave(level.map);
                return SaveSystem.HasScriptedObservationPostCapture(storageKey);
            }
        }

        public bool TryCaptureScriptedPhoto(AnimalSpecies species)
        {
            if (scriptedPhoto == null || !TryGetLevel(out var level)) return false;
            BindSave(level.map);
            if (pendingPhoto != null || SaveSystem.HasScriptedObservationPostCapture(storageKey)) return true;

            var photo = new AnimalPhoto(scriptedPhoto, SaveSystem.ScriptedObservationPostCrop(scriptedPhoto), 1f);
            pendingPhoto = CreatePhoto(level.map, photo, species);
            QueueShutter(Time.time);
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { activePanel = null; closedFrame = -1; }

        private void Awake()
        {
            if (lensHead == null || housing == null || shutter == null || statusLight == null
                || dataSocket == null || socketContact == null || interactionHint == null || body == null || cameraItem == null)
            {
                Debug.LogError("WildlifeObservationPost requires its lens, body, camera item, socket and interaction hint.", this);
                enabled = false;
                return;
            }

            scanTarget = GetComponent<ScannableInteractable>();
            lampScale = statusLight.transform.localScale;
            shutterScale = shutter.transform.localScale;
            shutterColor = shutter.color;
            CreateSideSocketArt();
            ResetActivity();
        }

        private void OnEnable()
        {
            if (scanTarget == null) return;
            scanTarget.ScanRevealed += ReflectScan;
            interactWasHeld = WorldStationInteraction.IsInteractHeld();
        }

        private void OnDisable()
        {
            if (scanTarget == null) return;
            scanTarget.ScanRevealed -= ReflectScan;
            ResetActivity();
        }

        private bool TryGetLevel(out HeightMapPlayerSceneBootstrap level)
        {
            level = HeightMapPlayerSceneBootstrap.inst;
            return level != null && level.gameObject.scene == gameObject.scene
                && level.robot != null && level.armController != null && level.map != null
                && level.map.HasGeneratedMap && SaveSystem.GameplaySaveInitialized;
        }

        private void BindSave(MapTestSceneController map)
        {
            if (ReferenceEquals(currentGame, SaveSystem.Current)) return;
            ResetActivity();
            currentGame = SaveSystem.Current;
            if (storageKey != null) return;
            Vector2 position = InteractionShape.ToQuery(transform.position, map);
            string identity = string.IsNullOrWhiteSpace(postId)
                ? FormattableString.Invariant($"{position.x:F3},{position.y:F3}")
                : postId.Trim();
            storageKey = $"{gameObject.scene.path}#{identity}";
        }

        private void ResetActivity()
        {
            RestorePanel();
            if (OwnsPlug()) connectedArm.CancelStationPlug();
            connectedArm = null;
            pendingPhoto = null;
            triggeredAnimals.Clear();
            state = State.Hidden;
            opening = deployedUntil = shutterAt = flashUntil = nextProbe = 0f;
            scanned = playerInView = false;
            HideReflection();
            ShowPrompt(Prompt.None);
            interactionHint.enabled = false;
            PresentLens();
        }

        private void ReflectScan(ScannableInteractable target)
        {
            if (!TryGetLevel(out var level) || level.robot.TowerCollisionRoot != null) return;
            BindSave(level.map);
            scanned = true;
            scanHitElapsed = target.RevealElapsed;
            PresentReflection();
        }

        private void Update()
        {
            if (!TryGetLevel(out var level))
            {
                if (panel != null) ResetActivity();
                return;
            }
            BindSave(level.map);
            bool held = WorldStationInteraction.IsInteractHeld();
            bool pressed = held && !interactWasHeld && !Tutorial.TutorialContinueInput.BlocksWorldSouth(gameObject.scene);
            interactWasHeld = held;
            PresentReflection();
            if (state == State.Browsing)
            {
                if (!OwnsPlug() || Hud.Active == null || !Hud.Active.isActiveAndEnabled) ClosePanel();
                else panel.Tick();
                return;
            }

            float step = Time.deltaTime;
            if (step <= 0f) return;
            float now = Time.time;

            switch (state)
            {
                case State.Hidden:
                    TickSensor(level.map, level.robot, now);
                    if (state == State.Hidden) TickActivation(level, pressed);
                    break;
                case State.Raising:
                    TickSensor(level.map, level.robot, now);
                    TickRaise(step, now);
                    break;
                case State.Active:
                    TickActive(level, pressed, now);
                    break;
                case State.Connecting:
                case State.Withdrawing:
                    TickPlug(level);
                    break;
                case State.Lowering:
                    opening = Mathf.MoveTowards(opening, 0f, step / LowerSeconds);
                    if (opening <= 0f) state = State.Hidden;
                    break;
            }

            PresentLens();
        }

        private void TickActivation(HeightMapPlayerSceneBootstrap level, bool pressed)
        {
            RobotMover player = level.robot;
            if (!scanned || player.TowerCollisionRoot != null || level.armController.StationPlugActive
                || !WorldStationInteraction.CanUseControls(player))
            {
                ShowPrompt(Prompt.None);
                return;
            }

            Vector2 origin = InteractionShape.ToQuery(transform.position, level.map);
            Vector2 playerPosition = InteractionShape.ToQuery(player.transform.position, level.map);
            if ((origin - playerPosition).sqrMagnitude > activationRadiusMeters * activationRadiusMeters)
            {
                ShowPrompt(Prompt.None);
                return;
            }

            if (pressed) Activate();
            else ShowPrompt(Prompt.Activate);
        }

        private void Activate()
        {
            state = State.Raising;
            ShowPrompt(Prompt.None);
        }

        private void TickRaise(float step, float now)
        {
            opening = Mathf.MoveTowards(opening, 1f, step / RiseSeconds);
            if (opening < 1f) return;
            deployedUntil = now + activeSeconds;
            state = State.Active;
        }

        private void TickActive(HeightMapPlayerSceneBootstrap level, bool pressed, float now)
        {
            if (shutterAt > 0f && now >= shutterAt)
            {
                if (pendingPhoto != null)
                {
                    pendingPhoto.capturedTicks = SaveSystem.CurrentGameTime.Ticks;
                    SaveSystem.BufferObservationPostPhoto(storageKey, pendingPhoto);
                }
                pendingPhoto = null;
                shutterAt = 0f;
                flashUntil = now + FlashSeconds;
                Vector2 worldOffset = level.robot.transform.position - lensHead.position;
                float distance = (worldOffset / InteractionShape.WorldUnitsPerQueryUnit(level.map)).magnitude;
                Milestone1AudioRuntime.PlayObservationPostShutter(Mathf.InverseLerp(ShutterAudibleMeters, ShutterNearMeters, distance));
            }

            if (now >= deployedUntil)
            {
                if (shutterAt <= 0f && now >= flashUntil) Lower();
                return;
            }

            TickService(level.robot, level.armController, pressed);
            if (state == State.Active) TickSensor(level.map, level.robot, now);
        }

        private void Lower()
        {
            flashUntil = 0f;
            state = State.Lowering;
            ShowPrompt(Prompt.None);
        }

        private void TickSensor(MapTestSceneController map, RobotMover player, float now)
        {
            if (now < nextProbe) return;
            nextProbe = now + ProbeInterval;
            var stored = SaveSystem.GetObservationPost(storageKey);
            if (stored.CameraTaken) return;

            Vector2 origin = InteractionShape.ToQuery(transform.position, map);
            Vector2 facing = map.WorldDirectionToMapDirection(transform.up);
            Vector2 playerPosition = InteractionShape.ToQuery(player.transform.position, map);
            bool seesPlayer = player.TowerCollisionRoot == null && InFrame(playerPosition - origin, facing)
                && !IsOccluded(map, origin, playerPosition);
            bool playerEntered = seesPlayer && !playerInView;
            playerInView = seesPlayer;

            for (int i = triggeredAnimals.Count - 1; i >= 0; i--)
                if (!InFrame(triggeredAnimals[i], map, origin, facing, out _)) triggeredAnimals.RemoveAt(i);
            if (pendingPhoto != null) return;

            AnimalPhotoSubject subject = scriptedPhoto == null ? FindSubject(map, origin, facing) : null;
            if (subject != null)
            {
                triggeredAnimals.Add(subject);
                // Record the frame on detection, so a passing animal can leave during the rise.
                if (stored.Photo == null) pendingPhoto = CreatePhoto(map, subject);
            }

            if (shutterAt <= 0f && (subject != null || playerEntered)) QueueShutter(now);
        }

        private AnimalPhotoSubject FindSubject(MapTestSceneController map, Vector2 origin, Vector2 facing)
        {
            AnimalPhotoSubject subject = null;
            float bestDistance = float.PositiveInfinity;
            foreach (AnimalPhotoSubject animal in AnimalPhotoSubject.Active)
            {
                if (triggeredAnimals.Contains(animal)
                    || !InFrame(animal, map, origin, facing, out Vector2 position)) continue;
                float distance = (position - origin).sqrMagnitude;
                if (distance >= bestDistance || IsOccluded(map, origin, position)) continue;
                subject = animal;
                bestDistance = distance;
            }
            return subject;
        }

        private void QueueShutter(float now)
        {
            if (state == State.Hidden || state == State.Lowering) Activate();
            float remainingRise = state == State.Raising ? (1f - opening) * RiseSeconds : 0f;
            shutterAt = now + remainingRise + ShutterDelay;
        }

        private bool InFrame(AnimalPhotoSubject animal, MapTestSceneController map, Vector2 origin,
            Vector2 facing, out Vector2 position)
        {
            position = default;
            if (animal == null || !animal.isActiveAndEnabled || animal.Species == AnimalSpecies.Unknown
                || animal.gameObject.scene != gameObject.scene)
                return false;
            position = InteractionShape.ToQuery(animal.transform.position, map);
            return InFrame(position - origin, facing) && animal.TryGetComponent(out AnimalAgent agent) && agent.IsPresent;
        }

        private bool InFrame(Vector2 offset, Vector2 facing) =>
            offset.sqrMagnitude <= rangeMeters * rangeMeters
            && Vector2.Dot(facing, offset) > 0f
            && Vector2.Angle(facing, offset) <= fieldOfViewDegrees * .5f;

        private bool IsOccluded(MapTestSceneController map, Vector2 origin, Vector2 target) =>
            WorldInteractionQuery.Query(InteractionShape.Capsule(origin, target, 0f),
                WorldInteractionKind.SightBlocking, map, gameObject.scene, ignore: transform);

        private AnimalPhotoRecord CreatePhoto(MapTestSceneController map, AnimalPhotoSubject subject)
        {
            AnimalInfoLibrary library = AnimalInfoLibrary.Active;
            if (!library.TryChoosePhoto(subject.Species, subject.PhotoEnvironment, out AnimalPhoto photo)) return null;
            return CreatePhoto(map, photo, subject.Species);
        }

        private AnimalPhotoRecord CreatePhoto(MapTestSceneController map, AnimalPhoto photo, AnimalSpecies species)
        {
            Vector3 location = transform.position;
            bool geographic = map.TrySampleGeographicWorldPosition(location, out float latitude, out float longitude, out _);
            Vector2 point = geographic ? new Vector2(longitude, latitude) : InteractionShape.ToQuery(location, map);
            return AnimalPhotoRecord.CaptureObservationPost(photo, species, point, geographic);
        }

        private void TickService(RobotMover player, RobotArmController arm, bool pressed)
        {
            if (player.TowerCollisionRoot != null
                || !WorldStationInteraction.CanUseControls(player, allowStationPlug: true)
                || arm.StationPlugActive || !TryChooseSocket(player.transform.position, arm, out int socketIndex))
            {
                ShowPrompt(Prompt.None);
                return;
            }

            if (pressed && shutterAt <= 0f)
            {
                var socket = SocketAt(socketIndex);
                if (arm.TryBeginStationPlug(socket.Position, socket.Inward))
                {
                    connectedArm = arm;
                    connectedSocket = socketIndex;
                    flashUntil = 0f;
                    state = State.Connecting;
                    ShowPrompt(Prompt.Connecting);
                    return;
                }
            }
            ShowPrompt(Prompt.PlugIn);
        }

        private (Vector2 Position, Vector2 Inward) SocketAt(int index)
        {
            if (index == 0) return (socketContact.position, socketContact.up);
            Vector2 offset = sideSocketOffsets[index - 1];
            return (transform.TransformPoint(offset), transform.TransformDirection(-offset.normalized));
        }

        private bool TryChooseSocket(Vector2 player, RobotArmController arm, out int index)
        {
            index = -1;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i <= sideSocketOffsets.Length; i++)
            {
                var socket = SocketAt(i);
                float distance = (socket.Position - player).sqrMagnitude;
                if (distance >= nearest || !CanReachSocket(player, arm, socket)) continue;
                nearest = distance;
                index = i;
            }
            return index >= 0;
        }

        private static bool CanReachSocket(Vector2 player, RobotArmController arm, (Vector2 Position, Vector2 Inward) socket) =>
            Vector2.Dot(socket.Position - player, socket.Inward) > 0f
            && arm.CanReachStationPlug(socket.Position, socket.Inward);

        private bool OwnsPlug() => connectedArm != null && connectedArm.HasStationPlugAt(SocketAt(connectedSocket).Position);

        private void TickPlug(HeightMapPlayerSceneBootstrap level)
        {
            if (!OwnsPlug())
            {
                EndPlug();
                return;
            }
            if (state == State.Withdrawing) return;
            RobotMover player = level.robot;
            if (player.TowerCollisionRoot != null || player.IgnoreCollisionAndTerrain
                || !CanReachSocket(player.transform.position, connectedArm, SocketAt(connectedSocket)))
            {
                connectedArm.CancelStationPlug();
                EndPlug();
                return;
            }
            if (!connectedArm.StationPlugSeated) return;

            if (Hud.Active == null || !Hud.Active.isActiveAndEnabled)
            {
                ClosePanel();
                return;
            }

            panel = new WildlifeObservationPostView(Hud.Active, level.mapCamera, lensHead, DownloadPhoto, TakeCamera, ClosePanel);
            activePanel = this;
            previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            state = State.Browsing;
            ShowPrompt(Prompt.None);
            if (scriptedPhoto != null) SaveSystem.MarkScriptedObservationPostOpened(storageKey);
            RefreshPanel();
        }

        private void DownloadPhoto()
        {
            bool downloaded = SaveSystem.DownloadObservationPostPhoto(storageKey, retainCapture: scriptedPhoto != null);
            RefreshPanel(downloaded ? "PHOTO DOWNLOADED" : null);
        }

        private void TakeCamera()
        {
            bool taken = SaveSystem.TakeObservationPostCamera(storageKey, Hud.Active.Inventory, cameraItem);
            RefreshPanel(taken ? "CAMERA MOVED TO CARGO" : "CARGO FULL", blocked: !taken);
        }

        private string TutorialNextAction()
        {
            if (scriptedPhoto == null) return null;
            var progress = ScriptedTutorialProgress;
            if (!progress.Captured || !progress.Opened) return null;
            if (!progress.Downloaded) return "DOWNLOAD PHOTO";
            return !progress.CameraTaken ? "TAKE CAMERA" : null;
        }

        private void RefreshPanel(string message = null, bool blocked = false)
        {
            var stored = SaveSystem.GetObservationPost(storageKey);
            bool cameraAvailable = !stored.CameraTaken
                && (scriptedPhoto == null || SaveSystem.HasScriptedObservationPostCapture(storageKey));
            panel.Refresh(stored.Photo, cameraAvailable ? cameraItem : null,
                blocked ? message : TutorialNextAction() ?? message);
        }

        private void ClosePanel()
        {
            RestorePanel();
            if (!OwnsPlug()) { EndPlug(); return; }
            state = State.Withdrawing;
            ShowPrompt(Prompt.None);
            connectedArm.RetractStationPlug();
        }

        private void RestorePanel()
        {
            if (panel == null) return;
            panel.Dispose();
            panel = null;
            activePanel = null;
            closedFrame = Time.frameCount;
            Time.timeScale = previousTimeScale;
        }

        private void EndPlug()
        {
            connectedArm = null;
            if (Time.time >= deployedUntil) Lower();
            else
            {
                state = State.Active;
                ShowPrompt(Prompt.None);
            }
        }

        private void CreateSideSocketArt()
        {
            sideSocketArt = new SpriteRenderer[sideSocketOffsets.Length];
            float inset = socketContact.InverseTransformPoint(dataSocket.transform.position).y;
            for (int i = 0; i < sideSocketOffsets.Length; i++)
            {
                Vector2 offset = sideSocketOffsets[i];
                Vector2 inward = -offset.normalized;
                SpriteRenderer sprite = Instantiate(dataSocket, lensHead);
                sprite.transform.SetLocalPositionAndRotation(offset + inward * inset,
                    Quaternion.Euler(0f, 0f, Vector2.SignedAngle(Vector2.up, inward)));
                sideSocketArt[i] = sprite;
            }
        }

        private void PresentLens()
        {
            bool visible = opening > .015f;
            housing.enabled = visible;
            float flashRemaining = flashUntil - Time.time;
            shutter.enabled = visible && state == State.Active && flashRemaining > 0f;
            if (shutter.enabled)
            {
                float fade = Mathf.SmoothStep(0f, 1f, 1f - flashRemaining / (FlashSeconds - FlashPeakSeconds));
                shutter.transform.localScale = shutterScale * (FlashScaleForDoubleArea * Mathf.Lerp(FlashPeakScale, FlashEndScale, fade));
                Color color = shutterColor;
                color.a *= 1f - fade;
                shutter.color = color;
            }
            statusLight.enabled = visible && state == State.Active && (shutterAt > 0f || shutter.enabled);
            bool socketsVisible = opening > .65f && state != State.Lowering;
            dataSocket.enabled = socketsVisible;
            foreach (SpriteRenderer sprite in sideSocketArt) sprite.enabled = socketsVisible;
            bool solid = opening > .65f;
            if (body.enabled != solid) body.enabled = solid;

            float rise = Mathf.SmoothStep(0f, 1f, opening);
            lensHead.localScale = visible ? new Vector3(1f, Mathf.Lerp(.14f, 1f, rise), 1f) : Vector3.one;
            lensHead.localPosition = visible ? Vector3.down * (.03f * (1f - rise)) : Vector3.zero;
            if (statusLight.enabled)
            {
                float charge = shutter.enabled ? 1f : Mathf.InverseLerp(ShutterDelay, 0f, shutterAt - Time.time);
                Vector3 scale = lampScale;
                scale.x *= Mathf.Lerp(.30f, 1f, charge);
                statusLight.transform.localScale = scale;
            }
        }

        private void PresentReflection()
        {
            float remaining = scanned ? scanTarget.RevealRemaining : 0f;
            if (remaining <= 0f)
            {
                HideReflection();
                return;
            }

            if (reflection == null)
            {
                reflection = CreateScanLine("Scan Reflection", 4, true, .025f, loop: true);
                bearingDashes = new LineRenderer[Mathf.CeilToInt((BearingEnd - BearingStart) / DashPitch) + 1];
                for (int i = 0; i < bearingDashes.Length; i++)
                    bearingDashes[i] = CreateScanLine("Camera Bearing Dash", 2, false, .016f);
            }

            Color bearingColor = scanTarget.AreaColor;
            float fadeOut = scanTarget.FadeOutDuration;
            if (fadeOut > 0f) bearingColor.a *= Mathf.Clamp01(remaining / fadeOut);
            float phase = Mathf.Repeat(scanTarget.RevealElapsed * DashSpeed, DashPitch);
            for (int i = 0; i < bearingDashes.Length; i++)
            {
                LineRenderer dash = bearingDashes[i];
                float offset = BearingStart + (i - 1) * DashPitch + phase;
                float start = Mathf.Max(BearingStart, offset);
                float end = Mathf.Min(BearingEnd, offset + DashLength);
                dash.enabled = end > start;
                if (!dash.enabled) continue;
                dash.SetPosition(0, Vector3.up * start);
                dash.SetPosition(1, Vector3.up * end);
                dash.startColor = dash.endColor = bearingColor;
            }

            float progress = Mathf.Clamp01((scanTarget.RevealElapsed - scanHitElapsed) / ReflectionSeconds);
            reflection.enabled = progress < 1f;
            if (!reflection.enabled) return;
            float radius = Mathf.Lerp(.15f, ReflectionRadius, 1f - (1f - progress) * (1f - progress));
            Vector3 origin = transform.position;
            Vector3 top = transform.up * radius;
            Vector3 side = transform.right * radius;
            reflection.SetPosition(0, origin + top);
            reflection.SetPosition(1, origin + side);
            reflection.SetPosition(2, origin - top);
            reflection.SetPosition(3, origin - side);
            Color waveColor = scanTarget.AreaColor;
            waveColor.a *= 1f - Mathf.SmoothStep(0f, 1f, progress);
            reflection.startColor = reflection.endColor = waveColor;
        }

        private LineRenderer CreateScanLine(string name, int points, bool worldSpace, float width, bool loop = false)
        {
            var part = new GameObject(name) { layer = gameObject.layer };
            part.transform.SetParent(transform, false);
            var line = part.AddComponent<LineRenderer>();
            line.sharedMaterial = housing.sharedMaterial;
            line.sortingLayerID = housing.sortingLayerID;
            line.sortingOrder = housing.sortingOrder + 3;
            line.useWorldSpace = worldSpace;
            line.loop = loop;
            line.positionCount = points;
            line.alignment = LineAlignment.TransformZ;
            line.widthMultiplier = width;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        private void HideReflection()
        {
            if (reflection == null) return;
            reflection.enabled = false;
            foreach (LineRenderer dash in bearingDashes) dash.enabled = false;
        }

        private void ShowPrompt(Prompt next)
        {
            if (next == prompt) return;
            prompt = next;
            switch (next)
            {
                case Prompt.Activate: interactionHint.SetPrompt("A", "ACTIVATE POST", null, TutorialNextAction()); break;
                case Prompt.PlugIn: interactionHint.SetPrompt("A", "ACCESS POST", null, TutorialNextAction()); break;
                case Prompt.Connecting: interactionHint.SetActionLabel("CONNECTING", ownsInput: true, showKey: false); break;
            }
            interactionHint.enabled = next != Prompt.None;
        }

        private void OnDrawGizmosSelected()
        {
            if (!TryGetComponent(out HeightMapPlacedObject placement)) return;
            MapTestSceneController map = placement.Map;
            if (map == null || !map.HasGeneratedMap) return;

            Gizmos.color = new Color32(212, 184, 84, 255);
            Vector3 origin = transform.position;
            Vector2 facing = map.WorldDirectionToMapDirection(transform.up);
            Vector2 worldUnitsPerMeter = InteractionShape.WorldUnitsPerQueryUnit(map);
            float halfAngle = fieldOfViewDegrees * .5f;
            const int arcSegments = 24;

            Vector3 previous = BoundaryPoint(-halfAngle);
            Gizmos.DrawLine(origin, previous);
            for (int i = 1; i <= arcSegments; i++)
            {
                Vector3 next = BoundaryPoint(Mathf.Lerp(-halfAngle, halfAngle, i / (float)arcSegments));
                Gizmos.DrawLine(previous, next);
                previous = next;
            }
            Gizmos.DrawLine(previous, origin);

            Vector3 BoundaryPoint(float angle)
            {
                Vector2 mapOffset = Quaternion.Euler(0f, 0f, angle) * (facing * rangeMeters);
                return origin + (Vector3)Vector2.Scale(mapOffset, worldUnitsPerMeter);
            }
        }
    }
}
