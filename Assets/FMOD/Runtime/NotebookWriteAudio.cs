using AnimalGame.MapTest;
using AnimalGame.RobotArm;
using UnityEngine;
using UnityEngine.UIElements;
using Hud = AnimalGame.MainUI.MainUI;
using NotebookView = AnimalGame.MainUI.RobotNotebookView;

namespace Capstone.Audio
{
    internal sealed class NotebookWriteAudio
    {
        // Match RobotNotebookView's character cadence and the four authored source windows.
        private const float CharacterInterval = .13f, FadeSeconds = .30f;
        private static readonly float[] TakeLengths = { .900f, 1.795f, 1.550f, 1.470f };
        private readonly InventoryAudioVoices voices;
        private RobotArmController arm;
        private Label header, body;
        private string lastHeader;
        private int lastBodyLength;
        private bool seated, writeIssued, writing;
        private int startOfEntry;
        private double writeEnd;
        private float gain;

        internal NotebookWriteAudio(InventoryAudioVoices voices) => this.voices = voices;

        internal void Bind(Hud hud)
        {
            FinishEarly();
            arm = null;
            header = body = null;
            if (hud != null && hud.GoalModuleReprogrammingPanelOpen) ReadNotebook(hud);
        }

        private void ReadNotebook(Hud hud)
        {
            var root = hud.GetComponent<UIDocument>().rootVisualElement;
            header = root.Q<Label>("RobotNotebookHeader");
            body = root.Q<Label>("RobotNotebookContent");
            arm = HeightMapPlayerSceneBootstrap.inst.armController;
            seated = arm.GoalReprogrammingPlugSeated;
            lastHeader = header.text;
            lastBodyLength = body.text.Length;
            writeIssued = seated && (header.text.Length != 0
                && NotebookView.ReprogrammedTitle.StartsWith(header.text, System.StringComparison.Ordinal));
        }

        internal void Tick(Hud hud)
        {
            if (hud == null || !hud.GoalModuleReprogrammingPanelOpen)
            {
                if (arm != null) FinishEarly();
                arm = null;
                header = body = null;
                UpdateFade();
                return;
            }
            if (header == null || header.panel == null) ReadNotebook(hud);
            bool nowSeated = arm.GoalReprogrammingPlugSeated;
            if (nowSeated && !seated) voices.Play(InventoryCue.NotebookRobot);
            string title = header.text;
            string content = body.text;
            int length = content.Length;
            // The initial rewrite erases the old GOAL text, then types NOTEBOOK. Appends type only the body.
            bool typedTitle = title.Length > 0 && title != lastHeader
                && NotebookView.ReprogrammedTitle.StartsWith(title, System.StringComparison.Ordinal);
            if (nowSeated && (typedTitle || length > lastBodyLength))
            {
                if (!writeIssued)
                {
                    startOfEntry = typedTitle ? -1 : content.LastIndexOf('\n') + 1;
                    int glyphs = typedTitle ? NotebookView.ReprogrammedTitle.Length + "?ME?".Length : "?EARTH?".Length;
                    writing = voices.PlayNotebookWrite(ClosestTake((glyphs - 1) * CharacterInterval));
                    writeIssued = true;
                    gain = 1f;
                }
                if (writing)
                {
                    // Both appends start "?E". Their third letter distinguishes their lengths
                    // before the final fade begins. Base the end time on the latest visible glyph.
                    int remaining;
                    if (startOfEntry < 0)
                        remaining = NotebookView.ReprogrammedTitle.Length - title.Length + "?ME?".Length - length;
                    else
                    {
                        int typed = length - startOfEntry;
                        int total = typed >= 3 && content[startOfEntry + 2] == 'L' ? "?ELYN?".Length : "?EARTH?".Length;
                        remaining = typed > 1 && content[length - 1] == '?' ? 0 : total - typed;
                    }
                    writeEnd = GameplayPauseMix.PlaybackTime + Mathf.Max(0, remaining) * CharacterInterval;
                }
            }
            if (seated && !nowSeated) FinishEarly();
            UpdateFade();
            seated = nowSeated;
            lastHeader = title;
            lastBodyLength = length;
        }

        private static int ClosestTake(float duration)
        {
            int best = 0;
            for (int i = 1; i < TakeLengths.Length; i++)
                if (Mathf.Abs(TakeLengths[i] - duration) < Mathf.Abs(TakeLengths[best] - duration)) best = i;
            return best;
        }

        private void FinishEarly()
        {
            if (writing) writeEnd = System.Math.Min(writeEnd, GameplayPauseMix.PlaybackTime + FadeSeconds * gain);
        }

        private void UpdateFade()
        {
            if (!writing) return;
            float next = Mathf.Clamp01((float)((writeEnd - GameplayPauseMix.PlaybackTime) / FadeSeconds));
            if (next <= 0f)
            {
                voices.Stop(InventoryCue.NotebookWrite);
                writing = false;
            }
            else if (next < gain)
            {
                gain = next;
                voices.SetNotebookWriteGain(gain);
            }
        }
    }
}
