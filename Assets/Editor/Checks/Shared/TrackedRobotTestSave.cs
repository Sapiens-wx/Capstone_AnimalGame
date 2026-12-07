using System;
using AnimalGame.RobotMap;
using AnimalGame.Save;

namespace AnimalGame.Editor
{
    // Isolate numeric baselines authored for tracks from the player's current equipment.
    internal sealed class TrackedRobotTestSave : IDisposable
    {
        private readonly GameSave previous = SaveSystem.Current;

        public TrackedRobotTestSave() => SetCurrent(new GameSave { equippedLegs = RobotLegType.Tracks });

        public void Dispose() => SetCurrent(previous);

        private static void SetCurrent(GameSave save) =>
            typeof(SaveSystem).GetProperty(nameof(SaveSystem.Current)).SetValue(null, save);
    }
}
