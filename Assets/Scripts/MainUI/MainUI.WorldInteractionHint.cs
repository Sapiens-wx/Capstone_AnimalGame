using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    public sealed partial class MainUI
    {
        internal bool TryPlaceBottomLeftInteractionHint(VisualElement prompt)
        {
            if (IsPauseMenuActive) return prompt.parent == stage;
            if (BlocksGameplay || stage == null || stage.panel == null) return false;

            if (prompt.parent != stage) stage.Add(prompt);
            prompt.style.left = 70f * fit;
            prompt.style.bottom = 42f * fit;
            prompt.style.scale = new Scale(new Vector3(fit, fit, 1f));
            prompt.style.display = DisplayStyle.Flex;
            return true;
        }

        internal bool TryPlaceInteractionHint(VisualElement prompt, Vector3 screenPoint, bool ownsGameplayInput = false) =>
            TryPlaceInteractionHint(prompt, screenPoint, new Vector2(0f, -12f), ownsGameplayInput, bottomCentered: true);

        internal bool TryPlaceInteractionHint(VisualElement prompt, Vector3 screenPoint, Vector2 designOffset,
            bool ownsGameplayInput = false, bool bottomCentered = false)
        {
            // Leave existing hints in place so their pause fade can finish without changing their layout.
            if (IsPauseMenuActive) return prompt.parent == stage;
            if ((BlocksGameplay && !ownsGameplayInput)
                || stage == null || stage.panel == null || screenPoint.z <= 0f
                || !TryGetRingScreenGeometry(out Vector2 center, out float radius)
                || ((Vector2)screenPoint - center).sqrMagnitude > radius * radius)
                return false;

            if (prompt.parent != stage) stage.Add(prompt);
            Vector2 panelPoint = RuntimePanelUtils.ScreenToPanel(stage.panel,
                new Vector2(screenPoint.x, Screen.height - screenPoint.y));
            Vector2 local = stage.WorldToLocal(panelPoint) + designOffset * fit;
            if (bottomCentered && prompt.layout.width > 0f && prompt.layout.height > 0f)
            {
                float halfWidth = prompt.layout.width * fit * .5f;
                local.x = Mathf.Clamp(local.x, halfWidth, stage.contentRect.width - halfWidth);
                local.y = Mathf.Clamp(local.y, prompt.layout.height * fit, stage.contentRect.height);
            }
            prompt.style.left = local.x;
            prompt.style.top = local.y;
            prompt.style.scale = new Scale(new Vector3(fit, fit, 1f));
            prompt.style.display = DisplayStyle.Flex;
            return true;
        }
    }
}
