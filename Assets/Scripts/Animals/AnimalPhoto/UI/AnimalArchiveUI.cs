using System;
using System.Collections.Generic;
using System.Linq;
using AnimalGame.MapTest;
using AnimalGame.RobotMap;
using AnimalGame.Save;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AnimalGame.Animals.UI
{
    [DefaultExecutionOrder(410)]
    [RequireComponent(typeof(UIDocument))]
    public sealed class AnimalArchiveUI : MonoBehaviour
    {
        public Shader compositeShader;
        public static bool BlocksGameplay { get; private set; }
        private enum Page { Photos, Inspection, Catalog, Species }
        internal bool IsViewingPhotos => BlocksGameplay && (page == Page.Photos || page == Page.Inspection);
        private bool CanOpenCatalog => OpeningWildlifeTutorial.CatalogUnlocked(gameObject.scene);
        private sealed class Location
        {
            public Page page;
            public int collection, selected, topRow, catalogIndex;
            public bool oldest, sortFocused;
            public AnimalSpecies species;
        }
        private Location previousLocation;
        private readonly PhotoCollection photos = new();
        private readonly PhotoDeleteHold deleteHold = new();
        private readonly List<AnimalSpecies?> collections = new();
        private readonly List<AnimalSpecies> catalogSpecies = new();
        private Page page;
        private Page? lastRenderedPage;
        private AnimalSpecies species;
        private int collection, catalogIndex;
        private VisualElement root;
        private ArchiveButtonFeedback buttonFeedback;
        private bool deleteWasHeld;
        private PhotosView photosView;
        private PhotosSidebarView photosSidebar;
        private CatalogView catalogView;
        private MainCatalogView mainCatalogView;
        private CatalogSidebarView catalogSidebar;
        private float savedTimeScale, nextMove;
        private CursorLockMode cursorLock;
        private bool suppressOpeningUpNavigation, triggerLeft, triggerRight, leftShoulder;
        private Vector2 previousDirection;
        private int openedFrame;

        private void Start()
        {
            SaveSystem.Initialize();
            root = GetComponent<UIDocument>().rootVisualElement;
            root.style.display = DisplayStyle.None;
            // Navigation belongs to this controller; native submit must not click a second time.
            root.Query<Button>().ForEach(button => button.focusable = false);
            buttonFeedback = new ArchiveButtonFeedback(root);
            photosView = new PhotosView(root, compositeShader, buttonFeedback);
            photosSidebar = new PhotosSidebarView(root.Q<ScrollView>("collections"));
            catalogView = new CatalogView(root);
            mainCatalogView = new MainCatalogView(root);
            catalogSidebar = new CatalogSidebarView(root.Q<ScrollView>("catalog-sidebar"));
            BindFeedbackButton("photos-tab", () => Navigate(Page.Photos));
            BindFeedbackButton("catalog-tab", () => Navigate(Page.Catalog));
            root.Q("photos-tab").RegisterCallback<GeometryChangedEvent>(_ => UpdateTabSelection());
            root.Q("catalog-tab").RegisterCallback<GeometryChangedEvent>(_ => UpdateTabSelection());
            BindFeedbackButton("back", Back);
            BindFeedbackButton("species-previous", () => StepCollection(-1));
            BindFeedbackButton("species-next", () => StepCollection(1));
            BindFeedbackButton("main-catalog", () => Navigate(Page.Catalog));
            BindFeedbackButton("species-photos", ViewSpeciesPhotos);
            BindFeedbackButton("collection-previous", () => StepCollection(-1));
            BindFeedbackButton("collection-next", () => StepCollection(1));
            BindFeedbackButton("sidebar-species-previous", () => StepCollection(-1));
            BindFeedbackButton("sidebar-species-next", () => StepCollection(1));
            root.Q("photo-delete").RegisterCallback<PointerDownEvent>(_ => buttonFeedback.Run("photo-delete", null, emitRipple: false));
            SaveSystem.Changed += Refresh;
        }

        private void BindFeedbackButton(string name, Action action) =>
            root.Q<Button>(name).clicked += () => buttonFeedback.Run(name, action);

        public void Open() => Open(Page.Photos, false);

        public bool OpenFromPhotoResult(bool catalog, AnimalSpecies photographedSpecies) =>
            (!catalog || CanOpenCatalog) && Open(catalog ? Page.Species : Page.Photos, true, photographedSpecies);

        private bool Open(Page initialPage, bool fromPhotoResult, AnimalSpecies initialSpecies = AnimalSpecies.Unknown)
        {
            if (BlocksGameplay) return false;
            if (AnimalGame.MainUI.MainUI.BlocksGameplay || HeightMapPlayerSceneBootstrap.StationPlugOwnsInput
                || AnimalGame.AnimalDebug.DebugUI.BlocksOtherPanels) return false;
            var bootstrap = HeightMapPlayerSceneBootstrap.inst;
            if (bootstrap == null || (bootstrap.photoMode.IsActive
                    && !(fromPhotoResult && bootstrap.photoResultUi.IsResultVisible))
                || AnimalGame.Tutorial.TutorialTipOverLesson.BlocksGameplayForReading(bootstrap.robotObject)) return false;
            collections.Clear();
            // Refresh preserves the selected collection while rebuilding the sidebar.
            if (fromPhotoResult && initialPage == Page.Photos) collections.Add(initialSpecies);
            previousLocation = null; page = initialPage; collection = 0; catalogIndex = -1;
            species = initialSpecies;
            lastRenderedPage = null;
            catalogSidebar.Reset(); photosSidebar.Reset();
            mainCatalogView.Reset();
            photos.Selected = photos.TopRow = 0; photos.SortFocused = false;
            savedTimeScale = Time.timeScale; cursorLock = Cursor.lockState;
            BlocksGameplay = true; Time.timeScale = 0; Cursor.lockState = CursorLockMode.None;
            root.style.display = DisplayStyle.Flex; nextMove = Time.unscaledTime + .2f;
            openedFrame = Time.frameCount;
            Refresh();
            if (fromPhotoResult && initialPage == Page.Species)
            {
                var result = bootstrap.photoResultUi.DisplayedResult;
                root.Q<CatalogRecognitionElement>("recognition").Animate(result.RecognitionBefore, result.RecognitionAfter);
            }
            return true;
        }

        public void Close()
        {
            if (!BlocksGameplay) return;
            root.Q<CatalogRecognitionElement>("recognition").FinishAnimation();
            BlocksGameplay = false;
            suppressOpeningUpNavigation = false;
            buttonFeedback.Stop(); deleteWasHeld = false;
            deleteHold.Cancel(); photosView.SetDeleteProgress(0);
            if (Time.timeScale == 0) Time.timeScale = savedTimeScale;
            Cursor.lockState = cursorLock;
            catalogSidebar.StopAnimation(); photosSidebar.StopAnimation(); mainCatalogView.StopAnimation();
            root.style.display = DisplayStyle.None; photosView.Clear(); previousLocation = null;
        }

        private Location CaptureLocation() => new Location { page = page, species = species,
            collection = collection, selected = photos.Selected, topRow = photos.TopRow,
            oldest = photos.OldestFirst, sortFocused = photos.SortFocused, catalogIndex = catalogIndex };

        private void Navigate(Page target)
        {
            if (target == page || (target == Page.Catalog && !CanOpenCatalog)) return;
            previousLocation = CaptureLocation(); page = target;
            if (target == Page.Catalog) { catalogIndex = -1; species = AnimalSpecies.Unknown; }
            Refresh();
        }

        private void Back()
        {
            if (previousLocation == null) { Close(); return; }
            var location = previousLocation; previousLocation = null;
            page = location.page; species = location.species;
            collection = Mathf.Clamp(location.collection, 0, collections.Count - 1); catalogIndex = location.catalogIndex;
            photos.OldestFirst = location.oldest; photos.SortFocused = location.sortFocused;
            Refresh();
            photos.Selected = Mathf.Clamp(location.selected, 0, Math.Max(0, photos.Photos.Count - 1));
            photos.TopRow = Math.Min(location.topRow, photos.Selected / 3);
            if (page == Page.Photos || page == Page.Inspection) RenderPhotos();
        }

        private void OpenPhotoCatalog()
        {
            if (!CanOpenCatalog || photos.Current == null) return;
            var selectedSpecies = photos.Current.species;
            if (!IsIdentified(selectedSpecies)) { Navigate(Page.Catalog); return; }
            previousLocation = CaptureLocation(); species = selectedSpecies; page = Page.Species; Refresh();
        }

        private void ViewSpeciesPhotos()
        {
            int index = collections.IndexOf(species);
            if (index < 0) return;
            previousLocation = CaptureLocation(); collection = index; page = Page.Photos; Refresh();
        }

        private void Refresh()
        {
            if (!BlocksGameplay || root == null) return;
            if (page != Page.Species) root.Q<CatalogRecognitionElement>("recognition").FinishAnimation();
            var selectedCollection = collections.Count == 0 ? null : collections[collection];
            collections.Clear();
            collections.Add(null); // All Collection has no species filter.
            collections.AddRange(SaveSystem.Current.photos.Select(p => p.species)
                .Where(s => s != AnimalSpecies.Unknown).Distinct()
                .OrderBy(s => AnimalArchiveAssets.Active.Photos[s].DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(s => (AnimalSpecies?)s));
            collection = Math.Max(0, collections.IndexOf(selectedCollection));
            bool isPhotos = page == Page.Photos || page == Page.Inspection;
            bool hasSidebarList = isPhotos || page == Page.Species;
            root.Q(className: "sidebar").EnableInClassList("species-list-visible", hasSidebarList);
            root.Q("sidebar-species-previous").style.display = hasSidebarList ? DisplayStyle.Flex : DisplayStyle.None;
            root.Q("sidebar-species-next").style.display = hasSidebarList ? DisplayStyle.Flex : DisplayStyle.None;
            if (page != Page.Catalog) mainCatalogView.StopAnimation();
            root.Q("photos-page").style.display = isPhotos ? DisplayStyle.Flex : DisplayStyle.None;
            root.Q("catalog-page").style.display = page == Page.Catalog ? DisplayStyle.Flex : DisplayStyle.None;
            root.Q("species-page").style.display = page == Page.Species ? DisplayStyle.Flex : DisplayStyle.None;
            var activePage = root.Q(isPhotos ? "photos-page" : page == Page.Catalog ? "catalog-page" : "species-page");
            var grid = root.Q("archive-grid");
            if (grid.parent != activePage) activePage.Insert(0, grid);
            root.Q<Button>("photos-tab").EnableInClassList("active-tab", isPhotos);
            var catalogTab = root.Q<Button>("catalog-tab");
            DisplayStyle catalogDisplay = CanOpenCatalog ? DisplayStyle.Flex : DisplayStyle.None;
            catalogTab.EnableInClassList("active-tab", !isPhotos);
            catalogTab.style.display = catalogDisplay;
            root.Q("photo-catalog").style.display = catalogDisplay;
            UpdateTabSelection();
            foreach (string name in new[] { "sidebar-title", "collections", "collection-navigation", "photo-divider" })
                root.Q(name).style.display = isPhotos ? DisplayStyle.Flex : DisplayStyle.None;
            root.Q("main-catalog").style.display = page == Page.Species ? DisplayStyle.Flex : DisplayStyle.None;
            root.Q("catalog-sidebar").style.display = page == Page.Species ? DisplayStyle.Flex : DisplayStyle.None;
            root.Q("main-catalog-summary").style.display = page == Page.Catalog ? DisplayStyle.Flex : DisplayStyle.None;
            root.Q("species-navigation").style.display = page == Page.Species ? DisplayStyle.Flex : DisplayStyle.None;
            root.Q("species-recognition").style.display = page == Page.Species ? DisplayStyle.Flex : DisplayStyle.None;
            root.Q("record-count").style.display = isPhotos ? DisplayStyle.Flex : DisplayStyle.None;
            if (isPhotos)
            {
                photosSidebar.Bind(collections,
                    CollectionName,
                    collection, index => { collection = index; photos.SortFocused = false; Refresh(); });
                UpdateCollectionNeighbor(-1, "collection-previous", "previous-collection-name");
                UpdateCollectionNeighbor(1, "collection-next", "next-collection-name");
                photos.Bind(SaveSystem.Current.photos, collections[collection]);
                RenderPhotos();
            }
            else
            {
                photosSidebar.StopAnimation();
                photosView.Clear();
                RenderCatalog();
            }
            lastRenderedPage = page;
        }

        private void UpdateTabSelection()
        {
            var tab = root.Q<Button>(className: "active-tab");
            var indicator = root.Q("tab-selection");
            var border = indicator.Q("tab-selection-border");
            var tabStyle = tab.resolvedStyle;
            Vector2 bottomLeft = tab.ChangeCoordinatesTo(indicator.parent,
                new Vector2(0, tab.layout.height - tabStyle.borderBottomWidth * .5f));
            indicator.style.left = bottomLeft.x;
            indicator.style.top = bottomLeft.y;
            indicator.style.width = tab.layout.width - tabStyle.borderRightWidth;
            border.style.height = tabStyle.borderBottomWidth;
            border.style.backgroundColor = tabStyle.borderBottomColor;
        }

        private void RenderPhotos() => photosView.Render(photos, page == Page.Inspection,
            index => { photos.Selected = index; photos.SortFocused = false; RenderPhotos(); },
            () => { if (photos.Current != null) Navigate(Page.Inspection); }, OpenPhotoCatalog,
            () => { photos.ToggleSort(); RenderPhotos(); });

        private bool IsIdentified(AnimalSpecies animal) => SaveSystem.Current.Progress(animal)?.Tier > 0;

        private static string CollectionName(AnimalSpecies? animal) => animal.HasValue
            ? AnimalArchiveAssets.Active.Photos[animal.Value].DisplayName : "All Collection";

        private void UpdateCollectionNeighbor(int direction, string buttonName, string labelName)
        {
            int next = photosSidebar.FindNextSelectable(collection, direction);
            var button = root.Q<Button>(buttonName);
            button.SetEnabled(next >= 0);
            root.Q<Button>(direction < 0 ? "sidebar-species-previous" : "sidebar-species-next").SetEnabled(next >= 0);
            button.EnableInClassList("unavailable", next < 0);
            root.Q<Label>(labelName).text = next >= 0 ? CollectionName(collections[next]) : "";
        }

        private void RenderCatalog()
        {
            catalogSpecies.Clear();
            catalogSpecies.AddRange(AnimalArchiveAssets.Active.Info.Keys.Where(IsIdentified).OrderBy(
                s => AnimalArchiveAssets.Active.Photos[s].DisplayName, StringComparer.OrdinalIgnoreCase));
            if (page == Page.Species) catalogIndex = catalogSpecies.IndexOf(species);
            catalogSidebar.Bind(catalogSpecies, IsIdentified,
                animal => AnimalArchiveAssets.Active.Photos[animal].DisplayName,
                catalogIndex, SelectCatalogSpecies);
            if (page == Page.Catalog)
            {
                catalogSidebar.StopAnimation();
                if (lastRenderedPage != Page.Catalog)
                    mainCatalogView.RenderProgress(catalogSpecies.Count);
                mainCatalogView.Render(catalogSpecies, animal => SelectCatalogSpecies(catalogSpecies.IndexOf(animal)));
            }
            if (page == Page.Species)
            {
                catalogView.Render(species);
                root.Q<Button>("species-photos").SetEnabled(SaveSystem.Current.photos.Exists(p => p.species == species));
                UpdateSpeciesNeighbor(-1, "species-previous", "previous-species-name");
                UpdateSpeciesNeighbor(1, "species-next", "next-species-name");
            }
        }

        private void SelectCatalogSpecies(int index)
        {
            if (!IsIdentified(catalogSpecies[index])) return;
            if (page == Page.Catalog)
            {
                previousLocation = CaptureLocation();
                page = Page.Species;
            }
            catalogIndex = index; species = catalogSpecies[index];
            Refresh();
        }

        private void UpdateSpeciesNeighbor(int direction, string buttonName, string labelName)
        {
            int next = catalogSidebar.FindNextSelectable(catalogIndex, direction);
            bool available = next >= 0;
            var button = root.Q<Button>(buttonName);
            button.SetEnabled(available);
            root.Q<Button>(direction < 0 ? "sidebar-species-previous" : "sidebar-species-next").SetEnabled(available);
            button.EnableInClassList("unavailable", !available);
            root.Q<Label>(labelName).text = available ? AnimalArchiveAssets.Active.Photos[catalogSpecies[next]].DisplayName : "";
        }

        private void StepCollection(int direction)
        {
            if (page == Page.Photos || page == Page.Inspection)
            {
                int next = photosSidebar.FindNextSelectable(collection, direction);
                if (next < 0) return;
                collection = next; photos.SortFocused = false;
            }
            else
            {
                int next = catalogSidebar.FindNextSelectable(catalogIndex, direction);
                if (next >= 0) SelectCatalogSpecies(next);
                return;
            }
            Refresh();
        }

        private void Confirm()
        {
            if (page == Page.Photos)
            {
                if (photos.SortFocused) { photos.ToggleSort(); RenderPhotos(); }
                else if (photos.Current != null) Navigate(Page.Inspection);
            }
            else if (page == Page.Catalog) mainCatalogView.Confirm();
        }

        private void Update()
        {
            if (AnimalGame.World.StationLogUI.BlocksGameplay || AnimalGame.World.WarehouseUI.BlocksGameplay
                || HeightMapPlayerSceneBootstrap.StationPlugOwnsInput
                || root == null || AnimalGame.Animals.Communication.EarthlineUI.BlocksGameplay
                || (BlocksGameplay && Time.frameCount == openedFrame)) return;
            bool openWithDpad = false;
#if ENABLE_INPUT_SYSTEM
            var pad = Gamepad.current;
            openWithDpad = pad != null && pad.dpad.up.wasPressedThisFrame;
            if (pad == null || !pad.dpad.up.isPressed) suppressOpeningUpNavigation = false;
#endif
            if (!BlocksGameplay)
            {
                if (openWithDpad || Input.GetKeyDown(KeyCode.G) || Input.GetKeyDown(KeyCode.V))
                {
                    Open();
                    suppressOpeningUpNavigation = openWithDpad && BlocksGameplay;
                }
                return;
            }
            if (page == Page.Species)
                root.Q<CatalogRecognitionElement>("recognition").Tick(Time.unscaledDeltaTime);
            Vector2 direction = AdaptiveLegacyGamepadInput.ReadLeftStick();
            Vector2 right = AdaptiveLegacyGamepadInput.ReadRightStick();
            bool confirm = Input.GetKeyDown(KeyCode.Return),
                back = Input.GetKeyDown(KeyCode.B) || Input.GetKeyDown(KeyCode.Escape),
                y = Input.GetKeyDown(KeyCode.Y),
                lb = Input.GetKeyDown(KeyCode.Q), rb = Input.GetKeyDown(KeyCode.E),
                lt = Input.GetKeyDown(KeyCode.LeftBracket), rt = Input.GetKeyDown(KeyCode.RightBracket);
            if (Input.GetKey(KeyCode.LeftArrow)) direction.x = -1;
            if (Input.GetKey(KeyCode.RightArrow)) direction.x = 1;
            if (Input.GetKey(KeyCode.UpArrow)) direction.y = 1;
            if (Input.GetKey(KeyCode.DownArrow)) direction.y = -1;
#if ENABLE_INPUT_SYSTEM
            if (pad != null)
            {
                Vector2 dpad = pad.dpad.ReadValue();
                if (suppressOpeningUpNavigation) dpad.y = Mathf.Min(0, dpad.y);
                if (dpad.sqrMagnitude > .1f) direction = dpad;
                confirm |= pad.buttonSouth.wasPressedThisFrame; back |= pad.buttonEast.wasPressedThisFrame;
                y |= pad.buttonNorth.wasPressedThisFrame;
                lb |= pad.leftShoulder.wasPressedThisFrame; rb |= pad.rightShoulder.wasPressedThisFrame;
                bool l = pad.leftTrigger.ReadValue() > .5f, r = pad.rightTrigger.ReadValue() > .5f;
                lt |= l && !triggerLeft; rt |= r && !triggerRight; triggerLeft = l; triggerRight = r;
            }
            else
#endif
            {
                confirm |= Input.GetKeyDown(KeyCode.JoystickButton0);
                back |= AdaptiveLegacyGamepadInput.WasEastFaceButtonPressedThisFrame();
                y |= AdaptiveLegacyGamepadInput.WasNorthFaceButtonPressedThisFrame();
                rb |= AdaptiveLegacyGamepadInput.WasRightShoulderPressedThisFrame();
                bool shoulder = Input.GetKey(KeyCode.JoystickButton4); lb |= shoulder && !leftShoulder; leftShoulder = shoulder;
            }
            bool deleteHeld = Input.GetKey(KeyCode.X) || AdaptiveLegacyGamepadInput.IsWestFaceButtonHeld();
            string deleteTarget = page == Page.Photos || page == Page.Inspection ? photos.Current?.id : null;
            if (deleteHeld && !deleteWasHeld && deleteTarget != null) buttonFeedback.Run("photo-delete", null, emitRipple: false);
            deleteWasHeld = deleteHeld;
            bool delete = deleteHold.Update(deleteHeld, deleteTarget, Time.unscaledDeltaTime);
            photosView.SetDeleteProgress(deleteHold.Progress);
            if (delete)
            {
                deleteHold.Cancel(); photosView.SetDeleteProgress(0);
                buttonFeedback.RunAfterSuccess("photo-delete", () => SaveSystem.DeletePhoto(deleteTarget));
                return;
            }
            if (buttonFeedback.IsWaitingForAction) return;
            if (back) { buttonFeedback.Run("back", Back); return; }
            if (rb && CanOpenCatalog)
            {
                buttonFeedback.Run(page == Page.Species ? "main-catalog" : "catalog-tab", () => Navigate(Page.Catalog));
                return;
            }
            if (lb && page != Page.Photos) { buttonFeedback.Run("photos-tab", () => Navigate(Page.Photos)); return; }
            if (y)
            {
                if (CanOpenCatalog && (page == Page.Photos || page == Page.Inspection))
                    buttonFeedback.Run("photo-catalog", OpenPhotoCatalog);
                else if (page == Page.Species) buttonFeedback.Run("species-photos", ViewSpeciesPhotos);
                return;
            }
            if (lt || rt)
            {
                string button = page == Page.Photos || page == Page.Inspection
                    ? (lt ? "collection-previous" : "collection-next") : (lt ? "species-previous" : "species-next");
                buttonFeedback.Run(button, () => StepCollection(lt ? -1 : 1)); return;
            }
            if (confirm)
            {
                if (page == Page.Photos) buttonFeedback.Run(photos.SortFocused ? "photo-sort" : "photo-open", Confirm);
                else Confirm();
                return;
            }
            if (page == Page.Inspection) photosView.Tilt(right);
            else if (page == Page.Photos && right.sqrMagnitude > direction.sqrMagnitude) direction = right;
            if (direction.magnitude < .5f) { previousDirection = Vector2.zero; nextMove = 0; return; }
            direction = Mathf.Abs(direction.x) > Mathf.Abs(direction.y) ? new Vector2(Mathf.Sign(direction.x), 0) : new Vector2(0, Mathf.Sign(direction.y));
            if (direction == previousDirection && Time.unscaledTime < nextMove) return;
            nextMove = Time.unscaledTime + (direction == previousDirection ? .15f : .35f); previousDirection = direction;
            if (page == Page.Inspection)
            {
                Vector2 step = direction;
                buttonFeedback.Run(step.x < 0 || step.y > 0 ? "photo-previous" : "photo-next", () =>
                { photos.Move((int)step.x, (int)step.y, true); RenderPhotos(); });
            }
            else if (page == Page.Photos) { photos.Move((int)direction.x, (int)direction.y, false); RenderPhotos(); }
            else if (page == Page.Catalog) mainCatalogView.Move((int)direction.x, (int)direction.y);
            else if (direction.y != 0)
            {
                int step = -(int)direction.y;
                buttonFeedback.Run(step < 0 ? "sidebar-species-previous" : "sidebar-species-next", () => StepCollection(step));
            }
        }

        private void OnDisable() { if (root != null) Close(); }
        private void OnDestroy() { SaveSystem.Changed -= Refresh; photosView?.Dispose(); }
    }
}
