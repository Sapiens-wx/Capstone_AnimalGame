using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace AnimalGame.MainUI.Inventory
{
    public sealed class InventoryItemCatalog : ScriptableObject
    {
        [SerializeField] private InventoryItem[] items;

        internal static Dictionary<string, InventoryItem> LoadById()
        {
            var catalog = Resources.Load<InventoryItemCatalog>("CargoItemCatalog");
            if (catalog == null) throw new InvalidDataException("Missing CargoItemCatalog resource.");

            var byId = new Dictionary<string, InventoryItem>(StringComparer.Ordinal);
            foreach (var item in catalog.items)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.ItemId) || !byId.TryAdd(item.ItemId, item))
                    throw new InvalidDataException("CargoItemCatalog contains a missing item, missing ID, or duplicate ID.");
            }
            return byId;
        }
    }
}
