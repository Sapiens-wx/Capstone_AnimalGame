using System;
using System.Collections.Generic;
using AnimalGame.Animals;
using AnimalGame.Animals.Communication;
using AnimalGame.Garbage;
using AnimalGame.MainUI.Inventory;
using AnimalGame.RobotMap;
using UnityEngine;

namespace AnimalGame.Save
{
    public enum SavedPlayerFloor : byte { Exterior, Ground, Roof }

    public readonly struct PlayerSaveLocation
    {
        public readonly Vector3 Position;
        public readonly SavedPlayerFloor Floor;
        public readonly string StationId;

        public PlayerSaveLocation(Vector3 position, SavedPlayerFloor floor = SavedPlayerFloor.Exterior,
            string stationId = null)
        {
            Position = position;
            Floor = floor;
            StationId = stationId;
        }
    }

    [Serializable]
    public sealed class GameSave
    {
        public static readonly DateTime InitialGameTime = new DateTime(3164, 8, 4);
        internal const RobotLegType InitialLegs = RobotLegType.Tracks;
        internal const RobotExpansionModule InitialExpansionModule = RobotExpansionModule.Drone;
        public DateTime gameTime = InitialGameTime;
        public readonly Dictionary<string, PlayerSaveLocation> playerLocations = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, GarbageSceneSnapshot> sceneGarbage = new(StringComparer.Ordinal);
        public (float Power, float Integrity)? playerVitals;
        internal InventoryStore cargo;
        public List<AnimalPhotoRecord> photos = new();
        internal readonly Dictionary<string, (AnimalPhotoRecord Photo, bool CameraTaken)> observationPosts =
            new(StringComparer.Ordinal);
        internal readonly List<string> visitedObservationPostIds = new();
        public List<SpeciesProgress> speciesProgress = new();
        public List<ContactConversation> conversations = new();
        public List<string> syncedStationIds = new();
        public List<string> syncedMapPointIds = new();
        public List<string> discoveredRuinIds = new();
        public List<string> completedRepairTutorialIds = new();
        public bool reprogrammedGoalModule;
        public List<string> notebookEntries = new();
        public bool readElynConversation;
        public RobotLegType equippedLegs = InitialLegs;
        public RobotBackModule equippedBackModule;
        public RobotExpansionModule equippedExpansionModule = InitialExpansionModule;
        // Null uses the scene default; an empty ID is an explicitly unequipped camera.
        public string equippedCameraId;
        public bool playedFirstTowerRavenFlyover;
        public bool playedOfficialMapOpening;
        public bool completedOfficialMapTutorial;
        public bool completedOpeningWildlifeTutorial;
        public bool completedOpeningExpansionTutorial;
        public List<string> receivedStationSignalIds = new();
        public List<string> viewedStationCommunicationsIds = new();
        public List<(string stationId, string recordId)> readStationLogs = new();
        public void ClearGarbageSnapshots() => sceneGarbage.Clear();
        public SpeciesProgress Progress(AnimalSpecies species) => speciesProgress.Find(p => p.species == species);
        internal bool HasOpenedConversation(ContactId contact) => conversations.Exists(thread => thread.contact == contact);
    }

    internal enum CatalogUnlock
    {
        Species = 1,
        Classification = 10,
        Habitat = 15,
        ConservationStatus = 20,
        Lifespan = 25,
        Distribution = 30,
        SocialBehavior = 40,
        Diet = 50,
        ActivityPattern = 60,
        Description = 80
    }

    [Serializable]
    public sealed class SpeciesProgress
    {
        private static readonly CatalogUnlock[] CatalogUnlocks = (CatalogUnlock[])Enum.GetValues(typeof(CatalogUnlock));

        public AnimalSpecies species;
        public int recognition;
        public int sentPhotos;
        public int Tier => recognition < (int)CatalogUnlock.Species ? 0 : recognition >= 100 ? 3 : recognition >= 30 ? 2 : 1;

        internal static bool UnlockedCatalogInfo(int before, int after)
        {
            foreach (var unlock in CatalogUnlocks)
                if (before < (int)unlock && after >= (int)unlock) return true;
            return false;
        }
    }
}
