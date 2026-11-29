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
        private readonly Func<int, InventoryItem> itemAt;
        private readonly Func<int, bool> take;
        private readonly Action close;
        private readonly InventoryControllerSettings settings;
        private readonly VisualElement root, panel;
        private readonly Button[] slots = new Button[InventoryController.SlotCount];
        private readonly InventorySelectionElement selection;
        private readonly Label status;
        private readonly Button takeButton;
        private readonly CursorLockMode previousLock;
        private readonly bool previousCursor;
        private int selected, lastActionFrame;
        private bool waitForConfirmRelease;
        private Vector2Int heldDirection;
        private float repeatAt;

        internal FieldSampleCaseView(MainUI hud, Func<int, InventoryItem> itemAt, Func<int, bool> take, Action close)
        {
            this.itemAt = itemAt;
            this.take = take;
            this.close = close;
            settings = hud.InventoryController.Settings;
            root = Resources.Load<VisualTreeAsset>("UI/Main/FieldSampleCase").Instantiate();
            root.name = "FieldSampleCaseView";
            root.StretchToParentSize();
            root.focusable = true;
            root.pickingMode = PickingMode.Position;
            panel = root.Q("CasePanel");
            status = root.Q<Label>("CaseStatus");
            takeButton = root.Q<Button>("CaseTake");
            takeButton.clicked += TakeSelected;
            root.Q<Button>("CaseClose").clicked += Close;
            var grid = root.Q("CaseGrid");
            var template = settings.ItemTemplate;
            for (int i = 0; i < slots.Length; i++)
            {
                int index = i;
                var button = new Button(() => { Select(index); TakeSelected(); })
                    { name = $"CaseSlot{i + 1}", focusable = false };
                button.AddToClassList("inventory-slot");
                button.style.position = Position.Absolute;
                PlaceAtSlot(button, i);
                button.RegisterCallback<PointerMoveEvent>(evt =>
                {
                    if (evt.deltaPosition.sqrMagnitude > 0f) Select(index);
                });
                var content = template.Instantiate();
                content.pickingMode = PickingMode.Ignore;
                content.AddToClassList("empty-item");
                button.Add(content);
                grid.Add(button);
                slots[i] = button;
                Refresh(i);
            }
            selection = new InventorySelectionElement { name = "CaseSelection" };
            selection.AddToClassList("inventory-selection");
            selection.style.position = Position.Absolute;
            float inset = InventorySelectionElement.InnerFrameInset;
            selection.style.translate = new Translate(-inset, -inset);
            grid.Add(selection);
            Select(FirstOccupied());
            root.RegisterCallback<NavigationMoveEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationSubmitEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationCancelEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            root.RegisterCallback<GeometryChangedEvent>(evt => FitToStage(evt.newRect.size));
            hud.GetComponent<UIDocument>().rootVisualElement.Q("Stage").Add(root);
            root.Focus();
            lastActionFrame = Time.frameCount;
            waitForConfirmRelease = ConfirmHeld();
            previousCursor = Cursor.visible;
            previousLock = Cursor.lockState;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void FitToStage(Vector2 size)
        {
            float fit = SideHudCard.ScreenFit(size);
            panel.style.scale = new Scale(new Vector3(fit, fit, 1));
            panel.style.right = 48f * fit;
            panel.style.top = Length.Percent(50);
            panel.style.translate = new Translate(0, Length.Percent(-50));
        }

        private static void PlaceAtSlot(VisualElement element, int index)
        {
            element.style.left = Length.Percent(50f * (index % 2));
            element.style.top = Length.Percent(25f * (index / 2));
        }

        private int FirstOccupied()
        {
            for (int i = 0; i < slots.Length; i++)
                if (itemAt(i) != null) return i;
            return 0;
        }

        private void Refresh(int index)
        {
            var item = itemAt(index);
            var slot = slots[index];
            slot.Q("EmptyItem").style.display = item == null ? DisplayStyle.Flex : DisplayStyle.None;
            var image = slot.Q<Image>("ItemImage");
            image.sprite = item != null ? item.Image : null;
            image.scaleMode = ScaleMode.ScaleToFit;
            image.style.display = item == null ? DisplayStyle.None : DisplayStyle.Flex;
            var name = slot.Q<Label>("ItemName");
            name.text = item == null ? string.Empty : $"{item.ItemName} / <color=#D4B854>1</color>";
            name.style.display = item == null ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void Select(int index)
        {
            if (selected != index) status.text = string.Empty;
            selected = index;
            PlaceAtSlot(selection, selected);
            takeButton.SetEnabled(itemAt(selected) != null);
        }

        private void TakeSelected()
        {
            if (lastActionFrame == Time.frameCount || itemAt(selected) == null) return;
            lastActionFrame = Time.frameCount;
            if (!take(selected)) { status.text = "CARGO FULL"; return; }
            // Taking the final item closes this view synchronously.
            if (root.parent == null) return;
            Refresh(selected);
            Select(FirstOccupied());
        }

        private void Close()
        {
            if (lastActionFrame == Time.frameCount) return;
            lastActionFrame = Time.frameCount;
            close();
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
                Close();
                return;
            }
            var direction = ReadDirection(keyboard);
            if (direction != Vector2Int.zero && (direction != heldDirection || Time.unscaledTime >= repeatAt))
            {
                int x = Mathf.Clamp(selected % 2 + direction.x, 0, 1);
                int y = Mathf.Clamp(selected / 2 + direction.y, 0, slots.Length / 2 - 1);
                Select(x + 2 * y);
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
                TakeSelected();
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
            root.RemoveFromHierarchy();
            Cursor.lockState = previousLock;
            Cursor.visible = previousCursor;
        }
    }
}
