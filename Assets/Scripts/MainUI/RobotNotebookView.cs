using UnityEngine;
using UnityEngine.UIElements;
using static AnimalGame.MainUI.SideHudCard;

namespace AnimalGame.MainUI
{
    internal sealed class RobotNotebookView
    {
        private const float SlideDuration = .44f;
        private const float FaultBlinkPeriod = 1.15f;
        private const float FaultBlinkDimTime = .20f;
        // Matching values hold the panel in place. The backstep makes it look like the mechanism retries.
        private static readonly AnimationCurve FaultedSlide = new(
            new Keyframe(0f, 0f),
            new Keyframe(.22f, .34f),
            new Keyframe(.36f, .34f),
            new Keyframe(.45f, .26f),
            new Keyframe(.63f, .78f),
            new Keyframe(.80f, .78f),
            new Keyframe(1f, 1f));
        private static readonly Color FrameCut = new(.015f, .021f, .021f, 1f);
        private static readonly Color FaultTrace = new(Gold.r, Gold.g, Gold.b, .42f);
        private static readonly Color CorruptText = new(Gold.r, Gold.g, Gold.b, .6f);
        private readonly VisualElement panel, tab, faultTraces, tabDamage;
        private readonly DpadGlyphElement openGlyph, closeGlyph;
        private readonly Label tabWord, tabFault, faultLog;
        private readonly FontDefinition font;
        private float slide;

        internal VisualElement Root { get; }

        internal RobotNotebookView(VisualElement root)
        {
            Root = root;
            font = FontDefinition.FromFont(Resources.Load<Font>("UI/Font/Orbitron-Regular"));
            tab = AddCard("RobotNotebookTab", TabWidth, TabHeight, isTab: true);
            openGlyph = new DpadGlyphElement { Direction = Vector2.left };
            SetRect(openGlyph, 9.5f, 18f, 39f, 39f);
            tab.Add(openGlyph);
            tabWord = AddNotebookLabel(tab, "G\nO\nA\nL", 12, 72, 34, 86, 15, Gold, true);
            tabFault = AddNotebookLabel(tab, "FAULT", 3, 173, 52, 20, 10, Gold);
            tabWord.style.unityTextAlign = tabFault.style.unityTextAlign = TextAnchor.UpperCenter;
            tabDamage = new VisualElement { name = "RobotNotebookTabDamage", pickingMode = PickingMode.Ignore };
            FillParent(tabDamage);
            tab.Add(tabDamage);
            AddFaultBlock(tabDamage, 0, 50, 12, 29, FrameCut);
            AddFaultBlock(tabDamage, 6, 50, 2, 17, Gold);
            AddFaultBlock(tabDamage, 6, 66, 15, 2, FaultTrace);
            AddFaultBlock(tabDamage, TabWidth - 11, 100, 11, 43, FrameCut);
            AddFaultBlock(tabDamage, TabWidth - 10, 107, 10, 2, Gold);
            AddFaultBlock(tabDamage, TabWidth - 10, 109, 2, 21, Gold);
            AddFaultBlock(tabDamage, TabWidth - 5, 137, 5, 2, FaultTrace);
            AddFaultBlock(tabDamage, 0, 156, 10, 13, FrameCut);
            AddFaultBlock(tabDamage, 4, 162, 15, 2, FaultTrace);
            AddFaultBlock(tabDamage, 30, 195, 18, 2, FaultTrace);

            panel = AddCard("RobotNotebookPanel", PanelWidth, PanelHeight, isTab: false);
            AddFaultBlock(panel, 0, 211, 8, 28, FrameCut);
            AddFaultBlock(panel, 5, 219, 2, 12, FaultTrace);
            AddFaultBlock(panel, PanelWidth - 8, 350, 8, 37, FrameCut);
            AddFaultBlock(panel, PanelWidth - 8, 351, 2, 12, FaultTrace);
            AddFaultBlock(panel, PanelWidth - 5, 374, 2, 9, FaultTrace);
            AddNotebookLabel(panel, "GOAL MODULE", 27, 31, 274, 38, 27, Gold, true)
                .name = "RobotNotebookHeader";
            closeGlyph = new DpadGlyphElement { Direction = Vector2.right };
            SetRect(closeGlyph, 291f, 31f, 34f, 34f);
            panel.Add(closeGlyph);
            AddLine(panel, 27, 97, 176, Divider);
            AddLine(panel, 213, 99, 36, FaultTrace);
            AddLine(panel, 262, 97, 66, Divider);

            var directive = AddNotebookLabel(panel, "HISTORY DIRECTIVE —<b>WRU-04-017</b>:", 27, 130, 301, 32, 14, Gold);
            directive.name = "RobotGoalModuleDirective";
            directive.enableRichText = true;
            var instruction = AddNotebookLabel(panel, "Locate, collect, and recycle scattered waste (SIZE: SMALL-MEDIEUM).",
                27, 174, 301, 116, 20, Color.white);
            instruction.name = "RobotGoalModuleInstruction";
            instruction.style.whiteSpace = WhiteSpace.Normal;

            AddNotebookLabel(panel, "......", 27, 326, 301, 30, 20, Muted);
            AddNotebookLabel(panel, ".........", 27, 359, 301, 30, 20, Muted);
            faultLog = AddNotebookLabel(panel, "SYSTEM FAULT...", 27, 420, 301, 39, 23, Gold, true);
            faultLog.name = "RobotGoalModuleFaultLog";

            var corruption = new VisualElement { name = "RobotGoalModuleCorruption", pickingMode = PickingMode.Ignore };
            FillParent(corruption);
            panel.Add(corruption);
            AddNotebookLabel(corruption, "#?//", 282, 17, 51, 18, 11, CorruptText);
            AddNotebookLabel(corruption, "[%]", 313, 62, 30, 17, 10, Muted);
            AddNotebookLabel(corruption, "## / 0x?F    [%_]", 27, 291, 214, 20, 16, CorruptText);
            AddNotebookLabel(corruption, "?/_+  #09", 192, 309, 130, 20, 14, Muted);
            AddNotebookLabel(corruption, "%?//    [##_]", 107, 337, 211, 18, 14, CorruptText);
            AddNotebookLabel(corruption, "[_?] // 00%%  +/", 143, 371, 184, 20, 14, Muted);
            AddNotebookLabel(corruption, "/#?=   [__//]", 27, 388, 157, 19, 14, CorruptText);

            faultTraces = new VisualElement { name = "RobotGoalModuleFaultTraces", pickingMode = PickingMode.Ignore };
            FillParent(faultTraces);
            faultTraces.style.opacity = 0f;
            panel.Add(faultTraces);
            AddFaultBlock(faultTraces, 266, 70, 54, 2, FaultTrace);
            AddFaultBlock(faultTraces, 278, 74, 47, 1, Divider);
            AddFaultBlock(faultTraces, 228, 455, 100, 2, FaultTrace);
            AddFaultBlock(faultTraces, 249, 460, 63, 1, Divider);
        }

        internal void Tick(bool open, bool visible, float unscaledDeltaTime, bool showControls, bool tabDamaged)
        {
            slide = visible ? Mathf.MoveTowards(slide, open ? 1f : 0f, unscaledDeltaTime / SlideDuration) : 0f;
            SetPresentation(slide, showTab: visible, showControls, tabDamaged);
        }

        internal void SetPresentation(float slideProgress, bool showTab, bool showControls, bool tabDamaged)
        {
            openGlyph.style.display = closeGlyph.style.display = showControls ? DisplayStyle.Flex : DisplayStyle.None;
            float openness = FaultedSlide.Evaluate(slideProgress);
            float tabOpacity = showTab ? 1f - openness : 0f;
            tab.style.display = tabOpacity > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            Vector2 size = Root.layout.size;
            float fit = ScreenFit(size);
            ShowPanel(openness, size, fit);
            if (tabOpacity <= 0f || !(fit > 0f)) return;
            PositionTab(tab, size, fit);
            ApplyTabDamage(tabDamaged, tabOpacity, fit);
        }

        private void ApplyTabDamage(bool damaged, float opacity, float fit)
        {
            tabDamage.style.display = damaged ? DisplayStyle.Flex : DisplayStyle.None;
            openGlyph.Damaged = damaged;

            float phase = Mathf.Repeat(Time.unscaledTime, 1.45f);
            bool drop = damaged && phase < .12f;
            bool retry = damaged && phase is >= .24f and < .34f;
            Vector2 shift = drop ? new Vector2(-9f, 2f) : retry ? new Vector2(5f, -2f) : Vector2.zero;
            tab.style.translate = new Translate(shift.x * fit, shift.y * fit);
            tab.style.opacity = opacity * (drop ? .47f : retry ? .78f : 1f);
            tabWord.style.translate = new Translate(drop ? 6f : damaged ? -2f : 0f, retry ? 2f : 0f);
            tabFault.style.opacity = drop ? .22f : 1f;
        }

        private void ShowPanel(float openness, Vector2 size, float fit)
        {
            panel.style.display = openness > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            if (openness <= 0f || !(fit > 0f)) return;

            PositionPanel(panel, size, fit, openness);
            float now = Time.unscaledTime;
            float phase = Mathf.Repeat(now, 4f);
            bool flicker = (phase >= .76f && phase < .85f) || (phase >= .94f && phase < 1.04f);
            faultTraces.style.opacity = flicker ? 1f : 0f;
            faultLog.style.opacity = Mathf.Repeat(now, FaultBlinkPeriod) < FaultBlinkDimTime ? .16f : 1f;
        }

        private VisualElement AddCard(string name, float width, float height, bool isTab)
        {
            var card = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            SetRect(card, 0, 0, width, height);
            card.style.transformOrigin = new TransformOrigin(0, 0, 0);
            card.style.display = DisplayStyle.None;
            var frame = new PanelFrame { IsTab = isTab };
            FillParent(frame);
            card.Add(frame);
            Root.Add(card);
            return card;
        }

        private Label AddNotebookLabel(VisualElement parent, string text, float x, float y, float width,
            float height, int fontSize, Color color, bool bold = false)
        {
            Label label = AddLabel(parent, text, x, y, width, height, fontSize, color, bold);
            label.style.unityFontDefinition = font;
            return label;
        }

        private static void AddFaultBlock(VisualElement parent, float x, float y, float width, float height, Color color)
        {
            var block = new VisualElement { pickingMode = PickingMode.Ignore };
            SetRect(block, x, y, width, height);
            block.style.backgroundColor = color;
            parent.Add(block);
        }

    }
}
