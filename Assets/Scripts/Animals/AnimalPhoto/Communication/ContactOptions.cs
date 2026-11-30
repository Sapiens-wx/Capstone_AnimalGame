using System;
using System.Collections.Generic;
using AnimalGame.Save;
using UnityEngine;
using UnityEngine.Serialization;

namespace AnimalGame.Animals.Communication
{
    public enum Sender { Player, Npc }

    [Serializable]
    public sealed class ContactEdgeCondition
    {
        [SerializeField] private long durationTicks;
        [FormerlySerializedAs("durationSeconds"), SerializeField] private float legacyDurationSeconds;

        // DateTime.MinValue is zero elapsed time in the editor.
        public DateTime Duration
        {
            get => new DateTime(durationTicks);
            internal set => durationTicks = value.Ticks - value.Ticks % TimeSpan.TicksPerSecond;
        }

        internal void MigrateDuration()
        {
            if (legacyDurationSeconds == 0f) return;
            if (durationTicks == 0)
            {
                long maxSeconds = DateTime.MaxValue.Ticks / TimeSpan.TicksPerSecond;
                long seconds = (long)Math.Clamp((double)legacyDurationSeconds, 0d, maxSeconds);
                durationTicks = seconds * TimeSpan.TicksPerSecond;
            }
            legacyDurationSeconds = 0f;
        }
    }

    [Serializable]
    public sealed class ContactEdge
    {
        [SerializeField] private int childId;
        [SerializeField] private List<ContactEdgeCondition> conditions = new();

        public int ChildId { get => childId; internal set => childId = value; }
        public IReadOnlyList<ContactEdgeCondition> Conditions => conditions;

        public bool ConditionsMet(TimeSpan elapsed)
        {
            foreach (var condition in conditions)
                if (elapsed.Ticks < condition.Duration.Ticks) return false;
            return true;
        }

        public void AddCondition() => conditions.Add(new ContactEdgeCondition());
        public void RemoveCondition(int index) => conditions.RemoveAt(index);

        public void SetConditionDuration(int index, DateTime duration)
        {
            conditions[index].Duration = duration;
        }
    }

    [Serializable]
    public sealed class ContactMessageNode
    {
        [SerializeField] private Sender sender;
        [SerializeField] private string message = "";
        [SerializeField] private bool archiveGap;
        [SerializeField] private long gapStartTicks, gapEndTicks;
        [SerializeField] private List<ContactEdge> outgoingEdges = new();
        [FormerlySerializedAs("children"), SerializeField] private List<int> legacyChildren;
        [SerializeField] private Vector2 position;
        [SerializeField] private Vector2 size;

        public Sender Sender { get => sender; internal set => sender = value; }
        public string Message { get => message; internal set => message = value; }
        public bool IsArchiveGap => archiveGap;
        public DateTime GapStartDate => new(gapStartTicks);
        public DateTime GapEndDate => new(gapEndTicks);
        public IReadOnlyList<ContactEdge> OutgoingEdges => outgoingEdges;
        public Vector2 Position { get => position; internal set => position = value; }
        public Vector2 Size { get => size; internal set => size = value; }

        internal static ContactMessageNode CreateArchiveGap(Vector2 position, DateTime start, DateTime end)
        {
            var node = new ContactMessageNode { archiveGap = true, Position = position };
            node.SetGapDates(start, end);
            return node;
        }

        internal void SetGapDates(DateTime start, DateTime end)
        {
            if (!archiveGap) throw new InvalidOperationException("Only an Archive Gap has a date range.");
            long startTicks = ContactHistoryDate.MinuteTicks(start.Ticks);
            long endTicks = ContactHistoryDate.MinuteTicks(end.Ticks);
            if (endTicks < startTicks) throw new ArgumentException("The end must be on or after the start.", nameof(end));
            gapStartTicks = startTicks;
            gapEndTicks = endTicks;
        }

        internal ContactEdge FindEdge(int id) => outgoingEdges.Find(edge => edge.ChildId == id);
        internal void AddChild(int id) => outgoingEdges.Add(new ContactEdge { ChildId = id });
        internal void RemoveChild(int id) => outgoingEdges.RemoveAll(edge => edge.ChildId == id);
        internal void ReplaceChild(int oldId, int newId)
        {
            var edge = FindEdge(oldId);
            if (edge != null) edge.ChildId = newId;
        }

        internal void Migrate()
        {
            if (legacyChildren != null)
            {
                foreach (int id in legacyChildren) AddChild(id);
                legacyChildren.Clear();
            }

            foreach (var edge in outgoingEdges)
                foreach (var condition in edge.Conditions)
                    condition.MigrateDuration();
        }
    }

    [Serializable]
    public sealed class ContactHistoryDate
    {
        [SerializeField] private long gameTimeTicks;

        public DateTime GameTime
        {
            get => new DateTime(MinuteTicks(gameTimeTicks));
            internal set => gameTimeTicks = MinuteTicks(value.Ticks);
        }

        internal static long MinuteTicks(long ticks) => ticks - ticks % TimeSpan.TicksPerMinute;
    }

    public sealed class ContactOptions : ScriptableObject, ISerializationCallbackReceiver
    {
        // Node IDs are one-based list indices. Zero denotes an unset entry.
        [SerializeField, HideInInspector] private List<ContactMessageNode> nodes = new();
        [SerializeField, HideInInspector] private int entryNodeId;
        [SerializeField, HideInInspector] private int historyEntryNodeId;
        [SerializeField, HideInInspector] private List<ContactHistoryDate> historyDates = new();

        public int NodeCount => nodes.Count;
        public int EntryNodeId => entryNodeId;
        public int HistoryEntryNodeId => historyEntryNodeId;
        public IReadOnlyList<ContactHistoryDate> HistoryDates => historyDates;
        public ContactMessageNode GetNode(int id) => nodes[id - 1];
        public bool ContainsNode(int id) => id > 0 && id <= nodes.Count;
        public ContactEdge FindEdge(int fromId, int childId) => GetNode(fromId).FindEdge(childId);

        void ISerializationCallbackReceiver.OnBeforeSerialize() { }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            foreach (var node in nodes) node.Migrate();
        }

        public int AddNode(Sender sender, Vector2 position)
        {
            nodes.Add(new ContactMessageNode { Sender = sender, Position = position });
            return nodes.Count;
        }

        public int AddArchiveGap(Vector2 position)
        {
            nodes.Add(ContactMessageNode.CreateArchiveGap(position, GameSave.InitialGameTime, GameSave.InitialGameTime));
            return nodes.Count;
        }

        public int InsertArchiveGap(int fromId, int toId, Vector2 position)
        {
            var source = GetNode(fromId);
            if (source.FindEdge(toId) == null) throw new ArgumentException("Select an existing connection.", nameof(toId));

            int gapId = AddArchiveGap(position);
            var gap = GetNode(gapId);
            int dateIndex = 0;
            foreach (int id in GetHistoryNodeIds())
            {
                var node = GetNode(id);
                if (node.IsArchiveGap) continue;
                if (dateIndex >= historyDates.Count) break;
                if (id == fromId && id != entryNodeId && node.OutgoingEdges[0].ChildId == toId)
                {
                    var start = historyDates[dateIndex].GameTime.Date;
                    var end = !GetNode(toId).IsArchiveGap && dateIndex + 1 < historyDates.Count
                        ? historyDates[dateIndex + 1].GameTime.Date : start;
                    if ((end - start).Days > 1) gap.SetGapDates(start.AddDays(1), end.AddDays(-1));
                    else gap.SetGapDates(start, start);
                    break;
                }
                dateIndex++;
            }
            source.ReplaceChild(toId, gapId);
            gap.AddChild(toId);
            return gapId;
        }

        public void SetArchiveGapDates(int id, DateTime start, DateTime end) => GetNode(id).SetGapDates(start, end);

        public void SetEntryNode(int id)
        {
            if (id != 0) GetNode(id);
            entryNodeId = id;
        }

        public void SetHistoryEntryNode(int id)
        {
            if (id != 0) GetNode(id);
            historyEntryNodeId = id;
            if (entryNodeId == 0) entryNodeId = id;
        }

        public void UpdateHistory()
        {
            int count = 0;
            foreach (int id in GetHistoryNodeIds())
                if (!GetNode(id).IsArchiveGap) count++;
            if (historyDates.Count > count) historyDates.RemoveRange(count, historyDates.Count - count);
            while (historyDates.Count < count)
                historyDates.Add(new ContactHistoryDate { GameTime = GameSave.InitialGameTime });
        }

        public IEnumerable<int> GetHistoryNodeIds()
        {
            var visited = new HashSet<int>();
            int id = historyEntryNodeId;
            while (id != 0 && visited.Add(id))
            {
                yield return id;
                var edges = GetNode(id).OutgoingEdges;
                if (id == entryNodeId || edges.Count == 0) yield break;
                id = edges[0].ChildId;
            }
        }

        public void SetHistoryDate(int index, DateTime gameTime) => historyDates[index].GameTime = gameTime;

        public DateTime GetHistoryTime(int index) =>
            index < historyDates.Count ? historyDates[index].GameTime : GameSave.InitialGameTime;

        public int GetCurrentNodeId(ContactConversation conversation) => GetCurrentNodeId(conversation, out _);

        public int GetCurrentNodeId(ContactConversation conversation, out DateTime sentAt)
        {
            sentAt = GameSave.InitialGameTime;
            int current = 0;
            if (conversation != null)
                for (int i = conversation.messages.Count - 1; i >= 0; i--)
                {
                    var message = conversation.messages[i];
                    if (message.kind != MessageKind.Text || !ContainsNode(message.nodeId)) continue;
                    if (current == 0) current = message.nodeId;
                    if (GetNode(message.nodeId).IsArchiveGap) continue;
                    sentAt = message.sentAt;
                    return current;
                }

            int historyNode = entryNodeId;
            int index = 0;
            foreach (int id in GetHistoryNodeIds())
            {
                historyNode = id;
                if (!GetNode(id).IsArchiveGap) sentAt = GetHistoryTime(index++);
            }
            return current == 0 ? historyNode : current;
        }

        public const int MaxReplies = 3;

        // When a gap is inserted on one of several choices, the branch keeps its slot
        // and label. Its notices are delivered only if the player chooses that branch.
        public int GetReplyMessageId(int branchId) => GetBranchMessageId(branchId, TimeSpan.MaxValue);

        private int GetBranchMessageId(int branchId, TimeSpan elapsed)
        {
            int id = branchId;
            for (int steps = 0; steps < nodes.Count; steps++)
            {
                var node = GetNode(id);
                if (!node.IsArchiveGap) return id;
                if (node.OutgoingEdges.Count != 1 || !node.OutgoingEdges[0].ConditionsMet(elapsed)) break;
                id = node.OutgoingEdges[0].ChildId;
            }
            return 0;
        }

        internal ContactEdge FirstIncomingEdge(int currentId)
        {
            if (currentId == 0) return null;
            var edges = GetNode(currentId).OutgoingEdges;
            if (edges.Count == 0) return null;
            var first = edges[0];
            if (edges.Count == 1 && GetNode(first.ChildId).IsArchiveGap) return first;
            int messageId = GetReplyMessageId(first.ChildId);
            return messageId == 0 || GetNode(messageId).Sender == Sender.Npc ? first : null;
        }

        public IEnumerable<int> GetReplyNodeIds(int currentId, TimeSpan elapsed)
        {
            if (currentId == 0 || FirstIncomingEdge(currentId) != null) yield break;
            int candidates = 0;
            foreach (var edge in GetNode(currentId).OutgoingEdges)
            {
                int messageId = GetReplyMessageId(edge.ChildId);
                if (messageId == 0 || GetNode(messageId).Sender != Sender.Player) continue;
                if (edge.ConditionsMet(elapsed) && GetBranchMessageId(edge.ChildId, elapsed) != 0)
                    yield return edge.ChildId;
                if (++candidates == MaxReplies) yield break;
            }
        }

        public bool CanConnect(int fromId, int toId)
        {
            var source = GetNode(fromId);
            return fromId != toId && ContainsNode(toId) && source.FindEdge(toId) == null;
        }

        public bool TryConnect(int fromId, int toId)
        {
            if (!CanConnect(fromId, toId)) return false;
            GetNode(fromId).AddChild(toId);
            return true;
        }

        public void Disconnect(int fromId, int toId) => GetNode(fromId).RemoveChild(toId);

        public void RemoveNode(int id)
        {
            int lastId = nodes.Count;
            nodes[id - 1] = nodes[lastId - 1];
            nodes.RemoveAt(lastId - 1);

            foreach (var node in nodes)
            {
                node.RemoveChild(id);
                if (id != lastId) node.ReplaceChild(lastId, id);
            }

            entryNodeId = RemapReference(entryNodeId);
            historyEntryNodeId = RemapReference(historyEntryNodeId);

            int RemapReference(int reference) => reference == id ? 0 : reference == lastId ? id : reference;
        }

        public void SetSender(int id, Sender sender) => GetNode(id).Sender = sender;
        public void SetMessage(int id, string message) => GetNode(id).Message = message;
        public void SetPosition(int id, Vector2 position) => GetNode(id).Position = position;
        public void SetSize(int id, Vector2 size) => GetNode(id).Size = size;
    }
}
