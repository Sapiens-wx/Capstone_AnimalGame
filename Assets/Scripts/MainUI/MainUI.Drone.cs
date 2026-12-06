using System.Globalization;
using AnimalGame.MapTest;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    public sealed partial class MainUI
    {
        private VisualElement droneReticle, droneControls, droneLink, droneProgress, droneShutter;
        private Label droneCoordinates, droneAltitude, droneLinkText, droneRangeLimit;
        private float droneShutterAmount;

        private void BindDroneHud()
        {
            foreach (var child in stage.Children())
                if (child != view && child != frame && child != compassHost
                    && child != pauseMenu && child != pauseWorldShade && child != droneReticle
                    && child != droneCoordinates && child != droneAltitude && child != droneControls
                    && child != droneLink && child != droneShutter && child != droneRangeLimit)
                    child.AddToClassList("ground-hud");

            droneReticle?.RemoveFromHierarchy();
            droneLink?.RemoveFromHierarchy();
            droneShutter?.RemoveFromHierarchy();
            droneCoordinates?.RemoveFromHierarchy();
            droneAltitude?.RemoveFromHierarchy();
            droneControls?.RemoveFromHierarchy();
            droneRangeLimit?.RemoveFromHierarchy();
            droneReticle = FullscreenDroneElement("DroneReticle");
            droneReticle.generateVisualContent += DrawDroneReticle;
            droneCoordinates = new Label { name = "DroneCoordinates", pickingMode = PickingMode.Ignore };
            droneCoordinates.AddToClassList("drone-coordinates");
            droneCoordinates.style.position = Position.Absolute;
            droneCoordinates.style.left = droneCoordinates.style.right = Length.Percent(25f);
            droneCoordinates.style.color = HudDrawing.Yellow;
            stage.Add(droneCoordinates);
            droneAltitude = new Label { name = "DroneHeight", pickingMode = PickingMode.Ignore };
            droneAltitude.style.position = Position.Absolute;
            droneAltitude.style.left = Length.Percent(85.5f);
            droneAltitude.style.top = Length.Percent(29f);
            droneAltitude.style.color = HudDrawing.Yellow;
            stage.Add(droneAltitude);

            droneControls = new VisualElement { name = "DroneControls", pickingMode = PickingMode.Ignore };
            droneControls.style.position = Position.Absolute;
            droneControls.style.left = Length.Percent(85.5f);
            droneControls.style.right = Length.Percent(3.75f);
            droneControls.style.top = Length.Percent(34f);
            AddDroneControl("RT", "FORWARD");
            AddDroneControl("LT", "REVERSE");
            AddDroneControl("L", "STEER", round: true);
            AddDroneControl("R", "UP / DOWN", round: true);
            AddDroneControl("LB", "HOLD & RELEASE\nTO SCAN");
            AddDroneControl("B", "HOLD TO RETURN", round: true);
            droneControls.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                float width = evt.newRect.width;
                foreach (var row in ((VisualElement)evt.currentTarget).Children())
                {
                    row.style.height = width * .182f;
                    VisualElement slot = row.ElementAt(0);
                    VisualElement glyph = slot.ElementAt(0);
                    slot.style.width = width * .28f;
                    glyph.style.width = width * (glyph.ClassListContains("driving-control-stick") ? .138f : .192f);
                    glyph.style.height = width * .138f;
                    glyph.style.fontSize = width * .074f;
                    row.ElementAt(1).style.fontSize = width * .071f;
                }
            });
            stage.Add(droneControls);

            droneRangeLimit = new Label("MAXIMUM LINK RANGE REACHED")
            {
                name = "DroneRangeLimit",
                pickingMode = PickingMode.Ignore
            };
            droneRangeLimit.AddToClassList("drone-range-limit");
            stage.Add(droneRangeLimit);

            droneLink = new VisualElement { name = "DroneLink", pickingMode = PickingMode.Ignore };
            droneLink.AddToClassList("drone-link");
            droneLink.style.position = Position.Absolute;
            droneLink.style.left = droneLink.style.right = Length.Percent(41f);
            droneLink.style.top = Length.Percent(76f);
            droneLink.style.height = Length.Percent(7f);
            droneLinkText = new Label("CONNECTING…") { pickingMode = PickingMode.Ignore };
            droneLink.Add(droneLinkText);
            var track = new VisualElement { pickingMode = PickingMode.Ignore };
            track.style.width = Length.Percent(87f);
            track.style.height = Length.Percent(8f);
            track.style.marginTop = Length.Percent(2f);
            track.style.backgroundColor = new Color(.28f, .28f, .28f);
            droneProgress = new VisualElement { pickingMode = PickingMode.Ignore };
            droneProgress.style.height = Length.Percent(100f);
            droneProgress.style.backgroundColor = HudDrawing.Yellow;
            track.Add(droneProgress);
            droneLink.Add(track);
            stage.Add(droneLink);

            droneShutter = FullscreenDroneElement("DroneShutter");
            droneShutter.generateVisualContent += DrawDroneShutter;
            SetDroneViewActive(HeightMapPlayerSceneBootstrap.inst?.Drone?.HasDroneView == true);
            SetDronePresentation(0f, -1f, 0f);
        }

        private void AddDroneControl(string button, string action, bool round = false)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            var slot = new VisualElement { pickingMode = PickingMode.Ignore };
            slot.style.flexShrink = 0f;
            slot.style.alignItems = Align.Center;
            var key = new Label(button) { name = "DroneControlGlyph", pickingMode = PickingMode.Ignore };
            key.AddToClassList("driving-control-key");
            if (round) key.AddToClassList("driving-control-stick");
            key.style.marginRight = 0f;
            slot.Add(key);
            row.Add(slot);
            var instruction = new Label(action) { name = "DroneControlAction", pickingMode = PickingMode.Ignore };
            instruction.style.color = new Color(.85f, .85f, .85f);
            instruction.style.whiteSpace = WhiteSpace.NoWrap;
            row.Add(instruction);
            droneControls.Add(row);
        }

        private VisualElement FullscreenDroneElement(string elementName)
        {
            var element = new VisualElement { name = elementName, pickingMode = PickingMode.Ignore };
            element.style.position = Position.Absolute;
            element.style.left = element.style.right = element.style.top = element.style.bottom = 0;
            stage.Add(element);
            return element;
        }

        internal void SetDroneViewActive(bool active)
        {
            if (droneReticle == null) return;
            stage.EnableInClassList("drone-view", active);
            droneReticle.style.display = droneCoordinates.style.display = droneAltitude.style.display = droneControls.style.display =
                active ? DisplayStyle.Flex : DisplayStyle.None;
            telemetryNeedsRefresh = true;
        }

        internal void SetDronePresentation(float height, float link, float shutter, bool atLinkLimit = false)
        {
            if (droneCoordinates == null) return;
            float scale = Mathf.Max(.35f, fit);
            droneCoordinates.style.top = 58f * scale;
            droneCoordinates.style.fontSize = 17f * scale;
            droneAltitude.style.fontSize = 23f * scale;
            int meters = Mathf.RoundToInt(height);
            if (droneAltitude.userData is not int previous || previous != meters)
            {
                droneAltitude.userData = meters;
                droneAltitude.text = $"{meters} m";
            }
            droneRangeLimit.style.display = atLinkLimit && !IsPauseMenuActive ? DisplayStyle.Flex : DisplayStyle.None;
            droneRangeLimit.style.fontSize = 19f * scale;
            droneRangeLimit.style.paddingLeft = droneRangeLimit.style.paddingRight = 13f * scale;
            droneRangeLimit.style.paddingTop = droneRangeLimit.style.paddingBottom = 6f * scale;
            droneLink.style.display = !IsPauseMenuActive && link >= 0f ? DisplayStyle.Flex : DisplayStyle.None;
            if (link >= 0f)
            {
                droneLinkText.style.fontSize = 18f * scale;
                droneProgress.style.width = Length.Percent(100f * link);
            }
            droneShutter.style.display = !IsPauseMenuActive && shutter > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            if (Mathf.Approximately(shutter, droneShutterAmount)) return;
            droneShutterAmount = shutter;
            droneShutter.MarkDirtyRepaint();
        }

        private void UpdateDroneCoordinates(MapTestSceneController map, Vector2 world)
        {
            if (droneCoordinates == null) return;
            droneCoordinates.text = map != null && map.TrySampleGeographicWorldPosition(world, out float lat, out float lon, out _)
                ? string.Format(CultureInfo.InvariantCulture, "{0} {1:F5}°  {2} {3:F5}°",
                    lat < 0f ? "S" : "N", Mathf.Abs(lat), lon < 0f ? "W" : "E", Mathf.Abs(lon))
                : "--.-----°  --.-----°";
        }

        private static Rect DroneVisionRect(Rect bounds) => Rect.MinMaxRect(bounds.xMin + .17f * bounds.width,
            bounds.yMin + .08f * bounds.height, bounds.xMax - .17f * bounds.width, bounds.yMax - .08f * bounds.height);

        internal bool TryGetDroneVisionPixels(out Rect pixels)
        {
            pixels = default;
            if (stage?.panel == null || !Positive(stage.layout.width) || !Positive(stage.layout.height)) return false;
            Vector2 units = PanelUnitsPerScreenPixel();
            Vector2 origin = RuntimePanelUtils.ScreenToPanel(root.panel, Vector2.zero);
            Rect rect = DroneVisionRect(stage.worldBound);
            pixels = Rect.MinMaxRect((rect.xMin - origin.x) / units.x, Screen.height - (rect.yMax - origin.y) / units.y,
                (rect.xMax - origin.x) / units.x, Screen.height - (rect.yMin - origin.y) / units.y);
            return true;
        }

        private void DrawDroneReticle(MeshGenerationContext context)
        {
            Rect area = droneReticle.contentRect;
            Rect rect = DroneVisionRect(area);
            if (rect.width < 2f || rect.height < 2f) return;
            Painter2D painter = context.painter2D;
            painter.strokeColor = Color.white;
            float scale = Mathf.Min(area.width / DesignWidth, area.height / DesignHeight);
            painter.lineWidth = Mathf.Max(1f, 2.5f * scale);
            painter.lineCap = LineCap.Butt;
            float corner = 30f * scale;
            Vector2 a = rect.min, b = new(rect.xMax, rect.yMin), c = rect.max, d = new(rect.xMin, rect.yMax);
            DrawDroneEdge(painter, a, b, corner);
            DrawDroneEdge(painter, b, c, corner);
            DrawDroneEdge(painter, c, d, corner);
            DrawDroneEdge(painter, d, a, corner);
        }

        private static void DrawDroneEdge(Painter2D painter, Vector2 a, Vector2 b, float corner)
        {
            Vector2 direction = (b - a).normalized;
            HudDrawing.Line(painter, a, a + direction * corner);
            HudDrawing.Line(painter, b - direction * corner, b);
            float run = Vector2.Distance(a, b) - corner * 2f;
            int count = Mathf.Max(1, Mathf.RoundToInt(run / Mathf.Max(2f, corner * 1.64f)));
            float step = run / count;
            for (int i = 0; i < count; i++)
            {
                Vector2 start = a + direction * (corner + (i + .23f) * step);
                HudDrawing.Line(painter, start, start + direction * (.54f * step));
            }
        }

        private void DrawDroneShutter(MeshGenerationContext context)
        {
            Rect area = droneShutter.contentRect;
            Painter2D painter = context.painter2D;
            painter.fillColor = Color.black;
            if (droneShutterAmount >= 1f)
            {
                HudDrawing.Rect(painter, area.xMin, area.yMin, area.width, area.height);
                return;
            }
            float x = area.width * droneShutterAmount * .5f;
            float y = area.height * droneShutterAmount * .5f;
            HudDrawing.Rect(painter, area.xMin, area.yMin, area.width, y);
            HudDrawing.Rect(painter, area.xMin, area.yMax - y, area.width, y);
            HudDrawing.Rect(painter, area.xMin, area.yMin + y, x, area.height - 2f * y);
            HudDrawing.Rect(painter, area.xMax - x, area.yMin + y, x, area.height - 2f * y);
        }
    }
}
