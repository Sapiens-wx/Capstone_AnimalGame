using AnimalGame.Save;
using UnityEditor;
using UnityEngine;

namespace AnimalGame.Editor
{
    public static class GameSaveMenu
    {
        [MenuItem("Animal Game/Saves/Clear All Save Slots")]
        public static void ClearSave()
        {
            if (!EditorUtility.DisplayDialog("Clear All Save Slots", "Delete all 12 saved games?", "Delete", "Cancel"))
                return;
            var slots = SaveSystem.Slots;
            for (int slot = 0; slot < SaveSlotStore.Count; slot++) slots.Delete(slot);
            Debug.Log("Cleared all save slots.");
        }
    }
}
