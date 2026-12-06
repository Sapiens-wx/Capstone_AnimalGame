using System;
using System.Collections.Generic;
using System.IO;
using AnimalGame.Animals.UI;
using AnimalGame.Interaction;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using AnimalGame.World;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;
using GameMainUI = AnimalGame.MainUI.MainUI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AnimalGame.Animals.Communication
{
    public enum EarthlineFocus { Chat, Replies, Photos, Dates }

    [DefaultExecutionOrder(420)]
    [RequireComponent(typeof(UIDocument))]
    public sealed partial class EarthlineUI : MonoBehaviour
    {
        private const float ElynReadDwellSeconds = .75f;
        public Contacts contacts;
        public static bool BlocksGameplay { get; private set; }
        internal bool IsOpen => isOpen;
        internal bool HasPendingIncomingMessages => contacts.contacts.Exists(SaveSystem.HasPendingIncomingMessage);
        public EarthlineFocus Focus { get; private set; }
        public int ContactIndex { get; private set; }
        public int ReplyIndex { get; private set; }
        private readonly Button[] replyButtons = new Button[ContactOptions.MaxReplies];
        private readonly List<int> replyNodeIds = new();
        private VisualElement root;
        private ArchiveButtonFeedback feedback;
        private EarthlineConversationView conversation;
        private EarthlinePhotoPicker picker;
        private ScrollView chatScroll, contactList;
        private Button previousContact, nextContact;
        private readonly List<VisualElement> contactItems = new();
        private float savedTimeScale, nextMove;
        private float elynReadElapsed;
        private double nextConversationUpdate;
        private CursorLockMode savedCursorLock;
        private Vector2 previousDirection;
        private bool isOpen;
        private CommunicationsStation connectedStation;
        private FacilityWindowTransition transition;
        private int openedFrame;
        private ContactDefinition SelectedContact => contacts.contacts[ContactIndex];
        private DateTime GameTime => GameMainUI.Active.CurrentGameTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState() => BlocksGameplay = false;
        private void Start() => InitializeView();

        public void InitializeView()
        {
            if (root != null) return;
            SaveSystem.Initialize();
            root = GetComponent<UIDocument>().rootVisualElement;
            root.style.display = DisplayStyle.None;
            root.Query<Button>().ForEach(button => button.focusable = false);
            root.RegisterCallback<NavigationMoveEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationSubmitEvent>(evt => evt.StopImmediatePropagation(), TrickleDown.TrickleDown);
            feedback = new ArchiveButtonFeedback(root);
            root.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (feedback.IsWaitingForAction) evt.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            conversation = new EarthlineConversationView(root);
            picker = new EarthlinePhotoPicker(root, badge => feedback.Pulse(badge, 1f));
            chatScroll = root.Q<ScrollView>("chat-scroll");
            InitializeDateMenu();
            contactList = root.Q<ScrollView>("contacts-list");
            previousContact = root.Q<Button>("contact-previous");
            nextContact = root.Q<Button>("contact-next");
            foreach (var contact in contacts.contacts)
            {
                var item = new VisualElement { pickingMode = PickingMode.Ignore };
                item.AddToClassList("contact-item");
                var portrait = new Image { sprite = contact.portrait, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                portrait.AddToClassList("contact-avatar"); item.Add(portrait);
                var details = new VisualElement { pickingMode = PickingMode.Ignore }; details.AddToClassList("contact-details");
                var name = new Label(contact.Name) { pickingMode = PickingMode.Ignore }; name.AddToClassList("contact-item-name"); details.Add(name);
                var profession = new Label(contact.profession) { pickingMode = PickingMode.Ignore }; profession.AddToClassList("contact-item-profession"); details.Add(profession);
                item.Add(details);
                var unread = new Label("*") { pickingMode = PickingMode.Ignore };
                unread.AddToClassList("contact-unread");
                item.Add(unread);
                contactList.Add(item); contactItems.Add(item);
            }
            for (int i = 0; i < replyButtons.Length; i++)
            {
                int index = i;
                var button = replyButtons[i] = root.Q<Button>("reply-" + i);
                button.enableRichText = false;
                button.clicked += () =>
                {
                    if (feedback.IsWaitingForAction || Focus == EarthlineFocus.Photos
                        || Focus == EarthlineFocus.Dates || index >= replyNodeIds.Count) return;
                    ReplyIndex = index;
                    SetFocus(EarthlineFocus.Replies, pulse: false);
                    ConfirmInput();
                };
            }
            BindFeedbackButton("share-photo", OpenPhotoPicker);
            BindFeedbackButton("picker-close", ClosePhotoPicker);
            BindFeedbackButton("picker-select-all", picker.ToggleAll);
            BindFeedbackButton("picker-send", SendSelectedPhotos);
            chatScroll.RegisterCallback<PointerDownEvent>(_ =>
            {
                if (!feedback.IsWaitingForAction && Focus != EarthlineFocus.Photos && Focus != EarthlineFocus.Dates)
                    SetFocus(EarthlineFocus.Chat);
            });
            SaveSystem.Changed += Refresh;
        }

        public void Open() => OpenFromStation(null, null);

        internal bool OpenFromStation(CommunicationsStation station, Vector3? socketWorld)
        {
            if (isOpen || GameMainUI.Active == null || GameMainUI.BlocksGameplay || AnimalGame.AnimalDebug.DebugUI.BlocksOtherPanels) return false;
            var bootstrap = HeightMapPlayerSceneBootstrap.inst;
            if (bootstrap != null && (bootstrap.photoMode.IsActive || bootstrap.photoResultView.IsShowing
                || AnimalGame.Tutorial.TutorialTipOverLesson.BlocksGameplayForReading(bootstrap.robotObject))) return false;
            InitializeView();
            savedTimeScale = Time.timeScale; savedCursorLock = Cursor.lockState;
            isOpen = BlocksGameplay = true; Time.timeScale = 0; Cursor.lockState = CursorLockMode.None;
            openedFrame = Time.frameCount;
            root.style.display = DisplayStyle.Flex;
            ContactIndex = Mathf.Clamp(ContactIndex, 0, contacts.contacts.Count - 1);
            ReplyIndex = 0; previousDirection = Vector2.zero; nextMove = Time.unscaledTime + .2f;
            root.Q("conversation-panel").style.display = DisplayStyle.Flex;
            root.Q("photo-picker").style.display = DisplayStyle.None;
            SetFocus(EarthlineFocus.Chat, pulse: false);
            OpenConversation();
            connectedStation = station;
            if (socketWorld.HasValue)
                transition = new FacilityWindowTransition(root, root.Q("earthline-viewport"), socketWorld.Value);
            return true;
        }

        public void Close()
        {
            if (isOpen && transition?.BlocksInput != true && CanRecordElynRead) RecordElynRead();
            feedback?.Stop();
            if (transition != null) transition.Close(FinishInteraction);
            else FinishInteraction();
        }

        internal void CloseFor(CommunicationsStation station)
        {
            if (connectedStation == station) FinishClose();
        }

        private void FinishInteraction()
        {
            if (!isOpen) return;
            CommunicationsStation station = connectedStation;
            FinishClose();
            if (station != null) station.ReportInteractionCompleted();
        }

        private void FinishClose()
        {
            if (!isOpen) return;
            CloseDateMenu(pulse: false);
            feedback.Stop();
            transition?.Dispose();
            transition = null;
            connectedStation = null;
            isOpen = BlocksGameplay = false;
            if (Time.timeScale == 0) Time.timeScale = savedTimeScale;
            Cursor.lockState = savedCursorLock;
            root.style.display = DisplayStyle.None;
            picker.Clear(); conversation.Clear();
        }

        public void SelectContact(int index)
        {
            if (!isOpen || feedback.IsWaitingForAction || Focus == EarthlineFocus.Photos) return;
            int selectedIndex = Mathf.Clamp(index, 0, contacts.contacts.Count - 1);
            if (ContactIndex == selectedIndex) return;
            CloseDateMenu(pulse: false);
            ContactIndex = selectedIndex;
            ReplyIndex = 0;
            SetFocus(EarthlineFocus.Chat, pulse: false);
            OpenConversation();
            contactList.ScrollTo(contactItems[ContactIndex]);
        }

        private void StepContact(int step) =>
            feedback.Run((step < 0 ? previousContact : nextContact).name, () => SelectContact(ContactIndex + step));

        private void OpenConversation()
        {
            elynReadElapsed = 0f;
            nextConversationUpdate = Time.unscaledTimeAsDouble + 1d;
            bool deliveredMessages = SaveSystem.OpenConversation(SelectedContact, GameTime, out bool firstVisit);
            if (!deliveredMessages) Refresh();
            if (firstVisit) conversation.JumpToStart();
        }

        private void PollConversation(double now)
        {
            if (now < nextConversationUpdate) return;
            nextConversationUpdate = now + 1d;
            var time = GameTime;
            if (SaveSystem.AdvanceConversation(SelectedContact, time)) return;
            if (Focus == EarthlineFocus.Photos) return;
            conversation.SetDate(time);
            UpdateReplies(SelectedContact, time);
            UpdateFocus();
        }

        private void Refresh()
        {
            if (!isOpen || Focus == EarthlineFocus.Photos) return;
            GameSave save = SaveSystem.Current;
            for (int i = 0; i < contactItems.Count; i++)
                contactItems[i].EnableInClassList("unread", !save.HasOpenedConversation(contacts.contacts[i].contact));

            var contact = SelectedContact;
            root.Q<Image>("contact-portrait").sprite = contact.portrait;
            root.Q<Label>("contact-name").text = contact.Name;
            root.Q<Label>("contact-profession").text = contact.profession;
            var time = GameTime;
            conversation.Render(save, contact, time);
            UpdateReplies(contact, time);
            RefreshDateMenu();
            UpdateFocus();
        }

        private void UpdateReplies(ContactDefinition contact, DateTime time)
        {
            int selectedId = Focus == EarthlineFocus.Replies && ReplyIndex < replyNodeIds.Count
                ? replyNodeIds[ReplyIndex] : 0;
            replyNodeIds.Clear();
            replyNodeIds.AddRange(SaveSystem.GetAvailableReplyNodeIds(contact, time));
            var options = contact.options;
            int selectedIndex = replyNodeIds.IndexOf(selectedId);
            ReplyIndex = selectedIndex >= 0 ? selectedIndex : Mathf.Clamp(ReplyIndex, 0, Mathf.Max(0, replyNodeIds.Count - 1));
            if (replyNodeIds.Count == 0 && Focus == EarthlineFocus.Replies) Focus = EarthlineFocus.Chat;
            for (int i = 0; i < replyButtons.Length; i++)
            {
                bool available = i < replyNodeIds.Count;
                var button = replyButtons[i];
                button.style.display = available ? DisplayStyle.Flex : DisplayStyle.None;
                button.text = available ? $"{i + 1:00}   {options.GetNode(options.GetReplyMessageId(replyNodeIds[i])).Message}" : "";
            }
        }

        private void SetFocus(EarthlineFocus focus, bool pulse = true)
        {
            bool changed = Focus != focus;
            Focus = focus;
            UpdateFocus();
            if (changed && pulse) PulseFocus();
        }

        private void PulseFocus()
        {
            if (!isOpen) return;
            VisualElement target = Focus switch
            {
                EarthlineFocus.Chat => chatScroll.verticalScroller.highValue > 0f
                    ? chatScroll.verticalScroller.Q(className: "unity-base-slider__dragger")
                    : root.Q("conversation-name"),
                EarthlineFocus.Replies => replyButtons[ReplyIndex],
                EarthlineFocus.Dates => dateRow < 0 ? latestButton : datesList[dateRow],
                _ => null
            };
            feedback.Pulse(target, Focus == EarthlineFocus.Chat ? .65f : .35f);
        }

        private void BindFeedbackButton(string name, Action action) =>
            root.Q<Button>(name).clicked += () => RunFeedbackButton(name, action);

        private void RunFeedbackButton(string name, Action action)
        {
            var button = root.Q<Button>(name);
            if (isOpen && button.enabledInHierarchy)
                feedback.Run(button.Q(className: "earthline-key"), action);
        }
        private void UpdateFocus()
        {
            bool canStep = Focus != EarthlineFocus.Photos;
            previousContact.SetEnabled(canStep && ContactIndex > 0);
            nextContact.SetEnabled(canStep && ContactIndex + 1 < contactItems.Count);
            for (int i = 0; i < contactItems.Count; i++) contactItems[i].EnableInClassList("current", i == ContactIndex);
            for (int i = 0; i < replyButtons.Length; i++)
                replyButtons[i].EnableInClassList("reply-selected", Focus == EarthlineFocus.Replies && i == ReplyIndex);
            conversation.Focus(Focus == EarthlineFocus.Chat);
        }

        public void Navigate(int x, int y)
        {
            if (Focus == EarthlineFocus.Dates) { if (y != 0) SelectDateRow(dateRow - y); return; }
            if (Focus == EarthlineFocus.Photos) { picker.Move(x, y); return; }
            if (y == 0) return;
            if (Focus == EarthlineFocus.Chat)
            {
                if (y < 0 && conversation.AtBottom && replyNodeIds.Count > 0) { ReplyIndex = 0; SetFocus(EarthlineFocus.Replies); }
                else conversation.Scroll(y);
            }
            else
            {
                if (y > 0 && ReplyIndex == 0) SetFocus(EarthlineFocus.Chat);
                else
                {
                    int next = Mathf.Clamp(ReplyIndex - y, 0, replyNodeIds.Count - 1);
                    if (next == ReplyIndex) return;
                    ReplyIndex = next;
                    UpdateFocus();
                    PulseFocus();
                }
            }
        }

        private void ConfirmInput()
        {
            if (Focus == EarthlineFocus.Replies && ReplyIndex < replyNodeIds.Count)
                feedback.Run(replyButtons[ReplyIndex], Confirm, scaleWeight: .35f);
            else Confirm();
        }

        public void Confirm()
        {
            if (!isOpen) return;
            if (Focus == EarthlineFocus.Dates) GoToDateRow(dateRow);
            else if (Focus == EarthlineFocus.Photos) picker.ToggleHighlighted();
            else if (Focus == EarthlineFocus.Replies && ReplyIndex < replyNodeIds.Count)
            {
                int id = replyNodeIds[ReplyIndex];
                ReplyIndex = 0;
                if (SaveSystem.AdvanceConversation(SelectedContact, GameTime, id)) conversation.JumpToLatest();
                else Refresh();
            }
        }

        public void OpenPhotoPicker()
        {
            if (!isOpen || Focus == EarthlineFocus.Photos || Focus == EarthlineFocus.Dates) return;
            root.Q("conversation-panel").style.display = DisplayStyle.None;
            root.Q("photo-picker").style.display = DisplayStyle.Flex;
            SetFocus(EarthlineFocus.Photos, pulse: false);
            picker.Bind(SaveSystem.Current, SelectedContact.Name);
        }
        public void ClosePhotoPicker()
        {
            if (Focus != EarthlineFocus.Photos) return;
            picker.Clear(); root.Q("photo-picker").style.display = DisplayStyle.None;
            root.Q("conversation-panel").style.display = DisplayStyle.Flex;
            SetFocus(EarthlineFocus.Chat, pulse: false); Refresh();
        }
        public void SendSelectedPhotos()
        {
            if (Focus != EarthlineFocus.Photos || picker.SelectedCount == 0) return;
            SaveSystem.SharePhotos(SelectedContact.contact, picker.SelectedIndices, GameTime);
            ClosePhotoPicker();
            conversation.JumpToLatest();
        }

        private void Update()
        {
            if (isOpen) PollConversation(Time.unscaledTimeAsDouble);
            if (transition != null && transition.BlocksInput)
            {
                transition.Tick(Time.unscaledDeltaTime);
                return;
            }
            if (Input.GetKeyDown(KeyCode.L))
            {
                if (isOpen) Close();
                else if (!HeightMapPlayerSceneBootstrap.StationPlugOwnsInput) Open();
                return;
            }
            if (!isOpen || openedFrame == Time.frameCount || feedback.IsWaitingForAction) return;
            UpdateElynReadDwell();
            bool confirm = Input.GetKeyDown(KeyCode.Return), back = Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.B);
            bool y = Input.GetKeyDown(KeyCode.Y), x = Input.GetKeyDown(KeyCode.X);
            int contactStep = 0;
            Vector2 direction = AdaptiveLegacyGamepadInput.ReadLeftStick();
            if (Input.GetKey(KeyCode.LeftArrow)) direction.x = -1;
            if (Input.GetKey(KeyCode.RightArrow)) direction.x = 1;
            if (Input.GetKey(KeyCode.UpArrow)) direction.y = 1;
            if (Input.GetKey(KeyCode.DownArrow)) direction.y = -1;
#if ENABLE_INPUT_SYSTEM
            var pad = Gamepad.current;
            if (pad != null)
            {
                if (pad.dpad.ReadValue().sqrMagnitude > .1f) direction = pad.dpad.ReadValue();
                confirm |= pad.buttonSouth.wasPressedThisFrame; back |= pad.buttonEast.wasPressedThisFrame;
                y |= pad.buttonNorth.wasPressedThisFrame; x |= pad.buttonWest.wasPressedThisFrame;
                if (pad.leftTrigger.wasPressedThisFrame) contactStep = -1;
                else if (pad.rightTrigger.wasPressedThisFrame) contactStep = 1;
            }
            else
#endif
            {
                confirm |= Input.GetKeyDown(KeyCode.JoystickButton0);
                back |= AdaptiveLegacyGamepadInput.WasEastFaceButtonPressedThisFrame();
                y |= AdaptiveLegacyGamepadInput.WasNorthFaceButtonPressedThisFrame();
                x |= AdaptiveLegacyGamepadInput.WasWestFaceButtonPressedThisFrame();
            }
            if (back)
            {
                if (Focus == EarthlineFocus.Dates) CloseDateMenu();
                else if (Focus == EarthlineFocus.Photos) RunFeedbackButton("picker-close", ClosePhotoPicker);
                else Close();
                return;
            }
            if (y)
            {
                if (Focus == EarthlineFocus.Photos) RunFeedbackButton("picker-select-all", picker.ToggleAll);
                else if (Focus != EarthlineFocus.Dates) RunFeedbackButton("share-photo", OpenPhotoPicker);
                return;
            }
            if (x)
            {
                if (Focus == EarthlineFocus.Photos) RunFeedbackButton("picker-send", SendSelectedPhotos);
                else ActivateDateButton();
                return;
            }
            if (confirm) { ConfirmInput(); return; }
            if (contactStep != 0) { StepContact(contactStep); return; }
            if (Focus != EarthlineFocus.Photos) direction.x = 0;
            // Chat scrolling uses analog input every frame, before menu repeat/sign conversion.
            if (Focus == EarthlineFocus.Chat && Mathf.Abs(direction.y) > .1f && (direction.y > 0 || !conversation.AtBottom))
            {
                conversation.Scroll(direction.y);
                previousDirection = new Vector2(0, Mathf.Sign(direction.y));
                nextMove = Time.unscaledTime + .15f;
                return;
            }
            if (direction.magnitude < .5f) { previousDirection = Vector2.zero; nextMove = 0; return; }
            direction = Mathf.Abs(direction.x) > Mathf.Abs(direction.y)
                ? new Vector2(Mathf.Sign(direction.x), 0) : new Vector2(0, Mathf.Sign(direction.y));
            if (direction == previousDirection && Time.unscaledTime < nextMove) return;
            nextMove = Time.unscaledTime + (direction == previousDirection ? .15f : .35f); previousDirection = direction;
            Navigate((int)direction.x, (int)direction.y);
        }

        private bool CanRecordElynRead => !SaveSystem.HasReadElynConversation
            && SelectedContact.contact == ContactId.Elyn && Application.isFocused
            && Focus != EarthlineFocus.Dates && Focus != EarthlineFocus.Photos
            && conversation.IsHistoryEndVisible;

        private void UpdateElynReadDwell()
        {
            if (!CanRecordElynRead)
            {
                elynReadElapsed = 0f;
                return;
            }
            if (elynReadElapsed >= ElynReadDwellSeconds) return;

            elynReadElapsed += Time.unscaledDeltaTime;
            if (elynReadElapsed >= ElynReadDwellSeconds) RecordElynRead();
        }

        private void RecordElynRead()
        {
            try { SaveSystem.MarkElynConversationRead(); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Debug.LogException(error, this);
            }
        }

        private void OnDisable() => FinishClose();
        private void OnDestroy()
        {
            FinishClose(); SaveSystem.Changed -= Refresh; picker?.Dispose(); conversation?.Dispose();
        }
    }
}
