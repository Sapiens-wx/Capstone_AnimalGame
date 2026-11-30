using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI.Inventory
{
    // Shared by the ground case, its adjacent cargo panel and the carried case preview.
    internal sealed class CaseSlotGrid : IDisposable
    {
        private readonly Button[] slots;
        private readonly InventorySelectionElement selection;
        private int selectedSlot = -1, moveSourceSlot;
        private InventoryStore moveSource;
        internal VisualElement Root { get; }
        internal InventoryStore Store { get; private set; }

        internal CaseSlotGrid(VisualElement grid, int capacity, string prefix, VisualTreeAsset template,
            Action<int> hovered, Action<int> pressed, bool miniature = false)
        {
            Root = grid;
            slots = new Button[capacity];
            template ??= Resources.Load<VisualTreeAsset>("UI/Main/EmptyInventoryItem");
            for (int i = 0; i < capacity; i++)
            {
                int index = i;
                var button = new Button(() => pressed(index)) { name = prefix + "Slot" + (i + 1), focusable = false };
                button.AddToClassList("inventory-slot");
                PositionSlot(button, index);
                button.RegisterCallback<PointerMoveEvent>(evt =>
                {
                    if (evt.deltaPosition.sqrMagnitude > 0f) hovered(index);
                    evt.StopPropagation();
                });
                var content = template.Instantiate();
                content.pickingMode = PickingMode.Ignore;
                content.AddToClassList("empty-item");
                if (miniature)
                {
                    var label = content.Q<Label>("ItemName");
                    label.style.fontSize = 14f;
                    label.style.left = label.style.right = 4f;
                }
                button.Add(content);
                grid.Add(button);
                slots[i] = button;
            }
            selection = new InventorySelectionElement { name = prefix + "Selection" };
            grid.Add(selection);
            Select(-1);
        }

        private void PositionSlot(VisualElement element, int index)
        {
            element.style.position = Position.Absolute;
            element.style.width = Length.Percent(50f);
            element.style.height = Length.Percent(200f / slots.Length);
            element.style.left = Length.Percent(index % 2 * 50f);
            element.style.top = Length.Percent(index / 2 * 200f / slots.Length);
        }

        internal void Bind(InventoryStore store)
        {
            if (Store == store) return;
            if (Store != null)
            {
                Store.Changed -= Refresh;
                Select(-1);
            }
            Store = store;
            if (Store == null) return;
            Store.Changed += Refresh;
            for (int i = 0; i < slots.Length; i++) Refresh(i);
        }

        private void Refresh(int index)
        {
            int incoming = index == selectedSlot && moveSource != null
                ? moveSource.MovableQuantity(moveSourceSlot, Store, index) : 0;
            var item = incoming > 0 ? moveSource.Items[moveSourceSlot] : Store.Items[index];
            InventorySlotContent.Show(slots[index][0], item, Store.Quantity(index) + incoming, incoming > 0);
        }

        internal void Select(int index, InventoryStore source = null, int sourceSlot = -1)
        {
            int previous = selectedSlot;
            selectedSlot = index;
            moveSource = source;
            moveSourceSlot = sourceSlot;
            if (previous >= 0 && previous != index) Refresh(previous);
            selection.style.display = index < 0 ? DisplayStyle.None : DisplayStyle.Flex;
            if (index >= 0)
            {
                PositionSlot(selection, index);
                Refresh(index);
            }
        }

        internal void SetSource(int index, bool moving) => slots[index].style.opacity = moving ? .5f : 1f;
        public void Dispose() => Bind(null);
    }
}
