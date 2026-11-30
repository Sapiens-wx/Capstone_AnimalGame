using AnimalGame.AnimalDebug;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using UnityEngine;
using UnityEngine.UIElements;

namespace AnimalGame.MainUI
{
    public sealed partial class MainUI
    {
        private RobotNotebookView robotNotebookView;
        private bool robotNotebookOpen;
        private bool goalModuleReprogramming;
        private string appendedNotebookEntry;
        private float goalModuleRewriteElapsed;
        private VisualElement openingGoalHint;
        private DpadGlyphElement openingGoalHintGlyph;
        private Label openingGoalHintAction;
        private Rect? openingGoalHintArea;
        private bool openingGoalHintPending;
        private float openingGoalHintOpacity;
        private bool GoalTabDamaged => openingRepairStation == null || openingRepairStation.HasPendingInteraction;

        internal bool HasRobotNotebook { get; private set; }
        internal bool GoalModuleReprogrammingPanelOpen =>
            goalModuleReprogramming && robotNotebookView.IsFullyOpen;

        internal void EnableRobotGoalModule(Rect lessonArea)
        {
            openingGoalHintArea = SaveSystem.HasReprogrammedGoalModule ? null : lessonArea;
            HasRobotNotebook = true;
            BindRobotNotebook();
            RefreshRobotNotebook(0f);
        }

        internal void SetOpeningGoalModule(float slideProgress, bool showTab)
        {
            if (slideProgress > 0f || showTab) EnsureRobotNotebookView();
            robotNotebookView?.SetPresentation(slideProgress, showTab, showControls: false, tabDamaged: GoalTabDamaged);
        }

        internal void BeginGoalModuleReprogramming(string appendedEntry = null)
        {
            EnsureRobotNotebookView();
            goalModuleRewriteElapsed = 0f;
            appendedNotebookEntry = appendedEntry;
            goalModuleReprogramming = true;
        }

        internal bool AdvanceGoalModuleRewrite(float deltaTime)
        {
            goalModuleRewriteElapsed += deltaTime;
            return robotNotebookView.ApplyRewrite(goalModuleRewriteElapsed, appendedNotebookEntry);
        }

        internal void EndGoalModuleReprogramming()
        {
            goalModuleReprogramming = false;
            appendedNotebookEntry = null;
            robotNotebookOpen = true;
            openingGoalHintPending = false;
            openingGoalHintArea = null;
            robotNotebookView.SetReprogrammed(true, SaveSystem.NotebookEntries);
        }

        internal void CancelGoalModuleReprogramming()
        {
            goalModuleReprogramming = false;
            appendedNotebookEntry = null;
            robotNotebookView.SetReprogrammed(SaveSystem.HasReprogrammedGoalModule, SaveSystem.NotebookEntries);
        }

        private void BindOpeningGoalHint()
        {
            openingGoalHint = root.Q("OpeningGoalModuleHint");
            openingGoalHintGlyph = openingGoalHint.Q<DpadGlyphElement>();
            openingGoalHintAction = openingGoalHint.Q<Label>();
        }

        private void BindRobotNotebook()
        {
            if (HasRobotNotebook) EnsureRobotNotebookView();
        }

        private void EnsureRobotNotebookView()
        {
            if (stage == null || robotNotebookView?.Root == root) return;
            robotNotebookView = new RobotNotebookView(root, SaveSystem.HasReprogrammedGoalModule, SaveSystem.NotebookEntries);
            if (goalModuleReprogramming && goalModuleRewriteElapsed > 0f)
                robotNotebookView.ApplyRewrite(goalModuleRewriteElapsed, appendedNotebookEntry);
        }

        private bool CanShowRobotNotebook()
        {
            if (BlocksGameplay || HeightMapPlayerSceneBootstrap.StationPlugOwnsInput || Time.timeScale <= 0f || DebugUI.BlocksOtherPanels) return false;
            var bootstrap = HeightMapPlayerSceneBootstrap.inst;
            return bootstrap == null || !(bootstrap.photoMode.IsActive || bootstrap.photoMode.IsInputLocked
                || (bootstrap.photoResultView != null && bootstrap.photoResultView.IsShowing));
        }

        // A right press that puts the notebook away belongs to it until the button is released.
        private bool UpdateRobotNotebookInput()
        {
            if (!HasRobotNotebook || goalModuleReprogramming || !CanShowRobotNotebook()) return false;

            if (openingGoalHintArea is Rect area && area.Contains(openingHintRobot.MapPosition))
            {
                openingGoalHintArea = null;
                openingGoalHintPending = true;
            }

            if (robotNotebookOpen && AdaptiveLegacyGamepadInput.WasDpadRightPressedThisFrame())
            {
                robotNotebookOpen = false;
                openingGoalHintPending = false;
                dpadHintVisibleUntil = 0f;
                return true;
            }

            if (AdaptiveLegacyGamepadInput.WasDpadLeftPressedThisFrame()) robotNotebookOpen = true;
            return false;
        }

        private void RefreshRobotNotebook(float deltaTime)
        {
            if (!HasRobotNotebook) return;
            bool canShow = goalModuleReprogramming || CanShowRobotNotebook();
            robotNotebookView?.Tick(robotNotebookOpen || goalModuleReprogramming, canShow, deltaTime,
                showControls: !goalModuleReprogramming && !openingGoalHintArea.HasValue,
                tabDamaged: goalModuleReprogramming || GoalTabDamaged);
            RefreshOpeningGoalHint(!goalModuleReprogramming && canShow, deltaTime);
        }

        private void RefreshOpeningGoalHint(bool canShow, float deltaTime)
        {
            if (!openingGoalHintPending && openingGoalHintOpacity <= 0f) return;

            float duration = openingGoalHintPending ? OpeningControlHintFadeIn : OpeningControlHintFadeOut;
            openingGoalHintOpacity = canShow ? Mathf.MoveTowards(openingGoalHintOpacity,
                openingGoalHintPending ? 1f : 0f, deltaTime / duration) : 0f;
            openingGoalHint.style.display = openingGoalHintOpacity > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            if (openingGoalHintOpacity <= 0f) return;

            if (openingGoalHintPending)
            {
                openingGoalHintGlyph.Direction = robotNotebookOpen ? Vector2.right : Vector2.left;
                openingGoalHintAction.text = robotNotebookOpen ? "CLOSE GOAL MODULE" : "OPEN GOAL MODULE";
            }
            openingGoalHint.style.opacity = openingGoalHintOpacity;
            openingGoalHint.style.marginLeft = 145f * fit;
            openingGoalHint.style.scale = new Scale(new Vector3(fit, fit, 1f));
        }
    }
}
