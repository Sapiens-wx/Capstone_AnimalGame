using System;
using AnimalGame.RobotMap;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.Animals.UI
{
    public sealed class ArchiveButtonFeedback
    {
        private readonly VisualElement root;
        private readonly PhotoUnlockPulse ripple;
        private readonly IVisualElementScheduledItem animation;
        private VisualElement badge;
        private Action pendingAction;
        private float started, scaleWeight;
        private bool showRipple, scaleBadge, waitingForLayout;
        private StyleScale originalScale;
        private Vector2 rippleCenter;
        private float minimumRadius;
        public bool IsPlaying => badge != null;
        public bool IsWaitingForAction => pendingAction != null;

        public ArchiveButtonFeedback(VisualElement root)
        {
            this.root = root;
            ripple = new PhotoUnlockPulse { name = "archive-button-ripple" };
            root.Add(ripple);
            animation = root.schedule.Execute(Tick).Every(16);
            animation.Pause();
            root.RegisterCallback<DetachFromPanelEvent>(_ => Stop());
            root.Query(className: "photo-action-underline").ForEach(line =>
                line.generateVisualContent += context =>
                {
                    var painter = context.painter2D;
                    painter.strokeColor = Color.white;
                    painter.lineWidth = 1f;
                    painter.BeginPath();
                    float y = line.contentRect.yMax - .5f;
                    painter.MoveTo(new Vector2(0, y));
                    painter.LineTo(new Vector2(line.contentRect.width, y));
                    painter.Stroke();
                });
        }

        private VisualElement FindBadge(Button button) => button.Q(className: "photo-action-circle")
            ?? button.Q(className: "key-badge") ?? button.Q(className: "neighbor-key");

        public void Run(string buttonName, Action action, bool emitRipple = true)
        {
            if (IsWaitingForAction) return;
            var button = root.Q<Button>(buttonName);
            if (!button.enabledInHierarchy) return;
            Run(FindBadge(button), action, emitRipple: emitRipple);
        }

        internal void Run(VisualElement target, Action action, float scaleWeight = 1f, bool emitRipple = true)
        {
            if (IsWaitingForAction) return;
            if (target == null || !(target.worldBound.width > 0)) { action?.Invoke(); return; }
            Start(target, action, scaleWeight, emitRipple);
            CaptureAnchor(Mathf.Min(target.layout.width * .5f - 2f, 50f));
            Tick();
            animation.Resume();
        }

        internal void Pulse(VisualElement target, float scaleWeight)
        {
            if (IsWaitingForAction || target == null) return;
            Start(target, null, scaleWeight, emitRipple: true);
            waitingForLayout = true;
            animation.Resume();
        }

        private void Start(VisualElement target, Action action, float weight, bool emitRipple)
        {
            Stop();
            badge = target;
            originalScale = target.style.scale;
            showRipple = emitRipple; scaleBadge = true;
            scaleWeight = weight;
            pendingAction = action;
            started = Time.unscaledTime;
        }

        private void CaptureAnchor(float radius)
        {
            rippleCenter = badge.ChangeCoordinatesTo(ripple, badge.layout.size * .5f);
            minimumRadius = radius;
        }

        public void RunAfterSuccess(string buttonName, Action action)
        {
            var target = FindBadge(root.Q<Button>(buttonName));
            Vector2 center = target.ChangeCoordinatesTo(ripple, target.layout.size * .5f);
            float radius = target.layout.width * .5f - 2f;
            action();
            Stop();
            badge = target; rippleCenter = center; minimumRadius = radius;
            showRipple = true; scaleBadge = false;
            started = Time.unscaledTime;
            Tick(); animation.Resume();
        }

        private void Tick()
        {
            float elapsed = Time.unscaledTime - started;
            if (waitingForLayout)
            {
                if (badge.panel != root.panel || elapsed >= PhotoUnlockPulse.RippleSeconds)
                {
                    Stop();
                    return;
                }
                if (!(badge.worldBound.width > 0f && badge.worldBound.height > 0f)) return;
                CaptureAnchor(Mathf.Clamp(Mathf.Min(badge.layout.width, badge.layout.height) * .5f - 2f, 8f, 38f));
                waitingForLayout = false;
                started = Time.unscaledTime;
                elapsed = 0f;
            }
            if (pendingAction != null && elapsed >= PhotoUnlockPulse.ActionDelaySeconds)
            {
                Action action = pendingAction; pendingAction = null;
                action();
                if (badge == null) return;
            }
            bool active = PhotoUnlockPulse.EvaluatePress(elapsed, out float scale, out float expansion);
            if (scaleBadge) badge.style.scale = new Scale(Vector3.one * Mathf.Lerp(1f, scale, scaleWeight));
            if (!active)
            {
                Stop();
                return;
            }
            ripple.style.display = showRipple ? DisplayStyle.Flex : DisplayStyle.None;
            if (showRipple) ripple.SetPulse(rippleCenter, minimumRadius, PhotoUnlockPulse.MaximumRadius, expansion);
        }

        public void Stop()
        {
            animation.Pause();
            if (badge != null && scaleBadge) badge.style.scale = originalScale;
            badge = null; pendingAction = null;
            waitingForLayout = false;
            ripple.style.display = DisplayStyle.None;
        }
    }
}
