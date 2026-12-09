using System.Collections.Generic;
using AnimalGame.MainUI;
using UnityEngine.UIElements;
using Hud = AnimalGame.MainUI.MainUI;

namespace Capstone.Audio
{
    internal sealed class PauseMenuAudio
    {
        // Gameplay owns the zero time scale until the menu's exit animation is complete.
        internal static bool MenuActive => Hud.Active != null && Hud.Active.IsPauseMenuActive;
        private const string Selected = "pause-menu-item--selected";
        private const string Confirmed = "pause-menu-item--confirmed";
        private readonly InventoryAudioVoices voices;
        private Hud hud;
        private List<Label> options, slots;
        private Label status;
        private int option, slot, panel;
        private float hudOpacity;
        private bool closing;
        private static bool ConfirmPressed => !GameMenuNavigation.BackPressed &&
            (GameMenuNavigation.GamepadConfirmPressed || GameMenuNavigation.KeyboardConfirmPressed);

        internal PauseMenuAudio(InventoryAudioVoices voices) => this.voices = voices;

        internal void Bind(Hud source)
        {
            hud = source;
            options = slots = null;
            status = null;
            if (hud != null && hud.IsPauseMenuActive) ReadMenu();
        }

        private void ReadMenu()
        {
            var root = hud.GetComponent<UIDocument>().rootVisualElement;
            options = root.Q("PauseMenu").Query<Label>().ToList();
            var savePane = root.Q("PauseSaveSlots");
            slots = savePane.Query<Label>(className: "save-slot-row").ToList();
            status = savePane.Q<Label>("SaveSlotStatus");
            option = Row(options, Selected);
            slot = option < 0 ? Row(slots, Selected) : -1;
            panel = Row(options, Confirmed);
            hudOpacity = hud.PauseHudOpacity;
            closing = false;
        }

        internal void Tick()
        {
            if (hud == null) return;
            if (!hud.IsPauseMenuActive)
            {
                // An immediate Continue can finish the exit animation in its first frame.
                if (options != null && !closing && ConfirmPressed) voices.Play(InventoryCue.PauseConfirm);
                options = slots = null;
                status = null;
                return;
            }
            if (options == null)
            {
                ReadMenu();
                return;
            }
            if (closing) return;

            int nextOption = Row(options, Selected), nextPanel = Row(options, Confirmed);
            int nextSlot = nextOption < 0 ? Row(slots, Selected) : -1;
            float opacity = hud.PauseHudOpacity;
            bool confirm = ConfirmPressed;
            bool quit = confirm && nextOption >= 0 && options[nextOption].name == "PauseQuitOption";
            closing = opacity > hudOpacity || quit;
            bool enteredPanel = (slot < 0 && nextSlot >= 0) || (nextPanel >= 0 && nextPanel != panel);
            // A successful save clears the slot status. A denied save or I/O error sets it.
            bool saved = nextSlot >= 0 && nextPanel >= 0 && options[nextPanel].name == "PauseSaveOption"
                && string.IsNullOrEmpty(status.text);
            if (confirm && (closing || enteredPanel || saved))
                voices.Play(InventoryCue.PauseConfirm);
            else if (!closing && ((option >= 0 && nextOption >= 0 && option != nextOption)
                || (slot >= 0 && nextSlot >= 0 && slot != nextSlot)))
                voices.Play(InventoryCue.PauseNavigate);
            option = nextOption;
            slot = nextSlot;
            panel = nextPanel;
            hudOpacity = opacity;
        }

        private static int Row(List<Label> rows, string state)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].ClassListContains(state)) return i;
            return -1;
        }
    }
}
