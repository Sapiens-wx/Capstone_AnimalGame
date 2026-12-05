using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    internal static class GameMenuRow
    {
        internal const float FontSize = 62f;
        private static readonly string SelectionDash = $"<color=#{ColorUtility.ToHtmlStringRGB(HudDrawing.Yellow)}>-</color>";

        internal static void Apply(Label row, string caption, bool selected, bool confirmed, int distance,
            bool yellowWhenSelected = false)
        {
            row.EnableInClassList("pause-menu-item--selected", selected);
            row.EnableInClassList("pause-menu-item--confirmed", confirmed);
            row.text = selected ? $"{SelectionDash}{caption}{SelectionDash}" : caption;
            Color color = confirmed || (selected && yellowWhenSelected) ? HudDrawing.Yellow : Color.white;
            color.a = confirmed ? 1f : Mathf.Clamp01(1f - .16f * distance);
            row.style.color = color;
        }
    }
}
