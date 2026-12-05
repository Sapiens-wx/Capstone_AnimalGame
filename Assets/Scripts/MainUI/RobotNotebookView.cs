using System.Collections.Generic;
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
        private const float EraseInterval = .016f;
        private const float RebuildDelay = .24f;
        private const float TypeInterval = .13f;
        private const float FinishedHold = .32f;
        private const float TabTitleWidth = 198f;
        private const float TabTitleHeight = 36f;
        private const float GoalTitleCenter = 100f;
        internal const string ReprogrammedTitle = "NOTEBOOK";
        private const string ReprogrammedContent = "?ME?";
        private const string LegacyDirective = "HISTORY DIRECTIVE —WRU-04-017:";
        private const string FormattedDirective = "HISTORY DIRECTIVE —<b>WRU-04-017</b>:";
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
        private readonly VisualElement panel, tab, tabClip, faultTraces, tabDamage, faultDecoration, cleanDivider;
        private readonly PanelFrame panelFrame, tabFrame;
        private readonly DpadGlyphElement closeGlyph;
        private readonly Label tabWord, tabFault, header, content, directive, faultLog;
        private readonly FontDefinition font;
        private readonly List<(Label label, string text)> legacyLines = new();
        private int legacyCharacterCount;
        private string savedContent;
        private float slide;
        private bool cleanDesign;

        internal VisualElement Root { get; }
        internal bool IsFullyOpen => slide >= 1f;

        internal RobotNotebookView(VisualElement root, HudFrameElement hudFrame, bool reprogrammed,
            IReadOnlyList<string> notebookEntries)
        {
            Root = root;
            font = FontDefinition.FromFont(Resources.Load<Font>("UI/Font/Orbitron-Regular"));
            (tab, tabFrame) = AddCard(hudFrame, "RobotNotebookTab", TabWidth, TabHeight, isTab: true);
            tabClip = new VisualElement { name = "RobotNotebookTabClip", pickingMode = PickingMode.Ignore };
            FillParent(tabClip);
            tabClip.style.overflow = Overflow.Hidden;
            tab.parent.Insert(tab.parent.IndexOf(tab), tabClip);
            tabClip.Add(tab);
            tabWord = AddNotebookLabel(tab, "GOAL", (TabWidth - TabTitleWidth) * .5f,
                GoalTitleCenter - TabTitleHeight * .5f, TabTitleWidth, TabTitleHeight, 26, Gold, true);
            tabWord.name = "RobotNotebookTabTitle";
            tabWord.style.unityTextAlign = TextAnchor.MiddleCenter;
            tabWord.style.whiteSpace = WhiteSpace.NoWrap;
            tabWord.style.rotate = new Rotate(-90f);
            tabFault = AddNotebookLabel(tab, "FAULT", 3, 173, 52, 20, 10, Gold);
            tabFault.style.unityTextAlign = TextAnchor.UpperCenter;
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

            (panel, panelFrame) = AddCard(hudFrame, "RobotNotebookPanel", PanelWidth, PanelHeight, isTab: false);
            faultDecoration = new VisualElement { pickingMode = PickingMode.Ignore };
            FillParent(faultDecoration);
            panel.Add(faultDecoration);
            AddFaultBlock(faultDecoration, 0, 211, 8, 28, FrameCut);
            AddFaultBlock(faultDecoration, 5, 219, 2, 12, FaultTrace);
            AddFaultBlock(faultDecoration, PanelWidth - 8, 350, 8, 37, FrameCut);
            AddFaultBlock(faultDecoration, PanelWidth - 8, 351, 2, 12, FaultTrace);
            AddFaultBlock(faultDecoration, PanelWidth - 5, 374, 2, 9, FaultTrace);
            AddLine(faultDecoration, 27, 97, 176, Divider);
            AddLine(faultDecoration, 213, 99, 36, FaultTrace);
            AddLine(faultDecoration, 262, 97, 66, Divider);

            cleanDivider = new VisualElement { pickingMode = PickingMode.Ignore };
            FillParent(cleanDivider);
            cleanDivider.style.display = DisplayStyle.None;
            panel.Add(cleanDivider);
            AddLine(cleanDivider, 27, 97, 301, Divider);
            AddFaultBlock(cleanDivider, 27, 96, 55, 2, Gold);

            header = AddLegacyText(panel, "GOAL MODULE", 27, 31, 254, 49, 27, Gold, true);
            header.name = "RobotNotebookHeader";
            closeGlyph = new DpadGlyphElement { Direction = Vector2.left };
            SetRect(closeGlyph, 291f, 31f, 34f, 34f);
            panel.Add(closeGlyph);

            content = AddNotebookLabel(panel, string.Empty, 27, 130, 301, PanelHeight - 150, 22, Color.white);
            content.name = "RobotNotebookContent";
            content.enableRichText = false;
            content.style.whiteSpace = WhiteSpace.Normal;

            var corruption = new VisualElement { name = "RobotGoalModuleCorruption", pickingMode = PickingMode.Ignore };
            FillParent(corruption);
            panel.Add(corruption);
            AddLegacyText(corruption, "#?//", 282, 17, 51, 18, 11, CorruptText);
            AddLegacyText(corruption, "[%]", 313, 62, 30, 17, 10, Muted);

            directive = AddLegacyText(panel, LegacyDirective, 27, 130, 301, 32, 14, Gold);
            directive.name = "RobotGoalModuleDirective";
            directive.enableRichText = true;
            var instruction = AddLegacyText(panel, "Locate, collect, and recycle scattered waste (SIZE: SMALL-MEDIEUM).",
                27, 174, 301, 116, 20, Color.white);
            instruction.name = "RobotGoalModuleInstruction";
            instruction.style.whiteSpace = WhiteSpace.Normal;

            AddLegacyText(corruption, "## / 0x?F    [%_]", 27, 291, 214, 20, 16, CorruptText);
            AddLegacyText(corruption, "?/_+  #09", 192, 309, 130, 20, 14, Muted);
            AddLegacyText(panel, "......", 27, 326, 301, 30, 20, Muted);
            AddLegacyText(corruption, "%?//    [##_]", 107, 337, 211, 18, 14, CorruptText);
            AddLegacyText(panel, ".........", 27, 359, 301, 30, 20, Muted);
            AddLegacyText(corruption, "[_?] // 00%%  +/", 143, 371, 184, 20, 14, Muted);
            AddLegacyText(corruption, "/#?=   [__//]", 27, 388, 157, 19, 14, CorruptText);
            faultLog = AddLegacyText(panel, "SYSTEM FAULT...", 27, 420, 301, 39, 23, Gold, true);
            faultLog.name = "RobotGoalModuleFaultLog";

            faultTraces = new VisualElement { name = "RobotGoalModuleFaultTraces", pickingMode = PickingMode.Ignore };
            FillParent(faultTraces);
            faultTraces.style.opacity = 0f;
            faultDecoration.Add(faultTraces);
            AddFaultBlock(faultTraces, 266, 70, 54, 2, FaultTrace);
            AddFaultBlock(faultTraces, 278, 74, 47, 1, Divider);
            AddFaultBlock(faultTraces, 228, 455, 100, 2, FaultTrace);
            AddFaultBlock(faultTraces, 249, 460, 63, 1, Divider);

            SetReprogrammed(reprogrammed, notebookEntries);
        }

        internal void SetReprogrammed(bool reprogrammed, IReadOnlyList<string> notebookEntries)
        {
            SetLegacyCharacters(reprogrammed ? 0 : legacyCharacterCount);
            SetCleanDesign(reprogrammed);
            if (reprogrammed) header.text = ReprogrammedTitle;
            savedContent = reprogrammed ? ReprogrammedContent : string.Empty;
            if (reprogrammed && notebookEntries.Count > 0)
                savedContent += "\n" + string.Join("\n", notebookEntries);
            content.text = savedContent;
        }

        internal bool ApplyRewrite(float elapsed, string appendedEntry)
        {
            if (appendedEntry != null)
            {
                int length = Mathf.Min(appendedEntry.Length, 1 + Mathf.FloorToInt(elapsed / TypeInterval));
                if (content.text.Length != savedContent.Length + 1 + length)
                    content.text = savedContent + "\n" + appendedEntry.Substring(0, length);
                return elapsed >= (appendedEntry.Length - 1) * TypeInterval + FinishedHold;
            }

            float typingTime = elapsed - legacyCharacterCount * EraseInterval - RebuildDelay;
            if (!cleanDesign)
            {
                int remaining = Mathf.Max(0, legacyCharacterCount - Mathf.FloorToInt(elapsed / EraseInterval));
                SetLegacyCharacters(remaining);
            }
            if (typingTime < 0f) return false;

            SetCleanDesign(true);
            int typed = 1 + Mathf.FloorToInt(typingTime / TypeInterval);
            int titleLength = Mathf.Min(ReprogrammedTitle.Length, typed);
            int contentLength = Mathf.Clamp(typed - ReprogrammedTitle.Length, 0, ReprogrammedContent.Length);
            if (header.text.Length != titleLength) header.text = ReprogrammedTitle.Substring(0, titleLength);
            if (content.text.Length != contentLength) content.text = ReprogrammedContent.Substring(0, contentLength);
            return typingTime >= (ReprogrammedTitle.Length + ReprogrammedContent.Length - 1) * TypeInterval + FinishedHold;
        }

        private void SetLegacyCharacters(int remaining)
        {
            faultDecoration.style.opacity = Mathf.Clamp01(remaining / 25f);
            // Keep the shared directive bold until its turn to be erased.
            foreach (var (label, text) in legacyLines)
            {
                int count = Mathf.Clamp(remaining, 0, text.Length);
                if (label == directive && count == text.Length)
                    label.text = FormattedDirective;
                else if (label.text.Length != count)
                    label.text = count == text.Length ? text : text.Substring(0, count);
                remaining -= count;
            }
        }

        private void SetCleanDesign(bool clean)
        {
            if (cleanDesign == clean) return;
            cleanDesign = clean;
            tabFrame.WhiteOutline = panelFrame.WhiteOutline = clean;
            if (clean) closeGlyph.style.display = DisplayStyle.None;
            faultDecoration.style.display = clean ? DisplayStyle.None : DisplayStyle.Flex;
            cleanDivider.style.display = clean ? DisplayStyle.Flex : DisplayStyle.None;
            header.style.fontSize = clean ? 36 : 27;
            tabWord.text = clean ? ReprogrammedTitle : "GOAL";
            tabWord.style.top = (clean ? TabHeight * .5f : GoalTitleCenter) - TabTitleHeight * .5f;
            tabFault.style.display = clean ? DisplayStyle.None : DisplayStyle.Flex;
        }

        internal void Tick(bool open, bool visible, float unscaledDeltaTime, bool showControls, bool tabDamaged)
        {
            slide = visible ? Mathf.MoveTowards(slide, open ? 1f : 0f, unscaledDeltaTime / SlideDuration) : 0f;
            SetPresentation(slide, showTab: visible, showControls, tabDamaged);
        }

        internal void SetPresentation(float slideProgress, bool showTab, bool showControls, bool tabDamaged)
        {
            closeGlyph.style.display = showControls && !cleanDesign ? DisplayStyle.Flex : DisplayStyle.None;
            float openness = cleanDesign ? Mathf.SmoothStep(0f, 1f, slideProgress) : FaultedSlide.Evaluate(slideProgress);
            Vector2 size = Root.layout.size;
            float fit = ScreenFit(size);
            ShowPanel(openness, size, fit);
            bool visible = showTab && openness < 1f;
            tab.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible || !(fit > 0f)) return;

            PositionTab(tab, size, fit, retractProgress: openness);
            tabClip.style.right = size.x - PanelLeft(size, fit, openness);
            ApplyTabDamage(tabDamaged && !cleanDesign, fit, animate: openness <= 0f);
        }

        private void ApplyTabDamage(bool damaged, float fit, bool animate)
        {
            tabDamage.style.display = damaged ? DisplayStyle.Flex : DisplayStyle.None;

            float phase = Mathf.Repeat(Time.unscaledTime, 1.45f);
            bool drop = damaged && animate && phase < .12f;
            bool retry = damaged && animate && phase is >= .24f and < .34f;
            Vector2 shift = drop ? new Vector2(-9f, 2f) : retry ? new Vector2(5f, -2f) : Vector2.zero;
            tab.style.translate = new Translate(shift.x * fit, shift.y * fit);
            tab.style.opacity = drop ? .47f : retry ? .78f : 1f;
            tabWord.style.translate = new Translate(drop ? 6f : damaged ? -2f : 0f, retry ? 2f : 0f);
            tabFault.style.opacity = drop ? .22f : 1f;
        }

        private void ShowPanel(float openness, Vector2 size, float fit)
        {
            panel.style.display = openness > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            if (openness <= 0f || !(fit > 0f)) return;

            PositionPanel(panel, size, fit, openness);
            if (cleanDesign) return;
            float now = Time.unscaledTime;
            float phase = Mathf.Repeat(now, 4f);
            bool flicker = (phase >= .76f && phase < .85f) || (phase >= .94f && phase < 1.04f);
            faultTraces.style.opacity = flicker ? 1f : 0f;
            faultLog.style.opacity = Mathf.Repeat(now, FaultBlinkPeriod) < FaultBlinkDimTime ? .16f : 1f;
        }

        private static (VisualElement card, PanelFrame frame) AddCard(HudFrameElement hudFrame, string name,
            float width, float height, bool isTab)
        {
            var card = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            SetRect(card, 0, 0, width, height);
            card.style.transformOrigin = new TransformOrigin(0, 0, 0);
            card.style.display = DisplayStyle.None;
            var frame = new PanelFrame { IsTab = isTab };
            FillParent(frame);
            card.Add(frame);
            var stage = hudFrame.parent;
            stage.Insert(stage.IndexOf(hudFrame), card);
            return (card, frame);
        }

        private Label AddLegacyText(VisualElement parent, string text, float x, float y, float width,
            float height, int fontSize, Color color, bool bold = false)
        {
            Label label = AddNotebookLabel(parent, text, x, y, width, height, fontSize, color, bold);
            legacyLines.Add((label, text));
            legacyCharacterCount += text.Length;
            return label;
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
