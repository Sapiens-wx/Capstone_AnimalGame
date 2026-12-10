using AnimalGame.Animals.Communication;
using AnimalGame.Animals.UI;
using AnimalGame.Demos.CheckpointRefit;
using AnimalGame.MainUI.Inventory;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.World;
using UnityEngine;
using UnityEngine.UIElements;
using Hud = AnimalGame.MainUI.MainUI;

namespace Capstone.Audio
{
    // Read the resulting selection or committed operation for every input device.
    internal sealed class SharedPanelAudio
    {
        private enum Panel { None, Archive, Earthline, Warehouse, Logs, Refit }
        private readonly InventoryAudioVoices voices;
        private Panel panel;
        private VisualElement root, transition;
        private ArchivePanel archive;
        private EarthlinePanel earthline;
        private WarehousePanel warehouse;
        private LogPanel logs;
        private RefitPanel refit;
        private CheckpointRefitTerminal terminal;
        private bool observed, closing, transitionReady, console, checkedRefit;

        internal SharedPanelAudio(InventoryAudioVoices voices) { this.voices = voices; }

        internal void Tick()
        {
            if (Time.timeScale > 0f) { checkedRefit = false; terminal = null; }
            var next = AnimalArchiveUI.BlocksGameplay ? Panel.Archive : EarthlineUI.BlocksGameplay
                ? Panel.Earthline : WarehouseUI.BlocksGameplay ? Panel.Warehouse
                : StationLogUI.BlocksGameplay ? Panel.Logs : HasOpenRefit() ? Panel.Refit : Panel.None;
            if (next != panel)
            {
                if (root != null && !closing) PlayEdge(false);
                Clear();
                panel = next;
                switch (next)
                {
                    case Panel.Archive:
                        root = VisibleRoot<AnimalArchiveUI>(out _);
                        if (root != null) archive = new ArchivePanel(root);
                        break;
                    case Panel.Earthline:
                        root = VisibleRoot<EarthlineUI>(out var ui);
                        if (root != null) earthline = new EarthlinePanel(ui, root);
                        break;
                    case Panel.Warehouse:
                        var owner = Object.FindFirstObjectByType<WarehouseUI>();
                        if (owner != null) root = owner.GetComponent<UIDocument>().rootVisualElement;
                        if (root != null) warehouse = new WarehousePanel(root, Hud.Active);
                        break;
                    case Panel.Logs:
                        var logUI = Object.FindFirstObjectByType<StationLogUI>();
                        if (logUI != null)
                        {
                            root = logUI.GetComponent<UIDocument>().rootVisualElement;
                            logs = new LogPanel(root);
                        }
                        break;
                    case Panel.Refit:
                        root = terminal.View.Document.rootVisualElement;
                        refit = new RefitPanel(terminal);
                        break;
                }
                if (root != null)
                {
                    transition = root.Q("facility-transition-overlay");
                    console = next == Panel.Warehouse || next == Panel.Logs || next == Panel.Refit
                        || (next == Panel.Earthline && (transition != null || OpenedAtRadio()));
                    // Plugged-in facilities already play the dedicated popup cue on expansion.
                    if (observed && transition == null)
                    {
                        if (console) Milestone3AudioRuntime.PlayConsolePopup();
                        else PlayEdge(true);
                    }
                    ReadAction();
                }
            }
            else if (root?.panel != null && !closing)
            {
                if (transition != null)
                {
                    if (transition.style.display == DisplayStyle.None) transitionReady = true;
                    else if (transitionReady)
                    {
                        PlayEdge(false);
                        closing = true;
                    }
                }
                if (!closing && (transition == null || transitionReady))
                {
                    if (ReadAction() is InventoryCue cue)
                    {
                        if (console && cue != InventoryCue.InventorySwitch)
                            cue = cue == InventoryCue.Navigate ? InventoryCue.ConsoleNavigate : InventoryCue.ConsoleConfirm;
                        voices.Play(cue);
                    }
                }
            }
            observed = true;
        }

        private bool HasOpenRefit()
        {
            if (Time.timeScale > 0f) return false;
            // Refit owns a gameplay pause but does not expose a static active terminal.
            if (!checkedRefit)
            {
                checkedRefit = true;
                foreach (var candidate in Object.FindObjectsByType<CheckpointRefitTerminal>(FindObjectsSortMode.None))
                    if (candidate.IsOpen) { terminal = candidate; break; }
            }
            return terminal != null && terminal.IsOpen;
        }

        private static bool OpenedAtRadio()
        {
            // The standalone L shortcut and older stations both use an immediate window.
            if (Input.GetKeyDown(KeyCode.L)) return false;
            foreach (var station in Object.FindObjectsByType<CommunicationsStation>(FindObjectsSortMode.None))
                if (station.IsNearby) return true;
            return false;
        }

        private static VisualElement VisibleRoot<T>(out T owner) where T : MonoBehaviour
        {
            // In additive scenes an enabled host can also contain a closed document.
            foreach (var ui in Object.FindObjectsByType<T>(FindObjectsSortMode.None))
            {
                var document = ui.GetComponent<UIDocument>().rootVisualElement;
                if (document?.panel == null || document.style.display != DisplayStyle.Flex) continue;
                owner = ui;
                return document;
            }
            owner = null;
            return null;
        }

        private InventoryCue? ReadAction() => panel switch
        {
            Panel.Archive => archive.Read(), Panel.Earthline => earthline.Read(),
            Panel.Warehouse => warehouse.Read(), Panel.Logs => logs.Read(), Panel.Refit => refit.Read(), _ => null
        };

        private void PlayEdge(bool open)
        {
            if (console) return;
            voices.Stop(open ? InventoryCue.Close : InventoryCue.Open);
            voices.Play(open ? InventoryCue.Open : InventoryCue.Close);
        }

        internal void Reset() { Clear(); terminal = null; panel = Panel.None; observed = checkedRefit = false; }
        private void Clear()
        {
            warehouse?.Unbind(); warehouse = null; archive = null; earthline = null;
            root = transition = null; logs = null; refit = null;
            closing = transitionReady = console = false;
        }

        private static int Highlight(VisualElement list, string style)
        {
            for (int i = 0; i < list.childCount; i++)
                if (list[i].ClassListContains(style)) return i;
            return -1;
        }

        private sealed class LogPanel
        {
            private readonly ScrollView records;
            private readonly Button sync;
            private int record;
            private bool synced;

            internal LogPanel(VisualElement root)
            {
                records = root.Q<ScrollView>("record-list");
                sync = root.Q<Button>("sync");
            }

            internal InventoryCue? Read()
            {
                int selected = Highlight(records, "record-selected");
                bool complete = sync.ClassListContains("sync-complete");
                InventoryCue? cue = complete && !synced ? InventoryCue.MoveConfirm
                    : selected != record ? InventoryCue.Navigate : (InventoryCue?)null;
                record = selected;
                synced = complete;
                return cue;
            }
        }

        private sealed class RefitPanel
        {
            private readonly CheckpointRefitView view;
            private readonly PlayerCombatReceiver robot;
            private readonly ArchiveHoldCircleElement reprogram;
            private int slot, module;
            private float integrity;
            private bool repair, inspection, installed, goalComplete;

            internal RefitPanel(CheckpointRefitTerminal terminal)
            {
                view = terminal.View;
                robot = terminal.Player.GetComponent<PlayerCombatReceiver>();
                reprogram = view.Document.rootVisualElement.Q<ArchiveHoldCircleElement>("goal-reprogram-hold");
            }

            internal InventoryCue? Read()
            {
                bool onRepair = view.IsRepairPage;
                bool inspecting = view.IsInspectionOpen;
                int nextSlot = view.SelectedSlotIndex, nextModule = view.SelectedModuleIndex;
                bool equipped = !onRepair && view.IsSelectedModuleInstalled;
                bool selected = nextSlot != slot || nextModule != module;
                float health = robot != null ? robot.Integrity : 0f;
                bool reprogrammed = view.IsGoalReprogrammingRequired && reprogram.Progress >= 1f;
                InventoryCue? cue = onRepair != repair ? InventoryCue.InventorySwitch
                    : selected ? InventoryCue.Navigate
                    : (inspecting && !inspection) || (equipped && !installed) || (onRepair && health > integrity)
                        || (reprogrammed && !goalComplete) ? InventoryCue.MoveConfirm : (InventoryCue?)null;
                repair = onRepair; inspection = inspecting; installed = equipped; goalComplete = reprogrammed;
                slot = nextSlot; module = nextModule; integrity = health;
                return cue;
            }
        }

        private sealed class ArchivePanel
        {
            private enum Page { Photos, Detail, Catalog, Species }
            private readonly VisualElement photosPage, detail, catalogPage, cards;
            private readonly Label record, species;
            private readonly Button sort;
            private readonly ScrollView collections;
            private Page page;
            private string recordIndex, sortOrder, speciesName;
            private int listIndex, photoCount;
            private bool sortFocused;

            internal ArchivePanel(VisualElement root)
            {
                photosPage = root.Q("photos-page"); detail = root.Q("photo-navigation");
                catalogPage = root.Q("catalog-page"); cards = root.Q("catalog-species-grid");
                record = root.Q<Label>("record-count"); species = root.Q<Label>("catalog-name");
                collections = root.Q<ScrollView>("collections"); sort = root.Q<Button>("photo-sort");
            }

            internal InventoryCue? Read()
            {
                var next = photosPage.style.display == DisplayStyle.Flex
                    ? (detail.style.display == DisplayStyle.Flex ? Page.Detail : Page.Photos)
                    : (catalogPage.style.display == DisplayStyle.Flex ? Page.Catalog : Page.Species);
                int count = SaveSystem.Current.photos.Count;
                bool photos = next == Page.Photos || next == Page.Detail;
                int index = -1;
                if (photos)
                {
                    for (int i = 0; i < collections.childCount; i++)
                        if (collections[i] is CatalogSidebarItem item && item.Selected) { index = i; break; }
                }
                else if (next == Page.Catalog) index = Highlight(cards, "catalog-card-selected");
                bool focus = sort.ClassListContains("selected");
                InventoryCue? cue = null;
                if (count < photoCount) cue = InventoryCue.Discard;
                else if (photos != (page == Page.Photos || page == Page.Detail)) cue = InventoryCue.InventorySwitch;
                else if (next != page) cue = next == Page.Detail || next == Page.Species
                    ? InventoryCue.MoveSelect : InventoryCue.Navigate;
                else if (photos && sort.text != sortOrder) cue = InventoryCue.MoveConfirm;
                else if (index != listIndex || (photos && (record.text != recordIndex || focus != sortFocused))
                    || (next == Page.Species && species.text != speciesName)) cue = InventoryCue.Navigate;
                page = next; photoCount = count; listIndex = index; recordIndex = record.text;
                sortOrder = sort.text; sortFocused = focus; speciesName = species.text;
                return cue;
            }
        }

        private sealed class EarthlinePanel
        {
            private readonly EarthlineUI ui;
            private readonly VisualElement dates, latest, tiles;
            private readonly Label chosen;
            private EarthlineFocus focus;
            private int contact = -1, reply, row, messageCount;
            private string photo, selection;
            private ContactConversation thread;

            internal EarthlinePanel(EarthlineUI ui, VisualElement root)
            {
                this.ui = ui; dates = root.Q<ScrollView>("dates-list"); latest = root.Q("date-option-latest");
                tiles = root.Q("picker-tiles"); chosen = root.Q<Label>("picker-count");
            }

            internal InventoryCue? Read()
            {
                var current = ui.Focus;
                bool switched = contact != ui.ContactIndex;
                var person = ui.contacts.contacts[ui.ContactIndex];
                if (switched || thread == null)
                {
                    thread = null;
                    foreach (var conversation in SaveSystem.Current.conversations)
                        if (conversation.contact == person.contact) { thread = conversation; break; }
                    messageCount = switched ? thread?.messages.Count ?? 0 : 0;
                }
                int messages = thread?.messages.Count ?? 0;
                bool sent = false;
                for (int i = messageCount; i < messages; i++)
                {
                    var message = thread.messages[i];
                    if (message.kind == MessageKind.Photos ? message.fromPlayer
                        : person.options.ContainsNode(message.nodeId) && person.options.GetNode(message.nodeId).Sender == Sender.Player)
                        sent = true;
                }
                int nextRow = current == EarthlineFocus.Dates && !latest.ClassListContains("date-highlighted")
                    ? Highlight(dates, "date-highlighted") : -1;
                string number = null;
                if (current == EarthlineFocus.Photos)
                {
                    int i = Highlight(tiles, "highlighted");
                    if (i >= 0) number = tiles[i].Q<Label>(className: "picker-number").text;
                }
                InventoryCue? cue = null;
                if (sent) cue = InventoryCue.MoveConfirm;
                else if (switched) cue = InventoryCue.Navigate;
                else if (messages == messageCount)
                {
                    // An incoming NPC message may change the available replies and focus automatically.
                    if (current != focus) cue = current == EarthlineFocus.Dates || current == EarthlineFocus.Photos
                        ? InventoryCue.MoveSelect : InventoryCue.Navigate;
                    else if (current == EarthlineFocus.Photos && chosen.text != selection) cue = InventoryCue.MoveSelect;
                    else if ((current == EarthlineFocus.Replies && reply != ui.ReplyIndex) || row != nextRow || number != photo)
                        cue = InventoryCue.Navigate;
                }
                focus = current; contact = ui.ContactIndex; reply = ui.ReplyIndex; row = nextRow;
                photo = number; selection = chosen.text; messageCount = messages;
                return cue;
            }
        }

        private sealed class WarehousePanel
        {
            private readonly VisualElement cargoGrid, storageGrid, info;
            private readonly Label address;
            private readonly InventoryStore cargo, storage;
            private readonly int[] quantities;
            private string slot;
            private int action = -1;
            private bool moving, showingInfo, transferred;

            internal WarehousePanel(VisualElement root, Hud hud)
            {
                cargoGrid = root.Q("cargo-grid"); storageGrid = root.Q("storage-grid");
                address = root.Q<Label>("slot-address");
                info = root.Q("item-info-frame").GetFirstAncestorOfType<TemplateContainer>();
                cargo = hud.Inventory; storage = hud.Warehouse;
                quantities = new int[cargo.Capacity + storage.Capacity];
                StoreChanged(0);
                cargo.Changed += StoreChanged; storage.Changed += StoreChanged;
            }

            internal void Unbind() { cargo.Changed -= StoreChanged; storage.Changed -= StoreChanged; }
            private void StoreChanged(int changed)
            {
                // Both banks have already settled on the first notification, including partial deposits.
                bool decreased = false, increased = false;
                for (int i = 0; i < quantities.Length; i++)
                {
                    int count = i < cargo.Capacity ? cargo.Quantity(i) : storage.Quantity(i - cargo.Capacity);
                    decreased |= quantities[i] > count; increased |= quantities[i] < count;
                    quantities[i] = count;
                }
                transferred |= decreased && increased;
            }

            internal InventoryCue? Read()
            {
                var menu = cargoGrid[cargoGrid.childCount - 1] as InventoryInteractionMenuElement
                    ?? storageGrid[storageGrid.childCount - 1] as InventoryInteractionMenuElement;
                int selected = menu?.SelectedIndex ?? -1;
                bool move = Highlight(cargoGrid, "slot-source") >= 0 || Highlight(storageGrid, "slot-source") >= 0;
                bool details = info.style.display == DisplayStyle.Flex;
                InventoryCue? cue = null;
                if (transferred) cue = InventoryCue.MoveConfirm;
                else if (move && !moving || details && !showingInfo || selected >= 0 && action < 0) cue = InventoryCue.MoveSelect;
                else if (move != moving || details != showingInfo || selected != action || address.text != slot)
                    cue = InventoryCue.Navigate;
                transferred = false; slot = address.text; action = selected; moving = move; showingInfo = details;
                return cue;
            }
        }
    }
}
