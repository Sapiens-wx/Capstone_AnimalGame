using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AnimalGame.Animals;
using AnimalGame.Animals.Communication;
using AnimalGame.Animals.UI;
using AnimalGame.MainUI.Inventory;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace AnimalGame.Editor
{
    public static class AnimalArchiveChecks
    {
        private static int checks;
        private static void Require(bool condition, string message)
        { checks++; if (!condition) throw new InvalidOperationException(message); }

        [MenuItem("Animal Game/Validation/Run Animal Archive Checks")]
        public static void Run()
        {
            checks = 0; AnimalArchiveAssets.Initialize();
            CheckSaveSlots();
            var assets = AnimalArchiveAssets.Active;
            Require(assets.Photos.Count == assets.Info.Count, "Every photo species has an info entry.");
            Require(Enum.GetValues(typeof(AnimalSpecies)).Cast<AnimalSpecies>().All(species =>
                species == AnimalSpecies.Unknown || assets.SpeciesConfigs.ContainsKey(species)),
                "All current species configurations are indexed.");
            Require(assets.images.Count > 0, "Source image manifest is populated.");
            foreach (var source in assets.images)
                Require(ReferenceEquals(assets.Source(assets.SourceId(source.image)), source.image), "Source identity round trip.");
            string folder = Path.Combine(Application.dataPath, "output/validation/animal-archive");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(Path.GetTempPath(), "archive-roundtrip-" + Guid.NewGuid().ToString("N") + ".bin");
            var data = new GameSave();
            SaveSystem.WriteTo(path, data);
            try
            {
                Require(File.Exists(path) && data.photos.Count == 0 && data.speciesProgress.Count == 0,
                    "Explicitly writing a new game creates an empty binary save.");
                Require(data.gameTime == new DateTime(3164, 8, 4), "A new game starts at midnight on August 4, 3164.");
                var newGameReloaded = SaveSystem.ReadSave(path);
                Require(!ReferenceEquals(data, newGameReloaded), "Binary load creates independent save data.");
                Require(!newGameReloaded.completedOpeningWildlifeTutorial, "A new game starts before the wildlife tutorial.");
                Require(!newGameReloaded.completedOpeningExpansionTutorial, "The expansion tutorial starts incomplete.");
                Require(data.equippedLegs == RobotLegType.Tracks && newGameReloaded.equippedLegs == RobotLegType.Tracks
                    && data.equippedExpansionModule == RobotExpansionModule.Drone
                    && newGameReloaded.equippedExpansionModule == RobotExpansionModule.Drone,
                    "A new game starts with tracks and the drone and keeps them after reload.");
                var source = assets.Photos[AnimalSpecies.AmericanBison].States[0].Photos[0].Image;
                var snapshots = new PhotoRenderSnapshot[] {
                    new BasicPhotoRenderSnapshot("basic", 2, 42, .7f),
                    new BasicPhotoRenderSnapshot("basic-mono", 2, 43, 0f),
                    new InstantFilmPhotoRenderSnapshot("film", 3, 83, InstantFilmSettings.Default),
                    new DamagedPrimePhotoRenderSnapshot("damaged", 4, 123, DamagedPrimeSettings.Default) };
                var capturedPhotos = new AnimalPhotoRecord[snapshots.Length];
                for (int i = 0; i < snapshots.Length; i++)
                {
                    var photo = new AnimalPhoto(source, new Rect(.2f, .1f, .5f, .5f), .8f,
                        new PhotoCaptureSettings("camera", "Test camera", snapshots[i]));
                    var record = AnimalPhotoRecord.Capture(Snapshot(photo, new DateTime(2660, 11, 1, 9, i, 0)));
                    capturedPhotos[i] = record;
                    Require(record.recognitionValue == 5, "Each render set awards five recognition points.");
                    Require(!record.sent, "Saving alone does not send a photo.");
                }
                data.speciesProgress.Add(new SpeciesProgress { species = AnimalSpecies.AmericanBison, sentPhotos = 1, recognition = 30 });
                data.gameTime = new DateTime(2660, 11, 1, 9, 30, 42).AddTicks(123);
                var conversation = new ContactConversation { contact = ContactId.CrewLounge };
                conversation.messages.Add(new ChatMessage { kind = MessageKind.Text, nodeId = 3, sentAt = new DateTime(2660, 11, 1, 9, 25, 0) });
                data.conversations.Add(conversation);
                data.syncedStationIds.Add("WX-04");
                data.discoveredRuinIds.AddRange(new[] { "WX-04", "WX-05" });
                data.completedRepairTutorialIds.Add("WX-04");
                data.playedFirstTowerRavenFlyover = true;
                data.equippedLegs = RobotLegType.Spider;
                data.equippedBackModule = RobotBackModule.RecoveryWinch;
                data.equippedExpansionModule = RobotExpansionModule.None;
                // The legacy fixtures share one regular photo before the typed photo format.
                data.photos.Add(capturedPhotos[0]);
                const int laterFieldsSize = 8 * sizeof(int) + 9 * sizeof(bool) + 3 * sizeof(byte);
                SaveSystem.WriteTo(path, data);
                byte[] legacyBroadcast = ReadLegacyPhotoFixture(path, 10, laterFieldsSize + sizeof(int));
                data.viewedStationCommunicationsIds.Add("WX-04");
                SaveSystem.WriteTo(path, data);
                byte[] legacyReadFlags = ReadLegacyPhotoFixture(path, 13, laterFieldsSize);
                data.readStationLogs.Add(("WX-04", "001"));
                data.playedOfficialMapOpening = true;
                data.completedOfficialMapTutorial = true;
                SaveSystem.WriteTo(path, data);
                byte[] withoutSignalReception = ReadLegacyPhotoFixture(path, 26, 4 * sizeof(int) + 3 * sizeof(bool));
                data.photos.AddRange(capturedPhotos.Skip(1));
                data.receivedStationSignalIds.Add("WX-05");
                data.completedOpeningWildlifeTutorial = true;
                data.completedOpeningExpansionTutorial = true;
                SaveSystem.WriteTo(path, data);
                var loaded = SaveSystem.ReadSave(path);
                Require(loaded.equippedLegs == RobotLegType.Spider && loaded.equippedBackModule == RobotBackModule.RecoveryWinch
                    && loaded.equippedExpansionModule == RobotExpansionModule.None,
                    "Disk load preserves spider legs, the recovery winch and an explicitly empty expansion.");
                Require(loaded.photos.Count == snapshots.Length && loaded.Progress(AnimalSpecies.AmericanBison).Tier == 2, "Disk load restores photos and progress.");
                Require(loaded.gameTime == data.gameTime, "Disk load restores the exact game time.");
                Require(loaded.syncedStationIds.SequenceEqual(new[] { "WX-04" }), "Disk load restores the synced station ID.");
                Require(loaded.discoveredRuinIds.SequenceEqual(data.discoveredRuinIds),
                    "First discoveries survive disk reload.");
                Require(loaded.completedRepairTutorialIds.SequenceEqual(new[] { "WX-04" }),
                    "Repair teaching completion survives disk reload.");
                Require(loaded.playedFirstTowerRavenFlyover, "The first tower raven flyover stays played on reload.");
                Require(loaded.playedOfficialMapOpening && loaded.completedOfficialMapTutorial,
                    "The completed animation and tutorial stay skipped on reload.");
                Require(loaded.completedOpeningWildlifeTutorial, "Wildlife tutorial completion stays recorded after reload.");
                Require(loaded.completedOpeningExpansionTutorial, "The first drone launch stays recorded after reload.");
                Require(loaded.viewedStationCommunicationsIds.SequenceEqual(new[] { "WX-04" }),
                    "Only the visited station stops broadcasting after reload.");
                Require(loaded.receivedStationSignalIds.SequenceEqual(new[] { "WX-05" }),
                    "First signal reception survives reload without marking the tower visited.");
                Require(loaded.readStationLogs.SequenceEqual(new[] { ("WX-04", "001") }),
                    "Read log flags retain both the station and record ID.");
                for (int i = 0; i < snapshots.Length; i++)
                {
                    var record = loaded.photos[i]; var original = data.photos[i];
                    Require(record.id == original.id && record.sourceId == original.sourceId, "Persistent photo and source identities.");
                    Require(record.capturedTicks == original.capturedTicks && record.altitude == 112 && record.playerPosition == new Vector3(4, 5, 6), "Frozen shutter telemetry.");
                    Require(record.crop == original.crop && record.seed == original.seed && record.shaderName == original.shaderName, "Render metadata survives disk round trip.");
                    Require(record.instantFilm.Equals(original.instantFilm) && record.damagedPrime.Equals(original.damagedPrime),
                        "Every film and damaged-camera parameter survives binary load.");
                    Require(record.mapPosition == original.mapPosition && record.latitude == original.latitude
                        && record.longitude == original.longitude && record.hasHeight == original.hasHeight
                        && record.hasCoordinates == original.hasCoordinates && record.sent == original.sent
                        && record.displayName == original.displayName && record.scientificName == original.scientificName
                        && record.regionName == original.regionName && record.cameraId == original.cameraId
                        && record.cameraName == original.cameraName && record.renderSetId == original.renderSetId
                        && record.renderVersion == original.renderVersion && record.recognitionValue == original.recognitionValue
                        && record.species == original.species && record.effect == original.effect
                        && record.saturation == original.saturation && record.basicSaturation == original.basicSaturation,
                        "Photo metadata and flags survive binary load.");
                    var a = original.RestorePhoto().Render(128); var b = record.RestorePhoto().Render(128);
                    try { Require(Pixels(a).SequenceEqual(Pixels(b)), "Saved render produces identical pixels after disk reload."); }
                    finally { AnimalPhotoProcessing.Release(a); AnimalPhotoProcessing.Release(b); }
                }
                byte[] binary = File.ReadAllBytes(path);
                Require(binary[0] != (byte)'{', "Save file contains binary data.");
                byte[] beforeExpansionTutorial = binary.Take(binary.Length - sizeof(bool)).ToArray();
                beforeExpansionTutorial[4] = 32;
                File.WriteAllBytes(path, beforeExpansionTutorial);
                var legacyWildlife = SaveSystem.ReadSave(path);
                Require(legacyWildlife.completedOpeningWildlifeTutorial && !legacyWildlife.completedOpeningExpansionTutorial,
                    "Version 32 preserves wildlife completion and introduces the first drone launch tutorial.");
                CheckLegacyMapAndEquipmentSaves(path);
                File.WriteAllBytes(path, withoutSignalReception);
                var beforeSignalReception = SaveSystem.ReadSave(path);
                Require(beforeSignalReception.receivedStationSignalIds.Count == 0
                    && beforeSignalReception.viewedStationCommunicationsIds.SequenceEqual(data.viewedStationCommunicationsIds)
                    && beforeSignalReception.equippedExpansionModule == data.equippedExpansionModule,
                    "Version 26 starts signal history empty and preserves existing station and equipment progress.");
                File.WriteAllBytes(path, legacyReadFlags);
                var migratedReadFlags = SaveSystem.ReadSave(path);
                Require(migratedReadFlags.equippedLegs == RobotLegType.Tracks
                    && migratedReadFlags.equippedExpansionModule == RobotExpansionModule.Drone
                    && migratedReadFlags.readStationLogs.Count == 0
                    && migratedReadFlags.syncedStationIds.SequenceEqual(data.syncedStationIds)
                    && migratedReadFlags.gameTime == data.gameTime && File.ReadAllBytes(path).SequenceEqual(legacyReadFlags),
                    "Version 13 loads with unread logs and existing progress without rewriting the saved file.");
                var previousCalendar = (byte[])legacyReadFlags.Clone();
                previousCalendar[4] = 11;
                File.WriteAllBytes(path, previousCalendar);
                var calendarUpdate = SaveSystem.ReadSave(path);
                var updatedTime = new DateTime(3164, 11, 1, 9, 30, 42).AddTicks(123);
                Require(calendarUpdate.gameTime == updatedTime
                    && calendarUpdate.photos[0].CapturedAt == new DateTime(3164, 11, 1, 9, 0, 0)
                    && calendarUpdate.conversations[0].messages[0].sentAt == new DateTime(3164, 11, 1, 9, 25, 0)
                    && calendarUpdate.viewedStationCommunicationsIds.SequenceEqual(data.viewedStationCommunicationsIds)
                    && SaveSystem.ReadSave(path).gameTime == updatedTime,
                    "Version 11 advances the story calendar once while preserving save progress and timestamp precision.");
                File.WriteAllBytes(path, legacyBroadcast);
                var beforeCommunications = SaveSystem.ReadSave(path);
                Require(beforeCommunications.playedFirstTowerRavenFlyover
                    && beforeCommunications.viewedStationCommunicationsIds.SequenceEqual(new[] { "WX-04" }),
                    "Version 10 treats the completed flyover as a visit to WX-04 only.");
                var legacyClock = legacyBroadcast.Take(legacyBroadcast.Length - sizeof(byte)).ToArray();
                legacyClock[4] = 9;
                File.WriteAllBytes(path, legacyClock);
                var beforeFlyover = SaveSystem.ReadSave(path);
                Require(!beforeFlyover.playedFirstTowerRavenFlyover && beforeFlyover.gameTime == updatedTime
                    && beforeFlyover.syncedStationIds.SequenceEqual(data.syncedStationIds)
                    && beforeFlyover.viewedStationCommunicationsIds.Count == 0,
                    "Version 9 keeps existing progress and leaves the first tower flyover unplayed.");
                legacyClock[4] = 8;
                File.WriteAllBytes(path, legacyClock);
                var migrated = SaveSystem.ReadSave(path);
                Require(migrated.gameTime == updatedTime
                    && migrated.syncedStationIds.SequenceEqual(data.syncedStationIds)
                    && SaveSystem.ReadSave(path).gameTime == migrated.gameTime,
                    "A saved story clock retains its day and time of day when the year changes.");
                File.WriteAllBytes(path, new byte[] { 0, 0, 0, 0 });
                RequireInvalidSave(path, "Invalid binary signature is rejected.");
                var unsupported = (byte[])binary.Clone(); unsupported[4] = 99;
                File.WriteAllBytes(path, unsupported);
                RequireInvalidSave(path, "Unsupported binary version is rejected.");
                File.WriteAllBytes(path, binary.Take(binary.Length - 1).ToArray());
                RequireInvalidSave(path, "Truncated binary save is rejected.");
                using (var writer = new BinaryWriter(File.Create(path)))
                {
                    writer.Write(0x41475356);
                    writer.Write(7);
                    writer.Write(0); // photos
                    writer.Write(0); // species progress
                    writer.Write(0); // conversations
                    writer.Write(new DateTime(2026, 11, 1).Add(data.gameTime.TimeOfDay).Ticks);
                    writer.Write(1); writer.Write("WX-04"); // synced stations
                    writer.Write(1); writer.Write("old-powered-station");
                    writer.Write(1); writer.Write("discovered-ruin");
                }
                var stationSave = SaveSystem.ReadSave(path);
                Require(stationSave.gameTime == GameSave.InitialGameTime + data.gameTime.TimeOfDay
                    && stationSave.syncedStationIds.SequenceEqual(new[] { "WX-04" })
                    && stationSave.discoveredRuinIds.SequenceEqual(new[] { "discovered-ruin" })
                    && stationSave.completedRepairTutorialIds.Count == 0,
                    "Legacy power IDs are skipped, and clock time and station progress are preserved.");
                using (var writer = new BinaryWriter(File.Create(path)))
                {
                    writer.Write(0x41475356);
                    writer.Write(3);
                    writer.Write(0); // photos
                    writer.Write(1); // species progress
                    writer.Write((int)AnimalSpecies.AmericanBison);
                    writer.Write(30);
                    writer.Write(1);
                    writer.Write(0); // conversations
                }
                var recovered = SaveSystem.ReadSave(path);
                Require(recovered.gameTime == GameSave.InitialGameTime
                    && recovered.Progress(AnimalSpecies.AmericanBison).recognition == 30 && recovered.syncedStationIds.Count == 0
                    && recovered.discoveredRuinIds.Count == 0,
                    "A save without a game clock starts at the default without awarding recognition again.");
                var progress = loaded.speciesProgress[0];
                foreach (var pair in new[] { (0, 0), (1, 1), (29, 1), (30, 2), (99, 2), (100, 3) })
                { progress.recognition = pair.Item1; Require(progress.Tier == pair.Item2, "Recognition tier boundary."); }
                progress.sentPhotos = 0; Require(progress.Tier == 3, "Capture recognition unlocks without uploading.");

                var records = new List<AnimalPhotoRecord>();
                for (int i = 0; i < 10; i++) records.Add(new AnimalPhotoRecord { id = i.ToString(), species = AnimalSpecies.AmericanBison, capturedTicks = 100 + i });
                var collection = new PhotoCollection(); collection.Bind(records, AnimalSpecies.AmericanBison);
                Require(collection.Current.id == "9", "Default newest-first sort.");
                collection.Move(0, 1, false); Require(collection.SortFocused, "Up from first row selects sorting.");
                collection.ToggleSort(); Require(collection.Photos[0].id == "0" && collection.SortFocused, "Sort toggles with retained focus.");
                collection.Move(0, -1, false); Require(!collection.SortFocused && collection.Selected == 0, "Down from sort returns to first row.");
                collection.Move(0, -1, false); collection.Move(0, -1, false);
                Require(collection.Selected == 6 && collection.TopRow == 1, "Second row scrolls exactly one row.");
                collection.Move(0, -1, false); collection.Move(0, -1, false);
                Require(collection.Selected == 9 && collection.TopRow == 2, "No movement below final row.");
                collection.Bind(records, AnimalSpecies.Wolf); collection.Move(1, 0, false);
                Require(collection.Current == null, "Empty collection remains valid.");
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Resources/UI/AnimalCatalog/AnimalArchiveUI.prefab");
                Require(prefab.GetComponent<AnimalArchiveUI>().compositeShader != null, "Perspective shader is build-referenced.");
                var tree = prefab.GetComponent<UIDocument>().visualTreeAsset.CloneTree();
                foreach (string name in new[] { "photos-page", "photo-index", "photo-tiles", "photo-image", "catalog-page", "species-page", "catalog-details", "recognition", "back" })
                    Require(tree.Q(name) != null, "UXML binding: " + name);
                CheckCatalogUnlocks(tree);
                CheckFerretPhotos(path, assets);
                File.WriteAllText(Path.Combine(folder, "checks.txt"), $"PASS: {checks} archive assertions.\nRender pixels matched for Basic, InstantFilm and DamagedPrime after disk reload.\n");
                Debug.Log($"ANIMAL ARCHIVE CHECKS PASSED: {checks} assertions.");
            }
            finally { File.Delete(path); }
        }

        private static void CheckFerretPhotos(string path, AnimalArchiveAssets assets)
        {
            const AnimalSpecies ferret = AnimalSpecies.BlackFootedFerret;
            const string postId = "wx04-ferret-tutorial";
            Require(assets.animalInfo.TryChoosePhoto(ferret, AnimalPhotoEnvironment.Ground, out var fieldPhoto),
                "A live black-footed ferret has a usable field photo.");
            string sourceId = assets.SourceId(fieldPhoto.Source);
            var save = new GameSave();
            save.photos.Add(LegacyPhoto("ferret-album", sent: true));
            ObservationPosts(save).Add(postId, (LegacyPhoto("ferret-buffer", sent: false), true));
            save.speciesProgress.Add(new SpeciesProgress { species = AnimalSpecies.Unknown, sentPhotos = 1 });
            SaveSystem.WriteTo(path, save);

            var migrated = SaveSystem.ReadSave(path);
            var albumPhoto = migrated.photos.Single();
            Require(albumPhoto.species == ferret && albumPhoto.displayName == assets.Photos[ferret].DisplayName
                && albumPhoto.scientificName == assets.Photos[ferret].ScientificName
                && albumPhoto.RestorePhoto().Source == fieldPhoto.Source,
                "An old ferret photo acquires the catalog identity and keeps its original image.");
            var pending = ObservationPosts(migrated)[postId];
            Require(pending.Photo.species == ferret && pending.CameraTaken,
                "An undownloaded ferret photo is identified and the post keeps its camera pickup state.");
            Require(albumPhoto.crop == pending.Photo.crop && albumPhoto.crop.width < 1f && albumPhoto.crop.height < 1f
                && Mathf.Approximately(albumPhoto.crop.width * fieldPhoto.Source.width, albumPhoto.crop.height * fieldPhoto.Source.height),
                "The downloaded and buffered tutorial photos migrate to the same focused square crop.");
            Require(migrated.Progress(ferret).recognition == 5 && migrated.Progress(ferret).sentPhotos == 1
                && migrated.Progress(AnimalSpecies.Unknown).sentPhotos == 0,
                "Only the downloaded photo grants recognition and its sent count moves to the correct species.");

            SaveSystem.WriteTo(path, migrated);
            var reloaded = SaveSystem.ReadSave(path);
            Require(reloaded.Progress(ferret).recognition == 5 && reloaded.Progress(ferret).sentPhotos == 1,
                "Reloading a migrated photo does not apply recognition or sent counts twice.");
            Require(reloaded.photos.Single().crop == albumPhoto.crop && ObservationPosts(reloaded)[postId].Photo.crop == albumPhoto.crop,
                "The focused crop survives reload without being reapplied.");

            AnimalPhotoRecord LegacyPhoto(string id, bool sent) => new()
            {
                id = id, sourceId = sourceId, species = AnimalSpecies.Unknown, sent = sent,
                cameraId = "wildlife-observation-post", capturedTicks = GameSave.InitialGameTime.Ticks,
                mapPosition = Vector2.one, crop = new Rect(0, 0, 1, 1), saturation = 1f
            };

            static Dictionary<string, (AnimalPhotoRecord Photo, bool CameraTaken)> ObservationPosts(GameSave game) =>
                (Dictionary<string, (AnimalPhotoRecord, bool)>)typeof(GameSave)
                    .GetField("observationPosts", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(game);
        }

        private static void CheckCatalogUnlocks(VisualElement tree)
        {
            const AnimalSpecies species = AnimalSpecies.AmericanBison;
            var catalog = new CatalogView(tree);
            var bar = tree.Q<CatalogRecognitionElement>("recognition");
            catalog.Render(species, 1);
            bar.Animate(0, 1);
            Require(tree.Q<Label>("catalog-name").text == "More Photos Required"
                && tree.Q("physical-ruler").style.visibility.value == Visibility.Hidden,
                "Name and illustration are locked at 0%.");
            bar.Tick(1f);
            Require(tree.Q<Label>("catalog-name").text == AnimalArchiveAssets.Active.Photos[species].DisplayName
                && tree.Q("physical-ruler").style.visibility.value == Visibility.Visible,
                "The identification animation reveals the name and illustration at 1%.");

            foreach (var (field, threshold) in new[]
            {
                ("classification", 10), ("habitat", 15), ("conservation", 20), ("lifespan", 25),
                ("distribution", 30), ("social", 40), ("diet", 50), ("activity", 60), ("description", 80)
            })
            {
                catalog.Render(species, threshold - 1);
                var section = tree.Q(field + "-section");
                Require(Mathf.Approximately(section.style.opacity.value, .4f), field + " is locked below its threshold.");
                catalog.Render(species, threshold);
                Require(Mathf.Approximately(section.style.opacity.value, 1f), field + " unlocks at its threshold.");
                bar.Animate(threshold - 1, threshold);
                Require(Mathf.Approximately(section.style.opacity.value, .4f), field + " stays locked before the animation reaches its threshold.");
                bar.Tick(1f);
                Require(Mathf.Approximately(section.style.opacity.value, 1f), field + " reveals during the recognition animation.");
            }
        }

        private static byte[] ReadLegacyPhotoFixture(string path, byte version, int tailSize)
        {
            const int photoTypeOffset = 3 * sizeof(int); // Signature, version and photo count.
            var bytes = File.ReadAllBytes(path).ToList();
            bytes.RemoveAt(photoTypeOffset);
            bytes.RemoveRange(bytes.Count - tailSize, tailSize);
            bytes[4] = version;
            return bytes.ToArray();
        }

        // The v18 common payload of an empty game, independent of the current writer.
        private static void WriteLegacySave(string path, int version, DateTime gameTime, Action<BinaryWriter> writeTail = null)
        {
            using var writer = new BinaryWriter(File.Create(path));
            writer.Write(0x41475356);
            writer.Write(version);
            writer.Write(0); writer.Write(0); writer.Write(0); // Photos, species, conversations.
            writer.Write(gameTime.Ticks);
            writer.Write(0); writer.Write(0); writer.Write(0); // Synced stations, retired power IDs, ruins.
            writer.Write(0); writer.Write(false); // Repair tutorials, raven flyover.
            writer.Write(0); writer.Write(0); // Viewed communications, read logs.
            writer.Write(false); writer.Write(0); writer.Write(false); // Goal, notebook, read Elyn.
            writeTail?.Invoke(writer);
        }

        private static void CheckLegacyMapAndEquipmentSaves(string path)
        {
            GameSave Read(int version, Action<BinaryWriter> tail = null)
            {
                WriteLegacySave(path, version, GameSave.InitialGameTime, tail);
                return SaveSystem.ReadSave(path);
            }

            var v18 = Read(18);
            Require(v18.playerLocations.Count == 0 && v18.equippedLegs == RobotLegType.Tracks
                && v18.equippedBackModule == RobotBackModule.None && v18.equippedExpansionModule == RobotExpansionModule.Drone,
                "v18 starts with default equipment and no location.");
            var legs = Read(19, w => w.Write((byte)RobotLegType.Spider));
            Require(legs.equippedLegs == RobotLegType.Spider && legs.equippedBackModule == RobotBackModule.None
                && legs.equippedExpansionModule == RobotExpansionModule.Drone && legs.playerLocations.Count == 0,
                "Equipment v19 restores the saved legs and defaults the expansion.");
            var winch = Read(20, w => { w.Write((byte)RobotLegType.Tracks); w.Write((byte)RobotBackModule.RecoveryWinch); });
            Require(winch.equippedLegs == RobotLegType.Tracks && winch.equippedBackModule == RobotBackModule.RecoveryWinch
                && !winch.playedOfficialMapOpening, "Equipment v20 restores both modules.");
            var positions = Read(19, w => { w.Write(1); w.Write("Map"); w.Write(7f); w.Write(2f); w.Write(3f); });
            Require(positions.playerLocations["Map"].Position == new Vector3(7f, 2f, 3f)
                && positions.playerLocations["Map"].Floor == SavedPlayerFloor.Exterior
                && positions.equippedLegs == RobotLegType.Tracks && !positions.playedOfficialMapOpening
                && !positions.completedOfficialMapTutorial, "Map v19 restores exterior positions with no completed opening.");
            var opening = Read(20, w => { w.Write(0); w.Write(true); });
            Require(opening.playedOfficialMapOpening && opening.completedOfficialMapTutorial
                && opening.equippedBackModule == RobotBackModule.None, "Map v20 migrates the combined opening flag.");
            var roof = Read(21, w => {
                w.Write(1); w.Write("Map"); w.Write(1f); w.Write(2f); w.Write(3f);
                w.Write((byte)SavedPlayerFloor.Roof); w.Write("WX-04"); w.Write(true); w.Write(false);
            });
            Require(roof.playerLocations["Map"].Floor == SavedPlayerFloor.Roof && roof.playerLocations["Map"].StationId == "WX-04"
                && roof.playedOfficialMapOpening && !roof.completedOfficialMapTutorial
                && roof.equippedLegs == RobotLegType.Tracks, "Map v21 keeps the roof, station ID and separate tutorial flag.");

            static void WriteMapAndEquipment(BinaryWriter w)
            {
                w.Write(0); w.Write(true); w.Write(false); // No locations, opening played, tutorial pending.
                w.Write((byte)RobotLegType.Spider); w.Write((byte)RobotBackModule.RecoveryWinch);
            }
            static void WriteVitals(BinaryWriter w)
            {
                w.Write(true); w.Write(.25f); w.Write(.75f);
            }

            var v22 = Read(22, WriteMapAndEquipment);
            Require(v22.equippedLegs == RobotLegType.Spider && v22.equippedBackModule == RobotBackModule.RecoveryWinch
                && v22.equippedExpansionModule == RobotExpansionModule.Drone && v22.playerVitals == null,
                "v22 restores equipment, defaults the expansion to Drone and leaves vitals at scene defaults.");
            foreach (var module in new[] { RobotExpansionModule.None, RobotExpansionModule.Drone })
            {
                var droneSave = Read(23, w => { WriteMapAndEquipment(w); w.Write((byte)module); });
                Require(droneSave.equippedExpansionModule == module && droneSave.playerVitals == null,
                    $"Andson v23 restores the saved expansion {module}.");
            }
            var vitalsSave = Read(23, w => { WriteMapAndEquipment(w); WriteVitals(w); });
            Require(vitalsSave.playerVitals == (.25f, .75f) && vitalsSave.equippedExpansionModule == RobotExpansionModule.Drone,
                "v23 with a vitals pair restores both values and defaults the expansion.");

            foreach (int version in new[] { 24, 25 })
            {
                var mainSave = Read(version, w => {
                    WriteMapAndEquipment(w); WriteVitals(w);
                    w.Write(true); w.Write("scrap_metal"); w.Write(3); w.Write(false); // Cargo with one stack.
                    for (int i = 1; i < 8; i++) w.Write(string.Empty); // Remaining original Cargo slots.
                    if (version == 24) return;
                    w.Write(1); w.Write("Test Map");
                    w.Write(true); w.Write(false); w.Write(false); w.Write(byte.MaxValue); // Tutorial state.
                    w.Write(1); w.Write("1234567890abcdef1234567890abcdef");
                    w.Write((byte)0); w.Write((byte)0); // Small garbage, no tutorial role.
                    w.Write(1f); w.Write(2f); w.Write(3f); // Position.
                    w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f); // Rotation.
                    for (int i = 0; i < 6; i++) w.Write(1f); // Local and world scale.
                    w.Write(true); // Active.
                });
                Require(mainSave.playerVitals == (.25f, .75f) && mainSave.equippedExpansionModule == RobotExpansionModule.Drone,
                    $"Main v{version} restores vitals and defaults the expansion.");

                // The new tail includes expansion, signal and map IDs, observation posts, a null camera ID,
                // and the wildlife tutorial and observation post visit records.
                // Version 24 also gains an empty garbage scene count.
                byte[] original = File.ReadAllBytes(path);
                original[4] = 32;
                int tailSize = (version == 24 ? 5 : 4) * sizeof(int) + sizeof(byte) + 3 * sizeof(bool);
                byte[] expected = original.Concat(new byte[tailSize]).ToArray();
                mainSave.equippedExpansionModule = RobotExpansionModule.None;
                SaveSystem.WriteTo(path, mainSave);
                var upgraded = SaveSystem.ReadSave(path);
                Require(File.ReadAllBytes(path).SequenceEqual(expected) && upgraded.equippedExpansionModule == RobotExpansionModule.None
                    && upgraded.playerVitals == mainSave.playerVitals && !upgraded.completedOpeningWildlifeTutorial,
                    $"Upgrading v{version} preserves its equipment, vitals, Cargo and garbage bytes.");
            }
        }

        private static void CheckSaveSlots()
        {
            string directory = Path.Combine(Path.GetTempPath(), "animal-slots-" + Guid.NewGuid().ToString("N"));
            var slotsField = typeof(SaveSystem).GetField("slots", BindingFlags.Static | BindingFlags.NonPublic);
            var initializedField = typeof(SaveSystem).GetField("gameplaySaveInitialized", BindingFlags.Static | BindingFlags.NonPublic);
            var initializeGameplay = typeof(SaveSystem).GetMethod("InitializeForGameplay", BindingFlags.Static | BindingFlags.NonPublic);
            var currentProperty = typeof(SaveSystem).GetProperty(nameof(SaveSystem.Current));
            var previousStore = slotsField.GetValue(null);
            var previousInitialized = initializedField.GetValue(null);
            var previousSave = SaveSystem.Current;
            SaveSlotStore OpenStore() => (SaveSlotStore)Activator.CreateInstance(typeof(SaveSlotStore),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { directory }, null);
            void BootGameplay()
            {
                initializedField.SetValue(null, false);
                currentProperty.SetValue(null, new GameSave());
                initializeGameplay.Invoke(null, null);
            }
            try
            {
                slotsField.SetValue(null, OpenStore());
                BootGameplay();
                Require(!Directory.Exists(directory) && SaveSystem.Current.playerLocations.Count == 0,
                    "Starting gameplay without saves neither creates files nor sets a saved spawn point.");

                string legacyPath = Path.Combine(directory, "animal-save.bin");
                var legacyTime = GameSave.InitialGameTime.AddHours(2);
                var legacyPosition = new Vector3(5f, 6f, 7f);
                Directory.CreateDirectory(directory);
                WriteLegacySave(legacyPath, 20, legacyTime, w => {
                    w.Write(1); w.Write("Old Map");
                    w.Write(legacyPosition.x); w.Write(legacyPosition.y); w.Write(legacyPosition.z); w.Write(true);
                });
                File.SetLastWriteTime(legacyPath, new DateTime(2025, 6, 7, 8, 9, 0));
                var savedAt = File.GetLastWriteTime(legacyPath);
                var store = OpenStore();
                slotsField.SetValue(null, store);
                Require(File.ReadAllLines(Path.Combine(directory, "animal-save-index.txt")).Length == SaveSlotStore.Count
                    && !File.Exists(legacyPath)
                    && store.LastSavedAt(0) == savedAt && store.FirstEmptySlot() == 1,
                    "The index keeps a migrated slot 01 and preserves its timestamp and the empty slots.");
                Require(SaveSystem.TryLoadSlot(0) && SaveSystem.Current.gameTime == legacyTime
                    && SaveSystem.Current.playerLocations["Old Map"].Position == legacyPosition
                    && SaveSystem.Current.playerLocations["Old Map"].Floor == SavedPlayerFloor.Exterior
                    && SaveSystem.Current.playedOfficialMapOpening && SaveSystem.Current.completedOfficialMapTutorial
                    && !SaveSystem.TryLoadSlot(11) && SaveSystem.Current.gameTime == legacyTime,
                    "Loading restores an occupied slot, and selecting an empty slot leaves progress alone.");

                SaveSystem.StartNewGame(1);
                initializeGameplay.Invoke(null, null);
                Require(SaveSystem.Current.gameTime == GameSave.InitialGameTime && store.LastSavedAt(1).HasValue
                    && store.Read(1).playerVitals == null,
                    "New Game writes zero progress and gameplay initialization keeps that selection.");
                string secondPath = Path.Combine(directory, "animal-slot-02.bin");
                File.SetLastWriteTime(secondPath, savedAt);
                byte[] before = File.ReadAllBytes(secondPath);
                SaveSystem.SyncStation("WX-04");
                var source = AnimalArchiveAssets.Active.Photos[AnimalSpecies.AmericanBison].States[0].Photos[0].Image;
                var photo = new AnimalPhoto(source, new Rect(0, 0, 1, 1), 1f,
                    new PhotoCaptureSettings("camera", "Damaged Prime",
                        new DamagedPrimePhotoRenderSnapshot("damaged", 4, 123, DamagedPrimeSettings.Default)));
                var discovery = Snapshot(photo, GameSave.InitialGameTime);
                PhotoAlbumService.Save(discovery);
                Require(discovery.ShowCatalogStar && discovery.RecognitionBefore == 0 && discovery.RecognitionAfter == 5,
                    "The first capture shows the Catalog star and adds five points.");
                SaveSystem.DeletePhoto(SaveSystem.Current.photos.Single().id);
                var snapshot = Snapshot(photo, GameSave.InitialGameTime);
                PhotoAlbumService.Save(snapshot);
                Require(snapshot.RecognitionBefore == 5 && snapshot.RecognitionAfter == 10
                    && SaveSystem.Current.Progress(AnimalSpecies.AmericanBison).recognition == 10
                    && !snapshot.ShowCatalogStar,
                    "Rephotographing a species advances recognition without a star, even after deleting its first photo.");
                SaveSystem.SharePhotos(ContactId.Lin, new[] { 0 }, GameSave.InitialGameTime);
                Require(File.ReadAllBytes(secondPath).SequenceEqual(before) && store.LastSavedAt(1) == savedAt,
                    "Station sync, photo capture and sharing leave the saved snapshot and timestamp unchanged.");
                var firstPosition = new Vector3(1.25f, -4.5f, 2f);
                var secondPosition = new Vector3(32f, 16f, -1f);
                SaveSystem.Current.playedOfficialMapOpening = true;
                SaveSystem.SaveToSlot(1, "Exterior Map", new PlayerSaveLocation(Vector3.zero));
                SaveSystem.SaveToSlot(1, "Second Map", new PlayerSaveLocation(secondPosition, SavedPlayerFloor.Roof, "WX-05"));
                SaveSystem.SaveToSlot(1, "First Map", new PlayerSaveLocation(firstPosition, SavedPlayerFloor.Ground, "WX-04"),
                    (.375f, .25f));
                Require(store.LastSavedAt(1) > savedAt && SaveSystem.TryLoadSlot(1),
                    "Manual save writes and loads the selected slot.");
                initializeGameplay.Invoke(null, null);
                var locations = SaveSystem.Current.playerLocations;
                Require(locations.Count == 3
                    && locations["First Map"].Position == firstPosition
                    && locations["First Map"].Floor == SavedPlayerFloor.Ground && locations["First Map"].StationId == "WX-04"
                    && locations["Second Map"].Position == secondPosition
                    && locations["Second Map"].Floor == SavedPlayerFloor.Roof && locations["Second Map"].StationId == "WX-05"
                    && locations["Exterior Map"].Position == Vector3.zero
                    && locations["Exterior Map"].Floor == SavedPlayerFloor.Exterior && locations["Exterior Map"].StationId == null
                    && !locations.ContainsKey("Other Map")
                    && SaveSystem.Current.playedOfficialMapOpening && !SaveSystem.Current.completedOfficialMapTutorial
                    && SaveSystem.IsStationSynced("WX-04")
                    && SaveSystem.Current.photos.Single().sent && SaveSystem.Current.conversations.Count == 1
                    && SaveSystem.Current.playerVitals == (.375f, .25f)
                    && SaveSystem.TryLoadSlot(0) && !SaveSystem.IsStationSynced("WX-04")
                    && SaveSystem.Current.playerVitals == null,
                    "Scene positions and vitals round-trip and explicit loads keep the selected slot.");

                store.Delete(0);
                BootGameplay();
                Require(SaveSystem.Current.playerLocations["First Map"].Position == firstPosition,
                    "Direct gameplay loads slot 02 when slot 01 is empty.");
                SaveSystem.SaveToSlot(0, playerVitals: (0f, 0f));
                Require(store.Read(0).playerVitals == (0f, 0f) && store.Read(1).playerVitals == (.375f, .25f),
                    "Zero power and integrity round-trip without affecting another slot.");

                CheckCargoSave();
                for (int slot = 2; slot < SaveSlotStore.Count; slot++) SaveSystem.SaveToSlot(slot);
                Require(store.FirstEmptySlot() == -1, "Exactly 12 occupied slots leave no space for another save.");
                SaveSystem.StartNewGame(0);
                Require(SaveSystem.TryLoadSlot(0) && SaveSystem.Current.gameTime == GameSave.InitialGameTime,
                    "New Game replaces the selected slot with zero progress when the list is full.");
            }
            finally
            {
                slotsField.SetValue(null, previousStore);
                initializedField.SetValue(null, previousInitialized);
                currentProperty.SetValue(null, previousSave);
                if (Directory.Exists(directory))
                {
                    foreach (string file in Directory.EnumerateFiles(directory)) File.Delete(file);
                    Directory.Delete(directory);
                }
            }
        }

        private static void CheckCargoSave()
        {
            var metal = AssetDatabase.LoadAssetAtPath<InventoryItem>("Assets/Data/Inventory/Items/MetalScrap.asset");
            var synthetic = AssetDatabase.LoadAssetAtPath<InventoryItem>("Assets/Data/Inventory/Items/SyntheticScrap.asset");
            var box = AssetDatabase.LoadAssetAtPath<InventoryItem>("Assets/Data/Inventory/Items/PortableSampleCase.asset");
            Require(metal != null && synthetic != null && box != null, "Cargo definitions load.");
            var cargo = new InventoryStore();
            cargo.Add(metal, 13);
            cargo.Move(1, 6);
            var first = InventoryStore.CreateCase();
            first.Add(synthetic, 7);
            first.Move(0, 1);
            var second = InventoryStore.CreateCase();
            second.Set(0, metal, 2);
            Require(cargo.TryAddCase(box, first) && cargo.TryAddCase(box, second)
                && cargo.TryAddCase(box, InventoryStore.CreateCase())
                && cargo.Move(2, 5) && cargo.Move(3, 7), "Cargo contains two filled boxes and an empty box.");

            SaveSystem.SaveToSlot(2, cargo: cargo);
            cargo.Set(0, null);
            first.Set(1, null);
            Require(SaveSystem.TryLoadSlot(2), "The slot containing Cargo loads.");
            var restored = InitializeCargo(metal);
            Require(restored.Items[0] == metal && restored.Quantity(0) == 10
                && restored.Items[6] == metal && restored.Quantity(6) == 3 && restored.Items[2] == null,
                "Cargo restores separate stacks and empty slots in their exact positions.");
            var restoredFirst = restored.CaseAt(1);
            var restoredSecond = restored.CaseAt(5);
            var emptyBox = restored.CaseAt(7);
            Require(restored.Items[1] == box && restored.Items[5] == box && restored.Items[7] == box
                && restoredFirst != null && restoredFirst.Items[0] == null
                && restoredFirst.Items[1] == synthetic && restoredFirst.Quantity(1) == 7
                && restoredSecond != null && restoredSecond.Items[0] == metal && restoredSecond.Quantity(0) == 2
                && restoredSecond.Items[1] == null && emptyBox != null && emptyBox.Items.All(item => item == null),
                "Each box restores its own contents, including an empty box.");
            Require(!restored.HasUnread && !restoredFirst.HasUnread && !restoredSecond.HasUnread,
                "Reloaded Cargo and case contents are all marked read.");

            SaveSystem.SaveToSlot(3, cargo: new InventoryStore());
            Require(SaveSystem.TryLoadSlot(3) && InitializeCargo(metal).Items.All(item => item == null),
                "A saved empty Cargo overrides the scene's starting items.");
        }

        private static InventoryStore InitializeCargo(InventoryItem defaultItem)
        {
            var gameObject = new GameObject("Cargo Save Check");
            gameObject.SetActive(false);
            try
            {
                var hud = gameObject.AddComponent<AnimalGame.MainUI.MainUI>();
                var defaultsField = typeof(AnimalGame.MainUI.MainUI).GetField("defaultItems", BindingFlags.Instance | BindingFlags.NonPublic);
                defaultsField.SetValue(hud, new List<InventoryItem> { defaultItem });
                return hud.Inventory;
            }
            finally { Object.DestroyImmediate(gameObject); }
        }

        private static void RequireInvalidSave(string path, string message)
        {
            bool rejected = false;
            try { SaveSystem.ReadSave(path); }
            catch (InvalidDataException) { rejected = true; }
            catch (EndOfStreamException) { rejected = true; }
            Require(rejected, message);
        }
        private static Color32[] Pixels(RenderTexture texture)
        {
            var previous = RenderTexture.active; var readback = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
            try { RenderTexture.active = texture; readback.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0); readback.Apply(); return readback.GetPixels32(); }
            finally { RenderTexture.active = previous; Object.DestroyImmediate(readback); }
        }

        internal static PhotoResultSnapshot Snapshot(AnimalPhoto photo, DateTime time) => new PhotoResultSnapshot(
            "American Bison", "Bison bison", "Rocky Mountains", Color.yellow, 0, 0, 0, photo,
            new Vector2(50, 60), 112, 1, time, AnimalSpecies.AmericanBison, AnimalState.Daily, true, true,
            44.4286f, -110.5876f, true, new Vector3(4, 5, 6));
    }
}
