using System;
using System.Collections.Generic;
using AnimalGame.World;
using UnityEngine;
using UnityEngine.UIElements;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AnimalGame.MainUI.Inventory
{
    /// <summary>Host controls presentation/pause; inventory owns input, data and item interactions.</summary>
    public interface IInventoryHost
    {
        bool IsInventoryOpen { get; }
        float InventoryProgress { get; }
        void OpenInventory();
        void CloseInventory();
    }

    public struct InventoryControllerSettings
    {
        public InventoryRewardTable Rewards;
        public VisualTreeAsset ItemTemplate;
        public float BlinkPeriod, StickDeadzone, RepeatDelay, RepeatInterval, OpenHoldSeconds, CloseHoldSeconds;
    }

    public sealed class InventoryController : IDisposable
    {
        public const int SlotCount = 8;
        public float OpenHoldProgress => Mathf.Clamp01(openHoldElapsed / Mathf.Max(.1f, settings.OpenHoldSeconds));
        public float OpenHoldElapsed => openHoldElapsed;
        public float CloseHoldProgress => Mathf.Clamp01(closeHoldElapsed / Mathf.Max(.1f, settings.CloseHoldSeconds));
        public float CloseHoldElapsed => closeHoldElapsed;
        private readonly IInventoryHost host;
        private InventoryControllerSettings settings;
        internal InventoryControllerSettings Settings => settings;
        private VisualElement root, inventory, grid;
        private InventorySelectionElement selection;
        private readonly Button[] slots = new Button[SlotCount];
        private readonly HashSet<InventoryItem> tutorialHighlightedItems = new();
        private int selectedIndex;
        private bool openHoldLatched;
        private float openHoldElapsed;
        private bool closeHoldLatched;
        private float closeHoldElapsed;
        public int SelectedIndex => selectedIndex;
        public event Action<int> SelectionChanged;
        public InventoryItem[] Items => inventoryStore.Items;

        public InventoryController(IInventoryHost host)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            inventoryStore.Changed += InventoryChanged;
        }

        public void Configure(InventoryControllerSettings value) => settings = value;

        public void Bind(VisualElement nextRoot, VisualElement panel, VisualElement nextGrid,
            InventorySelectionElement nextSelection)
        {
            ResetInventoryInteraction();
            infoView?.Dispose();
            infoView = null;
            RemoveCasePreview();
            root = nextRoot; inventory = panel; grid = nextGrid; selection = nextSelection;
            BuildSlots();
        }

        public void RefreshLayout()
        {
            grid.SetEnabled(CanInteractInventory);
            foreach (Button slot in slots)
                if (slot != null) slot.pickingMode = host.IsInventoryOpen ? PickingMode.Position : PickingMode.Ignore;
            SelectItem(selectedIndex);
            PositionInteractionMenu();
        }

        public void Tick() { HandleInput(); UpdateInventoryStars(); }

        internal void ConsumeOpenHold()
        {
            openHoldElapsed = 0f;
            openHoldLatched = true;
        }

        public void Suspend()
        {
            ResetInventoryInteraction();
            openHoldElapsed = 0; openHoldLatched = false;
            closeHoldElapsed = 0; closeHoldLatched = false;
            stickDirection = Vector2Int.zero;
        }

        public void Dispose()
        {
            Suspend();
            infoView?.Dispose();
            RemoveCasePreview();
            SetTutorialHighlightedItems(null);
            if (inventoryEventRoot != null) inventoryEventRoot.UnregisterCallback<PointerMoveEvent>(InventoryPointerMoved);
            inventoryStore.Changed -= InventoryChanged;
        }

        private readonly InventoryStore inventoryStore = new(SlotCount);
        public InventoryStore Inventory => inventoryStore;
        public InventoryInteractionState InteractionState => host.IsInventoryOpen ? interactionState : InventoryInteractionState.Closed;
        public event Action<InventoryItem> UseRequested;
        public event Action<InventoryItem> InfoRequested;
        // Assign a handler later to show a quantity picker. Without one, discard the whole stack.
        public Action<int> DiscardRequested { get; set; }

        private InventoryInteractionState interactionState = InventoryInteractionState.Browse;
        private InventoryInteractionMenuElement interactionMenu;
        private InventoryItemInfoView infoView;
        private VisualElement casePreview;
        private CaseSlotGrid caseGrid;
        private int caseTarget = -1;
        private Label caseHint;
        private readonly Label[] itemStars = new Label[SlotCount];
        private Label cargoStar;
        private VisualElement inventoryEventRoot;
        private bool inventoryDataBound;
        private int menuSource = -1, moveSource = -1, moveTarget = -1;
        private InventoryItem movingItem;
        private int movingQuantity, lastInventoryActionFrame = -1;
        private Vector2Int stickDirection;
        private float stickRepeatAt;
        private bool CanInteractInventory => host.IsInventoryOpen && host.InventoryProgress >= .98f;

        public void InitializeInventoryData(IReadOnlyList<InventoryItem> defaultItems)
        {
            if (inventoryDataBound) return;
            inventoryDataBound = true;
            for (int i = 0; defaultItems != null && i < Mathf.Min(SlotCount, defaultItems.Count); i++)
                inventoryStore.Set(i, defaultItems[i]);
        }

        public InventoryStore.AddResult AddItem(InventoryItem item, int quantity = 1)
        {
            return inventoryStore.Add(item, quantity);
        }

        public InventoryStore.AddResult GrantRecycleRewards(RecyclableSize size)
        {
            return settings.Rewards != null ? settings.Rewards.Grant(size, inventoryStore) : default;
        }

        public bool IsRecycleRewardItem(InventoryItem item) => settings.Rewards != null && settings.Rewards.ContainsItem(item);

        /// <summary>Presentation only: follows these materials when stacks move, without acknowledging new items.</summary>
        public void SetTutorialHighlightedItems(IReadOnlyCollection<InventoryItem> items)
        {
            if (items == null)
            {
                if (tutorialHighlightedItems.Count == 0) return;
                tutorialHighlightedItems.Clear();
            }
            else
            {
                if (tutorialHighlightedItems.SetEquals(items)) return;
                tutorialHighlightedItems.Clear();
                foreach (InventoryItem item in items)
                    if (item != null) tutorialHighlightedItems.Add(item);
            }
            for (int i = 0; i < SlotCount; i++) RefreshTutorialHighlight(i);
        }

        public void SetItem(int index, InventoryItem item)
        {
            inventoryStore.Set(index, item);
        }

        private void InventoryChanged(int index)
        {
            if (interactionState == InventoryInteractionState.Move &&
                (index == moveSource || index == moveTarget)) ResetInventoryInteraction();
            if (index == menuSource && (interactionState is InventoryInteractionState.Menu or InventoryInteractionState.Info))
                ResetInventoryInteraction();
            RefreshItem(index);
            if (index == selectedIndex) UpdateCasePreview();
            UpdateInventoryStars();
        }

        private void BuildSlots()
        {
            ResetInventoryInteraction();
            grid.Clear();
            for (int i = 0; i < SlotCount; i++)
            {
                int index = i;
                var button = new Button(() => ClickInventorySlot(index))
                    { name = "InventorySlot" + (i + 1), userData = Items[i], focusable = false };
                button.AddToClassList("inventory-slot");
                button.style.position = Position.Absolute;
                button.style.left = new Length((i % 2) * 50, LengthUnit.Percent);
                button.style.top = new Length((i / 2) * 25, LengthUnit.Percent);
                // InventoryController owns navigation and submit; Toolkit must not also invoke the focused button.
                button.RegisterCallback<NavigationMoveEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
                button.RegisterCallback<NavigationSubmitEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
                button.RegisterCallback<PointerLeaveEvent>(_ =>
                {
                    if (CanInteractInventory && interactionState == InventoryInteractionState.Move) SetMoveTarget(-1);
                });
                grid.Add(button); slots[i] = button;
                RefreshItem(i);
            }
            if (interactionMenu != null) interactionMenu.RemoveFromHierarchy();
            interactionMenu = new InventoryInteractionMenuElement { name = "InventoryInteractionMenu" };
            interactionMenu.style.display = DisplayStyle.None;
            interactionMenu.Pressed += ExecuteInventoryAction;
            interactionMenu.Hovered += index =>
            {
                if (CanInteractInventory && interactionState == InventoryInteractionState.Menu)
                    interactionMenu.Select(index);
            };
            inventory.Add(interactionMenu);
            cargoStar = inventory.Q<Label>("Label-AStar");
            if (cargoStar != null) cargoStar.pickingMode = PickingMode.Ignore;
            if (inventoryEventRoot != null) inventoryEventRoot.UnregisterCallback<PointerMoveEvent>(InventoryPointerMoved);
            inventoryEventRoot = root;
            root.RegisterCallback<PointerMoveEvent>(InventoryPointerMoved);
            SelectItem(selectedIndex);
            UpdateInventoryStars();
        }

        private void RefreshItem(int index)
        {
            Button button = slots[index];
            if (button == null) return;
            button.Clear(); button.userData = Items[index];
            VisualElement content;
            if (settings.ItemTemplate != null) content = settings.ItemTemplate.CloneTree();
            else
            {
                content = new VisualElement();
                content.Add(new EmptyInventoryElement { name = "EmptyItem", style =
                    { position = Position.Absolute, left = 0, right = 0, top = 0, bottom = 0 } });
                content.Add(new Image { name = "ItemImage", style =
                    { position = Position.Absolute, left = 12, right = 12, top = 12, bottom = 38 } });
                content.Add(new Label { name = "ItemName", style =
                    { position = Position.Absolute, left = 8, right = 8, bottom = 8, height = 30,
                      unityTextAlign = TextAnchor.LowerLeft, color = Color.white, fontSize = 18 } });
                content.Add(new Label("*") { name = "ItemAStar", style =
                    { position = Position.Absolute, right = 8, top = 8, width = 35, height = 29, fontSize = 47,
                      color = HudDrawing.Yellow, unityTextAlign = TextAnchor.MiddleCenter } });
            }
            content.AddToClassList("empty-item");
            content.pickingMode = PickingMode.Ignore;
            foreach (var child in content.Query<VisualElement>().ToList()) child.pickingMode = PickingMode.Ignore;
            button.Add(content);
            InventoryItem item = Items[index];
            bool preview = interactionState == InventoryInteractionState.Move && moveTarget == index && item == null;
            if (preview) item = movingItem;
            InventorySlotContent.Show(content, item, preview ? movingQuantity : inventoryStore.Quantity(index), preview);
            if (item != null && !preview) content.Q<EmptyInventoryElement>("EmptyItem")?.RemoveFromHierarchy();
            itemStars[index] = content.Q<Label>("ItemAStar");
            if (itemStars[index] != null)
            {
                bool show = preview ? inventoryStore.IsUnread(moveSource) : inventoryStore.IsUnread(index);
                itemStars[index].style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            }
            RefreshTutorialHighlight(index);
        }

        private void RefreshTutorialHighlight(int index)
        {
            Button button = slots[index];
            if (button == null) return;
            bool highlighted = Items[index] != null && inventoryStore.Quantity(index) > 0
                && tutorialHighlightedItems.Contains(Items[index]);
            button.EnableInClassList("inventory-slot--tutorial-material", highlighted);
            var outline = button.Q<InventoryTutorialHighlightElement>("InventoryTutorialHighlight");
            if (!highlighted) { outline?.RemoveFromHierarchy(); return; }
            if (outline == null)
            {
                outline = new InventoryTutorialHighlightElement { name = "InventoryTutorialHighlight" };
                button.Add(outline);
            }
        }

        private void UpdateInventoryStars()
        {
            float opacity = EvaluateNewItemStarOpacity(Time.unscaledTime, settings.BlinkPeriod);
            if (cargoStar != null)
            {
                cargoStar.style.display = inventoryStore.HasUnread ? DisplayStyle.Flex : DisplayStyle.None;
                cargoStar.style.opacity = opacity;
            }
            foreach (Label star in itemStars) if (star != null) star.style.opacity = opacity;
        }

        public static float EvaluateNewItemStarOpacity(float time, float period) =>
            .75f + .25f * Mathf.Cos(time * Mathf.PI * 2 / Mathf.Max(.1f, period));

        private bool CanMoveIntoCase => interactionState == InventoryInteractionState.Move &&
            moveSource >= 0 && selectedIndex != moveSource && inventoryStore.CaseAt(moveSource) == null &&
            inventoryStore.CaseAt(selectedIndex) != null;

        private void UpdateCasePreview()
        {
            var contents = host.IsInventoryOpen && (interactionState is InventoryInteractionState.Browse or InventoryInteractionState.Move)
                ? inventoryStore.CaseAt(selectedIndex) : null;
            if (contents != null && inventory != null)
            {
                if (casePreview == null)
                {
                    casePreview = Resources.Load<VisualTreeAsset>("UI/Main/TwoSlotCase").Instantiate();
                    casePreview.name = "CarriedCasePreview";
                    casePreview.AddToClassList("carried-case-preview");
                    casePreview.pickingMode = PickingMode.Ignore;
                    caseGrid = new CaseSlotGrid(casePreview.Q("CaseGrid"), contents.Capacity, "MiniCase",
                        settings.ItemTemplate, SetCaseTarget, ClickCaseTarget, miniature: true);
                    caseHint = new Label { name = "MiniCaseHint", pickingMode = PickingMode.Ignore };
                    caseHint.AddToClassList("case-move-hint");
                    casePreview.Add(caseHint);
                    inventory.Add(casePreview);
                }
                if (caseGrid.Store != contents) caseTarget = -1;
                caseGrid.Bind(contents);
                casePreview.style.display = DisplayStyle.Flex;
                casePreview.style.left = inventory.layout.width - 2f;
                casePreview.style.top = grid.layout.y + slots[selectedIndex].layout.y;
                caseGrid.Select(caseTarget, CanMoveIntoCase ? inventoryStore : null, moveSource);
                caseHint.style.display = CanMoveIntoCase ? DisplayStyle.Flex : DisplayStyle.None;
                if (CanMoveIntoCase)
                {
                    var targetItem = caseTarget >= 0 ? contents.Items[caseTarget] : null;
                    caseHint.text = caseTarget < 0 ? "A   CHOOSE CASE SLOT"
                        : targetItem != null && targetItem != movingItem ? "SLOT OCCUPIED"
                        : targetItem != null && contents.Quantity(caseTarget) == targetItem.MaxStack ? "STACK FULL"
                        : "A   PLACE     B   BACK";
                }
            }
            else if (casePreview != null)
            {
                caseTarget = -1;
                caseGrid.Bind(null);
                casePreview.style.display = DisplayStyle.None;
            }
            if (selection != null) selection.style.display = caseTarget < 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void SetCaseTarget(int index)
        {
            if (!CanMoveIntoCase) return;
            caseTarget = index;
            UpdateCasePreview();
        }

        private void ClickCaseTarget(int index)
        {
            if (!CanInteractInventory || !CanMoveIntoCase || lastInventoryActionFrame == Time.frameCount) return;
            SetCaseTarget(index);
            ConfirmInventoryMove();
        }

        private void RemoveCasePreview()
        {
            caseGrid?.Dispose();
            casePreview?.RemoveFromHierarchy();
            caseGrid = null;
            casePreview = null;
            caseTarget = -1;
        }

        // Public programmatic/layout selection is deliberately passive (does not acknowledge new items).
        public void SelectItem(int index)
        {
            int next = Mathf.Clamp(index, 0, SlotCount - 1);
            bool changed = next != selectedIndex;
            selectedIndex = next;
            if (changed) caseTarget = -1;
            if (changed) SelectionChanged?.Invoke(selectedIndex);
            UpdateCasePreview();
            if (selection == null || slots[selectedIndex] == null || !Positive(grid.layout.width)) return;
            float inset = InventorySelectionElement.InnerFrameInset;
            Vector2 offset = grid.layout.position + slots[selectedIndex].layout.position
                - selection.layout.position - Vector2.one * inset;
            selection.style.translate = new Translate(offset.x, offset.y);
            selection.style.width = slots[selectedIndex].layout.width + inset * 2;
            selection.style.height = slots[selectedIndex].layout.height + inset * 2;
        }

        private void InventoryPointerMoved(PointerMoveEvent evt)
        {
            if (interactionState == InventoryInteractionState.Info) return;
            if (!CanInteractInventory || evt.deltaPosition.sqrMagnitude == 0) return;
            VisualElement target = evt.target as VisualElement;
            if (target != null && interactionMenu.Contains(target)) return;
            if (target != null && casePreview != null && casePreview.Contains(target)) return;
            int index = -1;
            for (VisualElement node = target; node != null; node = node.parent)
                for (int i = 0; i < SlotCount; i++) if (node == slots[i]) index = i;
            if (interactionState == InventoryInteractionState.Move)
            {
                if (index >= 0) caseTarget = -1;
                SetMoveTarget(index);
                return;
            }
            if (index < 0) return;
            if (interactionState == InventoryInteractionState.Menu)
            {
                if (index == menuSource || Items[index] == null) return;
                ResetInventoryInteraction();
            }
            SelectItem(index);
            inventoryStore.MarkViewed(index);
        }

        private void ClickInventorySlot(int index)
        {
            if (!CanInteractInventory || CancelInventoryInputPending() || lastInventoryActionFrame == Time.frameCount) return;
            if (interactionState == InventoryInteractionState.Move)
            {
                caseTarget = -1;
                SetMoveTarget(index); ConfirmInventoryMove(); return;
            }
            if (interactionState is InventoryInteractionState.Menu or InventoryInteractionState.Info) return;
            SelectItem(index); inventoryStore.MarkViewed(index);
            OpenInteractionMenu();
        }

        private void OpenInteractionMenu()
        {
            if (Items[selectedIndex] == null) return;
            menuSource = selectedIndex;
            interactionState = InventoryInteractionState.Menu;
            var contents = inventoryStore.CaseAt(menuSource);
            interactionMenu.SetActionEnabled(3, contents == null || !Array.Exists(contents.Items, item => item != null),
                "Empty the case before discarding.");
            UpdateCasePreview();
            interactionMenu.Select(0);
            interactionMenu.style.display = DisplayStyle.Flex;
            PositionInteractionMenu();
            lastInventoryActionFrame = Time.frameCount;
        }

        private void PositionInteractionMenu()
        {
            if (interactionState != InventoryInteractionState.Menu || menuSource < 0) return;
            Rect slot = slots[menuSource].layout;
            Vector2 anchor = grid.layout.position + slot.center;
            interactionMenu.style.left = anchor.x;
            interactionMenu.style.top = anchor.y - (menuSource >= 6 ? slot.height * 2 : 0);
            interactionMenu.style.width = slot.width;
            interactionMenu.style.height = slot.height * 2;
        }

        private void ExecuteInventoryAction(int action)
        {
            if (!CanInteractInventory || interactionState != InventoryInteractionState.Menu ||
                CancelInventoryInputPending() || lastInventoryActionFrame == Time.frameCount) return;
            int source = menuSource;
            InventoryItem item = Items[source];
            var contents = inventoryStore.CaseAt(source);
            if (action == 3 && contents != null && Array.Exists(contents.Items, value => value != null)) return;
            ResetInventoryInteraction();
            lastInventoryActionFrame = Time.frameCount;
            if (item == null) return;
            switch (action)
            {
                case 0:
                    if (contents == null) UseRequested?.Invoke(item);
                    else if (host is MainUI hud && hud.TryPlaceInventoryCase(source)) host.CloseInventory();
                    break;
                case 1:
                    infoView ??= new InventoryItemInfoView(root, BackInventory);
                    interactionState = InventoryInteractionState.Info;
                    menuSource = source;
                    UpdateCasePreview();
                    infoView.Show(item, inventoryStore.Quantity(source), "CARGO", source, contents);
                    InfoRequested?.Invoke(item);
                    break;
                case 2:
                    interactionState = InventoryInteractionState.Move;
                    moveSource = source; movingItem = item; movingQuantity = inventoryStore.Quantity(source);
                    UpdateCasePreview();
                    break;
                case 3:
                    if (DiscardRequested != null) DiscardRequested(source);
                    else inventoryStore.Set(source, null);
                    break;
            }
        }

        private void SetMoveTarget(int index)
        {
            int old = moveTarget;
            // Only a valid slot changes the frame. Leaving the grid or hitting its edge
            // keeps the current slot's preview; an occupied current slot has no preview.
            if (index >= 0 && index < SlotCount) SelectItem(index);
            moveTarget = Items[selectedIndex] == null ? selectedIndex : -1;
            if (old == moveTarget) return;
            if (old >= 0) RefreshItem(old);
            if (moveTarget >= 0) RefreshItem(moveTarget);
        }

        private void ConfirmInventoryMove()
        {
            if (interactionState != InventoryInteractionState.Move || CancelInventoryInputPending() ||
                moveSource < 0 || Items[moveSource] != movingItem ||
                inventoryStore.Quantity(moveSource) != movingQuantity) return;
            if (CanMoveIntoCase)
            {
                if (caseTarget < 0) SetCaseTarget(0);
                else
                {
                    int caseSlot = selectedIndex;
                    if (inventoryStore.MoveOrMergeTo(moveSource, caseGrid.Store, caseTarget))
                    {
                        ResetInventoryInteraction();
                        SelectItem(caseSlot);
                    }
                }
                lastInventoryActionFrame = Time.frameCount;
                return;
            }
            // Confirming the source completes the operation without changing the stack.
            if (selectedIndex == moveSource)
            {
                ResetInventoryInteraction();
                lastInventoryActionFrame = Time.frameCount;
                return;
            }
            if (moveTarget < 0 || Items[moveTarget] != null) return;
            int source = moveSource, target = moveTarget;
            ResetInventoryInteraction();
            if (inventoryStore.Move(source, target)) SelectItem(target);
            lastInventoryActionFrame = Time.frameCount;
        }

        public void ResetInventoryInteraction()
        {
            int preview = moveTarget, source = moveSource;
            if (interactionState == InventoryInteractionState.Info)
            {
                infoView.Hide();
                stickRepeatAt = float.PositiveInfinity;
            }
            interactionState = InventoryInteractionState.Browse;
            caseTarget = -1;
            moveTarget = moveSource = menuSource = -1; movingItem = null; movingQuantity = 0;
            if (interactionMenu != null) interactionMenu.style.display = DisplayStyle.None;
            if (preview >= 0) RefreshItem(preview);
            if (source >= 0) SelectItem(source);
            UpdateCasePreview();
        }

        public void BackInventory()
        {
            if (!host.IsInventoryOpen) return;
            if (caseTarget >= 0) SetCaseTarget(-1);
            else if (interactionState != InventoryInteractionState.Browse) ResetInventoryInteraction();
            else host.CloseInventory();
            lastInventoryActionFrame = Time.frameCount;
        }

        // Pointer callbacks can run before Update. Give cancellation priority there as well.
        private bool CancelInventoryInputPending()
        {
            if (IsCloseHoldPending()) return true;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.nKey.wasPressedThisFrame) return true;
            foreach (Gamepad pad in Gamepad.all)
                if (pad.added && pad.buttonEast.wasPressedThisFrame) return true;
            if (interactionState == InventoryInteractionState.Move && Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
                return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current == null)
#endif
                if (Input.GetKeyDown(KeyCode.N)) return true;
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null)
#endif
                if (interactionState == InventoryInteractionState.Move && Input.GetMouseButtonDown(1)) return true;
#endif
            return false;
        }

        private bool IsCloseHoldPending()
        {
            if (!host.IsInventoryOpen || closeHoldLatched
                || closeHoldElapsed + Time.unscaledDeltaTime < Mathf.Max(.1f, settings.CloseHoldSeconds))
                return false;
#if ENABLE_INPUT_SYSTEM
            foreach (Gamepad pad in Gamepad.all)
                if (pad.added && pad.dpad.left.isPressed) return true;
#endif
            return false;
        }

        private void NavigateInventory(Vector2Int direction)
        {
            if (caseTarget >= 0)
            {
                if (direction.x != 0) SetCaseTarget(Mathf.Clamp(caseTarget + direction.x, 0, 1));
                return;
            }
            if (interactionState == InventoryInteractionState.Menu)
            {
                interactionMenu.Select(interactionMenu.SelectedIndex + direction.y); return;
            }
            int column = selectedIndex % 2 + direction.x, row = selectedIndex / 2 + direction.y;
            if (column < 0 || column > 1 || row < 0 || row > 3)
            {
                if (CanMoveIntoCase && column > 1) { SetCaseTarget(0); return; }
                if (interactionState == InventoryInteractionState.Move) SetMoveTarget(-1);
                return;
            }
            int index = row * 2 + column;
            if (interactionState == InventoryInteractionState.Move) SetMoveTarget(index);
            else { SelectItem(index); inventoryStore.MarkViewed(index); }
        }

        private void HandleInput()
        {
            if (MainUI.WorldPanelOpen || AnimalGame.MapTest.HeightMapPlayerSceneBootstrap.StationPlugOwnsInput
                || AnimalGame.AnimalDebug.DebugUI.BlocksOtherPanels)
            {
                openHoldElapsed = closeHoldElapsed = 0f;
                openHoldLatched = closeHoldLatched = true;
                return;
            }
            bool toggle = false, close = false, heldOpen = false, heldClose = false, confirm = false, rightClick = false;
            bool readingInfo = interactionState == InventoryInteractionState.Info;
            Vector2Int navigation = Vector2Int.zero;
            Vector2 stick = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                toggle = Keyboard.current.nKey.wasPressedThisFrame;
                close = host.IsInventoryOpen && Keyboard.current.escapeKey.wasPressedThisFrame;
                confirm = Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame;
                if (readingInfo) stick.y = (Keyboard.current.upArrowKey.isPressed ? 1f : 0f)
                    - (Keyboard.current.downArrowKey.isPressed ? 1f : 0f);
                if (Keyboard.current.leftArrowKey.wasPressedThisFrame) navigation.x = -1;
                if (Keyboard.current.rightArrowKey.wasPressedThisFrame) navigation.x = 1;
                if (Keyboard.current.upArrowKey.wasPressedThisFrame) navigation.y = -1;
                if (Keyboard.current.downArrowKey.wasPressedThisFrame) navigation.y = 1;
            }
            rightClick = Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
            foreach (Gamepad pad in Gamepad.all)
            {
                if (!pad.added) continue;
                heldOpen |= pad.dpad.right.isPressed;
                heldClose |= pad.dpad.left.isPressed;
                close |= pad.buttonEast.wasPressedThisFrame;
                confirm |= pad.buttonSouth.wasPressedThisFrame;
                if (pad.dpad.left.wasPressedThisFrame) navigation.x = -1;
                if (pad.dpad.right.wasPressedThisFrame) navigation.x = 1;
                if (pad.dpad.up.wasPressedThisFrame) navigation.y = -1;
                if (pad.dpad.down.wasPressedThisFrame) navigation.y = 1;
                Vector2 value = pad.leftStick.ReadValue();
                if (readingInfo)
                {
                    float dpadScroll = pad.dpad.ReadValue().y;
                    value = new Vector2(0f, dpadScroll != 0f ? dpadScroll : value.y);
                }
                if (value.sqrMagnitude > stick.sqrMagnitude) stick = value;
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current == null)
#endif
            {
                toggle = Input.GetKeyDown(KeyCode.N);
                close |= host.IsInventoryOpen && Input.GetKeyDown(KeyCode.Escape);
                confirm |= Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
                if (readingInfo) stick.y = (Input.GetKey(KeyCode.UpArrow) ? 1f : 0f)
                    - (Input.GetKey(KeyCode.DownArrow) ? 1f : 0f);
                if (Input.GetKeyDown(KeyCode.LeftArrow)) navigation.x = -1;
                if (Input.GetKeyDown(KeyCode.RightArrow)) navigation.x = 1;
                if (Input.GetKeyDown(KeyCode.UpArrow)) navigation.y = -1;
                if (Input.GetKeyDown(KeyCode.DownArrow)) navigation.y = 1;
            }
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null)
#endif
                rightClick = Input.GetMouseButtonDown(1);
#endif
            if (toggle || close || (readingInfo && rightClick))
            {
                if (host.IsInventoryOpen)
                {
                    if (lastInventoryActionFrame != Time.frameCount) BackInventory();
                }
                else if (toggle) { host.OpenInventory(); lastInventoryActionFrame = Time.frameCount; }
                // A right hold used for opening must be released after cancelling/closing.
                openHoldLatched = heldOpen;
                closeHoldElapsed = 0f;
                closeHoldLatched = heldClose;
                return;
            }
            if (!heldClose)
            {
                closeHoldElapsed = 0f;
                closeHoldLatched = false;
            }
            else if (!host.IsInventoryOpen)
            {
                closeHoldElapsed = 0f;
                closeHoldLatched = true;
            }
            else if (!closeHoldLatched)
            {
                closeHoldElapsed += Time.unscaledDeltaTime;
                if (closeHoldElapsed >= Mathf.Max(.1f, settings.CloseHoldSeconds))
                {
                    closeHoldLatched = true;
                    openHoldElapsed = 0f;
                    openHoldLatched = heldOpen;
                    if (readingInfo) BackInventory();
                    else host.CloseInventory();
                    lastInventoryActionFrame = Time.frameCount;
                    return;
                }
            }
            if (rightClick && interactionState == InventoryInteractionState.Move)
            {
                ResetInventoryInteraction(); lastInventoryActionFrame = Time.frameCount; return;
            }
            if (!heldOpen) { openHoldElapsed = 0; openHoldLatched = false; }
            else if (!host.IsInventoryOpen && !openHoldLatched)
            {
                openHoldElapsed += Time.unscaledDeltaTime;
                if (openHoldElapsed >= settings.OpenHoldSeconds)
                {
                    openHoldLatched = true; host.OpenInventory(); lastInventoryActionFrame = Time.frameCount;
                }
            }
            Vector2Int direction = Vector2Int.zero;
            if (Mathf.Max(Mathf.Abs(stick.x), Mathf.Abs(stick.y)) >= settings.StickDeadzone)
                direction = Mathf.Abs(stick.x) > Mathf.Abs(stick.y)
                    ? new Vector2Int(stick.x > 0 ? 1 : -1, 0) : new Vector2Int(0, stick.y > 0 ? -1 : 1);
            if (direction != stickDirection)
            {
                stickDirection = direction; stickRepeatAt = Time.unscaledTime + settings.RepeatDelay;
                if (navigation == Vector2Int.zero) navigation = direction;
            }
            else if (direction != Vector2Int.zero && Time.unscaledTime >= stickRepeatAt)
            {
                stickRepeatAt = Time.unscaledTime + settings.RepeatInterval;
                if (navigation == Vector2Int.zero) navigation = direction;
            }
            if (!CanInteractInventory || lastInventoryActionFrame == Time.frameCount) return;
            if (readingInfo)
            {
                if (navigation.y != 0) infoView.Scroll(navigation.y);
                return;
            }
            if (navigation != Vector2Int.zero) NavigateInventory(navigation);
            if (!confirm) return;
            if (interactionState == InventoryInteractionState.Move) ConfirmInventoryMove();
            else if (interactionState == InventoryInteractionState.Menu) ExecuteInventoryAction(interactionMenu.SelectedIndex);
            else { inventoryStore.MarkViewed(selectedIndex); OpenInteractionMenu(); }
        }
        private static bool Positive(float x) => x > 0 && !float.IsNaN(x) && !float.IsInfinity(x);
    }
}
