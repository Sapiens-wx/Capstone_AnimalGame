using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnimalGame.Animals.Communication;
using AnimalGame.Animals;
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
        private const int FileVersion = ElynConversationReadVersion;
        private static readonly DateTime PreviousStoryStart = new DateTime(2660, 8, 4);
        public static GameSave Current { get; private set; }
        public static DateTime CurrentGameTime => Current?.gameTime ?? GameSave.InitialGameTime;
        public static string SavePath => Path.Combine(Application.persistentDataPath, "animal-save.bin");
        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Application.quitting -= SaveOnQuit;
            Current = null;
            Changed = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void Initialize()
        {
            if (Current != null) return;
            AnimalArchiveAssets.Initialize();
            Current = LoadOrCreate(SavePath);
            if (Application.isPlaying) Application.quitting += SaveOnQuit;
        }

        private static void SaveOnQuit()
        {
            // Clearing the save through the editor menu deletes this file.
            if (File.Exists(SavePath)) WriteTo(SavePath, Current);
        }

        public static GameSave LoadOrCreate(string path)
        {
            if (!File.Exists(path))
            {
                var empty = new GameSave();
                WriteTo(path, empty);
                return empty;
            }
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
            if (version < FileVersion) WriteTo(path, save);
            return save;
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
            for (int i = 0; i < photoCount; i++) save.photos.Add(ReadPhoto(reader));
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

        public static void WriteTo(string path, GameSave data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string temporary = path + ".tmp";
            try
            {
                using (var stream = File.Create(temporary))
                using (var writer = new BinaryWriter(stream))
                {
                    writer.Write(FileSignature);
                    writer.Write(FileVersion);
                    writer.Write(data.photos.Count);
                    foreach (var photo in data.photos) WritePhoto(writer, photo);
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
                    writer.Flush();
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        public static void Save()
        {
            Initialize();
            WriteTo(SavePath, Current);
            Changed?.Invoke();
        }

        public static bool IsStationSynced(string stationId)
        {
            Initialize();
            return Current.syncedStationIds.Contains(stationId);
        }

        public static bool SyncStation(string stationId) => SyncStation(stationId, SavePath);

        internal static bool SyncStation(string stationId, string path)
        {
            if (string.IsNullOrWhiteSpace(stationId))
                throw new ArgumentException("A station must have an ID to sync.", nameof(stationId));
            Initialize();
            return RecordId(Current.syncedStationIds, stationId, path);
        }

        public static bool IsRuinDiscovered(string ruinId)
        {
            Initialize();
            return Current.discoveredRuinIds.Contains(ruinId);
        }

        public static bool DiscoverRuin(string ruinId) => DiscoverRuin(ruinId, SavePath);

        internal static bool DiscoverRuin(string ruinId, string path)
        {
            if (string.IsNullOrWhiteSpace(ruinId))
                throw new ArgumentException("A ruin must have an ID to be discovered.", nameof(ruinId));
            Initialize();
            return RecordId(Current.discoveredRuinIds, ruinId, path);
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
            return RecordId(Current.completedRepairTutorialIds, stationId, SavePath);
        }

        internal static bool HasReprogrammedGoalModule => Current?.reprogrammedGoalModule == true;
        internal static IReadOnlyList<string> NotebookEntries =>
            Current is { } save ? save.notebookEntries : Array.Empty<string>();

        internal static void CompleteGoalModuleReprogramming()
        {
            Initialize();
            if (HasReprogrammedGoalModule) return;
            Current.reprogrammedGoalModule = true;
            try { WriteTo(SavePath, Current); }
            catch
            {
                Current.reprogrammedGoalModule = false;
                throw;
            }
            Changed?.Invoke();
        }

        internal static bool HasReadStationLog(string stationId, string recordId)
        {
            Initialize();
            return Current.readStationLogs.Contains((stationId, recordId));
        }

        internal static bool HasReadAnyStationLog(string stationId) =>
            Current.readStationLogs.Exists(log => log.stationId == stationId);

        internal static void AppendNotebookEntry(string entry) => RecordId(Current.notebookEntries, entry, SavePath);

        internal static bool HasReadElynConversation => Current?.readElynConversation == true;

        internal static void MarkElynConversationRead()
        {
            Initialize();
            if (HasReadElynConversation) return;
            Current.readElynConversation = true;
            try { WriteTo(SavePath, Current); }
            catch
            {
                Current.readElynConversation = false;
                throw;
            }
        }

        internal static bool MarkStationLogRead(string stationId, string recordId)
        {
            Initialize();
            return RecordId(Current.readStationLogs, (stationId, recordId), SavePath);
        }

        internal static bool HasViewedStationCommunications(string stationId)
        {
            Initialize();
            return Current.viewedStationCommunicationsIds.Contains(stationId);
        }

        internal static bool MarkStationCommunicationsViewed(string stationId) => MarkStationCommunicationsViewed(stationId, SavePath);

        internal static bool MarkStationCommunicationsViewed(string stationId, string path)
        {
            if (string.IsNullOrWhiteSpace(stationId))
                throw new ArgumentException("A communications station must have an ID to record a visit.", nameof(stationId));
            Initialize();
            return RecordId(Current.viewedStationCommunicationsIds, stationId, path);
        }

        internal static bool HasPlayedFirstTowerRavenFlyover
        {
            get
            {
                Initialize();
                return Current.playedFirstTowerRavenFlyover;
            }
        }

        internal static bool TryMarkFirstTowerRavenFlyoverPlayed() => TryMarkFirstTowerRavenFlyoverPlayed(SavePath);

        internal static bool TryMarkFirstTowerRavenFlyoverPlayed(string path)
        {
            if (HasPlayedFirstTowerRavenFlyover) return false;
            Current.playedFirstTowerRavenFlyover = true;
            try { WriteTo(path, Current); }
            catch
            {
                Current.playedFirstTowerRavenFlyover = false;
                throw;
            }
            Changed?.Invoke();
            return true;
        }

        private static bool RecordId<T>(List<T> ids, T id, string path)
        {
            if (ids.Contains(id)) return false;
            ids.Add(id);
            try { WriteTo(path, Current); }
            catch
            {
                ids.Remove(id);
                throw;
            }
            Changed?.Invoke();
            return true;
        }

        public static bool StorePhoto(AnimalPhotoRecord photo) => StorePhoto(photo, SavePath);

        internal static bool StorePhoto(AnimalPhotoRecord photo, string path)
        {
            Initialize();
            if (Current.photos.Exists(p => p.id == photo.id)) return false;
            var previous = Current.Progress(photo.species);
            int previousRecognition = previous?.recognition ?? 0;
            int previousTier = previous?.Tier ?? 0;
            Current.photos.Add(photo);
            CreditCapture(Current, photo);
            try { WriteTo(path, Current); }
            catch
            {
                Current.photos.Remove(photo);
                if (previous != null) previous.recognition = previousRecognition;
                else Current.speciesProgress.RemoveAll(p => p.species == photo.species);
                throw;
            }
            var progress = Current.Progress(photo.species);
            bool advanced = (progress?.Tier ?? 0) > previousTier
                || SpeciesProgress.UnlockedCatalogInfo(previousRecognition, progress?.recognition ?? 0);
            Changed?.Invoke();
            return advanced;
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
            var photo = Current.photos[index];
            var messages = Current.conversations.SelectMany(c => c.messages).Where(m => m.kind == MessageKind.Photos).ToArray();
            var previousIndices = messages.Select(m => m.photoIndices).ToArray();
            foreach (var message in messages)
                message.photoIndices = message.photoIndices.Where(i => i != index).Select(i => i > index ? i - 1 : i).ToArray();
            Current.photos.RemoveAt(index);
            try { WriteTo(SavePath, Current); }
            catch
            {
                Current.photos.Insert(index, photo);
                for (int i = 0; i < messages.Length; i++) messages[i].photoIndices = previousIndices[i];
                throw;
            }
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
            var oldProgress = Current.speciesProgress.Select(p => new SpeciesProgress {
                species = p.species, recognition = p.recognition, sentPhotos = p.sentPhotos }).ToList();
            foreach (int index in indices)
            {
                var photo = Current.photos[index]; photo.sent = true;
                var progress = Current.Progress(photo.species);
                if (progress == null) { progress = new SpeciesProgress { species = photo.species }; Current.speciesProgress.Add(progress); }
                progress.sentPhotos++;
            }
            try
            {
                var message = new ChatMessage { fromPlayer = true, kind = MessageKind.Photos, photoIndices = (int[])indices.Clone() };
                SetPhotoSentAt(message, time);
                AppendMessages(contact, new[] { message });
            }
            catch
            {
                foreach (int index in indices) Current.photos[index].sent = false;
                Current.speciesProgress = oldProgress;
                throw;
            }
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
            bool created = conversation == null;
            if (created) { conversation = new ContactConversation { contact = contact }; Current.conversations.Add(conversation); }
            int first = conversation.messages.Count;
            conversation.messages.AddRange(messages);
            try { WriteTo(SavePath, Current); }
            catch
            {
                conversation.messages.RemoveRange(first, messages.Count);
                if (created) Current.conversations.Remove(conversation);
                throw;
            }
        }
        private static void WriteString(BinaryWriter writer, string value)
        {
            writer.Write(value != null);
            if (value != null) writer.Write(value);
        }

        private static string ReadString(BinaryReader reader) => reader.ReadBoolean() ? reader.ReadString() : null;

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
