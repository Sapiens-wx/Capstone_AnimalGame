using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AnimalGame.Animals;
using AnimalGame.Animals.UI;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace AnimalGame.Demos.CheckpointRefit.Editor
{
    /// <summary>Explicit checks only. Never rebuilds assets or saves an existing scene.</summary>
    public static class CheckpointRefitValidation
    {
        public const string RootPath = "Assets/Demos/CheckpointRefit";
        public const string TerminalPath = RootPath + "/Prefabs/CheckpointRefitTerminal.prefab";
        public const string UIPath = RootPath + "/Prefabs/CheckpointRefitUI.prefab";
        public const string ScenePath = RootPath + "/Scenes/CheckpointRefitDemo.unity";

        [MenuItem("Animal Game/Demos/Checkpoint Refit/Validate")]
        public static void Run()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Leave Play Mode before validating.");
            GameObject terminalAsset = AssetDatabase.LoadAssetAtPath<GameObject>(TerminalPath);
            GameObject uiAsset = AssetDatabase.LoadAssetAtPath<GameObject>(UIPath);
            Require(terminalAsset != null && uiAsset != null, "Build the independent Demo prefabs first.");
            CheckpointRefitTerminal terminal = terminalAsset.GetComponent<CheckpointRefitTerminal>();
            Require(terminal != null, "Terminal prefab has no interaction controller.");
            SerializedProperty uiReference = new SerializedObject(terminal).FindProperty("uiPrefab");
            Require(uiReference != null && uiReference.objectReferenceValue == uiAsset,
                "Terminal must reference the separate Demo UI prefab.");
            Require(terminalAsset.GetComponentsInChildren<Renderer>(true).Length > 0,
                "The reusable interaction terminal needs visible placeholder geometry.");
            CheckpointRefitView view = uiAsset.GetComponent<CheckpointRefitView>();
            UIDocument document = uiAsset.GetComponent<UIDocument>();
            Require(view != null && document != null, "UI prefab needs its View and UIDocument on the root.");
            Require(document.visualTreeAsset != null && document.panelSettings != null,
                "UI prefab must have persisted UXML and PanelSettings references.");
            Require(AssetDatabase.GetAssetPath(document.visualTreeAsset).StartsWith(RootPath + "/", StringComparison.Ordinal)
                && AssetDatabase.GetAssetPath(document.panelSettings).StartsWith(RootPath + "/", StringComparison.Ordinal),
                "UI layout and PanelSettings must be dedicated Demo assets.");
            string markup = File.ReadAllText(AssetDatabase.GetAssetPath(document.visualTreeAsset));
            Require(!markup.Contains("使用限制") && !markup.Contains("用途"), "UI must retain the approved English copy.");

            Scene previous = SceneManager.GetActiveScene();
            Scene scene = EditorSceneManager.OpenPreviewScene(ScenePath);
            try
            {
                CheckpointRefitTerminal[] terminals = Components<CheckpointRefitTerminal>(scene);
                RobotMover[] players = Components<RobotMover>(scene);
                Require(terminals.Length == 1 && players.Length == 1,
                    "Independent Demo scene must contain one terminal and one original player.");
                Require(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(terminals[0].gameObject) == TerminalPath,
                    "Demo scene must instance the reusable terminal prefab.");
                Require(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(players[0].gameObject)
                    == "Assets/Prefabs/Resources/Robot/RobotMarker.prefab",
                    "Demo must instance the original player prefab without changing that asset.");
                Require(!Components<MonoBehaviour>(scene).Any(component => component != null
                    && component.GetType().Name == "HeightMapPlayerSceneBootstrap"),
                    "Independent flat-ground Demo must not start a map bootstrap.");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
            }
            RunOrderingChecks();
            Debug.Log("Checkpoint Refit validation PASS: isolated terminal/UI prefabs, dedicated UI assets, and original-player Demo scene.");
        }

        internal static PhotoCameraDefinition CameraDefinition(string propertyName)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(TerminalPath);
            var terminal = asset != null ? asset.GetComponent<CheckpointRefitTerminal>() : null;
            Require(terminal != null, "The camera ordering fixture requires the authored terminal.");
            SerializedProperty property = new SerializedObject(terminal).FindProperty(propertyName);
            return property != null ? property.objectReferenceValue as PhotoCameraDefinition : null;
        }

        /// <summary>Small real Toolkit/equipment checks, independent of the full gameplay map.</summary>
        [MenuItem("Animal Game/Demos/Checkpoint Refit/Validate Equipment Order")]
        public static void RunOrderingChecks()
        {
            Require(!EditorApplication.isPlayingOrWillChangePlaymode, "Leave Play Mode before validating equipment order.");
            int checks = 0;
            void Check(bool condition, string message) { Require(condition, message); checks++; }
            PhotoCameraDefinition zoom = CameraDefinition("zoomLens300");
            PhotoCameraDefinition damaged = CameraDefinition("damagedPrime50");
            Check(zoom != null && damaged != null && zoom != damaged, "The two authored camera definitions must resolve independently.");

            using (var fixture = new OrderingFixture(zoom, damaged))
            {
                CheckpointRefitView view = fixture.View;
                view.Show("REPAIR CHECK", "WX-04", refitLocked: true); fixture.Layout();
                var hudFont = Resources.Load<Font>("UI/Font/Orbitron-Medium");
                Check(hudFont != null
                    && fixture.Root.Q<Label>(className: "repair-gauge-title").resolvedStyle.unityFontDefinition.font == hudFont
                    && fixture.Root.Q<Label>(className: "repair-material-title").resolvedStyle.unityFontDefinition.font == hudFont
                    && fixture.Root.Q<Label>("repair-confirm-caption").resolvedStyle.unityFontDefinition.font == hudFont,
                    "Repair labels and the repair action must use the main HUD font.");
                var promptFont = Resources.Load<UnityEngine.TextCore.Text.FontAsset>("UI/Photo/GeosansLightStatic");
                void CheckFooterPrompt(string buttonName, string key, string action)
                {
                    var button = fixture.Root.Q<Button>(buttonName);
                    var badge = button.Q<Label>(className: "controller-prompt-key");
                    var caption = button.Q<Label>(className: "controller-prompt-caption");
                    var underline = button.Q(className: "controller-prompt-underline");
                    Check(badge.text == key && caption.text == action
                        && button.resolvedStyle.flexDirection == FlexDirection.Row
                        && Mathf.Approximately(badge.resolvedStyle.borderLeftWidth, 4f)
                        && Mathf.Approximately(underline.resolvedStyle.height, 1f)
                        && caption.resolvedStyle.unityFontDefinition.fontAsset == promptFont,
                        buttonName + " uses the shared controller prompt layout, font, ring and underline.");
                }
                CheckFooterPrompt("refit-close", "B", "Close");
                Check(view.IsRepairPage && fixture.Root.Q("repair-content").resolvedStyle.display == DisplayStyle.Flex
                    && fixture.Root.Q<Button>("refit-tab").resolvedStyle.display == DisplayStyle.None,
                    "Locked refit must open Repair with the Refit tab hidden.");
                Check(!view.RequestPage(false) && view.IsRepairPage && !view.IsPageSwitchPending,
                    "A page request must not queue a switch to locked refit.");

                view.Hide();
                view.Show("Weather Tower", "WX-05"); fixture.Layout();
                var reprogramButton = fixture.Root.Q<Button>("goal-reprogram-confirm");
                Check(!view.IsRepairPage && reprogramButton.resolvedStyle.display == DisplayStyle.None,
                    "WX-05 opens Refit before reprogramming is required.");
                view.SetRepairStatus(.62f, 1f, .92f, 3, null, 3, null, true, null, requireGoalReprogramming: true);
                fixture.Layout();
                Check(view.IsRepairPage && fixture.Root.Q("repair-content").resolvedStyle.display == DisplayStyle.Flex
                    && fixture.Root.Q("goal-fault-alert").resolvedStyle.display == DisplayStyle.Flex
                    && reprogramButton.resolvedStyle.display == DisplayStyle.Flex && reprogramButton.enabledInHierarchy
                    && !view.RequestPage(false),
                    "A pending WX-05 rewrite exposes the required action on the chassis repair page.");
                view.SetRepairHoldProgress(1f);
                Check(Mathf.Approximately(reprogramButton.Q<ArchiveHoldCircleElement>("goal-reprogram-hold").Progress, 1f),
                    "The pending WX-05 rewrite hold receives full action progress.");

                view.Hide();
                view.Show("ORDER CHECK", "ORDER-01"); fixture.Layout();
                Check(!view.IsRepairPage && fixture.Root.Q<Button>("refit-tab").resolvedStyle.display == DisplayStyle.Flex,
                    "Reopening the unrestricted demo must restore the Refit tab and default page.");
                Check(fixture.Root.Q<Button>("refit-tab").resolvedStyle.unityFontDefinition.font == hudFont
                    && fixture.Root.Q<Label>("refit-detail-title").resolvedStyle.unityFontDefinition.font == hudFont
                    && fixture.Root.Q<Label>("refit-description-text").resolvedStyle.unityFontDefinition.font == hudFont
                    && fixture.Root.Q<Button>("refit-equip").resolvedStyle.unityFontDefinition.font == hudFont,
                    "Refit typography must use the same HUD font as Repair.");
                var detailName = fixture.Root.Q<Label>("refit-detail-title").resolvedStyle;
                var cardName = fixture.Root.Q<Button>("refit-module-0").Q<Label>(className: "refit-module-name").resolvedStyle;
                Color moduleYellow = new Color32(212, 184, 84, 255);
                Check(Mathf.Approximately(detailName.fontSize, 30f) && detailName.color == moduleYellow
                    && Mathf.Approximately(cardName.fontSize, 30f) && cardName.color == moduleYellow,
                    "Refit detail and card names must share the Recovery Winch size and yellow.");
                Check(detailName.fontSize == fixture.Root.Q<Label>(className: "repair-material-title").resolvedStyle.fontSize
                    && fixture.Root.Q("refit-equip").ClassListContains("maintenance-action")
                    && fixture.Root.Q("repair-confirm").ClassListContains("maintenance-action"),
                    "Refit and Repair must share the same title typography and action styling.");
                CheckFooterPrompt("refit-inspect-footer", "X", "Inspect");
                Check(fixture.Root.Q("refit-footer-actions").Q(className: "refit-control-axis") == null,
                    "Refit shows only the requested controller action hints.");
                var player = fixture.Controller.GetComponent<RobotMover>();
                int installedLeg = (int)player.EquippedLegs;
                Check(view.SelectedSlotIndex == 0 && view.SelectedModuleIndex == installedLeg && view.IsSelectedModuleInstalled
                    && fixture.Root.focusController.focusedElement == fixture.Root.Q<Button>("refit-module-" + installedLeg),
                    "Opening LEGS must focus the player's equipped chassis in its fixed card position.");
                int otherLeg = 1 - installedLeg;
                view.NavigateModule(otherLeg - installedLeg);
                fixture.Layout();
                CheckFooterPrompt("refit-equip-footer", "A", "Equip");
                view.Hide();
                view.BindEquipment(player, fixture.Equipment, zoom, damaged);
                view.Show("ORDER CHECK", "ORDER-01"); fixture.Layout();
                Check(view.SelectedModuleIndex == otherLeg && !view.IsSelectedModuleInstalled
                    && fixture.Root.focusController.focusedElement == fixture.Root.Q<Button>("refit-module-" + otherLeg),
                    "Reopening this terminal must retain the last browsed card without changing the player's legs.");
                view.NavigateSlot(1); view.NavigateSlot(-1);
                Check(view.SelectedModuleIndex == installedLeg && view.IsSelectedModuleInstalled,
                    "Returning from CAMERA to LEGS must select the equipped chassis.");
                view.NavigateSlot(1); fixture.Layout();
                Check(view.GetCameraModule(0) == zoom && view.GetCameraModule(1) == damaged
                    && view.ModuleCount == 2 && view.SelectedModuleIndex == 0 && view.IsSelectedModuleInstalled,
                    "CAMERA must show both real lenses with the installed one first.");

                view.NavigateModule(1);
                Check(fixture.Equipment.TryEquip(view.SelectedCamera), "The selected unlocked damaged camera must equip.");
                view.RefreshEquipment(); fixture.Layout();
                Check(view.GetCameraModule(0) == damaged && view.GetCameraModule(1) == zoom
                    && view.SelectedModuleIndex == 0 && view.SelectedCamera == damaged && view.IsSelectedModuleInstalled
                    && fixture.Root.focusController.focusedElement == fixture.Root.Q<Button>("refit-module-0"),
                    "Equipping the second camera must move it, selection and focus to the leftmost card.");
                CheckpointRefitPreviewValidation.CheckModulePresentation(view);
                Check(fixture.Root.Q<Label>("refit-detail-title").text == damaged.DisplayName
                    && fixture.Root.Q<Label>("refit-equip-hint").text.Contains("DAMAGED")
                    && fixture.Root.Q<Button>("refit-equip").enabledInHierarchy
                    && fixture.Root.Q<Label>("refit-equip-caption").text == "UNEQUIP",
                    "The details and removal action must continue to describe the moved damaged camera.");
                CheckFooterPrompt("refit-equip-footer", "A", "Unequip");

                view.Hide(); view.Show("ORDER CHECK", "ORDER-02");
                view.NavigateSlot(1); view.NavigateSlot(-1); fixture.Layout();
                Check(view.GetCameraModule(0) == damaged && view.SelectedModuleIndex == 0 && view.IsSelectedModuleInstalled,
                    "Reopening and returning to CAMERA must retain the equipped-first order.");
                VisualTreeAsset tree = view.Document.visualTreeAsset;
                view.Document.visualTreeAsset = null; view.Document.visualTreeAsset = tree;
                view.Show("ORDER CHECK", "ORDER-03"); fixture.Layout();
                Check(view.GetCameraModule(0) == damaged && view.SelectedCamera == damaged
                    && fixture.Root.Q<Button>("refit-module-0").ClassListContains("refit-selected"),
                    "Rebuilding the actual Toolkit document must preserve the equipped card and selection.");

                PhotoCameraDefinition requested = null;
                int requests = 0;
                view.EquipmentChangeRequested += () => { requested = view.SelectedCamera; requests++; };
                view.NavigateModule(1); view.RequestEquipmentChange();
                Check(requests == 1 && requested == zoom && fixture.Equipment.TryEquip(requested),
                    "The second displayed card must request the zoom camera after the damaged camera has moved left.");
                view.RefreshEquipment(); fixture.Layout();
                Check(view.GetCameraModule(0) == zoom && view.GetCameraModule(1) == damaged
                    && view.SelectedModuleIndex == 0 && view.SelectedCamera == zoom
                    && fixture.Root.Q<Label>("refit-equip-hint").text.Contains("GOOD"),
                    "Equipping back to the zoom camera must restore its first position and good-condition details.");

                fixture.Controller.SetCamera(damaged);
                OrderingFixture.Call(view, "LateUpdate"); fixture.Layout();
                Check(view.GetCameraModule(0) == damaged && view.IsModuleInstalled(1, 0)
                    && view.SelectedCamera == zoom && view.SelectedModuleIndex == 1,
                    "An external equipment change must update the order without changing the selected camera's identity.");
                view.NavigateModule(1); view.RequestEquipmentChange();
                Check(view.SelectedModuleIndex == 0 && view.IsSelectedModuleInstalled && requests == 2 && requested == damaged,
                    "Navigation wraps to the first real card and requests removal of the equipped lens.");
                Check(fixture.Equipment.IsInstalled(damaged), "Requesting a change leaves the actual transaction to the terminal.");
            }
            using (var fixture = new OrderingFixture(zoom, damaged, false))
            {
                fixture.View.Show("LOCK CHECK", "ORDER-04"); fixture.View.NavigateSlot(1); fixture.View.NavigateModule(1);
                Check(fixture.View.ModuleCount == 1 && fixture.View.SelectedModuleIndex == 0 && !fixture.Equipment.TryEquip(damaged)
                    && fixture.Controller.CurrentCamera == zoom && fixture.View.GetCameraModule(0) == zoom,
                    "Browsing must stay on the only available camera without unlocking the other lens.");
            }
            CheckSavedCameraEquipment(zoom, damaged);
            Debug.Log("Checkpoint Refit equipment ordering checks PASS: " + checks
                + " UI checks, plus camera equipment save and restore.");
        }

        private static void CheckSavedCameraEquipment(PhotoCameraDefinition zoom, PhotoCameraDefinition damaged)
        {
            string path = Path.GetFullPath(Path.Combine("Temp", "refit-camera-" + Guid.NewGuid().ToString("N") + ".bin"));
            var scene = EditorSceneManager.NewPreviewScene();
            var prefab = Resources.Load<GameObject>("Robot/RobotMarker");
            try
            {
                Verify(string.Empty, null, null);
                Verify(damaged.CameraId, null, damaged);
                Verify(zoom.CameraId, damaged, zoom);
                Verify(null, damaged, damaged);
                // Version 30 ended before the nullable camera ID. Verify an existing save takes the scene default.
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Write))
                using (var writer = new BinaryWriter(file))
                {
                    // Remove the null camera ID, wildlife and expansion flags, and empty observation post visit list.
                    file.SetLength(file.Length - 3 * sizeof(bool) - sizeof(int));
                    file.Position = sizeof(int);
                    writer.Write(30);
                }
                VerifyLoaded(null, damaged, damaged);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                File.Delete(path);
            }

            void Verify(string id, PhotoCameraDefinition sceneCamera, PhotoCameraDefinition expected)
            {
                File.Delete(path);
                SaveSystem.WriteTo(path, new GameSave { equippedCameraId = id });
                VerifyLoaded(id, sceneCamera, expected);
            }

            void VerifyLoaded(string id, PhotoCameraDefinition sceneCamera, PhotoCameraDefinition expected)
            {
                var save = SaveSystem.ReadSave(path);
                Require(save.equippedCameraId == id, "The save must distinguish default, equipped and explicitly removed cameras.");
                var robot = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                var photo = robot.GetComponent<PhotoModeController>();
                OrderingFixture.Call(photo, "Awake");
                OrderingFixture.Call(photo, "ApplyStartingEquipment", sceneCamera, save.equippedCameraId);
                Require(photo.CurrentCamera == expected, "The player must restore the saved camera equipment.");
                Require((bool)OrderingFixture.Call(photo, "CanRemainInPhotoMode") == (expected != null),
                    "An explicitly removed camera must block photo mode.");
                UnityEngine.Object.DestroyImmediate(robot);
            }
        }

        private sealed class OrderingFixture : IDisposable
        {
            private static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            private readonly Scene scene;
            private readonly PanelSettings settings;
            private readonly RenderTexture texture;
            public readonly CheckpointRefitView View;
            public readonly PhotoModeController Controller;
            public readonly RefitCameraEquipment Equipment;
            public VisualElement Root => View.Document.rootVisualElement;

            public OrderingFixture(PhotoCameraDefinition zoom, PhotoCameraDefinition damaged, bool unlockDamaged = true)
            {
                scene = EditorSceneManager.NewPreviewScene();
                var profile = AssetDatabase.LoadAssetAtPath<GameObject>(UIPath).GetComponent<UIDocument>();
                settings = UnityEngine.Object.Instantiate(profile.panelSettings);
                texture = new RenderTexture(1920, 1080, 24); texture.Create(); settings.targetTexture = texture;
                var ui = new GameObject("Refit ordering UI"); SceneManager.MoveGameObjectToScene(ui, scene);
                var document = ui.AddComponent<UIDocument>();
                document.panelSettings = settings; document.visualTreeAsset = profile.visualTreeAsset;
                View = ui.AddComponent<CheckpointRefitView>();
                var owner = new GameObject("Refit ordering camera owner"); owner.SetActive(false);
                SceneManager.MoveGameObjectToScene(owner, scene);
                Controller = owner.AddComponent<PhotoModeController>(); Controller.SetCamera(zoom);
                Equipment = owner.AddComponent<RefitCameraEquipment>(); Equipment.Configure(Controller, zoom);
                if (unlockDamaged) Equipment.Unlock(damaged);
                View.BindEquipment(owner.GetComponent<RobotMover>(), Equipment, zoom, damaged);
            }

            public void Layout()
            {
                Require(Root.panel != null, "The real refit UXML must attach to a runtime Toolkit panel.");
                Call(Root.panel, "ValidateLayout");
                Call(View, "FitStage");
                Call(Root.panel, "ValidateLayout");
            }

            public static object Call(object target, string method, params object[] args)
                => target.GetType().GetMethod(method, Flags).Invoke(target, args);

            public void Dispose()
            {
                EditorSceneManager.ClosePreviewScene(scene);
                texture.Release(); UnityEngine.Object.DestroyImmediate(texture);
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        public static void RunBatch()
        {
            try { Run(); if (Application.isBatchMode) EditorApplication.Exit(0); }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                if (Application.isBatchMode) EditorApplication.Exit(1); else throw;
            }
        }

        private static T[] Components<T>(Scene scene) where T : Component => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();

        internal static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Checkpoint Refit: " + message);
        }
    }
}
