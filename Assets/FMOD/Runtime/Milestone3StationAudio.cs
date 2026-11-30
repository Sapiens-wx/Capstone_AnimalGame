using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using AnimalGame.World;
using UnityEngine;

namespace Capstone.Audio
{
    internal sealed class Milestone3StationAudio
    {
        private readonly Milestone3AudioVoices voices;
        private readonly bool hearSignal, hearLift, hearPlug;
        private RobotMover mover;
        private RobotArmController arm;
        private WeatherTower tower;
        private WeatherTowerPhase rideDirection;
        private float liftHeight;
        private bool riding, motorRunning, startPending, plugSeated;

        internal Milestone3StationAudio(Milestone3AudioSettings settings, Milestone3AudioVoices voices)
        {
            this.voices = voices;
            hearSignal = settings.HasCue(Milestone3Cue.TowerSignalReceive);
            hearLift = settings.HasLiftEvents;
            hearPlug = settings.HasCue(Milestone3Cue.StationPlugSeat);
        }

        internal void Bind(RobotMover player, RobotArmController arms)
        {
            if (!ReferenceEquals(mover, player))
            {
                if (hearSignal && !ReferenceEquals(mover, null))
                    CommunicationsStation.SignalReceived -= OnSignalReceived;
                if (motorRunning) voices.Stop(Milestone3Cue.LiftRun, true);
                motorRunning = riding = false;
                tower = null;
                mover = player;
                if (mover != null)
                {
                    if (hearSignal) CommunicationsStation.SignalReceived += OnSignalReceived;
                    if (hearLift && mover.MovementMode == RobotMovementMode.TowerLift)
                        BeginRide(false); // Rebinding mid-trip must not replay departure.
                }
            }
            if (!ReferenceEquals(arm, arms))
            {
                arm = arms;
                plugSeated = hearPlug && arm != null && arm.StationPlugSeated;
            }
        }

        private void OnSignalReceived(CommunicationsStation station, RobotMover receiver)
        {
            if (receiver == mover && Time.timeScale > 0f) voices.Play(Milestone3Cue.TowerSignalReceive);
        }

        internal void ObservePlug()
        {
            if (!hearPlug) return;
            bool seated = arm != null && arm.isActiveAndEnabled && arm.StationPlugSeated;
            if (seated && !plugSeated) voices.Play(Milestone3Cue.StationPlugSeat);
            plugSeated = seated;
        }

        internal void ObserveLift()
        {
            if (!hearLift || mover == null) return;
            if (mover.MovementMode == RobotMovementMode.TowerLift && mover.isActiveAndEnabled)
            {
                if (!riding) BeginRide(true);
                if (tower == null || !tower.isActiveAndEnabled) return;
                float height = tower.HeightAboveGroundMeters;
                if (!motorRunning && height != liftHeight)
                {
                    // A boarded lift can wait for doors before it actually moves.
                    if (startPending) voices.Play(Milestone3Cue.LiftStart);
                    voices.SetLoop(Milestone3Cue.LiftRun, true);
                    motorRunning = true;
                }
                liftHeight = height;
                return;
            }
            if (!riding) return;
            if (motorRunning) voices.Stop(Milestone3Cue.LiftRun);
            if (tower != null && tower.isActiveAndEnabled && mover.isActiveAndEnabled
                && tower.Player == mover && !mover.IgnoreCollisionAndTerrain && mover.MovementMode == RobotMovementMode.Driven)
            {
                bool arrived = rideDirection == WeatherTowerPhase.Ascending
                    ? tower.Phase == WeatherTowerPhase.Outdoor
                    : tower.Phase == WeatherTowerPhase.Ground || tower.Phase == WeatherTowerPhase.Exterior;
                if (arrived) voices.Play(Milestone3Cue.LiftArrive);
            }
            tower = null;
            riding = motorRunning = false;
        }

        private void BeginRide(bool playDeparture)
        {
            riding = true;
            startPending = playDeparture;
            tower = mover.TowerCollisionRoot.GetComponentInParent<WeatherTower>();
            if (tower == null) return;
            rideDirection = tower.Phase;
            liftHeight = tower.HeightAboveGroundMeters;
        }
    }
}
