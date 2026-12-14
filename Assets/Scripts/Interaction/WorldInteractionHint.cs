using AnimalGame.Animals.UI;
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
        private ArchiveHoldCircleElement holdKey;
        private float holdProgress;
        private bool holdPrompt;
        private string secondKey, secondAction;
        private bool ownsGameplayInput, showPrimaryKey = true;

        internal void SetHoldPrompt(string key, string label)
        {
            holdPrompt = true;
            SetPrompt(key, label);
        }

        internal void SetHoldProgress(float progress)
        {
            if (holdProgress == progress) return;
            holdProgress = progress;
            if (holdKey != null) holdKey.Progress = progress;
        }

        internal void SetPrompt(string key, string label, string alternateKey = null, string alternateAction = null)
        {
            keyLabel = key;
            SetActionLabel(label, alternateKey, alternateAction, showKey: key != null);
        }

        internal void SetActionLabel(string label, string alternateKey = null, string alternateAction = null,
            bool ownsInput = false, bool showKey = true)
        {
            actionLabel = label;
            secondKey = alternateKey;
            secondAction = alternateAction;
            ownsGameplayInput = ownsInput;
            showPrimaryKey = showKey;
            prompt?.RemoveFromHierarchy();
            prompt = null;
            holdKey = null;
        }

        internal void SetLiftAction(bool call)
        {
            string action = call ? "CALL LIFT" : "RIDE LIFT";
            if (actionLabel != action) SetActionLabel(action);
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
                var bootstrap = HeightMapPlayerSceneBootstrap.inst;
                if (bootstrap != null && bootstrap.gameObject.scene == gameObject.scene && bootstrap.mapCamera != null)
                {
                    Vector3 screenPoint = bootstrap.mapCamera.WorldToScreenPoint(transform.position);
                    if (hud.TryPlaceInteractionHint(prompt ??= CreatePrompt(), screenPoint, ownsGameplayInput)
                        && hud.AllowInteractionPrompt(ownsGameplayInput)) return;
                }
            }

            if (prompt != null) prompt.style.display = DisplayStyle.None;
        }

        private VisualElement CreatePrompt()
        {
            var group = new VisualElement { name = "WorldInteractionHint", pickingMode = PickingMode.Ignore };
            group.style.position = Position.Absolute;
            group.style.transformOrigin = new TransformOrigin(Length.Percent(50f), Length.Percent(100f));
            group.style.translate = new Translate(Length.Percent(-50f), Length.Percent(-100f));
            group.Add(CreateRow(showPrimaryKey ? keyLabel : null, actionLabel, holdPrompt));
            if (secondAction != null) group.Add(CreateRow(secondKey, secondAction));
            return group;
        }

        private VisualElement CreateRow(string key, string label, bool hold = false)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("driving-control");
            if (key != null)
            {
                Label input = hold
                    ? holdKey = new ArchiveHoldCircleElement { text = key, Progress = holdProgress }
                    : new Label(key);
                input.pickingMode = PickingMode.Ignore;
                input.AddToClassList("driving-control-key");
                input.AddToClassList(key == "A" ? "driving-control-stick" : "driving-control-key-wide");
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
