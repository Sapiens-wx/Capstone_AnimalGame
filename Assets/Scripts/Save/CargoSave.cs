using System;
using System.Collections.Generic;
using System.IO;
using AnimalGame.MainUI.Inventory;

namespace AnimalGame.Save
{
    internal static class CargoSave
    {
        internal static InventoryStore Snapshot(InventoryStore cargo)
        {
            if (cargo.IsCaseInventory || cargo.Capacity != InventoryController.SlotCount)
                throw new ArgumentException("Expected the player's Cargo inventory.", nameof(cargo));

            var snapshot = new InventoryStore(InventoryController.SlotCount);
            snapshot.ReplaceFromSave(cargo);
            return snapshot;
        }

        internal static void Write(BinaryWriter writer, InventoryStore cargo)
        {
            writer.Write(cargo != null);
            if (cargo != null) WriteSlots(writer, cargo, InventoryItemCatalog.LoadById());
        }

        private static void WriteSlots(BinaryWriter writer, InventoryStore store, Dictionary<string, InventoryItem> catalog)
        {
            for (int i = 0; i < store.Capacity; i++)
            {
                var item = store.Items[i];
                if (item == null)
                {
                    writer.Write(string.Empty);
                    continue;
                }
                if (string.IsNullOrEmpty(item.ItemId) || !catalog.TryGetValue(item.ItemId, out var definition) || definition != item)
                    throw new InvalidDataException($"Cargo item '{item.name}' is missing from CargoItemCatalog.");

                writer.Write(item.ItemId);
                writer.Write(store.Quantity(i));
                var contents = store.CaseAt(i);
                writer.Write(contents != null);
                if (contents != null) WriteSlots(writer, contents, catalog);
            }
        }

        internal static InventoryStore Read(BinaryReader reader)
        {
            if (!reader.ReadBoolean()) return null;
            var cargo = new InventoryStore(InventoryController.SlotCount);
            ReadSlots(reader, cargo, InventoryItemCatalog.LoadById());
            return cargo;
        }

        private static void ReadSlots(BinaryReader reader, InventoryStore store, Dictionary<string, InventoryItem> catalog)
        {
            for (int i = 0; i < store.Capacity; i++)
            {
                string id = reader.ReadString();
                if (id.Length == 0) continue;
                if (!catalog.TryGetValue(id, out var item))
                    throw new InvalidDataException($"Unknown Cargo item ID '{id}'.");

                int quantity = reader.ReadInt32();
                bool hasContents = reader.ReadBoolean();
                if (quantity < 1 || quantity > item.MaxStack || hasContents != item.IsPortableCase
                    || (hasContents && store.IsCaseInventory))
                    throw new InvalidDataException($"Invalid Cargo slot for item '{id}'.");

                store.Set(i, item, quantity);
                if (hasContents) ReadSlots(reader, store.CaseAt(i), catalog);
            }
        }
    }
}
