using System;
using System.Globalization;
using System.IO;
using AnimalGame.Save;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    internal sealed class SaveSlotList
    {
        private readonly VisualElement root;
        private readonly Label status;
        private readonly Label[] rows = new Label[SaveSlotStore.Count];
        private readonly string[] captions = new string[SaveSlotStore.Count];
        private bool yellowSelection;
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

            status = new Label { name = "SaveSlotStatus", pickingMode = PickingMode.Ignore };
            status.AddToClassList("save-slot-status");
            root.Add(status);
        }

        internal void Open(bool yellowWhenSelected = true)
        {
            yellowSelection = yellowWhenSelected;
            Selection = 0;
            try { Refresh(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                ShowError("Save data unavailable", error);
            }
            SetFocused(true);
        }

        internal void Refresh()
        {
            status.text = string.Empty;
            var store = SaveSystem.Slots;
            for (int slot = 0; slot < rows.Length; slot++)
            {
                var saved = store.LastSavedAt(slot);
                string stamp = saved?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "Empty";
                captions[slot] = $"{slot + 1:00}   {stamp}";
            }
        }

        internal void Move(ref GameMenuNavigation navigation)
        {
            int next = navigation.Move(Selection, rows.Length);
            if (next == Selection) return;
            Selection = next;
            SetFocused(true);
        }

        internal void SetFocused(bool focused)
        {
            for (int i = 0; i < rows.Length; i++)
                GameMenuRow.Apply(rows[i], captions[i], focused && i == Selection, false,
                    focused ? Math.Min(4, Math.Abs(i - Selection)) : 0, yellowWhenSelected: yellowSelection);
        }

        internal void Show(float opacity)
        {
            root.style.display = opacity > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            root.style.opacity = opacity;
        }

        internal void ShowStatus(string message) => status.text = message;

        internal void ShowError(string message, Exception error)
        {
            ShowStatus(message);
            Debug.LogException(error);
        }
    }
}
