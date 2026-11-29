using AnimalGame.Animals.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    [UxmlElement]
    public partial class DpadHoldHintElement : VisualElement
    {
        private readonly DpadGlyphElement glyph;
        private readonly ArchiveHoldCircleElement progress;
        private readonly Label caption;

        public DpadHoldHintElement()
        {
            pickingMode = PickingMode.Ignore;
            glyph = new DpadGlyphElement();
            SideHudCard.FillParent(glyph);
            Add(glyph);
            progress = new ArchiveHoldCircleElement { pickingMode = PickingMode.Ignore };
            progress.style.position = Position.Absolute;
            progress.style.left = progress.style.top = 0;
            progress.style.right = progress.style.bottom = 0;
            progress.style.scale = new Scale(new Vector3(1.2f, 1.2f, 1f));
            progress.style.translate = new Translate(1f, -1f);
            Add(progress);
            caption = new Label { pickingMode = PickingMode.Ignore };
            caption.AddToClassList("dpad-hold-caption");
            Add(caption);
        }

        public void SetState(Vector2 held, float holdProgress, string text)
        {
            glyph.Direction = held;
            progress.Progress = holdProgress;
            if (text != null) caption.text = text;
        }
    }

    [UxmlElement]
    public partial class DpadGlyphElement : VisualElement
    {
        private Vector2 direction;
        private bool oppositeDirections;
        private bool damaged;

        internal bool Damaged
        {
            get => damaged;
            set
            {
                if (damaged == value) return;
                damaged = value;
                MarkDirtyRepaint();
            }
        }

        [UxmlAttribute]
        public Vector2 Direction
        {
            get => direction;
            set
            {
                if (direction == value) return;
                direction = value;
                MarkDirtyRepaint();
            }
        }

        [UxmlAttribute]
        public bool OppositeDirections
        {
            get => oppositeDirections;
            set
            {
                if (oppositeDirections == value) return;
                oppositeDirections = value;
                MarkDirtyRepaint();
            }
        }

        public DpadGlyphElement()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        private void Draw(MeshGenerationContext context)
        {
            var painter = context.painter2D;
            float scale = Mathf.Min(contentRect.width, contentRect.height) / 140f;
            painter.lineWidth = 6f * scale;
            for (int i = 0; i < 4; i++)
            {
                float angle = i * Mathf.PI * .5f;
                Vector2 x = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * scale;
                Vector2 y = new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle)) * scale;
                float input = i switch
                {
                    0 => direction.y,
                    1 => direction.x,
                    2 => -direction.y,
                    _ => -direction.x
                };
                bool pressed = (oppositeDirections ? Mathf.Abs(input) : input) > .1f;
                bool brokenRim = damaged && i % 2 == 0;
                Vector2 centre = contentRect.center;
                if (damaged) centre += x * (i % 2 == 0 ? 13f : -5f) + y * (pressed ? -5f : 7f);
                painter.strokeColor = pressed ? HudDrawing.Yellow : new Color(1, 1, 1, .3f);
                painter.BeginPath();
                painter.MoveTo(centre - x * 12 - y * 52);
                if (brokenRim) painter.MoveTo(centre + x * 12 - y * 52);
                else painter.LineTo(centre + x * 12 - y * 52);
                painter.LineTo(centre + x * 12 - y * 26);
                painter.LineTo(centre - y * 14);
                painter.LineTo(centre - x * 12 - y * 26);
                if (brokenRim) painter.LineTo(centre - x * 12 - y * 52);
                else painter.ClosePath();
                painter.Stroke();
            }
        }
    }
}
