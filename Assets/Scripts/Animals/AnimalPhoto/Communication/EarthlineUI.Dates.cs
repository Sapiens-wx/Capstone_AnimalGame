using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.Animals.Communication
{
    public sealed partial class EarthlineUI
    {
        private Button datesButton, latestButton;
        private VisualElement datesMenu;
        private ScrollView datesList;
        private EarthlineFocus focusBeforeDates;
        private int dateRow; // -1 is the pinned Latest message action.

        private void InitializeDateMenu()
        {
            datesButton = root.Q<Button>("dates-button");
            datesMenu = root.Q("dates-menu");
            datesList = root.Q<ScrollView>("dates-list");
            latestButton = root.Q<Button>("date-option-latest");
            datesButton.clicked += ActivateDateButton;
            latestButton.clicked += () => GoToDateRow(-1);
            datesMenu.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.target == datesMenu) CloseDateMenu();
            });
        }

        private void ActivateDateButton()
        {
            if (Focus == EarthlineFocus.Dates)
                RunFeedbackButton("dates-button", () => CloseDateMenu(pulse: false));
            else if (conversation.DateTargetCount >= 2)
                RunFeedbackButton("dates-button", OpenDateMenu);
        }

        public void OpenDateMenu()
        {
            if (!isOpen || Focus == EarthlineFocus.Dates || Focus == EarthlineFocus.Photos || conversation.DateTargetCount < 2) return;
            focusBeforeDates = Focus;
            SetFocus(EarthlineFocus.Dates, pulse: false);
            datesMenu.style.display = DisplayStyle.Flex;
            PopulateDateMenu();
        }

        public void CloseDateMenu(bool pulse = true)
        {
            if (Focus != EarthlineFocus.Dates) return;
            datesMenu.style.display = DisplayStyle.None;
            datesList.Clear();
            SetFocus(focusBeforeDates == EarthlineFocus.Replies && replyNodeIds.Count == 0 ? EarthlineFocus.Chat : focusBeforeDates, pulse);
        }

        private void RefreshDateMenu()
        {
            bool available = conversation.DateTargetCount > 1;
            datesButton.style.display = available ? DisplayStyle.Flex : DisplayStyle.None;
            if (Focus != EarthlineFocus.Dates) return;
            if (available) PopulateDateMenu();
            else CloseDateMenu(pulse: false);
        }

        private void PopulateDateMenu()
        {
            datesList.Clear();
            for (int i = 0; i < conversation.DateTargetCount; i++)
            {
                int index = i;
                var button = new Button(() => GoToDateRow(index)) {
                    name = $"date-option-{index}", text = conversation.GetDateTargetLabel(index), focusable = false
                };
                button.AddToClassList("date-option");
                datesList.Add(button);
            }
            SelectDateRow(conversation.CurrentDateTargetIndex, pulse: false);
            // A newly opened ScrollView obtains its dimensions at the next layout.
            datesList.schedule.Execute(RevealDateRow);
        }

        private void SelectDateRow(int index, bool pulse = true)
        {
            int next = Mathf.Clamp(index, -1, datesList.childCount - 1);
            bool changed = next != dateRow;
            dateRow = next;
            latestButton.EnableInClassList("date-highlighted", dateRow == -1);
            for (int i = 0; i < datesList.childCount; i++)
                datesList[i].EnableInClassList("date-highlighted", i == dateRow);
            RevealDateRow();
            if (changed && pulse) PulseFocus();
        }

        private void RevealDateRow()
        {
            if (Focus == EarthlineFocus.Dates && dateRow >= 0 && datesList.contentViewport.layout.height > 0)
                datesList.ScrollTo(datesList[dateRow]);
        }

        private void GoToDateRow(int index)
        {
            if (feedback.IsWaitingForAction || Focus != EarthlineFocus.Dates) return;
            CloseDateMenu(pulse: false);
            SetFocus(EarthlineFocus.Chat, pulse: false);
            if (index < 0) conversation.JumpToLatest();
            else conversation.JumpToDateTarget(index);
            PulseFocus();
        }
    }
}
