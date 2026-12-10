using System;
using System.IO;
using AnimalGame.Animals.UI;
using AnimalGame.Save;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    internal sealed class SaveSlotList
    {
        private readonly VisualElement root;
        private readonly Label status;
        private readonly VisualElement actions;
        private readonly ArchiveHoldCircleElement deleteKey;
        private readonly PhotoDeleteHold deleteHold = new();
        private readonly Label[] rows = new Label[SaveSlotStore.Count];
        private readonly string[] captions = new string[SaveSlotStore.Count];
        private readonly bool[] occupied = new bool[SaveSlotStore.Count];
        private bool yellowSelection;
        private bool loadMode;
        private bool focused;
        internal int Selection { get; private set; }

        internal SaveSlotList(VisualElement root)
        {
            this.root = root;
            root.Clear();

            var list = new VisualElement { pickingMode = PickingMode.Ignore };
            list.AddToClassList("save-slot-list");
            root.Add(list);
            for (int slot = 0; slot < rows.Length; slot++)
            {
                var row = new Label { enableRichText = true, pickingMode = PickingMode.Ignore };
                row.AddToClassList("pause-menu-item");
                row.AddToClassList("save-slot-row");
                row.style.fontSize = GameMenuRow.FontSize * .5f;
                rows[slot] = row;
                list.Add(row);
            }

            actions = new VisualElement { pickingMode = PickingMode.Ignore };
            actions.AddToClassList("save-slot-actions");
            actions.Add(CreatePrompt(new Label("A"), "Load"));
            deleteKey = new ArchiveHoldCircleElement { text = "X" };
            actions.Add(CreatePrompt(deleteKey, "Hold to Delete"));
            root.Add(actions);

            status = new Label { name = "SaveSlotStatus", pickingMode = PickingMode.Ignore };
            status.AddToClassList("save-slot-status");
            root.Add(status);
        }

        internal void Open(bool loadMode, bool yellowWhenSelected = true)
        {
            this.loadMode = loadMode;
            yellowSelection = yellowWhenSelected;
            root.EnableInClassList("save-slot-panel--load", loadMode);
            actions.style.display = loadMode ? DisplayStyle.Flex : DisplayStyle.None;
            deleteHold.Update(false, null, 0f);
            RefreshDeleteProgress();
            Selection = 0;
            try { Refresh(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                for (int slot = 0; slot < rows.Length; slot++)
                    SetSlotCaption(slot, null);
                ShowError("Save data unavailable", error);
            }
            SetFocused(true);
        }

        internal void Refresh()
        {
            status.text = string.Empty;
            var store = SaveSystem.Slots;
            for (int slot = 0; slot < rows.Length; slot++)
                SetSlotCaption(slot, store.LastSavedAt(slot));
        }

        internal void Move(ref GameMenuNavigation navigation)
        {
            int next = navigation.Move(Selection, rows.Length);
            if (next == Selection) return;
            CancelDeleteHold();
            Selection = next;
            SetFocused(true);
        }

        internal void SetFocused(bool focused)
        {
            this.focused = focused;
            if (!focused) CancelDeleteHold();
            actions.style.opacity = focused && occupied[Selection] ? 1f : .32f;
            for (int i = 0; i < rows.Length; i++)
                GameMenuRow.Apply(rows[i], captions[i], focused && i == Selection, false,
                    focused ? Math.Min(4, Math.Abs(i - Selection)) : 0, yellowWhenSelected: yellowSelection);
        }

        internal void Show(float opacity)
        {
            if (opacity <= 0f && deleteKey.Progress > 0f) CancelDeleteHold();
            root.style.display = opacity > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            root.style.opacity = opacity;
        }

        internal bool UpdateDeleteInput()
        {
            if (!Application.isFocused)
            {
                CancelDeleteHold();
                return false;
            }

            var button = Gamepad.current?.buttonWest;
            if (button?.wasReleasedThisFrame == true) UpdateDeleteInput(false, false, 0f);
            bool pressed = button?.wasPressedThisFrame == true;
            return UpdateDeleteInput(button?.isPressed == true, pressed, pressed ? 0f : Time.unscaledDeltaTime);
        }

        internal bool UpdateDeleteInput(bool held, bool pressed, float deltaTime)
        {
            if (!loadMode || !focused) return false;

            int slot = Selection;
            if (deleteHold.Update(held, occupied[slot] ? captions[slot] : null, deltaTime, canStart: pressed))
            {
                try
                {
                    SaveSystem.Slots.Delete(slot);
                    SetSlotCaption(slot, null);
                    SetFocused(true);
                    ShowStatus($"Slot {slot + 1:00} deleted");
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    ShowError("Delete failed", error);
                }
                deleteHold.Cancel();
            }
            RefreshDeleteProgress();
            return held;
        }

        private void SetSlotCaption(int slot, DateTime? savedAt)
        {
            occupied[slot] = savedAt.HasValue;
            captions[slot] = SaveSlotStore.FormatCaption(slot, savedAt, "Empty");
        }

        private void CancelDeleteHold()
        {
            deleteHold.Cancel();
            RefreshDeleteProgress();
        }

        private void RefreshDeleteProgress()
        {
            if (deleteKey.Progress != deleteHold.Progress)
                deleteKey.Progress = deleteHold.Progress;
        }

        private static VisualElement CreatePrompt(Label key, string text)
        {
            var prompt = new VisualElement { pickingMode = PickingMode.Ignore };
            prompt.AddToClassList("controller-prompt");
            key.pickingMode = PickingMode.Ignore;
            key.AddToClassList("controller-prompt-key");
            prompt.Add(key);

            var caption = new Label(text) { pickingMode = PickingMode.Ignore };
            caption.AddToClassList("controller-prompt-caption");
            prompt.Add(caption);

            var underline = new VisualElement { pickingMode = PickingMode.Ignore };
            underline.AddToClassList("controller-prompt-underline");
            prompt.Add(underline);
            return prompt;
        }

        internal void ShowStatus(string message) => status.text = message;

        internal void ShowError(string message, Exception error)
        {
            ShowStatus(message);
            Debug.LogException(error);
        }
    }
}
