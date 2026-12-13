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
            Carrying, Retrieving, Placing, Stowing, Returning }
        private const float LidDuration = .24f;
        [SerializeField] private FieldSampleCase casePrefab;
        private static FieldSampleCaseInteractor active;
        private static int closedFrame = -1;
        internal static bool BlocksGameplay => active != null || Time.frameCount == closedFrame;
        internal static bool BlocksDriving => BlocksGameplay && (active == null || !active.CanDrive);
        private bool CanDrive => (stage == Stage.Carrying || stage == Stage.Placing) && arms.CaseCarryReady;

        private RobotMover player;
        private RobotArmController arms;
        private RobotMarkerView marker;
        private FieldSampleCase nearby, target;
        private readonly List<WorldInteraction> matches = new();
        private FieldSampleCaseView view;
        private Stage stage;
        private float lid, previousTimeScale;
        private bool wasHeld, nearbyShowsCarry;
        private float nearbyTime;
        private bool showingStow;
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
            marker = GetComponent<RobotMarkerView>();
        }

        private static bool ConfirmHeld() => WorldStationInteraction.IsInteractHeld() || Input.GetKey(KeyCode.Space);
        private static bool ConfirmPressed() => AdaptiveLegacyGamepadInput.WasSouthFaceButtonPressedThisFrame()
            || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
        private void OnEnable() => wasHeld = ConfirmHeld();

        private void Update() => Step(ConfirmHeld(), Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.B)
            || AdaptiveLegacyGamepadInput.WasEastFaceButtonPressedThisFrame(), Time.deltaTime);

        private void Step(bool interactHeld, bool cancelPressed, float dt)
        {
            bool pressed = !wasHeld && (interactHeld || ConfirmPressed());
            bool released = !interactHeld && wasHeld;
            wasHeld = interactHeld;
            if (stage == Stage.Idle)
            {
                SetNearby(FindNearby(), dt);
                if (nearby == null || !pressed || cancelPressed || Tutorial.TutorialContinueInput.BlocksWorldSouth(gameObject.scene)) return;
                Vector2 point = nearby.ReachPoint(transform.position);
                // Only a press begun with both arms fully out can become a whole-case pickup.
                bool choose = nearbyShowsCarry && interactHeld;
                bool started = choose ? arms.TryApproachGroundCase(point, nearby.transform.position)
                    : arms.TryBeginCaseSearch(point);
                if (!started) return;
                target = nearby;
                SetNearby(null);
                active = this;
                stage = choose ? Stage.Choosing : Stage.Deploying;
                return;
            }

            if (Hud.Active == null || !Hud.Active.isActiveAndEnabled || !player.isActiveAndEnabled)
            { Abort(); return; }
            if (stage == Stage.Returning)
            {
                if (!arms.CaseSearchActive && !marker.CaseStowLatchPending) Finish();
                return;
            }
            if (stage == Stage.Retrieving)
            {
                if (!arms.CaseCarryActive || placementCargo.CaseAt(placementSlot) != placementContents) { Abort(); return; }
                if (!arms.CaseCarryGripped)
                {
                    if (cancelPressed) ReturnArms(retractArms: true);
                    return;
                }
                CreatePlacementCase();
                stage = Stage.Placing;
            }
            if (target == null || !target.isActiveAndEnabled) { Abort(); return; }
            if (stage == Stage.Choosing)
            {
                Vector2 point = target.ReachPoint(transform.position);
                if (cancelPressed || !arms.TrackApproachedCase(point, target.transform.position, dt)) { ReturnArms(); return; }
                if (arms.CasePickupReached)
                {
                    arms.GripApproachedCase();
                    pickupPose = new Pose(target.transform.position, target.transform.rotation);
                    pickupParent = target.transform.parent;
                    pickupScoped = target.Body.RequiresQueryScope;
                    target.SetCarrier(arms);
                    target.Body.SetParent(null);
                    stage = Stage.Carrying;
                    target.NotifyInteracted();
                }
                else if (!interactHeld)
                {
                    OpenApproachedCase(point);
                    return;
                }
                else return;
            }
            if (stage == Stage.Carrying || stage == Stage.Placing || stage == Stage.Stowing)
            {
                if (!arms.CaseCarryActive) { Abort(); return; }
                if (stage == Stage.Stowing)
                {
                    if (arms.CaseStowAtDock) CompleteStow();
                }
                else if (stage == Stage.Placing)
                {
                    if (cancelPressed) BeginStow();
                    else if (arms.CaseCarryReady)
                    {
                        if (!target.PromptVisible) target.ShowPrompt("PLACE", "B", "CANCEL", ownsInput: true);
                        if (pressed) TrySetDown();
                    }
                }
                else if (released || cancelPressed)
                {
                    if (released && arms.CaseCarryAtInlet) BeginStow();
                    else TrySetDown(retractArms: cancelPressed);
                }
                else if (interactHeld && arms.CaseCarryReady)
                {
                    bool stow = arms.CaseCarryAtInlet;
                    if (pressed || !target.PromptVisible || showingStow != stow)
                    {
                        showingStow = stow;
                        target.ShowPrompt(stow ? "RELEASE TO STOW" : "RELEASE TO PLACE",
                            stow ? null : "L", stow ? null : "MOVE TO INLET TO STOW", ownsInput: true);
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
                        target.NotifyInteracted();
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

        private void OpenApproachedCase(Vector2 point)
        {
            arms.OpenApproachedCase(point);
            stage = Stage.Deploying;
        }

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

        private void SetNearby(FieldSampleCase next, float dt = 0f)
        {
            bool showCarry = next != null && arms.CanCarryGroundCase;
            if (nearby == next && nearbyShowsCarry == showCarry)
            {
                if (nearby == null || showCarry) return;
                float before = nearbyTime;
                nearbyTime += dt;
                if (before < Hud.HintDelay && nearbyTime >= Hud.HintDelay)
                    nearby.ShowPrompt("OPEN", "L3", "EXTEND ARMS TO CARRY");
                else if (before < Hud.HintDelay + Hud.HintDuration && nearbyTime >= Hud.HintDelay + Hud.HintDuration)
                    nearby.ShowPrompt("OPEN");
                return;
            }
            if (nearby != null && nearby != next) nearby.ShowPrompt(null);
            nearbyTime = 0f;
            nearby = next;
            nearbyShowsCarry = showCarry;
            if (nearby != null)
                nearby.ShowPrompt(showCarry ? "TAP TO OPEN" : "OPEN", showCarry ? "A" : null, showCarry ? "HOLD TO CARRY" : null);
        }

        public bool TryPlaceFromCargo(InventoryStore cargo, int slot)
        {
            if (stage != Stage.Idle || active != null || !isActiveAndEnabled || player.IsMovementLocked
                || arms.StationPlugActive || (uint)slot >= cargo.Capacity || cargo.CaseAt(slot) == null
                || !arms.TryBeginCaseRetrieval(casePrefab.ForwardExtent(marker.MarkerVisualRoot, transform.rotation))) return false;
            placementCargo = cargo;
            placementSlot = slot;
            placementContents = cargo.CaseAt(slot);
            SetNearby(null);
            active = this;
            stage = Stage.Retrieving;
            return true;
        }

        private void CreatePlacementCase()
        {
            Vector2 point = arms.CaseCarryCenterWorld;
            target = Instantiate(casePrefab, new Vector3(point.x, point.y, transform.position.z), transform.rotation);
            SceneManager.MoveGameObjectToScene(target.gameObject, gameObject.scene);
            target.BindContents(placementContents);
            target.SetCarrier(arms);
        }

        private void BeginStow()
        {
            if (placementCargo == null && System.Array.IndexOf(Hud.Active.Inventory.Items, null) < 0)
            {
                target.ShowPrompt("CARGO FULL", ownsInput: true, showKey: false);
                return;
            }
            target.ShowPrompt(null);
            arms.BeginCaseStow(target.ForwardExtent(marker.MarkerVisualRoot, target.transform.rotation));
            stage = Stage.Stowing;
        }

        private void CompleteStow()
        {
            // USE keeps ownership in the original slot until the player actually places the box.
            if (placementCargo == null && !Hud.Active.Inventory.TryAddCase(target.Definition, target.Contents))
            {
                arms.BringCaseBackOut();
                stage = Stage.Carrying;
                target.ShowPrompt("CARGO FULL", ownsInput: true, showKey: false);
                return;
            }
            marker.ArmCaseStowLatchFeedback();
            Destroy(target.gameObject);
            ReturnArms();
        }

        private void TrySetDown(bool retractArms = false)
        {
            if (!CanSetDownHere())
            {
                if (stage == Stage.Placing) target.ShowPrompt("PLACE ON CLEAR GROUND", "B", "CANCEL", ownsInput: true);
                else target.ShowPrompt("MOVE TO CLEAR GROUND", ownsInput: true, showKey: false);
                return;
            }
            if (stage == Stage.Placing)
            {
                if (placementCargo.CaseAt(placementSlot) != placementContents) { Abort(); return; }
                placementCargo.RemoveCase(placementSlot);
            }
            GroundCase(target.transform.position, target.transform.rotation, player.TowerCollisionRoot, player.TowerCollisionRoot != null);
            ReturnArms(retractArms);
        }

        private void GroundCase(Vector3 position, Quaternion rotation, Transform parent, bool scoped)
        {
            target.Body.SetParent(parent);
            target.Body.RequiresQueryScope = scoped;
            target.Body.SetWorldPositionAndRotation(position, rotation);
            target.SetCarrier(null);
            target.GetComponent<HeightMapPlacedObject>().CaptureCurrentTransform();
        }

        private bool CanSetDownHere()
        {
            var map = Map;
            var box = target.Body.GetShape(map);
            if (WorldInteractionQuery.Penetration(box, player.GetCollisionShape(map)) > .00001f) return false;
            if (map != null && map.HasGeneratedMap)
            {
                Vector2 units = InteractionShape.WorldUnitsPerQueryUnit(map);
                for (int i = 0; i < 4; i++)
                {
                    Vector2 corner = (Vector2)map.WorldBounds.min + box.Vertex(i) * units;
                    if (!map.TrySampleWorldPosition(corner, out _, out _)) return false;
                }
            }
            return !WorldInteractionQuery.Query(box, InteractionPushPlan.Solids, map, gameObject.scene,
                ignore: transform, ignoreHeld: target.transform, restrictTo: player.TowerCollisionRoot);
        }

        private void ReturnArms(bool retractArms = false)
        {
            if (target != null) target.ShowPrompt(null);
            target = null;
            arms.EndCaseSearch(retractArms);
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
            marker.CancelCaseStowLatchFeedback();
            RestorePanel();
            if (target != null)
            {
                if (placementCargo != null) Destroy(target.gameObject);
                else if (stage == Stage.Carrying || stage == Stage.Stowing)
                {
                    if (arms.CaseCarryGripped && CanSetDownHere())
                        GroundCase(target.transform.position, target.transform.rotation, player.TowerCollisionRoot, player.TowerCollisionRoot != null);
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
