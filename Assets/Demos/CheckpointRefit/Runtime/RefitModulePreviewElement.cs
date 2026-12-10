using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.Demos.CheckpointRefit
{
    /// <summary>Resolution-independent assembly views.</summary>
    [UxmlElement]
    public partial class RefitModulePreviewElement : VisualElement
    {
        private static readonly Color Outline = new Color32(255, 255, 255, 197);
        private static readonly Color Detail = new Color32(255, 255, 255, 53);
        private static readonly Color Accent = new Color32(212, 184, 84, 255);
        private readonly Image spritePreview;
        private string kind;
        private bool blueprint;
        private float scale;
        private Vector2 offset;

        [UxmlAttribute]
        public string ModuleKind
        {
            get => kind;
            set
            {
                kind = value;
                spritePreview.style.display = kind is "winch" or "drone" ? DisplayStyle.Flex : DisplayStyle.None;
                MarkDirtyRepaint();
            }
        }

        public RefitModulePreviewElement()
        {
            pickingMode = PickingMode.Ignore;
            focusable = false;
            spritePreview = new Image
            {
                name = "refit-module-artwork",
                pickingMode = PickingMode.Ignore,
                scaleMode = ScaleMode.ScaleToFit
            };
            spritePreview.style.position = Position.Absolute;
            spritePreview.style.left = spritePreview.style.right = Length.Percent(10f);
            spritePreview.style.top = spritePreview.style.bottom = Length.Percent(7f);
            spritePreview.style.display = DisplayStyle.None;
            hierarchy.Add(spritePreview);
            generateVisualContent += Draw;
        }

        internal void SetModuleSprite(Sprite sprite) => spritePreview.sprite = sprite;

        internal void SetWorkbenchDrawing(string module, bool blueprint)
        {
            this.blueprint = blueprint;
            ModuleKind = module;
        }

        private void Draw(MeshGenerationContext context)
        {
            if (kind == null || contentRect.width < 2 || contentRect.height < 2) return;
            Painter2D painter = context.painter2D;
            painter.lineCap = LineCap.Butt;
            painter.lineJoin = LineJoin.Miter;
            if (blueprint) DrawBlueprintGrid(painter);
            scale = Mathf.Min(contentRect.width / 600f, contentRect.height / 400f);
            if (blueprint || kind == "damaged-camera") scale *= 1.35f;
            offset = contentRect.center - new Vector2(300f, 200f) * scale;
            if (kind == "tracks") DrawTracks(painter);
            else if (kind is "camera" or "damaged-camera") DrawCamera(painter);
            else if (kind == "winch-blueprint") DrawWinch(painter);
            else if (kind == "spider-blueprint") DrawSpider(painter);
        }

        private void DrawBlueprintGrid(Painter2D painter)
        {
            var rect = contentRect;
            const float step = 24f;
            painter.strokeColor = new Color32(255, 255, 255, 13);
            painter.lineWidth = 1f;
            painter.BeginPath();
            for (float x = rect.center.x % step; x < rect.xMax; x += step)
            {
                painter.MoveTo(new Vector2(x, rect.yMin));
                painter.LineTo(new Vector2(x, rect.yMax));
            }
            for (float y = rect.center.y % step; y < rect.yMax; y += step)
            {
                painter.MoveTo(new Vector2(rect.xMin, y));
                painter.LineTo(new Vector2(rect.xMax, y));
            }
            painter.Stroke();
        }

        private void DrawTracks(Painter2D painter)
        {
            Stroke(painter, Outline, 2.6f);
            Capsule(painter, 300, 205, 192, 69);
            Stroke(painter, Detail, 1.4f);
            Capsule(painter, 300, 205, 179, 55);
            for (int x = 154; x <= 446; x += 36)
            {
                Line(painter, x, 137, x + 10, 150);
                Line(painter, x, 260, x + 10, 273);
            }
            Stroke(painter, Outline, 2);
            for (int x = 178; x <= 422; x += 61)
            {
                Ellipse(painter, x, 205, 35, 35);
                Stroke(painter, Detail, 1.4f);
                Ellipse(painter, x, 205, 8, 8);
                Stroke(painter, Outline, 2);
            }
            Stroke(painter, Detail, 1.5f);
            Line(painter, 182, 205, 422, 205);
            Line(painter, 235, 134, 235, 113);
            Line(painter, 365, 134, 365, 113);
            Line(painter, 235, 113, 365, 113);
        }

        private void DrawCamera(Painter2D painter)
        {
            Stroke(painter, Detail, 1.5f);
            Ellipse(painter, 229, 205, 27, 58);
            Line(painter, 205, 151, 179, 151);
            Line(painter, 179, 151, 179, 259);
            Line(painter, 179, 259, 205, 259);
            Stroke(painter, Outline, 2.4f);
            Line(painter, 229, 147, 376, 128);
            Line(painter, 229, 263, 376, 282);
            Ellipse(painter, 376, 205, 64, 77);
            Ellipse(painter, 376, 205, 53, 65);
            Stroke(painter, Detail, 1.5f);
            Ellipse(painter, 376, 205, 38, 49);
            Ellipse(painter, 280, 205, 37, 65);
            Ellipse(painter, 309, 205, 43, 69);
            Line(painter, 350, 177, 379, 151);
            Line(painter, 367, 238, 396, 212);
            if (kind == "damaged-camera")
            {
                Stroke(painter, Accent, 1.7f);
                Polyline(painter, false, new(406, 167), new(389, 185), new(397, 197), new(381, 211), new(389, 226), new(375, 240));
                Polyline(painter, false, new(389, 185), new(378, 180), new(375, 168));
                Polyline(painter, false, new(381, 211), new(369, 205), new(360, 214));
            }
        }

        private void DrawWinch(Painter2D painter)
        {
            Stroke(painter, Detail, 1.25f);
            Line(painter, 102, 200, 498, 200);
            Line(painter, 300, 77, 300, 323);
            Polyline(painter, false, new(166, 133), new(209, 109), new(248, 109), new(264, 133));
            Polyline(painter, false, new(353, 265), new(371, 289), new(419, 289), new(432, 262));
            Stroke(painter, Outline, 2f);
            Polyline(painter, true, new(142, 154), new(168, 133), new(431, 133), new(458, 156),
                new(458, 244), new(432, 267), new(170, 267), new(142, 243));
            Box(painter, 202, 155, 229, 245);
            Box(painter, 371, 155, 398, 245);
            Box(painter, 229, 169, 371, 231);
            for (int x = 238; x < 359; x += 15) Line(painter, x, 230, x + 13, 170);
            foreach (int x in new[] { 178, 421 })
            {
                Ellipse(painter, x, 163, 4, 4);
                Ellipse(painter, x, 237, 4, 4);
            }
            Polyline(painter, false, new(309, 231), new(309, 247), new(327, 247), new(327, 269), new(340, 280));
            Ellipse(painter, 344, 285, 6, 6);
        }

        private void DrawSpider(Painter2D painter)
        {
            Stroke(painter, Detail, 1.2f);
            Line(painter, 107, 200, 493, 200);
            Line(painter, 300, 86, 300, 314);
            Stroke(painter, Outline, 2f);
            Capsule(painter, 300, 200, 58, 53);
            Ellipse(painter, 300, 200, 23, 23);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int index = -1; index <= 1; index++)
                {
                    int y = 200 + index * 33;
                    var joint = new Vector2(300 + side * 105, y + index * 23);
                    var foot = new Vector2(300 + side * 151, y + index * 45);
                    Polyline(painter, false, new(300 + side * 51, y), joint, foot);
                    Ellipse(painter, joint.x, joint.y, 7, 7);
                }
            }
        }

        private void Box(Painter2D painter, float x0, float y0, float x1, float y1) =>
            Polyline(painter, true, new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1));

        private void Polyline(Painter2D painter, bool closed, params Vector2[] points)
        {
            painter.BeginPath();
            painter.MoveTo(Point(points[0].x, points[0].y));
            for (int i = 1; i < points.Length; i++) painter.LineTo(Point(points[i].x, points[i].y));
            if (closed) painter.ClosePath();
            painter.Stroke();
        }

        private void Capsule(Painter2D painter, float cx, float cy, float rx, float ry)
        {
            painter.BeginPath();
            const int segments = 48;
            for (int i = 0; i <= segments * 2; i++)
            {
                float angle = i * Mathf.PI / segments - Mathf.PI * .5f;
                float side = i <= segments ? rx - ry : -(rx - ry);
                Vector2 point = Point(cx + side + Mathf.Cos(angle) * ry, cy + Mathf.Sin(angle) * ry);
                if (i == 0) painter.MoveTo(point); else painter.LineTo(point);
            }
            painter.ClosePath();
            painter.Stroke();
        }

        private void Ellipse(Painter2D painter, float cx, float cy, float rx, float ry)
        {
            painter.BeginPath();
            const int segments = 128;
            for (int i = 0; i < segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;
                Vector2 point = Point(cx + Mathf.Cos(angle) * rx, cy + Mathf.Sin(angle) * ry);
                if (i == 0) painter.MoveTo(point); else painter.LineTo(point);
            }
            painter.ClosePath();
            painter.Stroke();
        }

        private Vector2 Point(float x, float y) => offset + new Vector2(x, y) * scale;
        private void Stroke(Painter2D painter, Color color, float width)
        {
            painter.strokeColor = color;
            painter.lineWidth = width * scale;
        }
        private void Line(Painter2D painter, float x1, float y1, float x2, float y2)
        {
            painter.BeginPath(); painter.MoveTo(Point(x1, y1)); painter.LineTo(Point(x2, y2)); painter.Stroke();
        }
    }
}
