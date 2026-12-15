using AnimalGame.Demos.CheckpointRefit;
using AnimalGame.Interaction;
using UnityEngine;

namespace AnimalGame.World
{
    public sealed partial class WeatherTower
    {
        [Header("Open Ground Under Elevated Deck")]
        [SerializeField] private SpriteRenderer groundRoofArt;
        [SerializeField] private Material siteLineMaterial;
        [Tooltip("Centre of the original vertical refit strip in the ground art.")]
        [SerializeField] private Vector2 printedRefitStrip;
        [SerializeField] private bool refitStripBetweenRails;
        [SerializeField] private Vector2[] upperOutline;
        [SerializeField] private Vector2[] upperInset;
        [Tooltip("Full cabin footprint relative to each lift anchor, including the side bays beyond the boarding platform.")]
        [SerializeField] private Rect liftCabinBounds;
        [Tooltip("In order: main lift lower, main lift upper, east lift upper, east lift lower.")]
        [SerializeField] private Vector2[] liftDoorCenters;
        [Tooltip("Clear opening at each landing, in the same order as the door centers. Zero uses the platform span.")]
        [SerializeField] private Vector4 liftDoorWidths;

        private enum Landing { MainLower, MainUpper, EastUpper, EastLower }
        private static readonly int RequirePlayerDisk = Shader.PropertyToID("_RequirePlayerUiClip");
        private static readonly int InteractionLightDim = Shader.PropertyToID("_WeatherTowerInteractionDim");
        private const float BlinkPeriod = 1.8f;
        private const float BlinkOnSeconds = 1.1f;
        private const float DoorThickness = .16f;
        private const float DoorSlideSeconds = .36f;
        private const float CallReach = 2.4f;
        private const float CallStandOff = .60f;
        private const float ReminderInterval = 2.2f;
        private const float ReminderDuration = .9f;
        private const float RoofViewReach = .30f;
        private const float RoofViewCornerBlend = .12f;
        private readonly LiftParking mainParking = new();
        private readonly LiftParking eastParking = new();
        private Landing? arrivalLanding;
        private readonly GameObject[] landingBarriers = new GameObject[4];
        private readonly float[] landingDoorProgress = new float[4];
        private WeatherTowerSiteLines doorLines;
        private WeatherTowerSiteLines deckLines;
        private Vector3 mainPromptHome, exitPromptHome;
        private CheckpointRefitTerminal repairTerminal;
        private CommunicationsStation upperTerminal;
        private bool HasOpenGround => siteLineMaterial != null;

        private sealed class LiftParking
        {
            public bool AtUpper { get; private set; }
            public bool IsCalling => callTime > 0f;
            private float callTime;

            public void Call(float duration) => callTime = duration;
            public void Dock(bool upstairs)
            {
                AtUpper = upstairs;
                callTime = 0f;
            }

            public void Tick(float deltaTime)
            {
                if (!IsCalling) return;
                callTime = Mathf.MoveTowards(callTime, 0f, deltaTime);
                if (!IsCalling) Dock(!AtUpper);
            }
        }

        private void InitializeSite()
        {
            eastParking.Dock(exitLiftStartsUpper);
            var properties = new MaterialPropertyBlock();
            foreach (SpriteRenderer part in GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (part.sharedMaterial != groundRoofArt.sharedMaterial) continue;
                part.GetPropertyBlock(properties);
                properties.SetFloat(RequirePlayerDisk, 1f);
                part.SetPropertyBlock(properties);
            }
            doorLines = new WeatherTowerSiteLines(transform, siteLineMaterial, "Animated entrances", -16);
            deckLines = new WeatherTowerSiteLines(transform, siteLineMaterial, "Overhead deck outline", -18);
            repairTerminal = groundView.GetComponentInChildren<CheckpointRefitTerminal>(true);
            upperTerminal = roofView.GetComponentInChildren<CommunicationsStation>(true);
            AddDoorBarrier(Landing.MainLower, groundView.transform);
            AddDoorBarrier(Landing.MainUpper, roofView.transform);
            AddDoorBarrier(Landing.EastUpper, roofView.transform);
            AddDoorBarrier(Landing.EastLower, exteriorView.transform);
            mainPromptHome = liftPrompt.transform.localPosition;
            exitPromptHome = exitLiftPrompt.transform.localPosition;
            WorldInteractionHint.ReplaceLegacyPrompt(liftPrompt);
            WorldInteractionHint.ReplaceLegacyPrompt(exitLiftPrompt);
        }

        private void AddDoorBarrier(Landing landing, Transform floor)
        {
            var barrier = new GameObject($"{landing} lift door");
            barrier.SetActive(false);
            barrier.transform.SetParent(floor, false);
            barrier.transform.position = transform.TransformPoint(liftDoorCenters[(int)landing]);
            Vector2 tangent = DoorTangent(landing);
            barrier.transform.rotation = transform.rotation * Quaternion.FromToRotation(Vector3.up, tangent);
            var interaction = barrier.AddComponent<WorldInteraction>();
            interaction.RequiresQueryScope = floor != exteriorView.transform;
            interaction.SetKind(WorldInteractionKind.Collision);
            interaction.ColliderType = ColliderType.Custom;
            interaction.ColliderShape = WorldInteractionColliderShape.Box;
            interaction.LocalSize = new Vector2(DoorThickness, DoorWidth(landing) + DoorThickness);
            landingBarriers[(int)landing] = barrier;
        }

        private LiftParking Parking(Landing landing) => IsEast(landing) ? eastParking : mainParking;
        private static bool IsEast(Landing landing) => landing == Landing.EastLower || landing == Landing.EastUpper;
        private static bool IsUpper(Landing landing) => landing == Landing.MainUpper || landing == Landing.EastUpper;

        private Transform LiftAt(Landing landing) => IsEast(landing) ? exitLift : lift;

        private Vector2 DoorNormal(Landing landing)
        {
            // A jamb may sit off-centre on its face of the rectangular shaft.
            Vector2 offset = liftDoorCenters[(int)landing] - (Vector2)LiftAt(landing).localPosition;
            return Mathf.Abs(offset.x) > Mathf.Abs(offset.y)
                ? Vector2.right * Mathf.Sign(offset.x) : Vector2.up * Mathf.Sign(offset.y);
        }

        private Vector2 DoorTangent(Landing landing) =>
            DoorNormal(landing).x == 0f ? Vector2.right : Vector2.up;

        private float DoorWidth(Landing landing)
        {
            float width = liftDoorWidths[(int)landing];
            return width > 0f ? width : Vector2.Dot(liftSize, DoorTangent(landing));
        }

        private bool IsLiftDockedAt(Landing landing)
        {
            LiftParking parking = Parking(landing);
            return parking.AtUpper == IsUpper(landing) && !parking.IsCalling
                && !(IsRiding && ridingExitLift == IsEast(landing));
        }

        private void OnEnable()
        {
            if (doorLines != null) UpdateLandingDoors(1f);
        }

        private void UpdateLandingDoors(float normalizedStep)
        {
            WeatherTowerPhase view = IsRiding
                ? (OnUpperView ? WeatherTowerPhase.Outdoor : ridingExitLift ? WeatherTowerPhase.Exterior : WeatherTowerPhase.Ground)
                : Phase;
            for (int index = 0; index < landingBarriers.Length; index++)
            {
                var landing = (Landing)index;
                bool docked = IsLiftDockedAt(landing);
                bool onFloor = view == (IsUpper(landing) ? WeatherTowerPhase.Outdoor
                    : IsEast(landing) ? WeatherTowerPhase.Exterior : WeatherTowerPhase.Ground);
                float open = Mathf.MoveTowards(landingDoorProgress[index], onFloor && docked ? 1f : 0f, normalizedStep);
                landingDoorProgress[index] = open;
                // Only the active floor waits for the visible panels to clear the doorway.
                SetActive(landingBarriers[index], !docked || (onFloor && open < 1f));
            }
        }

        private bool LiftDoorsClosed(bool east)
        {
            Landing lower = east ? Landing.EastLower : Landing.MainLower;
            Landing upper = east ? Landing.EastUpper : Landing.MainUpper;
            return landingDoorProgress[(int)lower] == 0f && landingDoorProgress[(int)upper] == 0f;
        }

        private void TickLiftSite(float deltaTime)
        {
            if (LiftDoorsClosed(false)) mainParking.Tick(deltaTime);
            if (LiftDoorsClosed(true)) eastParking.Tick(deltaTime);
            UpdateLandingDoors(deltaTime / DoorSlideSeconds);
        }

        private void DockRiddenLift(bool upstairs) => (ridingExitLift ? eastParking : mainParking).Dock(upstairs);

        private Landing MainLanding => OnUpperView ? Landing.MainUpper : Landing.MainLower;
        private Landing EastLanding => OnUpperView ? Landing.EastUpper : Landing.EastLower;

        private Landing? AvailableLiftAction(out bool call)
        {
            call = false;
            if (plugPhase != PlugPhase.Idle || !CanUseLiftControls(approaching: true)
                || arm == null || arm.HeldObject != null || !arm.CanStartStationPlug || !DockingInputAvailable()) return null;
            if (Phase != WeatherTowerPhase.Exterior && CanApproachLift(MainLanding, out call)) return MainLanding;
            return Phase != WeatherTowerPhase.Ground && CanApproachLift(EastLanding, out call) ? EastLanding : null;
        }

        private bool CanApproachLift(Landing landing, out bool call)
        {
            call = Parking(landing).AtUpper != IsUpper(landing);
            if (arrivalLanding == landing) return false;
            return call ? CanCall(landing, transform.InverseTransformPoint(player.transform.position))
                : !landingBarriers[(int)landing].activeSelf && InBoardingRange(landing);
        }

        private bool InBoardingRange(Landing landing)
        {
            Vector2 local = transform.InverseTransformPoint(player.transform.position);
            Vector2 offset = local - (Vector2)LiftAt(landing).localPosition;
            // A starts auto-centering. Only the final boarding check needs full body clearance.
            if (liftCabinBounds.Contains(offset)) return true;

            // Double the usable centre-to-edge distance through the open face only.
            Vector2 normal = DoorNormal(landing);
            float depth = Mathf.Abs(Vector2.Dot(liftSize, normal)) * .5f - Clearance(transform, normal);
            float along = Vector2.Dot(offset, normal);
            return along >= 0f && along <= 2f * depth && InDoorLane(landing, local);
        }

        private bool InDoorLane(Landing landing, Vector2 local)
        {
            Vector2 tangent = DoorTangent(landing);
            Vector2 delta = local - liftDoorCenters[(int)landing];
            return Mathf.Abs(Vector2.Dot(delta, tangent)) + Clearance(transform, tangent) < DoorWidth(landing) * .5f;
        }

        private bool CanCall(Landing landing, Vector2 local)
        {
            LiftParking parking = Parking(landing);
            if (parking.IsCalling || parking.AtUpper == IsUpper(landing)) return false;
            Vector2 delta = local - liftDoorCenters[(int)landing];
            float approachDistance = Vector2.Dot(delta, DoorNormal(landing));
            return approachDistance >= 0f && approachDistance <= CallReach && InDoorLane(landing, local);
        }

        private void StartLiftCall(Landing landing)
        {
            Parking(landing).Call(travelSeconds);
            UpdateLandingDoors(0f);
            SetLiftPrompt(null);
        }

        private bool ClearOfLiftDoors(Transform anchor)
        {
            Vector2 local = transform.InverseTransformPoint(player.transform.position);
            return anchor == lift
                ? InsideDoor(Landing.MainLower, local) && InsideDoor(Landing.MainUpper, local)
                : InsideDoor(Landing.EastLower, local) && InsideDoor(Landing.EastUpper, local);
        }

        private bool InsideDoor(Landing landing, Vector2 local)
        {
            Vector2 outward = DoorNormal(landing);
            float margin = Clearance(transform, outward) + DoorThickness * .5f;
            return Vector2.Dot(liftDoorCenters[(int)landing] - local, outward) > margin;
        }

        private void PositionLiftPrompt(GameObject prompt, Transform anchor, Landing? call)
        {
            prompt.GetComponent<WorldInteractionHint>().SetLiftAction(call.HasValue);
            Vector3 position = anchor == lift ? mainPromptHome : exitPromptHome;
            if (call.HasValue)
            {
                Landing landing = call.Value;
                Vector2 callPoint = liftDoorCenters[(int)landing] + .43f * DoorNormal(landing);
                position += anchor.InverseTransformPoint(transform.TransformPoint(callPoint));
            }
            prompt.transform.localPosition = position;
        }

        private void LateUpdate()
        {
            if (doorLines == null) return;
            float dim = Mathf.Repeat(Time.time, BlinkPeriod) < BlinkOnSeconds ? 0f : .8f;
            float below = 1f - UpperFloorOpacity;
            DrawDeckOutline(below);
            DrawEntrances(below, dim);
        }

        private void DrawDeckOutline(float opacity)
        {
            if (opacity <= 0f)
            {
                deckLines.Hide();
                return;
            }
            float offset = Time.time * -.62f;
            deckLines.Begin();
            deckLines.UpperOutline(upperOutline, opacity * .55f, offset);
            deckLines.UpperOutline(upperInset, opacity * .36f, offset);
            deckLines.Draw();
        }

        private Vector2 RoofViewBias(Vector2 playerWorldPosition, float viewRadius)
        {
            Matrix4x4 roofToWorld = transform.localToWorldMatrix;
            Vector2 last = (Vector2)roofToWorld.MultiplyPoint3x4(upperOutline[^1]) - playerWorldPosition;
            float nearestDistance = float.PositiveInfinity;
            float winding = 0f;
            Vector2 start = last;
            foreach (Vector2 vertex in upperOutline)
            {
                Vector2 end = (Vector2)roofToWorld.MultiplyPoint3x4(vertex) - playerWorldPosition;
                winding += start.x * end.y - start.y * end.x;
                nearestDistance = Mathf.Min(nearestDistance, DistanceToRoofEdge(start, end - start));
                start = end;
            }

            float reach = viewRadius * RoofViewReach;
            if (nearestDistance >= reach) return Vector2.zero;

            // Blend outward normals where two sides are similarly close, so corners turn continuously
            // and opposing edges cancel near the middle of the roof.
            float blendRange = viewRadius * RoofViewCornerBlend;
            float outward = Mathf.Sign(winding);
            float totalWeight = 0f;
            Vector2 bias = Vector2.zero;
            start = last;
            foreach (Vector2 vertex in upperOutline)
            {
                Vector2 end = (Vector2)roofToWorld.MultiplyPoint3x4(vertex) - playerWorldPosition;
                Vector2 edge = end - start;
                float distance = DistanceToRoofEdge(start, edge);
                float weight = 1f - Mathf.SmoothStep(0f, 1f, (distance - nearestDistance) / blendRange);
                bias += new Vector2(edge.y, -edge.x).normalized * (outward * weight);
                totalWeight += weight;
                start = end;
            }

            float strength = 1f - Mathf.SmoothStep(0f, 1f, nearestDistance / reach);
            return bias * (strength / totalWeight);
        }

        // The edge endpoints are already relative to the player.
        private static float DistanceToRoofEdge(Vector2 start, Vector2 edge)
        {
            float along = Mathf.Clamp01(-Vector2.Dot(start, edge) / edge.sqrMagnitude);
            return (start + along * edge).magnitude;
        }

        private void DrawEntrances(float below, float dim)
        {
            // Both the painted strips and the lift panels switch together on the gameplay clock.
            Shader.SetGlobalFloat(InteractionLightDim, dim);
            float offset = Time.time * -.76f;
            doorLines.Begin();
            if (below > 0f)
                doorLines.Door(groundDoor.localPosition, Vector2.Perpendicular(groundDoor.localRotation * Vector3.up),
                    groundDoorWidth, 1f, offset, below);
            for (int index = 0; index < landingDoorProgress.Length; index++)
                doorLines.Door(liftDoorCenters[index], DoorTangent((Landing)index), DoorWidth((Landing)index),
                    Mathf.SmoothStep(0f, 1f, landingDoorProgress[index]), offset);
            DrawLiftControls(WeatherTowerSocket.MainNorth, WeatherTowerSocket.MainSouth, dim);
            DrawLiftControls(WeatherTowerSocket.EastNorth, WeatherTowerSocket.EastSouth, dim);
            if (groundArt.enabled)
                doorLines.RefitIndicator(printedRefitStrip, refitStripBetweenRails, refitContact, InsertionAxis(WeatherTowerSocket.Refit),
                    SocketIsLit(WeatherTowerSocket.Refit) ? 0f : dim, groundArt.color.a);
            DrawEquipmentReminders();
            doorLines.Draw();
        }

        private void DrawEquipmentReminders()
        {
            if (Phase == WeatherTowerPhase.Ground)
            {
                if (repairTerminal != null && repairTerminal.isActiveAndEnabled && repairTerminal.HasPendingInteraction)
                    DrawEquipmentReminder(transform.InverseTransformPoint(repairTerminal.Marker.transform.position), .33f);
            }
            else if (Phase == WeatherTowerPhase.Outdoor && upperTerminal.isActiveAndEnabled && upperTerminal.HasPendingInteraction)
                DrawEquipmentReminder(logContact, 0f);
        }

        private void DrawEquipmentReminder(Vector2 center, float offset)
        {
            float elapsed = Mathf.Repeat(Time.time - offset, ReminderInterval);
            if (elapsed >= ReminderDuration) return;

            float progress = elapsed / ReminderDuration;
            float radius = Mathf.Lerp(.28f, 1.22f, 1f - (1f - progress) * (1f - progress));
            float fade = Mathf.SmoothStep(0f, 1f, progress / .12f) * (1f - progress);
            doorLines.ReminderRing(center, radius, .035f, fade * .82f);
        }

        private void DrawLiftControls(WeatherTowerSocket north, WeatherTowerSocket south, float dim)
        {
            Vector2 along = Vector2.Perpendicular(InsertionAxis(north));
            doorLines.SocketIndicator(LiftSocketPosition(north), along, SocketIsLit(north) ? 0f : dim);
            doorLines.SocketIndicator(LiftSocketPosition(south), along, SocketIsLit(south) ? 0f : dim);
        }
    }
}
