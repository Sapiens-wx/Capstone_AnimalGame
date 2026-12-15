using System;
using System.Collections.Generic;
using AnimalGame.Animals;
using AnimalGame.Interaction;
using AnimalGame.MainUI.Inventory;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.World;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AnimalGame.Demos.CheckpointRefit
{
    /// <summary>Opt-in maintenance interaction. Owns only its UI instance and a temporary player-input lease.</summary>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public sealed class CheckpointRefitTerminal : MonoBehaviour
    {
        private const int RepairCost = 3;
        private const float RepairAmount = .30f;
        private const float RepairHoldSeconds = 1f;
        private const float ReprogramHoldSeconds = 2f;
        private const float ReprogramBarFadeSeconds = .2f;

        [SerializeField] private GameObject uiPrefab;
        [SerializeField] private string checkpointName = "Weather Tower";
        [SerializeField] private string checkpointId = "WX-03";
        [SerializeField, Min(.1f)] private float interactionRadiusMeters = 2.75f;
        [Tooltip("Optional explicit same-scene player. Otherwise binds the map player or the scene's only active RobotMover.")]
        [SerializeField] private RobotMover playerOverride;
        [SerializeField] private InteractionMarker interactionMarker;
        [SerializeField] private bool useTutorialInteractionHint;
        [SerializeField] private bool refitLocked;
        [SerializeField] private bool repairTutorial;
        [SerializeField] private PhotoCameraDefinition zoomLens300;
        [SerializeField] private PhotoCameraDefinition damagedPrime50;
        [SerializeField] private InventoryItem metalScrap;
        [SerializeField] private EquipmentWorkbenchCatalog workbenchCatalog;

        private RobotMover player;
        private WeatherTower tower;
        private PlayerCombatReceiver repairReceiver;
        private MapTestSceneController map;
        private CheckpointRefitView view;
        private WorldInteractionHint tutorialHint;
        private GameObject uiInstance;
        private RefitGameplayLease lease;
        private FacilityWindowTransition transition;
        private RefitCameraEquipment cameraEquipment;
        private EquipmentWorkbench workbench;
        private readonly RefitPlayerPreview playerPreview = new RefitPlayerPreview();
        private bool inputArmed;
        private bool releasing;
        private bool previousInteract, previousCancel, previousInspection;
        private bool previousShoulderLeft, previousShoulderRight;
        private bool repairRequiresRelease;
        private Action beginGoalReprogramming;
        private bool reprogramAfterClose;
        private float reprogramBarFadeElapsed;
        private float repairHoldElapsed;
        private RobotCameraShake repairCameraShake;
        private int previousNavigationX, previousNavigationY;
        private float repeatAt, nextSearch, nextPromptCheck;
        private bool promptAllowed;
        private readonly List<GameObject> roots = new List<GameObject>();
        private readonly List<RobotMover> robots = new List<RobotMover>();
        private readonly List<HeightMapPlayerSceneBootstrap> bootstraps = new List<HeightMapPlayerSceneBootstrap>();

        public RobotMover Player => player;
        public CheckpointRefitView View => view;
        public bool IsOpen { get; private set; }
        internal bool HasPendingInteraction => repairTutorial && !SaveSystem.IsRepairTutorialComplete(checkpointId);
        private bool NeedsGoalReprogramming => beginGoalReprogramming != null && !SaveSystem.HasReprogrammedGoalModule;
        internal bool CanGuideRepair(RobotMover target) => isActiveAndEnabled && player == target
            && tower.Player == target && tower.Phase == WeatherTowerPhase.Ground
            && !IsOpen && repairReceiver != null && repairReceiver.Integrity < 1f && HasPendingInteraction;
        internal Vector3 RepairHintAnchor => tower.SocketWorldPosition(WeatherTowerSocket.Refit);
        private bool UsesAutoRefit => tower != null && tower.UsesStationPlugs;
        public bool IsNearby => PlayerPresent && DistanceToPlayer() <= InteractionRadiusMeters;
        public float InteractionRadiusMeters => interactionRadiusMeters;
        public InteractionMarker Marker => interactionMarker;
        public RefitCameraEquipment CameraEquipment => cameraEquipment;
        /// <summary>Optional owner-local submit interception. Returning true handles this press without changing equipment.</summary>
        public Func<bool> TutorialSubmitHandler { get; set; }
        /// <summary>Optional owner-local gate while a nearby tutorial card owns the same interaction press.</summary>
        public Func<bool> TutorialOpenBlocked { get; set; }
        private bool PlayerPresent => player != null && player.gameObject.activeInHierarchy
            && player.gameObject.scene == gameObject.scene;

        public void Configure(GameObject prefab, string siteName = "Weather Tower", string siteId = "WX-03")
        {
            ForceClose();
            DestroyUi();
            uiPrefab = prefab;
            checkpointName = siteName;
            checkpointId = siteId;
        }

        public void Bind(RobotMover target)
        {
            ForceClose();
            playerOverride = target;
            SetPlayer(target != null && target.gameObject.scene == gameObject.scene ? target : null);
        }

        public void ConfigureMarker(InteractionMarker marker)
        {
            interactionMarker = marker;
            RefreshMarker();
        }

        public void ConfigureCameras(PhotoCameraDefinition zoom, PhotoCameraDefinition damaged)
        {
            zoomLens300 = zoom;
            damagedPrime50 = damaged;
        }

        public void ConfigureRepairMaterial(InventoryItem item) => metalScrap = item;

        internal void ConfigureGoalReprogramming(Action begin) => beginGoalReprogramming = begin;

        private void BindEquipment()
        {
            PhotoModeController controller = player.GetComponentInChildren<PhotoModeController>(true);
            cameraEquipment = null;
            if (controller != null)
            {
                cameraEquipment = player.GetComponent<RefitCameraEquipment>();
                if (cameraEquipment == null) cameraEquipment = player.gameObject.AddComponent<RefitCameraEquipment>();
                cameraEquipment.Configure(controller, zoomLens300);
            }
            workbench = workbenchCatalog != null
                ? new EquipmentWorkbench(workbenchCatalog, repairReceiver.Hud.Inventory, player,
                    cameraEquipment, zoomLens300, damagedPrime50)
                : null;
            if (workbench == null) cameraEquipment?.Unlock(damagedPrime50);
            view.BindWorkbench(workbench);
            view.BindEquipment(player, cameraEquipment, zoomLens300, damagedPrime50);
        }

        private void ChangeSelectedEquipment()
        {
            if (!IsOpen || releasing || lease == null || !PlayerPresent || view == null
                || view.IsInspectionOpen) return;
            bool unequip = view.IsSelectedModuleInstalled;
            if (workbench != null && workbench.Refit(view.SelectedWorkbenchModule, true) != InventoryExchangeStatus.Ready)
            {
                view.RefreshEquipment();
                return;
            }
            switch (view.SelectedSlotIndex)
            {
                case 0:
                    player.EquipLegs(view.SelectedLegs);
                    break;
                case 1:
                    var camera = unequip ? null : view.SelectedCamera;
                    cameraEquipment.InstallAndSave(camera);
                    break;
                case 2:
                    player.EquipBackModule(unequip ? RobotBackModule.None : RobotBackModule.RecoveryWinch);
                    break;
                case 3:
                    player.EquipExpansionModule(unequip ? RobotExpansionModule.None : RobotExpansionModule.Drone);
                    break;
            }
            view.RefreshEquipment();
        }

        private void LateUpdate() => RefreshMarker();

        private void RefreshMarker()
        {
            // Closing input retains the gameplay lease after IsOpen becomes false.
            // Discovery rings yield to the nearby prompt. Query the live range rather than the cached prompt,
            // so closing-input release and crossing the boundary cannot produce a one-frame flash.
            interactionMarker?.SetSuppressed(!isActiveAndEnabled || IsOpen || lease != null || releasing || IsNearby);
        }

        private void Awake()
        {
            tower = GetComponentInParent<WeatherTower>();
            if (!useTutorialInteractionHint) return;
            tutorialHint = gameObject.AddComponent<WorldInteractionHint>();
            if (repairTutorial) tutorialHint.SetActionLabel("OPEN REPAIR STATION");
            tutorialHint.enabled = false;
        }

        private void Start()
        {
            ResolvePlayer();
            EnsureUi();
        }

        private void OnEnable()
        {
            inputArmed = false;
            nextSearch = nextPromptCheck = 0f;
            if (uiInstance != null) uiInstance.SetActive(true);
            RefreshMarker();
        }

        private void Update()
        {
            if (!Application.isPlaying) return;
            if (lease != null && !PlayerPresent) ForceClose();
            if (lease == null && (!PlayerPresent || !player.isActiveAndEnabled))
            {
                if (Time.unscaledTime >= nextSearch)
                {
                    nextSearch = Time.unscaledTime + .25f;
                    ResolvePlayer();
                }
            }

            bool interact = InteractHeld(), cancel = CancelHeld(), inspection = InspectionHeld();
            bool interactPressed = interact && !previousInteract;
            bool cancelPressed = cancel && !previousCancel;
            bool inspectionPressed = inspection && !previousInspection;
            previousInteract = interact;
            previousCancel = cancel;
            previousInspection = inspection;

            bool repairPagePressed = false;
            bool refitPagePressed = false;
            bool pageInputHeld = false;
            if (IsOpen || releasing)
            {
                ReadPageInput(out bool left, out bool right);
                repairPagePressed = left && !previousShoulderLeft;
                refitPagePressed = right && !previousShoulderRight;
                pageInputHeld = left || right;
                previousShoulderLeft = left;
                previousShoulderRight = right;
            }

            if (IsOpen && (view == null || !view.isActiveAndEnabled)) { ForceClose(); return; }
            if (IsOpen && reprogramAfterClose)
            {
                reprogramBarFadeElapsed += Time.unscaledDeltaTime;
                view.SetGoalHoldBarOpacity(1f - Mathf.Clamp01(reprogramBarFadeElapsed / ReprogramBarFadeSeconds));
                if (reprogramBarFadeElapsed >= ReprogramBarFadeSeconds) FinishClose();
                return;
            }
            if (transition != null && transition.BlocksInput)
            {
                transition.Tick(Time.unscaledDeltaTime);
                return;
            }

            if (releasing)
            {
                bool inputsReleased = !interact && !cancel && !inspection && !pageInputHeld;
                if (inputsReleased || reprogramAfterClose)
                {
                    ReleaseLease();
                    inputArmed = inputsReleased;
                    if (reprogramAfterClose)
                    {
                        reprogramAfterClose = false;
                        beginGoalReprogramming();
                    }
                }
                UpdatePrompt(false);
                return;
            }

            if (!inputArmed)
            {
                inputArmed = !interact && !cancel && !inspection;
                if (!inputArmed) { UpdatePrompt(false); return; }
                if (IsOpen && view.IsGoalReprogrammingRequired) view.FocusGoalReprogramming();
            }

            if (IsOpen)
            {
                if (view.IsGoalReprogrammingRequired)
                {
                    UpdateRepair(interact);
                    return;
                }
                if (cancelPressed)
                {
                    if (!view.CloseInspection()) Close();
                    return;
                }
                bool pageRequested = repairPagePressed != refitPagePressed && view.StepPage(repairPagePressed ? -1 : 1);
                if (pageRequested || view.IsPageSwitchPending)
                {
                    repairRequiresRelease = interact;
                    ResetRepairHold();
                    return;
                }
                if (inspectionPressed) view.OpenInspection();
                if (view.IsInspectionOpen) return;
                Navigate();
                if (view.IsRepairPage || view.IsFabricatePage) UpdateRepair(interact);
                else if (interactPressed && !(TutorialSubmitHandler?.Invoke() ?? false)) view.RequestEquipmentChange();
                return;
            }

            if (cancelPressed && UsesAutoRefit)
            {
                tower.CancelRefitApproach(this);
                UpdatePrompt(true);
                return;
            }

            UpdatePrompt(true);
            if (!interactPressed) return;
            if (UsesAutoRefit)
            {
                if (CanOpen(allowStationPlug: true)
                    && tower.TryApproachRefit(player, this, OpenRefit, () => lease != null))
                    SetPrompt(false);
            }
            else TryOpen();
        }

        private bool CanOpen(bool allowStationPlug = false) =>
            Application.isPlaying && isActiveAndEnabled && !IsOpen && lease == null && IsNearby
            && !(TutorialOpenBlocked?.Invoke() ?? false) && EnsureUi()
            && RefitGameplayLease.CanAcquire(player, out _, allowStationPlug);

        public bool TryOpen() => OpenRefit(null);

        private bool OpenRefit(Vector3? socketWorld)
        {
            if (!CanOpen(allowStationPlug: socketWorld.HasValue)) return false;
            try
            {
                if (!refitLocked)
                {
                    BindEquipment();
                    // The lease disables arm behaviours, so snapshot initialized artwork first.
                    playerPreview.Capture(player);
                }
                if (!RefitGameplayLease.TryAcquire(player, out lease, out _, socketWorld.HasValue))
                {
                    ClearPlayerPreview();
                    return false;
                }
                repairCameraShake = Camera.main?.GetComponent<RobotCameraShake>();
                IsOpen = true;
                inputArmed = false;
                SetPrompt(false);
                view.SetPlayerPreview(playerPreview.Texture);
                view.Show(checkpointName, checkpointId, refitLocked);
                if (socketWorld.HasValue)
                    transition = new FacilityWindowTransition(view.Document.rootVisualElement, view.ScreenElement, socketWorld.Value);
                RefreshRepairStatus();
                previousNavigationX = previousNavigationY = 0;
                ReadPageInput(out previousShoulderLeft, out previousShoulderRight);
                repairRequiresRelease = false;
                repairHoldElapsed = 0f;
                repeatAt = 0f;
                return true;
            }
            catch (Exception error)
            {
                ForceClose();
                Debug.LogException(error, this);
                return false;
            }
        }

        private (float integrity, float power, int cargo, string message) ReadRepairStatus()
        {
            var hud = repairReceiver != null ? repairReceiver.Hud : null;
            float integrity = repairReceiver != null ? repairReceiver.Integrity : float.NaN;
            int cargo = hud != null && metalScrap != null ? hud.Inventory.Count(metalScrap) : 0;
            string message = hud == null || metalScrap == null ? "Repair unavailable."
                : integrity >= 1f ? "Integrity is full."
                : cargo < RepairCost ? "Not enough Metal Scrap."
                : null;
            return (integrity, hud != null ? hud.Power : float.NaN, cargo, message);
        }

        private void RefreshRepairStatus()
        {
            var (integrity, power, cargo, message) = ReadRepairStatus();
            float after = float.IsNaN(integrity) ? float.NaN : Mathf.Min(1f, integrity + RepairAmount);
            view.SetRepairStatus(integrity, power, after, cargo, null, RepairCost,
                metalScrap != null ? metalScrap.Image : null, message == null, message,
                metalScrap != null && repairReceiver != null && HasPendingInteraction,
                NeedsGoalReprogramming && SaveSystem.IsRepairTutorialComplete(checkpointId));
        }

        private void UpdateRepair(bool interact)
        {
            if (!Application.isFocused) return;
            if (!interact && !view.IsRepairPointerHeld)
            {
                repairRequiresRelease = false;
                ResetRepairHold();
                return;
            }
            if (repairRequiresRelease) return;

            bool reprogramming = view.IsGoalReprogrammingRequired;
            bool servicingEquipment = view.IsWorkbenchPage;
            bool canRepair = reprogramming || (servicingEquipment ? view.CanHoldWorkbench : ReadRepairStatus().message == null);
            if (!canRepair)
            {
                ResetRepairHold();
                if (!servicingEquipment) RefreshRepairStatus();
                repairRequiresRelease = true;
                return;
            }

            float holdSeconds = reprogramming ? ReprogramHoldSeconds : RepairHoldSeconds;
            repairHoldElapsed = Mathf.Min(holdSeconds, repairHoldElapsed + Time.unscaledDeltaTime);
            view.SetRepairHoldProgress(repairHoldElapsed / holdSeconds);
            if (repairHoldElapsed < holdSeconds)
            {
                if (interact && !reprogramming) ApplyRepairFeedback();
                else StopRepairFeedback();
                return;
            }

            StopRepairFeedback();
            repairRequiresRelease = true;
            if (reprogramming)
            {
                reprogramAfterClose = true;
                reprogramBarFadeElapsed = 0f;
                return;
            }
            if (servicingEquipment)
            {
                repairHoldElapsed = 0f;
                view.SetRepairHoldProgress(0f);
                view.CommitWorkbench();
                RefreshRepairStatus();
                return;
            }
            if (repairReceiver.TryRepairIntegrity(metalScrap, RepairCost, RepairAmount)
                && (repairTutorial || NeedsGoalReprogramming) && !SaveSystem.IsRepairTutorialComplete(checkpointId))
            {
                try { SaveSystem.CompleteRepairTutorial(checkpointId); }
                catch (Exception error) when (error is System.IO.IOException || error is UnauthorizedAccessException)
                {
                    Debug.LogException(error, this);
                }
            }
            RefreshRepairStatus();
        }

        private void ApplyRepairFeedback()
        {
            float phase = repairHoldElapsed * (2f * Mathf.PI);
            Vector2 shake = new(2.4f * Mathf.Sin(21f * phase), 1.8f * Mathf.Sin(17f * phase));
            view.SetRepairShake(repairCameraShake == null || repairCameraShake.CameraShakeEnabled ? shake : Vector2.zero);
            float effort = .85f + .15f * Mathf.Cos(9f * phase);
            repairCameraShake?.SetUnscaledRumble(new Vector2(.38f, .27f) * effort);
        }

        private void StopRepairFeedback()
        {
            view?.SetRepairShake(Vector2.zero);
            repairCameraShake?.StopUnscaledRumble();
        }

        private void ResetRepairHold()
        {
            if (repairHoldElapsed == 0f) return;
            repairHoldElapsed = 0f;
            StopRepairFeedback();
            view?.SetRepairHoldProgress(0f);
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) CancelRepairHold();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) CancelRepairHold();
        }

        private void CancelRepairHold()
        {
            if (reprogramAfterClose) return;
            repairRequiresRelease = true;
            ResetRepairHold();
        }

        private void OnHoldTargetChanged()
        {
            if (previousInteract || view.IsRepairPointerHeld || repairHoldElapsed > 0f) CancelRepairHold();
        }

        public void Close()
        {
            if (!IsOpen || view.IsGoalReprogrammingRequired) return;
            ResetRepairHold();
            CloseView();
        }

        private void CloseView()
        {
            if (transition != null) transition.Close(FinishClose);
            else FinishClose();
        }

        private void FinishClose()
        {
            transition?.Dispose();
            transition = null;
            IsOpen = false;
            ResetRepairHold();
            view?.Hide();
            SetPrompt(false);
            ClearPlayerPreview();
            // Return control after inputs are released or hand it to the reprogramming sequence.
            releasing = true;
            inputArmed = false;
            nextPromptCheck = 0f;
        }

        private void ForceClose()
        {
            if (UsesAutoRefit) tower.CancelRefitApproach(this);
            reprogramAfterClose = false;
            ResetRepairHold();
            transition?.Dispose();
            transition = null;
            IsOpen = false;
            view?.Hide();
            SetPrompt(false);
            ClearPlayerPreview();
            ReleaseLease();
            inputArmed = false;
        }

        private void ReleaseLease()
        {
            lease?.Dispose();
            lease = null;
            repairCameraShake = null;
            releasing = false;
        }

        private void ClearPlayerPreview()
        {
            view?.SetPlayerPreview(null);
            playerPreview.Clear();
        }

        private bool EnsureUi()
        {
            if (view != null) return true;
            if (uiPrefab == null) return false;
            uiInstance = Instantiate(uiPrefab);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(uiInstance, gameObject.scene);
            uiInstance.name = "Checkpoint Refit UI (runtime only)";
            uiInstance.hideFlags = HideFlags.DontSave;
            view = uiInstance.GetComponent<CheckpointRefitView>();
            if (view == null)
            {
                Debug.LogError("Checkpoint refit UI prefab must contain CheckpointRefitView.", this);
                DestroyUi();
                return false;
            }
            view.CloseRequested += Close;
            view.EquipmentChangeRequested += ChangeSelectedEquipment;
            view.HoldTargetChanged += OnHoldTargetChanged;
            view.Hide();
            return true;
        }

        private void DestroyUi()
        {
            if (view != null)
            {
                view.CloseRequested -= Close;
                view.EquipmentChangeRequested -= ChangeSelectedEquipment;
                view.HoldTargetChanged -= OnHoldTargetChanged;
            }
            view = null;
            if (uiInstance == null) return;
            uiInstance.SetActive(false);
            if (Application.isPlaying) Destroy(uiInstance);
            else DestroyImmediate(uiInstance);
            uiInstance = null;
        }

        private void UpdatePrompt(bool allow)
        {
            if (!EnsureUi()) return;
            bool usesPlug = UsesAutoRefit;
            bool nearby = allow && IsNearby && (!usesPlug || tower.CanApproachRefit(player));
            if (nearby && Time.unscaledTime >= nextPromptCheck)
            {
                nextPromptCheck = Time.unscaledTime + .15f;
                promptAllowed = RefitGameplayLease.CanAcquire(player, out _, usesPlug);
            }
            if (!nearby) { nextPromptCheck = 0f; promptAllowed = false; }
            SetPrompt(nearby && promptAllowed);
        }

        private void SetPrompt(bool visible)
        {
            if (tutorialHint != null)
            {
                tutorialHint.enabled = visible;
                return;
            }

            view?.SetPrompt(visible, visible && HasGamepad());
        }

        private float DistanceToPlayer()
        {
            if (map != null && map.HasGeneratedMap
                && map.TrySampleWorldPosition(player.transform.position, out Vector2 p, out _)
                && map.TrySampleWorldPosition(transform.position, out Vector2 terminal, out _))
                return Vector2.Distance(p, terminal);
            return Vector2.Distance(player.transform.position, transform.position);
        }

        private void SetPlayer(RobotMover target)
        {
            player = target;
            repairReceiver = target != null ? target.GetComponent<PlayerCombatReceiver>() : null;
            map = null;
            promptAllowed = false;
            nextPromptCheck = 0f;
            if (target == null) return;
            gameObject.scene.GetRootGameObjects(roots);
            foreach (GameObject root in roots)
            {
                root.GetComponentsInChildren(false, bootstraps);
                foreach (HeightMapPlayerSceneBootstrap bootstrap in bootstraps)
                    if (bootstrap.robot == target) { map = bootstrap.map; return; }
            }
        }

        private void ResolvePlayer()
        {
            if (playerOverride != null)
            {
                SetPlayer(playerOverride.gameObject.scene == gameObject.scene ? playerOverride : null);
                return;
            }
            gameObject.scene.GetRootGameObjects(roots);
            foreach (GameObject root in roots)
            {
                root.GetComponentsInChildren(false, bootstraps);
                foreach (HeightMapPlayerSceneBootstrap bootstrap in bootstraps)
                    if (bootstrap.isActiveAndEnabled && bootstrap.robot != null && bootstrap.robot.isActiveAndEnabled
                        && bootstrap.robot.gameObject.scene == gameObject.scene)
                    { SetPlayer(bootstrap.robot); return; }
            }
            RobotMover candidate = null;
            foreach (GameObject root in roots)
            {
                root.GetComponentsInChildren(false, robots);
                foreach (RobotMover robot in robots)
                {
                    if (!robot.isActiveAndEnabled) continue;
                    if (candidate != null && candidate != robot) { SetPlayer(null); return; }
                    candidate = robot;
                }
            }
            SetPlayer(candidate);
        }

        private void Navigate()
        {
            Vector2 axis = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                axis.x = (Keyboard.current.rightArrowKey.isPressed ? 1 : 0) - (Keyboard.current.leftArrowKey.isPressed ? 1 : 0);
                axis.y = (Keyboard.current.upArrowKey.isPressed ? 1 : 0) - (Keyboard.current.downArrowKey.isPressed ? 1 : 0);
            }
            foreach (Gamepad pad in Gamepad.all)
            {
                if (!pad.added) continue;
                Vector2 gamepadAxis = pad.dpad.ReadValue();
                if (gamepadAxis.sqrMagnitude < .1f) gamepadAxis = pad.leftStick.ReadValue();
                if (gamepadAxis.sqrMagnitude > axis.sqrMagnitude) axis = gamepadAxis;
            }
#else
            axis.x = (Input.GetKey(KeyCode.RightArrow) ? 1 : 0) - (Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
            axis.y = (Input.GetKey(KeyCode.UpArrow) ? 1 : 0) - (Input.GetKey(KeyCode.DownArrow) ? 1 : 0);
#endif
            int x = Mathf.Abs(axis.x) >= .55f ? (axis.x > 0 ? 1 : -1) : 0;
            int y = Mathf.Abs(axis.y) >= .55f ? (axis.y > 0 ? 1 : -1) : 0;
            bool changed = x != previousNavigationX || y != previousNavigationY;
            if ((x != 0 || y != 0) && (changed || Time.unscaledTime >= repeatAt))
            {
                if (y != 0) view.NavigateSlot(-y);
                else view.NavigateModule(x);
                repeatAt = Time.unscaledTime + (changed ? .35f : .12f);
            }
            previousNavigationX = x;
            previousNavigationY = y;
        }

        private static void ReadPageInput(out bool left, out bool right)
        {
#if ENABLE_INPUT_SYSTEM
            var keyboard = Keyboard.current;
            left = keyboard != null && keyboard.qKey.isPressed;
            right = keyboard != null && keyboard.eKey.isPressed;
            if (Gamepad.all.Count > 0)
            {
                foreach (Gamepad pad in Gamepad.all)
                {
                    if (!pad.added) continue;
                    left |= pad.leftShoulder.isPressed;
                    right |= pad.rightShoulder.isPressed;
                }
                return;
            }
#else
            left = Input.GetKey(KeyCode.Q);
            right = Input.GetKey(KeyCode.E);
#endif
            left |= Input.GetKey(KeyCode.JoystickButton4);
            right |= AdaptiveLegacyGamepadInput.IsRightShoulderHeld();
        }

        private static bool HasGamepad()
        {
#if ENABLE_INPUT_SYSTEM
            return Gamepad.all.Count > 0;
#else
            foreach (string joystick in Input.GetJoystickNames()) if (!string.IsNullOrEmpty(joystick)) return true;
            return false;
#endif
        }

        private static bool InteractHeld()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && (Keyboard.current.enterKey.isPressed || Keyboard.current.numpadEnterKey.isPressed)) return true;
#else
            if (Input.GetKey(KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter)) return true;
#endif
            return AdaptiveLegacyGamepadInput.IsSouthFaceButtonHeld();
        }

        private static bool CancelHeld()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.escapeKey.isPressed) return true;
            foreach (Gamepad pad in Gamepad.all) if (pad.added && pad.buttonEast.isPressed) return true;
            if (Gamepad.all.Count > 0) return false;
#else
            if (Input.GetKey(KeyCode.Escape)) return true;
#endif
            return Input.GetKey(AdaptiveLegacyGamepadInput.ActiveFamily == LegacyGamepadFamily.Sony
                ? KeyCode.JoystickButton2 : KeyCode.JoystickButton1);
        }

        private static bool InspectionHeld()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.iKey.isPressed) return true;
            foreach (Gamepad pad in Gamepad.all) if (pad.added && pad.buttonWest.isPressed) return true;
            if (Gamepad.all.Count > 0) return false;
#else
            if (Input.GetKey(KeyCode.I)) return true;
#endif
            return Input.GetKey(AdaptiveLegacyGamepadInput.ActiveFamily == LegacyGamepadFamily.Sony
                ? KeyCode.JoystickButton0 : KeyCode.JoystickButton2);
        }

        private void OnDisable()
        {
            interactionMarker?.SetSuppressed(true);
            ForceClose();
            if (uiInstance != null) uiInstance.SetActive(false);
        }

        private void OnDestroy() { ForceClose(); DestroyUi(); }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(.83f, .72f, .33f, .65f);
            float radius = map != null && map.HasGeneratedMap
                ? map.MapMetersToWorldDistance(Vector2.right, InteractionRadiusMeters)
                : InteractionRadiusMeters;
            Gizmos.DrawWireSphere(transform.position, radius);
        }
    }
}
