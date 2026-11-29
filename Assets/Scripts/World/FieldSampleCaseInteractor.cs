using System.Collections.Generic;
using AnimalGame.MainUI.Inventory;
using AnimalGame.MapTest;
using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using UnityEngine;
using Hud = AnimalGame.MainUI.MainUI;

namespace AnimalGame.World
{
    [DefaultExecutionOrder(-70)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RobotMover), typeof(RobotArmController))]
    public sealed class FieldSampleCaseInteractor : MonoBehaviour
    {
        private enum Stage { Idle, Deploying, Opening, Inserting, Browsing, Withdrawing, Closing, Folding }
        private const float LidDuration = .24f, FoldDuration = .32f;
        private static FieldSampleCaseInteractor active;
        private static int closedFrame = -1;
        internal static bool BlocksGameplay => active != null || Time.frameCount == closedFrame;

        private RobotMover player;
        private RobotArmController arms;
        private FieldSampleCase nearby, target;
        private readonly List<WorldInteraction> matches = new();
        private FieldSampleCaseView view;
        private Stage stage;
        private float lid, fold, previousTimeScale;
        private bool wasHeld;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { active = null; closedFrame = -1; }

        private void Awake()
        {
            player = GetComponent<RobotMover>();
            arms = GetComponent<RobotArmController>();
        }

        private void OnEnable() => wasHeld = WorldStationInteraction.IsInteractHeld();

        private void Update() => Step(WorldStationInteraction.IsInteractHeld(),
            Input.GetKeyDown(KeyCode.Escape) || AdaptiveLegacyGamepadInput.WasEastFaceButtonPressedThisFrame(),
            Time.deltaTime);

        private void Step(bool interactHeld, bool cancelPressed, float dt)
        {
            bool pressed = interactHeld && !wasHeld;
            wasHeld = interactHeld;
            if (stage == Stage.Idle)
            {
                SetNearby(FindNearby());
                if (nearby != null && pressed && !Tutorial.TutorialContinueInput.BlocksWorldSouth(gameObject.scene)
                    && arms.TryBeginCaseSearch(nearby.ReachPoint(transform.position)))
                {
                    target = nearby;
                    SetNearby(null);
                    active = this;
                    stage = Stage.Deploying;
                }
                return;
            }

            if (target == null || !target.isActiveAndEnabled || Hud.Active == null || !Hud.Active.isActiveAndEnabled)
            {
                Abort();
                return;
            }
            if ((int)stage < (int)Stage.Withdrawing && !arms.CaseSearchActive)
            {
                Abort();
                return;
            }
            if (cancelPressed && (int)stage < (int)Stage.Withdrawing)
            {
                Close();
                return;
            }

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
                        view = new FieldSampleCaseView(Hud.Active, target.ItemAt, Take, Close);
                        previousTimeScale = Time.timeScale;
                        Time.timeScale = 0f;
                        stage = Stage.Browsing;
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
                    if (lid == 0f)
                    {
                        if (target.IsEmpty) stage = Stage.Folding;
                        else Finish();
                    }
                    break;
                case Stage.Folding:
                    fold = Mathf.MoveTowards(fold, 1f, dt / FoldDuration);
                    target.FoldInto(transform.position, fold);
                    if (fold >= 1f) Finish();
                    break;
            }
        }

        private FieldSampleCase FindNearby()
        {
            var bootstrap = HeightMapPlayerSceneBootstrap.inst;
            var map = bootstrap != null ? bootstrap.map : null;
            var circle = InteractionShape.Circle(InteractionShape.ToQuery(transform.position, map),
                player.BodyRadiusInQuery(map) * 3f);
            if (!WorldInteractionQuery.Query(circle, WorldInteractionKind.SampleCase, map, gameObject.scene, matches,
                    restrictTo: player.TowerCollisionRoot) || !WorldStationInteraction.CanUsePlayerInput(player))
                return null;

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
            if (nearby != null) nearby.ShowPrompt(false);
            nearby = next;
            if (nearby != null) nearby.ShowPrompt(true);
        }

        private bool Take(int slot)
        {
            if (stage != Stage.Browsing || !target.Take(slot, Hud.Active.Inventory)) return false;
            if (target.IsEmpty) Close();
            return true;
        }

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
            if (target != null)
            {
                target.SetLid(0f);
                if (target.IsEmpty) Destroy(target.gameObject);
            }
            target = null;
            active = null;
            closedFrame = Time.frameCount;
            lid = fold = 0f;
            stage = Stage.Idle;
        }

        private void Abort()
        {
            RestorePanel();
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
