using System;
using System.Collections.Generic;
using AnimalGame.Animals.UI;
using AnimalGame.MainUI.Inventory;
using UnityEngine.UIElements;

namespace AnimalGame.Demos.CheckpointRefit
{
    public sealed partial class CheckpointRefitView
    {
        private enum RepairLocation { Installed, Cargo }

        private EquipmentWorkbench workbench;
        private MaintenancePage page;
        private bool equipmentRepair;
        private int workbenchIndex;
        private int blueprintSlot = -1;
        private string workbenchReceipt;
        private RepairLocation? completedRepair;
        private readonly List<(RepairLocation Location, bool Repaired)> repairOptions = new();
        private readonly List<EquipmentBlueprint> blueprints = new();
        private readonly List<int> blueprintSlots = new();
        private Button fabricateTab, chassisButton, equipmentRepairButton, workbenchConfirm, workbenchInspect;
        private Button workbenchInspectFooter;
        private ArchiveHoldCircleElement workbenchHold;
        private VisualElement repairTargets, workbenchFilters, workbenchContent, workbenchControls, workbenchPageHint;
        private VisualElement workbenchCards, workbenchFilterButtons;
        private RefitModulePreviewElement workbenchDrawing;

        internal event Action HoldTargetChanged;
        internal bool IsFabricatePage => page == MaintenancePage.Fabricate;
        internal bool IsWorkbenchPage => IsFabricatePage || (IsRepairPage && equipmentRepair);
        internal bool CanHoldWorkbench => IsWorkbenchPage && workbenchConfirm.enabledInHierarchy;
        private bool WorkbenchEnabled => workbench != null && !refitLocked;
        private int WorkbenchCount => IsFabricatePage ? blueprints.Count : repairOptions.Count;

        internal void BindWorkbench(EquipmentWorkbench equipment) => workbench = equipment;

        internal bool StepPage(int direction)
        {
            if (!WorkbenchEnabled) return RequestPage(direction < 0);
            return RequestPage((MaintenancePage)Wrap((int)page + direction, 3));
        }

        private Button PageTab(MaintenancePage selected) => selected switch
        {
            MaintenancePage.Repair => repairTab,
            MaintenancePage.Refit => refitTab,
            MaintenancePage.Fabricate => fabricateTab,
            _ => throw new ArgumentOutOfRangeException(nameof(selected))
        };

        private void BindWorkbenchControls(VisualElement root)
        {
            fabricateTab = tabs.Q<Button>("fabricate-tab");
            repairTargets = root.Q("repair-targets");
            chassisButton = repairTargets.Q<Button>("workbench-chassis");
            equipmentRepairButton = repairTargets.Q<Button>("workbench-equipment");
            workbenchFilters = root.Q("workbench-filters");
            workbenchFilterButtons = workbenchFilters.Q("workbench-filter-buttons");
            workbenchContent = root.Q("workbench-content");
            workbenchControls = root.Q("workbench-footer-actions");
            workbenchPageHint = root.Q("workbench-page-hint");
            workbenchCards = workbenchContent.Q("workbench-card-row");
            workbenchConfirm = workbenchContent.Q<Button>("workbench-confirm");
            workbenchHold = workbenchConfirm.Q<ArchiveHoldCircleElement>("workbench-hold");
            workbenchInspect = workbenchContent.Q<Button>("workbench-inspect");
            workbenchDrawing = workbenchInspect.Q<RefitModulePreviewElement>("workbench-drawing");
            workbenchInspectFooter = workbenchControls.Q<Button>("workbench-inspect-footer");
            BindClick(fabricateTab, () => RequestPage(MaintenancePage.Fabricate));
            BindClick(chassisButton, () => SelectRepairTarget(false));
            BindClick(equipmentRepairButton, () => SelectRepairTarget(true));
            BindClick(workbenchInspect, OpenInspection);
            BindClick(workbenchInspectFooter, OpenInspection);
            RegisterRepairPointerCallbacks(workbenchConfirm);
            fabricateTab.RegisterCallback<GeometryChangedEvent>(OnTabGeometryChanged);
        }

        private void UnbindWorkbenchControls()
        {
            fabricateTab?.UnregisterCallback<GeometryChangedEvent>(OnTabGeometryChanged);
            if (workbenchConfirm != null) UnregisterRepairPointerCallbacks(workbenchConfirm);
        }

        private void RefreshWorkbenchPage()
        {
            bool show = WorkbenchEnabled;
            screen.EnableInClassList("workbench-enabled", show);
            ShowElement(fabricateTab, show);
            ShowElement(refitTab.Q("refit-tab-key"), !show);
            fabricateTab.EnableInClassList("active-tab", IsFabricatePage);
            ShowElement(repairTargets, show && IsRepairPage);
            ShowElement(workbenchFilters, show && IsFabricatePage);
            ShowElement(workbenchContent, show && IsWorkbenchPage);
            ShowElement(workbenchControls, show && (IsRepairPage || IsFabricatePage));
            ShowElement(workbenchPageHint, show);
            if (show && (IsRepairPage || IsFabricatePage)) RefreshWorkbench();
        }

        private void SelectRepairTarget(bool equipment)
        {
            if (!CanNavigateWorkbench || !IsRepairPage || equipment == equipmentRepair) return;
            ResetWorkbenchTarget();
            equipmentRepair = equipment;
            workbenchIndex = 0;
            RefreshPage();
            (equipment ? equipmentRepairButton : chassisButton).Focus();
        }

        private void SelectBlueprintSlot(int slot)
        {
            if (!CanNavigateWorkbench || !IsFabricatePage || blueprintSlot == slot) return;
            ResetWorkbenchTarget();
            blueprintSlot = slot;
            workbenchIndex = 0;
            RefreshWorkbench();
            workbenchFilterButtons[blueprintSlots.IndexOf(slot)].Focus();
        }

        private void SelectWorkbenchCard(int index)
        {
            if (!CanNavigateWorkbench || index < 0 || index >= WorkbenchCount || workbenchIndex == index) return;
            ResetWorkbenchTarget();
            workbenchIndex = index;
            RefreshWorkbench();
            workbenchCards[index].Focus();
        }

        private bool CanNavigateWorkbench => WorkbenchEnabled && IsVisible && !IsInspectionOpen
            && !IsGoalReprogrammingRequired && !IsPageSwitchPending;

        private void ResetWorkbenchTarget()
        {
            HoldTargetChanged?.Invoke();
            ReleaseRepairPointer();
            SetRepairHoldProgress(0f);
            workbenchReceipt = null;
            completedRepair = null;
        }

        private bool NavigateWorkbenchCategory(int delta)
        {
            if (!CanNavigateWorkbench || (!IsRepairPage && !IsFabricatePage)) return false;
            if (IsRepairPage) SelectRepairTarget(!equipmentRepair);
            else SelectBlueprintSlot(blueprintSlots[Wrap(blueprintSlots.IndexOf(blueprintSlot) + delta, blueprintSlots.Count)]);
            return true;
        }

        private bool NavigateWorkbenchOrder(int delta)
        {
            if (!CanNavigateWorkbench || !IsWorkbenchPage) return false;
            if (WorkbenchCount > 1) SelectWorkbenchCard(Wrap(workbenchIndex + delta, WorkbenchCount));
            return true;
        }

        internal void CommitWorkbench()
        {
            if (!CanHoldWorkbench || WorkbenchCount == 0) return;
            ReleaseRepairPointer();
            var blueprint = IsFabricatePage ? blueprints[workbenchIndex] : null;
            var status = ExchangeWorkbench(workbenchIndex, true);
            bool repaired = status == InventoryExchangeStatus.Ready && !IsFabricatePage;
            if (repaired) completedRepair = repairOptions[workbenchIndex].Location;
            workbenchReceipt = status == InventoryExchangeStatus.Ready
                ? blueprint != null ? $"{workbench.Name(blueprint.Module)} added to Cargo."
                    : $"{workbench.Name(WorkbenchModule.RepairedPrime)} repaired."
                : ExchangeMessage(status);
            RefreshWorkbench(selectRepairResult: repaired);
        }

        private InventoryExchangeStatus ExchangeWorkbench(int index, bool commit) =>
            IsFabricatePage ? workbench.Fabricate(blueprints[index], commit)
                : workbench.RepairPrime(repairOptions[index].Location == RepairLocation.Installed, commit);

        private void RefreshWorkbench(bool selectRepairResult = false)
        {
            bool fabricating = IsFabricatePage;
            chassisButton.EnableInClassList("refit-selected", !equipmentRepair);
            equipmentRepairButton.EnableInClassList("refit-selected", equipmentRepair);
            workbenchControls.Q<Label>("workbench-up-down").text =
                fabricating ? "UP / DOWN   SLOT" : "UP / DOWN   TARGET";
            workbenchControls.Q<Label>("workbench-left-right").text =
                fabricating ? "LEFT / RIGHT   BLUEPRINT" : "LEFT / RIGHT   EQUIPMENT";

            if (fabricating) ReadBlueprints();
            else
            {
                repairOptions.Clear();
                if (equipmentRepair)
                {
                    if (workbench.Installed(1) == WorkbenchModule.DamagedPrime)
                        repairOptions.Add((RepairLocation.Installed, false));
                    if (workbench.InCargo(workbench.Catalog.Item(WorkbenchModule.DamagedPrime)) > 0)
                        repairOptions.Add((RepairLocation.Cargo, false));
                    if (completedRepair is { } location) repairOptions.Add((location, true));
                }
            }

            bool hasOrder = WorkbenchCount > 0;
            ShowElement(workbenchControls.Q("workbench-horizontal-hint"), WorkbenchCount > 1);
            ShowElement(workbenchInspectFooter, hasOrder);
            ShowElement(workbenchContent.Q("workbench-details"), hasOrder);
            ShowElement(workbenchContent.Q("workbench-order"), hasOrder);
            ShowElement(workbenchContent.Q("workbench-library"), hasOrder);
            ShowElement(workbenchContent.Q("workbench-empty"), !hasOrder);
            ShowElement(workbenchConfirm, hasOrder);
            if (!hasOrder)
            {
                workbenchConfirm.SetEnabled(false);
                string title = fabricating ? "NO UNLOCKED BLUEPRINTS" : "NO DAMAGED EQUIPMENT";
                string detail = fabricating ? "Synchronize a climate station to recover blueprints."
                    : "Repairable equipment from the unit and Cargo appears here.";
                WorkbenchText("workbench-empty-title", title);
                WorkbenchText("workbench-empty-detail", detail);
                WorkbenchText("workbench-message", workbenchReceipt);
                return;
            }

            workbenchIndex = selectRepairResult ? WorkbenchCount - 1 : Math.Min(workbenchIndex, WorkbenchCount - 1);
            WorkbenchText("workbench-library-title", fabricating ? "UNLOCKED BLUEPRINTS" : "DAMAGED EQUIPMENT");
            RefreshWorkbenchCards();
            var blueprint = fabricating ? blueprints[workbenchIndex] : null;
            bool repaired = !fabricating && repairOptions[workbenchIndex].Repaired;
            var selected = blueprint?.Module ?? (repaired ? WorkbenchModule.RepairedPrime : WorkbenchModule.DamagedPrime);
            string titleText = workbench.Name(blueprint?.Module ?? WorkbenchModule.RepairedPrime);
            string slot = SlotNames[EquipmentWorkbench.Slot(selected)];
            WorkbenchText("workbench-slot", fabricating ? slot + " / BLUEPRINT" : slot);
            WorkbenchText("workbench-title", titleText.ToUpperInvariant());
            WorkbenchText("workbench-drawing-caption", fabricating ? "ASSEMBLY DRAWING" : "INSPECTION");
            ShowElement(workbenchContent.Q("workbench-optical-damage"), selected == WorkbenchModule.DamagedPrime);
            workbenchDrawing.SetWorkbenchDrawing(EquipmentWorkbench.Drawing(selected), fabricating);
            var status = repaired ? InventoryExchangeStatus.Ready : ExchangeWorkbench(workbenchIndex, false);
            WorkbenchText("workbench-confirm-caption", fabricating ? "HOLD TO FABRICATE" : repaired ? "REPAIRED" : "HOLD TO REPAIR");
            WorkbenchText("workbench-message", workbenchReceipt ?? ExchangeMessage(status));
            workbenchConfirm.SetEnabled(!repaired && status == InventoryExchangeStatus.Ready);

            modalCode.text = slot + (fabricating ? " / BLUEPRINT" : repaired ? " / REPAIRED" : " / DAMAGED");
            modalTitle.text = titleText.ToUpperInvariant();
            modalTitle.EnableInClassList("refit-modal-title-long", modalTitle.text.Length > 22);
            modalNoData.style.display = DisplayStyle.None;
            modalPreview.SetWorkbenchDrawing(EquipmentWorkbench.Drawing(selected), fabricating);
            if (fabricating)
            {
                var details = EquipmentWorkbench.BlueprintDetails(selected);
                SetWorkbenchSpecs("USE", details.Use, details.Description, details.Measure, details.Value, null);
                SetWorkbenchOutput("OUTPUT", "TO CARGO", "1 × " + titleText, "Install from Refit.");
                DrawMaterials(blueprint.Materials);
                modalCaption.text = details.Description;
            }
            else
            {
                bool installed = repairOptions[workbenchIndex].Location == RepairLocation.Installed;
                if (repaired)
                    SetWorkbenchSpecs("CONDITION", "Operational", EquipmentWorkbench.PrimeRestored,
                        "LOCATION", installed ? "Installed" : "In Cargo", null, repaired: true);
                else
                    SetWorkbenchSpecs("CURRENT", "Damaged", EquipmentWorkbench.PrimeFault,
                        "AFTER REPAIR", "Operational", EquipmentWorkbench.PrimeRestored);
                SetWorkbenchOutput("DESTINATION", installed ? "INSTALLED" : "CARGO",
                    installed ? "Camera slot" : titleText, null);
                DrawMaterials(workbench.Catalog.PrimeRepairMaterials, repaired);
                modalCaption.text = repaired ? EquipmentWorkbench.PrimeRestored : EquipmentWorkbench.PrimeFault;
            }
        }

        private void ReadBlueprints()
        {
            blueprints.Clear();
            blueprintSlots.Clear();
            blueprintSlots.Add(-1);
            foreach (var recipe in workbench.Catalog.Blueprints)
            {
                if (!recipe.IsUnlocked) continue;
                int slot = EquipmentWorkbench.Slot(recipe.Module);
                if (!blueprintSlots.Contains(slot)) blueprintSlots.Add(slot);
            }
            blueprintSlots.Sort();
            if (!blueprintSlots.Contains(blueprintSlot)) blueprintSlot = -1;
            foreach (var recipe in workbench.Catalog.Blueprints)
                if (recipe.IsUnlocked && (blueprintSlot == -1 || EquipmentWorkbench.Slot(recipe.Module) == blueprintSlot))
                    blueprints.Add(recipe);

            workbenchFilterButtons.Clear();
            foreach (int slot in blueprintSlots)
            {
                var button = new Button(() => SelectBlueprintSlot(slot)) { text = slot == -1 ? "ALL" : SlotNames[slot] };
                button.AddToClassList("refit-slot");
                button.EnableInClassList("refit-selected", slot == blueprintSlot);
                workbenchFilterButtons.Add(button);
            }
        }

        private void RefreshWorkbenchCards()
        {
            workbenchCards.Clear();
            workbenchCards.EnableInClassList("refit-three-columns", WorkbenchCount >= 3);
            for (int i = 0; i < WorkbenchCount; i++)
            {
                int index = i;
                var button = CreateModuleCard(() => SelectWorkbenchCard(index));
                button.EnableInClassList("refit-module-last", i == WorkbenchCount - 1);
                button.EnableInClassList("refit-selected", i == workbenchIndex);
                var title = button.Q<Label>(className: "refit-module-name");
                var state = button.Q<Label>(className: "refit-module-state");
                if (IsFabricatePage)
                {
                    WorkbenchModule module = blueprints[i].Module;
                    button.Insert(0, MakeLabel(SlotNames[EquipmentWorkbench.Slot(module)], "workbench-card-slot"));
                    title.text = workbench.Name(module).ToUpperInvariant();
                    state.text = ExchangeWorkbench(i, false) switch
                    {
                        InventoryExchangeStatus.Ready => "READY",
                        InventoryExchangeStatus.CargoFull => "CARGO FULL",
                        _ => "MISSING MATERIALS"
                    };
                }
                else
                {
                    button.Insert(0, MakeLabel("CAMERA", "workbench-card-slot"));
                    title.text = workbench.Name(WorkbenchModule.RepairedPrime).ToUpperInvariant();
                    var option = repairOptions[i];
                    state.text = option.Repaired ? "REPAIRED" : option.Location == RepairLocation.Installed ? "INSTALLED" : "CARGO";
                }
                button.EnableInClassList("refit-module-long-name", title.text.Length > 22);
                workbenchCards.Add(button);
            }
        }

        private static Button CreateModuleCard(Action select, string name = null)
        {
            var button = new Button(select) { name = name ?? string.Empty };
            button.AddToClassList("refit-module");
            button.Add(MakeLabel(string.Empty, "refit-module-name"));
            button.Add(MakeLabel(string.Empty, "refit-module-state"));
            var rule = new VisualElement { pickingMode = PickingMode.Ignore };
            rule.AddToClassList("refit-module-rule");
            button.Add(rule);
            return button;
        }

        private void DrawMaterials(InventoryCost[] materials, bool repaired = false)
        {
            var ledger = workbenchContent.Q("workbench-ledger");
            ledger.Clear();
            var header = new VisualElement();
            header.AddToClassList("workbench-ledger-row");
            header.AddToClassList("workbench-ledger-header");
            var spacer = new VisualElement();
            spacer.AddToClassList("workbench-material");
            header.Add(spacer);
            foreach (string column in new[] { "CARGO", "COST", "LEFT" })
                header.Add(MakeLabel(column, "workbench-ledger-cell", "maintenance-eyebrow"));
            ledger.Add(header);
            foreach (var material in materials)
            {
                int count = workbench.InCargo(material.Item);
                int balance = repaired ? count : count - material.Quantity;
                var row = new VisualElement();
                row.AddToClassList("workbench-ledger-row");
                var item = new VisualElement();
                item.AddToClassList("workbench-material");
                var icon = new Image { sprite = material.Item.Image, scaleMode = UnityEngine.ScaleMode.ScaleToFit };
                icon.AddToClassList("maintenance-panel");
                icon.AddToClassList("workbench-material-icon");
                item.Add(icon);
                item.Add(MakeLabel(material.Item.ItemName, "maintenance-body", "workbench-material-name"));
                row.Add(item);
                row.Add(MakeLabel(count.ToString(), "workbench-ledger-cell", "workbench-amount"));
                row.Add(MakeLabel(repaired ? "\u2014" : "\u2212" + material.Quantity,
                    "workbench-ledger-cell", "workbench-amount", "workbench-accent"));
                var remaining = MakeLabel(balance >= 0 ? balance.ToString() : "NEED " + -balance,
                    "workbench-ledger-cell", "workbench-amount");
                remaining.EnableInClassList("workbench-shortage", balance < 0);
                row.Add(remaining);
                ledger.Add(row);
            }
        }

        private void SetWorkbenchSpecs(string left, string value, string description,
            string right, string result, string resultDescription, bool repaired = false)
        {
            WorkbenchText("workbench-spec-left", left);
            WorkbenchText("workbench-value-left", value);
            WorkbenchText("workbench-description-left", description);
            WorkbenchText("workbench-spec-right", right.ToUpperInvariant());
            WorkbenchText("workbench-value-right", result);
            workbenchContent.Q("workbench-value-left").EnableInClassList("workbench-accent", repaired);
            workbenchContent.Q("workbench-value-right").EnableInClassList("workbench-accent", !IsFabricatePage && !repaired);
            WorkbenchText("workbench-description-right", resultDescription);
        }

        private void SetWorkbenchOutput(string label, string destination, string item, string note)
        {
            WorkbenchText("workbench-output-label", label);
            WorkbenchText("workbench-destination", destination);
            WorkbenchText("workbench-output-title", item);
            WorkbenchText("workbench-output-note", note);
            ShowElement(workbenchContent.Q("workbench-output-note"), !string.IsNullOrEmpty(note));
        }

        private void WorkbenchText(string name, string text) => workbenchContent.Q<Label>(name).text = text ?? string.Empty;

        private static Label MakeLabel(string text, params string[] classes)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            foreach (var className in classes) label.AddToClassList(className);
            return label;
        }

        private static void ShowElement(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        private static string ExchangeMessage(InventoryExchangeStatus status) => status switch
        {
            InventoryExchangeStatus.CargoFull => "CARGO FULL",
            InventoryExchangeStatus.MissingItems => "MISSING MATERIALS",
            _ => string.Empty
        };
    }
}
