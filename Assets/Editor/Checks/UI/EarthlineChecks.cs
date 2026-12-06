using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using AnimalGame.Animals;
using AnimalGame.Animals.Communication;
using AnimalGame.Animals.UI;
using AnimalGame.Save;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using GameMainUI = AnimalGame.MainUI.MainUI;

namespace AnimalGame.Editor
{
    public static class EarthlineChecks
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const string Output = "Assets/output/validation/earthline";
        private static int checks;
        private static void Require(bool condition, string message)
        { checks++; if (!condition) throw new InvalidOperationException(message); }

        [MenuItem("Animal Game/Validation/Run Earthline Checks")]
        public static void Run() => Run(true);

        public static void RunAssertions() => Run(false);

        public static void RunDateNavigationAssertions()
        {
            var original = SaveSystem.Current;
            var previousMain = GameMainUI.Active;
            var scene = EditorSceneManager.NewPreviewScene();
            var options = ScriptableObject.CreateInstance<ContactOptions>();
            var contacts = ScriptableObject.CreateInstance<Contacts>();
            var size = new Vector2(1280, 800);
            var target = new RenderTexture((int)size.x, (int)size.y, 0);
            PanelSettings panel = null;
            try
            {
                var day = new DateTime(2634, 7, 1);
                for (int id = 1; id <= 18; id++)
                {
                    AddMessage(options, id == 1 ? Sender.Player : Sender.Npc, $"Transmission {id}");
                    if (id > 1) options.TryConnect(id - 1, id);
                }
                options.SetHistoryEntryNode(1);
                options.SetEntryNode(18);
                options.UpdateHistory();
                for (int i = 0; i < 18; i++) options.SetHistoryDate(i, day.AddDays(i < 6 ? 0 : 5).AddMinutes(i));
                int gap = options.InsertArchiveGap(6, 7, Vector2.zero);
                options.SetArchiveGapDates(gap, day.AddDays(1), day.AddDays(4));
                contacts.contacts.Add(new ContactDefinition { contact = ContactId.Orbit, options = options });
                contacts.contacts.Add(new ContactDefinition { contact = ContactId.Elyn });
                var save = new GameSave { gameTime = day.AddDays(7) };
                var orbit = new ContactConversation { contact = ContactId.Orbit };
                orbit.messages.Add(new ChatMessage { kind = MessageKind.Text, nodeId = 18, sentAt = day.AddDays(5).AddHours(13) });
                orbit.messages.Add(new ChatMessage { kind = MessageKind.Photos, fromPlayer = true, hour = 8 });
                orbit.messages.Add(new ChatMessage { kind = MessageKind.Photos, fromPlayer = true, sentAt = day.AddDays(6) });
                save.conversations.Add(orbit);
                var elyn = new ContactConversation { contact = ContactId.Elyn };
                elyn.messages.Add(new ChatMessage { kind = MessageKind.Photos, sentAt = day.AddYears(1) });
                save.conversations.Add(elyn);
                SetCurrent(save);

                var clock = new GameObject("Date navigation clock");
                clock.SetActive(false);
                SceneManager.MoveGameObjectToScene(clock, scene);
                typeof(GameMainUI).GetProperty("Active", Flags).SetValue(null, clock.AddComponent<GameMainUI>());
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Prefabs/Resources/UI/Communication/EarthlineUI.prefab"), scene);
                var document = instance.GetComponent<UIDocument>();
                panel = Object.Instantiate(document.panelSettings);
                panel.scaleMode = PanelScaleMode.ConstantPixelSize;
                panel.targetTexture = target;
                document.panelSettings = panel;
                var ui = instance.GetComponent<EarthlineUI>();
                ui.contacts = contacts;
                ui.InitializeView();
                ui.Open();
                var root = document.rootVisualElement;
                var view = (EarthlineConversationView)typeof(EarthlineUI).GetField("conversation", Flags).GetValue(ui);
                var feedback = (ArchiveButtonFeedback)typeof(EarthlineUI).GetField("feedback", Flags).GetValue(ui);
                var feedbackTarget = typeof(ArchiveButtonFeedback).GetField("badge", Flags);
                var scroll = root.Q<ScrollView>("chat-scroll");
                void Layout() { Settle(root, size); Settle(root, size); }
                Layout();
                Require(view.DateTargetCount == 4 && view.GetDateTargetLabel(0).Contains("2634.07.01")
                    && view.GetDateTargetLabel(1).Contains("2634.07.02") && view.GetDateTargetLabel(1).Contains("2634.07.05")
                    && view.GetDateTargetLabel(1).IndexOf("gap", StringComparison.OrdinalIgnoreCase) >= 0
                    && view.GetDateTargetLabel(2).Contains("2634.07.06") && view.GetDateTargetLabel(3).Contains("2634.07.07"),
                    "Days and archive gaps are listed from oldest to newest.");
                var textBubbles = root.Query<Label>(className: "message-body").ToList();
                var outgoing = textBubbles.First(label => label.parent.ClassListContains("player")).resolvedStyle;
                var incoming = textBubbles.First(label => !label.parent.ClassListContains("player")).resolvedStyle;
                Require(outgoing.borderRightWidth == 2 && outgoing.borderLeftWidth == 0 && incoming.borderLeftWidth == 2
                    && incoming.borderRightWidth == 0 && outgoing.borderRightColor == (Color)new Color32(212, 184, 84, 255),
                    "Player messages have a yellow rule on the right and contacts have a rule on the left.");
                Require(textBubbles.All(label => label.resolvedStyle.backgroundColor == Color.black)
                    && root.Q(className: "message-photos").resolvedStyle.backgroundColor == Color.black
                    && root.Q(className: "archive-gap").resolvedStyle.backgroundColor == Color.black,
                    "Text, photos and gap notices have opaque black backgrounds over the conversation grid.");
                var photoRows = root.Q("chat-messages").Children().Where(row => row.Q(className: "message-photo-count") != null).ToArray();
                Require(photoRows.Length == 2 && photoRows[0].Q(className: "chat-date-divider") == null
                    && photoRows[1].Q(className: "chat-date-divider") != null
                    && root.Query(className: "chat-date-divider").ToList().Count == 3
                    && root.Q("dates-button").resolvedStyle.display != DisplayStyle.None && scroll.verticalScroller.highValue > 300,
                    "Legacy photos remain in a scrollable conversation, without creating a date entry.");
                var timestamps = root.Query<Label>(className: "message-timestamp").ToList();
                Require(timestamps.Count > 0 && timestamps.All(label => label.resolvedStyle.color == (Color)new Color32(212, 184, 84, 255)),
                    "History and sent message timestamps use the Earthline accent.");

                ui.Navigate(1, 0);
                ui.Navigate(-1, 0);
                Require(ui.Focus == EarthlineFocus.Chat && ui.ContactIndex == 0,
                    "Horizontal navigation leaves the conversation focused on the current contact.");
                ui.OpenDateMenu();
                Require(ui.Focus == EarthlineFocus.Dates && root.Q("date-option-latest") != null
                    && root.Q("date-option-3") != null, "The date menu offers the latest message and each dated target.");
                for (int i = 0; i <= view.DateTargetCount; i++) ui.Navigate(0, 1);
                ui.Navigate(0, -1);
                Require(feedbackTarget.GetValue(feedback) == root.Q("date-option-0"),
                    "Changing the selected date pulses that row.");
                ui.Confirm(); Layout();
                Require(ui.Focus == EarthlineFocus.Chat && scroll.scrollOffset.y < 45,
                    "Confirming the oldest day focuses the chat at its first message.");
                scroll.scrollOffset = new Vector2(0, 80);
                ui.OpenDateMenu(); ui.Navigate(0, 1); ui.CloseDateMenu(); Layout();
                Require(ui.Focus == EarthlineFocus.Chat && Mathf.Abs(scroll.scrollOffset.y - 80) < 3,
                    "Cancelling a date selection preserves the reading position.");
                view.Render(save, contacts.contacts[0], save.gameTime); Layout();
                Require(Mathf.Abs(scroll.scrollOffset.y - 80) < 3, "Refreshing history preserves the manually scrolled position.");
                view.JumpToDateTarget(1); Layout();
                var gapRow = root.Q(className: "archive-gap");
                Require(Mathf.Abs(gapRow.worldBound.yMin - scroll.contentViewport.worldBound.yMin) < 35,
                    "The gap entry lands on its system notice.");
                ui.OpenDateMenu();
                for (int i = 0; i <= view.DateTargetCount; i++) ui.Navigate(0, 1);
                ui.Confirm(); Layout();
                Require(view.AtBottom, "Latest message returns to the bottom of the conversation.");
                ui.OpenDateMenu(); ui.SelectContact(1); Layout();
                Require(view.DateTargetCount == 1 && view.GetDateTargetLabel(0).Contains("2635.07.01")
                    && ui.Focus == EarthlineFocus.Chat && root.Q("dates-button").resolvedStyle.display == DisplayStyle.None,
                    "Switching contacts closes the menu, discards the old dates and hides the single-day date button.");
                ui.OpenDateMenu();
                Require(ui.Focus == EarthlineFocus.Chat, "A single-day contact cannot open the date list by shortcut.");
                ui.Close();
                Require(!feedback.IsPlaying, "Closing Earthline stops the shared pulse.");
                Debug.Log("EARTHLINE DATE NAVIGATION CHECKS PASSED.");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                if (panel != null) Object.DestroyImmediate(panel);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(contacts);
                Object.DestroyImmediate(options);
                typeof(GameMainUI).GetProperty("Active", Flags).SetValue(null, previousMain);
                SetCurrent(original);
            }
        }

        public static void RunCommunicationMinuteAssertions()
        {
            string path = AssetDatabase.GenerateUniqueAssetPath("Assets/CommunicationMinuteCheck.asset");
            var options = ScriptableObject.CreateInstance<ContactOptions>();
            var window = ScriptableObject.CreateInstance<EditorWindow>();
            try
            {
                int entry = AddMessage(options, Sender.Npc, "Transmission");
                options.SetHistoryEntryNode(entry);
                options.UpdateHistory();
                var day = new DateTime(2634, 7, 26);
                options.SetHistoryDate(0, day.AddHours(8).AddSeconds(31));
                int gap = options.AddArchiveGap(Vector2.zero);
                var start = day.AddHours(9).AddMinutes(45);
                var end = start.AddMinutes(37);
                options.SetArchiveGapDates(gap, start.AddSeconds(58), end.AddSeconds(12));
                bool reversed = false;
                try { options.SetArchiveGapDates(gap, end, start); }
                catch (ArgumentException) { reversed = true; }
                Require(reversed && options.GetNode(gap).GapStartDate == start && options.GetNode(gap).GapEndDate == end,
                    "A gap stores both endpoints to the minute and rejects an inverted range on the same day.");
                AssetDatabase.CreateAsset(options, path);

                window.ShowUtility();
                var history = new ContactOptionsHistoryView();
                window.rootVisualElement.Add(history);
                history.Load("ORBIT", options);
                var field = history.Q<TextField>();
                Require(field.value == "2634-07-26 08:00", "A saved history row displays just the date and minute.");
                field.value = "9:05";
                Require(options.HistoryDates[0].GameTime == day.AddHours(9).AddMinutes(5)
                    && field.value == "2634-07-26 09:05", "A single-digit hour keeps the row's date.");
                field.value = "2634-08-01 18:29";
                var nextDay = new DateTime(2634, 8, 1);
                Require(options.HistoryDates[0].GameTime == nextDay.AddHours(18).AddMinutes(29), "A full timestamp replaces both date and minute.");
                field.value = "2634-08-02";
                nextDay = nextDay.AddDays(1);
                Require(options.HistoryDates[0].GameTime == nextDay && field.value == "2634-08-02", "A date alone still represents midnight.");
                field.value = "07:43";
                var expected = nextDay.AddHours(7).AddMinutes(43);
                field.value = "11:32:19";
                field.value = "2634-08-03 14:15:16";
                Require(options.HistoryDates[0].GameTime == expected && field.value == "2634-08-02 07:43",
                    "Two-digit hours use the current row date and inputs with seconds leave the row intact.");

                Resources.UnloadAsset(options);
                options = AssetDatabase.LoadAssetAtPath<ContactOptions>(path);
                Require(options.HistoryDates[0].GameTime == expected && options.GetNode(gap).GapStartDate == start
                    && options.GetNode(gap).GapEndDate == end, "History edits and both gap endpoints survive reloading the asset.");
                Debug.Log("EARTHLINE COMMUNICATION MINUTE CHECKS PASSED.");
            }
            finally
            {
                window.Close();
                if (!AssetDatabase.DeleteAsset(path) && options != null) Object.DestroyImmediate(options);
            }
        }

        public static void RunArchiveGapAssertions()
        {
            var options = ScriptableObject.CreateInstance<ContactOptions>();
            try
            {
                var firstDay = new DateTime(2634, 7, 26);
                var lastDay = new DateTime(2634, 10, 26);
                for (int id = 1; id <= 7; id++)
                {
                    AddMessage(options, Sender.Player, $"Transmission {id}");
                    if (id > 1) options.TryConnect(id - 1, id);
                }
                int alternate = AddMessage(options, Sender.Player, "Alternate reply");
                options.TryConnect(6, alternate);
                options.SetHistoryEntryNode(1);
                options.SetEntryNode(7);
                options.UpdateHistory();
                for (int i = 0; i < 6; i++) options.SetHistoryDate(i, firstDay.AddMinutes(i));
                options.SetHistoryDate(6, lastDay);
                var dates = options.HistoryDates.Select(date => date.GameTime).ToArray();

                int gap = options.InsertArchiveGap(6, 7, Vector2.zero);
                options.UpdateHistory();
                Require(gap == 9 && options.GetHistoryNodeIds().SequenceEqual(new[] { 1, 2, 3, 4, 5, 6, gap, 7 })
                    && options.GetNode(7).Message == "Transmission 7", "Inserting a gap keeps the original message IDs and order.");
                Require(options.HistoryDates.Select(date => date.GameTime).SequenceEqual(dates),
                    "Inserting a gap preserves every ordinary message timestamp.");
                var start = firstDay.AddDays(1).AddHours(9).AddMinutes(5);
                var end = lastDay.AddDays(-1).AddHours(13).AddMinutes(40);
                var node = options.GetNode(gap);
                options.SetArchiveGapDates(gap, start, start);
                Require(node.IsArchiveGap && node.GapStartDate == start && node.GapEndDate == start,
                    "A single-day archive gap is valid.");
                bool rejected = false;
                try { options.SetArchiveGapDates(gap, end, start); }
                catch (ArgumentException) { rejected = true; }
                Require(rejected && node.GapStartDate == start && node.GapEndDate == start,
                    "Reversed dates leave the last valid range intact.");
                options.SetArchiveGapDates(gap, start, end);

                var contact = new ContactDefinition { contact = ContactId.Orbit, options = options };
                var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                    "Assets/Prefabs/Resources/UI/Communication/Earthline.uxml").CloneTree();
                using var view = new EarthlineConversationView(root);
                view.Render(new GameSave(), contact, lastDay);
                var messages = root.Q("chat-messages").Children().ToArray();
                Require(messages.Length == 8 && messages[5].Q<Label>(className: "message-body").text == "Transmission 6"
                    && messages[7].Q<Label>(className: "message-body").text == "Transmission 7",
                    "The archive notice appears between the two original messages.");
                Require(messages[6].ClassListContains("archive-gap") && !messages[6].ClassListContains("message")
                    && !messages[6].ClassListContains("player") && messages[6].Q(className: "message-header") == null
                    && messages[6].Q<Label>(className: "archive-gap-title").text == "ARCHIVE GAP"
                    && messages[6].Q<Label>(className: "archive-gap-dates").text == "2634.07.27 09:05 – 2634.10.25 13:40",
                    "The system notice shows its own dates without a sender or message bubble.");
                Require(((Label)messages[7].Q(className: "message-header").Children().Last()).text == "2634.10.26",
                    "The following message keeps its displayed date.");
                Require(options.GetReplyNodeIds(6, TimeSpan.Zero).SequenceEqual(new[] { gap, alternate }) &&
                    options.GetReplyMessageId(gap) == 7 && options.GetReplyMessageId(alternate) == alternate,
                    "A gap leading to a choice preserves its position and shows the original reply.");
                Require(options.GetCurrentNodeId(null, out var latestHistoryTime) == 7 && latestHistoryTime == lastDay,
                    "A history gap consumes no authored timestamp when finding the timer origin.");
                Debug.Log("EARTHLINE ARCHIVE GAP CHECKS PASSED.");
            }
            finally { Object.DestroyImmediate(options); }
        }

        private static void Run(bool captureScreenshots)
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Earthline checks run in Edit Mode.");
            checks = 0;
            AnimalArchiveAssets.Initialize();
            var original = SaveSystem.Current;
            string testSave = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".bin");
            var originalMain = GameMainUI.Active;
            float timeScale = Time.timeScale;
            var cursorLock = UnityEngine.Cursor.lockState;
            Scene scene = EditorSceneManager.NewPreviewScene();
            GameObject instance = null, clockObject = null;
            RenderTexture target = null;
            PanelSettings panel = null;
            Contacts testContacts = null;
            ContactOptions dialogue = null;
            try
            {
                if (captureScreenshots) Directory.CreateDirectory(Output);
                RunDateNavigationAssertions();
                RunCommunicationMinuteAssertions();
                RunArchiveGapAssertions();
                SetCurrent(Fixture(true));
                CheckMessages(testSave);
                SetCurrent(new GameSave());
                CheckOpeningDialogue(testSave);
                SetCurrent(Fixture());
                clockObject = new GameObject("Earthline clock fixture"); clockObject.SetActive(false);
                SceneManager.MoveGameObjectToScene(clockObject, scene);
                var clock = clockObject.AddComponent<GameMainUI>();
                SaveSystem.Current.gameTime = new DateTime(2026, 11, 4, 19, 12, 17);
                typeof(GameMainUI).GetProperty("Active", Flags).SetValue(null, clock);
                instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Prefabs/Resources/UI/Communication/EarthlineUI.prefab"), scene);
                var document = instance.GetComponent<UIDocument>();
                panel = Object.Instantiate(document.panelSettings);
                panel.scaleMode = PanelScaleMode.ConstantPixelSize;
                target = new RenderTexture(1920, 1080, 24); target.Create();
                panel.targetTexture = target; document.panelSettings = panel;
                var ui = instance.GetComponent<EarthlineUI>();
                Require(ui.contacts.contacts.Select(c => c.Name).SequenceEqual(new[] { "Elyn", "ORBIT" }),
                    "The contact list shows Elyn first and ORBIT second.");
                Require(ui.contacts.contacts.All(c => c.options != null),
                    "ORBIT and Elyn have editable dialogue assets.");
                testContacts = Object.Instantiate(ui.contacts);
                testContacts.contacts.InsertRange(0, new[] {
                    new ContactDefinition { contact = ContactId.Lin },
                    new ContactDefinition { contact = ContactId.Mara },
                    new ContactDefinition { contact = ContactId.CrewLounge }
                });
                dialogue = CreateMaraDialogue();
                testContacts.contacts[1].options = dialogue;
                ui.contacts = testContacts;
                ui.InitializeView();
                var root = document.rootVisualElement;
                ui.Open(); Settle(root, new Vector2(1920, 1080));
                Require(EarthlineUI.BlocksGameplay && GameMainUI.BlocksGameplay && Time.timeScale == 0,
                    "Opening Earthline pauses and blocks gameplay.");
                var contactsHeading = root.Q<Label>("contacts-heading");
                Require(contactsHeading.text == "Contacts"
                    && Mathf.Abs(contactsHeading.worldBound.xMin - root.Q("contact-portrait").worldBound.xMin) < .5f,
                    "The Contacts heading starts at the left edge of the portrait.");
                Require(ui.Focus == EarthlineFocus.Chat, "Opening focuses the conversation.");
                var contactRows = root.Q<ScrollView>("contacts-list");
                string[] UnreadContacts() => contactRows.Children()
                    .Where(row => row.Q<Label>(className: "contact-unread").resolvedStyle.display != DisplayStyle.None)
                    .Select(row => row.Q<Label>(className: "contact-item-name").text).ToArray();
                Require(contactRows.Children().All(row => row.Q<Label>(className: "contact-unread") is { text: "*", pickingMode: PickingMode.Ignore }),
                    "Each channel has a separate asterisk that leaves pointer input to its row.");
                Require(UnreadContacts().SequenceEqual(new[] { "Mara", "Crew lounge", "Elyn", "ORBIT" }),
                    "Opening the default channel clears its asterisk and leaves the other channels unread.");
                ui.SelectContact(2);
                Settle(root, new Vector2(1920, 1080));
                Require(UnreadContacts().SequenceEqual(new[] { "Mara", "Elyn", "ORBIT" }),
                    "Opening Crew lounge clears only its asterisk.");
                ui.Navigate(0, -1);
                Require(ui.ContactIndex == 2, "Down stays in the current conversation.");
                ui.SelectContact(3);
                Require(root.Q<Label>("conversation-name").text == "Elyn", "Elyn follows Crew lounge.");
                ui.SelectContact(4);
                Require(root.Q<Label>("conversation-name").text == "ORBIT", "ORBIT follows Elyn.");
                Settle(root, new Vector2(1920, 1080));
                var chatScroll = root.Q<ScrollView>("chat-scroll");
                Require(chatScroll.verticalScroller.highValue > 0 && chatScroll.scrollOffset.y < 1,
                    "The first visit to ORBIT opens at the top of its history.");
                Require(!root.Q<Button>("contact-next").enabledSelf && root.Q<Button>("contact-previous").enabledSelf,
                    "Next Contact is disabled on the final contact.");
                ui.SelectContact(3);
                ui.Close();
                SetCurrent(ReloadExplicitSave(testSave));
                ui.Open(); Settle(root, new Vector2(1920, 1080));
                Require(UnreadContacts().SequenceEqual(new[] { "Mara" }),
                    "Reopening after a save reload shows an asterisk only for the channel never opened.");
                ui.SelectContact(4);
                Settle(root, new Vector2(1920, 1080));
                Require(chatScroll.scrollOffset.y >= chatScroll.verticalScroller.highValue - 2 && chatScroll.verticalScroller.highValue > 0,
                    "After reloading the save, revisiting ORBIT opens at the latest message.");
                ui.SelectContact(0);
                Require(!root.Q<Button>("contact-previous").enabledSelf && root.Q<Button>("contact-next").enabledSelf,
                    "Previous Contact is disabled on the first contact.");
                ui.SelectContact(1);
                var historyLabels = root.Q("chat-messages").Query<Label>(className: "message-body").ToList();
                Require(historyLabels.Select(label => label.text).SequenceEqual(new[] {
                    "Earlier transmission", "Second transmission", "Opening transmission" }),
                    "History follows the first child through the ordinary entry.");
                var historyTimes = root.Q("chat-messages").Children().Select(item => item.Q(className: "message-header").Children().Last())
                    .Cast<Label>().Select(label => label.text);
                Require(historyTimes.SequenceEqual(new[] { "2026.10.01 05:30", "2026.10.03 06:45",
                    GameSave.InitialGameTime.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture) }),
                    "History displays authored hours and minutes and shows the midnight fallback as a date only.");
                Require(SaveSystem.Current.conversations.Single(thread => thread.contact == ContactId.Mara).messages.Count == 0,
                    "Opening the channel records the visit without copying its authored history into the save.");
                ui.Navigate(1, 0); Require(ui.Focus == EarthlineFocus.Chat, "Right keeps the conversation focused.");
                Require(contactRows[1].ClassListContains("current"), "The current contact stays highlighted while reading.");
                root.Q<ScrollView>("chat-scroll").scrollOffset = new Vector2(0, Math.Max(0, root.Q<ScrollView>("chat-scroll").verticalScroller.highValue));
                ui.Navigate(0, -1); Require(ui.Focus == EarthlineFocus.Replies && ui.ReplyIndex == 0, "Down at chat bottom focuses the first reply.");
                ui.Navigate(0, -1); Require(ui.ReplyIndex == 1, "Down selects another reply.");
                ui.Navigate(0, 1); ui.Navigate(0, 1); Require(ui.Focus == EarthlineFocus.Chat, "Up from the first reply returns to chat.");
                Require(!root.Q("reply-0").ClassListContains("reply-selected"), "Replies have no selection without focus.");
                Require(root.Q<Button>("reply-2").text.Contains("Third reply") && !root.Q<Button>("reply-2").text.Contains("Fourth reply"),
                    "The reply UI shows at most the first three children.");
                ui.Navigate(0, -1); ui.Confirm();
                var conversation = SaveSystem.Current.conversations.Single(thread => thread.contact == ContactId.Mara);
                Require(conversation.messages.Single().nodeId == 4 && root.Q<Button>("reply-0").text.Contains("Follow-up"),
                    "Sending a player message records its node and presents consecutive player replies.");
                ui.Confirm();
                Require(conversation.messages.Count == 2, "A player reply sends only the selected message.");
                PollAt(18, -.25d);
                Require(conversation.messages.Count == 2, "Polling before one real second does not advance the dialogue.");
                PollAt(18);
                Require(conversation.messages.Count == 2, "An NPC message waits for every timer on its edge.");
                PollAt(19);
                Require(conversation.messages.Select(message => message.nodeId).SequenceEqual(new[] { 4, 8, 9, 10 })
                    && conversation.messages.Select(message => message.sentAt.Second).SequenceEqual(new[] { 17, 17, 19, 19 }),
                    "A timed NPC message arrives at the threshold together with its unconditional follow-up.");
                PollAt(20);
                Require(root.Q<Button>("reply-0").style.display.value == DisplayStyle.None,
                    "An ineligible reply stays hidden.");
                PollAt(21);
                Require(root.Q<Button>("reply-0").text.Contains("Continue later") && root.Q<Button>("reply-1").style.display.value == DisplayStyle.None,
                    "The active conversation shows a reply when its timer reaches the threshold.");
                Require(root.Q<Label>("conversation-date").text == "2026.11.04", "Header uses the in-game date.");
                ui.OpenPhotoPicker(); Settle(root, new Vector2(1920, 1080));
                var picker = (EarthlinePhotoPicker)typeof(EarthlineUI).GetField("picker", Flags).GetValue(ui);
                Require(ui.Focus == EarthlineFocus.Photos && picker.AvailableCount == 26, "Picker exclusively focuses all unsent photos.");
                Require(root.Q("conversation-panel").resolvedStyle.display == DisplayStyle.None, "Picker hides chat and replies.");
                ui.SelectContact(2); Require(ui.ContactIndex == 1, "Photo picker prevents background contact changes.");
                ui.Navigate(0, -1); ui.Navigate(0, -1); ui.Navigate(0, -1);
                Require(picker.Highlighted == 12 && picker.TopRow == 1, "Moving below twelve photos advances exactly one row.");
                Require(root.Q("picker-tiles").childCount == 12, "Only three rows of four photos are rendered.");
                Require(root.Q<Label>(className: "picker-number").text == "005", "Photo numbering belongs to the filtered picker.");
                ui.Confirm(); Require(picker.SelectedCount == 1, "A toggles the highlighted photo.");
                picker.ToggleAll(); Require(picker.SelectedCount == 26, "Y selects every unsent photo, including offscreen rows.");
                picker.ToggleAll(); Require(picker.SelectedCount == 0, "Y deselects all photos.");
                ui.Confirm(); ui.SendSelectedPhotos(); Settle(root, new Vector2(1920, 1080));
                Require(ui.Focus == EarthlineFocus.Chat && SaveSystem.Current.photos[12].sent, "Sending closes the picker and marks the photo sent.");
                var sharedMessage = ReloadExplicitSave(testSave).conversations.Single(thread => thread.contact == ContactId.Mara).messages.Last();
                Require(sharedMessage.photoIndices.Single() == 12 && sharedMessage.sentAt == SaveSystem.CurrentGameTime && sharedMessage.second == 21,
                    "The photograph, send day and send seconds survive the binary reload.");
                Require(root.Q("chat-messages").Children().Skip(3)
                    .Select(item => ((Label)item.Q(className: "message-header").Children().Last()).text)
                    .SequenceEqual(new[] { "2026.11.04 19:12", "2026.11.04 19:12", "2026.11.04 19:12", "2026.11.04 19:12", "19:12" }),
                    "Earthline displays text and photo send times to the minute.");
                Require(dialogue.GetCurrentNodeId(conversation) == 10, "Sharing photos preserves the current dialogue node.");
                SaveSystem.SharePhotos(ContactId.Mara, new[] { 0, 1, 2, 3, 4, 5, 6 }, new DateTime(2026, 11, 4, 19, 14, 0));
                Settle(root, new Vector2(1920, 1080));
                var scroller = root.Q<ScrollView>("chat-scroll");
                Require(scroller.verticalScroller.worldBound.x < scroller.contentViewport.worldBound.x, "Chat scrollbar sits on the left.");
                Require(root.Query(className: "message-photo").ToList().Count == 8, "Photo batches render every shared image.");
                scroller.scrollOffset = new Vector2(0, Mathf.Max(0, scroller.verticalScroller.highValue));
                Settle(root, new Vector2(1920, 1080));
                if (captureScreenshots) Capture(root, target, "earthline-chat.png");
                ui.OpenPhotoPicker(); Settle(root, new Vector2(1920, 1080));
                Require(picker.AvailableCount == 18, "Every previously sent photo is excluded across contacts.");
                foreach (var tile in root.Q("picker-tiles").Children())
                {
                    var picture = tile.Q(className: "picker-picture");
                    Require(Mathf.Abs(picture.layout.width - picture.layout.height) <= 1.1f, "Picker image frames stay square: " + picture.layout.size);
                    Require(tile.worldBound.yMax <= root.Q<ScrollView>("picker-scroll").contentViewport.worldBound.yMax + 1,
                        "All twelve photo cards fit the visible picker.");
                }
                if (captureScreenshots) Capture(root, target, "earthline-photos.png");
                ui.ClosePhotoPicker(); Require(ui.Focus == EarthlineFocus.Chat, "B returns from picker to chat.");
                ui.Close(); Require(!EarthlineUI.BlocksGameplay && Time.timeScale == timeScale, "Closing restores gameplay and the original time scale.");
                if (captureScreenshots) File.WriteAllText(Path.Combine(Output, "checks.txt"), $"PASS: {checks} Earthline assertions.\n");
                Debug.Log($"EARTHLINE CHECKS PASSED: {checks} assertions.");

                void PollAt(int second, double offset = 0)
                {
                    SaveSystem.Current.gameTime = new DateTime(2026, 11, 4, 19, 12, second);
                    double due = (double)typeof(EarthlineUI).GetField("nextConversationUpdate", Flags).GetValue(ui);
                    typeof(EarthlineUI).GetMethod("PollConversation", Flags).Invoke(ui, new object[] { due + offset });
                }
            }
            finally
            {
                if (instance != null) Object.DestroyImmediate(instance);
                if (clockObject != null) Object.DestroyImmediate(clockObject);
                if (testContacts != null) Object.DestroyImmediate(testContacts);
                if (dialogue != null) Object.DestroyImmediate(dialogue);
                if (panel != null) Object.DestroyImmediate(panel);
                if (target != null) { target.Release(); Object.DestroyImmediate(target); }
                EditorSceneManager.ClosePreviewScene(scene);
                typeof(GameMainUI).GetProperty("Active", Flags).SetValue(null, originalMain);
                SetCurrent(original);
                File.Delete(testSave);
                Time.timeScale = timeScale; UnityEngine.Cursor.lockState = cursorLock;
            }
        }

        private static GameSave Fixture(bool singleSpecies = false)
        {
            var save = new GameSave();

            for (int i = 0; i < 26; i++)
            {
                var species = i % 2 == 0 ? AnimalSpecies.AmericanBison : AnimalSpecies.PileatedWoodpecker;
                var entry = AnimalArchiveAssets.Active.Photos[species];
                var source = entry.States[0].Photos[0].Image;
                float side = Math.Min(source.width, source.height);
                var photo = new AnimalPhoto(source, new Rect(0, 0, side / source.width, side / source.height), 1,
                    new PhotoCaptureSettings("camera", "Field camera", new BasicPhotoRenderSnapshot("basic", 1, i, i == 0 ? 0 : 1)));
                var record = AnimalPhotoRecord.Capture(AnimalArchiveChecks.Snapshot(photo, new DateTime(2026, 11, 4, 18, i, 0)));
                record.species = singleSpecies ? AnimalSpecies.AmericanBison : species; record.displayName = entry.DisplayName; record.scientificName = entry.ScientificName; record.regionName = AnimalArchiveAssets.Active.Info[species].Region; save.photos.Add(record);
            }
            save.speciesProgress = save.photos.GroupBy(p => p.species).Select(group => new SpeciesProgress {
                species = group.Key, recognition = group.Sum(p => p.recognitionValue) }).ToList();
            return save;
        }

        private static GameSave ReloadExplicitSave(string path)
        {
            SaveSystem.WriteTo(path, SaveSystem.Current);
            return SaveSystem.ReadSave(path);
        }

        private static void CheckMessages(string testSave)
        {
            var save = SaveSystem.Current;
            SaveSystem.WriteTo(testSave, save);
            byte[] before = File.ReadAllBytes(testSave);
            var catalogRoot = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/Prefabs/Resources/UI/AnimalCatalog/AnimalArchive.uxml").CloneTree();
            var catalog = new CatalogView(catalogRoot);
            catalog.Render(AnimalSpecies.AmericanBison);
            Require(catalogRoot.Q<Label>("catalog-name").text == AnimalArchiveAssets.Active.Photos[AnimalSpecies.AmericanBison].DisplayName,
                "Captured photographs identify the species before uploading.");
            var progress = save.Progress(AnimalSpecies.AmericanBison);
            int recognitionBeforeUpload = progress.recognition;
            Require(progress.Tier == 3 && progress.sentPhotos == 0, "Capture recognition unlocks all tiers without uploading.");
            var time = new DateTime(2026, 11, 4, 19, 11, 38);
            var options = ScriptableObject.CreateInstance<ContactOptions>();
            try
            {
                int entry = AddMessage(options, Sender.Npc, "Opening");
                int reply = AddMessage(options, Sender.Player, "Hello from Earth.");
                options.SetEntryNode(entry);
                options.TryConnect(entry, reply);
                SaveSystem.AdvanceConversation(new ContactDefinition { contact = ContactId.Lin, options = options }, time, reply);
            }
            finally { Object.DestroyImmediate(options); }
            SaveSystem.SharePhotos(ContactId.Lin, new[] { 0 }, time);
            Require(progress.recognition == recognitionBeforeUpload && progress.sentPhotos == 1, "Uploading marks a photo sent without granting recognition again.");
            catalog.Render(AnimalSpecies.AmericanBison);
            Require(catalogRoot.Q<Label>("catalog-name").text == AnimalArchiveAssets.Active.Photos[AnimalSpecies.AmericanBison].DisplayName
                && !catalogRoot.Q<Label>("classification").text.Contains("More Photos Required"), "Uploading preserves captured species unlocks.");
            bool rejected = false;
            try { SaveSystem.SharePhotos(ContactId.Mara, new[] { 0 }, time); }
            catch (InvalidOperationException) { rejected = true; }
            Require(rejected && save.conversations.Count == 1, "A photograph cannot be uploaded to a second contact.");
            SaveSystem.SharePhotos(ContactId.Mara, Enumerable.Range(1, 6).ToArray(), time);
            Require(progress.Tier == 3 && progress.recognition == recognitionBeforeUpload, "Sharing color photos does not grant recognition again.");
            catalog.Render(AnimalSpecies.AmericanBison);
            Require(!catalogRoot.Q<Label>("classification").text.Contains("More Photos Required") && !catalogRoot.Q<Label>("lifespan").text.Contains("More Photos Required"),
                "All fields remain unlocked after sharing.");
            SaveSystem.SharePhotos(ContactId.CrewLounge, Enumerable.Range(7, 14).ToArray(), time);
            Require(progress.Tier == 3 && progress.recognition == recognitionBeforeUpload, "Further uploads preserve recognition.");
            catalog.Render(AnimalSpecies.AmericanBison);
            Require(catalogRoot.Q<Label>("lifespan").text != "More Photos Required", "Further uploads preserve the lifespan unlock.");
            Require(File.ReadAllBytes(testSave).SequenceEqual(before), "Dialogue and photo sharing leave the saved snapshot untouched.");
            var loaded = ReloadExplicitSave(testSave);
            var savedText = loaded.conversations[0].messages[0];
            Require(loaded.conversations.Count == 3 && savedText.kind == MessageKind.Text && savedText.nodeId == 2 && savedText.sentAt == time,
                "Contact threads, node IDs and full text timestamps round-trip.");
            var message = loaded.conversations[2].messages[0];
            Require(message.fromPlayer && message.hour == 19 && message.minute == 11 && message.second == 38
                && message.photoIndices.SequenceEqual(Enumerable.Range(7, 14)),
                "Photo message ownership, time and indices round-trip.");
            string lastId = save.photos[20].id;
            SaveSystem.DeletePhoto(save.photos[1].id);
            Require(save.conversations[1].messages[0].photoIndices.SequenceEqual(Enumerable.Range(1, 5)), "Deleting a shared photo removes it and remaps subsequent indices.");
            Require(save.photos[save.conversations[2].messages[0].photoIndices.Last()].id == lastId, "Photo deletion preserves the identity of remaining historical attachments.");
            Require(ReloadExplicitSave(testSave).photos.Count == 25, "Remapped photo messages remain readable after saving.");
            string legacy = Path.GetTempFileName();
            try
            {
                using (var writer = new BinaryWriter(File.Create(legacy)))
                { writer.Write(0x41475356); writer.Write(1); writer.Write(0); writer.Write(0); }
                Require(SaveSystem.ReadSave(legacy).conversations.Count == 0, "Version-one binary saves still load with empty conversations.");
                using (var writer = new BinaryWriter(File.Create(legacy)))
                {
                    writer.Write(0x41475356); writer.Write(4); writer.Write(0); writer.Write(0);
                    writer.Write(1); writer.Write((int)ContactId.Lin); writer.Write(2);
                    writer.Write(true); writer.Write(19); writer.Write(11); writer.Write((int)MessageKind.Text);
                    writer.Write(true); writer.Write("A v4 text message without a node.");
                    writer.Write(true); writer.Write(19); writer.Write(12); writer.Write((int)MessageKind.Photos); writer.Write(0);
                    writer.Write(time.Ticks);
                }
                var migrated = SaveSystem.ReadSave(legacy);
                var migratedPhoto = migrated.conversations.Single().messages.Single();
                Require(migrated.gameTime == GameSave.InitialGameTime + time.TimeOfDay && migratedPhoto.kind == MessageKind.Photos
                    && migratedPhoto.hour == 19 && migratedPhoto.minute == 12 && migratedPhoto.second == 0,
                    "V4 migration preserves the time of day and the photo message, with zero send seconds.");

                var storyTime = GameSave.InitialGameTime.AddDays(2) + time.TimeOfDay;
                // Both v9 layouts consume these photo fields in full, but assign different seconds and attachments.
                CheckPhotoMessageMigration(legacy, 9, time, 2, GameSave.InitialGameTime + time.TimeOfDay);
                CheckPhotoMessageMigration(legacy, 9, new DateTime(2660, 8, 6) + time.TimeOfDay, null, storyTime);
                CheckPhotoMessageMigration(legacy, 12, storyTime, null, storyTime);
            }
            finally { File.Delete(legacy); }
        }

        private static void CheckPhotoMessageMigration(string path, int version, DateTime savedTime, int? seconds, DateTime expectedTime)
        {
            var photos = SaveSystem.Current.photos;
            using (var writer = new BinaryWriter(File.Create(path)))
            {
                writer.Write(0x41475356); writer.Write(version);
                writer.Write(2);
                // Photo records have the same layout in all three formats.
                var writePhoto = typeof(SaveSystem).GetMethod("WritePhoto", Flags);
                writePhoto.Invoke(null, new object[] { writer, photos[0] });
                writePhoto.Invoke(null, new object[] { writer, photos[1] });
                writer.Write(0); // species progress
                writer.Write(1); writer.Write((int)ContactId.Mara); writer.Write(1);
                writer.Write((int)MessageKind.Photos); writer.Write(true); writer.Write(19); writer.Write(12);
                if (seconds.HasValue) writer.Write(seconds.Value);
                writer.Write(1); writer.Write(0); // one attachment, referencing the first photo
                writer.Write(savedTime.Ticks);
                writer.Write(1); writer.Write("WX-04"); // synced stations
                writer.Write(0); // retired power records
                writer.Write(0); // ruin discoveries
                writer.Write(1); writer.Write("WX-05"); // completed repair tutorials
                if (version == 12)
                {
                    writer.Write(true); // first tower raven flyover
                    writer.Write(1); writer.Write("WX-04"); // viewed communications
                }
            }

            for (int load = 0; load < 2; load++)
            {
                var save = SaveSystem.ReadSave(path);
                var conversation = save.conversations.Single();
                var message = conversation.messages.Single();
                Require(conversation.contact == ContactId.Mara && message.kind == MessageKind.Photos && message.fromPlayer
                    && message.sentAt == default && message.hour == 19 && message.minute == 12 && message.second == seconds.GetValueOrDefault()
                    && message.photoIndices.Single() == 0 && save.photos[0].id == photos[0].id,
                    $"V{version} preserves the photo timestamp and attachment on load {load + 1} (stored seconds: {seconds.HasValue}).");
                Require(save.gameTime == expectedTime && save.syncedStationIds.Single() == "WX-04"
                    && save.completedRepairTutorialIds.Single() == "WX-05" && save.playedFirstTowerRavenFlyover == (version == 12)
                    && save.viewedStationCommunicationsIds.SequenceEqual(version == 12 ? new[] { "WX-04" } : Array.Empty<string>()),
                    $"V{version} preserves the story clock and station progress on load {load + 1} (stored seconds: {seconds.HasValue}).");
            }
        }

        private static ContactOptions CreateMaraDialogue()
        {
            var options = ScriptableObject.CreateInstance<ContactOptions>();
            AddMessage(options, Sender.Npc, "Earlier transmission");
            AddMessage(options, Sender.Npc, "Second transmission");
            AddMessage(options, Sender.Npc, "Opening transmission");
            AddMessage(options, Sender.Player, "First reply");
            AddMessage(options, Sender.Player, "Second reply");
            AddMessage(options, Sender.Player, "Third reply");
            AddMessage(options, Sender.Player, "Fourth reply");
            AddMessage(options, Sender.Player, "Follow-up");
            AddMessage(options, Sender.Npc, "First response");
            AddMessage(options, Sender.Npc, "Second response");
            AddMessage(options, Sender.Player, "Continue later");
            options.SetEntryNode(3);
            options.SetHistoryEntryNode(1);
            options.TryConnect(1, 2);
            options.UpdateHistory();
            options.SetHistoryDate(0, new DateTime(2026, 10, 1, 5, 30, 14));
            options.SetHistoryDate(1, new DateTime(2026, 10, 3, 6, 45, 29));
            Require(options.HistoryDates[0].GameTime == new DateTime(2026, 10, 1, 5, 30, 0)
                && options.HistoryDates[1].GameTime == new DateTime(2026, 10, 3, 6, 45, 0),
                "Authored history retains the entered minute and discards seconds.");
            options.TryConnect(2, 3);
            for (int reply = 4; reply <= 7; reply++) options.TryConnect(3, reply);
            options.TryConnect(4, 8);
            options.TryConnect(8, 9);
            options.TryConnect(9, 10);
            options.TryConnect(10, 11);
            AddTimer(options.FindEdge(8, 9), 1);
            AddTimer(options.FindEdge(8, 9), 2);
            AddTimer(options.FindEdge(10, 11), 2);
            return options;
        }

        private static void CheckOpeningDialogue(string testSave)
        {
            var options = ScriptableObject.CreateInstance<ContactOptions>();
            try
            {
                AddMessage(options, Sender.Npc, "Hidden entry");
                AddMessage(options, Sender.Npc, "First message");
                AddMessage(options, Sender.Npc, "Next message");
                AddMessage(options, Sender.Player, "Player choice");
                options.SetEntryNode(1);
                options.TryConnect(1, 2);
                options.TryConnect(1, 4);
                options.TryConnect(2, 3);
                options.TryConnect(3, 4);
                var contact = new ContactDefinition { contact = ContactId.Lin, options = options };
                var time = new DateTime(2026, 11, 4, 19, 12, 17);
                var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                    "Assets/Prefabs/Resources/UI/Communication/Earthline.uxml").CloneTree();
                using var view = new EarthlineConversationView(root);
                view.Render(SaveSystem.Current, contact, time);
                Require(!root.Q("chat-messages").Query<Label>(className: "message-body").ToList().Any(),
                    "An ordinary entry alone is not displayed as authored history.");
                var hasPendingMessage = typeof(SaveSystem).GetMethod("HasPendingIncomingMessage", Flags);
                bool HasPendingMessage() => (bool)hasPendingMessage.Invoke(null, new object[] { contact });
                Require(HasPendingMessage(), "A new incoming NPC turn is pending before the contact is opened.");
                Require(SaveSystem.AdvanceConversation(contact, time), "Opening delivers the unconditional NPC chain.");
                var thread = SaveSystem.Current.conversations.Single();
                Require(!HasPendingMessage() && thread.messages.Select(message => message.nodeId).SequenceEqual(new[] { 2, 3 })
                    && thread.messages.All(message => message.sentAt == time),
                    "Opening delivers both messages together, clears the reminder, and omits the hidden entry.");
                Require(!SaveSystem.AdvanceConversation(contact, time) && options.GetCurrentNodeId(thread) == 3,
                    "Reopening stops at the same player decision.");
                view.Render(SaveSystem.Current, contact, time);
                Require(root.Q("chat-messages").Query<Label>(className: "message-body").ToList()
                    .Select(label => label.text).SequenceEqual(new[] { "First message", "Next message" }),
                    "Without authored history the view reads only saved messages.");
                options.TryConnect(3, 1);
                int reply2 = AddMessage(options, Sender.Player, "Second choice");
                int reply3 = AddMessage(options, Sender.Player, "Third choice");
                int reply4 = AddMessage(options, Sender.Player, "Fourth choice");
                foreach (int reply in new[] { reply2, reply3, reply4 }) options.TryConnect(3, reply);
                AddTimer(options.FindEdge(3, 4), 5);
                Require(options.GetReplyNodeIds(3, TimeSpan.FromSeconds(4)).SequenceEqual(new[] { reply2, reply3 })
                    && options.GetReplyNodeIds(3, TimeSpan.FromSeconds(5)).SequenceEqual(new[] { 4, reply2, reply3 }),
                    "Reply filtering considers only the first three player candidates, even when one is gated.");
                Require(!SaveSystem.AdvanceConversation(contact, time.AddSeconds(4), 4),
                    "Sending rechecks the reply timer against the preceding saved text message.");
                foreach (int reply in new[] { reply2, reply3, reply4 }) options.Disconnect(3, reply);
                options.Disconnect(3, 4);
                Require(!HasPendingMessage() && !SaveSystem.AdvanceConversation(contact, time) && thread.messages.Count == 2,
                    "Reopening an NPC-only cycle does not replay the hidden anchor or earlier NPC messages.");
                options.Disconnect(3, 1);
                int incoming = AddMessage(options, Sender.Npc, "A newly available transmission");
                options.TryConnect(3, incoming);
                Require(HasPendingMessage(), "A new incoming message reactivates the reminder after the previous turn was delivered.");
                int gap = options.InsertArchiveGap(3, incoming, Vector2.zero);
                AddTimer(options.FindEdge(gap, incoming), 5);
                Require(SaveSystem.AdvanceConversation(contact, time.AddSeconds(2)) && thread.messages.Last().nodeId == gap,
                    "An unconditional gap is delivered while the next timed NPC message waits.");
                Require(!SaveSystem.AdvanceConversation(contact, time.AddSeconds(4)),
                    "The timed message remains blocked before its threshold.");
                Require(SaveSystem.AdvanceConversation(contact, time.AddSeconds(5)) &&
                    ReloadExplicitSave(testSave).conversations.Single().messages.Select(message => message.nodeId)
                        .SequenceEqual(new[] { 2, 3, gap, incoming }),
                    "An archive gap does not reset the timer, and both messages survive reloading.");
                Require(!SaveSystem.AdvanceConversation(contact, time), "Reopening the contact does not replay the delivered gap.");
                view.Render(SaveSystem.Current, contact, time);
                Require(root.Q("chat-messages").Children().ElementAt(2).ClassListContains("archive-gap"),
                    "A delivered gap uses the same system notice as an authored history gap.");
            }
            finally { Object.DestroyImmediate(options); }
        }

        private static void AddTimer(ContactEdge edge, int seconds)
        {
            edge.AddCondition();
            edge.SetConditionDuration(edge.Conditions.Count - 1, DateTime.MinValue.AddSeconds(seconds));
        }

        private static int AddMessage(ContactOptions options, Sender sender, string message)
        {
            int id = options.AddNode(sender, Vector2.zero);
            options.SetMessage(id, message);
            return id;
        }

        private static void SetCurrent(GameSave save) => typeof(SaveSystem).GetProperty("Current", Flags).SetValue(null, save);
        private static void Settle(VisualElement root, Vector2 size)
        {
            root.panel.GetType().GetMethod("Update", Flags, null, Type.EmptyTypes, null).Invoke(root.panel, null);
            root.style.width = size.x; root.style.height = size.y;
            for (int i = 0; i < 5; i++) root.panel.GetType().GetMethod("ValidateLayout", Flags).Invoke(root.panel, null);
        }
        private static void Capture(VisualElement root, RenderTexture target, string filename)
        {
            var previous = RenderTexture.active;
            Texture2D image = null;
            try
            {
                RenderTexture.active = target; GL.Clear(true, true, Color.black);
                Type type = root.panel.GetType();
                root.MarkDirtyRepaint();
                for (int i = 0; i < 2; i++)
                {
                    type.GetMethod("Repaint", Flags, null, new[] { typeof(Event) }, null).Invoke(root.panel, new object[] { new Event { type = EventType.Repaint } });
                    type.GetMethod("Render", Flags, null, Type.EmptyTypes, null).Invoke(root.panel, null);
                }
                RenderTexture.active = target;
                image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
                Require(image.GetPixels32().Count(p => p.r > 120 || p.g > 120 || p.b > 120) > 1000, "Preview contains rendered Earthline UI: " + filename);
                File.WriteAllBytes(Path.Combine(Output, filename), image.EncodeToPNG());
            }
            finally { if (image != null) Object.DestroyImmediate(image); RenderTexture.active = previous; }
        }
    }
}
