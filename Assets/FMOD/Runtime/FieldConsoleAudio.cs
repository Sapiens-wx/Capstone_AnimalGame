using AnimalGame.MainUI.Inventory;
using AnimalGame.World;
using UnityEngine;
using UnityEngine.UIElements;
using Hud = AnimalGame.MainUI.MainUI;

namespace Capstone.Audio
{
    internal sealed class FieldConsoleAudio
    {
        private readonly InventoryAudioVoices voices;
        private VisualElement root, caseSelection, cargoSelection, previousSelection;
        private Button take;
        private Label itemBeforeAction;
        private string previousItemText;
        private Vector2 previousPosition;
        private int previousAction;
        private bool placing;

        internal FieldConsoleAudio(InventoryAudioVoices voices) => this.voices = voices;

        internal void Tick(Hud hud)
        {
            // The same world interaction also handles carrying a case without ever opening it.
            if (hud == null || !FieldSampleCaseInteractor.BlocksGameplay || Time.timeScale > 0f)
            {
                if (root != null) Reset();
                return;
            }
            if (root == null)
            {
                root = hud.GetComponent<UIDocument>().rootVisualElement.Q("FieldSampleCaseView");
                if (root == null) return;
                caseSelection = root.Q("CaseSelection");
                cargoSelection = root.Q("CaseCargoSelection");
                take = root.Q<Button>("CaseTake");
                Milestone3AudioRuntime.PlayConsolePopup();
                Read(false);
                return;
            }
            if (root.panel == null) Reset();
            else Read(true);
        }

        private void Read(bool audible)
        {
            var selection = caseSelection.style.display.value == DisplayStyle.Flex ? caseSelection : cargoSelection;
            var grid = selection.parent;
            var position = new Vector2(selection.style.left.value.value, selection.style.top.value.value);
            var menu = grid[grid.childCount - 1] as InventoryInteractionMenuElement;
            int action = menu?.SelectedIndex ?? -1;
            bool nextPlacing = take.text == "A   PLACE";
            bool openedMenu = action >= 0 && previousAction < 0;
            bool completed = false;
            if (openedMenu)
            {
                // A successful TAKE or PLACE changes the source slot, including partial stack transfers.
                // Watch the original value so BACK, picking the source again or a full destination stay quiet.
                for (int i = 0; i < grid.childCount; i++)
                {
                    var button = grid[i] as Button;
                    if (button == null || button.style.left.value.value != position.x
                        || button.style.top.value.value != position.y) continue;
                    itemBeforeAction = button.Q<Label>("ItemName");
                    previousItemText = itemBeforeAction.text;
                    break;
                }
            }
            else if (action < 0 && !nextPlacing && itemBeforeAction != null)
            {
                completed = itemBeforeAction.text != previousItemText;
                itemBeforeAction = null;
                previousItemText = null;
            }
            if (audible)
            {
                if (openedMenu || nextPlacing && !placing || completed) voices.Play(InventoryCue.ConsoleConfirm);
                else if (selection != previousSelection || position != previousPosition
                    || action >= 0 && previousAction >= 0 && action != previousAction)
                    voices.Play(InventoryCue.ConsoleNavigate);
            }
            previousSelection = selection;
            previousPosition = position;
            previousAction = action;
            placing = nextPlacing;
        }

        internal void Reset()
        {
            root = caseSelection = cargoSelection = previousSelection = null;
            take = null;
            itemBeforeAction = null;
            previousItemText = null;
            previousAction = -1;
            placing = false;
        }
    }
}
