using System;
using AnimalGame.MapTest;
using AnimalGame.Save;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    public sealed partial class MainUI
    {
        private const float NavigationRevealDuration = 1.35f;
        private const float ReadoutHold = .95f;
        private const float ReadoutTravel = .9f;
        private const float DockedNoticeHold = 1f;
        private const float ReadoutLanding = ReadoutHold + ReadoutTravel;
        private const float ReadoutDuration = ReadoutLanding + DockedNoticeHold;
        private const float NavigationNoticeY = 120f;
        private float navigationRevealAge = -1f;
        private bool initialNavigationReveal;
        private VisualElement clockSyncAccent, coordinateSyncAccent;
        private Label navigationSyncNotice, clockSyncNotice, coordinateSyncNotice, syncClockTime;

        internal void QueueNavigationTelemetryReveal()
        {
            if (navigationRevealAge > 0f) HideNavigationReveal();
            initialNavigationReveal = SaveSystem.Current.syncedStationIds.Count == 1;
            navigationRevealAge = 0f;
        }

        private void UnlockNavigationTelemetry()
        {
            if (!navigationTelemetryUnavailable) return;
            navigationTelemetryUnavailable = false;
            VisualElement row = latitudeLabel.parent;
            row.style.width = StyleKeyword.Null;
            row.style.alignSelf = StyleKeyword.Null;
        }

        private void AdvanceNavigationTelemetryReveal(float deltaTime)
        {
            if (navigationRevealAge < 0f) return;
            // The map, log console and plug must all have released the gameplay HUD.
            if (!CanPresentRuinName || HeightMapPlayerSceneBootstrap.StationPlugOwnsInput)
            {
                if (navigationRevealAge > 0f) HideNavigationReveal();
                return;
            }
            if (navigationRevealAge == 0f)
            {
                UnlockNavigationTelemetry();
                RefreshGameClock(CurrentGameTime, true);
                RefreshTelemetry(DateTime.Now, true);
            }

            navigationRevealAge += deltaTime;
            float duration = initialNavigationReveal ? 2f * ReadoutDuration : NavigationRevealDuration;
            if (navigationRevealAge >= duration)
            {
                HideNavigationReveal();
                navigationRevealAge = -1f;
                return;
            }

            if (initialNavigationReveal) PresentFirstNavigationSync();
            else HighlightNavigationReadouts();
        }

        private void PresentFirstNavigationSync()
        {
            VisualElement row = latitudeLabel.parent;
            VisualElement clock = timeOrbit.parent;
            float clockAge = navigationRevealAge - ReadoutDuration;
            clock.style.opacity = clockAge < 0f ? 0f : 1f;
            coordinateSyncNotice.style.display = navigationRevealAge >= ReadoutLanding && clockAge < 0f
                ? DisplayStyle.Flex : DisplayStyle.None;
            clockSyncNotice.style.display = clockAge >= ReadoutLanding ? DisplayStyle.Flex : DisplayStyle.None;

            // This right-aligned row can overflow its layout box with five-decimal coordinates.
            Vector2 numbersCenter = (latitudeHemisphereLabel.layout.min + longitudeLabel.layout.max) * .5f;
            MoveReadoutToHud(row, numbersCenter, navigationRevealAge);
            if (clockAge < 0f) return;
            MoveReadoutToHud(clock, clock.contentRect.center, clockAge);
            syncClockTime.style.display = clockAge < ReadoutLanding ? DisplayStyle.Flex : DisplayStyle.None;
            syncClockTime.style.opacity = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ReadoutHold, ReadoutLanding, clockAge));
        }

        private void MoveReadoutToHud(VisualElement readout, Vector2 localCenter, float age)
        {
            float travel = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(ReadoutHold, ReadoutLanding, age));
            readout.EnableInClassList("sync-in-flight", travel < 1f);
            // Use the parent's current local space. It includes the fitted HUD corner offset,
            // whereas the child's layout is its unanimated landing position at any aspect ratio.
            Vector2 center = stage.ChangeCoordinatesTo(readout.parent, stage.contentRect.center);
            Vector2 offset = (center - readout.layout.position - localCenter) * (1f - travel);
            readout.style.transformOrigin = new TransformOrigin(localCenter.x, localCenter.y);
            readout.style.translate = new Translate(offset.x, offset.y);
            float scale = Mathf.Lerp(2.6f, 1f, travel);
            readout.style.scale = new Scale(new Vector3(scale, scale, 1f));
        }

        private void HighlightNavigationReadouts()
        {
            VisualElement row = latitudeLabel.parent;
            clockSyncAccent ??= CreateSyncAccent(DrawClockSyncAccent);
            coordinateSyncAccent ??= CreateSyncAccent(DrawCoordinateSyncAccent);
            if (clockSyncAccent.parent != time) time.Add(clockSyncAccent);
            if (coordinateSyncAccent.parent != row) row.Add(coordinateSyncAccent);
            clockSyncAccent.MarkDirtyRepaint();
            coordinateSyncAccent.MarkDirtyRepaint();

            navigationSyncNotice ??= CreateNavigationSyncNotice();
            if (navigationSyncNotice.parent != stage) stage.Add(navigationSyncNotice);
            navigationSyncNotice.style.top = viewportOffset.y + NavigationNoticeY * fit;
            navigationSyncNotice.style.scale = new Scale(new Vector3(fit, fit, 1f));
            navigationSyncNotice.style.opacity = NavigationAccentOpacity;
            Color highlight = Color.Lerp(HudDrawing.Yellow, Color.white, NavigationAccentOpacity * .85f);
            dateLabel.style.color = latitudeLabel.style.color = longitudeLabel.style.color = highlight;
        }

        private void HideNavigationReveal()
        {
            if (initialNavigationReveal)
            {
                RestoreReadout(latitudeLabel.parent);
                RestoreReadout(timeOrbit.parent);
                clockSyncNotice.style.display = coordinateSyncNotice.style.display = syncClockTime.style.display = StyleKeyword.Null;
                return;
            }

            clockSyncAccent?.RemoveFromHierarchy();
            coordinateSyncAccent?.RemoveFromHierarchy();
            navigationSyncNotice?.RemoveFromHierarchy();
            dateLabel.style.color = latitudeLabel.style.color = longitudeLabel.style.color = StyleKeyword.Null;
        }

        private static void RestoreReadout(VisualElement readout)
        {
            readout.RemoveFromClassList("sync-in-flight");
            readout.style.transformOrigin = StyleKeyword.Null;
            readout.style.translate = StyleKeyword.Null;
            readout.style.scale = StyleKeyword.Null;
            readout.style.opacity = StyleKeyword.Null;
        }

        private float NavigationAccentOpacity => Mathf.SmoothStep(0f, 1f, navigationRevealAge / .08f)
            * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.60f, NavigationRevealDuration, navigationRevealAge)));

        private static Label CreateNavigationSyncNotice()
        {
            var notice = new Label("DATA ACQUIRED") { name = "NavigationSyncNotice", pickingMode = PickingMode.Ignore };
            notice.AddToClassList("driving-control");
            notice.style.position = Position.Absolute;
            notice.style.left = Length.Percent(50f);
            notice.style.translate = new Translate(Length.Percent(-50f), 0f);
            notice.style.paddingLeft = notice.style.paddingRight = 12f;
            notice.style.color = HudDrawing.Yellow;
            return notice;
        }

        private static VisualElement CreateSyncAccent(Action<MeshGenerationContext> draw)
        {
            var element = new VisualElement { pickingMode = PickingMode.Ignore };
            element.style.position = Position.Absolute;
            element.style.left = element.style.right = element.style.top = element.style.bottom = 0f;
            element.generateVisualContent += draw;
            return element;
        }

        private void DrawClockSyncAccent(MeshGenerationContext context)
        {
            float sweep = Mathf.Clamp01(navigationRevealAge / .74f);
            float radius = timeOrbit.radius + Mathf.Lerp(10f, 29f, sweep);
            Color gold = HudDrawing.Yellow;
            gold.a = NavigationAccentOpacity;
            Painter2D painter = context.painter2D;
            painter.lineWidth = 2f;
            painter.strokeColor = gold;
            Vector2 center = clockSyncAccent.contentRect.center;
            float angle = -90f + sweep * 360f;
            HudDrawing.Arc(painter, center, radius, radius, angle - 105f, 105f);
            gold.a *= .35f;
            painter.strokeColor = gold;
            HudDrawing.Arc(painter, center, radius, radius, angle, 255f);
        }

        private void DrawCoordinateSyncAccent(MeshGenerationContext context)
        {
            Rect rect = coordinateSyncAccent.contentRect;
            float sweep = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.08f, .76f, navigationRevealAge));
            float scan = Mathf.Lerp(rect.xMin, rect.xMax, sweep);
            Color gold = HudDrawing.Yellow;
            gold.a = NavigationAccentOpacity;
            Painter2D painter = context.painter2D;
            painter.lineWidth = 2f;
            painter.strokeColor = gold;
            HudDrawing.Line(painter, new Vector2(scan, rect.yMin - 4f), new Vector2(scan, rect.yMax + 1f));
            gold.a *= .45f;
            painter.strokeColor = gold;
            HudDrawing.Line(painter, new Vector2(rect.xMin, rect.yMin - 4f), new Vector2(scan, rect.yMin - 4f));
            HudDrawing.Line(painter, new Vector2(rect.xMin, rect.yMax + 1f), new Vector2(scan, rect.yMax + 1f));
        }
    }
}
