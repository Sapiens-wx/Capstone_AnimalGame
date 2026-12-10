using System;
using System.Collections.Generic;
using AnimalGame.Animals;
using AnimalGame.MainUI.Inventory;
using AnimalGame.Save;
using UnityEngine;

namespace AnimalGame.Demos.CheckpointRefit
{
    internal enum WorkbenchModule { None, Tracks, SpiderLegs, ZoomLens, DamagedPrime, RepairedPrime, RecoveryWinch, Drone }
    internal enum MaintenancePage { Repair, Refit, Fabricate }

    [Serializable]
    internal sealed class EquipmentBlueprint
    {
        [SerializeField] private WorkbenchModule module;
        [SerializeField] private string stationId;
        [SerializeField] private InventoryCost[] materials;

        internal WorkbenchModule Module => module;
        internal InventoryCost[] Materials => materials;
        internal bool IsUnlocked => SaveSystem.IsStationSynced(stationId);
    }

    [CreateAssetMenu(menuName = "Animal Game/Equipment/Workbench Catalog")]
    public sealed class EquipmentWorkbenchCatalog : ScriptableObject
    {
        [SerializeField] private InventoryItem spiderLegs;
        [SerializeField] private InventoryItem zoomLens;
        [SerializeField] private InventoryItem damagedPrime;
        [SerializeField] private InventoryItem repairedPrime;
        [SerializeField] private InventoryItem recoveryWinch;
        [SerializeField] private InventoryItem drone;
        [SerializeField] private PhotoCameraDefinition repairedPrimeCamera;
        [SerializeField] private InventoryCost[] primeRepairMaterials;
        [SerializeField] private EquipmentBlueprint[] blueprints;

        internal PhotoCameraDefinition RepairedPrimeCamera => repairedPrimeCamera;
        internal InventoryCost[] PrimeRepairMaterials => primeRepairMaterials;
        internal IReadOnlyList<EquipmentBlueprint> Blueprints => blueprints;

        internal InventoryItem Item(WorkbenchModule module) => module switch
        {
            WorkbenchModule.SpiderLegs => spiderLegs,
            WorkbenchModule.ZoomLens => zoomLens,
            WorkbenchModule.DamagedPrime => damagedPrime,
            WorkbenchModule.RepairedPrime => repairedPrime,
            WorkbenchModule.RecoveryWinch => recoveryWinch,
            WorkbenchModule.Drone => drone,
            _ => null
        };
    }
}
