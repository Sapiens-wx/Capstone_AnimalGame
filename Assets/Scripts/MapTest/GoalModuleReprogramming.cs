using System;
using System.IO;
using System.Linq;
using AnimalGame.Demos.CheckpointRefit;
using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.World;
using UnityEngine;
using GameHud = AnimalGame.MainUI.MainUI;

namespace AnimalGame.MapTest
{
    [DefaultExecutionOrder(220)]
    [DisallowMultipleComponent]
    internal sealed class GoalModuleReprogramming : MonoBehaviour
    {
        private enum Phase { LeavingStation, OpeningPanel, Connecting, SignalLead, Rewriting, Retracting, ClosingPanel }

        private const string EarthNotebookEntry = "?EARTH?";
        private const string ElynNotebookEntry = "?ELYN?";
        // The marked line is transverse to the WX-04 roof corridor, in tower-local coordinates.
        private static readonly Rect ElynRoofTrigger = Rect.MinMaxRect(10f, -5.6f, 10.9f, -.35f);
        private const float SignalLeadSeconds = .45f;
        private const float ResultHoldSeconds = .7f;
        private static GoalModuleReprogramming active;
        private RobotMover robot;
        private RobotArmController arms;
        private GameHud hud;
        private RobotCameraShake cameraShake;
        private WeatherTower firstTower;
        private StationLogConsole firstTowerLogs;
        private string appendedEntry;
        private Phase phase;
        private float elapsed;

        internal static bool IsPlaying => active != null;
        internal static bool IsClosingNotebook => active != null && active.phase == Phase.ClosingPanel;
        internal static bool LocksMovement(RobotMover player) => active != null && active.robot == player;

        internal void Bind(WeatherTower tower, CheckpointRefitTerminal fallbackStation, RobotMover player,
            RobotArmController armController, GameHud gameHud, RobotCameraShake shake)
        {
            robot = player;
            arms = armController;
            hud = gameHud;
            cameraShake = shake;
            firstTower = tower;
            firstTowerLogs = tower.GetComponentInChildren<StationLogConsole>(true);
            tower.GetComponentInChildren<CheckpointRefitTerminal>(true).ConfigureGoalReprogramming(BeginAfterRepair);
            fallbackStation.ConfigureGoalReprogramming(BeginAfterRepair);
            StationLogUI.Closed += OnStationLogsClosed;
        }

        private void BeginAfterRepair() => Begin(null);

        private void OnStationLogsClosed(StationLogConsole station)
        {
            if (station == firstTowerLogs) TryAppendEarthEntry();
        }

        private bool TryAppendEarthEntry() => SaveSystem.HasReadAnyStationLog(firstTowerLogs.StationId)
            && TryAppendNotebookEntry(EarthNotebookEntry);

        internal bool TryAppendNotebookEntry(string entry)
        {
            if (string.IsNullOrWhiteSpace(entry)) throw new ArgumentException("A notebook entry needs text.", nameof(entry));
            if (IsPlaying || !SaveSystem.HasReprogrammedGoalModule || SaveSystem.NotebookEntries.Contains(entry))
                return false;
            Begin(entry);
            return true;
        }

        private void Begin(string entry)
        {
            active = this;
            appendedEntry = entry;
            phase = Phase.LeavingStation;
            elapsed = 0f;
            enabled = true;
        }

        private void LateUpdate()
        {
            float deltaTime = Time.deltaTime;
            if (deltaTime <= 0f) return;

            if (active != this)
            {
                TryAppendElynAtRoofLine();
                return;
            }

            switch (phase)
            {
                case Phase.LeavingStation:
                    if (arms.StationPlugActive || GameHud.WorldPanelOpen) return;
                    hud.BeginGoalModuleReprogramming(appendedEntry);
                    phase = Phase.OpeningPanel;
                    break;
                case Phase.OpeningPanel:
                    if (!hud.GoalModuleReprogrammingPanelOpen) return;
                    arms.BeginGoalReprogrammingPlug();
                    phase = Phase.Connecting;
                    break;
                case Phase.Connecting:
                    if (!arms.GoalReprogrammingPlugSeated) return;
                    cameraShake.PlayGoalPlugImpact(arms.GoalReprogrammingPlugImpactDirection);
                    phase = Phase.SignalLead;
                    break;
                case Phase.SignalLead:
                    elapsed += deltaTime;
                    if (elapsed < SignalLeadSeconds) return;
                    elapsed = 0f;
                    phase = Phase.Rewriting;
                    break;
                case Phase.Rewriting:
                    if (!hud.AdvanceGoalModuleRewrite(deltaTime)) return;
                    elapsed += deltaTime;
                    if (elapsed < ResultHoldSeconds) return;
                    arms.RetractGoalReprogrammingPlug();
                    phase = Phase.Retracting;
                    break;
                case Phase.Retracting:
                    if (!arms.GoalReprogrammingPlugActive) FinishWriting();
                    break;
                case Phase.ClosingPanel:
                    if (!hud.GoalModuleReprogrammingPanelClosed) return;
                    active = null;
                    // Logs read before the first repair can add their note once the current panel has closed.
                    if (appendedEntry == null) TryAppendEarthEntry();
                    break;
            }
        }

        private void FinishWriting()
        {
            try
            {
                if (appendedEntry == null) SaveSystem.CompleteGoalModuleReprogramming();
                else SaveSystem.AppendNotebookEntry(appendedEntry);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Debug.LogException(error, this);
                enabled = false;
                return;
            }

            hud.EndGoalModuleReprogramming();
            phase = Phase.ClosingPanel;
        }

        private void TryAppendElynAtRoofLine()
        {
            if (firstTower.Phase != WeatherTowerPhase.Outdoor || firstTower.Player != robot
                || !SaveSystem.HasReadElynConversation) return;

            Vector2 roofPosition = firstTower.transform.InverseTransformPoint(robot.MapPosition);
            if (ElynRoofTrigger.Contains(roofPosition) && !arms.StationPlugActive
                && WorldStationInteraction.CanUsePlayerInput(robot))
                TryAppendNotebookEntry(ElynNotebookEntry);
        }

        private void OnDestroy() => StationLogUI.Closed -= OnStationLogsClosed;

        private void OnDisable()
        {
            if (active != this) return;
            active = null;
            if (arms != null) arms.CancelGoalReprogrammingPlug();
            if (phase != Phase.LeavingStation && hud != null) hud.CancelGoalModuleReprogramming();
        }
    }
}
