using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace AnimalGame.Save
{
    public sealed class SaveSlotStore
    {
        public const int Count = 12;
        private const string IndexFileName = "animal-save-index.txt";
        private const string IncludedOpeningMarker = "animal-included-opening.installed";
        private readonly string directory;
        private readonly string[] paths;

        internal SaveSlotStore(string directory) : this(directory, migrateLegacy: true) { }

        public static SaveSlotStore OpenWithoutMigration(string directory) => new(directory, migrateLegacy: false);

        private SaveSlotStore(string directory, bool migrateLegacy)
        {
            this.directory = directory;
            string indexPath = Path.Combine(directory, IndexFileName);
            if (File.Exists(indexPath))
            {
                paths = File.ReadAllLines(indexPath);
                if (paths.Length != Count
                    || paths.Any(path => string.IsNullOrEmpty(path) || Path.GetFileName(path) != path
                        || !path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                    || paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != Count)
                    throw new InvalidDataException($"Invalid save slot index: {indexPath}");
            }
            else
            {
                paths = Enumerable.Range(1, Count).Select(number => $"animal-slot-{number:00}.bin").ToArray();
            }

            string legacyPath = Path.Combine(directory, "animal-save.bin");
            string firstSlot = PathFor(0);
            if (migrateLegacy && File.Exists(legacyPath) && !File.Exists(firstSlot))
            {
                EnsureIndexExists();
                File.Move(legacyPath, firstSlot);
            }
        }

        public DateTime? LastSavedAt(int slot)
        {
            var file = new FileInfo(PathFor(slot));
            return file.Exists ? file.LastWriteTime : null;
        }

        public static string FormatCaption(int slot, DateTime? savedAt, string emptyLabel)
        {
            string stamp = savedAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? emptyLabel;
            return $"{slot + 1:00}   {stamp}";
        }

        public int FirstEmptySlot()
        {
            for (int slot = 0; slot < Count; slot++)
                if (!File.Exists(PathFor(slot))) return slot;
            return -1;
        }

        public GameSave Read(int slot)
        {
            string path = PathFor(slot);
            return File.Exists(path) ? SaveSystem.ReadSave(path) : null;
        }

        public void Write(int slot, GameSave game)
        {
            EnsureIndexExists();
            SaveSystem.WriteTo(PathFor(slot), game);
        }

        internal void InstallIncludedOpening(byte[] save)
        {
            string markerPath = Path.Combine(directory, IncludedOpeningMarker);
            if (File.Exists(markerPath)) return;

            // Menu slots 10 through 12 start with identical progress and then save independently.
            for (int slot = 9; slot < 12; slot++)
            {
                string path = PathFor(slot);
                if (File.Exists(path)) continue;
                EnsureIndexExists();
                SaveSystem.WriteAtomically(path, stream => stream.Write(save, 0, save.Length), overwrite: false);
            }

            SaveSystem.WriteAtomically(markerPath, _ => { }, overwrite: false);
        }

        private void EnsureIndexExists()
        {
            string indexPath = Path.Combine(directory, IndexFileName);
            if (File.Exists(indexPath)) return;
            SaveSystem.WriteAtomically(indexPath, stream =>
            {
                using var writer = new StreamWriter(stream, Encoding.UTF8, 1024, leaveOpen: true);
                foreach (string path in paths) writer.WriteLine(path);
            }, overwrite: false);
        }

        public void Delete(int slot) => File.Delete(PathFor(slot));

        private string PathFor(int slot) => Path.Combine(directory, paths[slot]);
    }
}
