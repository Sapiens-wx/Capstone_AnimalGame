using System;
using System.Collections.Generic;
using System.IO;
using AnimalGame.Save;
using UnityEditor;
using UnityEngine;

namespace AnimalGame.Editor
{
    public sealed class SaveEditor : EditorWindow
    {
        private sealed class SlotEdit
        {
            internal bool? MapOpeningCutscene;
            internal bool? MapTutorial;
            internal bool ClearConversationsAndPhotos;
            internal bool ClearChangedGarbage;
        }

        private readonly Dictionary<int, SlotEdit> pendingEdits = new();
        private SaveSlotStore store;
        private int selectedSlot = -1;
        private (bool Cutscene, bool Tutorial) savedFlags;
        private string error;

        [MenuItem("Animal Game/Saves/SaveEditor")]
        private static void Open()
        {
            var window = GetWindow<SaveEditor>("SaveEditor");
            window.minSize = new Vector2(675, 295);
        }

        private void OnGUI()
        {
            try { store ??= SaveSlotStore.OpenWithoutMigration(Application.persistentDataPath); }
            catch (Exception exception) when (IsSaveError(exception))
            {
                EditorGUILayout.HelpBox(exception.Message, MessageType.Error);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUILayout.VerticalScope(GUILayout.Width(325)))
                    DrawSlots(store);
                using (new EditorGUILayout.VerticalScope())
                    DrawSelection(store);
            }
        }

        private void DrawSlots(SaveSlotStore store)
        {
            for (int slot = 0; slot < SaveSlotStore.Count; slot++)
            {
                pendingEdits.TryGetValue(slot, out var edit);
                var savedAt = store.LastSavedAt(slot);
                string caption = SaveSlotStore.FormatCaption(slot, savedAt, "none");
                if (edit != null) caption += " *";
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool selected = selectedSlot == slot;
                    bool clicked = GUILayout.Toggle(selected, caption, EditorStyles.miniButtonLeft, GUILayout.Width(230));
                    if (clicked && !selected)
                    {
                        SelectSlot(store, slot);
                        GUIUtility.ExitGUI();
                    }
                    using (new EditorGUI.DisabledScope(!savedAt.HasValue))
                    {
                        if (GUILayout.Button("Delete", EditorStyles.miniButtonRight, GUILayout.Width(85)))
                        {
                            RunSaveOperation(() => DeleteSlot(store, slot));
                            GUIUtility.ExitGUI();
                        }
                    }
                }
            }
        }

        private void DrawSelection(SaveSlotStore store)
        {
            if (selectedSlot < 0)
            {
                if (error != null) EditorGUILayout.HelpBox(error, MessageType.Error);
                return;
            }
            pendingEdits.TryGetValue(selectedSlot, out var edit);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(edit == null))
                    if (GUILayout.Button("Save"))
                    {
                        RunSaveOperation(() => CommitSelected(store));
                        GUIUtility.ExitGUI();
                    }
                using (new EditorGUI.DisabledScope(!store.LastSavedAt(selectedSlot).HasValue))
                    if (GUILayout.Button("Clear All Save Data"))
                    {
                        RunSaveOperation(() => ClearSelected(store));
                        GUIUtility.ExitGUI();
                    }
            }

            if (error != null) EditorGUILayout.HelpBox(error, MessageType.Error);
            bool cutscene = edit?.MapOpeningCutscene ?? savedFlags.Cutscene;
            bool tutorial = edit?.MapTutorial ?? savedFlags.Tutorial;
            bool updatedCutscene = EditorGUILayout.Toggle("MapOpeningCutscene", cutscene);
            bool updatedTutorial = EditorGUILayout.Toggle("MapTutorial", tutorial);
            if (updatedCutscene != cutscene) EditSelected().MapOpeningCutscene = updatedCutscene;
            if (updatedTutorial != tutorial) EditSelected().MapTutorial = updatedTutorial;

            using (new EditorGUI.DisabledScope(edit?.ClearConversationsAndPhotos == true))
                if (GUILayout.Button("Clear All Conversations and Photos"))
                {
                    EditSelected().ClearConversationsAndPhotos = true;
                    GUIUtility.ExitGUI();
                }
            if (edit?.ClearConversationsAndPhotos == true)
                EditorGUILayout.HelpBox("Press Save to clear conversations and photos.", MessageType.Info);

            using (new EditorGUI.DisabledScope(edit?.ClearChangedGarbage == true))
                if (GUILayout.Button("Clear All Changed Garbage"))
                {
                    EditSelected().ClearChangedGarbage = true;
                    GUIUtility.ExitGUI();
                }
            if (edit?.ClearChangedGarbage == true)
                EditorGUILayout.HelpBox("Press Save to restore the scene's original garbage the next time this slot is loaded.", MessageType.Info);
        }

        private void SelectSlot(SaveSlotStore store, int slot)
        {
            selectedSlot = slot;
            savedFlags = default;
            RunSaveOperation(() => ReadFlags(store.Read(slot)));
        }

        private SlotEdit EditSelected()
        {
            if (!pendingEdits.TryGetValue(selectedSlot, out var edit))
                pendingEdits.Add(selectedSlot, edit = new SlotEdit());
            return edit;
        }

        private void CommitSelected(SaveSlotStore store)
        {
            var edit = pendingEdits[selectedSlot];
            var save = store.Read(selectedSlot) ?? new GameSave();
            if (edit.MapOpeningCutscene is bool cutscene) save.playedOfficialMapOpening = cutscene;
            if (edit.MapTutorial is bool tutorial) save.completedOfficialMapTutorial = tutorial;
            if (edit.ClearConversationsAndPhotos)
            {
                save.conversations.Clear();
                save.photos.Clear();
            }
            if (edit.ClearChangedGarbage) save.ClearGarbageSnapshots();
            store.Write(selectedSlot, save);
            ReadFlags(save);
            pendingEdits.Remove(selectedSlot);
        }

        private void DeleteSlot(SaveSlotStore store, int slot)
        {
            store.Delete(slot);
            selectedSlot = slot;
            savedFlags = default;
            pendingEdits.Remove(slot);
        }

        private void ClearSelected(SaveSlotStore store)
        {
            var empty = new GameSave();
            store.Write(selectedSlot, empty);
            savedFlags = default;
            pendingEdits.Remove(selectedSlot);
        }

        private void ReadFlags(GameSave save) => savedFlags =
            (save?.playedOfficialMapOpening ?? false, save?.completedOfficialMapTutorial ?? false);

        private void RunSaveOperation(Action operation)
        {
            try
            {
                operation();
                error = null;
            }
            catch (Exception exception) when (IsSaveError(exception))
            {
                error = exception.Message;
            }
        }

        private static bool IsSaveError(Exception exception) =>
            exception is IOException or UnauthorizedAccessException or InvalidDataException;
    }
}
