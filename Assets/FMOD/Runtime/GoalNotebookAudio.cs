using AnimalGame.MapTest;
using UnityEngine.UIElements;
using Hud = AnimalGame.MainUI.MainUI;

namespace Capstone.Audio
{
    internal sealed class GoalNotebookAudio
    {
        private enum View { Hidden, Tab, Opening, Panel, Closing, UntrackedSlide }
        private readonly InventoryAudioVoices voices;
        private readonly OpeningAudioSettings settings;
        private VisualElement panel, tab;
        private Label fault;
        private View previous;

        internal GoalNotebookAudio(InventoryAudioVoices voices, OpeningAudioSettings settings)
        {
            this.voices = voices;
            this.settings = settings;
        }

        internal void Tick(Hud hud)
        {
            // The boot sequence owns the same panel and plays its own timed cues.
            if (hud == null || !hud.HasRobotNotebook || OfficialMapOpening.IsPlaying)
            {
                Reset();
                return;
            }
            if (panel?.panel == null)
            {
                Reset();
                var root = hud.GetComponent<UIDocument>().rootVisualElement;
                panel = root.Q("RobotNotebookPanel");
                if (panel == null) return;
                tab = root.Q("RobotNotebookTab");
                fault = panel.Q<Label>("RobotGoalModuleFaultLog");
            }

            bool panelVisible = panel.style.display.value == DisplayStyle.Flex;
            bool tabVisible = tab.style.display.value == DisplayStyle.Flex;
            View current;
            if (panelVisible && tabVisible)
            {
                current = previous switch
                {
                    View.Tab => View.Opening,
                    View.Panel => View.Closing,
                    View.Hidden => View.UntrackedSlide, // The HUD was restored mid-animation.
                    _ => previous
                };
            }
            else current = panelVisible ? View.Panel : tabVisible ? View.Tab : View.Hidden;
            if (current == previous) return;

            bool open = current == View.Opening || (current == View.Panel && previous is View.Tab or View.Closing);
            bool close = current == View.Closing || (current == View.Tab && previous is View.Panel or View.Opening);
            if (open)
                voices.Play(InventoryCue.Open, settings.GetCue(OpeningAudioCue.GoalPanelOpen));
            if (current == View.Panel && (open || previous == View.Opening) && !string.IsNullOrEmpty(fault.text))
                voices.Play(InventoryCue.Discard, settings.GetCue(OpeningAudioCue.GoalFault));
            if (close)
                voices.Play(InventoryCue.Close, settings.GetCue(OpeningAudioCue.GoalPanelClose));
            previous = current;
        }

        internal void Reset()
        {
            panel = tab = fault = null;
            previous = View.Hidden;
        }
    }
}
