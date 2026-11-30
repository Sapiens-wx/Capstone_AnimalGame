using System.Collections.Generic;
using AnimalGame.MainUI.Inventory;
using AnimalGame.MapTest;
using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using UnityEngine;
using UnityEngine.SceneManagement;
using Hud = AnimalGame.MainUI.MainUI;

namespace AnimalGame.World
{
    [DefaultExecutionOrder(-70)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RobotMover), typeof(RobotArmController))]
    public sealed class FieldSampleCaseInteractor : MonoBehaviour
    {
        private enum Stage { Idle, Choosing, Deploying, Opening, Inserting, Browsing, Withdrawing, Closing,
            Carrying, AwaitingCargoClose, Placing, Returning }
        private const float HoldDuration = .4f, LidDuration = .24f;
        [SerializeField] private FieldSampleCase casePrefab;
        private static FieldSampleCaseInteractor active;
        private static int closedFrame = -1;
        internal static bool BlocksGameplay => active != null || Time.frameCount == closedFrame;
        internal static bool BlocksDriving => BlocksGameplay && (active == null || !active.CanDrive);
        private bool CanDrive => (stage == Stage.Carrying || stage == Stage.Placing) && arms.CaseCarryReady;

        private RobotMover player;
        private RobotArmController arms;
        private FieldSampleCase nearby, target;
        private readonly List<WorldInteraction> matches = new();
        private FieldSampleCaseView view;
        private Stage stage;
        private float elapsed, lid, previousTimeScale;
        private bool wasHeld;
        private Pose pickupPose;
        private Transform pickupParent;
        private bool pickupScoped;
        private InventoryStore placementCargo, placementContents;
        private int placementSlot;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { active = null; closedFrame = -1; }

        private void Awake()
        {
            player = GetComponent<RobotMover>();
            arms = GetComponent<RobotArmController>();
        }

        private static bool ConfirmHeld() => WorldStationInteraction.IsInteractHeld() || Input.GetKey(KeyCode.Space);
        private void OnEnable() => wasHeld = ConfirmHeld();

        private void Update() => Step(ConfirmHeld(), Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.B)
            || AdaptiveLegacyGamepadInput.WasEastFaceButtonPressedThisFrame(), Time.deltaTime);

        private void Step(bool interactHeld, bool cancelPressed, float dt)
        {
            bool pressed = interactHeld && !wasHeld;
            wasHeld = interactHeld;
            if (stage == Stage.Idle)
            {
                SetNearby(FindNearby());
                if (nearby != null && pressed && !Tutorial.TutorialContinueInput.BlocksWorldSouth(gameObject.scene))
                {
                    target = nearby;
                    SetNearby(null);
                    active = this;
                    elapsed = 0f;
                    stage = Stage.Choosing;
                }
                return;
            }

            if (Hud.Active == null || !Hud.Active.isActiveAndEnabled || !player.isActiveAndEnabled)
            { Abort(); return; }
            if (stage == Stage.AwaitingCargoClose)
            {
                if (cancelPressed) Abort();
                else if (!Hud.Active.IsInventoryOpen && !arms.IsInventoryPresentationActive && Time.timeScale > 0f)
                    BeginPlacement();
                return;
            }
            if (stage == Stage.Returning)
            {
                if (!arms.CaseSearchActive) Finish();
                return;
            }
            if (target == null || !target.isActiveAndEnabled) { Abort(); return; }
            if (stage == Stage.Choosing)
            {
                Vector2 point = target.ReachPoint(transform.position);
                if (cancelPressed || !arms.CanReachCase(point)) { Finish(); return; }
                elapsed += dt;
                if (interactHeld && elapsed >= HoldDuration && arms.TryBeginCaseCarry(point, target.transform.position))
                {
                    pickupPose = new Pose(target.transform.position, target.transform.rotation);
                    pickupParent = target.transform.parent;
                    pickupScoped = target.Body.RequiresQueryScope;
                    target.SetCarrier(arms);
                    target.Body.SetParent(null);
                    stage = Stage.Carrying;
                }
                else if (!interactHeld)
                {
                    if (arms.TryBeginCaseSearch(point)) stage = Stage.Deploying;
                    else Finish();
                }
                return;
            }
            if (stage == Stage.Carrying || stage == Stage.Placing)
            {
                if (!arms.CaseCarryActive) { Abort(); return; }
                if (cancelPressed)
                {
                    if (stage == Stage.Placing || !arms.CaseCarryReady) { Abort(); return; }
                    TrySetDown();
                }
                else if (arms.CaseCarryReady)
                {
                    if (!target.PromptVisible)
                        SetCarryHint(stage == Stage.Placing ? "PLACE" : "STOW IN CARGO");
                    if (pressed)
                    {
                        if (stage == Stage.Placing) TrySetDown();
                        else if (Hud.Active.Inventory.TryAddCase(target.Definition, target.Contents))
                        {
                            Destroy(target.gameObject);
                            ReturnArms();
                        }
                        else SetCarryHint("CARGO FULL");
                    }
                }
                return;
            }

            if (stage <= Stage.Browsing && !arms.CaseSearchActive) { Abort(); return; }
            if (cancelPressed && stage < Stage.Browsing) { Close(); return; }
            switch (stage)
            {
                case Stage.Deploying:
                    if (arms.CaseSearchDeployed) stage = Stage.Opening;
                    break;
                case Stage.Opening:
                    lid = Mathf.MoveTowards(lid, 1f, dt / LidDuration);
                    target.SetLid(lid);
                    if (lid >= 1f)
                    {
                        arms.InsertCaseClaw();
                        stage = Stage.Inserting;
                    }
                    break;
                case Stage.Inserting:
                    if (arms.CaseClawInserted)
                    {
                        stage = Stage.Browsing;
                        view = new FieldSampleCaseView(Hud.Active, target.Contents, Hud.Active.Inventory, Select, Close);
                        previousTimeScale = Time.timeScale;
                        Time.timeScale = 0f;
                    }
                    break;
                case Stage.Browsing:
                    view.Tick();
                    break;
                case Stage.Withdrawing:
                    if (!arms.CaseSearchActive) stage = Stage.Closing;
                    break;
                case Stage.Closing:
                    lid = Mathf.MoveTowards(lid, 0f, dt / LidDuration);
                    target.SetLid(lid);
                    if (lid == 0f) Finish();
                    break;
            }
        }

        private static MapTestSceneController Map => HeightMapPlayerSceneBootstrap.inst != null
            ? HeightMapPlayerSceneBootstrap.inst.map : null;

        private FieldSampleCase FindNearby()
        {
            var map = Map;
            var circle = InteractionShape.Circle(InteractionShape.ToQuery(transform.position, map),
                player.BodyRadiusInQuery(map) * 3f);
            if (!WorldInteractionQuery.Query(circle, WorldInteractionKind.SampleCase, map, gameObject.scene, matches,
                restrictTo: player.TowerCollisionRoot) || !WorldStationInteraction.CanUsePlayerInput(player)) return null;
            FieldSampleCase closest = null;
            float bestDistance = float.PositiveInfinity;
            foreach (var match in matches)
            {
                var candidate = match.GetComponent<FieldSampleCase>();
                Vector2 point = candidate.ReachPoint(transform.position);
                float distance = (point - (Vector2)transform.position).sqrMagnitude;
                if (distance >= bestDistance || !candidate.isActiveAndEnabled || !arms.CanReachCase(point)) continue;
                bestDistance = distance;
                closest = candidate;
            }
            return closest;
        }

        private void SetNearby(FieldSampleCase next)
        {
            if (nearby == next) return;
            if (nearby != null) nearby.ShowPrompt(null);
            nearby = next;
            if (nearby != null) nearby.ShowPrompt("OPEN", "A", "HOLD TO CARRY");
        }

        private void SetCarryHint(string message)
        {
            target.ShowPrompt(message, "B", stage == Stage.Placing ? "CANCEL" : "SET DOWN", ownsInput: true);
        }

        public bool TryPlaceFromCargo(InventoryStore cargo, int slot)
        {
            if (stage != Stage.Idle || active != null || !isActiveAndEnabled || player.IsMovementLocked
                || arms.StationPlugActive || (uint)slot >= cargo.Capacity || cargo.CaseAt(slot) == null) return false;
            placementCargo = cargo;
            placementSlot = slot;
            placementContents = cargo.CaseAt(slot);
            SetNearby(null);
            active = this;
            stage = Stage.AwaitingCargoClose;
            return true;
        }

        private void BeginPlacement()
        {
            Vector2 point = arms.CaseCarryCenterWorld;
            if (placementCargo.CaseAt(placementSlot) != placementContents || !arms.TryBeginCaseCarry(point, point))
            { Finish(); return; }
            target = Instantiate(casePrefab, new Vector3(point.x, point.y, transform.position.z), transform.rotation);
            SceneManager.MoveGameObjectToScene(target.gameObject, gameObject.scene);
            target.BindContents(placementContents);
            target.SetCarrier(arms);
            stage = Stage.Placing;
        }

        private void TrySetDown()
        {
            if (!TryGetDropPosition(out var position))
            {
                SetCarryHint("MOVE TO CLEAR GROUND");
                return;
            }
            if (stage == Stage.Placing)
            {
                if (placementCargo.CaseAt(placementSlot) != placementContents) { Abort(); return; }
                placementCargo.RemoveCase(placementSlot);
            }
            GroundCase(position, target.transform.rotation, player.TowerCollisionRoot, player.TowerCollisionRoot != null);
            ReturnArms();
        }

        private void GroundCase(Vector3 position, Quaternion rotation, Transform parent, bool scoped)
        {
            target.Body.SetParent(parent);
            target.Body.RequiresQueryScope = scoped;
            target.Body.SetWorldPositionAndRotation(position, rotation);
            target.SetCarrier(null);
            target.GetComponent<HeightMapPlacedObject>().CaptureCurrentTransform();
        }

        private bool TryGetDropPosition(out Vector3 position)
        {
            var map = Map;
            var body = player.GetCollisionShape(map);
            var box = target.Body.GetShape(map);
            Vector2 units = InteractionShape.WorldUnitsPerQueryUnit(map);
            Vector2 direction = ((Vector2)transform.up / units).normalized;
            float bodyFront = 0f;
            for (int i = 0; i < (body.IsBox ? 4 : 2); i++)
                bodyFront = Mathf.Max(bodyFront, Vector2.Dot(body.Vertex(i) - body.Center, direction) + body.Radius);
            float boxBack = 0f;
            for (int i = 0; i < 4; i++)
                boxBack = Mathf.Max(boxBack, Vector2.Dot(box.Center - box.Vertex(i), direction));
            Vector2 gap = body.Center + direction * (bodyFront + boxBack + player.BodyRadiusInQuery(map) * .12f) - box.Center;
            position = target.transform.position + (Vector3)(gap * units);
            var placed = box.Translated(gap);
            if (map != null && map.HasGeneratedMap)
            {
                for (int i = 0; i < 4; i++)
                {
                    Vector2 corner = (Vector2)map.WorldBounds.min + placed.Vertex(i) * units;
                    if (!map.TrySampleWorldPosition(corner, out _, out _)) return false;
                }
            }
            return !WorldInteractionQuery.Query(placed, InteractionPushPlan.Solids, map, gameObject.scene,
                ignore: transform, ignoreHeld: target.transform, restrictTo: player.TowerCollisionRoot);
        }

        private void ReturnArms()
        {
            target.ShowPrompt(null);
            target = null;
            arms.EndCaseSearch();
            stage = Stage.Returning;
        }

        private void Select(bool cargoSide, int slot) =>
            arms.InspectCaseSelection(cargoSide, slot, cargoSide ? (Vector2)transform.position : target.SlotWorld(slot));

        private void Close()
        {
            RestorePanel();
            arms.EndCaseSearch();
            stage = Stage.Withdrawing;
        }

        private void RestorePanel()
        {
            if (view == null) return;
            view.Dispose();
            view = null;
            Time.timeScale = previousTimeScale;
        }

        private void Finish()
        {
            if (target != null) target.ShowPrompt(null);
            target = null;
            pickupParent = null;
            placementContents = placementCargo = null;
            active = null;
            closedFrame = Time.frameCount;
            lid = 0f;
            stage = Stage.Idle;
        }

        private void Abort()
        {
            RestorePanel();
            if (target != null)
            {
                if (stage == Stage.Placing) Destroy(target.gameObject);
                else if (stage == Stage.Carrying)
                {
                    if (arms.CaseCarryReady && TryGetDropPosition(out var drop))
                        GroundCase(drop, target.transform.rotation, player.TowerCollisionRoot, player.TowerCollisionRoot != null);
                    else GroundCase(pickupPose.position, pickupPose.rotation, pickupParent, pickupScoped);
                }
                else target.SetLid(0f);
            }
            arms.CancelCaseSearch();
            Finish();
        }

        private void OnDisable()
        {
            SetNearby(null);
            if (stage != Stage.Idle) Abort();
        }
    }
}
