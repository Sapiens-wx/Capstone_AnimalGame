using System;
using System.Reflection;
using AnimalGame.MainUI.Inventory;
using AnimalGame.World;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;
#endif
using Hud = AnimalGame.MainUI.MainUI;
using Object = UnityEngine.Object;

namespace AnimalGame.Editor
{
    public static class InventoryRegressionChecks
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static int checks;
        [MenuItem("Animal Game/Validation/Run Inventory Checks")]
        public static void Run()
        {
            checks = 0;
            var metal = AssetDatabase.LoadAssetAtPath<InventoryItem>("Assets/Data/Inventory/Items/MetalScrap.asset");
            var synthetic = AssetDatabase.LoadAssetAtPath<InventoryItem>("Assets/Data/Inventory/Items/SyntheticScrap.asset");
            var rewards = AssetDatabase.LoadAssetAtPath<InventoryRewardTable>("Assets/Data/Inventory/InventoryRewards.asset");
            Check(metal != null && synthetic != null && rewards != null, "Configured resources load");
            Check(metal.Image != null && synthetic.Image != null, "Scrap sprites resolve");
            var store = new InventoryStore();
            store.Add(metal, 9); store.MarkViewed(0);
            var result = store.Add(metal, 2);
            Check(result.Added == 2 && store.Quantity(0) == 10 && store.Quantity(1) == 1, "9+2 stacks before occupying the next slot");
            Check(!store.IsUnread(0) && !store.IsUnread(1), "Known type never gains another star");
            store = new InventoryStore(); store.Add(metal, 11); store.Add(synthetic, 1);
            Check(store.IsUnread(0) && store.IsUnread(1) && store.IsUnread(2), "New types mark each initial stack");
            store.MarkViewed(0);
            Check(store.HasUnread && store.IsUnread(1) && store.IsUnread(2), "Viewing one stack preserves all others");
            store.MarkViewed(1); store.MarkViewed(2);
            Check(!store.HasUnread, "All viewed clears aggregate");
            store.Set(0, null); store.Add(metal, 1);
            Check(!store.IsUnread(0), "Discarding does not forget a discovered type");
            store = new InventoryStore(1); store.Add(metal, 9); result = store.Add(metal, 4);
            Check(result.Added == 1 && result.Remaining == 3 && store.Quantity(0) == 10, "Partial capacity reports ignored overflow");
            result = store.Add(synthetic, 1);
            Check(result.Added == 0 && result.Remaining == 1 && store.Items[0] == metal, "Full inventory never overwrites");
            store.Set(0, null); store.Add(synthetic, 1);
            Check(store.IsUnread(0), "Previously rejected type is still new when first accepted");
            store = new InventoryStore();
            rewards.Grant(RecyclableSize.Small, store, () => 0);
            Check(store.Items[0] == metal && store.Quantity(0) == 1, "Small reward metal branch");
            store = new InventoryStore(); rewards.Grant(RecyclableSize.Small, store, () => .999f);
            Check(store.Items[0] == synthetic && store.Quantity(0) == 1, "Small reward synthetic branch");
            store = new InventoryStore(); rewards.Grant(RecyclableSize.Medium, store, () => 0);
            Check(store.Items[0] == metal && store.Quantity(0) == 2, "Medium reward same type merges");
            store = new InventoryStore(); rewards.Grant(RecyclableSize.Medium, store, () => .999f);
            Check(store.Items[0] == metal && store.Items[1] == synthetic && store.HasUnread, "Medium reward produces two new types");
            Check(rewards.Grant(RecyclableSize.Big, store).Added == 0, "No invented big garbage reward");
            Check(!store.Move(0, 1), "Occupied destination cannot merge or swap");
            Check(store.Move(0, 7) && store.Quantity(7) == 1 && store.Items[0] == null && store.IsUnread(7), "Move preserves quantity and unread state");
            CheckConsumption(metal, synthetic);
            CheckTransfers(metal, synthetic);
            CheckMovesBetweenStores(metal, synthetic);
            CheckPortableCases(metal, synthetic);
            CheckUI(metal, synthetic);
            Debug.Log("INVENTORY CHECKS PASSED: " + checks);
        }

        private static void CheckPortableCases(InventoryItem metal, InventoryItem synthetic)
        {
            var definition = AssetDatabase.LoadAssetAtPath<InventoryItem>("Assets/Data/Inventory/Items/PortableSampleCase.asset");
            var cargo = new InventoryStore(3);
            var warehouse = new InventoryStore(1);
            var first = InventoryStore.CreateCase();
            var second = InventoryStore.CreateCase();
            first.Set(1, metal, 8);
            second.Set(0, synthetic, 3);
            Check(cargo.TryAddCase(definition, first) && cargo.TryAddCase(definition, second)
                && !warehouse.TryAddCase(definition, first), "Two separate cases keep unique contents and ownership");
            cargo.Set(2, metal, 5);
            Check(cargo.MoveOrMergeTo(2, first, 1) && first.Quantity(1) == 10 && cargo.Quantity(2) == 3
                && second.Quantity(0) == 3, "Moving into a case fills only the selected stack and retains overflow");
            Check(!cargo.MoveOrMergeTo(1, first, 0) && cargo.TransferTo(1, first).Added == 0
                && first.Items[0] == null, "Neither transfer path can nest a case");
            Check(cargo.TransferTo(0, warehouse).Added == 1 && warehouse.CaseAt(0) == first
                && cargo.CaseAt(0) == null && cargo.CaseAt(1) == second, "Warehouse transfer preserves both case identities");
            Check(warehouse.RemoveCase(0) == first && cargo.TryAddCase(definition, first)
                && first.Quantity(1) == 10, "Removing and picking up a case preserves its original slots");
        }

        private static void CheckConsumption(InventoryItem metal, InventoryItem synthetic)
        {
            var store = new InventoryStore();
            store.Add(metal, 13);
            store.Add(synthetic, 1);
            int changes = 0;
            store.Changed += slot =>
            {
                Check(slot == changes && store.Count(metal) == 2,
                    "Consumption notifications see the complete payment in stack order");
                changes++;
            };

            Check(!store.TryConsume(metal, 14) && store.Count(metal) == 13 && changes == 0,
                "An unaffordable payment leaves all stacks unchanged");
            Check(store.TryConsume(metal, 11) && changes == 2 && store.Items[0] == null && !store.IsUnread(0),
                "Payment spans stacks and clears the exhausted slot");
            Check(store.Items[1] == metal && store.Quantity(1) == 2 && store.IsUnread(1) && store.Items[2] == synthetic,
                "Payment preserves unread partial stacks and other materials");
        }

        private static void CheckTransfers(InventoryItem metal, InventoryItem synthetic)
        {
            var cargo = new InventoryStore(2);
            var warehouse = new InventoryStore(2);
            cargo.Set(0, metal, 8);
            cargo.Set(1, metal, 4);
            warehouse.Set(1, metal, 9);
            int changes = 0;
            void Observe(int slot)
            {
                changes++;
                Check(cargo.Items[0] == null && cargo.Quantity(1) == 4 &&
                      warehouse.Quantity(1) == 10 && warehouse.Quantity(0) == 7,
                    "Every transfer observer sees both stores settled, with the other cargo stack intact");
            }

            cargo.Changed += Observe;
            warehouse.Changed += Observe;
            var result = cargo.TransferTo(0, warehouse);
            Check(result.Added == 8 && result.Remaining == 0 && changes == 3 && !warehouse.HasUnread,
                "Deposit fills an existing stack first, then uses an empty slot without rediscovering the item");
            cargo.Changed -= Observe;
            warehouse.Changed -= Observe;

            cargo.Set(0, synthetic, 1);
            result = warehouse.TransferTo(0, cargo);
            Check(result.Added == 6 && result.Remaining == 1 && warehouse.Quantity(0) == 1 &&
                  cargo.Quantity(1) == 10 && cargo.Items[0] == synthetic,
                "Withdrawing into limited space leaves overflow in its original warehouse slot");
            changes = 0;
            cargo.Changed += _ => changes++;
            warehouse.Changed += _ => changes++;
            result = warehouse.TransferTo(0, cargo);
            Check(result.Added == 0 && result.Remaining == 1 && warehouse.Quantity(0) == 1 && changes == 0,
                "A full destination leaves both stores and their listeners untouched");
        }

        private static void CheckMovesBetweenStores(InventoryItem metal, InventoryItem synthetic)
        {
            var cargo = new InventoryStore(2);
            var warehouse = new InventoryStore(4);
            cargo.Add(metal, 8);
            warehouse.Set(1, metal, 9);
            warehouse.Set(2, synthetic);
            int sourceChanges = 0, destinationChanges = 0;

            void CheckSettled()
            {
                Check(cargo.Items[0] == null && cargo.Quantity(0) == 0 && !cargo.IsUnread(0) &&
                      warehouse.Items[0] == null && warehouse.Quantity(1) == 9 && warehouse.Items[2] == synthetic &&
                      warehouse.Items[3] == metal && warehouse.Quantity(3) == 8 && warehouse.IsUnread(3),
                    "Each observer sees the entire unread stack moved into the requested slot without merging");
            }

            void ObserveSource(int slot)
            {
                Check(slot == 0, "Move notifies the vacated source slot");
                CheckSettled();
                sourceChanges++;
            }

            void ObserveDestination(int slot)
            {
                Check(slot == 3, "Move notifies the requested destination slot");
                CheckSettled();
                destinationChanges++;
            }

            cargo.Changed += ObserveSource;
            warehouse.Changed += ObserveDestination;
            Check(!cargo.MoveTo(0, warehouse, 1) && !cargo.MoveTo(0, warehouse, 2) &&
                  !cargo.MoveTo(0, warehouse, -1) && !cargo.MoveTo(0, warehouse, warehouse.Capacity) &&
                  !cargo.MoveTo(-1, warehouse, 3) && !cargo.MoveTo(1, warehouse, 3) &&
                  cargo.Quantity(0) == 8 && cargo.IsUnread(0) && sourceChanges == 0 && destinationChanges == 0,
                "Occupied or invalid slots and an empty source reject a move without notifying either store");
            Check(cargo.MoveTo(0, warehouse, 3) && sourceChanges == 1 && destinationChanges == 1,
                "Cross-store move notifies exactly once for each changed slot");
            cargo.Changed -= ObserveSource;
            warehouse.Changed -= ObserveDestination;

            warehouse.MarkViewed(3);
            Check(warehouse.MoveTo(3, cargo, 1) && cargo.Items[0] == null && cargo.Quantity(1) == 8 && !cargo.IsUnread(1),
                "Moving a viewed stack back preserves its read state and chosen slot");

            var newDestination = new InventoryStore(2);
            Check(cargo.MoveTo(1, newDestination, 1) && !newDestination.IsUnread(1),
                "Moving a viewed stack into an unfamiliar store keeps it viewed");
            newDestination.Set(1, null);
            Check(newDestination.Add(metal, 1).Added == 1 && !newDestination.HasUnread,
                "The destination remembers an item first received through a targeted move");
        }

        private static void CheckUI(InventoryItem metal, InventoryItem synthetic)
        {
            GameObject obj = null;
            PanelSettings settings = null;
            RenderTexture texture = null;
            InventoryItem authoredItem = null;
            float previousTimeScale = Time.timeScale;
#if ENABLE_INPUT_SYSTEM
            Gamepad pad = null;
            Keyboard keyboard = null;
            Mouse mouse = null;
            var previousBackground = InputSystem.settings.backgroundBehavior;
            var previousEditorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
#endif
            try
            {
                authoredItem = Object.Instantiate(metal);
                var authoredData = new SerializedObject(authoredItem);
                var lines = new string[24];
                Array.Fill(lines, "Recovered metal components.");
                string writtenInfo = string.Join("\n", lines);
                authoredData.FindProperty("info").stringValue = writtenInfo;
                authoredData.ApplyModifiedPropertiesWithoutUndo();
                metal = authoredItem;
                settings = Object.Instantiate(AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Prefabs/Resources/UI/Main/MainUISetting.asset"));
                texture = new RenderTexture(1920, 1080, 24); texture.Create(); settings.targetTexture = texture;
                obj = new GameObject("Inventory validation");
                var document = obj.AddComponent<UIDocument>();
                document.panelSettings = settings;
                document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/Prefabs/Resources/UI/Main/MainUIDoc.uxml");
                var hud = obj.AddComponent<Hud>();
                ConfigureRewards(hud);
                hud.Init();
                Check(hud.Warehouse.Capacity == 16 && hud.Inventory.Capacity == 8, "Sixteen storage slots and eight cargo slots");
                hud.Warehouse.Set(15, metal, 5);
                var root = document.rootVisualElement;
                Layout(root); Call(hud, "ApplyLayout"); Layout(root);
                hud.AddItem(metal, 2); hud.AddItem(synthetic, 1);
                hud.OpenInventory(); Call(hud, "AdvanceInventoryAnimation", 1f); Layout(root);
                Check(hud.IsInventoryOpen && Time.timeScale == 0, "Open acquires pause");
                Check(hud.Inventory.IsUnread(0) && hud.Inventory.IsUnread(1), "Default selection does not consume unread marks");
                hud.Init(); Layout(root);
                Check(hud.Inventory.IsUnread(0) && hud.Inventory.IsUnread(1), "UI rebuild preserves data and unread marks");
                Check(hud.Warehouse.Quantity(15) == 5, "UI rebuild retains the warehouse's last slot");
                Check(root.Q<Label>("Label-AStar").style.display.value == DisplayStyle.Flex, "Cargo star visible with unread items");
                Check(root.Q("InventorySlot1").Q<Label>("ItemName").text.Contains("#D4B854>2"), "Quantity uses yellow rich text");
                Check(root.Q("InventorySlot3").Q<Label>("ItemAStar").style.display.value == DisplayStyle.None, "Empty star stays hidden");
                Call(hud, "ClickInventorySlot", 0);
                var menu = root.Q<InventoryInteractionMenuElement>(); Layout(root);
                Check(hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Menu && menu.SelectedIndex == 0, "Click opens menu defaulting to USE");
                Check(!hud.Inventory.IsUnread(0) && hud.Inventory.IsUnread(1), "Click acknowledges only its stack");
                Check(menu.Query<InventoryInteractionButtonElement>().ToList().Count == 4, "Four independent custom menu buttons");
                Call(hud, "ExecuteInventoryAction", 2);
                Check(hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Menu, "Opening click cannot immediately execute an action");
                PointerMove(menu.Q<InventoryInteractionButtonElement>("INFO"), Vector2.zero);
                Check(menu.SelectedIndex == 0, "Stationary pointer does not steal menu selection");
                PointerMove(menu.Q<InventoryInteractionButtonElement>("INFO"), Vector2.one);
                Check(menu.SelectedIndex == 1 && hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Menu, "Mouse movement navigates menu without executing or closing");
                Fresh(hud); Call(hud, "ExecuteInventoryAction", 1); Layout(root);
                Check(hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Info
                    && root.Q<Label>("item-info-address").text == "CARGO / SLOT 01"
                    && root.Q<Label>("item-info-description").text == writtenInfo
                    && root.Q<Label>("item-info-quantity").text == "×2"
                    && root.Q<ScrollView>("item-info-body").verticalScroller.highValue > 0f,
                    "INFO shows the authored description and stack with a scrollable body");
                PointerMove(root.Q("InventorySlot2"), Vector2.one);
                Fresh(hud); Call(hud, "ClickInventorySlot", 1);
                Check(hud.SelectedIndex == 0 && hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Info,
                    "The details card owns input without changing the selected stack");
                Call(hud, "BackInventory");
                Check(hud.SelectedIndex == 0 && hud.IsInventoryOpen
                    && hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Browse,
                    "Back closes only the details card and preserves the slot");
                Fresh(hud); Call(hud, "ClickInventorySlot", 0);
                Fresh(hud); Call(hud, "ExecuteInventoryAction", 2);
                Check(hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Move, "MOVE closes menu and enters move mode");
                Call(hud, "SetMoveTarget", 2);
                Check(hud.Items[0] == metal && hud.Items[2] == null, "Preview does not mutate inventory");
                Check(root.Q("InventorySlot3").Q<Image>("ItemImage").sprite == metal.Image &&
                    root.Q("InventorySlot3").Q<EmptyInventoryElement>().style.display.value == DisplayStyle.None, "Preview shows sprite and hides cross");
                using (var leave = PointerLeaveEvent.GetPooled())
                {
                    var slot = root.Q("InventorySlot3");
                    leave.target = slot; slot.SendEvent(leave);
                }
                Check(hud.SelectedIndex == 2 && (int)Field(hud, "moveTarget") == 2 &&
                    root.Q("InventorySlot3").Q<EmptyInventoryElement>().style.display.value == DisplayStyle.None,
                    "Leaving the slot retains the frame and preview");
                PointerMove(root, Vector2.one);
                Check(hud.SelectedIndex == 2 && (int)Field(hud, "moveTarget") == 2,
                    "Moving the mouse outside the grid retains the current target");
                Call(hud, "SetMoveTarget", 7);
                Call(hud, "NavigateInventory", Vector2Int.right);
                Check(hud.SelectedIndex == 7 && (int)Field(hud, "moveTarget") == 7 &&
                    root.Q("InventorySlot8").Q<Image>("ItemImage").sprite == metal.Image &&
                    root.Q("InventorySlot8").Q<EmptyInventoryElement>().style.display.value == DisplayStyle.None,
                    "Right boundary keeps the current empty slot preview");
                Call(hud, "NavigateInventory", new Vector2Int(0, 1));
                Check(hud.SelectedIndex == 7 && (int)Field(hud, "moveTarget") == 7,
                    "Bottom boundary also retains the current target");
                Call(hud, "SetMoveTarget", 1);
                Check(hud.SelectedIndex == 1 && (int)Field(hud, "moveTarget") == -1, "Frame can pass through an occupied slot");
                PointerMove(root, Vector2.one);
                Check(hud.SelectedIndex == 1 && (int)Field(hud, "moveTarget") == -1 &&
                    root.Q("InventorySlot8").Q<EmptyInventoryElement>().style.display.value == DisplayStyle.Flex,
                    "Leaving an occupied slot does not restore the previous empty slot preview");
                Call(hud, "ConfirmInventoryMove");
                Check(hud.Items[0] == metal && hud.Items[1] == synthetic, "Confirm on occupied slot does nothing");
                Check(root.Q("InventorySlot3").Q<EmptyInventoryElement>().style.display.value == DisplayStyle.Flex, "Previous preview restores cross");
                Call(hud, "SetMoveTarget", 4); Call(hud, "BackInventory");
                Check(hud.IsInventoryOpen && hud.SelectedIndex == 0 && hud.Items[0] == metal && hud.Items[4] == null, "Cancel restores source selection without closing");
                Fresh(hud); Call(hud, "ClickInventorySlot", 0); Fresh(hud); Call(hud, "ExecuteInventoryAction", 2);
                Fresh(hud); Call(hud, "ConfirmInventoryMove");
                Check(hud.IsInventoryOpen && hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Browse &&
                    hud.SelectedIndex == 0 && hud.Items[0] == metal && hud.Inventory.Quantity(0) == 2,
                    "Confirming at the source ends MOVE without changing the stack");
                Fresh(hud); Call(hud, "ClickInventorySlot", 0); Fresh(hud); Call(hud, "ExecuteInventoryAction", 2);
                Call(hud, "SetMoveTarget", 4); Fresh(hud); Call(hud, "ClickInventorySlot", 0);
                Check(hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Browse && hud.SelectedIndex == 0 &&
                    hud.Items[0] == metal && hud.Inventory.Quantity(0) == 2 && hud.Items[4] == null &&
                    root.Q("InventorySlot5").Q<EmptyInventoryElement>().style.display.value == DisplayStyle.Flex,
                    "Clicking the source completes MOVE and clears the previous preview");
                Call(hud, "ClickInventorySlot", 0);
                Check(hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Browse,
                    "Source confirmation click cannot also reopen the menu");
                Fresh(hud); Call(hud, "ClickInventorySlot", 0); Fresh(hud); Call(hud, "ExecuteInventoryAction", 2);
                Call(hud, "SetMoveTarget", 7); Call(hud, "NavigateInventory", Vector2Int.right);
                Fresh(hud); Call(hud, "ConfirmInventoryMove");
                Check(hud.Items[0] == null && hud.Items[7] == metal && hud.Inventory.Quantity(7) == 2, "Confirm transfers exactly the whole stack");
                Check(hud.SelectedIndex == 7 && hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Browse, "Commit selects destination in browse mode");
                Call(hud, "NavigateInventory", new Vector2Int(0, -1));
                Check(hud.Inventory.IsUnread(1), "Navigating elsewhere leaves the other new type unread");
                Fresh(hud); Call(hud, "ClickInventorySlot", 1);
                Check(!hud.Inventory.HasUnread && root.Q<Label>("Label-AStar").style.display.value == DisplayStyle.None, "Last explicit selection hides aggregate star");
                Call(hud, "BackInventory");
                int uses = 0; hud.UseRequested += _ => uses++;
                Fresh(hud); Call(hud, "ClickInventorySlot", 7); Fresh(hud); Call(hud, "ExecuteInventoryAction", 0);
                Check(uses == 1 && hud.Inventory.Quantity(7) == 2, "USE placeholder fires once and consumes nothing");
                foreach (int slot in new[] { 0, 1, 2, 3, 4, 5, 6, 7 })
                {
                    hud.SetItem(slot, metal); hud.SelectItem(slot); Fresh(hud); Call(hud, "OpenInteractionMenu"); Layout(root);
                    var grid = root.Q("InventoryGrid"); var cell = root.Q("InventorySlot" + (slot + 1));
                    Check(Mathf.Abs(menu.style.width.value.value - cell.layout.width) < .1f &&
                        Mathf.Abs(menu.style.height.value.value - cell.layout.height * 2) < .1f, "Menu dimensions slot " + slot);
                    float expectedY = grid.layout.y + cell.layout.center.y - (slot >= 6 ? cell.layout.height * 2 : 0);
                    Check(Mathf.Abs(menu.style.top.value.value - expectedY) < .1f, "Menu anchor slot " + slot);
                    // The topmost pick within the overlay must be its button, never the covered inventory slot.
                    var hit = root.panel.Pick(menu.LocalToWorld(new Vector2(menu.layout.width * .5f, menu.layout.height * .2f)));
                    Check(hit != null && menu.Contains(hit), "Menu owns hit testing slot " + slot);
                    if (slot == 2) Capture(root, texture);
                    Call(hud, "BackInventory");
                }
                Fresh(hud); Call(hud, "ClickInventorySlot", 0);
                PointerMove(root.Q("InventorySlot8"), Vector2.one);
                Check(hud.SelectedIndex == 7 && hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Browse, "Mouse entering another item closes current menu without opening another");
                Fresh(hud); Call(hud, "ClickInventorySlot", 7); Fresh(hud); Call(hud, "ExecuteInventoryAction", 3);
                Check(hud.Items[7] == null, "DISCARD deletes whole stack");
                Fresh(hud); Call(hud, "ClickInventorySlot", 0); Fresh(hud); Call(hud, "ExecuteInventoryAction", 2);
                Call(hud, "SetMoveTarget", 7); hud.SetItem(7, synthetic);
                Check(hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Browse && hud.Items[7] == synthetic, "External destination write cancels move safely");
                // Actual input-system state tests exercise N/B/A and right click dispatch priority.
#if ENABLE_INPUT_SYSTEM
                if (Application.isPlaying)
                {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                pad = InputSystem.AddDevice<Gamepad>(); keyboard = InputSystem.AddDevice<Keyboard>(); mouse = InputSystem.AddDevice<Mouse>();
                void Input(GamepadState gamepad, KeyboardState keys = default, MouseState pointer = default)
                {
                    InputSystem.QueueStateEvent(pad, gamepad); InputSystem.QueueStateEvent(keyboard, keys);
                    InputSystem.QueueStateEvent(mouse, pointer);
                    InputSystem.Update();
                    Fresh(hud); Call(hud, "HandleInput");
                }
                hud.SelectItem(0); Input(new GamepadState().WithButton(GamepadButton.South));
                Check(hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Menu,
                    "Gamepad A opens menu (value=" + pad.buttonSouth.ReadValue() + ", pressed=" + pad.buttonSouth.wasPressedThisFrame + ", state=" + hud.InteractionState + ")");
                Input(default); Input(new GamepadState().WithButton(GamepadButton.DpadDown));
                Check(menu.SelectedIndex == 1 && hud.SelectedIndex == 0, "Dpad navigates menu without moving grid selection");
                Input(default); Input(new GamepadState { leftStick = Vector2.down });
                Check(menu.SelectedIndex == 2, "Left stick navigates menu");
                Input(new GamepadState { leftStick = Vector2.down });
                Check(menu.SelectedIndex == 2, "Held stick respects initial repeat delay");
                Input(default); Input(new GamepadState().WithButton(GamepadButton.East));
                Check(hud.IsInventoryOpen && hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Browse, "B first closes only menu");
                Input(default); Input(default, new KeyboardState(Key.N));
                Check(!hud.IsInventoryOpen, "N closes from browse");
                Call(hud, "AdvanceInventoryAnimation", 1f); Layout(root);
                Input(default); Input(default, new KeyboardState(Key.N)); Call(hud, "AdvanceInventoryAnimation", 1f); Layout(root);
                Check(hud.IsInventoryOpen, "N opens closed inventory");
                Input(default); hud.SelectItem(0); Input(new GamepadState().WithButton(GamepadButton.South));
                Input(default); Input(default, default, new MouseState().WithButton(MouseButton.Right));
                Check(hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Menu, "Right click has no menu effect");
                Input(default); Fresh(hud); Call(hud, "ExecuteInventoryAction", 2); Call(hud, "SetMoveTarget", 7);
                Input(default, default, new MouseState().WithButton(MouseButton.Right));
                Check(hud.IsInventoryOpen && hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Browse, "Right click cancels MOVE only");
                Input(default); Fresh(hud); Call(hud, "ClickInventorySlot", 0); Fresh(hud); Call(hud, "ExecuteInventoryAction", 2);
                Input(default, new KeyboardState(Key.N));
                Check(hud.IsInventoryOpen && hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Browse, "N first cancels MOVE");
                Input(default);
                Fresh(hud); Call(hud, "ClickInventorySlot", 0); Fresh(hud); Call(hud, "ExecuteInventoryAction", 2);
                Input(new GamepadState().WithButton(GamepadButton.South));
                Check(hud.IsInventoryOpen && hud.InteractionState == AnimalGame.MainUI.InventoryInteractionState.Browse &&
                    hud.SelectedIndex == 0 && hud.Items[0] == metal && hud.Inventory.Quantity(0) == 1,
                    "Gamepad A at the source completes MOVE in place");
                Input(default);
                var left = new GamepadState().WithButton(GamepadButton.DpadLeft);
                Input(left); Input(left);
                Check(hud.IsInventoryOpen, "Holding D-pad left leaves Cargo open");
                Input(default);
                var right = new GamepadState().WithButton(GamepadButton.DpadRight);
                Input(right);
                Check(!hud.IsInventoryOpen, "D-pad right closes Cargo on the press");
                Input(right);
                Check(!hud.IsInventoryOpen, "Holding the closing press does not reopen Cargo");
                Input(default); Input(right);
                Check(hud.IsInventoryOpen, "A fresh D-pad right press reopens Cargo");
                Input(default); Input(new GamepadState().WithButton(GamepadButton.East));
                Check(!hud.IsInventoryOpen, "B closes Cargo from the item grid");
                Input(default); Input(right); Call(hud, "AdvanceInventoryAnimation", 1f); Layout(root);
                }
#endif
                hud.Inventory.Set(0, metal, 2);
                hud.SetItem(4, AssetDatabase.LoadAssetAtPath<InventoryItem>("Assets/Data/Inventory/Items/PortableSampleCase.asset"));
                var caseContents = hud.Inventory.CaseAt(4);
                caseContents.Set(1, metal, 9);
                Fresh(hud); Call(hud, "ClickInventorySlot", 0); Fresh(hud); Call(hud, "ExecuteInventoryAction", 2);
                Call(hud, "SetMoveTarget", 4); Fresh(hud); Call(hud, "ConfirmInventoryMove");
                var emptyCell = root.Q("MiniCaseSlot1");
                var stackCell = root.Q("MiniCaseSlot2");
                Check(emptyCell[0].style.opacity.value == .5f && emptyCell.Q<Image>("ItemImage").sprite == metal.Image &&
                    emptyCell.Q<Label>("ItemName").text.Contains("#D4B854>2<") && caseContents.Items[0] == null,
                    "An empty mini slot previews the moving stack without depositing it");
                Call(hud, "NavigateInventory", Vector2Int.right);
                Check(emptyCell.Q<EmptyInventoryElement>().style.display.value == DisplayStyle.Flex &&
                    stackCell[0].style.opacity.value == .5f && stackCell.Q<Label>("ItemName").text.Contains("#D4B854>10<") &&
                    hud.Inventory.Quantity(0) == 2 && caseContents.Quantity(1) == 9,
                    "A mini merge previews only the quantity that fits and restores the previous empty slot");
                Call(hud, "BackInventory");
                Check(stackCell[0].style.opacity.value == 1f && stackCell.Q<Image>("ItemImage").sprite == metal.Image &&
                    stackCell.Q<Label>("ItemName").text.Contains("#D4B854>9<") && caseContents.Items[0] == null &&
                    caseContents.Quantity(1) == 9 && hud.Inventory.Quantity(0) == 2,
                    "Backing out of the mini preview restores the real stack and preserves both stores");
                Call(hud, "BackInventory");
                hud.CloseInventory(); Call(hud, "AdvanceInventoryAnimation", 1f);
                Check(Time.timeScale == previousTimeScale, "Closing restores prior time scale");
            }
            finally
            {
#if ENABLE_INPUT_SYSTEM
                if (pad != null) InputSystem.RemoveDevice(pad);
                if (keyboard != null) InputSystem.RemoveDevice(keyboard);
                if (mouse != null) InputSystem.RemoveDevice(mouse);
                InputSystem.settings.backgroundBehavior = previousBackground;
                InputSystem.settings.editorInputBehaviorInPlayMode = previousEditorInput;
#endif
                if (obj != null) Object.DestroyImmediate(obj);
                if (authoredItem != null) Object.DestroyImmediate(authoredItem);
                if (settings != null) Object.DestroyImmediate(settings);
                if (texture != null) { texture.Release(); Object.DestroyImmediate(texture); }
                Time.timeScale = previousTimeScale;
            }
        }

        public static void RunBatch()
        {
            try { Run(); EditorApplication.Exit(0); }
            catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
        }

        public static void RunRecycleChecks()
        {
            if (!Application.isPlaying) throw new InvalidOperationException("Recycle integration checks require Play Mode.");
            var root = new GameObject("Inventory recycle validation");
            try
            {
                var hud = root.AddComponent<Hud>();
                ConfigureRewards(hud);
                var wrongOwner = new GameObject("Wrong owner"); wrongOwner.transform.parent = root.transform;
                AnimalGame.Garbage.GarbageItem Garbage(RecyclableSize size)
                {
                    var obj = new GameObject("Test " + size); obj.transform.parent = root.transform; obj.SetActive(false);
                    var garbage = obj.AddComponent<AnimalGame.Garbage.GarbageItem>();
                    var data = new SerializedObject(garbage); data.FindProperty("size").enumValueIndex = (int)size;
                    data.ApplyModifiedPropertiesWithoutUndo(); obj.SetActive(true);
                    garbage.Interaction.SetKind(WorldInteractionKind.Grabbable);
                    return garbage;
                }
                int Total()
                {
                    int total = 0; for (int i = 0; i < hud.Inventory.Capacity; i++) total += hud.Inventory.Quantity(i);
                    return total;
                }
                var small = Garbage(RecyclableSize.Small);
                Check(small.Interaction.TryGrab(hud), "Small garbage can be grabbed");
                Check(Total() == 0, "Grabbing grants nothing");
                small.Interaction.Release(hud);
                Check(Total() == 0, "Cancelling grants nothing");
                small.Interaction.TryGrab(hud); small.Interaction.Recycle(wrongOwner);
                Check(Total() == 0 && small.gameObject.activeSelf, "Wrong owner cannot complete recycling");
                small.Interaction.Recycle(hud);
                Check(Total() == 1 && !small.gameObject.activeSelf, "Successful completion grants small reward exactly once");
                small.Interaction.Recycle(hud); GarbageInventoryRewards.Grant(small);
                Check(Total() == 1, "Repeated completion cannot duplicate reward");
                var medium = Garbage(RecyclableSize.Medium); medium.Interaction.TryGrab(hud); medium.Interaction.Recycle(hud);
                Check(Total() == 3, "Successful medium completion adds two items");
                var big = Garbage(RecyclableSize.Big); big.Interaction.TryGrab(hud); big.Interaction.Recycle(hud);
                Check(Total() == 3, "Big completion grants no unspecified reward");
                var destroyed = Garbage(RecyclableSize.Small); Object.DestroyImmediate(destroyed.gameObject);
                Check(Total() == 3, "Destroying garbage does not grant a reward");
                Debug.Log("INVENTORY RECYCLE PLAY CHECKS PASSED");
            }
            finally { Object.DestroyImmediate(root); }
        }
        private static void ConfigureRewards(Hud hud)
        {
            var data = new SerializedObject(hud);
            data.FindProperty("inventoryRewards").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<InventoryRewardTable>("Assets/Data/Inventory/InventoryRewards.asset");
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        private static object Field(Hud hud, string name) => typeof(InventoryController).GetField(name, Flags).GetValue(hud.InventoryController);
        private static void Fresh(Hud hud) => typeof(InventoryController).GetField("lastInventoryActionFrame", Flags).SetValue(hud.InventoryController, -1);
        private static object Call(Hud hud, string method, params object[] args)
        {
            var inventoryMethod = typeof(InventoryController).GetMethod(method, Flags);
            return inventoryMethod != null ? inventoryMethod.Invoke(hud.InventoryController, args)
                : typeof(Hud).GetMethod(method, Flags).Invoke(hud, args);
        }
        private static void Layout(VisualElement root) => root.panel.GetType().GetMethod("ValidateLayout", Flags).Invoke(root.panel, null);
        private static void PointerMove(VisualElement target, Vector2 delta)
        {
            using var evt = PointerMoveEvent.GetPooled(new Event
                { type = EventType.MouseMove, mousePosition = target.worldBound.center, delta = delta });
            evt.target = target; target.SendEvent(evt);
        }
        private static void Capture(VisualElement root, RenderTexture target)
        {
            var repaint = root.panel.GetType().GetMethod("Repaint", Flags, null, new[] { typeof(Event) }, null);
            repaint?.Invoke(root.panel, new object[] { new Event { type = EventType.Repaint } });
            root.panel.GetType().GetMethod("Render", Flags, null, Type.EmptyTypes, null)?.Invoke(root.panel, null);
            var previous = RenderTexture.active;
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); pixels.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "inventory-menu-validation.png"), pixels.EncodeToPNG());
            }
            finally { RenderTexture.active = previous; Object.DestroyImmediate(pixels); }
        }
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Inventory: " + message);
            checks++;
        }
    }
}
