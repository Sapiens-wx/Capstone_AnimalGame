using System;
using AnimalGame.Animals;
using AnimalGame.MainUI.Inventory;
using AnimalGame.RobotMap;
using UnityEngine;

namespace AnimalGame.Demos.CheckpointRefit
{
    internal sealed class EquipmentWorkbench
    {
        internal static readonly WorkbenchModule[] CameraModules =
            { WorkbenchModule.ZoomLens, WorkbenchModule.DamagedPrime, WorkbenchModule.RepairedPrime };

        internal const string PrimeFault = "Severe blur and heavy grain.";
        internal const string PrimeRestored = "Clearer photos with the same fixed 50 mm framing.";

        internal readonly EquipmentWorkbenchCatalog Catalog;
        private readonly InventoryStore cargo;
        private readonly RobotMover player;
        private readonly RefitCameraEquipment cameras;
        private readonly PhotoCameraDefinition zoomCamera, damagedCamera;

        internal EquipmentWorkbench(EquipmentWorkbenchCatalog catalog, InventoryStore cargo, RobotMover player,
            RefitCameraEquipment cameras, PhotoCameraDefinition zoomCamera, PhotoCameraDefinition damagedCamera)
        {
            Catalog = catalog;
            this.cargo = cargo;
            this.player = player;
            this.cameras = cameras;
            this.zoomCamera = zoomCamera;
            this.damagedCamera = damagedCamera;
        }

        internal static int Slot(WorkbenchModule module) => module switch
        {
            WorkbenchModule.Tracks or WorkbenchModule.SpiderLegs => 0,
            WorkbenchModule.ZoomLens or WorkbenchModule.DamagedPrime or WorkbenchModule.RepairedPrime => 1,
            WorkbenchModule.RecoveryWinch => 2,
            WorkbenchModule.Drone => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(module))
        };

        internal PhotoCameraDefinition Camera(WorkbenchModule module) => module switch
        {
            WorkbenchModule.ZoomLens => zoomCamera,
            WorkbenchModule.DamagedPrime => damagedCamera,
            WorkbenchModule.RepairedPrime => Catalog.RepairedPrimeCamera,
            _ => null
        };

        internal WorkbenchModule CameraModule(PhotoCameraDefinition camera)
        {
            if (camera == null) return WorkbenchModule.None;
            foreach (var module in CameraModules)
                if (Camera(module) == camera) return module;
            return WorkbenchModule.None;
        }

        internal WorkbenchModule Installed(int slot) => slot switch
        {
            0 => player.EquippedLegs == RobotLegType.Spider ? WorkbenchModule.SpiderLegs : WorkbenchModule.Tracks,
            1 => CameraModule(cameras.CurrentCamera),
            2 => player.EquippedBackModule == RobotBackModule.RecoveryWinch ? WorkbenchModule.RecoveryWinch : WorkbenchModule.None,
            3 => player.EquippedExpansionModule == RobotExpansionModule.Drone ? WorkbenchModule.Drone : WorkbenchModule.None,
            _ => throw new ArgumentOutOfRangeException(nameof(slot))
        };

        internal bool Owns(WorkbenchModule module) => module == WorkbenchModule.Tracks
            || Installed(Slot(module)) == module || InCargo(Catalog.Item(module)) > 0;

        internal int InCargo(InventoryItem item) => cargo.Count(item);

        internal string Name(WorkbenchModule module) => Catalog.Item(module)?.ItemName ?? "Tracks";

        internal static string Drawing(WorkbenchModule module) => module switch
        {
            WorkbenchModule.SpiderLegs => "spider-blueprint",
            WorkbenchModule.RecoveryWinch => "winch-blueprint",
            WorkbenchModule.DamagedPrime => "damaged-camera",
            _ => "camera"
        };

        internal static (string Use, string Description, string Measure, string Value) BlueprintDetails(WorkbenchModule module) =>
            module switch
            {
                WorkbenchModule.SpiderLegs => ("Steep terrain", "Climbs steeper slopes with a narrower balance margin.",
                    "Cruise speed", $"{Mathf.RoundToInt(100f * RobotMover.SpiderCruiseSpeedFraction)}% OF TRACKS"),
                WorkbenchModule.RecoveryWinch => ("Assisted climbing", "Anchors a cable to assist on steep climbs.",
                    "Cable reach", $"{RobotMover.RecoveryWinchRangeMeters:0} M"),
                WorkbenchModule.ZoomLens => ("Wildlife photography", "Variable zoom for distant subjects.",
                    "Focal length", "300 MM"),
                _ => throw new ArgumentOutOfRangeException(nameof(module))
            };

        internal InventoryExchangeStatus Refit(WorkbenchModule selection, bool commit)
        {
            var installed = Installed(Slot(selection));
            var newItem = selection == installed ? null : Catalog.Item(selection);
            var payment = newItem != null ? new[] { new InventoryCost(newItem, 1) } : Array.Empty<InventoryCost>();
            return cargo.Exchange(payment, Catalog.Item(installed), commit);
        }

        internal InventoryExchangeStatus Fabricate(EquipmentBlueprint blueprint, bool commit) =>
            blueprint.IsUnlocked
                ? cargo.Exchange(blueprint.Materials, Catalog.Item(blueprint.Module), commit)
                : InventoryExchangeStatus.MissingItems;

        internal InventoryExchangeStatus RepairPrime(bool installed, bool commit)
        {
            var materials = Catalog.PrimeRepairMaterials;
            if (installed)
            {
                if (Installed(1) != WorkbenchModule.DamagedPrime) return InventoryExchangeStatus.MissingItems;
                var result = cargo.Exchange(materials, null, commit);
                if (commit && result == InventoryExchangeStatus.Ready)
                    cameras.InstallAndSave(Catalog.RepairedPrimeCamera);
                return result;
            }

            var payment = new InventoryCost[materials.Length + 1];
            Array.Copy(materials, payment, materials.Length);
            payment[materials.Length] = new InventoryCost(Catalog.Item(WorkbenchModule.DamagedPrime), 1);
            return cargo.Exchange(payment, Catalog.Item(WorkbenchModule.RepairedPrime), commit);
        }
    }
}
