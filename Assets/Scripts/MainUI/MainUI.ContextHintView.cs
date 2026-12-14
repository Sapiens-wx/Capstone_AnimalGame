using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    public sealed partial class MainUI
    {
        private enum HintKeyMotion { None, Tap, Hold, Orbit }

        // Use the same rows and stick arrows as the opening and recovery lessons.
        // The list only grows to the longest page of controls that has been shown.
        private sealed class ContextHintView : VisualElement
        {
            private sealed class Row : VisualElement
            {
                private readonly Label key = new(), action = new();
                private readonly VisualElement arrow = new(), stickBase = new();
                private readonly DpadGlyphElement pad = new();
                private HintKeyMotion motion;
                private float motionStart;

                internal Row()
                {
                    AddToClassList("driving-control");
                    key.AddToClassList("driving-control-key");
                    key.usageHints = UsageHints.DynamicTransform;
                    stickBase.AddToClassList("driving-control-key");
                    stickBase.AddToClassList("driving-control-stick");
                    stickBase.AddToClassList("stick-hint-base");
                    action.AddToClassList("driving-control-action");
                    pad.AddToClassList("driving-control-dpad");
                    arrow.AddToClassList("recovery-stick-direction");
                    arrow.generateVisualContent += DrawRecoveryArrow;
                    Add(key);
                    Add(pad);
                    Add(arrow);
                    Add(action);
                    pickingMode = key.pickingMode = stickBase.pickingMode = pad.pickingMode = arrow.pickingMode =
                        action.pickingMode = PickingMode.Ignore;
                }

                internal void Set(string input, string text, Vector2 direction, Vector2 dpad,
                    HintKeyMotion nextMotion, bool appearing)
                {
                    if (appearing || style.display.value == DisplayStyle.None || motion != nextMotion)
                    {
                        motion = nextMotion;
                        motionStart = Time.unscaledTime;
                        key.style.scale = StyleKeyword.Null;
                        key.style.translate = StyleKeyword.Null;
                        bool orbit = motion == HintKeyMotion.Orbit;
                        EnableInClassList("orbit-control", orbit);
                        if (orbit && key.parent != stickBase)
                        {
                            Insert(0, stickBase);
                            stickBase.Add(key);
                        }
                        else if (!orbit && key.parent == stickBase)
                        {
                            Insert(0, key);
                            stickBase.RemoveFromHierarchy();
                        }
                    }
                    style.display = DisplayStyle.Flex;
                    key.style.display = input != null ? DisplayStyle.Flex : DisplayStyle.None;
                    if (input != null && key.text != input)
                    {
                        key.text = input;
                        key.EnableInClassList("driving-control-stick", input.Length == 1);
                        key.EnableInClassList("driving-control-key-wide", input.Length > 2);
                    }
                    pad.style.display = dpad != Vector2.zero ? DisplayStyle.Flex : DisplayStyle.None;
                    pad.Direction = dpad;
                    SetRecoveryArrow(arrow, direction);
                    action.text = text;

                    float elapsed = Time.unscaledTime - motionStart;
                    switch (motion)
                    {
                        case HintKeyMotion.Tap: AnimateHintPress(key, elapsed % HintTapInterval); break;
                        case HintKeyMotion.Hold: AnimateHintHold(key, elapsed); break;
                        case HintKeyMotion.Orbit: AnimateHintStickOrbit(key, elapsed); break;
                    }
                }
            }

            private readonly List<Row> rows = new();
            private int count;
            private VisualElement pullFill;
            internal bool HasRows => count > 0;

            internal ContextHintView()
            {
                name = "ContextHints";
                pickingMode = PickingMode.Ignore;
                AddToClassList("opening-control-hint");
            }

            internal void Begin()
            {
                count = 0;
                if (pullFill != null) pullFill.parent.style.display = DisplayStyle.None;
            }

            internal void Line(string input, string text, Vector2 direction = default, Vector2 dpad = default,
                HintKeyMotion motion = HintKeyMotion.None)
            {
                if (count == rows.Count)
                {
                    var row = new Row();
                    rows.Add(row);
                    Add(row);
                }
                rows[count++].Set(input, text, direction, dpad, motion, style.display.value == DisplayStyle.None);
            }

            internal void PullProgress(float progress)
            {
                if (pullFill == null)
                {
                    var track = new VisualElement { pickingMode = PickingMode.Ignore };
                    track.AddToClassList("recovery-effort-track");
                    pullFill = new VisualElement { pickingMode = PickingMode.Ignore };
                    pullFill.AddToClassList("recovery-effort-fill");
                    track.Add(pullFill);
                    rows[count - 1].Add(track);
                }
                pullFill.parent.style.display = DisplayStyle.Flex;
                pullFill.style.width = Length.Percent(progress * 100f);
            }

            internal void Present(float fit, bool photo, bool balance)
            {
                style.display = HasRows ? DisplayStyle.Flex : DisplayStyle.None;
                if (!HasRows) return;
                for (int i = count; i < rows.Count; i++) rows[i].style.display = DisplayStyle.None;
                style.marginLeft = (photo ? 486f : 125f) * fit;
                style.marginTop = (balance ? -20f : count > 3 ? -count * 20f : photo ? 110f : 54f) * fit;
                style.scale = new Scale(new Vector3(fit, fit, 1f));
            }
        }

        private VisualElement socketArrow;
        private Vector3 socketPoint, insertionAxis;
        private int socketFrame = -1;

        internal void IndicateSocketSide(Vector3 position, Vector3 axis)
        {
            socketPoint = position;
            insertionAxis = axis;
            socketFrame = Time.frameCount;
        }

        private void ShowSocketSide(Camera camera)
        {
            if (socketArrow == null)
            {
                socketArrow = new VisualElement { name = "SocketApproach", pickingMode = PickingMode.Ignore };
                socketArrow.style.position = Position.Absolute;
                socketArrow.style.width = socketArrow.style.height = 24f;
                socketArrow.style.translate = new Translate(Length.Percent(-50f), Length.Percent(-50f));
                socketArrow.generateVisualContent += DrawRecoveryArrow;
            }
            Vector3 screen = camera.WorldToScreenPoint(socketPoint);
            Vector2 axis = ((Vector2)(camera.WorldToScreenPoint(socketPoint + insertionAxis) - screen)).normalized;
            if (TryPlaceInteractionHint(socketArrow, screen, new Vector2(-axis.x, axis.y) * 22f))
                SetRecoveryArrow(socketArrow, axis);
        }

        private void MarkMissingHand(Camera camera, Vector2 hand)
        {
            if (missingHandRing == null)
            {
                missingHandRing = new VisualElement { name = "MissingClaw", pickingMode = PickingMode.Ignore };
                var style = missingHandRing.style;
                style.position = Position.Absolute;
                style.width = style.height = 32f;
                style.borderTopWidth = style.borderBottomWidth = style.borderLeftWidth = style.borderRightWidth = 2f;
                style.borderTopColor = style.borderBottomColor = style.borderLeftColor = style.borderRightColor = HudDrawing.Yellow;
                style.borderTopLeftRadius = style.borderTopRightRadius =
                    style.borderBottomLeftRadius = style.borderBottomRightRadius = 16f;
                style.translate = new Translate(Length.Percent(-50f), Length.Percent(-50f));
            }
            TryPlaceInteractionHint(missingHandRing, camera.WorldToScreenPoint(hand), Vector2.zero);
        }
    }
}
