using System;
using AnimalGame.RobotMap;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace AnimalGame.MainUI.Inventory
{
    internal sealed class FieldSampleCaseView : IDisposable
    {
        private readonly Action<bool, int> onSelection;
        private readonly Action close;
        private readonly InventoryControllerSettings settings;
        private readonly VisualElement root, cargoPanel, casePanel;
        private readonly VisualElement hudCargo;
        private readonly StyleEnum<Visibility> hudCargoVisibility;
        private readonly CaseSlotGrid cargo, box;
        private readonly Label status;
        private readonly Button confirm, back;
        private readonly CursorLockMode previousLock;
        private readonly bool previousCursor;
        private CaseSlotGrid selectedGrid, source;
        private int slot, sourceSlot, lastActionFrame;
        private InventoryInteractionMenuElement menu;
        private bool waitForConfirmRelease;
        private Vector2Int heldDirection;
        private float repeatAt;

        internal FieldSampleCaseView(MainUI hud, InventoryStore caseContents, InventoryStore inventory,
            Action<bool, int> onSelection, Action close)
        {
            this.onSelection = onSelection;
            this.close = close;
            settings = hud.InventoryController.Settings;
            root = Resources.Load<VisualTreeAsset>("UI/Main/FieldSampleCase").Instantiate();
            root.name = "FieldSampleCaseView";
            root.StretchToParentSize();
            root.focusable = true;
            root.pickingMode = PickingMode.Position;
            cargoPanel = root.Q("FieldCargoPanel");
            casePanel = root.Q("CasePanel");
            status = root.Q<Label>("CaseStatus");
            confirm = root.Q<Button>("CaseTake");
            back = root.Q<Button>("CaseClose");
            confirm.clicked += Confirm;
            back.clicked += Back;
            cargo = Build("FieldCargoGrid", inventory, "CaseCargo", true);
            box = Build("CaseGrid", caseContents, "Case", false);
            cargo.Store.Changed += StoreChanged;
            box.Store.Changed += StoreChanged;
            Select(box, Mathf.Max(0, Array.FindIndex(caseContents.Items, item => item != null)));
            root.RegisterCallback<NavigationMoveEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationSubmitEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationCancelEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            root.RegisterCallback<GeometryChangedEvent>(evt => FitToStage(evt.newRect.size));
            var stage = hud.GetComponent<UIDocument>().rootVisualElement.Q("Stage");
            hudCargo = stage.Q("Inventory");
            hudCargoVisibility = hudCargo.style.visibility;
            hudCargo.style.visibility = Visibility.Hidden;
            stage.Add(root);
            root.Focus();
            lastActionFrame = Time.frameCount;
            waitForConfirmRelease = ConfirmHeld();
            previousCursor = Cursor.visible;
            previousLock = Cursor.lockState;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private CaseSlotGrid Build(string gridName, InventoryStore store, string prefix, bool cargoSide)
        {
            void Hover(int index)
            {
                if (menu == null) Select(cargoSide ? cargo : box, index);
            }
            void Press(int index)
            {
                if (menu != null) return;
                Hover(index);
                Confirm();
            }
            var grid = new CaseSlotGrid(root.Q(gridName), store.Capacity, prefix, settings.ItemTemplate, Hover, Press);
            grid.Bind(store);
            return grid;
        }

        private void FitToStage(Vector2 size)
        {
            float fit = SideHudCard.ScreenFit(size);
            cargoPanel.style.scale = casePanel.style.scale = new Scale(new Vector3(fit, fit, 1f));
            cargoPanel.style.left = casePanel.style.right = 48f * fit;
        }

        private void Select(CaseSlotGrid grid, int next)
        {
            if (selectedGrid == grid && slot == next) return;
            selectedGrid?.Select(-1);
            selectedGrid = grid;
            slot = next;
            onSelection(grid == cargo, slot);
            UpdateControls();
        }

        private void StoreChanged(int _) => UpdateControls();

        private void UpdateControls(string message = null)
        {
            bool moving = source != null;
            selectedGrid.Select(slot, source?.Store, sourceSlot);
            confirm.text = moving ? "A   PLACE" : menu != null ? "A   CONFIRM" : "A   ACTIONS";
            confirm.SetEnabled(moving || selectedGrid.Store.Items[slot] != null);
            back.text = moving || menu != null ? "B   BACK" : "B   CLOSE";
            status.text = message ?? (moving ? "SELECT A SLOT" : string.Empty);
        }

        private void ShowMenu()
        {
            bool inCase = selectedGrid == box;
            menu = inCase ? new InventoryInteractionMenuElement("TAKE", "MOVE") : new InventoryInteractionMenuElement("MOVE");
            menu.name = "CaseActionMenu";
            float rowHeight = 100f / (selectedGrid.Store.Capacity / 2);
            menu.style.left = Length.Percent(slot % 2 == 0 ? 26f : 50f);
            menu.style.top = Length.Percent(slot / 2 * rowHeight + (slot >= 6 ? 0f : rowHeight * .22f));
            menu.style.width = Length.Percent(50f);
            menu.style.height = inCase ? 112f : 64f;
            menu.Pressed += ExecuteAction;
            menu.Hovered += menu.Select;
            selectedGrid.Root.Add(menu);
            UpdateControls();
        }

        private void HideMenu()
        {
            menu?.RemoveFromHierarchy();
            menu = null;
        }

        private void ExecuteAction(int action)
        {
            if (menu == null || lastActionFrame == Time.frameCount) return;
            lastActionFrame = Time.frameCount;
            HideMenu();
            if (selectedGrid.Store.Items[slot] == null) { UpdateControls(); return; }
            if (selectedGrid == box && action == 0)
            {
                var result = box.Store.TransferTo(slot, cargo.Store);
                UpdateControls(result.Remaining > 0 ? "CARGO FULL" : null);
                return;
            }
            source = selectedGrid;
            sourceSlot = slot;
            source.SetSource(sourceSlot, true);
            UpdateControls();
        }

        private void EndMove()
        {
            source.SetSource(sourceSlot, false);
            source = null;
            UpdateControls();
        }

        private void Confirm()
        {
            if (lastActionFrame == Time.frameCount) return;
            if (menu != null) { ExecuteAction(menu.SelectedIndex); return; }
            lastActionFrame = Time.frameCount;
            if (source == null)
            {
                if (selectedGrid.Store.Items[slot] != null) ShowMenu();
                return;
            }
            if (selectedGrid == source && slot == sourceSlot) { EndMove(); return; }
            if (source.Store.MoveOrMergeTo(sourceSlot, selectedGrid.Store, slot)) EndMove();
            else UpdateControls(selectedGrid == box && source.Store.CaseAt(sourceSlot) != null
                ? "CASES CANNOT BE NESTED" : "SLOT UNAVAILABLE");
        }

        private void Back()
        {
            if (lastActionFrame == Time.frameCount) return;
            lastActionFrame = Time.frameCount;
            if (menu != null) { HideMenu(); UpdateControls(); }
            else if (source != null) EndMove();
            else close();
        }

        private void Navigate(Vector2Int direction)
        {
            if (menu != null) { menu.Select(menu.SelectedIndex + direction.y); return; }
            int x = slot % 2 + direction.x;
            if (selectedGrid == box && x < 0) { Select(cargo, 1); return; }
            if (selectedGrid == cargo && x >= 2) { Select(box, 0); return; }
            int y = slot / 2 + direction.y;
            if (x < 0 || x >= 2 || y < 0 || y >= selectedGrid.Store.Capacity / 2) return;
            Select(selectedGrid, y * 2 + x);
        }

        private static bool ConfirmHeld()
        {
            var keyboard = Keyboard.current;
            return AdaptiveLegacyGamepadInput.IsSouthFaceButtonHeld() ||
                (keyboard != null && (keyboard.enterKey.isPressed || keyboard.numpadEnterKey.isPressed));
        }

        internal void Tick()
        {
            if (lastActionFrame == Time.frameCount) return;
            var keyboard = Keyboard.current;
            if (AdaptiveLegacyGamepadInput.WasEastFaceButtonPressedThisFrame() ||
                (keyboard != null && keyboard.escapeKey.wasPressedThisFrame) ||
                (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame))
            {
                Back();
                return;
            }
            var direction = ReadDirection(keyboard);
            if (direction != Vector2Int.zero && (direction != heldDirection || Time.unscaledTime >= repeatAt))
            {
                Navigate(direction);
                repeatAt = Time.unscaledTime + (direction == heldDirection ? settings.RepeatInterval : settings.RepeatDelay);
            }
            heldDirection = direction;
            if (waitForConfirmRelease)
            {
                waitForConfirmRelease = ConfirmHeld();
                return;
            }
            if (AdaptiveLegacyGamepadInput.WasSouthFaceButtonPressedThisFrame() ||
                (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame)))
                Confirm();
        }

        private Vector2Int ReadDirection(Keyboard keyboard)
        {
            var axis = AdaptiveLegacyGamepadInput.ReadLeftStick();
            var pad = Gamepad.current;
            Vector2 dpad = pad != null ? pad.dpad.ReadValue() : Vector2.zero;
            if (dpad != Vector2.zero) axis = dpad;
            if (keyboard != null)
            {
                if (keyboard.leftArrowKey.isPressed) axis = Vector2.left;
                if (keyboard.rightArrowKey.isPressed) axis = Vector2.right;
                if (keyboard.upArrowKey.isPressed) axis = Vector2.up;
                if (keyboard.downArrowKey.isPressed) axis = Vector2.down;
            }
            if (Mathf.Max(Mathf.Abs(axis.x), Mathf.Abs(axis.y)) < settings.StickDeadzone) return Vector2Int.zero;
            return Mathf.Abs(axis.x) > Mathf.Abs(axis.y) ? new Vector2Int(axis.x > 0 ? 1 : -1, 0)
                : new Vector2Int(0, axis.y > 0 ? -1 : 1);
        }

        public void Dispose()
        {
            box.Store.Changed -= StoreChanged;
            cargo.Store.Changed -= StoreChanged;
            box.Dispose();
            cargo.Dispose();
            root.RemoveFromHierarchy();
            hudCargo.style.visibility = hudCargoVisibility;
            Cursor.lockState = previousLock;
            Cursor.visible = previousCursor;
        }
    }
}
