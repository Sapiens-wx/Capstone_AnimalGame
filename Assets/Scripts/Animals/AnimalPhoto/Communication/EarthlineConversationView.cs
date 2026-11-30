using System;
using System.Collections.Generic;
using System.Globalization;
using AnimalGame.Save;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.Animals.Communication
{
    public sealed class EarthlineConversationView : IDisposable
    {
        private const float ScrollSpeed = 1000f;
        private readonly VisualElement root, messages;
        private readonly ScrollView scroll;
        private readonly List<RenderTexture> thumbnails = new();
        private readonly List<(VisualElement frame, VisualElement grid, int count)> batches = new();
        private readonly List<(DateTime date, int row, string label, VisualElement anchor)> dateTargets = new();
        private readonly HashSet<DateTime> indexedDays = new();
        private readonly IVisualElementScheduledItem afterLayout;
        private ContactId? renderedContact;
        private bool followLatest = true;
        private bool applyingPosition;
        private VisualElement pinnedAnchor;
        private Label lastHistoryMessage;
        private float? restoreOffset;
        private IVisualElementScheduledItem endHighlight;

        public EarthlineConversationView(VisualElement root)
        {
            this.root = root; messages = root.Q("chat-messages"); scroll = root.Q<ScrollView>("chat-scroll");
            afterLayout = scroll.schedule.Execute(() =>
            {
                ResizePhotos();
                ApplyReadingPosition();
                if (scroll.contentViewport.layout.height > 0) restoreOffset = null;
            });
            afterLayout.Pause();
            scroll.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => { ResizePhotos(); UpdateLayoutPosition(); });
            scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(_ => UpdateLayoutPosition());
            scroll.RegisterCallback<WheelEvent>(_ => ResumeManualScroll(), TrickleDown.TrickleDown);
            scroll.RegisterCallback<PointerDownEvent>(_ => ResumeManualScroll(), TrickleDown.TrickleDown);
            scroll.verticalScroller.valueChanged += OnScrollerChanged;
        }
        public int DateTargetCount => dateTargets.Count;
        public string GetDateTargetLabel(int index) => dateTargets[index].label;
        public int CurrentDateTargetIndex
        {
            get
            {
                int current = dateTargets.Count == 0 ? -1 : 0;
                float top = AtBottom ? float.PositiveInfinity : scroll.scrollOffset.y + 1;
                float nearestAbove = float.NegativeInfinity, firstBelow = float.PositiveInfinity;
                for (int i = 0; i < dateTargets.Count; i++)
                {
                    var anchor = dateTargets[i].anchor;
                    if (anchor == pinnedAnchor) return i;
                    float y = AnchorOffset(anchor);
                    if (y <= top && y > nearestAbove) { current = i; nearestAbove = y; }
                    else if (float.IsNegativeInfinity(nearestAbove) && y < firstBelow) { current = i; firstBelow = y; }
                }
                return current;
            }
        }
        public bool AtBottom => scroll.verticalScroller.highValue <= 0 || scroll.scrollOffset.y >= scroll.verticalScroller.highValue - 2;
        internal bool IsHistoryEndVisible
        {
            get
            {
                if (lastHistoryMessage == null) return false;
                Rect viewport = scroll.contentViewport.worldBound;
                Rect message = lastHistoryMessage.worldBound;
                return viewport.height > 0f && message.height > 0f
                    && message.yMin >= viewport.yMin - 1f && message.yMax <= viewport.yMax + 1f;
            }
        }
        public void Scroll(float direction)
        {
            ResumeManualScroll();
            float next = Mathf.Clamp(scroll.scrollOffset.y - direction * ScrollSpeed * Time.unscaledDeltaTime,
                0, Mathf.Max(0, scroll.verticalScroller.highValue));
            scroll.scrollOffset = new Vector2(0, next);
        }
        public void Focus(bool focused) => scroll.EnableInClassList("chat-focused", focused);

        public void JumpToDateTarget(int index)
        {
            ResumeManualScroll();
            var anchor = pinnedAnchor = dateTargets[index].anchor;
            anchor.AddToClassList("date-jump-highlight");
            endHighlight = anchor.schedule.Execute(() => anchor.RemoveFromClassList("date-jump-highlight")).StartingIn(1000);
            UpdateLayoutPosition();
        }

        public void JumpToStart()
        {
            ResumeManualScroll();
            restoreOffset = 0f;
            UpdateLayoutPosition();
        }

        public void JumpToLatest()
        {
            ResumeManualScroll();
            followLatest = true;
            UpdateLayoutPosition();
        }

        private void ResumeManualScroll()
        {
            endHighlight?.Pause();
            endHighlight = null;
            endHighlight = null;
            pinnedAnchor?.RemoveFromClassList("date-jump-highlight");
            pinnedAnchor = null;
            followLatest = false;
            restoreOffset = null;
        }

        private float AnchorOffset(VisualElement anchor) =>
            anchor.ChangeCoordinatesTo(scroll.contentContainer, Vector2.zero).y;

        private float? RequestedOffset()
        {
            float max = Mathf.Max(0, scroll.verticalScroller.highValue);
            float? y = followLatest ? max : pinnedAnchor != null ? AnchorOffset(pinnedAnchor) : restoreOffset;
            return y.HasValue && float.IsFinite(y.Value) ? Mathf.Clamp(y.Value, 0, max) : null;
        }

        private void OnScrollerChanged(float offset)
        {
            if (applyingPosition || !renderedContact.HasValue) return;
            if (RequestedOffset() is float desired && Mathf.Abs(offset - desired) > 1) ResumeManualScroll();
        }

        private void ApplyReadingPosition()
        {
            if (RequestedOffset() is not float y) return;
            applyingPosition = true;
            scroll.scrollOffset = new Vector2(0, y);
            applyingPosition = false;
        }

        private void UpdateLayoutPosition()
        {
            if (!renderedContact.HasValue) return;
            ApplyReadingPosition();
            afterLayout.ExecuteLater(0);
        }

        public void Render(GameSave save, ContactDefinition contact, DateTime time)
        {
            bool sameContact = renderedContact == contact.contact;
            int pinnedRow = pinnedAnchor == null ? -1 : dateTargets.Find(target => target.anchor == pinnedAnchor).row;
            float oldOffset = restoreOffset ?? scroll.scrollOffset.y;
            bool keepLatest = !sameContact || followLatest;
            Clear();
            renderedContact = contact.contact;
            followLatest = keepLatest;
            root.Q<Label>("conversation-name").text = contact.Name;
            root.Q<Label>("conversation-profession").text = contact.profession;
            root.Q<Label>("conversation-date").text = time.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture);
            var options = contact.options;
            if (options != null)
            {
                int index = 0;
                foreach (int id in options.GetHistoryNodeIds())
                {
                    var node = options.GetNode(id);
                    if (node.IsArchiveGap)
                    {
                        AddArchiveGap(node);
                        continue;
                    }
                    DateTime sentAt = index < options.HistoryDates.Count
                        ? options.HistoryDates[index].GameTime : GameSave.InitialGameTime;
                    lastHistoryMessage = AddTextMessage(contact, node, sentAt, dateOnly: sentAt.TimeOfDay == TimeSpan.Zero);
                    index++;
                }
            }
            var conversation = save.conversations.Find(c => c.contact == contact.contact);
            if (conversation != null)
                foreach (var message in conversation.messages)
                {
                    if (message.kind == MessageKind.Photos) AddPhotoMessage(save, contact, message);
                    else if (options != null && options.ContainsNode(message.nodeId))
                    {
                        var node = options.GetNode(message.nodeId);
                        if (node.IsArchiveGap) AddArchiveGap(node);
                        else AddTextMessage(contact, node, message.sentAt);
                    }
                }
            if (messages.childCount == 0)
            {
                var empty = new Label("No messages yet. Send a reply or share a photograph."); empty.AddToClassList("message-empty"); messages.Add(empty);
            }
            dateTargets.Sort((a, b) => a.date == b.date ? a.row.CompareTo(b.row) : a.date.CompareTo(b.date));
            if (!followLatest)
            {
                if (pinnedRow >= 0) pinnedAnchor = dateTargets.Find(target => target.row == pinnedRow).anchor;
                if (pinnedAnchor == null) restoreOffset = oldOffset;
            }
            ResizePhotos();
            UpdateLayoutPosition();
        }

        private void AddDateAnchor(VisualElement item, DateTime time)
        {
            if (!indexedDays.Add(time.Date)) return;
            string label = time.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture);
            var divider = new Label(label);
            divider.AddToClassList("chat-date-divider");
            item.Insert(0, divider);
            dateTargets.Add((time.Date, messages.childCount - 1, label, divider));
        }

        private VisualElement AddMessage(ContactDefinition contact, bool fromPlayer, string time)
        {
            var item = new VisualElement(); item.AddToClassList("message"); item.EnableInClassList("player", fromPlayer);
            var header = new VisualElement(); header.AddToClassList("message-header");
            if (!fromPlayer) header.Add(new Label(contact.Name));
            var timestamp = new Label(time);
            timestamp.AddToClassList("message-timestamp");
            header.Add(timestamp); item.Add(header);
            messages.Add(item);
            return item;
        }

        private Label AddTextMessage(ContactDefinition contact, ContactMessageNode node, DateTime sentAt, bool dateOnly = false)
        {
            var item = AddMessage(contact, node.Sender == Sender.Player,
                sentAt.ToString(dateOnly ? "yyyy.MM.dd" : "yyyy.MM.dd HH:mm", CultureInfo.InvariantCulture));
            AddDateAnchor(item, sentAt);
            var text = new Label(node.Message) { enableRichText = false };
            text.AddToClassList("message-body");
            item.Add(text);
            return text;
        }

        private void AddArchiveGap(ContactMessageNode node)
        {
            var item = new VisualElement();
            item.AddToClassList("archive-gap");
            var heading = new VisualElement();
            heading.AddToClassList("archive-gap-heading");
            var marker = new Label("[!]");
            marker.AddToClassList("archive-gap-marker");
            var title = new Label("ARCHIVE GAP");
            title.AddToClassList("archive-gap-title");
            heading.Add(marker);
            heading.Add(title);
            item.Add(heading);

            string range = $"{FormatEndpoint(node.GapStartDate)} – {FormatEndpoint(node.GapEndDate)}";
            var dates = new Label(range);
            dates.AddToClassList("archive-gap-dates");
            item.Add(dates);
            var detail = new Label("Transmission records could not be recovered.");
            detail.AddToClassList("archive-gap-detail");
            item.Add(detail);
            messages.Add(item);
            string menuRange = node.GapStartDate == node.GapEndDate ? FormatEndpoint(node.GapStartDate) : range;
            dateTargets.Add((node.GapStartDate, messages.childCount - 1, menuRange + " · Archive gap", item));

            static string FormatEndpoint(DateTime time) => time.ToString(
                time.TimeOfDay == TimeSpan.Zero ? "yyyy.MM.dd" : "yyyy.MM.dd HH:mm", CultureInfo.InvariantCulture);
        }

        private void AddPhotoMessage(GameSave save, ContactDefinition contact, ChatMessage message)
        {
            var item = AddMessage(contact, message.fromPlayer, $"{message.hour:00}:{message.minute:00}");
            if (message.sentAt != default) AddDateAnchor(item, message.sentAt);
            var frame = new VisualElement(); frame.AddToClassList("message-photos");
            var grid = new VisualElement(); grid.AddToClassList("message-photo-grid"); frame.Add(grid);
            foreach (int index in message.photoIndices)
            {
                var texture = save.photos[index].RestorePhoto().Render(192); thumbnails.Add(texture);
                var photo = new Image { image = texture, scaleMode = ScaleMode.ScaleToFit }; photo.AddToClassList("message-photo"); grid.Add(photo);
            }
            var count = new Label(message.photoIndices.Length == 0 ? "Photos removed from album" : $"{message.photoIndices.Length} photos");
            count.AddToClassList("message-photo-count"); frame.Add(count);
            foreach (string side in new[] { "top", "bottom" })
            {
                var corner = new VisualElement { pickingMode = PickingMode.Ignore }; corner.AddToClassList("photo-corner"); corner.AddToClassList(side); frame.Add(corner);
            }
            item.Add(frame); batches.Add((frame, grid, message.photoIndices.Length));
        }

        private void ResizePhotos()
        {
            float width = scroll.contentViewport.layout.width;
            if (!float.IsFinite(width) || width <= 0) return;
            float side = Mathf.Max(1, Mathf.Min(164, (width - 60) / 5 - 6));
            foreach (var batch in batches)
            {
                batch.grid.style.width = Mathf.Max(1, Math.Min(5, batch.count)) * (side + 6);
                foreach (var image in batch.grid.Children()) image.style.width = image.style.height = side;
            }
        }
        public void Clear()
        {
            afterLayout.Pause();
            ResumeManualScroll();
            followLatest = true;
            renderedContact = null;
            lastHistoryMessage = null;
            dateTargets.Clear(); indexedDays.Clear();
            messages.Clear(); batches.Clear();
            foreach (var texture in thumbnails) AnimalPhotoProcessing.Release(texture);
            thumbnails.Clear();
        }
        public void Dispose() => Clear();
    }
}
