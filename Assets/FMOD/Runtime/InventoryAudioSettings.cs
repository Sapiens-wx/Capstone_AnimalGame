using UnityEngine;

namespace Capstone.Audio
{
    [CreateAssetMenu(menuName = "Audio/Inventory Audio Settings")]
    public sealed class InventoryAudioSettings : ScriptableObject
    {
        [SerializeField] private bool enableAudio = true;
        [SerializeField] private AudioCueSettings[] cues = CreateCues();
        internal bool Enabled => enableAudio;
        internal AudioCueSettings GetCue(InventoryCue cue) => (int)cue < cues.Length ? cues[(int)cue] : null;
        internal bool HasAny(InventoryCue first, InventoryCue last)
        {
            for (int i = (int)first; i <= (int)last && i < cues.Length; i++)
                if (!cues[i].EventReference.Guid.IsNull) return true;
            return false;
        }
        internal bool HasAssignedEvents
        {
            get
            {
                return HasAny(InventoryCue.Open, InventoryCue.ConsoleConfirm);
            }
        }
        private static AudioCueSettings[] CreateCues()
        {
            var result = new AudioCueSettings[InventoryAudioCatalog.CueCount];
            for (int i = 0; i < result.Length; i++) result[i] = new AudioCueSettings();
            return result;
        }
    }

    internal enum InventoryCue
    {
        Open, Close, Navigate, MoveSelect, MoveConfirm, Discard,
        PauseConfirm, NotebookWrite, NotebookRobot, ConsoleNavigate, ConsoleConfirm
    }

    public static class InventoryAudioCatalog
    {
        public const int CueCount = (int)InventoryCue.ConsoleConfirm + 1;
        public const string BankName = "RobotFoley";
        private static readonly (string Path, string File)[] Events = {
            ("Inventory/Open", "UI/Inventory/C01_Inventory_Open.wav"),
            ("Inventory/Close", "UI/Inventory/C02_Inventory_Close.wav"),
            ("Inventory/Navigate", "UI/Inventory/C03_Inventory_Navigate.wav"),
            ("Inventory/MoveSelect", "UI/Inventory/C04_Inventory_Move_Select.wav"),
            ("Inventory/MoveConfirm", "UI/Inventory/C05_Inventory_Move_Confirm.wav"),
            ("Inventory/Discard", "UI/Inventory/C06_Inventory_Discard.wav"),
            ("Pause/Confirm", "UI/Pause/Pause_Confirm.wav"), ("Notebook/Write", "UI/Notebook/Notebook_Write_UI.wav"),
            ("Notebook/Robot", "UI/Notebook/Notebook_Impact.wav"),
            ("Console/Navigate", "UI/Console/Console_navigate.wav"),
            ("Console/Confirm", "UI/Console/Console_confirm.wav")
        };
        public static string EventPath(int index) => "event:/Robot/" + Events[index].Path;
        internal static string SourceFile(int index) => "FMOD/SourceAudio/Milestone3/" + Events[index].File;
        // Discard observes actual item quantity loss through InventoryStore.Changed.
        public static bool HasObservableTrigger(int index) => index >= 0 && index < CueCount;
    }
}
