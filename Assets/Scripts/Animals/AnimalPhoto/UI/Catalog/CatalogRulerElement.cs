using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.Animals.UI
{
    [UxmlElement]
    public partial class CatalogRulerElement : VisualElement
    {
        private const int VerticalTicks = 20;
        // Shared frame proportions match the American bison reference (1445 x 965).
        private const float FrameAspectRatio = 1445f / 965f;
        private const float IllustrationMagnification = 1.07f;
        private const float LengthCaptionSpace = 44f;
        private const float RightGutter = 12f;
        private readonly Image illustration;
        private readonly Label heightCaption, length, mass;
        private CatalogHeadingElement heading;
        private VisualElement viewport;
        private VisualElement detailsArea, descriptionSection;
        private float heightRatio = .38f;

        [UxmlAttribute]
        public float HeightRatio
        {
            get => heightRatio;
            set { heightRatio = Mathf.Clamp01(value); Resize(); }
        }

        public CatalogRulerElement()
        {
            AddToClassList("catalog-ruler");
            var illustrationFrame = new VisualElement { pickingMode = PickingMode.Ignore };
            illustrationFrame.AddToClassList("ruler-illustration-frame");
            Add(illustrationFrame);
            illustration = new Image { name = "catalog-illustration", scaleMode = ScaleMode.ScaleToFit,
                pickingMode = PickingMode.Ignore };
            illustration.AddToClassList("ruler-illustration");
            illustrationFrame.Add(illustration);
            heightCaption = Caption("ruler-height");
            length = Caption("ruler-length");
            mass = Caption("ruler-mass");
            generateVisualContent += DrawRuler;
            RegisterCallback<AttachToPanelEvent>(_ =>
            {
                viewport = panel.visualTree;
                viewport.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                Resize();
            });
            RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                viewport.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                viewport = null;
            });
        }

        public void Bind(AnimalInfo info, CatalogHeadingElement physicalHeading,
            VisualElement detailViewport, VisualElement description)
        {
            if (heading != physicalHeading)
            {
                if (heading != null) heading.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                detailsArea?.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                descriptionSection?.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                heading = physicalHeading;
                detailsArea = detailViewport;
                descriptionSection = description;
                heading.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                detailsArea.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                descriptionSection.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
            }
            illustration.image = info.Illustration;
            float scale = info.CatalogImageScale * IllustrationMagnification;
            illustration.style.scale = new Scale(new Vector3(scale, scale, 1f));
            illustration.style.rotate = new Rotate(info.CatalogImageRotation);
            illustration.style.translate = new Translate(info.CatalogImageOffsetX, info.CatalogImageOffsetY);
            heightCaption.style.display = string.IsNullOrWhiteSpace(info.Height) ? DisplayStyle.None : DisplayStyle.Flex;
            heightCaption.text = $"Height: {info.Height}";
            length.text = $"Total Length: {info.TotalLength}";
            mass.text = $"Body Mass: {info.BodyMass}";
            Resize();
        }

        private Label Caption(string className)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.AddToClassList(className); Add(label); return label;
        }

        private void OnGeometryChanged(GeometryChangedEvent _) => Resize();

        private void Resize()
        {
            if (viewport == null || heading == null) return;
            // Follow the heading layout, excluding its visual-only translation.
            Vector2 anchor = heading.parent.ChangeCoordinatesTo(parent, heading.layout.position +
                new Vector2(heading.contentRect.xMin - 6f, heading.contentRect.yMax + 3f));
            float translateX = parent.resolvedStyle.translate.x;
            float availableWidth = parent.layout.width - anchor.x - translateX - RightGutter;
            float detailBottom = detailsArea.ChangeCoordinatesTo(parent, new Vector2(0f, detailsArea.layout.height)).y;
            VisualElement row = parent.parent;
            VisualElement taxonomy = row.Q(className: "narrow");
            float taxonomyBottom = taxonomy.ChangeCoordinatesTo(parent, new Vector2(0f, taxonomy.layout.height)).y;
            // A long taxonomy column already pushes the description down. Use the space alongside it.
            float rowBottomLimit = Mathf.Max(taxonomyBottom, detailBottom - descriptionSection.layout.height);
            float availableHeight = rowBottomLimit - anchor.y - LengthCaptionSpace;
            float height = Mathf.Min(viewport.layout.height * heightRatio,
                Mathf.Min(availableWidth / FrameAspectRatio, availableHeight));
            if (float.IsNaN(height) || height <= 0f) return;
            style.left = anchor.x;
            style.top = anchor.y;
            style.height = height;
            float width = height * FrameAspectRatio;
            style.width = width;
            // Center the title on the horizontal ruler without moving the illustration or rulers.
            heading.style.translate = new Translate(anchor.x + width * .5f
                - heading.layout.x - heading.layout.width * .5f, 0);
            // The illustration column is absolute, so reserve its space on the row itself.
            row.style.minHeight = anchor.y + height + LengthCaptionSpace;
            MarkDirtyRepaint();
        }

        private void DrawRuler(MeshGenerationContext context)
        {
            float height = contentRect.height, width = contentRect.width;
            if (height <= 0 || width <= 0) return;
            float step = height / VerticalTicks;
            var painter = context.painter2D;
            painter.strokeColor = resolvedStyle.color;
            painter.lineWidth = 1f;
            painter.BeginPath();
            Line(painter, 0, 0, 0, height);
            Line(painter, 0, height, width, height);
            for (int i = 1; i <= VerticalTicks; i++)
            {
                float y = height - i * step;
                Line(painter, 0, y, -TickLength(i), y);
            }
            for (int i = 1; i <= Mathf.FloorToInt(width / step); i++)
            {
                float x = i * step;
                Line(painter, x, height, x, height + TickLength(i));
            }
            painter.Stroke();
        }

        private static float TickLength(int index) => index % 5 == 0 ? 14f : 10f;
        private static void Line(Painter2D painter, float x1, float y1, float x2, float y2)
        {
            painter.MoveTo(new Vector2(x1, y1));
            painter.LineTo(new Vector2(x2, y2));
        }
    }
}
