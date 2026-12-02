using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using AnimalGame.World;
using UnityEngine;
using UnityEngine.UIElements;

namespace Capstone.Audio
{
    internal sealed class Milestone3StationAudio
    {
        private readonly Milestone3AudioVoices voices;
        private readonly Milestone3TowerSignalAudio broadcasts;
        private readonly bool hearSignal, hearLift, hearPlug, hearPopup;
        private RobotMover mover;
        private RobotArmController arm;
        private WeatherTower tower;
        private WeatherTowerPhase rideDirection;
        private Transform boardingFloor;
        private float liftHeight, previousLiftSpeed;
        private bool riding, motorRunning, braking, rejoined, plugContactPlayed;
        private static readonly int SocketPlane = Shader.PropertyToID("_SocketPlane");
        private SpriteRenderer leftHand, rightHand, plugHand;
        private MaterialPropertyBlock plugProperties;
        private Vector4 socketPlane;
        private Vector2 localPlugTip;
        private VisualElement pendingPopupFrame;

        internal Milestone3StationAudio(Milestone3AudioSettings settings, Milestone3AudioVoices voices)
        {
            this.voices = voices;
            if (settings.HasCue(Milestone3Cue.TowerSignalEmit)) broadcasts = new Milestone3TowerSignalAudio(voices);
            hearSignal = settings.HasCue(Milestone3Cue.TowerSignalReceive);
            hearLift = settings.HasLiftEvents;
            hearPlug = settings.HasCue(Milestone3Cue.StationPlugSeat);
            hearPopup = settings.HasCue(Milestone3Cue.StationPopupStart);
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
                leftHand = rightHand = plugHand = null;
                plugContactPlayed = hearPlug && arm != null && arm.StationPlugActive && PlugHasEnteredPort();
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
            if (arm == null || !arm.isActiveAndEnabled || !arm.StationPlugActive)
            {
                plugHand = null;
                plugContactPlayed = false;
                return;
            }
            if (!plugContactPlayed && PlugHasEnteredPort())
            {
                plugContactPlayed = true;
                voices.Play(Milestone3Cue.StationPlugSeat);
            }
        }

        internal void WatchSeatedPlugPopup()
        {
            if (!hearPopup || arm == null || !arm.StationPlugSeated) return;
            // All four plugged-in screens create this visual. The lift and directly opened
            // screens do not. The refit terminal marks its live document DontSave, so include
            // hidden documents and restrict the one-time lookup to this player's active scene UI.
            foreach (var document in Resources.FindObjectsOfTypeAll<UIDocument>())
            {
                if (document.gameObject.scene != arm.gameObject.scene || !document.isActiveAndEnabled) continue;
                pendingPopupFrame = document.rootVisualElement?.Q("facility-window-frame");
                if (pendingPopupFrame != null) return;
            }
        }

        internal void ObservePopupExpansion()
        {
            if (pendingPopupFrame == null) return;
            if (pendingPopupFrame.panel != null)
            {
                // FacilityWindowTransition sets this inline on the first frame of expansion,
                // after the socket's loading indicator finishes.
                if (pendingPopupFrame.style.display != DisplayStyle.Flex) return;
                voices.Play(Milestone3Cue.StationPopupStart);
            }
            pendingPopupFrame = null;
        }

        internal void ForgetPopup() => pendingPopupFrame = null;

        private bool PlugHasEnteredPort()
        {
            if (plugHand == null)
            {
                // An active plug guarantees that the arm has built its two visual hands.
                if (leftHand == null)
                {
                    Transform frame = arm.GetComponent<RobotMarkerView>().MarkerVisualRoot;
                    leftHand = frame.Find("Left Mechanical Arm/Mechanical Hand").GetComponent<SpriteRenderer>();
                    rightHand = frame.Find("Right Mechanical Arm/Mechanical Hand").GetComponent<SpriteRenderer>();
                }
                if (leftHand.sharedMaterial.HasProperty(SocketPlane)) plugHand = leftHand;
                else if (rightHand.sharedMaterial.HasProperty(SocketPlane)) plugHand = rightHand;
                else return false; // The insertion-axis alignment has not finished.

                // The animation clips this sprite against the socket mouth as its tip enters.
                plugProperties ??= new MaterialPropertyBlock();
                plugHand.GetPropertyBlock(plugProperties);
                socketPlane = plugProperties.GetVector(SocketPlane);
                Sprite sprite = plugHand.sprite;
                Vector2 tipPixel = new Vector2(sprite.rect.width * .5f, sprite.rect.height - 1.5f);
                localPlugTip = (tipPixel - sprite.pivot) / sprite.pixelsPerUnit;
            }
            Vector3 tip = plugHand.transform.TransformPoint(localPlugTip);
            return (tip.x - socketPlane.x) * socketPlane.z + (tip.y - socketPlane.y) * socketPlane.w >= 0f;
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
                        if (motorRunning) voices.FadeLiftMotor(Milestone3Cue.LiftStart, .16f);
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
            if (motorRunning) voices.FadeLiftMotor(braking ? Milestone3Cue.LiftRun : Milestone3Cue.LiftStart, .10f);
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
