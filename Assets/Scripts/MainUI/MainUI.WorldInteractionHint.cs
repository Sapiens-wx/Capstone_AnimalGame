using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.World.Map;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    public sealed partial class MainUI
    {
        private const float MapPinDisplayScale = 1.7f;
        private const float MapPinHopPeriodSeconds = .85f;
        private readonly VisualElement[] mapPinHints = new VisualElement[MapViewState.PinLimit];
        private VisualElement equipmentHints, droneLaunchHint, winchPlacementHint, openingExpansionHint, openingExpansionKey;
        private float openingExpansionHintShownAt;

        private void BindEquipmentHints()
        {
            equipmentHints = stage.Q("EquipmentHints");
            contextHelpKey = equipmentHints.Q("ContextHelpKey");
            droneLaunchHint = equipmentHints?.Q("DroneLaunchHint");
            winchPlacementHint = equipmentHints?.Q("WinchPlacementHint");
            openingExpansionHint = stage.Q("OpeningExpansionHint");
            openingExpansionHint.style.display = DisplayStyle.None;
            openingExpansionKey = openingExpansionHint.Q("OpeningExpansionKey");
        }

        private void RefreshEquipmentHints()
        {
            if (equipmentHints == null) return;
            var player = HeightMapPlayerSceneBootstrap.inst;
            if (player != null && player.gameObject.scene != gameObject.scene) player = null;
            var mover = player?.robot;
            bool canLaunchDrone = player?.Drone?.CanLaunch == true;
            droneLaunchHint.style.display = canLaunchDrone ? DisplayStyle.Flex : DisplayStyle.None;
            bool teachExpansion = canLaunchDrone && !IsInventoryOpen
                && OpeningWildlifeTutorial.ShouldTeachExpansion(player.gameObject.scene);
            if (teachExpansion)
            {
                float now = Time.unscaledTime;
                if (openingExpansionHint.style.display.value == DisplayStyle.None)
                    openingExpansionHintShownAt = now;
                AnimateHintPress(openingExpansionKey, (now - openingExpansionHintShownAt) % HintTapInterval);
                openingExpansionHint.style.marginLeft = 125f * fit;
                openingExpansionHint.style.marginTop = 54f * fit;
                openingExpansionHint.style.scale = new Scale(new Vector3(fit, fit, 1f));
            }
            openingExpansionHint.style.display = teachExpansion ? DisplayStyle.Flex : DisplayStyle.None;
            winchPlacementHint.style.display = mover != null && mover.EquippedBackModule == RobotBackModule.RecoveryWinch
                && !mover.RecoveryWinchAnchorWorld.HasValue && mover.CanUseRecoveryWinch() && mover.CanPlantRecoveryWinch
                ? DisplayStyle.Flex : DisplayStyle.None;
        }

        internal void RefreshMapPinHints(Camera camera, HeightMapPlayerSceneBootstrap player)
        {
            var worldMap = WorldMapUI.Instance;
            if (!isActiveAndEnabled || BlocksGameplay || IsInventoryOpen || stage?.panel == null
                || worldMap == null || worldMap.gameObject.scene != gameObject.scene || worldMap.View.Pins.Count == 0
                || player == null || player.gameObject.scene != gameObject.scene || player.robotObject == null
                || player.map == null || !player.map.HasGeneratedMap || player.Drone?.HasDroneView == true
                || player.photoMode?.IsActive == true || player.photoResultView?.IsShowing == true
                || !TryGetRingScreenGeometry(out Vector2 ringCenter, out float ringRadius))
            {
                HideMapPinHints();
                return;
            }

            var body = player.robotObject.GetComponent<RobotMarkerView>();
            float worldDiameter = body.VisualBodyDiameter * Mathf.Abs(body.MarkerVisualRoot.lossyScale.x);
            float radiusPixels = worldDiameter * camera.pixelHeight / (4f * camera.orthographicSize);
            float radius = RuntimePanelUtils.ScreenToPanel(stage.panel, new Vector2(radiusPixels, 0)).x
                - RuntimePanelUtils.ScreenToPanel(stage.panel, Vector2.zero).x;
            for (int shape = 0; shape < mapPinHints.Length; shape++)
            {
                VisualElement hint = mapPinHints[shape];
                if (!worldMap.View.TryGetPinPosition(shape, out Vector2 position))
                {
                    if (hint != null) hint.style.display = DisplayStyle.None;
                    continue;
                }
                Vector3 screen = camera.WorldToScreenPoint(player.map.MapPositionToWorld(position));
                float edgeDistance = ringRadius - Vector2.Distance(screen, ringCenter);
                if (screen.z <= 0f || edgeDistance <= 0f)
                {
                    if (hint != null) hint.style.display = DisplayStyle.None;
                    continue;
                }

                float hop = Mathf.Clamp01(Mathf.Repeat(Time.time / MapPinHopPeriodSeconds + shape * .17f, 1f) * 1.7f);
                screen.y += radiusPixels * 2.8f * hop * (1f - hop);
                Vector2 center = stage.WorldToLocal(RuntimePanelUtils.ScreenToPanel(stage.panel,
                    new Vector2(screen.x, Screen.height - screen.y)));
                hint ??= mapPinHints[shape] = CreateMapPinHint(shape);
                if (hint.parent != stage) stage.Add(hint);
                hint.style.display = DisplayStyle.Flex;
                hint.style.opacity = Mathf.Clamp01(edgeDistance / radiusPixels);
                hint.style.left = center.x - radius;
                hint.style.top = center.y - radius;
                hint.style.width = hint.style.height = radius * 2f;
            }
        }

        internal void HideMapPinHints()
        {
            foreach (VisualElement hint in mapPinHints)
                if (hint != null) hint.style.display = DisplayStyle.None;
        }

        private static VisualElement CreateMapPinHint(int shape)
        {
            var hint = new VisualElement { name = $"gameplay-map-pin-{shape}", pickingMode = PickingMode.Ignore };
            hint.style.position = Position.Absolute;
            hint.style.scale = new Scale(new Vector3(MapPinDisplayScale, MapPinDisplayScale, 1f));
            hint.generateVisualContent += context => WorldMapUI.DrawPinShape(context.painter2D, hint.contentRect.center,
                Mathf.Max(0, hint.contentRect.width * .5f - 1f), shape);
            return hint;
        }

        internal bool TryPlaceInteractionHint(VisualElement prompt, Vector3 screenPoint, bool ownsGameplayInput = false) =>
            TryPlaceInteractionHint(prompt, screenPoint, new Vector2(0f, -12f), ownsGameplayInput, bottomCentered: true);

        internal bool TryPlaceInteractionHint(VisualElement prompt, Vector3 screenPoint, Vector2 designOffset,
            bool ownsGameplayInput = false, bool bottomCentered = false)
        {
            // Leave existing hints in place so their pause fade can finish without changing their layout.
            if (IsPauseMenuActive) return prompt.parent == stage;
            if ((BlocksGameplay && !ownsGameplayInput)
                || stage == null || stage.panel == null || screenPoint.z <= 0f
                || !TryGetRingScreenGeometry(out Vector2 center, out float radius)
                || ((Vector2)screenPoint - center).sqrMagnitude > radius * radius)
                return false;

            if (prompt.parent != stage) stage.Add(prompt);
            Vector2 panelPoint = RuntimePanelUtils.ScreenToPanel(stage.panel,
                new Vector2(screenPoint.x, Screen.height - screenPoint.y));
            Vector2 local = stage.WorldToLocal(panelPoint) + designOffset * fit;
            if (bottomCentered && prompt.layout.width > 0f && prompt.layout.height > 0f)
            {
                float halfWidth = prompt.layout.width * fit * .5f;
                local.x = Mathf.Clamp(local.x, halfWidth, stage.contentRect.width - halfWidth);
                local.y = Mathf.Clamp(local.y, prompt.layout.height * fit, stage.contentRect.height);
            }
            prompt.style.left = local.x;
            prompt.style.top = local.y;
            prompt.style.scale = new Scale(new Vector3(fit, fit, 1f));
            prompt.style.display = DisplayStyle.Flex;
            return true;
        }
    }
}
