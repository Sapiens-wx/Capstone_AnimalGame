using AnimalGame.MapTest;
using UnityEngine;
using UnityEngine.UIElements;
using GameMainUI = AnimalGame.MainUI.MainUI;

namespace AnimalGame.Interaction
{
    [DefaultExecutionOrder(300)]
    [DisallowMultipleComponent]
    public sealed class WorldInteractionHint : MonoBehaviour
    {
        [SerializeField] private string keyLabel = "A";
        [SerializeField] private string actionLabel = "INTERACT";
        private VisualElement prompt;
        private string secondKey, secondAction;
        private bool ownsGameplayInput, bottomLeft, showPrimaryKey = true;

        internal void SetPrompt(string key, string label, bool bottomLeft, string alternateKey = null, string alternateAction = null)
        {
            keyLabel = key;
            SetActionLabel(label, alternateKey, alternateAction, showKey: key != null, bottomLeft: bottomLeft);
        }

        internal void SetActionLabel(string label, string alternateKey = null, string alternateAction = null,
            bool ownsInput = false, bool showKey = true, bool bottomLeft = false)
        {
            actionLabel = label;
            secondKey = alternateKey;
            secondAction = alternateAction;
            ownsGameplayInput = ownsInput;
            showPrimaryKey = showKey;
            this.bottomLeft = bottomLeft;
            prompt?.RemoveFromHierarchy();
            prompt = null;
        }

        public static void ReplaceLegacyPrompt(GameObject anchor)
        {
            if (anchor.TryGetComponent(out TextMesh text))
                text.GetComponent<MeshRenderer>().enabled = false;
            anchor.AddComponent<WorldInteractionHint>();
        }

        private void LateUpdate()
        {
            GameMainUI hud = GameMainUI.Active;
            if (hud != null && hud.gameObject.scene == gameObject.scene)
            {
                if (bottomLeft)
                {
                    if (hud.TryPlaceBottomLeftInteractionHint(prompt ??= CreatePrompt())) return;
                }
                else
                {
                    var bootstrap = HeightMapPlayerSceneBootstrap.inst;
                    if (bootstrap != null && bootstrap.gameObject.scene == gameObject.scene && bootstrap.mapCamera != null)
                    {
                        Vector3 screenPoint = bootstrap.mapCamera.WorldToScreenPoint(transform.position);
                        if (hud.TryPlaceInteractionHint(prompt ??= CreatePrompt(), screenPoint, ownsGameplayInput)) return;
                    }
                }
            }

            if (prompt != null) prompt.style.display = DisplayStyle.None;
        }

        private VisualElement CreatePrompt()
        {
            var group = new VisualElement { name = "WorldInteractionHint", pickingMode = PickingMode.Ignore };
            group.style.position = Position.Absolute;
            group.style.transformOrigin = new TransformOrigin(Length.Percent(bottomLeft ? 0f : 50f), Length.Percent(100f));
            if (!bottomLeft) group.style.translate = new Translate(Length.Percent(-50f), Length.Percent(-100f));
            group.Add(CreateRow(showPrimaryKey ? keyLabel : null, actionLabel));
            if (secondAction != null) group.Add(CreateRow(secondKey, secondAction));
            return group;
        }

        private static VisualElement CreateRow(string key, string label)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("driving-control");
            if (key != null)
            {
                var input = new Label(key) { pickingMode = PickingMode.Ignore };
                input.AddToClassList("driving-control-key");
                input.AddToClassList("driving-control-key-wide");
                row.Add(input);
            }
            var action = new Label(label) { pickingMode = PickingMode.Ignore };
            action.AddToClassList("driving-control-action");
            row.Add(action);
            return row;
        }

        private void OnDisable() => prompt?.RemoveFromHierarchy();
    }
}
