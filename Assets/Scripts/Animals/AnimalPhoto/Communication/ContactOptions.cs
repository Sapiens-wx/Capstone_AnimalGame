using System;
using System.Collections.Generic;
using AnimalGame.Save;
using UnityEngine;

namespace AnimalGame.Animals.Communication
{
    public enum Sender { Player, Npc }

    [Serializable]
    public sealed class ContactMessageNode
    {
        [SerializeField] private Sender sender;
        [SerializeField] private string message = "";
        [SerializeField] private bool archiveGap;
        [SerializeField] private long gapStartTicks, gapEndTicks;
        [SerializeField] private List<int> children = new();
        [SerializeField] private Vector2 position;
        [SerializeField] private Vector2 size;

        public Sender Sender { get => sender; internal set => sender = value; }
        public string Message { get => message; internal set => message = value; }
        public bool IsArchiveGap => archiveGap;
        public DateTime GapStartDate => new(gapStartTicks);
        public DateTime GapEndDate => new(gapEndTicks);
        public IReadOnlyList<int> Children => children;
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

        internal bool HasChild(int id) => children.Contains(id);
        internal void AddChild(int id) => children.Add(id);
        internal void RemoveChild(int id) => children.Remove(id);
        internal void ReplaceChild(int oldId, int newId)
        {
            int index = children.IndexOf(oldId);
            if (index >= 0) children[index] = newId;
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

    public sealed class ContactOptions : ScriptableObject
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
            if (!source.HasChild(toId)) throw new ArgumentException("Select an existing connection.", nameof(toId));

            int gapId = AddArchiveGap(position);
            var gap = GetNode(gapId);
            int dateIndex = 0;
            foreach (int id in GetHistoryNodeIds())
            {
                var node = GetNode(id);
                if (node.IsArchiveGap) continue;
                if (dateIndex >= historyDates.Count) break;
                if (id == fromId && id != entryNodeId && node.Children[0] == toId)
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
                var children = GetNode(id).Children;
                if (id == entryNodeId || children.Count == 0) yield break;
                id = children[0];
            }
        }

        public void SetHistoryDate(int index, DateTime gameTime) => historyDates[index].GameTime = gameTime;

        public int GetCurrentNodeId(ContactConversation conversation)
        {
            if (conversation != null)
                for (int i = conversation.messages.Count - 1; i >= 0; i--)
                {
                    var message = conversation.messages[i];
                    if (message.kind == MessageKind.Text && ContainsNode(message.nodeId)) return message.nodeId;
                }

            int currentId = entryNodeId;
            foreach (int id in GetHistoryNodeIds()) currentId = id;
            return currentId;
        }

        public const int MaxReplies = 3;

        // When a gap is inserted on one of several choices, the branch keeps its slot
        // and label. Its notices are delivered only if the player chooses that branch.
        public int GetReplyMessageId(int branchId)
        {
            int id = branchId;
            for (int steps = 0; steps < nodes.Count; steps++)
            {
                var node = GetNode(id);
                if (!node.IsArchiveGap) return id;
                if (node.Children.Count != 1) break;
                id = node.Children[0];
            }
            return 0;
        }

        internal int FirstIncomingNode(int currentId)
        {
            if (currentId == 0) return 0;
            var children = GetNode(currentId).Children;
            if (children.Count == 0) return 0;
            int first = children[0];
            if (children.Count == 1 && GetNode(first).IsArchiveGap) return first;
            int messageId = GetReplyMessageId(first);
            return messageId == 0 || GetNode(messageId).Sender == Sender.Npc ? first : 0;
        }

        public IEnumerable<int> GetReplyNodeIds(int currentId)
        {
            if (currentId == 0 || FirstIncomingNode(currentId) != 0) yield break;
            var children = GetNode(currentId).Children;
            for (int i = 0; i < Math.Min(MaxReplies, children.Count); i++)
                if (GetReplyMessageId(children[i]) != 0) yield return children[i];
        }

        public bool CanConnect(int fromId, int toId)
        {
            var source = GetNode(fromId);
            return fromId != toId && ContainsNode(toId) && !source.HasChild(toId);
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
