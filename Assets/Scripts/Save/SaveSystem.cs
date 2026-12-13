using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimalGame.Animals.Communication;
using AnimalGame.Animals;
using AnimalGame.Garbage;
using AnimalGame.MainUI.Inventory;
using AnimalGame.RobotMap;
using AnimalGame.Tutorial;
using AnimalGame.World;
using UnityEngine;

namespace AnimalGame.Save
{
    public static class SaveSystem
    {
        private const int FileSignature = 0x41475356; // AGSV
        private const int CaptureRecognitionVersion = 3;
        private const int GameClockVersion = 4;
        private const int NodeMessageVersion = 5;
        private const int StationSyncVersion = 6;
        private const int RuinStateVersion = 7;
        private const int RepairTutorialVersion = 8;
        private const int StoryClockVersion = 9;
        private const int FirstTowerRavenFlyoverVersion = 10;
        private const int StationCommunicationsVersion = 11;
        private const int StoryCalendarRevision = 12;
        private const int PhotoMessageSecondsVersion = 13;
        private const int StationLogReadVersion = 14;
        private const int PhotoMessageDateVersion = 15;
        private const int GoalModuleReprogrammingVersion = 16;
        private const int NotebookEntriesVersion = 17;
        private const int ElynConversationReadVersion = 18;
        private const int PlayerPositionsVersion = 19;
        private const int OfficialMapOpeningVersion = 20;
        private const int PlayerFloorAndSeparateTutorialVersion = 21;
        private const int MapAndEquipmentVersion = 22;
        private const int PlayerVitalsVersion = 23;
        private const int CargoVersion = 24;
        private const int GarbageVersion = 25;
        private const int ExpansionModuleVersion = 26;
        private const int StationSignalReceptionVersion = 27;
        private const int MapPointSyncVersion = 28;
        private const int ObservationPostPhotoVersion = 29;
        private const int ObservationPostStorageVersion = 30;
        private const int CameraEquipmentVersion = 31;
        private const int OpeningWildlifeTutorialVersion = 32;
        private const int OpeningExpansionTutorialVersion = 33;
        private const int FileVersion = OpeningExpansionTutorialVersion;
        private const string FerretTutorialPhotoSourceId = "3ae3848ed9cc473ca2fb18eecafeded5";
        private static readonly DateTime PreviousStoryStart = new DateTime(2660, 8, 4);
        public static GameSave Current { get; private set; }
        public static DateTime CurrentGameTime => Current?.gameTime ?? GameSave.InitialGameTime;
        private static SaveSlotStore slots;
        private static bool gameplaySaveInitialized;
        internal static bool GameplaySaveInitialized => gameplaySaveInitialized;
        public static SaveSlotStore Slots => slots ??= OpenPlayerSlots();
        public static event Action Changed;

        private static SaveSlotStore OpenPlayerSlots()
        {
            var store = new SaveSlotStore(Application.persistentDataPath);
#if !UNITY_EDITOR
            var includedOpening = Resources.Load<TextAsset>("Save/CompletedOpening");
            if (includedOpening != null) store.InstallIncludedOpening(includedOpening.bytes);
#endif
            return store;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            slots = null;
            gameplaySaveInitialized = false;
            Current = null;
            Changed = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void Initialize()
        {
            if (Current != null) return;
            AnimalArchiveAssets.Initialize();
            Current = new GameSave();
        }

        internal static void InitializeForGameplay()
        {
            Initialize();
            if (gameplaySaveInitialized) return;

            for (int slot = 0; slot < SaveSlotStore.Count; slot++)
                if (TryLoadSlot(slot)) return;
            gameplaySaveInitialized = true;
        }

        public static void SaveToSlot(int slot, string sceneName = null, PlayerSaveLocation location = default,
            (float Power, float Integrity)? playerVitals = null, InventoryStore cargo = null)
            => SaveToSlot(slot, sceneName, location, playerVitals, cargo, null);

        internal static void SaveToSlot(int slot, string sceneName, PlayerSaveLocation? location,
            (float Power, float Integrity)? playerVitals, InventoryStore cargo, GarbageSceneSnapshot garbage)
        {
            Initialize();
            var savedCargo = cargo != null ? CargoSave.Snapshot(cargo) : null;
            var previousCargo = Current.cargo;
            var previousVitals = Current.playerVitals;
            var locations = Current.playerLocations;
            PlayerSaveLocation previousLocation = default;
            bool hadLocation = location.HasValue && sceneName != null && locations.TryGetValue(sceneName, out previousLocation);
            GarbageSceneSnapshot previousGarbage = null;
            if (garbage != null)
            {
                Current.sceneGarbage.TryGetValue(sceneName, out previousGarbage);
                Current.sceneGarbage[sceneName] = garbage;
            }
            if (sceneName != null && location.HasValue) locations[sceneName] = location.Value;
            if (playerVitals.HasValue) Current.playerVitals = playerVitals;
            if (savedCargo != null) Current.cargo = savedCargo;
            try { Slots.Write(slot, Current); }
            catch
            {
                Current.cargo = previousCargo;
                Current.playerVitals = previousVitals;
                if (hadLocation) locations[sceneName] = previousLocation;
                else if (sceneName != null && location.HasValue) locations.Remove(sceneName);
                if (garbage != null)
                {
                    if (previousGarbage != null) Current.sceneGarbage[sceneName] = previousGarbage;
                    else Current.sceneGarbage.Remove(sceneName);
                }
                throw;
            }
        }

        public static void StartNewGame(int slot)
        {
            var game = new GameSave();
            Slots.Write(slot, game);
            Current = game;
            gameplaySaveInitialized = true;
        }

        public static bool TryLoadSlot(int slot)
        {
            var game = Slots.Read(slot);
            if (game == null) return false;
            UseLoadedGame(game);
            return true;
        }

        internal static void UseLoadedGame(GameSave game)
        {
            Current = game;
            gameplaySaveInitialized = true;
        }

        internal static void NotifyLoaded() => Changed?.Invoke();

        public static GameSave ReadSave(string path)
        {
            var save = ReadFrom(path, out int version);
            if (version < CaptureRecognitionVersion)
            {
                foreach (var photo in save.photos.Where(p => !p.sent)) CreditCapture(save, photo);
            }
            if (version < StoryCalendarRevision)
            {
                if (version is >= GameClockVersion and <= StoryClockVersion && save.gameTime < PreviousStoryStart)
                    save.gameTime = GameSave.InitialGameTime + save.gameTime.TimeOfDay;
                else if (version >= GameClockVersion)
                    save.gameTime = MovePreviousStoryDate(save.gameTime);

                foreach (var photo in save.photos)
                    photo.capturedTicks = MovePreviousStoryDate(photo.CapturedAt).Ticks;
                foreach (var conversation in save.conversations)
                    foreach (var message in conversation.messages)
                        if (message.kind == MessageKind.Text)
                            message.sentAt = MovePreviousStoryDate(message.sentAt);
            }
            MigrateFerretTutorialPhotos(save);
            return save;
        }

        private static void MigrateFerretTutorialPhotos(GameSave save)
        {
            // Update this encounter's original full image and identify copies that predate the ferret catalog entry.
            foreach (var photo in save.photos)
            {
                if (!UpdateFerretPhoto(photo)) continue;
                CreditCapture(save, photo);
                if (!photo.sent) continue;

                save.Progress(photo.species).sentPhotos++;
                var unknown = save.Progress(AnimalSpecies.Unknown);
                if (unknown != null && unknown.sentPhotos > 0) unknown.sentPhotos--;
            }

            foreach (var (photo, _) in save.observationPosts.Values)
                UpdateFerretPhoto(photo);

            static bool UpdateFerretPhoto(AnimalPhotoRecord photo)
            {
                if (photo == null || !photo.IsObservationPost || photo.sourceId != FerretTutorialPhotoSourceId) return false;
                if (photo.crop == new Rect(0f, 0f, 1f, 1f))
                    photo.crop = FerretTutorialPhotoCrop(AnimalArchiveAssets.Active.Source(photo.sourceId));
                if (photo.species != AnimalSpecies.Unknown) return false;

                photo.IdentifyObservation(AnimalSpecies.BlackFootedFerret);
                return true;
            }
        }

        internal static Rect ScriptedObservationPostCrop(Texture2D photo) =>
            AnimalArchiveAssets.Active.SourceId(photo) == FerretTutorialPhotoSourceId
                ? FerretTutorialPhotoCrop(photo)
                : new Rect(0f, 0f, 1f, 1f);

        private static Rect FerretTutorialPhotoCrop(Texture2D photo)
        {
            const float height = .82f;
            // Fit the ferret in a square so the album card has no letterboxing.
            return new Rect(.12f, .09f, height * photo.height / photo.width, height);
        }

        private static DateTime MovePreviousStoryDate(DateTime date) => date >= PreviousStoryStart
            ? date.AddYears(GameSave.InitialGameTime.Year - PreviousStoryStart.Year)
            : date;

        private static GameSave ReadFrom(string path, out int version)
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            if (reader.ReadInt32() != FileSignature) throw new InvalidDataException("Invalid game save signature.");
            version = reader.ReadInt32();
            if (version < 1 || version > FileVersion) throw new InvalidDataException($"Unsupported save version: {version}");
            if (version != StoryClockVersion)
                return ReadSaveData(reader, version, hasPhotoSeconds: version >= PhotoMessageSecondsVersion);

            // Both layouts can be valid for the same attachment bytes. Story v9 started in
            // 2660 and omitted seconds, while main v9 started in 2026 and included seconds.
            long start = stream.Position;
            var storySave = TryReadVersion9(hasPhotoSeconds: false);
            if (storySave != null && storySave.gameTime >= PreviousStoryStart) return storySave;
            return TryReadVersion9(hasPhotoSeconds: true) ?? storySave
                ?? throw new InvalidDataException("Invalid version 9 game save.");

            GameSave TryReadVersion9(bool hasPhotoSeconds)
            {
                stream.Position = start;
                try { return ReadSaveData(reader, StoryClockVersion, hasPhotoSeconds); }
                catch (Exception e) when (e is InvalidDataException or IOException or FormatException or ArgumentOutOfRangeException)
                {
                    return null;
                }
            }
        }

        private static GameSave ReadSaveData(BinaryReader reader, int version, bool hasPhotoSeconds)
        {
            var save = new GameSave();
            int photoCount = ReadCount(reader);
            for (int i = 0; i < photoCount; i++)
                save.photos.Add(version >= ObservationPostStorageVersion && reader.ReadBoolean()
                    ? ReadObservationPostPhoto(reader) : ReadPhoto(reader));
            int progressCount = ReadCount(reader);
            for (int i = 0; i < progressCount; i++)
                save.speciesProgress.Add(new SpeciesProgress {
                    species = (AnimalSpecies)reader.ReadInt32(), recognition = reader.ReadInt32(), sentPhotos = reader.ReadInt32() });
            if (version >= 2)
            {
                int conversationCount = ReadCount(reader);
                for (int i = 0; i < conversationCount; i++)
                {
                    var conversation = new ContactConversation { contact = (ContactId)reader.ReadInt32() };
                    int messageCount = ReadCount(reader);
                    for (int j = 0; j < messageCount; j++)
                    {
                        var message = new ChatMessage();
                        if (version >= NodeMessageVersion)
                        {
                            message.kind = (MessageKind)reader.ReadInt32();
                            if (message.kind == MessageKind.Text)
                            {
                                message.nodeId = reader.ReadInt32();
                                message.sentAt = new DateTime(reader.ReadInt64());
                                conversation.messages.Add(message);
                                continue;
                            }
                            if (message.kind != MessageKind.Photos) throw new InvalidDataException("Unknown chat message kind.");
                        }

                        message.fromPlayer = reader.ReadBoolean();
                        if (version >= PhotoMessageDateVersion && reader.ReadBoolean())
                            SetPhotoSentAt(message, new DateTime(reader.ReadInt64()));
                        else
                        {
                            message.hour = reader.ReadInt32();
                            message.minute = reader.ReadInt32();
                            if (hasPhotoSeconds)
                            {
                                message.second = reader.ReadInt32();
                                if (message.second is < 0 or > 59) throw new InvalidDataException("Invalid photo message second.");
                            }
                        }
                        if (version < NodeMessageVersion)
                        {
                            message.kind = (MessageKind)reader.ReadInt32();
                            if (message.kind == MessageKind.Text)
                            {
                                // Legacy free text has no node ID and cannot be replayed by the graph.
                                ReadString(reader);
                                continue;
                            }
                            if (message.kind != MessageKind.Photos) throw new InvalidDataException("Unknown chat message kind.");
                        }
                        int indexCount = ReadCount(reader);
                        if (indexCount > save.photos.Count) throw new InvalidDataException("Too many photos in a message.");
                        message.photoIndices = new int[indexCount];
                        for (int k = 0; k < message.photoIndices.Length; k++)
                        {
                            int index = reader.ReadInt32();
                            if (index < 0 || index >= save.photos.Count) throw new InvalidDataException("Invalid message photo index.");
                            message.photoIndices[k] = index;
                        }
                        conversation.messages.Add(message);
                    }
                    save.conversations.Add(conversation);
                }
            }
            if (version >= GameClockVersion) save.gameTime = new DateTime(reader.ReadInt64());
            if (version >= StationSyncVersion) ReadIds(reader, save.syncedStationIds);
            if (version >= RuinStateVersion)
            {
                // This retired list still precedes the ruin discovery records.
                for (int count = ReadCount(reader); count > 0; count--) reader.ReadString();
                ReadIds(reader, save.discoveredRuinIds);
            }
            if (version >= RepairTutorialVersion) ReadIds(reader, save.completedRepairTutorialIds);
            if (version >= FirstTowerRavenFlyoverVersion) save.playedFirstTowerRavenFlyover = reader.ReadBoolean();
            if (version >= StationCommunicationsVersion) ReadIds(reader, save.viewedStationCommunicationsIds);
            // The v10 flyover could only start after viewing the WX-04 terminal.
            else if (save.playedFirstTowerRavenFlyover) save.viewedStationCommunicationsIds.Add("WX-04");
            if (version >= StationLogReadVersion)
                for (int count = ReadCount(reader); count > 0; count--)
                    save.readStationLogs.Add((reader.ReadString(), reader.ReadString()));
            if (version >= GoalModuleReprogrammingVersion) save.reprogrammedGoalModule = reader.ReadBoolean();
            if (version >= NotebookEntriesVersion) ReadIds(reader, save.notebookEntries);
            if (version >= ElynConversationReadVersion) save.readElynConversation = reader.ReadBoolean();
            // Earlier saves stored Elyn's authored messages separately. A saved text message was a player reply.
            else save.readElynConversation = save.conversations.Exists(thread => thread.contact == ContactId.Elyn
                && thread.messages.Exists(message => message.kind == MessageKind.Text));
            // The equipment branch also wrote v19 and v20. Its whole tail is one or two bytes,
            // while every map layout starts with a four-byte location count.
            long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            bool equipmentOnly = (version, remaining) is (PlayerPositionsVersion, 1) or (OfficialMapOpeningVersion, 2);
            if (version >= PlayerPositionsVersion && !equipmentOnly)
            {
                for (int count = ReadCount(reader); count > 0; count--)
                {
                    string sceneName = reader.ReadString();
                    var position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    var floor = version >= PlayerFloorAndSeparateTutorialVersion
                        ? (SavedPlayerFloor)reader.ReadByte() : SavedPlayerFloor.Exterior;
                    if (floor > SavedPlayerFloor.Roof) throw new InvalidDataException("Invalid saved player floor.");
                    string stationId = floor == SavedPlayerFloor.Exterior ? null : reader.ReadString();
                    if (stationId != null && stationId.Length == 0) throw new InvalidDataException("Missing saved station ID.");
                    save.playerLocations.Add(sceneName, new PlayerSaveLocation(position, floor, stationId));
                }
                if (version >= OfficialMapOpeningVersion) save.playedOfficialMapOpening = reader.ReadBoolean();
                save.completedOfficialMapTutorial = version >= PlayerFloorAndSeparateTutorialVersion
                    ? reader.ReadBoolean() : save.playedOfficialMapOpening;
            }
            if (equipmentOnly || version >= MapAndEquipmentVersion)
            {
                save.equippedLegs = (RobotLegType)reader.ReadByte();
                if (save.equippedLegs is not (RobotLegType.Tracks or RobotLegType.Spider))
                    throw new InvalidDataException("Unknown equipped legs in game save.");
                if (version != PlayerPositionsVersion) // The v19 equipment layout stored only legs.
                {
                    save.equippedBackModule = (RobotBackModule)reader.ReadByte();
                    if (save.equippedBackModule is not (RobotBackModule.None or RobotBackModule.RecoveryWinch))
                        throw new InvalidDataException("Unknown equipped back module in game save.");
                }
            }
            // Andson wrote a single expansion byte in v23. Main first shipped vitals with cargo in v24,
            // so a lone zero retains an explicitly empty expansion. A v23 vitals pair has nine bytes.
            bool legacyExpansion = version == PlayerVitalsVersion && reader.BaseStream.Length - reader.BaseStream.Position == 1;
            if (version >= PlayerVitalsVersion && !legacyExpansion)
            {
                byte hasVitals = reader.ReadByte();
                if (hasVitals > 1) throw new InvalidDataException("Invalid saved player vitals flag.");
                if (hasVitals == 1)
                {
                    float power = reader.ReadSingle();
                    float integrity = reader.ReadSingle();
                    if (!(power >= 0f && power <= 1f && integrity >= 0f && integrity <= 1f))
                        throw new InvalidDataException("Invalid saved player power or integrity.");
                    save.playerVitals = (power, integrity);
                }
            }
            if (version >= CargoVersion) save.cargo = CargoSave.Read(reader);
            if (version >= GarbageVersion) ReadGarbage(reader, save);
            if (legacyExpansion || version >= ExpansionModuleVersion)
            {
                save.equippedExpansionModule = (RobotExpansionModule)reader.ReadByte();
                if (save.equippedExpansionModule is not (RobotExpansionModule.None or RobotExpansionModule.Drone))
                    throw new InvalidDataException("Unknown equipped expansion module in game save.");
            }
            if (version >= StationSignalReceptionVersion) ReadIds(reader, save.receivedStationSignalIds);
            if (version >= MapPointSyncVersion) ReadIds(reader, save.syncedMapPointIds);
            if (version >= ObservationPostPhotoVersion)
            {
                for (int posts = ReadCount(reader); posts > 0; posts--)
                {
                    string id = reader.ReadString();
                    AnimalPhotoRecord photo = null;
                    bool cameraTaken = false;
                    if (version >= ObservationPostStorageVersion)
                    {
                        cameraTaken = reader.ReadBoolean();
                        if (reader.ReadBoolean()) photo = ReadObservationPostPhoto(reader);
                    }
                    else
                    {
                        // The old buffer appended each capture. Keep the newest one in the single slot.
                        for (int count = ReadCount(reader); count > 0; count--) photo = ReadPhoto(reader);
                    }
                    // A scripted post keeps its entry after the player downloads its only photo.
                    if (version >= ObservationPostStorageVersion || photo != null)
                        save.observationPosts.Add(id, (photo, cameraTaken));
                }
            }
            if (version >= CameraEquipmentVersion) save.equippedCameraId = ReadString(reader);
            if (version >= OpeningWildlifeTutorialVersion)
            {
                save.completedOpeningWildlifeTutorial = reader.ReadBoolean();
                ReadIds(reader, save.visitedObservationPostIds);
            }
            if (version >= OpeningExpansionTutorialVersion) save.completedOpeningExpansionTutorial = reader.ReadBoolean();
            if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("Unexpected trailing game save data.");
            return save;
        }

        private static int ReadCount(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0) throw new InvalidDataException("Negative game save record count.");
            return count;
        }

        private static void ReadIds(BinaryReader reader, List<string> ids)
        {
            int count = ReadCount(reader);
            for (int i = 0; i < count; i++) ids.Add(reader.ReadString());
        }

        private static void WriteIds(BinaryWriter writer, List<string> ids)
        {
            writer.Write(ids.Count);
            foreach (string id in ids) writer.Write(id);
        }

        internal static void WriteAtomically(string path, Action<FileStream> write, bool overwrite = true)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew))
                {
                    write(stream);
                    stream.Flush(true);
                }
                if (overwrite && File.Exists(path))
                {
                    File.Replace(temporary, path, null);
                    return;
                }

                try { File.Move(temporary, path); }
                catch (IOException) when (!overwrite && File.Exists(path)) { }
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        public static void WriteTo(string path, GameSave data)
        {
            WriteAtomically(path, stream =>
            {
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
                {
                    writer.Write(FileSignature);
                    writer.Write(FileVersion);
                    writer.Write(data.photos.Count);
                    foreach (var photo in data.photos)
                    {
                        writer.Write(photo.IsObservationPost);
                        if (photo.IsObservationPost) WriteObservationPostPhoto(writer, photo);
                        else WritePhoto(writer, photo);
                    }
                    writer.Write(data.speciesProgress.Count);
                    foreach (var progress in data.speciesProgress)
                    {
                        writer.Write((int)progress.species);
                        writer.Write(progress.recognition);
                        writer.Write(progress.sentPhotos);
                    }
                    writer.Write(data.conversations.Count);
                    foreach (var conversation in data.conversations)
                    {
                        writer.Write((int)conversation.contact);
                        writer.Write(conversation.messages.Count);
                        foreach (var message in conversation.messages)
                        {
                            writer.Write((int)message.kind);
                            if (message.kind == MessageKind.Text)
                            {
                                writer.Write(message.nodeId);
                                writer.Write(message.sentAt.Ticks);
                            }
                            else if (message.kind == MessageKind.Photos)
                            {
                                writer.Write(message.fromPlayer);
                                writer.Write(message.sentAt != default);
                                if (message.sentAt != default) writer.Write(message.sentAt.Ticks);
                                else
                                {
                                    writer.Write(message.hour);
                                    writer.Write(message.minute);
                                    writer.Write(message.second);
                                }
                                writer.Write(message.photoIndices.Length);
                                foreach (int index in message.photoIndices) writer.Write(index);
                            }
                            else throw new InvalidDataException("Unknown chat message kind.");
                        }
                    }
                    writer.Write(data.gameTime.Ticks);
                    WriteIds(writer, data.syncedStationIds);
                    writer.Write(0); // Retired station power ID list.
                    WriteIds(writer, data.discoveredRuinIds);
                    WriteIds(writer, data.completedRepairTutorialIds);
                    writer.Write(data.playedFirstTowerRavenFlyover);
                    WriteIds(writer, data.viewedStationCommunicationsIds);
                    writer.Write(data.readStationLogs.Count);
                    foreach (var (stationId, recordId) in data.readStationLogs)
                    {
                        writer.Write(stationId);
                        writer.Write(recordId);
                    }
                    writer.Write(data.reprogrammedGoalModule);
                    WriteIds(writer, data.notebookEntries);
                    writer.Write(data.readElynConversation);
                    writer.Write(data.playerLocations.Count);
                    foreach (var (sceneName, location) in data.playerLocations)
                    {
                        writer.Write(sceneName);
                        writer.Write(location.Position.x);
                        writer.Write(location.Position.y);
                        writer.Write(location.Position.z);
                        writer.Write((byte)location.Floor);
                        if (location.Floor != SavedPlayerFloor.Exterior) writer.Write(location.StationId);
                    }
                    writer.Write(data.playedOfficialMapOpening);
                    writer.Write(data.completedOfficialMapTutorial);
                    writer.Write((byte)data.equippedLegs);
                    writer.Write((byte)data.equippedBackModule);
                    writer.Write(data.playerVitals.HasValue);
                    if (data.playerVitals is { } vitals)
                    {
                        writer.Write(vitals.Power);
                        writer.Write(vitals.Integrity);
                    }
                    CargoSave.Write(writer, data.cargo);
                    WriteGarbage(writer, data);
                    writer.Write((byte)data.equippedExpansionModule);
                    WriteIds(writer, data.receivedStationSignalIds);
                    WriteIds(writer, data.syncedMapPointIds);
                    writer.Write(data.observationPosts.Count);
                    foreach (var (id, post) in data.observationPosts)
                    {
                        writer.Write(id);
                        writer.Write(post.CameraTaken);
                        writer.Write(post.Photo != null);
                        if (post.Photo != null) WriteObservationPostPhoto(writer, post.Photo);
                    }
                    WriteString(writer, data.equippedCameraId);
                    writer.Write(data.completedOpeningWildlifeTutorial);
                    WriteIds(writer, data.visitedObservationPostIds);
                    writer.Write(data.completedOpeningExpansionTutorial);
                }
            });
        }

        private static void ReadGarbage(BinaryReader reader, GameSave save)
        {
            for (int scenes = ReadCount(reader); scenes > 0; scenes--)
            {
                string sceneName = reader.ReadString();
                var snapshot = new GarbageSceneSnapshot {
                    TutorialSmallRecycled = reader.ReadBoolean(),
                    TutorialPileBroken = reader.ReadBoolean(),
                    TutorialFragmentRecycled = reader.ReadBoolean()
                };
                byte tutorialStep = reader.ReadByte();
                if (tutorialStep != byte.MaxValue)
                {
                    if (tutorialStep > (byte)RecyclingTutorialStep.Completed)
                        throw new InvalidDataException("Invalid recycling tutorial step in save.");
                    snapshot.TutorialStep = (RecyclingTutorialStep)tutorialStep;
                }
                if (sceneName.Length == 0 || !save.sceneGarbage.TryAdd(sceneName, snapshot))
                    throw new InvalidDataException("Invalid garbage scene in save.");
                var ids = new HashSet<string>(StringComparer.Ordinal);
                var roles = new HashSet<TutorialGarbageRole>();
                for (int count = ReadCount(reader); count > 0; count--)
                {
                    string id = reader.ReadString();
                    var size = (RecyclableSize)reader.ReadByte();
                    var role = (TutorialGarbageRole)reader.ReadByte();
                    Vector3 position = ReadVector();
                    var rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    Vector3 localScale = ReadVector();
                    Vector3 worldScale = ReadVector();
                    bool active = reader.ReadBoolean();
                    if (!Guid.TryParseExact(id, "N", out _) || !ids.Add(id)
                        || size > RecyclableSize.Big || role > TutorialGarbageRole.RequiredFragment
                        || (role != TutorialGarbageRole.None && !roles.Add(role))
                        || !Finite(position) || !Finite(localScale) || !Finite(worldScale)
                        || !float.IsFinite(rotation.x) || !float.IsFinite(rotation.y)
                        || !float.IsFinite(rotation.z) || !float.IsFinite(rotation.w)
                        || Quaternion.Dot(rotation, rotation) < .5f)
                        throw new InvalidDataException("Invalid garbage record in save.");
                    snapshot.Items.Add(new SavedGarbage(id, size, role, position, rotation, localScale, worldScale, active));
                }
            }

            Vector3 ReadVector() => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            static bool Finite(Vector3 value) => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }

        private static void WriteGarbage(BinaryWriter writer, GameSave save)
        {
            writer.Write(save.sceneGarbage.Count);
            foreach (var (sceneName, snapshot) in save.sceneGarbage)
            {
                writer.Write(sceneName);
                writer.Write(snapshot.TutorialSmallRecycled);
                writer.Write(snapshot.TutorialPileBroken);
                writer.Write(snapshot.TutorialFragmentRecycled);
                writer.Write(snapshot.TutorialStep.HasValue ? (byte)snapshot.TutorialStep.Value : byte.MaxValue);
                writer.Write(snapshot.Items.Count);
                foreach (SavedGarbage item in snapshot.Items)
                {
                    writer.Write(item.Id);
                    writer.Write((byte)item.Size);
                    writer.Write((byte)item.Role);
                    WriteVector(item.Position);
                    writer.Write(item.Rotation.x);
                    writer.Write(item.Rotation.y);
                    writer.Write(item.Rotation.z);
                    writer.Write(item.Rotation.w);
                    WriteVector(item.LocalScale);
                    WriteVector(item.WorldScale);
                    writer.Write(item.Active);
                }
            }

            void WriteVector(Vector3 value)
            {
                writer.Write(value.x);
                writer.Write(value.y);
                writer.Write(value.z);
            }
        }

        internal static void SetEquippedLegs(RobotLegType legs)
        {
            if (legs is not (RobotLegType.Tracks or RobotLegType.Spider))
                throw new ArgumentOutOfRangeException(nameof(legs));
            Initialize();
            Current.equippedLegs = legs;
            Changed?.Invoke();
        }

        internal static void SetEquippedBackModule(RobotBackModule module)
        {
            if (module is not (RobotBackModule.None or RobotBackModule.RecoveryWinch))
                throw new ArgumentOutOfRangeException(nameof(module));
            Initialize();
            Current.equippedBackModule = module;
            Changed?.Invoke();
        }

        internal static void SetEquippedExpansionModule(RobotExpansionModule module)
        {
            if (module is not (RobotExpansionModule.None or RobotExpansionModule.Drone))
                throw new ArgumentOutOfRangeException(nameof(module));
            Initialize();
            Current.equippedExpansionModule = module;
            Changed?.Invoke();
        }

        internal static void SetEquippedCamera(PhotoCameraDefinition camera)
        {
            Initialize();
            Current.equippedCameraId = camera != null ? camera.CameraId : string.Empty;
            Changed?.Invoke();
        }

        public static bool IsStationSynced(string stationId)
        {
            Initialize();
            return Current.syncedStationIds.Contains(stationId);
        }

        public static bool SyncStation(string stationId)
        {
            if (string.IsNullOrWhiteSpace(stationId))
                throw new ArgumentException("A station must have an ID to sync.", nameof(stationId));
            Initialize();
            return RecordId(Current.syncedStationIds, stationId);
        }

        public static bool IsMapPointSynced(string id)
        {
            Initialize();
            return Current.syncedMapPointIds.Contains(id);
        }

        internal static bool SyncMapPoint(string id)
        {
            Initialize();
            return RecordId(Current.syncedMapPointIds, id);
        }

        public static bool IsRuinDiscovered(string ruinId)
        {
            Initialize();
            return Current.discoveredRuinIds.Contains(ruinId);
        }

        public static bool DiscoverRuin(string ruinId)
        {
            if (string.IsNullOrWhiteSpace(ruinId))
                throw new ArgumentException("A ruin must have an ID to be discovered.", nameof(ruinId));
            Initialize();
            return RecordId(Current.discoveredRuinIds, ruinId);
        }

        internal static bool IsRepairTutorialComplete(string stationId)
        {
            Initialize();
            return Current.completedRepairTutorialIds.Contains(stationId);
        }

        internal static bool CompleteRepairTutorial(string stationId)
        {
            if (string.IsNullOrWhiteSpace(stationId))
                throw new ArgumentException("A repair tutorial station must have an ID.", nameof(stationId));
            Initialize();
            return RecordId(Current.completedRepairTutorialIds, stationId);
        }

        internal static bool HasReprogrammedGoalModule => Current?.reprogrammedGoalModule == true;
        internal static bool HasCompletedOpeningWildlifeTutorial => Current?.completedOpeningWildlifeTutorial == true;
        internal static bool HasCompletedOpeningExpansionTutorial => Current?.completedOpeningExpansionTutorial == true;

        internal static void CompleteOpeningExpansionTutorial()
        {
            if (HasCompletedOpeningExpansionTutorial) return;
            Current.completedOpeningExpansionTutorial = true;
            Changed?.Invoke();
        }


        internal static void CompleteOpeningWildlifeTutorial()
        {
            Initialize();
            if (HasCompletedOpeningWildlifeTutorial) return;
            Current.completedOpeningWildlifeTutorial = true;
            Changed?.Invoke();
        }

        internal static IReadOnlyList<string> NotebookEntries =>
            Current is { } save ? save.notebookEntries : Array.Empty<string>();

        internal static void CompleteGoalModuleReprogramming()
        {
            Initialize();
            if (HasReprogrammedGoalModule) return;
            Current.reprogrammedGoalModule = true;
            Changed?.Invoke();
        }

        internal static bool HasReadStationLog(string stationId, string recordId)
        {
            Initialize();
            return Current.readStationLogs.Contains((stationId, recordId));
        }

        internal static bool HasReadAnyStationLog(string stationId) =>
            Current.readStationLogs.Exists(log => log.stationId == stationId);

        internal static void AppendNotebookEntry(string entry) => RecordId(Current.notebookEntries, entry);

        internal static bool HasReadElynConversation => Current?.readElynConversation == true;

        internal static void MarkElynConversationRead()
        {
            Initialize();
            if (HasReadElynConversation) return;
            Current.readElynConversation = true;
        }

        internal static bool MarkStationLogRead(string stationId, string recordId)
        {
            Initialize();
            return RecordId(Current.readStationLogs, (stationId, recordId));
        }

        internal static bool MarkUnknownSignalReceived(string signalId)
        {
            Initialize();
            return RecordId(Current.receivedStationSignalIds, signalId);
        }

        internal static bool HasViewedStationCommunications(string stationId)
        {
            Initialize();
            return Current.viewedStationCommunicationsIds.Contains(stationId);
        }

        internal static bool MarkStationCommunicationsViewed(string stationId)
        {
            if (string.IsNullOrWhiteSpace(stationId))
                throw new ArgumentException("A communications station must have an ID to record a visit.", nameof(stationId));
            Initialize();
            return RecordId(Current.viewedStationCommunicationsIds, stationId);
        }

        internal static bool HasPlayedFirstTowerRavenFlyover
        {
            get
            {
                Initialize();
                return Current.playedFirstTowerRavenFlyover;
            }
        }

        internal static bool TryMarkFirstTowerRavenFlyoverPlayed()
        {
            if (HasPlayedFirstTowerRavenFlyover) return false;
            Current.playedFirstTowerRavenFlyover = true;
            Changed?.Invoke();
            return true;
        }

        private static bool RecordId<T>(List<T> ids, T id)
        {
            if (ids.Contains(id)) return false;
            ids.Add(id);
            Changed?.Invoke();
            return true;
        }

        public static bool StorePhoto(AnimalPhotoRecord photo)
        {
            Initialize();
            bool firstSpeciesPhoto = photo.species != AnimalSpecies.Unknown
                && (Current.Progress(photo.species)?.recognition ?? 0) < (int)CatalogUnlock.Species
                && !Current.photos.Exists(p => p.species == photo.species);
            if (!AddPhoto(Current, photo)) return false;
            Changed?.Invoke();
            return firstSpeciesPhoto;
        }

        internal static (AnimalPhotoRecord Photo, bool CameraTaken) GetObservationPost(string postId)
        {
            Initialize();
            Current.observationPosts.TryGetValue(postId, out var post);
            return post;
        }

        internal static void BufferObservationPostPhoto(string postId, AnimalPhotoRecord photo)
        {
            var post = GetObservationPost(postId);
            if (!post.CameraTaken && post.Photo == null) Current.observationPosts[postId] = (photo, false);
        }

        internal static bool HasScriptedObservationPostCapture(string postId)
        {
            Initialize();
            return Current.observationPosts.ContainsKey(postId);
        }

        internal static (bool Captured, bool Opened, bool Downloaded, bool CameraTaken) GetScriptedObservationPostProgress(string postId)
        {
            Initialize();
            bool captured = Current.observationPosts.TryGetValue(postId, out var post);
            // Scripted posts keep their entry when the photo leaves the device.
            bool downloaded = captured && post.Photo == null;
            bool opened = Current.visitedObservationPostIds.Contains(postId) || downloaded || post.CameraTaken;
            return (captured, opened, downloaded, post.CameraTaken);
        }

        internal static void MarkScriptedObservationPostOpened(string postId) => RecordId(Current.visitedObservationPostIds, postId);

        internal static bool DownloadObservationPostPhoto(string postId, bool retainCapture = false)
        {
            var post = GetObservationPost(postId);
            if (post.Photo == null) return false;
            if (post.CameraTaken || retainCapture) Current.observationPosts[postId] = (null, post.CameraTaken);
            else Current.observationPosts.Remove(postId);
            if (!AddPhoto(Current, post.Photo)) return false;
            Changed?.Invoke();
            return true;
        }

        internal static bool TakeObservationPostCamera(string postId, InventoryStore cargo, InventoryItem camera)
        {
            var post = GetObservationPost(postId);
            // The camera occupies a single Cargo slot. Commit the removal before inventory listeners fire.
            if (post.CameraTaken || Array.IndexOf(cargo.Items, null) < 0) return false;
            Current.observationPosts[postId] = (post.Photo, true);
            cargo.Add(camera, 1);
            Changed?.Invoke();
            return true;
        }

        private static bool AddPhoto(GameSave save, AnimalPhotoRecord photo)
        {
            if (save.photos.Exists(p => p.id == photo.id)) return false;
            save.photos.Add(photo);
            CreditCapture(save, photo);
            return true;
        }

        private static void CreditCapture(GameSave save, AnimalPhotoRecord photo)
        {
            if (photo.species == AnimalSpecies.Unknown) return;
            var progress = save.Progress(photo.species);
            if (progress == null) { progress = new SpeciesProgress { species = photo.species }; save.speciesProgress.Add(progress); }
            progress.recognition += Math.Max(1, photo.recognitionValue);
        }

        public static void DeletePhoto(string photoId)
        {
            Initialize();
            int index = Current.photos.FindIndex(photo => photo.id == photoId);
            if (index < 0) throw new InvalidOperationException($"Photo does not exist: {photoId}");
            var messages = Current.conversations.SelectMany(c => c.messages).Where(m => m.kind == MessageKind.Photos);
            foreach (var message in messages)
                message.photoIndices = message.photoIndices.Where(i => i != index).Select(i => i > index ? i - 1 : i).ToArray();
            Current.photos.RemoveAt(index);
            Changed?.Invoke();
        }

        internal static bool HasPendingIncomingMessage(ContactDefinition contact)
        {
            var options = contact.options;
            if (options == null || options.NodeCount == 0) return false;
            Initialize();
            var conversation = Current.conversations.Find(c => c.contact == contact.contact);
            int current = options.GetCurrentNodeId(conversation, out DateTime previousSendTime);
            var edge = GetReadyIncomingEdge(options, current, CurrentGameTime - previousSendTime);
            return edge != null && !CurrentIncomingTurn(options, conversation).Contains(edge.ChildId);
        }

        internal static IEnumerable<int> GetAvailableReplyNodeIds(ContactDefinition contact, DateTime time)
        {
            var options = contact.options;
            if (options == null) return Array.Empty<int>();
            var conversation = Current.conversations.Find(c => c.contact == contact.contact);
            int current = options.GetCurrentNodeId(conversation, out DateTime previousSendTime);
            return options.GetReplyNodeIds(current, time - previousSendTime);
        }

        internal static bool OpenConversation(ContactDefinition contact, DateTime time, out bool firstVisit)
        {
            Initialize();
            firstVisit = !Current.HasOpenedConversation(contact.contact);
            if (AdvanceConversation(contact, time)) return true;
            // An empty thread records opening a channel whose only messages are authored history.
            if (firstVisit) AppendMessages(contact.contact, Array.Empty<ChatMessage>());
            return false;
        }

        public static bool AdvanceConversation(ContactDefinition contact, DateTime time, int replyId = 0)
        {
            Initialize();
            var options = contact.options;
            if (options == null) return false;
            var conversation = Current.conversations.Find(c => c.contact == contact.contact);
            int currentId = options.GetCurrentNodeId(conversation, out DateTime previousSendTime);
            var sentAt = new DateTime(time.Ticks - time.Ticks % TimeSpan.TicksPerSecond);
            var pending = new List<ChatMessage>();
            var visited = new HashSet<int>();

            if (replyId != 0)
            {
                if (!options.GetReplyNodeIds(currentId, time - previousSendTime).Contains(replyId)) return false;
                currentId = replyId;
                while (options.GetNode(currentId).IsArchiveGap)
                {
                    visited.Add(currentId);
                    AddText(currentId);
                    currentId = options.GetNode(currentId).OutgoingEdges[0].ChildId;
                }
                AddText(currentId);
            }
            var edge = GetReadyIncomingEdge(options, currentId, time - previousSendTime);
            if (replyId == 0)
            {
                if (edge == null) return false;
                visited.UnionWith(CurrentIncomingTurn(options, conversation));
            }
            visited.Add(currentId);
            while (edge != null && visited.Add(edge.ChildId))
            {
                currentId = edge.ChildId;
                AddText(currentId);
                edge = GetReadyIncomingEdge(options, currentId, time - previousSendTime);
            }

            if (pending.Count == 0) return false;
            AppendMessages(contact.contact, pending);
            Changed?.Invoke();
            return true;

            void AddText(int id)
            {
                pending.Add(new ChatMessage { kind = MessageKind.Text, nodeId = id, sentAt = sentAt });
                if (!options.GetNode(id).IsArchiveGap) previousSendTime = time;
            }
        }

        private static ContactEdge GetReadyIncomingEdge(ContactOptions options, int current, TimeSpan elapsed)
        {
            var edge = options.FirstIncomingEdge(current);
            return edge != null && edge.ChildId != current && edge.ConditionsMet(elapsed) ? edge : null;
        }

        private static IEnumerable<int> CurrentIncomingTurn(ContactOptions options, ContactConversation conversation)
        {
            if (conversation == null) yield break;
            // Read awareness and delivery both stop an NPC-only cycle from replaying on reopen.
            for (int i = conversation.messages.Count - 1; i >= 0; i--)
            {
                var message = conversation.messages[i];
                if (message.kind != MessageKind.Text || !options.ContainsNode(message.nodeId)) continue;
                var node = options.GetNode(message.nodeId);
                if (!node.IsArchiveGap && node.Sender == Sender.Player) yield break;
                yield return message.nodeId;
            }
            yield return options.GetCurrentNodeId(null);
        }

        public static void SharePhotos(ContactId contact, int[] indices, DateTime time)
        {
            Initialize();
            if (indices.Length == 0) return;
            if (indices.Distinct().Count() != indices.Length) throw new ArgumentException("Duplicate photo selection.");
            foreach (int index in indices)
                if (index < 0 || index >= Current.photos.Count || Current.photos[index].sent)
                    throw new InvalidOperationException("Only unsent photos can be shared.");
            foreach (int index in indices)
            {
                var photo = Current.photos[index]; photo.sent = true;
                var progress = Current.Progress(photo.species);
                if (progress == null) { progress = new SpeciesProgress { species = photo.species }; Current.speciesProgress.Add(progress); }
                progress.sentPhotos++;
            }
            var message = new ChatMessage { fromPlayer = true, kind = MessageKind.Photos, photoIndices = (int[])indices.Clone() };
            SetPhotoSentAt(message, time);
            AppendMessages(contact, new[] { message });
            Changed?.Invoke();
        }

        private static void SetPhotoSentAt(ChatMessage message, DateTime time)
        {
            message.sentAt = new DateTime(time.Ticks - time.Ticks % TimeSpan.TicksPerSecond);
            message.hour = time.Hour;
            message.minute = time.Minute;
            message.second = time.Second;
        }

        private static void AppendMessages(ContactId contact, IReadOnlyList<ChatMessage> messages)
        {
            var conversation = Current.conversations.Find(c => c.contact == contact);
            if (conversation == null)
            {
                conversation = new ContactConversation { contact = contact };
                Current.conversations.Add(conversation);
            }
            conversation.messages.AddRange(messages);
        }
        private static void WriteString(BinaryWriter writer, string value)
        {
            writer.Write(value != null);
            if (value != null) writer.Write(value);
        }

        private static string ReadString(BinaryReader reader) => reader.ReadBoolean() ? reader.ReadString() : null;

        private static void WriteObservationPostPhoto(BinaryWriter writer, AnimalPhotoRecord photo)
        {
            writer.Write(photo.id);
            writer.Write(photo.sourceId);
            writer.Write((int)photo.species);
            writer.Write(photo.capturedTicks);
            Vector2 location = photo.CapturePoint;
            writer.Write(location.x); writer.Write(location.y);
            writer.Write(photo.hasCoordinates);
            writer.Write(photo.crop.x); writer.Write(photo.crop.y);
            writer.Write(photo.crop.width); writer.Write(photo.crop.height);
            writer.Write(photo.saturation);
            writer.Write(photo.sent);
        }

        private static AnimalPhotoRecord ReadObservationPostPhoto(BinaryReader reader) => AnimalPhotoRecord.ObservationPost(
            reader.ReadString(), reader.ReadString(), (AnimalSpecies)reader.ReadInt32(), reader.ReadInt64(),
            new Vector2(reader.ReadSingle(), reader.ReadSingle()), reader.ReadBoolean(),
            new Rect(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            reader.ReadSingle(), reader.ReadBoolean());

        private static void WritePhoto(BinaryWriter writer, AnimalPhotoRecord value)
        {
            WriteString(writer, value.id);
            WriteString(writer, value.sourceId);
            WriteString(writer, value.displayName);
            WriteString(writer, value.scientificName);
            WriteString(writer, value.regionName);
            writer.Write((int)value.species);
            writer.Write(value.capturedTicks);
            writer.Write(value.mapPosition.x); writer.Write(value.mapPosition.y);
            writer.Write(value.playerPosition.x); writer.Write(value.playerPosition.y); writer.Write(value.playerPosition.z);
            writer.Write(value.altitude);
            writer.Write(value.latitude);
            writer.Write(value.longitude);
            writer.Write(value.hasHeight);
            writer.Write(value.hasCoordinates);
            writer.Write(value.sent);
            WriteString(writer, value.cameraId);
            WriteString(writer, value.cameraName);
            WriteString(writer, value.renderSetId);
            WriteString(writer, value.shaderName);
            writer.Write(value.renderVersion);
            writer.Write(value.seed);
            writer.Write(value.recognitionValue);
            writer.Write(value.crop.x); writer.Write(value.crop.y); writer.Write(value.crop.width); writer.Write(value.crop.height);
            writer.Write(value.saturation);
            writer.Write(value.basicSaturation);
            writer.Write((int)value.effect);
            WriteFilm(writer, value.instantFilm);
            WriteDamage(writer, value.damagedPrime);
        }

        private static AnimalPhotoRecord ReadPhoto(BinaryReader reader) => new AnimalPhotoRecord
        {
            id = ReadString(reader),
            sourceId = ReadString(reader),
            displayName = ReadString(reader),
            scientificName = ReadString(reader),
            regionName = ReadString(reader),
            species = (AnimalSpecies)reader.ReadInt32(),
            capturedTicks = reader.ReadInt64(),
            mapPosition = new Vector2(reader.ReadSingle(), reader.ReadSingle()),
            playerPosition = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            altitude = reader.ReadSingle(),
            latitude = reader.ReadSingle(),
            longitude = reader.ReadSingle(),
            hasHeight = reader.ReadBoolean(),
            hasCoordinates = reader.ReadBoolean(),
            sent = reader.ReadBoolean(),
            cameraId = ReadString(reader),
            cameraName = ReadString(reader),
            renderSetId = ReadString(reader),
            shaderName = ReadString(reader),
            renderVersion = reader.ReadInt32(),
            seed = reader.ReadInt32(),
            recognitionValue = reader.ReadInt32(),
            crop = new Rect(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            saturation = reader.ReadSingle(),
            basicSaturation = reader.ReadSingle(),
            effect = (SavedPhotoEffect)reader.ReadInt32(),
            instantFilm = ReadFilm(reader),
            damagedPrime = ReadDamage(reader),
        };

        private static void WriteFilm(BinaryWriter writer, InstantFilmSettings value)
        {
            writer.Write(value.strength);
            writer.Write(value.toneEnabled);
            writer.Write(value.exposureEV);
            writer.Write(value.toneStrength);
            writer.Write(value.contrast);
            writer.Write(value.midtoneLift);
            writer.Write(value.blackLift);
            writer.Write(value.highlightCompression);
            writer.Write(value.colorEnabled);
            writer.Write(value.saturation);
            writer.Write(value.highlightWarmth);
            writer.Write(value.shadowCoolness);
            writer.Write(value.colorProtection);
            writer.Write(value.grainEnabled);
            writer.Write(value.grainAmount);
            writer.Write(value.grainSize);
            writer.Write(value.grainChroma);
            writer.Write(value.vignetteEnabled);
            writer.Write(value.vignetteEV);
            writer.Write(value.softnessEnabled);
            writer.Write(value.softness);
        }

        private static InstantFilmSettings ReadFilm(BinaryReader reader) => new InstantFilmSettings
        {
            strength = reader.ReadSingle(),
            toneEnabled = reader.ReadBoolean(),
            exposureEV = reader.ReadSingle(),
            toneStrength = reader.ReadSingle(),
            contrast = reader.ReadSingle(),
            midtoneLift = reader.ReadSingle(),
            blackLift = reader.ReadSingle(),
            highlightCompression = reader.ReadSingle(),
            colorEnabled = reader.ReadBoolean(),
            saturation = reader.ReadSingle(),
            highlightWarmth = reader.ReadSingle(),
            shadowCoolness = reader.ReadSingle(),
            colorProtection = reader.ReadSingle(),
            grainEnabled = reader.ReadBoolean(),
            grainAmount = reader.ReadSingle(),
            grainSize = reader.ReadSingle(),
            grainChroma = reader.ReadSingle(),
            vignetteEnabled = reader.ReadBoolean(),
            vignetteEV = reader.ReadSingle(),
            softnessEnabled = reader.ReadBoolean(),
            softness = reader.ReadSingle(),
        };

        private static void WriteDamage(BinaryWriter writer, DamagedPrimeSettings value)
        {
            writer.Write(value.blurRadius);
            writer.Write(value.grainAmount);
            writer.Write(value.grainSize);
            writer.Write(value.exposureEV);
            writer.Write(value.contrast);
            writer.Write(value.blackLift);
            writer.Write(value.vignetteEV);
        }

        private static DamagedPrimeSettings ReadDamage(BinaryReader reader) => new DamagedPrimeSettings
        {
            blurRadius = reader.ReadSingle(),
            grainAmount = reader.ReadSingle(),
            grainSize = reader.ReadSingle(),
            exposureEV = reader.ReadSingle(),
            contrast = reader.ReadSingle(),
            blackLift = reader.ReadSingle(),
            vignetteEV = reader.ReadSingle(),
        };
    }
}
