using System;
using AnimalGame.RobotArm;
using AnimalGame.RobotMap;
using UnityEngine;
using GameHud = AnimalGame.MainUI.MainUI;

namespace AnimalGame.World
{
    public enum WeatherTowerSocket { Cargo, Refit, Log, MainNorth, MainSouth, EastNorth, EastSouth }

    public sealed partial class WeatherTower
    {
        [Header("Plug contacts in station-local artwork coordinates")]
        [SerializeField] private Vector2 logContact;
        [SerializeField] private Vector2 cargoContact;
        [SerializeField] private Vector2 refitContact;
        [Tooltip("Unit vectors pointing into the cargo, refit and upper log contacts, in station-local space.")]
        [SerializeField] private Vector2[] equipmentInsertionAxes = { Vector2.up, Vector2.left, Vector2.up };

        private const float DockingSpeed = 1.25f;
        private const float DockingTurnSpeed = 90f;
        private enum PlugPhase { Idle, Parking, Approaching, Seated, Withdrawing }
        private PlugPhase plugPhase;
        private WeatherTowerSocket plugSocket;
        private MonoBehaviour plugTarget;
        private Func<bool> activatePlug, plugInUse;
        private Landing? plugLanding;
        private bool callingWithPlug;
        private static readonly int ConnectedSocketUV = Shader.PropertyToID("_ConnectedSocketUV");
        private MaterialPropertyBlock socketProperties;

        public bool UsesStationPlugs => HasOpenGround;
        internal Vector3 SocketWorldPosition(WeatherTowerSocket socket) => transform.TransformPoint(SocketPosition(socket));

        internal void IndicateSocketSide(WeatherTowerSocket socket)
        {
            if (plugPhase != PlugPhase.Idle || arm == null || !arm.CanStartStationPlug) return;
            GameHud.Active?.IndicateSocketSide(SocketWorldPosition(socket), transform.TransformVector(InsertionAxis(socket)));
        }

        private Vector2 SocketPosition(WeatherTowerSocket socket) => socket switch
        {
            WeatherTowerSocket.Log => logContact,
            WeatherTowerSocket.Cargo => cargoContact,
            WeatherTowerSocket.Refit => refitContact,
            _ => LiftSocketPosition(socket)
        };

        private Landing SocketLanding(WeatherTowerSocket socket) =>
            socket == WeatherTowerSocket.EastNorth || socket == WeatherTowerSocket.EastSouth ? EastLanding : MainLanding;

        private Vector2 InsertionAxis(WeatherTowerSocket socket)
        {
            if (socket < WeatherTowerSocket.MainNorth) return equipmentInsertionAxes[(int)socket];
            Vector2 tangent = DoorTangent(SocketLanding(socket));
            return socket == WeatherTowerSocket.MainNorth || socket == WeatherTowerSocket.EastNorth ? tangent : -tangent;
        }

        private Vector2 LiftSocketPosition(WeatherTowerSocket socket)
        {
            Landing landing = SocketLanding(socket);
            Vector2 axis = InsertionAxis(socket);
            float halfOpening = .5f * DoorWidth(landing);
            // An empty shaft exposes the landing-side call contacts outside its closed barrier.
            if (!IsRiding && Parking(landing).AtUpper != IsUpper(landing))
                return liftDoorCenters[(int)landing] + .30f * DoorNormal(landing) + axis * halfOpening;
            float rim = Mathf.Max(.5f * Vector2.Dot(liftSize, DoorTangent(landing)), halfOpening + .20f);
            return (Vector2)LiftAt(landing).localPosition + axis * rim;
        }

        private bool CanReach(WeatherTowerSocket socket)
        {
            Vector2 point = SocketWorldPosition(socket);
            Vector2 axis = transform.TransformVector(InsertionAxis(socket));
            return Vector2.Dot(point - (Vector2)player.transform.position, axis) > 0f
                && arm.CanReachStationPlug(point, axis);
        }

        public bool CanPlug(WeatherTowerSocket socket, RobotMover requestor) =>
            HasOpenGround && isActiveAndEnabled && plugPhase == PlugPhase.Idle
            && requestor == player && IsScenePlayer(player) && arm != null && !arm.StationPlugActive && CanReach(socket);

        internal bool CanApproachRefit(RobotMover requestor) =>
            HasOpenGround && isActiveAndEnabled && Phase == WeatherTowerPhase.Ground && plugPhase == PlugPhase.Idle
            && requestor == player && IsScenePlayer(player) && player.SupportingWeatherTower == this
            && !player.IsSpiderAnchored && arm != null && arm.HeldObject == null && arm.CanStartStationPlug
            && WorldStationInteraction.CanUsePlayerInput(player);

        internal bool TryApproachRefit(RobotMover requestor, MonoBehaviour device,
            Func<Vector3?, bool> activate, Func<bool> isInUse)
        {
            if (!CanApproachRefit(requestor) || !BeginParking()) return false;

            plugSocket = WeatherTowerSocket.Refit;
            plugTarget = device;
            activatePlug = () => activate(SocketWorldPosition(WeatherTowerSocket.Refit));
            plugInUse = isInUse;
            return true;
        }

        private bool BeginParking()
        {
            if (!player.TryBeginStationDocking()) return false;
            plugPhase = PlugPhase.Parking;
            if (arm.State != RobotArmState.Retracted) arm.CancelArmControl();
            return true;
        }

        internal void CancelRefitApproach(MonoBehaviour device)
        {
            if (plugTarget == device && plugSocket == WeatherTowerSocket.Refit
                && plugPhase is PlugPhase.Parking or PlugPhase.Approaching)
                CancelPlugInteraction();
        }

        internal static bool CanClaimExteriorPlugPress(RobotMover requestor)
        {
            foreach (WeatherTower tower in FindObjectsByType<WeatherTower>(FindObjectsSortMode.None))
            {
                if (tower.player != requestor || tower.Phase != WeatherTowerPhase.Exterior || !tower.UsesStationPlugs)
                    continue;
                if (tower.AvailableLiftAction(out _).HasValue) return true;
            }
            return false;
        }

        public bool TryPlug(WeatherTowerSocket socket, RobotMover requestor, MonoBehaviour device,
            Func<Vector3?, bool> activate, Func<bool> isInUse)
        {
            if (!CanPlug(socket, requestor) || !BeginPlug(socket, out Vector3 socketWorld)) return false;
            plugTarget = device;
            activatePlug = () => activate(socketWorld);
            plugInUse = isInUse;
            return true;
        }

        private bool BeginPlug(WeatherTowerSocket socket, out Vector3 socketWorld)
        {
            socketWorld = SocketWorldPosition(socket);
            if (!arm.TryBeginStationPlug(socketWorld, transform.TransformVector(InsertionAxis(socket)))) return false;
            plugSocket = socket;
            plugPhase = PlugPhase.Approaching;
            return true;
        }

        private bool DockingInputAvailable()
        {
            var hud = GameHud.Active;
            return !GameHud.BlocksGameplay && (hud == null || (!hud.IsInventoryOpen && hud.InventoryProgress <= .001f))
                && !AnimalGame.AnimalDebug.DebugUI.BlocksOtherPanels
                && !AnimalGame.Tutorial.TutorialTipOverLesson.BlocksGameplayForReading(player.gameObject);
        }

        private bool TryApproachLift(Landing landing, bool call)
        {
            if (!BeginParking()) return false;
            Vector2 delta = (Vector2)transform.InverseTransformPoint(player.transform.position) - liftDoorCenters[(int)landing];
            bool north = Vector2.Dot(delta, DoorTangent(landing)) >= 0f;
            var top = IsEast(landing) ? WeatherTowerSocket.EastNorth : WeatherTowerSocket.MainNorth;
            var bottom = IsEast(landing) ? WeatherTowerSocket.EastSouth : WeatherTowerSocket.MainSouth;
            plugSocket = north ? top : bottom;
            plugLanding = landing;
            callingWithPlug = call;
            return true;
        }

        private bool LiftRequestStillValid(Landing landing, bool call)
        {
            if (!CanUseLiftControls() || !DockingInputAvailable()) return false;
            if (IsUpper(landing) != (Phase == WeatherTowerPhase.Outdoor)) return false;
            if (!IsUpper(landing) && IsEast(landing) != (Phase == WeatherTowerPhase.Exterior)) return false;
            return call ? CanCall(landing, transform.InverseTransformPoint(player.transform.position))
                : CanBoard(IsEast(landing) ? exitLift : lift, landing);
        }

        private void TickStationPlug()
        {
            if (plugPhase == PlugPhase.Idle) return;
            if (arm == null || (plugPhase != PlugPhase.Withdrawing && !plugLanding.HasValue
                && (plugTarget == null || !plugTarget.isActiveAndEnabled)))
            {
                CancelPlugInteraction();
                return;
            }
            if (plugLanding.HasValue && (plugPhase is PlugPhase.Parking or PlugPhase.Approaching)
                && AdaptiveLegacyGamepadInput.WasEastFaceButtonPressedThisFrame())
            {
                CancelPlugInteraction();
                return;
            }
            if (plugPhase == PlugPhase.Parking)
            {
                TickParking();
                return;
            }
            if (!arm.StationPlugActive)
            {
                Landing? request = plugPhase == PlugPhase.Withdrawing ? plugLanding : null;
                bool call = callingWithPlug;
                ClearPlugInteraction();
                if (request.HasValue && Time.timeScale > 0f && LiftRequestStillValid(request.Value, call))
                {
                    if (call) StartLiftCall(request.Value);
                    else TryStartLift(IsEast(request.Value) ? exitLift : lift);
                }
                return;
            }

            if (plugPhase == PlugPhase.Seated)
            {
                if (!plugLanding.HasValue && plugInUse()) return;
                WithdrawPlug();
                return;
            }
            if (plugPhase != PlugPhase.Approaching || Time.timeScale <= 0f) return;
            if (!IsScenePlayer(player) || player.IgnoreCollisionAndTerrain || !CanReach(plugSocket))
            {
                CancelPlugInteraction();
                return;
            }
            if (!arm.StationPlugSeated) return;
            bool accepted = plugLanding.HasValue
                ? LiftRequestStillValid(plugLanding.Value, callingWithPlug)
                : activatePlug();
            if (!accepted)
            {
                plugLanding = null;
                WithdrawPlug();
                return;
            }
            plugPhase = PlugPhase.Seated;
            SetSocketLight(true);
        }

        private void TickParking()
        {
            if (!IsScenePlayer(player) || player.MovementMode != RobotMovementMode.StationDocking
                || (Phase == WeatherTowerPhase.Exterior ? player.HasTowerSupport : player.SupportingWeatherTower != this)
                || player.IgnoreCollisionAndTerrain || !arm.isActiveAndEnabled
                || (combat != null && combat.IsDisplaced) || (heightMotion != null && heightMotion.IsAirborne))
            {
                CancelPlugInteraction();
                return;
            }

            float deltaTime = Time.deltaTime;
            if (deltaTime <= 0f || Time.timeScale <= 0f) return;
            if (!DockingInputAvailable() || player.IsPhotoModeInputLocked)
            {
                CancelPlugInteraction();
                return;
            }

            Transform body = player.transform;
            Vector2 target, facing;
            if (plugLanding is Landing landing)
            {
                Vector2 outward = DoorNormal(landing);
                target = callingWithPlug
                    ? transform.TransformPoint(liftDoorCenters[(int)landing] + CallStandOff * outward)
                    : LiftAt(landing).position;
                facing = transform.TransformVector(-outward);
            }
            else
            {
                Vector2 axis = InsertionAxis(WeatherTowerSocket.Refit);
                facing = transform.TransformVector(axis);
                // The socket is on a 45-degree bevel. Round the near jamb from the side aisle.
                Vector2 aisle = (-axis - Vector2.Perpendicular(axis)).normalized;
                Vector2 park = transform.InverseTransformPoint(plugTarget.transform.position);
                Vector2 offset = (Vector2)transform.InverseTransformPoint(body.position) - park;
                const float jambClearance = .30f;
                if (Vector2.Dot(offset, -Vector2.Perpendicular(aisle)) > jambClearance)
                    park += aisle * (2f * jambClearance);
                target = transform.TransformPoint(park);
            }

            Vector2 toParking = target - (Vector2)body.position;
            bool driving = toParking.sqrMagnitude > .00000001f;
            Vector2 direction = driving ? toParking : facing;
            float targetAngle = Vector2.SignedAngle(Vector2.up, direction);
            float angle = Mathf.MoveTowardsAngle(body.eulerAngles.z, targetAngle, DockingTurnSpeed * deltaTime);
            bool aligned = Mathf.Abs(Mathf.DeltaAngle(angle, targetAngle)) < .01f;
            Vector2 step = driving && aligned
                ? Vector2.ClampMagnitude(toParking, DockingSpeed * deltaTime) : Vector2.zero;
            if (!player.TryStepStationDocking(Quaternion.Euler(0f, 0f, angle), step))
            {
                CancelPlugInteraction();
                return;
            }
            if (driving || !aligned) return;

            player.EndStationDocking();
            if ((plugLanding.HasValue && !LiftRequestStillValid(plugLanding.Value, callingWithPlug))
                || !CanReach(plugSocket) || !BeginPlug(plugSocket, out _))
                CancelPlugInteraction();
        }

        private void WithdrawPlug()
        {
            if (plugPhase == PlugPhase.Seated) SetSocketLight(false);
            plugPhase = PlugPhase.Withdrawing;
            arm.RetractStationPlug();
        }

        private bool SocketIsLit(WeatherTowerSocket socket) => plugPhase == PlugPhase.Seated && plugSocket == socket;

        private void SetSocketLight(bool on)
        {
            if (plugSocket == WeatherTowerSocket.Refit || plugSocket >= WeatherTowerSocket.MainNorth) return;
            SpriteRenderer art = plugSocket == WeatherTowerSocket.Log ? roofArt : groundArt;
            Sprite sprite = art.sprite;
            Vector2 local = art.transform.InverseTransformPoint(transform.TransformPoint(SocketPosition(plugSocket)));
            Vector2 pixel = sprite.rect.position + sprite.pivot + local * sprite.pixelsPerUnit;
            Vector2 direction = InsertionAxis(plugSocket);
            Vector2 normal = new Vector2(Mathf.Abs(direction.x), Mathf.Abs(direction.y));
            Vector2 tangent = new Vector2(normal.y, normal.x);
            Vector2 half = normal * .13f + tangent * .72f;
            half *= sprite.pixelsPerUnit;
            float w = sprite.texture.width, h = sprite.texture.height;
            socketProperties ??= new MaterialPropertyBlock();
            art.GetPropertyBlock(socketProperties);
            socketProperties.SetVector(ConnectedSocketUV, on
                ? new Vector4(pixel.x / w, pixel.y / h, half.x / w, half.y / h) : Vector4.zero);
            art.SetPropertyBlock(socketProperties);
        }

        private void ClearPlugInteraction()
        {
            if (plugPhase == PlugPhase.Seated) SetSocketLight(false);
            plugPhase = PlugPhase.Idle;
            plugTarget = null;
            plugLanding = null;
            activatePlug = null;
            plugInUse = null;
        }

        private void CancelPlugInteraction()
        {
            if (plugPhase == PlugPhase.Idle) return;
            if (plugPhase == PlugPhase.Parking)
            {
                if (player != null) player.EndStationDocking();
            }
            else if (arm != null) arm.CancelStationPlug();
            ClearPlugInteraction();
        }
    }
}
