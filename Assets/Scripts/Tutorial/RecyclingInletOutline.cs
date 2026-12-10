using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.Tutorial
{
    internal sealed class RecyclingInletOutline : VisualElement
    {
        private const int ArcSegments = 20;
        private static readonly Color OutlineColor = new Color32(212, 184, 84, 255);
        private readonly Vector2[] points = new Vector2[ArcSegments + 3];

        internal RecyclingInletOutline()
        {
            name = "TutorialRecyclingInlet";
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = style.top = style.right = style.bottom = 0f;
            style.display = DisplayStyle.None;
            generateVisualContent += Draw;
        }

        internal void Show(Camera camera, Transform marker, Vector2 center, Vector2 halfExtents)
        {
            points[0] = Project(new Vector2(center.x + halfExtents.x, .01f));
            for (int segment = 0; segment <= ArcSegments; segment++)
            {
                float angle = segment * Mathf.PI / ArcSegments;
                points[segment + 1] = Project(center + new Vector2(
                    Mathf.Cos(angle) * halfExtents.x, Mathf.Sin(angle) * halfExtents.y));
            }
            points[points.Length - 1] = Project(new Vector2(center.x - halfExtents.x, .01f));
            style.display = DisplayStyle.Flex;
            MarkDirtyRepaint();

            Vector2 Project(Vector2 local)
            {
                Vector3 screen = camera.WorldToScreenPoint(marker.TransformPoint(local));
                Vector2 panelPoint = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
                return parent.WorldToLocal(panelPoint);
            }
        }

        internal void Hide() => style.display = DisplayStyle.None;

        private void Draw(MeshGenerationContext context)
        {
            var painter = context.painter2D;
            painter.lineWidth = 1.5f;
            painter.strokeColor = OutlineColor;
            painter.BeginPath();
            painter.MoveTo(points[0]);
            for (int i = 1; i < points.Length; i++) painter.LineTo(points[i]);
            painter.Stroke();
        }
    }
}
