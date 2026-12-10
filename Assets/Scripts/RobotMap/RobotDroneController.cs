using System.Collections.Generic;
using AnimalGame.AnimalDebug;
using AnimalGame.MapTest;
using AnimalGame.Save;
using AnimalGame.Tutorial;
using AnimalGame.World;
using UnityEngine;
using UnityEngine.SceneManagement;
using GameHud = AnimalGame.MainUI.MainUI;

namespace AnimalGame.RobotMap
{
    public enum RobotExpansionModule : byte { None, Drone }

    public sealed partial class RobotMover
    {
        public RobotExpansionModule EquippedExpansionModule =>
            SaveSystem.Current?.equippedExpansionModule ?? GameSave.InitialExpansionModule;

        public void EquipExpansionModule(RobotExpansionModule module)
        {
            if (module != EquippedExpansionModule) SaveSystem.SetEquippedExpansionModule(module);
        }
    }

    [DefaultExecutionOrder(-30)]
    internal sealed class RobotDroneController : MonoBehaviour
    {
        public const float FlightRadiusMeters = 120f;
        private const float LinkLimitToleranceMeters = .01f;
        internal const float MinimumFlightHeight = 6f;
        internal const float MaximumFlightHeight = 45f;
        internal const float MaximumZoom = 2.25f;

        private const float LiftSpeed = 6f;
        private const float LaunchSeconds = .35f;
        private const float ConnectSeconds = .85f;
        private const float ReturnHoldSeconds = .75f;
        private const float CloseViewSeconds = .25f;
        private const float RevealViewSeconds = .35f;
        private const float DockSeconds = .55f;
        private const float DockStandOffMeters = 4f;
        private const float DockArrivalMeters = .15f;
        private const float ReplanSeconds = .6f;
        private const float ArtworkSizeMultiplier = 1.2f;
        private const float MaxStrafeTiltDegrees = 16f;
        private const float StrafeTiltDegreesPerSecond = 100f;

        private enum Phase
        {
            Stowed, OpeningHatches, Launching, Connecting, ClosingView, RevealingView, Flying,
            Returning, OpeningDock, Docking, ClosingHatches
        }

        internal static bool CapturesPlayerInput => HeightMapPlayerSceneBootstrap.inst?.Drone?.OwnsInput == true;
        internal bool HasDroneView => droneView;
        internal bool CanScan => phase == Phase.Flying && returnHold <= 0f;
        internal Vector2 Position => aircraft.position;
        internal Vector2 Forward => aircraft.up;
        internal Transform ScanOrigin => droneView ? aircraft : null;
        internal float RelativeHeight => elevation - bodyElevation;
        private bool OwnsInput => phase is >= Phase.OpeningHatches and <= Phase.Flying;

        private HeightMapPlayerSceneBootstrap scene;
        private RobotMover mover;
        private RobotMarkerView marker;
        private GameHud hud;
        private MapTestSceneController map;
        private DroneFlightPath flightPath;
        private Transform aircraft;
        private SpriteRenderer artwork;
        private float artworkScale;
        private float hatchScale;
        private float flightVisualTime;
        private float strafeTilt;
        private Phase phase;
        private float phaseTime;
        private bool droneView;
        private bool returnButtonArmed;
        private float returnHold;
        private float bodyElevation;
        private float elevation;
        private Vector2 positionMeters;
        private float yaw;
        private Vector2 planarVelocity;
        private float liftVelocity;
        private float zoom = 1f;
        private float zoomVelocity;
        private Vector2 launchOffset;
        private float dockStartYaw;
        private readonly List<Vector2> returnRoute = new();
        private Vector2 routeApproach;
        private float routeRetry;
        private float returnSpeed;

        internal void Initialize(HeightMapPlayerSceneBootstrap level, RobotMarkerView markerView)
        {
            scene = level;
            map = level.map;
            mover = level.robot;
            marker = markerView;
            hud = level.mainUiObject.GetComponent<GameHud>();
            flightPath = new DroneFlightPath(map, mover);
            level.cameraShake.DronePresentation = this;
        }

        private void Update()
        {
            if (scene == null) return;
            float dt = Time.deltaTime;
            if (phase == Phase.Stowed)
            {
                if ((Input.GetKeyDown(KeyCode.X) || AdaptiveLegacyGamepadInput.WasWestFaceButtonPressedThisFrame())
                    && CanLaunch && ReadBodyPosition(out Vector2 origin, out bodyElevation))
                    BeginLaunch(origin);
                return;
            }

            if (mover.EquippedExpansionModule != RobotExpansionModule.Drone)
            {
                StowImmediately();
                return;
            }
            if (dt <= 0f || GameHud.GameplayModalOpen)
            {
                returnButtonArmed = false;
                returnHold = 0f;
                Present();
                return;
            }
            if (!ReadBodyPosition(out Vector2 home, out bodyElevation)) return;

            // Relocation outside the local flight area is a new deployment context.
            if (phase >= Phase.Connecting && (home - positionMeters).sqrMagnitude > 4f * FlightRadiusMeters * FlightRadiusMeters)
            {
                StowImmediately();
                return;
            }

            if (OwnsInput && (mover.IsMovementLocked || scene.balance.IsTippedOver))
            {
                if (!droneView && phase != Phase.RevealingView) { StowImmediately(); return; }
                if (phase == Phase.Flying) SetPhase(Phase.ClosingView);
            }

            phaseTime += dt;
            flightVisualTime += dt;
            float lateralSpeed = 0f;
            switch (phase)
            {
                case Phase.OpeningHatches:
                    if (!CanUseHatch) { StowImmediately(); return; }
                    if (marker.AreBodyHatchesOpen)
                    {
                        artwork.enabled = true;
                        SetPhase(Phase.Launching);
                    }
                    break;

                case Phase.Launching:
                    AnimateLaunch(home);
                    break;

                case Phase.Connecting:
                    if (phaseTime - dt >= ConnectSeconds) SetPhase(Phase.ClosingView);
                    break;

                case Phase.ClosingView:
                    if (phaseTime >= CloseViewSeconds)
                    {
                        SetDroneView(!droneView);
                        SetPhase(Phase.RevealingView);
                    }
                    break;

                case Phase.RevealingView:
                    if (phaseTime >= RevealViewSeconds)
                    {
                        SetPhase(droneView ? Phase.Flying : Phase.Returning);
                        returnButtonArmed = false;
                    }
                    break;

                case Phase.Flying:
                    lateralSpeed = Fly(home, Mathf.Min(dt, .05f));
                    UpdateReturnHold(dt);
                    break;

                case Phase.Returning:
                    StepReturn(home, Mathf.Min(dt, .05f));
                    break;

                case Phase.OpeningDock:
                case Phase.Docking:
                    StepDock(home, Mathf.Min(dt, .05f));
                    break;

                case Phase.ClosingHatches:
                    if (marker.AreBodyHatchesClosed || phaseTime >= .3f) StowImmediately();
                    break;
            }

            if (phase != Phase.Stowed)
            {
                float tiltFraction = Mathf.InverseLerp(0f, mover.TrackForwardSpeed, Mathf.Abs(lateralSpeed));
                float targetTilt = -Mathf.Sign(lateralSpeed) * MaxStrafeTiltDegrees * tiltFraction;
                strafeTilt = Mathf.MoveTowards(strafeTilt, targetTilt, StrafeTiltDegreesPerSecond * dt);
                RenderFlightPose();
                if (droneView) UpdateZoom(dt);
                float warningRadius = FlightRadiusMeters - LinkLimitToleranceMeters;
                Present(phase == Phase.Flying && (positionMeters - home).sqrMagnitude >= warningRadius * warningRadius);
            }
        }

        internal bool CanLaunch => phase == Phase.Stowed && isActiveAndEnabled && Time.deltaTime > 0f
            && OpeningWildlifeTutorial.IsCompleteOrNotRequired(scene.gameObject.scene)
            && mover.EquippedExpansionModule == RobotExpansionModule.Drone && !mover.IgnoreCollisionAndTerrain
            && !GameHud.BlocksGameplay && !hud.HasViewDisplacement && !DebugUI.BlocksOtherPanels
            && !TutorialTipOverLesson.BlocksGameplayForReading(gameObject)
            && !scene.photoMode.IsActive && !scene.photoMode.IsInputLocked
            && !scene.photoResultUi.IsResultVisible && CanUseHatch
            && !GoalModuleReprogramming.LocksMovement(mover) && !FieldSampleCaseInteractor.BlocksDriving;

        private bool CanUseHatch => !mover.IsMovementLocked && !scene.heightMotion.IsAirborne
            && !scene.balance.IsTippedOver && !scene.armController.IsArmModeActive && scene.armController.HeldObject == null
            && !scene.armController.StationPlugActive && !scene.armController.CaseSearchActive
            && (!mover.HasTowerSupport || mover.SupportingWeatherTower.Phase == WeatherTowerPhase.Outdoor);

        private bool ReadBodyPosition(out Vector2 home, out float altitude)
        {
            if (!map.TrySampleWorldPosition(mover.MapPosition, out home, out altitude)) return false;
            altitude = mover.TowerSupportHeightMeters ?? altitude;
            return true;
        }

        private void BeginLaunch(Vector2 home)
        {
            if (aircraft == null)
            {
                var aircraftObject = new GameObject("Recon Drone");
                SceneManager.MoveGameObjectToScene(aircraftObject, gameObject.scene);
                aircraft = aircraftObject.transform;
                var artworkObject = new GameObject("Recon Drone Artwork", typeof(SpriteRenderer));
                artworkObject.transform.SetParent(aircraft, false);
                artwork = artworkObject.GetComponent<SpriteRenderer>();
                artwork.sprite = marker.DroneArtwork;
                artwork.sharedMaterial = marker.ForegroundSpriteMaterial;
                // The aircraft flies above the world sprites, including the opaque canopy backdrops.
                artwork.sortingOrder = short.MaxValue;
                artworkScale = marker.VisualBodyDiameter * (.85f * ArtworkSizeMultiplier) / artwork.sprite.bounds.size.x;
            }
            Vector2 world = mover.MapPosition + mover.Forward * (marker.VisualBodyDiameter * 1.25f);
            launchOffset = InteractionShape.ToQuery(world, map) - home;
            if (!flightPath.TryGetClearElevation(home, home + launchOffset, bodyElevation + MinimumFlightHeight, out _))
                launchOffset = Vector2.zero;
            positionMeters = home;
            elevation = bodyElevation;
            yaw = mover.transform.eulerAngles.z;
            planarVelocity = Vector2.zero;
            liftVelocity = returnSpeed = 0f;
            routeRetry = 0f;
            returnRoute.Clear();
            hatchScale = .4f;
            flightVisualTime = 0f;
            strafeTilt = 0f;
            artwork.enabled = false;
            marker.DroneRequestsOpenHatches = true;
            SetPhase(Phase.OpeningHatches);
        }

        private void AnimateLaunch(Vector2 home)
        {
            if (!CanUseHatch) { StowImmediately(); return; }
            float t = Mathf.SmoothStep(0f, 1f, phaseTime / LaunchSeconds);
            positionMeters = home + launchOffset * t;
            elevation = bodyElevation + MinimumFlightHeight * t;
            yaw = mover.transform.eulerAngles.z;
            hatchScale = Mathf.Lerp(.4f, 1f, t);
            if (phaseTime < LaunchSeconds) return;
            marker.DroneRequestsOpenHatches = false;
            SetPhase(Phase.Connecting);
            if (OpeningWildlifeTutorial.ShouldTeachExpansion(scene.gameObject.scene))
                SaveSystem.CompleteOpeningExpansionTutorial();
        }

        private float Fly(Vector2 home, float dt)
        {
            mover.ReadDroneFlightInput(out Vector2 movement, out float lift);
            planarVelocity = mover.StepDroneFlightDrive(movement, planarVelocity, dt);
            liftVelocity = Mathf.MoveTowards(liftVelocity, lift * LiftSpeed, 22f * dt);
            float floor = bodyElevation + MinimumFlightHeight;
            float ceiling = bodyElevation + MaximumFlightHeight;
            float proposedElevation = Mathf.Clamp(elevation + liftVelocity * dt, floor, ceiling);
            if (flightPath.TryGetClearElevation(positionMeters, positionMeters, float.PositiveInfinity, out float clearance))
                proposedElevation = Mathf.Max(proposedElevation, clearance);

            Quaternion heading = Quaternion.Euler(0f, 0f, yaw);
            Vector2 world = map.MapPositionToWorld(positionMeters);
            Vector2 displacement = heading * (Vector3)(planarVelocity * dt);
            Vector2 proposed = InteractionShape.ToQuery(world + displacement, map);
            proposed = home + Vector2.ClampMagnitude(proposed - home, FlightRadiusMeters);
            if (proposed != positionMeters)
            {
                if (flightPath.TryGetClearElevation(positionMeters, proposed, proposedElevation + .001f, out _))
                    positionMeters = proposed;
                else
                    planarVelocity = Vector2.zero;
            }
            elevation = proposedElevation;
            Vector2 travel = (Vector2)map.MapPositionToWorld(positionMeters) - world;
            return Vector2.Dot(travel, heading * Vector3.right) / dt;
        }

        private void UpdateReturnHold(float dt)
        {
            bool held = Input.GetKey(KeyCode.Backspace) || AdaptiveLegacyGamepadInput.IsEastFaceButtonHeld();
            if (!held)
            {
                returnButtonArmed = true;
                returnHold = 0f;
                return;
            }
            if (!returnButtonArmed) return;
            if (returnHold >= ReturnHoldSeconds) SetPhase(Phase.ClosingView);
            else returnHold = Mathf.Min(ReturnHoldSeconds, returnHold + dt);
        }

        private void StepReturn(Vector2 home, float dt)
        {
            float ceiling = bodyElevation + MaximumFlightHeight;
            if (!TryGetDockApproach(home, ceiling, out Vector2 approach, out float hoverHeight))
            {
                returnRoute.Clear();
                return;
            }

            if ((positionMeters - approach).sqrMagnitude <= DockArrivalMeters * DockArrivalMeters
                && Mathf.Abs(elevation - hoverHeight) < .2f && CanUseHatch)
            {
                marker.DroneRequestsOpenHatches = true;
                SetPhase(Phase.OpeningDock);
                return;
            }

            if (routeRetry > 0f) routeRetry -= dt;
            if (routeRetry <= 0f && (returnRoute.Count == 0 || (approach - routeApproach).sqrMagnitude > 9f))
            {
                flightPath.PlanReturn(positionMeters, home, approach, FlightRadiusMeters, ceiling, returnRoute);
                routeApproach = approach;
                routeRetry = ReplanSeconds;
            }

            if (returnRoute.Count == 0) return;
            Vector2 target = returnRoute.Count == 1 ? approach : returnRoute[0];
            if (!flightPath.TryGetReturnClearElevation(positionMeters, target, home, ceiling, out float clearance))
            {
                returnRoute.Clear();
                return;
            }

            float targetElevation = Mathf.Max(hoverHeight, clearance);
            if (returnRoute.Count > 1) targetElevation = Mathf.Max(targetElevation, elevation);
            elevation = Mathf.MoveTowards(elevation, Mathf.Min(targetElevation, ceiling), LiftSpeed * dt);
            if (elevation + .001f < clearance) return;

            Vector2 offset = target - positionMeters;
            float distance = offset.magnitude;
            if (distance < .12f)
            {
                if (returnRoute.Count > 1) returnRoute.RemoveAt(0);
                return;
            }

            Vector2 metersPerWorld = InteractionShape.WorldUnitsPerQueryUnit(map);
            Vector2 worldDirection = (offset * metersPerWorld).normalized;
            float angle = -Mathf.Atan2(worldDirection.x, worldDirection.y) * Mathf.Rad2Deg;
            yaw = Mathf.MoveTowardsAngle(yaw, angle, mover.BaseTurnSpeed * 2.5f * dt);
            float cruise = mover.TrackForwardSpeed * 1.25f;
            returnSpeed = Mathf.MoveTowards(returnSpeed, cruise, cruise * 2f * dt);
            if (returnRoute.Count == 1) returnSpeed = Mathf.Min(returnSpeed,
                Mathf.Abs(mover.CurrentSpeed) + Mathf.Max(.45f, (offset * metersPerWorld).magnitude * 3.5f));
            float stride = returnSpeed * dt / (offset.normalized * metersPerWorld).magnitude;
            positionMeters = Vector2.MoveTowards(positionMeters, target, stride);
        }

        private bool TryGetDockApproach(Vector2 home, float ceiling, out Vector2 approach, out float hoverHeight)
        {
            Vector2 forward = map.WorldDirectionToMapDirection(mover.Forward);
            for (float distance = DockStandOffMeters; distance >= 2f; distance -= 1f)
            {
                approach = home + forward * distance;
                if (!flightPath.TryGetClearElevation(approach, home, ceiling, out float clearance)) continue;
                hoverHeight = Mathf.Max(bodyElevation + MinimumFlightHeight, clearance);
                return true;
            }
            approach = default;
            hoverHeight = 0f;
            return false;
        }

        private void StepDock(Vector2 home, float dt)
        {
            const float trackingRange = DockStandOffMeters + 2f;
            float ceiling = bodyElevation + MaximumFlightHeight;
            if (!CanUseHatch || (home - positionMeters).sqrMagnitude > trackingRange * trackingRange
                || !TryGetDockApproach(home, ceiling, out Vector2 approach, out float hoverHeight)
                || (phase == Phase.OpeningDock
                    && !flightPath.TryGetClearElevation(positionMeters, approach, hoverHeight + .2f, out _)))
            {
                marker.DroneRequestsOpenHatches = false;
                returnRoute.Clear();
                routeRetry = 0f;
                SetPhase(Phase.Returning);
                return;
            }

            if (phase == Phase.OpeningDock)
            {
                positionMeters = approach;
                elevation = Mathf.MoveTowards(elevation, hoverHeight, LiftSpeed * dt);
                if (!marker.AreBodyHatchesOpen || Mathf.Abs(elevation - hoverHeight) >= .2f) return;
                dockStartYaw = yaw;
                SetPhase(Phase.Docking);
                return;
            }

            float progress = phaseTime / DockSeconds;
            const float reachHatchProgress = .7f;
            float travel = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, reachHatchProgress, progress));
            float lower = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(reachHatchProgress, 1f, progress));
            float t = Mathf.SmoothStep(0f, 1f, progress);
            positionMeters = Vector2.Lerp(approach, home, travel);
            elevation = Mathf.Lerp(hoverHeight, bodyElevation, lower);
            yaw = Mathf.LerpAngle(dockStartYaw, mover.transform.eulerAngles.z, t);
            hatchScale = Mathf.Lerp(1f, .38f, t);
            if (phaseTime < DockSeconds) return;
            artwork.enabled = false;
            marker.DroneRequestsOpenHatches = false;
            SetPhase(Phase.ClosingHatches);
        }

        private void RenderFlightPose()
        {
            Vector3 position = map.MapPositionToWorld(positionMeters);
            position.z = mover.transform.position.z;
            aircraft.SetPositionAndRotation(position, Quaternion.Euler(0f, 0f, yaw));
        }

        // Translation is given in reference-screen pixels, with roll in degrees.
        internal Vector3 SampleAirflow()
        {
            if (artwork == null || !artwork.enabled) return Vector3.zero;
            float height = RelativeHeight;
            float height01 = Mathf.InverseLerp(MinimumFlightHeight, MaximumFlightHeight, height);
            float airborne = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, MinimumFlightHeight, height));
            float drift = Mathf.Lerp(1.2f, 3.8f, height01) * airborne;
            float roll = Mathf.Lerp(.065f, .23f, height01) * airborne;
            return new Vector3(
                GustWave(flightVisualTime, .4f) * drift,
                GustWave(flightVisualTime * .83f, 2.1f) * drift,
                GustWave(flightVisualTime * .71f, .9f) * roll);
        }

        private static float GustWave(float time, float phase) =>
            .72f * Mathf.Sin(time * 6.7f + phase) + .28f * Mathf.Sin(time * 16.31f - phase);

        internal void PresentArtwork(float orthographicSize, Vector3 airflow)
        {
            if (artwork == null || !artwork.enabled) return;
            Transform visual = artwork.transform;
            visual.localScale = Vector3.one * (artworkScale * hatchScale);
            visual.localPosition = new Vector3(airflow.x, airflow.y, 0f) * (.4f * 2f * orthographicSize / 1080f);
            visual.localRotation = Quaternion.Euler(0f, 0f, strafeTilt + airflow.z * 4f);
        }

        private void SetDroneView(bool active)
        {
            droneView = active;
            if (hud != null) hud.SetDroneViewActive(active);
            if (scene.scanChargeUi != null) scene.scanChargeUi.SetDroneScanOrigin(ScanOrigin);
            if (scene.scanOverlayCanvas != null) scene.scanOverlayCanvas.enabled = !active;
            if (scene.cameraFollow == null || scene.cameraShake == null) return;
            if (active)
            {
                RenderFlightPose();
                zoom = ZoomForHeight(RelativeHeight);
                zoomVelocity = 0f;
                scene.cameraFollow.FollowTarget(aircraft, 0f);
                scene.cameraShake.SetDroneZoomMultiplier(zoom);
            }
            else
            {
                scene.cameraFollow.FollowBalanceTarget(scene.balance);
                scene.cameraShake.SetDroneZoomMultiplier(null);
            }
            scene.cameraFollow.SnapToTarget();
        }

        internal static float ZoomForHeight(float height) =>
            Mathf.SmoothStep(1f, MaximumZoom, Mathf.InverseLerp(MinimumFlightHeight, MaximumFlightHeight, height));

        private void UpdateZoom(float dt)
        {
            float target = ZoomForHeight(RelativeHeight);
            zoom = Mathf.SmoothDamp(zoom, target, ref zoomVelocity, target > zoom ? .5f : .8f, Mathf.Infinity, dt);
            scene.cameraShake.SetDroneZoomMultiplier(zoom);
        }

        private void SetPhase(Phase next)
        {
            phase = next;
            phaseTime = 0f;
        }

        private void Present(bool atLinkLimit = false)
        {
            float link = phase == Phase.Connecting ? Mathf.Clamp01(phaseTime / ConnectSeconds)
                : phase == Phase.Flying && returnHold > 0f ? returnHold / ReturnHoldSeconds : -1f;
            float shutter = phase == Phase.ClosingView ? Mathf.SmoothStep(0f, 1f, phaseTime / CloseViewSeconds)
                : phase == Phase.RevealingView ? 1f - Mathf.SmoothStep(0f, 1f, phaseTime / RevealViewSeconds) : 0f;
            hud.SetDronePresentation(RelativeHeight, link, shutter, atLinkLimit);
        }

        internal void StowImmediately()
        {
            SetPhase(Phase.Stowed);
            returnHold = 0f;
            returnButtonArmed = false;
            if (marker != null) marker.DroneRequestsOpenHatches = false;
            if (artwork != null) artwork.enabled = false;
            if (droneView && scene != null)
                SetDroneView(false);
            if (hud != null) Present();
        }

        private void OnDisable() => StowImmediately();

        private void OnDestroy()
        {
            if (aircraft != null) Destroy(aircraft.gameObject);
        }
    }
}
