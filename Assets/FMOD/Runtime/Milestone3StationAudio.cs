using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using AnimalGame.World;
using UnityEngine;

namespace Capstone.Audio
{
    internal sealed class Milestone3StationAudio
    {
        private readonly Milestone3AudioVoices voices;
        private readonly Milestone3TowerSignalAudio broadcasts;
        private readonly bool hearSignal, hearLift, hearPlug;
        private RobotMover mover;
        private RobotArmController arm;
        private WeatherTower tower;
        private WeatherTowerPhase rideDirection;
        private Transform boardingFloor;
        private float liftHeight, previousLiftSpeed;
        private bool riding, motorRunning, braking, rejoined, plugSeated;

        internal Milestone3StationAudio(Milestone3AudioSettings settings, Milestone3AudioVoices voices)
        {
            this.voices = voices;
            if (settings.HasCue(Milestone3Cue.TowerSignalEmit)) broadcasts = new Milestone3TowerSignalAudio(voices);
            hearSignal = settings.HasCue(Milestone3Cue.TowerSignalReceive);
            hearLift = settings.HasLiftEvents;
            hearPlug = settings.HasCue(Milestone3Cue.StationPlugSeat);
        }

        internal void Bind(RobotMover player, RobotArmController arms)
        {
            if (!ReferenceEquals(mover, player))
            {
                broadcasts?.StopVoices();
                if (hearSignal && !ReferenceEquals(mover, null))
                    CommunicationsStation.SignalReceived -= OnSignalReceived;
                if (motorRunning) voices.Stop(braking ? Milestone3Cue.LiftRun : Milestone3Cue.LiftStart, true);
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
            if (receiver == mover && receiver != null && receiver.isActiveAndEnabled && station != null
                && station.gameObject.scene == receiver.gameObject.scene && Time.timeScale > 0f)
                voices.PlaySignalReceive();
        }

        internal void ObserveBroadcasts()
        {
            if (mover != null && mover.isActiveAndEnabled) broadcasts?.Tick(mover.gameObject.scene, Time.deltaTime);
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
                float distance = Mathf.Abs(height - liftHeight);
                if (distance > 0f)
                {
                    // The tower switches the rider's actual collision floor at mid-travel,
                    // when the platform starts slowing. A rebind can occur past that switch.
                    float speed = distance / Time.deltaTime;
                    if (rejoined && previousLiftSpeed == 0f)
                    {
                        // Two measured speeds distinguish rejoining an accelerating lift
                        // from its braking half without briefly playing the wrong motor.
                        previousLiftSpeed = speed;
                        liftHeight = height;
                        return;
                    }
                    bool slowing = mover.TowerCollisionRoot != boardingFloor
                        || (rejoined && previousLiftSpeed > 0f && speed < previousLiftSpeed - .001f);
                    if (!motorRunning || (!braking && slowing))
                    {
                        if (motorRunning) voices.Stop(Milestone3Cue.LiftStart);
                        braking = slowing;
                        voices.StartLiftMotor(braking, rejoined);
                    }
                    motorRunning = true;
                    previousLiftSpeed = speed;
                }
                liftHeight = height;
                return;
            }
            if (!riding) return;
            if (motorRunning) voices.Stop(braking ? Milestone3Cue.LiftRun : Milestone3Cue.LiftStart);
            if ((motorRunning || previousLiftSpeed > 0f) && tower != null && tower.isActiveAndEnabled && mover.isActiveAndEnabled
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
            rejoined = !playDeparture;
            braking = false;
            previousLiftSpeed = 0f;
            boardingFloor = mover.TowerCollisionRoot;
            tower = mover.TowerCollisionRoot.GetComponentInParent<WeatherTower>();
            if (tower == null) return;
            rideDirection = tower.Phase;
            liftHeight = tower.HeightAboveGroundMeters;
        }
    }
}
