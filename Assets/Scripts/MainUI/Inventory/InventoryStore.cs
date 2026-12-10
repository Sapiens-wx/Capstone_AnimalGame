using System;
using System.Collections.Generic;

namespace AnimalGame.MainUI.Inventory
{
    internal enum InventoryExchangeStatus { Ready, MissingItems, CargoFull }

    [Serializable]
    internal struct InventoryCost
    {
        [UnityEngine.SerializeField] private InventoryItem item;
        [UnityEngine.SerializeField, UnityEngine.Min(1)] private int quantity;

        internal InventoryCost(InventoryItem item, int quantity)
        {
            this.item = item;
            this.quantity = quantity;
        }

        internal InventoryItem Item => item;
        internal int Quantity => quantity;
    }

    /// <summary>Runtime inventory. Definitions never contain mutable stack or discovery state.</summary>
    public sealed class InventoryStore
    {
        public readonly struct AddResult
        {
            public readonly int Added, Remaining;
            public AddResult(int added, int remaining) { Added = added; Remaining = remaining; }
        }

        // Kept for the existing MainUI.Items read API. Mutations must use this store.
        public InventoryItem[] Items { get; }
        private readonly InventoryStore[] cases;
        // A single case instance may occupy only one inventory slot at a time.
        private bool isPacked;
        public bool IsCaseInventory { get; }
        private readonly int[] quantities;
        private readonly bool[] unread;
        private readonly HashSet<InventoryItem> discovered = new();
        public event Action<int> Changed;
        public int Capacity => Items.Length;
        public bool HasUnread
        {
            get { for (int i = 0; i < Capacity; i++) if (unread[i]) return true; return false; }
        }

        public InventoryStore(int capacity = 8)
        {
            Items = new InventoryItem[capacity];
            quantities = new int[capacity];
            unread = new bool[capacity];
            cases = new InventoryStore[capacity];
        }
        private InventoryStore(bool isCaseInventory) : this(2) => IsCaseInventory = isCaseInventory;
        public static InventoryStore CreateCase() => new InventoryStore(isCaseInventory: true);
        public InventoryStore CaseAt(int index) => cases[index];

        internal void ReplaceFromSave(InventoryStore source)
        {
            discovered.Clear();
            for (int i = 0; i < Capacity; i++)
            {
                ClearSlot(i);
                var item = source.Items[i];
                if (item == null) continue;

                Items[i] = item;
                quantities[i] = source.quantities[i];
                discovered.Add(item);
                if (source.cases[i] is { } savedCase)
                {
                    var contents = CreateCase();
                    contents.ReplaceFromSave(savedCase);
                    AttachCase(i, contents);
                }
            }
            for (int i = 0; i < Capacity; i++) Changed?.Invoke(i);
        }

        public bool TryAddCase(InventoryItem definition, InventoryStore contents)
        {
            if (IsCaseInventory || definition == null || !definition.IsPortableCase
                || contents == null || !contents.IsCaseInventory || contents.isPacked) return false;
            int slot = Array.IndexOf(Items, null);
            if (slot < 0) return false;
            Items[slot] = definition;
            quantities[slot] = 1;
            unread[slot] = discovered.Add(definition);
            AttachCase(slot, contents);
            Changed?.Invoke(slot);
            return true;
        }

        public InventoryStore RemoveCase(int index)
        {
            var contents = cases[index];
            if (contents == null) return null;
            ClearSlot(index);
            Changed?.Invoke(index);
            return contents;
        }

        private void AttachCase(int index, InventoryStore contents)
        {
            cases[index] = contents;
            contents.isPacked = true;
        }

        private void ClearSlot(int index)
        {
            if (cases[index] != null) cases[index].isPacked = false;
            cases[index] = null;
            Items[index] = null;
            quantities[index] = 0;
            unread[index] = false;
        }
        public int Quantity(int index) => quantities[index];
        public bool IsUnread(int index) => unread[index];

        public int Count(InventoryItem item)
        {
            if (item == null) return 0;
            int total = 0;
            for (int i = 0; i < Capacity; i++)
                if (Items[i] == item) total += quantities[i];
            return total;
        }

        public bool TryConsume(InventoryItem item, int quantity)
        {
            if (quantity <= 0 || Count(item) < quantity) return false;

            var changedSlots = new List<int>();
            for (int i = 0; i < Capacity && quantity > 0; i++)
            {
                if (Items[i] != item) continue;
                int consumed = Math.Min(quantity, quantities[i]);
                quantities[i] -= consumed;
                quantity -= consumed;
                if (quantities[i] == 0)
                {
                    ClearSlot(i);
                }
                changedSlots.Add(i);
            }

            // A listener inspecting other slots must see the entire payment.
            foreach (int slot in changedSlots) Changed?.Invoke(slot);
            return true;
        }

        // Quote and settle the same exchange. Spending a whole stack can free the output slot.
        internal InventoryExchangeStatus Exchange(ReadOnlySpan<InventoryCost> costs, InventoryItem output, bool commit)
        {
            if (costs.Length == 0 && output == null) return InventoryExchangeStatus.Ready;

            int[] next = (int[])quantities.Clone();
            foreach (var cost in costs)
            {
                int remaining = cost.Quantity;
                for (int i = 0; i < Capacity && remaining > 0; i++)
                {
                    if (Items[i] != cost.Item) continue;
                    int amount = Math.Min(next[i], remaining);
                    next[i] -= amount;
                    remaining -= amount;
                }
                if (remaining > 0) return InventoryExchangeStatus.MissingItems;
            }

            int outputSlot = -1;
            if (output != null)
            {
                for (int i = 0; i < Capacity; i++)
                {
                    if (Items[i] != output || next[i] == 0 || next[i] >= output.MaxStack) continue;
                    outputSlot = i;
                    break;
                }
                if (outputSlot < 0) outputSlot = Array.IndexOf(next, 0);
                if (outputSlot < 0) return InventoryExchangeStatus.CargoFull;
                next[outputSlot]++;
            }
            if (!commit) return InventoryExchangeStatus.Ready;

            var changed = new List<int>();
            for (int i = 0; i < Capacity; i++)
            {
                var item = i == outputSlot ? output : next[i] > 0 ? Items[i] : null;
                if (item == Items[i] && next[i] == quantities[i]) continue;
                if (item != Items[i])
                {
                    ClearSlot(i);
                    Items[i] = item;
                    if (item != null) unread[i] = discovered.Add(item);
                }
                quantities[i] = next[i];
                changed.Add(i);
            }
            foreach (int slot in changed) Changed?.Invoke(slot);
            return InventoryExchangeStatus.Ready;
        }

        public void Set(int index, InventoryItem item, int quantity = 1)
        {
            if (index < 0 || index >= Capacity) throw new ArgumentOutOfRangeException(nameof(index));
            if (IsCaseInventory && item != null && item.IsPortableCase && quantity > 0)
                throw new InvalidOperationException("A sample case cannot contain another case.");
            var existing = Items[index] == item ? cases[index] : null;
            ClearSlot(index);
            if (item != null && quantity > 0)
            {
                Items[index] = item;
                quantities[index] = Math.Min(item.MaxStack, quantity);
                discovered.Add(item);
                if (item.IsPortableCase) AttachCase(index, existing ?? CreateCase());
            }
            Changed?.Invoke(index);
        }

        internal bool CanFit(InventoryItem item, int quantity)
        {
            for (int i = 0; i < Capacity; i++)
            {
                if (Items[i] == null) quantity -= item.MaxStack;
                else if (Items[i] == item) quantity -= item.MaxStack - quantities[i];
                if (quantity <= 0) return true;
            }
            return false;
        }

        public AddResult Add(InventoryItem item, int quantity)
        {
            if (item == null || quantity <= 0 || (IsCaseInventory && item.IsPortableCase))
                return new AddResult(0, Math.Max(0, quantity));
            var changedSlots = new List<int>();
            var result = Receive(item, quantity, !discovered.Contains(item), changedSlots);
            foreach (int slot in changedSlots) Changed?.Invoke(slot);
            return result;
        }

        /// <summary>Transfers as much of the selected stack as fits. Both stores settle before any slot notifies.</summary>
        public AddResult TransferTo(int source, InventoryStore destination)
        {
            InventoryItem item = Items[source];
            int quantity = quantities[source];
            if (item == null || destination == this) return new AddResult(0, quantity);
            if (cases[source] != null)
            {
                int target = Array.IndexOf(destination.Items, null);
                return MoveTo(source, destination, target) ? new AddResult(1, 0) : new AddResult(0, 1);
            }
            var changedSlots = new List<int>();
            var result = destination.Receive(item, quantity, unread[source], changedSlots);
            if (result.Added == 0) return result;

            quantities[source] = result.Remaining;
            if (result.Remaining == 0)
            {
                ClearSlot(source);
            }
            Changed?.Invoke(source);
            foreach (int slot in changedSlots) destination.Changed?.Invoke(slot);
            return result;
        }

        private AddResult Receive(InventoryItem item, int quantity, bool markNewSlotsUnread, List<int> changedSlots)
        {
            int remaining = quantity;
            for (int i = 0; i < Capacity && remaining > 0; i++)
            {
                if (Items[i] != item || quantities[i] >= item.MaxStack) continue;
                int add = Math.Min(remaining, item.MaxStack - quantities[i]);
                quantities[i] += add;
                remaining -= add;
                changedSlots.Add(i);
            }
            for (int i = 0; i < Capacity && remaining > 0; i++)
            {
                if (Items[i] != null) continue;
                Items[i] = item;
                quantities[i] = Math.Min(remaining, item.MaxStack);
                unread[i] = markNewSlotsUnread;
                if (item.IsPortableCase) AttachCase(i, CreateCase());
                remaining -= quantities[i];
                changedSlots.Add(i);
            }
            if (remaining < quantity) discovered.Add(item);
            return new AddResult(quantity - remaining, remaining);
        }

        public void MarkViewed(int index)
        {
            if (!unread[index]) return;
            unread[index] = false;
            Changed?.Invoke(index);
        }

        public bool Move(int source, int target) => MoveTo(source, this, target);

        /// <summary>Moves the entire stack to a specified empty slot without merging.</summary>
        public bool MoveTo(int sourceIndex, InventoryStore destination, int destinationIndex)
            => TransferToSlot(sourceIndex, destination, destinationIndex, merge: false);

        /// <summary>Fills the specified compatible stack or empty slot, leaving any excess at its source.</summary>
        public bool MoveOrMergeTo(int sourceIndex, InventoryStore destination, int destinationIndex)
            => TransferToSlot(sourceIndex, destination, destinationIndex, merge: true);

        internal int MovableQuantity(int sourceIndex, InventoryStore destination, int destinationIndex, bool merge = true)
        {
            if (sourceIndex < 0 || sourceIndex >= Capacity || destinationIndex < 0 || destinationIndex >= destination.Capacity)
                return 0;
            if (this == destination && sourceIndex == destinationIndex) return 0;
            InventoryItem item = Items[sourceIndex];
            if (item == null || (item.IsPortableCase && destination.IsCaseInventory)) return 0;
            var atTarget = destination.Items[destinationIndex];
            if (atTarget != null && (!merge || atTarget != item)) return 0;
            return Math.Min(quantities[sourceIndex], item.MaxStack - destination.quantities[destinationIndex]);
        }

        private bool TransferToSlot(int sourceIndex, InventoryStore destination, int destinationIndex, bool merge)
        {
            int moved = MovableQuantity(sourceIndex, destination, destinationIndex, merge);
            if (moved <= 0) return false;
            InventoryItem item = Items[sourceIndex];
            var contents = cases[sourceIndex];
            if (destination.Items[destinationIndex] == null)
            {
                destination.Items[destinationIndex] = item;
                destination.unread[destinationIndex] = unread[sourceIndex];
                destination.discovered.Add(item);
            }
            destination.quantities[destinationIndex] += moved;
            quantities[sourceIndex] -= moved;
            if (quantities[sourceIndex] == 0) ClearSlot(sourceIndex);
            if (contents != null) destination.AttachCase(destinationIndex, contents);

            Changed?.Invoke(sourceIndex);
            destination.Changed?.Invoke(destinationIndex);
            return true;
        }
    }
}
